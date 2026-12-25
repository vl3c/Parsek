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
    /// The rules file held to the bodies of Minor Planets Expansion: the flights of <see cref="MinorPlanetsFlights"/>, each as a
    /// loop and as a supply route, the way <see cref="OuterPlanetsMatrixTests"/> holds those of Outer Planets Mod, whose bodies
    /// this mod needs and which are in the same world here.
    /// </summary>
    [Collection("Sequential")]
    public class MinorPlanetsMatrixTests : MatrixTests
    {
        // No path near the flown time fits in some windows: Geito (0.97) is far from where it was in the others
        // ("degenerate transfer conic").
        private const string OvalPlanet = "LOOP-FROM-AN-OVAL-PLANET-TIME-DOES-NOT-FIT";

        private static MatrixRow Row(string situation, string mode, string name) => new MatrixRow
        {
            Situation = situation, Mode = mode, Name = name, Load = w => ForgedFlights.Play(w, MinorPlanetsFlights.Make(w, name), mode == Route),
        };

        internal static readonly MatrixRow[] Rows =
        {
            Row(Situations.GroundToOrbit, Loop, "edas-ground-orbit").Meets(),
            Row(Situations.GroundToOrbit, Route, "edas-ground-orbit").Refused("MissingRouteProof"),
            Row(Situations.GroundToOrbit, Loop, "lintmikey-ground-orbit").Meets(),
            Row(Situations.GroundToOrbit, Route, "lintmikey-ground-orbit").Refused("MissingRouteProof"),
            Row(Situations.GroundToOrbit, Loop, "geito-ground-orbit").Meets(),
            Row(Situations.GroundToOrbit, Route, "geito-ground-orbit").Refused("MissingRouteProof"),
            Row(Situations.GroundToStation, Loop, "vant-ground-station").Meets(),
            Row(Situations.GroundToStation, Route, "vant-ground-station").Refused("UndockedStartOrigin"),
            Row(Situations.GroundToStation, Loop, "ervo-ground-station-tilted").Meets(),
            Row(Situations.GroundToStation, Route, "ervo-ground-station-tilted").Refused("UndockedStartOrigin"),
            Row(Situations.StationToStation, Loop, "zore-two-stations").Meets(),
            Row(Situations.StationToStation, Route, "zore-two-stations").Meets(),
            Row(Situations.StationToStation, Loop, "flake-two-stations").Meets(),
            Row(Situations.StationToStation, Route, "flake-two-stations").Meets(),
            Row(Situations.NextStation, Loop, "zore-three-stations").Gap(S5Stay, Wait(2.27e5)),
            Row(Situations.NextStation, Route, "zore-three-stations").Gap(S5Stay, Wait(26500)),
            Row(Situations.OrbitToLanding, Loop, "ervo-orbit-landing").Gap(S5Landing, Wait(9430)),
            Row(Situations.OrbitToLanding, Route, "ervo-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.OrbitToLanding, Loop, "crokslev-tilted-orbit-landing").Meets(),
            Row(Situations.OrbitToLanding, Route, "crokslev-tilted-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.OrbitToLanding, Loop, "soden-ground-to-ground").Meets(),
            Row(Situations.OrbitToLanding, Route, "soden-ground-to-ground").Refused("MissingRouteProof"),
            Row(Situations.LongWait, Loop, "havous-station-long-stay").Gap(S5Stay, Wait(2.42e5)),
            Row(Situations.LongWait, Route, "havous-station-long-stay").Gap(S5Stay, Wait(11800)),
            Row(Situations.PlanetToOwnMoon, Loop, "havous-kal-orbit").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "havous-kal-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "havous-kiki-landing").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "havous-kiki-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "mracksis-station-flake-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "mracksis-station-flake-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "ervo-archae-landing").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "ervo-archae-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "archae-ground-ervo-orbit").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "archae-ground-ervo-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "soden-lon-orbit").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "soden-lon-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "kal-ground-kiki-orbit").Meets(),
            Row(Situations.MoonToMoon, Route, "kal-ground-kiki-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "kiki-ground-kal-landing").Meets(),
            Row(Situations.MoonToMoon, Route, "kiki-ground-kal-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-vant-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-vant-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "vant-ground-kerbin-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "vant-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-ground-vant-station").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-ground-vant-station").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-station-zore-station").Meets(),
            Row(Situations.StationToPlanet, Route, "kerbin-station-zore-station").Meets(),
            Row(Situations.StationToPlanet, Loop, "vant-station-zore-station").Meets(),
            Row(Situations.StationToPlanet, Route, "vant-station-zore-station").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-edas-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-edas-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "edas-ground-kerbin-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "edas-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-lintmikey-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-lintmikey-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "lintmikey-ground-kerbin-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "lintmikey-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-geito-orbit").Gap(OvalPlanet, EdgeJump(1.35e5)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-geito-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "geito-ground-kerbin-orbit").Gap(OvalPlanet, EdgeJump(45.1)),
            Row(Situations.PlanetToPlanet, Route, "geito-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-crokslev-direct-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-crokslev-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-havous-orbit").Gap(S7, Rare(72.2)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-havous-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-mracksis-landing").Gap(S7, Rare(97.3)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-mracksis-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-ervo-direct-landing").Gap(S7, Rare(44.1)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-ervo-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "ervo-ground-kerbin-orbit").Gap(OvalPlanet, EdgeJump(856)).Gap(S7, Rare(134)),
            Row(Situations.PlanetToPlanet, Route, "ervo-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-soden-orbit").Gap(S7, Rare(2790)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-soden-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "archae-ground-kerbin-orbit").Gap(ArrivalTurn, EdgeJump(1)).Gap(S7, Rare(136))
                .GapByRounding(ArcSearch, Jump(145)),
            Row(Situations.MoonToPlanet, Route, "archae-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "flake-orbit-kerbin-orbit").Gap(S7, Rare(87.3)),
            Row(Situations.MoonToPlanet, Route, "flake-orbit-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-archae-landing").Gap(S7, Rare(84.2)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-archae-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-kal-orbit").Gap(S7, Rare(72.2)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-kal-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-ground-kiki-station").Gap(S5Real, Seen(15)).Gap(S5Waits, EdgeWait(1.07e5)).Gap(S7, Rare(73.3)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-ground-kiki-station").Gap(S5Real, Seen(20)).Gap(S5Waits, EdgeWait(1.07e5)).Gap(S7, Rare(73.3)),
            Row(Situations.BurnRoundTheSun, Loop, "kerbin-vant-burn-round-the-sun").Gap(S7, Jump(106)),
            Row(Situations.BurnRoundTheSun, Route, "kerbin-vant-burn-round-the-sun").Refused("MissingRouteProof"),
            Row(Situations.BurnRoundTheSun, Loop, "kerbin-past-duna-vant").Gap(S5Laps, Wait(1.92e7)),
            Row(Situations.BurnRoundTheSun, Route, "kerbin-past-duna-vant").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-vant-and-back").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-vant-and-back").Refused("MissingRouteProof"),
            Row(Situations.PastAMoon, Loop, "sarnus-past-tekto-havous").Gap(S6, EdgeJump(22.5)).Gap(S7, Rare(176)),
            Row(Situations.PastAMoon, Route, "sarnus-past-tekto-havous").Refused("MissingRouteProof"),
        };

        public static IEnumerable<object[]> Keys => Rows.Select(r => new object[] { r.Key });

        public MinorPlanetsMatrixTests(ITestOutputHelper output) : base(output, () => MinorPlanetsTable.World()) { }

        [Theory]
        [MemberData(nameof(Keys))]
        public void AFlight_BreaksOnlyTheRulesItsRowNames(string key) => Check(Rows.Single(r => r.Key == key));

        // catches: a flight that no row holds to the rules, or one held under a section it was not made for.
        [Fact]
        public void EveryFlight_HasARowAsALoopAndAsARoute() => CheckCovers(MinorPlanetsFlights.All, Rows);

        // catches: a gap whose owner was closed or never written down.
        [Fact]
        public void EveryGap_NamesAnOpenTodoOrAStepOfThePlan() => CheckOwners(Rows);

        // catches: a gap by rounding that hides another rule's break, a larger one, or the row's other gaps.
        [Fact]
        public void AGapByRounding_MayBeGone_AndIsHeldToItsSizeWhenItIsThere()
        {
            MatrixRow row = new MatrixRow { Name = "made-up" }.Gap(S7, Rare(10)).GapByRounding(ArcSearch, Jump(100));
            var rare = new RuleBreak { Rule = LoopRule.Rare, Size = 10 };
            Assert.Null(row.Against(new List<RuleBreak> { rare }));
            Assert.Null(row.Against(new List<RuleBreak> { rare, new RuleBreak { Rule = LoopRule.Jump, Size = 100 } }));
            Assert.Contains("has grown", row.Against(new List<RuleBreak> { rare, new RuleBreak { Rule = LoopRule.Jump, Size = 200 } }));
            Assert.Contains("the row names", row.Against(new List<RuleBreak> { rare, new RuleBreak { Rule = LoopRule.Dock, Size = 1 } }));
            Assert.Contains("the row names", row.Against(new List<RuleBreak> { new RuleBreak { Rule = LoopRule.Jump, Size = 100 } }));
        }

        // catches: a section that can occur at these bodies and has no flight there.
        [Fact]
        public void EverySituation_HasARow() => Assert.Empty(Situations.All.Except(Rows.Select(r => r.Situation)));
    }
}
