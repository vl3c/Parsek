using System;
using System.Collections.Generic;
using System.Reflection;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests.SaveRoundTrip
{
    /// <summary>
    /// Field-level save/load round-trip of what a save keeps of the looped ships that are on their way (the nodes of
    /// <see cref="MissionLoopUnitBuilder.SaveRuns"/>): the kept launches, the launch a route's chain is counted from, the
    /// stations the builds read, the stations the ships left and the ways over to a changed path. That the parts together
    /// put a ship back where it was is asserted by <c>PushedStationTests.ASaveOnTheWay_KeepsTheShipAndTheNextLaunches</c>.
    /// </summary>
    [Collection("Sequential")]
    [SaveRoundTripCovers(typeof(StationLaunchCommitment))]
    [SaveRoundTripCovers(typeof(StationReadings))]
    [SaveRoundTripCovers(typeof(StationsLeft))]
    [SaveRoundTripCovers(typeof(PathCrossOver))]
    public class LoopRunsSaveRoundTripTests : IDisposable
    {
        private readonly LoopWorld world;

        public LoopRunsSaveRoundTripTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static FieldRoundTrip Filler()
        {
            int circles = 0;
            return new FieldRoundTrip(new[]
            {
                TrajectorySidecarSaveRoundTripTests.OrbitSegmentSpec(),
                new FieldSpec(typeof(LadderCircling))
                    .Fill("Laps", () => 5L + circles++)
                    .NotPersisted("the build finds it again from the recording", "Orbit"),
                new FieldSpec(typeof(LadderWait)).Fill("Kind", () => WaitKind.CoastLaps),
                new FieldSpec(typeof(StationLadderBase)).Fill("Set", () => true),
                new FieldSpec(typeof(StationLiveOrbit))
                    .Fill("Found", () => true)
                    .Fill("Elements", () => new OrbitSegment
                    {
                        startUT = 11.5, endUT = 12.5, inclination = 1.25, eccentricity = 0.125, semiMajorAxis = 700001.5,
                        longitudeOfAscendingNode = 33.25, argumentOfPeriapsis = 44.75, meanAnomalyAtEpoch = 0.375, epoch = 10.25, bodyName = "Kerbin",
                    })
                    .NotPersisted("the name is only for messages about the live station", "VesselName")
                    .NotPersisted("a source never answers as recorded; StationsAsFlown marks that after it", "AsRecorded")
                    .Derived("the size of a body is the game's", "BodyGravParameter", "BodyRadius", "BodyHasAtmosphere", "BodyAtmosphereDepth"),
            });
        }

        private static void AssertSame(FieldRoundTrip rt, object written, object read, string what)
        {
            List<string> problems = rt.Diff(written, read, what);
            Assert.True(problems.Count == 0, FieldRoundTrip.Report(what, problems));
        }

        [Fact]
        public void DockedShips_EveryFieldRoundTrips() => FieldRoundTrip.UnderCommaCulture(() =>
        {
            FieldRoundTrip rt = Filler();
            var flights = new List<MoonsArrivalAim.DockedFlight> { rt.Build<MoonsArrivalAim.DockedFlight>(), rt.Build<MoonsArrivalAim.DockedFlight>() };
            foreach (bool? overtaken in new bool?[] { true, false, null })
            {
                flights[0].Overtaken = overtaken;
                var parent = new ConfigNode("RUNS");
                StationLaunchCommitment.WriteDockedShips(parent, flights, 12.5);
                StationLaunchCommitment.DockedShips read = StationLaunchCommitment.ReadDockedShips(parent.GetNode("DOCKED_SHIPS"));
                AssertSame(rt, flights, read.Known, "the docked ships");
                Assert.Equal(12.5, read.RoomSeconds);
            }
        });

        [Fact]
        public void KeptLaunches_EveryFieldRoundTrips() => FieldRoundTrip.UnderCommaCulture(() =>
        {
            FieldRoundTrip rt = Filler();
            var entries = new Dictionary<string, StationLaunchCommitment.Entry>(StringComparer.Ordinal)
            {
                ["a mission"] = rt.Build<StationLaunchCommitment.Entry>(),
                ["a mission\na chain"] = rt.Build<StationLaunchCommitment.Entry>(),
            };
            var parent = new ConfigNode("RUNS");
            StationLaunchCommitment.Save(parent, entries, 0.0);
            AssertSame(rt, entries, StationLaunchCommitment.Load(parent), "the kept launches");
        });

        [Fact]
        public void TheLaunchAChainIsCountedFrom_EveryFieldRoundTrips() => FieldRoundTrip.UnderCommaCulture(() =>
        {
            FieldRoundTrip rt = Filler();
            StationLadderBase from = rt.Build<StationLadderBase>();
            var parent = new ConfigNode("RUN");
            StationLaunchCommitment.SaveBase(parent, from);
            AssertSame(rt, from, StationLaunchCommitment.LoadBase(parent), "the counted launch");
        });

        [Fact]
        public void TheReadStations_EveryFieldRoundTrips() => FieldRoundTrip.UnderCommaCulture(() =>
        {
            FieldRoundTrip rt = Filler();
            world.BuildUT = 1234.5;
            var written = (StationReadings)StationReadings.Noting(world.Bodies);
            written.CountedFrom = rt.Build<StationLadderBase>();
            written.CountedFromIsDeferred = true;
            FieldInfo field = typeof(StationReadings).GetField("read", BindingFlags.Instance | BindingFlags.NonPublic);
            var stations = (Dictionary<(uint pid, string guid), StationLiveOrbit>)field.GetValue(written);
            stations[(7u, "a launch")] = rt.Build<StationLiveOrbit>();
            stations[(8u, "")] = new StationLiveOrbit { ReadUT = 99.5 };
            var node = new ConfigNode("RUN");
            written.SaveInto(node);
            world.BuildUT = 5000.0;
            StationReadings read = ((StationReadings)StationReadings.Noting(world.Bodies)).AskedAgain(node);
            Assert.Equal(1234.5, read.AskedUT);
            Assert.Equal(1234.5, read.NowUT);
            Assert.True(read.CountedFromIsDeferred);
            AssertSame(rt, written.CountedFrom, read.CountedFrom, "the counted launch");
            AssertSame(rt, stations, field.GetValue(read), "the stations");
            // Any other field needs a line above, or a reason here.
            AssertFields(typeof(StationReadings), "bodies", "live", "answersAsSaved", "askedUT", "read", "CountedFrom", "CountedFromIsDeferred");
        });

        [Fact]
        public void TheStationsLeft_EveryFieldRoundTrips() => FieldRoundTrip.UnderCommaCulture(() =>
        {
            FieldRoundTrip rt = Filler();
            OrbitSegment orbit = rt.Build<OrbitSegment>();
            StationsLeft.Note("a ship", 100.5, orbit, new Vector3d(1.5, -2.25, 1028.125));
            StationsLeft.Note("another", 101.5, null);
            var parent = new ConfigNode("RUNS");
            Assert.Equal(2, StationsLeft.SaveInto(parent, 200.0));
            StationsLeft.Forget();
            Assert.Equal(2, StationsLeft.LoadFrom(parent));
            Assert.True(StationsLeft.TryGet("a ship", 100.5, out OrbitSegment? read, out Vector3d? aside) && read.HasValue);
            Assert.True(aside.HasValue);
            AssertSame(rt, new Vector3d(1.5, -2.25, 1028.125), aside.Value, "how far aside it circles from");
            AssertSame(rt, orbit, read.Value, "the orbit left");
            Assert.True(StationsLeft.TryGet("another", 101.5, out read, out aside));
            Assert.Null(aside);
            Assert.Null(read);
        });

        // Its three forms: over the path as it is, on one coast, and after a wait of whole laps.
        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(300.0, 0.0)]
        [InlineData(0.0, 2000.0)]
        public void AWayOver_EveryFieldRoundTrips(double lead, double standsAtUT) => FieldRoundTrip.UnderCommaCulture(() =>
        {
            FieldRoundTrip rt = Filler();
            TrajectoryMath.BoundaryFrame.BodyRotation body = ((IStationGeometrySource)world.Bodies).BodyRotationOf("Kerbin").Value;
            var orbits = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = 1000.0, endUT = 4000.0, semiMajorAxis = 700000.0, eccentricity = 0.001, inclination = 5.0, epoch = 1000.0, bodyName = "Kerbin" },
            };
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                orbits[0], body.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit));
            Vector3d now = orbit.GetPositionAtUT(1200.0 + lead);
            PathCrossOver written = PathCrossOver.TryMake(new PathCrossOver.Ask
            {
                Orbits = orbits, Body = body, FromUT = 1200.0, UntilUT = 2600.0, Now = now, Drawn = now * 1.001,
                LeadSeconds = lead, EndLeadSeconds = lead, StandsAtUT = standsAtUT,
            }, out string reason);
            Assert.True(written != null, reason);
            var node = new ConfigNode("OVER");
            written.SaveInto(node);
            PathCrossOver read = PathCrossOver.TryLoad(node, orbits, body, out reason);
            Assert.True(read != null, reason);
            AssertSame(rt, written, read, "the way over");
        });

        private static void AssertFields(Type type, params string[] known)
        {
            foreach (FieldInfo field in FieldRoundTrip.GetFields(type))
                Assert.Contains(FieldRoundTrip.LogicalName(field), known);
        }
    }
}
