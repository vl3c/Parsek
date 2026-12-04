using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The per-frame fallback (docs/dev/design-map-lines-by-section.md 2.8): loops, overlap
    /// copies and route units are read every frame, never at build.
    /// </summary>
    public class MapGroupFallbackTests
    {
        private static MapLineGroup[] Built()
            => MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 1000, first: MapLineFixtures.InOrbit()),
                MapLineFixtures.Sec(ProfilePhaseKind.Transfer, 1000, 5000)));

        private static MapGroupFrameFacts Ready() => new MapGroupFrameFacts { TreeReady = true };

        // catches (C7): a loop switched on after the groups were built still drawing the group
        // (or switched off and staying on the fallback).
        [Fact]
        public void LoopToggledAfterBuild_FallsBackTheSameFrame()
        {
            MapLineGroup[] g = Built();
            Assert.Null(MapLineGroups.FrameFallbackReason(Ready(), g, 500, out int idx));
            Assert.Equal(0, idx);
            MapGroupFrameFacts loop = Ready();
            loop.LoopUnit = true;
            Assert.Equal(MapGroupFallback.LoopUnit, MapLineGroups.FrameFallbackReason(loop, g, 500, out idx));
            Assert.Equal(-1, idx);
            Assert.Null(MapLineGroups.FrameFallbackReason(Ready(), g, 500, out idx));
            Assert.Equal(0, idx);
        }

        // catches (C7): an overlap recording drawing a group.
        [Fact]
        public void OverlapToggledAfterBuild_FallsBack()
        {
            MapGroupFrameFacts f = Ready();
            f.Overlap = true;
            Assert.Equal(MapGroupFallback.Overlap, MapLineGroups.FrameFallbackReason(f, Built(), 500, out _));
        }

        // catches (5): a supply route unit (read as a loop unit) drawing a group.
        [Fact]
        public void RouteUnitAfterBuild_FallsBack()
        {
            MapLineGroup[] g = Built();
            MapGroupFrameFacts f = Ready();
            f.LoopUnit = true;
            Assert.Equal(MapGroupFallback.LoopUnit, MapLineGroups.FrameFallbackReason(f, g, 2000, out int idx));
            Assert.Equal(-1, idx);
        }

        // catches (2.8, arc Prefix): a loop-shifted pid, or one with an orbit epoch shift,
        // clipped to recording UTs the loop moved.
        [Fact]
        public void LoopShiftedPid_ArcPrefixFallsBack()
        {
            MapLineGroup[] g = Built();
            MapGroupFrameFacts f = Ready();
            f.LoopShifted = true;
            Assert.Equal(MapGroupFallback.LoopShifted, MapLineGroups.FrameFallbackReason(f, g, 500, out _));
            f = Ready();
            f.EpochShift = 1958.0;
            Assert.Equal(MapGroupFallback.LoopShifted, MapLineGroups.FrameFallbackReason(f, g, 500, out _));
            f.EpochShift = double.NaN;
            Assert.Null(MapLineGroups.FrameFallbackReason(f, g, 500, out _));
        }

        // catches (2.7, G9): a tree not built yet, or a line's own reason, read as a group.
        [Fact]
        public void NotReadyAndLineReasons_FallBackFirst()
        {
            MapLineGroup[] g = Built();
            Assert.Equal(MapGroupFallback.NotReady,
                MapLineGroups.FrameFallbackReason(new MapGroupFrameFacts { LoopUnit = true }, g, 500, out _));
            MapGroupFrameFacts eva = Ready();
            eva.LineReason = MapGroupFallback.Eva;
            eva.LoopUnit = true;
            Assert.Equal(MapGroupFallback.Eva, MapLineGroups.FrameFallbackReason(eva, g, 500, out _));
            Assert.Equal(MapGroupFallback.Empty,
                MapLineGroups.FrameFallbackReason(Ready(), Array.Empty<MapLineGroup>(), 500, out _));
        }
    }

    /// <summary>The forward pass's window (3.1) and the two owner-question switches (8.1).</summary>
    public class MapGroupWindowTests
    {
        private static MapLineGroup[] Stay()
            => MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 10000, first: MapLineFixtures.InOrbit(),
                    maneuvers: new[] { MapLineFixtures.Man(ProfileBurnKind.PlaneChange, 3000, 3040) }),
                MapLineFixtures.Sec(ProfilePhaseKind.Transfer, 10000, 20000)));

        // catches (C8): a recording with no group drawing anything but today's window.
        [Fact]
        public void NoGroup_IsTodaysWindow()
        {
            MapDrawWindow w = MapLineGroups.ResolveMapDrawWindow(null, 500, 123.5, 581.16, 400);
            Assert.False(w.FromProfile);
            Assert.Equal("fallback", w.Src);
            Assert.Equal(123.5, w.From);
            Assert.Equal(581.16, w.Stop);
        }

        // catches (3.1): an open group drawn from the run start (passed part) or past its end.
        [Fact]
        public void OpenGroup_DrawsFromTheHeadToTheGroupEnd()
        {
            MapLineGroup transfer = Stay()[2];
            MapDrawWindow w = MapLineGroups.ResolveMapDrawWindow(transfer, 12345, double.NegativeInfinity, double.PositiveInfinity);
            Assert.True(w.FromProfile);
            Assert.Equal("profile", w.Src);
            Assert.Equal(12345, w.From);
            Assert.Equal(20000, w.Stop);
        }

        // catches (A1, R4): a stay on a closed orbit drawing nothing ahead; the window reaches
        // the orbit change's end, and the leg ahead draws from its first burn's start.
        [Fact]
        public void StayOnAClosedOrbit_DrawsTheOrbitChangeAhead()
        {
            MapLineGroup stay = Stay()[0];
            MapDrawWindow w = MapLineGroups.ResolveMapDrawWindow(stay, 1000, double.NaN, double.NaN);
            Assert.Equal(3040, w.Stop);
            MapLegClip burn = MapLineGroups.ResolveLegClip(stay, stayDrawnAsEllipse: true, headOnLeg: false,
                legStartUT: 2900, legEndUT: 3100, headUT: 1000, bracketBeforeUT: double.NaN, bracketAfterUT: double.NaN);
            Assert.True(burn.Draw);
            Assert.Equal(3000, burn.From);
            Assert.Equal(3040, burn.To);
        }

        // catches (A2): a grouped line with no orbit segment at all given no window (today's
        // NoCurrentElement return has nothing to stop: the window is the group's).
        [Fact]
        public void GroupedAllPhysicsLine_BypassesNoCurrentElement()
        {
            MapLineGroup[] g = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Ascent, 0, 200),
                MapLineFixtures.Sec(ProfilePhaseKind.Circularization, 200, 300,
                    maneuvers: new[] { MapLineFixtures.Man(ProfileBurnKind.Circularization, 270, 300) })));
            MapDrawWindow w = MapLineGroups.ResolveMapDrawWindow(g[0], 50, double.NaN, double.NaN);
            Assert.True(w.FromProfile);
            Assert.Equal(50, w.From);
            Assert.Equal(300, w.Stop);
        }

        // catches (FRM-1, C9): a head before the line's start given a group (the forward pass's
        // BeforeDataStart skip must stay).
        [Fact]
        public void BeforeDataStart_StillSkips()
        {
            MapLineGroup[] g = Stay();
            Assert.Equal(MapGroupFallback.BeforeLine,
                MapLineGroups.FrameFallbackReason(new MapGroupFrameFacts { TreeReady = true }, g, -1, out int idx));
            Assert.Equal(-1, idx);
            MapDrawWindow w = MapLineGroups.ResolveMapDrawWindow(null, -1, 0, 581.16);
            Assert.False(w.FromProfile);
        }

        // catches (2.4, 5): a group past the chain run's data end drawn past it; the last group
        // reaching the run's end (its predicted tail) when the line stops short of it.
        [Fact]
        public void RunDataEnd_ClampsAGroupAndExtendsTheLast()
        {
            MapLineGroup[] g = Stay();
            Assert.Equal(2500, MapLineGroups.ResolveMapDrawWindow(g[0], 1000, 0, 0, runDataEndUT: 2500).Stop);
            Assert.Equal(3040, MapLineGroups.ResolveMapDrawWindow(g[0], 1000, 0, 0, runDataEndUT: 9e9).Stop);
            Assert.Equal(25000, MapLineGroups.ResolveMapDrawWindow(g[2], 15000, 0, 0, runDataEndUT: 25000).Stop);
            Assert.Equal(20000, MapLineGroups.ResolveMapDrawWindow(g[2], 15000, 0, 0).Stop);
        }

        // catches (Q1, option (a) as written): a stay with no shape stopping before its group's
        // end (every lap it still flies draws).
        [Fact]
        public void UnknownShapeStay_Q1a_DrawsToTheGroupEnd()
        {
            MapLineGroup[] g = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 8000, body: "Mun", first: MapLineFixtures.Held("Mun"),
                    maneuvers: new[] { MapLineFixtures.Man(ProfileBurnKind.Deorbit, 7000, 7030, body: "Mun") }),
                MapLineFixtures.Sec(ProfilePhaseKind.Descent, 8000, 8600, body: "Mun")));
            Assert.False(g[0].HasStayElements);
            Assert.Equal(7000, g[0].EndUT);
            Assert.Equal(7000, MapLineGroups.UnknownShapeStayDrawStopUT(g[0], 100));
            Assert.Equal(7000, MapLineGroups.ResolveMapDrawWindow(g[0], 100, 0, 0).Stop);
            MapLegClip leg = MapLineGroups.ResolveLegClip(g[0], stayDrawnAsEllipse: false, headOnLeg: true,
                0, 8600, 100, double.NaN, double.NaN);
            Assert.Equal(100, leg.From);
            Assert.Equal(7000, leg.To);
        }

        // catches (Q2, option (a) as written): an aerobraking group stopping at the next pass.
        [Fact]
        public void AirPass_Q2a_DrawsToTheGroupEnd()
        {
            MapLineGroup[] g = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Aerobraking, 0, 9000)));
            Assert.Equal(9000, MapLineGroups.AirPassDrawStopUT(g[0], 10));
            Assert.Equal(9000, MapLineGroups.ResolveMapDrawWindow(g[0], 10, 0, 0).Stop);
        }
    }

    /// <summary>The partial leg draw (3.2): the clip rows and the sample window.</summary>
    public class MapLegDrawRangeTests
    {
        private static readonly double[] Uts = { 0, 10, 20, 30, 40, 50 };

        private static (int, int) Range(double from, double to)
        {
            MapLineGroups.ResolveLegDrawIndexRange(Uts, from, to, out int s, out int e);
            return (s, e);
        }

        // catches (3.2): the head's leg drawn whole, or from the sample after the head (the
        // marker's bracket would leave the drawn window).
        [Fact]
        public void ResolveLegDrawIndexRange_HeadInsideTheLeg()
        {
            Assert.Equal((2, 5), Range(25, double.NaN));
            Assert.Equal((2, 5), Range(20, double.NaN));
            Assert.Equal((0, 5), Range(-5, double.NaN));
        }

        // catches (C4): a head on the last sample drawing one sample (no line, ownership lost).
        [Fact]
        public void ResolveLegDrawIndexRange_HeadOnTheLastSample_KeepsTwoSamples()
        {
            Assert.Equal((4, 5), Range(50, double.NaN));
            Assert.Equal((4, 5), Range(99, double.NaN));
            Assert.Equal((4, 5), Range(50, 50));
            Assert.Equal((0, 1), Range(double.NaN, -10));
        }

        // catches (3.2): a leg drawn past the group's end, or cut before the sample at it.
        [Fact]
        public void ResolveLegDrawIndexRange_GroupEndInsideTheLeg()
        {
            Assert.Equal((0, 3), Range(double.NaN, 25));
            Assert.Equal((0, 3), Range(double.NaN, 30));
            Assert.Equal((1, 3), Range(15, 25));
        }

        // catches (C8): NaN clips not meaning today's whole leg; short legs left alone.
        [Fact]
        public void ResolveLegDrawIndexRange_NaN_IsTheWholeLeg()
        {
            Assert.Equal((0, 5), Range(double.NaN, double.NaN));
            MapLineGroups.ResolveLegDrawIndexRange(new double[] { 5 }, 1, 2, out int s, out int e);
            Assert.Equal((0, 0), (s, e));
            MapLineGroups.ResolveLegDrawIndexRange(null, 1, 2, out s, out e);
            Assert.Equal((0, 0), (s, e));
        }

        private static MapLineGroup StayClosedByPlaneChange()
            => MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 100, first: MapLineFixtures.InOrbit(),
                    maneuvers: new[] { MapLineFixtures.Man(ProfileBurnKind.PlaneChange, 40, 45) })))[0];

        // catches (3.2 stay rows): the head's leg inside a stay drawn as an ellipse doubling
        // the ellipse; it draws only its bracket pair.
        [Fact]
        public void ResolveLegDrawIndexRange_StayHeadLeg_IsTheBracketPair()
        {
            MapLineGroup stay = StayClosedByPlaneChange();
            MapLegClip c = MapLineGroups.ResolveLegClip(stay, stayDrawnAsEllipse: true, headOnLeg: true,
                0, 50, 25, bracketBeforeUT: 20, bracketAfterUT: 30);
            Assert.True(c.Draw);
            Assert.Equal((2, 3), Range(c.From, c.To));
        }

        // catches (R4): a same-orbit coast ahead inside a stay drawn over the ellipse; only the
        // orbit change that ends the stay draws ahead, from its first burn's start.
        [Fact]
        public void ResolveLegDrawIndexRange_StayLegAhead_StartsAtTheOrbitChange()
        {
            MapLineGroup stay = StayClosedByPlaneChange();
            MapLegClip ahead = MapLineGroups.ResolveLegClip(stay, true, false, 0, 50, 5, double.NaN, double.NaN);
            Assert.True(ahead.Draw);
            Assert.Equal(40, ahead.From);
            Assert.Equal(45, ahead.To);
            Assert.Equal((4, 5), Range(ahead.From, ahead.To));
            MapLegClip coast = MapLineGroups.ResolveLegClip(stay, true, false, 0, 30, 5, double.NaN, double.NaN);
            Assert.False(coast.Draw);
            MapLineGroup noClose = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 100, first: MapLineFixtures.InOrbit())))[0];
            Assert.False(MapLineGroups.ResolveLegClip(noClose, true, false, 0, 50, 5, double.NaN, double.NaN).Draw);
        }

        // catches (3.2 open rows): the head's leg not starting at the head, a leg ahead that
        // straddles the group end not stopping there, a leg past the group drawn.
        [Fact]
        public void ResolveLegClip_OpenGroupRows()
        {
            MapLineGroup open = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Transfer, 0, 35),
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 35, 100)))[0];
            MapLegClip head = MapLineGroups.ResolveLegClip(open, false, true, 0, 50, 12, double.NaN, double.NaN);
            Assert.Equal(12, head.From);
            Assert.Equal(35, head.To);
            Assert.Equal((1, 4), Range(head.From, head.To));
            MapLegClip ahead = MapLineGroups.ResolveLegClip(open, false, false, 20, 50, 12, double.NaN, double.NaN);
            Assert.True(double.IsNaN(ahead.From));
            Assert.Equal(35, ahead.To);
            MapLegClip inside = MapLineGroups.ResolveLegClip(open, false, false, 20, 30, 12, double.NaN, double.NaN);
            Assert.True(double.IsNaN(inside.To));
            Assert.False(MapLineGroups.ResolveLegClip(open, false, false, 35, 50, 12, double.NaN, double.NaN).Draw);
            MapLegClip none = MapLineGroups.ResolveLegClip(null, false, true, 0, 50, 12, 10, 20);
            Assert.True(none.Draw && double.IsNaN(none.From) && double.IsNaN(none.To));
        }
    }

    /// <summary>The stock orbit line's clip in the arc Prefix (3.3).</summary>
    public class GhostOrbitArcClipTests
    {
        private static MapLineGroup Group(ProfilePhaseKind kind, double start, double end)
            => MapLineFixtures.Groups(MapLineFixtures.Line(MapLineFixtures.Sec(kind, start, end)))[0];

        // catches (C8): a recording with no group clipped any other way than today.
        [Fact]
        public void ResolveArcClip_NoGroup_IsTheSegment()
        {
            MapArcClip c = MapLineGroups.ResolveArcClip(100, 400, 200, null, 2000, false, true);
            Assert.Equal(MapArcClipMode.Segment, c.Mode);
            Assert.Equal(100, c.From);
            Assert.Equal(400, c.To);
        }

        // catches (3.3 step 2 before step 3): a head outside the segment taking the full stay
        // ellipse (the stay branch must not run before the head test).
        [Fact]
        public void ResolveArcClip_HeadOutsideTheSegment_IsTheSegment()
        {
            MapLineGroup stay = Group(ProfilePhaseKind.Orbit, 0, 5000);
            Assert.Equal(MapArcClipMode.Segment, MapLineGroups.ResolveArcClip(100, 400, 400, stay, 2000, false, true).Mode);
            Assert.Equal(MapArcClipMode.Segment, MapLineGroups.ResolveArcClip(100, 400, 99, stay, 2000, false, true).Mode);
        }

        // catches (R6): a bound, clear stay shorter than a period clipped to its span.
        [Fact]
        public void ResolveArcClip_StayBoundClear_IsTheFullEllipseUnderOnePeriod()
        {
            MapLineGroup stay = Group(ProfilePhaseKind.Orbit, 0, 5000);
            MapArcClip c = MapLineGroups.ResolveArcClip(100, 400, 200, stay, 2000, false, true);
            Assert.Equal(MapArcClipMode.FullEllipse, c.Mode);
        }

        // catches (2.5): a falling conic in a stay group drawn as the full ellipse.
        [Fact]
        public void ResolveArcClip_StayFalling_IsOpen()
        {
            MapLineGroup stay = Group(ProfilePhaseKind.Orbit, 0, 5000);
            Assert.False(MapLineGroups.IsStayConic(stay, 450000, 0.5, 600000, 70000, 84159286));
            MapArcClip c = MapLineGroups.ResolveArcClip(100, 400, 200, stay, 2000, false,
                MapLineGroups.IsStayConic(stay, 450000, 0.5, 600000, 70000, 84159286));
            Assert.Equal(MapArcClipMode.Open, c.Mode);
            Assert.Equal(200, c.From);
            Assert.Equal(400, c.To);
        }

        // catches (2.5): a leaving conic (apoapsis past the SOI) drawn full.
        [Fact]
        public void ResolveArcClip_StayLeaving_IsOpen()
        {
            MapLineGroup stay = Group(ProfilePhaseKind.Orbit, 0, 5000);
            bool full = MapLineGroups.IsStayConic(stay, 60000000, 0.9, 600000, 70000, 84159286);
            Assert.False(full);
            Assert.Equal(MapArcClipMode.Open, MapLineGroups.ResolveArcClip(100, 400, 200, stay, 2000, false, full).Mode);
            Assert.True(MapLineGroups.IsStayConic(stay, 700000, 0.001, 600000, 70000, 84159286));
            Assert.False(MapLineGroups.IsStayConic(Group(ProfilePhaseKind.Transfer, 0, 5000), 700000, 0.001, 600000, 70000, 84159286));
        }

        // catches (today's rule kept): an open conic stored over a period or more clipped.
        [Fact]
        public void ResolveArcClip_OpenSpanOverOnePeriod_IsTheFullEllipse()
        {
            MapLineGroup t = Group(ProfilePhaseKind.Transfer, 0, 5000);
            Assert.Equal(MapArcClipMode.FullEllipse, MapLineGroups.ResolveArcClip(100, 2100, 200, t, 2000, false, false).Mode);
            Assert.Equal(MapArcClipMode.Open, MapLineGroups.ResolveArcClip(100, 2099, 200, t, 2000, false, false).Mode);
        }

        // catches (R5): an open arc drawn from the segment start (its passed part).
        [Fact]
        public void ResolveArcClip_Open_StartsAtTheHead()
        {
            MapArcClip c = MapLineGroups.ResolveArcClip(100, 400, 250, Group(ProfilePhaseKind.Transfer, 0, 5000), 2000, false, false);
            Assert.Equal(250, c.From);
            Assert.Equal(400, c.To);
        }

        // catches (R7): an open arc drawn past its group's end (into the next group).
        [Fact]
        public void ResolveArcClip_Open_StopsAtTheGroupEnd()
        {
            MapArcClip c = MapLineGroups.ResolveArcClip(100, 4000, 250, Group(ProfilePhaseKind.Transfer, 0, 300), 9000, false, false);
            Assert.Equal(250, c.From);
            Assert.Equal(300, c.To);
        }

        // catches (A6): a clip with from at or past to (the sampler reads it as a periapsis
        // wrap and draws nearly the whole ellipse).
        [Fact]
        public void ResolveArcClip_Open_FromIsAlwaysBeforeTo()
        {
            MapLineGroup t = Group(ProfilePhaseKind.Transfer, 0, 300);
            MapArcClip c = MapLineGroups.ResolveArcClip(100, 400, 299.99999, t, 9000, false, false);
            Assert.True(c.From < c.To);
            Assert.Equal(300, c.To);
            Assert.Equal(299, c.From, 6);
            MapArcClip d = MapLineGroups.ResolveArcClip(100, 400, 399.999, Group(ProfilePhaseKind.Transfer, 0, 5000), 9000, false, false);
            Assert.True(d.From < d.To);
        }

        // catches: a hyperbola drawn full (no period, never closed).
        [Fact]
        public void ResolveArcClip_Hyperbolic_NeverFull()
        {
            MapLineGroup stay = Group(ProfilePhaseKind.Orbit, 0, 50000);
            Assert.Equal(MapArcClipMode.Open, MapLineGroups.ResolveArcClip(100, 40000, 200, stay, 2000, true, true).Mode);
            Assert.Equal(MapArcClipMode.Open, MapLineGroups.ResolveArcClip(100, 40000, 200, stay, double.NaN, true, false).Mode);
        }
    }

    /// <summary>The first sample of a partial forward arc (3.4).</summary>
    public class ForwardArcSampleIndexTests
    {
        // catches (3.4): the arc drawn from its start (passed part), or from the sample after the head.
        [Fact]
        public void ForwardArcSampleIndex_Elliptic_BinarySearch()
        {
            var uts = new List<double>();
            for (int i = 0; i < 129; i++) uts.Add(1000 + i * 15.3);
            for (int i = 0; i < 128; i++)
            {
                double head = uts[i] + 7;
                Assert.Equal(i, MapLineGroups.ForwardArcSampleIndex(uts, uts.Count, head));
                Assert.Equal(i, MapLineGroups.ForwardArcSampleIndex(uts, uts.Count, uts[i]));
            }
            Assert.Equal(0, MapLineGroups.ForwardArcSampleIndex(uts, uts.Count, 0));
            Assert.Equal(127, MapLineGroups.ForwardArcSampleIndex(uts, uts.Count, 9e9));
        }

        // catches (3.4): a hyperbola's uneven sample spacing (dense at periapsis) breaking the search.
        [Fact]
        public void ForwardArcSampleIndex_Hyperbolic_BinarySearch()
        {
            var uts = new List<double>();
            for (int i = -32; i <= 32; i++) uts.Add(50000 + Math.Sign(i) * Math.Pow(Math.Abs(i), 3) * 2.5);
            for (int i = 0; i < uts.Count - 1; i++)
            {
                double head = (uts[i] + uts[i + 1]) / 2;
                Assert.Equal(i, MapLineGroups.ForwardArcSampleIndex(uts, uts.Count, head));
            }
            // A count below the list's length bounds the search.
            Assert.Equal(8, MapLineGroups.ForwardArcSampleIndex(uts, 10, 9e9));
            Assert.Equal(0, MapLineGroups.ForwardArcSampleIndex(uts, 1, 9e9));
            Assert.Equal(0, MapLineGroups.ForwardArcSampleIndex(uts, uts.Count, double.NaN));
        }
    }
}
