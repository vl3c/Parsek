using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;
using static Parsek.Tests.RetiredStandInTests;

namespace Parsek.Tests
{
    /// <summary>
    /// S4-G5: every place that says who flew names the kerbal who really sat there. The recorder
    /// writes the owner's name in a stand-in's seat, so the Timeline's <c>Lost:</c> row, the launch
    /// hover, the Kerbals window and the respawn read at a death ask the flight's seat record.
    /// </summary>
    [Collection("Sequential")]
    public class NamesWhoReallyFlewTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const string Hanley = "Hanley Kerman";
        private const string Bill = "Bill Kerman";

        private readonly List<string> logLines = new List<string>();

        public NamesWhoReallyFlewTests()
        {
            ResetAll();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ResetAll();
            KspStatePatcher.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetAll()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            CrewReservationManager.ResetReplacementsForTesting();
            LedgerOrchestrator.ResetForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            KerbalsModule.LiveClockUTProviderForTesting = null;
            KerbalsModule.MissingRespawnProviderForTesting = null;
        }

        private static KerbalsModule Kerbals => LedgerOrchestrator.Kerbals;

        // ---------------- the story: Jeb is up there in A, Hanley dies in B ----------------

        /// <summary>Jeb is left in orbit on A. Back before it, Hanley fills in and flies B, which
        /// crashes and kills him; stock crew respawn is on with a two hour timer.</summary>
        private static void JebIsUpInA_HanleyDiedInB(bool jebAboardBToo = false)
        {
            LedgerOrchestrator.Initialize();
            LoadSlot(Kerbals, Jeb, Hanley);
            Recording a = Flight("A", 410, 480, Jeb, end: KerbalEndState.Aboard);
            Recording b = Flight("B", 411, 425, Jeb, flownBy: Hanley, end: KerbalEndState.Dead);
            if (jebAboardBToo)
            {
                b.GhostVisualSnapshot.AddNode("PART").AddValue("crew", Jeb);
                b.VesselSnapshot.AddNode("PART").AddValue("crew", Jeb);
            }
            b.CrewDeathRespawns = true;
            b.CrewDeathRespawnSeconds = 7200;
            a.CrewEndStatesResolved = b.CrewEndStatesResolved = true;
            typeof(LedgerOrchestrator).GetMethod("MigrateKerbalAssignments",
                BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            KerbalsModule.LiveClockUTProviderForTesting = () => 500;
            LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineUT(500, "test");
        }

        private static List<TimelineEntry> LostRows()
            => TimelineBuilder.Build(RecordingStore.CommittedRecordings, Ledger.Actions,
                    new List<Milestone>(), _ => true)
                .Where(e => e.Type == TimelineEntryType.CrewDeath).ToList();

        [Fact]
        public void TheLostRow_NamesTheStandInWhoDied_AndWhenHeComesBack()
        {
            JebIsUpInA_HanleyDiedInB();

            Assert.Equal("Lost: Hanley Kerman (B), respawns after " + ParsekTimeFormat.FormatDuration(7200),
                LostRows().Single().DisplayText);
            Assert.Contains(logLines, l => l.Contains("[Timeline]")
                && l.Contains("Lost row: 'Hanley Kerman' sat in the seat of 'Jebediah Kerman' in recording 'B' "
                    + "(deathUT=425.0 respawnSeconds=7200)"));
        }

        [Fact]
        public void TheLostRows_NameBoth_WhenTheOwnerDiedInTheSameShip()
        {
            JebIsUpInA_HanleyDiedInB(jebAboardBToo: true);

            Assert.Equal(new[] { "Lost: Hanley Kerman (B)", "Lost: Jebediah Kerman (B)" },
                LostRows().Select(e => e.DisplayText.Split(',')[0]).OrderBy(t => t, StringComparer.Ordinal));
        }

        [Fact]
        public void TheLaunchHover_NamesWhoSatInTheSeats()
        {
            JebIsUpInA_HanleyDiedInB();
            Recording b = RecordingStore.CommittedRecordings.Single(r => r.RecordingId == "B");
            b.GhostVisualSnapshot.AddNode("PART").AddValue("crew", Bill);

            Assert.StartsWith("Crew: Hanley, Bill.",
                TimelineWindowUI.LaunchDetails(b, RecordingStore.CommittedRecordings));
            Assert.StartsWith("Crew: Jebediah.", TimelineWindowUI.LaunchDetails(
                RecordingStore.CommittedRecordings.Single(r => r.RecordingId == "A"), RecordingStore.CommittedRecordings));
        }

        // ---------------- the Missions window and the Mission Profile ----------------

        [Fact]
        public void TheMissionsWindow_AndTheMissionProfile_NameWhoFlew_WithHisOwnEnding()
        {
            JebIsUpInA_HanleyDiedInB();
            RecordingTree tree = RecordingStore.CommittedTrees.Single(t => t.Recordings.ContainsKey("B"));

            MissionStructure structure = MissionStructureBuilder.Build(tree, KerbalsModule.WhoSatInSeatOf);
            Assert.Equal(new[] { Hanley }, structure.LegsById["B"].CrewNames);
            Assert.Equal(new[] { Hanley }, MissionPresentation.ComputeSummaryFacts(
                structure, MissionThroughLineBuilder.Build(structure), MissionCompositionBuilder.Build(structure)).CrewNames);
            // The Profile lists the crew of a line that flew somewhere.
            tree.Recordings["B"].TrackSections.AddRange(new ProfilePiece("path")
                .Sec(SegmentEnvironment.ExoBallistic, 411, 425, alt0: 80000, alt1: 90000).Build().TrackSections);
            MissionProfile profile = MissionProfileBuilder.BuildProfile(
                new MissionProfileRequest
                {
                    Tree = tree, Structure = structure, Mission = new Mission("m", tree.Id, "Synthetic"),
                    BodyFacts = RecordingOptimizer.StockBodyFacts,
                    DateFormatter = ut => ut.ToString("F0", CultureInfo.InvariantCulture),
                });
            Assert.Contains(profile.SummaryFacts, f => f == "Crew of B: Hanley Kerman (lost)");

            // Loops and routes read the seats as before: whose they are.
            Assert.Equal(new[] { Jeb }, MissionStructureBuilder.Build(tree).LegsById["B"].CrewNames);
        }

        [Fact]
        public void TheMissionsWindow_NamesBoth_WhenTheOwnerWasAboardToo()
        {
            JebIsUpInA_HanleyDiedInB(jebAboardBToo: true);
            RecordingTree tree = RecordingStore.CommittedTrees.Single(t => t.Recordings.ContainsKey("B"));

            Assert.Equal(new[] { Hanley, Jeb },
                MissionStructureBuilder.Build(tree, KerbalsModule.WhoSatInSeatOf).LegsById["B"].CrewNames);
        }

        // The windows are the ones that hand the crew module's answer in.
        [Theory]
        [InlineData("MissionsWindowUI.ViewData.cs", 1)]
        [InlineData("StructureListWindowUI.cs", 2)]
        public void EveryWindowThatShowsCrew_AsksWhoSatThere(string file, int builds)
        {
            string code = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "UI", file)));
            Assert.Equal(builds, code.Split(new[] { "MissionStructureBuilder.Build" }, StringSplitOptions.None).Length - 1);
            Assert.Equal(builds, code.Split(new[] { "KerbalsModule.WhoSatInSeatOf" }, StringSplitOptions.None).Length - 1);
        }

        // ---------------- the Kerbals window ----------------

        private static KerbalsWindowUI.KerbalsViewModel Window(Func<string, bool> reFlyReachable = null)
        {
            var roster = Kerbals.Slots.Keys.Concat(Kerbals.Slots.Values.SelectMany(s => s.Chain)).Select(n => new KerbalsPresentation.RosterKerbal
                { Name = n, Trait = "Pilot" }).ToList();
            return KerbalsWindowUI.BuildViewModel(roster, Kerbals.SlotsWithoutLeavers(), Kerbals.ActiveReservations,
                Kerbals.GetRetiredKerbals(), RecordingStore.CommittedRecordings, null,
                Kerbals.RawRecordingCrewByRecordingId, CrewReservationManager.CrewReplacements,
                slot => Kerbals.GetActiveChainIndex(slot),
                ut => "D" + ut.ToString("F0", CultureInfo.InvariantCulture), reFlyReachable);
        }

        private static KerbalsPresentation.RosterRow RowOf(KerbalsWindowUI.KerbalsViewModel vm, string name)
            => vm.Roster.Involved.Concat(vm.Roster.Plain).Single(r => r.Name == name);

        [Fact]
        public void TheFlightsTab_SaysTheStandInFlewIt_UnderTheOwner()
        {
            JebIsUpInA_HanleyDiedInB();

            KerbalsPresentation.FlightGroup jeb = Window().Flights.Single();

            Assert.Equal(Jeb, jeb.KerbalName);
            Assert.Equal(new[] { "A", "B (flown by Hanley Kerman)" }, jeb.Rows.Select(r => r.MissionCellText));
            Assert.Contains(logLines, l => l.Contains("KerbalsWindow: built VM") && l.Contains("standInFlights=1"));
        }

        [Fact]
        public void TheRosterTab_NamesEachKerbalsOwnFlight_InTheStatusHover()
        {
            JebIsUpInA_HanleyDiedInB();

            KerbalsWindowUI.KerbalsViewModel vm = Window(id => id == "B");

            KerbalsPresentation.RosterRow hanley = RowOf(vm, Hanley);
            Assert.Equal(KerbalsPresentation.RosterStatus.Lost, hanley.Status);
            Assert.StartsWith("Lost on B (launched D411).", hanley.StatusTooltipText);
            Assert.EndsWith(KerbalsPresentation.LostReFlyRemedy, hanley.StatusTooltipText);
            KerbalsPresentation.RosterRow jeb = RowOf(vm, Jeb);
            Assert.Equal("Reserved: aboard A", jeb.StatusText);
            Assert.Contains("the flight A, which ends with this kerbal aboard A", jeb.StatusTooltipText);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AFlightOfTheStandInThatEndsLater_IsNotWhatHoldsTheOwner(bool sameMission)
        {
            // Both are left in orbit, Hanley later than Jeb: each is held by his own ship.
            LedgerOrchestrator.Initialize();
            LoadSlot(Kerbals, Jeb, Hanley);
            Recording a = Flight("A", 410, 480, Jeb, end: KerbalEndState.Aboard);
            Recording b = Flight("B", 411, 600, Jeb, flownBy: Hanley, end: KerbalEndState.Aboard);
            a.CrewEndStatesResolved = b.CrewEndStatesResolved = true;
            if (sameMission) b.TreeId = a.TreeId = "met-in-orbit";
            typeof(LedgerOrchestrator).GetMethod("MigrateKerbalAssignments",
                BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            KerbalsModule.LiveClockUTProviderForTesting = () => 700;
            LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineUT(700, "test");

            KerbalsWindowUI.KerbalsViewModel vm = Window();

            Assert.Equal("Reserved: aboard A", RowOf(vm, Jeb).StatusText);
            Assert.Equal("Reserved for Jebediah Kerman", RowOf(vm, Hanley).StatusText);
            // The last flight of the seat stays what it was, with the note.
            Assert.Equal("B (flown by Hanley Kerman) - Still aboard", RowOf(vm, Jeb).LastFlightText);
        }

        // ---------------- the respawn read at the death ----------------

        [Fact]
        public void TheRespawnAtTheDeath_IsReadFromTheKerbalWhoDied()
        {
            LedgerOrchestrator.Initialize();
            LoadSlot(Kerbals, Jeb, Hanley);
            Recording b = Flight("B", 411, 425, Jeb, flownBy: Hanley, end: KerbalEndState.Dead);
            KerbalsModule.MissingRespawnProviderForTesting = (string name, out double utar) =>
            {
                utar = name == Hanley ? 425 + 3600 : double.NaN;
                return name == Hanley;
            };

            Assert.True(KerbalsModule.StampCrewDeathRespawnPolicy(b, 1));
            Assert.True(b.CrewDeathRespawns);
            Assert.Equal(3600, b.CrewDeathRespawnSeconds);
        }

        // ---------------- was he used ----------------

        [Fact]
        public void TheKerbalWhoFlewWasUsed_TheKerbalWhoseSeatItIsWasNot()
        {
            LedgerOrchestrator.Initialize();
            LoadSlot(Kerbals, Jeb, Hanley);
            Flight("B", 411, 425, Jeb, flownBy: Hanley);
            typeof(LedgerOrchestrator).GetMethod("MigrateKerbalAssignments",
                BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            KerbalsModule.LiveClockUTProviderForTesting = () => 500;
            LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineUT(500, "test");

            Assert.True(Kerbals.IsKerbalInAnyRecording(Hanley));
            Assert.False(Kerbals.IsKerbalInAnyRecording(Jeb));
            Assert.Equal(new[] { Hanley }, Kerbals.RetiredKerbals);
        }

        // ---------------- a career the game recorded: bdock-relative-recorded ----------------

        private const string FirstShip = "824f7497dd4e4f20b65de63c211f1fd7";
        private const string SecondShip = "0f8785cf88b243c19926960b837600e3";
        private static readonly string[] Owners = { Bill, "Bob Kerman", "Valentina Kerman" };
        private static readonly string[] StandIns = { "Eliemy Kerman", "Wilfred Kerman", "Maurod Kerman" };

        /// <summary>Bill, Bob and Valentina went up first; their stand-ins flew a second ship,
        /// docked with them and undocked again. The save's snapshots carry the seat records the
        /// recorder wrote in that flight, its crew rows are filed under the owners.</summary>
        private static void LoadTheRecordedCareer()
        {
            string dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), "bdock-relative-recorded");
            ConfigNode scenario = FixtureCorpus.ScenarioNode(dir);
            LedgerOrchestrator.Initialize();
            CrewReservationManager.LoadCrewReplacements(scenario);
            Kerbals.LoadSlots(scenario);
            foreach (ConfigNode treeNode in scenario.GetNodes("RECORDING_TREE"))
            {
                RecordingTree tree = RecordingTree.Load(treeNode);
                RecordingStore.AddCommittedTreeForTesting(tree);
                foreach (Recording rec in tree.Recordings.Values)
                {
                    string sidecar = Path.Combine(dir, "Parsek", "Recordings", rec.RecordingId);
                    FixtureCorpus.LoadSnapshotSidecars(rec, sidecar + "_vessel.craft", sidecar + "_ghost.craft");
                    RecordingStore.AddRecordingWithTreeForTesting(rec);
                }
            }
            Assert.True(Ledger.LoadFromFile(Path.Combine(dir, "Parsek", "GameState", "ledger.pgld")));
            typeof(LedgerOrchestrator).GetMethod("MigrateKerbalAssignments",
                BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            KerbalsModule.LiveClockUTProviderForTesting = () => 8856;
            LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineUT(8856, "test");
        }

        [Fact]
        public void ARecordedFlightOfThreeStandIns_IsTheirs_InTheWindowAndTheTimeline()
        {
            LoadTheRecordedCareer();

            foreach (KerbalsPresentation.FlightGroup group in Window().Flights)
            {
                string standIn = StandIns[Array.IndexOf(Owners, group.KerbalName)];
                Assert.Equal(new[] { "Kerbal X", "Kerbal X (flown by " + standIn + ")" },
                    group.Rows.Select(r => r.MissionCellText));
            }
            Assert.Equal(3, Window().Flights.Count);
            Assert.StartsWith("Crew: Eliemy, Wilfred, Maurod.", LaunchHover(SecondShip));
            Assert.StartsWith("Crew: Bill, Bob, Valentina.", LaunchHover(FirstShip));
            Assert.All(Owners.Concat(StandIns), n => Assert.True(Kerbals.IsReservedNow(n), n + " is still up there"));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OfTheTwoRecordedShips_TheOneThatComesHome_FreesItsOwnCrewOnly(bool ownersFirst)
        {
            LoadTheRecordedCareer();
            Recording home = RecordingStore.CommittedRecordings.Single(r => r.RecordingId ==
                (ownersFirst ? "de0a6f3aae1f4aefbb14d60fa6be0c1b" : "7f40e4ac52c54d93b332e0fd0db9bc5a"));
            string[] homeCrew = ownersFirst ? Owners : StandIns, stillUp = ownersFirst ? StandIns : Owners;

            KerbalsModule.LiveClockUTProviderForTesting = () => 9000;
            Assert.Equal(3, LedgerOrchestrator.OnRealVesselCrewRecovered(
                9000, home.VesselPersistentId, home.RecordedVesselGuid, "Kerbal X", homeCrew));

            Assert.All(homeCrew, n => Assert.False(Kerbals.IsReservedNow(n), n + " is home and must be free"));
            Assert.All(stillUp, n => Assert.True(Kerbals.IsReservedNow(n), n + " is still up there"));
        }

        private static string LaunchHover(string recordingId)
            => TimelineWindowUI.LaunchDetails(RecordingStore.CommittedRecordings.Single(
                r => r.RecordingId == recordingId), RecordingStore.CommittedRecordings);
    }
}
