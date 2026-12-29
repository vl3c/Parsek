using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The live surface of a vessel the Ghost Chain Rule removes from the world (the flight
    /// ghosting of a claimed vessel, the chain-tip replacement of a stale one). Abstracted so
    /// the removal order is testable without KSP.
    /// </summary>
    internal interface IClaimedVesselRemovalTarget
    {
        uint PersistentId { get; }
        string VesselName { get; }

        /// <summary>Takes every kerbal off the vessel's parts and returns their names.</summary>
        List<string> DetachCrew();

        /// <summary>Removes the vessel from the game.</summary>
        void Destroy();

        /// <summary>Sets a detached kerbal Available when it is still Assigned; true when it changed.</summary>
        bool ReleaseCrew(string name);

        /// <summary>
        /// Puts every detached kerbal back on the part it was taken from (the removal failed, so
        /// the vessel stays), Assigned; a loaded part may seat it in another seat. Returns how
        /// many went back.
        /// </summary>
        int ReattachCrew();
    }

    internal struct ClaimedVesselRemovalResult
    {
        internal List<string> DetachedCrew;
        internal int ReleasedCrew;
    }

    /// <summary>
    /// Removes a claimed vessel without killing its crew. Stock <c>Vessel.Die()</c> on an
    /// UNLOADED vessel runs <c>MurderCrew</c>: every kerbal aboard goes Dead (or Missing),
    /// <c>onCrewKilled</c> fires and a career pays the kerbal-death reputation loss. A claimed
    /// vessel is not destroyed, only held back until its recorded end state spawns, so the crew
    /// are taken off the parts first (Die then finds nobody aboard) and set Available, all
    /// under the crew suppression guard so Parsek records no roster event. Available is the
    /// state the later spawn expects: the chain tip's snapshot seats whoever it carries
    /// (<c>VesselSpawner.RespawnVessel</c> / <c>SpawnAtPosition</c>), and a kerbal already
    /// aboard another live vessel is kept out of that snapshot, so nobody is booked twice.
    /// </summary>
    internal static class ClaimedVesselRemoval
    {
        private const string Tag = "ClaimRemoval";
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        internal static ClaimedVesselRemovalResult Remove(IClaimedVesselRemovalTarget target, string context)
        {
            var result = new ClaimedVesselRemovalResult { DetachedCrew = new List<string>() };
            if (target == null)
                return result;

            using (SuppressionGuard.Crew())
            {
                List<string> crew = target.DetachCrew() ?? new List<string>();
                result.DetachedCrew = crew;
                try
                {
                    target.Destroy();
                }
                catch (Exception ex)
                {
                    // The vessel may still stand: never leave it crewless. Its kerbals go back
                    // aboard before the failure propagates to the caller's own recovery: an
                    // unloaded vessel's back into its part snapshots, still Assigned (nothing was
                    // released yet); a loaded vessel's through Part.AddCrewmember, which sets
                    // them Assigned again after Part.RemoveCrewmember set them Available, maybe
                    // in another seat of the same part.
                    int reattached = 0;
                    try
                    {
                        reattached = target.ReattachCrew();
                    }
                    catch (Exception reattachEx)
                    {
                        ParsekLog.Error(Tag,
                            string.Format(ic,
                                "Claimed vessel crew could not be put back ({0}): pid={1}: {2}: {3}",
                                string.IsNullOrEmpty(context) ? "(none)" : context,
                                target.PersistentId, reattachEx.GetType().Name, reattachEx.Message));
                    }
                    ParsekLog.Warn(Tag,
                        string.Format(ic,
                            "Claimed vessel removal failed ({0}): pid={1} name=\"{2}\" {3}: {4}; " +
                            "reattached {5}/{6} kerbal(s)",
                            string.IsNullOrEmpty(context) ? "(none)" : context,
                            target.PersistentId, target.VesselName ?? "(null)",
                            ex.GetType().Name, ex.Message, reattached, crew.Count));
                    throw;
                }
                for (int i = 0; i < crew.Count; i++)
                {
                    if (target.ReleaseCrew(crew[i]))
                        result.ReleasedCrew++;
                }
            }

            ParsekLog.Info(Tag,
                string.Format(ic,
                    "Claimed vessel removed ({0}): pid={1} name=\"{2}\" crewDetached={3} [{4}] crewSetAvailable={5} " +
                    "- no recovery, no ledger row, no crew loss",
                    string.IsNullOrEmpty(context) ? "(none)" : context,
                    target.PersistentId,
                    target.VesselName ?? "(null)",
                    result.DetachedCrew.Count,
                    string.Join(", ", result.DetachedCrew.ToArray()),
                    result.ReleasedCrew));
            return result;
        }

        /// <summary>
        /// Takes only the kerbals <paramref name="names"/> off a vessel that stays in the world,
        /// and sets them Available: the stranded kerbals a committed flight picked up before the
        /// landing of a rewind (<see cref="RewindSpawnScope.ResolveStaleRescues"/>). Under the
        /// crew suppression guard, as <see cref="Remove"/>. A loaded vessel that is also in the
        /// flight state is emptied in both. Returns how many left it.
        /// </summary>
        internal static int ReleaseRescuedCrew(
            Vessel live, ProtoVessel proto, ICollection<string> names, string context)
        {
            if (names == null || names.Count == 0)
                return 0;
            var left = new HashSet<string>(StringComparer.Ordinal);
            int available = 0;
            using (SuppressionGuard.Crew())
            {
                var targets = new List<LiveClaimedVesselRemovalTarget>();
                if (live != null)
                    targets.Add(new LiveClaimedVesselRemovalTarget(live, live.protoVessel, null));
                if (proto != null && (live == null || live.loaded || !ReferenceEquals(live.protoVessel, proto)))
                    targets.Add(new LiveClaimedVesselRemovalTarget(null, proto, null));
                for (int t = 0; t < targets.Count; t++)
                {
                    List<string> detached = targets[t].DetachCrew(names.Contains);
                    for (int i = 0; i < detached.Count; i++)
                    {
                        left.Add(detached[i]);
                        if (targets[t].ReleaseCrew(detached[i]))
                            available++;
                    }
                }
                if (live != null && left.Count > 0)
                    GameEvents.onVesselCrewWasModified.Fire(live);
            }
            var sorted = new List<string>(left);
            sorted.Sort(StringComparer.Ordinal);
            ParsekLog.Info(Tag, string.Format(ic,
                "Rescued crew taken out of their pod ({0}): pid={1} name=\"{2}\" crewDetached={3} [{4}] " +
                "crewSetAvailable={5} - the vessel stays, no ledger row",
                string.IsNullOrEmpty(context) ? "(none)" : context,
                proto != null ? proto.persistentId : (live != null ? live.persistentId : 0u),
                (proto != null ? proto.vesselName : (live != null ? live.vesselName : null)) ?? "(null)",
                left.Count, string.Join(", ", sorted.ToArray()), available));
            return left.Count;
        }
    }

    /// <summary>
    /// <see cref="IClaimedVesselRemovalTarget"/> over a live <see cref="Vessel"/> and / or its
    /// <see cref="ProtoVessel"/>. A loaded vessel's kerbals leave through
    /// <c>Part.RemoveCrewmember</c>; an unloaded (or proto-only) vessel's through its part
    /// snapshots and the ProtoVessel's crew list, which is what <c>MurderCrew</c> reads.
    /// <paramref name="protoVessels"/>, when given, is the flight state the ProtoVessel is
    /// removed from (the Space Center and the Tracking Station); null leaves it to KSP.
    /// </summary>
    internal sealed class LiveClaimedVesselRemovalTarget : IClaimedVesselRemovalTarget
    {
        private readonly Vessel vessel;
        private readonly ProtoVessel proto;
        private readonly IList<ProtoVessel> protoVessels;
        private readonly Dictionary<string, ProtoCrewMember> detached =
            new Dictionary<string, ProtoCrewMember>(StringComparer.Ordinal);
        private readonly List<KeyValuePair<Part, ProtoCrewMember>> detachedFromParts =
            new List<KeyValuePair<Part, ProtoCrewMember>>();
        private readonly List<KeyValuePair<ProtoPartSnapshot, ProtoCrewMember>> detachedFromSnapshots =
            new List<KeyValuePair<ProtoPartSnapshot, ProtoCrewMember>>();

        internal LiveClaimedVesselRemovalTarget(Vessel vessel, ProtoVessel proto, IList<ProtoVessel> protoVessels)
        {
            this.vessel = vessel;
            this.proto = proto ?? (vessel != null ? vessel.protoVessel : null);
            this.protoVessels = protoVessels;
        }

        public uint PersistentId
        {
            get { return vessel != null ? vessel.persistentId : (proto != null ? proto.persistentId : 0u); }
        }

        public string VesselName
        {
            get { return vessel != null ? vessel.vesselName : (proto != null ? proto.vesselName : null); }
        }

        public List<string> DetachCrew()
        {
            return DetachCrew(null);
        }

        /// <summary>
        /// <see cref="DetachCrew()"/> for the kerbals <paramref name="take"/> names only (null =
        /// all): the rest stay seated and the vessel stays (<see cref="ClaimedVesselRemoval.ReleaseRescuedCrew"/>).
        /// </summary>
        internal List<string> DetachCrew(Func<string, bool> take)
        {
            var names = new List<string>();
            if (vessel != null && vessel.loaded)
            {
                if (vessel.parts == null)
                    return names;
                for (int p = 0; p < vessel.parts.Count; p++)
                {
                    Part part = vessel.parts[p];
                    if (part == null || part.protoModuleCrew == null || part.protoModuleCrew.Count == 0)
                        continue;
                    ProtoCrewMember[] crew = part.protoModuleCrew.ToArray();
                    for (int c = 0; c < crew.Length; c++)
                    {
                        if (crew[c] == null || (take != null && !take(crew[c].name)))
                            continue;
                        part.RemoveCrewmember(crew[c]);
                        detachedFromParts.Add(new KeyValuePair<Part, ProtoCrewMember>(part, crew[c]));
                        Note(crew[c], names);
                    }
                }
                return names;
            }

            if (proto == null || proto.protoPartSnapshots == null)
                return names;
            for (int p = 0; p < proto.protoPartSnapshots.Count; p++)
            {
                ProtoPartSnapshot pps = proto.protoPartSnapshots[p];
                if (pps == null || pps.protoModuleCrew == null || pps.protoModuleCrew.Count == 0)
                    continue;
                ProtoCrewMember[] crew = pps.protoModuleCrew.ToArray();
                for (int c = 0; c < crew.Length; c++)
                {
                    if (crew[c] == null || (take != null && !take(crew[c].name)))
                        continue;
                    pps.RemoveCrew(crew[c]);
                    proto.RemoveCrew(crew[c]);
                    detachedFromSnapshots.Add(new KeyValuePair<ProtoPartSnapshot, ProtoCrewMember>(pps, crew[c]));
                    Note(crew[c], names);
                }
            }
            return names;
        }

        private void Note(ProtoCrewMember pcm, List<string> names)
        {
            string name = pcm.name ?? "(unnamed)";
            detached[name] = pcm;
            names.Add(name);
        }

        public void Destroy()
        {
            uint pid = PersistentId;
            Guid vesselId = vessel != null ? vessel.id : (proto != null ? proto.vesselID : Guid.Empty);
            if (vessel != null)
                FrozenCrewKeeper.Release(vessel, "claimed-vessel removal");
            else
                FrozenCrewKeeper.Release(proto, "claimed-vessel removal");
            if (vessel != null)
            {
                // Stock contracts must not read the hold as the vessel being lost.
                ParsekRemovalContractGuard.NoteRemoval(vessel, vesselId, pid, "claimed-vessel removal");
                try
                {
                    using (RemovedReplayFlags.BeginParsekRemoval())
                        vessel.Die();
                }
                catch
                {
                    ParsekRemovalContractGuard.OnRemovalFailed(
                        vessel, vessel.state == Vessel.State.DEAD, pid, "claimed-vessel removal");
                    throw;
                }
            }
            int removed = RemoveFlightStateEntries(protoVessels, proto, pid, vesselId);
            if (protoVessels != null)
                ParsekLog.Verbose("ClaimRemoval",
                    string.Format(CultureInfo.InvariantCulture,
                        "Flight-state entries removed: pid={0} removed={1}", pid, removed));
        }

        /// <summary>
        /// Removes the claimed vessel's entries from the flight state <paramref name="protoVessels"/>:
        /// <paramref name="proto"/> by reference, and every other entry with the same
        /// <paramref name="pid"/> whose vessel id does not conclusively differ. The reference
        /// alone is not enough in FLIGHT: a loaded vessel's <c>BackupVessel()</c> (any save, or
        /// the ghoster's own snapshot capture) replaces <c>vessel.protoVessel</c> with a fresh
        /// instance, while the list keeps the scene's load-time one, and <c>Vessel.Die()</c> does
        /// not touch the list. A ghost-map ProtoVessel is never removed here. Returns the count.
        /// </summary>
        internal static int RemoveFlightStateEntries(
            IList<ProtoVessel> protoVessels, ProtoVessel proto, uint pid, Guid vesselId)
        {
            if (protoVessels == null)
                return 0;
            int removed = 0;
            for (int i = protoVessels.Count - 1; i >= 0; i--)
            {
                ProtoVessel pv = protoVessels[i];
                if (pv == null)
                    continue;
                bool match = ReferenceEquals(pv, proto)
                    || (pid != 0
                        && pv.persistentId == pid
                        && !GhostMapPresence.IsGhostMapVessel(pv.persistentId)
                        && (vesselId == Guid.Empty || pv.vesselID == Guid.Empty || pv.vesselID == vesselId));
                if (!match)
                    continue;
                protoVessels.RemoveAt(i);
                removed++;
            }
            return removed;
        }

        public int ReattachCrew()
        {
            int back = 0;
            for (int i = 0; i < detachedFromParts.Count; i++)
            {
                Part part = detachedFromParts[i].Key;
                ProtoCrewMember pcm = detachedFromParts[i].Value;
                if (part != null && pcm != null && part.AddCrewmember(pcm))
                    back++;
            }
            for (int i = 0; i < detachedFromSnapshots.Count; i++)
            {
                ProtoPartSnapshot pps = detachedFromSnapshots[i].Key;
                ProtoCrewMember pcm = detachedFromSnapshots[i].Value;
                if (pps == null || pcm == null)
                    continue;
                pps.protoModuleCrew.Add(pcm);
                pps.protoCrewNames.Add(pcm.name);
                if (proto != null)
                    proto.AddCrew(pcm);
                back++;
            }
            detachedFromParts.Clear();
            detachedFromSnapshots.Clear();
            detached.Clear();
            return back;
        }

        public bool ReleaseCrew(string name)
        {
            ProtoCrewMember pcm;
            if (name == null || !detached.TryGetValue(name, out pcm) || pcm == null)
                return false;
            if (pcm.rosterStatus != ProtoCrewMember.RosterStatus.Assigned)
                return false;
            pcm.rosterStatus = ProtoCrewMember.RosterStatus.Available;
            return true;
        }
    }
}
