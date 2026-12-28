using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>What <see cref="OwnerAnswers.Judge"/> makes of a launch list is what the rules file says, and the list of the
    /// flights that break an answer today speaks of flights that exist.</summary>
    [Collection("Sequential")]
    public class OwnerAnswersTests : IDisposable
    {
        private const double Window = 19653076.0, Trip = 5e6;
        private readonly LoopWorld world;

        public OwnerAnswersTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // Launches of a flight from Kerbin to Duna, or round Kerbin alone, that break one answer at a time.
        [Theory]
        [InlineData("nothing", "")]
        [InlineData("19% faster", "")]
        [InlineData("21% faster", "FlightTime=21")]
        [InlineData("25% slower", "FlightTime=25")]
        [InlineData("9 s at the edge it leaves", "")]
        [InlineData("1 min at the edge it leaves", "LeavingEdge=60")]
        [InlineData("1 min flying on before the edge it leaves", "LeavingEdge=60")]
        [InlineData("1 min at the edge it comes to", "")] // a rule of Situations.Judge
        [InlineData("every second window", "EveryWindow=2")]
        [InlineData("every window of a long trip", "")]
        [InlineData("25 windows long", "TwentyShips=25")]
        [InlineData("25 windows long, every second one flown", "")]
        [InlineData("round Kerbin, the next one leaves at its end", "")]
        [InlineData("round Kerbin, two at once", "")] // a loop starts a copy at every launch that fits
        [InlineData("round Kerbin, 21 at once", "TwentyShips=21")]
        [InlineData("a route round Kerbin, the next one leaves at its end", "")]
        [InlineData("a route round Kerbin, two at once", "OneShip=2")]
        [InlineData("a route to Duna, two at once", "")]
        public void TheJudge_NamesTheAnswerThatIsBroken(string what, string broken)
        {
            double takes = Trip, spacing = Window, share = 1.0;
            bool roundKerbin = what.Contains("round Kerbin");
            var waits = new List<AuditWait>();
            void Wait(double seconds, WaitWhere where = WaitWhere.Edge, bool leaving = true)
                => waits.Add(new AuditWait { Seconds = seconds, Where = where, Leaving = leaving, Body = "Kerbin", EdgeBody = "Kerbin" });
            switch (what)
            {
                case "nothing": break;
                case "19% faster": share = 0.81; break;
                case "21% faster": share = 0.79; break;
                case "25% slower": share = 1.25; break;
                case "9 s at the edge it leaves": Wait(9.0); break;
                case "1 min at the edge it leaves": Wait(60.0); break;
                case "1 min flying on before the edge it leaves": Wait(60.0, WaitWhere.FlyingOn); break;
                case "1 min at the edge it comes to": Wait(60.0, WaitWhere.Edge, false); break;
                case "every second window": takes = 1.2 * Window; spacing = 2.0 * Window; break;
                case "every window of a long trip": takes = 1.2 * Window; break;
                case "25 windows long": takes = 24.5 * Window; break;
                case "25 windows long, every second one flown": takes = 24.5 * Window; spacing = 2.0 * Window; break;
                case "round Kerbin, the next one leaves at its end":
                case "a route round Kerbin, the next one leaves at its end": spacing = takes; break;
                case "round Kerbin, two at once":
                case "a route round Kerbin, two at once": spacing = 0.6 * takes; break;
                case "a route to Duna, two at once": takes = 1.2 * Window; break;
                case "round Kerbin, 21 at once": spacing = takes / 20.5; break;
                default: throw new ArgumentException(what);
            }
            LoopFlight f = LoopFlight.Fixture(world, "duna-direct-recorded").Loop();
            if (what.StartsWith("a route", StringComparison.Ordinal))
                f.Route = new Parsek.Logistics.Route();
            var audit = new AuditResult();
            LoopEvent leaves = new LoopEvent { Kind = LoopEventKind.Edge, Body = "Kerbin", UT = 0.1 * Trip },
                enters = new LoopEvent { Kind = LoopEventKind.Edge, Body = "Duna", Entering = true, UT = 0.9 * Trip };
            if (!roundKerbin)
                audit.Events.AddRange(new[] { leaves, enters });
            for (int n = 0; n < 3; n++)
            {
                double at = n * spacing;
                audit.Launches.Add(new AuditLaunch { Cycle = n, LaunchUT = at, EndUT = at + takes, Waits = n == 1 ? waits : new List<AuditWait>() });
                audit.Rows.Add(new AuditRow { Launch = n, Event = leaves, LiveUT = at + leaves.UT });
                audit.Rows.Add(new AuditRow { Launch = n, Event = enters, LiveUT = at + leaves.UT + share * (enters.UT - leaves.UT) });
            }
            Assert.Equal(broken, OwnerAnswers.Line(OwnerAnswers.Judge(f, audit)));
        }

        [Theory]
        [InlineData("LeavingEdge=100", "LeavingEdge=120", true)]
        [InlineData("LeavingEdge=100", "LeavingEdge=130", false)] // it grew
        [InlineData("LeavingEdge=100", "", false)] // closed: the line goes
        [InlineData("", "OneShip=2", false)]
        [InlineData("LeavingEdge=100", "LeavingEdge=100 EveryWindow=2", false)]
        [InlineData("", "", true)]
        public void TheList_HoldsUntilAGapGrowsClosesOrOpens(string known, string broken, bool holds)
            => Assert.Equal(holds, OwnerAnswersToday.Against(OwnerAnswersToday.Parse(known), OwnerAnswersToday.Parse(broken)) == null);

        // catches: a line left behind by a flight that was renamed or taken out.
        [Fact]
        public void EveryLineOfTheList_IsAFlightOfAMatrix()
        {
            var flights = new HashSet<string>(SituationMatrixTests.AllRows.Concat(ForgedMatrixTests.AllRows).Concat(OuterPlanetsMatrixTests.Rows)
                .Concat(MinorPlanetsMatrixTests.Rows).Concat(ProbesToJoolMatrixTests.Rows).Concat(RescaledMatrixTests.Rows).Select(r => r.Key));
            Assert.All(OwnerAnswersToday.Read(), line => Assert.Contains(line.Key, flights));
        }
    }
}
