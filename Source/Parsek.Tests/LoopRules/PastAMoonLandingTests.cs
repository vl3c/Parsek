using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A landing on another planet whose way in passes a moon of it (docs/dev/route-and-loop-rules.md, "A turned way in"; todo
    /// LOOP-LANDING-PAST-A-MOON-GOES-THROUGH-THE-PLANET), held to the ten checks of <see cref="LoopCheck"/>.
    /// </summary>
    [Collection("Sequential")]
    public class PastAMoonLandingTests : IDisposable
    {
        private const string Duna3 = "duna3-landing-stock", PastIke = "kerbin-past-ike-duna-landing";

        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public PastAMoonLandingTests()
        {
            ParsekLog.ResetTestOverrides();
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private void Listen()
        {
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        private LoopFlight Flown(string name, bool onToday = true)
        {
            LoopFlight f = name.Contains("-past-") ? ForgedFlights.Play(world, name, false) : LoopFlight.Fixture(world, name).Loop();
            if (onToday)
            {
                f.Mission.LoopRules107FromUT = f.Mission.LoopAnchorUT;
                f.Build();
            }
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        // catches: the way in drawn through the planet (A10), the moon stepped into or out of (A4, A5), a landing beside its
        // place (A3), a wait at the edge or a jump there, and parts not drawn. Duna and Ike turn together; the Mun and Minmus
        // have laps of their own, so those windows arrive later.
        [Theory]
        [InlineData(PastIke, "Ike", false)]
        [InlineData(Duna3, "Ike", false)]
        [InlineData("duna-past-mun-kerbin-landing", "Mun", true)]
        [InlineData("duna-past-minmus-kerbin-landing", "Minmus", true)]
        public void ItLandsAsRecorded_AndMeetsTheMoon(string name, string moon, bool arrivesLater)
        {
            LoopFlight f = Flown(name);
            ReaimMissionPlan plan = f.Unit.ReaimPlan.Value;
            Assert.True(plan.LandingTurnEligible, plan.LandingTurnDecline);
            Assert.Equal(new[] { moon }, plan.PassedMoons);
            Assert.NotNull(plan.MoonAim);
            Assert.Equal(arrivesLater, plan.LandingHold.LandsEverySeconds > 0.0);
            LoopCheckReport report = LoopCheck.Run(f, 3);
            Assert.True(!report.Faults.Any(), report.Details());
            Assert.Contains(report.Events, e => e.Kind == "Landing" && e.Body == plan.TargetBody);
        }

        // Two moons are not aimed at together with the landing place: the landing is turned for its place, and the moons are
        // passed where they are not.
        // catches: such a landing left waiting at the edge and drawn through the planet.
        [Fact]
        public void PastTwoMoons_ItStillLandsAsRecorded_AndNotThroughThePlanet()
        {
            Listen();
            LoopFlight f = Flown("duna-past-minmus-mun-kerbin-landing");
            ReaimMissionPlan plan = f.Unit.ReaimPlan.Value;
            Assert.True(plan.LandingTurnEligible, plan.LandingTurnDecline);
            Assert.Null(plan.MoonAim);
            Assert.Contains(log, l => l.Contains("lands on Kerbin past Minmus,Mun: turned for the landing place alone") && l.Contains("reason=several-moons"));
            LoopCheckReport report = LoopCheck.Run(f, 3);
            Assert.True(report.Faults.All(c => c == "A4" || c == "A5"), report.Details());
            Assert.Equal(CheckVerdict.Ok, report.Verdict("A10"));
            Assert.Equal(CheckVerdict.Ok, report.Verdict("A3"));
        }

        // catches: a loop of 1.0.6 whose ship is moved to another path, or lands at another time, at the update; and one that
        // never takes the new path.
        [Theory]
        [InlineData(PastIke)]
        [InlineData(Duna3)]
        public void ALoopUnderWay_FinishesItsRunOnTheOldPath_ThenTurns(string name)
        {
            LoopFlight f = Flown(name);
            Assert.Null(f.Unit.EarlierRun);
            Mission m = f.Mission;
            // As 1.0.6 flies it: today's rules begin long after the time looked at.
            m.LoopRules107FromUT = m.LoopAnchorUT + 2e9;
            f.Build();
            GhostPlaybackLogic.LoopUnit old = f.Unit.EarlierRun.Unit;
            Assert.False(old.ReaimPlan.Value.LandingTurnEligible);
            Assert.Equal(OrbitArrivalTurn.ReasonMoonPass, old.ReaimPlan.Value.LandingTurnDecline);
            double launchUT = GhostPlaybackLogic.NextLoopLaunchUT(old, f.NowUT);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(old, launchUT + 1.0, out _, out double endUT));

            double loadUT = launchUT + 0.6 * (endUT - launchUT);
            m.LoopRules107FromUT = loadUT;
            f.Build();
            Assert.Equal(endUT, f.Unit.EarlierRun.UntilUT, 2);
            Assert.False(f.Unit.At(loadUT).ReaimPlan.Value.LandingTurnEligible);
            Assert.Equal(launchUT, GhostPlaybackLogic.LastLoopLaunchUT(f.Unit.At(loadUT), loadUT), 1);
            Assert.True(f.Unit.At(endUT + 1.0).ReaimPlan.Value.LandingTurnEligible);
            Assert.True(GhostPlaybackLogic.NextLoopLaunchUT(f.Unit, endUT) >= endUT);

            // Loaded again later it says the same.
            LoopFlight again = f.Reload(loadUT + 60.0);
            Assert.Equal(endUT, again.Unit.EarlierRun.UntilUT, 2);
        }

        // catches: a loop of 1.0.5 updated to 1.0.6 and then to today within one run, whose ship jumps to a launch that never
        // was at the second update, or whose next launches move because the first update is forgotten.
        [Theory]
        [InlineData("duna-one-recorded")]
        [InlineData(PastIke)]
        public void ARunOf105_StillInTheAirAtTheSecondUpdate_IsFinishedAsItWas(string name)
        {
            LoopFlight f = Flown(name);
            Mission m = f.Mission;
            m.LoopTrueWindowsFromUT = m.LoopRules107FromUT = m.LoopAnchorUT + 2e9;
            f.Build();
            GhostPlaybackLogic.LoopUnit of105 = f.Unit.EarlierRun.Unit;
            double launchUT = GhostPlaybackLogic.NextLoopLaunchUT(of105, f.NowUT);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(of105, launchUT + 1.0, out _, out double endUT));

            m.LoopTrueWindowsFromUT = launchUT + 0.3 * (endUT - launchUT);
            m.LoopRules107FromUT = m.LoopAnchorUT + 2e9;
            f.Build();
            double updateUT = launchUT + 0.6 * (endUT - launchUT);
            Assert.Equal(launchUT, GhostPlaybackLogic.LastLoopLaunchUT(f.Unit.At(updateUT), updateUT), 1);

            m.LoopRules107FromUT = updateUT;
            f.Build();
            foreach (double part in new[] { 0.6, 0.8, 0.99 })
            {
                double ut = launchUT + part * (endUT - launchUT);
                Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(f.Unit.At(ut), ut, out double flownUT, out double overUT));
                Assert.Equal(launchUT, flownUT, 1);
                Assert.Equal(endUT, overUT, 1);
            }
            Assert.Equal(endUT, f.Unit.EarlierRun.UntilUT, 1);
            Assert.True(f.Unit.At(endUT + 1.0).ReaimPlan.Value.LandingTurnEligible);
        }

        // catches: the launches after a run of 1.0.5 that was over before the second update counted as if 1.0.6 had always run.
        // Several ships of the Duna fixture were in the air at once until 1.0.6.
        [Theory]
        [InlineData(PastIke)]
        [InlineData(Duna3)]
        public void ARunOf105_OverBeforeTheSecondUpdate_LeavesTheNextLaunchWhereItWas(string name)
        {
            LoopFlight f = Flown(name);
            Mission m = f.Mission;
            m.LoopTrueWindowsFromUT = m.LoopRules107FromUT = m.LoopAnchorUT + 2e9;
            f.Build();
            m.LoopTrueWindowsFromUT = GhostPlaybackLogic.NextLoopLaunchUT(f.Unit.EarlierRun.Unit, f.NowUT) + 3e6;
            f.Build();
            GhostPlaybackLogic.LoopUnit of106 = f.Unit.EarlierRun.Unit;
            double overUT = Math.Max(m.LoopTrueWindowsFromUT, of106.EarlierRun.UntilUT) + 1.0;
            double nextUT = GhostPlaybackLogic.NextLoopLaunchUT(of106, overUT);

            m.LoopRules107FromUT = overUT;
            f.Build();
            Assert.InRange(GhostPlaybackLogic.NextLoopLaunchUT(f.Unit, overUT), nextUT - Day, nextUT + Day);
        }

        private const double Day = 21549.425, MunLap = 138984.4;

        // catches: a wait for the wrong clock, a turn the moon is not in place at, or time cut after the moon left out of it.
        [Theory]
        [InlineData(0.0)]
        [InlineData(7714.6)]
        public void TheClock_HasTheGroundInPlaceAtEveryTurn_AndTheMoonAtItsOwn(double cutSeconds)
        {
            var clock = new PassedMoonClock(Day, cutSeconds, MunLap, MunLap, psi => psi, moon => moon);
            for (int w = 0; w < 5; w++)
            {
                double shift = 1.9e7 * (w + 1) + 1234.5;
                foreach (double psi in new[] { -120.0, -1.0, 37.0, 179.0 })
                {
                    double wait = clock.WaitSeconds(shift, psi);
                    Assert.InRange(wait, 0.0, Day + 1.0);
                    Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180((shift + wait - cutSeconds) / Day * 360.0 - psi)), 0.0, 1e-3);
                }
                IReadOnlyList<double> turns = clock.Turns(shift);
                Assert.NotEmpty(turns);
                foreach (double psi in turns)
                {
                    double wait = clock.WaitSeconds(shift, psi);
                    Assert.InRange(wait, 0.0, MunLap);
                    Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180((shift + wait - cutSeconds) / Day * 360.0 - psi)), 0.0, 1e-3);
                    Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180((shift + wait) / MunLap * 360.0 - psi)), 0.0, 1e-3);
                }
            }
            Assert.Empty(new PassedMoonClock(Day, cutSeconds).Turns(1.9e7));
        }
    }
}
