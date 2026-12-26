using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Loops and supply routes to another planet that start at a base on the ground. The base turns with its planet, so the
    /// launch time is chosen as for any start from the ground: on a planet with a long day (Moho) near the best hour of its
    /// window, on one with a short day (Duna) at the hour that points the climb right. (A base used to count as a station
    /// in space, which kept the launches on whole days of its planet and away from their windows.)
    /// </summary>
    [Collection("Sequential")]
    public class BaseLaunchTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public BaseLaunchTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // catches: a start from a base kept on whole days of its planet, which drift off its windows; a dock with the real
        // station at the other end missed, or a jump at an edge.
        [Theory]
        [InlineData("moho-base-kerbin-station", false)]
        [InlineData("moho-base-kerbin-station", true)]
        [InlineData("duna-base-kerbin-station", false)]
        [InlineData("duna-base-kerbin-station", true)]
        public void AStartFromABase_LeavesOnceInEveryWindow(string name, bool route)
        {
            LoopFlight f = ForgedFlights.Play(world, name, route);
            Assert.True(f.Refusal == null, f.Refusal);
            string said = log.LastOrDefault(l => l.Contains("ground launch turn"));
            output.WriteLine(said);
            Assert.Contains("ELIGIBLE", said);
            string from = f.Unit.ReaimPlan.Value.LaunchBody, to = f.Unit.ReaimPlan.Value.TargetBody;
            double a = world.Bodies.OrbitPeriod(from), b = world.Bodies.OrbitPeriod(to), window = 1.0 / Math.Abs(1.0 / a - 1.0 / b);
            List<LaunchTable.Launch> launches = LaunchTable.First(f.Unit, 9);
            double every = (launches[8].UT - launches[0].UT) / 8.0;
            output.WriteLine("window " + window.ToString("F0", CultureInfo.InvariantCulture) + " every " + every.ToString("F0", CultureInfo.InvariantCulture));
            Assert.InRange(every, 0.93 * window, 1.07 * window);
            AuditResult audit = RuleAudit.Run(f, 5);
            output.WriteLine(audit.Table());
            Assert.InRange(audit.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres);
        }

        // catches: a dock in orbit read as one on the ground, or an undock from a base as one in space.
        [Theory]
        [InlineData("moho-base-kerbin-station", BranchPointType.Undock, true)]
        [InlineData("moho-base-kerbin-station", BranchPointType.Dock, false)]
        [InlineData("kerbin-station-duna-base", BranchPointType.Undock, false)]
        [InlineData("kerbin-station-duna-base", BranchPointType.Dock, true)]
        public void ADockOrUndock_IsReadWhereItHappened(string name, BranchPointType kind, bool onTheGround)
        {
            LoopFlight f = ForgedFlights.Play(world, name, false);
            List<BranchPoint> found = f.Tree.BranchPoints.Where(p => p.Type == kind).ToList();
            BranchPoint one = kind == BranchPointType.Undock ? found.OrderBy(p => p.UT).First() : found.OrderBy(p => p.UT).Last();
            Assert.Equal(onTheGround, MissionPeriodicity.HappensOnTheGround(one.Id, f.Committed));
        }
    }
}
