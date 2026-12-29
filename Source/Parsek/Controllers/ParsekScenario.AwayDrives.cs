using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    public partial class ParsekScenario
    {
        /// <summary>
        /// Installs the drives the loaded node carries when the policy cell says the save owns them
        /// (a cold load) and keeps memory's on every other load; those loads drop what lies after
        /// the loaded world's UT later (<see cref="ReconcileAwayDrivesAtLoad"/>). See
        /// <see cref="LoadStateCategory.AwayDrives"/>.
        /// </summary>
        private static void LoadAwayDrives(ConfigNode node, EarlyLoadKind earlyLoadKind)
        {
            BonVoyageBridge.ResetForLoad();
            LoadReconcileDecision decision = LoadReconcilePolicy.DecideEarly(earlyLoadKind, LoadStateCategory.AwayDrives);
            if (decision.Action == LoadReconcileAction.Save)
            {
                AwayDriveLog.Replace(AwayDriveLog.LoadFrom(node), AwayDriveLog.LoadOrdersFrom(node), "load " + earlyLoadKind);
                return;
            }
            ParsekLog.Verbose(AwayDriveLog.Tag, string.Format(CultureInfo.InvariantCulture,
                "Load ({0}): drives kept from memory ({1}): drives={2}", earlyLoadKind, decision.Action, AwayDriveLog.Count));
        }

        /// <summary>Drops what the ships drove after the loaded world's UT: they drive it again.</summary>
        private static void ReconcileAwayDrivesAtLoad(LoadKind kind, double loadedWorldUT)
        {
            LoadReconcileDecision decision = LoadReconcilePolicy.Decide(kind, LoadStateCategory.AwayDrives);
            if (decision.Action == LoadReconcileAction.ReconcileAtCutoff)
                AwayDriveLog.DropAfter(loadedWorldUT, "load " + kind);
        }

        /// <summary>
        /// Writes the drives, without those of ships that are gone from the world being saved. While
        /// a flight is not committed yet they all stay: its commit may still need one.
        /// </summary>
        private static void SaveAwayDrives(ConfigNode node)
        {
            List<ProtoVessel> ships = HighLogic.CurrentGame?.flightState?.protoVessels;
            // An order given in the last second is not seen yet.
            BonVoyageBridge.LookBeforeSave();
            if (AwayDriveLog.Count + AwayDriveLog.OrderChanges.Count > 0 && ships != null && ships.Count > 0
                && !PendingTreeSlot.HasPendingTree && ParsekFlight.Instance?.ActiveTreeForSerialization == null)
            {
                var there = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < ships.Count; i++)
                    there.Add(VesselLaunchIdentity.NormalizeGuid(VesselLaunchIdentity.ReadLaunchGuid(ships[i])) ?? "");
                AwayDriveLog.DropGone(guid => there.Contains(guid ?? ""), "save");
            }
            AwayDriveLog.SaveInto(node);
        }
    }
}
