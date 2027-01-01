using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="RivalMapPresence"/> (multiplayer R3W-18): where a rival's flight stands on the map, when its
    /// map vessel is built, moved and removed, and what the icon placement pass is told.
    /// </summary>
    [Collection("Sequential")]
    public class RivalMapPresenceDecideTests : IDisposable
    {
        private const double Radius = 600000.0;
        private const double Mu = 3.5316e12;

        private readonly List<string> logLines = new List<string>();
        private readonly FakeVessels vessels = new FakeVessels();
        private readonly HashSet<string> hidden = new HashSet<string>(), offMap = new HashSet<string>();
        private double clock;

        public RivalMapPresenceDecideTests()
        {
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            CelestialBody kerbin = TestBodyRegistry.CreateBody("Kerbin", Radius, Mu);
            object frame = new Planetarium.CelestialFrame
            {
                X = new Vector3d(1, 0, 0), Y = new Vector3d(0, 1, 0), Z = new Vector3d(0, 0, 1),
            };
            typeof(CelestialBody).GetField("BodyFrame").SetValue(kerbin, frame);
            // Unity's null test reads an object with no native half as destroyed.
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(kerbin, new IntPtr(1));
            GhostMapVessels.FindBodyByNameForTesting = name => name == "Kerbin" ? kerbin : null;
        }

        public void Dispose()
        {
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class FakeVessels : IRivalMapVessels
        {
            internal readonly Dictionary<uint, string> Live = new Dictionary<uint, string>();
            internal readonly List<string> Calls = new List<string>();
            internal readonly Dictionary<uint, PlaybackTrajectoryStyle> Styles = new Dictionary<uint, PlaybackTrajectoryStyle>();
            internal readonly List<double> Launches = new List<double>();
            internal bool Refuse;
            /// <summary>"what rec" of a call that throws.</summary>
            internal string Throws;
            private uint next = 100;

            public bool TryCreate(RivalFlight flight, RivalMapPlace place, double ut, PlaybackTrajectoryStyle style, out uint pid)
            {
                pid = 0;
                Calls.Add("create " + flight.Header.RecordingId + " " + place.PlaceKind);
                Fail("create", flight.Header.RecordingId);
                if (Refuse)
                    return false;
                pid = next++;
                Live[pid] = flight.Header.RecordingId;
                return true;
            }

            private void Fail(string what, string rec)
            {
                if (Throws == what + " " + rec)
                    throw new InvalidOperationException("broken " + what);
            }

            public bool IsAlive(uint pid) => Live.ContainsKey(pid);

            public void SetOrbit(uint pid, OrbitSegment segment)
            {
                Calls.Add("orbit " + Live[pid] + " " + segment.startUT);
                Fail("orbit", Live[pid]);
            }

            public void ApplyStyle(uint pid, PlaybackTrajectoryStyle style)
            {
                Fail("style", Live[pid]);
                Styles[pid] = style;
            }

            public void SetLaunch(uint pid, double launchUT, double ut) => Launches.Add(launchUT);

            public void Remove(uint pid, string reason, bool sceneEnds)
            {
                Calls.Add("remove " + pid + " " + reason + (sceneEnds ? " scene ends" : ""));
                if (Live.TryGetValue(pid, out string rec))
                    Fail("remove", rec);
                Live.Remove(pid);
            }
        }

        private static TrajectoryPoint At(double ut, double latitude, double longitude, double altitude, string body = "Kerbin")
            => new TrajectoryPoint
            {
                ut = ut, latitude = latitude, longitude = longitude, altitude = altitude, bodyName = body,
                rotation = new Quaternion(0f, 0f, 0f, 1f), recordedGroundClearance = double.NaN,
            };

        private static OrbitSegment Orbit(double startUT, double endUT, double sma)
            => new OrbitSegment { startUT = startUT, endUT = endUT, semiMajorAxis = sma, eccentricity = 0.01, epoch = startUT, bodyName = "Kerbin" };

        /// <summary>
        /// On the pad at 100, not drawn inside (140, 160), in two orbits from 200 to 300 and 300 to 400, down
        /// again and on the ground at 500; the file goes on to 600.
        /// </summary>
        private static RivalFlight Mission(string rec = "rec1", string player = "ana", TerminalState end = TerminalState.Landed, string launched = null)
        {
            RivalFlight f = RivalPlaybackPolicyTests.RivalFlightHeaderOnly(player, rec, 100, 600, end: end);
            Assert.True(f.AttachPayload(new RivalFlightPayload
            {
                Points = new List<TrajectoryPoint>
                {
                    At(100, 0, 179, 70), At(120, 0, -179, 10070), At(200, 1, -170, 80000), At(400, 1, 0, 80000), At(500, 2, 10, 100),
                },
                OrbitSegments = new List<OrbitSegment> { Orbit(200, 300, 700000), Orbit(300, 400, 800000) },
                NotDrawnWindows = new List<RivalUtWindow> { new RivalUtWindow { StartUT = 140, EndUT = 160 } },
                GhostVisualSnapshot = launched == null ? null : SavedCraft(launched),
            }, name => null, out string reason), reason);
            return f;
        }

        private static ConfigNode SavedCraft(string launched)
        {
            var craft = new ConfigNode("VESSEL");
            craft.AddValue("lct", launched);
            return craft;
        }

        private static RivalMapPlace PlaceAt(RivalFlight flight, double ut, bool shown = true)
        {
            int index = -1;
            return RivalMapPresence.Decide(flight, ut, shown, ref index);
        }

        private RivalMapPresence NewMap(params RivalFlight[] flights)
        {
            var looks = flights.Select(f => f.Header.PlayerId).Distinct()
                .ToDictionary(p => p, p => new StandingLook { DisplayName = p.ToUpperInvariant(), Look = 1 });
            return new RivalMapPresence(flights, new RivalStyleSource(looks), p => !hidden.Contains(p), p => !offMap.Contains(p), vessels);
        }

        private void Tick(RivalMapPresence map, double ut)
        {
            map.Tick(ut, clock);
            clock += RivalMapPresence.TickSeconds;
        }

        private string[] Called()
        {
            string[] calls = vessels.Calls.ToArray();
            vessels.Calls.Clear();
            return calls;
        }

        [Theory]
        [InlineData(99.9, "None")]
        [InlineData(100, "Sample")]
        [InlineData(140, "Sample")]
        [InlineData(140.1, "None")]
        [InlineData(159.9, "None")]
        [InlineData(160, "Sample")]
        [InlineData(199.9, "Sample")]
        [InlineData(200, "Orbit")]
        [InlineData(399.9, "Orbit")]
        [InlineData(450, "Sample")]
        [InlineData(500, "Sample")]
        [InlineData(600, "Sample")]
        [InlineData(600.1, "None")]
        public void AFlight_StandsSomewhereFromItsPadToItsEnd(double ut, string expected)
        {
            Assert.Equal(expected, PlaceAt(Mission(), ut).PlaceKind.ToString());
            Assert.Equal("None", PlaceAt(Mission(), ut, shown: false).PlaceKind.ToString());
        }

        [Fact]
        public void PastItsLastSample_OnlyAFlightOnTheGroundStays()
        {
            Assert.Equal(100, PlaceAt(Mission(), 550).Sample.altitude);
            Assert.Equal(RivalMapKind.Sample, PlaceAt(Mission(end: TerminalState.Splashed), 550).PlaceKind);
            Assert.Equal(RivalMapKind.None, PlaceAt(Mission(end: TerminalState.Destroyed), 550).PlaceKind);
        }

        [Fact]
        public void BetweenSamples_TheShortWayAroundTheBody()
        {
            RivalMapPlace place = PlaceAt(Mission(), 110);
            Assert.Equal(180.0, Math.Abs(place.Sample.longitude), 6);
            Assert.Equal(5070.0, place.Sample.altitude, 3);
            Assert.Equal("Kerbin", place.BodyName);
        }

        [Fact]
        public void BetweenTwoBodies_TheNearerSample()
        {
            RivalFlight f = RivalPlaybackPolicyTests.RivalFlightHeaderOnly("ana", "rec1", 100, 200);
            Assert.True(f.AttachPayload(new RivalFlightPayload
            {
                Points = new List<TrajectoryPoint> { At(100, 5, 5, 500), At(200, 60, 60, 900, "Mun") },
            }, name => null, out string reason), reason);
            Assert.Equal("Kerbin", PlaceAt(f, 140).BodyName);
            Assert.Equal(500, PlaceAt(f, 140).Sample.altitude);
            Assert.Equal("Mun", PlaceAt(f, 160).BodyName);
        }

        [Fact]
        public void AFlightWithoutItsFiles_IsNotOnTheMap()
        {
            RivalFlight closed = RivalPlaybackPolicyTests.RivalFlightHeaderOnly("ana", "rec1", 100, 200);
            Assert.Equal(RivalMapKind.None, PlaceAt(closed, 150).PlaceKind);
            RivalMapPresence map = NewMap(closed);
            Tick(map, 150);
            Assert.Empty(Called());
        }

        [Fact]
        public void OneVessel_FromThePadToTheEnd()
        {
            RivalFlight flight = Mission();
            RivalMapPresence map = NewMap(flight);
            Tick(map, 50);
            Assert.Empty(Called());
            Tick(map, 110);
            Tick(map, 130);
            Assert.Equal(new[] { "create rec1 Sample" }, Called());
            uint pid = map.PidOf(flight);
            Assert.Equal("ANA: ", vessels.Styles[pid].LabelPrefix);
            Tick(map, 250);
            Tick(map, 260);
            Tick(map, 350);
            Tick(map, 450);
            Assert.Equal(new[] { "orbit rec1 200", "orbit rec1 300" }, Called());
            Assert.Equal(pid, map.PidOf(flight));
            Assert.Equal(1, map.Count);
            Tick(map, 601);
            Assert.Equal(new[] { "remove 100 flight-over" }, Called());
            Assert.Equal(0u, map.PidOf(flight));
            Assert.Equal(0, map.Count);
        }

        /// <summary>A loop in a fast clock: stock keeps the one vessel from launch to launch, and loses it when no next one comes.</summary>
        [Fact]
        public void AShipThatFliesAgain_KeepsItsVessel_UntilNoNextOneIsNear()
        {
            RivalFlight flown = Mission();
            RivalFlight copy(double by) => flown.MovedCopy(new RivalMove { Seconds = by, ShownFromUT = double.NegativeInfinity, ShownUntilUT = double.PositiveInfinity }, name => null);
            RivalFlight first = copy(1000), second = copy(2000);
            RivalMapPresence map = NewMap(first);
            Tick(map, 1250);
            uint pid = map.PidOf(first);
            Assert.NotEqual(0u, pid);
            Tick(map, 1650);
            map.Replace(second);
            Tick(map, 2250);
            Assert.Equal(new[] { "create rec1 Orbit", "orbit rec1 2200" }, Called());
            Assert.Equal(pid, map.PidOf(second));

            for (double until = clock + RivalMapPresence.KeepSeconds - RivalMapPresence.TickSeconds; clock <= until;)
                Tick(map, 2700);
            Assert.Empty(Called());
            Tick(map, 2700);
            Tick(map, 2700);
            Assert.Equal(new[] { "remove 100 flight-over" }, Called());

            Tick(map, 2250);
            hidden.Add("ana");
            Tick(map, 2250);
            Assert.Equal(new[] { "create rec1 Orbit", "remove 101 not-drawn" }, Called());
        }

        [Theory]
        [InlineData("40.5", 40.5)]
        [InlineData(null, 100.0)]
        [InlineData("0", 100.0)]
        [InlineData("601", 100.0)]
        [InlineData("NaN", 100.0)]
        public void TheMissionTime_CountsFromTheLaunchTheShipWasSavedWith(string saved, double launched)
        {
            RivalFlight flown = Mission(launched: saved);
            RivalFlight later(double by) => flown.MovedCopy(new RivalMove { Seconds = by, ShownFromUT = double.NegativeInfinity, ShownUntilUT = double.PositiveInfinity }, name => null);
            RivalMapPresence map = NewMap(flown);
            Tick(map, 250);
            Tick(map, 260);
            Assert.Equal(new[] { launched }, vessels.Launches);
            map.RemoveAll("test");
            Tick(map, 270);
            Assert.Equal(new[] { launched, launched }, vessels.Launches);

            // The next launch of a loop has another one, on the same vessel.
            vessels.Launches.Clear();
            RivalFlight first = later(1000);
            map = NewMap(first);
            Tick(map, 1250);
            map.Replace(later(2000));
            Tick(map, 2250);
            Assert.Equal(new[] { launched + 1000, launched + 2000 }, vessels.Launches);
        }

        /// <summary>A launch at 5000 of a rocket that leaves out 300 to 400, and of the lander that came off it at 250.</summary>
        [Theory]
        [InlineData(100, 5000.0)]
        [InlineData(250, 5150.0)]
        [InlineData(350, 5200.0)]
        [InlineData(450, 5250.0)]
        [InlineData(60, 4960.0)]
        [InlineData(600, null)]
        public void ALaunchToldByItself_HasTheDateTheShipLeft(double recorded, double? live)
        {
            var rocket = new StandingLoopWayShip { RecordingId = "rocket" };
            rocket.Parts.Add(new StandingLoopPart { AfterSeconds = 0, RecordedUT = 100, Seconds = 200, Orbit = -1 });
            rocket.Parts.Add(new StandingLoopPart { AfterSeconds = 200, RecordedUT = 400, Seconds = 100, Orbit = -1 });
            var lander = new StandingLoopWayShip { RecordingId = "lander" };
            lander.Parts.Add(new StandingLoopPart { AfterSeconds = 200, RecordedUT = 400, Seconds = 150, Orbit = -1 });
            var way = new StandingLoopWay();
            way.Ships.Add(lander);
            way.Ships.Add(rocket);
            var move = new RivalMove { Told = new StandingLoopLaunch { UT = 5000 }, Flies = lander, Way = way };
            Assert.Equal(live, RivalFlight.LaunchUTOf(recorded, move));
            move.Way = null;
            Assert.Null(RivalFlight.LaunchUTOf(recorded, move));
        }

        [Fact]
        public void ARivalThatIsHidden_LeavesTheMap()
        {
            RivalMapPresence map = NewMap(Mission(), Mission(player: "bo"));
            Tick(map, 250);
            Assert.Equal(2, map.Count);
            Called();
            hidden.Add("bo");
            Tick(map, 250);
            Assert.Equal(new[] { "remove 101 not-drawn" }, Called());
            hidden.Clear();
            Tick(map, 250);
            Assert.Equal(new[] { "create rec1 Orbit" }, Called());
        }

        [Fact]
        public void ARivalWhoseFilterIsOff_KeepsItsVesselsAndIsCounted()
        {
            RivalMapPresence map = NewMap(Mission(), Mission("rec2"), Mission("rec3", player: "bo"));
            Tick(map, 250);
            Tick(map, 250);
            Called();
            offMap.Add("ana");
            Tick(map, 250);
            Assert.Empty(Called());
            Assert.Equal(new[] { 2, 1, 0 }, new[] { map.CountOf("ana"), map.CountOf("bo"), map.CountOf("cy") });
            Assert.True(map.IsFilteredOut(new GhostMapVesselOwner("ana", "rec1")));
            Assert.False(map.IsFilteredOut(new GhostMapVesselOwner("bo", "rec3")));
        }

        [Fact]
        public void ManyFlights_AreBuiltOverSomeTicks()
        {
            RivalFlight[] flights = Enumerable.Range(0, 5).Select(i => Mission("rec" + i)).ToArray();
            RivalMapPresence map = NewMap(flights);
            var counts = new List<int>();
            for (int i = 0; i < 4; i++)
            {
                Tick(map, 250);
                counts.Add(map.Count);
            }
            Assert.Equal(new[] { 2, 4, 5, 5 }, counts);
            Assert.Equal(5, vessels.Calls.Count(c => c.StartsWith("create")));
            Assert.Contains(logLines, l => l.Contains("[RivalLane]") && l.Contains("created=2 waiting=3"));
        }

        [Fact]
        public void BetweenTicks_NothingHappens()
        {
            RivalMapPresence map = NewMap(Mission());
            Assert.False(map.Tick(50, 10.0));
            Assert.False(map.Tick(250, 10.2));
            Assert.Equal(0, map.Count);
            Assert.True(map.Tick(250, 10.25), "the Tracking Station lists a new vessel only when told");
            Assert.Equal(1, map.Count);
            Assert.False(map.Tick(250, 10.5));
        }

        [Fact]
        public void ManyNewVessels_AreListedEveryThreeSeconds_AndAtTheEnd()
        {
            RivalMapPresence map = NewMap(Enumerable.Range(0, 30).Select(i => Mission("m" + i)).ToArray());
            var listed = new List<int>();
            for (double real = 10.0; real < 20.0; real += RivalMapPresence.TickSeconds)
                if (map.Tick(250, real))
                    listed.Add(map.Count);
            Assert.Equal(new[] { 2, 26, 30 }, listed);
        }

        [Fact]
        public void AVesselThatCannotBeBuilt_IsTriedOnce()
        {
            vessels.Refuse = true;
            RivalMapPresence map = NewMap(Mission());
            Tick(map, 250);
            Tick(map, 250);
            Assert.Equal(new[] { "create rec1 Orbit" }, Called());
            Assert.Single(logLines, l => l.Contains("map vessel not built player=ana rec=rec1"));
        }

        /// <summary>One flight that throws: the ones after it keep their vessels, and it is tried again after its pause.</summary>
        [Theory]
        [InlineData("create", "create bad Sample", null)]
        [InlineData("style", "create bad Sample", "remove 100 failed")]
        public void AFlightThatThrows_IsPaused_AndTheOthersGoOn(string where, string first, string removal)
        {
            RivalFlight bad = Mission("bad");
            RivalFlight good = Mission("good", "bela");
            RivalMapPresence map = NewMap(bad, good);
            vessels.Throws = where + " bad";
            Tick(map, 110);
            Assert.Equal(new[] { first, "create good Sample" }, Called());
            Assert.NotEqual(0u, map.PidOf(good));
            Assert.Single(logLines, l => l.Contains("[RivalLane] map tick threw player=ana rec=bad") && l.Contains("broken " + where));

            for (double until = clock + RivalMapPresence.PauseSeconds - 2 * RivalMapPresence.TickSeconds; clock <= until;)
                Tick(map, 110);
            Assert.Equal(removal == null ? new string[0] : new[] { removal }, Called());
            Assert.Equal(0u, map.PidOf(bad));
            Assert.Equal(1, map.Count);

            vessels.Throws = null;
            Tick(map, 110);
            Tick(map, 110);
            Assert.Equal(new[] { "create bad Sample" }, Called());
            Assert.Equal(2, map.Count);
        }

        [Fact]
        public void AnOrbitThatThrows_TakesOnlyItsFlightOffTheMap()
        {
            RivalFlight bad = Mission("bad");
            RivalFlight good = Mission("good", "bela");
            RivalMapPresence map = NewMap(bad, good);
            Tick(map, 110);
            Called();
            vessels.Throws = "orbit bad";
            Tick(map, 250);
            Tick(map, 250);
            Assert.Equal(new[] { "orbit bad 200", "orbit good 200", "remove 100 failed" }, Called());
            Assert.Equal(1, map.Count);
        }

        [Fact]
        public void ARemovalThatThrows_LeavesNoOtherVesselBehind()
        {
            RivalFlight bad = Mission("bad");
            RivalMapPresence map = NewMap(bad, Mission("good", "bela"));
            Tick(map, 110);
            Called();
            vessels.Throws = "remove bad";
            map.Dispose();
            Assert.Equal(new[] { "remove 100 disposed", "remove 101 disposed" }, Called());
            Assert.Equal(0, map.Count);
        }

        [Fact]
        public void APoseThatThrows_IsNowhere_AndTheTickTakesItsVesselAway()
        {
            RivalFlight bad = Mission("bad");
            RivalMapPresence map = NewMap(bad, Mission("good", "bela"));
            Tick(map, 110);
            Called();
            GhostMapVessels.FindBodyByNameForTesting = _ => throw new InvalidOperationException("broken body");
            Assert.True(map.TryGetPose(new GhostMapVesselOwner("ana", bad.RecordingId), 110, out ForeignGhostPose pose));
            Assert.Equal(GhostIconPoseKind.BeforeStart, pose.Kind);
            Tick(map, 110);
            Assert.Equal(new[] { "remove 100 failed" }, Called());
            Assert.Single(logLines, l => l.Contains("map pose threw player=ana rec=bad"));
        }

        [Fact]
        public void AVesselSomethingElseDestroyed_IsBuiltAgain()
        {
            RivalFlight flight = Mission();
            RivalMapPresence map = NewMap(flight);
            Tick(map, 250);
            vessels.Live.Clear();
            Called();
            Tick(map, 250);
            Assert.Equal(new[] { "remove 100 gone", "create rec1 Orbit" }, Called());
            Assert.Equal(101u, map.PidOf(flight));
        }

        [Fact]
        public void ThePose_FollowsTheFlight()
        {
            RivalFlight flight = Mission();
            RivalMapPresence map = NewMap(flight);
            Tick(map, 110);
            GhostMapVessels.RegisterForeignForTesting(map.PidOf(flight), "ana", flight.RecordingId);
            ForeignGhostPose Pose(double ut)
            {
                Assert.True(GhostMapVessels.TryGetForeignPose(map.PidOf(flight), ut, out ForeignGhostPose pose));
                return pose;
            }

            Assert.Equal(GhostIconPoseKind.BeforeStart, Pose(50).Kind);
            Assert.Equal(GhostIconPoseKind.Recorded, Pose(110).Kind);
            Assert.Equal(Radius + 5070, Pose(110).BodyRelative.magnitude, 1);
            // Not on the orbit yet: the icon goes ahead of the line.
            Assert.Equal(GhostIconPoseKind.Recorded, Pose(250).Kind);
            Tick(map, 250);
            Assert.Equal(GhostIconPoseKind.Tail, Pose(250).Kind);
            Assert.InRange(Pose(250).BodyRelative.magnitude, 693000, 707000);
            Assert.Equal(GhostIconPoseKind.Recorded, Pose(350).Kind);
            Assert.Equal(GhostIconPoseKind.Recorded, Pose(550).Kind);
            Assert.Equal(GhostIconPoseKind.BeforeStart, Pose(601).Kind);
            hidden.Add("ana");
            Assert.Equal(GhostIconPoseKind.BeforeStart, Pose(250).Kind);
        }

        [Fact]
        public void APlaceThatCannotBeWorkedOut_IsRefused()
        {
            RivalFlight flight = Mission();
            RivalMapPresence map = NewMap(flight);
            CelestialBody massless = TestBodyRegistry.CreateBody("Kerbin", Radius, 0);
            GhostMapVessels.FindBodyByNameForTesting = name => massless;
            Assert.True(map.TryGetPose(new GhostMapVesselOwner("ana", flight.RecordingId), 250, out ForeignGhostPose pose));
            Assert.Equal(GhostIconPoseKind.Refused, pose.Kind);
            Assert.False(map.TryGetPose(new GhostMapVesselOwner("ana", "rec1"), 110, out _));
        }

        [Fact]
        public void Disposed_NothingIsLeft()
        {
            RivalFlight flight = Mission();
            RivalMapPresence map = NewMap(flight);
            Tick(map, 250);
            GhostMapVessels.RegisterForeignForTesting(100, "ana", flight.RecordingId);
            map.Dispose();
            Assert.Empty(vessels.Live);
            Assert.False(GhostMapVessels.TryGetForeignPose(100, 250, out _));
        }

        [Fact]
        public void DisposedAsTheSceneEnds_StocksCameraIsLeftAlone()
        {
            RivalMapPresence map = NewMap(Mission());
            Tick(map, 250);
            Called();
            map.Dispose(sceneEnds: true);
            Assert.Equal(new[] { "remove 100 disposed scene ends" }, Called());
        }

        [Theory]
        [InlineData("Probe", VesselType.Probe)]
        [InlineData("Station", VesselType.Station)]
        [InlineData("EVA", VesselType.EVA)]
        [InlineData("Flag", VesselType.Ship)]
        [InlineData("SpaceObject", VesselType.Ship)]
        [InlineData("Unknown", VesselType.Ship)]
        [InlineData("999", VesselType.Ship)]
        [InlineData("nonsense", VesselType.Ship)]
        public void TheTypeInTheFile_IsACrafts(string text, VesselType expected)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("type", text);
            Assert.Equal(expected, RivalMapPresence.TypeOf(snapshot));
            Assert.Equal(VesselType.Ship, RivalMapPresence.TypeOf(null));
        }

        [Fact]
        public void OnlyAStyledGhostWithAnotherColor_IsColored()
        {
            var style = new PlaybackTrajectoryStyle(new Color(0.2f, 0.4f, 0.6f, 1f), "Ana: ");
            Assert.True(GhostMapVessels.NeedsOrbitColor(new Color(0.71f, 0.71f, 0.71f, 1f), style));
            Assert.False(GhostMapVessels.NeedsOrbitColor(style.Color, style));
            Assert.False(GhostMapVessels.NeedsOrbitColor(Color.grey, null));
        }
    }
}
