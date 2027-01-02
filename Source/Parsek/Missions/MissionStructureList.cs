using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Pure read model + mission builder for the Log window (StructureListWindowUI;
    // roadmap.md Phase 13 Tier-1; docs/dev/plan-structure-list-window.md). A Log is a
    // flat, chronological "what happened, step by step" view of one mission, complementing
    // the Missions tab's composition-over-time tree. The builder is pure (no Unity
    // calls, no shared mutable state, no recording mutation) and reads ONLY
    // already-recorded data, so it is headless-testable. A supply route has no Log of its
    // own: its Log button opens the Log of the mission it was built from.

    internal enum StructureStepKind
    {
        Launch     = 0,
        Staging    = 1,  // a stage (debris-only separation) or a jettison with no branch point
        Separation = 2,  // decouple / breakup that produces a controlled child leg
        Dock       = 3,
        Undock     = 4,
        Eva        = 5,
        Terminal   = 6,
        PartAction = 7,  // a part the player worked: deployed, retracted, lit, started, stopped
        Science    = 8,  // an experiment run, or science transmitted / recovered
        Flag       = 9,  // a kerbal planted a flag
        FlownAgain = 10  // a merged Re-Fly's new attempt starts here
    }

    /// <summary>One row of a Log: a single event with its time, location and vessel.</summary>
    internal struct StructureStep
    {
        public double UT;            // event time
        public StructureStepKind Kind;
        public string Label;         // "Launch", "Staged: 2 pieces (...)", "Docked (CD)", "End: Orbiting"
        public string Tooltip;       // full label when Label had to be shortened for the cell; else null
        public string Location;      // "Kerbin, Launch Pad", "Kerbin orbit", "Mun, Midlands", "Kerbin", "-"
        public string VesselName;    // the vessel this step concerns
        public string RecordingId;   // the owning recording / leg; identity for the simultaneous collapse
        public uint SortPid;         // a part PID or 0, for a deterministic tiebreak only (not rendered)
        // The separate burns an "Engine running ... in N burns" row stands for, drawn under
        // the row's expander; null on every other row.
        public List<StructureSubStep> SubSteps;
    }

    /// <summary>One line under an expandable Log row: its start time and its text.</summary>
    internal struct StructureSubStep
    {
        public double UT;
        public string Label;     // "Burn 45s"
    }

    /// <summary>
    /// Pure location text helpers of the mission Log. All output is culture-free text.
    /// </summary>
    internal static class StructureLocationFormatter
    {
        /// <summary>The one text every Location cell shows when nothing honest is recorded.</summary>
        internal const string Missing = "-";

        // Canonical location text: ALWAYS "SOI/body, biome" order (body first, biome
        // second). Either part may be empty. Missing when nothing is recorded.
        internal static string BodyBiome(string body, string biome)
        {
            bool hasBody = !string.IsNullOrEmpty(body);
            bool hasBiome = !string.IsNullOrEmpty(biome);
            if (hasBody && hasBiome) return body + ", " + biome;
            if (hasBody) return body;
            if (hasBiome) return biome;
            return Missing;
        }

        /// <summary>"Kerbin orbit", or <see cref="Missing"/> with no body.</summary>
        internal static string Orbit(string body)
            => string.IsNullOrEmpty(body) ? Missing : body + " orbit";

        // A recording's start-captured situation / biome describe ONLY the moment the
        // recording began; nothing per-UT is recorded. So a row AT the recording's start
        // gets the captured context ("Kerbin orbit" when it began Orbiting, else
        // "body, biome", with the launch site in the biome slot for a launch), and any
        // later row keeps only the segment-stable body. Blank beats wrong.
        internal static string AtRecording(Recording rec, double ut)
        {
            if (rec == null) return Missing;
            if (Math.Abs(ut - rec.StartUT) <= MissionStructureListBuilder.StartContextSeconds)
            {
                if (!string.IsNullOrEmpty(rec.LaunchSiteName)
                    && string.IsNullOrEmpty(rec.ParentBranchPointId)
                    && rec.ChainIndex <= 0)
                    return BodyBiome(rec.StartBodyName, rec.LaunchSiteName);
                if (string.Equals(rec.StartSituation, "Orbiting", StringComparison.Ordinal))
                    return Orbit(rec.StartBodyName);
                return BodyBiome(rec.StartBodyName, rec.StartBiome);
            }
            return BodyBiome(rec.StartBodyName, null);
        }

        // An in-flight row (a part action, an experiment, a science payout): the start
        // context at the recording's start, else the body the recording's own trajectory
        // was at then (an orbit segment covering the UT, else the last sample at or
        // before it), else the start body. Never a biome: none is recorded per UT.
        internal static string AtRecordingTrajectory(Recording rec, double ut)
        {
            if (rec == null) return Missing;
            if (Math.Abs(ut - rec.StartUT) <= MissionStructureListBuilder.StartContextSeconds)
                return AtRecording(rec, ut);
            string body = BodyAtUT(rec, ut);
            return BodyBiome(string.IsNullOrEmpty(body) ? rec.StartBodyName : body, null);
        }

        internal static string BodyAtUT(Recording rec, double ut)
        {
            if (rec == null) return null;
            List<OrbitSegment> segments = rec.OrbitSegments;
            if (segments != null)
            {
                for (int i = 0; i < segments.Count; i++)
                {
                    OrbitSegment seg = segments[i];
                    if (ut >= seg.startUT && ut <= seg.endUT && !string.IsNullOrEmpty(seg.bodyName))
                        return seg.bodyName;
                }
            }
            List<TrajectoryPoint> points = rec.Points;
            if (points == null || points.Count == 0) return null;
            int lo = 0, hi = points.Count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (points[mid].ut <= ut) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            for (int i = found; i >= 0; i--)
                if (!string.IsNullOrEmpty(points[i].bodyName)) return points[i].bodyName;
            return null;
        }

        // True when the recording captured anything at its start (a BG-born child often
        // captured nothing: no situation, no body, no biome).
        internal static bool HasStartContext(Recording rec)
            => rec != null
               && (!string.IsNullOrEmpty(rec.StartSituation)
                   || !string.IsNullOrEmpty(rec.StartBodyName));
    }

    /// <summary>
    /// The Log's Time column: the first row with a time shows the calendar date, every
    /// later row the elapsed time since it, so rows in the same minute still read in
    /// order. Pure; the date formatter is injected (the window passes
    /// <c>KSPUtil.PrintDateCompact</c>, the Missions start-time cell's formatter).
    /// </summary>
    internal static class StructureTimeFormatter
    {
        /// <summary>"T+h:mm:ss" under a day, then "T+40d h:mm:ss", then "T+2y 371d h:mm:ss"
        /// in the calendar handed in; "T-" before the reference. Zero parts stay once a larger
        /// unit shows. Whole seconds, truncated toward zero. InvariantCulture.</summary>
        internal static string FormatElapsed(double seconds, GameCalendar calendar)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds))
                return StructureLocationFormatter.Missing;
            string sign = seconds < 0 ? "T-" : "T+";
            long total = (long)Math.Floor(Math.Abs(seconds));
            string prefix = ElapsedCalendar.Prefix(total, calendar, out long h, out long m, out long s);
            return sign + prefix + h.ToString(CultureInfo.InvariantCulture) + ":"
                + m.ToString("00", CultureInfo.InvariantCulture) + ":"
                + s.ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// One Time cell per step: the first finite-UT step gets
        /// <paramref name="dateFormatter"/>(UT), every later one its elapsed time from
        /// that step, and a NaN step (a step with no time) the missing-value text.
        /// </summary>
        internal static string[] FormatStepTimes(
            List<StructureStep> steps, Func<double, string> dateFormatter,
            GameCalendar calendar)
        {
            if (steps == null) return new string[0];
            var cells = new string[steps.Count];
            double reference = double.NaN;
            for (int i = 0; i < steps.Count; i++)
            {
                double ut = steps[i].UT;
                if (double.IsNaN(ut))
                {
                    cells[i] = StructureLocationFormatter.Missing;
                    continue;
                }
                if (double.IsNaN(reference))
                {
                    reference = ut;
                    cells[i] = dateFormatter != null
                        ? (dateFormatter(ut) ?? "")
                        : ut.ToString("F0", CultureInfo.InvariantCulture);
                    continue;
                }
                cells[i] = FormatElapsed(ut - reference, calendar);
            }
            return cells;
        }

        /// <summary>The UT the Log's elapsed times count from: the first step with a
        /// finite UT, NaN when none has one. Pure.</summary>
        internal static double ReferenceUT(List<StructureStep> steps)
        {
            if (steps == null) return double.NaN;
            for (int i = 0; i < steps.Count; i++)
                if (!double.IsNaN(steps[i].UT)) return steps[i].UT;
            return double.NaN;
        }

        /// <summary>
        /// The Time cells of each step's expander lines (<see cref="StructureStep.SubSteps"/>),
        /// elapsed from the same reference as <see cref="FormatStepTimes"/>; null for a step
        /// with none. Pure.
        /// </summary>
        internal static string[][] FormatSubStepTimes(List<StructureStep> steps,
            GameCalendar calendar)
        {
            if (steps == null) return new string[0][];
            var cells = new string[steps.Count][];
            double reference = ReferenceUT(steps);
            for (int i = 0; i < steps.Count; i++)
            {
                List<StructureSubStep> subs = steps[i].SubSteps;
                if (subs == null || subs.Count == 0) continue;
                cells[i] = new string[subs.Count];
                for (int j = 0; j < subs.Count; j++)
                    cells[i][j] = double.IsNaN(reference) || double.IsNaN(subs[j].UT)
                        ? StructureLocationFormatter.Missing
                        : FormatElapsed(subs[j].UT - reference, calendar);
            }
            return cells;
        }

        /// <summary>
        /// The hover-strip text of a timed row: the game date and time it happened at, then
        /// the row's own text (<c>"Y1, D32, 03:22:15 - Touchdown"</c>), so the player can read
        /// the calendar time of any row without the Timeline. The text alone when there is no
        /// date. Pure; the date is formatted by the caller.
        /// </summary>
        internal static string GameTimeHover(string date, string text)
        {
            if (string.IsNullOrEmpty(date)) return text ?? "";
            return string.IsNullOrEmpty(text) ? date : date + " - " + text;
        }
    }

    internal static partial class MissionStructureListBuilder
    {
        // Silences the per-build Verbose summary for callers that rebuild as a pure
        // derivation (mirrors MissionStructureBuilder.SuppressLogging). Defaults to off.
        internal static bool SuppressLogging;

        /// <summary>A row this close to its recording's start reads the start-captured
        /// context (situation / biome / launch site); anything later gets the body only.</summary>
        internal const double StartContextSeconds = 0.5;

        /// <summary>
        /// A recording that continues another (a split child or a chain segment) starts with
        /// SEEDS: the recorder re-states the part state the segment starts in so the ghost
        /// draws correctly (RecordingOptimizer.ForwardPermanentStateEvents at exactly the split
        /// UT; the background recorder's loaded-physics seed a moment later). A seed is a
        /// permanent event either AT the segment's start (within this epsilon, which absorbs
        /// only serialization noise) or one an ancestor recording already had for the same
        /// part. No time window beyond that: a REAL jettison a moment after a split (a
        /// scripted fairing deploy at an atmosphere-exit chain split) must stay a row.
        /// </summary>
        internal const double ContinuationSeedEpsilonSeconds = 1e-3;

        /// <summary>The active recorder seeds the jettison state a ROOT recording starts in
        /// at its exact start UT; a root's start-UT Decoupled is real (launch clamps).</summary>
        internal const double RootSeedSeconds = 0.05;

        /// <summary>Default "same physics moment" window for a stage's branch point when the
        /// recorder stored no coalesce window of its own.</summary>
        internal const double DefaultStageMomentSeconds = 0.1;

        /// <summary>Part events this close to a Dock / Undock / Board on a recording that
        /// takes part in it are the port / pod coupling changes of that event, not staging.</summary>
        internal const double DockEventPartWindowSeconds = 0.5;

        /// <summary>
        /// The longest Event cell text drawn unshortened: the Event column at the window's
        /// first-open width holds about this many characters. A longer piece list is
        /// shortened in the cell and carried whole in the cell tooltip.
        /// </summary>
        internal const int EventCellCharBudget = 60;

        /// <summary>
        /// Flattens a mission tree into a UT-ordered step list. Pure. Takes the already-built
        /// <paramref name="structure"/> so the window passes its cached structure without a
        /// rebuild. <paramref name="partTitleResolver"/> maps an internal part name to its
        /// player-facing title (null or an unknown name falls back to the internal name);
        /// it is called at most once per distinct name per build.
        /// <paramref name="mergePartnerResolver"/> names the other side of a Dock / Board
        /// branch point for a viewer recording, already formatted
        /// ("CD" or "CD (mission 'CD Freighter')"); null when it cannot.
        /// <paramref name="excludedIntervalKeys"/> is the viewed mission's
        /// <c>Mission.ExcludedIntervalKeys</c>: a row that falls only inside intervals the
        /// mission excludes is dropped (<see cref="DropExcludedSteps"/>), so two missions over
        /// one tree read two different Logs. Null or empty keeps every row (the whole tree).
        /// <paramref name="vesselNames"/> is <see cref="MissionVesselNaming.Build"/>'s map
        /// (RecordingId -> "Kerbal X [2]" / the partner phrase), the names the Missions vessel
        /// rows use; a leg it does not name reads its own vessel or kerbal name.
        /// <paramref name="partnerLegIds"/> is the set the same naming pass marked as another
        /// mission's vessel (<see cref="MissionVesselNaming.Build"/>'s partner legs): a Dock /
        /// Undock row then names THIS mission's ship in its Vessel column and the other side
        /// in its label, whichever side KSP kept the combined vessel's identity on. Null keeps
        /// the structural attribution (the branch point's first parent).
        /// <paramref name="counting"/> (optional) is the counting flight of
        /// <paramref name="tree"/>: the Log then tells the flight that counts, with one
        /// <see cref="MissionCountingFlight.FlownAgainText"/> row where a merged Re-Fly starts.
        /// The include filter still reads <paramref name="structure"/>, whose keys the mission stores.
        /// </summary>
        internal static List<StructureStep> Build(
            RecordingTree tree,
            MissionStructure structure,
            Func<string, string> partTitleResolver = null,
            Func<BranchPoint, string, string> mergePartnerResolver = null,
            ICollection<string> excludedIntervalKeys = null,
            IReadOnlyDictionary<string, string> vesselNames = null,
            ICollection<string> partnerLegIds = null,
            StructureLogDetail detail = null,
            MissionCountingFlight counting = null)
        {
            var steps = new List<StructureStep>();
            if (tree == null || structure == null || structure.LegsById.Count == 0)
            {
                if (!SuppressLogging)
                    ParsekLog.Verbose("Mission",
                        $"BuildStructureList: empty tree={tree?.Id ?? "<null>"}");
                return steps;
            }

            var ctx = new BuildContext(counting?.Tree ?? tree, counting?.Structure ?? structure,
                partTitleResolver, mergePartnerResolver, vesselNames, partnerLegIds, counting);

            // 1. Launch: one per root leg; then one row per merged Re-Fly.
            AddLaunchSteps(steps, ctx);
            AddFlownAgainSteps(steps, ctx);

            // 2. The part events that can still mean something to a reader: seeds,
            //    debris breakup and dock coupling events are dropped here.
            List<CandidateEvent> candidates = CollectCandidateEvents(ctx);

            // 3. Attach each candidate to the stage (split branch point) it belongs to.
            var absorbed = new Dictionary<BranchPoint, List<CandidateEvent>>();
            var loose = new List<CandidateEvent>();
            AssignToStages(ctx, candidates, absorbed, loose);

            // 4. Branch-point rows (a stage becomes ONE row with its absorbed parts).
            AddBranchPointSteps(steps, ctx, absorbed);

            // 5. Part events no branch point covers, grouped per recording and moment.
            AddLooseStagingSteps(steps, ctx, loose);

            // 6. Terminal: one per controlled leg that ends in a state of its own.
            AddTerminalSteps(steps, ctx);

            // 6b. What the player did to the parts (deploy, lights, engines, chutes, ...),
            //     the experiments run, and the science the vessel sent home or brought back.
            AddPartActionSteps(steps, ctx, detail);
            AddScienceCreditSteps(steps, ctx, detail);

            // 6c. Where the science data went (taken, stored, sent, lost, ...) and what is
            //     still aboard at the end of a flight that was not recovered.
            AddScienceDataMoveSteps(steps, ctx, detail);
            AddDataAboardSteps(steps, ctx, detail);

            // 6d. The flags the mission's kerbals planted.
            AddFlagSteps(steps, ctx);

            // 7. The mission's include set: rows of intervals it excludes are not its story.
            steps = DropExcludedSteps(steps, structure, excludedIntervalKeys, out int excludedRows);

            // 8. Deterministic chronological sort, then the simultaneous collapse.
            steps.Sort(CompareStep);
            steps = CollapseSimultaneous(steps);

            if (!SuppressLogging)
                ParsekLog.Verbose("Mission",
                    $"BuildStructureList: tree={tree.Id ?? "<null>"} steps={steps.Count} " +
                    $"launch={CountKind(steps, StructureStepKind.Launch)} " +
                    $"staging={CountKind(steps, StructureStepKind.Staging)} " +
                    $"sep={CountKind(steps, StructureStepKind.Separation)} " +
                    $"dock={CountKind(steps, StructureStepKind.Dock)} " +
                    $"undock={CountKind(steps, StructureStepKind.Undock)} " +
                    $"eva={CountKind(steps, StructureStepKind.Eva)} " +
                    $"terminal={CountKind(steps, StructureStepKind.Terminal)} " +
                    $"partAction={CountKind(steps, StructureStepKind.PartAction)} " +
                    $"science={CountKind(steps, StructureStepKind.Science)} " +
                    $"flag={CountKind(steps, StructureStepKind.Flag)} " +
                    $"actions: shown={ctx.ActionEvents} redundant={ctx.SkippedRedundantActions} " +
                    $"closeOut={ctx.SkippedCloseOutActions} engineGaps={ctx.MergedEngineGaps} engineBlips={ctx.MergedEngineBlips} " +
                    $"engineFirings={ctx.EngineFirings} engineFiringsAcross={ctx.EngineFiringsAcrossRecordings} " +
                    $"engineFiringsToCloseOut={ctx.EngineFiringsToCloseOut} " +
                    $"engineRunRows={ctx.EngineRunRows} engineRunGrouped={ctx.EngineRunGroupedRows} " +
                    $"credits={ctx.ScienceCredits} " +
                    $"dataMoves={ctx.DataMoves} dataTwins={ctx.SkippedDataMoveTwins} dataAboard={ctx.DataAboardRows} " +
                    $"dataOtherVesselRenamed={ctx.CounterpartNamesCurrent} " +
                    $"flagTwins={ctx.SkippedFlagDuplicates} " +
                    $"partEvents: seeds={ctx.SkippedSeeds} debris={ctx.SkippedDebris} " +
                    $"dockCoupling={ctx.SkippedDockCoupling} duplicates={ctx.SkippedDuplicates} " +
                    $"rootDecoupled={ctx.SkippedRootDecoupled} " +
                    $"absorbed={ctx.AbsorbedCount} loose={loose.Count} " +
                    $"mergedEndsSkipped={ctx.SkippedMergedEnds} " +
                    $"continuedEndsSkipped={ctx.SkippedContinuedEnds} " +
                    $"ownSideRows={ctx.OwnSideRows} " +
                    $"excludedKeys={(excludedIntervalKeys != null ? excludedIntervalKeys.Count : 0)} " +
                    $"excludedRows={excludedRows}");
            return steps;
        }

        /// <summary>
        /// Drops the rows a mission excludes. A row concerns one leg (its
        /// <see cref="StructureStep.RecordingId"/>) at one UT; the composition intervals that
        /// cover it are the intervals of every through-line holding that leg whose span holds
        /// the UT (closed at both ends, so a row on an interval boundary - a separation, a dock
        /// - is covered by the interval on each side). The row stays when ANY covering interval
        /// is included (<see cref="MissionIntervalSelection.IsIntervalIncluded"/>, the predicate
        /// the Missions vessel rows read) and when nothing covers it (a row the selection cannot
        /// speak about is never hidden). Pure apart from the composition / through-line builders
        /// it calls, which are themselves pure.
        /// </summary>
        internal static List<StructureStep> DropExcludedSteps(
            List<StructureStep> steps, MissionStructure structure,
            ICollection<string> excludedIntervalKeys, out int dropped)
        {
            dropped = 0;
            if (steps == null || steps.Count == 0 || structure == null
                || excludedIntervalKeys == null || excludedIntervalKeys.Count == 0)
                return steps;

            var intervals = new List<MissionCompositionNode>();
            List<MissionCompositionNode> roots = MissionCompositionBuilder.Build(structure);
            for (int i = 0; i < roots.Count; i++)
                CollectSelectableIntervals(roots[i], intervals);

            // One leg can sit on two through-lines (a same-tree dock's merged child is walked by
            // both parents), and the composition awards its intervals to only one of them, so
            // every containing head is a candidate owner.
            MissionThroughLineView view = MissionThroughLineBuilder.Build(structure);
            var headsByLeg = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (MissionThroughLine line in view.ByHeadId.Values)
            {
                for (int m = 0; m < line.MemberLegIds.Count; m++)
                {
                    string legId = line.MemberLegIds[m];
                    if (legId == null) continue;
                    if (!headsByLeg.TryGetValue(legId, out List<string> heads))
                    {
                        heads = new List<string>(1);
                        headsByLeg[legId] = heads;
                    }
                    heads.Add(line.HeadLegId);
                }
            }

            var kept = new List<StructureStep>(steps.Count);
            for (int i = 0; i < steps.Count; i++)
            {
                if (IsStepIncluded(steps[i], headsByLeg, intervals, excludedIntervalKeys))
                    kept.Add(steps[i]);
                else
                    dropped++;
            }
            return kept;
        }

        private static bool IsStepIncluded(
            StructureStep step, Dictionary<string, List<string>> headsByLeg,
            List<MissionCompositionNode> intervals, ICollection<string> excludedIntervalKeys)
        {
            if (string.IsNullOrEmpty(step.RecordingId)
                || !headsByLeg.TryGetValue(step.RecordingId, out List<string> heads))
                return true;
            bool covered = false;
            for (int i = 0; i < intervals.Count; i++)
            {
                MissionCompositionNode node = intervals[i];
                if (!heads.Contains(node.OwnerHeadId)) continue;
                if (step.UT < node.StartUT - MissionPresentation.PeelUtEpsilon
                    || step.UT > node.EndUT + MissionPresentation.PeelUtEpsilon)
                    continue;
                covered = true;
                if (MissionIntervalSelection.IsIntervalIncluded(node, excludedIntervalKeys))
                    return true;
            }
            return !covered;
        }

        private static void CollectSelectableIntervals(
            MissionCompositionNode node, List<MissionCompositionNode> into)
        {
            if (node == null) return;
            if (node.IsSelectable && !string.IsNullOrEmpty(node.OwnerHeadId))
                into.Add(node);
            for (int i = 0; i < node.Children.Count; i++)
                CollectSelectableIntervals(node.Children[i], into);
        }

        // ------------------------------------------------------------------
        // Build state
        // ------------------------------------------------------------------

        private sealed class BuildContext
        {
            internal readonly RecordingTree Tree;
            internal readonly MissionStructure Structure;
            internal readonly MissionCountingFlight Counting;
            private readonly Func<string, string> partTitleResolver;
            internal readonly Func<BranchPoint, string, string> MergePartnerResolver;
            private readonly IReadOnlyDictionary<string, string> vesselNames;
            private readonly ICollection<string> partnerLegIds;
            private readonly Dictionary<string, string> titleCache =
                new Dictionary<string, string>(StringComparer.Ordinal);

            internal readonly Dictionary<string, BranchPoint> BranchPointsById =
                new Dictionary<string, BranchPoint>(StringComparer.Ordinal);

            // recording id -> the recordings it continues (branch parents + chain predecessor).
            internal readonly Dictionary<string, List<string>> Predecessors =
                new Dictionary<string, List<string>>(StringComparer.Ordinal);

            internal int SkippedSeeds;
            internal int SkippedDebris;
            internal int SkippedDockCoupling;
            internal int SkippedDuplicates;
            internal int SkippedRootDecoupled;
            internal int AbsorbedCount;
            internal int SkippedMergedEnds;
            internal int SkippedContinuedEnds;
            internal int OwnSideRows;
            internal int ActionEvents;
            internal int SkippedRedundantActions;
            internal int SkippedCloseOutActions;
            internal int ScienceCredits;
            internal int MergedEngineGaps;
            internal int MergedEngineBlips;
            internal int EngineFirings;
            internal int EngineFiringsAcrossRecordings;
            internal int EngineFiringsToCloseOut;
            internal int EngineRunRows;
            internal int EngineRunGroupedRows;
            internal int DataMoves;
            // Moves whose stored counterpart vessel name a row shows as the vessel's current one.
            internal int CounterpartNamesCurrent;
            internal int SkippedDataMoveTwins;
            internal int DataAboardRows;
            internal int SkippedFlagDuplicates;

            internal BuildContext(RecordingTree tree, MissionStructure structure,
                Func<string, string> partTitleResolver,
                Func<BranchPoint, string, string> mergePartnerResolver,
                IReadOnlyDictionary<string, string> vesselNames,
                ICollection<string> partnerLegIds,
                MissionCountingFlight counting = null)
            {
                Tree = tree;
                Counting = counting;
                Structure = structure;
                this.partTitleResolver = partTitleResolver;
                MergePartnerResolver = mergePartnerResolver;
                this.vesselNames = vesselNames;
                this.partnerLegIds = partnerLegIds;
                IndexPredecessors();
            }

            // The first id that is a controlled, non-debris leg of THIS mission (not another
            // mission's vessel per the naming pass). Null when no partner set was given:
            // without it the two sides cannot be told apart.
            internal string FirstOwn(List<string> ids)
                => FirstOwnLeg(Structure, ids, partnerLegIds);

            internal ICollection<string> PartnerLegIds => partnerLegIds;

            internal bool IsPartner(string id)
                => partnerLegIds != null && id != null && partnerLegIds.Contains(id);

            internal Recording Rec(string id)
                => id != null && Tree.Recordings != null
                   && Tree.Recordings.TryGetValue(id, out Recording r) ? r : null;

            internal MissionLeg Leg(string id)
                => id != null && Structure.LegsById.TryGetValue(id, out MissionLeg l) ? l : null;

            // The vessel name a row about this recording shows: the shared mission vessel
            // name (numbered, or the partner phrase) when the naming pass gave one, the leg
            // label for any other controlled leg, else the recording's own vessel name.
            internal string VesselOf(string recordingId)
            {
                if (recordingId != null && vesselNames != null
                    && vesselNames.TryGetValue(recordingId, out string named)
                    && !string.IsNullOrEmpty(named))
                    return named;
                MissionLeg leg = Leg(recordingId);
                if (leg != null) return LegLabel(leg);
                Recording rec = Rec(recordingId);
                if (rec == null) return "";
                if (!string.IsNullOrEmpty(rec.EvaCrewName)) return rec.EvaCrewName;
                return string.IsNullOrEmpty(rec.VesselName) ? "(vessel)" : rec.VesselName;
            }

            internal string Title(string partName)
            {
                string key = partName ?? "";
                if (titleCache.TryGetValue(key, out string cached))
                    return cached;
                string title = null;
                if (partTitleResolver != null && key.Length > 0)
                {
                    try { title = partTitleResolver(key); }
                    catch (Exception) { title = null; }
                    // Stock part titles can carry trailing spaces (the goo canister's does),
                    // which would double the space before a row's parenthesis.
                    if (title != null) title = title.Trim();
                }
                if (string.IsNullOrEmpty(title))
                    title = key.Length > 0 ? key : "part";
                titleCache[key] = title;
                return title;
            }

            private void IndexPredecessors()
            {
                if (Tree.BranchPoints != null)
                {
                    foreach (BranchPoint bp in Tree.BranchPoints)
                    {
                        if (bp != null && !string.IsNullOrEmpty(bp.Id))
                            BranchPointsById[bp.Id] = bp;
                        if (bp?.ChildRecordingIds == null || bp.ParentRecordingIds == null) continue;
                        foreach (string child in bp.ChildRecordingIds)
                        {
                            if (child == null) continue;
                            AddPredecessors(child, bp.ParentRecordingIds);
                        }
                    }
                }
                if (Counting != null)
                    foreach (MissionReflight r in Counting.Reflights)
                        if (r.KeptBeforeId != null)
                            AddPredecessors(r.ForkHeadId, new List<string> { r.KeptBeforeId });
                if (Tree.Recordings == null) return;
                // Chain segments: a segment continues the previous segment of its chain.
                var byChain = new Dictionary<string, Dictionary<int, string>>(StringComparer.Ordinal);
                foreach (Recording r in Tree.Recordings.Values)
                {
                    if (r == null || string.IsNullOrEmpty(r.ChainId) || r.ChainIndex < 0) continue;
                    if (!byChain.TryGetValue(r.ChainId, out Dictionary<int, string> seg))
                    {
                        seg = new Dictionary<int, string>();
                        byChain[r.ChainId] = seg;
                    }
                    seg[r.ChainIndex] = r.RecordingId;
                }
                foreach (Recording r in Tree.Recordings.Values)
                {
                    if (r == null || string.IsNullOrEmpty(r.ChainId) || r.ChainIndex <= 0) continue;
                    if (byChain.TryGetValue(r.ChainId, out Dictionary<int, string> seg)
                        && seg.TryGetValue(RecordingChainQueries.PreviousChainIndexBefore(r, Tree.Recordings), out string prev))
                        AddPredecessors(r.RecordingId, new List<string> { prev });
                }
            }

            private void AddPredecessors(string child, List<string> parents)
            {
                if (!Predecessors.TryGetValue(child, out List<string> list))
                {
                    list = new List<string>();
                    Predecessors[child] = list;
                }
                foreach (string p in parents)
                    if (p != null && !string.Equals(p, child, StringComparison.Ordinal) && !list.Contains(p))
                        list.Add(p);
            }

            // True when the recording continues another one (split child or chain segment).
            internal bool IsContinuation(Recording rec)
                => rec != null
                   && (!string.IsNullOrEmpty(rec.ParentBranchPointId)
                       || rec.ChainIndex > 0
                       || Predecessors.ContainsKey(rec.RecordingId ?? ""));

            // True when (type, pid) already happened on an ancestor recording at or before
            // ut: a permanent part state changes once per physical part along one lineage,
            // so a repeat on a descendant is a re-statement of state, not a new event.
            internal bool AncestorAlreadyHad(Recording rec, PartEvent pe)
            {
                if (rec == null || !Predecessors.ContainsKey(rec.RecordingId ?? "")) return false;
                var visited = new HashSet<string>(StringComparer.Ordinal) { rec.RecordingId };
                var stack = new Stack<string>(Predecessors[rec.RecordingId]);
                while (stack.Count > 0)
                {
                    string id = stack.Pop();
                    if (id == null || !visited.Add(id)) continue;
                    Recording a = Rec(id);
                    if (a?.PartEvents != null)
                    {
                        for (int i = 0; i < a.PartEvents.Count; i++)
                        {
                            PartEvent x = a.PartEvents[i];
                            if (x.eventType == pe.eventType
                                && x.partPersistentId == pe.partPersistentId
                                && x.ut <= pe.ut + RootSeedSeconds)
                                return true;
                        }
                    }
                    if (Predecessors.TryGetValue(id, out List<string> more))
                        foreach (string m in more) stack.Push(m);
                }
                return false;
            }
        }

        private struct CandidateEvent
        {
            internal Recording Rec;
            internal PartEvent Event;
        }

        // ------------------------------------------------------------------
        // Phases
        // ------------------------------------------------------------------

        private static void AddLaunchSteps(List<StructureStep> steps, BuildContext ctx)
        {
            foreach (var rootId in ctx.Structure.RootLegIds)
            {
                MissionLeg leg = ctx.Leg(rootId);
                if (leg == null) continue;
                Recording replaced = ctx.Counting?.ReplacedLaunchOf(rootId);
                Recording rec = replaced ?? ctx.Rec(rootId);
                // Location biome slot = the launch-site name when launched from a site, else
                // the start biome; a leg that began in orbit reads "<body> orbit".
                string location = StructureLocationFormatter.Missing;
                if (rec != null)
                {
                    if (!string.IsNullOrEmpty(rec.LaunchSiteName))
                        location = StructureLocationFormatter.BodyBiome(rec.StartBodyName, rec.LaunchSiteName);
                    else if (string.Equals(rec.StartSituation, "Orbiting", StringComparison.Ordinal))
                        location = StructureLocationFormatter.Orbit(rec.StartBodyName);
                    else
                        location = StructureLocationFormatter.BodyBiome(rec.StartBodyName, rec.StartBiome);
                }
                steps.Add(new StructureStep
                {
                    UT = replaced != null ? replaced.StartUT : leg.StartUT,
                    Kind = StructureStepKind.Launch,
                    Label = !string.IsNullOrEmpty(leg.EvaCrewName) ? "EVA " + leg.EvaCrewName
                        : leg.StartsWithoutLaunch ? "Start" : "Launch",
                    Location = location,
                    VesselName = ctx.VesselOf(rootId),
                    RecordingId = rootId
                });
            }
        }

        private static void AddFlownAgainSteps(List<StructureStep> steps, BuildContext ctx)
        {
            if (ctx.Counting == null) return;
            foreach (MissionReflight r in ctx.Counting.Reflights)
            {
                if (ctx.Leg(r.ForkHeadId) == null) continue;
                steps.Add(new StructureStep
                {
                    UT = r.UT,
                    Kind = StructureStepKind.FlownAgain,
                    Label = MissionCountingFlight.FlownAgainText,
                    Location = StructureLocationFormatter.AtRecording(ctx.Rec(r.ForkHeadId), r.UT),
                    VesselName = ctx.VesselOf(r.ForkHeadId),
                    RecordingId = r.ForkHeadId
                });
            }
        }

        // Collects the staging-type part events a reader should see, in RecordingId order so
        // the surviving duplicate is stable across save/load (Dictionary enumeration order
        // is not). Drops: every part event on a debris recording (a debris piece's own
        // breakup is not the mission's staging), seeds (state re-statements at a continuing
        // segment's start, or a root's start-UT jettison seed), the port / pod coupling
        // events of a Dock / Undock / Board, and cross-recording duplicates of one physical
        // event (UT-tolerant: a same-(pid, kind) event FAR apart is a distinct staging of a
        // craft-baked PID, e.g. a Re-Fly fork, and survives).
        private static List<CandidateEvent> CollectCandidateEvents(BuildContext ctx)
        {
            var result = new List<CandidateEvent>();
            if (ctx.Tree.Recordings == null) return result;

            var mergeBps = new List<BranchPoint>();
            if (ctx.Tree.BranchPoints != null)
                foreach (BranchPoint bp in ctx.Tree.BranchPoints)
                    if (bp != null && (bp.Type == BranchPointType.Dock
                                       || bp.Type == BranchPointType.Undock
                                       || bp.Type == BranchPointType.Board))
                        mergeBps.Add(bp);

            var seenUts = new Dictionary<string, List<double>>(StringComparer.Ordinal);
            var orderedRecs = new List<Recording>(ctx.Tree.Recordings.Values);
            orderedRecs.Sort((a, b) => string.CompareOrdinal(a?.RecordingId, b?.RecordingId));
            foreach (Recording rec in orderedRecs)
            {
                if (rec?.PartEvents == null) continue;
                bool continuation = ctx.IsContinuation(rec);
                uint rootPid = 0u;
                bool rootPidRead = false;
                foreach (PartEvent pe in rec.PartEvents)
                {
                    if (!IsStagingEvent(pe.eventType)) continue;
                    if (rec.IsDebris)
                    {
                        ctx.SkippedDebris++;
                        continue;
                    }
                    if (pe.eventType == PartEventType.Decoupled)
                    {
                        if (!rootPidRead)
                        {
                            rootPid = RootPartDecouple.ReadRecordingRootPartPid(rec);
                            rootPidRead = true;
                        }
                        if (RootPartDecouple.IsRootPartDecoupled(pe, rootPid))
                        {
                            ctx.SkippedRootDecoupled++;
                            continue;
                        }
                    }
                    if (IsSeed(ctx, rec, pe, continuation))
                    {
                        ctx.SkippedSeeds++;
                        continue;
                    }
                    if (IsDockCoupling(mergeBps, rec, pe))
                    {
                        ctx.SkippedDockCoupling++;
                        continue;
                    }

                    string key = (int)pe.eventType + "|" + pe.partPersistentId.ToString(CultureInfo.InvariantCulture);
                    if (!seenUts.TryGetValue(key, out List<double> uts))
                    {
                        uts = new List<double>();
                        seenUts[key] = uts;
                    }
                    bool duplicate = false;
                    for (int u = 0; u < uts.Count; u++)
                    {
                        if (Math.Abs(uts[u] - pe.ut) <= StagingDedupToleranceSeconds)
                        {
                            duplicate = true;
                            break;
                        }
                    }
                    if (duplicate)
                    {
                        ctx.SkippedDuplicates++;
                        continue;
                    }
                    uts.Add(pe.ut);
                    result.Add(new CandidateEvent { Rec = rec, Event = pe });
                }
            }
            return result;
        }

        internal static bool IsSeedEvent(Recording rec, PartEvent pe, bool continuation)
        {
            if (rec == null) return false;
            double sinceStart = pe.ut - rec.StartUT;
            if (continuation)
                return Math.Abs(sinceStart) <= ContinuationSeedEpsilonSeconds;
            return pe.eventType != PartEventType.Decoupled
                   && Math.Abs(sinceStart) <= RootSeedSeconds;
        }

        // Seed = at the continuing segment's exact start, at the exact UT of the branch point
        // that created it (the recorder seeds when it attaches, and a recording's start can be
        // backfilled to an earlier trajectory point than that), a root's start-UT jettison, or
        // a re-statement of a state an ancestor already recorded for the same part (the
        // background recorder's loaded-physics seed lands a fraction of a second after the
        // split, and only this lineage check tells it from a real jettison).
        private static bool IsSeed(BuildContext ctx, Recording rec, PartEvent pe, bool continuation)
        {
            if (IsSeedEvent(rec, pe, continuation)) return true;
            if (!continuation) return false;
            if (!string.IsNullOrEmpty(rec.ParentBranchPointId)
                && ctx.BranchPointsById.TryGetValue(rec.ParentBranchPointId, out BranchPoint origin)
                && Math.Abs(pe.ut - origin.UT) <= ContinuationSeedEpsilonSeconds)
                return true;
            return ctx.AncestorAlreadyHad(rec, pe);
        }

        private static bool IsDockCoupling(List<BranchPoint> mergeBps, Recording rec, PartEvent pe)
        {
            for (int i = 0; i < mergeBps.Count; i++)
            {
                BranchPoint bp = mergeBps[i];
                if (Math.Abs(pe.ut - bp.UT) > DockEventPartWindowSeconds) continue;
                if (Contains(bp.ParentRecordingIds, rec.RecordingId)
                    || Contains(bp.ChildRecordingIds, rec.RecordingId))
                    return true;
            }
            return false;
        }

        private static bool IsSplitBranch(BranchPoint bp)
            => bp != null && (bp.Type == BranchPointType.JointBreak || bp.Type == BranchPointType.Breakup);

        private static double StageMomentSeconds(BranchPoint bp)
            => bp.CoalesceWindow > 0 ? bp.CoalesceWindow : DefaultStageMomentSeconds;

        // Each candidate joins the nearest split branch point that covers it: one on its own
        // recording within that branch point's coalesce window (the recorder grouped exactly
        // these into it), or the branch point whose stored decoupler PID it is. A branch
        // point is one physics moment, so two ripple stages half a second apart stay two
        // branch points and two rows.
        // The recording an event sits on owns the stage when it is one of the branch point's
        // parents, or the adjacent segment of a parent's chain: a split cut can fall inside the
        // stage's moment, leaving a same-moment part event on the segment just before or just
        // after the one the branch point names (SplitParentLinks gives the branch point the
        // segment that holds its UT). When the load repair had to stop (an ambiguous or
        // data-less next segment, or a next segment the branch point itself created), the
        // branch point can still name an earlier segment that ended before it; then any later
        // segment of that chain owns its events, as it did before the repair existed.
        private static bool IsStageOwner(BuildContext ctx, BranchPoint bp, Recording rec)
        {
            if (rec == null || bp.ParentRecordingIds == null) return false;
            if (Contains(bp.ParentRecordingIds, rec.RecordingId)) return true;
            if (string.IsNullOrEmpty(rec.ChainId) || rec.ChainIndex < 0) return false;
            for (int i = 0; i < bp.ParentRecordingIds.Count; i++)
            {
                Recording parent = ctx.Rec(bp.ParentRecordingIds[i]);
                if (parent == null
                    || !string.Equals(parent.ChainId, rec.ChainId, StringComparison.Ordinal)
                    || parent.ChainBranch != rec.ChainBranch
                    || parent.ChainIndex < 0)
                    continue;
                if (Math.Abs(parent.ChainIndex - rec.ChainIndex) == 1)
                    return true;
                if (rec.ChainIndex > parent.ChainIndex
                    && bp.UT > parent.EndUT + SplitParentLinks.SegmentEndToleranceSeconds)
                    return true;
            }
            return false;
        }

        private static void AssignToStages(BuildContext ctx, List<CandidateEvent> candidates,
            Dictionary<BranchPoint, List<CandidateEvent>> absorbed, List<CandidateEvent> loose)
        {
            var splits = new List<BranchPoint>();
            if (ctx.Tree.BranchPoints != null)
                foreach (BranchPoint bp in ctx.Tree.BranchPoints)
                    if (IsSplitBranch(bp)) splits.Add(bp);

            foreach (CandidateEvent c in candidates)
            {
                BranchPoint best = null;
                double bestDt = double.MaxValue;
                for (int i = 0; i < splits.Count; i++)
                {
                    BranchPoint bp = splits[i];
                    double dt = Math.Abs(c.Event.ut - bp.UT);
                    bool onOwner = IsStageOwner(ctx, bp, c.Rec)
                                   && dt <= StageMomentSeconds(bp);
                    bool ownDecoupler = c.Event.eventType == PartEventType.Decoupled
                                        && bp.DecouplerPartId != 0
                                        && bp.DecouplerPartId == c.Event.partPersistentId
                                        && dt <= StagingDedupToleranceSeconds;
                    if (!onOwner && !ownDecoupler) continue;
                    if (dt < bestDt
                        || (dt == bestDt && string.CompareOrdinal(bp.Id, best?.Id) < 0))
                    {
                        best = bp;
                        bestDt = dt;
                    }
                }
                if (best == null)
                {
                    loose.Add(c);
                    continue;
                }
                if (!absorbed.TryGetValue(best, out List<CandidateEvent> list))
                {
                    list = new List<CandidateEvent>();
                    absorbed[best] = list;
                }
                list.Add(c);
                ctx.AbsorbedCount++;
            }
        }

        private static void AddBranchPointSteps(List<StructureStep> steps, BuildContext ctx,
            Dictionary<BranchPoint, List<CandidateEvent>> absorbed)
        {
            if (ctx.Tree.BranchPoints == null) return;
            foreach (BranchPoint bp in ctx.Tree.BranchPoints)
            {
                if (bp == null) continue;
                // Launch is the root step; VesselSwitchContinuation is an observation
                // boundary, not a physical event; Terminal is surfaced via the leg pass.
                if (bp.Type == BranchPointType.Launch
                    || bp.Type == BranchPointType.VesselSwitchContinuation
                    || bp.Type == BranchPointType.Terminal)
                    continue;

                absorbed.TryGetValue(bp, out List<CandidateEvent> parts);
                if (IsSplitBranch(bp))
                    AddSplitStep(steps, ctx, bp, parts);
                else
                    AddOtherBranchStep(steps, ctx, bp);
            }
        }

        // A split: with a controlled child it is a Separation naming the piece that left;
        // debris-only it is ONE stage row naming the parts that let go.
        private static void AddSplitStep(List<StructureStep> steps, BuildContext ctx,
            BranchPoint bp, List<CandidateEvent> parts)
        {
            string parentId = FirstInTree(bp.ParentRecordingIds, ctx);
            string ownerId = FirstControlled(bp.ParentRecordingIds, ctx.Structure) ?? parentId;
            Recording owner = ctx.Rec(ownerId);
            string cause = bp.SplitCause ?? bp.BreakupCause;
            string eventWord = MissionCompositionBuilder.BranchEventName(bp.Type, cause);

            var controlledChildren = new List<string>();
            if (bp.ChildRecordingIds != null)
                foreach (string id in bp.ChildRecordingIds)
                    if (id != null && ctx.Structure.LegsById.ContainsKey(id))
                        controlledChildren.Add(id);

            if (controlledChildren.Count > 0)
            {
                var names = new List<string>();
                foreach (string id in controlledChildren)
                {
                    string n = ctx.VesselOf(id);
                    if (!string.IsNullOrEmpty(n) && !names.Contains(n)) names.Add(n);
                }
                // Location: the child began AT the event, so its captured start context is
                // the event's; a child that captured nothing falls back to the owner, which
                // only keeps its body once past its own start.
                Recording child = ctx.Rec(controlledChildren[0]);
                string location = StructureLocationFormatter.HasStartContext(child)
                    ? StructureLocationFormatter.AtRecording(child, child.StartUT)
                    : StructureLocationFormatter.AtRecording(owner, bp.UT);
                string full = names.Count > 0
                    ? eventWord + " (" + string.Join(", ", names.ToArray()) + ")"
                    : eventWord;
                string shortLabel = names.Count > 0
                    ? ShortenList(eventWord, names)
                    : eventWord;
                steps.Add(new StructureStep
                {
                    UT = bp.UT,
                    Kind = StructureStepKind.Separation,
                    Label = shortLabel,
                    Tooltip = shortLabel == full ? null : full,
                    Location = location,
                    VesselName = ownerId != null ? ctx.VesselOf(ownerId) : "",
                    RecordingId = ownerId
                });
                return;
            }

            // Debris-only: the stage.
            var decouplers = new List<CandidateEvent>();
            if (parts != null)
            {
                var seenPids = new HashSet<uint>();
                foreach (CandidateEvent c in parts)
                    if (c.Event.eventType == PartEventType.Decoupled && seenPids.Add(c.Event.partPersistentId))
                        decouplers.Add(c);
            }
            int pieces = bp.DebrisCount > 0
                ? bp.DebrisCount
                : (bp.ChildRecordingIds != null && bp.ChildRecordingIds.Count > 0
                    ? bp.ChildRecordingIds.Count
                    : decouplers.Count);
            List<string> groups = TitleGroups(ctx, decouplers);
            bool isStaging = cause == null || string.Equals(cause, "DECOUPLE", StringComparison.Ordinal);
            string head = isStaging ? "Staged" : eventWord;
            if (pieces > 0) head += ": " + FormatPieces(pieces);
            string fullLabel = groups.Count > 0 ? head + " (" + string.Join(", ", groups.ToArray()) + ")" : head;
            string label = groups.Count > 0 ? ShortenList(head, groups) : head;
            steps.Add(new StructureStep
            {
                UT = bp.UT,
                Kind = isStaging ? StructureStepKind.Staging : StructureStepKind.Separation,
                Label = label,
                Tooltip = label == fullLabel ? null : fullLabel,
                Location = StructureLocationFormatter.AtRecording(owner, bp.UT),
                VesselName = ownerId != null ? ctx.VesselOf(ownerId) : "",
                RecordingId = ownerId,
                SortPid = bp.DecouplerPartId
            });
        }

        // Dock / Undock / Board / EVA / placed-part rows.
        private static void AddOtherBranchStep(List<StructureStep> steps, BuildContext ctx, BranchPoint bp)
        {
            // The event's leg = the acting / continuing vessel (parent first): the row's
            // identity for the include filter and the collapse. Location = the
            // event-coincident recording (the CHILD branch created at the event, whose
            // captured start context IS the event's). The Vessel column of a Dock / Undock
            // is this mission's own ship when the naming pass can tell the sides apart
            // (ResolveOwnSide), else the event's leg.
            string vesselId = FirstControlled(bp.ParentRecordingIds, ctx.Structure)
                ?? FirstControlled(bp.ChildRecordingIds, ctx.Structure);
            string locId = FirstControlled(bp.ChildRecordingIds, ctx.Structure)
                ?? FirstControlled(bp.ParentRecordingIds, ctx.Structure);
            string cause = bp.SplitCause ?? bp.BreakupCause;
            string eventWord = MissionCompositionBuilder.BranchEventName(bp.Type, cause);

            string viewerId = vesselId;
            string partner = null;
            if (bp.Type == BranchPointType.Dock || bp.Type == BranchPointType.Undock)
            {
                if (ResolveOwnSide(ctx, bp, vesselId, out string ownId, out string otherSide))
                {
                    viewerId = ownId;
                    partner = otherSide;
                    ctx.OwnSideRows++;
                }
                else if (bp.Type == BranchPointType.Dock)
                {
                    partner = DescribeMergePartner(ctx, bp, vesselId);
                }
                else
                {
                    partner = DescribeUndockPartner(ctx, bp);
                }
            }

            Recording locRec = ctx.Rec(locId);
            string location = locRec != null && StructureLocationFormatter.HasStartContext(locRec)
                && Contains(bp.ChildRecordingIds, locId)
                ? StructureLocationFormatter.AtRecording(locRec, locRec.StartUT)
                : StructureLocationFormatter.AtRecording(locRec, bp.UT);

            // The row is the ship's: the base's own row reads "Built a ship".
            if (bp.IsShipyardBuild)
            {
                eventWord = ProfileLabels.BuiltBare;
                partner = JoinVesselNames(ctx, bp.ChildRecordingIds, null);
            }

            string full = string.IsNullOrEmpty(partner) ? eventWord : eventWord + " (" + partner + ")";
            string label = full.Length <= EventCellCharBudget ? full : eventWord + " (...)";
            steps.Add(new StructureStep
            {
                UT = bp.UT,
                Kind = ClassifyBranch(bp.Type),
                Label = label,
                Tooltip = label == full ? null : full,
                Location = location,
                VesselName = viewerId != null ? ctx.VesselOf(viewerId) : "",
                RecordingId = vesselId
            });
        }

        /// <summary>
        /// The mission's own side of a Dock / Undock whose event leg is ANOTHER mission's
        /// vessel. KSP keeps one identity for a docked pair, often the partner's, so the
        /// combined vessel that undocks reads as the partner; the row is still this mission's
        /// ship undocking. Dock: the first own parent, else the first own child (the partner
        /// docked into this ship), the label naming the other side. Undock: the first own
        /// child, the label naming the other children (the partner's half), or the combined
        /// vessel when no other child was recorded. False - the caller keeps the structural
        /// attribution - when the event leg is this mission's own (the passive side reads as
        /// before: the vessel that stayed in the Vessel column, the piece that left in the
        /// label), when there is no partner set, or when no own side exists.
        /// </summary>
        private static bool ResolveOwnSide(BuildContext ctx, BranchPoint bp, string eventLegId,
            out string ownId, out string otherSide)
        {
            ownId = null;
            otherSide = null;
            if (eventLegId == null || !ctx.IsPartner(eventLegId))
                return false;

            if (bp.Type == BranchPointType.Dock)
            {
                string ownParent = ctx.FirstOwn(bp.ParentRecordingIds);
                if (ownParent != null)
                {
                    ownId = ownParent;
                    otherSide = DescribeMergePartner(ctx, bp, ownParent);
                    return true;
                }
                string ownChild = ctx.FirstOwn(bp.ChildRecordingIds);
                if (ownChild == null)
                    return false;
                ownId = ownChild;
                otherSide = JoinVesselNames(ctx, bp.ParentRecordingIds, ownChild);
                return true;
            }

            string own = ResolveUndockOwnChild(ctx.Structure, eventLegId, bp.ChildRecordingIds,
                ctx.PartnerLegIds);
            if (own == null)
                return false;
            ownId = own;
            otherSide = JoinVesselNames(ctx, bp.ChildRecordingIds, own) ?? ctx.VesselOf(eventLegId);
            return true;
        }

        /// <summary>
        /// The first id that is a leg of <paramref name="structure"/> (a controlled, non-debris
        /// recording: debris never becomes a leg) and not another mission's vessel per the
        /// naming pass's <paramref name="partnerLegIds"/>. Null when no partner set is given:
        /// without it the two sides cannot be told apart. Shared by the Log's
        /// <see cref="ResolveOwnSide"/> and the Missions tab's vessel rows
        /// (<see cref="MissionVesselRowBuilder.ResolveUndockSides"/>). Pure.
        /// </summary>
        internal static string FirstOwnLeg(MissionStructure structure, IList<string> ids,
            ICollection<string> partnerLegIds)
        {
            if (structure == null || partnerLegIds == null || ids == null) return null;
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                if (id == null || !structure.LegsById.ContainsKey(id)) continue;
                if (!partnerLegIds.Contains(id)) return id;
            }
            return null;
        }

        /// <summary>
        /// The mission's own side of an undock whose undocking leg <paramref name="eventLegId"/>
        /// (the docked pair) is another mission's vessel: the first own child. Null when the
        /// undocking leg is this mission's own (the passive side: the ship that stayed is the
        /// pair's identity), when there is no partner set, or when no own child was recorded.
        /// The one own-side rule both the Log's Undock row and the Missions vessel rows read.
        /// Pure.
        /// </summary>
        internal static string ResolveUndockOwnChild(MissionStructure structure, string eventLegId,
            IList<string> childIds, ICollection<string> partnerLegIds)
        {
            if (eventLegId == null || partnerLegIds == null || !partnerLegIds.Contains(eventLegId))
                return null;
            return FirstOwnLeg(structure, childIds, partnerLegIds);
        }

        // The distinct names of the controlled, non-debris ids other than skipId; null if none.
        private static string JoinVesselNames(BuildContext ctx, List<string> ids, string skipId)
        {
            if (ids == null) return null;
            var names = new List<string>();
            foreach (string id in ids)
            {
                if (id == null || string.Equals(id, skipId, StringComparison.Ordinal)) continue;
                if (!ctx.Structure.LegsById.ContainsKey(id)) continue;
                Recording r = ctx.Rec(id);
                if (r != null && r.IsDebris) continue;
                string n = ctx.VesselOf(id);
                if (!string.IsNullOrEmpty(n) && !names.Contains(n)) names.Add(n);
            }
            return names.Count == 0 ? null : string.Join(", ", names.ToArray());
        }

        // The other side of a dock: a two-parent same-tree dock names the other parent;
        // otherwise the caller's resolver (the dock-event graph) answers, with the partner's
        // mission when it lives in another tree.
        private static string DescribeMergePartner(BuildContext ctx, BranchPoint bp, string viewerId)
        {
            if (bp.ParentRecordingIds != null && bp.ParentRecordingIds.Count == 2)
            {
                string a = bp.ParentRecordingIds[0];
                string b = bp.ParentRecordingIds[1];
                string other = string.Equals(a, viewerId, StringComparison.Ordinal) ? b
                    : string.Equals(b, viewerId, StringComparison.Ordinal) ? a : null;
                if (other != null && ctx.Rec(other) != null)
                    return ctx.VesselOf(other);
            }
            if (ctx.MergePartnerResolver == null) return null;
            try
            {
                string text = ctx.MergePartnerResolver(bp, viewerId);
                return string.IsNullOrEmpty(text) ? null : text;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// The other side of a Dock / Board branch point read off the dock-event graph:
        /// "Kerbal X (mission 'Kerbal X')" when the partner lives in another tree, the bare
        /// vessel name when it is inside this mission (<paramref name="treeId"/>), null when
        /// the graph cannot name it. A viewer that is not a participant falls back to the
        /// single parent. Pure over its parameters (the window passes the cached graph and
        /// the Missions tab's mission-name resolver).
        /// </summary>
        internal static string DescribeMergePartnerFromGraph(
            DockEventGraph graph, string treeId, BranchPoint bp, string viewerId,
            Func<string, string, string> missionNameResolver)
        {
            if (graph == null || bp == null || string.IsNullOrEmpty(bp.Id)) return null;
            if (!DockEventGraph.TryDescribePartner(
                    graph, bp.Id, viewerId, missionNameResolver, out DockPartnerDescription d))
            {
                if (bp.ParentRecordingIds == null || bp.ParentRecordingIds.Count != 1
                    || !DockEventGraph.TryDescribePartner(
                        graph, bp.Id, bp.ParentRecordingIds[0], missionNameResolver, out d))
                    return null;
            }
            bool sameTree = JoinedTreeId.HasPart(treeId, d.PartnerTreeId);
            return MissionChapters.FormatPartnerWithMission(
                d.PartnerVesselName, sameTree ? null : d.PartnerMissionName);
        }

        // The vessel(s) that left at an undock: the children that are NOT the parent's own
        // vessel continuing (same persistent id), named like the Missions vessel phrase.
        private static string DescribeUndockPartner(BuildContext ctx, BranchPoint bp)
        {
            if (bp.ChildRecordingIds == null || bp.ChildRecordingIds.Count == 0) return null;
            var parentPids = new HashSet<uint>();
            if (bp.ParentRecordingIds != null)
                foreach (string p in bp.ParentRecordingIds)
                {
                    Recording pr = ctx.Rec(p);
                    if (pr != null && pr.VesselPersistentId != 0) parentPids.Add(pr.VesselPersistentId);
                }
            var names = new List<string>();
            var firstSkipped = false;
            foreach (string id in bp.ChildRecordingIds)
            {
                Recording c = ctx.Rec(id);
                if (c == null || c.IsDebris) continue;
                bool continues = c.VesselPersistentId != 0 && parentPids.Contains(c.VesselPersistentId);
                if (parentPids.Count == 0 && !firstSkipped)
                {
                    // No identity to compare: the first child is taken as the continuing side.
                    firstSkipped = true;
                    continue;
                }
                if (continues) continue;
                string n = ctx.VesselOf(id);
                if (!string.IsNullOrEmpty(n) && !names.Contains(n)) names.Add(n);
            }
            return names.Count == 0 ? null : string.Join(", ", names.ToArray());
        }

        // Part events no branch point covers (a fairing deploy, a decouple the recorder
        // grouped into no branch point), grouped per recording and physics moment.
        private static void AddLooseStagingSteps(List<StructureStep> steps, BuildContext ctx,
            List<CandidateEvent> loose)
        {
            loose.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.Rec.RecordingId, b.Rec.RecordingId);
                if (c != 0) return c;
                c = a.Event.ut.CompareTo(b.Event.ut);
                return c != 0 ? c : a.Event.partPersistentId.CompareTo(b.Event.partPersistentId);
            });
            int i = 0;
            while (i < loose.Count)
            {
                CandidateEvent headEvt = loose[i];
                int j = i + 1;
                while (j < loose.Count
                       && string.Equals(loose[j].Rec.RecordingId, headEvt.Rec.RecordingId, StringComparison.Ordinal)
                       && loose[j].Event.ut - headEvt.Event.ut <= DefaultStageMomentSeconds)
                    j++;
                var group = loose.GetRange(i, j - i);
                steps.Add(BuildLooseStep(ctx, group));
                i = j;
            }
        }

        private static StructureStep BuildLooseStep(BuildContext ctx, List<CandidateEvent> group)
        {
            var decouplers = new List<CandidateEvent>();
            var jettisons = new List<CandidateEvent>();
            bool anyShroud = false, anyFairing = false;
            foreach (CandidateEvent c in group)
            {
                if (c.Event.eventType == PartEventType.Decoupled) decouplers.Add(c);
                else
                {
                    jettisons.Add(c);
                    if (c.Event.eventType == PartEventType.ShroudJettisoned) anyShroud = true;
                    else anyFairing = true;
                }
            }
            string head;
            List<string> groups;
            if (decouplers.Count > 0)
            {
                head = "Staged: " + FormatPieces(decouplers.Count);
                groups = TitleGroups(ctx, decouplers);
            }
            else
            {
                head = anyShroud && anyFairing ? "Jettisoned"
                    : anyShroud ? "Shroud jettisoned" : "Fairing jettisoned";
                groups = TitleGroups(ctx, jettisons);
            }
            string full = groups.Count > 0 ? head + " (" + string.Join(", ", groups.ToArray()) + ")" : head;
            string label = groups.Count > 0 ? ShortenList(head, groups) : head;
            Recording rec = group[0].Rec;
            return new StructureStep
            {
                UT = group[0].Event.ut,
                Kind = StructureStepKind.Staging,
                Label = label,
                Tooltip = label == full ? null : full,
                Location = StructureLocationFormatter.AtRecording(rec, group[0].Event.ut),
                VesselName = ctx.VesselOf(rec.RecordingId),
                RecordingId = rec.RecordingId,
                SortPid = group[0].Event.partPersistentId
            };
        }

        private static void AddTerminalSteps(List<StructureStep> steps, BuildContext ctx)
        {
            foreach (MissionLeg leg in ctx.Structure.LegsById.Values)
            {
                if (!leg.TerminalStateValue.HasValue) continue;
                // Only a vessel's LAST segment ends it: a chain segment the optimizer split
                // off can carry the terminal state the vessel had at the cut (a launch
                // head's SubOrbital at an atmosphere exit), and that is no ending.
                if (ContinuesInChain(ctx, leg))
                {
                    ctx.SkippedContinuedEnds++;
                    continue;
                }
                TerminalState term = leg.TerminalStateValue.Value;
                // A leg that ended by joining another already has its Docked / Boarded row.
                if (term == TerminalState.Docked || term == TerminalState.Boarded)
                {
                    ctx.SkippedMergedEnds++;
                    continue;
                }
                Recording rec = ctx.Rec(leg.RecordingId);
                steps.Add(new StructureStep
                {
                    UT = leg.EndUT,
                    Kind = StructureStepKind.Terminal,
                    Label = FormatEndLabel(term, leg.EndsEscaping),
                    Location = TerminalLocation(rec, term, leg.EndsEscaping),
                    VesselName = ctx.VesselOf(leg.RecordingId),
                    RecordingId = leg.RecordingId
                });
            }
        }

        // True when a later segment of the same vessel exists in the tree: the leg's sequence
        // successor, a higher ChainIndex of its ChainId, or the recording a Fly / Switch-To
        // continued it into (the vessel kept flying; the gap between is an on-rails coast).
        private static bool ContinuesInChain(BuildContext ctx, MissionLeg leg)
        {
            if (!string.IsNullOrEmpty(leg.SequenceNextId)) return true;
            if (HasSwitchContinuationChild(ctx, leg)) return true;
            Recording rec = ctx.Rec(leg.RecordingId);
            if (rec == null || string.IsNullOrEmpty(rec.ChainId) || rec.ChainIndex < 0
                || ctx.Tree.Recordings == null)
                return false;
            foreach (Recording other in ctx.Tree.Recordings.Values)
                if (other != null && !other.IsDebris
                    && string.Equals(other.ChainId, rec.ChainId, StringComparison.Ordinal)
                    && other.ChainIndex > rec.ChainIndex)
                    return true;
            return false;
        }

        private static bool HasSwitchContinuationChild(BuildContext ctx, MissionLeg leg)
        {
            if (ctx.Tree.BranchPoints == null) return false;
            foreach (BranchPoint bp in ctx.Tree.BranchPoints)
            {
                if (bp == null || bp.Type != BranchPointType.VesselSwitchContinuation
                    || bp.ParentRecordingIds == null || bp.ChildRecordingIds == null
                    || !bp.ParentRecordingIds.Contains(leg.RecordingId))
                    continue;
                foreach (string childId in bp.ChildRecordingIds)
                    if (childId != null && ctx.Structure.LegsById.ContainsKey(childId))
                        return true;
            }
            return false;
        }

        /// <summary>"End: Orbiting" - the terminal word the Missions End column reads.</summary>
        internal static string FormatEndLabel(TerminalState? terminal, bool escaping = false)
        {
            string word = MissionCompositionBuilder.TerminalName(terminal, escaping);
            return string.IsNullOrEmpty(word) ? "End" : "End: " + word;
        }

        // An orbital ending reads "<body> orbit", one that leaves its body the body alone; any
        // other ending the recorded end biome.
        internal static string TerminalLocation(Recording rec, TerminalState terminal, bool escaping = false)
        {
            if (rec == null) return StructureLocationFormatter.Missing;
            string body = !string.IsNullOrEmpty(rec.TerminalOrbitBody) ? rec.TerminalOrbitBody : rec.StartBodyName;
            if (terminal == TerminalState.Orbiting)
                return StructureLocationFormatter.Orbit(body);
            return StructureLocationFormatter.BodyBiome(body, escaping ? null : rec.EndBiome);
        }

        // ------------------------------------------------------------------
        // Label helpers
        // ------------------------------------------------------------------

        internal static string FormatPieces(int n)
            => n.ToString(CultureInfo.InvariantCulture) + (n == 1 ? " piece" : " pieces");

        /// <summary>
        /// One "title xN" entry per distinct part title, in title order; "xN" only when
        /// N &gt; 1. Pure over the supplied titles.
        /// </summary>
        internal static List<string> FormatTitleGroups(IEnumerable<string> titles)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (string t in titles)
            {
                string key = t ?? "";
                if (!counts.ContainsKey(key))
                {
                    counts[key] = 0;
                    order.Add(key);
                }
                counts[key]++;
            }
            order.Sort(StringComparer.Ordinal);
            var result = new List<string>(order.Count);
            foreach (string t in order)
                result.Add(counts[t] > 1
                    ? t + " x" + counts[t].ToString(CultureInfo.InvariantCulture)
                    : t);
            return result;
        }

        private static List<string> TitleGroups(BuildContext ctx, List<CandidateEvent> events)
        {
            var titles = new List<string>(events.Count);
            foreach (CandidateEvent c in events)
                titles.Add(ctx.Title(c.Event.partName));
            return FormatTitleGroups(titles);
        }

        /// <summary>
        /// "head (a, b)" when that fits <see cref="EventCellCharBudget"/>, else as many
        /// leading entries as fit followed by "...", else "head (...)". The caller keeps
        /// the full text for the tooltip.
        /// </summary>
        internal static string ShortenList(string head, List<string> entries)
        {
            if (entries == null || entries.Count == 0) return head ?? "";
            string full = head + " (" + string.Join(", ", entries.ToArray()) + ")";
            if (full.Length <= EventCellCharBudget) return full;
            for (int keep = entries.Count - 1; keep >= 1; keep--)
            {
                string candidate = head + " (" + string.Join(", ", entries.GetRange(0, keep).ToArray()) + ", ...)";
                if (candidate.Length <= EventCellCharBudget) return candidate;
            }
            return head + " (...)";
        }

        private static string LegLabel(MissionLeg leg)
        {
            if (leg == null) return "";
            if (!string.IsNullOrEmpty(leg.EvaCrewName)) return leg.EvaCrewName;
            return string.IsNullOrEmpty(leg.VesselName) ? "(vessel)" : leg.VesselName;
        }

        // First recording id in the list that is a controlled leg (debris is not a leg).
        private static string FirstControlled(List<string> ids, MissionStructure structure)
        {
            if (ids == null) return null;
            for (int i = 0; i < ids.Count; i++)
                if (ids[i] != null && structure.LegsById.ContainsKey(ids[i]))
                    return ids[i];
            return null;
        }

        private static string FirstInTree(List<string> ids, BuildContext ctx)
        {
            if (ids == null) return null;
            for (int i = 0; i < ids.Count; i++)
                if (ctx.Rec(ids[i]) != null) return ids[i];
            return null;
        }

        private static bool Contains(List<string> ids, string id)
        {
            if (ids == null || id == null) return false;
            for (int i = 0; i < ids.Count; i++)
                if (string.Equals(ids[i], id, StringComparison.Ordinal)) return true;
            return false;
        }

        private static StructureStepKind ClassifyBranch(BranchPointType t)
        {
            switch (t)
            {
                case BranchPointType.Undock: return StructureStepKind.Undock;
                case BranchPointType.Dock: return StructureStepKind.Dock;
                case BranchPointType.Board: return StructureStepKind.Dock;
                case BranchPointType.EVA: return StructureStepKind.Eva;
                case BranchPointType.GroundPartPlaced: return StructureStepKind.Eva;
                case BranchPointType.InventoryTransfer: return StructureStepKind.Eva;
                default: return StructureStepKind.Separation; // JointBreak / Breakup
            }
        }

        private static bool IsStagingEvent(PartEventType t)
            => t == PartEventType.Decoupled
            || t == PartEventType.FairingJettisoned
            || t == PartEventType.ShroudJettisoned;

        // Two rows are the "same simultaneous batch" when everything visible is identical,
        // they concern the same recording, and they fall within a tight time window.
        // Same-frame separations share a recorded UT and cross-recording samples of one
        // frame differ by well under 0.1s, so 0.25s absorbs all real jitter while NOT
        // merging quick-succession ripple staging (e.g. booster pairs dropped half a second
        // apart are distinct stages, not one batch).
        private const double SimultaneousWindowSeconds = 0.25;

        // Cross-recording staging dedup tolerance: the same physical event recorded on two
        // member recordings lands within this window; a same-(pid,kind) event further apart
        // is a distinct staging (Re-Fly fork of the same craft-baked PID) and survives.
        private const double StagingDedupToleranceSeconds = 5.0;

        // Collapses runs of identical simultaneous rows (the already-sorted list groups them
        // adjacently) into one row, appending " xN" to the label. Compares each candidate to
        // the batch HEAD so a slow drift cannot chain unrelated events together.
        private static List<StructureStep> CollapseSimultaneous(List<StructureStep> steps)
        {
            if (steps.Count < 2) return steps;
            var result = new List<StructureStep>(steps.Count);
            int i = 0;
            while (i < steps.Count)
            {
                StructureStep head = steps[i];
                int count = 1;
                int j = i + 1;
                while (j < steps.Count && IsSameBatch(head, steps[j]))
                {
                    count++;
                    j++;
                }
                if (count > 1)
                {
                    head.Label = FormatCollapsedLabel(head.Label, count);
                    if (head.Tooltip != null)
                        head.Tooltip = FormatCollapsedLabel(head.Tooltip, count);
                }
                result.Add(head);
                i = j;
            }
            return result;
        }

        /// <summary>
        /// The label a run of simultaneous identical rows collapses to:
        /// <c>"Fairing jettisoned x2"</c>. Extracted from the collapse walk so a caller that
        /// needs the SPELLING without running the walk reaches this rather than a copy.
        /// </summary>
        internal static string FormatCollapsedLabel(string label, int count)
        {
            return (label ?? "") + " x" + count.ToString(CultureInfo.InvariantCulture);
        }

        internal static bool IsSameBatch(StructureStep a, StructureStep b)
        {
            return a.Kind == b.Kind
                && Math.Abs(a.UT - b.UT) <= SimultaneousWindowSeconds
                && string.Equals(a.RecordingId, b.RecordingId, StringComparison.Ordinal)
                && string.Equals(a.Label, b.Label, StringComparison.Ordinal)
                && string.Equals(a.Location, b.Location, StringComparison.Ordinal)
                && string.Equals(a.VesselName, b.VesselName, StringComparison.Ordinal);
        }

        private static int CountKind(List<StructureStep> steps, StructureStepKind kind)
        {
            int n = 0;
            for (int i = 0; i < steps.Count; i++)
                if (steps[i].Kind == kind) n++;
            return n;
        }

        // At one UT: launch, the stage, the joins and splits, a flag a kerbal just planted,
        // what the player then did to the parts, the science, and the ending last.
        internal static int SortRank(StructureStepKind kind)
        {
            switch (kind)
            {
                case StructureStepKind.FlownAgain: return 6;
                case StructureStepKind.Flag: return 7;
                case StructureStepKind.PartAction: return 8;
                case StructureStepKind.Science: return 9;
                case StructureStepKind.Terminal: return 10;
                default: return (int)kind;
            }
        }

        // Total, deterministic ordering: UT, then kind, then vessel, then label, then
        // recording, then PID. NaN UTs (none on the mission path) sort last.
        private static int CompareStep(StructureStep a, StructureStep b)
        {
            int c = a.UT.CompareTo(b.UT);
            if (c != 0) return c;
            c = SortRank(a.Kind).CompareTo(SortRank(b.Kind));
            if (c != 0) return c;
            c = string.CompareOrdinal(a.VesselName ?? "", b.VesselName ?? "");
            if (c != 0) return c;
            c = string.CompareOrdinal(a.Label ?? "", b.Label ?? "");
            if (c != 0) return c;
            c = string.CompareOrdinal(a.RecordingId ?? "", b.RecordingId ?? "");
            if (c != 0) return c;
            return a.SortPid.CompareTo(b.SortPid);
        }
    }
}
