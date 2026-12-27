using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The board over dates that were really flown (multiplayer T-52; plan test-and-harness): the ledgers of
    /// the career saves, read as a player's own model, through the table that a standing holds.
    /// </summary>
    [Collection("Sequential")]
    public class RealLedgerBoardTests : IDisposable
    {
        private const string Hash = "00ff00ff00ff00ff";
        private static readonly StandingLook Look = new StandingLook { DisplayName = "x", Look = 1, SiteSlot = 1 };

        public RealLedgerBoardTests()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
        }

        public void Dispose()
        {
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            MissionStore.ResetForTesting();
            GroupHierarchyStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            EffectiveState.ResetCachesForTesting();
        }

        /// <summary>What the player of that save shares first, with every date <paramref name="shift"/> later.</summary>
        /// <param name="change">What is different in the save's recordings.</param>
        private static Standing Shared(string player, string save, double shift = 0, Action<Recording> change = null)
        {
            Reset();
            ParsekLog.SuppressLogging = true;
            foreach (ConfigNode node in FixtureCorpus.ScenarioNode(save).GetNodes("RECORDING_TREE"))
            {
                RecordingTree tree = RecordingTree.Load(node);
                RecordingStore.AddCommittedTreeInternal(tree);
                foreach (Recording rec in tree.Recordings.Values)
                {
                    // Flights older than the content hashes; a race save has none.
                    rec.PrecHash = rec.PrecHash ?? Hash;
                    if (rec.VesselSnapshotHash == null)
                        rec.GhostSnapshotHash = rec.GhostSnapshotHash ?? Hash;
                    change?.Invoke(rec);
                    RecordingStore.AddCommittedInternal(rec);
                }
            }
            Assert.True(Ledger.LoadFromNode(FixtureCorpus.LoadTextNode(Path.Combine(save, "Parsek", "GameState", "ledger.pgld"))));
            PublicState state = new RaceExportSource(new OwnMirrorIndex(), PublicPayloadFixtures.GravParameterOf, ParsekRaceBoot.FlownTree, () => false).Snapshot(null).Shared;
            Assert.Empty(state.NotReadyTrees);
            Standing standing = RaceSync.Compose(state, Look, default(StandingGame));
            standing.PlayerId = player;
            standing.Seq = 1;
            standing.Look.DisplayName = player;
            standing.FormatClass = RaceFormatClass.Current;
            standing.Milestones.AddRange(MilestoneTable.Build(state, new List<StandingMilestone>(), new Dictionary<string, int>(), 1).Rows);
            for (int i = 0; i < standing.Milestones.Count; i++)
            {
                StandingMilestone row = standing.Milestones[i];
                row.UT += shift;
                standing.Milestones[i] = row;
            }
            foreach (StandingRecording rec in standing.Recordings)
            {
                rec.StartUT += shift;
                rec.EndUT += shift;
            }
            return standing;
        }

        private static string Harness(string save)
        {
            return Path.Combine(FixtureCorpus.HarnessSavesRoot(), save);
        }

        private static string Flown(string save)
        {
            return Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek.Tests", "Fixtures", save);
        }

        private static RaceBoard Board(Standing own, params Standing[] rivals)
        {
            return RaceBoard.Compute(new RaceManifest { LadderId = RaceFormat.LadderStandard1 }, RacePlayerRecords.Build(
                rivals.Select(s => new RivalStandingVerdict { PlayerId = s.PlayerId, Shared = s }), own.PlayerId, own.Look, own), null);
        }

        private static string Totals(RaceBoard board)
        {
            return string.Join(" ", board.Players.Select((p, i) => p.DisplayName + "=" + board.Scores[i].ToDisplay() + "/" + board.HeldCounts[i]));
        }

        [Fact]
        public void ACareer_ScoresEveryStepItFlew()
        {
            RaceBoard board = Board(Shared("ana", Harness("cs-career-mun4")));
            Assert.Equal("ReachedSpace: ana @533.3998873900141 16.00; Kerbin/Orbit: ana @611.79373901347844 24.00; "
                + "Kerbin/ReturnFromOrbit: ana @1386.4043090813573 24.00; Mun/Flyby: ana @16674.27230102543 26.00; Mun/Orbit: ana @88074.5601225795 25.00; "
                + "Mun/ReturnFromOrbit: ana @119597.5883337073 25.00", BoardFixture.Held(board));
            Assert.Equal("ana=140.00/6", Totals(board));
        }

        /// <summary>
        /// A player's own career, with rows of the Tracking Station and of the Space Center that name no flight.
        /// None was being recorded at their dates, so they stay without one, on the ladder or not.
        /// </summary>
        [Fact]
        public void TheLargestCareer_HasDatesThatNoFlightShows()
        {
            Standing own = Shared("ana", Flown("C1Career"));
            Assert.Equal("FirstCrewToSurvive Kerbin/Escape Kerbin/Science Orbit Sun/Flyby",
                string.Join(" ", own.Milestones.Where(m => m.RecordingId == "").Select(m => m.MilestoneId)));
            Assert.Equal("ReachedSpace: ana @355.53588989251961 16.00; Kerbin/ReturnFromOrbit: ana @1101852.0887924731 24.00; "
                + "Mun/Flyby: ana @274216.44204875379 26.00; Mun/ReturnFromOrbit: ana @2053789.5007578237 25.00; Minmus/Flyby: ana @453543.36246005312 29.00", BoardFixture.Held(Board(own)));
        }

        /// <summary>
        /// R7-04: dockings that were flown. Stock recorded each as the first at its body; the recorder's own
        /// recording of the docked ship tells those in orbit from those of rovers.
        /// </summary>
        [Theory]
        [InlineData("station-stay-recorded", "Kerbin/Docking", true)]
        [InlineData("bdock-recorded", "Kerbin/Docking", true)]
        [InlineData("duna-two-stations-recorded", "Duna/Docking", true)]
        [InlineData("rover-relay-recorded", "Kerbin/Docking", false)]
        [InlineData("rover-route-recorded", "Kerbin/Docking", false)]
        [InlineData("miner-launch-recorded", "Kerbin/Docking", false)]
        public void AFlownDocking_IsSharedAsWhereItWas(string save, string id, bool inOrbit)
        {
            Standing own = Shared("ana", Harness(save));
            StandingMilestone docking = own.Milestones.Single(m => m.MilestoneId == id);
            Assert.Equal(inOrbit, docking.InOrbit);
            Assert.All(own.Milestones.Where(m => m.MilestoneId != id), m => Assert.False(m.InOrbit, m.MilestoneId));
            if (id == "Kerbin/Docking")
                Assert.Equal(inOrbit, BoardFixture.Held(Board(own)).Contains(id));
        }

        /// <summary>
        /// Two ships that dock while a third one is flown: stock gives the milestone, and the recording of the docked ship has no
        /// start situation (<c>BackgroundRecorder.CaptureChildStartState</c>). The snapshots are the ones the game wrote.
        /// </summary>
        [Theory]
        [InlineData("bdock-recorded", true)]
        [InlineData("station-stay-recorded", true)]
        [InlineData("rover-relay-recorded", false)]
        [InlineData("rover-route-recorded", false)]
        public void ADockingOfTwoShipsNobodyFlew_IsSharedAsWhereItWas(string save, bool inOrbit)
        {
            Standing own = Shared("ana", Harness(save), 0, rec =>
            {
                rec.StartSituation = null;
                rec.GhostVisualSnapshot = Stored(Harness(save), rec.RecordingId);
            });
            Assert.Equal(inOrbit, own.Milestones.Single(m => m.MilestoneId == "Kerbin/Docking").InOrbit);
            Assert.Equal(inOrbit, BoardFixture.Held(Board(own)).Contains("Kerbin/Docking"));
        }

        private static ConfigNode Stored(string save, string id)
        {
            string path = Path.Combine(save, "Parsek", "Recordings", id);
            ConfigNode ship;
            return SnapshotSidecarCodec.TryLoad(path + "_ghost.craft", out ship, out _) || SnapshotSidecarCodec.TryLoad(path + "_vessel.craft", out ship, out _)
                ? ship : null;
        }

        [Theory]
        [InlineData("ESCAPING")]
        [InlineData(null)]
        public void ADockingWithoutTheProofOfAnOrbit_ScoresNothing(string situation)
        {
            Standing own = Shared("ana", Harness("bdock-recorded"), 0, rec =>
            {
                rec.StartSituation = null;
                if (situation == null)
                    return;
                rec.GhostVisualSnapshot = new ConfigNode("VESSEL");
                rec.GhostVisualSnapshot.AddValue("sit", situation);
            });
            Assert.False(own.Milestones.Single(m => m.MilestoneId == "Kerbin/Docking").InOrbit);
        }

        [Fact]
        public void AShortCareer_WithNothingOnTheLadder()
        {
            Standing own = Shared("ana", Flown("C2CareerPostFix"));
            Assert.Equal("FirstCrewToSurvive: FirstLaunch:1d611e75 Kerbin/Science:1d611e75", string.Join(" ",
                own.Milestones.Select(m => m.MilestoneId + ":" + (m.RecordingId.Length > 8 ? m.RecordingId.Substring(0, 8) : m.RecordingId))));
            Assert.Equal("ana=0.00/0", Totals(Board(own)));
        }

        /// <summary>The longer career goes on from the shorter one, so the steps of both have the same second.</summary>
        [Theory]
        [InlineData(0, "ana=79.00/4 bogdan=129.00/6")]
        [InlineData(1, "ana=90.00/4 bogdan=118.00/2")]
        [InlineData(-1, "ana=68.00/0 bogdan=140.00/6")]
        public void TheSameFlights_ShareTheirSteps_AndASecondTradesThem(double shift, string totals)
        {
            Standing ana = Shared("ana", Harness("cs-career-mun1"));
            Assert.Equal(totals, Totals(Board(ana, Shared("bogdan", Harness("cs-career-mun4"), shift))));
        }
    }
}
