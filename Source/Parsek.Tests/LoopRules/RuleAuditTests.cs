using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>What <see cref="RuleAudit"/> measures is what was flown, and what <see cref="Situations.Judge"/> makes of it
    /// is what the rules file says.</summary>
    [Collection("Sequential")]
    public class RuleAuditTests : IDisposable
    {
        private readonly LoopWorld world;

        public RuleAuditTests()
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

        // plan-reaim-moon-launch.md, the flight of 2026-12-23 in the game: turn 56.248 degrees, Minmus's edge at 0.0047 of its
        // sphere (10,471 m), Kerbin's at 0.0002, Duna's at 0.0008; over all windows 0.0005 to 0.0091. That build did not aim the
        // way out from Minmus, so it is not aimed here either: a step the game has shown is what the audit is held to.
        // catches: an audit that has drifted away from what the game shows.
        [Fact]
        public void TheEdges_AreAsTheFlightInTheGameHadThem()
        {
            world.MoonOrbitsKnown = false;
            AuditResult audit = RuleAudit.Run(LoopFlight.Fixture(world, "minmus-ground-duna-recorded").Loop());
            List<AuditRow> minmus = audit.Of(LoopEventKind.Edge).Where(r => r.Event.Body == "Minmus").ToList();
            Assert.Equal(5, minmus.Count);
            Assert.InRange(minmus[0].MissMeters, 9500.0, 11500.0);
            Assert.InRange(minmus.Max(r => r.SphereFraction), 0.0085, 0.0095);
            Assert.All(audit.Of(LoopEventKind.Edge).Where(r => r.Event.Body != "Minmus"), r => Assert.InRange(r.SphereFraction, 0.0, 0.001));
            Assert.InRange(minmus.Max(r => r.CornerDeg), 0.1, 9.5);
        }

        // The same flight today, 2026-12-26_0422 in the game: Minmus's edge at 2.0 and 3.7 km, 0.0016 of its sphere at most.
        // catches: a way out from Minmus that is turned but not aimed.
        [Fact]
        public void TheEdges_OfTheAimedFlight_HaveNoStep()
        {
            AuditResult audit = RuleAudit.Run(LoopFlight.Fixture(world, "minmus-ground-duna-recorded").Loop());
            Assert.Equal(5, audit.Of(LoopEventKind.Edge).Count(r => r.Event.Body == "Minmus"));
            Assert.All(audit.Of(LoopEventKind.Edge), r => Assert.InRange(r.SphereFraction, 0.0, 0.001));
            Assert.All(audit.Of(LoopEventKind.Edge), r => Assert.InRange(r.CornerDeg, 0.0, 18.5));
        }

        // One made-up launch that breaks one thing at a time.
        [Theory]
        [InlineData("nothing", null)]
        [InlineData("landing 6 m off", LoopRule.Ground)]
        [InlineData("dock 6 m off", LoopRule.Dock)]
        [InlineData("dock never shown", LoopRule.Seen)]
        [InlineData("a part with no place", LoopRule.Seen)]
        [InlineData("a launch with no ship", LoopRule.Seen)]
        [InlineData("leaving 2% of the sphere off", LoopRule.EdgeJump)]
        [InlineData("leaving 2% of the sphere off, corner 120", LoopRule.EdgeJump)]
        [InlineData("arriving 2% of the sphere off", LoopRule.EdgeJump)]
        [InlineData("arriving 2% of the sphere off, corner 120", null)]
        [InlineData("5 h at the edge it leaves", null)]
        [InlineData("7 h at the edge it leaves", LoopRule.EdgeWait)]
        [InlineData("1 min at the edge it comes to", LoopRule.EdgeWait)]
        [InlineData("1 min on the ground", LoopRule.Wait)]
        [InlineData("9 h of circling", null)]
        [InlineData("a part left out", LoopRule.Parts)]
        [InlineData("backwards", LoopRule.Parts)]
        [InlineData("a jump of 200 m", LoopRule.Jump)]
        [InlineData("19 years", null)]
        [InlineData("21 years", LoopRule.Rare)]
        public void TheJudge_NamesTheRuleThatIsBroken(string what, object rule)
        {
            LoopFlight f = LoopFlight.Fixture(world, "duna-direct-recorded").Loop();
            var first = new AuditLaunch { LaunchUT = 0.0 };
            var second = new AuditLaunch { Cycle = 1, LaunchUT = Situations.YearSeconds };
            var audit = new AuditResult { Launches = { first, second } };
            void Row(LoopEventKind kind, double miss, bool entering = false, double corner = 0.0)
            {
                string body = entering ? "Duna" : "Kerbin";
                var e = new LoopEvent { Kind = kind, Body = body, Entering = entering };
                audit.Events.Add(e);
                audit.Rows.Add(new AuditRow { Event = e, MissMeters = miss, SphereFraction = miss / world.Row(body).Soi, CornerDeg = corner });
            }
            void Wait(WaitWhere where, double seconds, bool leaving = false)
                => first.Waits.Add(new AuditWait { Where = where, Seconds = seconds, Body = "Kerbin", Leaving = leaving });
            double soi = world.Row("Kerbin").Soi;
            switch (what)
            {
                case "nothing": Row(LoopEventKind.Landing, 1.0); Row(LoopEventKind.Edge, 1.0); break;
                case "landing 6 m off": Row(LoopEventKind.Landing, 6.0); break;
                case "dock 6 m off": Row(LoopEventKind.Dock, 6.0); break;
                case "dock never shown": Row(LoopEventKind.Dock, double.NaN); break;
                case "a part with no place": first.Unplaced.Add((10.0, 20.0, "refused")); break;
                case "a launch with no ship": first.Reason = "no ship"; break;
                case "leaving 2% of the sphere off": Row(LoopEventKind.Edge, 0.02 * soi); break;
                case "leaving 2% of the sphere off, corner 120": Row(LoopEventKind.Edge, 0.02 * soi, false, 120.0); break;
                case "arriving 2% of the sphere off": Row(LoopEventKind.Edge, 0.02 * world.Row("Duna").Soi, true); break;
                case "arriving 2% of the sphere off, corner 120": Row(LoopEventKind.Edge, 0.02 * world.Row("Duna").Soi, true, 120.0); break;
                case "5 h at the edge it leaves": Wait(WaitWhere.Edge, 5 * 3600.0, true); break;
                case "7 h at the edge it leaves": Wait(WaitWhere.Edge, 7 * 3600.0, true); break;
                case "1 min at the edge it comes to": Wait(WaitWhere.Edge, 60.0); break;
                case "1 min on the ground": Wait(WaitWhere.Ground, 60.0); break;
                case "9 h of circling": Wait(WaitWhere.Circling, 9 * 3600.0); break;
                case "a part left out": first.Missing.Add((10.0, 20.0)); break;
                case "backwards": first.OutOfOrder = true; break;
                case "a jump of 200 m": first.WorstJumpMeters = 200.0; break;
                case "19 years": second.LaunchUT = 19.0 * Situations.YearSeconds; break;
                case "21 years": second.LaunchUT = 21.0 * Situations.YearSeconds; break;
                default: throw new ArgumentException(what);
            }
            Assert.Equal(rule == null ? new LoopRule[0] : new[] { (LoopRule)rule }, Situations.Judge(f, audit).Select(b => b.Rule));
        }
    }
}
