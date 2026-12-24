using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;
using static Parsek.Tests.LoopRules.MatrixRow;

namespace Parsek.Tests.LoopRules
{
    [Collection("Sequential")]
    public class MinorPlanetsMatrixTests : MatrixTests
    {
        private static MatrixRow Row(string situation, string mode, string name) => new MatrixRow
        {
            Situation = situation, Mode = mode, Name = name, Load = w => ForgedFlights.Play(w, MinorPlanetsFlights.Make(w, name), mode == Route),
        };

        internal static readonly MatrixRow[] Rows = MinorPlanetsFlights.All.SelectMany(e => new[] { Row(e.Sections[0], Loop, e.Name).Meets(), Row(e.Sections[0], Route, e.Name).Meets() }).ToArray();
        public static IEnumerable<object[]> Keys => Rows.Select(r => new object[] { r.Key });
        public MinorPlanetsMatrixTests(ITestOutputHelper output) : base(output, () => MinorPlanetsTable.World()) { }

        [Theory]
        [MemberData(nameof(Keys))]
        public void AFlight_BreaksOnlyTheRulesItsRowNames(string key) => Check(Rows.Single(r => r.Key == key));
    }
}
