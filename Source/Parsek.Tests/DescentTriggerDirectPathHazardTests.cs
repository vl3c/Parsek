using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// W1 landings PR A (todo REAIM-DIRECT-DESCENT-TRIGGER-EARLY): the descent trigger on the
    /// DIRECT path. The builder's capture shift is the circular Hohmann time minus the recorded
    /// time, but the resolver shifts the capture conics only on the heliocentric parking path
    /// (<see cref="ReaimSegmentAssembler.DepartsFromLaunchBodyCenter"/>), so a direct flight
    /// slower than that estimate engaged a trigger timed off a conic end the drawn conics never
    /// reach: the landing clip (or the docking approach) played before the ship got there, a
    /// little early for a small shift and while still in transit for a large one. The fix leaves
    /// the trigger off where the arrival hold aligns the arrival and fits the cadence, and keeps
    /// today's trigger with one log line everywhere else.
    ///
    /// <para>No committed fixture is a direct landing with a destination parking orbit, so the
    /// shape is built on the committed direct orbit-arrival recordings (the
    /// <see cref="OrbitArrivalTurnFixtureTests.BuildUnit"/> loader, the REAL builder): a target
    /// parking orbit of N whole revolutions and a short deorbit arc appended to the transfer
    /// member, then two later chain pieces of the same vessel starting at the seam, a body-fixed
    /// descent and a stationary surface piece ending Landed, or two Relative pieces anchored to
    /// a live station ending Docked. Eve's recorded transfer is 63,678 s slower than the circular
    /// estimate (the conic end the trigger reads lies after the arrival: a small shift), Eeloo's
    /// 7,577,876 s slower (it lies on the interplanetary leg: a large shift).</para>
    /// </summary>
    [Collection("Sequential")]
    public class DescentTriggerDirectPathHazardTests : IDisposable
    {
        internal const uint StationPid = 777001u;
        internal const double StationPeriodSeconds = 7211.0;
        private const int LastCycle = 20;
        private const double DescentSeconds = 600.0;
        private const double DescentStepSeconds = 10.0;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly List<string> logLines = new List<string>();

        public DescentTriggerDirectPathHazardTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ bodies

        /// <summary>The stock rotating bodies plus one live station orbiting the target.</summary>
        internal sealed class LiveStationBodies : IBodyInfo
        {
            private readonly OrbitArrivalTurnFixtureTests.RotatingStockBodies inner =
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies();
            private readonly uint stationPid;
            private readonly double stationPeriod;
            private readonly string stationBody;

            internal LiveStationBodies(uint pid, double period, string body)
            {
                stationPid = pid; stationPeriod = period; stationBody = body;
            }

            public double RotationPeriod(string b) => inner.RotationPeriod(b);
            public double OrbitPeriod(string b) => inner.OrbitPeriod(b);
            public string ReferenceBodyName(string b) => inner.ReferenceBodyName(b);
            public double SoiRadius(string b) => inner.SoiRadius(b);
            public double OrbitalVelocity(string b) => inner.OrbitalVelocity(b);
            public double GravParameter(string b) => inner.GravParameter(b);
            public double Radius(string b) => inner.Radius(b);
            public bool TryGetVesselOrbit(uint pid, string recordedVesselGuid,
                out double periodSeconds, out string orbitBodyName)
            {
                if (pid == stationPid)
                {
                    periodSeconds = stationPeriod;
                    orbitBodyName = stationBody;
                    return true;
                }
                periodSeconds = double.NaN;
                orbitBodyName = null;
                return false;
            }
        }

        // ------------------------------------------------------------------ the shape

        internal enum Ending { Landing, Dock }

        internal sealed class Shape
        {
            internal OrbitArrivalTurnFixtureTests.LoadedUnit U;
            internal string Target;
            internal double SeamUT, TouchdownUT, ParkPeriod, GeometricShift;
            internal int FirstPieceIndex = -1;
            internal double AlignPeriod => Ending == Ending.Landing
                ? new OrbitArrivalTurnFixtureTests.RotatingStockBodies().RotationPeriod(Target)
                : StationPeriodSeconds;
            internal Ending Ending;
        }

        private static bool HasAtmosphere(string body)
            => body == "Eve" || body == "Duna" || body == "Kerbin" || body == "Laythe" || body == "Jool";

        private static OrbitSegment Conic(string body, double sma, double ecc, double startUT, double endUT)
            => new OrbitSegment
            {
                bodyName = body, semiMajorAxis = sma, eccentricity = ecc, inclination = 0.0,
                longitudeOfAscendingNode = 0.0, argumentOfPeriapsis = 0.0, meanAnomalyAtEpoch = 0.0,
                epoch = startUT, startUT = startUT, endUT = endUT, isPredicted = false,
            };

        private static TrackSection CheckpointSection(OrbitSegment seg)
            => new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                source = TrackSectionSource.Checkpoint,
                startUT = seg.startUT,
                endUT = seg.endUT,
                checkpoints = new List<OrbitSegment> { seg },
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
            };

        private static Recording Piece(Recording tm, int chainIndex, string target)
            => new Recording
            {
                TreeId = tm.TreeId,
                VesselName = tm.VesselName,
                VesselPersistentId = tm.VesselPersistentId,
                RecordedVesselGuid = tm.RecordedVesselGuid,
                ChainId = tm.ChainId,
                ChainIndex = chainIndex,
                ChainBranch = tm.ChainBranch,
                StartBodyName = target,
            };

        private static TrackSection FramesSection(SegmentEnvironment env, ReferenceFrame frame,
            List<TrajectoryPoint> frames, uint anchorPid)
            => new TrackSection
            {
                environment = env,
                referenceFrame = frame,
                source = TrackSectionSource.Active,
                startUT = frames[0].ut,
                endUT = frames[frames.Count - 1].ut,
                frames = frames,
                anchorVesselId = anchorPid,
                sampleRateHz = (float)(1.0 / DescentStepSeconds),
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
            };

        /// <summary>
        /// Appends the destination parking orbit (<paramref name="parkRevs"/> whole revolutions)
        /// and a short deorbit arc to the transfer member, and two later same-vessel chain pieces
        /// starting at the seam (the arc's end): a landing or a station dock.
        /// </summary>
        private static Shape AppendArrival(List<Recording> committed, int tmIndex, string target,
            int parkRevs, Ending ending, IBodyInfo bodies, int lowerOrbitRevs = 0)
        {
            Recording tm = committed[tmIndex];
            double radius = bodies.Radius(target);
            double mu = bodies.GravParameter(target);
            double a = radius * 1.6;
            double tPark = 2.0 * Math.PI * Math.Sqrt(a * a * a / mu);
            double t0 = tm.EndUT + 1.0;

            OrbitSegment park = Conic(target, a, 0.01, t0, t0 + (parkRevs + 0.4) * tPark);
            tm.OrbitSegments.Add(park);
            tm.TrackSections.Add(CheckpointSection(park));
            double deorbitStart = park.endUT;
            if (lowerOrbitRevs > 0)
            {
                // A second, lower parking orbit before the deorbit (a capture orbit, then a lower
                // one): the landing re-timer picks the run before the deorbit, too short to cut,
                // while the capture run is still cut.
                double aLow = a * 0.85;
                double tLow = 2.0 * Math.PI * Math.Sqrt(aLow * aLow * aLow / mu);
                OrbitSegment lower = Conic(target, aLow, 0.01, park.endUT, park.endUT + (lowerOrbitRevs + 0.4) * tLow);
                tm.OrbitSegments.Add(lower);
                tm.TrackSections.Add(CheckpointSection(lower));
                deorbitStart = lower.endUT;
            }
            OrbitSegment deorbit = Conic(target, a * 0.8, 0.2, deorbitStart, deorbitStart + 300.0);
            tm.OrbitSegments.Add(deorbit);
            tm.TrackSections.Add(CheckpointSection(deorbit));
            tm.TerminalStateValue = null;
            tm.TerminalOrbitBody = null;
            if (string.IsNullOrEmpty(tm.ChainId))
            {
                tm.ChainId = "w1a-" + tm.RecordingId;
                tm.ChainIndex = 0;
            }

            double seam = deorbit.endUT;
            TrajectoryPoint template = tm.Points[tm.Points.Count - 1];
            Recording first = Piece(tm, tm.ChainIndex + 1, target);
            Recording second = Piece(tm, tm.ChainIndex + 2, target);
            int n = (int)(DescentSeconds / DescentStepSeconds);
            var firstFrames = new List<TrajectoryPoint>();
            for (int i = 0; i <= n; i++)
            {
                double f = (double)i / n;
                TrajectoryPoint p = template;
                p.ut = seam + i * DescentStepSeconds;
                p.bodyName = target;
                if (ending == Ending.Landing)
                {
                    p.latitude = 5.0 + 1.5 * f;
                    p.longitude = 30.0 + 4.0 * f;
                    p.altitude = 60000.0 * (1.0 - f) * (1.0 - f);
                }
                else
                {
                    // Anchor-local metres: closing on the station along one axis.
                    p.latitude = 0.0;
                    p.longitude = 0.0;
                    p.altitude = 2000.0 * (1.0 - f) + 2.0;
                }
                firstFrames.Add(p);
            }
            TrajectoryPoint last = firstFrames[firstFrames.Count - 1];
            TrajectoryPoint rest = last;
            rest.ut = last.ut + 10.0;
            var secondFrames = new List<TrajectoryPoint> { last, rest };
            if (ending == Ending.Landing)
            {
                first.TrackSections.Add(FramesSection(
                    HasAtmosphere(target) ? SegmentEnvironment.Atmospheric : SegmentEnvironment.Approach,
                    ReferenceFrame.Absolute, firstFrames, 0));
                second.TrackSections.Add(FramesSection(
                    SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute, secondFrames, 0));
                second.TerminalStateValue = TerminalState.Landed;
            }
            else
            {
                first.TrackSections.Add(FramesSection(
                    SegmentEnvironment.ExoBallistic, ReferenceFrame.Relative, firstFrames, StationPid));
                second.TrackSections.Add(FramesSection(
                    SegmentEnvironment.ExoBallistic, ReferenceFrame.Relative, secondFrames, StationPid));
                second.TerminalStateValue = TerminalState.Docked;
            }
            first.Points.AddRange(firstFrames);
            second.Points.AddRange(secondFrames);

            RecordingTree tree = RecordingStore.CommittedTrees.First(t => t.Id == tm.TreeId);
            tree.Recordings[first.RecordingId] = first;
            tree.Recordings[second.RecordingId] = second;
            committed.Add(first);
            committed.Add(second);
            return new Shape
            {
                Target = target,
                SeamUT = seam,
                TouchdownUT = last.ut,
                ParkPeriod = tPark,
                FirstPieceIndex = committed.Count - 2,
                Ending = ending,
            };
        }

        internal static Shape Build(string fixture, int parkRevs, Ending ending, int lowerOrbitRevs = 0,
            Action<List<Recording>, int, Shape> afterArrival = null)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit baseline = OrbitArrivalTurnFixtureTests.BuildUnit(fixture);
            string target = baseline.Plan.TargetBody;
            int tmIndex = baseline.TransferMemberIndex;
            IBodyInfo bodies = ending == Ending.Dock
                ? (IBodyInfo)new LiveStationBodies(StationPid, StationPeriodSeconds, target)
                : new OrbitArrivalTurnFixtureTests.RotatingStockBodies();
            Shape shape = null;
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture,
                committed =>
                {
                    shape = AppendArrival(committed, tmIndex, target, parkRevs, ending, bodies, lowerOrbitRevs);
                    afterArrival?.Invoke(committed, tmIndex, shape);
                },
                bodies);
            shape.U = u;
            shape.GeometricShift = GeometricShift(u.Plan, bodies);
            Assert.Equal(tmIndex, u.TransferMemberIndex);
            Assert.False(u.Plan.DepartedFromHeliocentricPark);
            Assert.Contains(shape.FirstPieceIndex, u.Unit.MemberIndices);
            Assert.Contains(shape.FirstPieceIndex + 1, u.Unit.MemberIndices);
            return shape;
        }

        internal static double GeometricShift(ReaimMissionPlan plan, IBodyInfo bodies)
            => TransferWindowMath.HohmannTransferTimeSeconds(
                    ReaimClassifier.HeliocentricSemiMajorAxis(plan.LaunchBody, plan.CommonAncestor, bodies),
                    ReaimClassifier.HeliocentricSemiMajorAxis(plan.TargetBody, plan.CommonAncestor, bodies),
                    bodies.GravParameter(plan.CommonAncestor))
               - plan.RecordedTransferTofSeconds;

        // ------------------------------------------------------------------ clock reads

        internal static double Mod(double x, double m)
        {
            double r = x % m;
            return r < 0.0 ? r + m : r;
        }

        internal static double WrapHalf(double x, double m)
        {
            double r = Mod(x, m);
            return r > m / 2.0 ? r - m : r;
        }

        /// <summary>The live UT at which the span clock (arrival hold included) reaches
        /// <paramref name="loopUT"/> in cycle <paramref name="cycle"/>.</summary>
        internal static double ClockLiveAt(in GhostPlaybackLogic.LoopUnit unit, long cycle, double loopUT, string at)
        {
            double start = unit.PhaseAnchorUT + cycle * unit.CadenceSeconds + 1.0;
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, start, out _, out long c), at + ": clock");
            Assert.Equal(cycle, c);
            Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, start, loopUT, out double live), at + ": inverse");
            return live;
        }

        /// <summary>The live UT the first descent / approach piece starts playing in cycle
        /// <paramref name="cycle"/>: the trigger when one is engaged (the production timing, on
        /// the direct path with no S4 offset), else the span clock reaching the seam.</summary>
        internal static double DescentStartLive(Shape s, long cycle)
        {
            GhostPlaybackLogic.LoopUnit unit = s.U.Unit;
            if (unit.HasDescentTrigger)
            {
                DescentTrigger.ComputeDescentTiming(
                    cycle, unit.PhaseAnchorUT, unit.CadenceSeconds, unit.SpanStartUT, unit.RecordedDeorbitUT,
                    unit.DestinationBodyRotationPeriodSeconds, unit.CaptureShiftSeconds, unit.LoiterCuts,
                    out _, out _, out double trigger, 0.0);
                return trigger;
            }
            return ClockLiveAt(unit, cycle, s.SeamUT, "seam");
        }

        internal static GhostPlaybackLogic.LoopUnitSet UnitSet(in GhostPlaybackLogic.LoopUnit unit)
        {
            var owner = new Dictionary<int, int>();
            foreach (int m in unit.MemberIndices)
                owner[m] = unit.OwnerIndex;
            return new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { unit.OwnerIndex, unit } }, owner);
        }

        // ------------------------------------------------------------------ the hazard, failing first

        /// <summary>
        /// Red before the fix: the trigger engaged on the geometric shift and the descent played
        /// before the held ship reached the deorbit point (Eve, small shift: on the cycles whose
        /// hold plus the shift passes a planet day; Eeloo, large shift: on every cycle, while the
        /// ship was still between the planets). After the fix the hold times it: the descent
        /// starts exactly when the held clock reaches the seam, on windows 0 to 20.
        /// </summary>
        [Theory]
        [InlineData("eve-orbit-recorded", 3)]
        [InlineData("eve-orbit-recorded", 1)]
        [InlineData("eeloo-orbit-recorded", 3)]
        public void DirectLanding_DescentNeverPlaysBeforeTheHeldShipReachesTheDeorbit(string fixture, int parkRevs)
        {
            Shape s = Build(fixture, parkRevs, Ending.Landing);
            Assert.True(s.GeometricShift < 0.0, fixture + ": slower than the circular estimate");
            var early = new List<string>();
            for (long n = 0; n <= LastCycle; n++)
            {
                double held = ClockLiveAt(s.U.Unit, n, s.SeamUT, fixture);
                double start = DescentStartLive(s, n);
                if (start < held - 1e-3)
                    early.Add(string.Format(IC, "w{0}:{1:F0}s", n, held - start));
            }
            Assert.True(early.Count == 0,
                fixture + ": the descent played before the held ship reached the deorbit on " +
                early.Count + " of 21 windows: " + string.Join(" ", early));
        }

        /// <summary>
        /// The unit-level fact behind it, red before the fix: the direct landing with a hold
        /// that fits leaves the trigger, carries the rotation hold, and stays off the
        /// orbit-arrival turn (a landing turn without its extra wait would land off the spot).
        /// </summary>
        [Theory]
        [InlineData("eve-orbit-recorded", 3)]
        [InlineData("eve-orbit-recorded", 1)]
        [InlineData("eeloo-orbit-recorded", 3)]
        public void DirectLanding_WithAHoldThatFits_LeavesTheTrigger(string fixture, int parkRevs)
        {
            Shape s = Build(fixture, parkRevs, Ending.Landing);
            GhostPlaybackLogic.LoopUnit unit = s.U.Unit;
            Assert.False(unit.HasDescentTrigger, fixture + ": the trigger is the parking path's");
            Assert.True(unit.ArrivalHoldSeconds > 0.0, fixture + ": the rotation hold times the descent");
            Assert.Equal(s.AlignPeriod, unit.ArrivalAlignPeriodSeconds);
            Assert.True(double.IsNaN(unit.ArrivalJointSecondaryPeriodSeconds));
            Assert.False(s.U.Plan.OrbitArrivalTurnEligible, fixture + ": " + s.U.Plan.OrbitArrivalTurnDecline);
            Assert.Equal(OrbitArrivalTurn.ReasonLanding, s.U.Plan.OrbitArrivalTurnDecline);
        }

        /// <summary>
        /// On the spot after the fix: on windows 0 to 20 the touchdown is a whole number of
        /// planet days from the recorded one (residual under 1e-3 s), the descent piece the
        /// Tracking Station / map path draws at that instant is at the recorded touchdown, and the
        /// route delivery clock reads the same loop UT as the drawn piece.
        /// </summary>
        [Theory]
        [InlineData("eve-orbit-recorded", 3)]
        [InlineData("eve-orbit-recorded", 1)]
        [InlineData("eeloo-orbit-recorded", 3)]
        public void DirectLanding_TouchesDownOnTheRecordedSite_AndTheRouteClockAgrees(string fixture, int parkRevs)
        {
            Shape s = Build(fixture, parkRevs, Ending.Landing);
            GhostPlaybackLogic.LoopUnit unit = s.U.Unit;
            GhostPlaybackLogic.LoopUnitSet set = UnitSet(unit);
            double tRot = s.AlignPeriod;
            Recording firstPiece = s.U.Committed[s.FirstPieceIndex];
            for (long n = 0; n <= LastCycle; n++)
            {
                string at = fixture + " w" + n;
                double tdLive = unit.HasDescentTrigger
                    ? DescentStartLive(s, n) + (s.TouchdownUT - s.SeamUT)
                    : ClockLiveAt(unit, n, s.TouchdownUT, at);
                double residual = WrapHalf(tdLive - s.TouchdownUT, tRot);
                Assert.True(Math.Abs(residual) < 1e-3, at + ": touchdown " + residual.ToString("R", IC) + " s off a whole planet day");

                double probe = tdLive - 0.5;
                double drawn = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                    s.FirstPieceIndex, firstPiece.StartUT, firstPiece.EndUT, probe, set, out bool hidden);
                Assert.False(hidden, at + ": the descent piece is drawn before the touchdown");
                Assert.True(Math.Abs(drawn - (s.TouchdownUT - 0.5)) < 1e-2, at + ": drawn " + drawn.ToString("R", IC));

                Assert.True(Parsek.Logistics.RouteLoopClock.TryGetRouteLoopState(
                    unit, probe, out double routeLoopUT, out long routeCycle, out _), at + ": route clock");
                Assert.Equal(n, routeCycle);
                Assert.True(Math.Abs(routeLoopUT - drawn) < 1e-6,
                    at + ": route " + routeLoopUT.ToString("R", IC) + " vs drawn " + drawn.ToString("R", IC));
            }
        }

        // ------------------------------------------------------------------ station docks (review F1)

        /// <summary>
        /// A direct dock whose parking orbit is one revolution keeps its loiter whole, so the
        /// plain station hold applies and fits: red before the fix (the trigger engaged on the
        /// geometric shift and the approach played before the held ship arrived), after it the
        /// approach starts when the held clock reaches the seam, at the recorded station phase.
        /// </summary>
        [Fact]
        public void DirectDock_OneRevPark_TakesTheStationHold()
        {
            Shape s = Build("eve-orbit-recorded", 1, Ending.Dock);
            GhostPlaybackLogic.LoopUnit unit = s.U.Unit;
            Assert.False(unit.HasDescentTrigger, "the station hold times the approach");
            Assert.True(unit.ArrivalHoldSeconds > 0.0);
            Assert.Equal(StationPeriodSeconds, unit.ArrivalAlignPeriodSeconds);
            for (long n = 0; n <= LastCycle; n++)
            {
                double held = ClockLiveAt(unit, n, s.SeamUT, "w" + n);
                Assert.True(Math.Abs(DescentStartLive(s, n) - held) < 1e-3, "w" + n);
                double residual = WrapHalf(held - s.SeamUT, StationPeriodSeconds);
                Assert.True(Math.Abs(residual) < 1e-3, "w" + n + ": station phase off by " + residual.ToString("R", IC) + " s");
            }
        }

        // A direct dock after a 2+ revolution parking orbit (review F1) takes the station hold
        // with its loiter whole since PR A2: ArrivalHoldEveryLandingTests.

        /// <summary>The committed direct dock (interbody-route-recorded, Duna Supply 1 to the
        /// Duna depot after a 5-revolution parking orbit) with its station live. Before PR A2 the
        /// loiter cut left it with no station hold and today's early trigger (review F1); since A2
        /// it takes the station hold with its parking orbit whole and leaves the trigger, so the
        /// approach plays after the arrival at the recorded station phase.</summary>
        [Fact]
        public void InterbodyRoute_CommittedDirectDock_TakesTheStationHold()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionLoopUnitBuilder.SuppressLogging = false;
            const string fixture = "interbody-route-recorded";
            const string treeId = "3daf0cff159d413794c626137cd81002";
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            var committed = RecordingStore.CommittedRecordings.ToList();
            var bodies = new LiveStationBodies(1413036399u, 5400.0, "Duna");
            var mission = new Mission("m-" + treeId, treeId, fixture)
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0,
            };
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                mission, trees, committed, 30.0, bodies, TransitedBodyRotationMode.Loose, false,
                out GhostPlaybackLogic.LoopUnit unit));
            string log = string.Join("\n", logLines.Where(l => l.Contains("Reaim")));
            Assert.True(unit.IsReaim);
            Assert.False(unit.ReaimPlan.Value.DepartedFromHeliocentricPark);
            Assert.False(unit.HasDescentTrigger, log);
            Assert.Equal(5400.0, unit.ArrivalAlignPeriodSeconds);
            Assert.True(unit.ArrivalHoldSeconds > 0.0);
            Assert.Contains(logLines, l => l.Contains("whole-loiter hold keeps the destination loiter whole")
                && l.Contains("shape=dock"));
            Assert.Contains(logLines, l => l.Contains("descent trigger left path=direct reason=hold")
                && l.Contains("shape=dock") && l.Contains("hold=station"));
        }

        // ------------------------------------------------------------------ fences

        /// <summary>The parking path is untouched: duna-park-recorded engages with the geometric
        /// shift, the one the resolver applies there.</summary>
        [Fact]
        public void DunaPark_ParkingPath_EngagesWithTheGeometricShift()
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit("duna-park-recorded");
            Assert.True(u.Plan.DepartedFromHeliocentricPark);
            Assert.True(u.Unit.HasDescentTrigger);
            Assert.Equal(GeometricShift(u.Plan, new OrbitArrivalTurnFixtureTests.RotatingStockBodies()),
                u.Unit.CaptureShiftSeconds);
            Assert.Equal(-2860032.782129392, u.Unit.CaptureShiftSeconds, 6);
        }

        /// <summary>The applied shift on the direct path is the resolver's, read through the
        /// same path predicate: a direct transfer departs from the launch body's centre, which
        /// never carries the park-end synthesis that shifts the capture conics.</summary>
        [Fact]
        public void TheShiftReadsTheResolversPathPredicate()
        {
            Assert.True(ReaimSegmentAssembler.DepartsFromLaunchBodyCenter(false));
            Assert.False(ReaimSegmentAssembler.DepartsFromLaunchBodyCenter(true));
            Assert.Equal(ReaimSegmentAssembler.DepartureAnchorMode.LaunchCenter,
                ReaimSegmentAssembler.DecideDepartureAnchor(false, 0.0, 1.0, 1.0, 1.0).Mode);

            string root = FixtureCorpus.RepoRoot();
            string builder = MissionLoopUnitBuilderSourceFiles.ReadStripped();
            string assembler = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(
                Path.Combine(root, "Source", "Parsek", "Reaim", "ReaimSegmentAssembler.cs")));
            Assert.Contains("ReaimSegmentAssembler.DepartsFromLaunchBodyCenter(\n", builder.Replace("\r\n", "\n"));
            Assert.Contains("if (DepartsFromLaunchBodyCenter(departedFromHeliocentricPark))", assembler);
            Assert.Contains("DescentTrigger.DecideDirectPathTrigger(", builder);
        }

        // ------------------------------------------------------------------ the pure fence

        private static ArrivalHoldPlanner.ArrivalHoldResult Hold(double seconds, double period,
            bool station = false, bool joint = false, bool config = false)
        {
            ArrivalHoldPlanner.ArrivalHoldResult h = ArrivalHoldPlanner.ArrivalHoldResult.None;
            h.HoldSeconds = seconds;
            h.AlignPeriodSeconds = period;
            h.HoldAtUT = 1000.0;
            h.Applied = true;
            h.IsStationHold = station;
            h.IsJointHold = joint;
            h.IsConfigHold = config;
            return h;
        }

        private static DescentTrigger.DirectPathTriggerFence Fence(bool direct, bool engages,
            ArrivalHoldPlanner.ArrivalHoldResult hold, bool landing, bool dock,
            double compressedSpan = 1.0e6, double launchPeriod = 21549.425183, double cadence = 2.0e6)
            => DescentTrigger.DecideDirectPathTrigger(direct, engages, hold, landing, dock,
                compressedSpan, launchPeriod, cadence);

        [Fact]
        public void Fence_ParkingPath_AndNotEngaged()
        {
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.ParkingPath,
                Fence(false, true, Hold(100.0, 65517.859), true, false));
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.NotEngaged,
                Fence(true, false, Hold(100.0, 65517.859), true, false));
            Assert.True(DescentTrigger.KeepsGeometricShift(DescentTrigger.DirectPathTriggerFence.ParkingPath));
            Assert.True(DescentTrigger.KeepsGeometricShift(DescentTrigger.DirectPathTriggerFence.NotEngaged));
            Assert.False(DescentTrigger.KeepsGeometricShift(DescentTrigger.DirectPathTriggerFence.LeaveForHold));
        }

        [Fact]
        public void Fence_LeavesOnlyForTheHoldThisArrivalNeeds()
        {
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.LeaveForHold,
                Fence(true, true, Hold(100.0, 65517.859), true, false));
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.LeaveForHold,
                Fence(true, true, Hold(100.0, 7211.0, station: true), false, true));
            // A dock and a landing after it, with a wait that suits both or the station alone.
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.LeaveForHold,
                Fence(true, true, Hold(100.0, 7211.0, station: true, joint: true), true, true));
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.LeaveForHold,
                Fence(true, true, Hold(100.0, 7211.0, station: true), true, true));
            // An orbit on the way to one of the planet's moons: nothing comes down there.
            ArrivalHoldPlanner.ArrivalHoldResult toAMoon = Hold(100.0, 388587.0, config: true);
            toAMoon.ConfigMoonCount = 1;
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.LeaveForHold, Fence(true, true, toAMoon, false, false));
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.KeepNoHold, Fence(true, true, toAMoon, true, false));
            // The wrong kind, a joint or moon configuration hold, no hold, a zero hold, an orbit-only arrival.
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.KeepNoHold,
                Fence(true, true, Hold(100.0, 7211.0, station: true), true, false));
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.KeepNoHold,
                Fence(true, true, Hold(100.0, 65517.859), false, true));
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.KeepNoHold,
                Fence(true, true, Hold(100.0, 7211.0, station: true, joint: true), true, false));
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.KeepNoHold,
                Fence(true, true, Hold(100.0, 65517.859, config: true), true, false));
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.KeepNoHold,
                Fence(true, true, ArrivalHoldPlanner.ArrivalHoldResult.None, true, false));
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.KeepNoHold,
                Fence(true, true, Hold(0.0, 65517.859), true, false));
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.KeepNoHold,
                Fence(true, true, Hold(100.0, double.NaN), true, false));
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.KeepNoHold,
                Fence(true, true, Hold(100.0, 65517.859), false, false));
        }

        [Fact]
        public void Fence_NeedsRoomForAWholeAlignPeriodAndTheLaunchBorrow()
        {
            double tRot = 65517.859, tLaunch = 21549.425183, span = 1.0e6;
            double fits = span + tRot + tLaunch;
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.LeaveForHold,
                Fence(true, true, Hold(100.0, tRot), true, false, span, tLaunch, fits));
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.KeepNoRoom,
                Fence(true, true, Hold(100.0, tRot), true, false, span, tLaunch, fits - 1e-3));
            // No launch hold engaged: no borrow to reserve.
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.LeaveForHold,
                Fence(true, true, Hold(100.0, tRot), true, false, span, double.NaN, span + tRot));
            Assert.Equal(DescentTrigger.DirectPathTriggerFence.KeepNoRoom,
                Fence(true, true, Hold(100.0, tRot), true, false, double.NaN, double.NaN, fits));
        }

        [Fact]
        public void DescribeArrivalHoldKind_NamesEveryKind()
        {
            Assert.Equal("none", DescentTrigger.DescribeArrivalHoldKind(ArrivalHoldPlanner.ArrivalHoldResult.None));
            Assert.Equal("rotation", DescentTrigger.DescribeArrivalHoldKind(Hold(1.0, 2.0)));
            Assert.Equal("station", DescentTrigger.DescribeArrivalHoldKind(Hold(1.0, 2.0, station: true)));
            Assert.Equal("joint", DescentTrigger.DescribeArrivalHoldKind(Hold(1.0, 2.0, station: true, joint: true)));
            Assert.Equal("config", DescentTrigger.DescribeArrivalHoldKind(Hold(1.0, 2.0, config: true)));
        }

        /// <summary>The builder says once per build why a direct trigger was left.</summary>
        [Fact]
        public void LeftTrigger_LogsOneLineWithBothShifts()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionLoopUnitBuilder.SuppressLogging = false;
            Shape s = Build("eve-orbit-recorded", 3, Ending.Landing);
            string left = logLines.Find(l => l.Contains("[ReaimDescent]")
                && l.Contains("descent trigger left path=direct reason=hold"));
            Assert.NotNull(left);
            Assert.Contains("shape=landing", left);
            Assert.Contains("hold=rotation", left);
            Assert.Contains("appliedShift=0s", left);
            var m = System.Text.RegularExpressions.Regex.Match(left, @"geomShift=(-?[0-9.E+-]+)s ");
            Assert.True(m.Success, left);
            double logged = double.Parse(m.Groups[1].Value, IC);
            Assert.True(Math.Abs(logged - s.GeometricShift) < 1e-6, left);
            Assert.True(logged < 0.0, left);
            Assert.Contains(logLines, l => l.Contains("descent trigger NOT engaged")
                && l.Contains("foundRun=True") && l.Contains("appliedShift=0"));
        }
    }
}
