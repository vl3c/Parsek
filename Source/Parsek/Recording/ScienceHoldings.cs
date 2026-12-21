using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// One science data holder at one check: a part module implementing stock's
    /// <c>IScienceDataContainer</c> (an experiment, a pod or storage unit, an EVA kerbal), keyed
    /// by the part's flightID and the module index, with the subject ids it holds.
    /// </summary>
    internal sealed class ScienceHolderState
    {
        internal uint FlightId;
        internal int ModuleIndex;
        internal uint PartPersistentId;
        internal string PartName;
        internal uint VesselPid;
        internal string VesselName;
        /// <summary>The tree recording of the holder's vessel; null when the tree does not record it.</summary>
        internal string RecordingId;
        /// <summary>The kerbal's name when the holder is a kerbal on EVA.</summary>
        internal string KerbalName;
        /// <summary>The experiment id when the holder is a science experiment module; else null.</summary>
        internal string ExperimentId;
        internal List<string> Subjects = new List<string>();

        internal ScienceHolderState CloneState()
        {
            var c = (ScienceHolderState)MemberwiseClone();
            c.Subjects = Subjects != null ? new List<string>(Subjects) : new List<string>();
            return c;
        }
    }

    /// <summary>A science lab and the subject ids it has processed (<c>ModuleScienceLab.ExperimentData</c>).</summary>
    internal sealed class ScienceLabState
    {
        internal uint FlightId;
        internal uint PartPersistentId;
        internal string PartName;
        internal uint VesselPid;
        internal string VesselName;
        internal string RecordingId;
        internal List<string> Processed = new List<string>();

        internal ScienceLabState CloneState()
        {
            var c = (ScienceLabState)MemberwiseClone();
            c.Processed = Processed != null ? new List<string>(Processed) : new List<string>();
            return c;
        }
    }

    /// <summary>A data transmitter: whether it is sending and the subject ids waiting in its queue.</summary>
    internal sealed class ScienceTransmitterState
    {
        internal uint FlightId;
        internal uint PartPersistentId;
        internal string PartName;
        internal uint VesselPid;
        internal string VesselName;
        internal string RecordingId;
        internal bool Busy;
        internal List<string> Queued = new List<string>();
    }

    /// <summary>Every holder, lab and transmitter of the loaded vessels at one check.</summary>
    internal sealed class ScienceHoldingsSnapshot
    {
        internal List<ScienceHolderState> Holders = new List<ScienceHolderState>();
        internal List<ScienceLabState> Labs = new List<ScienceLabState>();
        internal List<ScienceTransmitterState> Transmitters = new List<ScienceTransmitterState>();
        /// <summary>The persistentIds of every loaded vessel read (a split's new vessel is not in
        /// the earlier snapshot's set; a dock partner is).</summary>
        internal HashSet<uint> VesselPids = new HashSet<uint>();
    }

    /// <summary>One holder's entry of the change signature: its key, its vessel and how many
    /// subjects it holds (stock's <c>GetScienceCount</c>).</summary>
    internal struct ScienceHolderCount
    {
        internal long Key;
        internal uint VesselPid;
        internal int Count;
    }

    /// <summary>What stock said happened since the last check.</summary>
    internal sealed class ScienceHoldingsEvents
    {
        /// <summary>flightIDs of parts stock reported destroyed (<c>onPartDie</c>).</summary>
        internal HashSet<uint> DiedFlightIds = new HashSet<uint>();
        /// <summary>(part flightID, subject id) of each experiment run (<c>OnExperimentDeployed</c>);
        /// a matched run is removed by the diff.</summary>
        internal List<KeyValuePair<uint, string>> Runs = new List<KeyValuePair<uint, string>>();
        /// <summary>Subject ids a transmitter finished sending (<c>OnTriggeredDataTransmission</c>, not aborted).</summary>
        internal List<string> SentSubjects = new List<string>();
    }

    internal enum ScienceUnsettledKind
    {
        Holder = 0,
        Lab = 1
    }

    /// <summary>
    /// A gain a diff carried to the next one: a holder (or lab) gained a subject that another
    /// holder which held it before still keeps.
    /// </summary>
    internal sealed class ScienceUnsettled
    {
        internal ScienceUnsettledKind Kind;
        /// <summary>The holder key (<see cref="ScienceHoldings.HolderKey"/>) or the lab's flightID.</summary>
        internal long Key;
        internal string Subject;
        /// <summary>The UT of the check that first saw the gain; its record carries it.</summary>
        internal double FirstUT;
        /// <summary>Diffs it was carried so far.</summary>
        internal int Checks;
        internal bool FromNewHolder;
    }

    /// <summary>A subject that left into a transmitter and may still come back if the send aborts.</summary>
    internal sealed class SciencePendingSend
    {
        internal string SubjectId;
        internal uint VesselPid;
        internal string TransmitterPartName;
    }

    /// <summary>One move record to write onto one tree recording.</summary>
    internal struct ScienceDataMoveWrite
    {
        internal string RecordingId;
        internal ScienceDataMove Move;
    }

    /// <summary>The outcome of one diff: the records to write and the per-cause counts.</summary>
    internal sealed class ScienceHoldingsDiffResult
    {
        internal readonly List<ScienceDataMoveWrite> Writes = new List<ScienceDataMoveWrite>();
        internal int Moved, Transmitted, Processed, Lost, Discarded, Returned, Appeared, RunsInto, WentWithPart;
        internal int Duplicates, Runs, SkippedSides, VanishedHolders, NewHolders, VanishedUnpaired;
        /// <summary>Subjects that only changed part on one vessel (no record).</summary>
        internal int WithinVessel;
        /// <summary>Holders with data a split carried onto a vessel the tree does not record (no record).</summary>
        internal int SplitUnrecorded;
        /// <summary>Gains carried to the next diff (the old holder still keeps the subject).</summary>
        internal int Unsettled;
        /// <summary>Carried gains classified as they stand after MaxUnsettledChecks diffs.</summary>
        internal int UnsettledTimeouts;
        /// <summary>Carried gains of a holder that had just appeared, dropped at the timeout.</summary>
        internal int NewHolderTimeouts;

        internal int MoveCount => Moved + Transmitted + Processed + Lost + Discarded + Returned + Appeared + RunsInto
                                  + WentWithPart;
    }

    /// <summary>
    /// The pure core of the science data tracker: a cheap change signature and the diff of
    /// two holdings snapshots into what a VESSEL or KERBAL holds (owner ruling 2026-11-29: the
    /// state that matters is the vessel's, not which of its parts keeps a subject). Only these
    /// are recorded, naming the part at each end: a subject crossing from one vessel or kerbal
    /// to another (EVA take, board, store from a kerbal, a transfer between ships); a subject
    /// leaving the world (lost with its part, sent, processed in a lab, a repeat thrown away
    /// because another holder keeps a copy, discarded); a subject appearing (back from an
    /// aborted send, put straight into a holder by a mod with no deploy, from nowhere seen);
    /// and a holder with data that a split carries onto another recorded vessel. A subject
    /// that only changed part on one vessel (experiment to pod, Collect All, a mod's sweep into
    /// the first container) is no record. A stock experiment run is no record either: its
    /// part event (#2889) is its row. Arrivals pair with a departure of their own vessel
    /// first, so only a net change between vessels is a move. A holder present in only one
    /// snapshot is a vessel loading or unloading, never a record by itself; its data still
    /// pairs (a kerbal boarding). A gain whose subject another holder that held it before
    /// still keeps (stock dumps a rerunnable experiment's data only after its reset coroutine)
    /// is carried to the next diff until that holder lets go. No Unity or KSP calls.
    /// </summary>
    internal static class ScienceHoldings
    {
        internal static long HolderKey(uint flightId, int moduleIndex)
            => ((long)flightId << 16) | (long)(moduleIndex & 0xFFFF);

        /// <summary>
        /// The change signature over holders (flightID, module, vessel, count), labs (processed count)
        /// and transmitters (queue count, sending). Equal signatures skip the full diff.
        /// </summary>
        internal static long Signature(
            IList<ScienceHolderCount> holderCounts, IList<KeyValuePair<uint, int>> labCounts,
            IList<KeyValuePair<uint, int>> transmitterCounts)
        {
            unchecked
            {
                long h = 1469598103934665603L;
                h = Mix(h, holderCounts, x => x.Key ^ ((long)x.VesselPid << 24), x => x.Count);
                h = h * 31 + 7;
                h = Mix(h, labCounts, x => x.Key, x => x.Value);
                h = h * 31 + 11;
                h = Mix(h, transmitterCounts, x => x.Key, x => x.Value);
                return h;
            }
        }

        private static long Mix<T>(long h, IList<T> items, Func<T, long> key, Func<T, int> value)
        {
            unchecked
            {
                if (items == null) return h * 1099511628211L;
                for (int i = 0; i < items.Count; i++)
                {
                    h = (h ^ key(items[i])) * 1099511628211L;
                    h = (h ^ value(items[i])) * 1099511628211L;
                }
                return (h ^ items.Count) * 1099511628211L;
            }
        }

        private struct HeldSubject
        {
            internal ScienceHolderState Holder;
            internal string Subject;
            /// <summary>An arrival's moment: the check that first saw it (earlier than this
            /// one when it was carried as unsettled).</summary>
            internal double UT;
            /// <summary>An arrival first seen on a holder that had just appeared (carried).</summary>
            internal bool FromNewHolder;
            internal int CarriedChecks;
            internal bool Died;
            internal bool Vanished;
            internal bool Paired;
        }

        /// <summary>
        /// How many diffs an unsettled gain is carried before it is classified as it stands.
        /// Stock dumps a rerunnable experiment's data only after its reset coroutine (and its
        /// retract animation) ran, so the destination holds the subject a few checks before
        /// the source lets go.
        /// </summary>
        internal const int MaxUnsettledChecks = 15;

        /// <summary>
        /// Diffs <paramref name="prev"/> into <paramref name="cur"/> at <paramref name="ut"/>.
        /// <paramref name="pending"/> (the subjects sent and not yet settled) is read and
        /// updated; matched runs are removed from <paramref name="events"/>.
        /// <paramref name="unsettled"/> holds the gains an earlier diff carried and is replaced
        /// by the gains this one carries: a gain whose subject is still held by another holder
        /// that held it before (stock's late dump) waits for that holder to let go. The caller
        /// diffs the next snapshot against <see cref="WithoutUnsettled"/> of this one.
        /// </summary>
        internal static ScienceHoldingsDiffResult Diff(
            ScienceHoldingsSnapshot prev, ScienceHoldingsSnapshot cur, ScienceHoldingsEvents events,
            List<SciencePendingSend> pending, double ut, List<ScienceUnsettled> unsettled = null)
        {
            var result = new ScienceHoldingsDiffResult();
            if (prev == null || cur == null)
                return result;
            events = events ?? new ScienceHoldingsEvents();
            var carried = unsettled != null ? new List<ScienceUnsettled>(unsettled) : new List<ScienceUnsettled>();
            var next = new List<ScienceUnsettled>();

            var prevByKey = Index(prev.Holders);
            var curByKey = Index(cur.Holders);
            var lost = new List<HeldSubject>();
            var gained = new List<HeldSubject>();
            foreach (KeyValuePair<long, ScienceHolderState> kv in prevByKey)
            {
                if (curByKey.TryGetValue(kv.Key, out ScienceHolderState now))
                {
                    foreach (string s in MultisetMinus(kv.Value.Subjects, now.Subjects))
                        lost.Add(new HeldSubject { Holder = now, Subject = s });
                    foreach (string s in MultisetMinus(now.Subjects, kv.Value.Subjects))
                    {
                        ScienceUnsettled c = TakeCarried(carried, ScienceUnsettledKind.Holder, kv.Key, s);
                        gained.Add(new HeldSubject
                        {
                            Holder = now, Subject = s, UT = c?.FirstUT ?? ut,
                            FromNewHolder = c != null && c.FromNewHolder, CarriedChecks = c?.Checks ?? 0
                        });
                    }
                    continue;
                }
                bool died = events.DiedFlightIds.Contains(kv.Value.FlightId);
                if (!died) result.VanishedHolders++;
                foreach (string s in kv.Value.Subjects)
                    lost.Add(new HeldSubject { Holder = kv.Value, Subject = s, Died = died, Vanished = !died });
            }
            foreach (long key in curByKey.Keys)
                if (!prevByKey.ContainsKey(key))
                    result.NewHolders++;

            var labGains = LabGains(prev.Labs, cur.Labs);
            var prevQueued = QueuedSubjects(prev.Transmitters);
            var done = new bool[gained.Count];

            // 1. A stock run into the experiment itself: its part event is its row.
            for (int g = 0; g < gained.Count; g++)
                if (ConsumeRun(events, gained[g].Holder.FlightId, gained[g].Subject))
                {
                    done[g] = true;
                    result.Runs++;
                }

            // 2. Within one vessel (experiment to pod, Collect All, a mod's sweep, also of a
            //    run made since the last check): what the vessel holds did not change.
            for (int g = 0; g < gained.Count; g++)
            {
                if (done[g]) continue;
                HeldSubject arrival = gained[g];
                if (TakeLost(lost, arrival.Subject, arrival.Holder.VesselPid, true) >= 0
                    || TakeRunElsewhere(events, cur.Holders, arrival) != null)
                {
                    done[g] = true;
                    result.WithinVessel++;
                }
            }

            // 3. From another vessel or kerbal: a move, recorded on both.
            for (int g = 0; g < gained.Count; g++)
            {
                if (done[g]) continue;
                HeldSubject arrival = gained[g];
                int from = TakeLost(lost, arrival.Subject, arrival.Holder.VesselPid, false);
                if (from < 0) continue;
                done[g] = true;
                WriteMoved(result, lost[from].Holder, arrival.Holder, arrival.Subject, arrival.UT);
                result.Moved++;
            }

            // 3b. Still held by a holder that held it before (stock's late dump: Take Data,
            //     Collect All, a sweep): carried until that holder lets go.
            for (int g = 0; g < gained.Count; g++)
            {
                if (done[g]) continue;
                HeldSubject arrival = gained[g];
                if (!StillHeldElsewhere(prevByKey, curByKey, HolderKey(arrival.Holder.FlightId, arrival.Holder.ModuleIndex),
                        arrival.Subject))
                    continue;
                if (Carry(result, next, ScienceUnsettledKind.Holder,
                        HolderKey(arrival.Holder.FlightId, arrival.Holder.ModuleIndex), arrival.Subject, arrival.UT,
                        arrival.CarriedChecks, arrival.FromNewHolder))
                    done[g] = true;
            }

            // 4. From nowhere this check saw.
            for (int g = 0; g < gained.Count; g++)
            {
                if (done[g]) continue;
                HeldSubject arrival = gained[g];
                // A loading holder's data that waited out the carry: still no record.
                if (arrival.FromNewHolder)
                {
                    result.NewHolderTimeouts++;
                    continue;
                }
                double at = arrival.UT;
                string transmitter = ReturnedFrom(pending, prevQueued, prev.Transmitters, arrival);
                if (transmitter != null)
                {
                    WriteOne(result, arrival.Holder, ScienceDataMoveSide.Arrived,
                        ScienceDataMoveCause.ReturnedFromTransmitter, arrival.Subject, at,
                        transmitter.Length > 0 ? transmitter : null, null, null, null);
                    result.Returned++;
                    continue;
                }
                // Data put straight into a holder with no deploy (For Science! adds a new
                // ScienceData to the vessel's first container): the run of the vessel's own
                // experiment of that kind.
                ScienceHolderState experiment = FindExperimentOfSubject(cur.Holders, arrival);
                if (experiment != null)
                {
                    WriteOne(result, arrival.Holder, ScienceDataMoveSide.Arrived,
                        ScienceDataMoveCause.RunIntoHolder, arrival.Subject, at,
                        experiment.PartName, null, null, null, experiment.PartPersistentId);
                    result.RunsInto++;
                    continue;
                }
                WriteOne(result, arrival.Holder, ScienceDataMoveSide.Arrived,
                    ScienceDataMoveCause.Appeared, arrival.Subject, at, null, null, null, null);
                result.Appeared++;
            }

            // 5. A departure whose subject sits in a holder that only now appeared (a kerbal
            //    out on EVA taking it in the same check): a move to that holder.
            List<KeyValuePair<ScienceHolderState, string>> freshLeft =
                PairWithNewHolders(result, lost, prevByKey, cur.Holders, ut);
            foreach (KeyValuePair<ScienceHolderState, string> f in freshLeft)
            {
                long key = HolderKey(f.Key.FlightId, f.Key.ModuleIndex);
                if (StillHeldElsewhere(prevByKey, curByKey, key, f.Value))
                    Carry(result, next, ScienceUnsettledKind.Holder, key, f.Value, ut, 0, true);
            }

            // 6. A holder with data that a split carried onto a new vessel.
            WriteSplitCarries(result, prevByKey, curByKey, prev.VesselPids, ut);

            for (int i = 0; i < lost.Count; i++)
            {
                HeldSubject gone = lost[i];
                if (gone.Paired) continue;
                if (gone.Vanished)
                {
                    result.VanishedUnpaired++;
                    continue;
                }
                ClassifyLeft(result, gone, cur, events, labGains, pending, ut);
            }

            // A lab gain whose subject the experiment still holds (stock's late dump after
            // sendDataToLab): carried until the experiment lets go.
            foreach (KeyValuePair<ScienceLabState, string> gain in labGains)
            {
                ScienceUnsettled c = TakeCarried(carried, ScienceUnsettledKind.Lab, gain.Key.FlightId, gain.Value);
                if (StillHeldAnywhere(prevByKey, curByKey, gain.Value))
                    Carry(result, next, ScienceUnsettledKind.Lab, gain.Key.FlightId, gain.Value,
                        c?.FirstUT ?? ut, c?.Checks ?? 0, false);
            }

            PrunePending(pending, cur.Transmitters);
            if (unsettled != null)
            {
                unsettled.Clear();
                unsettled.AddRange(next);
            }
            return result;
        }

        // Records a carried gain; false (not carried) once it waited MaxUnsettledChecks diffs.
        private static bool Carry(ScienceHoldingsDiffResult result, List<ScienceUnsettled> next,
            ScienceUnsettledKind kind, long key, string subject, double firstUT, int checks, bool fromNewHolder)
        {
            if (checks + 1 >= MaxUnsettledChecks)
            {
                result.UnsettledTimeouts++;
                return false;
            }
            next.Add(new ScienceUnsettled
            {
                Kind = kind, Key = key, Subject = subject, FirstUT = firstUT, Checks = checks + 1,
                FromNewHolder = fromNewHolder
            });
            result.Unsettled++;
            return true;
        }

        private static ScienceUnsettled TakeCarried(List<ScienceUnsettled> carried, ScienceUnsettledKind kind,
            long key, string subject)
        {
            for (int i = 0; i < carried.Count; i++)
            {
                ScienceUnsettled c = carried[i];
                if (c.Kind == kind && c.Key == key && string.Equals(c.Subject, subject, StringComparison.Ordinal))
                {
                    carried.RemoveAt(i);
                    return c;
                }
            }
            return null;
        }

        // Another holder than `key` held the subject in the earlier snapshot and still does.
        private static bool StillHeldElsewhere(Dictionary<long, ScienceHolderState> prevByKey,
            Dictionary<long, ScienceHolderState> curByKey, long key, string subject)
        {
            foreach (KeyValuePair<long, ScienceHolderState> kv in curByKey)
            {
                if (kv.Key == key || kv.Value.Subjects == null || !kv.Value.Subjects.Contains(subject)) continue;
                if (prevByKey.TryGetValue(kv.Key, out ScienceHolderState was)
                    && was.Subjects != null && was.Subjects.Contains(subject))
                    return true;
            }
            return false;
        }

        private static bool StillHeldAnywhere(Dictionary<long, ScienceHolderState> prevByKey,
            Dictionary<long, ScienceHolderState> curByKey, string subject)
            => StillHeldElsewhere(prevByKey, curByKey, long.MinValue, subject);

        /// <summary>
        /// A copy of <paramref name="snapshot"/> without the carried gains: the snapshot the
        /// next diff starts from, so a carried gain shows again as a gain once the holder that
        /// still kept the subject lets go. Pure.
        /// </summary>
        internal static ScienceHoldingsSnapshot WithoutUnsettled(ScienceHoldingsSnapshot snapshot,
            List<ScienceUnsettled> unsettled)
        {
            if (snapshot == null || unsettled == null || unsettled.Count == 0) return snapshot;
            var copy = new ScienceHoldingsSnapshot
            {
                Transmitters = snapshot.Transmitters,
                VesselPids = new HashSet<uint>(snapshot.VesselPids ?? new HashSet<uint>()),
            };
            foreach (ScienceHolderState h in snapshot.Holders)
            {
                if (h == null) continue;
                ScienceHolderState c = h.CloneState();
                long key = HolderKey(h.FlightId, h.ModuleIndex);
                foreach (ScienceUnsettled u in unsettled)
                    if (u.Kind == ScienceUnsettledKind.Holder && u.Key == key)
                        c.Subjects.Remove(u.Subject);
                copy.Holders.Add(c);
            }
            foreach (ScienceLabState l in snapshot.Labs)
            {
                if (l == null) continue;
                ScienceLabState c = l.CloneState();
                foreach (ScienceUnsettled u in unsettled)
                    if (u.Kind == ScienceUnsettledKind.Lab && u.Key == l.FlightId)
                        c.Processed.Remove(u.Subject);
                copy.Labs.Add(c);
            }
            return copy;
        }

        // Strongest evidence first: the part died, a transmitter queues it, a lab took it,
        // another holder keeps a copy (a repeat thrown away on store), a transmitter of the
        // vessel is sending or finished sending it, else the player discarded it.
        private static void ClassifyLeft(ScienceHoldingsDiffResult result, HeldSubject gone,
            ScienceHoldingsSnapshot cur, ScienceHoldingsEvents events,
            List<KeyValuePair<ScienceLabState, string>> labGains, List<SciencePendingSend> pending, double ut)
        {
            ScienceHolderState h = gone.Holder;
            if (gone.Died)
            {
                WriteOne(result, h, ScienceDataMoveSide.Left, ScienceDataMoveCause.LostWithPart,
                    gone.Subject, ut, null, null, null, null);
                result.Lost++;
                return;
            }
            ScienceTransmitterState queued = FindQueued(cur.Transmitters, gone.Subject, h.VesselPid);
            if (queued != null)
            {
                WriteTransmitted(result, h, queued, gone.Subject, pending, ut);
                return;
            }
            ScienceLabState lab = TakeLabGain(labGains, gone.Subject, h.VesselPid);
            if (lab != null)
            {
                WriteOne(result, h, ScienceDataMoveSide.Left, ScienceDataMoveCause.ProcessedInLab,
                    gone.Subject, ut, lab.PartName, null,
                    lab.VesselPid != h.VesselPid ? lab.VesselName : null, lab.RecordingId, lab.PartPersistentId);
                result.Processed++;
                return;
            }
            ScienceHolderState copy = FindCopy(cur.Holders, gone.Subject, h);
            if (copy != null)
            {
                WriteOne(result, h, ScienceDataMoveSide.Left, ScienceDataMoveCause.Discarded,
                    gone.Subject, ut, copy.PartName, copy.KerbalName,
                    copy.VesselPid != h.VesselPid && copy.KerbalName == null ? copy.VesselName : null,
                    copy.RecordingId, copy.PartPersistentId);
                result.Discarded++;
                result.Duplicates++;
                return;
            }
            ScienceTransmitterState sending = FindSending(cur.Transmitters, events, gone.Subject, h.VesselPid);
            if (sending != null || events.SentSubjects.Contains(gone.Subject))
            {
                WriteTransmitted(result, h, sending, gone.Subject, pending, ut);
                return;
            }
            WriteOne(result, h, ScienceDataMoveSide.Left, ScienceDataMoveCause.Discarded,
                gone.Subject, ut, null, null, null, null);
            result.Discarded++;
        }

        private static void WriteTransmitted(ScienceHoldingsDiffResult result, ScienceHolderState h,
            ScienceTransmitterState tx, string subject, List<SciencePendingSend> pending, double ut)
        {
            WriteOne(result, h, ScienceDataMoveSide.Left, ScienceDataMoveCause.Transmitted,
                subject, ut, tx?.PartName, null,
                tx != null && tx.VesselPid != h.VesselPid ? tx.VesselName : null, tx?.RecordingId,
                tx?.PartPersistentId ?? 0u);
            if (pending != null)
                pending.Add(new SciencePendingSend
                {
                    SubjectId = subject,
                    VesselPid = tx?.VesselPid ?? h.VesselPid,
                    TransmitterPartName = tx?.PartName
                });
            result.Transmitted++;
        }

        private static Dictionary<long, ScienceHolderState> Index(List<ScienceHolderState> holders)
        {
            var map = new Dictionary<long, ScienceHolderState>();
            if (holders == null) return map;
            for (int i = 0; i < holders.Count; i++)
            {
                ScienceHolderState h = holders[i];
                if (h == null) continue;
                map[HolderKey(h.FlightId, h.ModuleIndex)] = h;
            }
            return map;
        }

        /// <summary>The items of <paramref name="a"/> not matched one-for-one in <paramref name="b"/>.</summary>
        internal static List<string> MultisetMinus(List<string> a, List<string> b)
        {
            var result = new List<string>();
            if (a == null) return result;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            if (b != null)
                foreach (string s in b)
                {
                    if (s == null) continue;
                    counts.TryGetValue(s, out int c);
                    counts[s] = c + 1;
                }
            foreach (string s in a)
            {
                if (s == null) continue;
                if (counts.TryGetValue(s, out int c) && c > 0)
                {
                    counts[s] = c - 1;
                    continue;
                }
                result.Add(s);
            }
            return result;
        }

        private static List<KeyValuePair<ScienceLabState, string>> LabGains(
            List<ScienceLabState> prev, List<ScienceLabState> cur)
        {
            var gains = new List<KeyValuePair<ScienceLabState, string>>();
            if (cur == null) return gains;
            var prevById = new Dictionary<uint, ScienceLabState>();
            if (prev != null)
                foreach (ScienceLabState l in prev)
                    if (l != null) prevById[l.FlightId] = l;
            foreach (ScienceLabState l in cur)
            {
                if (l == null || !prevById.TryGetValue(l.FlightId, out ScienceLabState before)) continue;
                foreach (string s in MultisetMinus(l.Processed, before.Processed))
                    gains.Add(new KeyValuePair<ScienceLabState, string>(l, s));
            }
            return gains;
        }

        private static ScienceLabState TakeLabGain(
            List<KeyValuePair<ScienceLabState, string>> gains, string subject, uint vesselPid)
        {
            int best = -1;
            for (int i = 0; i < gains.Count; i++)
            {
                if (!string.Equals(gains[i].Value, subject, StringComparison.Ordinal)) continue;
                if (best < 0 || (gains[i].Key.VesselPid == vesselPid && gains[best].Key.VesselPid != vesselPid))
                    best = i;
            }
            if (best < 0) return null;
            ScienceLabState lab = gains[best].Key;
            gains.RemoveAt(best);
            return lab;
        }

        private static HashSet<string> QueuedSubjects(List<ScienceTransmitterState> transmitters)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (transmitters == null) return set;
            foreach (ScienceTransmitterState t in transmitters)
                if (t?.Queued != null)
                    foreach (string s in t.Queued)
                        if (s != null) set.Add(s);
            return set;
        }

        private static bool ConsumeRun(ScienceHoldingsEvents events, uint flightId, string subject)
        {
            for (int i = 0; i < events.Runs.Count; i++)
            {
                if (events.Runs[i].Key == flightId
                    && string.Equals(events.Runs[i].Value, subject, StringComparison.Ordinal))
                {
                    events.Runs.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        // The holder of a part whose run of this subject the events name, on the arrival's
        // vessel, when it is not the arrival itself; the run is removed.
        private static ScienceHolderState TakeRunElsewhere(ScienceHoldingsEvents events,
            List<ScienceHolderState> holders, HeldSubject arrival)
        {
            if (holders == null) return null;
            for (int i = 0; i < events.Runs.Count; i++)
            {
                if (!string.Equals(events.Runs[i].Value, arrival.Subject, StringComparison.Ordinal)) continue;
                uint flightId = events.Runs[i].Key;
                if (flightId == arrival.Holder.FlightId) continue;
                ScienceHolderState found = null;
                foreach (ScienceHolderState h in holders)
                {
                    if (h == null || h.FlightId != flightId || h.VesselPid != arrival.Holder.VesselPid) continue;
                    if (found == null || h.ExperimentId != null) found = h;
                }
                if (found == null) continue;
                events.Runs.RemoveAt(i);
                return found;
            }
            return null;
        }

        // An experiment module of the arrival's vessel whose experiment id is the subject's.
        private static ScienceHolderState FindExperimentOfSubject(List<ScienceHolderState> holders,
            HeldSubject arrival)
        {
            string experimentId = ExperimentIdOfSubject(arrival.Subject);
            if (experimentId == null || holders == null) return null;
            foreach (ScienceHolderState h in holders)
                if (h != null && h.VesselPid == arrival.Holder.VesselPid
                    && string.Equals(h.ExperimentId, experimentId, StringComparison.Ordinal))
                    return h;
            return null;
        }

        /// <summary>"crewReport@KerbinSrfLandedLaunchPad" -> "crewReport"; null with no id. Pure.</summary>
        internal static string ExperimentIdOfSubject(string subjectId)
        {
            if (string.IsNullOrEmpty(subjectId)) return null;
            int at = subjectId.IndexOf('@');
            return at > 0 ? subjectId.Substring(0, at) : (at < 0 ? subjectId : null);
        }

        // Marks and returns an unpaired departure of the subject: on the arrival's own vessel
        // (sameVessel) or on any other one; -1 when none.
        private static int TakeLost(List<HeldSubject> lost, string subject, uint vesselPid, bool sameVessel)
        {
            for (int i = 0; i < lost.Count; i++)
            {
                if (lost[i].Paired || !string.Equals(lost[i].Subject, subject, StringComparison.Ordinal))
                    continue;
                if ((lost[i].Holder.VesselPid == vesselPid) != sameVessel) continue;
                HeldSubject taken = lost[i];
                taken.Paired = true;
                lost[i] = taken;
                return i;
            }
            return -1;
        }

        // Returns the new holders' subjects that paired with no departure.
        private static List<KeyValuePair<ScienceHolderState, string>> PairWithNewHolders(
            ScienceHoldingsDiffResult result, List<HeldSubject> lost,
            Dictionary<long, ScienceHolderState> prevByKey, List<ScienceHolderState> curHolders, double ut)
        {
            if (curHolders == null) return new List<KeyValuePair<ScienceHolderState, string>>();
            var fresh = new List<KeyValuePair<ScienceHolderState, string>>();
            foreach (ScienceHolderState h in curHolders)
                if (h?.Subjects != null && !prevByKey.ContainsKey(HolderKey(h.FlightId, h.ModuleIndex)))
                    foreach (string sub in h.Subjects)
                        fresh.Add(new KeyValuePair<ScienceHolderState, string>(h, sub));
            if (fresh.Count == 0) return fresh;
            for (int i = 0; i < lost.Count; i++)
            {
                HeldSubject gone = lost[i];
                if (gone.Paired || gone.Died) continue;
                int match = -1;
                for (int f = 0; f < fresh.Count; f++)
                {
                    if (!string.Equals(fresh[f].Value, gone.Subject, StringComparison.Ordinal)) continue;
                    if (match < 0 || (fresh[f].Key.VesselPid == gone.Holder.VesselPid
                                      && fresh[match].Key.VesselPid != gone.Holder.VesselPid))
                        match = f;
                }
                if (match < 0) continue;
                ScienceHolderState to = fresh[match].Key;
                fresh.RemoveAt(match);
                gone.Paired = true;
                lost[i] = gone;
                if (to.VesselPid == gone.Holder.VesselPid)
                {
                    result.WithinVessel++;
                    continue;
                }
                WriteMoved(result, gone.Holder, to, gone.Subject, ut);
                result.Moved++;
            }
            return fresh;
        }

        // A holder in both snapshots whose part a split carried onto a vessel the earlier
        // snapshot did not have (a decouple or undock; a dock partner existed before): one
        // record per subject on the vessel it left, naming the new vessel, when the tree
        // records both.
        private static void WriteSplitCarries(ScienceHoldingsDiffResult result,
            Dictionary<long, ScienceHolderState> prevByKey, Dictionary<long, ScienceHolderState> curByKey,
            HashSet<uint> prevVesselPids, double ut)
        {
            foreach (KeyValuePair<long, ScienceHolderState> kv in curByKey)
            {
                ScienceHolderState now = kv.Value;
                if (now.Subjects == null || now.Subjects.Count == 0) continue;
                if (!prevByKey.TryGetValue(kv.Key, out ScienceHolderState was) || was.VesselPid == now.VesselPid)
                    continue;
                if (prevVesselPids != null && prevVesselPids.Contains(now.VesselPid)) continue;
                if (was.RecordingId == null || now.RecordingId == null)
                {
                    result.SplitUnrecorded++;
                    continue;
                }
                foreach (string sub in MultisetIntersect(was.Subjects, now.Subjects))
                {
                    result.Writes.Add(new ScienceDataMoveWrite
                    {
                        RecordingId = was.RecordingId,
                        Move = Make(was, ScienceDataMoveSide.Left, ScienceDataMoveCause.WentWithPart, sub, ut,
                            null, now.KerbalName, now.VesselName, now.RecordingId)
                    });
                    result.WentWithPart++;
                }
            }
        }

        private static List<string> MultisetIntersect(List<string> a, List<string> b)
        {
            var result = new List<string>();
            if (a == null || b == null) return result;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string s in b)
            {
                if (s == null) continue;
                counts.TryGetValue(s, out int c);
                counts[s] = c + 1;
            }
            foreach (string s in a)
                if (s != null && counts.TryGetValue(s, out int c) && c > 0)
                {
                    counts[s] = c - 1;
                    result.Add(s);
                }
            return result;
        }

        // The transmitter an arrival came back from: "" when it was sent but the part is
        // unknown, null when it was not sent.
        private static string ReturnedFrom(List<SciencePendingSend> pending, HashSet<string> prevQueued,
            List<ScienceTransmitterState> prevTransmitters, HeldSubject arrival)
        {
            if (pending != null)
                for (int i = 0; i < pending.Count; i++)
                {
                    SciencePendingSend p = pending[i];
                    if (p.VesselPid != arrival.Holder.VesselPid
                        || !string.Equals(p.SubjectId, arrival.Subject, StringComparison.Ordinal))
                        continue;
                    pending.RemoveAt(i);
                    return p.TransmitterPartName ?? "";
                }
            if (!prevQueued.Contains(arrival.Subject)) return null;
            foreach (ScienceTransmitterState t in prevTransmitters)
                if (t?.Queued != null && t.VesselPid == arrival.Holder.VesselPid && t.Queued.Contains(arrival.Subject))
                    return t.PartName ?? "";
            return null;
        }

        // A transmitter that queues the subject, one on the holder's own vessel first.
        private static ScienceTransmitterState FindQueued(List<ScienceTransmitterState> transmitters,
            string subject, uint vesselPid)
        {
            if (transmitters == null) return null;
            ScienceTransmitterState queued = null;
            foreach (ScienceTransmitterState t in transmitters)
            {
                if (t?.Queued == null || !t.Queued.Contains(subject)) continue;
                if (queued == null || (t.VesselPid == vesselPid && queued.VesselPid != vesselPid))
                    queued = t;
            }
            return queued;
        }

        // A sending transmitter of the holder's vessel (stock takes the item being sent off
        // the queue), else, when a send of the subject finished, any transmitter of it.
        private static ScienceTransmitterState FindSending(List<ScienceTransmitterState> transmitters,
            ScienceHoldingsEvents events, string subject, uint vesselPid)
        {
            if (transmitters == null) return null;
            foreach (ScienceTransmitterState t in transmitters)
                if (t != null && t.Busy && t.VesselPid == vesselPid) return t;
            if (events.SentSubjects.Contains(subject))
                foreach (ScienceTransmitterState t in transmitters)
                    if (t != null && t.VesselPid == vesselPid) return t;
            return null;
        }

        private static ScienceHolderState FindCopy(List<ScienceHolderState> holders, string subject,
            ScienceHolderState self)
        {
            ScienceHolderState any = null;
            if (holders == null) return null;
            foreach (ScienceHolderState h in holders)
            {
                if (h == null || (h.FlightId == self.FlightId && h.ModuleIndex == self.ModuleIndex)) continue;
                if (h.Subjects == null || !h.Subjects.Contains(subject)) continue;
                if (h.VesselPid == self.VesselPid) return h;
                if (any == null) any = h;
            }
            return any;
        }

        // A sent subject stays pending while a transmitter of its vessel is still sending or
        // queues it; once the send is over it can no longer come back.
        private static void PrunePending(List<SciencePendingSend> pending, List<ScienceTransmitterState> transmitters)
        {
            if (pending == null) return;
            pending.RemoveAll(p =>
            {
                if (transmitters != null)
                    foreach (ScienceTransmitterState t in transmitters)
                        if (t != null && t.VesselPid == p.VesselPid
                            && (t.Busy || (t.Queued != null && t.Queued.Contains(p.SubjectId))))
                            return false;
                return true;
            });
        }

        private static void WriteMoved(ScienceHoldingsDiffResult result, ScienceHolderState from,
            ScienceHolderState to, string subject, double ut)
        {
            bool sameVessel = from.VesselPid == to.VesselPid;
            if (from.RecordingId != null)
                result.Writes.Add(new ScienceDataMoveWrite
                {
                    RecordingId = from.RecordingId,
                    Move = Make(from, ScienceDataMoveSide.Left, ScienceDataMoveCause.Moved, subject, ut,
                        to.PartName, to.KerbalName, sameVessel || to.KerbalName != null ? null : to.VesselName,
                        to.RecordingId, to.PartPersistentId)
                });
            else
                result.SkippedSides++;
            if (to.RecordingId != null)
                result.Writes.Add(new ScienceDataMoveWrite
                {
                    RecordingId = to.RecordingId,
                    Move = Make(to, ScienceDataMoveSide.Arrived, ScienceDataMoveCause.Moved, subject, ut,
                        from.PartName, from.KerbalName, sameVessel || from.KerbalName != null ? null : from.VesselName,
                        from.RecordingId, from.PartPersistentId)
                });
            else
                result.SkippedSides++;
        }

        private static void WriteOne(ScienceHoldingsDiffResult result, ScienceHolderState h,
            ScienceDataMoveSide side, ScienceDataMoveCause cause, string subject, double ut,
            string otherPart, string otherKerbal, string otherVessel, string otherRec, uint otherPid = 0)
        {
            if (h.RecordingId == null)
            {
                result.SkippedSides++;
                return;
            }
            result.Writes.Add(new ScienceDataMoveWrite
            {
                RecordingId = h.RecordingId,
                Move = Make(h, side, cause, subject, ut, otherPart, otherKerbal, otherVessel, otherRec, otherPid)
            });
        }

        private static ScienceDataMove Make(ScienceHolderState h, ScienceDataMoveSide side,
            ScienceDataMoveCause cause, string subject, double ut,
            string otherPart, string otherKerbal, string otherVessel, string otherRec, uint otherPid = 0)
        {
            return new ScienceDataMove
            {
                UT = ut,
                Side = side,
                Cause = cause,
                PartPersistentId = h.PartPersistentId,
                PartName = h.PartName,
                ModuleIndex = h.ModuleIndex,
                HolderKerbal = h.KerbalName,
                SubjectId = subject,
                CounterpartPartName = otherPart,
                CounterpartKerbal = otherKerbal,
                CounterpartVesselName = otherVessel,
                CounterpartRecordingId = otherRec,
                CounterpartPartPersistentId = otherPid,
            };
        }
    }
}
