using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    public partial class ParsekScenario
    {
        /// <summary>
        /// Installs the unrecorded departures the loaded node carries when the policy cell says
        /// the save owns them (a cold load). See <see cref="LoadStateCategory.UnrecordedDepartures"/>.
        /// </summary>
        private static void LoadUnrecordedDepartures(ConfigNode node, LoadKind kind)
        {
            LoadReconcileDecision decision = LoadReconcilePolicy.Decide(kind, LoadStateCategory.UnrecordedDepartures);
            if (decision.Action == LoadReconcileAction.Save)
            {
                UnrecordedDepartures.Replace(UnrecordedDepartures.LoadFrom(node), "load " + kind);
                return;
            }
            ParsekLog.Verbose(UnrecordedDepartures.Tag, string.Format(CultureInfo.InvariantCulture,
                "Load ({0}): unrecorded departures kept from memory ({1}): departures={2}",
                kind, decision.Action, UnrecordedDepartures.Count));
        }

        /// <summary>
        /// Drops the departures after the loaded world's UT when the policy cell reconciles at
        /// the cutoff (a stock revert: the reverted flight's departures, like its untagged
        /// ledger rows, never happened).
        /// </summary>
        private static void ReconcileUnrecordedDeparturesAtLoad(LoadKind kind, double loadedWorldUT)
        {
            LoadReconcileDecision decision = LoadReconcilePolicy.Decide(kind, LoadStateCategory.UnrecordedDepartures);
            if (decision.Action != LoadReconcileAction.ReconcileAtCutoff)
                return;
            UnrecordedDepartures.DropAfter(loadedWorldUT, "load " + kind);
        }

        // ---- departure writers ----

        /// <summary>The player recovered or terminated an unloaded vessel, or stock recovered one.</summary>
        internal static void NoteUnrecordedProtoDeparture(ProtoVessel pv, string kind, string source)
        {
            if (pv == null)
                return;
            try
            {
                string guid = VesselLaunchIdentity.ReadLaunchGuid(pv);
                NoteUnrecordedDeparture(pv.persistentId, guid, pv.vesselName, pv.vesselType.ToString(),
                    vesselInstance: null, vesselId: pv.vesselID, kind: kind, source: source);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(UnrecordedDepartures.Tag,
                    $"Unrecorded departure not recorded ({source}): {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>A loaded vessel is about to be destroyed in flight.</summary>
        internal static void NoteUnrecordedVesselDestroyed(Vessel v, string source)
        {
            if (v == null)
                return;
            try
            {
                string guid = v.id != Guid.Empty ? v.id.ToString("N", CultureInfo.InvariantCulture) : null;
                NoteUnrecordedDeparture(v.persistentId, guid, v.vesselName, v.vesselType.ToString(),
                    vesselInstance: v, vesselId: v.id, kind: UnrecordedDepartures.KindDestroyed, source: source);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(UnrecordedDepartures.Tag,
                    $"Unrecorded departure not recorded ({source}): {ex.GetType().Name}: {ex.Message}");
            }
        }

        private static void NoteUnrecordedDeparture(
            uint pid, string guid, string name, string typeName, object vesselInstance, Guid vesselId,
            string kind, string source)
        {
            bool parsekRemoving = RemovedReplayFlags.ParsekRemovalInProgress
                || GameStateRecorder.SuppressCrewEvents
                || (vesselInstance != null && ParsekRemovalContractGuard.IsParsekRemoval(vesselInstance, vesselId));
            if (!UnrecordedDepartures.ShouldRecord(pid, guid, typeName,
                    GhostMapPresence.IsGhostOrDroneVessel(pid), RewindContext.IsRewinding, parsekRemoving,
                    recorded: false))
                return;
            if (BuildLiveRecordedPredicate()(pid, guid))
            {
                ParsekLog.Verbose(UnrecordedDepartures.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Departure of pid={0} ('{1}') {2} ({3}) not noted: a recording covers it, the ledger owns it",
                    pid, name ?? "", kind, source ?? "?"));
                return;
            }
            UnrecordedDepartures.Record(new UnrecordedDepartures.Entry
            {
                Pid = pid,
                Guid = guid,
                Name = name,
                UT = Planetarium.GetUniversalTime(),
                Kind = kind,
            });
        }

        // ---- the restored-world pass ----

        /// <summary>
        /// Every recording Parsek holds, committed, pending or live, with its tree's loose
        /// recordings, for the "a recording covers it" predicate.
        /// </summary>
        private static Func<uint, string, bool> BuildLiveRecordedPredicate()
        {
            List<RecordingTree> trees = VesselNameStore.GatherTrees();
            List<Recording> recordings = RecordingStore.CollectAllCommittedRecordings();
            var seen = new HashSet<Recording>(recordings);
            for (int t = 0; t < trees.Count; t++)
            {
                if (trees[t]?.Recordings == null)
                    continue;
                foreach (Recording r in trees[t].Recordings.Values)
                    if (r != null && seen.Add(r))
                        recordings.Add(r);
            }
            Func<uint, string, List<Recording>> legsOf = RewindSpawnScope.BuildIdentityLegLookup(
                VesselNameStore.ResolveUniverse(trees, VesselNameStore.GatherLoose(trees)), recordings);
            List<ReFlyInvokeHold.ChangeClaim> claims = ReFlyInvokeHold.CollectChangeClaimsInWindow(
                RecordingStore.CommittedTrees, double.NegativeInfinity, double.PositiveInfinity, null, out int _);
            var claimIds = new List<(uint pid, string guid)>(claims != null ? claims.Count : 0);
            for (int i = 0; claims != null && i < claims.Count; i++)
                if (claims[i] != null)
                    claimIds.Add((claims[i].Pid, claims[i].LaunchGuid));
            var inertNodes = new List<ConfigNode>();
            IReadOnlyList<InertRecordingTrees.Entry> inert = InertRecordingTrees.Entries;
            for (int i = 0; inert != null && i < inert.Count; i++)
            {
                ConfigNode[] recs = inert[i]?.Node?.GetNodes("RECORDING");
                for (int k = 0; recs != null && k < recs.Length; k++)
                    inertNodes.Add(recs[k]);
            }
            return UnrecordedWorldVessels.BuildRecordedPredicate(
                legsOf, UnrecordedWorldVessels.CollectRecordedIdentities(recordings, claimIds, inertNodes));
        }

        /// <summary>
        /// The restored-world reconcile for vessels no recording covers (todo
        /// REWIND-RESTORED-WORLD-PHASE-3 part B, owner ruling 2026-12-11 10:25Z), run after the
        /// stale-vessel pass and before the orphaned-crew rescue and the ledger recalc of a plain
        /// rewind, a Re-Fly start and a Discard Re-fly. First the mirror: an unrecorded vessel of
        /// the restored world that left the world (<see cref="UnrecordedDepartures"/>) at or before
        /// <paramref name="landingUT"/> is removed (no ledger row, no payout), one that leaves
        /// after it is held until then. Then the copy: every vessel of the pre-rewind world
        /// (<see cref="PreRewindWorldCapture"/>) no recording covers, that existed by the landing
        /// and that the restored world lacks, comes back as it was just before the rewind, its
        /// identity and crew kept (a kerbal the restored world has elsewhere stays there).
        /// <paramref name="liveWorld"/>: the Re-Fly start's loaded flight (a copy is spawned, a
        /// hold goes on the session marker); otherwise only the flight state is edited (a Space
        /// Center or editor landing). Returns the number of vessels the world gained or lost.
        /// Never throws.
        /// </summary>
        internal static int ApplyUnrecordedWorldVessels(
            double landingUT, ICollection<uint> excludedPids, bool liveWorld, string context)
        {
            try
            {
                var flightState = HighLogic.CurrentGame?.flightState;
                if (flightState == null || flightState.protoVessels == null
                    || double.IsNaN(landingUT) || double.IsInfinity(landingUT))
                {
                    ParsekLog.Info(UnrecordedWorldVessels.Tag, string.Format(CultureInfo.InvariantCulture,
                        "Restored-world unrecorded vessels ({0}): skipped (flightState={1} landingUT={2})",
                        context, flightState != null, landingUT.ToString("R", CultureInfo.InvariantCulture)));
                    return 0;
                }
                List<ProtoVessel> protoVessels = flightState.protoVessels;
                Func<uint, string, bool> isRecorded = BuildLiveRecordedPredicate();
                int departed = ApplyUnrecordedDepartures(
                    protoVessels, landingUT, excludedPids, isRecorded, liveWorld, context);
                int copied = ApplyUnrecordedCopies(
                    flightState, landingUT, excludedPids, isRecorded, liveWorld, context);
                return departed + copied;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(UnrecordedWorldVessels.Tag, "Restored-world unrecorded vessels (" + context
                    + ") threw (non-fatal): " + ex.GetType().Name + ": " + ex.Message);
                return 0;
            }
        }

        private static int ApplyUnrecordedDepartures(
            List<ProtoVessel> protoVessels, double landingUT, ICollection<uint> excludedPids,
            Func<uint, string, bool> isRecorded, bool liveWorld, string context)
        {
            List<UnrecordedWorldVessels.DepartureDecision> plan = UnrecordedWorldVessels.ResolveDeparturePlan(
                CollectSurvivingVesselIdentities(protoVessels), excludedPids, landingUT,
                UnrecordedDepartures.Entries, isRecorded, context);
            int removed = 0, notInWorld = 0, failed = 0;
            var holdEntries = new List<ReFlyHoldEntry>();
            for (int i = 0; i < plan.Count; i++)
            {
                UnrecordedWorldVessels.DepartureDecision d = plan[i];
                if (d.Verdict == UnrecordedWorldVessels.DepartureVerdict.HoldUntilDeparture)
                {
                    holdEntries.Add(new ReFlyHoldEntry
                    {
                        Pid = d.Pid,
                        LaunchGuid = d.Guid,
                        FirstClaimUT = d.Departure.UT,
                        Evidence = string.Equals(d.Departure.Kind, UnrecordedDepartures.KindRecovered, StringComparison.Ordinal)
                            ? ReFlyInvokeHold.EvidenceRecovery : ReFlyInvokeHold.EvidenceTerminated,
                    });
                    continue;
                }
                int index = FindHeldProtoVesselIndex(protoVessels, d.Pid, d.Guid);
                if (index < 0)
                {
                    notInWorld++;
                    continue;
                }
                ProtoVessel proto = protoVessels[index];
                Vessel live = liveWorld ? FindLiveStaleWorldVessel(d.Pid, d.Guid) : null;
                try
                {
                    ClaimedVesselRemoval.Remove(new LiveClaimedVesselRemovalTarget(live, proto, protoVessels),
                        "restored-world-unrecorded-departure " + context);
                    removed++;
                }
                catch (Exception ex)
                {
                    failed++;
                    ParsekLog.Warn(UnrecordedWorldVessels.Tag, string.Format(CultureInfo.InvariantCulture,
                        "Restored-world unrecorded vessel ({0}): removing pid={1} threw {2}: {3}; kept",
                        context, d.Pid, ex.GetType().Name, ex.Message));
                }
            }
            int held = ApplyUnrecordedDepartureHolds(protoVessels, holdEntries, liveWorld, context);
            if (plan.Count > 0 || UnrecordedDepartures.Count > 0)
                ParsekLog.Info(UnrecordedWorldVessels.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Restored-world unrecorded departures ({0}): departures={1} decided={2} removed={3} held={4} " +
                    "notInWorld={5} removeFailed={6} landingUT={7}",
                    context, UnrecordedDepartures.Count, plan.Count, removed, held, notInWorld, failed,
                    landingUT.ToString("F1", CultureInfo.InvariantCulture)));
            return removed + held;
        }

        private static int ApplyUnrecordedDepartureHolds(
            List<ProtoVessel> protoVessels, List<ReFlyHoldEntry> entries, bool liveWorld, string context)
        {
            if (entries.Count == 0)
                return 0;
            if (liveWorld)
            {
                var flight = ParsekFlight.Instance;
                if (object.ReferenceEquals(null, flight))
                {
                    ParsekLog.Warn(UnrecordedWorldVessels.Tag,
                        "Restored-world unrecorded departures (" + context + "): no flight to hold "
                        + entries.Count + " vessel(s) in; they stay");
                    return 0;
                }
                List<ReFlyHoldEntry> heldLive = flight.HoldReFlyInvokeVessels(entries, out int _, out int _);
                ReFlySessionMarker marker = Instance?.ActiveReFlySessionMarker;
                if (marker != null)
                {
                    if (marker.InvokeHolds == null)
                        marker.InvokeHolds = new List<ReFlyHoldEntry>();
                    marker.InvokeHolds.AddRange(heldLive);
                }
                return heldLive.Count;
            }
            List<RewindVesselHold.Hold> held = HoldWorldVessels(
                protoVessels, entries, "unrecorded-departure " + context, out int _, out int _);
            RewindVesselHold.AddHolds(held, "unrecorded-departure " + context);
            return held.Count;
        }

        private static int ApplyUnrecordedCopies(
            FlightState flightState, double landingUT, ICollection<uint> excludedPids,
            Func<uint, string, bool> isRecorded, bool liveWorld, string context)
        {
            if (!PreRewindWorldCapture.TryGetVessels(out IReadOnlyList<CapturedWorldVessel> captured))
            {
                ParsekLog.Info(UnrecordedWorldVessels.Tag,
                    "Restored-world unrecorded vessels (" + context + "): no pre-rewind vessel capture; nothing copied");
                return 0;
            }
            List<ProtoVessel> protoVessels = flightState.protoVessels;
            List<(uint pid, string guid, IList<string> crew)> worldCrew = ReadVesselCrews(protoVessels);
            var aboard = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < worldCrew.Count; i++)
                for (int k = 0; worldCrew[i].crew != null && k < worldCrew[i].crew.Count; k++)
                    aboard.Add(worldCrew[i].crew[k]);
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            UnrecordedWorldVessels.CopyPlan plan = UnrecordedWorldVessels.ResolveCopyPlan(
                captured, CollectSurvivingVesselIdentities(protoVessels), landingUT, isRecorded, excludedPids,
                name => ReadCrewFact(roster, name, aboard.Contains(name), landingUT),
                name => PreRewindWorldCapture.TryGetVesselKerbal(name, out ConfigNode _),
                context);
            int copied = 0, failed = 0;
            for (int i = 0; i < plan.Decisions.Count; i++)
            {
                UnrecordedWorldVessels.CopyDecision d = plan.Decisions[i];
                if (d.Verdict != UnrecordedWorldVessels.CopyVerdict.BringBack)
                    continue;
                if (CopyUnrecordedVessel(d, roster, flightState, liveWorld, context))
                    copied++;
                else
                    failed++;
            }
            ParsekLog.Info(UnrecordedWorldVessels.Tag, FormatCopySummary(plan, copied, failed, landingUT, context));
            return copied;
        }

        internal static string FormatCopySummary(
            UnrecordedWorldVessels.CopyPlan plan, int copied, int failed, double landingUT, string context)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Restored-world unrecorded vessels ({0}): captured={1} copied={2} copyFailed={3} inSave={4} " +
                "recorded={5} afterLanding={6} unknownCreation={7} untrackedSpaceObject={8} debris={9} flag={10} " +
                "ghost={11} noIdentity={12} excluded={13} pidInUse={14} evaKerbalElsewhere={15} landingUT={16}",
                context, plan.Captured, copied, failed,
                plan.Count(UnrecordedWorldVessels.CopyVerdict.InSave),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.Recorded),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.AfterLanding),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.UnknownCreation),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.UntrackedSpaceObject),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.Debris),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.Flag),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.Ghost),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.NoIdentity),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.Excluded),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.PidInUse),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.EvaKerbalElsewhere),
                landingUT.ToString("F1", CultureInfo.InvariantCulture));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static UnrecordedWorldVessels.CrewFact ReadCrewFact(
            KerbalRoster roster, string name, bool aboardRestored, double landingUT)
        {
            ProtoCrewMember pcm = roster != null && !string.IsNullOrEmpty(name) ? roster[name] : null;
            bool reserved = pcm != null && (LedgerOrchestrator.Kerbals?.IsReservedAt(name, landingUT) ?? false);
            return UnrecordedWorldVessels.ClassifyCrewFact(
                pcm != null, pcm != null ? pcm.type.ToString() : null,
                pcm != null ? pcm.rosterStatus.ToString() : null, aboardRestored, reserved);
        }

        /// <summary>
        /// Copies one decided vessel into the restored world: the kerbals the plan adds are
        /// made from the pre-rewind roster's copy of them, the ones it strips are taken out of
        /// the copy, the rest are seated (Assigned). Returns true when the vessel is in the world.
        /// </summary>
        private static bool CopyUnrecordedVessel(
            UnrecordedWorldVessels.CopyDecision d, KerbalRoster roster, FlightState flightState,
            bool liveWorld, string context)
        {
            CapturedWorldVessel v = d.Vessel;
            try
            {
                for (int i = 0; i < d.CreatedCrew.Count; i++)
                    CreateKerbalFromCapture(roster, d.CreatedCrew[i], context);
                ConfigNode node = v.Node.CreateCopy();
                var strip = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < d.StrippedCrew.Count; i++)
                    strip.Add(d.StrippedCrew[i].Key);
                if (strip.Count > 0)
                    VesselSnapshotOps.RemoveSpecificCrewFromSnapshot(node, strip);
                SeatCopiedCrew(roster, v.Crew, strip);
                if (liveWorld)
                    return VesselSpawner.RespawnVessel(node, strip, preserveIdentity: true) != 0u;
                var pv = new ProtoVessel(node, HighLogic.CurrentGame);
                flightState.protoVessels.Add(pv);
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(UnrecordedWorldVessels.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Restored-world unrecorded vessel ({0}): copying pid={1} ('{2}') threw {3}: {4}; not copied",
                    context, v.Pid, v.Name ?? "", ex.GetType().Name, ex.Message));
                return false;
            }
        }

        private static void SeatCopiedCrew(KerbalRoster roster, List<string> crew, HashSet<string> stripped)
        {
            if (roster == null)
                return;
            for (int i = 0; i < crew.Count; i++)
            {
                if (stripped.Contains(crew[i]))
                    continue;
                ProtoCrewMember pcm = roster[crew[i]];
                if (pcm != null && pcm.rosterStatus != ProtoCrewMember.RosterStatus.Assigned)
                    pcm.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
            }
        }

        private static void CreateKerbalFromCapture(KerbalRoster roster, string name, string context)
        {
            if (roster == null || !PreRewindWorldCapture.TryGetVesselKerbal(name, out ConfigNode captured))
                return;
            ProtoCrewMember.KerbalType type = ProtoCrewMember.KerbalType.Crew;
            string rawType = captured.GetValue("type");
            if (!string.IsNullOrEmpty(rawType))
            {
                try { type = (ProtoCrewMember.KerbalType)Enum.Parse(typeof(ProtoCrewMember.KerbalType), rawType); }
                catch (ArgumentException) { type = ProtoCrewMember.KerbalType.Crew; }
            }
            Game.Modes mode = HighLogic.CurrentGame != null ? HighLogic.CurrentGame.Mode : Game.Modes.CAREER;
            var pcm = new ProtoCrewMember(mode, captured.CreateCopy(), type);
            pcm.type = type;
            pcm.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
            pcm.seatIdx = -1;
            bool added = roster.AddCrewMember(pcm);
            ParsekLog.Info(UnrecordedWorldVessels.Tag, string.Format(CultureInfo.InvariantCulture,
                "Restored-world unrecorded vessel ({0}): kerbal '{1}' ({2}) added from the pre-rewind roster: {3}",
                context, name, type, added ? "added" : "refused by the roster"));
        }
    }
}
