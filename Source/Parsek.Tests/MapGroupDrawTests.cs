using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Display;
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

        // catches (C7): a run on a loop clock that is not a unit's (a Recordings-tab loop, a
        // loop-synced child) drawing a group; and the order: a unit and an overlap name their
        // own reason first, a loop names its reason before a loop shift.
        [Fact]
        public void LoopFact_FallsBack_AfterUnitAndOverlap()
        {
            MapLineGroup[] g = Built();
            MapGroupFrameFacts f = Ready();
            f.Loop = true;
            Assert.Equal(MapGroupFallback.Loop, MapLineGroups.FrameFallbackReason(f, g, 500, out int idx));
            Assert.Equal(-1, idx);
            f.LoopShifted = true;
            Assert.Equal(MapGroupFallback.Loop, MapLineGroups.FrameFallbackReason(f, g, 500, out _));
            f.Overlap = true;
            Assert.Equal(MapGroupFallback.Overlap, MapLineGroups.FrameFallbackReason(f, g, 500, out _));
            f.LoopUnit = true;
            Assert.Equal(MapGroupFallback.LoopUnit, MapLineGroups.FrameFallbackReason(f, g, 500, out _));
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

        // catches (FRM-1, C9): a head before the line's first group given a group. It reads
        // before-line, today's window for the wiring step: the line's data can start up to
        // about half a second before its first section, so this is not the before-data skip.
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

        private static MapLineGroup[] HeldMunStay(bool withDeorbit = true)
            => MapLineFixtures.Groups(withDeorbit
                ? MapLineFixtures.Line(
                    MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 8000, body: "Mun", first: MapLineFixtures.Held("Mun"),
                        maneuvers: new[] { MapLineFixtures.Man(ProfileBurnKind.Deorbit, 7000, 7030, body: "Mun") }),
                    MapLineFixtures.Sec(ProfilePhaseKind.Descent, 8000, 8600, body: "Mun"))
                : MapLineFixtures.Line(
                    MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 8000, body: "Mun", first: MapLineFixtures.Held("Mun"))));

        // One lap of the circle at the fixture's held 80 km over the Mun.
        private static double MunLapAt80Km()
        {
            RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts("Mun");
            double a = f.Radius + 80000;
            return 2 * Math.PI * Math.Sqrt(a * a * a / f.GravParameter);
        }

        private static readonly Func<MapLineGroup, double, double> Q1a
            = (x, h) => MapLineGroups.UnknownShapeStayDrawStopUT(x, h, MapOwnerOption.A);
        private static readonly Func<MapLineGroup, double, double> Q2a
            = (x, h) => MapLineGroups.AirPassDrawStopUT(x, h, MapOwnerOption.A);

        // catches (Q1 (a), 8.1): option (a) stopping a stay with no shape anywhere before its
        // group's end, or the last group's run-on to the data end.
        [Fact]
        public void UnknownShapeStay_Q1a_DrawsEveryLapToTheGroupEnd()
        {
            MapLineGroup[] g = HeldMunStay();
            Assert.False(g[0].HasStayElements);
            Assert.Equal(double.PositiveInfinity, MapLineGroups.UnknownShapeStayDrawStopUT(g[0], 100, MapOwnerOption.A));
            AssertAllStopAt(g[0], 100, 7000, double.PositiveInfinity, Q1a);
            AssertAllStopAt(HeldMunStay(withDeorbit: false)[0], 100, 9000, 9000, Q1a);
        }

        // catches (Q1 (b), the option taken): a stay with no shape drawing anything but one lap
        // of the circle at its held altitude ahead of the head, capped at the group's end (and
        // at the data end on the last group, whose run-on must not carry it past the lap).
        [Fact]
        public void UnknownShapeStay_Q1b_DrawsOneLapAhead()
        {
            MapLineGroup[] g = HeldMunStay();
            double lap = g[0].LapSeconds;
            Assert.Equal(MunLapAt80Km(), lap, 6);
            Assert.InRange(lap, 3640, 3660);
            Assert.Equal(100 + lap, MapLineGroups.UnknownShapeStayDrawStopUT(g[0], 100, MapOwnerOption.B));
            Assert.Equal(100 + lap, MapLineGroups.UnknownShapeStayDrawStopUT(g[0], 100));
            AssertAllStopAt(g[0], 100, 100 + lap, double.PositiveInfinity, null);
            AssertAllStopAt(g[0], 5000, 7000, double.PositiveInfinity, null);
            // A head before the group (the arc clip can ask) counts the lap from the group's start.
            Assert.Equal(lap, MapLineGroups.UnknownShapeStayDrawStopUT(g[0], -50));
            MapLineGroup last = HeldMunStay(withDeorbit: false)[0];
            Assert.True(last.IsLast);
            AssertAllStopAt(last, 100, 100 + last.LapSeconds, 9e9, null);
            AssertAllStopAt(last, 7000, 9000, 9000, null);
            // A stay of known shape has no lap stop, even with a size to read: its ellipse
            // stands for every lap.
            ProfileOrbit sized = MapLineFixtures.InOrbit();
            sized.Elements = MapLineFixtures.Conic(0, 8000, 700000, 0.01);
            MapLineGroup known = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 8000, first: sized)))[0];
            Assert.True(known.HasStayElements);
            Assert.True(double.IsNaN(known.LapSeconds));
        }

        // catches (Q1 (b) with nothing to read a lap from): such a stay stopping anywhere but
        // where (a) stops.
        [Fact]
        public void UnknownShapeStay_Q1b_NoLap_DrawsAsA()
        {
            MapLineGroup[] g = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 8000, body: "Mun",
                    maneuvers: new[] { MapLineFixtures.Man(ProfileBurnKind.Deorbit, 7000, 7030, body: "Mun") }),
                MapLineFixtures.Sec(ProfilePhaseKind.Descent, 8000, 8600, body: "Mun")));
            Assert.False(g[0].HasStayElements);
            Assert.True(double.IsNaN(g[0].LapSeconds));
            AssertAllStopAt(g[0], 100, 7000, double.PositiveInfinity, null);
        }

        // catches (Q1 lap source): a lap read only from the group's start orbit, when the
        // section's last orbit holds the altitude.
        [Fact]
        public void StayLap_FallsBackToTheSectionsOrbits()
        {
            MapLineGroup[] g = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 8000, body: "Mun", last: MapLineFixtures.Held("Mun"))));
            Assert.False(g[0].StartOrbit.IsKnown);
            Assert.Equal(MunLapAt80Km(), g[0].LapSeconds, 6);
        }

        // catches (Q1 lap source): a period read from the wrong size, from a falling or leaving
        // orbit, from another body, or from a struct-default altitude of 0.
        [Fact]
        public void OrbitPeriod_ReadsElementsMeasuredHeldOrApsides()
        {
            Func<string, RecordingOptimizer.BodyFacts> facts = RecordingOptimizer.StockBodyFacts;
            RecordingOptimizer.BodyFacts k = facts("Kerbin");
            Func<double, double> period = a => 2 * Math.PI * Math.Sqrt(a * a * a / k.GravParameter);

            ProfileOrbit stored = MapLineFixtures.InOrbit();
            stored.Elements = MapLineFixtures.Conic(0, 1, 700000, 0.01);
            Assert.Equal(period(700000), MapLineGroups.OrbitPeriodSeconds(stored, "Kerbin", facts), 6);
            ProfileOrbit measured = MapLineFixtures.InOrbit(tier: ProfileEvidenceTier.Measured);
            measured.Measured = new MeasuredOrbit.Elements { SemiMajorAxis = 750000, Closed = true };
            Assert.Equal(period(750000), MapLineGroups.OrbitPeriodSeconds(measured, "Kerbin", facts), 6);
            Assert.Equal(period(k.Radius + 80000), MapLineGroups.OrbitPeriodSeconds(MapLineFixtures.Held(), "Kerbin", facts), 6);
            var apsides = new ProfileOrbit
            {
                Tier = ProfileEvidenceTier.Inferred, Body = "Kerbin", Energy = ProfileOrbitEnergy.Bound,
                Periapsis = ProfilePeriapsis.Clear, HeldAltitude = double.NaN,
                ApoapsisAltitude = 100000, PeriapsisAltitude = 60000,
            };
            Assert.Equal(period(k.Radius + 80000), MapLineGroups.OrbitPeriodSeconds(apsides, "Kerbin", facts), 6);

            ProfileOrbit falling = MapLineFixtures.Falling();
            falling.Elements = MapLineFixtures.Conic(0, 1, 700000, 0.1);
            ProfileOrbit leaving = MapLineFixtures.Leaving();
            leaving.Elements = MapLineFixtures.Conic(0, 1, 700000, 0.1);
            ProfileOrbit noSize = apsides;
            noSize.ApoapsisAltitude = 0;
            noSize.PeriapsisAltitude = 0;
            ProfileOrbit open = MapLineFixtures.InOrbit();
            open.Elements = MapLineFixtures.Conic(0, 1, -700000, 1.2);
            Assert.True(double.IsNaN(MapLineGroups.OrbitPeriodSeconds(default(ProfileOrbit), "Kerbin", facts)));
            Assert.True(double.IsNaN(MapLineGroups.OrbitPeriodSeconds(falling, "Kerbin", facts)));
            Assert.True(double.IsNaN(MapLineGroups.OrbitPeriodSeconds(leaving, "Kerbin", facts)));
            Assert.True(double.IsNaN(MapLineGroups.OrbitPeriodSeconds(noSize, "Kerbin", facts)));
            Assert.True(double.IsNaN(MapLineGroups.OrbitPeriodSeconds(open, "Kerbin", facts)));
            Assert.True(double.IsNaN(MapLineGroups.OrbitPeriodSeconds(MapLineFixtures.Held("Mun"), "Kerbin", facts)));
            Assert.True(double.IsNaN(MapLineGroups.OrbitPeriodSeconds(MapLineFixtures.Held("Nowhere"), "Nowhere", facts)));
            Assert.True(double.IsNaN(MapLineGroups.OrbitPeriodSeconds(MapLineFixtures.Held(), "Kerbin", null)));
        }

        private static MapLineGroup[] Braking(bool last, params RecordingAirPass[] passes)
            => MapLineFixtures.Groups(last
                ? MapLineFixtures.Line(MapLineFixtures.Sec(ProfilePhaseKind.Aerobraking, 0, 9000, passes: passes))
                : MapLineFixtures.Line(
                    MapLineFixtures.Sec(ProfilePhaseKind.Aerobraking, 0, 9000, passes: passes),
                    MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 9000, 12000, first: MapLineFixtures.InOrbit())));

        private static readonly RecordingAirPass[] ThreeDips =
        {
            MapLineFixtures.Pass(1000, 1200), MapLineFixtures.Pass(3000, 3150), MapLineFixtures.Pass(5000, 5100),
        };

        // catches (Q2 (a), 8.1): option (a) stopping an air pass anywhere before its group's
        // end.
        [Fact]
        public void AirPass_Q2a_DrawsEveryDipToTheGroupEnd()
        {
            MapLineGroup[] g = Braking(false, ThreeDips);
            Assert.Equal(double.PositiveInfinity, MapLineGroups.AirPassDrawStopUT(g[0], 10, MapOwnerOption.A));
            AssertAllStopAt(g[0], 10, 9000, double.PositiveInfinity, Q2a);
            AssertAllStopAt(g[0], 1100, 9000, double.PositiveInfinity, Q2a);
            AssertAllStopAt(Braking(true, ThreeDips)[0], 10, 9500, 9500, Q2a);
        }

        // catches (Q2 (b), the option taken): an air pass drawing past the next dip's exit, or
        // short of it; the next dip is the first pass that starts after the head, so a head in
        // a dip draws through the one after; past the last dip, or before a dip that lands, it
        // draws to the group's end (the last group's run-on only then).
        [Fact]
        public void AirPass_Q2b_DrawsUpToTheNextDip()
        {
            MapLineGroup[] g = Braking(false, ThreeDips);
            Assert.Equal(3, g[0].AirPasses.Count);
            Assert.Empty(g[1].AirPasses);
            Assert.Equal(1200, MapLineGroups.AirPassDrawStopUT(g[0], 10, MapOwnerOption.B));
            Assert.Equal(1200, MapLineGroups.AirPassDrawStopUT(g[0], 10));
            AssertAllStopAt(g[0], 10, 1200, double.PositiveInfinity, null);
            AssertAllStopAt(g[0], 1100, 3150, double.PositiveInfinity, null);
            AssertAllStopAt(g[0], 1200, 3150, double.PositiveInfinity, null);
            AssertAllStopAt(g[0], 3000, 5100, double.PositiveInfinity, null);
            AssertAllStopAt(g[0], 5050, 9000, double.PositiveInfinity, null);
            MapLineGroup[] lands = Braking(false, MapLineFixtures.Pass(1000, 1200), MapLineFixtures.Pass(3000, double.NaN));
            AssertAllStopAt(lands[0], 1500, 9000, double.PositiveInfinity, null);
            MapLineGroup last = Braking(true, ThreeDips)[0];
            AssertAllStopAt(last, 10, 1200, 9500, null);
            AssertAllStopAt(last, 5050, 9500, 9500, null);
        }

        // The window, the head's leg, a leg ahead across the stop, a leg past it and the open
        // arc, all read with one stop rule and one run data end.
        private static void AssertAllStopAt(MapLineGroup g, double head, double stop, double runEnd,
            Func<MapLineGroup, double, double> rule)
        {
            Assert.Equal(stop, MapLineGroups.ResolveMapDrawWindow(g, head, 0, 0, runEnd, rule).Stop);
            MapLegClip onLeg = MapLineGroups.ResolveLegClip(g, false, true, head - 50, stop + 500, head,
                double.NaN, double.NaN, runEnd, rule);
            Assert.True(onLeg.Draw);
            Assert.Equal(head, onLeg.From);
            Assert.Equal(stop, onLeg.To);
            MapLegClip across = MapLineGroups.ResolveLegClip(g, false, false, head + 10, stop + 500, head,
                double.NaN, double.NaN, runEnd, rule);
            Assert.True(across.Draw);
            Assert.Equal(stop, across.To);
            Assert.False(MapLineGroups.ResolveLegClip(g, false, false, stop + 10, stop + 500, head,
                double.NaN, double.NaN, runEnd, rule).Draw);
            MapArcClip arc = MapLineGroups.ResolveArcClip(head - 50, stop + 500, head, g, 1e12, false, false, runEnd, rule);
            Assert.Equal(MapArcClipMode.Open, arc.Mode);
            Assert.Equal(head, arc.From);
            Assert.Equal(stop, arc.To);
        }

        // catches (Q1 switch): a draw decision that reads an unknown-shape stay's stop without
        // the switch (the window, the leg clip or the arc clip left at the group end, or the
        // last group run on to the data end over a stop the answer set earlier).
        [Fact]
        public void UnknownShapeStay_SwappedAnswer_MovesEveryDrawDecision()
        {
            Func<MapLineGroup, double, double> b = (x, h)
                => x.Rule == MapGroupRule.Orbit && !x.HasStayElements ? 2500 : MapLineGroups.GroupDrawStopUT(x, h);
            MapLineGroup[] g = HeldMunStay();
            AssertAllStopAt(g[0], 100, 2500, double.PositiveInfinity, b);
            AssertAllStopAt(g[0], 100, 2500, 9e9, b);
            MapLineGroup last = HeldMunStay(withDeorbit: false)[0];
            AssertAllStopAt(last, 100, 2500, 9000, b);
        }

        // catches (Q2 switch): the same for an air pass; an answer of "no stop" (+infinity)
        // runs the last group on to the data end, an answer at the group's end stops there.
        [Fact]
        public void AirPass_SwappedAnswer_MovesEveryDrawDecision()
        {
            Func<MapLineGroup, double, double> b = (x, h)
                => x.Rule == MapGroupRule.AirPass ? 4000 : MapLineGroups.GroupDrawStopUT(x, h);
            MapLineGroup[] g = Braking(false);
            Assert.Equal(MapGroupRule.AirPass, g[0].Rule);
            AssertAllStopAt(g[0], 10, 9000, double.PositiveInfinity, null);
            AssertAllStopAt(g[0], 10, 4000, double.PositiveInfinity, b);
            MapLineGroup last = Braking(true)[0];
            Assert.True(last.IsLast);
            AssertAllStopAt(last, 10, 9500, 9500, null);
            AssertAllStopAt(last, 10, 4000, 9500, b);
            AssertAllStopAt(last, 10, 9500, 9500, (x, h) => double.PositiveInfinity);
            AssertAllStopAt(last, 10, 9000, 9500, (x, h) => x.EndUT);
        }

        // catches (3.1): a window that runs backwards (from after stop) when the head is past
        // the chain run's data end; it is empty instead.
        [Fact]
        public void HeadPastRunDataEnd_IsAnEmptyWindow()
        {
            MapLineGroup[] g = Stay();
            MapDrawWindow w = MapLineGroups.ResolveMapDrawWindow(g[0], 50, 0, 0, runDataEndUT: 40);
            Assert.Equal(50, w.From);
            Assert.Equal(50, w.Stop);
            w = MapLineGroups.ResolveMapDrawWindow(g[2], 15000, 0, 0, runDataEndUT: 14000);
            Assert.Equal(15000, w.From);
            Assert.Equal(15000, w.Stop);
            MapLegClip ahead = MapLineGroups.ResolveLegClip(g[2], false, false, 15010, 16000, 15000,
                double.NaN, double.NaN, runDataEndUT: 14000);
            Assert.False(ahead.Draw);
        }
    }

    /// <summary>
    /// The forward pass's wired window decision (3.1, step 4):
    /// <c>GhostTrajectoryPolylineRenderer.DecideForwardRunWindow</c> over a real
    /// <c>ComputeForwardWindow</c>. With no group it is today's window for every reason (C8);
    /// with one only the before-data skip stops the run (A1, A2).
    /// </summary>
    public class MapGroupForwardRunWindowTests
    {
        private const double KerbinMu = 3.5316e12;
        private static readonly Func<string, double> Mu = body => body == "Kerbin" ? KerbinMu : 6.5138398e10;

        private static GhostTrajectoryPolylineRenderer.BodySurfaceProvider Surface()
            => (string body, out GhostTrajectoryPolylineRenderer.BodySurfaceInfo info) =>
            {
                info = new GhostTrajectoryPolylineRenderer.BodySurfaceInfo { radius = body == "Kerbin" ? 600000 : 200000 };
                return true;
            };

        private static GhostTrajectoryPolylineRenderer.ForwardRunWindow Decide(MapLineGroup group,
            List<OrbitSegment> segs, double head, double dataEnd, double dataStart,
            out ForwardRenderWindow.ForwardWindow window)
        {
            window = ForwardRenderWindow.ComputeForwardWindow(segs, head, Mu, dataEnd, dataStart);
            return GhostTrajectoryPolylineRenderer.DecideForwardRunWindow(window, group, segs, head, dataEnd, Surface());
        }

        private static MapLineGroup[] Stay()
            => MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 10000, first: MapLineFixtures.InOrbit(),
                    maneuvers: new[] { MapLineFixtures.Man(ProfileBurnKind.PlaneChange, 3000, 3040) }),
                MapLineFixtures.Sec(ProfilePhaseKind.Transfer, 10000, 20000)));

        // A parking conic over more than one period (about 1958 s at 700 km).
        private static List<OrbitSegment> FullLoop()
            => new List<OrbitSegment> { MapLineFixtures.Conic(0, 10000, 700000) };

        // catches (C8): a recording with no group drawing anything but today's window: the
        // early returns of every ComputeForwardWindow reason, ResolveDrawFromUT and
        // ResolveDrawStopUT, exactly (infinities included). The source gate does not hold C8
        // (MapGroupDrawGateTests passes a no-group stop of window.StopUT or a from of the bare
        // head); this sweep does, with the cells named on the gate.
        [Fact]
        public void NoGroup_IsTodaysWindowForEveryReason()
        {
            var sets = new List<List<OrbitSegment>>
            {
                null,
                new List<OrbitSegment>(),
                FullLoop(),
                new List<OrbitSegment> { MapLineFixtures.Conic(100, 400, 700000), MapLineFixtures.Conic(500, 900, 800000) },
                new List<OrbitSegment>
                {
                    MapLineFixtures.Conic(100, 400, 700000), MapLineFixtures.Conic(400, 800, 900000, body: "Mun"),
                },
                new List<OrbitSegment>
                {
                    MapLineFixtures.Conic(100, 400, 700000), MapLineFixtures.Conic(400, 600, 700000),
                    MapLineFixtures.Conic(700, 9000, 750000),
                },
                // A gap (legs flown in physics) before the first conic of a new SOI: a head at 450
                // locates the Mun conic, whose run starts at its own start (the SOI change behind
                // it), AFTER the head. The only shape where today's From (max(runStart, head)) is
                // not the head, past the before-data return.
                new List<OrbitSegment>
                {
                    MapLineFixtures.Conic(100, 400, 700000), MapLineFixtures.Conic(500, 800, 250000, body: "Mun"),
                },
            };
            double[] heads = { double.NaN, 10, 50, 100, 200, 399.9, 450, 650, 1000, 5000, 12000 };
            double[] ends = { double.NegativeInfinity, 950, 12000 };
            double[] starts = { double.NaN, 0, 60 };
            var reasons = new HashSet<ForwardRenderWindow.ForwardStopReason>();
            int drawn = 0, skipped = 0, fromRunStart = 0;
            foreach (List<OrbitSegment> segs in sets)
            foreach (double head in heads)
            foreach (double end in ends)
            foreach (double start in starts)
            {
                GhostTrajectoryPolylineRenderer.ForwardRunWindow d = Decide(null, segs, head, end, start,
                    out ForwardRenderWindow.ForwardWindow w);
                reasons.Add(w.Reason);
                bool today = w.HasForwardRange && w.Reason != ForwardRenderWindow.ForwardStopReason.BeforeDataStart;
                Assert.Equal(today, d.Draw);
                Assert.False(d.FromProfile);
                if (!d.Draw) { skipped++; continue; }
                drawn++;
                Assert.Equal(ForwardRenderWindow.ResolveDrawFromUT(w.RunStartUT, head), d.From);
                Assert.Equal(GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(segs, head, w.StopUT, Surface()), d.Stop);
                if (w.RunStartUT > head) fromRunStart++;
            }
            Assert.True(drawn > 0 && skipped > 0, "drawn=" + drawn + " skipped=" + skipped);
            // A no-group From of the bare head would pass every other draw here.
            Assert.True(fromRunStart > 0, "no drawn case where the run starts after the head");
            foreach (ForwardRenderWindow.ForwardStopReason r in Enum.GetValues(typeof(ForwardRenderWindow.ForwardStopReason)))
                Assert.True(reasons.Contains(r), "reason never reached: " + r);
        }

        // catches (A1, R4): with a group, an icon on a full-loop closed orbit ends the pass as
        // today (nothing ahead) instead of drawing the orbit change ahead on it.
        [Fact]
        public void Grouped_IconOnClosedOrbit_DrawsTheOrbitChangeAhead()
        {
            MapLineGroup stay = Stay()[0];
            GhostTrajectoryPolylineRenderer.ForwardRunWindow today = Decide(null, FullLoop(), 1000, 10000, 0,
                out ForwardRenderWindow.ForwardWindow w);
            Assert.Equal(ForwardRenderWindow.ForwardStopReason.IconOnClosedOrbit, w.Reason);
            Assert.False(today.Draw);

            GhostTrajectoryPolylineRenderer.ForwardRunWindow d = Decide(stay, FullLoop(), 1000, 10000, 0, out _);
            Assert.True(d.Draw);
            Assert.True(d.FromProfile);
            Assert.Equal(1000, d.From);
            Assert.Equal(3040, d.Stop);
            // The plane change leg ahead draws (from its burn start, 3.2); a leg past the stay does not.
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(2990, 3040, d.From, d.Stop, 1000));
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(3040, 3100, d.From, d.Stop, 1000));
        }

        // catches (3.2, C3): the run's leg clips read anything but the answer that decided the
        // window: the head's leg not drawn from the head to the window's stop, a leg ahead
        // that straddles the stop not cut at it, a leg past the stop drawn.
        [Fact]
        public void RunLegClip_StopsAtTheWindowStop()
        {
            MapLineGroup[] g = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Ascent, 0, 200),
                MapLineFixtures.Sec(ProfilePhaseKind.Circularization, 200, 300,
                    maneuvers: new[] { MapLineFixtures.Man(ProfileBurnKind.Circularization, 270, 300) }),
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 300, 5000, first: MapLineFixtures.InOrbit())));
            var segs = new List<OrbitSegment> { MapLineFixtures.Conic(322, 5000, 700000) };
            MapLineGroup group = g[MapLineGroups.Find(g, 100)];
            GhostTrajectoryPolylineRenderer.ForwardRunWindow d = Decide(group, segs, 100, 5000, 0, out _);
            Assert.True(d.Draw);
            Assert.Same(group, d.Group);
            Assert.False(d.StayEllipse);
            Assert.Equal(300, d.Stop);

            MapLegClip head = GhostTrajectoryPolylineRenderer.DecideRunLegClip(d, true, 50, 400, 100);
            Assert.True(head.Draw);
            Assert.Equal(100, head.From);
            Assert.Equal(d.Stop, head.To);
            MapLegClip across = GhostTrajectoryPolylineRenderer.DecideRunLegClip(d, false, 250, 400, 100);
            Assert.True(across.Draw);
            Assert.True(double.IsNaN(across.From));
            Assert.Equal(d.Stop, across.To);
            MapLegClip inside = GhostTrajectoryPolylineRenderer.DecideRunLegClip(d, false, 150, 250, 100);
            Assert.True(inside.Draw && double.IsNaN(inside.From) && double.IsNaN(inside.To));
            Assert.False(GhostTrajectoryPolylineRenderer.DecideRunLegClip(d, false, 300, 400, 100).Draw);

            // No group: every leg the window lets through draws whole (C8, today's draw).
            GhostTrajectoryPolylineRenderer.ForwardRunWindow today = Decide(null, segs, 100, 5000, 0, out _);
            Assert.Null(today.Group);
            Assert.False(today.StayEllipse);
            foreach (bool onLeg in new[] { true, false })
            {
                MapLegClip whole = GhostTrajectoryPolylineRenderer.DecideRunLegClip(today, onLeg, 50, 400, 100);
                Assert.True(whole.Draw && double.IsNaN(whole.From) && double.IsNaN(whole.To));
            }
        }

        // catches (3.2 stay rows, R4): with the head on a full-loop closed orbit inside a stay,
        // the run not standing for the stay as an ellipse: the head's leg drawn beyond its
        // bracket pair, a same-orbit coast ahead drawn over the ellipse, the orbit change that
        // ends the stay not drawn from its first burn's start. A stay the head is on as an open
        // arc (no full loop) keeps the open rows.
        [Fact]
        public void RunLegClip_StayDrawnAsEllipse_DrawsTheBracketAndTheOrbitChange()
        {
            MapLineGroup stay = Stay()[0];
            GhostTrajectoryPolylineRenderer.ForwardRunWindow d = Decide(stay, FullLoop(), 1000, 10000, 0,
                out ForwardRenderWindow.ForwardWindow w);
            Assert.Equal(ForwardRenderWindow.ForwardStopReason.IconOnClosedOrbit, w.Reason);
            Assert.True(d.StayEllipse);

            MapLegClip head = GhostTrajectoryPolylineRenderer.DecideRunLegClip(d, true, 900, 1100, 1000);
            Assert.True(head.Draw);
            Assert.Equal(1000, head.From);
            Assert.Equal(1000, head.To);
            Assert.False(GhostTrajectoryPolylineRenderer.DecideRunLegClip(d, false, 1200, 2000, 1000).Draw);
            MapLegClip change = GhostTrajectoryPolylineRenderer.DecideRunLegClip(d, false, 2990, 3040, 1000);
            Assert.True(change.Draw);
            Assert.Equal(3000, change.From);

            var openSegs = new List<OrbitSegment> { MapLineFixtures.Conic(0, 1500, 700000) };
            GhostTrajectoryPolylineRenderer.ForwardRunWindow open = Decide(stay, openSegs, 1000, 10000, 0,
                out ForwardRenderWindow.ForwardWindow ow);
            Assert.NotEqual(ForwardRenderWindow.ForwardStopReason.IconOnClosedOrbit, ow.Reason);
            Assert.False(open.StayEllipse);
            MapLegClip openHead = GhostTrajectoryPolylineRenderer.DecideRunLegClip(open, true, 900, 1100, 1000);
            Assert.Equal(1000, openHead.From);
            Assert.Equal(open.Stop, openHead.To);
        }

        // catches (A2): a grouped run with no orbit segment (a line flown in physics) ending the
        // pass on NoCurrentElement, so the legs of the next chain member inside the group never
        // draw; the head's own leg stays with the head-gated pass.
        [Fact]
        public void Grouped_NoCurrentElement_DrawsTheLegsAheadAcrossMembers()
        {
            MapLineGroup[] g = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Ascent, 0, 200),
                MapLineFixtures.Sec(ProfilePhaseKind.Circularization, 200, 300,
                    maneuvers: new[] { MapLineFixtures.Man(ProfileBurnKind.Circularization, 270, 300) }),
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 300, 5000, first: MapLineFixtures.InOrbit())));
            MapLineGroup launch = g[MapLineGroups.Find(g, 50)];
            Assert.Equal(300, launch.EndUT);
            foreach (List<OrbitSegment> none in new[] { null, new List<OrbitSegment>() })
            {
                GhostTrajectoryPolylineRenderer.ForwardRunWindow today = Decide(null, none, 50, 5000, 0,
                    out ForwardRenderWindow.ForwardWindow w);
                Assert.Equal(ForwardRenderWindow.ForwardStopReason.NoCurrentElement, w.Reason);
                Assert.False(today.Draw);
                GhostTrajectoryPolylineRenderer.ForwardRunWindow d = Decide(launch, none, 50, 5000, 0, out _);
                Assert.True(d.Draw);
                Assert.Equal(50, d.From);
                Assert.Equal(300, d.Stop);
                // Member 1's leg holds the head (head-gated pass); member 2's legs ahead draw
                // up to the group end, a leg of the next group does not.
                Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(0, 120, d.From, d.Stop, 50));
                Assert.True(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(120, 260, d.From, d.Stop, 50));
                Assert.True(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(260, 300, d.From, d.Stop, 50));
                Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(300, 340, d.From, d.Stop, 50));
            }
        }

        // catches (C9, 3.1): a group drawing a recording that has not started yet; the
        // before-data skip is an early return in both paths.
        [Fact]
        public void Grouped_BeforeDataStart_StillSkips()
        {
            GhostTrajectoryPolylineRenderer.ForwardRunWindow d = Decide(Stay()[0], FullLoop(), 10, 10000, 100,
                out ForwardRenderWindow.ForwardWindow w);
            Assert.Equal(ForwardRenderWindow.ForwardStopReason.BeforeDataStart, w.Reason);
            Assert.False(d.Draw);
        }

        // catches (3.1): a head past the chain run's data end drawing a group's legs or arcs.
        [Fact]
        public void Grouped_HeadPastTheRunDataEnd_DrawsNothingAhead()
        {
            MapLineGroup transfer = Stay()[2];
            var segs = new List<OrbitSegment> { MapLineFixtures.Conic(14500, 16000, 900000) };
            GhostTrajectoryPolylineRenderer.ForwardRunWindow d = Decide(transfer, segs, 15000, 14000, 0, out _);
            Assert.True(d.Draw);
            Assert.Equal(15000, d.From);
            Assert.Equal(15000, d.Stop);
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(15010, 15100, d.From, d.Stop, 15000));
            Assert.Empty(GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                segs, d.From, d.Stop, 15000, Surface()));
            // A conic starting past the stop takes no seam bridge.
            Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeConicOutsideDrawWindow(15000, 16000, 15000, d.Stop));
        }

        // catches (the career Minmus ascent reading, 2026-12-04): a launch group stopping
        // anywhere but at the circularization's end. Today the line runs on to the parking
        // conic's start (520804.6 in the reading, here 322); with the group it stops at the
        // burn's end (520782.6, here 300), so a coast leg after the burn no longer draws ahead
        // of a climbing ghost, and the climb and the burn still do.
        [Fact]
        public void Grouped_LaunchGroupStopsAtTheCircularizationEnd()
        {
            MapLineGroup[] g = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Ascent, 0, 200),
                MapLineFixtures.Sec(ProfilePhaseKind.Circularization, 200, 300,
                    maneuvers: new[] { MapLineFixtures.Man(ProfileBurnKind.Circularization, 270, 300) }),
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 300, 5000, first: MapLineFixtures.InOrbit())));
            var segs = new List<OrbitSegment> { MapLineFixtures.Conic(322, 5000, 700000) };
            GhostTrajectoryPolylineRenderer.ForwardRunWindow today = Decide(null, segs, 100, 5000, 0, out _);
            Assert.True(today.Draw);
            Assert.Equal(322, today.Stop);
            GhostTrajectoryPolylineRenderer.ForwardRunWindow d = Decide(g[MapLineGroups.Find(g, 100)], segs, 100, 5000, 0, out _);
            Assert.Equal(300, d.Stop);
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(200, 300, d.From, d.Stop, 100));
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(300, 322, today.From, today.Stop, 100));
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(300, 322, d.From, d.Stop, 100));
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

        // catches (3.2, C4): a head on its leg's first sample with the stop at the head (a head
        // at the group's end) not drawing the head's leg, which would drop the marker ride and
        // the ownership publish; it draws at least the two samples around the head.
        [Fact]
        public void ResolveLegClip_HeadLeg_AlwaysDraws()
        {
            MapLineGroup open = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Transfer, 0, 35),
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 35, 100)))[0];
            MapLegClip c = MapLineGroups.ResolveLegClip(open, false, true, 35, 50, 35, double.NaN, double.NaN);
            Assert.True(c.Draw);
            Assert.Equal(35, c.From);
            Assert.Equal(35, c.To);
            double[] uts = { 35, 40, 45, 50 };
            GhostTrajectoryPolylineRenderer.ResolveLegDrawWindow(uts, uts.Length, c.From, c.To, out int s, out int e);
            Assert.Equal((0, 1), (s, e));
        }

        // catches (C8, C4): the leg draw window narrowing a leg with no clip, no per-sample UTs
        // or UTs of another length, or reading the clip any other way than the index range.
        [Fact]
        public void ResolveLegDrawWindow_WholeLegWithoutAClip()
        {
            (int, int) W(double[] uts, int m, double from, double to)
            {
                GhostTrajectoryPolylineRenderer.ResolveLegDrawWindow(uts, m, from, to, out int s, out int e);
                return (s, e);
            }
            Assert.Equal((0, 5), W(Uts, 6, double.NaN, double.NaN));
            Assert.Equal((0, 5), W(null, 6, 25, 35));
            Assert.Equal((0, 5), W(new double[] { 0, 10, 20 }, 6, 25, 35));
            Assert.Equal((0, 0), W(null, 1, 25, 35));
            foreach (double from in new[] { double.NaN, -5, 0, 15, 20, 50 })
                foreach (double to in new[] { double.NaN, -5, 20, 25, 50, 99 })
                {
                    if (double.IsNaN(from) && double.IsNaN(to)) continue;
                    Assert.Equal(Range(from, to), W(Uts, 6, from, to));
                }
        }

        // catches (3.2, C3): the marker riding off the drawn line: for the head's leg drawn from
        // the head (to any stop) or as its bracket pair, the point the ride lerps to
        // (scratchScaledSpace[idx..idx+1] at frac) lies inside the drawn sample range, a head
        // exactly on a sample included.
        [Fact]
        public void MarkerRide_StaysOnTheDrawnRange()
        {
            int m = Uts.Length;
            for (double head = 0; head <= 50; head += 2.5)
            {
                GhostTrajectoryPolylineRenderer.ResolveMarkerBracket(Uts, m, head, out int idx, out float frac);
                double at = idx + frac;
                foreach (double stop in new[] { head, head + 1, 35, 50, 1e9 })
                {
                    GhostTrajectoryPolylineRenderer.ResolveLegDrawWindow(Uts, m, head, Math.Max(stop, head), out int s, out int e);
                    Assert.True(at >= s && at <= e,
                        "head " + head + " stop " + stop + ": ride at " + at + " outside [" + s + ", " + e + "]");
                }
                GhostTrajectoryPolylineRenderer.ResolveLegDrawWindow(Uts, m, head, head, out int bs, out int be);
                Assert.True(at >= bs && at <= be, "bracket pair at head " + head);
                Assert.True(be - bs >= 1);
            }
            // A head on a sample rides that sample, which the head clip starts at.
            GhostTrajectoryPolylineRenderer.ResolveMarkerBracket(Uts, m, 20, out int i20, out float f20);
            Assert.Equal(2.0, i20 + f20, 6);
            GhostTrajectoryPolylineRenderer.ResolveLegDrawWindow(Uts, m, 20, 50, out int s20, out _);
            Assert.Equal(2, s20);
        }

        // catches (7.1): the Leg clipped: line losing a token or printing culture-dependent.
        [Fact]
        public void FormatLegClipLine_IsInvariant()
        {
            var prior = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                string line = GhostTrajectoryPolylineRenderer.FormatLegClipLine(new GhostTrajectoryPolylineRenderer.LegClipLogState
                {
                    RecordingId = "r1", LegIndex = 2, Forward = false, From = 12.34, To = double.NaN,
                    DrawStart = 1, DrawEnd = 5, PointCount = 6,
                });
                Assert.Equal("Leg clipped: rec=r1 leg=2 kind=head from=12.3 to=NaN drawStart=1 drawEnd=5 m=6", line);
                Assert.EndsWith(" m=6 inSpace=1", GhostTrajectoryPolylineRenderer.FormatLegClipLine(
                    new GhostTrajectoryPolylineRenderer.LegClipLogState { RecordingId = "r1", PointCount = 6, InSpace = true }));
            }
            finally { System.Threading.Thread.CurrentThread.CurrentCulture = prior; }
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

        // catches (3.2): a leg wholly behind the head (not the head's leg) drawn, in an open
        // group or a stay; with no group today's whole leg stays.
        [Fact]
        public void ResolveLegClip_LegBehindTheHead_IsNotDrawn()
        {
            MapLineGroup open = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Transfer, 0, 35),
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 35, 100)))[0];
            Assert.False(MapLineGroups.ResolveLegClip(open, false, false, 0, 10, 12, double.NaN, double.NaN).Draw);
            Assert.False(MapLineGroups.ResolveLegClip(open, false, false, 0, 12, 12, double.NaN, double.NaN).Draw);
            Assert.True(MapLineGroups.ResolveLegClip(open, false, false, 0, 13, 12, double.NaN, double.NaN).Draw);
            MapLineGroup stay = StayClosedByPlaneChange();
            Assert.False(MapLineGroups.ResolveLegClip(stay, true, false, 38, 44, 44.5, double.NaN, double.NaN).Draw);
            Assert.True(MapLineGroups.ResolveLegClip(null, false, false, 0, 10, 12, double.NaN, double.NaN).Draw);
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
    public partial class GhostOrbitArcClipTests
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

    /// <summary>The arc Prefix's wiring decisions (3.3 as built, step 6), and the forward
    /// pass's stay test and bridge guard that follow it.</summary>
    public partial class GhostOrbitArcClipTests
    {
        private static readonly Func<string, RecordingOptimizer.BodyFacts> Facts = RecordingOptimizer.StockBodyFacts;

        // catches (3.3, 3.7): a head at or past the stop (the 1 s floor puts the arc behind the
        // head) drawn as that 1 s arc, or hidden, instead of today's segment span; the open
        // clip ahead of it unchanged.
        [Fact]
        public void ResolveGhostArcClip_NothingAhead_KeepsTheSegment()
        {
            MapLineGroup t = Group(ProfilePhaseKind.Transfer, 0, 5000);
            MapArcClip raw = MapLineGroups.ResolveArcClip(100, 400, 250, t, 9000, false, false, runDataEndUT: 250);
            Assert.Equal(MapArcClipMode.Open, raw.Mode);
            Assert.True(raw.To <= 250);
            MapArcClip c = MapLineGroups.ResolveGhostArcClip(100, 400, 250, t, 9000, false, false, runDataEndUT: 250);
            Assert.Equal(MapArcClipMode.Segment, c.Mode);
            Assert.Equal(100, c.From);
            Assert.Equal(400, c.To);
            MapArcClip ahead = MapLineGroups.ResolveGhostArcClip(100, 400, 250, t, 9000, false, false, runDataEndUT: 260);
            Assert.Equal(MapArcClipMode.Open, ahead.Mode);
            Assert.Equal(250, ahead.From);
            Assert.Equal(260, ahead.To);
        }

        // catches: the wiring wrapper deciding anything but ResolveArcClip where something lies
        // ahead (a stay, today's full period, the segment, the open clip).
        [Fact]
        public void ResolveGhostArcClip_IsResolveArcClipWithSomethingAhead()
        {
            MapLineGroup[] groups = { null, Group(ProfilePhaseKind.Orbit, 0, 5000), Group(ProfilePhaseKind.Transfer, 0, 300) };
            int compared = 0;
            foreach (MapLineGroup g in groups)
            foreach (double head in new[] { 50.0, 100, 250, 299.5, 399.9, 400, 450 })
            foreach (bool clear in new[] { false, true })
            foreach (double period in new[] { 200.0, 2000, double.NaN })
            {
                MapArcClip a = MapLineGroups.ResolveArcClip(100, 400, head, g, period, false, clear);
                MapArcClip b = MapLineGroups.ResolveGhostArcClip(100, 400, head, g, period, false, clear);
                if (a.Mode == MapArcClipMode.Open && !(a.To > head)) continue;
                Assert.Equal(a.Mode, b.Mode);
                Assert.Equal(a.From, b.From);
                Assert.Equal(a.To, b.To);
                compared++;
            }
            Assert.True(compared > 100, "compared=" + compared);
        }

        // catches (2.8): the arc Prefix reading a group for an overlap instance, a loop-shifted
        // pid, an epoch-shifted pid, with no answer this frame or an answer at another head;
        // and the order of the reasons.
        [Fact]
        public void ArcFallbackReason_FallsBackOnEveryArcFact()
        {
            Assert.Null(MapLineGroups.ArcFallbackReason(false, false, 0, true, 500, 500));
            Assert.Null(MapLineGroups.ArcFallbackReason(false, false, double.NaN, true, 500, 500));
            Assert.Equal(MapGroupFallback.Overlap, MapLineGroups.ArcFallbackReason(true, true, 3, false, 1, 2));
            Assert.Equal(MapGroupFallback.LoopShifted, MapLineGroups.ArcFallbackReason(false, true, 0, true, 500, 500));
            Assert.Equal(MapGroupFallback.LoopShifted, MapLineGroups.ArcFallbackReason(false, false, -12.5, false, 1, 2));
            Assert.Equal(MapLineGroups.ArcNoRunAnswer, MapLineGroups.ArcFallbackReason(false, false, 0, false, 500, 500));
            Assert.Equal(MapLineGroups.ArcOtherHead, MapLineGroups.ArcFallbackReason(false, false, 0, true, 499.9, 500));
            Assert.Equal(MapLineGroups.ArcOtherHead, MapLineGroups.ArcFallbackReason(false, false, 0, true, double.NaN, 500));
        }

        private static readonly MapLineGroups.ArcPidFacts NoFacts = default(MapLineGroups.ArcPidFacts);

        private static bool StayFull(MapLineGroup group, List<OrbitSegment> segs, double head,
            MapLineGroups.ArcPidFacts facts, bool boundsFound, double bs, double be,
            Func<string, RecordingOptimizer.BodyFacts> bodyFacts)
            => GhostTrajectoryPolylineRenderer.DecideStockLineFullAtHead(group, segs, head, facts, boundsFound, bs, be, bodyFacts,
                out _, out _, out _);

        // catches (R6, 4.7, FRM-2's frm2-on-parking): a stay stored over less than a period, the
        // stock line holding the head, not drawn as its full ellipse; and the cases that must
        // keep today's clip: no visible bounds, bounds not holding the head, a falling or leaving
        // conic, no group, no body facts, a head on no map display conic.
        [Fact]
        public void DecideStockLineFullAtHead_ShortStayWithAStockLine_IsFull()
        {
            MapLineGroup stay = Group(ProfilePhaseKind.Orbit, 0, 5000);
            var parking = new List<OrbitSegment> { MapLineFixtures.Conic(281.16, 581.16, 700000) };
            Assert.True(StayFull(stay, parking, 400, NoFacts, true, 281.16, 581.16, Facts));
            Assert.False(StayFull(stay, parking, 400, NoFacts, false, 281.16, 581.16, Facts));
            Assert.False(StayFull(null, parking, 400, NoFacts, true, 281.16, 581.16, Facts));
            Assert.False(StayFull(stay, parking, 600, NoFacts, true, 281.16, 581.16, Facts));
            Assert.False(StayFull(stay, parking, 250, NoFacts, true, 281.16, 581.16, Facts));
            Assert.False(StayFull(stay, parking, 400, NoFacts, true, 281.16, 581.16, null));
            Assert.False(StayFull(stay, null, 400, NoFacts, true, 281.16, 581.16, Facts));
            // Bounds that hold the head but no map display conic at it (before the first conic).
            Assert.False(StayFull(stay, parking, 100, NoFacts, true, 0, 581.16, Facts));
            var falling = new List<OrbitSegment> { MapLineFixtures.Conic(281.16, 581.16, 450000, ecc: 0.5) };
            Assert.False(StayFull(stay, falling, 400, NoFacts, true, 281.16, 581.16, Facts));
            // The conic read is the one holding the head, not the window's first.
            var fallThenPark = new List<OrbitSegment>
            {
                MapLineFixtures.Conic(81.16, 281.16, 450000, ecc: 0.5), MapLineFixtures.Conic(281.16, 581.16, 700000),
            };
            Assert.True(StayFull(stay, fallThenPark, 400, NoFacts, true, 281.16, 581.16, Facts));
            var parkThenFall = new List<OrbitSegment>
            {
                MapLineFixtures.Conic(81.16, 281.16, 700000), MapLineFixtures.Conic(281.16, 581.16, 450000, ecc: 0.5),
            };
            Assert.False(StayFull(stay, parkThenFall, 400, NoFacts, true, 281.16, 581.16, Facts));
            Assert.False(StayFull(Group(ProfilePhaseKind.Transfer, 0, 5000), parking, 400, NoFacts, true, 281.16, 581.16, Facts));
            // The transfer-sized stay of FRM-2's frm2-on-transfer (8,000 km, e 0.9): bound and clear.
            var transfer = new List<OrbitSegment> { MapLineFixtures.Conic(881.16, 1781.16, 8000000, ecc: 0.9) };
            Assert.True(StayFull(Group(ProfilePhaseKind.Orbit, 881.16, 1781.16), transfer, 1200, NoFacts, true, 881.16, 1781.16, Facts));
        }

        // catches (fix-up item 3): the reviewer's reachable disagreement. A head in a brief gap
        // between two equivalent conics: the visible bounds widen over the gap (the map display
        // rule) and the arc Prefix used to draw the full ellipse while the stay test, reading only
        // a stored conic holding the head, said false, so the head's leg was drawn too. The stay
        // test now reads the map display's conic (the one before the gap); a falling pair across
        // the same gap stays open, and a gap between unlike conics carries nothing.
        [Fact]
        public void DecideStockLineFullAtHead_HeadInAGapBetweenEquivalentConics_ReadsTheConicBefore()
        {
            MapLineGroup stay = Group(ProfilePhaseKind.Orbit, 0, 5000);
            var split = new List<OrbitSegment>
            {
                MapLineFixtures.Conic(281.16, 400, 700000), MapLineFixtures.Conic(410, 581.16, 700000),
            };
            Assert.True(TrajectoryMath.TryGetOrbitWindowForMapDisplay(split, 405, out OrbitSegment held,
                out double bs, out double be, out _, out _, out bool carried));
            Assert.True(carried);
            Assert.Equal(281.16, held.startUT);
            Assert.Equal(281.16, bs);
            Assert.Equal(581.16, be);
            Assert.True(StayFull(stay, split, 405, NoFacts, true, bs, be, Facts));
            var fallingSplit = new List<OrbitSegment>
            {
                MapLineFixtures.Conic(281.16, 400, 450000, ecc: 0.5), MapLineFixtures.Conic(410, 581.16, 450000, ecc: 0.5),
            };
            Assert.False(StayFull(stay, fallingSplit, 405, NoFacts, true, 281.16, 581.16, Facts));
            var unlike = new List<OrbitSegment>
            {
                MapLineFixtures.Conic(281.16, 400, 700000), MapLineFixtures.Conic(410, 581.16, 750000),
            };
            Assert.False(StayFull(stay, unlike, 405, NoFacts, true, 281.16, 581.16, Facts));
        }

        // catches (reviewer mF): the stay test ignoring the arc Prefix's fallback facts, so the
        // forward pass hides the head's leg for a line the Prefix draws today's way.
        [Fact]
        public void DecideStockLineFullAtHead_FallbackFacts_AreNeverFull()
        {
            MapLineGroup stay = Group(ProfilePhaseKind.Orbit, 0, 5000);
            var parking = new List<OrbitSegment> { MapLineFixtures.Conic(281.16, 581.16, 700000) };
            Assert.True(StayFull(stay, parking, 400, NoFacts, true, 281.16, 581.16, Facts));
            Assert.False(StayFull(stay, parking, 400, new MapLineGroups.ArcPidFacts { OverlapInstance = true },
                true, 281.16, 581.16, Facts));
            Assert.False(StayFull(stay, parking, 400, new MapLineGroups.ArcPidFacts { LoopShifted = true },
                true, 281.16, 581.16, Facts));
            Assert.False(StayFull(stay, parking, 400, new MapLineGroups.ArcPidFacts { EpochShift = -12.5 },
                true, 281.16, 581.16, Facts));
        }

        // The live orbit the plan cells hand the Prefix: the shape of the stay conic every
        // Answer carries, unless a cell says otherwise.
        private const double LiveSma = 700000;
        private const double LiveEcc = 0.001;

        private static MapLineGroups.RunArcAnswer Answer(MapLineGroup group, double head, uint stockLinePid = 0u,
            double runDataEndUT = double.PositiveInfinity, double staySma = LiveSma, double stayEcc = LiveEcc)
            => new MapLineGroups.RunArcAnswer
            {
                Answered = true, Group = group, HeadUT = head, RunDataEndUT = runDataEndUT, StockLinePid = stockLinePid,
                StaySma = staySma, StayEcc = stayEcc,
            };

        // catches (reviewer mA): the open clip ignoring the head (the passed part of the stock
        // line sampled), and the clipFrom= / clipTo= tokens disagreeing with the sampled window;
        // the group's end stops the window (R7).
        [Fact]
        public void DecideGhostArcDraw_Open_SamplesFromTheHead()
        {
            MapLineGroup t = Group(ProfilePhaseKind.Transfer, 0, 5000);
            MapLineGroups.ArcDrawPlan p = MapLineGroups.DecideGhostArcDraw(7u, NoFacts, Answer(t, 1000), 1000,
                0, 3000, 9000, false, LiveSma, LiveEcc);
            Assert.Null(p.FallbackReason);
            Assert.Equal(MapLineGroups.MapArcDraw.Sample, p.Draw);
            Assert.Equal(1000, p.FromUT);
            Assert.Equal(3000, p.ToUT);
            Assert.True(p.FromHead);
            Assert.False(p.ToGroup);
            Assert.False(p.LogFullStay);
            MapLineGroups.ArcDrawPlan q = MapLineGroups.DecideGhostArcDraw(7u, NoFacts,
                Answer(Group(ProfilePhaseKind.Transfer, 0, 300), 250), 250, 100, 4000, 9000, false, LiveSma, LiveEcc);
            Assert.Equal(MapLineGroups.MapArcDraw.Sample, q.Draw);
            Assert.Equal(250, q.FromUT);
            Assert.Equal(300, q.ToUT);
            Assert.True(q.FromHead);
            Assert.True(q.ToGroup);
        }

        // catches (reviewer mG, and mC through ReadRunArcAnswer below): the run data end not
        // passed, so the line runs past the last recorded data.
        [Fact]
        public void DecideGhostArcDraw_Open_StopsAtTheRunDataEnd()
        {
            MapLineGroup t = Group(ProfilePhaseKind.Transfer, 0, 5000);
            MapLineGroups.ArcDrawPlan p = MapLineGroups.DecideGhostArcDraw(7u, NoFacts,
                Answer(t, 1000, runDataEndUT: 1500), 1000, 0, 3000, 9000, false, LiveSma, LiveEcc);
            Assert.Equal(MapLineGroups.MapArcDraw.Sample, p.Draw);
            Assert.Equal(1000, p.FromUT);
            Assert.Equal(1500, p.ToUT);
            Assert.True(p.ToGroup);
        }

        // catches (reviewer mB, fix-up item 3): the stay drawn whole other than exactly when the
        // forward pass counted this vessel's line as drawn whole: the branch disabled, another
        // vessel's answer taken, no pid, or the Prefix deciding a stay of its own (an orbit group
        // with no stored answer for this pid is clipped open from the head).
        [Fact]
        public void DecideGhostArcDraw_StayFollowsTheStoredAnswer()
        {
            MapLineGroup stay = Group(ProfilePhaseKind.Orbit, 0, 5000);
            MapLineGroups.ArcDrawPlan s = MapLineGroups.DecideGhostArcDraw(7u, NoFacts, Answer(stay, 400, 7u), 400,
                281.16, 581.16, 2000, false, LiveSma, LiveEcc);
            Assert.Equal(MapLineGroups.MapArcDraw.StockStay, s.Draw);
            Assert.True(s.LogFullStay);
            Assert.Equal(281.16, s.FromUT);
            Assert.Equal(581.16, s.ToUT);
            MapLineGroups.ArcDrawPlan longStay = MapLineGroups.DecideGhostArcDraw(7u, NoFacts, Answer(stay, 400, 7u), 400,
                281.16, 2581.16, 2000, false, LiveSma, LiveEcc);
            Assert.Equal(MapLineGroups.MapArcDraw.StockStay, longStay.Draw);
            Assert.False(longStay.LogFullStay);
            foreach (uint stored in new[] { 0u, 8u })
            {
                MapLineGroups.ArcDrawPlan o = MapLineGroups.DecideGhostArcDraw(7u, NoFacts, Answer(stay, 400, stored), 400,
                    281.16, 581.16, 2000, false, LiveSma, LiveEcc);
                Assert.Equal(MapLineGroups.MapArcDraw.Sample, o.Draw);
                Assert.Equal(400, o.FromUT);
                Assert.Equal(581.16, o.ToUT);
                Assert.True(o.FromHead);
            }
            Assert.Equal(MapLineGroups.MapArcDraw.Sample, MapLineGroups.DecideGhostArcDraw(0u, NoFacts,
                Answer(stay, 400, 0u), 400, 281.16, 581.16, 2000, false, LiveSma, LiveEcc).Draw);
        }

        // catches (the step 6 flight's first FRM-2 stay frame, `period=78508.2` with span 300.0):
        // the stay drawn whole while the live orbit stock would draw is another conic than the
        // one the stay test read (the map vessel's creation seed, or the previous conic until
        // the map lifecycle replaces it). That frame is clipped as without a stay, from the head;
        // a fragment of the same coast within the map display's tolerances still draws whole,
        // and a stay with no shape (NaN) never does.
        [Fact]
        public void DecideGhostArcDraw_StayOnAnotherLiveConic_IsClipped()
        {
            MapLineGroup stay = Group(ProfilePhaseKind.Orbit, 0, 5000);
            MapLineGroups.ArcDrawPlan seed = MapLineGroups.DecideGhostArcDraw(7u, NoFacts, Answer(stay, 400, 7u), 400,
                281.16, 581.16, 78508.2, false, 8200000, 0.88);
            Assert.Equal(MapLineGroups.MapArcDraw.Sample, seed.Draw);
            Assert.True(seed.StayNotLive);
            Assert.False(seed.LogFullStay);
            Assert.Null(seed.FallbackReason);
            Assert.Equal(400, seed.FromUT);
            Assert.Equal(581.16, seed.ToUT);
            Assert.True(seed.FromHead);
            // The previous parking conic (720 km, e 0.02) is another conic too.
            Assert.True(MapLineGroups.DecideGhostArcDraw(7u, NoFacts, Answer(stay, 400, 7u), 400,
                281.16, 581.16, 2042.6, false, 720000, 0.02).StayNotLive);
            // Same shape only in one element: still another conic.
            Assert.True(MapLineGroups.DecideGhostArcDraw(7u, NoFacts, Answer(stay, 400, 7u), 400,
                281.16, 581.16, 1958.1, false, LiveSma, 0.002).StayNotLive);
            // A fragment of the same coast: within tolerance, drawn whole.
            MapLineGroups.ArcDrawPlan frag = MapLineGroups.DecideGhostArcDraw(7u, NoFacts, Answer(stay, 400, 7u), 400,
                281.16, 581.16, 1958.1, false, LiveSma + 0.5, LiveEcc + 1e-6);
            Assert.Equal(MapLineGroups.MapArcDraw.StockStay, frag.Draw);
            Assert.False(frag.StayNotLive);
            MapLineGroups.ArcDrawPlan noShape = MapLineGroups.DecideGhostArcDraw(7u, NoFacts,
                Answer(stay, 400, 7u, staySma: double.NaN, stayEcc: double.NaN), 400, 281.16, 581.16, 1958.1, false,
                LiveSma, LiveEcc);
            Assert.Equal(MapLineGroups.MapArcDraw.Sample, noShape.Draw);
            Assert.True(noShape.StayNotLive);
            // No stay stored for this pid: nothing to refuse.
            Assert.False(MapLineGroups.DecideGhostArcDraw(7u, NoFacts, Answer(stay, 400, 8u), 400,
                281.16, 581.16, 78508.2, false, 8200000, 0.88).StayNotLive);
        }

        // catches: the shape tolerances drifting from the sma and ecc tolerances of the map
        // display's same-orbit rule (TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay), so
        // a coast the map draws as one conic is refused its stay, or another shape passes. The
        // test is shape only by design: the rule's body and angle checks are not taken (a plane
        // change alone passes; MapLineGroups.IsSameConicShape says why).
        [Fact]
        public void IsSameConicShape_UsesTheDisplayRulesSmaAndEccTolerances()
        {
            var cases = new[]
            {
                (700000.0, 0.001, 700000.0, 0.001), (700000.0, 0.001, 700010.0, 0.001),
                (700000.0, 0.001, 700010.1, 0.001), (8000000.0, 0.9, 8000008.0, 0.9),
                (8000000.0, 0.9, 8000008.1, 0.9), (700000.0, 0.001, 700000.0, 0.00101),
                (700000.0, 0.001, 700000.0, 0.0011), (700000.0, 0.001, 8200000.0, 0.88),
                (-509631.0, 1.6682, -509631.4, 1.6682),
            };
            foreach (var c in cases)
            {
                OrbitSegment a = MapLineFixtures.Conic(0, 100, c.Item1, ecc: c.Item2);
                OrbitSegment b = MapLineFixtures.Conic(100, 200, c.Item3, ecc: c.Item4);
                Assert.Equal(TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(a, b),
                    MapLineGroups.IsSameConicShape(c.Item1, c.Item2, c.Item3, c.Item4));
            }
            Assert.False(MapLineGroups.IsSameConicShape(double.NaN, 0.001, 700000, 0.001));
            Assert.False(MapLineGroups.IsSameConicShape(700000, double.NaN, 700000, 0.001));
            Assert.False(MapLineGroups.IsSameConicShape(700000, 0.001, double.NaN, 0.001));
            // Shape only: a plane change the display rule calls another orbit is the same shape.
            Assert.False(TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(
                MapLineFixtures.Conic(0, 100, 700000), MapLineFixtures.Conic(100, 200, 700000, inc: 5)));
            Assert.True(MapLineGroups.IsSameConicShape(700000, 0.001, 700000, 0.001));
        }

        // catches (the fix-up re-review): `Arc group fallback:` printing every frame for a reason
        // that flips every frame (no-run / none alternating), where the first step 6 build
        // rate-limited it to 5 s; and the change-based print lost (a held reason printed again,
        // a new reason inside the window not printed).
        [Fact]
        public void DecideArcFallbackPrint_ChangeBasedUnderAFiveSecondFloor()
        {
            var st = new MapLineGroups.ArcFallbackPrintState();
            const int Flight = 7, Ts = 8;
            Assert.False(MapLineGroups.DecideArcFallbackPrint(st, null, Flight, 0.0));
            Assert.True(MapLineGroups.DecideArcFallbackPrint(st, MapLineGroups.ArcNoRunAnswer, Flight, 0.0));
            // Held: never again, however long.
            Assert.False(MapLineGroups.DecideArcFallbackPrint(st, MapLineGroups.ArcNoRunAnswer, Flight, 100.0));
            // Flipping every frame inside the window: silent.
            int prints = 0;
            var st2 = new MapLineGroups.ArcFallbackPrintState();
            for (int frame = 0; frame < 300; frame++)
            {
                double now = frame * 0.016;
                string reason = frame % 2 == 0 ? MapLineGroups.ArcNoRunAnswer : null;
                if (MapLineGroups.DecideArcFallbackPrint(st2, reason, Flight, now)) prints++;
            }
            Assert.Equal(1, prints);
            // A new reason inside the window prints; the old one does not return.
            Assert.True(MapLineGroups.DecideArcFallbackPrint(st2, MapLineGroups.ArcOtherHead, Flight, 4.9));
            Assert.False(MapLineGroups.DecideArcFallbackPrint(st2, MapLineGroups.ArcNoRunAnswer, Flight, 4.95));
            // Past the window the flip prints again, once.
            Assert.False(MapLineGroups.DecideArcFallbackPrint(st2, null, Flight, 5.1));
            Assert.True(MapLineGroups.DecideArcFallbackPrint(st2, MapLineGroups.ArcNoRunAnswer, Flight, 5.2));
            Assert.False(MapLineGroups.DecideArcFallbackPrint(st2, null, Flight, 5.3));
            Assert.False(MapLineGroups.DecideArcFallbackPrint(st2, MapLineGroups.ArcNoRunAnswer, Flight, 5.4));
            // A scene change opens a new window and counts as a change.
            Assert.True(MapLineGroups.DecideArcFallbackPrint(st2, MapLineGroups.ArcNoRunAnswer, Ts, 5.5));
            Assert.False(MapLineGroups.DecideArcFallbackPrint(null, MapLineGroups.ArcNoRunAnswer, Flight, 0.0));
        }

        // catches (2.8, C8): a fallback taking the stored answer (its stay or its group); the
        // fallback line is today's: the stored segment, or stock's full ellipse over a period.
        [Fact]
        public void DecideGhostArcDraw_Fallback_IsTodaysLine()
        {
            MapLineGroup stay = Group(ProfilePhaseKind.Orbit, 0, 5000);
            var cases = new[]
            {
                (new MapLineGroups.ArcPidFacts { OverlapInstance = true }, Answer(stay, 400, 7u), MapGroupFallback.Overlap),
                (new MapLineGroups.ArcPidFacts { LoopShifted = true }, Answer(stay, 400, 7u), MapGroupFallback.LoopShifted),
                (new MapLineGroups.ArcPidFacts { EpochShift = 3 }, Answer(stay, 400, 7u), MapGroupFallback.LoopShifted),
                (NoFacts, new MapLineGroups.RunArcAnswer { HeadUT = double.NaN, RunDataEndUT = double.PositiveInfinity },
                    MapLineGroups.ArcNoRunAnswer),
                (NoFacts, Answer(stay, 399, 7u), MapLineGroups.ArcOtherHead),
            };
            foreach (var c in cases)
            {
                MapLineGroups.ArcDrawPlan p = MapLineGroups.DecideGhostArcDraw(7u, c.Item1, c.Item2, 400,
                    281.16, 581.16, 2000, false, LiveSma, LiveEcc);
                Assert.Equal(c.Item3, p.FallbackReason);
                Assert.Equal(MapLineGroups.MapArcDraw.Sample, p.Draw);
                Assert.Equal(281.16, p.FromUT);
                Assert.Equal(581.16, p.ToUT);
                Assert.False(p.FromHead);
                Assert.False(p.ToGroup);
                MapLineGroups.ArcDrawPlan full = MapLineGroups.DecideGhostArcDraw(7u, c.Item1, c.Item2, 400,
                    281.16, 2381.16, 2000, false, LiveSma, LiveEcc);
                Assert.Equal(MapLineGroups.MapArcDraw.StockFullPeriod, full.Draw);
                Assert.False(full.LogFullStay);
            }
        }

        // catches (today's rule kept): a line stored over a period or more drawn other than
        // stock's full ellipse; a hyperbola never full.
        [Fact]
        public void DecideGhostArcDraw_FullPeriod_IsStocksEllipse()
        {
            MapLineGroup t = Group(ProfilePhaseKind.Transfer, 0, 5000);
            Assert.Equal(MapLineGroups.MapArcDraw.StockFullPeriod, MapLineGroups.DecideGhostArcDraw(7u, NoFacts,
                Answer(t, 200), 200, 100, 2100, 2000, false, LiveSma, LiveEcc).Draw);
            Assert.Equal(MapLineGroups.MapArcDraw.Sample, MapLineGroups.DecideGhostArcDraw(7u, NoFacts,
                Answer(t, 200), 200, 100, 2099, 2000, false, LiveSma, LiveEcc).Draw);
            MapLineGroups.ArcDrawPlan h = MapLineGroups.DecideGhostArcDraw(7u, NoFacts, Answer(t, 200), 200,
                100, 40000, double.NaN, true, LiveSma, LiveEcc);
            Assert.Equal(MapLineGroups.MapArcDraw.Sample, h.Draw);
            Assert.Equal(200, h.FromUT);
        }

        // catches (reviewer mC): the stored answer read without its run data end, its stay pid
        // or its group, or another frame's answer taken.
        [Fact]
        public void ReadRunArcAnswer_CarriesTheStoredAnswerForItsFrameOnly()
        {
            MapLineGroup t = Group(ProfilePhaseKind.Transfer, 0, 5000);
            var entry = new GhostTrajectoryPolylineRenderer.Driver.RunLegClipEntry
            {
                Window = new GhostTrajectoryPolylineRenderer.ForwardRunWindow { Group = t, RunDataEndUT = 1500 },
                HeadUT = 1000, Frame = 5, StockLinePid = 7u, StaySma = 700000, StayEcc = 0.001,
            };
            MapLineGroups.RunArcAnswer a = GhostTrajectoryPolylineRenderer.Driver.ReadRunArcAnswer(true, entry, 5);
            Assert.True(a.Answered);
            Assert.Same(t, a.Group);
            Assert.Equal(1000, a.HeadUT);
            Assert.Equal(1500, a.RunDataEndUT);
            Assert.Equal(7u, a.StockLinePid);
            Assert.Equal(700000, a.StaySma);
            Assert.Equal(0.001, a.StayEcc);
            foreach (MapLineGroups.RunArcAnswer n in new[]
            {
                GhostTrajectoryPolylineRenderer.Driver.ReadRunArcAnswer(true, entry, 6),
                GhostTrajectoryPolylineRenderer.Driver.ReadRunArcAnswer(false, entry, 5),
            })
            {
                Assert.False(n.Answered);
                Assert.Null(n.Group);
                Assert.True(double.IsNaN(n.HeadUT));
                Assert.Equal(double.PositiveInfinity, n.RunDataEndUT);
                Assert.Equal(0u, n.StockLinePid);
                Assert.True(double.IsNaN(n.StaySma));
                Assert.True(double.IsNaN(n.StayEcc));
            }
            // End to end: the stored data end reaches the sampled window.
            Assert.Equal(1500, MapLineGroups.DecideGhostArcDraw(9u, NoFacts, a, 1000, 0, 3000, 9000, false, LiveSma, LiveEcc).ToUT);
        }

        // catches (3.2 stay rows with step 6): a stay whose stored span is under a period, drawn
        // full by stock, still drawing a same-orbit coast ahead over the ellipse, or its orbit
        // change ahead from the coast's start; and the window moving with the flag.
        [Fact]
        public void StockLineFull_StandsForTheStayLikeAFullLoop()
        {
            MapLineGroup stay = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 10000, first: MapLineFixtures.InOrbit(),
                    maneuvers: new[] { MapLineFixtures.Man(ProfileBurnKind.PlaneChange, 3000, 3040) }),
                MapLineFixtures.Sec(ProfilePhaseKind.Transfer, 10000, 20000)))[0];
            var segs = new List<OrbitSegment> { MapLineFixtures.Conic(0, 1500, 700000) };
            Func<string, double> mu = b => 3.5316e12;
            GhostTrajectoryPolylineRenderer.BodySurfaceProvider surface =
                (string body, out GhostTrajectoryPolylineRenderer.BodySurfaceInfo info) =>
                {
                    info = new GhostTrajectoryPolylineRenderer.BodySurfaceInfo { radius = 600000 };
                    return true;
                };
            ForwardRenderWindow.ForwardWindow w = ForwardRenderWindow.ComputeForwardWindow(segs, 1000, mu, 10000, 0);
            Assert.NotEqual(ForwardRenderWindow.ForwardStopReason.IconOnClosedOrbit, w.Reason);
            GhostTrajectoryPolylineRenderer.ForwardRunWindow open =
                GhostTrajectoryPolylineRenderer.DecideForwardRunWindow(w, stay, segs, 1000, 10000, surface);
            GhostTrajectoryPolylineRenderer.ForwardRunWindow full =
                GhostTrajectoryPolylineRenderer.DecideForwardRunWindow(w, stay, segs, 1000, 10000, surface, true);
            Assert.False(open.StayEllipse);
            Assert.True(full.StayEllipse);
            Assert.Equal(open.From, full.From);
            Assert.Equal(open.Stop, full.Stop);
            Assert.True(GhostTrajectoryPolylineRenderer.DecideRunLegClip(open, false, 1600, 2000, 1000).Draw);
            Assert.False(GhostTrajectoryPolylineRenderer.DecideRunLegClip(full, false, 1600, 2000, 1000).Draw);
            MapLegClip change = GhostTrajectoryPolylineRenderer.DecideRunLegClip(full, false, 2900, 3040, 1000);
            Assert.True(change.Draw);
            Assert.Equal(3000, change.From);
            // No group: the flag changes nothing (C8).
            Assert.False(GhostTrajectoryPolylineRenderer.DecideForwardRunWindow(w, null, segs, 1000, 10000, surface, true).StayEllipse);
        }

        // catches (3.6, step 6 carry-over): a seam bridge leaving a leg end the group's clip does
        // not draw: the closing burn drawn from its first burn start (sample 0 undrawn) bridged
        // back to the stay conic, a leg cut at the stop bridged forward from its undrawn end.
        [Fact]
        public void IsBridgeLegSideDrawn_OnlyADrawnEndBridges()
        {
            double[] uts = { 2900, 2950, 3000, 3020, 3040 };
            Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeLegSideDrawn(uts, 5, false, 3000, 3020, true));
            Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeLegSideDrawn(uts, 5, true, double.NaN, double.NaN, true));
            Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeLegSideDrawn(uts, 5, true, double.NaN, double.NaN, false));
            // The closing burn, drawn from 3000: its start is not drawn, its end is.
            Assert.False(GhostTrajectoryPolylineRenderer.IsBridgeLegSideDrawn(uts, 5, true, 3000, double.NaN, true));
            Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeLegSideDrawn(uts, 5, true, 3000, double.NaN, false));
            // A clip from before the first sample keeps it.
            Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeLegSideDrawn(uts, 5, true, 2900, double.NaN, true));
            // Cut at the stop 3020: the end is not drawn.
            Assert.False(GhostTrajectoryPolylineRenderer.IsBridgeLegSideDrawn(uts, 5, true, double.NaN, 3020, false));
            Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeLegSideDrawn(uts, 5, true, double.NaN, 3040, false));
            // The head leg's bracket pair (head 2960): neither end.
            Assert.False(GhostTrajectoryPolylineRenderer.IsBridgeLegSideDrawn(uts, 5, true, 2960, 2960, true));
            Assert.False(GhostTrajectoryPolylineRenderer.IsBridgeLegSideDrawn(uts, 5, true, 2960, 2960, false));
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

    /// <summary>
    /// Every looped playback keeps today's window (design-map-lines-by-section.md 1.2, 1.4, 2.8,
    /// 5, C7): the run's loop facts (<c>ResolveRunLoopFacts</c> over the real chain run), the
    /// lookup's answer and its logged <c>groupSrc=</c> token, and the forward window, from the
    /// head UT the map samples (<c>ResolveTrackingStationSampleUT</c>, the standalone loop clock
    /// included). The mirrors: a loop switched off gets its group.
    /// </summary>
    [Collection("Sequential")]
    public class MapGroupLoopRunTests : IDisposable
    {
        private static readonly Func<string, double> Mu = body => 3.5316e12;

        public MapGroupLoopRunTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekSettings.CurrentOverrideForTesting = null;
            ParsekLog.ResetTestOverrides();
        }

        private sealed class SliceSource : IRecordingSectionSource
        {
            internal readonly Dictionary<string, List<RecordingSectionSlice>> Trees =
                new Dictionary<string, List<RecordingSectionSlice>>(StringComparer.Ordinal);

            public RecordingSectionSlice ForRecording(string treeId, string recordingId)
            {
                if (treeId != null && Trees.TryGetValue(treeId, out List<RecordingSectionSlice> slices))
                    foreach (RecordingSectionSlice s in slices)
                        if (s.RecordingId == recordingId) return s;
                return RecordingSectionSlice.None(recordingId, RecordingSectionReason.NotOnALine);
            }

            public void CollectTree(string treeId, List<RecordingSectionSlice> into)
            {
                if (Trees.TryGetValue(treeId, out List<RecordingSectionSlice> slices)) into.AddRange(slices);
            }
        }

        private static GhostTrajectoryPolylineRenderer.BodySurfaceProvider Surface()
            => (string body, out GhostTrajectoryPolylineRenderer.BodySurfaceInfo info) =>
            {
                info = new GhostTrajectoryPolylineRenderer.BodySurfaceInfo { radius = 600000 };
                return true;
            };

        // catches (2.6): the lookup asked in another order than the head's member first, then
        // the rest in run order (the renderer and this class read the one ordering), or a
        // stale candidate list carried over.
        [Fact]
        public void CollectMapGroupCandidates_HeadMemberFirst()
        {
            var members = new List<(int index, Recording rec)>
            {
                (0, Rec("a", 0, 100)), (1, null), (2, Rec("b", 100, 200)), (3, Rec("c", 200, 300)),
            };
            var candidates = new List<MapGroupCandidate> { new MapGroupCandidate("old", "old") };
            GhostTrajectoryPolylineRenderer.CollectMapGroupCandidates(members, 150, candidates);
            Assert.Equal(new[] { "b", "a", "c" }, candidates.Select(c => c.RecordingId).ToArray());
            GhostTrajectoryPolylineRenderer.CollectMapGroupCandidates(members, 100, candidates);
            Assert.Equal(new[] { "a", "b", "c" }, candidates.Select(c => c.RecordingId).ToArray());
            GhostTrajectoryPolylineRenderer.CollectMapGroupCandidates(members, 999, candidates);
            Assert.Equal(new[] { "a", "b", "c" }, candidates.Select(c => c.RecordingId).ToArray());
            Assert.All(candidates, c => Assert.Equal("t1", c.TreeId));
        }

        private static Recording Rec(string id, double start, double end, bool loop = false,
            LoopTimeUnit unit = LoopTimeUnit.Sec, double interval = 30000, string chain = null, int branch = 0)
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = id, TreeId = "t1", PlaybackEnabled = true,
                LoopPlayback = loop, LoopTimeUnit = unit, LoopIntervalSeconds = interval,
                ChainId = chain, ChainBranch = branch,
            };
            rec.Points.Add(new TrajectoryPoint { ut = start, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = end, bodyName = "Kerbin" });
            return rec;
        }

        // One stay over 0..10000 with an orbit change ahead (a group with a stop past today's).
        private static MapGroupLookup Lookup(params Recording[] onTheLine)
        {
            RecordingSectionLine line = MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 10000, first: MapLineFixtures.InOrbit(),
                    maneuvers: new[] { MapLineFixtures.Man(ProfileBurnKind.PlaneChange, 3000, 3040) }));
            var src = new SliceSource();
            var slices = new List<RecordingSectionSlice>();
            foreach (Recording r in onTheLine)
                slices.Add(new RecordingSectionSlice
                {
                    RecordingId = r.RecordingId, Line = line, Sections = line.Sections,
                    StartUT = line.LineStartUT, EndUT = line.LineEndUT,
                });
            src.Trees["t1"] = slices;
            return new MapGroupLookup(src, RecordingOptimizer.StockBodyFacts);
        }

        private struct RunReading
        {
            public double Head;
            public bool Hidden;
            public MapGroupFrameFacts Facts;
            public MapGroupAnswer Answer;
            public string Tokens;
            public GhostTrajectoryPolylineRenderer.ForwardRunWindow Window;
            public GhostTrajectoryPolylineRenderer.ForwardRunWindow Todays;
        }

        // The renderer's reads for the run of committed[index] at live UT: the map's head, the
        // chain run, its loop facts, the lookup (head member first), and the forward window
        // with the answer's group and with none (today's).
        private static RunReading Read(List<Recording> committed, int index, double liveUT, MapGroupLookup lookup)
        {
            Recording rec = committed[index];
            GhostPlaybackLogic.LoopUnitSet units = GhostPlaybackLogic.LoopUnitSet.Empty.WithStandaloneLoopSource(committed);
            var r = new RunReading();
            r.Head = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                index, rec.StartUT, rec.EndUT, liveUT, units, out r.Hidden);
            var members = new List<(int index, Recording rec)>();
            GhostTrajectoryPolylineRenderer.CollectChainRunMembers(committed, rec, index, members, units);
            r.Facts = GhostTrajectoryPolylineRenderer.ResolveRunLoopFacts(members, units, committed);
            var candidates = new List<MapGroupCandidate>();
            GhostTrajectoryPolylineRenderer.CollectMapGroupCandidates(members, r.Head, candidates);
            r.Answer = lookup.Resolve(rec.RecordingId, candidates, r.Facts, r.Head, 1);
            r.Tokens = MapGroupLookup.FormatRenderRunTokens(r.Answer, MapGroupLookup.PieceNone);
            var segs = new List<OrbitSegment> { MapLineFixtures.Conic(0, 10000, 700000) };
            ForwardRenderWindow.ForwardWindow w = ForwardRenderWindow.ComputeForwardWindow(segs, r.Head, Mu, 10000, 0);
            r.Window = GhostTrajectoryPolylineRenderer.DecideForwardRunWindow(w, r.Answer.Group, segs, r.Head, 10000, Surface());
            r.Todays = GhostTrajectoryPolylineRenderer.DecideForwardRunWindow(w, null, segs, r.Head, 10000, Surface());
            return r;
        }

        private static void AssertTodaysWindow(RunReading r, string reason)
        {
            Assert.False(r.Answer.FromProfile, "drew from its Profile group: " + r.Answer.Src);
            Assert.Null(r.Answer.Group);
            Assert.Equal(reason, r.Answer.Reason);
            Assert.EndsWith(" groupSrc=fallback:" + reason, r.Tokens);
            Assert.Equal(r.Todays.Draw, r.Window.Draw);
            Assert.Equal(r.Todays.From, r.Window.From);
            Assert.Equal(r.Todays.Stop, r.Window.Stop);
            Assert.False(r.Window.FromProfile);
        }

        private static void AssertGroup(RunReading r)
        {
            Assert.True(r.Answer.FromProfile, "fell back: " + r.Answer.Src);
            Assert.NotNull(r.Answer.Group);
            Assert.EndsWith(" groupSrc=profile", r.Tokens);
            Assert.True(r.Window.FromProfile);
        }

        // catches (C7, 1.2): a Recordings-tab loop (period longer than the duration: neither an
        // overlap nor a loop unit) drawing its Profile group on the replayed cycle, and on its
        // first pass, where the loop clock reads the recorded UT; the grouped window there
        // differs from today's, so a group read would move it.
        [Fact]
        public void StandaloneLoop_KeepsTodaysWindowInEveryCycle()
        {
            var committed = new List<Recording> { Rec("loop", 0, 10000, loop: true) };
            MapGroupLookup lookup = Lookup(committed[0]);

            RunReading replay = Read(committed, 0, 31000, lookup);
            Assert.False(replay.Hidden);
            Assert.InRange(replay.Head, 0, 10000);
            Assert.NotEqual(31000, replay.Head);
            AssertTodaysWindow(replay, MapGroupFallback.Loop);
            Assert.True(replay.Facts.Loop);
            Assert.False(replay.Facts.Overlap);
            Assert.False(replay.Facts.LoopUnit);

            RunReading first = Read(committed, 0, 2000, lookup);
            Assert.False(first.Hidden);
            Assert.Equal(2000, first.Head);
            AssertTodaysWindow(first, MapGroupFallback.Loop);
            // The group would draw another window at this head: the fallback is what keeps it.
            RunReading grouped = Read(new List<Recording> { Rec("loop", 0, 10000) }, 0, 2000, lookup);
            AssertGroup(grouped);
            Assert.NotEqual(first.Window.Stop, grouped.Window.Stop);
        }

        // catches (C7): an auto-interval loop the queue launches less often than it lasts (not
        // an overlap, so the overlap fact is false) drawing its group on its loop clock.
        [Fact]
        public void AutoIntervalLoop_NotOverlapping_KeepsTodaysWindow()
        {
            ParsekSettings.CurrentOverrideForTesting = new ParsekSettings { autoLoopIntervalSeconds = 20000f };
            var committed = new List<Recording> { Rec("auto", 0, 10000, loop: true, unit: LoopTimeUnit.Auto, interval: 0) };
            Assert.True(GhostPlaybackLogic.ShouldUseGlobalAutoLaunchQueue(committed[0]));
            Assert.False(GhostMapPresence.IsStandaloneOverlapRecording(committed[0], 0, committed));
            Assert.True(GhostPlaybackLogic.TryResolveStandaloneLoopSchedule(
                committed[0], 0, committed, GhostPlaybackLogic.ResolveGlobalAutoLoopIntervalSeconds(),
                out double playbackStart, out double scheduleStart, out double duration, out double interval));
            Assert.True(interval > duration, "interval=" + interval + " duration=" + duration);
            MapGroupLookup lookup = Lookup(committed[0]);

            RunReading r = Read(committed, 0, scheduleStart + interval + 2000, lookup);
            Assert.False(r.Hidden);
            Assert.Equal(playbackStart + 2000, r.Head, 6);
            AssertTodaysWindow(r, MapGroupFallback.Loop);
            Assert.True(r.Facts.Loop);
            Assert.False(r.Facts.Overlap);
        }

        // catches (C7, 2.6): a chain whose one member loops (the run is drawn on one clock, as a
        // loop unit on any member makes the whole run fall back) drawing a group for the member
        // that does not loop; the mirror, the same chain with the loop switched off, gets it.
        [Fact]
        public void ChainWithOneLoopingMember_KeepsTodaysWindow_AndGetsItsGroupWithTheLoopOff()
        {
            var committed = new List<Recording>
            {
                Rec("head", 0, 1000, loop: true, chain: "c1"),
                Rec("tail", 1000, 10000, chain: "c1"),
            };
            committed[0].ChainIndex = 0;
            committed[1].ChainIndex = 1;
            MapGroupLookup lookup = Lookup(committed[0], committed[1]);

            RunReading r = Read(committed, 1, 2000, lookup);
            Assert.Equal(2000, r.Head);
            AssertTodaysWindow(r, MapGroupFallback.Loop);
            Assert.True(r.Facts.Loop);

            committed[0].LoopPlayback = false;
            RunReading off = Read(committed, 1, 2000, lookup);
            Assert.False(off.Facts.Loop);
            AssertGroup(off);
        }

        // catches (the mirror): a recording whose loop is switched off (played at its recorded
        // time) kept on today's window, or one whose loop is too short to loop read as a loop.
        [Fact]
        public void LoopSwitchedOff_GetsItsGroup_TheSameFrame()
        {
            var committed = new List<Recording> { Rec("loop", 0, 10000, loop: true) };
            MapGroupLookup lookup = Lookup(committed[0]);
            AssertTodaysWindow(Read(committed, 0, 2000, lookup), MapGroupFallback.Loop);

            committed[0].LoopPlayback = false;
            RunReading off = Read(committed, 0, 2000, lookup);
            Assert.Equal(2000, off.Head);
            Assert.False(off.Facts.Loop);
            AssertGroup(off);

            Recording tooShort = Rec("short", 0, 0.5, loop: true);
            Assert.False(GhostPlaybackEngine.ShouldLoopPlayback(tooShort));
            Assert.False(GhostTrajectoryPolylineRenderer.IsOnOwnOrSyncedLoopClock(
                tooShort, 0, new List<Recording> { tooShort }, null));
        }

        // catches (2.8): a loop-synced child (booster debris on its parent's loop clock) read as
        // played at its recorded time; and a child whose parent does not loop read as looped.
        [Fact]
        public void LoopSyncedChild_FollowsItsParentsLoop()
        {
            Recording parent = Rec("parent", 0, 10000, loop: true);
            Recording child = Rec("child", 100, 900);
            child.IsDebris = true;
            child.LoopSyncParentIdx = 0;
            var committed = new List<Recording> { parent, child };
            Assert.True(GhostTrajectoryPolylineRenderer.IsOnOwnOrSyncedLoopClock(child, 1, committed, null));
            var members = new List<(int index, Recording rec)> { (1, child) };
            Assert.True(GhostTrajectoryPolylineRenderer.ResolveRunLoopFacts(members, null, committed).Loop);

            parent.LoopPlayback = false;
            Assert.False(GhostTrajectoryPolylineRenderer.IsOnOwnOrSyncedLoopClock(child, 1, committed, null));
            var unitParent = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit>(), new Dictionary<int, int> { { 0, 0 } });
            Assert.True(GhostTrajectoryPolylineRenderer.IsOnOwnOrSyncedLoopClock(child, 1, committed, unitParent));
            child.LoopSyncParentIdx = 1;
            Assert.False(GhostTrajectoryPolylineRenderer.IsOnOwnOrSyncedLoopClock(child, 1, committed, unitParent));
        }
    }
}
