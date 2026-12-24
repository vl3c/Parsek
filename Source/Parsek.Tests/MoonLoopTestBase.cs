using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Display;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>What the tests of the looped flights to a moon share: a recorded save built into a loop,
    /// its launches, and the recorded orbits turned.</summary>
    public abstract class MoonLoopTestBase : IDisposable
    {
        private protected const double Tau = 2.0 * Math.PI;
        private protected readonly MoonSystemBodies bodies = new MoonSystemBodies();
        private protected readonly List<string> lines = new List<string>();

        protected MoonLoopTestBase() => Reset();

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            OptimizerRepeatPassSweepTests.Reset();
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
            TrajectoryMath.FrameTransform.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
        }

        private protected sealed class Loop
        {
            public Mission Mission;
            public RecordingTree Tree;
            public List<Recording> Committed;
            public GhostPlaybackLogic.LoopUnit Unit;
            public GhostPlaybackLogic.LoopUnitSet Units;
            public MissionRelaunchSchedule Schedule => Unit.RelaunchSchedule;
            public MoonTurn Moon => Schedule?.LadderGrid as MoonTurn;
        }

        private protected Loop Load(string fixture, string treePrefix = null, Action<Mission> change = null)
        {
            Assert.True(OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture)) > 0);
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            var loop = new Loop
            {
                Tree = treePrefix == null ? trees[0] : trees.Single(t => t.Id.StartsWith(treePrefix, StringComparison.Ordinal)),
                Committed = RecordingStore.CommittedRecordings.ToList(),
            };
            loop.Mission = new Mission("m", loop.Tree.Id, fixture)
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto,
            };
            change?.Invoke(loop.Mission);
            Rebuild(loop);
            return loop;
        }

        private protected void Rebuild(Loop loop)
        {
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                loop.Mission, RecordingStore.CommittedTrees.ToList(), loop.Committed, 30.0, bodies,
                TransitedBodyRotationMode.Loose, false, out loop.Unit));
            GhostPlaybackLogic.LoopUnit unit = loop.Unit;
            loop.Units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));
        }

        // A route that carries cargo from the pad to a base on a moon, at the end of the recorded flight.
        private protected static Route GroundRoute(Loop loop, string moon)
        {
            double landedUT = loop.Committed.Where(r => r.TreeId == loop.Tree.Id && !r.IsDebris).Max(r => r.EndUT) - 1.0;
            return new Route
            {
                Id = "11112222-3333-4444-5555-666677778888", Name = moon + " base", IsKscOrigin = true,
                BackingMissionTreeId = loop.Tree.Id, RecordedDockUT = landedUT,
                DispatchInterval = 1.0, TransitDuration = loop.Unit.SpanEndUT - loop.Unit.SpanStartUT,
                Stops = new List<RouteStop>
                {
                    new RouteStop
                    {
                        Endpoint = new RouteEndpoint { IsSurface = true, BodyName = moon, VesselPersistentId = 77u },
                        RecordedDockUT = landedUT,
                    },
                },
            };
        }

        private protected void BuildRoute(Loop loop, Route route, double nowUT)
        {
            loop.Mission = RouteBackingMission.BuildMission(route, nowUT);
            Rebuild(loop);
        }

        private protected static void OneAtATime(Mission mission)
        {
            mission.LoopTimeUnit = LoopTimeUnit.Sec;
            mission.LoopIntervalSeconds = 5.0e6;
        }

        private protected string Why() => string.Join("\n", lines.Where(l => l.Contains("MissionLoopUnit")));

        private protected static List<double> Launches(Loop loop, int count)
        {
            var launches = new List<double>();
            for (long cycle = 0; cycle < count; cycle++)
            {
                Assert.True(loop.Schedule.TryGetLadderLaunch(cycle, out LadderLaunch launch));
                launches.Add(launch.LaunchUT);
            }
            return launches;
        }

        private protected static Vector3d At(OrbitSegment seg, double mu, double ut)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                seg, mu, out BallisticExtrapolator.TwoBodyOrbit orbit));
            return orbit.GetPositionAtUT(ut);
        }

        private protected static Vector3d Turned(Vector3d v, double angle)
            => new Vector3d(v.x * Math.Cos(angle) - v.y * Math.Sin(angle), v.x * Math.Sin(angle) + v.y * Math.Cos(angle), v.z);
    }
}
