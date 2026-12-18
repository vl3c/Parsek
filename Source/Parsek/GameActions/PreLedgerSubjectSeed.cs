using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Per science subject, the collected science R&amp;D held before the ledger began: the
    /// per-experiment analogue of the ScienceInitial pool seed and of
    /// <see cref="PreLedgerProgressSeed"/>.
    ///
    /// <para>
    /// Why it exists: <see cref="KspStatePatcher.PatchPerSubjectScience"/> writes each
    /// subject's <c>science</c> to the ledger's credited total, and the walk credits a subject
    /// only from <see cref="GameActionType.ScienceEarning"/> rows. On a career Parsek joined
    /// mid-way, a subject collected partly before the install and again after it would be
    /// written DOWN to the post-install part: the Science Archive shows less, and the
    /// experiment pays again. <see cref="ScienceModule"/> starts each seeded subject's
    /// credited total at its seed (still under the subject cap), so the patch writes the
    /// seed plus the post-install credit.
    /// </para>
    ///
    /// <para>
    /// Captured once per save, at the first recalculation after R&amp;D's OnLoad has
    /// provably run (<c>LedgerOrchestrator.EnsurePreLedgerSubjectSeed</c>); until then the
    /// per-subject patch skips, so nothing is written down before the seed exists. A subject
    /// is seeded with its live science minus what every ledger row (any state) and every
    /// pending captured subject credits it, clamped at 0, so a save that always ran Parsek
    /// captures an empty or near-empty seed. When in doubt the seed is smaller (both sides
    /// are summed generously): a seed that is too small leaves today's behaviour, one that
    /// is too large would cap later earnings early. Persisted as a child node of the ledger
    /// file, additive so older builds ignore it. Immutable once built.
    /// </para>
    /// </summary>
    internal sealed class PreLedgerSubjectSeed
    {
        internal const string NodeName = "SUBJECT_SEED";
        internal const string CapturedKey = "captured";
        internal const string SubjectNodeName = "SUBJECT";
        internal const string SubjectIdKey = "id";
        internal const string ScienceKey = "science";
        internal const string CapKey = "cap";

        /// <summary>Below this a subject's unowned science is float noise and is not seeded.</summary>
        internal const double MinSeedScience = 0.001;

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>One seeded subject: the science R&amp;D held beyond the ledger, and the
        /// subject's cap at capture (0 when unknown).</summary>
        internal struct Entry
        {
            public double Science;
            public double Cap;
        }

        /// <summary>The seed of a save whose pre-ledger subject science has not been captured yet.</summary>
        internal static readonly PreLedgerSubjectSeed NotCaptured =
            new PreLedgerSubjectSeed(false, null);

        private readonly Dictionary<string, Entry> subjects;

        private PreLedgerSubjectSeed(bool captured, IEnumerable<KeyValuePair<string, Entry>> entries)
        {
            Captured = captured;
            subjects = new Dictionary<string, Entry>(StringComparer.Ordinal);
            if (entries != null)
            {
                foreach (var kv in entries)
                {
                    if (!string.IsNullOrEmpty(kv.Key) && IsUsable(kv.Value.Science))
                        subjects[kv.Key] = kv.Value;
                }
            }
        }

        private static bool IsUsable(double science)
        {
            return !double.IsNaN(science) && !double.IsInfinity(science) && science > 0.0;
        }

        /// <summary>True once the seed has been taken for this save (it may still be empty).</summary>
        internal bool Captured { get; }

        internal IReadOnlyDictionary<string, Entry> Subjects => subjects;

        internal bool TryGet(string subjectId, out Entry entry)
        {
            entry = default(Entry);
            return !string.IsNullOrEmpty(subjectId) && subjects.TryGetValue(subjectId, out entry);
        }

        /// <summary>Builds a captured seed. Empty ids and non-positive or non-finite science are dropped.</summary>
        internal static PreLedgerSubjectSeed CreateCaptured(IEnumerable<KeyValuePair<string, Entry>> entries)
        {
            return new PreLedgerSubjectSeed(true, entries);
        }

        /// <summary>Invariant one-line summary for logs.</summary>
        internal string FormatSummary()
        {
            if (!Captured)
                return "not-captured";
            double total = 0.0;
            foreach (var kv in subjects)
                total += kv.Value.Science;
            return string.Format(IC, "captured subjects={0} science={1}",
                subjects.Count, total.ToString("R", IC));
        }

        // ================================================================
        // Capture decision (pure)
        // ================================================================

        /// <summary>One live R&amp;D subject as the capture sees it.</summary>
        internal struct SubjectObservation
        {
            public string SubjectId;
            public float Science;
            public float ScienceCap;
        }

        /// <summary>Counters of one capture, for its log line.</summary>
        internal struct CaptureStats
        {
            public int SubjectsObserved;
            public int SubjectsWithScience;
            public int Seeded;
            public int OwnedByLedger;
            public int BelowNoise;
            public double SeededScience;
        }

        /// <summary>
        /// Pure: why the capture must wait, or null when it may run. The live subjects are only
        /// trustworthy after R&amp;D's OnLoad: before it the subject table is empty or still
        /// holds another save's subjects, and a capture there would seed nothing (or the wrong
        /// career).
        /// </summary>
        internal static string DescribeCaptureDeferral(
            bool rndPresent, bool rndLoaded, bool subjectsAvailable)
        {
            if (!rndPresent)
                return "ResearchAndDevelopment.Instance is null";
            if (!rndLoaded)
                return "ResearchAndDevelopment present but its OnLoad has not run";
            if (!subjectsAvailable)
                return "ResearchAndDevelopment subject list is unavailable";
            return null;
        }

        /// <summary>
        /// Pure: builds the seed. A subject is seeded with its live science minus what the
        /// ledger owns for it, clamped at 0: every <see cref="GameActionType.ScienceEarning"/>
        /// row naming it in ANY state (effective, not counted, tombstoned, after a cutoff: a
        /// row anywhere on the timeline is the ledger's) at its full awarded subject value,
        /// plus every pending captured subject (a flight not yet committed). Both are summed
        /// without dedup or cap, which can only make the seed smaller. The cap stored is the
        /// larger of the live cap and the rows' recorded caps.
        /// </summary>
        internal static PreLedgerSubjectSeed Capture(
            IReadOnlyList<SubjectObservation> liveSubjects,
            IReadOnlyList<GameAction> ledgerActions,
            IReadOnlyList<PendingScienceSubject> pendingSubjects,
            out CaptureStats stats)
        {
            stats = default(CaptureStats);

            var owned = new Dictionary<string, double>(StringComparer.Ordinal);
            var rowCaps = new Dictionary<string, double>(StringComparer.Ordinal);
            if (ledgerActions != null)
            {
                for (int i = 0; i < ledgerActions.Count; i++)
                {
                    var action = ledgerActions[i];
                    if (action == null || action.Type != GameActionType.ScienceEarning)
                        continue;
                    if (string.IsNullOrEmpty(action.SubjectId))
                        continue;
                    AddOwned(owned, action.SubjectId, action.ScienceAwarded);
                    if (action.SubjectMaxValue > 0f
                        && (!rowCaps.TryGetValue(action.SubjectId, out double c) || action.SubjectMaxValue > c))
                        rowCaps[action.SubjectId] = action.SubjectMaxValue;
                }
            }
            if (pendingSubjects != null)
            {
                for (int i = 0; i < pendingSubjects.Count; i++)
                {
                    var p = pendingSubjects[i];
                    if (string.IsNullOrEmpty(p.subjectId))
                        continue;
                    AddOwned(owned, p.subjectId, p.science);
                }
            }

            var entries = new List<KeyValuePair<string, Entry>>();
            if (liveSubjects != null)
            {
                for (int i = 0; i < liveSubjects.Count; i++)
                {
                    var s = liveSubjects[i];
                    if (string.IsNullOrEmpty(s.SubjectId))
                        continue;
                    stats.SubjectsObserved++;
                    double live = s.Science;
                    if (double.IsNaN(live) || double.IsInfinity(live) || live <= 0.0)
                        continue;
                    stats.SubjectsWithScience++;

                    double ownedScience = owned.TryGetValue(s.SubjectId, out double o) ? o : 0.0;
                    double seeded = live - ownedScience;
                    if (seeded <= 0.0)
                    {
                        stats.OwnedByLedger++;
                        continue;
                    }
                    if (seeded < MinSeedScience)
                    {
                        stats.BelowNoise++;
                        continue;
                    }

                    double cap = s.ScienceCap > 0f && !float.IsNaN(s.ScienceCap) && !float.IsInfinity(s.ScienceCap)
                        ? s.ScienceCap
                        : 0.0;
                    if (rowCaps.TryGetValue(s.SubjectId, out double rowCap) && rowCap > cap)
                        cap = rowCap;

                    entries.Add(new KeyValuePair<string, Entry>(s.SubjectId,
                        new Entry { Science = seeded, Cap = cap }));
                    stats.Seeded++;
                    stats.SeededScience += seeded;
                }
            }

            return CreateCaptured(entries);
        }

        private static void AddOwned(Dictionary<string, double> owned, string subjectId, float science)
        {
            if (float.IsNaN(science) || float.IsInfinity(science) || science <= 0f)
                return;
            owned[subjectId] = (owned.TryGetValue(subjectId, out double v) ? v : 0.0) + science;
        }

        /// <summary>
        /// Pure: where a walk starts a subject with a seed. The credited total starts at the
        /// seed under the subject cap (the larger of the row's cap and the seed's; no cap known
        /// leaves the seed whole), and the cap the walk carries is that larger cap.
        /// </summary>
        internal static void ResolveStart(
            double seedScience, double seedCap, double rowCap,
            out double startCredited, out double startCap)
        {
            startCap = rowCap;
            if (!double.IsNaN(seedCap) && seedCap > startCap)
                startCap = seedCap;
            startCredited = seedScience > 0.0 && !double.IsNaN(seedScience) && !double.IsInfinity(seedScience)
                ? seedScience
                : 0.0;
            if (startCap > 0.0 && startCredited > startCap)
                startCredited = startCap;
        }

        // ================================================================
        // Persistence (a child node of the ledger file root)
        // ================================================================

        /// <summary>
        /// Writes the seed as a <c>SUBJECT_SEED</c> child of <paramref name="ledgerRoot"/>. A
        /// not-captured seed writes nothing, so its absence on load means "capture again".
        /// Subjects are written in ordinal order so the file is deterministic.
        /// </summary>
        internal void SerializeInto(ConfigNode ledgerRoot)
        {
            if (ledgerRoot == null || !Captured)
                return;

            var node = ledgerRoot.AddNode(NodeName);
            node.AddValue(CapturedKey, bool.TrueString);

            var ids = new List<string>(subjects.Keys);
            ids.Sort(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                Entry e = subjects[ids[i]];
                var sub = node.AddNode(SubjectNodeName);
                sub.AddValue(SubjectIdKey, ids[i]);
                sub.AddValue(ScienceKey, e.Science.ToString("R", IC));
                sub.AddValue(CapKey, e.Cap.ToString("R", IC));
            }
        }

        /// <summary>
        /// Reads the seed back from a loaded ledger root. No <c>SUBJECT_SEED</c> child (a
        /// ledger written before this seed existed) is <see cref="NotCaptured"/>. A child
        /// without <c>captured = True</c> is also NotCaptured and counts as malformed, as does
        /// each unreadable entry inside a captured seed (the entry is dropped).
        /// </summary>
        internal static PreLedgerSubjectSeed LoadFrom(ConfigNode ledgerRoot, out int malformedEntries)
        {
            malformedEntries = 0;
            if (ledgerRoot == null)
                return NotCaptured;

            ConfigNode node = ledgerRoot.GetNode(NodeName);
            if (node == null)
                return NotCaptured;

            string capturedStr = node.GetValue(CapturedKey);
            if (capturedStr == null || !bool.TryParse(capturedStr, out bool captured) || !captured)
            {
                malformedEntries++;
                return NotCaptured;
            }

            var entries = new List<KeyValuePair<string, Entry>>();
            ConfigNode[] subjectNodes = node.GetNodes(SubjectNodeName);
            for (int i = 0; i < subjectNodes.Length; i++)
            {
                string id = subjectNodes[i].GetValue(SubjectIdKey);
                string scienceStr = subjectNodes[i].GetValue(ScienceKey);
                string capStr = subjectNodes[i].GetValue(CapKey);
                double cap = 0.0;
                if (string.IsNullOrEmpty(id)
                    || scienceStr == null
                    || !double.TryParse(scienceStr, NumberStyles.Float, IC, out double science)
                    || !IsUsable(science)
                    || (capStr != null && !double.TryParse(capStr, NumberStyles.Float, IC, out cap)))
                {
                    malformedEntries++;
                    continue;
                }
                if (double.IsNaN(cap) || double.IsInfinity(cap) || cap < 0.0)
                    cap = 0.0;
                entries.Add(new KeyValuePair<string, Entry>(id, new Entry { Science = science, Cap = cap }));
            }

            return CreateCaptured(entries);
        }
    }
}
