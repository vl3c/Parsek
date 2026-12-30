using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;
using D = Parsek.Tests.StationMeetingDiagnosticTests;
using F = Parsek.Tests.DockBranchStationConstraintTests;

namespace Parsek.Tests
{
    // What a supply route's backing mission reads of its stations, and how a rebuild follows them (todo
    // LOOPED-DOCK-LIVE-STATION). A route holds while a station is off its recorded orbit; a looped mission
    // never does (StationsAsFlownTests).
    [Collection("Sequential")]
    public partial class StationLoopCancelTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();
        private double clock = 1000.0;

        private const string StationName = "Station Alpha";

        public StationLoopCancelTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => screenMessages.Add(text);
            ParsekLog.ClockOverrideForTesting = () => clock;
            MissionLoopUnitBuilder.SuppressLogging = true;
            MissionPeriodicity.SuppressLogging = true;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
            ResetRouteState();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
        }

        public void Dispose()
        {
            ResetRouteState();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        // --- Helpers ---

        private static Mission LoopMission(string id = "m1") => new Mission(id, "t1", "Loopy")
        {
            LoopPlayback = true,
            LoopTimeUnit = LoopTimeUnit.Auto,
        };

        private static StationLiveOrbit Named(StationLiveOrbit live)
        {
            live.VesselName = StationName;
            return live;
        }

        private static StationLiveOrbit MatchStation() => Named(D.LiveStation(D.StationElements()));

        private static StationLiveOrbit MovedStation(double smaDelta = 20000.0)
        {
            OrbitSegment e = D.StationElements();
            e.semiMajorAxis += smaDelta;
            return Named(D.LiveStation(e));
        }

        private static StationLiveOrbit OtherBodyStation()
        {
            OrbitSegment e = D.StationElements();
            e.bodyName = "Mun";
            return Named(D.LiveStation(e));
        }

        private static StationLiveOrbit LandedStation()
        {
            StationLiveOrbit live = MatchStation();
            live.OnSurface = true;
            return live;
        }

        private sealed class Fixture
        {
            public RecordingTree Tree;
            public List<Recording> Committed;
            public D.StationBodies Source;
        }

        private static Fixture DockFixture(StationLiveOrbit station)
        {
            RecordingTree tree = D.DockTree(D.StationElements(), out List<Recording> committed);
            return new Fixture
            {
                Tree = tree,
                Committed = committed,
                Source = new D.StationBodies { Station = station },
            };
        }

        private static GhostPlaybackLogic.LoopUnitSet Build(Fixture f, Mission mission)
            => MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { f.Tree }, f.Committed, 30.0, f.Source);

        // The mission a route flies.
        private static Mission RouteMission() => LoopMission(RouteBackingMission.MissionIdFor(StationRoute()));

        // --- The build ---

        public static IEnumerable<object[]> NonMatchingStations()
        {
            yield return new object[] { "Moved" };
            yield return new object[] { "Gone" };
            yield return new object[] { "NotAnOrbit" };
            yield return new object[] { "OtherBody" };
        }

        private static StationLiveOrbit StationFor(string kind)
        {
            switch (kind)
            {
                case "Moved": return MovedStation();
                case "Gone": return default(StationLiveOrbit);
                case "NotAnOrbit": return LandedStation();
                case "OtherBody": return OtherBodyStation();
                default: throw new ArgumentException(kind);
            }
        }

        // catches (lock plan step 1b): a reading line without the lock state. With no live read
        // the line is the lock state alone; with one, the live fields come first and lock=<State>
        // last, so a lane's `[^\r\n]*` patterns over the live fields still match.
        [Fact]
        public void FormatReading_EndsWithTheLockState()
        {
            var none = new StationLockResult { State = StationLockState.MultipleStations };
            Assert.Equal("lock=MultipleStations", StationLoopCancel.FormatReading(none));

            var live = new StationLockResult
            {
                State = StationLockState.Locked,
                LiveRead = true,
                Match = new StationOrbitMatchResult
                {
                    Class = StationOrbitClass.Match,
                    MissDistanceMeters = 12.4,
                    MoveLimitMeters = 504.0,
                    Reason = "ok",
                    SpeedDeltaMetersPerSecond = 0.0,
                },
            };
            string text = StationLoopCancel.FormatReading(live);
            Assert.StartsWith("class=Match miss=12m limit=504m reason='ok' speedDelta=", text);
            Assert.Contains(" speedFrom=n/a lock=Locked", text);
            Assert.EndsWith(" lock=Locked", text);

            live.State = StationLockState.NotMatched;
            live.Match.Class = StationOrbitClass.Moved;
            Assert.EndsWith(" lock=NotMatched", StationLoopCancel.FormatReading(live));
        }

        // catches: the cancel reaching a route's backing mission (the Logistics read side, step 7,
        // owns those), or the backing mission's id shape drifting from the suffix the check reads.
        [Fact]
        public void Build_RouteBackingMission_NotCancelledHere()
        {
            Mission backing = LoopMission("route-1" + StationLoopCancel.RouteBackingIdSuffix);
            Fixture f = DockFixture(MovedStation());
            Assert.Equal(1, Build(f, backing).Count);
            Assert.Empty(screenMessages);

            Route route = new Parsek.Tests.Generators.RouteFixtureBuilder().Build();
            Mission built = RouteBackingMission.BuildMission(route, 0.0);
            Assert.NotNull(built);
            Assert.True(StationLoopCancel.IsRouteBackingMissionId(built.Id), built.Id);
            Assert.False(StationLoopCancel.IsRouteBackingMissionId(Guid.NewGuid().ToString("N")));
        }

        // --- The rebuild signature ---

        // catches: a change of the station's class or of its rounded miss distance not changing
        // the per-frame signature (the unit would not be rebuilt, so the cancel or the resume
        // would never reach the scene), or an unchanged reading allocating a new token.
        [Fact]
        public void SignatureToken_FoldsClassAndRoundedMiss()
        {
            Mission mission = RouteMission();
            Fixture f = DockFixture(MatchStation());
            f.Source.Station = Packed(MatchStation());
            Build(f, mission);

            string match = StationLockMemo.SignatureToken(mission.Id, f.Source);
            Assert.Contains("=Match@", match);
            Assert.Same(match, StationLockMemo.SignatureToken(mission.Id, f.Source));

            f.Source.Station = Packed(MovedStation(20000.0));
            string moved20 = StationLockMemo.SignatureToken(mission.Id, f.Source);
            Assert.Contains("=Moved~", moved20);
            Assert.NotEqual(match, moved20);

            f.Source.Station = Packed(MovedStation(40000.0));
            string moved40 = StationLockMemo.SignatureToken(mission.Id, f.Source);
            Assert.Contains("=Moved~", moved40);
            Assert.NotEqual(moved20, moved40);

            f.Source.Station = default(StationLiveOrbit);
            Assert.EndsWith("=G", StationLockMemo.SignatureToken(mission.Id, f.Source));

            string sigMatch, sigMoved;
            f.Source.Station = Packed(MatchStation());
            sigMatch = MissionLoopUnitBuilder.BuildSignature(
                new List<Mission> { mission }, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            f.Source.Station = Packed(MovedStation());
            sigMoved = MissionLoopUnitBuilder.BuildSignature(
                new List<Mission> { mission }, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            Assert.NotEqual(sigMatch, sigMoved);
        }

        // catches: the rounding moving a sub-100 m change of the miss (physics noise) into the
        // signature, or the token rounding a distance differently from the cancel's own reading.
        [Fact]
        public void RoundMissTo100m_WholeHundreds()
        {
            Assert.Equal(0L, StationLoopCancel.RoundMissTo100m(0.0));
            Assert.Equal(0L, StationLoopCancel.RoundMissTo100m(49.9));
            Assert.Equal(1L, StationLoopCancel.RoundMissTo100m(50.0));
            Assert.Equal(12L, StationLoopCancel.RoundMissTo100m(1234.0));
            Assert.Equal(-1L, StationLoopCancel.RoundMissTo100m(double.NaN));
            Assert.Equal(-1L, StationLoopCancel.RoundMissTo100m(-5.0));
        }

        // catches: a loaded station (its elements move with physics noise every frame) being
        // classified on every call, or never again.
        [Fact]
        public void SignatureToken_LoadedStation_ReclassifiedOncePerSecondOfEpoch()
        {
            Mission mission = RouteMission();
            Fixture f = DockFixture(MatchStation());
            Build(f, mission);
            string first = StationLockMemo.SignatureToken(mission.Id, f.Source);
            Assert.EndsWith("=Match", first);
            Assert.DoesNotContain("@", first); // a loaded station's bias is noise: left out

            // Moved but the epoch advanced less than a second: the last reading stands.
            StationLiveOrbit moved = MovedStation();
            moved.Elements.epoch = 0.5;
            f.Source.Station = moved;
            Assert.Same(first, StationLockMemo.SignatureToken(mission.Id, f.Source));

            moved.Elements.epoch = StationLockMemo.LoadedReclassifySeconds;
            f.Source.Station = moved;
            Assert.Contains("=Moved~", StationLockMemo.SignatureToken(mission.Id, f.Source));
        }

        // catches: the plan of every loop at a station made again, in one frame, each time that station loads or goes
        // back on rails (todo LOOPED-FLIGHTS-LONG-FRAMES), or a station that really moved along its orbit keeping
        // the old plan.
        [Fact]
        public void SignatureToken_StaysTheSame_WhileTheStationLoadsAndGoesBackOnRails()
        {
            Mission mission = RouteMission();
            Fixture f = DockFixture(MatchStation());
            f.Source.Station = Packed(MatchStation());
            Build(f, mission);
            string onRails = StationLockMemo.SignatureToken(mission.Id, f.Source);
            Assert.Contains("=Match@", onRails);

            f.Source.Station = MatchStation(); // loaded
            Assert.Equal(onRails, StationLockMemo.SignatureToken(mission.Id, f.Source));
            f.Source.Station = Packed(MatchStation());
            Assert.Equal(onRails, StationLockMemo.SignatureToken(mission.Id, f.Source));

            StationLiveOrbit ahead = MatchStation();
            ahead.Elements.meanAnomalyAtEpoch += 1e-3;
            f.Source.Station = Packed(ahead);
            string moved = StationLockMemo.SignatureToken(mission.Id, f.Source);
            Assert.Contains("=Match@", moved);
            Assert.NotEqual(onRails, moved);
        }

        // catches: a station pushed while it was loaded keeping the plan made for its old orbit. A push near the recorded
        // meeting hardly moves the bias, but it changes the period, and with it every later launch, or the plane.
        [Theory]
        [InlineData(0.01, 0.0, 0.0, true)] // the period by about 0.03 s
        [InlineData(0.0, 0.01, 0.0, true)] // the plane by about 120 m
        [InlineData(0.0, 0.0, 1e-3, true)] // the shape by about 700 m
        [InlineData(1e-5, 1e-6, 1e-8, false)] // what loading does
        public void SignatureToken_Changes_WhenTheStationWasPushedWhileLoaded(
            double pushAlong, double tiltDegrees, double eccentricity, bool changes)
        {
            Mission mission = RouteMission();
            Fixture f = DockFixture(MatchStation());
            f.Source.Station = Packed(MatchStation());
            Build(f, mission);
            string before = StationLockMemo.SignatureToken(mission.Id, f.Source);

            StationLiveOrbit after = MatchStation();
            double a = after.Elements.semiMajorAxis, mu = after.BodyGravParameter;
            after.Elements.semiMajorAxis += 2.0 * pushAlong * a / Math.Sqrt(mu / a);
            after.Elements.inclination += tiltDegrees;
            after.Elements.eccentricity += eccentricity;
            f.Source.Station = after; // loaded, and pushed
            Assert.Equal(before, StationLockMemo.SignatureToken(mission.Id, f.Source));
            f.Source.Station = Packed(after);
            string now = StationLockMemo.SignatureToken(mission.Id, f.Source);
            Assert.Contains("=Match@", now);
            Assert.Equal(changes, now != before);
            Assert.Equal(now, StationLockMemo.SignatureToken(mission.Id, f.Source));
        }

        [Theory]
        [InlineData(3.21, true, double.NaN, 3.2)]  // the first reading on rails
        [InlineData(3.21, false, double.NaN, double.NaN)]  // loaded before any
        [InlineData(5.0, false, 3.2, 3.2)]  // loaded: physics noise
        [InlineData(3.29, true, 3.2, 3.2)]  // back on rails, as good as where it was
        [InlineData(3.31, true, 3.2, 3.3)]
        [InlineData(-3.31, true, -3.2, -3.3)]
        public void TokenBias_Table(double bias, bool packed, double lastOnRails, double expected)
            => Assert.Equal(expected, StationLockMemo.TokenBias(bias, packed, lastOnRails), 9);

        // catches: the Match token carrying the rounded miss (a loaded station's noise across a
        // 100 m boundary would rebuild the unit and restart a live approach through SetLoopUnits
        // -> ResetStationApproachRuntime), or a non-Match token losing it (a Moved station's
        // standing reason names the miss, so a change of it must still rebuild).
        [Fact]
        public void SignatureToken_MissOnlyOutsideMatch()
        {
            Mission mission = RouteMission();
            var byClass = new Dictionary<string, List<(long miss100, string token)>>();
            var deltas = new List<double>();
            for (double d = 0.0; d <= 2000.0; d += 20.0) deltas.Add(d);
            for (double d = 2500.0; d <= 40000.0; d += 500.0) deltas.Add(d);
            Fixture f = DockFixture(MatchStation());
            foreach (double delta in deltas)
            {
                StationLockMemo.ResetForTesting();
                StationLaunchCommitment.ResetForTesting();
                StationLoopCancel.ResetForTesting();
                logLines.Clear();
                f.Source.Station = MovedStation(delta);
                Build(f, mission);
                string seed = logLines.Single(l => l.Contains("Station route reading seeded"));
                var m = System.Text.RegularExpressions.Regex.Match(seed, @"class=(\w+) miss=(\d+)m");
                Assert.True(m.Success, seed);
                string cls = m.Groups[1].Value;
                long miss100 = StationLoopCancel.RoundMissTo100m(double.Parse(m.Groups[2].Value,
                    System.Globalization.CultureInfo.InvariantCulture));
                if (!byClass.TryGetValue(cls, out var list))
                    byClass[cls] = list = new List<(long, string)>();
                list.Add((miss100, StationLockMemo.SignatureToken(mission.Id, f.Source)));
            }
            output.WriteLine(string.Join("; ", byClass.Select(kv => kv.Key + ": "
                + string.Join(",", kv.Value.Select(r => r.miss100 + "->" + r.token)))));

            List<(long miss100, string token)> match = byClass["Match"];
            Assert.True(match.Select(r => r.miss100).Distinct().Count() >= 2,
                "the sweep must cross a 100 m boundary while still Match");
            Assert.Single(match.Select(r => r.token).Distinct());
            Assert.DoesNotContain("~", match[0].token);

            List<(long miss100, string token)> moved = byClass["Moved"];
            Assert.True(moved.Select(r => r.miss100).Distinct().Count() >= 2);
            foreach (var a in moved)
                foreach (var b in moved)
                    Assert.Equal(a.miss100 == b.miss100, a.token == b.token);
        }

        private static StationLiveOrbit Packed(StationLiveOrbit live)
        {
            live.Packed = true;
            return live;
        }

        // --- Player text ---

        private static StationOrbitMatchResult Off(double miss, double speed, double leftMiss = double.NaN, double leftSpeed = double.NaN)
        {
            return new StationOrbitMatchResult
            {
                Class = StationOrbitClass.Moved, MoveLimitMeters = 500.0,
                MissDistanceMeters = miss, SpeedDeltaMetersPerSecond = speed,
                LeftMissMeters = leftMiss, LeftSpeedDeltaMetersPerSecond = leftSpeed,
            };
        }

        // catches: "put it back" that never says how far off the station is (S7-G4).
        [Fact]
        public void HowFarOff_IsTheDistanceElseTheSpeed_ThenTheRecordedOrbit()
        {
            Assert.Equal("3.2 km off", StationLoopCancel.FormatHowFarOff(Off(3210.0, 40.0)));
            Assert.Equal("640 m off", StationLoopCancel.FormatHowFarOff(Off(640.0, double.NaN)));
            Assert.Equal("2.6 m/s off", StationLoopCancel.FormatHowFarOff(Off(120.0, 2.6)));
            // Against the orbit the recordings leave it on, when there is one.
            Assert.Equal("1.5 km off", StationLoopCancel.FormatHowFarOff(Off(9000.0, 9.0, 1500.0, 0.4)));
            StationOrbitMatchResult withOrbit = Off(3210.0, 40.0);
            withOrbit.RecordedApoapsisMeters = 101940.0;
            withOrbit.RecordedPeriapsisMeters = 97600.0;
            Assert.Equal("3.2 km off; recorded orbit 101.9 x 97.6 km", StationLoopCancel.FormatHowFarOff(withOrbit));

            Assert.Null(StationLoopCancel.FormatHowFarOff(Off(double.NaN, double.NaN)));
            withOrbit.Class = StationOrbitClass.Gone;
            Assert.Null(StationLoopCancel.FormatHowFarOff(withOrbit));
            Assert.Null(StationLoopCancel.FormatHowFarAway(double.NaN));
            Assert.Equal("1.2 km away", StationLoopCancel.FormatHowFarAway(1234.0));
        }

        // catches: a recorded orbit read from the wrong pair, or printed when it is not an orbit.
        [Fact]
        public void RecordedAltitudes_ComeFromThePlaceAndTheVelocity()
        {
            const double mu = 3.5316e12, radius = 600000.0;
            double rp = radius + 100000.0, ra = radius + 200000.0, a = (rp + ra) / 2.0;
            double vp = Math.Sqrt(mu * (2.0 / rp - 1.0 / a));
            var meeting = new StationMeetingPoint
            {
                Inertial = new Vector3d(rp, 0.0, 0.0), HasVelocity = true, InertialVelocity = new Vector3d(0.0, vp, 0.0),
            };
            Assert.True(StationOrbitMatch.TryRecordedAltitudes(meeting, mu, radius, out double ap, out double pe));
            Assert.Equal(200000.0, ap, 2);
            Assert.Equal(100000.0, pe, 2);

            meeting.HasLeft = true;
            meeting.LeftInertial = new Vector3d(0.0, ra, 0.0);
            meeting.LeftVelocity = new Vector3d(-Math.Sqrt(mu / ra), 0.0, 0.0);
            Assert.True(StationOrbitMatch.TryRecordedAltitudes(meeting, mu, radius, out ap, out pe));
            Assert.Equal(200000.0, ap, 2);
            Assert.Equal(200000.0, pe, 2);

            meeting.LeftVelocity = new Vector3d(-500.0, 0.0, 0.0);
            Assert.False(StationOrbitMatch.TryRecordedAltitudes(meeting, mu, radius, out ap, out pe));
            Assert.Equal(0.0, pe);
            Assert.False(StationOrbitMatch.TryRecordedAltitudes(new StationMeetingPoint(), mu, radius, out _, out _));
        }

        // catches: a supply route's station hold message that names no route, no cause or no
        // fix, or a resume message that is not one line.
        [Fact]
        public void RouteMessages_TheWordsThePlayerReads()
        {
            const string R = "Fuel Run", S = "Station Alpha";
            Assert.Equal("Supply route Fuel Run paused: Station Alpha was moved off the orbit the route was"
                + " recorded to. Put it back to resume deliveries.",
                StationLoopCancel.FormatRoutePausedMessage(R, S, StationOrbitClass.Moved, false));
            Assert.Equal("Supply route Fuel Run paused: Station Alpha now passes the docking point at a different"
                + " speed. Put it back on its recorded orbit to resume deliveries.",
                StationLoopCancel.FormatRoutePausedMessage(R, S, StationOrbitClass.Moved, true));
            Assert.Equal("Supply route Fuel Run paused: Station Alpha now orbits another body"
                + ". Put it back on its recorded orbit to resume deliveries.",
                StationLoopCancel.FormatRoutePausedMessage(R, S, StationOrbitClass.OtherBody, false));
            Assert.Equal("Supply route Fuel Run paused: Station Alpha is no longer in a stable orbit"
                + ". Put it back on its recorded orbit to resume deliveries.",
                StationLoopCancel.FormatRoutePausedMessage(R, S, StationOrbitClass.NotAnOrbit, false));
            Assert.Equal("Supply route Fuel Run paused: Station Alpha is gone. The route cannot deliver without it.",
                StationLoopCancel.FormatRoutePausedMessage(R, S, StationOrbitClass.Gone, false));
            // How far off it is, before the fix (owner, 2026-12-29).
            Assert.Equal("Supply route Fuel Run paused: Station Alpha was moved off the orbit the route was"
                + " recorded to (3.2 km off). Put it back to resume deliveries.",
                StationLoopCancel.FormatRoutePausedMessage(R, S, StationOrbitClass.Moved, false, "3.2 km off"));
            Assert.Equal("Supply route Fuel Run paused: Mun Base was moved away from its place on this route"
                + " (340 m away). Put it back within 100 m of it to resume deliveries.",
                StationLoopCancel.FormatRoutePausedMessage(R, "Mun Base", StationOrbitClass.LeftItsPlace, false,
                    StationLoopCancel.FormatHowFarAway(340.2)));
            Assert.Equal("Supply route Fuel Run resumed: Station Alpha is back on its recorded orbit.",
                StationLoopCancel.FormatRouteResumedMessage(R, S));
            Assert.Equal("Supply route resumed: the station is back on its recorded orbit.",
                StationLoopCancel.FormatRouteResumedMessage(null, ""));
        }

        // catches: a Gone station (no live name) being announced as "the station" when a
        // committed recording of it carries its name.
        [Fact]
        public void ResolveStationName_FallsBackToTheRecordedName()
        {
            var committed = new List<Recording>
            {
                new Recording { RecordingId = "d", VesselName = "Debris", VesselPersistentId = D.StationPid, IsDebris = true },
                new Recording { RecordingId = "s", VesselName = "Old Station", VesselPersistentId = D.StationPid, RecordedVesselGuid = D.StationGuid },
            };
            var result = new StationLockResult
            {
                State = StationLockState.NotMatched,
                HaveCandidate = true,
                Candidate = new StationMeetingCandidate { StationPid = D.StationPid, StationGuid = D.StationGuid },
            };
            Assert.Equal("Old Station", StationLoopCancel.ResolveStationName(result, committed));
            result.StationName = "Live Name";
            Assert.Equal("Live Name", StationLoopCancel.ResolveStationName(result, committed));
        }

        // --- The committed fixture (the LSD-1 host) ---

        // --- The committed fixture (the LSD-1 host) ---

        // Lane LSD-3 with no game. catches: a station that came back from an undock under another pid (joined
        // through the save's link row) and is then moved, losing the loop its launches or the dock its ghost.
        [Fact]
        public void BdockRelativeRecorded_MovedStation_TheLoopGoesOn()
        {
            const uint livePid = 3221171894u;
            LoopedDockFlightFixTests.LoadedFixture f = LoopedDockFlightFixTests.Load(
                "bdock-relative-recorded", "55111233ca554938af70def7a82db7a5");
            Assert.True(f != null, "the committed bdock-relative-recorded fixture is missing");
            StationLiveOrbit saved = f.Source.Live[livePid];
            var missions = new List<Mission>
            {
                new Mission("fx", f.Tree.Id, "BDock Loop") { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto },
            };

            MissionLoopUnitBuilder.SuppressLogging = false;
            string Line() => logLines.Last(l => l.Contains("Station of a loop: "));
            GhostPlaybackLogic.LoopUnitSet Built() => MissionLoopUnitBuilder.Build(missions, new[] { f.Tree }, f.Committed, 30.0, f.Source);

            GhostPlaybackLogic.LoopUnit asSaved = Assert.Single(Built().UnitsByOwner.Values);
            output.WriteLine(Line());
            Assert.Contains(" inPlace=true class=Match ", Line());
            Assert.False(asSaved.StationApproach.AsRecorded);
            F.AssertSpeedReading(output, "LSD-3 station", F.ParseSpeedDelta(Line(), out StationVelocitySource from), from,
                StationVelocitySource.SectionSamples, 1.0, 1.5);
            double first = GhostPlaybackLogic.NextLoopLaunchUT(asSaved, 0.0);

            StationLiveOrbit moved = saved;
            moved.Elements.semiMajorAxis += 60000.0;
            f.Source.Live[livePid] = moved;
            GhostPlaybackLogic.LoopUnitSet afterMove = Built();
            GhostPlaybackLogic.LoopUnit goesOn = Assert.Single(afterMove.UnitsByOwner.Values);
            output.WriteLine(Line());
            output.WriteLine("first launch " + first.ToString("R") + " -> " + GhostPlaybackLogic.NextLoopLaunchUT(goesOn, 0.0).ToString("R"));
            Assert.Contains(" inPlace=false class=Moved ", Line());
            Assert.True(goesOn.StationApproach.AsRecorded);
            Assert.Contains(goesOn.StationApproach.StationPid, goesOn.StationsAsRecorded);
            Assert.Equal(first, GhostPlaybackLogic.NextLoopLaunchUT(goesOn, 0.0), 1);
            Assert.Empty(screenMessages);

            f.Source.Live[livePid] = saved;
            Assert.False(Assert.Single(Built().UnitsByOwner.Values).StationApproach.AsRecorded);
            foreach (string l in logLines.Where(l => l.Contains("approach plan") || l.Contains("Station of a loop")))
                output.WriteLine(l);
        }
    }
}
