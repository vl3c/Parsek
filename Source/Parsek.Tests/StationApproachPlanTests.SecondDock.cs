using System.Collections.Generic;
using Xunit;
using N = Parsek.Tests.StationLadderNextStationTests;
using Second = Parsek.Tests.StationApproachSecondDockTests;

namespace Parsek.Tests
{
    public partial class StationApproachPlanTests
    {
        // catches: the engine placing, logging or carrying over the second approach under the
        // first one's carrier, station or time error, and the docked pair at C left on screen.
        [UnityEntryFact]
        public void Engine_RunOnToASecondStation_WalksBothApproaches()
        {
            MissionRelaunchSchedule s = N.Build(N.Ladder(N.TC), null);
            GhostPlaybackLogic.LoopUnit unit = Second.OnToC(s);
            var set = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } },
                new Dictionary<int, int> { { 0, 0 }, { 1, 0 }, { 2, 0 }, { 3, 0 }, { 4, 0 } });
            var positioner = new FakeStationPositioner { StationLive = true };
            GhostPlaybackEngine engine = NewEngine(positioner, set);
            var trajs = new List<IPlaybackTrajectory>
            {
                Traj("m0", N.UT0, N.DockB), Traj("m1", N.DockB, N.StayEnd), Traj("m2", N.StayEnd, N.DockC),
                Traj("m3", N.StayEnd, N.DockC), Traj("m4", N.DockC, N.DockC + 100.0),
            };
            LadderLaunch l = N.Get(s, 0);
            double toB = l.LaunchUT - N.UT0, toC = toB + s.LadderExtraSeconds(0);

            DriveAt(engine, 0, trajs[0], trajs, toB + 8000.0);
            DriveAt(engine, 0, trajs[0], trajs, toB + 8390.0);
            DriveAt(engine, 0, trajs[0], trajs, toB + 8500.0);
            string first = string.Join("\n", ApproachLines());
            Assert.Contains("dock reached: member=#0", first);
            Assert.DoesNotContain(" station=" + N.B, first.Substring(first.IndexOf("dock reached:")).Split('\n')[0]);
            Assert.False(engine.StationApproachRuntimeForTesting.ContainsKey("m3"));

            logLines.Clear();
            DriveAt(engine, 1, trajs[1], trajs, toB + 8500.0);
            DriveAt(engine, 2, trajs[2], trajs, toC + 10000.0);
            Assert.Contains(ApproachLines(), x => x.Contains("after-dock hide: member=#1") && x.Contains("station pid=200 is live"));
            Assert.Contains(ApproachLines(), x => x.Contains("after-dock hide: member=#2") && x.Contains("station pid=200 is live"));

            logLines.Clear();
            DriveAt(engine, 3, trajs[3], trajs, toC + 9400.0);
            DriveAt(engine, 3, trajs[3], trajs, toC + 12700.0);
            DriveAt(engine, 3, trajs[3], trajs, toC + 13050.0);
            DriveAt(engine, 3, trajs[3], trajs, toC + 13300.0);
            string all = string.Join("\n", ApproachLines());
            string error = l.NextErrorSeconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
            Assert.Contains("stretch None->Lead member=#3", all);
            Assert.Contains("stretch Lead->HandOver member=#3", all);
            Assert.Contains("stretch HandOver->Final member=#3", all);
            Assert.Contains("leftover=" + error, all);
            Assert.DoesNotContain("member=#0", all);

            // A rebuild on the way there keeps the stretch it is in.
            engine.SetLoopUnits(new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, Second.OnToC(s) } },
                new Dictionary<int, int> { { 0, 0 }, { 1, 0 }, { 2, 0 }, { 3, 0 }, { 4, 0 } }));
            logLines.Clear();
            DriveAt(engine, 3, trajs[3], trajs, toC + 13301.0);
            Assert.DoesNotContain(ApproachLines(), x => x.Contains("stretch None->"));
        }
    }
}
