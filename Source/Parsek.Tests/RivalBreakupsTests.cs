using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="RivalBreakups"/> (multiplayer, todo MP-RIVAL-BREAKUP-WHOLE-SHIP): a rival's ship that breaks up piece by piece
    /// loses the same parts at each step as the player's own (<see cref="BreakupCarriedParts"/>).
    /// </summary>
    [Collection("Sequential")]
    public class RivalBreakupsTests : IDisposable
    {
        private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        private readonly List<string> logLines = new List<string>();

        public RivalBreakupsTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ResetRateLimitsForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording Rec(string id, double start, double end, TerminalState terminal, string from, params uint[] pids)
        {
            var craft = new ConfigNode("VESSEL");
            foreach (uint pid in pids)
            {
                ConfigNode part = craft.AddNode("PART");
                part.AddValue("name", "probe");
                part.AddValue("persistentId", pid.ToString());
            }
            var rec = new Recording
            {
                RecordingId = id, VesselName = "Poll 1", TreeId = "tree", TerminalStateValue = terminal, ExplicitStartUT = start, ExplicitEndUT = end,
                GhostVisualSnapshot = craft, ParentBranchPointId = from, PrecHash = Hash, RecordingFormatVersion = 2, SplitRuleVersion = 4,
            };
            foreach (double ut in new[] { start, end })
                rec.Points.Add(new TrajectoryPoint { ut = ut, bodyName = "Kerbin", altitude = 9000, rotation = new UnityEngine.Quaternion(0f, 0f, 0f, 1f), recordedGroundClearance = double.NaN });
            return rec;
        }

        private static BranchPoint Split(string id, double ut, string parent, BranchPointType type = BranchPointType.Breakup)
            => new BranchPoint { Id = id, UT = ut, Type = type, ParentRecordingIds = new List<string> { parent } };

        // The mission as its share carries it, read back; the files of those that are not opened are not here.
        private static RivalFlight[] Shared(BranchPoint[] splits, Recording[] recs, string player = "ana", params string[] notOpened)
        {
            var tree = new RecordingTree { Id = "tree", TreeName = "Jool", RootRecordingId = recs[0].RecordingId };
            foreach (Recording rec in recs)
                tree.AddOrReplaceRecording(rec);
            tree.BranchPoints.AddRange(splits);
            ConfigNode file = RaceTreeProjection.Build(tree, recs.ToList(), new RacePublicNames(new[] { tree }, (tag, args) => tag), rec => true);
            Assert.True(RaceCfgText.TryFormat(file, StandingCodec.MaxBytes, StandingCodec.MaxLines, out byte[] bytes, out string reason), reason);
            var standing = new Standing { PlayerId = player };
            foreach (Recording rec in recs)
                standing.Recordings.Add(new StandingRecording
                {
                    Id = rec.RecordingId, TreeId = "tree", StartUT = rec.StartUT, EndUT = rec.EndUT, Prec = Hash, Ghost = Hash,
                    FormatVersion = RecordingSchema.CurrentRecordingFormatVersion, SchemaGeneration = RecordingSchema.CurrentRecordingSchemaGeneration,
                });
            Assert.True(RivalFlightLoader.TryReadHeaders(bytes, standing, new StandingTree { Id = "tree", Hash = Hash }, RivalFlightFlattenTests.Body,
                out List<RivalFlightHeader> headers, out reason), reason);
            return headers.Select(header =>
            {
                Assert.True(header.Playable, header.UnplayableReason);
                var flight = new RivalFlight(header);
                Recording rec = recs.Single(r => r.RecordingId == header.RecordingId);
                if (!notOpened.Contains(header.RecordingId))
                    Assert.True(flight.AttachPayload(new RivalFlightPayload { Points = rec.Points.ToList(), GhostVisualSnapshot = rec.GhostVisualSnapshot },
                        RivalFlightFlattenTests.Body, out string why), why);
                return flight;
            }).ToArray();
        }

        private static uint[] Carried(IReadOnlyList<RivalFlight> flights, string id, Func<int, int> shipOf = null)
            => new RivalBreakups(flights, shipOf ?? (i => -1)).PartsCarriedOn(flights.First(f => f.Header.RecordingId == id))?.OrderBy(p => p).ToArray();

        private static uint[] NextShips(IReadOnlyList<RivalFlight> flights, string id)
            => new RivalBreakups(flights, i => -1).PartsOfNextShips(flights.First(f => f.Header.RecordingId == id))?.OrderBy(p => p).ToArray();

        /// <summary>Debris takes its parts with it, but the old ghost does not wait for it.</summary>
        [Fact]
        public void TheOldGhostKeepsOnlyThePartsOfTheShipsThatGoOn()
        {
            Recording[] recs = Poll();
            recs[1].IsDebris = true;
            RivalFlight[] his = Shared(Splits, recs);
            Assert.Equal(new uint[] { 2, 3, 4, 5 }, Carried(his, "nine"));
            Assert.Null(NextShips(his, "nine"));
        }

        private static readonly BranchPoint[] Splits = { Split("bp1", 100, "nine"), Split("bp2", 101.2, "eight") };

        private static Recording[] Poll() => new[]
        {
            Rec("nine", 0, 100, TerminalState.Destroyed, null, 1, 2, 3, 4, 5), Rec("eight", 100.4, 101.2, TerminalState.Destroyed, "bp1", 2, 3, 4, 5),
            Rec("six", 101.2, 102.6, TerminalState.Destroyed, "bp2", 4, 5),
        };

        [Fact]
        public void EachStep_CarriesOnWhatTheOwnGhostsCarryOn()
        {
            Recording[] own = Poll();
            RivalFlight[] his = Shared(Splits, own);
            var tree = new RecordingTree { Id = "tree" };
            foreach (Recording rec in own)
                tree.AddOrReplaceRecording(rec);
            tree.BranchPoints.AddRange(Splits);
            foreach (Recording rec in own)
                Assert.Equal(BreakupCarriedParts.Find(rec, tree, out _)?.OrderBy(p => p).ToArray(), Carried(his, rec.RecordingId));
            foreach (Recording rec in own)
                Assert.Equal(BreakupCarriedParts.Find(rec, tree, out _, shipsOnly: true)?.OrderBy(p => p).ToArray(), NextShips(his, rec.RecordingId));
            Assert.Equal(new uint[] { 2, 3, 4, 5 }, NextShips(his, "nine"));
            Assert.Equal(new uint[] { 2, 3, 4, 5 }, Carried(his, "nine"));
            Assert.Equal(new uint[] { 4, 5 }, Carried(his, "eight"));
            Assert.Null(Carried(his, "six"));
            Assert.Contains(logLines, l => l.Contains("[RivalLane]") && l.Contains("Breakup ending: rec=eight/ana") && l.Contains("pieces=1 carriedParts=2"));
        }

        [Fact]
        public void APieceWhoseFilesAreNotHere_OrOfAnEarlierSplit_CarriesNothing()
        {
            Assert.Null(Carried(Shared(Splits, Poll(), "ana", "eight"), "nine"));
            // Parted from the ship a minute before it was lost, or let go by a decoupler with no piece at the end.
            Recording[] recs = Poll();
            Assert.Null(Carried(Shared(new[] { Split("bp1", 40, "nine") }, recs), "nine"));
            recs[0].TerminalStateValue = TerminalState.Landed;
            Assert.Null(Carried(Shared(Splits, recs), "nine"));
        }

        [Fact]
        public void TwoPlayersWithOneMission_AndTwoShipsOfOneLoop_EachBreakUpIntoTheirOwn()
        {
            RivalFlight[] ana = Shared(Splits, Poll()), bob = Shared(Splits, Poll(), "bob", "eight");
            RivalFlight[] both = bob.Concat(ana).ToArray();
            var breakups = new RivalBreakups(both, i => -1);
            Assert.Null(breakups.PartsCarriedOn(both[0]));
            Assert.Equal(4, breakups.PartsCarriedOn(both[3]).Count);

            // The second ship of the loop: its piece is at another launch still.
            RivalFlight later(RivalFlight flight, double by) => flight.MovedCopy(new RivalMove
                { Seconds = by, ShownFromUT = double.NegativeInfinity, ShownUntilUT = double.PositiveInfinity }, RivalFlightFlattenTests.Body, null, 1);
            var loops = new List<RivalFlight>(ana) { later(ana[0], 5000), later(ana[1], 9000) };
            breakups = new RivalBreakups(loops, i => i < 3 ? -1 : 1);
            Assert.Null(breakups.PartsCarriedOn(loops[3]));
            loops[4] = later(ana[1], 5000);
            Assert.Equal(4, breakups.PartsCarriedOn(loops[3]).Count);
            Assert.Null(breakups.PartsCarriedOn(later(ana[0], 5000)));
        }

        /// <summary>A share can say anything of its splits.</summary>
        [Fact]
        public void SplitsThatDoNotRead_ArePassedOver_AndNoEndingKeepsMoreThanSixteen()
        {
            BranchPoint[] many = Enumerable.Range(0, 40).Select(i => Split("bp" + (i + 1), 100, "nine")).Concat(new[] { Split(new string('x', 5000), 100, "nine") }).ToArray();
            RivalFlight[] his = Shared(many, Poll());
            Assert.Equal(16, his.Single(f => f.Header.RecordingId == "nine").Header.EndSplitIds.Length);
            Assert.Null(his.Single(f => f.Header.RecordingId == "six").Header.EndSplitIds);
        }
    }
}
