using System;
using System.Collections.Generic;
using Parsek.Display;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// The measured stay ellipse (design-map-lines-by-section.md 3.5, todo
    /// MAP-STAY-ELLIPSE-FROM-MEASURED-ORBIT): a measured orbit lowered to the stored frame with the
    /// body's initial rotation added back to its node (<see cref="MeasuredOrbitStoredFrame.TryToStoredFrameSegment"/>),
    /// and the stay decision drawing it when a stay piece has no stored elements.
    /// </summary>
    [Collection("Sequential")]
    public class MeasuredStayEllipseTests : IDisposable
    {
        private const double Epoch = 4500000.0;
        private const double InitialRotation = 123.4;

        public MeasuredStayEllipseTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static BodyRotation Rotation(string body, double initialRotationDeg)
        {
            RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(body);
            return new BodyRotation
            {
                BodyName = body, Radius = f.Radius, GravParameter = f.GravParameter,
                RotationPeriod = MeasuredOrbitTests.StockRotationPeriods[body],
                InitialRotationDeg = initialRotationDeg, Rotates = true,
            };
        }

        private static OrbitSegment Conic(string body, double peAltKm, double apAltKm, double incDeg,
            double lanDeg, double argPeDeg, double meanAnomalyRad)
        {
            double r = RecordingOptimizer.StockBodyFacts(body).Radius;
            double rp = r + peAltKm * 1000.0, ra = r + apAltKm * 1000.0;
            return new OrbitSegment
            {
                bodyName = body, semiMajorAxis = 0.5 * (rp + ra), eccentricity = (ra - rp) / (ra + rp),
                inclination = incDeg, longitudeOfAscendingNode = lanDeg, argumentOfPeriapsis = argPeDeg,
                meanAnomalyAtEpoch = meanAnomalyRad, epoch = Epoch, startUT = Epoch - 1e6, endUT = Epoch + 1e6,
            };
        }

        // The recorder's view of a stored conic (body-fixed points of a body whose initial
        // rotation is InitialRotation), measured back over 180 s: one pair.
        internal static MeasuredOrbit.Elements Measure(OrbitSegment truth, double initialRotationDeg = InitialRotation)
        {
            BodyRotation rot = Rotation(truth.bodyName, initialRotationDeg);
            List<MeasuredOrbit.Sample> samples = MeasuredOrbitTests.SampleConic(truth, rot, Epoch, 180.0, 5.0);
            Assert.True(MeasuredOrbit.TryMeasureCoast(samples, Epoch - 10, Epoch + 190, null,
                MeasuredOrbitTests.Stock(truth.bodyName), out MeasuredOrbit.CoastMeasurement m));
            Assert.True(m.HasFirst);
            Assert.True(m.First.HasState);
            return m.First;
        }

        private static double AngleDiffDeg(double a, double b)
        {
            double d = (a - b) % 360.0;
            if (d > 180.0) d -= 360.0;
            if (d < -180.0) d += 360.0;
            return Math.Abs(d);
        }

        private static double Mu(string body) => RecordingOptimizer.StockBodyFacts(body).GravParameter;

        public static IEnumerable<object[]> Conics()
        {
            yield return new object[] { "kerbin-80x1500", Conic("Kerbin", 80, 1500, 6.0, 37.0, 21.0, 0.4) };
            yield return new object[] { "kerbin-incl-45", Conic("Kerbin", 100, 300, 45.0, 210.0, 300.0, 2.0) };
            yield return new object[] { "kerbin-polar-90", Conic("Kerbin", 100, 300, 90.0, 5.0, 120.0, 4.0) };
            yield return new object[] { "kerbin-retro-170", Conic("Kerbin", 100, 300, 170.0, 300.0, 80.0, 5.5) };
            yield return new object[] { "mun-low-15", Conic("Mun", 15, 40, 5.0, 100.0, 45.0, 1.0) };
            yield return new object[] { "duna-low-60", Conic("Duna", 60, 90, 12.0, 350.0, 200.0, 0.7) };
            yield return new object[] { "eve-100x400", Conic("Eve", 100, 400, 10.0, 77.0, 10.0, 3.0) };
        }

        // catches (3.5, the cell the design asked for): a stored orbit read back through the
        // measured path that does not land on its own elements: the initial rotation not added
        // back to the node (the ellipse turned about the pole by it), added with the wrong sign,
        // or any element mixed up in the state-to-elements step.
        [Theory]
        [MemberData(nameof(Conics))]
        public void StoredOrbit_ReadThroughTheMeasuredPath_LandsOnItsOwnElements(string name, OrbitSegment truth)
        {
            MeasuredOrbit.Elements m = Measure(truth);
            Assert.True(MeasuredOrbitStoredFrame.TryToStoredFrameSegment(m, truth.bodyName, Mu(truth.bodyName), InitialRotation,
                out OrbitSegment got, out string refusal), name + ": " + refusal);

            Assert.Equal(truth.bodyName, got.bodyName);
            Assert.True(Math.Abs(got.semiMajorAxis - truth.semiMajorAxis) <= 1e-6 * truth.semiMajorAxis,
                name + " sma " + got.semiMajorAxis);
            Assert.True(Math.Abs(got.eccentricity - truth.eccentricity) <= 1e-6, name + " ecc " + got.eccentricity);
            Assert.True(Math.Abs(got.inclination - truth.inclination) <= 1e-5, name + " inc " + got.inclination);
            Assert.True(AngleDiffDeg(got.longitudeOfAscendingNode, truth.longitudeOfAscendingNode) <= 1e-4,
                name + " lan " + got.longitudeOfAscendingNode);
            Assert.True(AngleDiffDeg(got.argumentOfPeriapsis, truth.argumentOfPeriapsis) <= 1e-3,
                name + " argPe " + got.argumentOfPeriapsis);
            Assert.Equal(m.StateUT, got.epoch);
            Assert.Equal(m.StartUT, got.startUT);
            Assert.Equal(m.EndUT, got.endUT);

            // The ellipse itself: the two orbits place the vessel at the same point all the way round.
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(truth, Mu(truth.bodyName), out TwoBodyOrbit a));
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(got, Mu(truth.bodyName), out TwoBodyOrbit b));
            for (int k = 0; k < 8; k++)
            {
                double ut = Epoch + k * a.Period / 8.0;
                Vector3d pa = a.GetPositionAtUT(ut), pb = b.GetPositionAtUT(ut);
                Assert.True((pa - pb).magnitude <= 1e-6 * pa.magnitude,
                    name + " k=" + k + " miss=" + (pa - pb).magnitude);
            }
        }

        // catches (3.5): a node rebase that moves anything but the node, or by another angle.
        [Fact]
        public void NodeRebase_AddsTheInitialRotationToTheNodeOnly()
        {
            OrbitSegment truth = Conic("Kerbin", 100, 300, 45.0, 210.0, 300.0, 2.0);
            MeasuredOrbit.Elements m = Measure(truth);
            double mu = Mu("Kerbin");
            Assert.True(MeasuredOrbitStoredFrame.TryToStoredFrameSegment(m, "Kerbin", mu, 0.0, out OrbitSegment zero, out _));
            Assert.True(MeasuredOrbitStoredFrame.TryToStoredFrameSegment(m, "Kerbin", mu, InitialRotation, out OrbitSegment rebased, out _));
            Assert.True(AngleDiffDeg(rebased.longitudeOfAscendingNode, zero.longitudeOfAscendingNode + InitialRotation) <= 1e-9);
            Assert.Equal(zero.semiMajorAxis, rebased.semiMajorAxis);
            Assert.Equal(zero.eccentricity, rebased.eccentricity);
            Assert.Equal(zero.inclination, rebased.inclination);
            Assert.Equal(zero.argumentOfPeriapsis, rebased.argumentOfPeriapsis);
            Assert.Equal(zero.meanAnomalyAtEpoch, rebased.meanAnomalyAtEpoch);
            Assert.True(rebased.longitudeOfAscendingNode >= 0.0 && rebased.longitudeOfAscendingNode < 360.0);

            // The measurement frame drops the rotation: lowered with none, the node is the true
            // node less the initial rotation.
            Assert.True(AngleDiffDeg(zero.longitudeOfAscendingNode, truth.longitudeOfAscendingNode - InitialRotation) <= 1e-4);
        }

        // catches: a lowering that guesses: no Lambert state (a measurement from before the state
        // was kept, or a default), no initial rotation, no gravity, or an element set the
        // state-to-elements step cannot express, each refused with its own reason.
        [Fact]
        public void Lowering_RefusesWhatItCannotPlace()
        {
            double mu = Mu("Kerbin");
            Assert.False(MeasuredOrbitStoredFrame.TryToStoredFrameSegment(default(MeasuredOrbit.Elements), "Kerbin", mu, 0.0,
                out _, out string r1));
            Assert.Equal(MeasuredOrbitStoredFrame.RefuseNoState, r1);

            MeasuredOrbit.Elements m = Measure(Conic("Kerbin", 100, 300, 45.0, 210.0, 300.0, 2.0));
            Assert.False(MeasuredOrbitStoredFrame.TryToStoredFrameSegment(m, "Kerbin", mu, double.NaN, out _, out string r2));
            Assert.Equal(MeasuredOrbitStoredFrame.RefuseInitialRotationUnknown, r2);
            Assert.False(MeasuredOrbitStoredFrame.TryToStoredFrameSegment(m, "Kerbin", 0.0, 0.0, out _, out string r3));
            Assert.Equal(MeasuredOrbit.RefuseBodyUnknown, r3);

            // A hair above escape speed: the semi-major axis is a difference of nearly equal
            // numbers, so the elements no longer give the state back (the miss is about 1e-4 of
            // the radius, a hundred times the tolerance): refused, never drawn beside the ship.
            double r = 700000.0, v = Math.Sqrt(2.0 * mu / r) * (1.0 + 3e-9);
            var escape = new MeasuredOrbit.Elements
            {
                HasState = true, StateUT = 4500000.0, StartUT = 4500000.0, EndUT = 4500180.0,
                StatePosition = new Vector3d(r, 0.0, 0.0),
                StateVelocity = new Vector3d(v * Math.Sin(0.7), v * Math.Cos(0.7), 0.0),
            };
            Assert.False(MeasuredOrbitStoredFrame.TryToStoredFrameSegment(escape, "Kerbin", mu, InitialRotation,
                out _, out string r4));
            Assert.Equal(MeasuredOrbitStoredFrame.RefuseRoundTrip, r4);
        }

        // catches: an exactly equatorial retrograde ellipse lowered mirrored (its argument of
        // periapsis runs along the motion, stock's Orbit.UpdateFromStateVectors, not along
        // longitude), or its initial rotation turned the wrong way. The truth is the same flight
        // seen in a mirror: a prograde ellipse, propagated and mirrored back. Checked away from
        // the epoch too, which the lowering's own round trip does not do.
        [Fact]
        public void Lowering_EquatorialRetrograde_FliesTheMirroredProgradeOrbit()
        {
            double mu = Mu("Kerbin");
            double r = 700000.0, v = Math.Sqrt(mu / r) * 1.05;
            const double ut = 4500000.0;
            var position = new Vector3d(r * 0.6, r * 0.8, 0.0);
            var velocity = new Vector3d(v * 0.8 + 18.0, -v * 0.6 + 24.0, 0.0);
            var retro = new MeasuredOrbit.Elements
            {
                HasState = true, StateUT = ut, StartUT = ut, EndUT = ut + 180.0,
                StatePosition = position, StateVelocity = velocity,
            };
            Assert.True(MeasuredOrbitStoredFrame.TryToStoredFrameSegment(retro, "Kerbin", mu, InitialRotation,
                out OrbitSegment lowered, out string refusal), refusal);
            Assert.Equal(180.0, lowered.inclination, 9);
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                lowered, mu, out BallisticExtrapolator.TwoBodyOrbit stored));
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(
                new Vector3d(position.x, -position.y, 0.0), new Vector3d(velocity.x, -velocity.y, 0.0), mu, ut,
                out BallisticExtrapolator.TwoBodyOrbit mirrored));

            foreach (double after in new[] { 0.0, 180.0, 1200.0 })
            {
                Vector3d m = mirrored.GetPositionAtUT(ut + after);
                Vector3d expected = MeasuredOrbitStoredFrame.RotateAboutPolarAxis(
                    new Vector3d(m.x, -m.y, m.z), InitialRotation);
                double miss = (stored.GetPositionAtUT(ut + after) - expected).magnitude;
                Assert.True(miss < 1.0, "off by " + miss + " m, " + after + " s after the epoch");
            }
        }

        // catches: the rotation helper turning the wrong way (longitude grows counter-clockwise
        // seen from +z, the sense BoundaryFrame reads).
        [Fact]
        public void RotateAboutPolarAxis_TurnsLongitudeUp()
        {
            Vector3d p = MeasuredOrbitStoredFrame.RotateAboutPolarAxis(new Vector3d(1, 0, 2), 90.0);
            Assert.True(Math.Abs(p.x) < 1e-12 && Math.Abs(p.y - 1) < 1e-12 && p.z == 2);
        }
    }

    /// <summary>The stay decision's measured tier (3.5): a stay piece with no stored elements
    /// draws its measured orbit's full ellipse; refused readings keep the traced line.</summary>
    [Collection("Sequential")]
    public class MeasuredStayDecisionTests : IDisposable
    {
        private const double InitialRotation = 123.4;
        private static readonly Func<string, RecordingOptimizer.BodyFacts> Facts = RecordingOptimizer.StockBodyFacts;
        private static readonly Func<string, double> Rotation = _ => InitialRotation;

        public MeasuredStayDecisionTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        // A Kerbin 100 x 300 km orbit, the group's only orbit facts measured.
        private static readonly OrbitSegment Truth = new OrbitSegment
        {
            bodyName = "Kerbin", semiMajorAxis = 800000.0, eccentricity = 100000.0 / 1600000.0,
            inclination = 45.0, longitudeOfAscendingNode = 210.0, argumentOfPeriapsis = 300.0,
            meanAnomalyAtEpoch = 2.0, epoch = 4500000.0, startUT = 0, endUT = 1e7,
        };

        private static ProfileOrbit MeasuredStart(string body = "Kerbin")
            => MissionPhaseAnalyzer.FromMeasured(MeasuredStayEllipseTests.Measure(Truth), Facts(body), body);

        private static MapLineGroup Stay(ProfileOrbit start)
            => new MapLineGroup
            {
                Index = 2, StartUT = 100, EndUT = 1000, Rule = MapGroupRule.Orbit, Phase = ProfilePhaseKind.Orbit,
                Body = "Kerbin", StartOrbit = start,
                ClosingManeuver = MapLineFixtures.Man(ProfileBurnKind.PlaneChange, 900, 960),
            };

        private static GhostTrajectoryPolylineRenderer.StayStockRead NoVessel()
            => new GhostTrajectoryPolylineRenderer.StayStockRead
            {
                MemberId = "m", Pid = 0u, NoMapVesselEver = true,
                StaySma = double.NaN, StayEcc = double.NaN, LiveSma = double.NaN, LiveEcc = double.NaN,
            };

        private static GhostTrajectoryPolylineRenderer.StayEllipsePlan Plan(ProfileOrbit start,
            GhostTrajectoryPolylineRenderer.StayStockRead read, Func<string, double> rotation)
            => GhostTrajectoryPolylineRenderer.DecideStayEllipse(Stay(start), new List<OrbitSegment>(), 300, read,
                Facts, rotation);

        // catches (3.5): a points-only stay whose measured orbit could be placed still drawn as
        // its traced line, or drawn from elements with the node left in the measurement frame.
        [Fact]
        public void MeasuredStartOrbit_DrawsItsEllipse_WithTheNodeRebased()
        {
            ProfileOrbit start = MeasuredStart();
            Assert.True(start.IsMeasuredOnly);
            Assert.Equal(ProfileOrbitKind.InOrbit, start.Kind);

            var plan = Plan(start, NoVessel(), Rotation);
            Assert.True(plan.Draw);
            Assert.True(plan.HasStayOrbit);
            Assert.True(plan.Measured);
            Assert.Null(plan.MeasuredRefusal);
            Assert.Equal(-1, plan.PieceIndex);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseNoMapVessel, plan.Reason);
            Assert.Equal("Kerbin", plan.StayOrbit.bodyName);
            double lanMiss = Math.Abs(((plan.StayOrbit.longitudeOfAscendingNode - Truth.longitudeOfAscendingNode) % 360.0 + 540.0) % 360.0 - 180.0);
            Assert.True(lanMiss <= 1e-4, "lan " + plan.StayOrbit.longitudeOfAscendingNode);
            Assert.True(Math.Abs(plan.StayOrbit.semiMajorAxis - Truth.semiMajorAxis) <= 1.0);

            // Mirror: a stock line the stay test counted as the full stay: its conic, not the
            // measured one, and not called measured.
            var stay = MapLineFixtures.Conic(100, 400, 700000);
            var read = new GhostTrajectoryPolylineRenderer.StayStockRead
            {
                MemberId = "m", Pid = 77u, StockLineShows = true, StockLinePid = 77u, StayConic = stay,
                StaySma = stay.semiMajorAxis, StayEcc = stay.eccentricity,
                LiveSma = stay.semiMajorAxis, LiveEcc = stay.eccentricity,
            };
            var stock = Plan(start, read, Rotation);
            Assert.False(stock.Draw);
            Assert.False(stock.Measured);
            Assert.Equal(stay.semiMajorAxis, stock.StayOrbit.semiMajorAxis);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseStockLine, stock.Reason);
        }

        // catches (3.5, lane FRM-4's first flight 2026-12-06_1838): a measured stay with no map
        // vessel yet while its ending will get one read as pending, so nothing drew for the whole
        // stay (the Tracking Station makes no map vessel before the terminal orbit). Mirror: a
        // stored stay in the same state stays pending, since its map vessel will show the conic.
        [Fact]
        public void MeasuredStay_PendingMapVessel_StillDraws()
        {
            var pending = NoVessel();
            pending.NoMapVesselEver = false;

            var measured = Plan(MeasuredStart(), pending, Rotation);
            Assert.True(measured.Draw);
            Assert.True(measured.Measured);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseNoMapVessel, measured.Reason);

            // A refused measurement keeps the traced line: no ellipse, pending or not.
            var refused = Plan(MeasuredStart(), pending, null);
            Assert.False(refused.Draw);
            Assert.False(refused.HasStayOrbit);

            var storedSegs = new List<OrbitSegment> { MapLineFixtures.Conic(100, 400, 700000) };
            var stored = GhostTrajectoryPolylineRenderer.DecideStayEllipse(
                Stay(MeasuredStart()), storedSegs, 300, pending, Facts, Rotation);
            Assert.False(stored.Measured);
            Assert.False(stored.Draw);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseMapVesselPending, stored.Reason);
        }

        // catches (3.5): a measured orbit drawn when it cannot be placed or is not a stay, instead
        // of the traced line with the reason logged.
        [Fact]
        public void MeasuredRefusals_KeepTheTracedLine()
        {
            ProfileOrbit start = MeasuredStart();
            AssertRefused(Plan(start, NoVessel(), null), GhostTrajectoryPolylineRenderer.StayMeasuredNoRotation);
            AssertRefused(Plan(start, NoVessel(), _ => double.NaN), MeasuredOrbitStoredFrame.RefuseInitialRotationUnknown);

            // The margin-aware reading leaves the periapsis unknown: not read as in orbit.
            ProfileOrbit unknown = start;
            unknown.Periapsis = ProfilePeriapsis.Unknown;
            AssertRefused(Plan(unknown, NoVessel(), Rotation), GhostTrajectoryPolylineRenderer.StayMeasuredNotInOrbit);

            // A measurement with no Lambert state.
            ProfileOrbit stateless = start;
            stateless.Measured = default(MeasuredOrbit.Elements);
            AssertRefused(Plan(stateless, NoVessel(), Rotation), MeasuredOrbitStoredFrame.RefuseNoState);

            // Another body's orbit is not this group's stay.
            ProfileOrbit mun = start;
            mun.Body = "Mun";
            AssertRefused(Plan(mun, NoVessel(), Rotation), GhostTrajectoryPolylineRenderer.StayMeasuredNotStay);
        }

        private static void AssertRefused(GhostTrajectoryPolylineRenderer.StayEllipsePlan plan, string why)
        {
            Assert.False(plan.Draw);
            Assert.False(plan.HasStayOrbit);
            Assert.False(plan.Measured);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseMeasuredOnly, plan.Reason);
            Assert.Equal(why, plan.MeasuredRefusal);
        }

        // catches (7.1): the drawn line not saying which tier drew, or the refused line dropping
        // the lowering's reason (both culture-invariant).
        [Fact]
        public void StayLines_NameTheTierAndTheRefusal()
        {
            var prior = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                var s = new GhostTrajectoryPolylineRenderer.StayEllipseLogState
                {
                    RecordingId = "r1", GroupIndex = 2, PieceIndex = -1, Measured = true,
                    Reason = GhostTrajectoryPolylineRenderer.StayEllipseTracedStretch,
                };
                Assert.Equal("Stay ellipse drawn: rec=r1 group=2 piece=-1 tier=measured reason=traced-stretch",
                    GhostTrajectoryPolylineRenderer.FormatStayEllipseDrawnLine(s));
                s.Measured = false;
                s.Reason = GhostTrajectoryPolylineRenderer.StayEllipseMeasuredOnly;
                s.MeasuredRefusal = MeasuredOrbitStoredFrame.RefuseNoState;
                Assert.Equal("Stay ellipse refused: rec=r1 group=2 reason=measured-only measured=no-state",
                    GhostTrajectoryPolylineRenderer.FormatStayEllipseRefusedLine(s));
            }
            finally { System.Threading.Thread.CurrentThread.CurrentCulture = prior; }
        }

        // catches: the live reader throwing, or answering, with no live body registry.
        [Fact]
        public void ReadBodyInitialRotationDeg_HeadlessIsNaN()
        {
            Assert.True(double.IsNaN(GhostTrajectoryPolylineRenderer.ReadBodyInitialRotationDeg("Kerbin")));
            Assert.True(double.IsNaN(GhostTrajectoryPolylineRenderer.ReadBodyInitialRotationDeg(null)));
        }
    }
}
