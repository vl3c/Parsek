using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// <see cref="LoopCheck"/> passes a committed flight with nothing wrong and catches each fault planted in the same flight
    /// (<see cref="LoopFlight.Planted"/>), so an ok of the career sweep means something was measured.
    /// </summary>
    [Collection("Sequential")]
    public class LoopCheckTests : IDisposable
    {
        private const string MunLanding = "mun-landing-recorded", EvaFlight = "duna-park-recorded", Docks = "bdock-origin-redock-recorded", Rovers = "rover-relay-recorded";

        private readonly LoopWorld world;

        public LoopCheckTests()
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

        private LoopFlight Looped(string fixture) => LoopFlight.Fixture(world, fixture).Loop(m => m.LoopRules107FromUT = m.LoopAnchorUT);

        private LoopCheckReport Checked(string fixture, Func<LoopFlight, Func<ProbeGhost, double, ProbeGhost?>> plant = null, int launches = 1)
        {
            LoopFlight f = Looped(fixture);
            f.Planted = plant?.Invoke(f);
            LoopCheckReport report = LoopCheck.Run(f, launches);
            Assert.Null(report.Refusal);
            return report;
        }

        private static void AssertFault(LoopCheckReport report, string check, string what)
            => Assert.True(report.Of(check).Any(x => x.Verdict == CheckVerdict.Fault && x.What.Contains(what)), check + " did not catch it:\n" + report.Details());

        // The recorded time a share of the way through the flight.
        private static double Through(LoopFlight f, double share)
        {
            double from = f.Members.Min(f.StartOf), to = f.Members.Max(f.EndOf);
            return from + share * (to - from);
        }

        private static ProbeGhost Moved(ProbeGhost g, Vector3d to)
        {
            g.Pos = to;
            return g;
        }

        // catches: a checker that finds fault with a flight that has none, or that says ok of what it did not measure.
        [Fact]
        public void AFlightWithNothingWrong_PassesEveryCheck()
        {
            LoopCheckReport report = Checked(MunLanding, launches: 3);
            Assert.All(LoopCheckReport.Checks, c => Assert.True(report.Verdict(c) == CheckVerdict.Ok, c + "\n" + report.Details()));
            Assert.Equal(3, report.Launches.Count);
            Assert.All(report.Ships.Where(s => !s.IsDroppedStage), s => Assert.True(s.Measured > 0.99, s.Name + " " + s.Measured));
            Assert.Contains(report.Events, e => e.Kind == "Landing" && e.Body == "Mun" && e.LiveUT > e.RecordedUT);
        }

        [Fact]
        public void ALaunchBeforeTheLoopWasSwitchedOn_IsCaught()
        {
            LoopFlight f = Looped(MunLanding);
            f.Mission.LoopAnchorUT = LaunchTable.First(f.Unit, 1)[0].UT + 3600.0;
            AssertFault(LoopCheck.Run(f, 1), "A1", "before the loop was switched on");
        }

        [Fact]
        public void APartLeftOut_IsCaught()
        {
            LoopCheckReport report = Checked(MunLanding, f =>
            {
                double from = Through(f, 0.4), to = Through(f, 0.5);
                return (g, live) => g.ReplayUT > from && g.ReplayUT < to ? (ProbeGhost?)null : g;
            });
            AssertFault(report, "A2", "a recorded part is not shown");
            AssertFault(report, "A8", "not drawn");
        }

        [Fact]
        public void AStretchTurnedOneDegree_IsCaughtAtTheLanding()
        {
            double c = Math.Cos(Math.PI / 180.0), s = Math.Sin(Math.PI / 180.0);
            AssertFault(Checked(MunLanding, f => (g, live) =>
            {
                if (g.Body != "Mun" || !g.Placed)
                    return g;
                Vector3d mun = world.BodyPos("Mun", live), d = g.Pos - mun;
                return Moved(g, mun + new Vector3d(d.x * c - d.z * s, d.y, d.x * s + d.z * c));
            }), "A3", "Landing");
        }

        [Fact]
        public void AMissedMoon_IsCaughtAtItsEdge()
        {
            double off = 0.05 * world["Mun"].sphereOfInfluence;
            AssertFault(Checked(MunLanding, f => (g, live) => g.Body == "Mun" && g.Placed ? Moved(g, g.Pos + new Vector3d(0.0, off, 0.0)) : g), "A4", "Mun");
        }

        [Fact]
        public void ACornerAtAnEdge_IsCaught()
        {
            // Sideways ever farther from the edge on: no step there, but another way.
            AssertFault(Checked(MunLanding, f =>
            {
                double edge = RuleAudit.ReadEvents(f).First(e => e.Kind == LoopEventKind.Edge && e.Body == "Mun").UT;
                return (g, live) => g.Body == "Mun" && g.Placed ? Moved(g, g.Pos + new Vector3d(0.0, 2000.0 * (g.ReplayUT - edge), 0.0)) : g;
            }), "A5", "Mun");
        }

        [Fact]
        public void AJumpOfAKilometreAwayFromAnEdge_IsCaught()
        {
            LoopCheckReport report = Checked(MunLanding, f =>
            {
                double middle = Through(f, 0.3), from = f.Members.SelectMany(m => f.Committed[m].TrackSections).Select(s => s.startUT).OrderBy(ut => Math.Abs(ut - middle)).First();
                return (g, live) => g.ReplayUT >= from && g.Placed ? Moved(g, g.Pos + new Vector3d(0.0, 1000.0, 0.0)) : g;
            });
            AssertFault(report, "A6", "jumps away from an edge");
            AssertFault(report, "A9", "the map puts it elsewhere");
        }

        [Fact]
        public void AFlightFlownInHalfItsTime_IsCaught()
            => AssertFault(Checked(MunLanding, f =>
            {
                double from = Through(f, 0.0), to = Through(f, 1.0);
                return (g, live) =>
                {
                    g.ReplayUT = Math.Min(to, from + 2.0 * (g.ReplayUT - from));
                    return g;
                };
            }), "A7", "the whole flight");

        [Fact]
        public void AKerbalThatIsMissing_IsCaught()
        {
            Assert.DoesNotContain(Checked(EvaFlight).Of("A8"), x => x.Verdict == CheckVerdict.Fault);
            LoopFlight.ResetProduct();
            LoopCheckReport report = Checked(EvaFlight, f => (g, live) => f.Committed[g.Member].EvaCrewName != null ? (ProbeGhost?)null : g);
            string kerbal = report.Ships.Single(s => s.IsKerbal).Name;
            Assert.Contains(report.Of("A8"), x => x.Verdict == CheckVerdict.Fault && x.ShipName == kerbal);
            Assert.DoesNotContain(report.Of("A8"), x => x.Verdict == CheckVerdict.Fault && x.ShipName != kerbal);
        }

        [Fact]
        public void APathThroughAPlanet_IsCaught()
        {
            AssertFault(Checked(MunLanding, f =>
            {
                double from = Through(f, 0.3), to = Through(f, 0.4);
                return (g, live) =>
                {
                    if (!g.Placed || g.ReplayUT < from || g.ReplayUT > to)
                        return g;
                    Vector3d centre = world.BodyPos(g.Body, live);
                    return Moved(g, centre + (g.Pos - centre).normalized * (world[g.Body].Radius - 1000.0));
                };
            }), "A10", "goes through");
        }

        // The ship is as far from the station as it was, but on the other side of it.
        [Fact]
        public void ADockOnTheWrongSide_IsCaught()
        {
            bool OtherSide(CheckFinding x) => x.What.StartsWith("Dock", StringComparison.Ordinal) && x.What.Contains("side of the station");
            LoopCheckReport clean = Checked(Docks);
            Assert.Contains(clean.Of("A3"), x => OtherSide(x) && x.Verdict == CheckVerdict.Ok);
            Assert.DoesNotContain(clean.Of("A3"), x => OtherSide(x) && x.Verdict == CheckVerdict.Fault);
            LoopFlight.ResetProduct();
            LoopCheckReport report = Checked(Docks, f => (g, live) => g.Beside != 0 && g.Placed ? Moved(g, 2.0 * world.StationPos(g.Beside, live) - g.Pos) : g);
            Assert.True(report.Of("A3").Any(x => OtherSide(x) && x.Verdict == CheckVerdict.Fault), string.Join("\n", report.Of("A3").Select(x => x.Verdict + " " + x.What + " " + x.Value + " " + x.Why)));
        }

        // Every ship of a flight is followed alone by LoopFlight.AuditedShip: each is found where it was recorded at its own dock,
        // on the ground and where it went on EVA.
        [Theory]
        [InlineData(Docks, "side of the station", 1)]
        [InlineData(Rovers, "place to each other", 2)]
        [InlineData(EvaFlight, "EVA of", 1)]
        public void EachShipFollowedAlone_IsWhereItWasRecorded(string fixture, string what, int ships)
        {
            LoopCheckReport report = Checked(fixture);
            List<CheckFinding> places = report.Of("A3").Where(x => x.What.Contains(what)).ToList();
            Assert.True(places.Where(x => x.Verdict == CheckVerdict.Ok).Select(x => x.Ship).Distinct().Count() >= ships, report.Details());
            Assert.DoesNotContain(places, x => x.Verdict == CheckVerdict.Fault);
            Assert.True(report.Ships.Count(s => !s.IsDroppedStage) > 1);
        }
    }
}
