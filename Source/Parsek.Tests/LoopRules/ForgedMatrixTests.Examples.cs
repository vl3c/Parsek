using static Parsek.Tests.LoopRules.MatrixRow;
using static Parsek.Tests.LoopRules.Off;
using static Parsek.Tests.LoopRules.Owner;

namespace Parsek.Tests.LoopRules
{
    // The rows of the flights made for the examples of the supply route simulator (ForgedFlights.Examples.cs), in the order of that file.
    public partial class ForgedMatrixTests
    {
        private static readonly MatrixRow[] ExampleRows =
        {
            Row(Situations.LongWait, Loop, "kerbin-ground-base").Meets(),
            Row(Situations.LongWait, Route, "kerbin-ground-base").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-ground-mun-base").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-ground-mun-base").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-ground-minmus-base").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-ground-minmus-base").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-ground-duna-base").Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-ground-duna-base").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-direct-base").Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-direct-base").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-ground-moho-base").Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-ground-moho-base").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-moho-direct-base").Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-moho-direct-base").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-ground-gilly-base").Gap(ArrivalTurn, EdgeWait(3.61e5)).Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-ground-gilly-base").Gap(ArrivalTurn, EdgeWait(3.61e5)),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-orbit-synchronous-station").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-ground-orbit-synchronous-station").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-orbit-high-station").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-ground-orbit-high-station").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-orbit-stretched-station").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-ground-orbit-stretched-station").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-orbit-tilted-station").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-ground-orbit-tilted-station").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-orbit-stretched-station-landing").Gap(LandingStep, Jump(2290)).Gap(S5Landing, Wait(3930)),
            Row(Situations.GroundToStation, Route, "kerbin-ground-orbit-stretched-station-landing").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-ground-orbit-mun-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-ground-orbit-mun-station").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-duna-orbit-ike-station").Gap(S5Waits, EdgeWait(61800)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-duna-orbit-ike-station").Gap(S5Waits, EdgeWait(61800)),
            Row(Situations.FitsNoRule, Loop, "kerbin-ground-sun-station").Gap(S6, Dock(3.11e10), EdgeJump(310), Jump(3.25e10)),
            Row(Situations.FitsNoRule, Route, "kerbin-ground-sun-station").Gap(S6, Dock(3.25e10), EdgeJump(310), Jump(3.22e10)),
            Row(Situations.OrbitToLanding, Loop, "kerbin-station-landing").Meets(),
            Row(Situations.OrbitToLanding, Route, "kerbin-station-landing").Refused("UndockedStartOrigin"),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-station-mun-base").Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-station-mun-base").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-station-minmus-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-station-minmus-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-station-minmus-base").Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-station-minmus-base").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-station-duna-base").Gap(S5Real, EdgeJump(1), Jump(1.46e6)).Gap(BaseStay, Wait(600)),
            Row(Situations.StationToPlanet, Route, "kerbin-station-duna-base").Gap(S5Real, EdgeJump(1), Jump(1.46e6)),
            Row(Situations.LongWait, Loop, "mun-base-mun-station").Meets(),
            Row(Situations.StationToStation, Route, "mun-base-mun-station").Meets(),
            Row(Situations.StationToStation, Loop, "mun-station-mun-base").Meets(),
            Row(Situations.StationToStation, Route, "mun-station-mun-base").Meets(),
            Row(Situations.StationToStation, Loop, "mun-station-ground-station").Gap(S5Landing, Wait(32700)),
            Row(Situations.StationToStation, Route, "mun-station-ground-station").Gap(S5Landing, Wait(32700)),
            Row(Situations.StationToStation, Loop, "mun-station-ground-station-one-lap").Meets(),
            Row(Situations.StationToStation, Route, "mun-station-ground-station-one-lap").Meets(),
            Row(Situations.StationToStation, Loop, "mun-station-ground-station-straight-up").Meets(),
            Row(Situations.StationToStation, Route, "mun-station-ground-station-straight-up").Meets(),
            Row(Situations.StationToStation, Loop, "mun-high-station-ground-station").Gap(S5Landing, Wait(8670)),
            Row(Situations.StationToStation, Route, "mun-high-station-ground-station").Gap(S5Landing, Wait(8670)),
            Row(Situations.StationToStation, Loop, "minmus-station-ground-station").Gap(S5Landing, Wait(9200)),
            Row(Situations.StationToStation, Route, "minmus-station-ground-station").Gap(S5Landing, Wait(9200)),
            Row(Situations.StationToStation, Loop, "duna-station-ground-station").Gap(S5Landing, Wait(8030)),
            Row(Situations.StationToStation, Route, "duna-station-ground-station").Gap(S5Landing, Wait(8030)),
            Row(Situations.StationToStation, Loop, "mun-station-ground-tilted-station").Meets(),
            Row(Situations.StationToStation, Route, "mun-station-ground-tilted-station").Meets(),
            Row(Situations.MoonToMoon, Loop, "mun-station-minmus-station").Gap(S7, Dock(1.52e5), EdgeJump(26), Jump(4.16e5)),
            Row(Situations.MoonToMoon, Route, "mun-station-minmus-station").Gap(S7, EdgeJump(0.969), Jump(4.3e5)),
            Row(Situations.PlanetToTiltedMoon, Loop, "minmus-base-kerbin-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "minmus-base-kerbin-station").Meets(),
            Row(Situations.MoonToPlanet, Loop, "minmus-station-duna-station").Gap(S5Real, Dock(7.6e5), EdgeJump(1), Seen(15), Jump(7.6e5)),
            Row(Situations.MoonToPlanet, Route, "minmus-station-duna-station").Gap(S5Real, EdgeJump(1), Seen(20), Jump(1.6e5)),
            Row(Situations.MoonToMoon, Loop, "laythe-base-vall-station").Gap(S7, EdgeJump(1.05)),
            Row(Situations.MoonToMoon, Route, "laythe-base-vall-station").Gap(S7, EdgeJump(1.05)),
            Row(Situations.StationToPlanet, Loop, "moho-base-kerbin-station").Gap(S5Real, EdgeJump(1), Seen(15)).Gap(S5Waits, EdgeWait(2100)),
            Row(Situations.StationToPlanet, Route, "moho-base-kerbin-station").Gap(S5Real, EdgeJump(1), Seen(20)).Gap(S5Waits, EdgeWait(2100)),
            Row(Situations.PlanetToTiltedMoon, Loop, "minmus-station-kerbin-base").Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToTiltedMoon, Route, "minmus-station-kerbin-base").Meets(),
            Row(Situations.MoonToMoon, Loop, "minmus-station-mun-base").Gap(S7, EdgeJump(0.557)),
            Row(Situations.MoonToMoon, Route, "minmus-station-mun-base").Gap(S7, EdgeJump(0.557)),
            Row(Situations.MoonToPlanet, Loop, "minmus-station-bop-station").Gap(S5MoonToMoon, EdgeJump(1.58), Jump(1.58e5)).Gap(S5Waits, EdgeWait(34500)),
            Row(Situations.MoonToPlanet, Route, "minmus-station-bop-station").Gap(S5MoonToMoon, EdgeJump(1.58), Jump(1.58e5)).Gap(S5Waits, EdgeWait(34500)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-ground-station-mun-station").Gap(LoopStations, Dock(1.48e6), Jump(1.5e6)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-ground-station-mun-station").Gap(S5Moon, EdgeJump(0.969))
                .Gap(SecondStation, Dock(4.4e5)).Gap(S5Stay, Wait(1730)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-ground-mun-station-base").Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-ground-mun-station-base").Gap(S5Stay, Wait(600)),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-ground-minmus-station-base").Gap(S5Moon, EdgeJump(0.402), Jump(6.15e5)),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-ground-minmus-station-base").Gap(S5Moon, EdgeJump(0.402), Jump(6.15e5)).Gap(S5Stay, Wait(600)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-ground-station-mun-station-base").Gap(LoopStations, Dock(1.48e6), Jump(1.46e6)).Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-ground-station-mun-station-base").Gap(S5Moon, EdgeJump(0.486))
                .Gap(SecondStation, Dock(4.4e5)).Gap(S5Stay, Wait(1740)),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-ground-duna-station-base").Gap(S5Real, Dock(7.59e5), EdgeJump(1), Seen(15), Jump(7.59e5))
                .Gap(S5Waits, EdgeWait(1.14e5)).Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-ground-duna-station-base").Gap(S5Real, Dock(7.59e5), EdgeJump(1), Seen(15), Jump(7.59e5))
                .Gap(S5Waits, EdgeWait(1.14e5)).Gap(S5Stay, Wait(600)),
            Row(Situations.StationToPlanet, Loop, "kerbin-ground-station-duna-station-base").Gap(S5Real, Dock(1.46e6), EdgeJump(1), Seen(15))
                .Gap(S5Waits, EdgeWait(6.03e4)).Gap(S5Stay, Wait(5.02e6)),
            Row(Situations.StationToPlanet, Route, "kerbin-ground-station-duna-station-base").Gap(S5Real, Dock(1.46e6), EdgeJump(1), Seen(15))
                .Gap(S5Waits, EdgeWait(6.03e4)).Gap(S5Stay, Wait(5.02e6)),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-ground-station-duna-station-ike-base")
                .Gap(S5Real, Dock(1.46e6), EdgeJump(1), Seen(15)).Gap(S5Waits, EdgeWait(6.03e4)).Gap(S5Stay, Wait(5.02e6)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-ground-station-duna-station-ike-base")
                .Gap(S5Real, Dock(1.46e6), EdgeJump(1), Seen(15)).Gap(S5Waits, EdgeWait(6.03e4)).Gap(S5Stay, Wait(5.02e6)),
            Row(Situations.BurnRoundTheSun, Loop, "kerbin-ground-jool-station-eeloo-station").Gap(S6, Dock(1.8e7), EdgeJump(56), Rare(52.6))
                .Gap(S5Real, Seen(15)).Gap(S5Stay, Wait(3.23e8)),
            Row(Situations.BurnRoundTheSun, Route, "kerbin-ground-jool-station-eeloo-station").Gap(S6, Dock(1.8e7), EdgeJump(56), Rare(52.6))
                .Gap(S5Real, Seen(15)).Gap(S5Stay, Wait(3.23e8)),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-ground-laythe-vall-tylo-stations").Gap(ArrivalTurn, EdgeJump(1), Seen(5))
                .Gap(S5Real, Dock(1.3e6)).Gap(S5Waits, EdgeWait(2.06e5)).Gap(S5Stay, Wait(79500)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-ground-laythe-vall-tylo-stations").Gap(ArrivalTurn, EdgeJump(1.16), Seen(5))
                .Gap(S5Real, Dock(1.3e6)).Gap(S5Waits, EdgeWait(2.06e5)).Gap(S5Stay, Wait(79500)),
            Row(Situations.PlanetToTiltedMoon, Loop, "minmus-base-kerbin-station-and-back").Gap(S5Moon, Dock(1.44e6), EdgeJump(41.6), Jump(1.4e6))
                .Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToTiltedMoon, Route, "minmus-base-kerbin-station-and-back").Gap(S5Moon, Dock(1.49e6), EdgeJump(41.3), Jump(1.49e6))
                .Gap(S5Stay, Wait(1400)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-station-mun-base-and-back").Gap(BaseStay, Wait(3280)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-station-mun-base-and-back").Gap(BaseStay, Wait(3280)),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-station-minmus-base-and-back").Gap(BaseStay, Wait(1010)),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-station-minmus-base-and-back").Gap(BaseStay, Wait(1010)),
            Row(Situations.NextStation, Loop, "mun-station-mun-base-and-back").Gap(LoopStations, Dock(4.93e5), Jump(4.96e5)).Gap(BaseStay, Wait(600)),
            Row(Situations.NextStation, Route, "mun-station-mun-base-and-back").Gap(BaseStay, Wait(600)),
            Row(Situations.NextStation, Loop, "kerbin-station-kerbin-base-and-back").Gap(LoopStations, Dock(1.48e6), Jump(1.46e6)).Gap(BaseStay, Wait(600)),
            Row(Situations.NextStation, Route, "kerbin-station-kerbin-base-and-back").Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-mun-base-and-back").Gap(BaseStay, Wait(3400)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-base-and-back").Meets(),
            Row(Situations.FitsNoRule, Loop, "kerbin-duna-base-and-back").Gap(S6, EdgeJump(853), Jump(1.38e6)).Gap(S5Waits, EdgeWait(58000)).Gap(BaseStay, Wait(1.35e7)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-base-and-back").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-duna-station-ike-base-duna-station").Gap(S5Real, Dock(7.59e5), EdgeJump(1), Seen(15), Jump(1.46e6))
                .Gap(S5Waits, EdgeWait(6.18e4)).Gap(S5Stay, Wait(3330)),
            Row(Situations.StationToPlanet, Route, "kerbin-duna-station-ike-base-duna-station").Gap(S5Real, Dock(7.59e5), EdgeJump(1), Seen(15), Jump(1.46e6))
                .Gap(S5Waits, EdgeWait(6.18e4)).Gap(S5Stay, Wait(3330)),
            Row(Situations.FitsNoRule, Loop, "kerbin-past-tylo-jool-station").Gap(S6, Dock(1.79e7), EdgeJump(12.5), Seen(20)),
            Row(Situations.FitsNoRule, Route, "kerbin-past-tylo-jool-station").Gap(S6, EdgeJump(12.5), Seen(25)),
            Row(Situations.FitsNoRule, Loop, "kerbin-past-eve-duna-station").Gap(S6, Dock(7.24e5), EdgeJump(262), Jump(1.33e6)),
            Row(Situations.FitsNoRule, Route, "kerbin-past-eve-duna-station").Gap(S6, Dock(7.11e5), EdgeJump(647), Jump(1.36e6)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-mun-lander-mother-ship-and-back").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-lander-mother-ship-and-back").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-lander-mother-ship").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-lander-mother-ship").Refused("MissingRouteProof"),
            // The wait is the orbits the ship flies while the tug is away: they are the tug's trip, and stay.
            Row(Situations.LongWait, Loop, "mun-two-stations-tug").Gap(S5Laps, Wait(41100)),
            Row(Situations.LongWait, Route, "mun-two-stations-tug").Gap(S5Laps, Wait(41100)).Gap(S5Ground, Dock(62.5), Parts(15.6)),
        };
    }
}
