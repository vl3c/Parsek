using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A kerbal a crew mod takes out of a recorded ship alive (Recording.CrewTakenOutAlive): when he is
    /// noted, how the note is carried, and that he is free from then on instead of lost
    /// (CREW-MANIFEST-SKIPS-THE-KERBAL-RULES; design 9.3).
    /// </summary>
    [Collection("Sequential")]
    public class CrewTakenOutTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman", Bill = "Bill Kerman", Leia = "Leia Kerman";

        private readonly List<string> logLines = new List<string>();

        public CrewTakenOutTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            LedgerOrchestrator.SetKerbalsForTesting(new KerbalsModule());
        }

        public void Dispose()
        {
            LedgerOrchestrator.SetKerbalsForTesting(new KerbalsModule());
            CrewReservationManager.ResetReplacementsForTesting();
            GameStateStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static List<CrewTakenOutTracker.CrewAboard> Crew(params string[] names) =>
            names.Select(n => new CrewTakenOutTracker.CrewAboard { RosterName = n, Owner = n }).ToList();

        private static CrewTakenOutTracker.CrewAboard StandIn(string name, string owner) =>
            new CrewTakenOutTracker.CrewAboard { RosterName = name, Owner = owner };

        private static CrewTakenOut Out(double ut, string kerbal, string standIn = null) =>
            new CrewTakenOut { UT = ut, Kerbal = kerbal, StandIn = standIn };

        private static string[] Words(List<CrewTakenOut> list) =>
            list?.Select(e => e.UT.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "/" + e.Kerbal)
                .ToArray();

        // ---- noting ----

        [Fact]
        public void OnlyAKerbalWhoIsFree_IsNoted()
        {
            var rec = new Recording { RecordingId = "out", VesselName = "Ship" };
            // Nothing is known of the crew before the first look.
            CrewTakenOutTracker.Note(rec, 5, null, Crew(Jeb, Bill), _ => true);
            Assert.Null(rec.CrewTakenOutAlive);
            // Dead, or on EVA, or in a piece that came off.
            CrewTakenOutTracker.Note(rec, 10, Crew(Jeb, Bill), Crew(Jeb), _ => false);
            Assert.Null(rec.CrewTakenOutAlive);

            CrewTakenOutTracker.Note(rec, 20, Crew(Jeb, Bill), Crew(Jeb), _ => true);
            Assert.Equal(new[] { "20/" + Bill }, Words(rec.CrewTakenOutAlive));
            Assert.Contains(logLines, l => l.Contains("[CrewTakenOut]")
                && l.Contains("Taken out alive: kerbal='" + Bill + "'") && l.Contains("rec=out") && l.Contains("ut=20.00"));
        }

        // Ship Manifest's transfer has the kerbal in no ship for some seconds; and a later crash of the
        // ship he came back to must find him aboard.
        [Fact]
        public void AboardAgain_TakesHimOffTheList()
        {
            var rec = new Recording { RecordingId = "out", VesselName = "Ship" };
            CrewTakenOutTracker.Note(rec, 20, Crew(Jeb, Bill), Crew(Jeb), _ => true);
            CrewTakenOutTracker.Note(rec, 27, Crew(Jeb), Crew(Jeb, Bill), _ => true);
            Assert.Null(rec.CrewTakenOutAlive);
            Assert.Contains(logLines, l => l.Contains("Aboard again: kerbal='" + Bill + "'"));
        }

        [Fact]
        public void ASwapWithTheStandIn_IsNobodyTakenOut()
        {
            var rec = new Recording { RecordingId = "out" };
            var standIn = new List<CrewTakenOutTracker.CrewAboard> { StandIn(Leia, Jeb) };
            CrewTakenOutTracker.Note(rec, 10, Crew(Jeb), standIn, _ => true);
            Assert.Null(rec.CrewTakenOutAlive);

            // The stand-in himself taken out: the owner's place, under the stand-in's own name.
            var asked = new List<string>();
            CrewTakenOutTracker.Note(rec, 20, standIn, Crew(), n => { asked.Add(n); return true; });
            Assert.Equal(new[] { Leia }, asked);
            CrewTakenOut entry = Assert.Single(rec.CrewTakenOutAlive);
            Assert.Equal(Jeb, entry.Kerbal);
            Assert.Equal(Leia, entry.StandIn);
        }

        // ---- carrying ----

        [Fact]
        public void ACut_RepeatsTheEarlierEntriesOnTheLaterHalf_AndAJoinDropsThem()
        {
            var first = new List<CrewTakenOut> { Out(10, Bill), Out(30, Jeb) };
            List<CrewTakenOut> second = CrewTakenOutList.SplitAtUT(ref first, 20);
            Assert.Equal(new[] { "10/" + Bill }, Words(first));
            Assert.Equal(new[] { "20/" + Bill, "30/" + Jeb }, Words(second));
            Assert.Equal(new[] { "10/" + Bill, "30/" + Jeb }, Words(CrewTakenOutList.Concat(first, second)));

            List<CrewTakenOut> none = null;
            Assert.Null(CrewTakenOutList.SplitAtUT(ref none, 20));
            Assert.Null(CrewTakenOutList.Concat(null, null));
        }

        [Fact]
        public void GoingBackInTime_DropsTheEntry_AndACutOffTailKeepsIt()
        {
            var list = new List<CrewTakenOut> { Out(10, Bill), Out(30, Jeb) };
            CrewTakenOutList.ClampPastUT(list, 25);
            Assert.Equal(new[] { "10/" + Bill, "25/" + Jeb }, Words(list));
            Assert.True(CrewTakenOutList.TrimPastUT(list, 20));
            Assert.Equal(new[] { "10/" + Bill }, Words(list));
            Assert.False(CrewTakenOutList.TrimPastUT(list, 20));
        }

        [Fact]
        public void AnEntryThisBuildCannotRead_IsHeldAndWrittenBack()
        {
            var node = new ConfigNode("RECORDING");
            ConfigNode list = node.AddNode(CrewTakenOutCodec.NodeName);
            ConfigNode bad = list.AddNode(CrewTakenOutCodec.KerbalNodeName);
            bad.AddValue("ut", "soon");
            bad.AddValue("later", "field");
            ConfigNode good = list.AddNode(CrewTakenOutCodec.KerbalNodeName);
            good.AddValue("ut", "12.5");
            good.AddValue("name", Bill);

            List<CrewTakenOut> read = CrewTakenOutCodec.Deserialize(node, "rec");
            Assert.True(read[0].IsRaw);
            Assert.True(CrewTakenOutList.Contains(read, Bill));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("holding 1 unreadable KERBAL node(s) of 2"));

            var back = new ConfigNode("RECORDING");
            CrewTakenOutCodec.Serialize(back, read);
            Assert.Equal(node.ToString(), back.ToString());

            var empty = new ConfigNode("RECORDING");
            CrewTakenOutCodec.Serialize(empty, null);
            Assert.False(empty.HasNode(CrewTakenOutCodec.NodeName));
        }

        // ---- what became of him ----

        private static ConfigNode Snapshot(params string[] crew)
        {
            var snapshot = new ConfigNode("VESSEL");
            ConfigNode part = snapshot.AddNode("PART");
            foreach (string name in crew) part.AddValue("crew", name);
            return snapshot;
        }

        private static Recording Flight(string id, string[] start, string[] end, TerminalState? terminal,
            double from = 100, double to = 200)
        {
            return new Recording
            {
                RecordingId = id, VesselName = id, TreeId = "tree", TerminalStateValue = terminal,
                GhostVisualSnapshot = Snapshot(start), VesselSnapshot = end != null ? Snapshot(end) : null,
                ExplicitStartUT = from, ExplicitEndUT = to,
            };
        }

        private static KerbalEndState EndOf(Recording rec, string kerbal)
        {
            KerbalsModule.PopulateCrewEndStates(rec);
            return rec.CrewEndStates[kerbal];
        }

        [Theory]
        [InlineData(TerminalState.Landed)]
        [InlineData(TerminalState.Orbiting)]
        [InlineData(TerminalState.Destroyed)]
        [InlineData(TerminalState.Docked)]
        [InlineData(null)]
        public void TakenOut_IsNeverLost_HoweverTheShipEnds(TerminalState? terminal)
        {
            Recording rec = Flight("f", new[] { Jeb, Bill }, new[] { Jeb }, terminal);
            rec.CrewTakenOutAlive = new List<CrewTakenOut> { Out(150, Bill) };
            Assert.Equal(KerbalEndState.Unknown, EndOf(rec, Bill));

            KerbalsModule module = Walk(rec);
            Assert.True(module.IsReservedAt(Bill, 199));
            Assert.False(module.IsReservedAt(Bill, 201));
            Assert.True(module.IsReservedAt(Jeb, 201));
        }

        [Fact]
        public void WithoutTheEntry_AMissingKerbalStillReadsAsLost()
        {
            Assert.Equal(KerbalEndState.Dead,
                EndOf(Flight("f", new[] { Jeb, Bill }, new[] { Jeb }, TerminalState.Landed), Bill));
        }

        [Fact]
        public void NamedByTheEndOfAShipThatIsThere_HeIsAboard()
        {
            Recording rec = Flight("f", new[] { Jeb, Bill }, new[] { Jeb, Bill }, TerminalState.Landed);
            rec.CrewTakenOutAlive = new List<CrewTakenOut> { Out(150, Bill) };
            Assert.Equal(KerbalEndState.Aboard, EndOf(rec, Bill));
        }

        [Fact]
        public void TakenOut_IsNoRecordedDeath()
        {
            Recording rec = Flight("f", new[] { Jeb, Bill }, new[] { Jeb }, TerminalState.Destroyed);
            Assert.Equal(new[] { Bill }, KerbalsModule.CollectRecordedCrewDeaths(rec, null));
            rec.CrewTakenOutAlive = new List<CrewTakenOut> { Out(150, Bill) };
            Assert.Empty(KerbalsModule.CollectRecordedCrewDeaths(rec, null));
        }

        // The flight up to the piece he was taken out of has no ending of its own, so its hold is open:
        // no recovery ever ends it.
        [Fact]
        public void TheEarlierPartsOfTheFlight_LetHimGoToo()
        {
            Recording first = Flight("first", new[] { Jeb, Bill }, null, null, 100, 150);
            Recording second = Flight("second", new[] { Jeb, Bill }, new[] { Jeb }, TerminalState.Landed, 150, 300);
            second.CrewTakenOutAlive = new List<CrewTakenOut> { Out(200, Bill) };

            KerbalsModule module = Walk(first, second);
            Assert.False(module.IsReservedAt(Bill, 301));
            Assert.True(module.IsReservedAt(Bill, 250));
            Assert.True(module.IsReservedAt(Jeb, 301));
            // The ship came home without him.
            second.TerminalStateValue = TerminalState.Recovered;
            Assert.False(Walk(first, second).IsReservedAt(Bill, 301));
            second.TerminalStateValue = TerminalState.Landed;

            second.CrewTakenOutAlive = null;
            second.CrewEndStates = null;
            second.CrewEndStatesResolved = false;
            Assert.True(Walk(first, second).IsReservedAt(Bill, 301));
        }

        // catches: leaving one ship freeing him from another ship of the same mission he boarded
        // after that, which ended no later than the first.
        [Theory]
        [InlineData(500, false)]
        [InlineData(400, false)]
        [InlineData(280, true)]
        public void AnotherShipOfTheMissionHeBoardedLater_KeepsHim(double otherEnd, bool cut)
        {
            Recording left = Flight("left", new[] { Jeb, Bill }, new[] { Jeb }, TerminalState.Landed, 100, 500);
            left.CrewTakenOutAlive = new List<CrewTakenOut> { Out(150, Bill) };
            Recording boarded = Flight("boarded", new[] { Bill }, new[] { Bill }, TerminalState.Landed, 200, otherEnd);
            if (!cut)
            {
                Assert.True(Walk(left, boarded).IsReservedAt(Bill, 501));
                return;
            }
            // The later half of a cut flight carries a copy of the entry, dated at the cut.
            Recording half = Flight("half", new[] { Jeb, Bill }, new[] { Jeb }, TerminalState.Landed, 300, 500);
            half.CrewTakenOutAlive = new List<CrewTakenOut> { Out(300, Bill) };
            Recording start = Flight("start", new[] { Jeb, Bill }, null, null, 100, 300);
            start.CrewTakenOutAlive = new List<CrewTakenOut> { Out(150, Bill) };
            Assert.True(Walk(start, half, boarded).IsReservedAt(Bill, 501));
            Assert.False(Walk(start, half).IsReservedAt(Bill, 501));
        }

        // catches: terminating the ship he left, or its retirement at the KSC, ending his hold on the
        // ship he boarded since.
        [Fact]
        public void TheShipHeLeftIsTerminatedOrRetired_TheShipHeBoardedKeepsHim()
        {
            Recording left = Flight("left", new[] { Jeb, Bill }, new[] { Jeb }, TerminalState.Landed, 100, 500);
            left.CrewTakenOutAlive = new List<CrewTakenOut> { Out(150, Bill) };
            KerbalsModule.PopulateCrewEndStates(left);
            var rows = new List<GameAction>
            {
                new GameAction { UT = 900, Type = GameActionType.VesselTerminated, RecordingId = "left" },
            };
            foreach (var state in left.CrewEndStates)
                rows.Add(new GameAction
                {
                    UT = 100, Type = GameActionType.KerbalAssignment, RecordingId = "left",
                    KerbalName = state.Key, KerbalRole = "Pilot", KerbalEndStateField = state.Value,
                });
            var takenOut = new Dictionary<string, Recording> { ["left"] = left };

            var terminated = new Dictionary<string, List<KerbalsModule.RecoveryClosure>>();
            Assert.Equal(1, KerbalsModule.CollectTerminationClosures(rows, terminated, takenOut));
            Assert.Equal(new[] { Jeb }, terminated.Keys);

            var retired = new Dictionary<string, List<KerbalsModule.RecoveryClosure>>();
            int recoveries;
            Assert.Equal(1, KerbalsModule.CollectKscRetirementClosures(
                rows, new Dictionary<string, double> { ["left"] = 500 }, retired, null, out recoveries, takenOut));
            Assert.Equal(new[] { Jeb }, retired.Keys);
        }

        // The same through the whole walk, which has to hand the collector who was taken out (the KSC
        // retirement half: KscPadRetirementTests.Crew_TakenOutBeforeAPadRetiredFlightEnds_IsNotFreedByIt).
        [Fact]
        public void InTheWalk_TerminatingTheShipHeLeftKeepsHimOnTheShipHeBoarded()
        {
            Recording left = Flight("left", new[] { Jeb, Bill }, new[] { Jeb }, TerminalState.Landed, 100, 500);
            left.CrewTakenOutAlive = new List<CrewTakenOut> { Out(150, Bill) };
            Recording boarded = Flight("boarded", new[] { Bill }, new[] { Bill }, TerminalState.Landed, 200, 400);
            var end = new GameAction { UT = 900, Type = GameActionType.VesselTerminated, RecordingId = "left" };

            KerbalsModule module = Walk(end, left, boarded);
            Assert.False(module.IsReservedAt(Jeb, 901));
            Assert.True(module.IsReservedAt(Bill, 901));
        }

        private static KerbalsModule Walk(params Recording[] recordings) => Walk(null, recordings);

        private static KerbalsModule Walk(GameAction shipEnd, params Recording[] recordings)
        {
            RecordingStore.ResetForTesting();
            var tree = new RecordingTree
            {
                Id = "tree", TreeName = "tree", RootRecordingId = recordings[0].RecordingId,
            };
            var actions = new List<GameAction>();
            foreach (Recording rec in recordings)
            {
                tree.AddOrReplaceRecording(rec);
                KerbalsModule.PopulateCrewEndStates(rec, tree);
                foreach (LedgerOrchestrator.CrewInfo member in LedgerOrchestrator.ExtractCrewFromRecording(rec))
                    actions.Add(new GameAction
                    {
                        UT = rec.StartUT, Type = GameActionType.KerbalAssignment, RecordingId = rec.RecordingId,
                        KerbalName = member.Name, KerbalRole = "Pilot", StartUT = (float)rec.StartUT,
                        EndUT = (float)rec.EndUT, KerbalEndStateField = member.EndState,
                    });
            }
            if (shipEnd != null) actions.Add(shipEnd);
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording rec in recordings) RecordingStore.AddCommittedInternal(rec);

            var module = new KerbalsModule();
            module.Reset();
            module.PrePass(actions, 1000);
            foreach (GameAction action in actions) module.ProcessAction(action);
            module.PostWalk();
            return module;
        }

        // ---- the visit and the pad ----

        [Fact]
        public void AVisitThatTookAKerbalOut_IsKept()
        {
            var visit = new Recording { RecordingId = "visit", VesselName = "Ship" };
            for (double ut = 10; ut <= 30; ut += 10)
                visit.Points.Add(new TrajectoryPoint { ut = ut, bodyName = "Kerbin" });
            Assert.True(SwitchSegmentNoOpClassifier.IsNoOpSegment(visit, false, out _));
            Assert.True(SwitchSegmentNoOpClassifier.IsNoOpResumeTail(visit, 10, out _));

            visit.CrewTakenOutAlive = new List<CrewTakenOut> { Out(20, Bill) };
            Assert.False(SwitchSegmentNoOpClassifier.IsNoOpSegment(visit, false, out string why));
            Assert.Equal("crew-taken-out", why);
            Assert.False(SwitchSegmentNoOpClassifier.IsNoOpResumeTail(visit, 10, out why));
            Assert.Equal("crew-taken-out", why);
            Assert.True(SwitchSegmentNoOpClassifier.IsNoOpResumeTail(visit, 25, out _));
        }

        [Fact]
        public void AVesselChangeToTheSameShipOnThePad_ArmsNothing()
        {
            Assert.True(ParsekFlightPostSwitchAutoRecord.IsRepeatedVesselChangeOnThePad(7, 7, true, false));
            // A real switch to a ship on the pad, the scene's first change, a parked ship, a flight under way.
            Assert.False(ParsekFlightPostSwitchAutoRecord.IsRepeatedVesselChangeOnThePad(8, 7, true, false));
            Assert.False(ParsekFlightPostSwitchAutoRecord.IsRepeatedVesselChangeOnThePad(0, 7, true, false));
            Assert.False(ParsekFlightPostSwitchAutoRecord.IsRepeatedVesselChangeOnThePad(7, 7, false, false));
            Assert.False(ParsekFlightPostSwitchAutoRecord.IsRepeatedVesselChangeOnThePad(7, 7, true, true));
        }
    }
}
