using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>A launch that did not leave: every stop it serves would be full, or the start station has too
    /// little for it. Kept until its ship's next launch is checked, so that no ship is drawn for this one.</summary>
    internal struct HeldLaunch
    {
        internal double LaunchUT;
        /// <summary>From the launch to what tells it from the others (<see cref="LaunchTimings.WindowUT"/>).</summary>
        internal double WaitSeconds;
        internal double WindowUT => LaunchUT + WaitSeconds;
        /// <summary>Destination full or start station short, with the cargo it is about and by how much.</summary>
        internal RouteDispatchEvaluator.EligibilityResult Hold;
        /// <summary>Its first dock has passed, where the run was counted as held.</summary>
        internal bool Counted;
        /// <summary>A later launch has been checked, so this one no longer says what the scenes draw.</summary>
        internal bool Passed;
        /// <summary>No hold: the route pauses after a run that is on its way already, so this ship was not
        /// sent. Its run is not counted.</summary>
        internal bool NotSent;
    }

    /// <summary>A launch that did not leave, or several with none between them that did, for as long as somebody may ask which
    /// ones did (<see cref="RouteDepartures.StayedHome"/>).</summary>
    internal struct LaunchAtHome
    {
        internal double LaunchUT;
        /// <summary>The last one of them; the first one's for a single launch.</summary>
        internal double LastLaunchUT;
        /// <summary>The launch checked last is the last one of them, so the next one that stays home belongs to them.</summary>
        internal bool GoesOn;
        /// <summary>The launch times are worked out again on every build: one this close is the same launch.</summary>
        internal double WithinSeconds;
    }

    /// <summary>
    /// Room that cargo already under way will fill (owner 2026-12-24: "make sure that sending
    /// stops when the destination is full of delivered resources"). Per vessel and own-part scope,
    /// what each ship in the air is forecast to put there; <see cref="Limit"/> takes it off the
    /// room a ship about to leave reads. Two scopes of one docked composite with no part in common
    /// do not touch each other. Built for one launch and thrown away.
    /// </summary>
    internal sealed class RouteRoomClaims
    {
        private struct Claim
        {
            internal uint Pid;
            internal EndpointPartScope Scope;
            internal RouteCargoAmounts Amounts;
        }

        private readonly List<Claim> claims = new List<Claim>();

        internal bool IsEmpty => claims.Count == 0;

        internal RouteRoomClaims Copy()
        {
            var copy = new RouteRoomClaims();
            copy.claims.AddRange(claims);
            return copy;
        }

        internal void Add(uint pid, EndpointPartScope scope, RouteCargoAmounts amounts)
        {
            if (amounts != null && !amounts.IsEmpty)
                claims.Add(new Claim { Pid = pid, Scope = scope, Amounts = amounts });
        }

        /// <summary>
        /// <paramref name="probe"/> with the claims on its parts taken off. The probe must be a
        /// fresh one: the claimed stored parts use up its slots, volume and mass.
        /// </summary>
        internal IDeliveryCapacityProbe Limit(uint pid, EndpointPartScope scope, IDeliveryCapacityProbe probe)
        {
            Dictionary<string, double> resources = null;
            foreach (Claim claim in claims)
            {
                if (claim.Pid != pid || !Overlap(claim.Scope, scope))
                    continue;
                RouteDeliveryPlanner.ClaimRoomForParts(claim.Amounts.Parts, probe);
                foreach (KeyValuePair<string, double> kv in claim.Amounts.Resources)
                {
                    resources = resources ?? new Dictionary<string, double>(StringComparer.Ordinal);
                    resources.TryGetValue(kv.Key, out double had);
                    resources[kv.Key] = had + kv.Value;
                }
            }
            return resources == null ? probe : new LimitedProbe(probe, resources);
        }

        /// <summary>True when two part scopes of one vessel have a part in common.</summary>
        internal static bool Overlap(EndpointPartScope a, EndpointPartScope b)
        {
            if (a == null || b == null)
                return true;
            for (int i = 0; i < a.TotalPartCount; i++)
                if (a.Includes(i) && b.Includes(i))
                    return true;
            return false;
        }

        private sealed class LimitedProbe : IDeliveryCapacityProbe
        {
            private readonly IDeliveryCapacityProbe inner;
            private readonly Dictionary<string, double> claimed;

            internal LimitedProbe(IDeliveryCapacityProbe inner, Dictionary<string, double> claimed)
            {
                this.inner = inner;
                this.claimed = claimed;
            }

            public double ProbeResourceFreeCapacity(string resourceName)
            {
                double free = inner.ProbeResourceFreeCapacity(resourceName);
                return resourceName != null && claimed.TryGetValue(resourceName, out double taken)
                    ? Math.Max(0.0, free - taken) : free;
            }

            public InventorySlotAddress ProbeFirstEmptyInventorySlot() => inner.ProbeFirstEmptyInventorySlot();
            public void ConsumeInventorySlot(
                InventorySlotAddress address, InventoryPayloadItem item, int units, int stackCapacity) =>
                inner.ConsumeInventorySlot(address, item, units, stackCapacity);
            public int CountInventorySlotsHolding(string partName) => inner.CountInventorySlotsHolding(partName);
            public bool TryFindInventoryStack(
                InventoryPayloadItem item, out InventorySlotAddress address, out int space) =>
                inner.TryFindInventoryStack(item, out address, out space);
            public void ConsumeInventoryStackSpace(InventorySlotAddress address, int units) =>
                inner.ConsumeInventoryStackSpace(address, units);
            public int ProbeInventoryStackableQuantity(InventoryPayloadItem item) =>
                inner.ProbeInventoryStackableQuantity(item);
            public int ProbeInventoryUnitsThatFit(InventoryPayloadItem item, int requestedUnits) =>
                inner.ProbeInventoryUnitsThatFit(item, requestedUnits);
            public void ConsumeInventoryCapacity(InventoryPayloadItem item, int units) =>
                inner.ConsumeInventoryCapacity(item, units);
        }
    }
}
