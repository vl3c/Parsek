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

        private static GhostTrajectoryPolylineRenderer.StayStockRead Vessel(bool lineShows,
            uint stockLinePid = 0u, OrbitSegment stay = default(OrbitSegment), double liveSma = double.NaN,
            double liveEcc = double.NaN, bool fallback = false)
            => new GhostTrajectoryPolylineRenderer.StayStockRead
            {
                MemberId = "m", Pid = 77u, FallbackFact = fallback, StockLineShows = lineShows,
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

            // A stock line that shows and that the stay test did not count as full: stock's.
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

        // catches (review of 163ffd584, the blocker): a head on a traced stretch between two
        // display-equivalent conics, where the map display carries the bounds across the gap and
        // the step 6 stay test counts the conic before it, read as stock's full stay although a
        // drawn leg hides the stock line there: no line, no ellipse, and the stay's later conic
        // dropped from the arcs. The line's own predicates decide that it is hidden, so the
        // forward pass draws the ellipse and the conic after the gap is left to it.
        [Fact]
        public void StayEllipse_TracedStretchInsideCarriedBounds_IsDrawn()
        {
            var segs = new List<OrbitSegment> { Park(100, 300), Park(400, 600) };
            Assert.True(TrajectoryMath.TryGetOrbitWindowForMapDisplay(segs, 350, out _, out double bs, out double be,
                out _, out _, out bool carried));
            Assert.True(carried);
            Assert.Equal(100, bs);
            Assert.Equal(600, be);
            Assert.True(GhostTrajectoryPolylineRenderer.DecideStockLineFullAtHead(Stay(), segs, 350,
                default(MapLineGroups.ArcPidFacts), true, bs, be, Facts, out _, out _, out _));

            // The leg drawn at the head hides the stock line (the Postfix's polyline-owns branch).
            var facts = new GhostTrajectoryPolylineRenderer.StockLineShowFacts
            {
                HeadLegDraws = true, AppliedBoundsFound = true, AppliedStartUT = bs, AppliedEndUT = be,
                DirectorDriveActive = true,
            };
            bool shows = GhostTrajectoryPolylineRenderer.DecideStockLineShowsAtHead(facts, 350);
            Assert.False(shows);

            var plan = Plan(Stay(), segs, 350, Vessel(shows));
            Assert.True(plan.Draw);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseTracedStretch, plan.Reason);
            Assert.Equal(0, plan.PieceIndex);

            var window = ForwardRenderWindow.ComputeForwardWindow(segs, 350,
                b => b == "Kerbin" ? 3.5316e12 : double.NaN, 1000, 100);
            var run = GhostTrajectoryPolylineRenderer.DecideForwardRunWindow(window, Stay(), segs, 350, 1000, null,
                plan.Draw);
            Assert.True(run.Draw);
            Assert.True(run.StayEllipse);
            // The ellipse draws the stay, so its conic after the gap is not drawn again as an arc.
            var arcs = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(segs, run.From, run.Stop, 350, null,
                false, run.StayEllipse && plan.HasStayOrbit, plan.StayOrbit);
            Assert.Empty(arcs);

            // The same carried bounds with no leg at the head (a gap with no traced points): the
            // line shows, the stay test's full stay stands and no ellipse is drawn.
            facts.HeadLegDraws = false;
            Assert.True(GhostTrajectoryPolylineRenderer.DecideStockLineShowsAtHead(facts, 350));
            var stock = Plan(Stay(), segs, 350, Vessel(true, 77u, segs[0], 700000, 0.001));
            Assert.False(stock.Draw);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseStockLine, stock.Reason);
        }

        // catches (review note 2, the mirror): visible bounds that miss the head while the
        // body-frame bounds hold it and no leg draws, where the Postfix's visible-body-frame branch
        // shows the line, read as a traced stretch (stock line and ellipse both drawn); and every
        // other branch of the Postfix read in another order than its own.
        [Fact]
        public void DecideStockLineShowsAtHead_FollowsTheLinePostfixsBranches()
        {
            var f = new GhostTrajectoryPolylineRenderer.StockLineShowFacts();
            Func<GhostTrajectoryPolylineRenderer.StockLineShowFacts, double, bool> shows =
                GhostTrajectoryPolylineRenderer.DecideStockLineShowsAtHead;

            // No bounds at all: the terminal branch shows unless the Director tracks the vessel.
            Assert.True(shows(f, 500));
            f.DirectorTracking = true;
            Assert.False(shows(f, 500));
            f.DirectorTracking = false;

            // The mirror: no applied bounds, body-frame bounds hold the head: visible-body-frame.
            f.BodyFrameBoundsFound = true; f.BodyFrameStartUT = 100; f.BodyFrameEndUT = 600;
            Assert.True(shows(f, 350));
            Assert.False(Plan(Stay(), new List<OrbitSegment> { Park(100, 300) }, 350, Vessel(shows(f, 350))).Draw);

            // Applied bounds that miss the head inside the body frame: stale segment, hidden.
            f.AppliedBoundsFound = true; f.AppliedStartUT = 400; f.AppliedEndUT = 600;
            Assert.False(shows(f, 350));
            // Applied bounds that hold the head (end inclusive, as the Postfix reads them).
            f.AppliedStartUT = 100; f.AppliedEndUT = 350;
            Assert.True(shows(f, 350));

            // Outside the body frame: hidden, unless a parking hold keeps a finite ellipse past its end.
            f.BodyFrameEndUT = 300; f.AppliedEndUT = 300;
            Assert.False(shows(f, 350));
            f.ParkingHoldActive = true;
            Assert.False(shows(f, 350));
            f.LiveOrbitFiniteElliptical = true;
            Assert.True(shows(f, 350));
            Assert.False(shows(f, 50)); // before the start a hold never shows it

            // The Director's drive with applied bounds holding the head shows it before the body frame.
            f = new GhostTrajectoryPolylineRenderer.StockLineShowFacts
            {
                AppliedBoundsFound = true, AppliedStartUT = 100, AppliedEndUT = 600, DirectorDriveActive = true,
                BodyFrameBoundsFound = true, BodyFrameStartUT = 700, BodyFrameEndUT = 800,
            };
            Assert.True(shows(f, 350));
            f.DirectorDriveActive = false;
            Assert.False(shows(f, 350));

            // A TracedPath or a drawn leg hides it before anything else.
            f.DirectorDriveActive = true;
            f.TracedPathOwned = true;
            Assert.False(shows(f, 350));
            f.TracedPathOwned = false;
            f.HeadLegDraws = true;
            Assert.False(shows(f, 350));
        }

        // catches (todo MAP-STAY-TEST-IGNORES-BELOW-ATMOSPHERE-HIDE): a map vessel below the
        // atmosphere top read as showing its stock line, so the stay test counted stock's full
        // stay and the forward pass drew no ellipse while the Postfix hid the line. The Postfix
        // checks the atmosphere before the Director's show, so the decision must too.
        [Fact]
        public void DecideStockLineShowsAtHead_BelowAtmosphere_HidesBeforeTheDirectorsShow()
        {
            var f = new GhostTrajectoryPolylineRenderer.StockLineShowFacts
            {
                AppliedBoundsFound = true, AppliedStartUT = 100, AppliedEndUT = 600, DirectorDriveActive = true,
            };
            Assert.True(GhostTrajectoryPolylineRenderer.DecideStockLineShowsAtHead(f, 350));
            f.BelowAtmosphere = true;
            Assert.False(GhostTrajectoryPolylineRenderer.DecideStockLineShowsAtHead(f, 350));

            // Every other branch hides too (the terminal branch, a body-frame stretch, a parking hold).
            var terminal = new GhostTrajectoryPolylineRenderer.StockLineShowFacts { BelowAtmosphere = true };
            Assert.False(GhostTrajectoryPolylineRenderer.DecideStockLineShowsAtHead(terminal, 350));
            var hold = new GhostTrajectoryPolylineRenderer.StockLineShowFacts
            {
                BelowAtmosphere = true, BodyFrameBoundsFound = true, BodyFrameStartUT = 100, BodyFrameEndUT = 300,
                ParkingHoldActive = true, LiveOrbitFiniteElliptical = true,
            };
            Assert.False(GhostTrajectoryPolylineRenderer.DecideStockLineShowsAtHead(hold, 350));

            // A closed conic stored over a period counts as a full stay whatever its periapsis;
            // one that dips into the air is no stay conic, so with its stock line hidden nothing
            // stands for it as a stay (no ellipse: an open piece) and the forward pass draws the
            // line ahead instead of skipping it as stock's full stay.
            var dipping = new List<OrbitSegment> { MapLineFixtures.Conic(100, 600, 650000, 0.05) };
            var plan = Plan(Stay(), dipping, 350, Vessel(false));
            Assert.False(plan.Draw);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseOpenPiece, plan.Reason);
        }

        // catches (todo MAP-STAY-FULL-NOT-CUT-AT-CLOSING-BURN): a stored stay conic that overlaps
        // the closing orbit change kept stock's full stay ellipse past the change's first burn,
        // where the forward pass's stay ellipse already stopped (orbit-change). Both now cut at
        // the same instant, the stay piece's end.
        [Fact]
        public void StockFullStay_CutAtTheClosingBurnsStart_LikeTheStayEllipse()
        {
            var g = Stay();
            Assert.Equal(900, MapLineGroups.StayPieceEndUT(g));
            var segs = new List<OrbitSegment> { Park(100, 1000) };

            Assert.True(GhostTrajectoryPolylineRenderer.DecideStockLineFullAtHead(g, segs, 850,
                default(MapLineGroups.ArcPidFacts), true, 100, 1000, Facts, out _, out _, out _));
            Assert.False(GhostTrajectoryPolylineRenderer.DecideStockLineFullAtHead(g, segs, 950,
                default(MapLineGroups.ArcPidFacts), true, 100, 1000, Facts, out _, out _, out _));
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseOrbitChange,
                Plan(g, segs, 950, Vessel(true)).Reason);

            // The arc clip past the burn's start is drawn from the head, not whole.
            MapArcClip past = MapLineGroups.ResolveArcClip(100, 1000, 950, g, double.NaN, false, true);
            Assert.Equal(MapArcClipMode.Open, past.Mode);
            Assert.Equal(950, past.From);
            Assert.Equal(MapArcClipMode.FullEllipse,
                MapLineGroups.ResolveArcClip(100, 1000, 850, g, double.NaN, false, true).Mode);

            // No closing change: the stay runs to the group's end.
            var open = Stay(closing: false);
            Assert.Equal(1000, MapLineGroups.StayPieceEndUT(open));
            Assert.Equal(MapArcClipMode.FullEllipse,
                MapLineGroups.ResolveArcClip(100, 1000, 950, open, double.NaN, false, true).Mode);
            Assert.True(double.IsNaN(MapLineGroups.StayPieceEndUT(null)));
        }

        // catches: the Postfix and the stay test reading "below the atmosphere" two ways (one
        // predicate serves both): strictly below the atmosphere top, only on a body with an
        // atmosphere, never with no body or no orbit.
        [Fact]
        public void IsOrbitLineBelowAtmosphere_IsStrictlyBelowTheTopOfAnAtmosphere()
        {
            Assert.True(GhostMapPresence.IsBelowAtmosphereTop(true, 70000, 69999));
            Assert.False(GhostMapPresence.IsBelowAtmosphereTop(true, 70000, 70000));
            Assert.False(GhostMapPresence.IsBelowAtmosphereTop(true, 70000, 80000));
            Assert.False(GhostMapPresence.IsBelowAtmosphereTop(false, 70000, 1000));
        }

        // catches (3.5, Q1 (b)): a stay piece with no bound, clear stored elements drawing an
        // ellipse anyway (from a falling conic, from the next group's conic or from a measured
        // orbit it cannot place), instead of only its traced line ahead.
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

            // A measured orbit the stay decision cannot lower (here no initial-rotation source):
            // refused (the measured tier's own cells are MeasuredStayDecisionTests).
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

        // catches (review of 163ffd584, s3): a stay ellipse reused for another key (never
        // resampled when the piece or the elements change), or resampled on a steady key.
        [Fact]
        public void StayEllipseUpToDate_OnlyForItsOwnKey()
        {
            var key = new GhostTrajectoryPolylineRenderer.StayEllipseKey { GroupIndex = 2, PieceIndex = 0, ElementsHash = 5 };
            var set = new GhostTrajectoryPolylineRenderer.ForwardArcSet
            {
                arcs = new GhostTrajectoryPolylineRenderer.ForwardArc[0], hasStayKey = true, stayKey = key,
            };
            Assert.True(GhostTrajectoryPolylineRenderer.StayEllipseUpToDate(true, set, key));
            var piece = key; piece.PieceIndex = 1;
            var elements = key; elements.ElementsHash = 6;
            var group = key; group.GroupIndex = 3;
            Assert.False(GhostTrajectoryPolylineRenderer.StayEllipseUpToDate(true, set, piece));
            Assert.False(GhostTrajectoryPolylineRenderer.StayEllipseUpToDate(true, set, elements));
            Assert.False(GhostTrajectoryPolylineRenderer.StayEllipseUpToDate(true, set, group));
            Assert.False(GhostTrajectoryPolylineRenderer.StayEllipseUpToDate(false, set, key));
            var runArcs = set; runArcs.hasStayKey = false;
            Assert.False(GhostTrajectoryPolylineRenderer.StayEllipseUpToDate(true, runArcs, key));
            var noArcs = set; noArcs.arcs = null;
            Assert.False(GhostTrajectoryPolylineRenderer.StayEllipseUpToDate(true, noArcs, key));
        }

        // catches (review of 163ffd584, s4, s9): a forward arc under a seam bridge that loses a
        // head clip's later start (the start reset to the bridge's samples), or whose end falls
        // at or below a clipped start.
        [Fact]
        public void TrimArcUnderBridge_KeepsTheHeadClip()
        {
            int n = GhostTrajectoryPolylineRenderer.BridgeMergeSampleCount;
            int start = 0, end = 179;
            GhostTrajectoryPolylineRenderer.TrimArcUnderBridge(false, 180, n, ref start, ref end);
            Assert.Equal(n, start);
            Assert.Equal(179, end);
            start = 100; end = 179;
            GhostTrajectoryPolylineRenderer.TrimArcUnderBridge(false, 180, n, ref start, ref end);
            Assert.Equal(100, start); // the head clip's later start stays

            start = 0; end = 179;
            GhostTrajectoryPolylineRenderer.TrimArcUnderBridge(true, 180, n, ref start, ref end);
            Assert.Equal(0, start);
            Assert.Equal(179 - n, end);
            start = 150; end = 179;
            GhostTrajectoryPolylineRenderer.TrimArcUnderBridge(true, 180, n, ref start, ref end);
            Assert.Equal(150, start);
            Assert.Equal(151, end); // never at or below the clipped start
        }

        // catches (todo MAP-SEAM-BRIDGE-SMOOTH-CURVES): the arc under a bridge trimmed by the
        // fixed merge count instead of the bridge's own join, leaving a hole between a short
        // bridge's join and the arc, or a join outside [1, BridgeMergeSampleCount].
        [Fact]
        public void TrimArcUnderBridge_TrimsToTheJoinIndex()
        {
            int n = GhostTrajectoryPolylineRenderer.BridgeMergeSampleCount;
            int start = 0, end = 179;
            GhostTrajectoryPolylineRenderer.TrimArcUnderBridge(false, 180, 12, ref start, ref end);
            Assert.Equal(12, start);
            start = 0; end = 179;
            GhostTrajectoryPolylineRenderer.TrimArcUnderBridge(true, 180, 12, ref start, ref end);
            Assert.Equal(179 - 12, end);
            // Clamped: a join of 0 still trims the seam sample, a join past the cap trims the cap.
            start = 0; end = 179;
            GhostTrajectoryPolylineRenderer.TrimArcUnderBridge(false, 180, 0, ref start, ref end);
            Assert.Equal(1, start);
            start = 0; end = 179;
            GhostTrajectoryPolylineRenderer.TrimArcUnderBridge(false, 180, 500, ref start, ref end);
            Assert.Equal(n, start);
        }

        // catches (review note 3): a non-stay conic stored over more than one period (an
        // atmosphere-grazing on-rails orbit, a pid-0 ghost's current arc) clipped on its one lap
        // of samples, so past the first lap the clip pins at the last two samples and the arc
        // nearly vanishes: such an arc draws whole.
        [Fact]
        public void ArcSpansARevolution_DrawsAMultiLapConicWhole()
        {
            double n = 2 * Math.PI / 2000.0; // a 2000 s period
            Assert.False(GhostTrajectoryPolylineRenderer.ArcSpansARevolution(0.1, n, 100, 1999));
            Assert.True(GhostTrajectoryPolylineRenderer.ArcSpansARevolution(0.1, n, 100, 2100));
            Assert.True(GhostTrajectoryPolylineRenderer.ArcSpansARevolution(0.1, n, 100, 7100));
            Assert.False(GhostTrajectoryPolylineRenderer.ArcSpansARevolution(1.5, n, 100, 7100)); // a hyperbola never laps
            Assert.False(GhostTrajectoryPolylineRenderer.ArcSpansARevolution(0.1, 0, 100, 7100));
            Assert.False(GhostTrajectoryPolylineRenderer.ArcSpansARevolution(0.1, double.NaN, 100, 7100));
            // With no sample UTs the head's arc draws from its first sample, whole.
            Assert.Equal(0, GhostTrajectoryPolylineRenderer.DecideForwardArcDrawStart(true, null, 5000));
        }

        // catches (review of 163ffd584, s12): a full revolution whose samples stop short of
        // 2 pi (the ellipse does not close) or do not start at 0.
        [Fact]
        public void FullRevolutionEccAnomaly_ClosesTheEllipse()
        {
            Assert.Equal(0.0, OrbitArcSampler.FullRevolutionEccAnomaly(0, 180));
            Assert.Equal(2 * Math.PI, OrbitArcSampler.FullRevolutionEccAnomaly(179, 180), 12);
            Assert.Equal(Math.PI, OrbitArcSampler.FullRevolutionEccAnomaly(1, 3), 12);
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

    /// <summary>The stay ellipse's cache lifecycle (review of 163ffd584, s7): the static forward
    /// arc cache, so it runs with the other tests that touch it.</summary>
    [Collection("Sequential")]
    public class MapGroupStayEllipseLifecycleTests : IDisposable
    {
        public MapGroupStayEllipseLifecycleTests()
        {
            ParsekLog.SuppressLogging = true;
            GhostTrajectoryPolylineRenderer.Clear();
        }

        public void Dispose()
        {
            GhostTrajectoryPolylineRenderer.Clear();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // catches (s7): a recording released (chain handoff, supersede, delete) whose stay
        // ellipse stays cached, so its line is never destroyed and a reused id inherits it.
        [Fact]
        public void ReleaseForRecording_DropsItsStayEllipse()
        {
            var empty = new GhostTrajectoryPolylineRenderer.ForwardArcSet
            {
                arcs = new GhostTrajectoryPolylineRenderer.ForwardArc[0], hasStayKey = true,
            };
            string mine = GhostTrajectoryPolylineRenderer.StayEllipseDictKey("r1");
            string other = GhostTrajectoryPolylineRenderer.StayEllipseDictKey("r2");
            GhostTrajectoryPolylineRenderer.InjectForwardArcSetForTesting(mine, empty);
            GhostTrajectoryPolylineRenderer.InjectForwardArcSetForTesting(other, empty);
            GhostTrajectoryPolylineRenderer.ReleaseForRecording("r1");
            Assert.False(GhostTrajectoryPolylineRenderer.HasForwardArcSetForTesting(mine));
            Assert.True(GhostTrajectoryPolylineRenderer.HasForwardArcSetForTesting(other));
        }
    }

    /// <summary>The stay read's head-leg fact for a member the walk has not reached
    /// (<c>Driver.CachedHeadLegDraws</c>, review note 4): true only when one of the member's
    /// cached legs holds the head inclusively and carries two points, the walk's own head gate.
    /// It reads the static polyline cache, so it runs with the other tests that touch it.</summary>
    [Collection("Sequential")]
    public class MapGroupCachedHeadLegTests : IDisposable
    {
        public MapGroupCachedHeadLegTests()
        {
            ParsekLog.SuppressLogging = true;
            GhostTrajectoryPolylineRenderer.Clear();
        }

        public void Dispose()
        {
            GhostTrajectoryPolylineRenderer.Clear();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static bool HeadLegDraws(string recordingId, double headUT)
        {
            System.Reflection.MethodInfo m = typeof(GhostTrajectoryPolylineRenderer.Driver).GetMethod(
                "CachedHeadLegDraws",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.NotNull(m);
            return (bool)m.Invoke(null, new object[] { recordingId, headUT });
        }

        private static GhostTrajectoryPolylineRenderer.LegPolyline Leg(double start, double end, int points)
        {
            return new GhostTrajectoryPolylineRenderer.LegPolyline
            {
                lats = new double[points], lons = new double[points], alts = new double[points],
                startUT = start, endUT = end,
            };
        }

        private static void Put(string recordingId, params GhostTrajectoryPolylineRenderer.LegPolyline[] legs)
        {
            var cache = (Dictionary<string, GhostTrajectoryPolylineRenderer.LegPolylineSet>)
                GhostTrajectoryPolylineRenderer.CacheForTesting;
            cache[recordingId] = new GhostTrajectoryPolylineRenderer.LegPolylineSet { legs = legs };
        }

        // catches: a member with no cached legs (or no id) read as drawing a leg, which would
        // answer every unreached member's line as owned by the polyline.
        [Fact]
        public void NoIdOrNoCachedLegs_DrawsNoLeg()
        {
            Put("nolegs", null);
            Assert.False(HeadLegDraws(null, 150.0));
            Assert.False(HeadLegDraws("", 150.0));
            Assert.False(HeadLegDraws("unknown", 150.0));
            Assert.False(HeadLegDraws("nolegs", 150.0));
        }

        // catches: the head gate read half-open or exclusive, unlike the walk's inclusive one.
        [Fact]
        public void TheHeadIsHeldInclusively()
        {
            Put("r", Leg(100.0, 200.0, 2));
            Assert.False(HeadLegDraws("r", 99.9));
            Assert.True(HeadLegDraws("r", 100.0));
            Assert.True(HeadLegDraws("r", 150.0));
            Assert.True(HeadLegDraws("r", 200.0));
            Assert.False(HeadLegDraws("r", 200.1));
        }

        // catches: a one-point leg read as drawing (the walk skips it), and a scan that stops at
        // the first leg holding the head.
        [Fact]
        public void AOnePointLegDoesNotDraw_ALaterLegHoldingTheHeadDoes()
        {
            Put("one", Leg(100.0, 200.0, 1));
            Assert.False(HeadLegDraws("one", 150.0));

            Put("two", Leg(100.0, 200.0, 1), Leg(300.0, 400.0, 2), Leg(150.0, 250.0, 3));
            Assert.True(HeadLegDraws("two", 160.0));
            Assert.False(HeadLegDraws("two", 260.0));
            Assert.True(HeadLegDraws("two", 350.0));
        }
    }
}
