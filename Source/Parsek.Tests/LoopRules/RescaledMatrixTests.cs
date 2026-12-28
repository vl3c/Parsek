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
    /// The rules file held to systems with bigger planets (<see cref="RescaledFlights"/>): stock made 2.5 and 10 times as large by Sigma
    /// Dimensions with the numbers of Rescale, and JNSQ. A choice of the stock flights, a few per section, with those that go wrong
    /// there and not in stock.
    /// </summary>
    [Collection("Sequential")]
    public class RescaledMatrixTests : MatrixTests
    {
        // Goes wrong in a larger system and not in the stock one.
        private const string Larger = "RESCALED-SYSTEMS-SUPPORT";

        private static MatrixRow Row(string situation, string mode, string name) => new MatrixRow
        {
            Situation = situation, Mode = mode, Name = name, Load = w => ForgedFlights.Play(w, RescaledFlights.Make(w, name), mode == Route),
        };

        internal static readonly MatrixRow[] Rows =
        {
            Row(Situations.GroundToOrbit, Loop, "2.5x:kerbin-orbit").Meets(),
            Row(Situations.GroundToStation, Loop, "2.5x:kerbin-ground-station").Meets(),
            Row(Situations.GroundToStation, Route, "2.5x:kerbin-ground-station-tilted").Meets(),
            Row(Situations.StationToStation, Route, "2.5x:kerbin-two-stations").Meets(),
            Row(Situations.OrbitToLanding, Loop, "2.5x:kerbin-tilted-orbit-landing").Gap(Larger, Wait(5.13e4)),
            Row(Situations.PlanetToOwnMoon, Loop, "2.5x:kerbin-mun-landing").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "2.5x:kerbin-ground-minmus-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "2.5x:kerbin-ground-minmus-station-base").Gap(BaseStay, Wait(600)),
            Row(Situations.PlanetToTiltedMoon, Loop, "2.5x:kerbin-ground-minmus-station-base-station-home").Gap(BaseStay, Wait(600)).Gap(Larger, Jump(5.4e3)),
            Row(Situations.PlanetToTiltedMoon, Route, "2.5x:kerbin-station-minmus-station-ground-and-back").Gap(S5Stay, Wait(600)).Gap(Larger, Jump(5.17e3)),
            Row(Situations.MoonToMoon, Route, "2.5x:minmus-station-mun-station").Meets(),
            Row(Situations.MoonToMoon, Loop, "2.5x:laythe-ground-vall-landing").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "2.5x:kerbin-duna-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "2.5x:kerbin-ground-duna-station-base").Gap(S5Stay, Wait(600)),
            Row(Situations.StationToPlanet, Route, "2.5x:kerbin-ground-station-duna-station-base").Gap(S5Stay, Wait(600)),
            Row(Situations.MoonToPlanet, Loop, "2.5x:mun-ground-duna-station").Meets(),
            Row(Situations.MoonToPlanet, Loop, "2.5x:mun-orbit-duna-station-landing").Gap(Larger, Jump(5.19e4)),
            Row(Situations.StationToPlanet, Loop, "2.5x:kerbin-duna-station-ike-base-duna-station").Gap(S5Stay, Wait(4.3e3)),
            Row(Situations.PlanetToFarMoon, Route, "2.5x:kerbin-ground-laythe-tylo-stations").Gap(ArrivalTurn, EdgeJump(1.4)).Gap(S5Stay, Wait(4.43e4)).Gap(Larger, Rare(26.3)),
            Row(Situations.PlanetToFarMoon, Loop, "2.5x:kerbin-jool-laythe-vall-orbits").Meets(),
            Row(Situations.FitsNoRule, Loop, "2.5x:kerbin-past-eve-moho").Meets(),
            Row(Situations.FitsNoRule, Route, "2.5x:kerbin-past-eve-duna-station").Meets(),
            Row(Situations.FitsNoRule, Loop, "2.5x:kerbin-duna-station-and-back").Meets(),

            Row(Situations.GroundToOrbit, Loop, "10x:kerbin-orbit").Meets(),
            Row(Situations.GroundToStation, Route, "10x:kerbin-ground-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "10x:kerbin-mun-landing").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "10x:kerbin-ground-minmus-station-base").Gap(BaseStay, Wait(600)).Gap(Larger, Jump(1.58e4)),
            Row(Situations.PlanetToPlanet, Route, "10x:kerbin-ground-duna-station-base").Gap(S5Stay, Wait(600)).Gap(Larger, Jump(1.66e5)),
            Row(Situations.PlanetToFarMoon, Route, "10x:kerbin-ground-ike-station").Gap(Larger, Seen(15)),
            Row(Situations.PlanetToPlanet, Loop, "10x:kerbin-duna-landing").Meets(),
            Row(Situations.FitsNoRule, Loop, "10x:kerbin-past-eve-moho").Gap(Larger, Rare(20.6)),

            Row(Situations.GroundToOrbit, Loop, "jnsq:kerbin-orbit").Meets(),
            Row(Situations.GroundToStation, Loop, "jnsq:kerbin-ground-station").Meets(),
            Row(Situations.GroundToStation, Route, "jnsq:kerbin-ground-station-tilted").Meets(),
            Row(Situations.StationToStation, Route, "jnsq:kerbin-two-stations").Meets(),
            Row(Situations.OrbitToLanding, Loop, "jnsq:kerbin-tilted-orbit-landing").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "jnsq:kerbin-mun-landing").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "jnsq:kerbin-ground-minmus-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "jnsq:kerbin-ground-minmus-station-base").Gap(BaseStay, Wait(600)).Gap(Larger, Jump(3.24e3)),
            Row(Situations.PlanetToTiltedMoon, Loop, "jnsq:kerbin-ground-minmus-station-base-station-home").Gap(BaseStay, Wait(600)).Gap(Larger, Jump(5.53e3)),
            Row(Situations.PlanetToTiltedMoon, Route, "jnsq:kerbin-station-minmus-station-ground-and-back").Gap(S5Stay, Wait(600)),
            Row(Situations.MoonToMoon, Route, "jnsq:minmus-station-mun-station").Meets(),
            Row(Situations.MoonToMoon, Loop, "jnsq:laythe-ground-vall-landing").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "jnsq:kerbin-duna-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "jnsq:kerbin-ground-duna-station-base").Gap(S5Stay, Wait(600)),
            Row(Situations.StationToPlanet, Route, "jnsq:kerbin-ground-station-duna-station-base").Gap(S5Stay, Wait(600)),
            Row(Situations.MoonToPlanet, Loop, "jnsq:mun-ground-duna-station").Gap(Larger, EdgeWait(953)),
            Row(Situations.MoonToPlanet, Loop, "jnsq:mun-orbit-duna-station-landing").Gap(Larger, EdgeWait(1.4e3)),
            Row(Situations.StationToPlanet, Loop, "jnsq:kerbin-duna-station-ike-base-duna-station").Gap(Larger, Dock(6.27e5)).Gap(Larger, EdgeJump(1)).Gap(Larger, EdgeWait(8.33e5)).Gap(S5Stay, Wait(4.84e3)),
            Row(Situations.PlanetToFarMoon, Route, "jnsq:kerbin-ground-laythe-tylo-stations").Gap(S5Stay, Wait(8.28e4)),
            Row(Situations.PlanetToFarMoon, Loop, "jnsq:kerbin-jool-laythe-vall-orbits").Meets(),
            Row(Situations.FitsNoRule, Loop, "jnsq:kerbin-past-eve-moho").Meets(),
            Row(Situations.FitsNoRule, Route, "jnsq:kerbin-past-eve-duna-station").Meets(),
            Row(Situations.FitsNoRule, Loop, "jnsq:kerbin-duna-station-and-back").Meets(),
            Row(Situations.GroundToStation, Loop, "jnsq:huygen-ground-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "jnsq:edna-dak-landing").Meets(),
            Row(Situations.MoonToMoon, Loop, "jnsq:krel-ground-talos-landing").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "jnsq:nara-enon-landing").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "jnsq:kerbin-edna-landing").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "jnsq:kerbin-lindor-orbit").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "jnsq:kerbin-huygen-landing").Meets(),
            Row(Situations.MoonToMoon, Route, "jnsq:riga-station-huygen-station").Meets(),
        };

        private static readonly Dictionary<string, RowChecks> Held = RescaledFlights.Systems.ToDictionary(s => s, s => new RowChecks(
            () => Rows.Where(r => RescaledFlights.SystemOf(r.Name) == s), () => RescaledFlights.World(s), null,
            RowCheck.Rules, RowCheck.Marker, RowCheck.NoOrbitLeft), StringComparer.Ordinal);

        public static IEnumerable<object[]> Keys => Held.Values.SelectMany(h => h.Keys(RowCheck.Rules));
        public static IEnumerable<object[]> MarkerKeys => Held.Values.SelectMany(h => h.Keys(RowCheck.Marker));

        public RescaledMatrixTests(ITestOutputHelper output) : base(output) { }

        private void HoldIn(string key, RowCheck check) => Hold(Held[RescaledFlights.SystemOf(Rows.Single(r => r.Key == key).Name)], key, check);

        [Theory]
        [MemberData(nameof(Keys))]
        public void AFlight_BreaksOnlyTheRulesItsRowNames(string key) => HoldIn(key, RowCheck.Rules);

        [Theory]
        [MemberData(nameof(MarkerKeys))]
        public void TheMarker_StandsWithTheShip(string key) => HoldIn(key, RowCheck.Marker);

        [Theory]
        [MemberData(nameof(MarkerKeys))]
        public void AfterAJump_TheMapDrawsNoOrbitTheShipHasLeft(string key) => HoldIn(key, RowCheck.NoOrbitLeft);

        // catches: a gap whose owner was closed or never written down.
        [Fact]
        public void EveryGap_NamesAnOpenTodoOrAStepOfThePlan() => CheckOwners(Rows);

        // catches: a row under a section its flight was not made for.
        [Fact]
        public void EveryRow_StandsUnderASectionOfItsFlight()
            => Assert.All(Rows, r => Assert.Contains(r.Situation, RescaledFlights.Get(r.Name).Sections));
    }
}
