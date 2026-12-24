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
            Row(Situations.LongWait, Loop, "kerbin-ground-base").Gap(BaseNotTimed, Seen(2), Jump(8.72e5)).Gap(BaseStay, Wait(600)),
            Row(Situations.LongWait, Route, "kerbin-ground-base").Gap(BaseNotTimed, Jump(98400)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-ground-mun-base").Gap(BaseNotTimed, Seen(5), Jump(1.36e6)).Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-ground-mun-base").Gap(BaseNotTimed, EdgeJump(4.74), Jump(1.36e6)),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-ground-minmus-base").Gap(BaseNotTimed, EdgeJump(23.7), Jump(1.3e6)).Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-ground-minmus-base").Gap(BaseNotTimed, EdgeJump(20.2), Jump(4.23e5)),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-ground-duna-base").Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-ground-duna-base").Gap(BaseNoLanding, EdgeJump(1), EdgeWait(40900), Seen(5)),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-direct-base").Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-direct-base").Gap(BaseNoLanding, EdgeJump(1), EdgeWait(40900)),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-ground-moho-base").Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-ground-moho-base").Gap(BaseNoLanding, EdgeJump(1), EdgeWait(1.14e6), Seen(5)),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-moho-direct-base").Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-moho-direct-base").Gap(BaseNoLanding, EdgeJump(1), EdgeWait(1.14e6), Seen(5)),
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
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-ground-orbit-mun-station").Gap(LeavesB, Jump(1420)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-ground-orbit-mun-station").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-duna-orbit-ike-station").Gap(S5Real, Dock(2.45e5), Jump(3e5))
                .Gap(ArrivalTurn, EdgeJump(5.24), Seen(5)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-duna-orbit-ike-station").Gap(S5Real, Dock(2.45e5), Jump(2.98e5))
                .Gap(ArrivalTurn, EdgeJump(5.24), Seen(5)),
            Row(Situations.FitsNoRule, Loop, "kerbin-ground-sun-station").Gap(S6, Dock(3.11e10), EdgeJump(310), Jump(3.25e10)),
            Row(Situations.FitsNoRule, Route, "kerbin-ground-sun-station").Gap(S6, Dock(3.25e10), EdgeJump(310), Jump(3.22e10)),
            Row(Situations.OrbitToLanding, Loop, "kerbin-station-landing").Meets(),
            Row(Situations.OrbitToLanding, Route, "kerbin-station-landing").Refused("UndockedStartOrigin"),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-station-mun-base").Gap(BaseNotTimed, EdgeJump(6.44), Jump(1.49e6))
                .Gap(S5Moon, EdgeJump(6.44), Jump(1.49e6)).Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-station-mun-base").Gap(BaseNotTimed, EdgeJump(5.72), Jump(1.5e6))
                .Gap(S5Moon, EdgeJump(5.72), Jump(1.5e6)),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-station-minmus-station").Gap(S5Moon, Dock(1.58e5), EdgeJump(23.4), Jump(1.11e6)),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-station-minmus-station").Gap(S5Moon, EdgeJump(0.998), Jump(1.26e6)),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-station-minmus-base").Gap(BaseNotTimed, EdgeJump(23.4), Jump(1.24e6))
                .Gap(S5Moon, EdgeJump(23.4), Jump(1.24e6)).Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-station-minmus-base").Gap(BaseNotTimed, EdgeJump(19.9), Jump(1.48e6))
                .Gap(S5Moon, EdgeJump(19.9), Jump(1.48e6)),
            Row(Situations.StationToPlanet, Loop, "kerbin-station-duna-base").Gap(S5Real, EdgeJump(1), Jump(1.46e6)).Gap(BaseStay, Wait(600)),
            Row(Situations.StationToPlanet, Route, "kerbin-station-duna-base").Gap(S5Real, EdgeJump(1), Jump(1.46e6)).Gap(BaseNoLanding, EdgeWait(11400)),
            Row(Situations.LongWait, Loop, "mun-base-mun-station").Gap(LeavesB, Jump(2780)),
            Row(Situations.StationToStation, Route, "mun-base-mun-station").Meets(),
            Row(Situations.StationToStation, Loop, "mun-station-mun-base").Gap(LoopStations, Jump(2.91e5)).Gap(BaseNotTimed, Jump(2.91e5)).Gap(BaseStay, Wait(600)),
            Row(Situations.StationToStation, Route, "mun-station-mun-base").Gap(BaseNotTimed, Jump(3.92e5)),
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
            Row(Situations.MoonToMoon, Route, "mun-station-minmus-station").Gap(S7, EdgeJump(0.931), Rare(430), Jump(4.31e5)),
            Row(Situations.PlanetToTiltedMoon, Loop, "minmus-base-kerbin-station").Gap(S5Moon, Dock(1.45e6), EdgeJump(27.8), Jump(1.48e6)),
            Row(Situations.PlanetToTiltedMoon, Route, "minmus-base-kerbin-station").Gap(S5Moon, Dock(1.49e6), EdgeJump(40.6), Jump(1.5e6)),
            Row(Situations.MoonToPlanet, Loop, "minmus-station-duna-station").Gap(S5Real, EdgeJump(1), Seen(15), Jump(7.6e5)),
            Row(Situations.MoonToPlanet, Route, "minmus-station-duna-station").Gap(S5Real, EdgeJump(1), Seen(20), Jump(1.6e5)),
            Row(Situations.MoonToMoon, Loop, "laythe-base-vall-station").Gap(S7, EdgeJump(1), Seen(15), Jump(5.98e5)),
            Row(Situations.MoonToMoon, Route, "laythe-base-vall-station").Gap(S7, EdgeJump(0.101)),
            Row(Situations.StationToPlanet, Loop, "moho-base-kerbin-station").Gap(S5Real, EdgeJump(1), Seen(15), Jump(1.43e6)),
            Row(Situations.StationToPlanet, Route, "moho-base-kerbin-station").Gap(S5Real, EdgeJump(1), Seen(20)),
            Row(Situations.MoonToMoon, Loop, "minmus-station-mun-base").Gap(S7, EdgeJump(1), EdgeWait(1.29e5), Jump(1.59e5)).Gap(BaseStay, Wait(600)),
            Row(Situations.MoonToMoon, Route, "minmus-station-mun-base").Gap(S7, EdgeJump(1), EdgeWait(1.29e5), Jump(1.59e5)),
            Row(Situations.MoonToPlanet, Loop, "minmus-station-bop-station").Gap(S5MoonToMoon, Dock(1.73e5), EdgeJump(1), Jump(1.58e5)),
            Row(Situations.MoonToPlanet, Route, "minmus-station-bop-station").Gap(S5MoonToMoon, Dock(1.73e5), EdgeJump(1), Jump(1.58e5)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-ground-station-mun-station").Gap(LoopStations, Dock(1.48e6), Jump(1.5e6)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-ground-station-mun-station").Gap(S5Moon, EdgeJump(0.969))
                .Gap(SecondStation, Dock(4.4e5), Jump(43200)).Gap(S5Stay, Wait(1730)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-ground-mun-station-base").Gap(BaseNotTimed, Dock(4.36e5), EdgeJump(6.88), Jump(1.37e6))
                .Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-ground-mun-station-base").Gap(S5Moon, Jump(3070)).Gap(S5Stay, Wait(600)),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-ground-minmus-station-base").Gap(BaseNotTimed, Dock(1.56e5), EdgeJump(24), Jump(1.36e6))
                .Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-ground-minmus-station-base").Gap(S5Moon, EdgeJump(0.402), Jump(6.15e5)).Gap(S5Stay, Wait(600)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-ground-station-mun-station-base").Gap(LoopStations, Dock(1.48e6), Jump(1.46e6))
                .Gap(BaseNotTimed, Dock(1.48e6), Jump(1.46e6)).Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-ground-station-mun-station-base").Gap(S5Moon, EdgeJump(0.482))
                .Gap(SecondStation, Dock(4.4e5), Jump(4.4e5)).Gap(S5Stay, Wait(1730)),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-ground-duna-station-base").Gap(S5Real, EdgeJump(1), Seen(15), Jump(7.59e5))
                .Gap(S5Waits, EdgeWait(40900)).Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-ground-duna-station-base").Gap(S5Real, EdgeJump(1), Seen(15), Jump(7.59e5))
                .Gap(S5Waits, EdgeWait(40900)).Gap(S5Stay, Wait(600)),
            Row(Situations.StationToPlanet, Loop, "kerbin-ground-station-duna-station-base").Gap(S5Real, Dock(1.46e6), EdgeJump(1), Seen(15), Jump(1.46e6))
                .Gap(S5Waits, EdgeWait(11400)).Gap(S5Stay, Wait(5.02e6)),
            Row(Situations.StationToPlanet, Route, "kerbin-ground-station-duna-station-base").Gap(S5Real, Dock(1.46e6), EdgeJump(1), Seen(15), Jump(1.46e6))
                .Gap(S5Waits, EdgeWait(11400)).Gap(S5Stay, Wait(5.02e6)),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-ground-station-duna-station-ike-base")
                .Gap(S5Real, Dock(1.46e6), EdgeJump(1), Seen(15), Jump(1.46e6)).Gap(S5Waits, EdgeWait(11400)).Gap(S5Stay, Wait(5.02e6)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-ground-station-duna-station-ike-base")
                .Gap(S5Real, Dock(1.46e6), EdgeJump(1), Seen(15), Jump(1.46e6)).Gap(S5Waits, EdgeWait(11400)).Gap(S5Stay, Wait(5.02e6)),
            Row(Situations.BurnRoundTheSun, Loop, "kerbin-ground-jool-station-eeloo-station").Gap(S6, Dock(4.65e5), EdgeJump(56), Rare(52.6), Jump(1.8e7))
                .Gap(S5Real, Seen(15)).Gap(S5Stay, Wait(3.23e8)),
            Row(Situations.BurnRoundTheSun, Route, "kerbin-ground-jool-station-eeloo-station").Gap(S6, Dock(4.65e5), EdgeJump(56), Rare(52.6), Jump(1.8e7))
                .Gap(S5Real, Seen(15)).Gap(S5Stay, Wait(3.23e8)),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-ground-laythe-vall-tylo-stations").Gap(ArrivalTurn, EdgeJump(1), Seen(5))
                .Gap(S5Real, Dock(1.3e6), Jump(1.3e6)).Gap(S5Waits, EdgeWait(1.62e5)).Gap(S5Stay, Wait(79500)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-ground-laythe-vall-tylo-stations").Gap(ArrivalTurn, EdgeJump(1.16), Seen(5))
                .Gap(S5Real, Dock(1.3e6), Jump(1.01e6)).Gap(S5Waits, EdgeWait(1.62e5)).Gap(S5Stay, Wait(79500)),
            Row(Situations.PlanetToTiltedMoon, Loop, "minmus-base-kerbin-station-and-back").Gap(S5Moon, Dock(1.44e6), EdgeJump(41.6), Jump(1.4e6))
                .Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToTiltedMoon, Route, "minmus-base-kerbin-station-and-back").Gap(S5Moon, Dock(1.49e6), EdgeJump(41.3), Jump(1.49e6))
                .Gap(S5Stay, Wait(1400)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-mun-base-and-back").Gap(BaseNotTimed, EdgeJump(9.88), Seen(5), Jump(1.34e6))
                .Gap(BaseStay, Wait(3400)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-base-and-back").Gap(BaseNotTimed, EdgeJump(5.68), Jump(1.08e6)),
            Row(Situations.FitsNoRule, Loop, "kerbin-duna-base-and-back").Gap(S6, EdgeJump(853), Jump(1.38e6)).Gap(S5Waits, EdgeWait(58000))
                .Gap(BaseStay, Wait(1.34e7)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-base-and-back").Gap(BaseNoLanding, EdgeJump(1), EdgeWait(64800)),
            Row(Situations.StationToPlanet, Loop, "kerbin-duna-station-ike-base-duna-station").Gap(S5Real, Dock(7.59e5), EdgeJump(1), Seen(15), Jump(1.46e6))
                .Gap(S5Waits, EdgeWait(11400)).Gap(S5Stay, Wait(3330)),
            Row(Situations.StationToPlanet, Route, "kerbin-duna-station-ike-base-duna-station").Gap(S5Real, Dock(7.59e5), EdgeJump(1), Seen(15), Jump(1.46e6))
                .Gap(S5Waits, EdgeWait(11400)).Gap(S5Stay, Wait(3330)),
            Row(Situations.FitsNoRule, Loop, "kerbin-past-tylo-jool-station").Gap(S6, EdgeJump(12.5), Seen(20), Jump(1.79e7)),
            Row(Situations.FitsNoRule, Route, "kerbin-past-tylo-jool-station").Gap(S6, EdgeJump(12.5), Seen(25)),
            Row(Situations.FitsNoRule, Loop, "kerbin-past-eve-duna-station").Gap(S6, Dock(7.24e5), EdgeJump(262), Jump(1.33e6)),
            Row(Situations.FitsNoRule, Route, "kerbin-past-eve-duna-station").Gap(S6, Dock(7.11e5), EdgeJump(647), Jump(1.36e6)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-mun-lander-mother-ship-and-back").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-lander-mother-ship-and-back").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-lander-mother-ship").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-lander-mother-ship").Refused("MissingRouteProof"),
        };
    }
}
