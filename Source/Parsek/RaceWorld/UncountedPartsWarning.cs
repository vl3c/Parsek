using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Tells the player, while Revert still works, that the flight will not score (design 7.12): as the
    /// vessel he flies leaves the launch site with parts that do not count, and again when others
    /// arrive on it, at a dock or from an engineer's hands. The race session owns it, so it listens in a
    /// running race only. Nothing is blocked.
    ///
    /// <para>Each part is named once. What was aboard when a flight went on from a save or the
    /// Tracking Station is no news either.</para>
    /// </summary>
    internal sealed class UncountedPartsWarning
    {
        private const string Tag = "Race";
        internal const float MessageSeconds = 10f;

        /// <summary>A vessel as the warning looks at it.</summary>
        internal struct FlownVessel
        {
            internal string Name;
            /// <summary>The one the player flies, never the camera of a far watch.</summary>
            internal bool IsActive;
            /// <summary>Not launched yet.</summary>
            internal bool OnPad;
            /// <summary>Its parts and what is stowed in them; only read of the active vessel.</summary>
            internal List<FlownPart> Parts;
        }

        private readonly RaceLink link;
        private readonly Func<RaceContentDiff> diff;
        private readonly HashSet<string> named = new HashSet<string>(StringComparer.Ordinal);

        // Stock builds a scene's vessels by the events that a dock and a decoupling have as well.
        private bool flightReady;
        private bool listening;

        internal UncountedPartsWarning(RaceLink link, Func<RaceContentDiff> diff)
        {
            this.link = link;
            this.diff = diff;
        }

        internal void Start()
        {
            // A race without a table counts every part.
            if (listening || link.ContentTableId == null)
                return;
            listening = true;
            Listen(true);
        }

        internal void Stop()
        {
            if (!listening)
                return;
            listening = false;
            Listen(false);
        }

        /// <summary>The scene's flight can begin, with <paramref name="vessel"/> to fly.</summary>
        internal void FlightReady(FlownVessel vessel)
        {
            flightReady = true;
            if (vessel.IsActive && !vessel.OnPad)
                TakeNew(vessel, out _, out _);
        }

        /// <summary>A vessel left the launch site, or took on or lost a part.</summary>
        internal void Look(FlownVessel vessel)
        {
            if (!flightReady || !vessel.IsActive || vessel.OnPad)
                return;
            List<FlownPart> uncounted, changed;
            TakeNew(vessel, out uncounted, out changed);
            if (uncounted.Count + changed.Count == 0)
                return;
            ParsekLog.Info(Tag, "Unscored flight warned: vessel=" + vessel.Name + " parts=" + Names(uncounted)
                + " changed=" + Names(changed));
            ParsekLog.ScreenMessage(RaceSetupText.UnscoredFlight(uncounted.Concat(changed).Select(p => p.Title)), MessageSeconds);
        }

        // The parts of the vessel that do not count and have not been named; from here on they have.
        private void TakeNew(FlownVessel vessel, out List<FlownPart> uncounted, out List<FlownPart> changed)
        {
            RaceContentTable table;
            if (!RaceContentTables.TryGet(link.ContentTableId, out table))
            {
                uncounted = changed = new List<FlownPart>();
                return;
            }
            UncountedParts.Classify(vessel.Parts, table, link.PartSets, diff().Changed, out uncounted, out changed);
            uncounted.RemoveAll(p => !named.Add(p.Name));
            changed.RemoveAll(p => !named.Add(p.Name));
        }

        private static string Names(List<FlownPart> parts)
        {
            return parts.Count == 0 ? "none" : string.Join(",", parts.Select(p => p.Name));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static FlownVessel Read(Vessel vessel)
        {
            // While a far watch's camera is the active vessel, the ship is parked: nothing changes on it.
            var read = new FlownVessel { IsActive = vessel != null && !CameraDroneIdentity.Exists && vessel == FlightGlobals.ActiveVessel };
            if (!read.IsActive)
                return read;
            read.Name = vessel.vesselName;
            read.OnPad = vessel.situation == Vessel.Situations.PRELAUNCH;
            read.Parts = new List<FlownPart>();
            foreach (Part part in vessel.parts)
            {
                read.Parts.Add(PartOf(part.partInfo, part.variants?.SelectedVariant?.Name,
                    part.FindModuleImplementing<LaunchClamp>() != null));
                foreach (ModuleInventoryPart inventory in part.FindModulesImplementing<ModuleInventoryPart>())
                {
                    if (inventory.storedParts == null)
                        continue;
                    foreach (StoredPart stored in inventory.storedParts.Values)
                        read.Parts.Add(PartOf(PartLoader.getPartInfoByName(stored.partName), stored.variantName, false));
                }
            }
            return read;
        }

        private static FlownPart PartOf(AvailablePart info, string variant, bool isClamp)
        {
            return new FlownPart
            {
                Name = info?.name, VariantName = variant, IsClamp = isClamp,
                Title = string.IsNullOrEmpty(info?.title) ? info?.name : info.title,
            };
        }

        private void HandleFlightReady()
        {
            FlightReady(Read(FlightGlobals.ActiveVessel));
        }

        // Not onLaunch: a rover drives off, and a plane may take off, without a stage.
        private void HandleSituationChange(GameEvents.HostedFromToAction<Vessel, Vessel.Situations> change)
        {
            if (change.from == Vessel.Situations.PRELAUNCH)
                Look(Read(change.host));
        }

        private void HandleVesselModified(Vessel vessel)
        {
            Look(Read(vessel));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Listen(bool on)
        {
            if (on)
            {
                GameEvents.onFlightReady.Add(HandleFlightReady);
                GameEvents.onVesselSituationChange.Add(HandleSituationChange);
                GameEvents.onVesselWasModified.Add(HandleVesselModified);
            }
            else
            {
                GameEvents.onFlightReady.Remove(HandleFlightReady);
                GameEvents.onVesselSituationChange.Remove(HandleSituationChange);
                GameEvents.onVesselWasModified.Remove(HandleVesselModified);
            }
        }
    }
}
