using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    // The station approach hide outside the flight engine (review finding E3, todo
    // LOOPED-DOCK-LIVE-STATION): owner ruling Q4 says the ghost docks and disappears, so the
    // members after the dock (and a timing-only carrier docked early) must not be drawn by the map,
    // the Tracking Station or the Space Center while the live station exists. Every map and
    // Tracking Station surface reads GhostPlaybackLogic.ResolveTrackingStationSampleUT, the Space
    // Center reads its own decision; both now ask the flight engine's one predicate.
    public partial class StationApproachPlanTests
    {
        private sealed class FakeLiveQuery : IStationApproachLiveQuery
        {
            internal bool Live = true;
            internal int Queries;

            public bool IsStationLive(LoopStationApproachPlan plan, double frameUT)
            {
                Queries++;
                return Live;
            }
        }

        // loopUT L of the BiasedSchedule unit is UT PadPeriod + (L - 1000).
        private static double LiveUTAt(double loopUT) => PadPeriod + (loopUT - 1000.0);

        private static GhostPlaybackLogic.LoopUnit UnitOf(GhostPlaybackLogic.LoopUnitSet set)
        {
            Assert.True(set.TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            return unit;
        }

        // catches: the lifted predicate hiding the wrong member, hiding with the station gone, or
        // scanning the vessel list for a member the rule never hides.
        [Fact]
        public void Predicate_AfterDockMemberHiddenOnlyWhileTheStationIsLive()
        {
            GhostPlaybackLogic.LoopUnit unit = UnitOf(UnitSet(BiasedSchedule(), EnginePlan()));
            var live = new FakeLiveQuery { Live = true };

            Assert.True(GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                unit, 1, LiveUTAt(1250.0), 1250.0, live));
            Assert.Equal(1, live.Queries);

            live.Live = false;
            Assert.False(GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                unit, 1, LiveUTAt(1260.0), 1260.0, live));

            // The live-approach carrier is never hidden by the rule, and it asks nothing.
            live.Live = true;
            live.Queries = 0;
            Assert.False(GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                unit, 0, LiveUTAt(1150.0), 1150.0, live));
            Assert.False(GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                unit, 7, LiveUTAt(1150.0), 1150.0, live));
            Assert.False(GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                unit, -1, LiveUTAt(1150.0), 1150.0, live));
            Assert.Equal(0, live.Queries);
        }

        [Fact]
        public void Predicate_NoPlan_IsInertAndAsksNothing()
        {
            GhostPlaybackLogic.LoopUnit unit = UnitOf(UnitSet(BiasedSchedule(), null));
            var live = new FakeLiveQuery();
            Assert.False(GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                unit, 1, LiveUTAt(1250.0), 1250.0, live));
            Assert.Equal(0, live.Queries);
            Assert.False(GhostPlaybackLogic.IsAfterDockMemberHiddenByStation(null, 1, 0.0, live));
            Assert.False(GhostPlaybackLogic.IsAfterDockMemberHiddenByStation(EnginePlan(), 1, 0.0, null));
        }

        // catches: the timing-only carrier that docked early (the engine hides it) still drawn on
        // the map until its recorded window ends.
        [Fact]
        public void Predicate_TimingOnlyCarrierDockedEarly_HiddenWhileTheStationIsLive()
        {
            GhostPlaybackLogic.LoopUnit unit = UnitOf(UnitSet(BiasedSchedule(), TimingOnlyPlan()));
            Assert.Equal(StationApproachStretch.Docked,
                GhostPlaybackEngine.ResolveStationApproachFrame(unit, 0, LiveUTAt(1198.0), 1198.0).Stretch);
            var live = new FakeLiveQuery { Live = true };
            Assert.True(GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                unit, 0, LiveUTAt(1198.0), 1198.0, live));
            live.Live = false;
            Assert.False(GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                unit, 0, LiveUTAt(1198.0), 1198.0, live));
            // Earlier in the lead the carrier is drawn whatever the station does.
            live.Live = true;
            Assert.False(GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                unit, 0, LiveUTAt(1150.0), 1150.0, live));
        }

        // catches: E3 itself. The map / Tracking Station seam returned the loop UT for an after-dock
        // member while the flight engine hid it, so the map drew a second station.
        [Fact]
        public void MapSeam_AfterDockMember_RenderHiddenWhileTheStationIsLive()
        {
            GhostPlaybackLogic.LoopUnitSet set = UnitSet(BiasedSchedule(), EnginePlan());
            var live = new FakeLiveQuery { Live = true };
            GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting = live;

            double ut = LiveUTAt(1250.0);
            double effUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                1, 1200.0, 1300.0, ut, set, out bool hidden);
            Assert.True(hidden);
            Assert.Equal(ut, effUT);
            Assert.Contains(ApproachLines(), l => l.Contains("scene station hide: member=#1 (after the dock)")
                && l.Contains("station pid=3620499050 is live"));

            live.Live = false;
            logLines.Clear();
            effUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                1, 1200.0, 1300.0, LiveUTAt(1260.0), set, out hidden);
            Assert.False(hidden);
            Assert.Equal(1260.0, effUT, 6);
            Assert.DoesNotContain(ApproachLines(), l => l.Contains("scene station hide"));
        }

        [Fact]
        public void MapSeam_CarrierAndUnplannedUnits_AreUnchanged()
        {
            var live = new FakeLiveQuery { Live = true };
            GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting = live;

            // The live-approach carrier in its window keeps its loop UT.
            GhostPlaybackLogic.LoopUnitSet planned = UnitSet(BiasedSchedule(), EnginePlan());
            double effUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                0, 1000.0, 1200.0, LiveUTAt(1150.0), planned, out bool hidden);
            Assert.False(hidden);
            Assert.Equal(1150.0, effUT, 6);

            // A unit with no plan is byte-identical and asks nothing.
            GhostPlaybackLogic.LoopUnitSet plain = UnitSet(BiasedSchedule(), null);
            effUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                1, 1200.0, 1300.0, LiveUTAt(1250.0), plain, out hidden);
            Assert.False(hidden);
            Assert.Equal(1250.0, effUT, 6);
            Assert.Equal(0, live.Queries);
        }

        [Fact]
        public void MapSeam_TimingOnlyCarrierDockedEarly_RenderHidden()
        {
            GhostPlaybackLogic.LoopUnitSet set = UnitSet(BiasedSchedule(), TimingOnlyPlan());
            GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting = new FakeLiveQuery { Live = true };
            GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                0, 1000.0, 1200.0, LiveUTAt(1198.0), set, out bool hidden);
            Assert.True(hidden);
            Assert.Contains(ApproachLines(), l => l.Contains("scene station hide: member=#0 (timing-only carrier docked early)"));
        }

        // catches: the engine and the map reading two different rules (the engine keeps its own
        // copy of the predicate and they drift).
        [UnityEntryFact]
        public void Engine_AndMapSeam_AgreeOnEveryMemberAndStationState()
        {
            foreach (LoopStationApproachPlan plan in new[] { EnginePlan(), TimingOnlyPlan() })
            foreach (bool stationLive in new[] { true, false })
            foreach (double loopUT in new[] { 1050.0, 1150.0, 1198.0, 1250.0 })
            for (int member = 0; member < 2; member++)
            {
                GhostPlaybackLogic.LoopUnitSet set = UnitSet(BiasedSchedule(), plan);
                GhostPlaybackLogic.LoopUnit unit = UnitOf(set);
                var positioner = new FakeStationPositioner { StationLive = stationLive };
                GhostPlaybackEngine engine = NewEngine(positioner, set);
                GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting = new FakeLiveQuery { Live = stationLive };

                bool engineHides = engine.IsUnitMemberHiddenByStationApproach(
                    unit, member, LiveUTAt(loopUT), loopUT);
                bool sceneHides = GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                    unit, member, LiveUTAt(loopUT), loopUT, GhostPlaybackLogic.SceneStationApproachLiveQuery);
                Assert.Equal(engineHides, sceneHides);
            }
        }

        [Fact]
        public void SceneLiveQuery_DefaultsToTheSharedLiveLookup()
        {
            Assert.Same(SceneStationLiveQuery.Shared, GhostPlaybackLogic.SceneStationApproachLiveQuery);
            var fake = new FakeLiveQuery();
            GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting = fake;
            Assert.Same(fake, GhostPlaybackLogic.SceneStationApproachLiveQuery);
            GhostPlaybackLogic.ResetForTesting();
            Assert.Same(SceneStationLiveQuery.Shared, GhostPlaybackLogic.SceneStationApproachLiveQuery);
        }

        // ------------------------------------------------------------------
        // Host wiring source gates
        // ------------------------------------------------------------------

        private static string ReadSource(params string[] parts)
        {
            var all = new List<string> { AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".." };
            all.AddRange(parts);
            string text = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(all.ToArray())));
            return Regex.Replace(text, @"//[^\n]*", "");
        }

        private static string MethodBody(string src, string signature, string nextSignature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start > 0, signature);
            int stop = src.IndexOf(nextSignature, start + signature.Length, StringComparison.Ordinal);
            Assert.True(stop > start, nextSignature);
            return src.Substring(start, stop - start);
        }

        // catches: the map / Tracking Station seam losing the station hide, or asking it after the
        // descent branch (which returns early and would draw the member).
        [Fact]
        public void SourceGate_TheMapSeamAsksTheStationHideBeforeItsDescentBranch()
        {
            string src = ReadSource("Source", "Parsek", "Ghost", "GhostPlaybackLogic.SpanClock.cs");
            string body = MethodBody(src, "internal static double ResolveTrackingStationSampleUT(",
                "internal readonly struct DescentMemberEngineRender");
            int fall = body.IndexOf("TryExtendRenderIntoFall(", StringComparison.Ordinal);
            int hide = body.IndexOf("IsUnitMemberHiddenByStationApproach(", StringComparison.Ordinal);
            int query = body.IndexOf("SceneStationApproachLiveQuery", StringComparison.Ordinal);
            int descent = body.IndexOf("unit.HasDescentTrigger && unit.IsDescentMember(i)", StringComparison.Ordinal);
            Assert.True(fall > 0 && hide > fall && query > hide && descent > query,
                $"fall={fall} hide={hide} query={query} descent={descent}");
        }

        // catches: the Space Center drawing the after-dock ghost (it reads its own decision, not the
        // map seam).
        [Fact]
        public void SourceGate_TheSpaceCenterHostAsksTheStationHideBeforeItsTeardown()
        {
            string src = ReadSource("Source", "Parsek", "Controllers", "ParsekKSC.cs");
            string body = MethodBody(src, "void UpdateUnitMemberKsc(", "double memberActivationStartUT");
            int decide = body.IndexOf("GhostPlaybackLogic.DecideUnitMemberRender(", StringComparison.Ordinal);
            int hide = body.IndexOf("GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(", StringComparison.Ordinal);
            int query = body.IndexOf("GhostPlaybackLogic.SceneStationApproachLiveQuery", StringComparison.Ordinal);
            int teardown = body.IndexOf("if (decision != GhostPlaybackLogic.UnitMemberRenderDecision.Render)", StringComparison.Ordinal);
            Assert.True(decide > 0 && hide > decide && query > hide && teardown > query,
                $"decide={decide} hide={hide} query={query} teardown={teardown}");
        }

        // catches: the engine growing its own copy of the rule again.
        [Fact]
        public void SourceGate_TheEngineDelegatesToTheSharedPredicate()
        {
            string src = ReadSource("Source", "Parsek", "Ghost", "GhostPlaybackEngine.StationApproach.cs");
            string body = MethodBody(src, "internal bool IsUnitMemberHiddenByStationApproach(",
                "internal bool IsWatchedLineEndAtStationDock(");
            Assert.Contains("GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(", body);
            Assert.DoesNotContain("IsHiddenAfterDock(", body);
            Assert.DoesNotContain("plan.IsHiddenAfterDock(", src);
            Assert.Contains("GhostPlaybackLogic.IsAfterDockMemberHiddenByStation(plan, i, ctx.currentUT, this)", src);
        }
    }
}
