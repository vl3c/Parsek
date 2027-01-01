using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The live shell of the science data tracker (owner rulings 2026-11-29): reads where each
    /// loaded vessel keeps its science data and writes each change to what a vessel or kerbal
    /// holds onto the tree recording of that vessel (<see cref="Recording.ScienceDataMoves"/>),
    /// for the vessel Log; a subject that only changes part on one vessel writes nothing. It reads holdings instead of hooking each stock path, because almost no
    /// data move fires a GameEvent and mods (For Science!) move data through the same stock
    /// containers. Cost: one pass over the loaded vessels' part modules about once a second
    /// (and on the frame after a science, EVA, board, part-die or vessel-modified event)
    /// computing a count signature; only a changed signature reads the data and diffs it
    /// (<see cref="ScienceHoldings"/>). No ledger, payout, game action or KSP state is touched;
    /// besides the Log only the no-op check of a visit reads the moves
    /// (<see cref="SwitchSegmentNoOpClassifier"/>).
    ///
    /// Lives in Controllers rather than Recording: its vessel GameEvent handlers call the
    /// ghost / drone guard directly (the far-watch handler gate), and a Recording type naming
    /// <c>GhostMapPresence</c> would add a backward layer pair.
    /// </summary>
    internal sealed class ScienceHoldingsTracker
    {
        internal const string Tag = "ScienceData";

        /// <summary>Real seconds between signature checks with nothing reported.</summary>
        internal const float CheckIntervalSeconds = 1.0f;

        /// <summary>Real seconds a part death, run or finished send stays usable for the diff.</summary>
        internal const float EventKeepSeconds = 10.0f;

        /// <summary>Real seconds a diff waits for a tree vessel that has no open recording yet
        /// (the board / dock / split hand-over), before it writes with that side skipped.</summary>
        internal const float MaxPostponeSeconds = 5.0f;

        private ScienceHoldingsSnapshot last;
        private long lastSignature;
        private string lastTreeId;
        private float nextCheckAt;
        private bool checkRequested;
        private int requestFrame = -1;
        private float postponedSince = -1f;
        private readonly List<SciencePendingSend> pending = new List<SciencePendingSend>();
        private readonly List<ScienceUnsettled> unsettled = new List<ScienceUnsettled>();
        private readonly Dictionary<uint, float> died = new Dictionary<uint, float>();
        private readonly List<KeyValuePair<KeyValuePair<uint, string>, float>> runs =
            new List<KeyValuePair<KeyValuePair<uint, string>, float>>();
        private readonly List<KeyValuePair<string, float>> sent = new List<KeyValuePair<string, float>>();
        private readonly HashSet<string> capWarned = new HashSet<string>(StringComparer.Ordinal);
        private FieldInfo transmissionQueueField;
        private bool transmissionQueueFieldResolved;
        private bool subscribed;
        private int checks, diffs;

        // ------------------------------------------------------------------
        // Pure decisions
        // ------------------------------------------------------------------

        /// <summary>A check runs on the frame after a reported event, or when the interval passed.</summary>
        internal static bool ShouldCheck(bool requested, int requestFrame, int frame, float now, float nextCheckAt)
        {
            if (requested && frame > requestFrame) return true;
            return now >= nextCheckAt;
        }

        /// <summary>
        /// The tree recording a vessel's moves go on: the active recording while the recorder
        /// records that vessel, else the vessel's background recording, else null (not recorded).
        /// </summary>
        internal static string ResolveRecordingId(RecordingTree tree, bool recorderRecording,
            uint recorderVesselPid, uint vesselPid)
        {
            if (tree?.Recordings == null) return null;
            if (recorderRecording && recorderVesselPid == vesselPid
                && !string.IsNullOrEmpty(tree.ActiveRecordingId)
                && tree.Recordings.ContainsKey(tree.ActiveRecordingId))
                return tree.ActiveRecordingId;
            if (tree.BackgroundMap != null && tree.BackgroundMap.TryGetValue(vesselPid, out string id)
                && id != null && tree.Recordings.ContainsKey(id))
                return id;
            return null;
        }

        /// <summary>
        /// True when the diff should wait for the tree to open a recording: a holder whose data
        /// changed sits on a vessel the tree records but that has no open recording right now
        /// (a board or dock merge between its two frames), or a split just carried a holder
        /// with data from a recorded vessel onto a new vessel that has no recording yet (the
        /// split branch is created a frame or more later). The tick bounds the wait.
        /// </summary>
        internal static bool HasUnboundTreeHolder(ScienceHoldingsSnapshot prev, ScienceHoldingsSnapshot cur,
            ICollection<uint> recordedVesselPids)
        {
            if (prev == null || cur == null) return false;
            if (HasUnboundSplitCarry(prev, cur)) return true;
            if (recordedVesselPids == null || recordedVesselPids.Count == 0)
                return false;
            var before = new Dictionary<long, ScienceHolderState>();
            foreach (ScienceHolderState h in prev.Holders)
                if (h != null) before[ScienceHoldings.HolderKey(h.FlightId, h.ModuleIndex)] = h;
            foreach (ScienceHolderState h in cur.Holders)
            {
                if (h == null || h.RecordingId != null || !recordedVesselPids.Contains(h.VesselPid)) continue;
                bool changed = !before.TryGetValue(ScienceHoldings.HolderKey(h.FlightId, h.ModuleIndex),
                        out ScienceHolderState was)
                    ? h.Subjects.Count > 0
                    : ScienceHoldings.MultisetMinus(h.Subjects, was.Subjects).Count > 0
                      || ScienceHoldings.MultisetMinus(was.Subjects, h.Subjects).Count > 0;
                if (changed) return true;
            }
            return false;
        }

        private static bool HasUnboundSplitCarry(ScienceHoldingsSnapshot prev, ScienceHoldingsSnapshot cur)
        {
            var before = new Dictionary<long, ScienceHolderState>();
            foreach (ScienceHolderState h in prev.Holders)
                if (h != null) before[ScienceHoldings.HolderKey(h.FlightId, h.ModuleIndex)] = h;
            foreach (ScienceHolderState h in cur.Holders)
            {
                if (h == null || h.RecordingId != null || h.Subjects == null || h.Subjects.Count == 0) continue;
                if (!before.TryGetValue(ScienceHoldings.HolderKey(h.FlightId, h.ModuleIndex),
                        out ScienceHolderState was))
                    continue;
                if (was.RecordingId == null || was.VesselPid == h.VesselPid) continue;
                if (prev.VesselPids != null && prev.VesselPids.Contains(h.VesselPid)) continue;
                return true;
            }
            return false;
        }

        /// <summary>One Info line per written move.</summary>
        internal static string FormatMoveLog(string recordingId, ScienceDataMove m)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Data move: rec={0} side={1} cause={2} subject='{3}' part='{4}' pid={5} midx={6}{7} " +
                "other='{8}'{9}{10}{11} ut={12:F2}",
                recordingId ?? "(none)", m.Side, m.Cause, m.SubjectId, m.PartName ?? "", m.PartPersistentId,
                m.ModuleIndex, m.HolderKerbal != null ? " kerbal='" + m.HolderKerbal + "'" : "",
                m.CounterpartPartName ?? "",
                m.CounterpartKerbal != null ? " otherKerbal='" + m.CounterpartKerbal + "'" : "",
                m.CounterpartVesselName != null ? " otherVessel='" + m.CounterpartVesselName + "'" : "",
                m.CounterpartRecordingId != null ? " otherRec=" + m.CounterpartRecordingId : "",
                m.UT);
        }

        internal static string FormatDiffSummary(ScienceHoldingsDiffResult r, int holders, int written)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Holdings diff: holders={0} moves={1} written={2} moved={3} transmitted={4} lab={5} " +
                "lost={6} discarded={7} duplicates={8} returned={9} runInto={10} appeared={11} runs={12} " +
                "wentWith={13} withinVessel={14} splitUnrecorded={15} skippedSides={16} vanishedHolders={17} " +
                "vanishedUnpaired={18} newHolders={19} unsettled={20} unsettledTimeouts={21} newHolderTimeouts={22}",
                holders, r.MoveCount, written, r.Moved, r.Transmitted, r.Processed, r.Lost, r.Discarded,
                r.Duplicates, r.Returned, r.RunsInto, r.Appeared, r.Runs, r.WentWithPart, r.WithinVessel,
                r.SplitUnrecorded, r.SkippedSides, r.VanishedHolders, r.VanishedUnpaired, r.NewHolders,
                r.Unsettled, r.UnsettledTimeouts, r.NewHolderTimeouts);
        }

        /// <summary>Writes each move onto its tree recording; returns how many were written.</summary>
        internal int ApplyWrites(RecordingTree tree, ScienceHoldingsDiffResult result)
        {
            int written = 0;
            if (tree?.Recordings == null || result == null) return 0;
            foreach (ScienceDataMoveWrite w in result.Writes)
            {
                if (w.RecordingId == null || !tree.Recordings.TryGetValue(w.RecordingId, out Recording rec)
                    || rec == null)
                {
                    ParsekLog.Verbose(Tag, $"Data move not written: recording '{w.RecordingId ?? "(none)"}' not in the tree");
                    continue;
                }
                if (!ScienceDataMoveList.TryInsertByUT(ref rec.ScienceDataMoves, w.Move))
                {
                    if (capWarned.Add(w.RecordingId))
                        ParsekLog.Warn(Tag,
                            $"Move cap reached: rec={w.RecordingId} holds " +
                            $"{ScienceDataMoveList.MaxMovesPerRecording.ToString(CultureInfo.InvariantCulture)} " +
                            "move(s); later ones are not recorded");
                    continue;
                }
                written++;
                ParsekLog.Info(Tag, FormatMoveLog(w.RecordingId, w.Move));
            }
            return written;
        }

        // ------------------------------------------------------------------
        // Events
        // ------------------------------------------------------------------

        internal void Subscribe()
        {
            if (subscribed) return;
            GameEvents.OnExperimentDeployed.Add(OnExperimentDeployed);
            GameEvents.OnExperimentStored.Add(OnExperimentStored);
            GameEvents.OnTriggeredDataTransmission.Add(OnTriggeredDataTransmission);
            GameEvents.onVesselWasModified.Add(OnVesselWasModified);
            GameEvents.onCrewOnEva.Add(OnCrewOnEva);
            GameEvents.onCrewBoardVessel.Add(OnCrewBoardVessel);
            GameEvents.onPartDie.Add(OnPartDie);
            subscribed = true;
            ParsekLog.Verbose(Tag, "Subscribed to science, EVA, board, part-die and vessel-modified events");
        }

        internal void Unsubscribe()
        {
            if (!subscribed) return;
            GameEvents.OnExperimentDeployed.Remove(OnExperimentDeployed);
            GameEvents.OnExperimentStored.Remove(OnExperimentStored);
            GameEvents.OnTriggeredDataTransmission.Remove(OnTriggeredDataTransmission);
            GameEvents.onVesselWasModified.Remove(OnVesselWasModified);
            GameEvents.onCrewOnEva.Remove(OnCrewOnEva);
            GameEvents.onCrewBoardVessel.Remove(OnCrewBoardVessel);
            GameEvents.onPartDie.Remove(OnPartDie);
            subscribed = false;
            ParsekLog.Verbose(Tag, $"Unsubscribed (checks={checks} diffs={diffs})");
        }

        private void RequestCheck()
        {
            checkRequested = true;
            requestFrame = ReadFrameCountCore();
        }

        private void OnExperimentDeployed(ScienceData data)
        {
            if (data == null) return;
            runs.Add(new KeyValuePair<KeyValuePair<uint, string>, float>(
                new KeyValuePair<uint, string>(data.container, data.subjectID), ReadRealtimeCore()));
            RequestCheck();
        }

        private void OnExperimentStored(ScienceData data) => RequestCheck();

        private void OnTriggeredDataTransmission(ScienceData data, Vessel origin, bool aborted)
        {
            if (data != null && !aborted)
                sent.Add(new KeyValuePair<string, float>(data.subjectID, ReadRealtimeCore()));
            RequestCheck();
        }

        private void OnVesselWasModified(Vessel v)
        {
            if (v == null || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)) return;
            RequestCheck();
        }

        private void OnCrewOnEva(GameEvents.FromToAction<Part, Part> action)
        {
            Vessel v = action.to?.vessel;
            if (v != null && GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)) return;
            RequestCheck();
        }

        private void OnCrewBoardVessel(GameEvents.FromToAction<Part, Part> action)
        {
            Vessel v = action.to?.vessel;
            if (v != null && GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)) return;
            RequestCheck();
        }

        private void OnPartDie(Part p)
        {
            if (p == null) return;
            if (p.vessel != null && GhostMapPresence.IsGhostOrDroneVessel(p.vessel.persistentId)) return;
            died[p.flightID] = ReadRealtimeCore();
            RequestCheck();
        }

        // ------------------------------------------------------------------
        // The tick
        // ------------------------------------------------------------------

        /// <summary>
        /// Called once per flight Update. Never throws: a mod's container that throws from
        /// GetScienceCount / GetData must not skip the rest of the flight Update (input,
        /// playback); the failure is logged rate-limited and the check is dropped.
        /// </summary>
        internal void Tick(RecordingTree tree, FlightRecorder recorder, float now, int frame)
        {
            try
            {
                TickCore(tree, recorder, now, frame);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "tick-failed:" + ex.GetType().Name,
                    "Science data check failed and was skipped: " + ex.GetType().Name + ": " + ex.Message, 30.0);
            }
        }

        /// <summary>
        /// Checks at once, whatever the interval: the visit of the flown ship is about to be judged
        /// (<see cref="ParsekFlightSwitchContinuation"/>), and a kerbal's Take Data fires no event, so
        /// the last second could still miss from the recording. A change that a check has to wait out
        /// (stock empties a rerunnable experiment late) stays open.
        /// </summary>
        internal void CheckBeforeTheVisitIsJudged(RecordingTree tree, FlightRecorder recorder)
        {
            int frame = ReadFrameCountCore();
            checkRequested = true;
            requestFrame = frame - 1;
            Tick(tree, recorder, ReadRealtimeCore(), frame);
        }

        private void TickCore(RecordingTree tree, FlightRecorder recorder, float now, int frame)
        {
            if (tree == null)
            {
                if (last != null) Reset("no active tree");
                return;
            }
            if (!string.Equals(tree.Id, lastTreeId, StringComparison.Ordinal))
            {
                Reset("tree changed to " + (tree.Id ?? "(no id)"));
                lastTreeId = tree.Id;
            }
            if (!ShouldCheck(checkRequested, requestFrame, frame, now, nextCheckAt)) return;
            checkRequested = false;
            nextCheckAt = now + CheckIntervalSeconds;
            checks++;
            PruneEvents(now);

            bool recording = recorder != null && recorder.IsRecording;
            uint recordedPid = recorder != null ? recorder.RecordingVesselId : 0u;
            // A carried gain re-diffs every check (until its holder lets go or it times out),
            // even when nothing changed.
            bool forced = unsettled.Count > 0;
            if (last != null && !forced)
            {
                ReadHoldings(tree, recording, recordedPid, false, out long quick);
                if (quick == lastSignature)
                {
                    postponedSince = -1f;
                    return;
                }
            }
            ScienceHoldingsSnapshot cur = ReadHoldings(tree, recording, recordedPid, true, out long signature);
            if (last == null)
            {
                last = cur;
                lastSignature = signature;
                ParsekLog.Verbose(Tag, $"Baseline: tree={tree.Id} holders={cur.Holders.Count} " +
                    $"labs={cur.Labs.Count} transmitters={cur.Transmitters.Count}");
                return;
            }
            if (signature == lastSignature && !forced)
            {
                postponedSince = -1f;
                return;
            }

            if (HasUnboundTreeHolder(last, cur, tree.RecordedVesselPids)
                && (postponedSince < 0f || now - postponedSince < MaxPostponeSeconds))
            {
                if (postponedSince < 0f) postponedSince = now;
                checkRequested = true;
                requestFrame = frame;
                ParsekLog.VerboseRateLimited(Tag, "postpone",
                    "Holdings diff postponed: a changed holder's tree vessel has no open recording yet", 1.0);
                return;
            }
            postponedSince = -1f;
            RunDiff(tree, cur, signature);
        }

        private void RunDiff(RecordingTree tree, ScienceHoldingsSnapshot cur, long signature)
        {
            diffs++;
            ScienceHoldingsEvents events = BuildEvents();
            ScienceHoldingsDiffResult result = ScienceHoldings.Diff(last, cur, events, pending, ReadUTCore(),
                unsettled);
            ConsumeRuns(events);
            int written = ApplyWrites(tree, result);
            ParsekLog.Verbose(Tag, FormatDiffSummary(result, cur.Holders.Count, written));
            last = ScienceHoldings.WithoutUnsettled(cur, unsettled);
            lastSignature = signature;
        }

        private void Reset(string reason)
        {
            ParsekLog.Verbose(Tag, $"Tracker reset ({reason}): checks={checks} diffs={diffs}");
            last = null;
            lastSignature = 0;
            pending.Clear();
            unsettled.Clear();
            postponedSince = -1f;
            capWarned.Clear();
        }

        private void PruneEvents(float now)
        {
            var stale = new List<uint>();
            foreach (KeyValuePair<uint, float> kv in died)
                if (now - kv.Value > EventKeepSeconds) stale.Add(kv.Key);
            foreach (uint id in stale) died.Remove(id);
            runs.RemoveAll(r => now - r.Value > EventKeepSeconds);
            sent.RemoveAll(s => now - s.Value > EventKeepSeconds);
        }

        private ScienceHoldingsEvents BuildEvents()
        {
            var events = new ScienceHoldingsEvents();
            foreach (uint id in died.Keys) events.DiedFlightIds.Add(id);
            foreach (KeyValuePair<KeyValuePair<uint, string>, float> r in runs) events.Runs.Add(r.Key);
            foreach (KeyValuePair<string, float> s in sent) events.SentSubjects.Add(s.Key);
            return events;
        }

        // Drops the stored runs the diff matched (it removed them from its copy).
        private void ConsumeRuns(ScienceHoldingsEvents events)
        {
            var left = new List<KeyValuePair<uint, string>>(events.Runs);
            runs.RemoveAll(r =>
            {
                int i = left.FindIndex(x => x.Key == r.Key.Key
                                            && string.Equals(x.Value, r.Key.Value, StringComparison.Ordinal));
                if (i < 0) return true;
                left.RemoveAt(i);
                return false;
            });
        }

        // ------------------------------------------------------------------
        // Live reads
        // ------------------------------------------------------------------

        // One pass over the loaded vessels' part modules. Counts only (stock's
        // GetScienceCount, the lab and queue list counts) when `full` is false; with `full` the
        // subject ids too, for the diff.
        private ScienceHoldingsSnapshot ReadHoldings(RecordingTree tree, bool recording, uint recordedPid,
            bool full, out long signature)
        {
            var snapshot = full ? new ScienceHoldingsSnapshot() : null;
            var counts = new SignatureCounts();
            List<Vessel> loaded = ReadLoadedVesselsCore();
            for (int vi = 0; vi < loaded.Count; vi++)
            {
                Vessel v = loaded[vi];
                if (v == null || v.parts == null || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                    continue;
                snapshot?.VesselPids.Add(v.persistentId);
                var owner = new HolderOwner
                {
                    Vessel = v,
                    RecordingId = ResolveRecordingId(tree, recording, recordedPid, v.persistentId),
                    Kerbal = full && v.isEVA ? ReadEvaKerbalName(v) : null
                };
                for (int pi = 0; pi < v.parts.Count; pi++)
                    ReadPart(owner, v.parts[pi], snapshot, counts);
            }
            signature = ScienceHoldings.Signature(counts.Holders, counts.Labs, counts.Transmitters);
            return snapshot;
        }

        private sealed class SignatureCounts
        {
            internal readonly List<ScienceHolderCount> Holders = new List<ScienceHolderCount>();
            internal readonly List<KeyValuePair<uint, int>> Labs = new List<KeyValuePair<uint, int>>();
            internal readonly List<KeyValuePair<uint, int>> Transmitters = new List<KeyValuePair<uint, int>>();
        }

        private struct HolderOwner
        {
            internal Vessel Vessel;
            internal string RecordingId;
            internal string Kerbal;
        }

        private void ReadPart(HolderOwner owner, Part p, ScienceHoldingsSnapshot snapshot, SignatureCounts counts)
        {
            if (p == null || p.Modules == null) return;
            for (int mi = 0; mi < p.Modules.Count; mi++)
            {
                PartModule module = p.Modules[mi];
                if (module is ModuleScienceLab lab)
                {
                    counts.Labs.Add(new KeyValuePair<uint, int>(p.flightID, lab.ExperimentData?.Count ?? 0));
                    if (snapshot != null) snapshot.Labs.Add(ReadLab(owner, p, lab));
                    continue;
                }
                if (module is ModuleDataTransmitter tx)
                {
                    List<ScienceData> queue = ReadQueue(tx);
                    bool busy = tx.IsBusy();
                    counts.Transmitters.Add(new KeyValuePair<uint, int>(
                        p.flightID, (queue?.Count ?? 0) * 2 + (busy ? 1 : 0)));
                    if (snapshot != null) snapshot.Transmitters.Add(ReadTransmitter(owner, p, queue, busy));
                }
                if (!(module is IScienceDataContainer container)) continue;
                counts.Holders.Add(new ScienceHolderCount
                {
                    Key = ScienceHoldings.HolderKey(p.flightID, mi),
                    VesselPid = owner.Vessel.persistentId,
                    Count = container.GetScienceCount()
                });
                if (snapshot != null) snapshot.Holders.Add(ReadHolder(owner, p, mi, module, container));
            }
        }

        private static ScienceHolderState ReadHolder(HolderOwner owner, Part p, int moduleIndex,
            PartModule module, IScienceDataContainer container)
        {
            var holder = new ScienceHolderState
            {
                FlightId = p.flightID, ModuleIndex = moduleIndex, PartPersistentId = p.persistentId,
                PartName = p.partInfo?.name, VesselPid = owner.Vessel.persistentId,
                VesselName = owner.Vessel.vesselName, RecordingId = owner.RecordingId, KerbalName = owner.Kerbal,
                ExperimentId = (module as ModuleScienceExperiment)?.experimentID
            };
            ScienceData[] data = container.GetData();
            if (data != null)
                for (int d = 0; d < data.Length; d++)
                    if (data[d] != null && !string.IsNullOrEmpty(data[d].subjectID))
                        holder.Subjects.Add(data[d].subjectID);
            return holder;
        }

        private static ScienceLabState ReadLab(HolderOwner owner, Part p, ModuleScienceLab lab)
        {
            return new ScienceLabState
            {
                FlightId = p.flightID, PartPersistentId = p.persistentId, PartName = p.partInfo?.name,
                VesselPid = owner.Vessel.persistentId, VesselName = owner.Vessel.vesselName,
                RecordingId = owner.RecordingId,
                Processed = lab.ExperimentData != null ? new List<string>(lab.ExperimentData) : new List<string>()
            };
        }

        private static ScienceTransmitterState ReadTransmitter(HolderOwner owner, Part p,
            List<ScienceData> queue, bool busy)
        {
            var state = new ScienceTransmitterState
            {
                FlightId = p.flightID, PartPersistentId = p.persistentId, PartName = p.partInfo?.name,
                VesselPid = owner.Vessel.persistentId, VesselName = owner.Vessel.vesselName,
                RecordingId = owner.RecordingId, Busy = busy
            };
            if (queue != null)
                for (int i = 0; i < queue.Count; i++)
                    if (queue[i] != null && !string.IsNullOrEmpty(queue[i].subjectID))
                        state.Queued.Add(queue[i].subjectID);
            return state;
        }

        // ModuleDataTransmitter.transmissionQueue is protected; read through a cached FieldInfo
        // (logged once when a KSP version lacks it; every queue then reads empty).
        private List<ScienceData> ReadQueue(ModuleDataTransmitter tx)
        {
            if (!transmissionQueueFieldResolved)
            {
                transmissionQueueFieldResolved = true;
                transmissionQueueField = typeof(ModuleDataTransmitter).GetField("transmissionQueue",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (transmissionQueueField == null)
                    ParsekLog.Warn(Tag, "ModuleDataTransmitter.transmissionQueue not found: data being sent " +
                        "is classified from the transmitter's busy state only");
            }
            return transmissionQueueField?.GetValue(tx) as List<ScienceData>;
        }

        private static string ReadEvaKerbalName(Vessel v)
        {
            List<ProtoCrewMember> crew = v.GetVesselCrew();
            if (crew != null && crew.Count > 0 && crew[0] != null && !string.IsNullOrEmpty(crew[0].name))
                return crew[0].name;
            return v.vesselName;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<Vessel> ReadLoadedVesselsCore()
            => FlightGlobals.VesselsLoaded ?? new List<Vessel>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadUTCore() => Planetarium.GetUniversalTime();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadFrameCountCore() => UnityEngine.Time.frameCount;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadRealtimeCore() => UnityEngine.Time.realtimeSinceStartup;
    }
}
