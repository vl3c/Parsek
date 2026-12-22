using System;
using System.Collections.Generic;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The engine side of the landing-turn rider (todo REAIM-LANDING-DROPPED-STAGE-TURN, review C3):
    /// a stage the unit's source lists is stamped with the target body and the frame's live UT
    /// before the positioner places it or measures its distance on its parent's span clock, on a
    /// turned window only, and a state created inside that frame's scope carries the same stamp.
    /// </summary>
    public partial class LoopFallEndTests
    {
        private const string Rider = "Booster";

        // The plain uniform unit with a landing-turn source: window 1 is not turned (psi 0).
        private static GhostPlaybackLogic.LoopUnit RiderUnit(params string[] turnedRiders)
        {
            var source = new GhostPlaybackLogic.ArrivalTurnSource(
                "Stack", null, default(Parsek.Reaim.ReaimMemberKey), w => w == 1 ? 0.0 : 40.0,
                targetBody: "Duna", turnedRiderIds: turnedRiders);
            return new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0, CoreIndex }, SpanStart, SpanEnd, 900, Anchor, 900,
                new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
                {
                    [0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(SpanStart, SpanEnd),
                    [CoreIndex] = new GhostPlaybackLogic.LoopUnit.MemberWindow(CoreStart, CoreEnd)
                }, null, null, null, renderSpanEndUT: CoreEnd, arrivalTurnSource: source);
        }

        private static GhostPlaybackState CreateState(GhostPlaybackEngine engine, IPlaybackTrajectory traj, double ut)
        {
            MethodInfo create = typeof(GhostPlaybackEngine).GetMethod(
                "CreatePendingSpawnState", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(create);
            return Assert.IsType<GhostPlaybackState>(create.Invoke(engine,
                new object[] { traj, ut, PendingSpawnLifecycle.StandardEnter, default(TrajectoryPlaybackFlags) }));
        }

        [Fact]
        public void LandingRider_IsStampedBeforeItIsPlaced_OnATurnedWindowOnly()
        {
            var probe = new ZoneProbe();
            GhostPlaybackEngine engine = Engine(RiderUnit(Rider), probe);
            MockTrajectory debris = Traj(90, 130, predictedEnd: false, name: Rider);

            // Window 0 (psi 40): stamped with the target and the frame's live UT when it reaches
            // the zone / distance step, which runs before any placement.
            Seed(engine, 0, DebrisIndex);
            probe.RiderStamps.Clear();
            Assert.Equal(100, DebrisFrame(engine, probe, debris, Ctx(269)), 9);
            Assert.Equal(("Duna", 269.0), probe.RiderStamps[0]);
            Assert.Contains(logLines, l => l.Contains("[Engine]") && l.Contains(
                "landing-turn rider #2 rec=Booster parent #0 window=0 turned with the ship on Duna"));

            // Window 1 (psi 0): drawn as recorded; the stamp is cleared even on a state that
            // still carries one.
            Seed(engine, 1, DebrisIndex).landingTurnRiderBody = "Duna";
            probe.RiderStamps.Clear();
            Assert.Equal(100, DebrisFrame(engine, probe, debris, Ctx(269 + 900)), 9);
            Assert.Null(probe.RiderStamps[0].body);
            Assert.Contains(logLines, l => l.Contains("[Engine]") && l.Contains(
                "landing-turn rider #2 rec=Booster parent #0 window=1 window not turned: drawn as recorded"));

            // The frame closed its scope: a state created after it is not stamped.
            Assert.Null(CreateState(engine, debris, 2000).landingTurnRiderBody);
        }

        [Fact]
        public void LandingRider_AStageTheSourceDoesNotList_IsNeverStamped()
        {
            var probe = new ZoneProbe();
            GhostPlaybackEngine engine = Engine(RiderUnit("another-stage"), probe);
            MockTrajectory debris = Traj(90, 130, predictedEnd: false, name: Rider);
            Seed(engine, 0, DebrisIndex).landingTurnRiderBody = "Duna"; // a stale stamp is cleared
            probe.RiderStamps.Clear();
            Assert.Equal(100, DebrisFrame(engine, probe, debris, Ctx(269)), 9);
            Assert.Null(probe.RiderStamps[0].body);
            Assert.DoesNotContain(logLines, l => l.Contains("landing-turn rider #"));
        }

        [Fact]
        public void LandingRider_AStateCreatedInsideTheScope_CarriesTheStamp()
        {
            var probe = new ZoneProbe();
            GhostPlaybackEngine engine = Engine(RiderUnit(Rider), probe);
            MockTrajectory debris = Traj(90, 130, predictedEnd: false, name: Rider);
            MethodInfo scope = typeof(GhostPlaybackEngine).GetMethod(
                "SetLandingRiderScope", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(scope);
            scope.Invoke(engine, new object[] { null, "Duna", 1234.5 });
            GhostPlaybackState created = CreateState(engine, debris, 1234.5);
            Assert.Equal("Duna", created.landingTurnRiderBody);
            Assert.Equal(1234.5, created.landingTurnRiderLiveUT);
            scope.Invoke(engine, new object[] { null, null, 1300.0 });
            GhostPlaybackState plain = CreateState(engine, debris, 1300.0);
            Assert.Null(plain.landingTurnRiderBody);
            Assert.True(double.IsNaN(plain.landingTurnRiderLiveUT));
        }
    }
}
