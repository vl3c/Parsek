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

        // A step 2 jump of a loop that ends at its dock: the clock skips the seconds that launch is late, and the ship, held on the
        // live station's port from the dock on, closes in one step what is left of its way there.
        private static readonly MatrixRow[] Rows =
        {
            Row(Situations.GroundToOrbit, Loop, "kerbin-orbit").Meets(),
            Row(Situations.GroundToOrbit, Route, "kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.GroundToOrbit, Loop, "kerbin-orbit-polar").Meets(),
            Row(Situations.GroundToOrbit, Route, "kerbin-orbit-polar").Refused("MissingRouteProof"),
            Row(Situations.GroundToOrbit, Loop, "mun-ground-orbit").Meets(),
            Row(Situations.GroundToOrbit, Route, "mun-ground-orbit").Refused("MissingRouteProof"),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-station").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-ground-station").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-orbit-station").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-ground-orbit-station").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-station-tilted").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-ground-station-tilted").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-station-polar").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-ground-station-polar").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-station-stretched").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-ground-station-stretched").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-synchronous-station").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-ground-synchronous-station").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-station-100-500").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-ground-station-100-500").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-orbit-station-landing").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-ground-orbit-station-landing").Meets(),
            Row(Situations.GroundToStation, Loop, "mun-ground-station").Meets(),
            Row(Situations.GroundToStation, Route, "mun-ground-station").Refused("UndockedStartOrigin"),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-two-stations").Gap(S5Stay, Wait(13700)),
            Row(Situations.GroundToStation, Route, "kerbin-ground-two-stations").Gap(S5Stay, Wait(7120)),
            Row(Situations.GroundToStation, Route, "kerbin-station-ground-station").Meets(),
            Row(Situations.StationToStation, Loop, "kerbin-two-stations").Meets(),
            Row(Situations.StationToStation, Route, "kerbin-two-stations").Meets(),
            Row(Situations.StationToStation, Loop, "kerbin-two-stations-down").Meets(),
            Row(Situations.StationToStation, Route, "kerbin-two-stations-down").Meets(),
            Row(Situations.StationToStation, Loop, "kerbin-two-stations-tilted").Meets(),
            Row(Situations.StationToStation, Route, "kerbin-two-stations-tilted").Meets(),
            Row(Situations.StationToStation, Loop, "mun-two-stations").Meets(),
            Row(Situations.StationToStation, Route, "mun-two-stations").Meets(),
            Row(Situations.StationToStation, Loop, "mun-low-two-stations").Meets(),
            Row(Situations.StationToStation, Route, "mun-low-two-stations").Meets(),
            Row(Situations.NextStation, Loop, "kerbin-three-stations"),
            Row(Situations.NextStation, Route, "kerbin-three-stations").Gap(S5Stay, Wait(1900)),
            Row(Situations.NextStation, Loop, "kerbin-station-and-back").Meets(),
            Row(Situations.NextStation, Route, "kerbin-station-and-back").Gap(S5Stay, Wait(600)),
            Row(Situations.OrbitToLanding, Loop, "kerbin-orbit-landing").Meets(),
            Row(Situations.OrbitToLanding, Route, "kerbin-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.OrbitToLanding, Loop, "kerbin-tilted-orbit-landing").Meets(),
            Row(Situations.OrbitToLanding, Route, "kerbin-tilted-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.OrbitToLanding, Loop, "mun-orbit-landing").Meets(),
            Row(Situations.OrbitToLanding, Route, "mun-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.OrbitToLanding, Loop, "mun-station-landing").Meets(),
            Row(Situations.OrbitToLanding, Route, "mun-station-landing").Refused("UndockedStartOrigin"),
            Row(Situations.OrbitToLanding, Loop, "mun-ground-to-ground").Meets(),
            Row(Situations.OrbitToLanding, Route, "mun-ground-to-ground").Refused("MissingRouteProof"),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-mun-orbit").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-mun-landing").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-mun-direct-landing").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-ground-mun-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-ground-mun-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-oval-orbit-mun-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-oval-orbit-mun-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-tilted-orbit-mun-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-tilted-orbit-mun-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-mun-station-landing").Gap(BaseStay, Wait(3400)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-station-landing").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "mun-station-kerbin-landing").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "mun-station-kerbin-landing").Refused("UndockedStartOrigin"),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-station-mun-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-station-mun-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-station-low-mun-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-station-low-mun-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-station-mun-ground-mun-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-station-mun-ground-mun-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-station-mun-ground-kerbin-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-station-mun-ground-kerbin-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "mun-station-mun-ground-kerbin-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "mun-station-mun-ground-kerbin-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-station-mun-ground-and-back").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-station-mun-ground-and-back").Refused("MidRecordingStartTrimUnsupported"),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-station-mun-orbit-and-back").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-station-mun-orbit-and-back").Refused("MidRecordingStartTrimUnsupported"),
            Row(Situations.PlanetToOwnMoon, Loop, "mun-ground-kerbin-orbit").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "mun-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToOwnMoon, Loop, "mun-station-kerbin-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "mun-station-kerbin-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-mun-and-back").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-and-back").Refused("MissingRouteProof"),
            Row(Situations.PlanetToOwnMoon, Loop, "duna-ike").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "duna-ike").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "mun-ground-minmus-orbit").Meets(),
            Row(Situations.MoonToMoon, Route, "mun-ground-minmus-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "minmus-station-mun-station").Meets(),
            Row(Situations.MoonToMoon, Route, "minmus-station-mun-station").Meets(),
            Row(Situations.MoonToMoon, Loop, "laythe-vall-tylo").Meets(),
            Row(Situations.MoonToMoon, Route, "laythe-vall-tylo").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "tylo-pol").Meets(),
            Row(Situations.MoonToMoon, Route, "tylo-pol").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "mun-minmus-stations-and-home").Meets()
                .Gap(S5Stay, Wait(45000)),
            Row(Situations.MoonToMoon, Route, "mun-minmus-stations-and-home").Gap(S5Stay, Wait(45000)),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-probe-duna-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-probe-duna-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-probe-duna-probe").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-probe-duna-probe").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-probe-duna-station").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-probe-duna-station").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-tilted-orbit-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-tilted-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-tilted-station-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-tilted-station-landing").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-tilted-station-base").Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-tilted-station-base").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-direct-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-ground-duna-station").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-ground-duna-station").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-ground-jool-station").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-ground-jool-station").Meets(),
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
            Row(Situations.PlanetToPlanet, Loop, "duna-ground-kerbin-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "duna-ground-kerbin-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "moho-ground-kerbin-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "moho-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "moho-eeloo-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "moho-eeloo-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "eeloo-ground-kerbin-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "eeloo-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-airbrake-station").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-airbrake-station").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-duna-station-ike-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-station-ike-landing").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-two-duna-stations").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-duna-station-ike-station").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-duna-station-ike-station").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-two-duna-stations").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-airbrake-station-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-airbrake-station-landing").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-station-duna-station").Meets(),
            Row(Situations.StationToPlanet, Route, "kerbin-station-duna-station").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-station-jool-station").Meets(),
            Row(Situations.StationToPlanet, Route, "kerbin-station-jool-station").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-station-duna-direct-landing").Meets(),
            Row(Situations.StationToPlanet, Route, "kerbin-station-duna-direct-landing").Refused("UndockedStartOrigin"),
            Row(Situations.StationToPlanet, Loop, "kerbin-ground-station-duna-station").Meets(),
            Row(Situations.StationToPlanet, Route, "kerbin-ground-station-duna-station").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-ground-station-jool-station").Meets(),
            Row(Situations.StationToPlanet, Route, "kerbin-ground-station-jool-station").Meets(),
            Row(Situations.MoonToPlanet, Loop, "mun-ground-duna-orbit").Meets(),
            Row(Situations.MoonToPlanet, Route, "mun-ground-duna-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "minmus-ground-duna-orbit").Meets(),
            Row(Situations.MoonToPlanet, Route, "minmus-ground-duna-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "mun-station-duna-station").Meets(),
            Row(Situations.MoonToPlanet, Route, "mun-station-duna-station").Meets(),
            Row(Situations.MoonToPlanet, Loop, "mun-ground-duna-landing").Meets(),
            Row(Situations.MoonToPlanet, Route, "mun-ground-duna-landing").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "minmus-orbit-duna-landing").Meets(),
            Row(Situations.MoonToPlanet, Route, "minmus-orbit-duna-landing").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "mun-ground-duna-station").Meets(),
            Row(Situations.MoonToPlanet, Route, "mun-ground-duna-station").Refused("UndockedStartOrigin"),
            Row(Situations.MoonToPlanet, Loop, "mun-orbit-duna-station-landing").Meets(),
            Row(Situations.MoonToPlanet, Route, "mun-orbit-duna-station-landing").Refused("UndockedStartOrigin"),
            Row(Situations.MoonToPlanet, Loop, "mun-ground-ike-orbit").Meets(),
            Row(Situations.MoonToPlanet, Route, "mun-ground-ike-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "mun-orbit-laythe-vall").Gap(ArrivalTurn, EdgeJump(1.01)).Gap(S5Waits, EdgeWait(1e5)),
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
            Row(Situations.MoonToPlanet, Loop, "mun-station-ike-station").Meets(),
            Row(Situations.MoonToPlanet, Route, "mun-station-ike-station").Meets(),
            Row(Situations.MoonToPlanet, Loop, "ike-ground-gilly-orbit").Gap(S5Waits, EdgeWait(3.77e5)),
            Row(Situations.MoonToPlanet, Route, "ike-ground-gilly-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "bop-orbit-ike-landing").Meets(),
            Row(Situations.MoonToPlanet, Route, "bop-orbit-ike-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-ike-orbit").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-ike-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-ground-ike-station").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-ground-ike-station").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-duna-orbit-ike").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-duna-orbit-ike").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-tylo-direct-landing").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-tylo-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-gilly-direct-landing").Gap(ArrivalTurn, EdgeWait(3.61e5)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-gilly-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PastAMoon, Loop, "kerbin-past-mun-duna").Meets(),
            Row(Situations.PastAMoon, Loop, "kerbin-tilted-past-mun-duna").Meets(),
            Row(Situations.PastAMoon, Route, "kerbin-tilted-past-mun-duna").Refused("MissingRouteProof"),
            Row(Situations.PastAMoon, Loop, "kerbin-climb-past-mun-duna").Meets(),
            Row(Situations.PastAMoon, Route, "kerbin-climb-past-mun-duna").Refused("MissingRouteProof"),
            Row(Situations.PastAMoon, Route, "kerbin-past-mun-duna").Refused("MissingRouteProof"),
            Row(Situations.BurnRoundTheSun, Loop, "kerbin-duna-burn-round-the-sun").Meets(),
            Row(Situations.BurnRoundTheSun, Route, "kerbin-duna-burn-round-the-sun").Refused("MissingRouteProof"),
            Row(Situations.BurnRoundTheSun, Loop, "kerbin-jool-burn-round-the-sun").Meets(),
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
            Row(Situations.FitsNoRule, Loop, "kerbin-past-eve-burn-moho").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-past-eve-burn-moho").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-past-eve-burn-duna").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-past-eve-burn-duna").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-past-eve-duna-airbrake-ike").Gap(S6, EdgeJump(0.114)),
            Row(Situations.FitsNoRule, Route, "kerbin-past-eve-duna-airbrake-ike").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-past-tylo-laythe").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-past-tylo-laythe").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-duna-and-back").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-duna-and-back").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-duna-orbit-and-back").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-duna-orbit-and-back").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-duna-station-and-back").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-station-and-back").Meets(),
            Row(Situations.FitsNoRule, Loop, "kerbin-duna-long-stay-and-back").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-duna-long-stay-and-back").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-ike-ground-and-back").Meets(),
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
            Row(Situations.PlanetToPlanet, Loop, "kerbin-past-ike-duna-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-past-ike-duna-landing").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-past-ike-duna-ground-and-back").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-past-ike-duna-ground-and-back").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-past-ike-duna-base").Gap(S5Stay, Wait(600)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-past-ike-duna-base").Meets(),
            Row(Situations.LongWait, Loop, "kerbin-past-ike-two-duna-bases").Gap(S5Stay, Wait(1.6e7)),
            Row(Situations.LongWait, Route, "kerbin-past-ike-two-duna-bases").Gap(S5Stay, Wait(1.6e7)),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-duna-laps-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-duna-laps-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-past-ike-duna-laps-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-past-ike-duna-laps-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-past-ike-duna-laps-base").Gap(S5Stay, Wait(600)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-past-ike-duna-laps-base").Meets(),
            Row(Situations.FitsNoRule, Loop, "duna-past-mun-kerbin-laps-landing").Meets(),
            Row(Situations.FitsNoRule, Route, "duna-past-mun-kerbin-laps-landing").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "duna-past-mun-kerbin-landing").Meets(),
            Row(Situations.FitsNoRule, Route, "duna-past-mun-kerbin-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "duna-past-minmus-kerbin-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "duna-past-minmus-kerbin-landing").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "duna-past-minmus-mun-kerbin-landing").Gap(S6, EdgeJump(37.1)),
            Row(Situations.FitsNoRule, Route, "duna-past-minmus-mun-kerbin-landing").Refused("MissingRouteProof"),
            Row(Situations.PastAMoon, Loop, "duna-orbit-past-ike-kerbin-landing").Gap(S6, EdgeJump(0.134)),
            Row(Situations.PastAMoon, Route, "duna-orbit-past-ike-kerbin-landing").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-eve-orbit-duna-ground-and-back").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-eve-orbit-duna-ground-and-back").Refused("MissingRouteProof"),
            Row(Situations.LongWait, Loop, "kerbin-station-ground-station").Meets(),
            Row(Situations.LongWait, Loop, "kerbin-orbit-long-wait-station").Gap(S5Laps, Wait(78400)),
            Row(Situations.LongWait, Route, "kerbin-orbit-long-wait-station").Gap(S5Laps, Wait(78300)),
            Row(Situations.LongWait, Loop, "kerbin-station-long-stay"),
            Row(Situations.LongWait, Route, "kerbin-station-long-stay").Gap(S5Stay, Wait(5360)),
            Row(Situations.LongWait, Loop, "mun-long-stay-and-back").Gap(S5Laps, Wait(4.35e5)),
            Row(Situations.LongWait, Route, "mun-long-stay-and-back").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-minmus-orbit").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-minmus-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-minmus-landing").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-minmus-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-station-minmus-ground-and-back").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-station-minmus-ground-and-back").Refused("MidRecordingStartTrimUnsupported"),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-ground-minmus-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-ground-minmus-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-oval-orbit-minmus-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-oval-orbit-minmus-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "minmus-ground-kerbin-orbit").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "minmus-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "minmus-refinery-run-and-back").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "minmus-refinery-run-and-back").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "eve-gilly").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "eve-gilly").Refused("MissingRouteProof"),
        };

        internal static IEnumerable<MatrixRow> AllRows => Rows.Concat(ExampleRows).Concat(TourRows).Concat(ByWayOfAMoonRows);

        // Five launches of these take 10 to 20 s of play on a slow machine, so each is held to its row in parts, a few launches
        // from each of these times on, in years after the flight. Of the flight past Eve switched on 12 to 20 years later one
        // launch in three takes 23 to 29% longer or shorter on an arc: no path within 20% fits its window.
        private static readonly Dictionary<string, double[]> LongToSearch = new Dictionary<string, double[]>
        {
            ["fits-no-rule loop kerbin-eve-orbit-duna-orbit-and-back"] = new[] { 0.0, 25.0, 50.0 },
            ["burn-round-the-sun loop kerbin-ground-jool-station-eeloo-station"] = new[] { 0.0, 68.0 },
            ["burn-round-the-sun route kerbin-ground-jool-station-eeloo-station"] = new[] { 0.0, 100.0 },
        };

        // Nineteen ships, each asked for its launches from the slow ground of Moho: the recorded ship and the further ones are held
        // to the row apart.
        private const string ManyShips = "planet-to-planet loop moho-eeloo-landing";

        // Five launches of these take 8 to 10 s and up to 23 s on a slow machine: the first three and the last three are held to the
        // row apart. Both hold the middle one, so the time between two launches is looked at for every pair.
        private static readonly string[] ThreeAtATime =
        {
            "fits-no-rule loop kerbin-eve-orbit-duna-ground-and-back", "fits-no-rule loop kerbin-past-eve-burn-duna",
            "fits-no-rule loop kerbin-past-eve-burn-moho", "moon-to-planet loop minmus-station-bop-station",
        };

        private static bool LeavesOut(MatrixRow row, RowCheck check)
            => check == RowCheck.Rules && (LongToSearch.ContainsKey(row.Key) || row.Key == ManyShips || ThreeAtATime.Contains(row.Key));

        private static readonly RowChecks Held = new RowChecks(() => AllRows, () => LoopWorld.Stock(), LeavesOut,
            RowCheck.Rules, RowCheck.Drawn, RowCheck.Marker, RowCheck.NoOrbitLeft);

        public static IEnumerable<object[]> Keys => Held.Keys(RowCheck.Rules);
        public static IEnumerable<object[]> DrawnKeys => Held.Keys(RowCheck.Drawn);
        public static IEnumerable<object[]> MarkerKeys => Held.Keys(RowCheck.Marker);
        public static IEnumerable<object[]> Parts => LongToSearch.SelectMany(l => l.Value.Select(years => new object[] { l.Key, years }));

        public static IEnumerable<object[]> Threes => ThreeAtATime.SelectMany(key => new[] { 0, Launches - 3 }.Select(from => new object[] { key, from }));

        public ForgedMatrixTests(ITestOutputHelper output) : base(output) { }

        [Theory]
        [MemberData(nameof(Keys))]
        public void AFlight_BreaksOnlyTheRulesItsRowNames(string key) => Hold(Held, key, RowCheck.Rules);

        [Theory]
        [MemberData(nameof(DrawnKeys))]
        public void EveryShip_IsDrawnUntilTheLaunchIsOver(string key) => Hold(Held, key, RowCheck.Drawn);

        [Theory]
        [MemberData(nameof(MarkerKeys))]
        public void TheMarker_StandsWithTheShip(string key) => Hold(Held, key, RowCheck.Marker);

        [Theory]
        [MemberData(nameof(MarkerKeys))]
        public void AfterAJump_TheMapDrawsNoOrbitTheShipHasLeft(string key) => Hold(Held, key, RowCheck.NoOrbitLeft);

        [Theory]
        [MemberData(nameof(Parts))]
        public void AFlightLongToSearch_BreaksOnlyTheRulesItsRowNames(string key, double switchedOnYearsLater)
        {
            MatrixRow row = AllRows.Single(r => r.Key == key);
            Check(row, w => ForgedFlights.Play(w, row.Name, row.Mode == Route, switchedOnYearsLater), LongToSearch[key].Length > 2 ? 2 : 3);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFlightOfManyShips_BreaksOnlyTheRulesItsRowNames(bool recordedShip)
        {
            MatrixRow row = AllRows.Single(r => r.Key == ManyShips);
            Check(row, row.Load, Launches, recordedShip, !recordedShip);
        }

        [Theory]
        [MemberData(nameof(Threes))]
        public void AFlightOfLongLaunches_BreaksOnlyTheRulesItsRowNames(string key, int from)
        {
            MatrixRow row = AllRows.Single(r => r.Key == key);
            Check(row, row.Load, 3, from: from, rowGoesOn: from == 0);
        }

        // catches: a forged flight that no row holds to the rules, or one held under a section it was not made for, a route the
        // rules want that the product does not offer, and one it offers of a flight that delivers nothing.
        [Fact]
        public void EveryForgedFlight_HasARowAsALoopAndAsARoute() => CheckCovers(ForgedFlights.All, AllRows.ToList());

        // catches: a gap whose owner was closed or never written down.
        [Fact]
        public void EveryGap_NamesAnOpenTodoOrAStepOfThePlan() => CheckOwners(AllRows);
    }
}
