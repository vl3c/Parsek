using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A flag a kerbal planted (Recording.FlagEvents) in the Mission Log (one row per plant,
    /// MissionStructureList.Flags.cs) and in the Mission Profile (an event row on the line
    /// that recorded it, or on the vessel a short EVA came from, and a rewatch jump target).
    /// </summary>
    [Collection("Sequential")]
    public class MissionFlagEventTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public MissionFlagEventTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionStructureBuilder.SuppressLogging = true;
            MissionCompositionBuilder.SuppressLogging = true;
            MissionStructureListBuilder.SuppressLogging = false;
            DockEventGraph.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            MissionStructureBuilder.SuppressLogging = false;
            MissionCompositionBuilder.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
            DockEventGraph.SuppressLogging = false;
        }

        // ------------------------------------------------------------------ trees

        private const double EvaStart = 100;

        private static FlagEvent Flag(double ut, string name, string body = "Kerbin", string by = "Jebediah Kerman")
            => new FlagEvent { ut = ut, flagSiteName = name, placedBy = by, bodyName = body, flagURL = "Squad/Flags/default" };

        private static Recording Leg(ProfilePiece piece, double start, double end, uint pid, TerminalState? terminal = null)
        {
            Recording r = piece.Build();
            r.ExplicitStartUT = start;
            r.ExplicitEndUT = end;
            r.VesselPersistentId = pid;
            r.TerminalStateValue = terminal;
            r.Controllers = new List<ControllerInfo> { new ControllerInfo { type = "ProbeCore" } };
            return r;
        }

        private static ProfilePiece Orbiting(string id, double t0, double t1)
            => new ProfilePiece(id).Cp(t0, t1, "Kerbin", 680000, 0.005);

        private static BranchPoint BP(string id, BranchPointType type, double ut, string[] parents, string[] children)
            => new BranchPoint
            {
                Id = id, Type = type, UT = ut,
                ParentRecordingIds = new List<string>(parents),
                ChildRecordingIds = new List<string>(children),
            };

        // A ship, one EVA of Jebediah Kerman lasting evaSeconds, a board back into the ship;
        // the kerbal's recording carries the flags.
        private static RecordingTree EvaTree(double evaSeconds, params FlagEvent[] flags)
        {
            double back = EvaStart + evaSeconds;
            Recording ship = Leg(Orbiting("ship", 0, EvaStart), 0, EvaStart, 1);
            Recording during = Leg(Orbiting("during", EvaStart, back), EvaStart, back, 1, TerminalState.Boarded);
            Recording kerbal = Leg(new ProfilePiece("jeb", "Jebediah Kerman").Eva("Jebediah Kerman")
                .Sec(SegmentEnvironment.ExoBallistic, EvaStart, back), EvaStart, back, 9, TerminalState.Boarded);
            kerbal.EvaCrewName = "Jebediah Kerman";
            kerbal.VesselName = "Jebediah Kerman";
            kerbal.FlagEvents.AddRange(flags);
            Recording after = Leg(Orbiting("after", back, 500), back, 500, 1, TerminalState.Orbiting);
            foreach (Recording r in new[] { ship, during, after }) r.VesselName = "Ship";
            var tree = new RecordingTree { Id = "t-flag", RootRecordingId = "ship", TreeName = "Ship" };
            foreach (Recording r in new[] { ship, during, kerbal, after }) tree.Recordings[r.RecordingId] = r;
            var bps = new[]
            {
                BP("eva", BranchPointType.EVA, EvaStart, new[] { "ship" }, new[] { "during", "jeb" }),
                BP("board", BranchPointType.Board, back, new[] { "jeb", "during" }, new[] { "after" }),
            };
            foreach (BranchPoint b in bps)
            {
                tree.BranchPoints.Add(b);
                foreach (string c in b.ChildRecordingIds) tree.Recordings[c].ParentBranchPointId = b.Id;
                foreach (string p in b.ParentRecordingIds)
                    if (Math.Abs(tree.Recordings[p].EndUT - b.UT) < 1e-6) tree.Recordings[p].ChildBranchPointId = b.Id;
            }
            return tree;
        }

        private static List<StructureStep> Log(RecordingTree tree, ICollection<string> excluded = null)
            => MissionStructureListBuilder.Build(tree, MissionStructureBuilder.Build(tree), null, null, excluded);

        private static MissionProfile Profile(RecordingTree tree)
            => MissionProfileBuilder.BuildProfile(new MissionProfileRequest
            {
                Mission = new Mission("m", tree.Id, "Ship"),
                Tree = tree,
                BodyFacts = RecordingOptimizer.StockBodyFacts,
                DateFormatter = ut => "D" + ut.ToString("F0", CultureInfo.InvariantCulture),
            });

        private static MissionVesselRow KerbalRow(RecordingTree tree)
        {
            List<MissionVesselRow> rows = MissionVesselRowBuilder.Build(
                MissionCompositionBuilder.Build(MissionStructureBuilder.Build(tree)));
            var stack = new Stack<MissionVesselRow>(rows);
            while (stack.Count > 0)
            {
                MissionVesselRow r = stack.Pop();
                if (r.IsPerson) return r;
                foreach (MissionVesselRow c in r.Children) stack.Push(c);
            }
            return null;
        }

        // ------------------------------------------------------------------ the Log

        // catches: a flag plant missing from the Log, a biome guessed into its Location, or
        // the row credited to the ship instead of the kerbal who planted it.
        [Fact]
        public void Log_FlagRow_LabelLocationAndVessel()
        {
            List<StructureStep> steps = Log(EvaTree(400, Flag(150, "Jeb's Pad")));
            StructureStep flag = steps.Single(s => s.Kind == StructureStepKind.Flag);
            Assert.Equal("Flag planted: Jeb's Pad", flag.Label);
            Assert.Null(flag.Tooltip);
            Assert.Equal("Kerbin", flag.Location);
            Assert.Equal(150, flag.UT);
            Assert.Equal("jeb", flag.RecordingId);
            Assert.Contains("Jebediah", flag.VesselName);
            Assert.Contains(logLines, l => l.Contains("[Mission]") && l.Contains("BuildStructureList: tree=t-flag")
                && l.Contains(" flag=1 ") && l.Contains("flagTwins=0"));
        }

        // catches: a flag with no name reading "Flag planted: " with nothing after it, and a
        // long name overflowing the Event cell without its full text in the hover.
        [Fact]
        public void Log_BlankAndLongNames()
        {
            Assert.Equal("Flag planted", MissionStructureListBuilder.FlagPlantedLabel(null));
            Assert.Equal("Flag planted", MissionStructureListBuilder.FlagPlantedLabel("   "));
            Assert.Equal("Flag planted: Mun Base", MissionStructureListBuilder.FlagPlantedLabel(" Mun Base "));

            StructureStep blank = Log(EvaTree(400, Flag(150, ""))).Single(s => s.Kind == StructureStepKind.Flag);
            Assert.Equal("Flag planted", blank.Label);

            string longName = new string('x', 80);
            StructureStep lng = Log(EvaTree(400, Flag(150, longName))).Single(s => s.Kind == StructureStepKind.Flag);
            Assert.True(lng.Label.Length <= MissionStructureListBuilder.EventCellCharBudget);
            Assert.EndsWith("...", lng.Label);
            Assert.Equal("Flag planted: " + longName, lng.Tooltip);
        }

        // catches: a flag with no recorded body showing a blank cell when the recording knows
        // where it was.
        [Fact]
        public void FlagLocation_FallsBackToTheRecordingsBody()
        {
            var rec = new Recording { RecordingId = "r", StartBodyName = "Mun" };
            Assert.Equal("Mun", MissionStructureListBuilder.FlagLocation(rec, Flag(10, "x", body: null)));
            Assert.Equal("Minmus", MissionStructureListBuilder.FlagLocation(rec, Flag(10, "x", body: "Minmus")));
            Assert.Equal(StructureLocationFormatter.Missing,
                MissionStructureListBuilder.FlagLocation(new Recording(), Flag(10, "x", body: null)));
        }

        // catches: one plant recorded on two recordings of the tree read as two flags, and
        // two distinct plants merged into one.
        [Fact]
        public void Log_SameFlagOnTwoRecordings_IsOneRow()
        {
            RecordingTree tree = EvaTree(400, Flag(150, "Jeb's Pad"), Flag(300, "Second"));
            tree.Recordings["after"].FlagEvents.Add(Flag(150.2, "Jeb's Pad"));
            List<StructureStep> flags = Log(tree).Where(s => s.Kind == StructureStepKind.Flag).ToList();
            Assert.Equal(new[] { "Flag planted: Jeb's Pad", "Flag planted: Second" }, flags.Select(s => s.Label).ToArray());
            Assert.Contains(logLines, l => l.Contains("BuildStructureList: tree=t-flag")
                && l.Contains(" flag=2 ") && l.Contains("flagTwins=1"));
        }

        // catches: a flag row surviving when the mission excludes the kerbal who planted it.
        [Fact]
        public void Log_ExcludedKerbal_DropsTheFlagRow()
        {
            RecordingTree tree = EvaTree(400, Flag(150, "Jeb's Pad"));
            var mission = new Mission("trimmed", tree.Id, "Ship trimmed");
            MissionVesselRow kerbal = KerbalRow(tree);
            Assert.NotNull(kerbal);
            Assert.True(MissionVesselRowBuilder.ApplyVesselInclusion(kerbal, false, mission.ExcludedIntervalKeys) > 0);
            Assert.DoesNotContain(Log(tree, mission.ExcludedIntervalKeys), s => s.Kind == StructureStepKind.Flag);
            Assert.Contains(Log(tree), s => s.Kind == StructureStepKind.Flag);
        }

        // catches: a flag row sorted after the part actions or the End row of the same moment.
        [Fact]
        public void SortRank_FlagAfterTheEvaBeforePartActionsAndTheEnd()
        {
            int flag = MissionStructureListBuilder.SortRank(StructureStepKind.Flag);
            Assert.True(MissionStructureListBuilder.SortRank(StructureStepKind.Eva) < flag);
            Assert.True(flag < MissionStructureListBuilder.SortRank(StructureStepKind.PartAction));
            Assert.True(flag < MissionStructureListBuilder.SortRank(StructureStepKind.Terminal));
        }

        // ------------------------------------------------------------------ the Profile

        // catches: a flag missing from the kerbal's own line, its hover not naming the kerbal
        // and body, or the row not being a rewatch jump target.
        [Fact]
        public void Profile_LongEva_FlagIsAnEventOnTheKerbalsLine()
        {
            MissionProfile p = Profile(EvaTree(400, Flag(150, "Jeb's Pad")));
            MissionProfileRow row = p.Rows.Single(r => r.EventKind == ProfileEventKind.FlagPlanted);
            Assert.Equal(MissionProfileRowKind.Event, row.Kind);
            Assert.Equal("Flag planted: Jeb's Pad", row.Element);
            Assert.Equal(150, row.UT);
            Assert.Equal("jeb", row.LineId);
            Assert.Contains("Flag planted: Jeb's Pad, by Jebediah Kerman on Kerbin.", row.Hover);
            Assert.True(RewatchJumpRows.IsMoment(row));
            Assert.False(RewatchJumpRows.IsArrival(row));
            Assert.Equal(150 - RewatchJumpRows.LeadSeconds, RewatchJumpRows.TargetUTFor(row));
            Assert.Equal(1, p.Flags);
            Assert.Contains("Flag planted: Jeb's Pad (Kerbin)", p.SummaryFacts);
            Assert.Contains(logLines, l => l.Contains("[Profile]") && l.Contains("Profile build: mission=m tree=t-flag")
                && l.Contains(" flags=1"));
        }

        // catches: a flag planted on a short EVA lost with the kerbal's collapsed line (the
        // kerbal is drawn as one event row on the ship, so the flag goes there too).
        [Fact]
        public void Profile_ShortEva_FlagMovesToTheShipsLine()
        {
            MissionProfile p = Profile(EvaTree(30, Flag(110, "Quick Flag")));
            Assert.True(MissionProfileLineBuilder.All(p.Lines).Single(l => l.IsPerson).CollapsedToEvent);
            MissionProfileRow row = p.Rows.Single(r => r.EventKind == ProfileEventKind.FlagPlanted);
            Assert.Equal("Flag planted: Quick Flag", row.Element);
            Assert.Equal("ship", row.LineId);
            Assert.True(RewatchJumpRows.IsMoment(row));
            Assert.Equal(1, p.Flags);
        }

        // catches: a flag recorded twice on one line drawn twice, and two flags summarised as one.
        [Fact]
        public void Profile_TwoFlags_DuplicateDropped_SummaryNamesBoth()
        {
            RecordingTree tree = EvaTree(400, Flag(150, "A"), Flag(150.1, "A"), Flag(300, "", body: "Kerbin"));
            MissionProfile p = Profile(tree);
            List<MissionProfileRow> rows = p.Rows.Where(r => r.EventKind == ProfileEventKind.FlagPlanted).ToList();
            Assert.Equal(new[] { "Flag planted: A", "Flag planted" }, rows.Select(r => r.Element).ToArray());
            Assert.Equal(2, p.Flags);
            Assert.Contains("Flags planted: A (Kerbin); unnamed (Kerbin)", p.SummaryFacts);
        }

        // catches: the hover sentence printing a dangling "by" or "on" when a part is unknown.
        [Fact]
        public void FlagHover_LeavesOutWhatIsNotRecorded()
        {
            Assert.Equal("Flag planted: A, by Bob Kerman on Mun.", ProfileLabels.FlagHover("Flag planted: A", "Bob Kerman", "Mun"));
            Assert.Equal("Flag planted: A on Mun.", ProfileLabels.FlagHover("Flag planted: A", null, "Mun"));
            Assert.Equal("Flag planted.", ProfileLabels.FlagHover("Flag planted", null, null));
        }
    }
}
