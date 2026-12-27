using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;
using static Parsek.Tests.LoopRules.MatrixRow;
using static Parsek.Tests.LoopRules.Off;
using static Parsek.Tests.LoopRules.Owner;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The rules file, one row per probe of <see cref="ProbesToJool"/>: let go alone, and beside the other three. Each row
    /// follows its own probe, from the pad with the carrier to the end of its record past its moon.
    /// </summary>
    [Collection("Sequential")]
    public class ProbesToJoolMatrixTests : MatrixTests
    {
        private static MatrixRow Row(string moon, string situation, bool alone) => new MatrixRow
        {
            Situation = situation, Mode = Loop, Name = (alone ? "carrier-probe-" + moon.ToLowerInvariant() : ProbesToJool.All) + " to " + moon,
            Load = w =>
            {
                var made = new ProbesToJool(w, alone ? "carrier-probe-" + moon.ToLowerInvariant() : ProbesToJool.All);
                made.Flight.PutInStore();
                LoopFlight f = LoopFlight.FromStore(w, made.Flight.Name);
                f.AuditedShip = made.LetGo.Single(p => made.Passes[p].Moon == moon).HeadId;
                return f.Loop();
            },
        };

        internal static readonly MatrixRow[] Rows =
        {
            Row("Laythe", Situations.FitsNoRule, true).Meets(),
            Row("Pol", Situations.BurnRoundTheSun, true).Meets(),
            Row("Bop", Situations.BurnRoundTheSun, true).Meets(),
            Row("Vall", Situations.BurnRoundTheSun, true).Meets(),
            Row("Laythe", Situations.FitsNoRule, false).Meets(),
            Row("Pol", Situations.BurnRoundTheSun, false).Meets(),
            Row("Bop", Situations.BurnRoundTheSun, false).Meets(),
            Row("Vall", Situations.BurnRoundTheSun, false).Meets(),
        };

        private static readonly RowChecks Held = new RowChecks(() => Rows, () => LoopWorld.Stock(), null,
            RowCheck.Rules, RowCheck.Drawn);

        public static IEnumerable<object[]> Keys => Held.Keys(RowCheck.Rules);
        public static IEnumerable<object[]> DrawnKeys => Held.Keys(RowCheck.Drawn);

        public ProbesToJoolMatrixTests(ITestOutputHelper output) : base(output) { }

        [Theory]
        [MemberData(nameof(Keys))]
        public void AProbe_BreaksOnlyTheRulesItsRowNames(string key) => Hold(Held, key, RowCheck.Rules);

        [Theory]
        [MemberData(nameof(DrawnKeys))]
        public void EveryShip_IsDrawnUntilTheLaunchIsOver(string key) => Hold(Held, key, RowCheck.Drawn);

        [Fact]
        public void EveryGap_NamesAnOpenTodoOrAStepOfThePlan() => CheckOwners(Rows);
    }
}
