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

        private static readonly MatrixRow[] Rows =
        {
            Row("Laythe", Situations.FitsNoRule, true).Gap(LetGoOnTheWay, EdgeJump(314), Jump(1.34e6), Wait(6.362e7)).Gap(NobodyRecorded, Parts(3110)),
            Row("Pol", Situations.BurnRoundTheSun, true).Gap(LetGoOnTheWay, EdgeJump(343), Jump(1.24e6)).Gap(NobodyRecorded, Parts(6.365e7)),
            Row("Bop", Situations.BurnRoundTheSun, true).Gap(LetGoOnTheWay, EdgeJump(314), Jump(1.37e6)).Gap(NobodyRecorded, Parts(6.365e7), Seen(5)),
            Row("Vall", Situations.BurnRoundTheSun, true).Gap(LetGoOnTheWay, EdgeJump(315), Jump(1.36e6)).Gap(NobodyRecorded, Parts(6.367e7), Seen(5)),
            Row("Laythe", Situations.FitsNoRule, false).Gap(LetGoOnTheWay, EdgeJump(314), Jump(1.37e6), Wait(6.362e7)).Gap(NobodyRecorded, Parts(3110)),
            Row("Pol", Situations.BurnRoundTheSun, false).Gap(LetGoOnTheWay, EdgeJump(344), Jump(1.37e6)).Gap(NobodyRecorded, Parts(6.365e7)),
            Row("Bop", Situations.BurnRoundTheSun, false).Gap(LetGoOnTheWay, EdgeJump(314), Jump(1.37e6)).Gap(NobodyRecorded, Parts(6.365e7), Seen(5)),
            Row("Vall", Situations.BurnRoundTheSun, false).Gap(LetGoOnTheWay, EdgeJump(314), Jump(1.37e6)).Gap(NobodyRecorded, Parts(6.367e7), Seen(5)),
        };

        public static IEnumerable<object[]> Keys => Rows.Select(r => new object[] { r.Key });

        public ProbesToJoolMatrixTests(ITestOutputHelper output) : base(output) { }

        [Theory]
        [MemberData(nameof(Keys))]
        public void AProbe_BreaksOnlyTheRulesItsRowNames(string key) => Check(Rows.Single(r => r.Key == key));

        [Fact]
        public void EveryGap_NamesAnOpenTodoOrAStepOfThePlan() => CheckOwners(Rows);
    }
}
