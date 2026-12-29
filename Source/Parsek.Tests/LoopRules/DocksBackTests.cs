using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The docks back at the station a flight is timed to (<c>MissionLoopUnitBuilder.DocksBack</c>), over every flight the lanes fly.
    /// </summary>
    [Collection("Sequential")]
    public class DocksBackTests : IDisposable
    {
        private readonly List<string> lines = new List<string>();

        public DocksBackTests() { LoopFlight.ResetProduct(); }

        public void Dispose()
        {
            MissionLoopUnitBuilder.SuppressLogging = false;
            LoopFlight.ResetProduct();
        }

        // catches: the one dock with a later station taken for a dock back there, looked for from the moment the ship comes near it
        // on. It is refused, and every build says that a dock has no approach though it has one (LSD-18, 2026-12-26_0230).
        [Theory]
        [MemberData(nameof(ForgedFlightSteadyTests.Planned), MemberType = typeof(ForgedFlightSteadyTests))]
        public void NoDockIsADockBackOfItself(string name)
        {
            foreach (bool route in new[] { false, true })
            {
                LoopFlight.ResetProduct();
                using (LoopWorld world = ForgedSave.World(ForgedSave.Prefix + name))
                {
                    ParsekLog.TestSinkForTesting = l => lines.Add(l);
                    MissionLoopUnitBuilder.SuppressLogging = false;
                    ForgedFlights.Play(world, ForgedSave.Flight(ForgedSave.Prefix + name, world), route);
                }
            }
            Assert.Contains(lines, l => l.Contains("MissionLoopUnit: "));
            Assert.DoesNotContain(lines, l => l.Contains("does not leave the previous station"));
        }
    }
}
