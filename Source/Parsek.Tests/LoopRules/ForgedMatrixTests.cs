using System;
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
    /// The made-up flights of <see cref="ForgedFlights"/> held to the rules file, each as a loop and as a supply route, the way
    /// <see cref="SituationMatrixTests"/> holds the recorded ones. The product makes a route only of a flight that delivers,
    /// and a row says what it answers for the others.
    /// </summary>
    [Collection("Sequential")]
    public partial class ForgedMatrixTests : MatrixTests
    {
        private static MatrixRow Row(string situation, string mode, string name) => new MatrixRow
        {
            Situation = situation, Mode = mode, Name = name, Load = w => ForgedFlights.Play(w, name, mode == Route),
        };

        private static readonly MatrixRow[] Rows =
        {
            Row(Situations.GroundToOrbit, Loop, "kerbin-orbit").Meets(),
            Row(Situations.GroundToOrbit, Route, "kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.GroundToOrbit, Loop, "kerbin-orbit-polar").Meets(),
            Row(Situations.GroundToOrbit, Route, "kerbin-orbit-polar").Refused("MissingRouteProof"),
            Row(Situations.GroundToOrbit, Loop, "mun-ground-orbit").Meets(),
            Row(Situations.GroundToOrbit, Route, "mun-ground-orbit").Refused("MissingRouteProof"),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-station").Gap(GoneAtDock, Parts(660), Seen(10)),
            Row(Situations.GroundToStation, Route, "kerbin-ground-station").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-orbit-station").Gap(S2, Dock(81.7)).Gap(GoneAtDock, Parts(678), Seen(10)),
            Row(Situations.GroundToStation, Route, "kerbin-ground-orbit-station").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-station-tilted").Gap(GoneAtDock, Parts(660), Seen(10)),
            Row(Situations.GroundToStation, Route, "kerbin-ground-station-tilted").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-station-polar").Gap(GoneAtDock, Parts(660), Seen(10)),
            Row(Situations.GroundToStation, Route, "kerbin-ground-station-polar").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-station-stretched").Gap(S2, Dock(5140)).Gap(GoneAtDock, Parts(691), Seen(10)),
            Row(Situations.GroundToStation, Route, "kerbin-ground-station-stretched").Gap(S5Ground, Dock(234), Parts(6.67)),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-synchronous-station").Gap(GoneAtDock, Parts(660), Seen(10)),
            Row(Situations.GroundToStation, Route, "kerbin-ground-synchronous-station").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-station-100-500").Gap(S2, Dock(1240)).Gap(GoneAtDock, Parts(680), Seen(10)),
            Row(Situations.GroundToStation, Route, "kerbin-ground-station-100-500").Gap(S5Ground, Dock(116), Parts(6.08)),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-orbit-station-landing").Gap(S2, Dock(81.5)).Gap(GoneAtDock, Parts(4010), Seen(15)),
            Row(Situations.GroundToStation, Route, "kerbin-ground-orbit-station-landing").Meets(),
            Row(Situations.GroundToStation, Loop, "mun-ground-station").Gap(GoneAtDock, Parts(660), Seen(10)),
            Row(Situations.GroundToStation, Route, "mun-ground-station").Refused("UndockedStartOrigin"),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-two-stations").Gap(S2, Dock(1.44e6), Jump(2e6)),
            Row(Situations.GroundToStation, Route, "kerbin-ground-two-stations").Gap(S5Stay, Wait(7120)),
            Row(Situations.GroundToStation, Route, "kerbin-station-ground-station").Meets(),
            Row(Situations.StationToStation, Loop, "kerbin-two-stations").Gap(S2, Dock(1.99e6), Jump(1.83e6)),
            Row(Situations.StationToStation, Route, "kerbin-two-stations").Meets(),
            Row(Situations.StationToStation, Loop, "kerbin-two-stations-down").Gap(S2, Dock(4.56e5), Jump(1.86e6)),
            Row(Situations.StationToStation, Route, "kerbin-two-stations-down").Meets(),
            Row(Situations.StationToStation, Loop, "kerbin-two-stations-tilted").Gap(S2, Dock(1.68e6), Jump(1.46e6)),
            Row(Situations.StationToStation, Route, "kerbin-two-stations-tilted").Meets(),
            Row(Situations.StationToStation, Loop, "mun-two-stations").Gap(S2, Dock(8e5), Jump(8e5)),
            Row(Situations.StationToStation, Route, "mun-two-stations").Meets(),
            Row(Situations.StationToStation, Loop, "mun-low-two-stations").Gap(S2, Dock(8e5), Jump(8e5)),
            Row(Situations.StationToStation, Route, "mun-low-two-stations").Meets(),
            Row(Situations.NextStation, Loop, "kerbin-three-stations").Gap(S2, Dock(2.86e6), Jump(2.34e6)),
            Row(Situations.NextStation, Route, "kerbin-three-stations").Gap(S5Stay, Wait(7290)),
            Row(Situations.NextStation, Loop, "kerbin-station-and-back").Gap(S2, Dock(1.97e6), Jump(1.99e6)),
            Row(Situations.NextStation, Route, "kerbin-station-and-back").Gap(S5Stay, Wait(600)),
            Row(Situations.OrbitToLanding, Loop, "kerbin-orbit-landing").Gap(S5Landing, Wait(4780)),
            Row(Situations.OrbitToLanding, Route, "kerbin-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.OrbitToLanding, Loop, "kerbin-tilted-orbit-landing").Meets(),
            Row(Situations.OrbitToLanding, Route, "kerbin-tilted-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.OrbitToLanding, Loop, "mun-orbit-landing").Gap(S5Landing, Wait(5470)),
            Row(Situations.OrbitToLanding, Route, "mun-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.OrbitToLanding, Loop, "mun-station-landing").Gap(S2, Jump(4.93e5)),
            Row(Situations.OrbitToLanding, Route, "mun-station-landing").Refused("UndockedStartOrigin"),
            Row(Situations.OrbitToLanding, Loop, "mun-ground-to-ground").Meets(),
            Row(Situations.OrbitToLanding, Route, "mun-ground-to-ground").Refused("MissingRouteProof"),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-mun-orbit").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-mun-landing").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-mun-direct-landing").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-ground-mun-station").Gap(GoneAtDock, Parts(660), Seen(10)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-ground-mun-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-station-mun-station").Gap(S5Moon, Dock(4.89e5), EdgeJump(6.6), Jump(1.59e6)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-station-mun-station").Gap(S5Moon, EdgeJump(0.911), Jump(1.6e6)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-station-low-mun-station").Gap(S5Moon, Dock(3.9e5), EdgeJump(6.49), Jump(1.6e6)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-station-low-mun-station").Gap(S5Moon, EdgeJump(0.969), Jump(1.6e6)),
            Row(Situations.PlanetToOwnMoon, Loop, "mun-ground-kerbin-orbit").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "mun-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToOwnMoon, Loop, "mun-station-kerbin-station").Gap(S5Moon, Dock(1.46e6), EdgeJump(7.91), Jump(1.59e6)),
            Row(Situations.PlanetToOwnMoon, Route, "mun-station-kerbin-station").Gap(S5Moon, Dock(1.46e6), EdgeJump(9.87), Jump(1.54e6)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-mun-and-back").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-and-back").Refused("MissingRouteProof"),
            Row(Situations.PlanetToOwnMoon, Loop, "duna-ike").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "duna-ike").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "mun-ground-minmus-orbit").Gap(S7, EdgeJump(0.443)),
            Row(Situations.MoonToMoon, Route, "mun-ground-minmus-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "minmus-station-mun-station").Gap(S7, EdgeJump(1), EdgeWait(36300), Seen(15), Jump(4.96e5)),
            Row(Situations.MoonToMoon, Route, "minmus-station-mun-station").Gap(S7, Dock(68.6), EdgeJump(0.996), Rare(110), Parts(23.9), Jump(1.78e5)),
            Row(Situations.MoonToMoon, Loop, "laythe-vall-tylo").Meets(),
            Row(Situations.MoonToMoon, Route, "laythe-vall-tylo").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "tylo-pol").Gap(S7, EdgeJump(0.909)),
            Row(Situations.MoonToMoon, Route, "tylo-pol").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "mun-minmus-stations-and-home").Gap(S7, Dock(4.99e5), EdgeJump(41.8), EdgeWait(1.03e5), Seen(15), Jump(1.37e6))
                .Gap(S5Stay, Wait(45000)),
            Row(Situations.MoonToMoon, Route, "mun-minmus-stations-and-home").Gap(S7, Dock(1.78e5), EdgeJump(0.997), Jump(9.67e5)).Gap(S5Stay, Wait(45000)),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-tilted-orbit-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-tilted-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-direct-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-ground-duna-station").Gap(S5Real, EdgeJump(1), Seen(15)).Gap(S5Waits, EdgeWait(1750)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-ground-duna-station").Gap(S5Real, EdgeJump(1), Seen(20)).Gap(S5Waits, EdgeWait(1750)),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-eve-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-eve-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-eve-direct-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-eve-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-moho-direct-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-moho-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-dres-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-dres-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-jool-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-jool-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-eeloo-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-eeloo-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "duna-ground-kerbin-landing").Gap(S5Waits, EdgeWait(53500)),
            Row(Situations.PlanetToPlanet, Route, "duna-ground-kerbin-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "moho-ground-kerbin-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "moho-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "eeloo-ground-kerbin-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "eeloo-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-airbrake-station").Gap(S5Real, Dock(8.37e5), EdgeJump(1), Jump(4.63e6)).Gap(ArrivalTurn, Seen(5)).Gap(S5Waits, EdgeWait(1750)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-airbrake-station").Gap(S5Real, Dock(8.37e5), EdgeJump(1), Jump(4.63e6)).Gap(ArrivalTurn, Seen(5)).Gap(S5Waits, EdgeWait(1750)),
            Row(Situations.StationToPlanet, Loop, "kerbin-station-duna-station").Gap(S5Real, EdgeJump(1), Seen(15), Jump(1.59e6)),
            Row(Situations.StationToPlanet, Route, "kerbin-station-duna-station").Gap(S5Real, EdgeJump(1), Seen(20), Jump(1.59e6)),
            Row(Situations.StationToPlanet, Loop, "kerbin-station-duna-direct-landing").Gap(S5Real, EdgeJump(1), Jump(1.59e6)),
            Row(Situations.StationToPlanet, Route, "kerbin-station-duna-direct-landing").Refused("UndockedStartOrigin"),
            Row(Situations.StationToPlanet, Loop, "kerbin-ground-station-duna-station").Gap(S5Real, Dock(1.59e6), EdgeJump(1), Seen(15), Jump(1.59e6))
                .Gap(S5Stay, Wait(5.01e6)),
            Row(Situations.StationToPlanet, Route, "kerbin-ground-station-duna-station").Gap(S5Real, Dock(1.59e6), EdgeJump(1), Seen(20), Jump(1.59e6))
                .Gap(S5Stay, Wait(5.01e6)),
            Row(Situations.MoonToPlanet, Loop, "mun-ground-duna-orbit").Meets(),
            Row(Situations.MoonToPlanet, Route, "mun-ground-duna-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "minmus-ground-duna-orbit").Meets(),
            Row(Situations.MoonToPlanet, Route, "minmus-ground-duna-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "mun-station-duna-station").Gap(S5Real, EdgeJump(1), Seen(15), Jump(7.74e5)),
            Row(Situations.MoonToPlanet, Route, "mun-station-duna-station").Gap(S5Real, EdgeJump(1), Seen(20), Jump(4.99e5)),
            Row(Situations.MoonToPlanet, Loop, "mun-ground-duna-landing").Meets(),
            Row(Situations.MoonToPlanet, Route, "mun-ground-duna-landing").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "minmus-orbit-duna-landing").Meets(),
            Row(Situations.MoonToPlanet, Route, "minmus-orbit-duna-landing").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "mun-ground-duna-station").Gap(S5Real, EdgeJump(1), Seen(15)).Gap(S5Waits, EdgeWait(2330)),
            Row(Situations.MoonToPlanet, Route, "mun-ground-duna-station").Refused("UndockedStartOrigin"),
            Row(Situations.MoonToPlanet, Loop, "mun-orbit-duna-station-landing").Gap(S5Real, EdgeJump(1), Seen(15), Jump(8.39e5)).Gap(S5Waits, EdgeWait(2390)),
            Row(Situations.MoonToPlanet, Route, "mun-orbit-duna-station-landing").Refused("UndockedStartOrigin"),
            Row(Situations.MoonToPlanet, Loop, "mun-ground-ike-orbit").Meets(),
            Row(Situations.MoonToPlanet, Route, "mun-ground-ike-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "mun-orbit-laythe-vall").Gap(ArrivalTurn, EdgeJump(1.01), Seen(5)).Gap(S5Waits, EdgeWait(66100)),
            Row(Situations.MoonToPlanet, Route, "mun-orbit-laythe-vall").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "ike-ground-kerbin-orbit").Meets(),
            Row(Situations.MoonToPlanet, Route, "ike-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "ike-orbit-kerbin-landing").Meets(),
            Row(Situations.MoonToPlanet, Route, "ike-orbit-kerbin-landing").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "gilly-ground-kerbin-orbit").Meets(),
            Row(Situations.MoonToPlanet, Route, "gilly-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "gilly-orbit-duna-orbit").Meets(),
            Row(Situations.MoonToPlanet, Route, "gilly-orbit-duna-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "bop-ground-kerbin-orbit").Meets(),
            Row(Situations.MoonToPlanet, Route, "bop-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "pol-orbit-kerbin-orbit").Meets(),
            Row(Situations.MoonToPlanet, Route, "pol-orbit-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "mun-station-ike-station").Gap(S5MoonToMoon, Dock(3.51e5), EdgeJump(1), Jump(4.99e5)),
            Row(Situations.MoonToPlanet, Route, "mun-station-ike-station").Gap(S5MoonToMoon, Dock(3.51e5), EdgeJump(1), Jump(4.99e5)),
            Row(Situations.MoonToPlanet, Loop, "ike-ground-gilly-orbit").Gap(S5Waits, EdgeWait(3.77e5)),
            Row(Situations.MoonToPlanet, Route, "ike-ground-gilly-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "bop-orbit-ike-landing").Gap(S5Waits, EdgeWait(44100)),
            Row(Situations.MoonToPlanet, Route, "bop-orbit-ike-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-ike-orbit").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-ike-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-ground-ike-station").Gap(S5Real, Dock(3.59e5), Jump(3.59e5)).Gap(ArrivalTurn, EdgeJump(6.08), Seen(5)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-ground-ike-station").Gap(S5Real, Dock(3.6e5), Jump(3.59e5)).Gap(ArrivalTurn, EdgeJump(6.08), Seen(5)),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-duna-orbit-ike").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-duna-orbit-ike").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-tylo-direct-landing").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-tylo-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-gilly-direct-landing").Gap(ArrivalTurn, EdgeWait(3.61e5)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-gilly-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PastAMoon, Loop, "kerbin-past-mun-duna").Meets(),
            Row(Situations.PastAMoon, Loop, "kerbin-tilted-past-mun-duna").Meets(),
            Row(Situations.PastAMoon, Route, "kerbin-tilted-past-mun-duna").Refused("MissingRouteProof"),
            Row(Situations.PastAMoon, Route, "kerbin-past-mun-duna").Refused("MissingRouteProof"),
            Row(Situations.BurnRoundTheSun, Loop, "kerbin-duna-burn-round-the-sun").Gap(S5Laps, Wait(6.06e7)),
            Row(Situations.BurnRoundTheSun, Route, "kerbin-duna-burn-round-the-sun").Refused("MissingRouteProof"),
            Row(Situations.BurnRoundTheSun, Loop, "kerbin-jool-burn-round-the-sun").Gap(S5Laps, Wait(4.46e7)),
            Row(Situations.BurnRoundTheSun, Route, "kerbin-jool-burn-round-the-sun").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-sun-orbit").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-sun-orbit").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "sun-orbit-duna-orbit-jool").Meets(),
            Row(Situations.FitsNoRule, Route, "sun-orbit-duna-orbit-jool").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "sun-orbit-duna-orbit-sun-orbit").Meets(),
            Row(Situations.FitsNoRule, Route, "sun-orbit-duna-orbit-sun-orbit").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "sun-orbit-duna").Meets(),
            Row(Situations.FitsNoRule, Route, "sun-orbit-duna").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-past-eve-moho").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-past-eve-moho").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-past-eve-duna-airbrake-ike").Gap(S6, EdgeJump(0.114)),
            Row(Situations.FitsNoRule, Route, "kerbin-past-eve-duna-airbrake-ike").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-past-tylo-laythe").Gap(S6, EdgeJump(1.15)).Gap(S5Waits, EdgeWait(1.62e5)).Gap(ArrivalTurn, Seen(10)),
            Row(Situations.FitsNoRule, Route, "kerbin-past-tylo-laythe").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-duna-and-back").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-duna-and-back").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-duna-orbit-and-back").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-duna-orbit-and-back").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-duna-long-stay-and-back").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-duna-long-stay-and-back").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-ike-ground-and-back").Gap(S6, EdgeJump(0.363)),
            Row(Situations.FitsNoRule, Route, "kerbin-ike-ground-and-back").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-vall-ground-and-back").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-vall-ground-and-back").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-eve-orbit-duna-orbit-and-back").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-eve-orbit-duna-orbit-and-back").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-vall-orbit-and-back").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-vall-orbit-and-back").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-duna-orbit-sun-orbit").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-duna-orbit-sun-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-past-duna-jool").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-past-duna-jool").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-past-duna-dres").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-past-duna-dres").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-eve-orbit-duna-ground-and-back").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-eve-orbit-duna-ground-and-back").Refused("MissingRouteProof"),
            Row(Situations.LongWait, Loop, "kerbin-station-ground-station").Gap(GoneAtDock, Parts(41300), Seen(20)),
            Row(Situations.LongWait, Loop, "kerbin-orbit-long-wait-station").Gap(S2, Dock(246)).Gap(S5Laps, Wait(94000)).Gap(GoneAtDock, Parts(680), Seen(10)),
            Row(Situations.LongWait, Route, "kerbin-orbit-long-wait-station").Gap(S5Laps, Wait(78300)),
            Row(Situations.LongWait, Loop, "kerbin-station-long-stay").Gap(S2, Dock(2.34e6), Jump(2.56e6)).Gap(S5Stay, Wait(2.16e5)),
            Row(Situations.LongWait, Route, "kerbin-station-long-stay").Gap(S5Stay, Wait(5360)),
            Row(Situations.LongWait, Loop, "mun-long-stay-and-back").Gap(S5Laps, Wait(4.35e5)),
            Row(Situations.LongWait, Route, "mun-long-stay-and-back").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-minmus-orbit").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-minmus-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-minmus-landing").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-minmus-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-ground-minmus-station").Gap(GoneAtDock, Parts(660), Seen(10)),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-ground-minmus-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "minmus-ground-kerbin-orbit").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "minmus-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "minmus-refinery-run-and-back").Gap(S5Moon, Dock(1.43e6), EdgeJump(41.3), Seen(2), Jump(1.6e6)),
            Row(Situations.PlanetToTiltedMoon, Route, "minmus-refinery-run-and-back").Gap(S5Moon, Dock(1.6e6), EdgeJump(40.9), Jump(1.5e6)),
            Row(Situations.PlanetToTiltedMoon, Loop, "eve-gilly").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "eve-gilly").Refused("MissingRouteProof"),
        };

        internal static IEnumerable<MatrixRow> AllRows => Rows.Concat(ExampleRows);

        public static IEnumerable<object[]> Keys => AllRows.Select(r => new object[] { r.Key });

        public ForgedMatrixTests(ITestOutputHelper output) : base(output) { }

        [Theory]
        [MemberData(nameof(Keys))]
        public void AFlight_BreaksOnlyTheRulesItsRowNames(string key) => Check(AllRows.Single(r => r.Key == key));

        // A loop never shows its ship again after a dock, so its rows cannot say where a later landing is. This one shows it: the
        // laps added in the parking orbit to meet the station (4, 2, 0, 4 and 2 of them) turn the landing with them, and the
        // launch does not wait for a landing it hides. As a route, which shows it, the same flight comes down on its place.
        // Its jump, at the undock, comes from showing the docked pair where it was recorded and not beside the live station.
        private static readonly MatrixRow AfterTheDock = new MatrixRow
        {
            Situation = Situations.GroundToStation, Mode = Loop, Name = "kerbin-ground-orbit-station-landing, shown after the dock",
            Load = w =>
            {
                LoopFlight f = ForgedFlights.Play(w, "kerbin-ground-orbit-station-landing", false);
                for (LoopStationApproachPlan p = f.Unit.StationApproach; p != null; p = p.Next)
                    p.HiddenAfterDockMembers = new int[0];
                return f;
            },
        }.Gap(S2, Dock(81.5), Parts(17.8)).Gap(GoneAtDock, Ground(1.08e6), Jump(38600));

        [Fact]
        public void ALandingHiddenAfterTheDock_IsNotWaitedFor() => Check(AfterTheDock);

        // catches: a forged flight that no row holds to the rules, or one held under a section it was not made for, a route the
        // rules want that the product does not offer, and one it offers of a flight that delivers nothing.
        [Fact]
        public void EveryForgedFlight_HasARowAsALoopAndAsARoute() => CheckCovers(ForgedFlights.All, AllRows.ToList());

        // catches: a gap whose owner was closed or never written down.
        [Fact]
        public void EveryGap_NamesAnOpenTodoOrAStepOfThePlan() => CheckOwners(AllRows);
    }
}
