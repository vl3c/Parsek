using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The mission Log's science data rows (MissionStructureList.ScienceData.cs): every
    /// recorded move of science data, grouped per moment, and the "Data aboard" row at the
    /// end of a flight that was not recovered.
    /// </summary>
    [Collection("Sequential")]
    public class StructureListScienceDataTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public StructureListScienceDataTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionStructureBuilder.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionStructureBuilder.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
        }

        // --- Helpers ---

        private static readonly Dictionary<string, string> PartTitles = new Dictionary<string, string>
        {
            { "mk1pod.v2", "Mk1 Command Pod" },
            { "sensorThermometer", "2HOT Thermometer" },
            { "sensorBarometer", "PresMat Barometer" },
            { "GooExperiment", "Mystery Goo Containment Unit" },
            { "science.module", "SC-9001 Science Jr." },
            { "Large.Crewed.Lab", "Mobile Processing Lab MPL-LG-2" },
            { "longAntenna", "Communotron 16" },
        };

        private static readonly Dictionary<string, string> ExperimentTitles = new Dictionary<string, string>
        {
            { "crewReport", "Crew Report" },
            { "temperatureScan", "Temperature Scan" },
            { "barometerScan", "Atmospheric Pressure Scan" },
            { "mysteryGoo", "Mystery Goo Observation" },
            { "mobileMaterialsLab", "Materials Study" },
        };

        private static string PartTitle(string name)
            => name != null && PartTitles.TryGetValue(name, out string t) ? t : null;

        private static StructureLogDetail Detail()
            => new StructureLogDetail
            {
                ExperimentTitle = id => id != null && ExperimentTitles.TryGetValue(id, out string t) ? t : null,
            };

        private static Recording Rec(string id, double start, double end, string vessel = "Kerbal X",
            TerminalState? terminal = TerminalState.Orbiting)
            => new Recording
            {
                RecordingId = id, VesselName = vessel, ExplicitStartUT = start, ExplicitEndUT = end,
                TerminalStateValue = terminal, StartBodyName = "Kerbin", TerminalOrbitBody = "Kerbin",
            };

        private static ScienceDataMove M(double ut, ScienceDataMoveSide side, ScienceDataMoveCause cause,
            string subject, string part, string otherPart = null, string kerbal = null, string otherKerbal = null,
            string otherVessel = null, string otherRec = null, uint pid = 100000)
            => new ScienceDataMove
            {
                UT = ut, Side = side, Cause = cause, SubjectId = subject, PartName = part, PartPersistentId = pid,
                HolderKerbal = kerbal, CounterpartPartName = otherPart, CounterpartKerbal = otherKerbal,
                CounterpartVesselName = otherVessel, CounterpartRecordingId = otherRec,
            };

        private static RecordingTree Tree(params Recording[] recs)
        {
            var tree = new RecordingTree { Id = "t", RootRecordingId = recs[0].RecordingId };
            foreach (Recording r in recs) tree.Recordings[r.RecordingId] = r;
            return tree;
        }

        private static List<StructureStep> Build(RecordingTree tree)
            => MissionStructureListBuilder.Build(tree, MissionStructureBuilder.Build(tree),
                PartTitle, null, null, null, null, Detail());

        private static List<StructureStep> Science(List<StructureStep> steps)
            => steps.Where(s => s.Kind == StructureStepKind.Science).ToList();

        private static ConfigNode SnapshotWith(params (string part, string crew, string[] subjects)[] parts)
        {
            var vessel = new ConfigNode("VESSEL");
            foreach (var p in parts)
            {
                ConfigNode part = vessel.AddNode("PART");
                part.AddValue("name", p.part);
                if (p.crew != null) part.AddValue("crew", p.crew);
                ConfigNode module = part.AddNode("MODULE");
                module.AddValue("name", "ModuleScienceContainer");
                foreach (string s in p.subjects)
                {
                    ConfigNode data = module.AddNode("ScienceData");
                    data.AddValue("subjectID", s);
                    data.AddValue("data", "1");
                }
            }
            return vessel;
        }

        // --- Situations and entries ---

        [Theory]
        [InlineData("temperatureScan@KerbinFlyingLowShores", "flying low at Shores")]
        [InlineData("crewReport@KerbinSrfLandedLaunchPad", "landed at Launch Pad")]
        [InlineData("mysteryGoo@KerbinInSpaceLow", "in space low")]
        [InlineData("barometerScan@KerbinFlyingHigh", "flying high")]
        [InlineData("temperatureScan@MunInSpaceHigh", "in space high")]
        [InlineData("crewReport@KerbinSrfSplashedWater", "splashed at Water")]
        [InlineData("crewReport", null)]
        [InlineData("crewReport@Kerbin", null)]
        [InlineData(null, null)]
        public void SubjectSituationText_ReadsTheSituationAndBiome(string subject, string expected)
            => Assert.Equal(expected, MissionStructureListBuilder.SubjectSituationText(subject));

        [Fact]
        public void SubjectEntries_SharedSituationOnce_MixedSituationsPerEntry()
        {
            Assert.Equal(new[] { "Crew Report", "Temperature Scan x2", "in space low" },
                MissionStructureListBuilder.SubjectEntries(Detail(), new[]
                {
                    "temperatureScan@KerbinInSpaceLow", "crewReport@KerbinInSpaceLow", "temperatureScan@KerbinInSpaceLow"
                }));
            Assert.Equal(new[] { "Crew Report landed at Launch Pad", "Temperature Scan in space low" },
                MissionStructureListBuilder.SubjectEntries(Detail(), new[]
                {
                    "temperatureScan@KerbinInSpaceLow", "crewReport@KerbinSrfLandedLaunchPad"
                }));
            Assert.Equal("Seismic Scan", MissionStructureListBuilder.SubjectTitle(null, "seismicScan@MunSrfLanded"));
        }

        // --- Moves ---

        [Fact]
        public void EvaTake_ShowsOnceOnTheKerbal_NamingTheSource()
        {
            const string temp = "temperatureScan@KerbinFlyingLowShores";
            Recording ship = Rec("rec-ship", 0, 500);
            Recording eva = Rec("rec-eva", 200, 400, "Jebediah Kerman");
            ship.ScienceDataMoves = new List<ScienceDataMove>
            {
                M(250, ScienceDataMoveSide.Left, ScienceDataMoveCause.Moved, temp, "sensorThermometer",
                    otherPart: "kerbalEVA", otherKerbal: "Jebediah Kerman", otherRec: "rec-eva"),
            };
            eva.ScienceDataMoves = new List<ScienceDataMove>
            {
                M(250, ScienceDataMoveSide.Arrived, ScienceDataMoveCause.Moved, temp, "kerbalEVA",
                    otherPart: "sensorThermometer", kerbal: "Jebediah Kerman", otherVessel: "Kerbal X",
                    otherRec: "rec-ship"),
            };

            StructureStep row = Assert.Single(Science(Build(Tree(ship, eva))));

            Assert.Equal("rec-eva", row.RecordingId);
            Assert.Equal(250, row.UT);
            Assert.StartsWith("Data taken by Jebediah Kerman (Temperature Scan", row.Label);
            Assert.True(row.Label.Length <= MissionStructureListBuilder.EventCellCharBudget);
            Assert.Equal("Data taken by Jebediah Kerman (Temperature Scan, flying low at Shores) " +
                         "from 2HOT Thermometer on Kerbal X", row.Tooltip);
            Assert.Contains(logLines, l => l.Contains("[Mission]") && l.Contains("dataMoves=1 dataTwins=1"));
        }

        [Fact]
        public void LeftEndAlone_DestinationNotRecorded_NamesItFromTheSource()
        {
            Recording ship = Rec("rec-ship", 0, 500);
            ship.ScienceDataMoves = new List<ScienceDataMove>
            {
                M(250, ScienceDataMoveSide.Left, ScienceDataMoveCause.Moved, "crewReport@KerbinInSpaceLow",
                    "mk1pod.v2", otherPart: "kerbalEVA", otherKerbal: "Bill Kerman"),
            };
            StructureStep row = Assert.Single(Science(Build(Tree(ship))));
            Assert.Equal("Data taken by Bill Kerman (Crew Report, in space low)", row.Label);
            Assert.Equal("Data taken by Bill Kerman (Crew Report, in space low) from Mk1 Command Pod", row.Tooltip);
        }

        [Fact]
        public void KerbalBoards_DataStoredInThePodFromTheKerbal()
        {
            const string crew = "crewReport@KerbinSrfLandedLaunchPad";
            Recording ship = Rec("rec-ship", 0, 500);
            Recording eva = Rec("rec-eva", 200, 300, "Jebediah Kerman", TerminalState.Boarded);
            eva.ScienceDataMoves = new List<ScienceDataMove>
            {
                M(300, ScienceDataMoveSide.Left, ScienceDataMoveCause.Moved, crew, "kerbalEVA",
                    otherPart: "mk1pod.v2", kerbal: "Jebediah Kerman", otherVessel: "Kerbal X", otherRec: "rec-ship"),
            };
            ship.ScienceDataMoves = new List<ScienceDataMove>
            {
                M(300, ScienceDataMoveSide.Arrived, ScienceDataMoveCause.Moved, crew, "mk1pod.v2",
                    otherPart: "kerbalEVA", otherKerbal: "Jebediah Kerman", otherRec: "rec-eva"),
            };

            StructureStep row = Assert.Single(Science(Build(Tree(ship, eva))));
            Assert.Equal("rec-ship", row.RecordingId);
            Assert.Equal("Data stored in Mk1 Command Pod (Crew Report, ...)", row.Label);
            Assert.Equal("Data stored in Mk1 Command Pod (Crew Report, landed at Launch Pad) from Jebediah Kerman",
                row.Tooltip);
        }

        [Fact]
        public void KerbalBoardsWithThreeResults_IsOneRowCountingThem()
        {
            Recording ship = Rec("rec-ship", 0, 500);
            string[] subjects =
            {
                "temperatureScan@KerbinSrfLandedLaunchPad", "barometerScan@KerbinSrfLandedLaunchPad",
                "mysteryGoo@KerbinSrfLandedLaunchPad",
            };
            ship.ScienceDataMoves = new List<ScienceDataMove>();
            for (int i = 0; i < 3; i++)
                ship.ScienceDataMoves.Add(M(100, ScienceDataMoveSide.Arrived, ScienceDataMoveCause.Moved, subjects[i],
                    "mk1pod.v2", otherPart: "kerbalEVA", otherKerbal: "Jebediah Kerman", otherRec: "rec-eva"));

            StructureStep row = Assert.Single(Science(Build(Tree(ship))));

            Assert.Equal("Data stored in Mk1 Command Pod (3 results)", row.Label);
            Assert.Equal("Data stored in Mk1 Command Pod (Atmospheric Pressure Scan, Mystery Goo Observation, " +
                         "Temperature Scan, landed at Launch Pad) from Jebediah Kerman", row.Tooltip);
        }

        [Fact]
        public void SplitCarriesAHolder_DataWentWithThePart_AndTheHoverNamesTheNewVessel()
        {
            Recording ship = Rec("rec-ship", 0, 500);
            ship.ScienceDataMoves = new List<ScienceDataMove>
            {
                M(180, ScienceDataMoveSide.Left, ScienceDataMoveCause.WentWithPart, "mobileMaterialsLab@KerbinInSpaceLow",
                    "science.module", otherVessel: "Kerbal X Probe", otherRec: "rec-probe"),
            };

            StructureStep row = Assert.Single(Science(Build(Tree(ship))));

            Assert.Equal("Data went with SC-9001 Science Jr. (Materials Study, ...)", row.Label);
            Assert.Equal("Data went with SC-9001 Science Jr. (Materials Study, in space low), now on Kerbal X Probe",
                row.Tooltip);
        }

        [Fact]
        public void NoEntryFits_TheRowFallsBackToTheTitlesWithoutTheirSituation()
        {
            Recording ship = Rec("rec-ship", 0, 500);
            ship.ScienceDataMoves = new List<ScienceDataMove>
            {
                M(180, ScienceDataMoveSide.Left, ScienceDataMoveCause.WentWithPart, "mobileMaterialsLab@KerbinInSpaceLow",
                    "science.module", otherVessel: "Kerbal X Probe", otherRec: "rec-probe"),
                M(180, ScienceDataMoveSide.Left, ScienceDataMoveCause.WentWithPart, "mysteryGoo@KerbinSrfLandedLaunchPad",
                    "science.module", otherVessel: "Kerbal X Probe", otherRec: "rec-probe"),
            };

            StructureStep row = Assert.Single(Science(Build(Tree(ship))));

            Assert.Equal("Data went with SC-9001 Science Jr. (Materials Study, ...)", row.Label);
            Assert.Contains("landed at Launch Pad", row.Tooltip);
        }

        [Fact]
        public void MovesAtDifferentMoments_AreSeparateRows()
        {
            Recording ship = Rec("rec-ship", 0, 500);
            ship.ScienceDataMoves = new List<ScienceDataMove>
            {
                M(100, ScienceDataMoveSide.Left, ScienceDataMoveCause.Discarded, "crewReport@KerbinInSpaceLow", "mk1pod.v2"),
                M(160, ScienceDataMoveSide.Left, ScienceDataMoveCause.Discarded, "crewReport@KerbinInSpaceHigh", "mk1pod.v2"),
            };
            List<StructureStep> rows = Science(Build(Tree(ship)));
            Assert.Equal(2, rows.Count);
            Assert.Equal("Data discarded (Crew Report, in space low)", rows[0].Label);
            Assert.Equal("Data discarded (Crew Report, in space high)", rows[1].Label);
            Assert.Equal("Data discarded (Crew Report, in space low) from Mk1 Command Pod", rows[0].Tooltip);
        }

        [Fact]
        public void ForScienceDuplicate_ReadsThrownAway_AndTheHoverNamesTheCopy()
        {
            Recording ship = Rec("rec-ship", 0, 500);
            ship.ScienceDataMoves = new List<ScienceDataMove>
            {
                M(120, ScienceDataMoveSide.Left, ScienceDataMoveCause.Discarded, "temperatureScan@KerbinInSpaceLow",
                    "sensorThermometer", otherPart: "mk1pod.v2", otherRec: "rec-ship"),
            };
            StructureStep row = Assert.Single(Science(Build(Tree(ship))));
            Assert.Equal("Duplicate data thrown away (Temperature Scan, in space low)", row.Label);
            Assert.Equal("Duplicate data thrown away (Temperature Scan, in space low) from 2HOT Thermometer, " +
                         "a copy stays in Mk1 Command Pod", row.Tooltip);
        }

        [Fact]
        public void ForScienceRun_ReadsAsAnExperimentWithItsHolder()
        {
            Recording ship = Rec("rec-ship", 0, 500);
            ship.ScienceDataMoves = new List<ScienceDataMove>
            {
                M(130, ScienceDataMoveSide.Arrived, ScienceDataMoveCause.RunIntoHolder,
                    "temperatureScan@KerbinInSpaceHigh", "mk1pod.v2", otherPart: "sensorThermometer"),
            };
            StructureStep row = Assert.Single(Science(Build(Tree(ship))));
            Assert.Equal("Experiment: Temperature Scan (in space high)", row.Label);
            Assert.Equal("Experiment: Temperature Scan (in space high), data in Mk1 Command Pod", row.Tooltip);
        }

        [Fact]
        public void ForScienceRunsAtOneMoment_AreOneExperimentsRow()
        {
            Recording ship = Rec("rec-ship", 0, 500);
            ship.ScienceDataMoves = new List<ScienceDataMove>
            {
                M(130, ScienceDataMoveSide.Arrived, ScienceDataMoveCause.RunIntoHolder,
                    "temperatureScan@KerbinSrfLanded", "mk1pod.v2", otherPart: "sensorThermometer"),
                M(130, ScienceDataMoveSide.Arrived, ScienceDataMoveCause.RunIntoHolder,
                    "crewReport@KerbinSrfLanded", "mk1pod.v2", otherPart: "mk1pod.v2"),
            };
            StructureStep row = Assert.Single(Science(Build(Tree(ship))));
            Assert.Equal("Experiments: Crew Report, Temperature Scan (landed), data in Mk1 Command Pod", row.Tooltip);
            Assert.Equal("Experiments: Crew Report, Temperature Scan (landed)", row.Label);
        }

        [Fact]
        public void SentLabLostReturnedAndAdded_ReadInPlayerWords()
        {
            Recording ship = Rec("rec-ship", 0, 900);
            ship.ScienceDataMoves = new List<ScienceDataMove>
            {
                M(100, ScienceDataMoveSide.Left, ScienceDataMoveCause.Transmitted, "crewReport@KerbinInSpaceLow",
                    "mk1pod.v2", otherPart: "longAntenna"),
                M(200, ScienceDataMoveSide.Left, ScienceDataMoveCause.ProcessedInLab, "mysteryGoo@KerbinInSpaceLow",
                    "GooExperiment", otherPart: "Large.Crewed.Lab"),
                M(300, ScienceDataMoveSide.Left, ScienceDataMoveCause.LostWithPart, "mysteryGoo@KerbinInSpaceHigh",
                    "GooExperiment"),
                M(400, ScienceDataMoveSide.Arrived, ScienceDataMoveCause.ReturnedFromTransmitter,
                    "crewReport@KerbinInSpaceLow", "mk1pod.v2", otherPart: "longAntenna"),
                M(500, ScienceDataMoveSide.Arrived, ScienceDataMoveCause.Appeared, "crewReport@KerbinInSpaceLow",
                    "restock-sciencebox-stack-1"),
                M(600, ScienceDataMoveSide.Left, ScienceDataMoveCause.Transmitted, "crewReport@KerbinInSpaceHigh",
                    "mk1pod.v2"),
            };
            List<StructureStep> rows = Science(Build(Tree(ship)));
            Assert.Equal(new[]
            {
                "Data sent by Communotron 16 (Crew Report, in space low)",
                "Data processed in Mobile Processing Lab MPL-LG-2 (1 result)",
                "Data lost with Mystery Goo Containment Unit (1 result)",
                "Data returned to Mk1 Command Pod (Crew Report, in space low)",
                "Data added to restock-sciencebox-stack-1 (Crew Report, ...)",
                "Data sent (Crew Report, in space high)",
            }, rows.Select(r => r.Label));
            Assert.Equal("Data processed in Mobile Processing Lab MPL-LG-2 (Mystery Goo Observation, in space low)",
                rows[1].Tooltip);
            Assert.Equal("Data returned to Mk1 Command Pod (Crew Report, in space low) from Communotron 16",
                rows[3].Tooltip);
        }

        [Fact]
        public void ARecordingWithoutMoves_ShowsNoDataRows()
        {
            Recording ship = Rec("rec-old", 0, 500);
            Assert.Empty(Science(Build(Tree(ship))));
            Assert.Contains(logLines, l => l.Contains("[Mission]") && l.Contains("dataMoves=0 dataTwins=0 dataAboard=0"));
        }

        // --- Data aboard ---

        [Fact]
        public void DataAboard_TheRealSevenSubjectPod_CountsInTheRowAndListsInTheHover()
        {
            // The 571b5d62 end snapshot: seven subjects in mk1pod.v2.
            Recording ship = Rec("rec-ship", 0, 700, terminal: TerminalState.Landed);
            ship.VesselSnapshot = SnapshotWith(("mk1pod.v2", null, new[]
            {
                "crewReport@KerbinSrfLandedLaunchPad", "barometerScan@KerbinSrfLandedLaunchPad",
                "temperatureScan@KerbinSrfLandedLaunchPad", "barometerScan@KerbinFlyingLow",
                "temperatureScan@KerbinFlyingLowShores", "crewReport@KerbinFlyingLowShores",
                "barometerScan@KerbinFlyingHigh",
            }));

            StructureStep row = Assert.Single(Science(Build(Tree(ship))));

            Assert.Equal(700, row.UT);
            Assert.Equal("rec-ship", row.RecordingId);
            Assert.Equal("Data aboard: 7 results (Mk1 Command Pod)", row.Label);
            Assert.Equal("Data aboard: Atmospheric Pressure Scan flying high, Atmospheric Pressure Scan flying low, " +
                         "Atmospheric Pressure Scan landed at Launch Pad, Crew Report flying low at Shores, " +
                         "Crew Report landed at Launch Pad, Temperature Scan flying low at Shores, " +
                         "Temperature Scan landed at Launch Pad (Mk1 Command Pod)", row.Tooltip);
            Assert.Contains(logLines, l => l.Contains("[Mission]") && l.Contains("dataAboard=1"));
        }

        [Fact]
        public void DataAboard_FewSubjects_NamesThemPerHolder_KerbalByName()
        {
            Recording ship = Rec("rec-ship", 0, 700, terminal: null);
            ship.VesselSnapshot = SnapshotWith(
                ("mk1pod.v2", null, new[] { "crewReport@KerbinInSpaceLow" }),
                ("kerbalEVA", "Valentina Kerman", new[] { "crewReport@KerbinInSpaceHigh" }));
            StructureStep row = Assert.Single(Science(Build(Tree(ship))));
            // Two holders do not fit the Event cell by name or by count: the total, and the hover.
            Assert.Equal("Data aboard: 2 results", row.Label);
            Assert.Equal("Data aboard: Crew Report in space low (Mk1 Command Pod); " +
                         "Crew Report in space high (Valentina Kerman)", row.Tooltip);
        }

        [Fact]
        public void DataAboard_AKerbalOnEva_IsNamed()
        {
            Recording eva = Rec("rec-eva", 0, 700, "Valentina Kerman", TerminalState.Landed);
            eva.VesselSnapshot = SnapshotWith(("kerbalEVA", "Valentina Kerman", new[] { "evaReport@MunSrfLandedMidlands" }));
            StructureStep row = Assert.Single(Science(Build(Tree(eva))));
            Assert.Equal("Data aboard: Eva Report (Valentina Kerman)", row.Label);
            Assert.Equal("Data aboard: Eva Report landed at Midlands (Valentina Kerman)", row.Tooltip);
        }

        [Theory]
        [InlineData(TerminalState.Recovered)]
        [InlineData(TerminalState.Destroyed)]
        [InlineData(TerminalState.Docked)]
        [InlineData(TerminalState.Boarded)]
        public void DataAboard_NoRowWhenTheDataWasPaidLostOrHandedOver(TerminalState terminal)
        {
            Recording ship = Rec("rec-ship", 0, 700, terminal: terminal);
            ship.VesselSnapshot = SnapshotWith(("mk1pod.v2", null, new[] { "crewReport@KerbinInSpaceLow" }));
            Assert.Empty(Science(Build(Tree(ship))));
        }

        [Fact]
        public void DataAboard_NoRowOnASegmentTheVesselContinuesFrom()
        {
            Recording head = Rec("rec-a", 0, 300, terminal: TerminalState.SubOrbital);
            head.ChainId = "chain";
            head.ChainIndex = 0;
            head.VesselSnapshot = SnapshotWith(("mk1pod.v2", null, new[] { "crewReport@KerbinFlyingHigh" }));
            Recording tip = Rec("rec-b", 300, 700, terminal: TerminalState.Orbiting);
            tip.ChainId = "chain";
            tip.ChainIndex = 1;
            tip.VesselSnapshot = SnapshotWith(("mk1pod.v2", null, new[] { "crewReport@KerbinFlyingHigh" }));
            Recording split = Rec("rec-c", 0, 100, "Other", TerminalState.Orbiting);
            split.ChildBranchPointId = "bp-1";
            split.VesselSnapshot = SnapshotWith(("mk1pod.v2", null, new[] { "crewReport@KerbinFlyingHigh" }));

            List<StructureStep> rows = Science(Build(Tree(head, tip, split)));

            StructureStep row = Assert.Single(rows);
            Assert.Equal("rec-b", row.RecordingId);
        }

        [Fact]
        public void ReadSnapshotScienceData_ReadsEveryModulesData()
        {
            ConfigNode vessel = SnapshotWith(("sensorThermometer", null, new[] { "temperatureScan@KerbinSrfLandedLaunchPad" }));
            ConfigNode second = vessel.GetNodes("PART")[0].AddNode("MODULE");
            second.AddNode("ScienceData").AddValue("subjectID", "crewReport@KerbinSrfLandedLaunchPad");
            second.AddNode("ScienceData").AddValue("data", "1");
            var data = MissionStructureListBuilder.ReadSnapshotScienceData(vessel);
            Assert.Equal(new[] { "temperatureScan@KerbinSrfLandedLaunchPad", "crewReport@KerbinSrfLandedLaunchPad" },
                data.Select(d => d.SubjectId));
            Assert.All(data, d => Assert.Equal("sensorThermometer", d.PartName));
            Assert.Empty(MissionStructureListBuilder.ReadSnapshotScienceData(null));
        }
    }
}
