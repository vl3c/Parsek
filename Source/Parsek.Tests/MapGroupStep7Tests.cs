using System;
using System.Collections.Generic;
using Parsek.Display;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Map lines by section, step 7 (docs/dev/design-map-lines-by-section.md 3.4, 3.5, 7.4 row 7):
    /// the stay ellipse with no stock line, the forward arcs' head clip on the UTs taken at
    /// sampling, the stay conics a stay ellipse leaves out of the arc selection, and the stay
    /// ellipse's cache key and log lines. The leg-less entry is Driver wiring, held by
    /// <see cref="MapGroupDrawGateTests"/> and its mutations.
    /// </summary>
    public class MapGroupStep7Tests
    {
        private static readonly Func<string, RecordingOptimizer.BodyFacts> Facts = RecordingOptimizer.StockBodyFacts;

        // A Kerbin orbit group [100, 1000) whose closing orbit change starts its first burn at 900.
        private static MapLineGroup Stay(ProfileOrbit start = default(ProfileOrbit), bool closing = true)
            => new MapLineGroup
            {
                Index = 2, StartUT = 100, EndUT = 1000, Rule = MapGroupRule.Orbit, Phase = ProfilePhaseKind.Orbit,
                Body = "Kerbin", StartOrbit = start,
                ClosingManeuver = closing ? MapLineFixtures.Man(ProfileBurnKind.PlaneChange, 900, 960) : null,
            };

        private static OrbitSegment Park(double start, double end, double sma = 700000)
            => MapLineFixtures.Conic(start, end, sma);

        private static GhostTrajectoryPolylineRenderer.StayStockRead NoVessel(bool ever)
            => new GhostTrajectoryPolylineRenderer.StayStockRead
            {
                MemberId = "m", Pid = 0u, NoMapVesselEver = ever,
                StaySma = double.NaN, StayEcc = double.NaN, LiveSma = double.NaN, LiveEcc = double.NaN,
            };

        private static GhostTrajectoryPolylineRenderer.StayStockRead Vessel(bool boundsHoldHead,
            uint stockLinePid = 0u, OrbitSegment stay = default(OrbitSegment), double liveSma = double.NaN,
            double liveEcc = double.NaN, bool fallback = false)
            => new GhostTrajectoryPolylineRenderer.StayStockRead
            {
                MemberId = "m", Pid = 77u, FallbackFact = fallback, BoundsHoldHead = boundsHoldHead,
                StockLinePid = stockLinePid, StayConic = stay,
                StaySma = stockLinePid != 0u ? stay.semiMajorAxis : double.NaN,
                StayEcc = stockLinePid != 0u ? stay.eccentricity : double.NaN,
                LiveSma = liveSma, LiveEcc = liveEcc,
            };

        private static GhostTrajectoryPolylineRenderer.StayEllipsePlan Plan(MapLineGroup g, List<OrbitSegment> segs,
            double head, GhostTrajectoryPolylineRenderer.StayStockRead read)
            => GhostTrajectoryPolylineRenderer.DecideStayEllipse(g, segs, head, read, Facts);

        // catches (3.5): a crashed ghost on its parking orbit (no map vessel, none can come) left
        // with no ellipse, or with one taken from another conic than the stay piece's.
        [Fact]
        public void StayEllipse_DrawnWithNoMapVessel()
        {
            var segs = new List<OrbitSegment> { Park(100, 400) };
            var plan = Plan(Stay(), segs, 250, NoVessel(true));
            Assert.True(plan.Draw);
            Assert.True(plan.HasStayOrbit);
            Assert.Equal(0, plan.PieceIndex);
            Assert.Equal(700000, plan.StayOrbit.semiMajorAxis);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseNoMapVessel, plan.Reason);

            // A pid of 0 whose ending will get a map vessel (pending): stock will draw it.
            var pending = Plan(Stay(), segs, 250, NoVessel(false));
            Assert.False(pending.Draw);
            Assert.True(pending.HasStayOrbit);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseMapVesselPending, pending.Reason);
        }

        // catches (3.5 "no double with stock"): an ellipse drawn over stock's own full stay, or
        // over a map vessel line with an arc fallback fact (an overlap instance, a loop shift).
        [Fact]
        public void StayEllipse_NotDrawnWhenStockHoldsTheHead()
        {
            var segs = new List<OrbitSegment> { Park(100, 400) };
            var full = Plan(Stay(), segs, 250, Vessel(true, 77u, segs[0], 700000, 0.001));
            Assert.False(full.Draw);
            Assert.True(full.HasStayOrbit);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseStockLine, full.Reason);

            // A stock line the stay test did not count as full (bounds hold the head): stock's.
            var clipped = Plan(Stay(), segs, 250, Vessel(true));
            Assert.False(clipped.Draw);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseStockLine, clipped.Reason);

            var fallback = Plan(Stay(), segs, 250, Vessel(false, fallback: true));
            Assert.False(fallback.Draw);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseFallbackFact, fallback.Reason);
        }

        // catches (3.5): a head on a traced stretch of the stay (stock's line hides there) left with
        // no ellipse, or given an ellipse from a conic outside the stay piece.
        [Fact]
        public void StayEllipse_DrawnOnATracedStretch()
        {
            // The head at 300 is on traced points between two conics; the piece's first stay conic
            // starts at 400 (inside the piece), the falling conic before it is not a stay.
            var segs = new List<OrbitSegment>
            {
                MapLineFixtures.Conic(20, 90, 450000, ecc: 0.5), Park(400, 600), Park(1000, 1200, 720000),
            };
            var plan = Plan(Stay(), segs, 300, Vessel(false));
            Assert.True(plan.Draw);
            Assert.Equal(1, plan.PieceIndex);
            Assert.Equal(700000, plan.StayOrbit.semiMajorAxis);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseTracedStretch, plan.Reason);

            // No stay conic in the piece: the group's start orbit, when stored and a stay.
            var startOrbit = MapLineFixtures.InOrbit();
            startOrbit.Elements = Park(0, 0, 690000);
            var fromStart = Plan(Stay(startOrbit), new List<OrbitSegment>(), 300, Vessel(false));
            Assert.True(fromStart.Draw);
            Assert.Equal(-1, fromStart.PieceIndex);
            Assert.Equal(690000, fromStart.StayOrbit.semiMajorAxis);

            // A stay conic on another body is not this group's stay: at the head it is an open
            // piece, and on a traced stretch it is passed over.
            var mun = new List<OrbitSegment> { MapLineFixtures.Conic(100, 400, 700000, body: "Mun") };
            var munAtHead = Plan(Stay(), mun, 250, NoVessel(true));
            Assert.False(munAtHead.Draw);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseOpenPiece, munAtHead.Reason);
            var munAhead = new List<OrbitSegment> { MapLineFixtures.Conic(400, 600, 700000, body: "Mun") };
            var passedOver = Plan(Stay(), munAhead, 300, NoVessel(true));
            Assert.False(passedOver.Draw);
            Assert.False(passedOver.HasStayOrbit);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseNoElements, passedOver.Reason);
        }

        // catches (3.5, Q1 (b)): a stay piece with no bound, clear stored elements drawing an
        // ellipse anyway (from a falling conic, from the next group's conic or from a measured
        // orbit with no node), instead of only its traced line ahead.
        [Fact]
        public void StayEllipse_NoElements_DrawsTheTracedLineAhead()
        {
            var segs = new List<OrbitSegment>
            {
                MapLineFixtures.Conic(20, 90, 450000, ecc: 0.5), Park(1000, 1200, 720000),
            };
            var none = Plan(Stay(), segs, 300, NoVessel(true));
            Assert.False(none.Draw);
            Assert.False(none.HasStayOrbit);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseNoElements, none.Reason);

            // The measured tier carries no node, argument of periapsis or anomaly: refused.
            var measured = MapLineFixtures.InOrbit(tier: ProfileEvidenceTier.Measured);
            var refused = Plan(Stay(measured), segs, 300, NoVessel(true));
            Assert.False(refused.Draw);
            Assert.False(refused.HasStayOrbit);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseMeasuredOnly, refused.Reason);

            // With no ellipse the window keeps the traced line ahead (no stay drawn as an ellipse).
            var window = new ForwardRenderWindow.ForwardWindow
            {
                Reason = ForwardRenderWindow.ForwardStopReason.EndOfData, CurrentIndex = 0,
                StopUT = double.PositiveInfinity, RunStartUT = double.NegativeInfinity,
            };
            var run = GhostTrajectoryPolylineRenderer.DecideForwardRunWindow(window, Stay(), segs, 300, 1200, null,
                none.Draw);
            Assert.True(run.Draw);
            Assert.False(run.StayEllipse);
        }

        // catches (3.3 / 3.5 not-live frames): the stay drawn twice (stock's full stay and this
        // ellipse) or not at all on a frame the live orbit is another conic: the ellipse draws
        // exactly when the arc Prefix refuses the full stay (IsSameConicShape on the same reads).
        [Fact]
        public void StayEllipse_NotLive_DrawsTheEllipseOnlyWhileThePrefixRefusesTheStay()
        {
            OrbitSegment stay = Park(100, 400);
            var segs = new List<OrbitSegment> { stay };
            var stale = Plan(Stay(), segs, 250, Vessel(true, 77u, stay, 8200000, 0.01));
            Assert.True(stale.Draw);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseStockNotLive, stale.Reason);
            Assert.False(MapLineGroups.IsSameConicShape(stay.semiMajorAxis, stay.eccentricity, 8200000, 0.01));

            var live = Plan(Stay(), segs, 250, Vessel(true, 77u, stay, 700000, 0.001));
            Assert.False(live.Draw);
            Assert.True(MapLineGroups.IsSameConicShape(stay.semiMajorAxis, stay.eccentricity, 700000, 0.001));

            // A live orbit that could not be read is not one the Prefix draws whole: no ellipse.
            var unread = Plan(Stay(), segs, 250, Vessel(true, 77u, stay));
            Assert.False(unread.Draw);

            // With a stock full stay the ellipse is the conic the stay test read.
            OrbitSegment read = Park(100, 400, 700010);
            var fromRead = Plan(Stay(), segs, 250, Vessel(true, 77u, read, 8200000, 0.01));
            Assert.Equal(700010, fromRead.StayOrbit.semiMajorAxis);
        }

        // catches (mirror: stay entered vs left; arriving vs leaving burn): an ellipse before the
        // stay begins (the arriving burn) or once the closing orbit change has begun (the leaving
        // burn, drawn from the head as an open leg, 3.2), and a falling conic at the head read as a
        // stay (an open piece, drawn as the current arc from the head, 3.4).
        [Fact]
        public void StayEllipse_OnlyInsideTheStayPiece()
        {
            var segs = new List<OrbitSegment> { Park(100, 900), Park(960, 1000, 720000) };
            Assert.True(Plan(Stay(), segs, 100, NoVessel(true)).Draw); // entered: the first instant
            Assert.True(Plan(Stay(), segs, 899.9, NoVessel(true)).Draw);
            var arriving = Plan(Stay(), segs, 99.9, NoVessel(true));
            Assert.False(arriving.Draw);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseOrbitChange, arriving.Reason);
            var leaving = Plan(Stay(), segs, 900, NoVessel(true));
            Assert.False(leaving.Draw);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseOrbitChange, leaving.Reason);
            // With no closing maneuver the piece runs to the group end.
            Assert.True(Plan(Stay(closing: false), segs, 980, NoVessel(true)).Draw);

            var fall = new List<OrbitSegment> { MapLineFixtures.Conic(100, 400, 450000, ecc: 0.5) };
            var open = Plan(Stay(), fall, 250, NoVessel(true));
            Assert.False(open.Draw);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseOpenPiece, open.Reason);

            var notOrbit = Plan(new MapLineGroup { Rule = MapGroupRule.Fall, StartUT = 0, EndUT = 1000 }, segs, 250, NoVessel(true));
            Assert.False(notOrbit.Draw);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseNotOrbit, notOrbit.Reason);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseNotOrbit, Plan(null, segs, 250, NoVessel(true)).Reason);
        }

        // catches (3.4): a stay conic drawn as a forward arc on top of the stay's ellipse (stock's
        // or this pass's), the head's own conic included; the orbit change ahead still selected.
        [Fact]
        public void SelectForwardArcs_InsideADrawnStay_LeavesTheStayConicsOut()
        {
            var segs = new List<OrbitSegment>
            {
                Park(100, 200), Park(200, 300, 700020), Park(300, 400, 720000),
            };
            var all = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(segs, 150, 1000, 150, null);
            Assert.Equal(new[] { 1, 2 }, all.ToArray());
            var skipped = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(segs, 150, 1000, 150, null,
                includeCurrentArc: true, skipStayOrbit: true, stayOrbit: segs[0]);
            Assert.Equal(new[] { 2 }, skipped.ToArray());
            var current = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(segs, 150, 1000, 150, null,
                includeCurrentArc: true);
            Assert.Equal(new[] { 0, 1, 2 }, current.ToArray());
        }

        // catches (3.4): sample UTs that do not follow Kepler's equation (so a head clip lands off
        // the head), that do not start at the arc's start, or that are not sorted.
        [Fact]
        public void FillArcSampleUTs_Elliptic_FollowsKepler()
        {
            const double e = 0.2, n = 0.001, start = 100;
            double[] uts = new double[10];
            Assert.True(GhostTrajectoryPolylineRenderer.FillArcSampleUTs(-0.5, 2.0, e, n, start, uts, 10));
            Assert.Equal(start, uts[0], 9);
            double step = 2.5 / 9;
            for (int i = 1; i < 10; i++)
            {
                Assert.True(uts[i] > uts[i - 1]);
                // Solve Kepler at the UT and get back the sample's anomaly.
                double m = (-0.5 - e * Math.Sin(-0.5)) + n * (uts[i] - start);
                double ea = m;
                for (int k = 0; k < 50; k++) ea -= (ea - e * Math.Sin(ea) - m) / (1 - e * Math.Cos(ea));
                Assert.Equal(-0.5 + step * i, ea, 9);
            }
        }

        [Fact]
        public void FillArcSampleUTs_Hyperbolic_FollowsKepler()
        {
            const double e = 1.5, n = 0.002, start = 5000;
            double[] uts = new double[7];
            Assert.True(GhostTrajectoryPolylineRenderer.FillArcSampleUTs(-1.0, 1.2, e, n, start, uts, 7));
            Assert.Equal(start, uts[0], 9);
            double step = 2.2 / 6;
            for (int i = 1; i < 7; i++)
            {
                Assert.True(uts[i] > uts[i - 1]);
                double m = (e * Math.Sinh(-1.0) + 1.0) + n * (uts[i] - start);
                double h = Math.Log(m / e + Math.Sqrt((m / e) * (m / e) + 1));
                for (int k = 0; k < 50; k++) h -= (e * Math.Sinh(h) - h - m) / (e * Math.Cosh(h) - 1);
                Assert.Equal(-1.0 + step * i, h, 9);
            }
        }

        // catches: sample UTs written for an input that cannot give them (the arc then draws whole).
        [Fact]
        public void FillArcSampleUTs_RefusesWhatCannotBeTimed()
        {
            double[] uts = new double[4];
            Assert.False(GhostTrajectoryPolylineRenderer.FillArcSampleUTs(0, 1, 1.0, 0.001, 0, uts, 4));
            Assert.False(GhostTrajectoryPolylineRenderer.FillArcSampleUTs(0, 1, 0.1, 0, 0, uts, 4));
            Assert.False(GhostTrajectoryPolylineRenderer.FillArcSampleUTs(1, 1, 0.1, 0.001, 0, uts, 4));
            Assert.False(GhostTrajectoryPolylineRenderer.FillArcSampleUTs(2, 1, 0.1, 0.001, 0, uts, 4));
            Assert.False(GhostTrajectoryPolylineRenderer.FillArcSampleUTs(double.NaN, 1, 0.1, 0.001, 0, uts, 4));
            Assert.False(GhostTrajectoryPolylineRenderer.FillArcSampleUTs(0, 1, 0.1, 0.001, 0, uts, 5));
            Assert.False(GhostTrajectoryPolylineRenderer.FillArcSampleUTs(0, 1, 0.1, 0.001, 0, null, 4));
            Assert.False(GhostTrajectoryPolylineRenderer.FillArcSampleUTs(0, 1, 0.1, double.PositiveInfinity, 0, uts, 4));
        }

        // catches (3.4, mirror: head before the run vs past it): the head's arc drawn whole, an arc
        // ahead clipped, or a clip with no group (C8: today's whole arc).
        [Fact]
        public void DecideForwardArcDrawStart_DrawsFromTheHeadWithAGroupOnly()
        {
            double[] uts = { 100, 110, 120, 130, 140, 150, 160, 170, 180, 190 };
            Assert.Equal(3, GhostTrajectoryPolylineRenderer.DecideForwardArcDrawStart(true, uts, 135));
            Assert.Equal(3, GhostTrajectoryPolylineRenderer.DecideForwardArcDrawStart(true, uts, 130));
            Assert.Equal(0, GhostTrajectoryPolylineRenderer.DecideForwardArcDrawStart(true, uts, 50)); // ahead
            Assert.Equal(8, GhostTrajectoryPolylineRenderer.DecideForwardArcDrawStart(true, uts, 500)); // past: two samples
            Assert.Equal(0, GhostTrajectoryPolylineRenderer.DecideForwardArcDrawStart(false, uts, 135));
            Assert.Equal(0, GhostTrajectoryPolylineRenderer.DecideForwardArcDrawStart(true, null, 135));
            Assert.Equal(0, GhostTrajectoryPolylineRenderer.DecideForwardArcDrawStart(true, uts, double.NaN));
        }

        // catches (3.5 cache key): a stay ellipse resampled for a move that does not change it (the
        // anomaly, the epoch, the span) or kept for one that does (shape, plane, body).
        [Fact]
        public void StayElementsHash_IsTheEllipsesShapeAndPlaceOnly()
        {
            OrbitSegment a = MapLineFixtures.Conic(100, 400, 700000, inc: 5, argPe: 30);
            OrbitSegment moved = a;
            moved.startUT = 900; moved.endUT = 1200; moved.epoch = 900; moved.meanAnomalyAtEpoch = 2.5;
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayElementsHash(a), GhostTrajectoryPolylineRenderer.StayElementsHash(moved));
            foreach (Func<OrbitSegment, OrbitSegment> change in new Func<OrbitSegment, OrbitSegment>[]
            {
                s => { s.semiMajorAxis += 1; return s; }, s => { s.eccentricity += 1e-6; return s; },
                s => { s.inclination += 0.01; return s; }, s => { s.longitudeOfAscendingNode += 0.01; return s; },
                s => { s.argumentOfPeriapsis += 0.01; return s; }, s => { s.bodyName = "Mun"; return s; },
            })
                Assert.NotEqual(GhostTrajectoryPolylineRenderer.StayElementsHash(a),
                    GhostTrajectoryPolylineRenderer.StayElementsHash(change(a)));

            var k1 = new GhostTrajectoryPolylineRenderer.StayEllipseKey { GroupIndex = 2, PieceIndex = 0, ElementsHash = 5 };
            Assert.True(k1.SameAs(k1));
            Assert.False(k1.SameAs(new GhostTrajectoryPolylineRenderer.StayEllipseKey { GroupIndex = 3, PieceIndex = 0, ElementsHash = 5 }));
            Assert.False(k1.SameAs(new GhostTrajectoryPolylineRenderer.StayEllipseKey { GroupIndex = 2, PieceIndex = 1, ElementsHash = 5 }));
            Assert.False(k1.SameAs(new GhostTrajectoryPolylineRenderer.StayEllipseKey { GroupIndex = 2, PieceIndex = 0, ElementsHash = 6 }));
        }

        // catches (3.5): the stay ellipse's forwardArcCache key colliding with the run arcs' or the
        // boundary-overlap secondary's, or the dump unable to name its recording.
        [Fact]
        public void StayEllipseDictKey_IsItsOwnNamespace()
        {
            string key = GhostTrajectoryPolylineRenderer.StayEllipseDictKey("rec1");
            Assert.NotEqual("rec1", key);
            Assert.NotEqual(GhostTrajectoryPolylineRenderer.ForwardArcDictKey("rec1", true), key);
            Assert.True(GhostTrajectoryPolylineRenderer.IsStayEllipseDictKey(key, out string id));
            Assert.Equal("rec1", id);
            Assert.False(GhostTrajectoryPolylineRenderer.IsStayEllipseDictKey("rec1", out id));
            Assert.Equal("rec1", id);
            Assert.False(GhostTrajectoryPolylineRenderer.IsStayEllipseDictKey(
                GhostTrajectoryPolylineRenderer.ForwardArcDictKey("rec1", true), out _));
            Assert.False(GhostTrajectoryPolylineRenderer.IsForwardSecondaryDictKey(key, out _));

            // The map-geometry dump names every cached arc's recording, the stay ellipse's too.
            Assert.Equal("rec1", GhostTrajectoryPolylineRenderer.CachedForwardArcOwner(key, out bool secondary));
            Assert.False(secondary);
            Assert.Equal("rec1", GhostTrajectoryPolylineRenderer.CachedForwardArcOwner("rec1", out secondary));
            Assert.False(secondary);
            Assert.Equal("rec1", GhostTrajectoryPolylineRenderer.CachedForwardArcOwner(
                GhostTrajectoryPolylineRenderer.ForwardArcDictKey("rec1", true), out secondary));
            Assert.True(secondary);
        }

        // catches (3.5): a stay ellipse drawn without the elements it needs: a stock Orbit that
        // is not an ellipse, a missing orbit or a buffer too short to close the ellipse. (The
        // ellipse's points come from the stock Orbit and its body, so they are the in-game
        // tests' and FRM-3's to read.)
        [Fact]
        public void SampleFullRevolution_RefusesWhatIsNotAnEllipse()
        {
            var buffer = new Vector3d[180];
            buffer[0] = new Vector3d(1, 2, 3);
            Assert.False(OrbitArcSampler.SampleFullRevolution(new Orbit { eccentricity = 1.5 }, buffer).Sampled);
            Assert.False(OrbitArcSampler.SampleFullRevolution(new Orbit { eccentricity = 1.0 }, buffer).Sampled);
            Assert.False(OrbitArcSampler.SampleFullRevolution(new Orbit { eccentricity = double.NaN }, buffer).Sampled);
            Assert.False(OrbitArcSampler.SampleFullRevolution(null, buffer).Sampled);
            Assert.False(OrbitArcSampler.SampleFullRevolution(new Orbit { eccentricity = 0.1 }, new Vector3d[1]).Sampled);
            Assert.Equal(1.0, buffer[0].x);
            Assert.Equal(2.0, buffer[0].y);
            Assert.Equal(3.0, buffer[0].z);
            Assert.Equal(0.0, buffer[1].x);
        }

        // catches (7.1): the step 7 lines printed with a culture's decimal comma (a lane reads them).
        [Fact]
        public void Step7Lines_AreInvariant()
        {
            var prior = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                Assert.Equal("Forward arc clipped: rec=r1 key=0,1|3 arc=1 from=2186.6 drawStart=40 m=180",
                    GhostTrajectoryPolylineRenderer.FormatForwardArcClipLine(new GhostTrajectoryPolylineRenderer.ForwardArcClipLogState
                    {
                        RecordingId = "r1", Key = "0,1|3", ArcIndex = 1, From = 2186.61, DrawStart = 40, PointCount = 180,
                    }));
                var s = new GhostTrajectoryPolylineRenderer.StayEllipseLogState
                {
                    RecordingId = "r1", GroupIndex = 2, PieceIndex = -1,
                    Reason = GhostTrajectoryPolylineRenderer.StayEllipseNoMapVessel,
                };
                Assert.Equal("Stay ellipse drawn: rec=r1 group=2 piece=-1 tier=stored reason=no-map-vessel",
                    GhostTrajectoryPolylineRenderer.FormatStayEllipseDrawnLine(s));
                s.Reason = GhostTrajectoryPolylineRenderer.StayEllipseMeasuredOnly;
                Assert.Equal("Stay ellipse refused: rec=r1 group=2 reason=measured-only",
                    GhostTrajectoryPolylineRenderer.FormatStayEllipseRefusedLine(s));
                s.Reason = "fallback:loop";
                Assert.Equal("Forward pass skipped (no legs, no group): rec=r1 src=fallback:loop",
                    GhostTrajectoryPolylineRenderer.FormatLeglessFallbackLine(s));
            }
            finally { System.Threading.Thread.CurrentThread.CurrentCulture = prior; }
        }
    }
}
