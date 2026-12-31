using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    // The station approach hide outside the flight engine (review finding E3, todo
    // LOOPED-DOCK-LIVE-STATION): the recordings after the dock would show the live station twice, so the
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

        // Member 0 is another mission's station: recorded to 1100, and drawn on until member 1 records it again at 1200.
        private static GhostPlaybackLogic.LoopUnitSet StationTailSet(LoopStationApproachPlan plan = null)
        {
            var station = new LoopStationApproachPlan { Mode = StationApproachMode.TimingOnly, StationPid = 3620499050u };
            GhostPlaybackLogic.LoopUnit unit = UnitOf(UnitSet(BiasedSchedule(), plan)).WithMemberWindows(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
                {
                    { 0, new GhostPlaybackLogic.LoopUnit.MemberWindow(1000.0, 1200.0, 1100.0, "b", stationTail: station) },
                    { 1, new GhostPlaybackLogic.LoopUnit.MemberWindow(1200.0, 1300.0) },
                });
            return new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } }, new Dictionary<int, int> { { 0, 0 }, { 1, 0 } });
        }

        // catches: a depot drawn twice, the real one and its ghost, between two recordings of it (rules, The ship is always
        // drawn); the real one asked for while the recording itself plays.
        [Fact]
        public void Predicate_AStationPastItsRecording_HiddenOnlyWhileTheRealOneIsThere()
        {
            GhostPlaybackLogic.LoopUnit unit = UnitOf(StationTailSet());
            var live = new FakeLiveQuery { Live = true };
            bool Hidden(int member, double loopUT) => GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                unit, member, LiveUTAt(loopUT), loopUT, live);

            Assert.False(Hidden(0, 1050.0));
            Assert.False(Hidden(0, 1100.0));
            Assert.False(Hidden(1, 1250.0));
            Assert.Equal(0, live.Queries);
            Assert.True(Hidden(0, 1150.0));
            live.Live = false;
            Assert.False(Hidden(0, 1150.0));
            Assert.Equal(2, live.Queries);

            // The windows moved to other rows, or begun later, still know their station.
            live.Live = true;
            Assert.True(GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                unit.WithRowsMoved(5), 5, LiveUTAt(1150.0), 1150.0, live));
            GhostPlaybackLogic.LoopUnit.MemberWindow window = new GhostPlaybackLogic.LoopUnit.MemberWindow(
                1000.0, 1200.0, 1100.0, "b", stationTail: new LoopStationApproachPlan());
            Assert.NotNull(window.BeginningAt(1010.0).StationTail);
            Assert.NotNull(window.Held(1100.0, 1101.0).StationTail);

            // A real one that was moved: the loop flies to the recorded one, which is then drawn.
            LoopStationApproachPlan moved = EnginePlan();
            moved.AsRecorded = true;
            unit = UnitOf(StationTailSet(moved));
            Assert.Equal(3620499050u, moved.StationPid);
            Assert.False(Hidden(0, 1150.0));
        }

        // catches: a ship docked with nothing. The rows of a station it docks with twice are all rows after its first dock, and were
        // hidden for the real one there also where the second dock is with its replay, the real one having been moved between them.
        [Theory]
        [InlineData(1, 1230.0, false, true)]
        [InlineData(1, 1230.0, true, true)]
        [InlineData(1, 1250.0, false, true)]
        [InlineData(1, 1250.0, true, false)]
        [InlineData(3, 1290.0, false, true)]
        [InlineData(3, 1290.0, true, false)]
        public void AStationDockedWithTwice_IsHiddenByTheDockItsRowIsAt(int member, double loopUT, bool asRecorded, bool hides)
        {
            LoopStationApproachPlan plan = EnginePlan(), again = EnginePlan();
            plan.HiddenAfterDockMembers = new[] { 1, 3 };
            (again.CarrierIndex, again.RampStartUT, again.DockUT, again.HiddenAfterDockMembers) = (2, 1240.0, 1280.0, new[] { 3 });
            again.AsRecorded = asRecorded;
            plan.Next = again;
            GhostPlaybackLogic.LoopUnit unit = UnitOf(UnitSet(BiasedSchedule(), plan));
            Assert.Equal(hides, GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                unit, member, LiveUTAt(loopUT), loopUT, new FakeLiveQuery { Live = true }));
        }

        // catches: the station drawn twice, once the player pushes the real one after the ship left it the second time: the loop then
        // has no launch for that dock any more, and yet it was with the real one.
        [Fact]
        public void AStationDockedWithTwice_StaysHiddenWhereTheLaunchNoLongerMeetsTheSecondDock()
        {
            LoopStationApproachPlan plan = EnginePlan(), again = EnginePlan();
            plan.HiddenAfterDockMembers = new[] { 1, 3 };
            (again.CarrierIndex, again.RampStartUT, again.DockUT, again.HiddenAfterDockMembers, again.LaterDock) = (2, 1240.0, 1280.0, new[] { 3 }, 1);
            plan.Next = again;
            GhostPlaybackLogic.LoopUnit unit = UnitOf(UnitSet(BiasedSchedule(), plan));
            Assert.False(GhostPlaybackLogic.LaunchMeetsStation(unit, again, LiveUTAt(1290.0)));
            Assert.Same(plan, GhostPlaybackLogic.FindAfterDockApproach(unit, 3, LiveUTAt(1290.0), 1290.0));
        }

        [Fact]
        public void MapSeam_AStationPastItsRecording_RenderHiddenWhileTheRealOneIsThere()
        {
            var live = new FakeLiveQuery { Live = true };
            GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting = live;
            GhostPlaybackLogic.LoopUnitSet set = StationTailSet();

            GhostPlaybackLogic.ResolveTrackingStationSampleUT(0, 1000.0, 1100.0, LiveUTAt(1150.0), set, out bool hidden);
            Assert.True(hidden);
            Assert.Contains(ApproachLines(), l => l.Contains("scene station hide: member=#0") && l.Contains("station pid=3620499050 is live"));
            live.Live = false;
            double effUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(0, 1000.0, 1100.0, LiveUTAt(1150.0), set, out hidden);
            Assert.False(hidden);
            Assert.Equal(1150.0, effUT, 6);
        }

        // catches: the flight scene drawing what the map hides.
        [UnityEntryFact]
        public void Engine_AStationPastItsRecording_HiddenWhileTheRealOneIsThere()
        {
            var positioner = new FakeStationPositioner { StationLive = true };
            GhostPlaybackEngine engine = NewEngine(positioner, StationTailSet());
            var station = Traj("station", 1000.0, 1100.0);
            var trajs = new List<IPlaybackTrajectory> { station, Traj("b", 1200.0, 1300.0) };

            Drive(engine, 0, station, trajs, 1150.0);
            Assert.Contains(ApproachLines(), l => l.Contains("after-dock hide: member=#0") && l.Contains("station pid=3620499050 is live"));
            logLines.Clear();
            positioner.StationLive = false;
            Drive(engine, 0, station, trajs, 1160.0);
            Assert.DoesNotContain(ApproachLines(), l => l.Contains("after-dock hide"));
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

            // The live-approach carrier in its window is drawn, never render-hidden before the dock.
            GhostPlaybackLogic.LoopUnitSet planned = UnitSet(BiasedSchedule(), EnginePlan());
            GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                0, 1000.0, 1200.0, LiveUTAt(1150.0), planned, out bool hidden);
            Assert.False(hidden);

            // A unit with no plan is byte-identical and asks nothing.
            live.Queries = 0;
            GhostPlaybackLogic.LoopUnitSet plain = UnitSet(BiasedSchedule(), null);
            foreach (int member in new[] { 0, 1 })
            {
                double loopUT = member == 0 ? 1150.0 : 1250.0;
                double effUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                    member, 1000.0 + 200.0 * member, 1200.0 + 100.0 * member, LiveUTAt(loopUT), plain, out hidden);
                Assert.False(hidden);
                Assert.Equal(loopUT, effUT, 6);
            }
            Assert.Equal(0, live.Queries);
        }

        private static double CarrierMapUT(GhostPlaybackLogic.LoopUnitSet set, double loopUT, out bool hidden)
            => GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                0, 1000.0, 1200.0, LiveUTAt(loopUT), set, out hidden);

        // catches: the map and Tracking Station drawing the docking ship on the plain loop clock,
        // the launch's leftover away from the live station it is about to dock with, while the
        // flight ghost flies the skewed clock (E3 remainder). BiasedSchedule leaves +5 s, the 100 s
        // lead absorbs 3.23 of them.
        [Fact]
        public void MapSeam_LiveApproachCarrier_IsDrawnOnTheApproachClock()
        {
            GhostPlaybackLogic.LoopUnitSet set = UnitSet(BiasedSchedule(), EnginePlan());
            GhostPlaybackLogic.LoopUnit unit = UnitOf(set);
            var live = new FakeLiveQuery { Live = true };
            GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting = live;
            double half = 0.5 * GhostPlaybackLogic.StationApproachMapStepSeconds + 1e-6;
            double applied = LoopStationAnchor.MaxAbsorbableLeftoverSeconds(100.0);

            // The lead: the engine's own skew, in whole steps. It asks nothing about the station.
            double prev = double.NegativeInfinity;
            for (double loopUT = 1001.0; loopUT < 1096.0; loopUT += 1.0)
            {
                LoopStationApproachFrame frame = GhostPlaybackEngine.ResolveStationApproachFrame(
                    unit, 0, LiveUTAt(loopUT), loopUT);
                Assert.Equal(StationApproachStretch.Lead, frame.Stretch);
                double effUT = CarrierMapUT(set, loopUT, out bool leadHidden);
                Assert.False(leadHidden);
                Assert.InRange(effUT - frame.PositionUT, -half, half);
                Assert.True(effUT > prev, "the map clock ran backwards at " + loopUT);
                prev = effUT;
            }
            Assert.Equal(0, live.Queries);

            // Hand-over and final: the flight ghost is on the live station, which the recorded path
            // passes the whole leftover ahead of the loop clock, so the skew is held to the dock
            // (the flight's final stretch returns it only for the recorded offset it reads).
            foreach (double loopUT in new[] { 1120.0, 1160.0, 1190.0, 1196.0 })
            {
                double effUT = CarrierMapUT(set, loopUT, out bool hidden);
                Assert.False(hidden);
                Assert.InRange(effUT - loopUT, applied - half, applied + half);
            }

            // Docked: the station has passed the dock, so the ship is hidden there, as at the dock.
            CarrierMapUT(set, 1198.0, out bool docked);
            Assert.True(docked);
        }

        // catches: the held skew used with the station gone, where the flight ghost plays the
        // recording to its own dock.
        [Fact]
        public void MapSeam_LiveApproachCarrier_StationGone_FollowsTheFlightFrame()
        {
            GhostPlaybackLogic.LoopUnitSet set = UnitSet(BiasedSchedule(), EnginePlan());
            GhostPlaybackLogic.LoopUnit unit = UnitOf(set);
            GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting = new FakeLiveQuery { Live = false };
            double half = 0.5 * GhostPlaybackLogic.StationApproachMapStepSeconds + 1e-6;
            foreach (double loopUT in new[] { 1120.0, 1160.0, 1198.0 })
            {
                double effUT = CarrierMapUT(set, loopUT, out bool hidden);
                Assert.False(hidden);
                double drawn = GhostPlaybackEngine.ResolveStationApproachFrame(
                    unit, 0, LiveUTAt(loopUT), loopUT).PositionUT;
                Assert.InRange(effUT - drawn, -half, half);
            }

            // A timing-only carrier docked early holds at its recorded dock.
            GhostPlaybackLogic.LoopUnitSet timing = UnitSet(BiasedSchedule(), TimingOnlyPlan());
            Assert.Equal(TimingOnlyPlan().DockUT, CarrierMapUT(timing, 1198.0, out bool timingHidden), 6);
            Assert.False(timingHidden);
        }

        // catches: the body-fixed samples of the skewed clock drawn unturned (the planet turned
        // under them for the skew), or a shift on a frame drawn at the plain loop clock.
        [Fact]
        public void MapSeam_CarrierBodyFixedShift_IsTheSkewTurnedBack()
        {
            GhostPlaybackLogic.LoopUnitSet set = UnitSet(BiasedSchedule(), EnginePlan());
            GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting = new FakeLiveQuery { Live = true };
            double ut = LiveUTAt(1160.0);
            double effUT = CarrierMapUT(set, 1160.0, out _);
            Assert.True(effUT > 1161.0);
            Assert.Equal(1160.0 - effUT,
                GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(0, ut, effUT, set), 6);
            Assert.Equal(0.0, GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(0, ut, 1160.0, set));
            Assert.Equal(0.0, GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(1, ut, effUT, set));
            GhostPlaybackLogic.LoopUnitSet plain = UnitSet(BiasedSchedule(), null);
            Assert.Equal(0.0, GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(0, ut, effUT, plain));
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
            int decide = body.IndexOf("GhostPlaybackLogic.DecideUnitMemberRenderAt(", StringComparison.Ordinal);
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
