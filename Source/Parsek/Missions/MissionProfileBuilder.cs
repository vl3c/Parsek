using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// Everything one profile build reads (docs/dev/design-mission-profile.md section 10). The
    /// UI fills it: the Missions module never reads a store, ERS or a live body itself, so the
    /// build adds no headless leak. Only <see cref="Tree"/> and <see cref="BodyFacts"/> are
    /// required; every other field has a pure fallback.
    /// </summary>
    internal sealed class MissionProfileRequest
    {
        /// <summary>The viewed mission (name, id, include set, loop). Null: the whole tree.</summary>
        public Mission Mission;
        public RecordingTree Tree;
        /// <summary>The window's cached structure (GetMissionView); built when null.</summary>
        public MissionStructure Structure;
        /// <summary>The window's cached through line (GetMissionView); built when null.</summary>
        public MissionThroughLineView ThroughLine;
        /// <summary>The Missions tab's vessel rows of the tree (GetVesselRows); built the same
        /// way when null.</summary>
        public List<MissionVesselRow> VesselRows;
        /// <summary>MissionVesselNaming's names (numbered vessels, partner phrases).</summary>
        public IReadOnlyDictionary<string, string> VesselNames;
        /// <summary>MissionVesselNaming's partner legs (another mission's vessel).</summary>
        public ICollection<string> PartnerLegIds;
        /// <summary>The effective recording ids (ERS, computed by the UI with the session
        /// suppression ignored, section 5). Null: every recording of the tree.</summary>
        public ICollection<string> EffectiveRecordingIds;
        /// <summary>The supersede rows (old -> new) the Re-Fly bridge follows.</summary>
        public IReadOnlyList<RecordingSupersedeRelation> SupersedeRelations;
        /// <summary>Body facts (the live body in game, the stock table headless).</summary>
        public Func<string, RecordingOptimizer.BodyFacts> BodyFacts;
        /// <summary>The first row's date (the Log's formatter; KSPUtil in game).</summary>
        public Func<double, string> DateFormatter;
        /// <summary>A row's game date and time for its hover sentence (the Log's
        /// <c>FormatGameTime</c> in game). Null: the hover carries no date.</summary>
        public Func<double, string> GameTimeFormatter;
        /// <summary>The game's calendar, handed in (this module reads no game settings), for the
        /// elapsed times and durations. Kerbin's when not set.</summary>
        public GameCalendar Calendar;
        /// <summary>Internal part name -> player title (the Log's resolver).</summary>
        public Func<string, string> PartTitleResolver;
        /// <summary>The other side of a Dock / Board for a viewer recording (the Log's resolver).</summary>
        public Func<BranchPoint, string, string> MergePartnerResolver;
        /// <summary>Science / funds / reputation of the mission's ledger rows (ELS, by the UI).</summary>
        public MissionProfileCareerTotals Career;
        /// <summary>The committed trees, the source the Missions tab's Docked partner rows read
        /// (<see cref="MissionCrossTreeDock.FindLinks"/>): a dock another mission recorded onto
        /// this mission's vessel lives in that other tree. Null: no Docked by another mission
        /// events.</summary>
        public IReadOnlyList<RecordingTree> CommittedTrees;
        /// <summary>Tree id -> the name of the mission that tree belongs to (the tab's
        /// ResolvePartnerMissionName). Null, or a null answer: the other tree's TreeName.</summary>
        public Func<string, string> TreeMissionName;
        /// <summary>A crew member's end state as it stands now, from the recording, the seat's
        /// owner and the stored state (KerbalsModule.CrewEndStateNow in game, which reads the
        /// roster this module may not). Null: the stored state.</summary>
        public Func<Recording, string, KerbalEndState, KerbalEndState> CrewEndStateNow;
    }

    /// <summary>
    /// The Mission Profile builder: the one seam the Profile window calls
    /// (<see cref="BuildProfile"/>). Lines from the Missions tab's vessel rows, a phase plan
    /// per line from <see cref="MissionPhaseAnalyzer"/>, then the window's rows with their
    /// cells, hovers and flags, the Summary block first. Pure apart from one Verbose summary
    /// log line per build (and one per line), never per frame: the window caches the result
    /// by <c>RecordingStore.StateVersion</c> and <c>DisplayNames.Version</c>.
    /// </summary>
    internal static partial class MissionProfileBuilder
    {
        internal const string Tag = "Profile";

        private static CultureInfo Ic => CultureInfo.InvariantCulture;

        /// <summary>The stock body table (radius, atmosphere, SOI, parent), for a caller that
        /// builds a profile with no live bodies: the GUI state gallery and the tests.</summary>
        internal static RecordingOptimizer.BodyFacts StockBodyFacts(string name)
            => RecordingOptimizer.StockBodyFacts(name);

        /// <summary>Builds the profile of one mission. Never throws on malformed data.</summary>
        internal static MissionProfile BuildProfile(MissionProfileRequest req)
        {
            var watch = Stopwatch.StartNew();
            var profile = new MissionProfile
            {
                MissionId = req?.Mission?.Id,
                TreeId = req?.Tree?.Id ?? req?.Mission?.TreeId,
                MissionName = req?.Mission?.Name ?? req?.Tree?.TreeName,
            };
            profile.Title = ProfileLabels.WindowTitle(profile.MissionName);
            if (req?.Tree == null)
            {
                AddEmptyRow(profile);
                LogSummary(profile, watch);
                return profile;
            }

            profile.Lines.AddRange(BuildAnalyzedLines(req, out string launchBody, out MissionProfileLineTally tally));
            MissionProfileForeignDockTally foreign = MissionProfileLineBuilder.AddOtherMissionDocks(req, profile.Lines);

            var ctx = new ProfileRowContext { Request = req, Profile = profile, LaunchBody = launchBody };
            EmitRows(ctx);
            Count(profile);
            watch.Stop();
            profile.BuildMilliseconds = watch.Elapsed.TotalMilliseconds;
            LogLines(profile);
            LogSummary(profile, watch, tally);
            LogOtherMissionDocks(profile, foreign);
            return profile;
        }

        /// <summary>
        /// The vessel lines of a request, each drawn line with its phase plan: the first half
        /// of <see cref="BuildProfile"/>, shared with the recording-to-sections lookup
        /// (<see cref="RecordingSections.BuildForTree"/>) so both read the same plans. Pure.
        /// </summary>
        internal static List<MissionProfileLine> BuildAnalyzedLines(MissionProfileRequest req,
            out string launchBody, out MissionProfileLineTally tally)
        {
            launchBody = null;
            tally = default(MissionProfileLineTally);
            var lines = new List<MissionProfileLine>();
            if (req?.Tree == null) return lines;
            MissionStructure structure = req.Structure ?? MissionStructureBuilder.Build(req.Tree);
            List<MissionVesselRow> rows = req.VesselRows ?? BuildVesselRows(req, structure);
            lines.AddRange(MissionProfileLineBuilder.Build(req, structure, rows, out tally));
            launchBody = LaunchBody(lines);
            // Pre-order: a parent line is analyzed before its children, so a child released in
            // space can be handed the parent's leg at the separation (4.8.3, last paragraph).
            var analyzed = new Dictionary<string, MissionProfileLine>(StringComparer.Ordinal);
            foreach (MissionProfileLine line in MissionProfileLineBuilder.All(lines))
            {
                if (!line.IsDrawn) continue;
                VesselLineInput input = ToInput(req, line, launchBody);
                if (TryParentAtSeparation(line, analyzed, out MissionProfileLine parent, out double sep))
                {
                    input.ParentLeg = ParentLegOf(line, parent, sep);
                    input.ParentOrbit = MissionPhaseAnalyzer.ParentOrbitAt(parent.Plan, sep);
                }
                line.Plan = MissionPhaseAnalyzer.Analyze(input);
                if (!string.IsNullOrEmpty(line.LineId)) analyzed[line.LineId] = line;
            }
            return lines;
        }

        /// <summary>The Missions tab's vessel rows of a tree, built through the one entry the
        /// tab's MissionsWindowUI.GetVesselRows builds them through
        /// (<see cref="MissionVesselRowBuilder.BuildForMission"/>).</summary>
        internal static List<MissionVesselRow> BuildVesselRows(MissionProfileRequest req, MissionStructure structure)
        {
            MissionThroughLineView view = req.ThroughLine ?? MissionThroughLineBuilder.Build(structure);
            return MissionVesselRowBuilder.BuildForMission(
                MissionCompositionBuilder.Build(structure), structure, view, req.VesselNames, req.PartnerLegIds);
        }

        private static string LaunchBody(List<MissionProfileLine> lines)
        {
            foreach (MissionProfileLine l in lines)
                if (l.IsDrawn && l.Pieces.Count > 0 && !string.IsNullOrEmpty(l.Pieces[0].StartBodyName))
                    return l.Pieces[0].StartBodyName;
            foreach (MissionProfileLine l in lines)
                if (l.Pieces.Count > 0) return MissionPhaseAnalyzerBodyOf(l.Pieces[0]);
            return null;
        }

        private static string MissionPhaseAnalyzerBodyOf(Recording r)
        {
            if (r?.TrackSections == null) return null;
            foreach (TrackSection s in r.TrackSections)
            {
                string b = MissionPhaseAnalyzer.SectionBody(s);
                if (!string.IsNullOrEmpty(b)) return b;
            }
            return null;
        }

        private static bool TryParentAtSeparation(MissionProfileLine line, Dictionary<string, MissionProfileLine> analyzed,
            out MissionProfileLine parent, out double sep)
        {
            parent = null;
            sep = double.NaN;
            if (string.IsNullOrEmpty(line.ParentLineId) || line.IsPerson) return false;
            if (!analyzed.TryGetValue(line.ParentLineId, out parent) || parent.Plan == null) return false;
            sep = !double.IsNaN(line.StartUT) ? line.StartUT
                : line.Pieces.Count > 0 && line.Pieces[0] != null ? line.Pieces[0].StartUT : double.NaN;
            return true;
        }

        private static ProfilePhase ParentLegOf(MissionProfileLine line, MissionProfileLine parent, double sep)
        {
            ProfilePhase leg = MissionPhaseAnalyzer.ParentLegAt(parent.Plan, sep);
            if (leg != null)
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Child line {0}: parent {1} is in its leg to {2} at separation ut={3:F1}",
                    line.LineId, parent.LineId, leg.TargetBody ?? leg.FreeReturnBody ?? "(none)", sep));
            return leg;
        }

        private static VesselLineInput ToInput(MissionProfileRequest req, MissionProfileLine line, string launchBody)
        {
            var input = new VesselLineInput
            {
                LineId = line.LineId,
                IsEva = line.IsPerson,
                LaunchBodyName = launchBody,
                BodyFacts = req.BodyFacts,
            };
            input.Pieces.AddRange(line.Pieces);
            input.Anchors.AddRange(line.Anchors);
            input.ExcludedSpans.AddRange(line.ExcludedSpans);
            return input;
        }

        private static void AddEmptyRow(MissionProfile profile)
        {
            profile.IsEmpty = true;
            profile.Rows.Add(new MissionProfileRow
            {
                Kind = MissionProfileRowKind.Empty, Key = "empty", Element = ProfileLabels.EmptyText,
                Hover = ProfileLabels.EmptyText,
            });
        }

        private static void Count(MissionProfile profile)
        {
            foreach (MissionProfileLine l in MissionProfileLineBuilder.All(profile.Lines))
            {
                if (l.Plan == null) continue;
                profile.LineCount++;
                PhasePlan p = l.Plan;
                profile.Phases += CountPhases(p.Phases);
                profile.Events += p.Events;
                profile.Burns += p.Burns;
                profile.Maneuvers += p.Maneuvers;
                profile.ManeuverBurns += p.ManeuverBurns;
                profile.DvEstimated += p.DvEstimated;
                profile.DvRecorded += p.DvRecorded;
                profile.Inferred += p.Inferred;
                profile.MeasureAttempts += p.MeasureAttempts;
                profile.Measured += p.Measured;
                profile.MeasureBurnPoints += p.MeasureBurnPoints;
                profile.MeasureCutCoasts += p.MeasureCutCoasts;
                profile.EngineOffReadings += p.EngineOffReadings;
                foreach (KeyValuePair<string, int> r in p.MeasureRefusals)
                    profile.MeasureRefusals[r.Key] = (profile.MeasureRefusals.TryGetValue(r.Key, out int n) ? n : 0) + r.Value;
                profile.OrbitUnknown += p.OrbitUnknown;
                profile.Unclassified += p.Unclassified;
                profile.Reflown += p.Reflown;
                profile.ClippedByInclude += p.ClippedByInclude + p.DroppedByInclude;
                profile.Gaps += p.Gaps.Count;
                foreach (ProfileEvent e in AllEvents(p.Phases))
                    if (e.Kind == ProfileEventKind.FlagPlanted) profile.Flags++;
            }
        }

        private static int CountPhases(List<ProfilePhase> phases)
        {
            int n = 0;
            foreach (ProfilePhase p in phases)
                n += (p.Kind == ProfilePhaseKind.Prelaunch ? 0 : 1) + CountPhases(p.SubPhases);
            return n;
        }

        // ------------------------------------------------------------------ logging

        private static void LogSummary(MissionProfile p, Stopwatch watch,
            MissionProfileLineTally tally = default(MissionProfileLineTally))
        {
            ParsekLog.Verbose(Tag, string.Format(Ic,
                "Profile build: mission={0} tree={1} lines={2} phases={3} events={4} burns={5} " +
                "dvEstimated={6}/{7} dvRecorded={8} inferred={9} orbitUnknown={10} unclassified={11} " +
                "reflown={12} clippedByInclude={13} gaps={14} partners={15} collapsedEva={16} rows={17} " +
                "maneuvers={18} maneuverBurns={19} measured={20}/{21} measureRefused={22} ms={23:F2} flags={24} " +
                "mergedPiecesLeft={25} quietParts={26} lonePhasesDropped={27} evaFolded={28} measureBurnPoints={29} " +
                "measureCutCoasts={30} breakups={31} breakupLinesFolded={32} dvEngineOff={33}",
                p.MissionId ?? "<none>", p.TreeId ?? "<none>", p.LineCount, p.Phases, p.Events, p.Burns,
                p.DvEstimated, p.Burns, p.DvRecorded, p.Inferred, p.OrbitUnknown, p.Unclassified,
                p.Reflown, p.ClippedByInclude, p.Gaps, tally.Partners, tally.Collapsed, p.Rows.Count,
                p.Maneuvers, p.ManeuverBurns, p.Measured, p.MeasureAttempts, FormatRefusals(p.MeasureRefusals),
                watch.Elapsed.TotalMilliseconds, p.Flags, tally.MergedPiecesLeft, p.QuietPlacedParts,
                p.LoneEvaPhasesDropped, p.EvasFolded, p.MeasureBurnPoints, p.MeasureCutCoasts,
                p.Breakups, p.BreakupLinesFolded, p.EngineOffReadings));
        }

        // "frame-speed:2,span-too-short:5" in reason order, "none" when nothing was refused.
        internal static string FormatRefusals(SortedDictionary<string, int> refusals)
        {
            if (refusals == null || refusals.Count == 0) return "none";
            var parts = new List<string>();
            foreach (KeyValuePair<string, int> r in refusals) parts.Add(r.Key + ":" + r.Value.ToString(Ic));
            return string.Join(",", parts.ToArray());
        }

        // One line per build, only when another tree claims a vessel of this one.
        private static void LogOtherMissionDocks(MissionProfile p, MissionProfileForeignDockTally t)
        {
            if (t.Links == 0) return;
            ParsekLog.Verbose(Tag, string.Format(Ic,
                "Profile docked by another mission: mission={0} tree={1} links={2} docks={3} undocks={4} " +
                "rows={5} afterLineEnd={6} unmatched={7} excluded={8}",
                p.MissionId ?? "<none>", p.TreeId ?? "<none>", t.Links, t.Docks, t.Undocks,
                p.OtherMissionEvents, t.AfterLineEnd, t.Unmatched, t.Excluded));
        }

        private static void LogLines(MissionProfile profile)
        {
            foreach (MissionProfileLine l in MissionProfileLineBuilder.All(profile.Lines))
            {
                if (l.Plan == null) continue;
                ParsekLog.Verbose(Tag, string.Format(Ic,
                    "Profile line: id={0} name='{1}' pieces={2} ut=[{3:F1},{4:F1}] phases={5} gaps={6} tiling={7} rendezvous={8} predictedFrom={9} spent={10} groundHops={11}",
                    l.LineId, l.Name, l.Pieces.Count, l.Plan.StartUT, l.Plan.EndUT,
                    PhaseTrace(l.Plan.Phases), GapTrace(l.Plan.Gaps), l.Plan.TilingProblem ?? "ok",
                    l.Plan.RendezvousReads.Count == 0 ? "none" : string.Join(",", l.Plan.RendezvousReads.ToArray()),
                    double.IsNaN(l.Plan.PredictedFromUT) ? "none" : l.Plan.PredictedFromUT.ToString("F1", Ic),
                    SpentTrace(l.Plan), l.Plan.GroundHops));
                foreach (ProfilePhase ph in l.Plan.Phases)
                {
                    if (ph.Kind != ProfilePhaseKind.Unclassified) continue;
                    string reason = ph.UnclassifiedReason ?? "unknown";
                    ParsekLog.InfoRateLimited(Tag, "profile-unclassified-" + l.LineId + "-" + reason,
                        string.Format(Ic, "Profile line has an In space phase: line={0} ut=[{1:F1},{2:F1}] reason={3}",
                            l.LineId, ph.StartUT, ph.EndUT, reason));
                }
            }
        }

        // The line's recorded total, or why it has none: `unknown(<phases>)` names the phases
        // whose engine burns have no recorded Spent, `none` is a line that spent nothing or has
        // no readings.
        private static string SpentTrace(PhasePlan plan)
        {
            if (!plan.SpentUnknown)
                return double.IsNaN(plan.SpentRecorded) ? "none" : plan.SpentRecorded.ToString("F1", Ic);
            var sb = new StringBuilder("unknown(");
            foreach (ProfilePhase p in plan.Phases)
            {
                if (!p.SpentUnknown) continue;
                if (sb[sb.Length - 1] != '(') sb.Append(',');
                sb.Append(p.Kind);
            }
            return sb.Append(')').ToString();
        }

        private static string PhaseTrace(List<ProfilePhase> phases)
        {
            var sb = new StringBuilder();
            foreach (ProfilePhase p in phases)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(p.Kind).Append('(').Append(p.Rule ?? "-").Append(')');
            }
            return sb.Length == 0 ? "none" : sb.ToString();
        }

        private static string GapTrace(List<ProfileDataGap> gaps)
        {
            if (gaps.Count == 0) return "none";
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (ProfileDataGap g in gaps)
            {
                if (!counts.ContainsKey(g.Reason)) { counts[g.Reason] = 0; order.Add(g.Reason); }
                counts[g.Reason]++;
            }
            var parts = new List<string>();
            foreach (string r in order) parts.Add(r + " x" + counts[r].ToString(Ic));
            return string.Join("; ", parts.ToArray());
        }
    }
}
