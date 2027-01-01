using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The biome and the amounts a recording ends with when it ends without a captured stop (a
    /// scene exit, a commit), and the start amounts they are compared to (todo END-FACTS-NOT-SAVED).
    /// </summary>
    [Collection("Sequential")]
    public class EndFactsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public EndFactsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static string Biome(string body, double lat, double lon)
            => body == "Mun" && lat == 3.0 && lon == 4.0 ? "Midlands" : null;

        private static Dictionary<string, int> Crew(ConfigNode ship)
            => new Dictionary<string, int> { { "Pilot", 1 } };

        private static ConfigNode Ship(double fuel)
        {
            var n = new ConfigNode("VESSEL");
            ConfigNode part = n.AddNode("PART");
            part.AddValue("name", "fuelTank");
            part.AddValue("persistentId", "501");
            ConfigNode resource = part.AddNode("RESOURCE");
            resource.AddValue("name", "LiquidFuel");
            resource.AddValue("amount", fuel.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            resource.AddValue("maxAmount", "90");
            return n;
        }

        private static Recording Ended(string id, TerminalState terminal, ConfigNode snapshot)
        {
            var rec = new Recording { RecordingId = id, VesselSnapshot = snapshot };
            rec.StampTerminalState(terminal, "test");
            rec.TerminalPosition = new SurfacePosition { body = "Mun", latitude = 3.0, longitude = 4.0 };
            return rec;
        }

        private static RecordingTree Tree(string active, params Recording[] recs)
        {
            var tree = new RecordingTree { Id = "t", TreeName = "Mun Lander", ActiveRecordingId = active };
            foreach (Recording rec in recs)
                tree.Recordings[rec.RecordingId] = rec;
            return tree;
        }

        private static Dictionary<string, ResourceAmount> Fuel(double amount)
            => new Dictionary<string, ResourceAmount>
            {
                { "LiquidFuel", new ResourceAmount { amount = amount, maxAmount = 90.0 } },
            };

        [Fact]
        public void LandedFlight_GetsItsBiomeAndWhatIsAboard()
        {
            Recording lander = Ended("lander", TerminalState.Landed, Ship(90.0));
            RecordingTree tree = Tree("lander", lander);
            Dictionary<Recording, ConfigNode> before = EndFacts.SnapshotsBeforeFinalize(tree.Recordings.Values);
            lander.VesselSnapshot = Ship(12.0);

            EndFacts.TakeForFinalizedTree(tree.Recordings.Values, tree.ActiveRecordingId, tree.TreeName,
                before, id => false, Biome, Crew);

            Assert.Equal("Midlands", lander.EndBiome);
            Assert.Equal(12.0, lander.EndResources["LiquidFuel"].amount);
            Assert.Equal(1, lander.EndCrew["Pilot"]);
            Assert.Contains(logLines, l => l.Contains("[EndFacts]") && l.Contains("biomes=1 amounts=1"));
        }

        // An older snapshot (the vessel was not there to be read) says nothing of the end.
        [Fact]
        public void SnapshotNotTakenAtTheEnd_GivesNoAmounts()
        {
            Recording lander = Ended("lander", TerminalState.Landed, Ship(90.0));
            RecordingTree tree = Tree("lander", lander);

            EndFacts.TakeForFinalizedTree(tree.Recordings.Values, tree.ActiveRecordingId, tree.TreeName,
                EndFacts.SnapshotsBeforeFinalize(tree.Recordings.Values), id => false, Biome, Crew);

            Assert.Equal("Midlands", lander.EndBiome);
            Assert.Null(lander.EndResources);
        }

        // A committed recording does not change; the one being flown is still open.
        [Fact]
        public void CommittedRecording_KeepsWhatItHas_UnlessItIsFlown()
        {
            Recording old = Ended("old", TerminalState.Landed, null);
            Recording flown = Ended("flown", TerminalState.Landed, null);
            RecordingTree tree = Tree("flown", old, flown);
            Dictionary<Recording, ConfigNode> before = EndFacts.SnapshotsBeforeFinalize(tree.Recordings.Values);
            old.VesselSnapshot = Ship(5.0);
            flown.VesselSnapshot = Ship(6.0);

            EndFacts.TakeForFinalizedTree(tree.Recordings.Values, tree.ActiveRecordingId, tree.TreeName,
                before, id => true, Biome, Crew);

            Assert.Null(old.EndBiome);
            Assert.Null(old.EndResources);
            Assert.Equal("Midlands", flown.EndBiome);
            Assert.Equal(6.0, flown.EndResources["LiquidFuel"].amount);
        }

        [Theory]
        [InlineData(TerminalState.Splashed, true, true)]
        [InlineData(TerminalState.Orbiting, false, true)]
        [InlineData(TerminalState.Docked, false, true)]
        [InlineData(TerminalState.Destroyed, false, false)]
        public void EachEnding_GetsOnlyWhatItCanSay(TerminalState terminal, bool biome, bool amounts)
        {
            Recording rec = Ended("r", terminal, Ship(8.0));

            Assert.Equal(biome, EndFacts.TakeBiome(rec, Biome));
            Assert.Equal(amounts, EndFacts.TakeAmounts(rec, Crew));

            Assert.Equal(biome ? "Midlands" : null, rec.EndBiome);
            Assert.Equal(amounts, rec.EndResources != null);
        }

        [Fact]
        public void PlaceWithNoBiome_KeepsTheOneItHas()
        {
            Recording rec = Ended("r", TerminalState.Landed, null);
            rec.EndBiome = "Highlands";

            Assert.False(EndFacts.TakeBiome(rec, (b, la, lo) => null));

            Assert.Equal("Highlands", rec.EndBiome);
        }

        // The finalization itself asks for the end facts, after every ending is final.
        [Fact]
        public void TheFinalization_TakesTheEndFacts()
        {
            var vessel = new Recording { RecordingId = "r" };
            vessel.StampTerminalState(TerminalState.Landed, "test");

            ParsekFlight.FinalizeTreeRecordingsAfterFlush(
                Tree("r", vessel), 100.0, isSceneExit: false, findVesselByPid: pid => null);

            Assert.Contains(logLines, l => l.Contains("[EndFacts]") && l.Contains("End facts taken: tree='Mun Lander'"));
        }

        // The ship flew on: the facts go with the ending they belong to.
        [Fact]
        public void EndingTakenBack_DropsItsFacts()
        {
            Recording rec = Ended("r", TerminalState.Landed, Ship(8.0));
            rec.EndBiome = "Midlands";
            EndFacts.TakeAmounts(rec, Crew);

            PredictedEndingTakeover.ReopenSwitchClosedRecording(rec, "test");

            Assert.Null(rec.EndBiome);
            Assert.Null(rec.EndResources);
        }

        // ---------------------------------------------------------------- start amounts

        [Fact]
        public void StartAmounts_AreWrittenAtTheBirthOfTheRecording()
        {
            var rec = new Recording { RecordingId = "r" };

            Assert.True(FlightRecorder.AdoptStartAmountsAtBirth(rec, Fuel(90.0), null, 2, 10.0));

            Assert.Equal(90.0, rec.StartResources["LiquidFuel"].amount);
            Assert.Equal(2, rec.StartInventorySlots);
            Assert.Contains(logLines, l => l.Contains("[Recorder]") && l.Contains("start amounts written"));
        }

        [Fact]
        public void StartAmounts_OfAResume_AreNotThoseOfTheStart()
        {
            var resumed = new Recording { RecordingId = "r" };
            resumed.Points.Add(new TrajectoryPoint { ut = 5.0 });
            var withStart = new Recording { RecordingId = "s", StartResources = Fuel(90.0) };

            Assert.False(FlightRecorder.AdoptStartAmountsAtBirth(resumed, Fuel(40.0), null, 0, 10.0));
            Assert.False(FlightRecorder.AdoptStartAmountsAtBirth(withStart, Fuel(40.0), null, 0, 10.0));
            Assert.False(FlightRecorder.AdoptStartAmountsAtBirth(null, Fuel(40.0), null, 0, 10.0));

            Assert.Null(resumed.StartResources);
            Assert.Equal(90.0, withStart.StartResources["LiquidFuel"].amount);
            Assert.Contains(logLines, l => l.Contains("not-at-birth"));
            Assert.Contains(logLines, l => l.Contains("already-captured"));
        }

        // ---------------------------------------------------------------- a flight cut into pieces

        private static Recording Piece(int index, double? start = null, double? end = null)
            => new Recording
            {
                RecordingId = "p" + index, ChainId = "c", ChainIndex = index,
                StartResources = start.HasValue ? Fuel(start.Value) : null,
                EndResources = end.HasValue ? Fuel(end.Value) : null,
            };

        private static Recording StartOf(Recording[] pieces, int of)
            => EndFacts.StartOf(pieces[of],
                r => Array.Find(pieces, p => p.ChainIndex == r.ChainIndex - 1));

        [Fact]
        public void LastPieceOfAFlight_IsComparedToItsFirst()
        {
            Recording[] flight = { Piece(0, start: 90.0), Piece(1), Piece(2, end: 12.0) };

            Assert.Same(flight[0], StartOf(flight, 2));
            Assert.Null(StartOf(flight, 1));
        }

        // The earlier flight of the chain ended with its own amounts: its start is not this one's.
        [Fact]
        public void TheWalkStopsAtAnEarlierFlight()
        {
            Recording[] chain = { Piece(0, start: 90.0), Piece(1, end: 50.0), Piece(2, end: 12.0) };

            Assert.Null(StartOf(chain, 2));
        }

        [Fact]
        public void WholeFlight_IsItsOwnStart()
        {
            Recording[] flight = { Piece(0, start: 90.0, end: 12.0) };

            Assert.Same(flight[0], StartOf(flight, 0));
        }
    }
}
