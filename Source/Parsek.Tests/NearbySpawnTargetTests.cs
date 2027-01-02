using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What the ghost beside the player turns into (flight recorder design 14.6): the recording whose
    /// end makes the ship real, or the reason none does. The case that started it (owner,
    /// 2026-12-31): 40 m from a station that later flights use, the station was not offered at all.
    /// </summary>
    [Collection("Sequential")]
    public class NearbySpawnTargetTests : IDisposable
    {
        private const double Now = 100;

        private readonly Dictionary<string, Recording> byId = new Dictionary<string, Recording>();
        private readonly Dictionary<Recording, GhostChain> links = new Dictionary<Recording, GhostChain>();
        private readonly Dictionary<Recording, Recording> next = new Dictionary<Recording, Recording>();
        private readonly HashSet<Recording> eligible = new HashSet<Recording>();

        public NearbySpawnTargetTests() { ParsekLog.ResetTestOverrides(); ParsekLog.SuppressLogging = true; }
        public void Dispose() => ParsekLog.ResetTestOverrides();

        // catches: a distance read from the ghost's root part, up to a ship's length off the one the
        // target marker shows.
        [Fact]
        public void TheScan_MeasuresToTheMiddleOfTheHull()
        {
            string repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = SourceScanText.ReadCode(Path.Combine(repo, "Source", "Parsek", "Controllers",
                "ParsekFlightSpawnHost.NearbyScan.cs"));
            int start = src.IndexOf("void CollectDrawnShipGhosts(", StringComparison.Ordinal);
            string collect = src.Substring(start,
                src.IndexOf("TryGetDrawnGhostWorldPosition(string key)", start, StringComparison.Ordinal) - start);
            Assert.Contains("Position = HullCentreOf(chosen)", collect);
            Assert.Contains("Position = HullCentreOf(copy)", collect);
            Assert.Contains("Position = GhostHullCentre.TryRead(s.ghost,", collect);
            // A ship that waits beside another launch of its craft is a ghost like any other.
            Assert.Contains("in host.PlaybackHost.claimedVesselHoldGhosts", collect);
            Assert.Contains("in host.PlaybackHost.siblingHoldGhosts", collect);
        }

        // catches: the reason of one launch shown on another launch of the same craft.
        [Fact]
        public void AHold_BelongsToItsOwnLaunch()
        {
            string a = Guid.NewGuid().ToString("N"), b = Guid.NewGuid().ToString("N");
            var hold = new ReFlyHoldEntry { Pid = 7, LaunchGuid = a };
            Assert.True(ParsekFlightSpawnHost.IsHoldOf(hold, 7, a));
            Assert.False(ParsekFlightSpawnHost.IsHoldOf(hold, 7, b));
            Assert.False(ParsekFlightSpawnHost.IsHoldOf(hold, 8, a));
            Assert.True(ParsekFlightSpawnHost.IsHoldOf(hold, 7, null));
            Assert.False(ParsekFlightSpawnHost.IsHoldOf(null, 7, a));
        }

        private Recording Rec(string id, double start, double end, TerminalState? terminal = TerminalState.Orbiting)
        {
            var rec = new Recording { RecordingId = id, VesselName = id, TerminalStateValue = terminal };
            rec.Points.Add(new TrajectoryPoint { ut = start, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = end, bodyName = "Kerbin" });
            byId[id] = rec;
            return rec;
        }

        private GhostChain ChainOf(Recording rec) => links.TryGetValue(rec, out GhostChain c) ? c : null;
        private Recording Find(string id) => id != null && byId.TryGetValue(id, out Recording r) ? r : null;
        private Recording Successor(Recording rec, GhostChain chain) => next.TryGetValue(rec, out Recording r) ? r : null;

        private NearbySpawnTarget Resolve(Recording drawn, Func<Recording, NeverRealReason> classify = null)
            => NearbySpawnTargetResolver.Resolve(drawn, ChainOf, Find, eligible.Contains, Successor,
                classify ?? (r => NearbySpawnTargetResolver.ClassifyEnd(r, Now, false, false, false, false, GhostPlaybackLogic.HasSpawnableTerminal(r))));

        [Fact]
        public void AShipNoLaterFlightUses_BecomesRealAtItsOwnEnd()
        {
            Recording rec = Rec("ship", 0, 500);
            eligible.Add(rec);
            NearbySpawnTarget t = Resolve(rec);
            Assert.Same(rec, t.Recording);
            Assert.Equal(NeverRealReason.None, t.NeverReal);
            Assert.Equal(0, t.Hops);
        }

        // catches: the station missing from the list because the recording drawn is not the one that spawns.
        [Fact]
        public void AStationLaterFlightsUse_BecomesRealAtTheEndOfTheLastOne()
        {
            Recording drawn = Rec("station-early", 0, 50);
            Recording tip = Rec("station-last-visit", 800, 900);
            links[drawn] = new GhostChain { TipRecordingId = tip.RecordingId };
            eligible.Add(tip);
            NearbySpawnTarget t = Resolve(drawn);
            Assert.Same(tip, t.Recording);
            Assert.Equal(NeverRealReason.None, t.NeverReal);
            Assert.Equal(1, t.Hops);
        }

        [Fact]
        public void TheTipsOwnLaterPiece_IsFollowedToo()
        {
            Recording drawn = Rec("a", 0, 50), tip = Rec("b", 200, 300), last = Rec("b2", 300, 700);
            links[drawn] = new GhostChain { TipRecordingId = "b" };
            next[tip] = last;
            eligible.Add(last);
            NearbySpawnTarget t = Resolve(drawn);
            Assert.Same(last, t.Recording);
            Assert.Equal(2, t.Hops);
        }

        [Fact]
        public void AnEarlierPieceOfTheSameFlight_LeadsToItsLastPiece()
        {
            Recording first = Rec("p1", 0, 200), second = Rec("p2", 200, 400);
            next[first] = second;
            eligible.Add(second);
            Assert.Same(second, Resolve(first).Recording);
        }

        [Theory]
        [InlineData((int)TerminalState.Recovered, (int)NeverRealReason.Recovered)]
        [InlineData((int)TerminalState.Destroyed, (int)NeverRealReason.Lost)]
        [InlineData((int)TerminalState.Docked, (int)NeverRealReason.JoinsAnotherShip)]
        [InlineData((int)TerminalState.Boarded, (int)NeverRealReason.JoinsAnotherShip)]
        [InlineData((int)TerminalState.Orbiting, (int)NeverRealReason.NothingLeft)]
        public void NoEndThatSpawns_SaysWhy_AtTheLastRecordingReached(int terminal, int reason)
        {
            Recording drawn = Rec("early", 0, 50), last = Rec("last", 200, 500, (TerminalState)terminal);
            links[drawn] = new GhostChain { TipRecordingId = "last" };
            NearbySpawnTarget t = Resolve(drawn);
            Assert.Same(last, t.Recording);
            Assert.Equal((NeverRealReason)reason, t.NeverReal);
        }

        // catches: an endless search, and a jump back in time through a stale link.
        [Fact]
        public void ALoopOfLinks_AndASuccessorThatEndsEarlier_StopTheSearch()
        {
            Recording a = Rec("a", 0, 300), b = Rec("b", 100, 300), early = Rec("early", 0, 200);
            next[a] = b;
            next[b] = a;
            Assert.Same(b, Resolve(a).Recording);

            next[b] = early;
            Assert.Same(b, Resolve(a).Recording);
        }

        [Fact]
        public void AChainWhoseTipIsMissing_IsNotReadAsTheShipsOwnSpawn()
        {
            Recording drawn = Rec("a", 0, 300);
            links[drawn] = new GhostChain { TipRecordingId = "gone" };
            eligible.Add(drawn);
            Assert.NotEqual(NeverRealReason.None, Resolve(drawn).NeverReal);
        }

        [Fact]
        public void NoRecording_NeverBecomesReal()
        {
            Assert.Equal(NeverRealReason.NothingLeft, Resolve(null).NeverReal);
        }

        [Fact]
        public void ClassifyEnd_TheTimelinesRowsComeFirst()
        {
            Recording rec = Rec("a", 0, 500);
            Assert.Equal(NeverRealReason.Recovered, NearbySpawnTargetResolver.ClassifyEnd(rec, Now, true, true, true, true, GhostPlaybackLogic.HasSpawnableTerminal(rec)));
            Assert.Equal(NeverRealReason.Lost, NearbySpawnTargetResolver.ClassifyEnd(rec, Now, false, true, true, true, GhostPlaybackLogic.HasSpawnableTerminal(rec)));
            Assert.Equal(NeverRealReason.AfterAnotherFlight, NearbySpawnTargetResolver.ClassifyEnd(rec, Now, false, false, true, false, GhostPlaybackLogic.HasSpawnableTerminal(rec)));
            Assert.Equal(NeverRealReason.MissingParts, NearbySpawnTargetResolver.ClassifyEnd(rec, Now, false, false, true, true, GhostPlaybackLogic.HasSpawnableTerminal(rec)));
            Assert.Equal(NeverRealReason.NothingLeft, NearbySpawnTargetResolver.ClassifyEnd(null, Now, false, false, false, false, GhostPlaybackLogic.HasSpawnableTerminal(null)));
        }

        // The ship is about to spawn, or its spawn was refused: the row reads Passed, not Never.
        [Fact]
        public void ClassifyEnd_AnEndBehindTheClock_IsNotNever()
        {
            Assert.Equal(NeverRealReason.None,
                NearbySpawnTargetResolver.ClassifyEnd(Rec("a", 0, 90), Now, false, false, false, false, GhostPlaybackLogic.HasSpawnableTerminal(Rec("a", 0, 90))));
        }

        // catches: a waiting ship that is recovered later reading "leaves no ship", and a rescue pod or a
        // damaged ship, which do come back, reading Never.
        [Theory]
        [InlineData((int)NeverRealReason.NothingLeft, "recovery", (int)NeverRealReason.Recovered)]
        [InlineData((int)NeverRealReason.None, "recovery", (int)NeverRealReason.Recovered)]
        [InlineData((int)NeverRealReason.NothingLeft, "terminated", (int)NeverRealReason.Lost)]
        [InlineData((int)NeverRealReason.NothingLeft, "rescue", (int)NeverRealReason.AfterAnotherFlight)]
        [InlineData((int)NeverRealReason.None, "rescue", (int)NeverRealReason.None)]
        [InlineData((int)NeverRealReason.NothingLeft, "flies", (int)NeverRealReason.NothingLeft)]
        [InlineData((int)NeverRealReason.None, null, (int)NeverRealReason.None)]
        public void WithHoldEvidence_TheHoldsReasonSpeaks(int found, string evidence, int expected)
        {
            Assert.Equal((NeverRealReason)expected,
                ParsekFlightSpawnHost.WithHoldEvidence((NeverRealReason)found, evidence));
        }

        // ---------- a player on the ground ----------

        // catches: a green Warp beside a parked ship that a later flight takes to orbit or drives away: the
        // jump leaves the player on the ground alone.
        [Theory]
        [InlineData((int)TerminalState.Landed, "Kerbin", 0.0, true)]
        [InlineData((int)TerminalState.Splashed, "Kerbin", 0.0, true)]
        [InlineData((int)TerminalState.Landed, "Kerbin", 0.15, true)]     // about 1.6 km
        [InlineData((int)TerminalState.Landed, "Kerbin", 0.25, false)]    // about 2.6 km
        [InlineData((int)TerminalState.Landed, "Mun", 0.0, false)]
        [InlineData((int)TerminalState.Orbiting, "Kerbin", 0.0, false)]
        [InlineData((int)TerminalState.SubOrbital, "Kerbin", 0.0, false)]
        public void SurfaceGate_TheShipMustBecomeRealWhereThePlayerStands(
            int terminal, string body, double longitude, bool passes)
        {
            Recording rec = Rec("rover", 0, 500, (TerminalState)terminal);
            rec.TerminalPosition = new SurfacePosition { body = body, latitude = 0, longitude = 180 + longitude };
            MoveGateVerdict v = TimeJumpManager.EvaluateSurfaceReadyGate(rec, "Kerbin", 600000, 0, -180);
            Assert.Equal(passes ? MoveRefusal.None : MoveRefusal.ElsewhereThen, v.Refusal);
        }

        [Fact]
        public void SurfaceGate_WithNoTerminalPosition_ReadsTheRecordingsEndpoint()
        {
            Recording rec = Rec("rover", 0, 500, TerminalState.Landed);
            Assert.True(TimeJumpManager.EvaluateSurfaceReadyGate(rec, "Kerbin", 600000, 0, 0).Passed);
            Assert.Equal(MoveRefusal.ElsewhereThen,
                TimeJumpManager.EvaluateSurfaceReadyGate(rec, "Kerbin", 600000, 10, 0).Refusal);
        }

        // ---------- the row over a change of flights ----------

        // catches: the row and the main window's button gone for a scan when the station's ghost goes from
        // one flight to the next.
        [Fact]
        public void TakeOverSample_OnlyOfTheSameShip_AndOnlyFromAGhostThatIsGone()
        {
            var samples = new Dictionary<string, ParsekFlight.ProximityVelocitySample>
            {
                ["first"] = new ParsekFlight.ProximityVelocitySample { shipPid = 7, time = 3f },
                ["other"] = new ParsekFlight.ProximityVelocitySample { shipPid = 8, time = 4f },
            };
            var drawn = new HashSet<string> { "second", "other" };
            Assert.True(ParsekFlightSpawnHost.TryTakeOverSample(samples, 7, drawn, out var s));
            Assert.Equal(3f, s.time);
            Assert.False(ParsekFlightSpawnHost.TryTakeOverSample(samples, 8, drawn, out _));
            Assert.False(ParsekFlightSpawnHost.TryTakeOverSample(samples, 0, drawn, out _));
        }

        // ---------- where the ship is on the way ----------

        [Theory]
        [InlineData(100, "a", false)]
        [InlineData(250, "a", true)]    // between two flights it waits on the first one's end orbit
        [InlineData(350, "b", false)]
        [InlineData(900, "b", true)]
        public void FindRecordingAt_CoversTheMoment_OrIsTheLastThatEnded(double ut, string id, bool past)
        {
            Recording a = Rec("a", 0, 200), b = Rec("b", 300, 400);
            next[a] = b;
            Recording found = NearbySpawnTargetResolver.FindRecordingAt(a, ut, ChainOf, Successor, out bool pastItsEnd);
            Assert.Equal(id, found.RecordingId);
            Assert.Equal(past, pastItsEnd);
        }

        // ---------- the first flight that uses a waiting ship ----------

        [Fact]
        public void FindFirstFlightOf_TheEarliestStillAhead_OfThatLaunch()
        {
            string ship = Guid.NewGuid().ToString("N"), other = Guid.NewGuid().ToString("N");
            Recording late = Rec("late", 600, 700), soon = Rec("soon", 300, 400), done = Rec("done", 0, 50),
                relaunch = Rec("relaunch", 200, 250), stranger = Rec("stranger", 150, 180);
            foreach (Recording r in new[] { late, soon, done, relaunch })
            {
                r.VesselPersistentId = 77;
                r.RecordedVesselGuid = ship;
            }
            relaunch.RecordedVesselGuid = other;
            stranger.VesselPersistentId = 78;
            var committed = new List<Recording> { late, null, soon, done, relaunch, stranger };

            Assert.Same(soon, NearbySpawnTargetResolver.FindFirstFlightOf(committed, 77, ship, Now, out int index));
            Assert.Equal(2, index);
            Assert.Null(NearbySpawnTargetResolver.FindFirstFlightOf(committed, 99, ship, Now, out index));
            Assert.Equal(-1, index);
            Assert.Null(NearbySpawnTargetResolver.FindFirstFlightOf(committed, 0, ship, Now, out _));
        }

        // ---------- the measured start of the jump ----------

        // catches: the ghost's place mirrored through the wrong axes when no recorded orbit covers the click.
        [Fact]
        public void MeasuredBodyState_AddsTheWorldOffsetInTheOrbitFrame()
        {
            var activeR = new Vector3d(700000, 10, 20);
            var activeV = new Vector3d(1, 2200, 3);
            var activeWorld = new Vector3d(5, 6, 7);
            // World is the orbit frame with y and z swapped.
            TimeJumpReference.MeasuredBodyState(activeR, activeV, activeWorld,
                activeWorld + new Vector3d(1, 30, 200), new Vector3d(0.1, 0.2, 0.3), out Vector3d r, out Vector3d v);
            Assert.Equal(700001, r.x, 9);
            Assert.Equal(210, r.y, 9);
            Assert.Equal(50, r.z, 9);
            Assert.Equal(1.1, v.x, 9);
            Assert.Equal(2200.3, v.y, 9);
            Assert.Equal(3.2, v.z, 9);
        }

        [Fact]
        public void EndsOnTheSurface_LandedAndSplashedOnly()
        {
            Assert.True(ShipDepartureFinder.EndsOnTheSurface(Rec("a", 0, 1, TerminalState.Landed)));
            Assert.True(ShipDepartureFinder.EndsOnTheSurface(Rec("b", 0, 1, TerminalState.Splashed)));
            Assert.False(ShipDepartureFinder.EndsOnTheSurface(Rec("c", 0, 1)));
            Assert.False(ShipDepartureFinder.EndsOnTheSurface(null));
        }
    }
}
