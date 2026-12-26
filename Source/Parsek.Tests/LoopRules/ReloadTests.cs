using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A loop or a route goes on as before when the player loads his save while it runs: it still flies the launches ahead, and
    /// misses nothing by more than it did. A dozen flights, one of each kind of timing.
    /// </summary>
    [Collection("Sequential")]
    public class ReloadTests : IDisposable
    {
        private const int Ahead = 3;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public ReloadTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        [Theory]
        [InlineData("kerbin-ground-station", false)]
        [InlineData("kerbin-ground-station", true)]
        [InlineData("kerbin-two-stations", true)]
        [InlineData("kerbin-two-stations", false)]
        [InlineData("kerbin-three-stations", true)]
        [InlineData("kerbin-three-stations", false)]
        [InlineData("kerbin-station-and-back", true)]
        [InlineData("kerbin-station-and-back", false)]
        [InlineData("kerbin-orbit-landing", false)]
        [InlineData("kerbin-mun-landing", false)]
        [InlineData("kerbin-ground-minmus-station", true)]
        [InlineData("kerbin-ground-minmus-station", false)]
        [InlineData("kerbin-ground-mun-station", true)]
        [InlineData("kerbin-station-mun-station", true)]
        [InlineData("kerbin-station-mun-station", false)]
        [InlineData("kerbin-station-minmus-station", true)]
        [InlineData("mun-station-kerbin-station", true)]
        [InlineData("mun-station-kerbin-station", false)]
        [InlineData("minmus-base-kerbin-station", true)]
        [InlineData("minmus-base-kerbin-station-and-back", false)]
        [InlineData("minmus-base-kerbin-station-and-back", true)]
        [InlineData("kerbin-station-mun-ground-and-back", false)]
        [InlineData("kerbin-station-minmus-ground-and-back", false)]
        [InlineData("kerbin-station-mun-base-and-back", true)]
        [InlineData("mun-station-mun-base-and-back", true)]
        [InlineData("mun-station-mun-base", true)]
        [InlineData("mun-station-mun-base", false)]
        [InlineData("kerbin-ground-mun-station-base-station-home", false)]
        [InlineData("kerbin-ground-mun-station-base-station-home", true)]
        [InlineData("kerbin-ground-minmus-station-base-station-home", false)]
        [InlineData("kerbin-ground-minmus-station-base-station-home", true)]
        [InlineData("kerbin-station-minmus-station-ground-and-back", false)]
        [InlineData("kerbin-station-minmus-station-ground-and-back", true)]
        [InlineData("mun-station-kerbin-station-and-back", false)]
        [InlineData("mun-station-kerbin-station-and-back", true)]
        [InlineData("minmus-station-kerbin-station-and-back", false)]
        [InlineData("minmus-station-kerbin-station-and-back", true)]
        [InlineData("kerbin-two-stations-mun-station", false)]
        [InlineData("kerbin-two-stations-mun-station", true)]
        [InlineData("kerbin-ground-two-stations-mun-station", false)]
        [InlineData("kerbin-ground-two-stations-mun-station", true)]
        [InlineData("mun-station-two-kerbin-stations", false)]
        [InlineData("mun-station-two-kerbin-stations", true)]
        [InlineData("mun-ground-minmus-orbit", false)]
        [InlineData("laythe-vall-tylo", false)]
        [InlineData("mun-station-minmus-station", true)]
        [InlineData("minmus-station-mun-base", true)]
        [InlineData("laythe-base-vall-station", true)]
        [InlineData("mun-minmus-stations-and-home", true)]
        [InlineData("mun-station-minmus-station", false)]
        [InlineData("minmus-station-mun-base", false)]
        [InlineData("laythe-base-vall-station", false)]
        [InlineData("mun-minmus-stations-and-home", false)]
        [InlineData("kerbin-mun-minmus-landings-and-home", false)]
        [InlineData("kerbin-duna-landing", false)]
        [InlineData("kerbin-ground-duna-station", true)]
        [InlineData("mun-ground-duna-orbit", false)]
        public void AfterALoad_TheLaunchesAheadAreTheSame(string name, bool route)
        {
            LoopFlight before = ForgedFlights.Play(world, name, route);
            Assert.Null(before.Refusal);
            // The third ship is on its way when he saves.
            LaunchTable.Launch third = LaunchTable.First(before.Unit, 3)[2];
            double saved = third.UT + 0.5 * (before.Unit.SpanEndUT - before.Unit.SpanStartUT);
            List<LaunchTable.Launch> due = LaunchTable.First(before.Unit, Ahead, saved);
            List<RuleBreak> broke = Situations.Judge(before, RuleAudit.Run(before, Ahead, saved));

            LoopFlight after = before.Reload(saved);
            Assert.True(after.Refusal == null, after.Refusal);
            List<LaunchTable.Launch> now = LaunchTable.First(after.Unit, Ahead, saved);
            CultureInfo ic = CultureInfo.InvariantCulture;
            string Said(List<LaunchTable.Launch> l) => string.Join(" ", l.Select(x => (x.UT - saved).ToString("F1", ic)));
            output.WriteLine(LaunchTable.Kind(before.Unit) + " due " + Said(due) + ", after the load " + LaunchTable.Kind(after.Unit) + " " + Said(now));
            Assert.Equal(Ahead, now.Count);
            Assert.True(due.Zip(now, (a, b) => Math.Abs(a.UT - b.UT)).Max() < 1.0, "launches due in " + Said(due) + " s, after the load in " + Said(now));

            // catches: a loop that starts over after every load, so the ship under way is gone.
            if (!route)
                Assert.InRange(Math.Abs(LaunchTable.First(after.Unit, 3)[2].UT - third.UT), 0.0, 1.0);

            foreach (RuleBreak b in Situations.Judge(after, RuleAudit.Run(after, Ahead, saved)))
            {
                RuleBreak was = broke.FirstOrDefault(x => x.Rule == b.Rule && x.What != null);
                Assert.True(was.What != null && b.Size <= was.Size * 1.01, string.Format(ic, "after the load {0:G5} {1}, before it {2:G5} {3}", b.Size, b, was.Size, was.What));
            }
        }
    }
}
