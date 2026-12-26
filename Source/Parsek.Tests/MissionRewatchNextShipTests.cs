using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The end of the whole mission (docs/dev/design-mission-rewatch.md 14; owner interview
    /// 2026-12-10): a crash plays its explosion before any countdown; when the watched ship's
    /// line ends and another mission ship still flies, "Next: &lt;ship&gt; in N" counts down at 1x
    /// and the camera moves to the closest one (same planet first, debris never, a ship ending
    /// within the countdown never, a loop repeat never), landing before the old ship's end; the
    /// rewatch ends only when no ship is left. Scenario rows S1 to S14 of the design.
    /// </summary>
    [Collection("Sequential")]
    public class MissionRewatchNextShipTests : IDisposable
    {
        private const double EndUT = 67101.8;

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();
        private readonly List<bool> locks = new List<bool>();
        private readonly List<string> transfers = new List<string>();
        private int warpIndex;
        private double ut;
        private bool paused;
        private float realNow;
        private string watched = "rec-capsule";
        private string body = "Kerbin";
        private bool transferTakes = true;
        private bool rekeyOnTransfer = true;
        private RewatchLineEnd lineEnd;
        private List<RewatchNextShipCandidate> rows = new List<RewatchNextShipCandidate>();

        public MissionRewatchNextShipTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => screenMessages.Add(m);
            RewatchSession.ResetForTesting();
            RewatchSession.InstallHooks();
            RewatchSession.RealtimeForTesting = () => realNow;
            RewatchSession.UniversalTimeForTesting = () => ut;
            RewatchSession.WarpRateIndexForTesting = () => warpIndex;
            RewatchSession.WarpRateForTesting = () => warpIndex == 0 ? 1f : 100f;
            RewatchSession.PausedForTesting = () => paused;
            RewatchSession.WarpTo1xForTesting = () => warpIndex = 0;
            RewatchSession.WarpKeyPressedForTesting = () => false;
            RewatchSession.WarpRatesForTesting = () => new[] { 1f, 5f, 10f, 50f, 100f, 1000f };
            RewatchSession.PhysicsWarpRatesForTesting = () => new[] { 1f, 2f, 3f, 4f };
            RewatchSession.LowWarpModeForTesting = () => false;
            RewatchSession.FrameBoundRealSForTesting = () => 0.02;
            RewatchSession.SetWarpRateForTesting = (i, instant) => warpIndex = i;
            RewatchSession.EndingWarpLockForTesting = on => locks.Add(on);
            RewatchSession.JumpSeamsForTesting = () => new List<double>();
            ParsekLog.ClockOverrideForTesting = () => realNow;
            RewatchSession.WatchedRecordingIdForTesting = () => watched;
            RewatchSession.WatchedBodyForTesting = () => body;
            RewatchSession.NextShipRowsForTesting = () => new List<RewatchNextShipCandidate>(rows);
            RewatchSession.NextShipTransferForTesting = id =>
            {
                transfers.Add(id);
                if (transferTakes && rekeyOnTransfer)
                    watched = id;
                return transferTakes;
            };
            lineEnd = Line(EndUT, "ends-recovered");
            RewatchSession.WatchedLineEndForTesting = (tree, rec) =>
            {
                RewatchLineEnd e = lineEnd;
                e.LineId = "L-capsule";
                if (rec == "rec-capsule")
                    return e;
                // Another ship's own line, as the Profile gives it.
                RewatchMemberLine own = RewatchJumpRows.FindMemberLine(lineEnd.MemberLines, rec);
                e.LineId = own != null ? own.LineId : null;
                e.EndUT = own != null ? own.EndUT : double.NaN;
                e.EndsInExplosion = false;
                e.ExplosionUT = double.NaN;
                e.Why = own != null ? "ends-landed" : "watched-not-on-a-line";
                e.PotentialNext = RewatchDecisions.HasPotentialNextShip(lineEnd.MemberLines, e.LineId, e.EndUT);
                return e;
            };
            RewatchSession.RestoreForTesting = () =>
                new RewatchReturnPoint.RestoreOutcome { Ok = true, Verified = true, Restored = 3 };
            RewatchSession.ColdReturnForTesting = () => { };
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RewatchSession.ResetForTesting();
        }

        // ------------------------------------------------------------------ fixtures

        private static RewatchMemberLine MemberLine(string lineId, double start, double end, params string[] ids)
        {
            var l = new RewatchMemberLine { LineId = lineId, Name = lineId, StartUT = start, EndUT = end };
            l.RecordingIds.AddRange(ids);
            return l;
        }

        private static List<RewatchMemberLine> MissionLines(double landerEnd = EndUT + 4000.0)
        {
            return new List<RewatchMemberLine>
            {
                MemberLine("L-capsule", 60000.0, EndUT, "rec-capsule-1", "rec-capsule"),
                MemberLine("L-lander", 61000.0, landerEnd, "rec-lander"),
                MemberLine("L-probe", 62000.0, EndUT + 9000.0, "rec-probe"),
            };
        }

        private static RewatchLineEnd Line(double end, string why, List<RewatchMemberLine> lines = null)
        {
            lines = lines ?? MissionLines();
            return new RewatchLineEnd
            {
                EndUT = end, ExplosionUT = double.NaN, Why = why, MemberLines = lines,
                PotentialNext = RewatchDecisions.HasPotentialNextShip(lines, "L-capsule", end),
            };
        }

        private static RewatchLineEnd ExplodingLine(double explosionUT)
        {
            List<RewatchMemberLine> lines = MissionLines();
            return new RewatchLineEnd
            {
                EndUT = double.NaN, EndsInExplosion = true, ExplosionUT = explosionUT,
                Why = RewatchJumpRows.WhyEndsDestroyedAfterExplosion, MemberLines = lines,
                PotentialNext = RewatchDecisions.HasPotentialNextShip(lines, "L-capsule", explosionUT),
            };
        }

        private static RewatchNextShipCandidate Ship(string id, string body, double dist, bool ghost = true,
            bool debris = false, string name = null)
        {
            return new RewatchNextShipCandidate
            {
                RecordingId = id, Name = name ?? id, Body = body, Distance = dist,
                LineEndUT = double.NaN, LineStartUT = double.NaN, HasGhost = ghost, Debris = debris,
            };
        }

        private static RewatchNextShipCandidate Joined(string id, string body, double dist, double lineEnd,
            double lineStart = 60000.0, bool ghost = true, bool debris = false, bool watchedLine = false)
        {
            RewatchNextShipCandidate c = Ship(id, body, dist, ghost, debris);
            c.LineEndUT = lineEnd;
            c.LineStartUT = lineStart;
            c.LineId = "L-" + id;
            c.OnWatchedLine = watchedLine;
            return c;
        }

        private static void Watching()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "tree-r1", "rec-root");
        }

        /// <summary>Ticks at 1x (a 0.02 s frame of real and game time) until <paramref name="until"/> or the frame cap.</summary>
        private void Run(Func<bool> until, int maxFrames = 20000)
        {
            for (int f = 0; f < maxFrames; f++)
            {
                RewatchSession.Tick();
                if (until())
                    return;
                ut += (warpIndex == 0 ? 1.0 : 100.0) * 0.02;
                realNow += 0.02f;
            }
        }

        // ------------------------------------------------------------------ the crash rule (owner item 1)

        private static MissionProfile ProfileEnding(Recording last)
        {
            var profile = new MissionProfile();
            var line = new MissionProfileLine { LineId = "L-root", StartUT = 100.0, EndUT = 500.0 };
            line.Pieces.Add(new Recording { RecordingId = "rec-a" });
            line.Pieces.Add(last);
            profile.Lines.Add(line);
            return profile;
        }

        // catches: a crash's countdown starting before the explosion (the owner's item 1), or a
        // quiet end / linked old tip read as an explosion that never plays.
        [Fact]
        public void WatchedLineEnd_DestroyedWithExplosion_HasNoEarlyEnd_TheExplosionUTInstead()
        {
            string lineId, why;
            double explosionUT;
            var crash = new Recording { RecordingId = "rec-b", TerminalStateValue = TerminalState.Destroyed };
            Assert.True(double.IsNaN(RewatchJumpRows.WatchedLineEndUT(ProfileEnding(crash), "rec-a", null,
                out lineId, out why, out explosionUT)));
            Assert.Equal(RewatchJumpRows.WhyEndsDestroyedAfterExplosion, why);
            Assert.Equal("L-root", lineId);
            Assert.Equal(500.0, explosionUT);
            // The old overload reads the same rule.
            Assert.True(double.IsNaN(RewatchLineEndReads.WatchedLineEndUT(ProfileEnding(crash), "rec-b", out lineId, out why)));

            var quiet = new Recording { RecordingId = "rec-b", TerminalStateValue = TerminalState.Destroyed, QuietDestroyedEnd = true };
            Assert.Equal(500.0, RewatchJumpRows.WatchedLineEndUT(ProfileEnding(quiet), "rec-a", null,
                out lineId, out why, out explosionUT));
            Assert.Equal("ends-destroyed", why);
            Assert.True(double.IsNaN(explosionUT));

            var oldTip = new Recording { RecordingId = "rec-b", TerminalStateValue = TerminalState.Destroyed };
            Assert.Equal(500.0, RewatchJumpRows.WatchedLineEndUT(ProfileEnding(oldTip), "rec-a", r => r == oldTip,
                out lineId, out why, out explosionUT));
            Assert.Equal("ends-destroyed", why);

            var landed = new Recording { RecordingId = "rec-b", TerminalStateValue = TerminalState.Landed };
            Assert.Equal(500.0, RewatchJumpRows.WatchedLineEndUT(ProfileEnding(landed), "rec-a", null,
                out lineId, out why, out explosionUT));
            Assert.True(double.IsNaN(explosionUT));
        }

        [Fact]
        public void EndPlaysExplosion_OnlyALoudDestroyedThatIsNotAnOldTip()
        {
            Assert.True(RewatchJumpRows.EndPlaysExplosion(new Recording { TerminalStateValue = TerminalState.Destroyed }, false));
            Assert.False(RewatchJumpRows.EndPlaysExplosion(new Recording { TerminalStateValue = TerminalState.Destroyed }, true));
            Assert.False(RewatchJumpRows.EndPlaysExplosion(
                new Recording { TerminalStateValue = TerminalState.Destroyed, QuietDestroyedEnd = true }, false));
            Assert.False(RewatchJumpRows.EndPlaysExplosion(new Recording { TerminalStateValue = TerminalState.Recovered }, false));
            Assert.False(RewatchJumpRows.EndPlaysExplosion(new Recording(), false));
            Assert.False(RewatchJumpRows.EndPlaysExplosion(null, false));
        }

        // ------------------------------------------------------------------ the member lines (D4)

        // catches: a hidden or partner line offered as a ship, or a Re-Fly bridge's pieces lost
        // (the bridged recording then reads as on no line and is never picked).
        [Fact]
        public void CollectMemberLines_DrawnLinesWithBridgedPieces_HiddenLeftOut()
        {
            var profile = new MissionProfile();
            var root = new MissionProfileLine { LineId = "L-root", StartUT = 10.0, EndUT = 100.0 };
            root.Pieces.Add(new Recording { RecordingId = "r1" });
            var bridge = new MissionProfileLine { LineId = "L-bridge", MergedIntoLineId = "L-root" };
            bridge.Pieces.Add(new Recording { RecordingId = "r1b" });
            var hidden = new MissionProfileLine { LineId = "L-hidden", Hidden = true, EndUT = 300.0 };
            hidden.Pieces.Add(new Recording { RecordingId = "rh" });
            var partner = new MissionProfileLine { LineId = "L-partner", IsPartner = true };
            partner.Pieces.Add(new Recording { RecordingId = "rp" });
            var lander = new MissionProfileLine { LineId = "L-lander", IsPerson = true, StartUT = 50.0, EndUT = 200.0 };
            lander.Pieces.Add(new Recording { RecordingId = "r2" });
            root.Children.Add(lander);
            root.Children.Add(bridge);
            profile.Lines.Add(root);
            profile.Lines.Add(hidden);
            profile.Lines.Add(partner);

            List<RewatchMemberLine> lines = RewatchJumpRows.CollectMemberLines(profile);
            Assert.Equal(new[] { "L-root", "L-lander" }, lines.Select(l => l.LineId).ToArray());
            Assert.Equal(new[] { "r1", "r1b" }, lines[0].RecordingIds.ToArray());
            Assert.Equal(200.0, lines[1].EndUT);
            Assert.True(lines[1].IsPerson);
            Assert.Same(lines[0], RewatchJumpRows.FindMemberLine(lines, "r1b"));
            Assert.Null(RewatchJumpRows.FindMemberLine(lines, "rh"));
            Assert.Null(RewatchJumpRows.FindMemberLine(lines, null));
            Assert.Empty(RewatchJumpRows.CollectMemberLines(null));
        }

        // ------------------------------------------------------------------ loops (owner item 5)

        // catches: a loop repeat past the original pass offered to [ ] or the pick.
        [Theory]
        [InlineData(500.0, 400.0, true)]
        [InlineData(500.0, 500.0, false)]
        [InlineData(500.0, 600.0, false)]
        [InlineData(double.NaN, 600.0, true)]
        [InlineData(500.0, double.NaN, true)]
        [InlineData(double.PositiveInfinity, 600.0, true)]
        public void IsCycleCandidate_OriginalPassTerm(double passEnd, double now, bool expected)
        {
            Assert.Equal(expected, RewatchMissionOnly.IsBeforeOriginalPassEnd(passEnd, now));
            Assert.Equal(expected, RewatchMissionOnly.IsCycleCandidate(true, false, true, false, passEnd, now));
            // The four-term rule still decides first.
            Assert.False(RewatchMissionOnly.IsCycleCandidate(true, true, true, false, passEnd, now));
            Assert.False(RewatchMissionOnly.IsCycleCandidate(false, false, true, false, passEnd, now));
            Assert.False(RewatchMissionOnly.IsCycleCandidate(true, false, false, false, passEnd, now));
            Assert.False(RewatchMissionOnly.IsCycleCandidate(true, false, true, true, passEnd, now));
        }

        // ------------------------------------------------------------------ the pick (items 2, 3, 4, 7)

        [Fact]
        public void JoinMemberLines_StampsTheLineEndAndTheWatchedLine()
        {
            var raw = new List<RewatchNextShipCandidate>
            {
                Ship("rec-capsule-1", "Kerbin", 10.0), Ship("rec-lander", "Mun", 5.0), Ship("rec-x", "Mun", 1.0),
            };
            List<RewatchNextShipCandidate> joined = RewatchDecisions.JoinMemberLines(raw, MissionLines(), "L-capsule", "rec-capsule");
            Assert.True(joined[0].OnWatchedLine);
            Assert.Equal(EndUT, joined[0].LineEndUT);
            Assert.False(joined[1].OnWatchedLine);
            Assert.Equal(EndUT + 4000.0, joined[1].LineEndUT);
            Assert.Equal(61000.0, joined[1].LineStartUT);
            Assert.Equal("L-lander", joined[1].LineId);
            Assert.True(double.IsNaN(joined[2].LineEndUT));
            Assert.Null(joined[2].LineId);
            Assert.Empty(RewatchDecisions.JoinMemberLines(null, MissionLines(), "L-capsule", "rec-capsule"));
        }

        // catches: the closest ship anywhere taken over a farther one on the watched ship's planet.
        [Fact]
        public void Pick_SameBodyFirst_ThenClosestAnywhere()
        {
            var rows = new List<RewatchNextShipCandidate>
            {
                Joined("near-mun", "Mun", 1000.0, 1000.0),
                Joined("far-kerbin", "Kerbin", 9e6, 1000.0),
                Joined("close-kerbin", "Kerbin", 5e5, 1000.0),
            };
            RewatchNextShipPick p = RewatchDecisions.PickNextShip(rows, "Kerbin", 5.0, 100.0);
            Assert.True(p.Found);
            Assert.Equal("close-kerbin", p.Target.RecordingId);
            Assert.True(p.SameBody);
            Assert.Equal(RewatchDecisions.NextShipWhySameBody, p.Why);

            p = RewatchDecisions.PickNextShip(rows, "Duna", 5.0, 100.0);
            Assert.Equal("near-mun", p.Target.RecordingId);
            Assert.False(p.SameBody);
            Assert.Equal(RewatchDecisions.NextShipWhyClosestAnywhere, p.Why);
        }

        // catches: debris, a ghostless ship, the watched line, a ship ending within the countdown
        // or a loop repeat picked; and a parked ship that flies again later dropped (D2).
        [Fact]
        public void Pick_SkipsDebrisNoGhostWatchedEndsSoon_KeepsAParkedShipThatFliesLater()
        {
            var rows = new List<RewatchNextShipCandidate>
            {
                Joined("watched", "Kerbin", 0.0, 104.0, watchedLine: true),
                Joined("debris", "Kerbin", 1.0, 1000.0, debris: true),
                Joined("hidden", "Kerbin", 2.0, 1000.0, ghost: false),
                Joined("ends-soon", "Kerbin", 3.0, 105.0),
                Joined("loop-repeat", "Kerbin", 4.0, 50.0),
                Joined("no-line", "Kerbin", 5.0, double.NaN),
                // Parked on the ground until a later flight: its line ends far ahead.
                Joined("parked", "Kerbin", 900.0, 90000.0),
            };
            RewatchNextShipPick p = RewatchDecisions.PickNextShip(rows, "Kerbin", 5.0, 100.0);
            Assert.True(p.Found);
            Assert.Equal("parked", p.Target.RecordingId);
            Assert.Equal(7, p.Candidates);
            Assert.Equal(1, p.SkippedWatched);
            Assert.Equal(1, p.SkippedDebris);
            Assert.Equal(1, p.SkippedNoGhost);
            Assert.Equal(2, p.SkippedEndsSoon);
            Assert.Equal(1, p.SkippedNoLineEnd);
            Assert.Equal("watched=1 debris=1 noGhost=1 noLineEnd=1 endsSoon=2", RewatchDecisions.FormatNextShipSkips(p));
        }

        // catches (review finding, owner item 7): a ship ending at the same moment as the watched
        // one, or within a countdown after it, picked; the jump would land on a ship that ends
        // under the camera (or turns real) at once.
        [Fact]
        public void Pick_ShipEndingWithTheWatchedOne_OrWithinACountdownAfterIt_IsSkipped()
        {
            RewatchNextShipCandidate watchedRow = Joined("rec-capsule", "Kerbin", 0.0, EndUT, watchedLine: true);
            // The reviewer's case: the approach's decision point, both lines ending at EndUT.
            RewatchNextShipPick p = RewatchDecisions.PickNextShip(
                new[] { watchedRow, Joined("rec-lander", "Kerbin", 5.0, EndUT) }, "Kerbin", 5.0, EndUT - 6.0);
            Assert.False(p.Found);
            Assert.Equal(1, p.SkippedEndsSoon);
            Assert.Equal(RewatchDecisions.NextShipWhyNoneFlying, p.Why);
            // Ending inside the margin after the old end: skipped; past it: kept.
            Assert.False(RewatchDecisions.PickNextShip(
                new[] { watchedRow, Joined("rec-lander", "Kerbin", 5.0, EndUT + 4.9) }, "Kerbin", 5.0, EndUT - 6.0).Found);
            Assert.True(RewatchDecisions.PickNextShip(
                new[] { watchedRow, Joined("rec-lander", "Kerbin", 5.0, EndUT + 5.1) }, "Kerbin", 5.0, EndUT - 6.0).Found);
            // Ending under a second after the jump (EndUT - 1): skipped.
            Assert.False(RewatchDecisions.PickNextShip(
                new[] { watchedRow, Joined("rec-lander", "Kerbin", 5.0, EndUT - 0.2) }, "Kerbin", 5.0, EndUT - 6.0).Found);
            // The watched end passed explicitly wins over the rows (no watched row here).
            RewatchNextShipCandidate[] lone = { Joined("rec-lander", "Kerbin", 5.0, EndUT + 4.5) };
            Assert.True(RewatchDecisions.PickNextShip(lone, "Kerbin", 5.0, EndUT - 6.0).Found);
            Assert.False(RewatchDecisions.PickNextShip(lone, "Kerbin", 5.0, EndUT - 6.0, EndUT).Found);
            // The crash path: the far watch's end 5 s after the explosion; the jump 5 s later.
            double boom = 1000.0;
            Assert.False(RewatchDecisions.PickNextShip(
                new[] { Joined("rec-lander", "Kerbin", 5.0, boom + 12.0) }, "Kerbin", 5.0, boom + 5.0, boom).Found);
            Assert.True(RewatchDecisions.PickNextShip(
                new[] { Joined("rec-lander", "Kerbin", 5.0, boom + 16.0) }, "Kerbin", 5.0, boom + 5.0, boom).Found);
            // The jump's re-check (no countdown left) keeps the same floor.
            Assert.False(RewatchDecisions.PickNextShip(
                new[] { watchedRow, Joined("rec-lander", "Kerbin", 5.0, EndUT) }, "Kerbin", 0.0, EndUT - 1.0).Found);
        }

        [Fact]
        public void FlyFloor_LaterOfJumpAndOldEnd_PlusOneCountdown()
        {
            Assert.Equal(5.0, RewatchDecisions.NextShipMinFlySeconds);
            Assert.True(double.IsNaN(RewatchDecisions.NextShipFlyFloorUT(double.NaN, double.NaN)));
            Assert.Equal(105.0, RewatchDecisions.NextShipFlyFloorUT(100.0, double.NaN));
            Assert.Equal(105.0, RewatchDecisions.NextShipFlyFloorUT(double.NaN, 100.0));
            Assert.Equal(109.0, RewatchDecisions.NextShipFlyFloorUT(100.0, 104.0));
            Assert.Equal(109.0, RewatchDecisions.NextShipFlyFloorUT(104.0, 100.0));
        }

        // catches: a jump left to land after (or inside 0.5 s of) the old line's end, where the
        // watched ship's completion would turn it real under the camera.
        [Fact]
        public void Deadline_JumpsEarlyWhileItCan_ElseCountsPastTheEnd()
        {
            Assert.Equal(RewatchNextShipDeadline.None, RewatchDecisions.DecideNextShipDeadline(double.NaN));
            Assert.Equal(RewatchNextShipDeadline.None, RewatchDecisions.DecideNextShipDeadline(5.0));
            Assert.Equal(RewatchNextShipDeadline.None, RewatchDecisions.DecideNextShipDeadline(0.76));
            Assert.Equal(RewatchNextShipDeadline.JumpNow, RewatchDecisions.DecideNextShipDeadline(0.75));
            Assert.Equal(RewatchNextShipDeadline.JumpNow, RewatchDecisions.DecideNextShipDeadline(0.5));
            Assert.Equal(RewatchNextShipDeadline.PastEnd, RewatchDecisions.DecideNextShipDeadline(0.49));
            Assert.Equal(RewatchNextShipDeadline.PastEnd, RewatchDecisions.DecideNextShipDeadline(-3.0));
            Assert.True(RewatchDecisions.NextShipJumpLeadSeconds > RewatchDecisions.NextShipCutShortLeadSeconds);
            Assert.True(RewatchDecisions.NextShipCutShortLeadSeconds > RewatchDecisions.NextShipMinJumpLeadSeconds);
        }

        [Fact]
        public void Pick_Ties_EarlierLineStartThenRecordingId_UnknownDistanceLast()
        {
            var rows = new List<RewatchNextShipCandidate>
            {
                Joined("b", "Kerbin", 100.0, 1000.0, lineStart: 50.0),
                Joined("a", "Kerbin", 100.0, 1000.0, lineStart: 50.0),
                Joined("c", "Kerbin", 100.0, 1000.0, lineStart: 40.0),
                Joined("unknown", "Kerbin", double.NaN, 1000.0, lineStart: 1.0),
            };
            Assert.Equal("c", RewatchDecisions.PickNextShip(rows, "Kerbin", 5.0, 0.0).Target.RecordingId);
            rows.RemoveAt(2);
            Assert.Equal("a", RewatchDecisions.PickNextShip(rows, "Kerbin", 5.0, 0.0).Target.RecordingId);
            Assert.Equal("unknown", RewatchDecisions.PickNextShip(
                new List<RewatchNextShipCandidate> { rows[2] }, "Kerbin", 5.0, 0.0).Target.RecordingId);
        }

        [Fact]
        public void Pick_WhyNone_NoOtherVessel_OnlyDebris_NoneFlying()
        {
            Assert.Equal(RewatchDecisions.NextShipWhyNoOtherVessel,
                RewatchDecisions.PickNextShip(null, "Kerbin", 5.0, 0.0).Why);
            Assert.Equal(RewatchDecisions.NextShipWhyNoOtherVessel, RewatchDecisions.PickNextShip(
                new List<RewatchNextShipCandidate> { Joined("w", "Kerbin", 0.0, 10.0, watchedLine: true) }, "Kerbin", 5.0, 0.0).Why);
            Assert.Equal(RewatchDecisions.NextShipWhyOnlyDebris, RewatchDecisions.PickNextShip(
                new List<RewatchNextShipCandidate> { Joined("d", "Kerbin", 0.0, 10.0, debris: true) }, "Kerbin", 5.0, 0.0).Why);
            RewatchNextShipPick p = RewatchDecisions.PickNextShip(
                new List<RewatchNextShipCandidate> { Joined("d", "Kerbin", 0.0, 10.0, debris: true), Joined("s", "Kerbin", 0.0, 3.0) },
                "Kerbin", 5.0, 0.0);
            Assert.False(p.Found);
            Assert.Equal(RewatchDecisions.NextShipWhyNoneFlying, p.Why);
        }

        // S1 to S14's decision rows (design 14).
        [Fact]
        public void DecideLineEnd_Rows()
        {
            var flying = new List<RewatchNextShipCandidate> { Joined("lander", "Mun", 100.0, 1000.0) };
            var none = new List<RewatchNextShipCandidate> { Joined("debris", "Mun", 100.0, 1000.0, debris: true) };

            // S1 / S2: another ship flies -> count down and jump.
            RewatchLineEndDecision d = RewatchDecisions.DecideLineEnd(false, false, false, flying, "Kerbin", 5.0, 100.0);
            Assert.Equal(RewatchLineEndStep.CountdownThenJump, d.Step);
            Assert.Equal("lander", d.Pick.Target.RecordingId);
            // S3: the last ship -> the rewatch ends as before.
            d = RewatchDecisions.DecideLineEnd(false, false, false, none, "Kerbin", 5.0, 100.0);
            Assert.Equal(RewatchLineEndStep.EndRewatch, d.Step);
            Assert.Equal(RewatchDecisions.NextShipWhyOnlyDebris, d.Why);
            // S5 / S6: a crash waits for its explosion and the wreck hold...
            d = RewatchDecisions.DecideLineEnd(true, false, false, flying, "Kerbin", 5.0, 100.0);
            Assert.Equal(RewatchLineEndStep.WaitForExplosion, d.Step);
            Assert.Equal(RewatchDecisions.NextShipWhyExplosionFirst, d.Why);
            // ...then the far watch's end decides.
            d = RewatchDecisions.DecideLineEnd(true, true, false, flying, "Kerbin", 5.0, 100.0);
            Assert.Equal(RewatchLineEndStep.CountdownThenJump, d.Step);
            d = RewatchDecisions.DecideLineEnd(true, true, false, none, "Kerbin", 5.0, 100.0);
            Assert.Equal(RewatchLineEndStep.EndRewatch, d.Step);
            // S10: no jump countdown while a Profile jump runs.
            d = RewatchDecisions.DecideLineEnd(false, false, true, flying, "Kerbin", 5.0, 100.0);
            Assert.Equal(RewatchLineEndStep.EndRewatch, d.Step);
            Assert.Equal(RewatchDecisions.NextShipWhyProfileJump, d.Why);
        }

        [Fact]
        public void Timing_PotentialNextShip_ApproachEnd_InitialCounted()
        {
            Assert.True(RewatchDecisions.HasPotentialNextShip(MissionLines(), "L-capsule", EndUT));
            Assert.False(RewatchDecisions.HasPotentialNextShip(new List<RewatchMemberLine>
            {
                MemberLine("L-capsule", 0.0, EndUT, "rec-capsule"),
                MemberLine("L-early", 0.0, EndUT - 2.0, "rec-early"),
                MemberLine("L-open", 0.0, double.NaN, "rec-open"),
            }, "L-capsule", EndUT));
            Assert.False(RewatchDecisions.HasPotentialNextShip(null, "L-capsule", EndUT));
            // A line ending with the watched one, or within a countdown after it, takes no camera.
            Assert.False(RewatchDecisions.HasPotentialNextShip(new List<RewatchMemberLine>
            {
                MemberLine("L-capsule", 0.0, EndUT, "rec-capsule"),
                MemberLine("L-same", 0.0, EndUT, "rec-same"),
                MemberLine("L-soon", 0.0, EndUT + 4.0, "rec-soon"),
            }, "L-capsule", EndUT));
            Assert.True(RewatchDecisions.HasPotentialNextShip(new List<RewatchMemberLine>
            {
                MemberLine("L-capsule", 0.0, EndUT, "rec-capsule"),
                MemberLine("L-later", 0.0, EndUT + 5.5, "rec-later"),
            }, "L-capsule", EndUT));
            Assert.False(RewatchDecisions.HasPotentialNextShip(MissionLines(), "L-capsule", double.NaN));

            Assert.Equal(EndUT - RewatchDecisions.NextShipJumpLeadSeconds, RewatchDecisions.ApproachEndUT(EndUT, true));
            Assert.Equal(EndUT, RewatchDecisions.ApproachEndUT(EndUT, false));

            // At the decision point (6 s out) the count starts at 0: five numbers, the jump 1 s before the end.
            Assert.Equal(0.0, RewatchDecisions.NextShipInitialCountedSeconds(6.0));
            Assert.Equal(1.0, RewatchDecisions.NextShipInitialCountedSeconds(5.0));
            Assert.Equal(4.0, RewatchDecisions.NextShipInitialCountedSeconds(0.5));
            Assert.Equal(0.0, RewatchDecisions.NextShipInitialCountedSeconds(double.NaN));
            Assert.Equal(0.0, RewatchDecisions.NextShipInitialCountedSeconds(100.0));
            // Too late for a jump before the old end: the count runs past it, in full.
            Assert.Equal(0.0, RewatchDecisions.NextShipInitialCountedSeconds(0.49));
            Assert.Equal(0.0, RewatchDecisions.NextShipInitialCountedSeconds(-3.0));
        }

        [Fact]
        public void Texts_CountdownAndHint()
        {
            Assert.Equal("Next: Mun Lander in 3", RewatchDecisions.NextShipCountdownText("Mun Lander", 3));
            Assert.Equal("Next: next vessel in 1", RewatchDecisions.NextShipCountdownText(null, 1));
            Assert.Equal("warp held: next vessel in 7 s  |  Esc leave", RewatchDecisions.OverlayHint(true, 6.2, true));
            Assert.Equal("warp held: mission ends in 7 s  |  Esc leave", RewatchDecisions.OverlayHint(true, 6.2, false));
            Assert.Equal(RewatchDecisions.OverlayHintText, RewatchDecisions.OverlayHint(false, 6.2, true));
        }

        // ------------------------------------------------------------------ the session

        private void TwoShips()
        {
            rows = new List<RewatchNextShipCandidate>
            {
                Ship("rec-capsule", "Kerbin", 0.0, name: "Capsule"),
                Ship("rec-lander", "Kerbin", 2.0e5, name: "Lander"),
                Ship("rec-probe", "Mun", 1.0e3, name: "Probe"),
                Ship("rec-debris", "Kerbin", 10.0, debris: true),
            };
        }

        // catches (S1): the rewatch ending while a mission ship still flies; a jump that lands
        // after the old ship's end (its real spawn then reads as the watched one); a second toast.
        [Fact]
        public void S1_AnotherShipFlies_CountsDownAt1x_JumpsBeforeTheOldEnd_NoEnding()
        {
            TwoShips();
            Watching();
            ut = EndUT - 30.0;
            Run(() => transfers.Count > 0);
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.Equal(new[] { "rec-lander" }, transfers.ToArray());
            // The jump lands at least 0.5 s before the old end (design: 1 s lead).
            Assert.InRange(ut, EndUT - 1.05, EndUT - 0.5);
            Assert.Equal(new[] { "Next: Lander in 5", "Next: Lander in 4", "Next: Lander in 3", "Next: Lander in 2", "Next: Lander in 1" },
                screenMessages.ToArray());
            Assert.Equal(1, RewatchSession.NextShipJumps);
            Assert.Equal(RewatchNextShipPhase.AwaitRekey, RewatchSession.NextShipPhase);
            // The warp raise is blocked during the count, released at the jump.
            Assert.Equal(new[] { true, false }, locks.ToArray());
            Assert.Contains(logLines, l => l.Contains("[INFO][Rewatch]") && l.Contains("NextShip pick source=approach step=CountdownThenJump why=same-body from=rec-capsule line=L-capsule")
                && l.Contains("target=rec-lander name=\"Lander\" body=Kerbin distM=200000") && l.Contains("watched=1 debris=1 noGhost=0 noLineEnd=0 endsSoon=0"));
            Assert.Contains(logLines, l => l.Contains("NextShip countdown start target=rec-lander from=rec-capsule source=approach initialCountedS=0.0"));
            Assert.Contains(logLines, l => l.Contains("NextShip countdown 5 target=rec-lander"));
            Assert.Contains(logLines, l => l.Contains("NextShip jump target=rec-lander name=\"Lander\" body=Kerbin from=rec-capsule")
                && l.Contains("oldLineEndUT=67101.8"));
            Assert.DoesNotContain(logLines, l => l.Contains("Ending reason="));

            // The far watch follows: the hand-over is done, the approach runs on the new ship.
            RewatchSession.Tick();
            Assert.Equal(RewatchNextShipPhase.None, RewatchSession.NextShipPhase);
            Assert.Contains(logLines, l => l.Contains("NextShip rekeyed from=rec-capsule to=rec-lander via=jump"));
            Assert.Equal(1, screenMessages.Count(m => m.Contains("Lander in 1")));
        }

        // catches: the countdown text shown when the lander hands over to the rover beside it
        // (owner 2026-12-26), or the quiet change moving the camera at another moment.
        [Fact]
        public void S1d_TheNextShipStandsBesideTheOldOne_NoCountdownText_SameMoment()
        {
            TwoShips();
            rows = rows.Select(r =>
            {
                if (r.RecordingId == "rec-lander")
                    r.Distance = 19.0;
                return r;
            }).ToList();
            Watching();
            ut = EndUT - 30.0;
            Run(() => transfers.Count > 0);
            Assert.Equal(new[] { "rec-lander" }, transfers.ToArray());
            Assert.InRange(ut, EndUT - 1.05, EndUT - 0.5);
            Assert.Empty(screenMessages);
            Assert.Equal(new[] { true, false }, locks.ToArray());
            Assert.Contains(logLines, l => l.Contains("NextShip countdown start target=rec-lander") && l.Contains("text=none-beside"));
        }

        [Theory]
        [InlineData(true, true, 19.0, true)]
        [InlineData(true, true, 250.0, true)]
        [InlineData(true, true, 250.1, false)]
        [InlineData(true, true, double.NaN, false)]
        [InlineData(true, false, 19.0, false)]
        // After a crash the countdown stays (owner D6).
        [InlineData(false, true, 19.0, false)]
        public void QuietNextShip_OnlyBesideTheStillDrawnShip(bool drawn, bool sameBody, double distance, bool expected)
        {
            Assert.Equal(expected, RewatchDecisions.IsQuietNextShip(drawn, sameBody, distance));
        }

        // catches (S3): the last ship's end jumping nowhere or ending later than today.
        [Fact]
        public void S3_NoOtherShip_EndsAsBefore_AtTheEndMinusFive()
        {
            rows = new List<RewatchNextShipCandidate> { Ship("rec-capsule", "Kerbin", 0.0), Ship("rec-d", "Kerbin", 1.0, debris: true) };
            lineEnd = Line(EndUT, "ends-recovered", new List<RewatchMemberLine> { MemberLine("L-capsule", 0.0, EndUT, "rec-capsule") });
            Watching();
            ut = EndUT - 30.0;
            double at = double.NaN;
            Run(() => { if (RewatchSession.State == RewatchState.Ending) { at = ut; return true; } return false; });
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.InRange(at, EndUT - 5.0, EndUT - 4.95);
            Assert.Empty(transfers);
            Assert.Contains(logLines, l => l.Contains("NextShip none source=approach step=EndRewatch why=only-debris from=rec-capsule"));
        }

        // catches (S4): a ship whose line also ends inside the countdown taken anyway.
        [Fact]
        public void S4_TheOtherShipEndsWithinTheCountdown_TheRewatchEnds()
        {
            rows = new List<RewatchNextShipCandidate> { Ship("rec-capsule", "Kerbin", 0.0), Ship("rec-lander", "Kerbin", 5.0) };
            // The lander's line ends inside the end countdown: it never flies past the jump.
            lineEnd = Line(EndUT, "ends-recovered", new List<RewatchMemberLine>
            {
                MemberLine("L-capsule", 60000.0, EndUT, "rec-capsule"),
                MemberLine("L-lander", 61000.0, EndUT - 2.0, "rec-lander"),
            });
            Assert.False(lineEnd.PotentialNext);
            Watching();
            ut = EndUT - 30.0;
            Run(() => RewatchSession.State == RewatchState.Ending);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.Empty(transfers);
            Assert.Contains(logLines, l => l.Contains("NextShip none source=approach") && l.Contains("endsSoon=1"));
        }

        // catches (review finding, owner item 7): two lines ending at the same moment handing
        // the camera from one to the other instead of ending the rewatch.
        [Fact]
        public void S4b_TwoLinesEndingAtTheSameMoment_TheRewatchEnds()
        {
            rows = new List<RewatchNextShipCandidate> { Ship("rec-capsule", "Kerbin", 0.0), Ship("rec-lander", "Kerbin", 5.0) };
            lineEnd = Line(EndUT, "ends-recovered", new List<RewatchMemberLine>
            {
                MemberLine("L-capsule", 60000.0, EndUT, "rec-capsule"),
                MemberLine("L-lander", 61000.0, EndUT, "rec-lander"),
            });
            Assert.False(lineEnd.PotentialNext);
            Watching();
            ut = EndUT - 30.0;
            double at = double.NaN;
            Run(() => { if (RewatchSession.State == RewatchState.Ending) { at = ut; return true; } return false; });
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.InRange(at, EndUT - 5.0, EndUT - 4.95);
            Assert.Empty(transfers);
            Assert.Contains(logLines, l => l.Contains("NextShip none source=approach step=EndRewatch why=none-flying") && l.Contains("endsSoon=1"));
        }

        // catches (review finding): a three-ship chain whose second ship ends under a second
        // after the jump (or within a countdown of the old end) picked over the third.
        [Theory]
        [InlineData(-0.2)]
        [InlineData(3.0)]
        public void S4c_ThreeShips_TheSecondEndsTooSoon_TheThirdIsPicked(double landerEndAfterOldEnd)
        {
            rows = new List<RewatchNextShipCandidate>
            {
                Ship("rec-capsule", "Kerbin", 0.0, name: "Capsule"),
                Ship("rec-lander", "Kerbin", 10.0, name: "Lander"),
                Ship("rec-probe", "Mun", 1.0e7, name: "Probe"),
            };
            lineEnd = Line(EndUT, "ends-recovered", new List<RewatchMemberLine>
            {
                MemberLine("L-capsule", 60000.0, EndUT, "rec-capsule"),
                MemberLine("L-lander", 61000.0, EndUT + landerEndAfterOldEnd, "rec-lander"),
                MemberLine("L-probe", 62000.0, EndUT + 9000.0, "rec-probe"),
            });
            Watching();
            ut = EndUT - 30.0;
            Run(() => transfers.Count > 0);
            Assert.Equal(new[] { "rec-probe" }, transfers.ToArray());
            Assert.Contains(logLines, l => l.Contains("NextShip pick source=approach step=CountdownThenJump why=closest-anywhere")
                && l.Contains("endsSoon=1") && l.Contains("target=rec-probe"));
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
        }

        [Fact]
        public void S4d_ThreeShipsButOnlyTheSecondIsLeft_AndItEndsTooSoon_TheRewatchEnds()
        {
            rows = new List<RewatchNextShipCandidate> { Ship("rec-capsule", "Kerbin", 0.0), Ship("rec-lander", "Kerbin", 10.0) };
            lineEnd = Line(EndUT, "ends-recovered", new List<RewatchMemberLine>
            {
                MemberLine("L-capsule", 60000.0, EndUT, "rec-capsule"),
                MemberLine("L-lander", 61000.0, EndUT - 0.2, "rec-lander"),
            });
            Watching();
            ut = EndUT - 30.0;
            Run(() => RewatchSession.State == RewatchState.Ending);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.Empty(transfers);
        }

        // catches (review finding): a count that runs late (game time carried on by a warp the
        // count dropped) leaving the watched ship to turn real under the camera.
        [Fact]
        public void S1b_TheCountRunsLate_JumpsEarly_OrEndsWhenNoJumpCanLandInTime()
        {
            TwoShips();
            Watching();
            ut = EndUT - 30.0;
            Run(() => RewatchSession.NextShipPhase == RewatchNextShipPhase.Counting);
            ut = EndUT - 0.7;
            RewatchSession.Tick();
            Assert.Equal(new[] { "rec-lander" }, transfers.ToArray());
            Assert.Contains(logLines, l => l.Contains("[INFO][Rewatch]") && l.Contains("NextShip countdown cut short target=rec-lander from=rec-capsule secondsToOldEnd=0.70"));
            Assert.Contains(logLines, l => l.Contains("NextShip jump target=rec-lander") && l.Contains("leadS=0.70"));
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
        }

        // catches: a ship still flying and the rewatch ended because the count was late.
        [Fact]
        public void S1c_TheCountRunsPastTheMinimumLead_CountsOnPastTheOldEnd_TheOldSpawnIsHeld_ThenJumps()
        {
            TwoShips();
            Watching();
            Assert.False(RewatchHooks.CallHoldsRealSpawnOf("rec-capsule"));
            ut = EndUT - 30.0;
            Run(() => RewatchSession.NextShipPhase == RewatchNextShipPhase.Counting);
            ut = EndUT - 0.3;
            RewatchSession.Tick();
            Assert.Empty(transfers);
            Assert.Equal(RewatchNextShipPhase.Counting, RewatchSession.NextShipPhase);
            Assert.True(RewatchHooks.CallHoldsRealSpawnOf("rec-capsule"));
            Assert.False(RewatchHooks.CallHoldsRealSpawnOf("rec-lander"));
            Assert.False(RewatchHooks.CallHoldsRealSpawnOf(null));
            // The old ship's completion ends the far watch: not the mission's end.
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Run(() => transfers.Count > 0);
            Assert.Equal(new[] { "rec-lander" }, transfers.ToArray());
            Assert.True(ut > EndUT + 3.0);
            Assert.Equal(5, screenMessages.Count(m => m.StartsWith("Next: Lander in ", StringComparison.Ordinal)));
            Assert.Equal(1, logLines.Count(l => l.Contains("NextShip countdown runs past the old end target=rec-lander from=rec-capsule secondsToOldEnd=0.30 minLeadS=0.5")));
            // Held until the camera left the old ship.
            Assert.True(RewatchHooks.CallHoldsRealSpawnOf("rec-capsule"));
            RewatchSession.Tick();
            Assert.False(RewatchHooks.CallHoldsRealSpawnOf("rec-capsule"));
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.DoesNotContain(logLines, l => l.Contains("Ending reason="));
        }

        // ------------------------------------------------------------------ the ghosts a time warp held back (rule 2)

        // The camera on the lander's 10 s piece at 125x: past the decision point already, and the
        // ship it undocked from has no ghost (the warp hide). <paramref name="shipEnd"/> is when
        // that ship's line ends.
        private void OvershotAtAWarpedUndock(double shipEnd = EndUT + 4000.0)
        {
            rows = new List<RewatchNextShipCandidate>
            {
                Ship("rec-capsule", "Mun", 0.0, name: "Lander"),
                Ship("rec-lander", null, double.NaN, ghost: false, name: "Ship"),
            };
            List<RewatchMemberLine> lines = MissionLines(shipEnd);
            lines.RemoveAt(2);
            lines[1].Pieces.Add(new RewatchMemberPiece { RecordingId = "rec-lander", StartUT = EndUT - 10.0, EndUT = shipEnd });
            lineEnd = Line(EndUT, "ends-orbiting", lines);
            body = "Mun";
            Watching();
            warpIndex = 4;
            ut = EndUT - 3.9;
        }

        private void PlaceTheShipsGhost()
        {
            // Too far off for the quiet hand-over, so the count is shown.
            rows[1] = Ship("rec-lander", "Mun", 400.0, name: "Ship");
        }

        // catches (REWATCH-ENDS-AT-A-WARPED-UNDOCK): the warp hide's missing ghost read as "no
        // ship flies", the rewatch ended with 7.7 h of the ship's flight left.
        [Fact]
        public void S15_AWarpedUndock_WaitsForTheShipsGhostAt1x_ThenJumpsToIt()
        {
            OvershotAtAWarpedUndock();
            RewatchSession.Tick();
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.Equal(RewatchNextShipPhase.WaitGhosts, RewatchSession.NextShipPhase);
            Assert.Equal(0, warpIndex);
            Assert.Equal(new[] { true }, locks.ToArray());
            Assert.True(RewatchSession.BlocksWarpRaise);
            Assert.True(RewatchHooks.CallHoldsRealSpawnOf("rec-capsule"));
            Assert.Contains(logLines, l => l.Contains("[INFO][Rewatch]")
                && l.Contains("NextShip wait source=approach step=WaitForGhosts why=ghosts-not-built from=rec-capsule line=L-capsule")
                && l.Contains("noGhost=1") && l.Contains("ghostsPending=1"));
            // A ghost whose mesh is not placed yet has no distance: still pending.
            rows[1] = Ship("rec-lander", "Mun", double.NaN, name: "Ship");
            for (int i = 0; i < 5; i++) { RewatchSession.Tick(); realNow += 0.02f; ut += 0.02; }
            Assert.Equal(RewatchNextShipPhase.WaitGhosts, RewatchSession.NextShipPhase);
            PlaceTheShipsGhost();
            Run(() => transfers.Count > 0);
            Assert.Equal(new[] { "rec-lander" }, transfers.ToArray());
            Assert.Contains(logLines, l => l.Contains("NextShip wait over source=approach from=rec-capsule") && l.Contains("ghostsPending=0"));
            Assert.Contains(logLines, l => l.Contains("NextShip pick source=approach step=CountdownThenJump why=same-body from=rec-capsule")
                && l.Contains("target=rec-lander"));
            Assert.Contains(screenMessages, m => m == "Next: Ship in 1");
            RewatchSession.Tick();
            Assert.Equal(RewatchNextShipPhase.None, RewatchSession.NextShipPhase);
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.DoesNotContain(logLines, l => l.Contains("Ending reason="));
            Assert.DoesNotContain(logLines, l => l.Contains("NextShip none"));
        }

        // catches: the frame that overshoots landing past the 10 s piece's end, or the far watch's
        // end deciding at the warp's rate, still ending the rewatch.
        [Theory]
        [InlineData(0.2)]
        [InlineData(-1.5)]
        public void S15b_TheDecisionComesAtOrPastTheOldEnd_StillJumps(double beforeEnd)
        {
            OvershotAtAWarpedUndock();
            ut = EndUT - beforeEnd;
            RewatchSession.Tick();
            Assert.Equal(RewatchNextShipPhase.WaitGhosts, RewatchSession.NextShipPhase);
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            PlaceTheShipsGhost();
            Run(() => transfers.Count > 0);
            Assert.Equal(new[] { "rec-lander" }, transfers.ToArray());
            Assert.Equal(5, screenMessages.Count(m => m.StartsWith("Next: Ship in ", StringComparison.Ordinal)));
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
        }

        [Fact]
        public void S15c_TheFarWatchEndsUnderWarp_WaitsForTheGhost_ThenCountsAndJumps()
        {
            OvershotAtAWarpedUndock();
            ut = EndUT + 1.0;
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.Equal(RewatchNextShipPhase.WaitGhosts, RewatchSession.NextShipPhase);
            Assert.Contains(logLines, l => l.Contains("NextShip wait source=far-watch-end step=WaitForGhosts"));
            watched = null;
            Run(() => realNow > 0.3f);
            PlaceTheShipsGhost();
            Run(() => transfers.Count > 0);
            Assert.Equal(new[] { "rec-lander" }, transfers.ToArray());
            Assert.Contains(logLines, l => l.Contains("NextShip pick source=far-watch-end"));
        }

        // catches: a ghost that is never built holding the visit at 1x for ever, or the end lost
        // because the far watch's own request came during the wait.
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void S15d_TheGhostNeverComes_TheEndRunsAfterTheSettle(bool watchLost, bool farWatchEnd)
        {
            OvershotAtAWarpedUndock();
            if (farWatchEnd)
                RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            else
                RewatchSession.Tick();
            Assert.Equal(RewatchNextShipPhase.WaitGhosts, RewatchSession.NextShipPhase);
            if (watchLost)
                watched = null;
            Run(() => RewatchSession.State == RewatchState.Ending, 400);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.InRange(realNow, 2.9f, 3.3f);
            Assert.Empty(transfers);
            Assert.Contains(logLines, l => l.Contains("NextShip none source=") && l.Contains("why=none-flying"));
            Assert.Equal(1, logLines.Count(l => l.Contains("Ending reason=MissionEnded")));
        }

        // catches: a warp set again during the wait eating the ghosts' time at 1x, or a pause
        // counting as it.
        [Fact]
        public void S15e_WarpAndPauseDuringTheWait_TheSettleCountsOnly1x()
        {
            OvershotAtAWarpedUndock();
            RewatchSession.Tick();
            Run(() => realNow > 2.0f);
            warpIndex = 3;
            RewatchSession.Tick();
            Assert.Equal(0, warpIndex);
            Assert.Contains(logLines, l => l.Contains("NextShip wait: time warp to 1x from rateIndex=3"));
            float again = realNow;
            Run(() => realNow > again + 1.5f);
            Assert.Equal(RewatchNextShipPhase.WaitGhosts, RewatchSession.NextShipPhase);
            paused = true;
            for (int i = 0; i < 500; i++) { RewatchSession.Tick(); realNow += 0.02f; }
            Assert.Equal(RewatchNextShipPhase.WaitGhosts, RewatchSession.NextShipPhase);
            paused = false;
            PlaceTheShipsGhost();
            Run(() => transfers.Count > 0);
            Assert.Equal(new[] { "rec-lander" }, transfers.ToArray());
        }

        // catches: the player's [ ] or the pause menu's exit lost in the wait.
        [Fact]
        public void S15f_ThePlayerLeavesTheWait_TheirStepOrExitWins()
        {
            OvershotAtAWarpedUndock();
            RewatchSession.Tick();
            RewatchSession.NotePlayerMemberStep();
            Assert.Equal(RewatchNextShipPhase.AwaitRekey, RewatchSession.NextShipPhase);
            Assert.Equal(new[] { true, false }, locks.ToArray());

            RewatchSession.SetStateForTesting(RewatchState.Watching, "tree-r1", "rec-root");
            OvershotAtAWarpedUndock();
            RewatchSession.Tick();
            Run(() => RewatchSession.NextShipPhase == RewatchNextShipPhase.WaitGhosts, 300);
            Assert.Equal(RewatchNextShipPhase.WaitGhosts, RewatchSession.NextShipPhase);
            RewatchSession.RequestPauseMenuExit(false);
            Assert.Equal(RewatchNextShipPhase.None, RewatchSession.NextShipPhase);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
        }

        // catches: the ordinary approach (3 s at 1x behind it) held up by a ship whose ghost does
        // not come.
        [Fact]
        public void S15g_AnApproachThatSettledAt1x_NeverWaits()
        {
            OvershotAtAWarpedUndock();
            ut = EndUT - 300.0;
            lineEnd.MemberLines[1].Pieces[0] = new RewatchMemberPiece { RecordingId = "rec-lander", StartUT = EndUT - 290.0, EndUT = EndUT + 4000.0 };
            Run(() => RewatchSession.State == RewatchState.Ending);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.DoesNotContain(logLines, l => l.Contains("WaitForGhosts"));
        }

        [Fact]
        public void GhostPending_OnlyAFlyingShipsCurrentPieceWithNoPlacedGhost()
        {
            var line = MemberLine("L-ship", 100.0, 900.0, "s1", "s2");
            line.Pieces.Add(new RewatchMemberPiece { RecordingId = "s1", StartUT = 100.0, EndUT = 200.0 });
            line.Pieces.Add(new RewatchMemberPiece { RecordingId = "s2", StartUT = 200.0, EndUT = 900.0 });
            var lines = new List<RewatchMemberLine> { MemberLine("L-w", 0.0, 210.0, "w"), line };
            Func<RewatchNextShipCandidate, double, bool> pending = (row, now) =>
                RewatchDecisions.JoinMemberLines(new[] { row }, lines, "L-w", "w", now)[0].GhostPending;
            RewatchNextShipCandidate noGhost = Ship("s2", null, double.NaN, ghost: false);
            Assert.True(pending(noGhost, 205.0));
            Assert.True(pending(Ship("s2", "Mun", double.NaN), 205.0));
            Assert.False(pending(Ship("s2", "Mun", 40.0), 205.0));
            Assert.False(pending(noGhost, 150.0));
            Assert.False(pending(noGhost, 50.0));
            Assert.False(pending(noGhost, double.NaN));
            Assert.False(pending(Ship("s1", null, double.NaN, ghost: false), 205.0));
            Assert.False(pending(Ship("s2", null, double.NaN, ghost: false, debris: true), 205.0));
            Assert.False(pending(Ship("w", null, double.NaN, ghost: false), 205.0));
            Assert.False(pending(Ship("elsewhere", null, double.NaN, ghost: false), 205.0));

            // A pending ship that would not outlive the jump is not worth the wait.
            var rowsNow = RewatchDecisions.JoinMemberLines(new[] { noGhost }, lines, "L-w", "w", 205.0);
            Assert.Equal(RewatchLineEndStep.WaitForGhosts,
                RewatchDecisions.DecideLineEnd(false, false, false, rowsNow, "Mun", 5.0, 205.0, 210.0, 0.0).Step);
            Assert.Equal(RewatchLineEndStep.EndRewatch,
                RewatchDecisions.DecideLineEnd(false, false, false, rowsNow, "Mun", 5.0, 205.0, 896.0, 0.0).Step);
            // The settle done, or a caller that knows no rate: the pick as before.
            Assert.Equal(RewatchLineEndStep.EndRewatch,
                RewatchDecisions.DecideLineEnd(false, false, false, rowsNow, "Mun", 5.0, 205.0, 210.0, 3.0).Step);
            Assert.Equal(RewatchLineEndStep.EndRewatch,
                RewatchDecisions.DecideLineEnd(false, false, false, rowsNow, "Mun", 5.0, 205.0, 210.0).Step);
            // The explosion and a Profile jump decide first.
            Assert.Equal(RewatchLineEndStep.WaitForExplosion,
                RewatchDecisions.DecideLineEnd(true, false, false, rowsNow, "Mun", 5.0, 205.0, 210.0, 0.0).Step);
            Assert.Equal(RewatchLineEndStep.EndRewatch,
                RewatchDecisions.DecideLineEnd(false, false, true, rowsNow, "Mun", 5.0, 205.0, 210.0, 0.0).Step);
            // Another ship is ready: still waits, so the closest one does not depend on the frame.
            var two = RewatchDecisions.JoinMemberLines(new[] { noGhost, Joined("far", "Mun", 9e6, 5000.0) }, lines, "L-w", "w", 205.0);
            two[1] = Joined("far", "Mun", 9e6, 5000.0);
            Assert.Equal(RewatchLineEndStep.WaitForGhosts,
                RewatchDecisions.DecideLineEnd(false, false, false, two, "Mun", 5.0, 205.0, 210.0, 0.0).Step);
        }

        // catches (S5 / S6, owner item 1 and D6): a crash's countdown starting before its
        // explosion; then, after the far watch's wreck hold, the next ship counted down.
        [Fact]
        public void S5_Crash_NoCountdownBeforeTheExplosion_TheFarWatchEndThenCountsToTheNextShip()
        {
            TwoShips();
            lineEnd = ExplodingLine(EndUT);
            Watching();
            ut = EndUT - 30.0;
            Run(() => ut >= EndUT + 5.0);
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.Empty(screenMessages);
            Assert.Equal(1, logLines.Count(l => l.Contains("NextShip wait source=approach step=WaitForExplosion why=explosion-first")
                && l.Contains("explosionUT=67101.8")));
            // The far watch's end after the 5 s wreck hold.
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.Equal(RewatchNextShipPhase.Counting, RewatchSession.NextShipPhase);
            Assert.Contains(logLines, l => l.Contains("NextShip pick source=far-watch-end step=CountdownThenJump") && l.Contains("target=rec-lander"));
            Assert.Contains(logLines, l => l.Contains("NextShip countdown start") && l.Contains("initialCountedS=0.0 secondsToOldEnd=none"));
            // The far watch repeats its end every frame on a lost target: ignored while counting.
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Run(() => transfers.Count > 0);
            Assert.Equal(new[] { "rec-lander" }, transfers.ToArray());
            Assert.Equal(5, screenMessages.Count(m => m.StartsWith("Next: Lander in ", StringComparison.Ordinal)));
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
        }

        // catches (S7): a crash with no ship left not ending the rewatch.
        [Fact]
        public void S7_CrashWithNoShipLeft_TheFarWatchEndEndsTheRewatch()
        {
            rows = new List<RewatchNextShipCandidate> { Ship("rec-capsule", "Kerbin", 0.0) };
            lineEnd = ExplodingLine(EndUT);
            Watching();
            ut = EndUT + 5.0;
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.Contains(logLines, l => l.Contains("NextShip none source=far-watch-end step=EndRewatch why=no-other-vessel"));
        }

        // The capsule's flight in two recordings, the watched one ended, the second flying.
        private void CapsuleFliesOnInASecondPiece()
        {
            TwoShips();
            List<RewatchMemberLine> lines = MissionLines();
            lines[0].RecordingIds.Add("rec-capsule-2");
            lines[0].Pieces.Add(new RewatchMemberPiece { RecordingId = "rec-capsule", StartUT = 60000.0, EndUT = 65000.0 });
            lines[0].Pieces.Add(new RewatchMemberPiece { RecordingId = "rec-capsule-2", StartUT = 65000.0, EndUT = EndUT });
            lineEnd = Line(EndUT, "ends-recovered", lines);
            Watching();
            ut = 65100.0;
        }

        // catches (todo REWATCH-STUCK-ON-SKIPPED-PIECE): a lost watch read as the ship's end while
        // another recording of the ship still flies, so the rewatch ended or jumped to another ship.
        [Fact]
        public void LostWatch_TheShipFliesOnInAnotherRecording_TheCameraGoesThere_NoEnd()
        {
            CapsuleFliesOnInASecondPiece();
            warpIndex = 4;
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            // The far watch repeats its end every frame.
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Assert.True(RewatchSession.LostWatchActive);
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.Equal(RewatchNextShipPhase.None, RewatchSession.NextShipPhase);
            // Its ghost is not built at first.
            transferTakes = false;
            Run(() => transfers.Count >= 2);
            Assert.Equal(0, warpIndex);
            transferTakes = true;
            Run(() => !RewatchSession.LostWatchActive);
            Assert.Equal("rec-capsule-2", watched);
            Assert.All(transfers, id => Assert.Equal("rec-capsule-2", id));
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.Empty(screenMessages);
            Assert.Equal(1, logLines.Count(l => l.Contains("the watch was lost but its ship still flies watched=rec-capsule flying=rec-capsule-2")));
            Assert.Contains(logLines, l => l.Contains("Lost watch found again from=rec-capsule to=rec-capsule-2"));
        }

        // catches (todo REWATCH-ENDS-IN-SECTION-TAIL-HOLE): the rewatch ended when the watched ghost
        // was gone for a moment in the middle of its own recording.
        [Fact]
        public void LostWatch_TheWatchedRecordingStillFlies_TheCameraGoesBack_NoEnd()
        {
            CapsuleFliesOnInASecondPiece();
            ut = 62000.0;
            transferTakes = false;
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Assert.True(RewatchSession.LostWatchActive);
            Run(() => transfers.Count >= 2);
            Assert.True(RewatchSession.LostWatchActive);
            transferTakes = true;
            Run(() => !RewatchSession.LostWatchActive);
            Assert.Equal("rec-capsule", watched);
            Assert.All(transfers, id => Assert.Equal("rec-capsule", id));
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.Equal(RewatchNextShipPhase.None, RewatchSession.NextShipPhase);
            Assert.Empty(screenMessages);
            Assert.Contains(logLines, l => l.Contains("Lost watch found again from=rec-capsule to=rec-capsule "));

            // The same loss later in the visit is held again, and the end runs when it stays lost.
            transferTakes = false;
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Assert.True(RewatchSession.LostWatchActive);
            Run(() => !RewatchSession.LostWatchActive);
            Assert.Contains(logLines, l => l.Contains("Lost watch not found again from=rec-capsule flying=rec-capsule "));
            Assert.Equal(RewatchNextShipPhase.Counting, RewatchSession.NextShipPhase);
        }

        // catches: a hand-over that never takes holding the rewatch forever.
        [Fact]
        public void LostWatch_NeverFoundAgain_TheEndRunsAfterTheRetries()
        {
            CapsuleFliesOnInASecondPiece();
            transferTakes = false;
            float start = realNow;
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Run(() => !RewatchSession.LostWatchActive);
            Assert.InRange(realNow - start, RewatchSession.LostWatchRealSeconds - 0.1, RewatchSession.LostWatchRealSeconds + 0.5);
            Assert.Contains(logLines, l => l.Contains("Lost watch not found again from=rec-capsule flying=rec-capsule-2"));
            Assert.Equal(RewatchNextShipPhase.Counting, RewatchSession.NextShipPhase);
        }

        // catches: the end held although the ship's last recording is over.
        [Fact]
        public void LostWatch_NoOtherRecordingFlies_TheEndRunsAtOnce()
        {
            CapsuleFliesOnInASecondPiece();
            ut = EndUT + 1.0;
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Assert.False(RewatchSession.LostWatchActive);
            Assert.Equal(RewatchNextShipPhase.Counting, RewatchSession.NextShipPhase);
        }

        // catches (S8): a player's [ ] during the count losing to the countdown.
        [Fact]
        public void S8_PlayersStepDuringTheCount_DropsIt_TheApproachRestartsOnTheNewShip()
        {
            TwoShips();
            Watching();
            ut = EndUT - 30.0;
            Run(() => RewatchSession.NextShipPhase == RewatchNextShipPhase.Counting);
            int before = screenMessages.Count;
            RewatchSession.NotePlayerMemberStep();
            Assert.Equal(RewatchNextShipPhase.AwaitRekey, RewatchSession.NextShipPhase);
            Assert.Contains(logLines, l => l.Contains("NextShip countdown dropped why=player-step target=rec-lander from=rec-capsule"));
            Assert.Equal(false, locks.Last());
            // The far watch follows the player's step to the probe.
            watched = "rec-probe";
            RewatchSession.Tick();
            Assert.Equal(RewatchNextShipPhase.None, RewatchSession.NextShipPhase);
            Assert.Contains(logLines, l => l.Contains("NextShip rekeyed from=rec-capsule to=rec-probe via=player-step"));
            Run(() => ut >= EndUT + 1.0);
            Assert.Empty(transfers);
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.Equal(before, screenMessages.Count);
        }

        // catches (S9): the pause menu's exit losing to the next-ship countdown.
        [Fact]
        public void S9_PauseMenuExitDuringTheCount_Wins()
        {
            TwoShips();
            Watching();
            ut = EndUT - 30.0;
            Run(() => RewatchSession.NextShipPhase == RewatchNextShipPhase.Counting);
            RewatchHooks.CallRequestPauseMenuExit(false);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.Equal(RewatchNextShipPhase.None, RewatchSession.NextShipPhase);
            Assert.Contains(logLines, l => l.Contains("NextShip countdown dropped why=end-request-PauseMenuExit target=rec-lander"));
            Assert.Contains(logLines, l => l.Contains("Ending reason=PauseMenuExit"));
            Assert.True(locks.Last());
        }

        // catches (S10): a Profile jump offered or started while the count runs.
        [Fact]
        public void S10_NoProfileJumpDuringTheCount()
        {
            TwoShips();
            Watching();
            ut = EndUT - 30.0;
            Run(() => RewatchSession.NextShipPhase == RewatchNextShipPhase.Counting);
            Assert.False(RewatchSession.ReadJumpFacts("tree-r1").Watching);
            string refusal = RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "row", TargetUT = EndUT + 1000.0 });
            Assert.Equal(RewatchJumpDrive.RefusedNotWatching, refusal);
        }

        // catches (S11): a warp raised during the count counting on at warp.
        [Fact]
        public void S11_WarpDuringTheCount_DropsTo1x_TheCountWaits()
        {
            TwoShips();
            Watching();
            ut = EndUT - 30.0;
            Run(() => screenMessages.Count >= 2);
            warpIndex = 3;
            RewatchSession.Tick();
            Assert.Equal(0, warpIndex);
            Assert.Contains(logLines, l => l.Contains("NextShip countdown: time warp to 1x from rateIndex=3"));
            Assert.Equal(RewatchNextShipPhase.Counting, RewatchSession.NextShipPhase);
        }

        // catches (S12): the target gone at the jump moving the camera onto nothing.
        [Fact]
        public void S12_TargetGoneAtTheJump_RepicksSilently_NoneLeft_Ends()
        {
            TwoShips();
            Watching();
            ut = EndUT - 30.0;
            Run(() => RewatchSession.NextShipPhase == RewatchNextShipPhase.Counting);
            // The lander's ghost is gone; the probe still flies.
            rows[1] = Ship("rec-lander", "Kerbin", 2.0e5, ghost: false, name: "Lander");
            Run(() => transfers.Count > 0);
            Assert.Equal(new[] { "rec-probe" }, transfers.ToArray());
            Assert.Contains(logLines, l => l.Contains("NextShip jump retarget from=rec-lander to=rec-probe"));
            Assert.DoesNotContain(screenMessages, m => m.Contains("Probe"));
        }

        [Fact]
        public void S12b_NoShipLeftAtTheJump_Ends()
        {
            TwoShips();
            Watching();
            ut = EndUT - 30.0;
            Run(() => RewatchSession.NextShipPhase == RewatchNextShipPhase.Counting);
            rows = new List<RewatchNextShipCandidate> { Ship("rec-capsule", "Kerbin", 0.0) };
            Run(() => RewatchSession.State == RewatchState.Ending);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.Empty(transfers);
            Assert.Contains(logLines, l => l.Contains("NextShip none source=jump step=EndRewatch"));
        }

        // catches (S13): a hand-over the watch refused, or one the far watch never followed,
        // leaving the visit stuck in Watching on a ship that has ended.
        [Fact]
        public void S13_HandOverRefusedOrNeverFollowed_TheEndCountdownRuns()
        {
            TwoShips();
            transferTakes = false;
            Watching();
            ut = EndUT - 30.0;
            Run(() => RewatchSession.State == RewatchState.Ending);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewatch]") && l.Contains("NextShip jump did not take target=rec-lander")
                && l.Contains("the watch refused the hand-over"));
        }

        [Fact]
        public void S13b_HandOverNeverFollowed_TimesOutToTheEndCountdown()
        {
            TwoShips();
            rekeyOnTransfer = false;
            Watching();
            ut = EndUT - 30.0;
            Run(() => RewatchSession.State == RewatchState.Ending);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.Single(transfers);
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewatch]") && l.Contains("NextShip jump did not take target=rec-lander")
                && l.Contains("the end countdown runs"));
        }

        // catches (S14): a docked or boarded line (no end) starting a next-ship countdown early.
        [Fact]
        public void S14_DockedLine_NoEarlyDecision()
        {
            TwoShips();
            lineEnd = Line(double.NaN, "line-ends-docked");
            Watching();
            ut = EndUT - 30.0;
            Run(() => ut >= EndUT + 10.0);
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.Empty(transfers);
            Assert.DoesNotContain(logLines, l => l.Contains("NextShip pick") || l.Contains("NextShip none"));
        }

        [Fact]
        public void MemberLineEndUT_ReadsTheVisitsCachedLines()
        {
            Assert.True(double.IsNaN(RewatchSession.MemberLineEndUT("rec-lander")));
            TwoShips();
            Watching();
            ut = EndUT - 3000.0;
            RewatchSession.Tick();
            Assert.Equal(EndUT + 4000.0, RewatchSession.MemberLineEndUT("rec-lander"));
            Assert.True(double.IsNaN(RewatchSession.MemberLineEndUT("rec-unknown")));
            Assert.Contains(logLines, l => l.Contains("End approach: watched=rec-capsule line=L-capsule") && l.Contains("memberLines=3")
                && l.Contains("another ship may take the camera"));
        }

        [Fact]
        public void ClearVisit_DropsTheHandOver()
        {
            TwoShips();
            Watching();
            ut = EndUT - 30.0;
            Run(() => RewatchSession.NextShipPhase == RewatchNextShipPhase.Counting);
            RewatchSession.ResetForTesting();
            Assert.Equal(RewatchNextShipPhase.None, RewatchSession.NextShipPhase);
            Assert.Equal(0, RewatchSession.NextShipCountdowns);
            Assert.Null(RewatchSession.NextShipTargetId);
        }
    }
}
