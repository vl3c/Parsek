using System;
using System.Collections.Generic;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The watch warp cap (design-far-watch.md 8.6, owner rulings 2026-12-13, 100x since 2026-12-15):
    /// which stretches of a watched recording are held at 100x, the stepped slowdown before one, the message, and
    /// the Profile jump under the cap.
    /// </summary>
    [Collection("Sequential")]
    public class WatchWarpCapTests : IDisposable
    {
        private static readonly float[] StockRates = { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f };

        private static readonly WatchWarpCapBody Kerbin = new WatchWarpCapBody
        {
            Name = "Kerbin",
            Radius = 600000.0,
            GravParameter = 3.5316e12,
            HasAtmosphere = true,
            AtmosphereDepth = 70000.0,
            LowLineAltitude = 480000.0,
            GroundLineAltitude = 70000.0,
            Rotates = true,
            RotationPeriod = 21549.425,
            InitialRotationDegrees = 90.0,
        };

        private static readonly WatchWarpCapBody Mun = new WatchWarpCapBody
        {
            Name = "Mun",
            Radius = 200000.0,
            GravParameter = 6.5138398e10,
            HasAtmosphere = false,
            AtmosphereDepth = 0.0,
            LowLineAltitude = 60000.0,
            GroundLineAltitude = 7100.0,
            Rotates = true,
            RotationPeriod = 138984.38,
            InitialRotationDegrees = 230.0,
        };

        private readonly List<string> logLines = new List<string>();

        public WatchWarpCapTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RewatchSession.ResetForTesting();
        }

        private static WatchWarpCapBody? BodyOf(string name)
        {
            if (name == "Kerbin") return Kerbin;
            if (name == "Mun") return Mun;
            return null;
        }

        private static TrackSection Section(SegmentEnvironment env, double start, double end, string body = "Kerbin")
        {
            return new TrackSection
            {
                environment = env,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = start,
                endUT = end,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = start, bodyName = body },
                    new TrajectoryPoint { ut = end, bodyName = body },
                },
            };
        }

        /// <summary>An orbit segment from periapsis and apoapsis altitudes, periapsis at <paramref name="peUT"/>.</summary>
        private static OrbitSegment Segment(WatchWarpCapBody body, double peAlt, double apAlt, double start, double end,
            double peUT, bool predicted = false)
        {
            double rp = body.Radius + peAlt;
            double ra = body.Radius + apAlt;
            double a = (rp + ra) / 2.0;
            double e = (ra - rp) / (ra + rp);
            double n = Math.Sqrt(body.GravParameter / (a * a * a));
            return new OrbitSegment
            {
                startUT = start,
                endUT = end,
                semiMajorAxis = a,
                eccentricity = e,
                meanAnomalyAtEpoch = -n * (peUT - start),
                epoch = start,
                bodyName = body.Name,
                isPredicted = predicted,
            };
        }

        private static double HalfPeriod(WatchWarpCapBody body, double peAlt, double apAlt)
        {
            double a = body.Radius + (peAlt + apAlt) / 2.0;
            return Math.PI * Math.Sqrt(a * a * a / body.GravParameter);
        }

        private static TrackSection CheckpointSection(OrbitSegment seg, SegmentEnvironment env = SegmentEnvironment.ExoBallistic)
        {
            return new TrackSection
            {
                environment = env,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = seg.startUT,
                endUT = seg.endUT,
                checkpoints = new List<OrbitSegment> { seg },
            };
        }

        private static double TotalSeconds(List<WatchWarpCapInterval> intervals)
        {
            double t = 0.0;
            for (int i = 0; i < intervals.Count; i++)
                t += intervals[i].EndUT - intervals[i].StartUT;
            return t;
        }

        // ---------------------------------------------------------------- the ladder

        [Fact]
        public void NextPiece_ARestRowSeesTheTakeOffOfTheNextRow()
        {
            // A lander resting on the Mun is its own row (ends at 1000); the ascent row after it
            // is in an atmosphere-free low flight from 1000 to 1400. Without the next piece the
            // rest row has nothing ahead and any rate is allowed up to the hand-over.
            var own = new List<WatchWarpCapInterval>();
            Assert.False(WatchWarpCap.WindowAt(own, 200).HasCap);
            var ahead = new List<WatchWarpCapInterval>
            {
                new WatchWarpCapInterval { StartUT = 1000, EndUT = 1400, Reason = WatchWarpCapReason.LowFlight, BodyName = "Mun" },
            };
            Assert.Equal(1, WatchWarpCap.AppendNextPieceIntervals(own, ahead, 1000));
            WatchWarpCapWindow w = WatchWarpCap.WindowAt(own, 200);
            Assert.True(w.HasCap);
            Assert.Equal(WatchWarpCapReason.LowFlight, w.Next);
            Assert.Equal(800.0, w.SecondsToCap, 6);
            // 800 s before the hand-over 100000x is already too fast; at it, the cap's rung.
            Assert.True(WatchWarpCap.AllowedRateIndex(w, StockRates, 0.02) < StockRates.Length - 1);
            Assert.Equal(WatchWarpCap.CapIndex(StockRates),
                WatchWarpCap.AllowedRateIndex(WatchWarpCap.WindowAt(own, 1000), StockRates, 0.02));
        }

        [Fact]
        public void NextPiece_AStretchStartingBeforeTheHandOver_IsClipped_AndAnEarlierOneDropped()
        {
            var own = new List<WatchWarpCapInterval>();
            var ahead = new List<WatchWarpCapInterval>
            {
                new WatchWarpCapInterval { StartUT = 500, EndUT = 900, Reason = WatchWarpCapReason.InAtmosphere },
                new WatchWarpCapInterval { StartUT = 900, EndUT = 1100, Reason = WatchWarpCapReason.Suborbital },
            };
            Assert.Equal(1, WatchWarpCap.AppendNextPieceIntervals(own, ahead, 1000));
            Assert.Equal(1000.0, own[0].StartUT);
            Assert.Equal(WatchWarpCapReason.None, WatchWarpCap.WindowAt(own, 950).Now);
            Assert.Equal(0, WatchWarpCap.AppendNextPieceIntervals(own, null, 1000));
            Assert.Equal(0, WatchWarpCap.AppendNextPieceIntervals(own, ahead, double.NaN));
        }

        [Fact]
        public void CapIndex_IsTheRungNearest100x()
        {
            Assert.Equal(100.0, WatchWarpCap.CapRate);
            Assert.Equal(4, WatchWarpCap.CapIndex(StockRates));
            Assert.Equal(4, WatchWarpCap.CapIndex(new[] { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f, 1000000f }));
            Assert.Equal(2, WatchWarpCap.CapIndex(new[] { 1f, 10f, 100f, 10000f }));
            // BetterTimeWarp's five-step ladder has no 100x: 125x, not a 25x crawl.
            Assert.Equal(3, WatchWarpCap.CapIndex(new[] { 1f, 5f, 25f, 125f, 625f, 3125f, 15625f, 78125f }));
            // A tie by ratio takes the lower rung.
            Assert.Equal(1, WatchWarpCap.CapIndex(new[] { 1f, 10f, 1000f, 10000f }));
            Assert.Equal(1, WatchWarpCap.CapIndex(new[] { 1f, 2f }));
            Assert.Equal(0, WatchWarpCap.CapIndex(new[] { 1f }));
            Assert.Equal(0, WatchWarpCap.CapIndex(null));
        }

        [Fact]
        public void AllowedRateIndex_NoStretchAhead_IsTheTopRung()
        {
            var w = new WatchWarpCapWindow { SecondsToCap = double.NaN };
            Assert.Equal(7, WatchWarpCap.AllowedRateIndex(w, StockRates, 0.02));
        }

        [Fact]
        public void AllowedRateIndex_InsideAStretch_IsTheCap()
        {
            var w = new WatchWarpCapWindow { Now = WatchWarpCapReason.InAtmosphere, SecondsToCap = 0.0 };
            Assert.Equal(4, WatchWarpCap.AllowedRateIndex(w, StockRates, 0.02));
        }

        [Fact]
        public void AllowedRateIndex_BeforeAStretch_StepsDownOneRungAtATime()
        {
            // Far ahead: any rate. Then 10000x for about a second (10000 game s), 1000x for about
            // a second (1000 game s), then the cap (100x).
            Assert.Equal(7, Allowed(1.0e6));
            Assert.Equal(6, Allowed(5000.0));
            // The last 10000x frame (200 game s at a 0.02 s tick) leaves the 1000x second.
            Assert.Equal(6, Allowed(1200.0));
            Assert.Equal(5, Allowed(1100.0));
            Assert.Equal(5, Allowed(150.0));
            // The last 1000x frame (20 game s at a 0.02 s tick) never crosses the start.
            Assert.Equal(5, Allowed(20.0));
            Assert.Equal(4, Allowed(19.0));
            Assert.Equal(4, Allowed(0.5));
            int last = 7;
            for (double s = 1.0e6; s > 1.0; s *= 0.9)
            {
                int now = Allowed(s);
                Assert.True(now <= last, "the allowed rung only falls as the stretch nears");
                Assert.True(now >= 4, "never below the cap");
                last = now;
            }
        }

        private static int Allowed(double secondsToCap)
        {
            var w = new WatchWarpCapWindow { Next = WatchWarpCapReason.InAtmosphere, SecondsToCap = secondsToCap };
            return WatchWarpCap.AllowedRateIndex(w, StockRates, 0.02);
        }

        // ---------------------------------------------------------------- what is capped

        [Fact]
        public void Sections_AirMovingAndLowFlight_AreCapped_RestingIsNot()
        {
            var sections = new List<TrackSection>
            {
                Section(SegmentEnvironment.SurfaceStationary, 0, 100),
                Section(SegmentEnvironment.Atmospheric, 100, 300),
                Section(SegmentEnvironment.SurfaceMobile, 300, 900),
                Section(SegmentEnvironment.Approach, 900, 1500, "Mun"),
                Section(SegmentEnvironment.SurfaceStationary, 1500, 1.0e7, "Mun"),
            };
            List<WatchWarpCapInterval> iv = WatchWarpCap.BuildIntervals(sections, null, null, BodyOf);
            Assert.Equal(3, iv.Count);
            Assert.Equal(WatchWarpCapReason.InAtmosphere, iv[0].Reason);
            Assert.Equal(WatchWarpCapReason.MovingOnSurface, iv[1].Reason);
            Assert.Equal(WatchWarpCapReason.LowFlight, iv[2].Reason);
            Assert.Equal("Mun", iv[2].BodyName);
            Assert.Equal(WatchWarpCapReason.None, WatchWarpCap.WindowAt(iv, 50).Now);
            Assert.Equal(WatchWarpCapReason.MovingOnSurface, WatchWarpCap.WindowAt(iv, 500).Now);
            Assert.False(WatchWarpCap.WindowAt(iv, 1.0e6).HasCap);
        }

        [Fact]
        public void Orbit_EvenTenKilometresOverTheMunForTenYears_IsNotCapped()
        {
            // The owner's case (2026-12-13): a 10 km x 10 km orbit is an orbit, not a landing.
            double tenYears = 10 * 426.0 * 21600.0;
            OrbitSegment seg = Segment(Mun, 10000.0, 10000.0, 0.0, tenYears, 0.0);
            var sections = new List<TrackSection> { CheckpointSection(seg) };
            Assert.Empty(WatchWarpCap.BuildIntervals(sections, null, null, BodyOf));
        }

        [Fact]
        public void LowKerbinOrbit_IsNotCapped()
        {
            OrbitSegment seg = Segment(Kerbin, 80000.0, 85000.0, 0.0, 1.0e6, 1000.0);
            Assert.Empty(WatchWarpCap.BuildIntervals(new List<TrackSection> { CheckpointSection(seg) }, null, null, BodyOf));
        }

        [Fact]
        public void SuborbitalCoast_IsCappedOnlyUnderTheLowLine()
        {
            // A coast home from high up: down to 30 km (in the air), up to 11,000 km. Only the
            // last stretch under the 480 km line is capped; the long coast warps freely.
            double peUT = 200000.0;
            double start = peUT - HalfPeriod(Kerbin, 30000.0, 11000000.0);
            OrbitSegment seg = Segment(Kerbin, 30000.0, 11000000.0, start, peUT, peUT);
            List<WatchWarpCapInterval> iv = WatchWarpCap.BuildIntervals(
                new List<TrackSection> { CheckpointSection(seg) }, null, null, BodyOf);
            Assert.Single(iv);
            Assert.Equal(WatchWarpCapReason.Suborbital, iv[0].Reason);
            Assert.Equal(peUT, iv[0].EndUT, 3);
            Assert.True(TotalSeconds(iv) < 0.02 * (peUT - start), "the cap covers only the low end of the coast");
            FarWatchConic c = FarWatchConicMath.FromSegment(seg, Kerbin.GravParameter);
            Assert.Equal(Kerbin.Radius + Kerbin.LowLineAltitude, FarWatchConicMath.RadiusAt(c, iv[0].StartUT), 0);
        }

        [Fact]
        public void SuborbitalEllipse_DipsAroundEachPeriapsis()
        {
            // An orbit that would dip under the ground each pass, kept on rails for three passes.
            double rp = Kerbin.Radius + 20000.0;
            double ra = Kerbin.Radius + 900000.0;
            double a = (rp + ra) / 2.0;
            double period = 2.0 * Math.PI * Math.Sqrt(a * a * a / Kerbin.GravParameter);
            OrbitSegment seg = Segment(Kerbin, 20000.0, 900000.0, 0.0, 3.0 * period, period / 2.0);
            List<WatchWarpCapInterval> iv = WatchWarpCap.BuildIntervals(
                new List<TrackSection> { CheckpointSection(seg) }, null, null, BodyOf);
            Assert.Equal(3, iv.Count);
            for (int i = 0; i < iv.Count; i++)
            {
                double center = (iv[i].StartUT + iv[i].EndUT) / 2.0;
                Assert.Equal(period / 2.0 + i * period, center, 1);
            }
        }

        [Fact]
        public void OpenPath_ImpactIsCapped_EscapeIsNot()
        {
            // A hyperbola whose periapsis is under the ground (an arrival that comes down) dips
            // once; one whose periapsis stays above the air flies by uncapped.
            OrbitSegment impact = Hyperbola(Kerbin, 20000.0, 1.4, 0.0, 40000.0, 20000.0);
            OrbitSegment flyby = Hyperbola(Kerbin, 300000.0, 1.4, 0.0, 40000.0, 20000.0);
            List<WatchWarpCapInterval> iv = WatchWarpCap.BuildIntervals(
                new List<TrackSection> { CheckpointSection(impact) }, null, null, BodyOf);
            Assert.Single(iv);
            Assert.True(iv[0].StartUT < 20000.0 && iv[0].EndUT > 20000.0);
            Assert.Empty(WatchWarpCap.BuildIntervals(new List<TrackSection> { CheckpointSection(flyby) }, null, null, BodyOf));
        }

        private static OrbitSegment Hyperbola(WatchWarpCapBody body, double peAlt, double e, double start, double end, double peUT)
        {
            double rp = body.Radius + peAlt;
            double a = rp / (1.0 - e);
            double n = Math.Sqrt(body.GravParameter / Math.Abs(a * a * a));
            return new OrbitSegment
            {
                startUT = start,
                endUT = end,
                semiMajorAxis = a,
                eccentricity = e,
                meanAnomalyAtEpoch = -n * (peUT - start),
                epoch = start,
                bodyName = body.Name,
            };
        }

        [Fact]
        public void PredictedTail_PastTheLastSection_IsJudgedToo()
        {
            double fall = HalfPeriod(Kerbin, 30000.0, 2000000.0);
            OrbitSegment tail = Segment(Kerbin, 30000.0, 2000000.0, 1000.0, 1000.0 + fall, 1000.0 + fall, predicted: true);
            var sections = new List<TrackSection> { Section(SegmentEnvironment.SurfaceStationary, 0, 1000) };
            List<WatchWarpCapInterval> iv = WatchWarpCap.BuildIntervals(sections, new List<OrbitSegment> { tail }, null, BodyOf);
            Assert.Single(iv);
            Assert.Equal(WatchWarpCapReason.Suborbital, iv[0].Reason);
            // A segment the sections already cover is not read twice.
            OrbitSegment inside = Segment(Kerbin, 30000.0, 2000000.0, 0.0, 900.0, 900.0, predicted: true);
            Assert.Empty(WatchWarpCap.BuildIntervals(sections, new List<OrbitSegment> { inside }, null, BodyOf));
        }

        [Fact]
        public void Moments_DockUndockEvaAndBoard_HoldTheCapAroundTheMomentOnly()
        {
            // A long EVA drift (owner 2026-12-13: "not if a kerbal is on EVA for 10 years lost in
            // space; actual boarding and unboarding") is capped only around its two ends.
            var moments = new List<WatchWarpCapMoment>
            {
                new WatchWarpCapMoment { UT = 1000.0, Reason = WatchWarpCapReason.EvaExit },
                new WatchWarpCapMoment { UT = 3.0e8, Reason = WatchWarpCapReason.Boarding },
            };
            OrbitSegment drift = Segment(Kerbin, 100000.0, 100000.0, 1000.0, 3.0e8, 1000.0);
            List<WatchWarpCapInterval> iv = WatchWarpCap.BuildIntervals(
                new List<TrackSection> { CheckpointSection(drift) }, null, moments, BodyOf);
            Assert.Equal(2, iv.Count);
            Assert.Equal(1000.0 - WatchWarpCap.MomentWindowSeconds, iv[0].StartUT);
            Assert.Equal(1000.0 + WatchWarpCap.MomentWindowSeconds, iv[0].EndUT);
            Assert.Equal(WatchWarpCapReason.Boarding, iv[1].Reason);
            Assert.False(WatchWarpCap.WindowAt(iv, 1.0e6).Now != WatchWarpCapReason.None);
            Assert.Equal(WatchWarpCapReason.EvaExit, WatchWarpCap.WindowAt(iv, 1000.0).Now);
        }

        [Fact]
        public void MomentReasons_MapTheBranchAndPartEvents()
        {
            Assert.Equal(WatchWarpCapReason.Docking, WatchWarpCap.MomentReasonFor(BranchPointType.Dock));
            Assert.Equal(WatchWarpCapReason.Undocking, WatchWarpCap.MomentReasonFor(BranchPointType.Undock));
            Assert.Equal(WatchWarpCapReason.EvaExit, WatchWarpCap.MomentReasonFor(BranchPointType.EVA));
            Assert.Equal(WatchWarpCapReason.Boarding, WatchWarpCap.MomentReasonFor(BranchPointType.Board));
            Assert.Equal(WatchWarpCapReason.None, WatchWarpCap.MomentReasonFor(BranchPointType.JointBreak));
            Assert.Equal(WatchWarpCapReason.None, WatchWarpCap.MomentReasonFor(BranchPointType.Launch));
            Assert.Equal(WatchWarpCapReason.Docking, WatchWarpCap.MomentReasonFor(PartEventType.Docked));
            Assert.Equal(WatchWarpCapReason.Undocking, WatchWarpCap.MomentReasonFor(PartEventType.Undocked));
            Assert.Equal(WatchWarpCapReason.None, WatchWarpCap.MomentReasonFor(PartEventType.Decoupled));
        }

        [Fact]
        public void WindowAt_AMomentInsideAStretch_NamesTheMoment_AndCountsDownToTheNext()
        {
            var iv = new List<WatchWarpCapInterval>
            {
                new WatchWarpCapInterval { StartUT = 100, EndUT = 400, Reason = WatchWarpCapReason.InAtmosphere },
                new WatchWarpCapInterval { StartUT = 200, EndUT = 300, Reason = WatchWarpCapReason.Undocking },
                new WatchWarpCapInterval { StartUT = 900, EndUT = 950, Reason = WatchWarpCapReason.LowFlight, BodyName = "Mun" },
            };
            Assert.Equal(WatchWarpCapReason.Undocking, WatchWarpCap.WindowAt(iv, 250).Now);
            Assert.Equal(WatchWarpCapReason.InAtmosphere, WatchWarpCap.WindowAt(iv, 350).Now);
            WatchWarpCapWindow ahead = WatchWarpCap.WindowAt(iv, 500);
            Assert.Equal(WatchWarpCapReason.None, ahead.Now);
            Assert.Equal(400.0, ahead.SecondsToCap, 6);
            Assert.Equal(WatchWarpCapReason.LowFlight, ahead.Next);
            Assert.Equal("Mun", ahead.NextBody);
            Assert.Equal(0.0, WatchWarpCap.WindowAt(iv, 100).SecondsToCap);
            Assert.False(WatchWarpCap.WindowAt(iv, 950).HasCap);
        }

        // ---------------------------------------------------------------- physics-sampled coasts

        [Fact]
        public void SampledCoast_CircularOrbitOverARotatingBody_IsNotCapped()
        {
            // Samples in the body's surface frame: the body turns under the orbit, so a naive
            // reading would see the wrong speed; turned back into a still frame it is an orbit.
            double r = Kerbin.Radius + 100000.0;
            double n = Math.Sqrt(Kerbin.GravParameter / (r * r * r));
            var frames = new List<TrajectoryPoint>();
            for (double t = 1000.0; t <= 1600.0; t += 0.5)
            {
                double inertialLon = (n * t) * 180.0 / Math.PI;
                double turn = Kerbin.InitialRotationDegrees + 360.0 * t / Kerbin.RotationPeriod;
                frames.Add(new TrajectoryPoint
                {
                    ut = t, latitude = 0.0, longitude = inertialLon - turn, altitude = 100000.0, bodyName = "Kerbin",
                });
            }
            var s = new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 1000.0,
                endUT = 1600.0,
                frames = frames,
            };
            Assert.Empty(WatchWarpCap.BuildIntervals(new List<TrackSection> { s }, null, null, BodyOf));
        }

        /// <summary>Mun samples in its turning surface frame, 0.25 s apart for 200 s, from 8 km up.</summary>
        private static List<TrajectoryPoint> MunArc(double upSpeed, double acrossSpeed)
        {
            var frames = new List<TrajectoryPoint>();
            var r0 = new Vector3d(Mun.Radius + 8000.0, 0.0, 0.0);
            var v0 = new Vector3d(upSpeed, 0.0, acrossSpeed);
            BallisticExtrapolator.TwoBodyOrbit orbit;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(r0, v0, Mun.GravParameter, 0.0, out orbit));
            for (double t = 0.0; t <= 200.0; t += 0.25)
            {
                Vector3d p, v;
                orbit.GetStateAtUT(t, out p, out v);
                double rm = p.magnitude;
                double lat = Math.Asin(p.y / rm) * 180.0 / Math.PI;
                double inertialLon = Math.Atan2(p.z, p.x) * 180.0 / Math.PI;
                double turn = Mun.InitialRotationDegrees + 360.0 * t / Mun.RotationPeriod;
                frames.Add(new TrajectoryPoint
                {
                    ut = t, latitude = lat, longitude = inertialLon - turn, altitude = rm - Mun.Radius, bodyName = "Mun",
                });
            }
            return frames;
        }

        [Fact]
        public void SampledCoast_SuborbitalArcOverAnAirlessWorld_IsCapped()
        {
            // A hop over the Mun: up from 8 km at 300 m/s up and 250 m/s across, falling back.
            List<TrajectoryPoint> frames = MunArc(300.0, 250.0);
            var s = new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 0.0,
                endUT = 200.0,
                frames = frames,
            };
            List<WatchWarpCapInterval> iv = WatchWarpCap.BuildIntervals(new List<TrackSection> { s }, null, null, BodyOf);
            Assert.Single(iv);
            Assert.Equal(WatchWarpCapReason.Suborbital, iv[0].Reason);
            Assert.True(iv[0].EndUT - iv[0].StartUT > 150.0);
        }

        /// <summary>
        /// A Relative section: anchor-local offsets in metres (never latitudes) in
        /// <c>frames</c>, the vessel's own path in <c>bodyFixedFrames</c>.
        /// </summary>
        private static TrackSection RelativeSection(SegmentEnvironment env, List<TrajectoryPoint> shadow)
        {
            var offsets = new List<TrajectoryPoint>();
            for (double t = 0.0; t <= 200.0; t += 0.25)
                offsets.Add(new TrajectoryPoint { ut = t, latitude = 140.0 + t, longitude = -300.0, altitude = 12.0, bodyName = "Mun" });
            return new TrackSection
            {
                environment = env,
                referenceFrame = ReferenceFrame.Relative,
                startUT = 0.0,
                endUT = 200.0,
                frames = offsets,
                bodyFixedFrames = shadow,
            };
        }

        // catches: a descent started beside another vessel (a lander leaving its orbiter) read as
        // free because its section is Relative (WATCH-WARP-CAP-RELATIVE-HOP).
        [Theory]
        [InlineData(SegmentEnvironment.ExoBallistic)]
        [InlineData(SegmentEnvironment.ExoPropulsive)]
        public void RelativeHop_IsCappedByItsBodyFixedPath(SegmentEnvironment env)
        {
            List<WatchWarpCapInterval> iv = WatchWarpCap.BuildIntervals(
                new List<TrackSection> { RelativeSection(env, MunArc(300.0, 250.0)) }, null, null, BodyOf);
            Assert.Single(iv);
            Assert.Equal(WatchWarpCapReason.Suborbital, iv[0].Reason);
            Assert.Equal("Mun", iv[0].BodyName);
            Assert.True(iv[0].EndUT - iv[0].StartUT > 150.0);
        }

        [Fact]
        public void FirstStretchUT_IsTheEarliestStart()
        {
            Assert.True(double.IsNaN(WatchWarpCap.FirstStretchUT(null)));
            Assert.True(double.IsNaN(WatchWarpCap.FirstStretchUT(new List<WatchWarpCapInterval>())));
            Assert.Equal(3.0, WatchWarpCap.FirstStretchUT(new List<WatchWarpCapInterval>
            {
                new WatchWarpCapInterval { StartUT = 7.0 }, new WatchWarpCapInterval { StartUT = 3.0 },
                new WatchWarpCapInterval { StartUT = 5.0 },
            }));
        }

        [Fact]
        public void RelativeOrbitBesideAStation_IsFree()
        {
            double circular = Math.Sqrt(Mun.GravParameter / (Mun.Radius + 8000.0));
            Assert.Empty(WatchWarpCap.BuildIntervals(
                new List<TrackSection> { RelativeSection(SegmentEnvironment.ExoBallistic, MunArc(0.0, circular)) }, null, null, BodyOf));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void RelativeStretch_WithNoUsableBodyFixedPath_NeverReadsItsOffsets(int samples)
        {
            TrackSection s = RelativeSection(SegmentEnvironment.ExoBallistic, MunArc(300.0, 250.0).GetRange(0, samples));
            Assert.Empty(WatchWarpCap.BuildIntervals(new List<TrackSection> { s }, null, null, BodyOf));
        }

        [Fact]
        public void RelativeStretch_IsLeftToTheMoments()
        {
            var s = new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Relative,
                startUT = 0.0,
                endUT = 600.0,
            };
            Assert.Empty(WatchWarpCap.BuildIntervals(new List<TrackSection> { s }, null, null, BodyOf));
        }

        [Fact]
        public void UnknownBody_IsNotCapped()
        {
            OrbitSegment seg = Segment(Kerbin, 30000.0, 2000000.0, 0.0, 50000.0, 50000.0);
            seg.bodyName = "Planet X";
            Assert.Empty(WatchWarpCap.BuildIntervals(new List<TrackSection> { CheckpointSection(seg) }, null, null, BodyOf));
        }

        // ---------------------------------------------------------------- the message

        [Fact]
        public void Message_ReadsLikeStocks()
        {
            var inAir = new WatchWarpCapWindow { Now = WatchWarpCapReason.InAtmosphere, SecondsToCap = 0.0 };
            Assert.Equal("Cannot warp faster than 100x while Kerbal X is flying in the atmosphere",
                WatchWarpCap.FormatMessage(100f, "Kerbal X", inAir));
            var low = new WatchWarpCapWindow { Now = WatchWarpCapReason.LowFlight, NowBody = "Mun", SecondsToCap = 0.0 };
            Assert.Equal("Cannot warp faster than 100x while Lander is flying low over Mun",
                WatchWarpCap.FormatMessage(100f, "Lander", low));
            var ahead = new WatchWarpCapWindow { Next = WatchWarpCapReason.InAtmosphere, SecondsToCap = 5000.0 };
            Assert.Equal("Cannot warp faster than 10000x: Kerbal X enters the atmosphere soon",
                WatchWarpCap.FormatMessage(10000f, "Kerbal X", ahead));
            var board = new WatchWarpCapWindow { Now = WatchWarpCapReason.Boarding, SecondsToCap = 0.0 };
            Assert.Equal("Cannot warp faster than 100x while a kerbal is boarding",
                WatchWarpCap.FormatMessage(100f, "Jeb", board));
            Assert.Equal("Cannot warp faster than 100x while the watched vessel is moving on the surface",
                WatchWarpCap.FormatMessage(100f, null,
                    new WatchWarpCapWindow { Now = WatchWarpCapReason.MovingOnSurface, SecondsToCap = 0.0 }));
        }

        [Fact]
        public void Describe_NamesWhatTheCapReads()
        {
            Assert.Equal("none", WatchWarpCap.Describe(new WatchWarpCapWindow { SecondsToCap = double.NaN }));
            Assert.Equal("now=LowFlight body=Mun", WatchWarpCap.Describe(
                new WatchWarpCapWindow { Now = WatchWarpCapReason.LowFlight, NowBody = "Mun", SecondsToCap = 0.0 }));
            Assert.Equal("next=Docking in=12.5s", WatchWarpCap.Describe(
                new WatchWarpCapWindow { Next = WatchWarpCapReason.Docking, SecondsToCap = 12.5 }));
        }

        // ---------------------------------------------------------------- the Profile jump

        [Fact]
        public void JumpLadder_InsideACappedStretch_StaysAtTheCap()
        {
            double now = 1000.0, target = 1.0e7;
            int free = RewatchJumpDrive.SelectRateIndex(now, target, double.NaN, double.NaN, StockRates, 7, 0.02);
            int capped = RewatchJumpDrive.SelectRateIndex(now, target, double.NaN, 0.0, StockRates, 7, 0.02);
            Assert.Equal(7, free);
            Assert.Equal(4, capped);
            Assert.Equal(free, RewatchJumpDrive.SelectRateIndex(now, target, double.NaN, StockRates, 7, 0.02));
        }

        [Fact]
        public void JumpLadder_BeforeACappedStretch_ReachesTheCapByItsStart()
        {
            // Simulated at 50 Updates a second with stock's eased steps ignored (an upper bound on
            // the game time each rung takes): the rate at the stretch's start is the cap.
            double now = 0.0, capStart = 2.0e6, target = 1.0e8, dt = 0.02;
            int rung = 0;
            while (now < capStart)
            {
                rung = RewatchJumpDrive.SelectRateIndex(now, target, double.NaN, capStart - now, StockRates, 7, dt);
                now += StockRates[rung] * dt;
            }
            Assert.True(rung <= 4, "the cap holds when the stretch starts, rung=" + rung);
        }

        [Fact]
        public void JumpTick_AboveTheCapInsideAStretch_StepsDownAtOnce()
        {
            var i = new RewatchJumpTickInputs
            {
                Watching = true,
                StateName = "Watching",
                CurrentRateIndex = 7,
                CurrentRate = 100000f,
                LastAppliedIndex = 7,
                LastRequestedIndex = 7,
                NowUT = 1000.0,
                TargetUT = 1.0e7,
                SeamUT = double.NaN,
                CapAhead = true,
                CapSecondsAhead = 0.0,
                Rates = StockRates,
                CeilingIndex = 7,
                TickRealS = 0.02,
            };
            RewatchJumpTickResult r = RewatchJumpDrive.DecideTick(i);
            Assert.Equal(RewatchJumpStep.SetRate, r.Step);
            Assert.Equal(4, r.RateIndex);
            Assert.True(r.Instant);

            // The default inputs (no cap ahead) leave the jump at its rung.
            i.CapAhead = false;
            Assert.Equal(RewatchJumpStep.Hold, RewatchJumpDrive.DecideTick(i).Step);
        }

        // ---------------------------------------------------------------- the stock hooks

        [Fact]
        public void Patches_FindTheirStockTargets()
        {
            Assert.NotNull(InvokeTargetMethod(typeof(WatchWarpCapRatePatch)));
            Assert.NotNull(InvokeTargetMethod(typeof(WatchWarpCapLimitPatch)));
        }

        // catches: stock's per-tick re-request (setRate(current, instantChange:false,
        // instantIfLower:true)) lowered to the cap but left eased, so 100000x eases for about a
        // real second (some 50000 game seconds) into a capped stretch.
        [Fact]
        public void StepDown_OutOfAnUnallowedRung_IsInstant()
        {
            Assert.True(WatchWarpCap.ForceInstantStepDown(7, 5, 5));   // the cap lowered the request
            Assert.True(WatchWarpCap.ForceInstantStepDown(7, 5, 6));   // the player's own step, still above
            Assert.True(WatchWarpCap.ForceInstantStepDown(6, 5, 2));
            Assert.False(WatchWarpCap.ForceInstantStepDown(5, 5, 4));  // the player's step under the cap
            Assert.False(WatchWarpCap.ForceInstantStepDown(7, 7, 6));  // no cap: stock's ease
            Assert.False(WatchWarpCap.ForceInstantStepDown(4, 5, 5));  // a climb
        }

        // catches: an eased step down already under way when the cap tightens, which the index
        // check alone cannot see (the index reads the lower rung at once).
        [Fact]
        public void EasedStepDown_AboveTheCap_IsFinished_NeverAClimb()
        {
            Assert.True(WatchWarpCap.ShouldFinishEasedStepDown(40000f, 5, 5, StockRates));
            Assert.True(WatchWarpCap.ShouldFinishEasedStepDown(5000f, 4, 5, StockRates));
            Assert.False(WatchWarpCap.ShouldFinishEasedStepDown(1000f, 5, 5, StockRates));
            Assert.False(WatchWarpCap.ShouldFinishEasedStepDown(400f, 5, 5, StockRates));   // climbing into it
            Assert.False(WatchWarpCap.ShouldFinishEasedStepDown(40000f, 6, 5, StockRates)); // the index check's case
            Assert.False(WatchWarpCap.ShouldFinishEasedStepDown(40000f, 7, 7, StockRates)); // no cap in force
            Assert.False(WatchWarpCap.ShouldFinishEasedStepDown(40000f, 5, 5, null));
        }

        // catches: the Prefix losing its instantChange hook (the instant step is the fix above).
        [Fact]
        public void RatePatch_Prefix_CanMakeTheStepInstant()
        {
            MethodInfo prefix = typeof(WatchWarpCapRatePatch).GetMethod("Prefix", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(prefix);
            ParameterInfo instant = Array.Find(prefix.GetParameters(), p => p.Name == "instantChange");
            Assert.NotNull(instant);
            Assert.True(instant.ParameterType.IsByRef);
            MethodBase target = InvokeTargetMethod(typeof(WatchWarpCapRatePatch));
            Assert.Contains(target.GetParameters(), p => p.Name == "instantChange");
        }

        private static MethodBase InvokeTargetMethod(Type patch)
        {
            MethodInfo m = patch.GetMethod("TargetMethod", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(m);
            return (MethodBase)m.Invoke(null, null);
        }
    }
}
