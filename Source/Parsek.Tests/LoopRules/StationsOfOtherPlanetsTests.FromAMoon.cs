using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // Loops and routes to another planet that leave a station round a moon: any moon of the stock game a station can go
    // round, with the station on any orbit (docs/dev/route-and-loop-rules.md section 8).
    public partial class StationsOfOtherPlanetsTests
    {
        // Moon, height of the station, tilt, stretch, route.
        public static IEnumerable<object[]> StationsRoundMoons()
        {
            var low = new Dictionary<string, double>
            {
                ["Mun"] = 20e3, ["Minmus"] = 15e3, ["Ike"] = 20e3, ["Gilly"] = 10e3, ["Laythe"] = 100e3,
                ["Vall"] = 20e3, ["Tylo"] = 50e3, ["Bop"] = 30e3, ["Pol"] = 10e3,
            };
            foreach (KeyValuePair<string, double> moon in low)
            {
                foreach (double tilt in new[] { 0.0, 1.5, 12.0, 30.0 })
                    yield return new object[] { moon.Key, moon.Value, tilt, 0.0, false };
                yield return new object[] { moon.Key, 3.0 * moon.Value, 6.0, 0.01, true };
                yield return new object[] { moon.Key, moon.Value, 175.0, 0.0, false };
                yield return new object[] { moon.Key, 2.0 * moon.Value, 0.0, 0.08, false };
            }
            yield return new object[] { "Mun", 20e3, 90.0, 0.0, false };
            yield return new object[] { "Minmus", 15e3, 75.0, 0.0, false };
            yield return new object[] { "Ike", 20e3, 90.0, 0.0, false };
            yield return new object[] { "Pol", 10e3, 60.0, 0.0, true };
        }

        // catches: a launch on whole orbits of the moon, wherever the station and the way out are then: with a jump of a whole
        // sphere at the planet's edge from any station round Ike, Gilly, Bop or Pol, and from a tilted one round every moon.
        [Theory]
        [MemberData(nameof(StationsRoundMoons))]
        public void FromAStationRoundAMoon_EveryLaunchLeavesItAndItsPlanetWithoutAJump(
            string moon, double altitude, double tilt, double stretch, bool route)
        {
            string home = world.ParentOf(moon), to = home == "Kerbin" ? "Duna" : "Kerbin";
            LoopFlight f = Fly(route, Station("M", moon, altitude, tilt, stretch), Station("D", to, 150e3, 0.0, 0.0));
            AuditResult audit = Audit(f, 6);
            Assert.True(f.Unit.IsReaim && f.Unit.MoonLaunch.LeavesAStationAtItsMoon, "not timed to its station");
            Assert.InRange(audit.Worst(LoopEventKind.Undock), 0.0, 5.0);
            Assert.InRange(audit.Worst(LoopEventKind.Dock), 0.0, 5.0);
            foreach (AuditRow r in audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Edge && !r.Event.Entering && (r.Event.Body == home || r.Event.Body == moon)))
                Assert.True(r.Reason == null && r.SphereFraction < Situations.EdgeStepSpheres,
                    r.Launch + ":" + r.Event.Name + " " + r.SphereFraction.ToString("F4", IC) + " spheres");
            Assert.True(audit.WorstJump < Situations.JumpMeters, "jumps " + audit.WorstJump.ToString("F0", IC) + " m");
        }

        // catches: a launch timed to where the station was recorded and not to where it is.
        [Theory]
        [InlineData("Ike", 20e3, 0.0)]
        [InlineData("Gilly", 10e3, 0.0)]
        [InlineData("Bop", 30e3, 8.0)]
        [InlineData("Mun", 20e3, 25.0)]
        public void AStationRoundAMoonThatIsLaterOnItsOrbit_IsLeftWhereItIs(string moon, double altitude, double tilt)
        {
            Fly(false, Station("M", moon, altitude, tilt, 0.0), Station("D", moon == "Mun" ? "Duna" : "Kerbin", 150e3, 0.0, 0.0));
            uint pid = world.StationPids.Single(p => world.StationBody(p) == moon);
            world.DriftStation(pid, -40.0);
            LoopFlight later = LoopFlight.FromStore(world, "later").Loop();
            Assert.NotEqual(0.0, later.Unit.MoonLaunch.Station.LateSeconds, 0);
            AuditResult audit = Audit(later);
            Assert.InRange(audit.Worst(LoopEventKind.Undock), 0.0, 5.0);
            Assert.InRange(audit.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge");
            Assert.True(audit.WorstJump < Situations.JumpMeters, "jumps " + audit.WorstJump.ToString("F0", IC) + " m");
        }

        // catches: the docked stay before the undock drawn beside the station, because it did not turn with it.
        [Theory]
        [InlineData("Ike", 20e3, 0.0)]
        [InlineData("Pol", 10e3, 0.0)]
        [InlineData("Mun", 50e3, 25.0)]
        public void FromAStationRoundAMoon_WithTheDockedStayLeftIn_ItIsBesideItAllTheWay(string moon, double altitude, double tilt)
        {
            LoopFlight without = Fly(false, Station("M", moon, altitude, tilt, 0.0), Station("D", moon == "Mun" ? "Duna" : "Kerbin", 150e3, 0.0, 0.0));
            LoopFlight whole = LoopFlight.FromStore(world, "whole").Loop();
            AuditResult audit = Audit(whole, 3);
            Assert.True(whole.Unit.SpanStartUT < without.Unit.SpanStartUT, "the docked stay is not in the loop");
            Assert.InRange(audit.Worst(LoopEventKind.Undock), 0.0, 5.0);
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge");
            Assert.True(audit.WorstJump < Situations.JumpMeters, "jumps " + audit.WorstJump.ToString("F0", IC) + " m");
        }

        // catches: a loop whose launches change, or that jumps, when the player moved or lost the station it leaves.
        [Theory]
        [InlineData("Ike", 0.0, true)]
        [InlineData("Ike", 0.0, false)]
        [InlineData("Mun", 25.0, true)]
        [InlineData("Mun", 25.0, false)]
        public void AStationRoundAMoonThatWasMovedOrLost_ALoopFliesOnTheSame(string moon, double tilt, bool moved)
        {
            LoopFlight f = Fly(false, Station("M", moon, 20e3, tilt, 0.0), Station("D", moon == "Mun" ? "Duna" : "Kerbin", 150e3, 0.0, 0.0));
            string there = Launches(f);
            Change(world.StationPids.Single(p => world.StationBody(p) == moon), moved);
            LoopFlight again = Again(f);
            Assert.Equal(there, Launches(again));
            AuditResult audit = Audit(again, 3);
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge");
            Assert.True(audit.WorstJump < Situations.JumpMeters, "jumps " + audit.WorstJump.ToString("F0", IC) + " m");
        }
    }
}
