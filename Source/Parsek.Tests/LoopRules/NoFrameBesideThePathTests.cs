using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A ship is on its own path in every frame, and is drawn beside the station it comes to, whatever became of its way in
    /// (todos LOOP-ONE-FRAME-BESIDE-ITS-PATH and LOOP-FIRST-LAUNCH-TO-A-DUNA-STATION): the first launches of trips of the
    /// simulator that broke this, played by the game's own replay.
    /// </summary>
    [Collection("Sequential")]
    public class NoFrameBesideThePathTests
    {
        // catches: 0.02 s of the coast an aimed one replaces, left where the ship comes into a moon's space (Bop, Pol);
        // a recording cut at an edge drawn from its first sample until its orbit begins (from Moho, Dres, Eeloo); and a ship
        // that is gone for the last 150 s before a dock and while docked, when its way in did not turn (Duna, Tal of Outer Planets);
        // and the frame between an aimed arc and what was flown near a planet, on flights to several planets or home again.
        [Theory]
        [InlineData("Ike station > Bop base", false)]
        [InlineData("Ike station > Bop base", true)]
        [InlineData("Duna station > Pol base", false)]
        [InlineData("Moho station > Pol base", false)]
        [InlineData("Dres station > Laythe base", true)]
        [InlineData("Eeloo station > Dres base", false)]
        [InlineData("Bop base > Duna station", false)]
        [InlineData("Bop base > Duna station", true)]
        [InlineData("Bop station > Duna station", false)]
        [InlineData("Tylo station > Duna station", true)]
        [InlineData("KSC to Tal station", false)]
        [InlineData("KSC to Tal station", true)]
        [InlineData("KSC past Eve to Duna station", false)]
        [InlineData("KSC to Duna base and back", true)]
        [InlineData("KSC to a station round the Sun", false)]
        [InlineData("KSC, Jool station, Eeloo station", true)]
        [InlineData("KSC, Nissee station and back", false)]
        public void TheShip_IsDrawnOnItsPathAllTheWay(string trip, bool route)
        {
            string told = SimulatorGame.Write(
                SimulatorGame.Trips().Concat(SimulatorGame.Examples()).First(e => e.Name == trip), route, 3, false).Launches;
            Assert.Contains("\"launches\":[[", told);
            Assert.DoesNotContain("\"flash\"", told);
            Assert.DoesNotContain("\"hidden\"", told);
        }

        // catches: a hole of a physics frame at the cut left open, a burn or an unrecorded stretch closed, and the
        // window's own list changed under its other readers.
        [Theory]
        [InlineData(99.98, 99.98)]
        [InlineData(99.9001, 99.9001)]
        [InlineData(99.5, 100.0)]
        [InlineData(100.0, 100.0)]
        [InlineData(120.0, 100.0)]
        [InlineData(double.NaN, 100.0)]
        public void OnlyAFrameAtTheStartOfARecording_IsGivenToItsFirstOrbit(double recordingStarts, double orbitBegins)
        {
            var orbits = new List<OrbitSegment>
            {
                new OrbitSegment { bodyName = "Sun", startUT = 100.0, endUT = 200.0 },
                new OrbitSegment { bodyName = "Jool", startUT = 200.0, endUT = 300.0 },
            };
            List<OrbitSegment> begun = TrajectoryMath.BeginAtTheCut(orbits, recordingStarts);
            Assert.Equal(new[] { orbitBegins, 200.0 }, begun.Select(o => o.startUT));
            Assert.Equal(100.0, orbits[0].startUT);
            Assert.Equal(orbitBegins == 100.0, ReferenceEquals(orbits, begun));
            Assert.Null(TrajectoryMath.BeginAtTheCut(null, recordingStarts));
            Assert.Empty(TrajectoryMath.BeginAtTheCut(new List<OrbitSegment>(), recordingStarts));
        }
    }
}
