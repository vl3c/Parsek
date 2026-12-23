using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using MarginReading = Parsek.MeasuredOrbit.MarginReading;

namespace Parsek.Tests
{
    /// <summary>
    /// The measured orbit tier wired into the phase analyzer (design-mission-profile.md 4.8.1,
    /// step 3 of 4.8.6): each rule that reads a measured orbit, just inside and just outside its
    /// margin; a coast with stored elements is never handed to the solver; every refusal the
    /// solver can give reaches the analyzer's counters; predicted spans and points never feed
    /// a measurement or its revolutions.
    /// </summary>
    [Collection("Sequential")]
    public class MissionPhaseMeasuredTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public MissionPhaseMeasuredTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionStructureBuilder.SuppressLogging = true;
            MissionCompositionBuilder.SuppressLogging = true;
            MissionStructureListBuilder.SuppressLogging = true;
            DockEventGraph.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            MissionStructureBuilder.SuppressLogging = false;
            MissionCompositionBuilder.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
            DockEventGraph.SuppressLogging = false;
        }

        private static RecordingOptimizer.BodyFacts Kerbin => RecordingOptimizer.StockBodyFacts("Kerbin");
        private static RecordingOptimizer.BodyFacts Mun => RecordingOptimizer.StockBodyFacts("Mun");

        // Just past a margin edge: far enough that rounding never decides the cell.
        private const double Nudge = 50.0;

        // ------------------------------------------------------------------ synthetic flights

        private static BodyRotation Rotation(string body)
        {
            RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(body);
            return new BodyRotation
            {
                BodyName = body, Radius = f.Radius, GravParameter = f.GravParameter,
                RotationPeriod = MeasuredOrbitTests.StockRotationPeriods[body], InitialRotationDeg = 57.3, Rotates = true,
            };
        }

        private static OrbitSegment Conic(string body, double peAlt, double apAlt, double epoch, double incDeg = 3.0,
            double meanAnomaly = 0.0)
        {
            double r = RecordingOptimizer.StockBodyFacts(body).Radius;
            double rp = r + peAlt, ra = r + apAlt;
            return new OrbitSegment
            {
                bodyName = body, semiMajorAxis = 0.5 * (rp + ra), eccentricity = (ra - rp) / (ra + rp),
                inclination = incDeg, longitudeOfAscendingNode = 40.0, argumentOfPeriapsis = 25.0,
                meanAnomalyAtEpoch = meanAnomaly, epoch = epoch, startUT = epoch - 1e7, endUT = epoch + 1e7,
            };
        }

        // The recorder's body-fixed points of a conic every `step` seconds over [t0, t1].
        private static List<TrajectoryPoint> Sampled(OrbitSegment seg, double t0, double t1, double step = 10.0)
            => MeasuredOrbitTests.SampleConic(seg, Rotation(seg.bodyName), t0, t1 - t0, step)
                .Select(s => Point(s.UT, s.LatDeg, s.LonDeg, s.AltM, seg.bodyName)).ToList();

        private static TrajectoryPoint Point(double ut, double lat, double lon, double alt, string body = "Kerbin")
            => new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = body,
                rotation = UnityEngine.Quaternion.identity,
            };

        private static List<TrajectoryPoint> Path(double t0, double t1, double step, Func<double, TrajectoryPoint> at)
        {
            var points = new List<TrajectoryPoint>();
            for (double t = t0; t <= t1 + 1e-9; t += step) points.Add(at(t));
            return points;
        }

        private static PhasePlan Analyze(Func<string, RecordingOptimizer.BodyFacts> facts, params Recording[] pieces)
        {
            var input = new VesselLineInput
            {
                LineId = pieces[0].RecordingId,
                LaunchBodyName = "Kerbin",
                BodyFacts = facts ?? RecordingOptimizer.StockBodyFacts,
            };
            input.Pieces.AddRange(pieces);
            PhasePlan plan = MissionPhaseAnalyzer.Analyze(input);
            Assert.True(MissionPhaseAnalyzer.PhasesTile(plan, out string why), why);
            return plan;
        }

        private static PhasePlan Analyze(params Recording[] pieces) => Analyze(null, pieces);

        private static List<ProfileEvent> Burns(PhasePlan plan)
            => MissionProfileBuilder.AllEvents(plan.Phases).Where(e => e.Kind == ProfileEventKind.Burn).ToList();

        private static string Kinds(PhasePlan plan) => string.Join(",", plan.Phases.Select(p => p.Kind.ToString()));

        // A Kerbin orbit raised by one burn: two physics coasts with no checkpoint, so both are
        // measured. 100 x 120 km, then 100 x 300 km.
        private static ProfilePiece Raise(string id, bool withCheckpoints = false)
        {
            OrbitSegment low = Conic("Kerbin", 100000, 120000, 0), high = Conic("Kerbin", 100000, 300000, 320);
            var p = new ProfilePiece(id)
                .Points(SegmentEnvironment.ExoBallistic, Sampled(low, 0, 300));
            if (withCheckpoints) p.Cp(300, 300.5, "Kerbin", low.semiMajorAxis, low.eccentricity);
            p.Sec(SegmentEnvironment.ExoPropulsive, withCheckpoints ? 300.5 : 300, 320, alt0: 100000, alt1: 100000)
                .Engine(withCheckpoints ? 300.5 : 300, 320)
                .Points(SegmentEnvironment.ExoBallistic, Sampled(high, 320, 620));
            if (withCheckpoints) p.Cp(620, 900, "Kerbin", high.semiMajorAxis, high.eccentricity);
            return p;
        }

        // ------------------------------------------------------------------ the measured tier

        // catches: a coast with flown points and no checkpoint left to the held altitude or the
        // structural tier (MeasureCoast not called, or its result not read by CoastOrbit).
        [Fact]
        public void PhysicsCoasts_NoCheckpoint_AreMeasuredInOrbit()
        {
            PhasePlan plan = Analyze(Raise("raise").Ends(TerminalState.Orbiting).Build());
            Assert.Equal(2, plan.MeasureAttempts);
            Assert.Equal(2, plan.Measured);
            Assert.Empty(plan.MeasureRefusals);
            ProfileEvent burn = Burns(plan).Single();
            Assert.Equal(ProfileEvidenceTier.Measured, burn.Before.Tier);
            Assert.Equal(ProfileEvidenceTier.Measured, burn.After.Tier);
            Assert.Equal(ProfileOrbitKind.InOrbit, burn.Before.Kind);
            Assert.Equal(ProfileOrbitKind.InOrbit, burn.After.Kind);
            Assert.True(burn.Before.IsMeasuredOnly);
            Assert.False(burn.Before.HasElements);
            Assert.InRange(burn.Before.PeriapsisAltitude, 98000, 102000);
            Assert.InRange(burn.After.ApoapsisAltitude, 298000, 302000);
            Assert.Equal(ProfileBurnKind.OrbitChange, burn.BurnKind);
        }

        // catches: a coast with stored elements handed to the solver as well (the measured
        // tier must run only when the stored tier found nothing; the counter is the spy).
        [Fact]
        public void StoredCoasts_AreNeverMeasured()
        {
            PhasePlan plan = Analyze(Raise("stored", withCheckpoints: true).Ends(TerminalState.Orbiting).Build());
            Assert.Equal(0, plan.MeasureAttempts);
            Assert.Equal(0, plan.Measured);
            ProfileEvent burn = Burns(plan).Single();
            Assert.Equal(ProfileEvidenceTier.Stored, burn.Before.Tier);
            Assert.Equal(ProfileEvidenceTier.Stored, burn.After.Tier);
            Assert.False(burn.Before.HasMeasured);
        }

        // catches: a Relative section read through its anchor-local frames (metres along the
        // anchor's axes, not lat / lon / alt) instead of its body-fixed shadow.
        [Fact]
        public void RelativeSection_IsMeasuredFromItsBodyFixedShadow()
        {
            OrbitSegment low = Conic("Kerbin", 100000, 120000, 0);
            List<TrajectoryPoint> shadow = Sampled(low, 0, 300);
            List<TrajectoryPoint> local = shadow.Select(p => Point(p.ut, 12.0, -40.0, 3.0)).ToList();
            Recording r = new ProfilePiece("rel")
                .Points(SegmentEnvironment.ExoBallistic, shadow, ReferenceFrame.Relative, anchorLocal: local)
                .Ends(TerminalState.Orbiting).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal(1, plan.Measured);
            ProfileOrbit o = plan.Phases.Single().FirstOrbit;
            Assert.Equal(ProfileEvidenceTier.Measured, o.Tier);
            Assert.InRange(o.PeriapsisAltitude, 98000, 102000);
        }

        // catches: predicted points fed to the solve (design 4.8.1: flown physics points only),
        // which here would pull the last pair onto a different orbit.
        [Fact]
        public void PredictedSectionPoints_NeverFeedTheMeasurement()
        {
            OrbitSegment other = Conic("Kerbin", 400000, 900000, 620);
            PhasePlan flown = Analyze(Raise("pf").Ends(TerminalState.Orbiting).Build());
            PhasePlan withPredicted = Analyze(Raise("pf")
                .Points(SegmentEnvironment.ExoBallistic, Sampled(other, 620, 900), source: TrackSectionSource.Predicted)
                .Ends(TerminalState.Orbiting).Build());
            Assert.False(double.IsNaN(withPredicted.PredictedFromUT));
            double a0 = Burns(flown).Single().After.Measured.SemiMajorAxis;
            double a1 = Burns(withPredicted).Single().After.Measured.SemiMajorAxis;
            // The predicted span moves the coast's end, so the last flown point is now usable;
            // a predicted point in the pair would move the axis by about 30 %.
            Assert.InRange(Math.Abs(a1 - a0), 0, 10);
        }

        // ------------------------------------------------------------------ FromMeasured margins

        private static MeasuredOrbit.Elements Elements(double peRadius, double apRadius, bool closed = true)
            => new MeasuredOrbit.Elements
            {
                PeriapsisRadius = peRadius,
                ApoapsisRadius = closed ? apRadius : double.PositiveInfinity,
                SemiMajorAxis = closed ? 0.5 * (peRadius + apRadius) : -1e7,
                Closed = closed,
                InclinationDeg = 1.0,
            };

        // The measured radius at which CompareRadius first reads Above / Below a threshold
        // (the 1 % margin; every threshold here is over 200 km, so the 2 km floor is not it).
        private static double AboveEdge(double threshold) => threshold / (1 - MeasuredOrbit.MarginFraction);
        private static double BelowEdge(double threshold) => threshold / (1 + MeasuredOrbit.MarginFraction);

        // catches: the periapsis read exactly against the atmosphere top (the margin dropped at
        // the floor comparison), and a periapsis inside the margin given a kind at all.
        [Fact]
        public void FromMeasured_PeriapsisAgainstTheFloor_ClearOnlyPastTheMargin()
        {
            double floor = Kerbin.Radius + Kerbin.AtmosphereDepth;
            ProfileOrbit clear = MissionPhaseAnalyzer.FromMeasured(Elements(AboveEdge(floor) + Nudge, 900000), Kerbin, "Kerbin");
            Assert.Equal(ProfilePeriapsis.Clear, clear.Periapsis);
            Assert.Equal(ProfileOrbitKind.InOrbit, clear.Kind);

            // Above the floor by 6 km: exact elements would read clear, the margin says unknown.
            ProfileOrbit inside = MissionPhaseAnalyzer.FromMeasured(Elements(AboveEdge(floor) - Nudge, 900000), Kerbin, "Kerbin");
            Assert.True(AboveEdge(floor) - Nudge > floor);
            Assert.Equal(ProfilePeriapsis.Unknown, inside.Periapsis);
            Assert.Equal(ProfileOrbitKind.Unknown, inside.Kind);
            Assert.Equal(ProfileEvidenceTier.Measured, inside.Tier);

            ProfileOrbit insideBelow = MissionPhaseAnalyzer.FromMeasured(Elements(BelowEdge(floor) + Nudge, 900000), Kerbin, "Kerbin");
            Assert.True(BelowEdge(floor) + Nudge < floor);
            Assert.Equal(ProfilePeriapsis.Unknown, insideBelow.Periapsis);

            ProfileOrbit inAir = MissionPhaseAnalyzer.FromMeasured(Elements(BelowEdge(floor) - Nudge, 900000), Kerbin, "Kerbin");
            Assert.Equal(ProfilePeriapsis.InAir, inAir.Periapsis);
            Assert.Equal(ProfileOrbitKind.Falling, inAir.Kind);
        }

        // catches: the periapsis read exactly against the surface.
        [Fact]
        public void FromMeasured_PeriapsisAgainstTheSurface_SubSurfaceOnlyPastTheMargin()
        {
            double r = Kerbin.Radius;
            ProfileOrbit sub = MissionPhaseAnalyzer.FromMeasured(Elements(BelowEdge(r) - Nudge, 900000), Kerbin, "Kerbin");
            Assert.Equal(ProfilePeriapsis.SubSurface, sub.Periapsis);
            Assert.Equal(ProfileOrbitKind.Falling, sub.Kind);

            // Inside the surface margin on an air body: under the floor either way, so falling
            // with the depth unknown (step 3 review item 1), never a definite in-air reading.
            ProfileOrbit inside = MissionPhaseAnalyzer.FromMeasured(Elements(BelowEdge(r) + Nudge, 900000), Kerbin, "Kerbin");
            Assert.True(BelowEdge(r) + Nudge < r);
            Assert.Equal(ProfilePeriapsis.UnderFloor, inside.Periapsis);
            Assert.Equal(ProfileOrbitKind.Falling, inside.Kind);

            ProfileOrbit insideAbove = MissionPhaseAnalyzer.FromMeasured(Elements(AboveEdge(r) - Nudge, 900000), Kerbin, "Kerbin");
            Assert.True(AboveEdge(r) - Nudge > r);
            Assert.Equal(ProfilePeriapsis.UnderFloor, insideAbove.Periapsis);

            ProfileOrbit inAir = MissionPhaseAnalyzer.FromMeasured(Elements(AboveEdge(r) + Nudge, 900000), Kerbin, "Kerbin");
            Assert.Equal(ProfilePeriapsis.InAir, inAir.Periapsis);
        }

        // catches (todo PROFILE-STEP3-REVIEW-LEFTOVERS item 1): a measured periapsis inside the
        // surface margin on a body with air read Unknown although both readings it lies between
        // (under the surface, in the air) are a fall. It reads UnderFloor: the kind is Falling,
        // and no rule that reads an in-air periapsis (the aerobraking pass, the periapsis
        // lowering, the dip that opens an orbit) takes it. On an airless body the surface is
        // the floor, so inside its margin the periapsis stays unknown (clear or under).
        [Fact]
        public void FromMeasured_PeriapsisInsideTheSurfaceMargin_AirBodyFallingDepthUnknown_AirlessUnknown()
        {
            double r = Kerbin.Radius;
            ProfileOrbit kerbin = MissionPhaseAnalyzer.FromMeasured(Elements(r + 1000, 800000), Kerbin, "Kerbin");
            Assert.Equal(ProfilePeriapsis.UnderFloor, kerbin.Periapsis);
            Assert.Equal(ProfileOrbitEnergy.Bound, kerbin.Energy);
            Assert.Equal(ProfileOrbitKind.Falling, kerbin.Kind);
            Assert.NotEqual(ProfilePeriapsis.InAir, kerbin.Periapsis);

            ProfileOrbit mun = MissionPhaseAnalyzer.FromMeasured(Elements(Mun.Radius + 1000, 300000), Mun, "Mun");
            Assert.Equal(ProfilePeriapsis.Unknown, mun.Periapsis);
            Assert.Equal(ProfileOrbitKind.Unknown, mun.Kind);
        }

        // Measured elements from a periapsis radius and a semi-major axis (negative when open).
        private static MeasuredOrbit.Elements ElementsA(double peRadius, double sma)
        {
            bool closed = sma > 0;
            return new MeasuredOrbit.Elements
            {
                PeriapsisRadius = peRadius,
                ApoapsisRadius = closed ? 2 * sma - peRadius : double.PositiveInfinity,
                SemiMajorAxis = sma,
                Eccentricity = 1 - peRadius / sma,
                Closed = closed,
                InclinationDeg = 1.0,
            };
        }

        // catches (todo PROFILE-STEP3-REVIEW-LEFTOVERS item 2): a measured orbit read open or
        // closed by the sign of 1 / a alone. Near a parabola that sign is noise: the 2 km radius
        // floor moves 1 / a by 2 * 2000 / rp^2 (vis-viva at the periapsis), and a solve inside
        // that band read Escaping (open) or Bound (closed) on the noise. Inside the band the
        // energy is Escaping only when even the closed end of the band puts the apoapsis past
        // the SOI, else unknown; outside the band the sign stands.
        [Fact]
        public void FromMeasured_NearParabolic_EnergyFromTheBandNotTheSign()
        {
            var sun = RecordingOptimizer.StockBodyFacts("Sun");
            double rp = 13.6e9;
            double band = 2 * MeasuredOrbit.MarginFloorMeters / (rp * rp);
            Assert.InRange(1e-17, 0, band);

            Assert.Equal(ProfileOrbitEnergy.Unknown, MissionPhaseAnalyzer.FromMeasured(ElementsA(rp, -1e17), sun, "Sun").Energy);
            Assert.Equal(ProfileOrbitEnergy.Unknown, MissionPhaseAnalyzer.FromMeasured(ElementsA(rp, 1e17), sun, "Sun").Energy);
            Assert.Equal(ProfileOrbitEnergy.Escaping, MissionPhaseAnalyzer.FromMeasured(ElementsA(rp, -1e15), sun, "Sun").Energy);
            Assert.Equal(ProfileOrbitEnergy.Bound, MissionPhaseAnalyzer.FromMeasured(ElementsA(rp, 1e12), sun, "Sun").Energy);

            // A finite SOI: inside the band the closed end still reaches far past Kerbin's SOI,
            // so the near-parabolic solve stays Escaping either side of the sign.
            double krp = Kerbin.Radius + 100000;
            Assert.InRange(1e-9, 0, 2 * MeasuredOrbit.MarginFloorMeters / (krp * krp));
            Assert.Equal(ProfileOrbitEnergy.Escaping, MissionPhaseAnalyzer.FromMeasured(ElementsA(krp, -1e9), Kerbin, "Kerbin").Energy);
            Assert.Equal(ProfileOrbitEnergy.Escaping, MissionPhaseAnalyzer.FromMeasured(ElementsA(krp, 1e9), Kerbin, "Kerbin").Energy);
        }

        // A stored low Kerbin orbit, one burn, then a coast measured from its points near the
        // apoapsis of a 100 km x 1 km orbit (the low point inside the surface margin), and the
        // recording stops in space.
        private static Recording MeasuredDeorbitStopsInSpace(string id)
        {
            OrbitSegment fall = Conic("Kerbin", 1000, 100000, 20, meanAnomaly: Math.PI - 0.54);
            return new ProfilePiece(id)
                .Cp(-400, 0, "Kerbin", 700000, 0.001)
                .Sec(SegmentEnvironment.ExoPropulsive, 0, 20, alt0: 100000, alt1: 100000).Engine(0, 20)
                .Points(SegmentEnvironment.ExoBallistic, Sampled(fall, 20, 320, 10.0))
                .Ends(TerminalState.SubOrbital).Build();
        }

        // catches (step 3 review item 1, whole line): a deorbit read from the flight path came
        // out as a plain Burn because the measured low point inside the surface margin left the
        // orbit after it unknown. It is the deorbit, and the Deorbit phase opens at its start.
        [Fact]
        public void MeasuredFallWithTheLowPointInsideTheSurfaceMargin_IsTheDeorbit()
        {
            PhasePlan plan = Analyze(MeasuredDeorbitStopsInSpace("mfall"));
            Assert.Equal(1, plan.Measured);
            ProfileEvent burn = Burns(plan).Single();
            Assert.True(burn.BurnKind == ProfileBurnKind.Deorbit, MissionPhaseAnalyzerTests.Trace(plan));
            Assert.Equal(ProfilePeriapsis.UnderFloor, burn.After.Periapsis);
            Assert.Equal("Orbit,Deorbit", Kinds(plan));
            Assert.Empty(MissionProfileBuilder.AllEvents(plan.Phases).Where(e => e.BurnKind == ProfileBurnKind.PeriapsisLowering));
        }

        // catches: the apoapsis read exactly against the SOI radius, and an open measured
        // orbit not read as escaping.
        [Fact]
        public void FromMeasured_ApoapsisAgainstTheSoi_BoundOrEscapingOnlyPastTheMargin()
        {
            double soi = Kerbin.SoiRadius, pe = 800000;
            Assert.Equal(ProfileOrbitEnergy.Bound,
                MissionPhaseAnalyzer.FromMeasured(Elements(pe, BelowEdge(soi) - Nudge), Kerbin, "Kerbin").Energy);
            ProfileOrbit insideBelow = MissionPhaseAnalyzer.FromMeasured(Elements(pe, BelowEdge(soi) + Nudge), Kerbin, "Kerbin");
            Assert.True(BelowEdge(soi) + Nudge < soi);
            Assert.Equal(ProfileOrbitEnergy.Unknown, insideBelow.Energy);
            Assert.Equal(ProfileOrbitKind.Unknown, insideBelow.Kind);
            ProfileOrbit insideAbove = MissionPhaseAnalyzer.FromMeasured(Elements(pe, AboveEdge(soi) - Nudge), Kerbin, "Kerbin");
            Assert.True(AboveEdge(soi) - Nudge > soi);
            Assert.Equal(ProfileOrbitEnergy.Unknown, insideAbove.Energy);
            ProfileOrbit escaping = MissionPhaseAnalyzer.FromMeasured(Elements(pe, AboveEdge(soi) + Nudge), Kerbin, "Kerbin");
            Assert.Equal(ProfileOrbitEnergy.Escaping, escaping.Energy);
            Assert.Equal(ProfileOrbitKind.Leaving, escaping.Kind);
            ProfileOrbit open = MissionPhaseAnalyzer.FromMeasured(Elements(pe, 0, closed: false), Kerbin, "Kerbin");
            Assert.Equal(ProfileOrbitEnergy.Escaping, open.Energy);
        }

        // catches: a measured periapsis inside its margin given a kind by the energy alone (an
        // escaping measured orbit whose periapsis may be under the surface read as leaving).
        [Fact]
        public void FromMeasured_EscapingWithPeriapsisInsideTheMargin_KindUnknown()
        {
            double r = Kerbin.Radius, floor = Kerbin.Radius + Kerbin.AtmosphereDepth;
            ProfileOrbit inside = MissionPhaseAnalyzer.FromMeasured(Elements(AboveEdge(floor) - Nudge, 0, closed: false), Kerbin, "Kerbin");
            Assert.Equal(ProfileOrbitEnergy.Escaping, inside.Energy);
            Assert.Equal(ProfilePeriapsis.Unknown, inside.Periapsis);
            Assert.Equal(ProfileOrbitKind.Unknown, inside.Kind);
            ProfileOrbit clear = MissionPhaseAnalyzer.FromMeasured(Elements(AboveEdge(floor) + Nudge, 0, closed: false), Kerbin, "Kerbin");
            Assert.Equal(ProfilePeriapsis.Clear, clear.Periapsis);
            Assert.Equal(ProfileOrbitKind.Leaving, clear.Kind);
        }

        // ------------------------------------------------------------------ revolutions

        private static double Period(double a) => 2 * Math.PI * Math.Sqrt(a * a * a / Kerbin.GravParameter);

        // catches: a measured coast's revolutions counted on its own period (the margin
        // dropped): between 0.75 of the exact period and 0.75 of the longest period the margin
        // allows, the coast did not go around.
        [Fact]
        public void MeasuredRevolutions_CountTheLongestPeriodTheMarginAllows()
        {
            double a = 700000;
            MeasuredOrbit.Elements m = Elements(a, a);
            m.SemiMajorAxis = a;
            double exact = Period(a), longest = Period(a * (1 + MeasuredOrbit.MarginFraction));
            double between = 0.5 * (0.75 * exact + 0.75 * longest);
            Assert.True(between / exact >= MissionPhaseAnalyzer.WentAroundRevolutions);
            Assert.True(MissionPhaseAnalyzer.MeasuredRevolutions(m, Kerbin, "Kerbin", between)
                < MissionPhaseAnalyzer.WentAroundRevolutions);
            Assert.True(MissionPhaseAnalyzer.MeasuredRevolutions(m, Kerbin, "Kerbin", 0.75 * longest + 1)
                >= MissionPhaseAnalyzer.WentAroundRevolutions);
        }

        // catches: revolutions counted on a measured orbit whose bound or clear reading is
        // inside the margin.
        [Fact]
        public void MeasuredRevolutions_PeriapsisInsideTheMargin_CountNone()
        {
            double floor = Kerbin.Radius + Kerbin.AtmosphereDepth;
            MeasuredOrbit.Elements inside = Elements(AboveEdge(floor) - Nudge, 720000);
            Assert.Equal(0, MissionPhaseAnalyzer.MeasuredRevolutions(inside, Kerbin, "Kerbin", 10000));
            MeasuredOrbit.Elements clear = Elements(AboveEdge(floor) + Nudge, 720000);
            Assert.True(MissionPhaseAnalyzer.MeasuredRevolutions(clear, Kerbin, "Kerbin", 10000) > 4);
        }

        // A stored low Kerbin orbit, one burn, a circular measured coast at 100 km flown for
        // `flown` seconds (then `predicted` seconds of it predicted), and the ground: rule (iv)
        // makes the coast falling, and the burn the deorbit, unless the coast went around.
        private static Recording BurnCoastGround(string id, double flown, double predicted = 0)
        {
            OrbitSegment lko = Conic("Kerbin", 100000, 100000, 20, meanAnomaly: 0.3);
            double end = 20 + flown + predicted;
            var p = new ProfilePiece(id)
                .Cp(-400, 0, "Kerbin", 700000, 0.001)
                .Sec(SegmentEnvironment.ExoPropulsive, 0, 20, alt0: 100000, alt1: 100000).Engine(0, 20)
                .Points(SegmentEnvironment.ExoBallistic, Sampled(lko, 20, 20 + flown, 20.0));
            if (predicted > 0)
                return p.Points(SegmentEnvironment.ExoBallistic, Sampled(lko, 20 + flown, end, 60.0),
                        source: TrackSectionSource.Predicted)
                    .Points(SegmentEnvironment.Atmospheric, Path(end, end + 300, 30, t => Point(t, 0, 0, 70000 - (t - end) * 200)),
                        source: TrackSectionSource.Predicted)
                    .Ends(TerminalState.Destroyed).Build();
            return p.Sec(SegmentEnvironment.Atmospheric, end, end + 300, alt0: 70000, alt1: 100)
                .Sec(SegmentEnvironment.SurfaceStationary, end + 300, end + 360)
                .Ends(TerminalState.Landed).Build();
        }

        private static ProfileBurnKind BurnKind(PhasePlan plan) => Burns(plan).Single().BurnKind;

        // catches: WentAround on a measured coast read with the exact period: between 0.75 of
        // the exact period and 0.75 of the longest the margin allows the coast did not go
        // around, so the ground beats its periapsis and the burn before it is the deorbit.
        [Fact]
        public void WentAround_MeasuredCoast_JustInsideAndOutsideTheMargin()
        {
            double a = Kerbin.Radius + 100000;
            double exact = Period(a), longest = Period(a * (1 + MeasuredOrbit.MarginFraction));
            double inside = 0.5 * (0.75 * exact + 0.75 * longest), outside = 0.75 * longest + 10;
            Assert.True(inside / exact >= MissionPhaseAnalyzer.WentAroundRevolutions);
            PhasePlan pInside = Analyze(BurnCoastGround("in", inside));
            PhasePlan pOutside = Analyze(BurnCoastGround("out", outside));
            Assert.Equal(1, pInside.Measured);
            Assert.Equal(1, pOutside.Measured);
            Assert.Equal(ProfileBurnKind.Deorbit, BurnKind(pInside));
            Assert.NotEqual(ProfileBurnKind.Deorbit, BurnKind(pOutside));
        }

        // catches: a merged flown-and-predicted coast counting its predicted span in the
        // measured revolutions (todo PROFILE-STEP2-REVIEW-LEFTOVERS item 2: not made worse):
        // half a revolution flown and three predicted did not go around; three flown did.
        [Fact]
        public void MeasuredRevolutions_CountFlownTimeOnly()
        {
            double p = Period(Kerbin.Radius + 100000);
            PhasePlan longTail = Analyze(BurnCoastGround("long", 0.5 * p, 3 * p));
            PhasePlan longFlown = Analyze(BurnCoastGround("flown", 3 * p, 120));
            Assert.False(double.IsNaN(longTail.PredictedFromUT));
            Assert.Equal(1, longTail.Measured);
            Assert.Equal(1, longFlown.Measured);
            Assert.Equal(ProfileBurnKind.Deorbit, BurnKind(longTail));
            Assert.NotEqual(ProfileBurnKind.Deorbit, BurnKind(longFlown));
        }

        // BurnCoastGround with the coast's own orbit STORED (an on-rails checkpoint over the
        // flown span) or HELD (a flown section at one altitude, no usable measured pair), then
        // `predicted` seconds of predicted coast and a predicted entry, Destroyed.
        private static Recording StoredOrHeldCoastThenPredicted(string id, bool stored, double flown, double predicted)
        {
            double end = 20 + flown + predicted;
            var p = new ProfilePiece(id)
                .Cp(-400, 0, "Kerbin", 700000, 0.001)
                .Sec(SegmentEnvironment.ExoPropulsive, 0, 20, alt0: 100000, alt1: 100000).Engine(0, 20);
            p = stored
                ? p.Cp(20, 20 + flown, "Kerbin", 700000, 0.001)
                : p.Sec(SegmentEnvironment.ExoBallistic, 20, 20 + flown, alt0: 100000, alt1: 100000);
            return p.Points(SegmentEnvironment.ExoBallistic, Path(20 + flown, end, 60, t => Point(t, 0, 0, 100000)),
                    source: TrackSectionSource.Predicted)
                .Points(SegmentEnvironment.Atmospheric, Path(end, end + 300, 30, t => Point(t, 0, 0, 70000 - (t - end) * 200)),
                    source: TrackSectionSource.Predicted)
                .Ends(TerminalState.Destroyed).Build();
        }

        // catches (todo PROFILE-STEP2-REVIEW-LEFTOVERS item 2): a coast whose orbit is stored or
        // held counting its predicted span in Revolutions (4.8.3 (ii) and (iv)): half a
        // revolution flown and three predicted did not go around, so the ground beats the
        // periapsis and the burn is the deorbit; three flown did go around.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void StoredAndHeldRevolutions_CountFlownTimeOnly(bool stored)
        {
            double p = Period(700000);
            PhasePlan longTail = Analyze(StoredOrHeldCoastThenPredicted("tail" + stored, stored, 0.5 * p, 3 * p));
            PhasePlan longFlown = Analyze(StoredOrHeldCoastThenPredicted("flown" + stored, stored, 3 * p, 120));
            Assert.False(double.IsNaN(longTail.PredictedFromUT));
            Assert.Equal(0, longTail.Measured);
            Assert.True(BurnKind(longTail) == ProfileBurnKind.Deorbit, MissionPhaseAnalyzerTests.Trace(longTail));
            Assert.NotEqual(ProfileBurnKind.Deorbit, BurnKind(longFlown));
        }

        // ------------------------------------------------------------------ correction ratios

        // catches: the correction test (4.8.3 (i)) reading a measured semi-major axis exactly:
        // the ratio must stay within 25 % at every corner of the measured values moved 1 %.
        [Fact]
        public void SmaWithinCorrection_MeasuredSide_HoldsOnlyAtEveryCorner()
        {
            double limit = RecordingOptimizer.BurnCorrectionRelSma, f = MeasuredOrbit.MarginFraction;
            const double a0 = 1.0e6, d = 1e-4;
            bool Within(bool m0, double k, bool m1) => MissionPhaseAnalyzer.SmaWithinCorrection(a0, m0, a0 * k, m1);
            // Measured after: 1.01 k - 1 <= 25 %.
            double after = (1 + limit) / (1 + f);
            Assert.True(Within(false, after - d, true));
            Assert.False(Within(false, after + d, true));
            Assert.True(Within(false, after + d, false));
            // Measured before: (k - 0.99) / 0.99 <= 25 %.
            double before = (1 + limit) * (1 - f);
            Assert.True(Within(true, before - d, false));
            Assert.False(Within(true, before + d, false));
            Assert.True(Within(false, before + d, false));
            // Both measured.
            double both = (1 + limit) * (1 - f) / (1 + f);
            Assert.True(Within(true, both - d, true));
            Assert.False(Within(true, both + d, true));
        }

        // catches: the stay candidate test (a semi-major axis change over 25 %) reading a
        // measured value exactly: the change must hold at every corner.
        [Fact]
        public void SmaChangeBeyondCorrection_MeasuredSide_HoldsOnlyAtEveryCorner()
        {
            double limit = RecordingOptimizer.BurnCorrectionRelSma, f = MeasuredOrbit.MarginFraction;
            double a0 = 1.0e6;
            double edge = (1 + f) * (1 + limit);
            Assert.True(MissionPhaseAnalyzer.SmaChangeBeyondCorrection(a0, true, a0 * (edge + 1e-4), false));
            Assert.False(MissionPhaseAnalyzer.SmaChangeBeyondCorrection(a0, true, a0 * (edge - 1e-4), false));
            Assert.True(MissionPhaseAnalyzer.SmaChangeBeyondCorrection(a0, false, a0 * (edge - 1e-4), false));
            double edgeAfter = (1 + limit) / (1 - f);
            Assert.True(MissionPhaseAnalyzer.SmaChangeBeyondCorrection(a0, false, a0 * (edgeAfter + 1e-4), true));
            Assert.False(MissionPhaseAnalyzer.SmaChangeBeyondCorrection(a0, false, a0 * (edgeAfter - 1e-4), true));
            // Different signs are a change whatever the margin.
            Assert.True(MissionPhaseAnalyzer.SmaChangeBeyondCorrection(a0, true, -a0, true));
        }

        // ------------------------------------------------------------------ reach

        // catches: the band test of the departure walk (Reaches) reading a measured apoapsis
        // or periapsis exactly against the Mun's band.
        [Fact]
        public void ReachesMeasured_ChildBand_OnlyPastTheMargin()
        {
            double ecc = double.IsNaN(Mun.OrbitEcc) ? 0 : Mun.OrbitEcc;
            double apEdge = Mun.OrbitSma * (1 - ecc) - Mun.SoiRadius;
            double peEdge = Mun.OrbitSma * (1 + ecc) + Mun.SoiRadius;
            bool Reach(double pe, double ap)
                => MissionPhaseAnalyzer.ReachesMeasured(Kerbin, "Kerbin", Elements(pe, ap), "Mun", Mun);
            Assert.True(Reach(700000, AboveEdge(apEdge) + Nudge));
            Assert.False(Reach(700000, AboveEdge(apEdge) - Nudge));
            Assert.True(AboveEdge(apEdge) - Nudge > apEdge);
            Assert.True(Reach(BelowEdge(peEdge) - Nudge, 20000000));
            Assert.False(Reach(BelowEdge(peEdge) + Nudge, 20000000));
            Assert.True(BelowEdge(peEdge) + Nudge < peEdge);
        }

        // catches: the parent reach (escape) read exactly against 0.9 of the SOI radius.
        [Fact]
        public void ReachesMeasured_Parent_OnlyPastTheMargin()
        {
            double edge = MissionPhaseAnalyzer.ExitReachSoiFraction * Mun.SoiRadius;
            bool Reach(MeasuredOrbit.Elements m)
                => MissionPhaseAnalyzer.ReachesMeasured(Mun, "Mun", m, "Kerbin", Kerbin);
            Assert.True(Reach(Elements(300000, AboveEdge(edge) + Nudge)));
            Assert.False(Reach(Elements(300000, AboveEdge(edge) - Nudge)));
            Assert.True(AboveEdge(edge) - Nudge > edge);
            Assert.True(Reach(Elements(300000, 0, closed: false)));
        }

        // A stored low Kerbin orbit, the transfer burn, a measured coast on the way out with its
        // apoapsis radius at `apRadius`, a trim, a measured coast 200 km higher, and the Mun's
        // SOI: the departure walk (4.8.3 (i)) reads the two measured coasts.
        private static Recording MeasuredTrim(string id, double apRadius)
        {
            double r = Kerbin.Radius;
            OrbitSegment outbound = Conic("Kerbin", 100000, apRadius - r, 1025);
            OrbitSegment trimmed = Conic("Kerbin", 100000, apRadius - r + 200000, 1330);
            return new ProfilePiece(id).Cp(0, 1000, "Kerbin", 680000, 0.005)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1025, alt0: 100000, alt1: 100000).Engine(999, 1024)
                .Points(SegmentEnvironment.ExoBallistic, Sampled(outbound, 1025, 1325))
                .Sec(SegmentEnvironment.ExoPropulsive, 1325, 1330, alt0: 100000, alt1: 100000).Engine(1324, 1329)
                .Points(SegmentEnvironment.ExoBallistic, Sampled(trimmed, 1330, 1630))
                .Cp(1630, 5000, "Mun", -500000, 1.7)
                .Ends(TerminalState.Orbiting, "Mun", -500000, 1.7, 5000).Build();
        }

        private static string BurnKinds(PhasePlan plan) => string.Join(",", Burns(plan).Select(b => b.BurnKind.ToString()));

        // catches: the departure walk not reading a measured coast (Reaches or the correction
        // test given stored elements only), and the reach read exactly: past the margin the
        // trim is stepped over and the transfer burn opens the Transfer; with the apoapsis
        // inside the margin (exact elements would reach the Mun) the walk stops at the trim.
        [Fact]
        public void DepartureWalk_MeasuredCoasts_ReachOnlyPastTheMargin()
        {
            double ecc = double.IsNaN(Mun.OrbitEcc) ? 0 : Mun.OrbitEcc;
            double apEdge = Mun.OrbitSma * (1 - ecc) - Mun.SoiRadius;
            PhasePlan outside = Analyze(MeasuredTrim("out", AboveEdge(apEdge) + 100000));
            Assert.Equal(2, outside.Measured);
            Assert.True(BurnKinds(outside) == "Transfer,Correction", MissionPhaseAnalyzerTests.Trace(outside));
            Assert.Equal(999, outside.Phases.Single(p => p.Kind == ProfilePhaseKind.Transfer).StartUT, 3);

            double inside = 0.5 * (apEdge + AboveEdge(apEdge));
            PhasePlan pInside = Analyze(MeasuredTrim("in", inside));
            Assert.Equal(2, pInside.Measured);
            Assert.True(BurnKinds(pInside) == "OrbitChange,Transfer", MissionPhaseAnalyzerTests.Trace(pInside));
        }

        // A return from the Mun: a stored escape from the Mun, a stored return ellipse in
        // Kerbin's SOI, the braking burn at its periapsis and a low Kerbin orbit after it,
        // measured from its points (`stored`: the same orbit as a checkpoint).
        private static Recording ReturnCapture(string id, bool stored)
        {
            OrbitSegment low = Conic("Kerbin", 100000, 370000, 30030);
            ProfilePiece p = new ProfilePiece(id).StartsOn("Mun").Cp(0, 1000, "Mun", 250000, 0.01)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1020, "Mun", 50000, 50000).Engine(999, 1019)
                .Cp(1020, 3000, "Mun", -1000000, 1.5)
                .Cp(3000, 30000, "Kerbin", 6500000, 0.85)
                .Sec(SegmentEnvironment.ExoPropulsive, 30000, 30030, alt0: 370000, alt1: 370000).Engine(29999, 30029);
            p = stored
                ? p.Cp(30030, 30330, "Kerbin", low.semiMajorAxis, low.eccentricity)
                : p.Points(SegmentEnvironment.ExoBallistic, Sampled(low, 30030, 30330));
            return p.Ends(TerminalState.Orbiting).Build();
        }

        // catches: the stay candidate test of an arrival by SOI exit (4.8.3 (ii)) not reading a
        // measured orbit after the braking burn: the stay then starts at the SOI exit and the
        // braking burn is an orbit change, where with the orbit stored it is the capture and the
        // Return ends at its end.
        [Fact]
        public void ArrivalStay_MeasuredOrbitAfterTheBrakingBurn_IsTheCapture()
        {
            PhasePlan measured = Analyze(ReturnCapture("measured", false));
            PhasePlan stored = Analyze(ReturnCapture("stored", true));
            Assert.Equal(1, measured.Measured);
            Assert.Equal(0, stored.MeasureAttempts);
            Assert.True(BurnKinds(stored) == "Return,Capture", MissionPhaseAnalyzerTests.Trace(stored));
            Assert.True(BurnKinds(measured) == "Return,Capture", MissionPhaseAnalyzerTests.Trace(measured));
            Assert.Equal(MissionPhaseAnalyzer.RuleArrivalCapture, Burns(measured)[1].Rule);
            Assert.True(Kinds(measured) == Kinds(stored), Kinds(measured) + " vs " + Kinds(stored));
            Assert.Equal(30029, measured.Phases[1].EndUT, 3);
        }

        private const double RdvDockUT = 5300;

        // A stored low orbit, a burn into a measured waiting orbit with its apoapsis radius at
        // `waitApRadius`, the burn up to the station, the arrival burn and the dock at 5300 with
        // a station holding a stored 900 km orbit.
        private static PhasePlan MeasuredWaitDock(string id, double waitApRadius)
        {
            OrbitSegment wait = Conic("Kerbin", 90000, waitApRadius - Kerbin.Radius, 1010);
            Recording chaser = new ProfilePiece(id).Cp(0, 1000, "Kerbin", 680000, 0.005)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010, alt0: 90000, alt1: 90000).Engine(999, 1009)
                .Points(SegmentEnvironment.ExoBallistic, Sampled(wait, 1010, 3000))
                .Sec(SegmentEnvironment.ExoPropulsive, 3000, 3010, alt0: 90000, alt1: 90000).Engine(2999, 3009)
                .Cp(3010, 5000, "Kerbin", 795000, 0.13)
                .Sec(SegmentEnvironment.ExoPropulsive, 5000, 5010, alt0: 298000, alt1: 298000).Engine(4999, 5009)
                .Cp(5010, RdvDockUT, "Kerbin", 899000, 0.001)
                .Ends(TerminalState.Docked).Build();
            Recording station = new ProfilePiece("station", "Station").Cp(0, RdvDockUT, "Kerbin", 900000, 0.001)
                .Ends(TerminalState.Docked).Build();
            var dock = new ProfileAnchorInput
            {
                Kind = ProfileEventKind.Docking, UT = RdvDockUT, RefName = "Station", OwnShipAbsorbed = true,
                PartnerPieces = new List<Recording> { station },
            };
            return MissionPhaseAnalyzerTests.Analyze(new List<ProfileAnchorInput> { dock }, chaser);
        }

        // catches: the Rendezvous walk reading a measured coast with the exact reach margin, or
        // taking an inside-the-margin reading as a reach: below the station's widened band the
        // walk stops at the burn up; inside the margin it falls back to the first rule
        // (`fallback-unknown-coast`); past it the walk steps over the waiting orbit.
        [Fact]
        public void RendezvousWalk_MeasuredCoast_ThreeValued()
        {
            double apEdge = 900000 * (1 - 0.001) - MissionPhaseAnalyzer.RendezvousReachFraction * 900000;
            double Opener(PhasePlan plan) => plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Rendezvous).StartUT;

            PhasePlan below = MeasuredWaitDock("below", BelowEdge(apEdge) - 50000);
            Assert.True(below.Measured == 1, MissionPhaseAnalyzerTests.Trace(below));
            Assert.Equal(2999, Opener(below), 3);
            Assert.Contains(":walk:", below.RendezvousReads.Single());

            PhasePlan inside = MeasuredWaitDock("inside", apEdge + 3000);
            Assert.True(AboveEdge(apEdge) > apEdge + 3000);
            Assert.Equal(999, Opener(inside), 3);
            Assert.Contains("fallback-unknown-coast", inside.RendezvousReads.Single());

            PhasePlan outside = MeasuredWaitDock("outside", AboveEdge(apEdge) + 5000);
            Assert.Equal(999, Opener(outside), 3);
            Assert.Contains(":walk:", outside.RendezvousReads.Single());
        }

        // catches: the rendezvous reach (the opener walk) reading a measured coast exactly
        // against the partner's widened band, or an inside-the-margin reading taken as reach.
        [Fact]
        public void MeasuredReach_PartnerBand_ThreeValued()
        {
            var partner = new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = 700000, eccentricity = 0 };
            double widen = MissionPhaseAnalyzer.RendezvousReachFraction * 700000;
            double apEdge = 700000 - widen, peEdge = 700000 + widen;
            MarginReading Reach(double pe, double ap)
                => MissionPhaseAnalyzer.MeasuredReach(Elements(pe, ap), partner, Kerbin);
            Assert.Equal(MarginReading.Above, Reach(BelowEdge(peEdge) - Nudge, AboveEdge(apEdge) + Nudge));
            Assert.Equal(MarginReading.Unknown, Reach(BelowEdge(peEdge) - Nudge, AboveEdge(apEdge) - Nudge));
            Assert.Equal(MarginReading.Unknown, Reach(BelowEdge(peEdge) + Nudge, AboveEdge(apEdge) + Nudge));
            Assert.Equal(MarginReading.Below, Reach(BelowEdge(apEdge) - 2 * Nudge, BelowEdge(apEdge) - Nudge));
            Assert.Equal(MarginReading.Below, Reach(AboveEdge(peEdge) + Nudge, AboveEdge(peEdge) + 2 * Nudge));
        }

        // ------------------------------------------------------------------ atmosphere passes

        // An arrival on a stored escaping conic, one pass, and a measured coast out of it.
        private static Recording Aerocapture(string id, double exitPeAlt, double exitApAlt)
        {
            OrbitSegment exit = Conic("Kerbin", exitPeAlt, exitApAlt, 1300, meanAnomaly: 0.15);
            return new ProfilePiece(id)
                .Cp(0, 1000, "Kerbin", -3000000, 1.2)
                .Sec(SegmentEnvironment.Atmospheric, 1000, 1300, alt0: 70000, alt1: 70000)
                .Points(SegmentEnvironment.ExoBallistic, Sampled(exit, 1300, 1600))
                .Ends(TerminalState.Orbiting).Build();
        }

        // catches: the pass table's exit test admitting only stored evidence (a measured bound
        // coast out of a pass from an escaping arrival is an aerocapture).
        [Fact]
        public void PassExit_MeasuredBound_IsAnAerocapture()
        {
            PhasePlan plan = Analyze(Aerocapture("aero", 40000, 500000));
            Assert.Equal(1, plan.Measured);
            Assert.Contains(plan.Phases, p => p.Kind == ProfilePhaseKind.Aerocapture);
        }

        // ------------------------------------------------------------------ refusals

        // One coast over exactly the given points: the ends sit inside the edge clearance.
        private static Recording OneCoast(string id, List<TrajectoryPoint> points)
            => new ProfilePiece(id).StartsOn(points[0].bodyName)
                .Points(SegmentEnvironment.ExoBallistic, points)
                .Ends(TerminalState.Orbiting).Build();

        private static void AssertRefused(PhasePlan plan, string reason)
        {
            Assert.Equal(1, plan.MeasureAttempts);
            Assert.Equal(0, plan.Measured);
            Assert.Equal(reason, plan.MeasureRefusals.Single().Key);
            Assert.Equal(1, plan.MeasureRefusals.Single().Value);
        }

        private static double KerbinRotation => MeasuredOrbitTests.StockRotationPeriods["Kerbin"];

        // Points fixed in inertial space at 100 km (the body turns under them).
        private static TrajectoryPoint Fixed(double t, double lonOffset = 0)
            => Point(t, 5.0, 10.0 - 360.0 * t / KerbinRotation + lonOffset, 100000);

        // catches: a refusal reason dropped between the solver and the plan's counters.
        [Fact]
        public void Refusal_NoUsablePoints()
        {
            // The two-point sections of the analyzer cells: both points sit on the coast's ends.
            Recording r = new ProfilePiece("nup").Sec(SegmentEnvironment.ExoBallistic, 0, 500, alt0: 200000, alt1: 300000)
                .Ends(TerminalState.Orbiting).Build();
            AssertRefused(Analyze(r), MeasuredOrbit.RefuseNoUsablePoints);
        }

        [Fact]
        public void Refusal_BodyUnknown()
        {
            List<TrajectoryPoint> pts = Path(10, 200, 10, t => Point(t, 0, t * 0.01, 100000, "NotABody"));
            AssertRefused(Analyze(OneCoast("bu", pts)), MeasuredOrbit.RefuseBodyUnknown);
        }

        [Fact]
        public void Refusal_RotationPeriodUnknown()
        {
            Func<string, RecordingOptimizer.BodyFacts> noRotation = name =>
            {
                RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(name);
                f.RotationPeriod = double.NaN;
                return f;
            };
            OrbitSegment lko = Conic("Kerbin", 100000, 120000, 0);
            AssertRefused(Analyze(noRotation, OneCoast("rp", Sampled(lko, 10, 200))),
                MeasuredOrbit.RefuseRotationUnknown);
        }

        [Fact]
        public void Refusal_SpanTooShort()
        {
            OrbitSegment lko = Conic("Kerbin", 100000, 120000, 0);
            AssertRefused(Analyze(OneCoast("short", Sampled(lko, 0, 60, 5.0))), MeasuredOrbit.RefuseSpanTooShort);
        }

        // catches (todo PROFILE-STEP3-REVIEW-LEFTOVERS item 4): a separation or dock event's
        // impulse (a decoupler's ejection force, a port's push, the mass a dock joins) moves
        // the vessel off the coast's conic as a short engine pulse does, but only engine and
        // RCS events kept usable points away. A point inside the clearance of a decouple,
        // undock or dock event is dropped too: here the point at 70 s goes, and the pair
        // falls short of the baseline.
        [Theory]
        [InlineData(PartEventType.Decoupled)]
        [InlineData(PartEventType.Undocked)]
        [InlineData(PartEventType.Docked)]
        public void SeparationAndDockEvents_KeepUsablePointsAway(PartEventType type)
        {
            OrbitSegment lko = Conic("Kerbin", 100000, 120000, 0);
            Recording clean = new ProfilePiece("sep-clean").StartsOn("Kerbin")
                .Points(SegmentEnvironment.ExoBallistic, Sampled(lko, 0, 80, 10.0))
                .Ends(TerminalState.Orbiting).Build();
            Assert.Equal(1, Analyze(clean).Measured);

            Recording kicked = new ProfilePiece("sep-" + type).StartsOn("Kerbin")
                .Points(SegmentEnvironment.ExoBallistic, Sampled(lko, 0, 80, 10.0))
                .Decouple(70.5, type)
                .Ends(TerminalState.Orbiting).Build();
            AssertRefused(Analyze(kicked), MeasuredOrbit.RefuseSpanTooShort);
        }

        // catches (todo MEASURED-ORBIT-COUNTS-STEADY-RCS-BURN): the analyzer handing the solver
        // the event clearance only, not the line's firing spans. A steady RCS firing from 100 s
        // to 200 s writes no event between its start and stop; its points (moved 1 degree along
        // the track here) then put the consistency midpoint off the conic and the coast is
        // refused. With the span dropped, the clean points on both sides measure the conic.
        [Fact]
        public void SteadyRcsFiring_InsideACoast_ItsPointsNeverFeedTheMeasurement()
        {
            OrbitSegment lko = Conic("Kerbin", 100000, 120000, 0, incDeg: 0.5);
            List<TrajectoryPoint> pts = Sampled(lko, 0, 300, 10.0)
                .Select(p =>
                {
                    if (p.ut > 100 && p.ut < 200) p.longitude += 1.0;
                    return p;
                })
                .ToList();
            Recording r = new ProfilePiece("steady-rcs").StartsOn("Kerbin")
                .Points(SegmentEnvironment.ExoBallistic, pts)
                .PartEvent(100, PartEventType.RCSActivated, 811, 0.05f)
                .PartEvent(200, PartEventType.RCSStopped, 811)
                .Ends(TerminalState.Orbiting).Build();

            PhasePlan plan = Analyze(r);
            Assert.Equal(1, plan.MeasureAttempts);
            Assert.Equal(1, plan.Measured);
            Assert.Empty(plan.MeasureRefusals);
            // The points at 110 to 190 s: inside the firing and clear of its two events.
            Assert.Equal(9, plan.MeasureBurnPoints);
            BuildProfile(r);
            Assert.Contains(logLines, l => l.Contains("Profile build: mission=m") && l.Contains(" measureBurnPoints=9"));
        }

        // catches (todo MEASURED-COAST-HOLDS-A-FIRING): the orbit after an RCS firing given to the
        // coast as its start orbit. A steady firing from 20 s to 80 s raises the orbit; the coast
        // starts on an orbit nothing measured, and ends on the raised one.
        [Fact]
        public void RcsFiringEarlyInACoast_StartOrbitUnknown_EndOrbitMeasured()
        {
            OrbitSegment before = Conic("Kerbin", 100000, 120000, 0), after = Conic("Kerbin", 100000, 400000, 0);
            List<TrajectoryPoint> pts = Sampled(before, 0, 20, 10.0)
                .Concat(Sampled(after, 30, 500, 10.0)).ToList();
            Recording r = new ProfilePiece("early-rcs").StartsOn("Kerbin")
                .Points(SegmentEnvironment.ExoBallistic, pts)
                .PartEvent(20, PartEventType.RCSActivated, 811, 1f)
                .PartEvent(80, PartEventType.RCSStopped, 811)
                .Ends(TerminalState.Orbiting).Build();

            PhasePlan plan = Analyze(r);
            Assert.Equal(1, plan.Measured);
            ProfilePhase orbit = plan.Phases[0];
            Assert.False(orbit.FirstOrbit.HasMeasured, "start orbit borrowed from after the firing");
            Assert.True(orbit.LastOrbit.HasMeasured);
            Assert.InRange(orbit.LastOrbit.Measured.ApoapsisRadius, 990000, 1010000);
            Assert.Equal(1, plan.MeasureCutCoasts);
            BuildProfile(r);
            Assert.Contains(logLines, l => l.Contains("Profile build: mission=m") && l.Contains(" measureCutCoasts=1"));
        }

        // catches: the coasts after a stage dropped while still burning lost to its firing span.
        // The recorder writes no shutdown for a part that leaves firing, so the real optimizer cut
        // writes its ignition again at the cut (RecordingOptimizer.BuildTransientStateSeeds); read
        // as firing, that span ran from the launch to the cut and the first coast had no point
        // left. Cut or not, both coasts are measured.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StageDroppedWhileBurning_LaterCut_CoastsStayMeasured(bool cut)
        {
            const uint droppedStage = 811;
            Recording r = new ProfilePiece("dropped-stage").Launch()
                .Sec(SegmentEnvironment.Atmospheric, 0, 100, alt0: 70, alt1: 70000)
                .Sec(SegmentEnvironment.ExoPropulsive, 100, 150, alt0: 70000, alt1: 100000)
                .PartEvent(1, PartEventType.EngineIgnited, droppedStage, 1f)
                .Decouple(60)
                .Engine(61, 150)
                .Points(SegmentEnvironment.ExoBallistic, Sampled(Conic("Kerbin", 100000, 120000, 150), 150, 450))
                .Sec(SegmentEnvironment.ExoPropulsive, 450, 480, alt0: 100000, alt1: 100000)
                .Engine(450, 480)
                .Points(SegmentEnvironment.ExoBallistic, Sampled(Conic("Kerbin", 100000, 300000, 480), 480, 900))
                .Ends(TerminalState.Orbiting).Build();
            var pieces = new List<Recording> { r };
            if (cut)
            {
                Recording tail = RecordingOptimizer.SplitAtSection(r, r.TrackSections.FindIndex(s => s.startUT == 450));
                tail.TerminalStateValue = r.TerminalStateValue;
                r.TerminalStateValue = null;
                pieces.Add(tail);
                Assert.Contains(tail.PartEvents, e => e.eventType == PartEventType.EngineIgnited
                    && e.partPersistentId == droppedStage && e.ut == 450);
            }

            PhasePlan plan = Analyze(pieces.ToArray());
            Assert.Equal(2, plan.MeasureAttempts);
            Assert.Equal(2, plan.Measured);
        }

        [Fact]
        public void Refusal_UnderSurface()
        {
            OrbitSegment lko = Conic("Kerbin", 100000, 120000, 0);
            List<TrajectoryPoint> pts = Sampled(lko, 10, 200);
            TrajectoryPoint p = pts[8];
            p.altitude = -5;
            pts[8] = p;
            AssertRefused(Analyze(OneCoast("under", pts)), MeasuredOrbit.RefuseUnderSurface);
        }

        [Fact]
        public void Refusal_FrameSpeed()
        {
            List<TrajectoryPoint> pts = Path(10, 200, 10, t => Point(t, 0, -t * 0.001, 40000000));
            AssertRefused(Analyze(OneCoast("far", pts)), MeasuredOrbit.RefuseFrameSpeed);
        }

        [Fact]
        public void Refusal_TransferAngle()
        {
            List<TrajectoryPoint> pts = Path(10, 200, 10, t => Point(t, 0, 1.5 * t, 100000));
            AssertRefused(Analyze(OneCoast("sweep", pts)), MeasuredOrbit.RefuseTransferAngle);
        }

        [Fact]
        public void Refusal_NoConvergence()
        {
            // Both ends at one inertial position: the transfer plane is undefined.
            List<TrajectoryPoint> pts = Path(10, 200, 10, t => Fixed(t));
            AssertRefused(Analyze(OneCoast("still", pts)), MeasuredOrbit.RefuseNoConvergence);
        }

        [Fact]
        public void Refusal_HalfArcNoConvergence()
        {
            // Still in inertial space up to the middle point, moving after it: the whole arc
            // solves, the first half has no plane.
            List<TrajectoryPoint> pts = Path(10, 190, 10, t => Fixed(t, t <= 100 ? 0 : (t - 100) * 0.05));
            AssertRefused(Analyze(OneCoast("halfstill", pts)), MeasuredOrbit.RefuseHalfArcNoConvergence);
        }

        [Fact]
        public void Refusal_HalfArcsDisagree()
        {
            OrbitSegment a = Conic("Kerbin", 80000, 1500000, 0, 6.0, 0.4), b = a;
            b.semiMajorAxis *= 1.03;
            List<TrajectoryPoint> first = Sampled(a, 10, 210, 5.0), second = Sampled(b, 10, 210, 5.0);
            var mixed = new List<TrajectoryPoint>();
            for (int i = 0; i < first.Count; i++) mixed.Add(i <= first.Count / 2 ? first[i] : second[i]);
            AssertRefused(Analyze(OneCoast("kink", mixed)), MeasuredOrbit.RefuseHalfArcsDisagree);
        }

        // ------------------------------------------------------------------ rows and log

        private static MissionProfile BuildProfile(Recording r)
        {
            r.ExplicitStartUT = r.TrackSections[0].startUT;
            r.ExplicitEndUT = r.TrackSections[r.TrackSections.Count - 1].endUT;
            r.VesselPersistentId = 1;
            r.VesselName = "Raise";
            r.Controllers = new List<ControllerInfo> { new ControllerInfo { type = "ProbeCore" } };
            var tree = new RecordingTree { Id = "t-" + r.RecordingId, RootRecordingId = r.RecordingId, TreeName = "Synthetic" };
            tree.Recordings[r.RecordingId] = r;
            return MissionProfileBuilder.BuildProfile(new MissionProfileRequest
            {
                Mission = new Mission("m", tree.Id, "Synthetic"),
                Tree = tree,
                BodyFacts = RecordingOptimizer.StockBodyFacts,
                DateFormatter = ut => "D" + ut.ToString("F0", CultureInfo.InvariantCulture),
            });
        }

        // catches: a measured orbit printed as if stored (the hover must say where it came
        // from), and the build summary missing the measured counts.
        [Fact]
        public void Rows_MeasuredOrbit_HoverSaysMeasured_AndTheSummaryCountsIt()
        {
            MissionProfile p = BuildProfile(Raise("rows").Ends(TerminalState.Orbiting).Build());
            Assert.Contains(p.Rows, row => row.Hover.Contains("Orbit after (" + ProfileLabels.MeasuredWording + "):"));
            Assert.Contains(logLines, l => l.Contains("[Profile]") && l.Contains("Profile build: mission=m")
                && l.Contains("measured=2/2 measureRefused=none"));
        }

        [Fact]
        public void Summary_CountsRefusalsByReason()
        {
            Recording r = new ProfilePiece("refused").Sec(SegmentEnvironment.ExoBallistic, 0, 500, alt0: 200000, alt1: 300000)
                .Ends(TerminalState.Orbiting).Build();
            BuildProfile(r);
            Assert.Contains(logLines, l => l.Contains("Profile build: mission=m")
                && l.Contains("measured=0/1 measureRefused=no-usable-points:1"));
        }

        // GAP3-1: a recorder stop writes EngineShutdown at the UT where the next recording's seed
        // writes EngineIgnited, and the profile reads the pieces' events as one list. The sort must
        // keep that pair in piece order (List.Sort does not above 16 entries) or the burn reads as
        // off from the seam on.
        [Fact]
        public void EngineIntervals_ABurnAcrossARecordingSeam_StaysOn()
        {
            const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic;
            const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            Type analyzer = typeof(MissionPhaseAnalyzer);
            Type ctxType = analyzer.GetNestedType("Ctx", BindingFlags.NonPublic);
            PartEvent E(double ut, PartEventType t, float v) => new PartEvent
                { ut = ut, partPersistentId = 7u, partName = "engine", eventType = t, value = v };
            int bad = 0;
            for (int before = 0; before <= 40; before++)
            for (int after = 0; after <= 40; after++)
            {
                var a = new Recording { RecordingId = "a" };
                a.PartEvents.Add(E(0, PartEventType.EngineIgnited, 1f));
                for (int k = 1; k <= before; k++)
                    a.PartEvents.Add(E(50.0 * k / (before + 1), PartEventType.EngineThrottle, 0.5f));
                a.PartEvents.Add(E(50, PartEventType.EngineShutdown, 0f));
                var b = new Recording { RecordingId = "b" };
                b.PartEvents.Add(E(50, PartEventType.EngineIgnited, 1f));
                for (int k = 1; k <= after; k++)
                    b.PartEvents.Add(E(76 + 20.0 * k / (after + 1), PartEventType.EngineThrottle, 0.5f));
                b.PartEvents.Add(E(100, PartEventType.EngineShutdown, 0f));

                var line = new VesselLineInput();
                line.Pieces.Add(a);
                line.Pieces.Add(b);
                object ctx = Activator.CreateInstance(ctxType, line, new PhasePlan { EndUT = 200 });
                analyzer.GetMethod("BuildEngineIntervals", S).Invoke(null, new[] { ctx });
                bool on75 = false;
                foreach (object f in (System.Collections.IEnumerable)ctxType.GetField("Firings", I).GetValue(ctx))
                    on75 |= (double)f.GetType().GetField("Start", I).GetValue(f) <= 75
                        && (double)f.GetType().GetField("End", I).GetValue(f) >= 75;
                if (!on75) bad++;
            }
            Assert.True(bad == 0, "the burn reads as off after the seam in " + bad + " of 1681 shapes");
        }
    }
}
