using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Forged flights whose record holds one thing more than the forge writes: something a player's flight had and a computed one
    /// never has. Flown in the game as <c>forged-NAME</c> (<see cref="ForgedSave"/>); not in <see cref="ForgedFlights"/>, whose
    /// flights all have rows in the matrices.
    /// </summary>
    internal static class RetouchedFlights
    {
        /// <summary>From the pad to a wait of 400 laps that begins with an orbit the ship left again at once, then Jool.</summary>
        internal const string LongWait = "kerbin-long-wait-jool";
        /// <summary>A station that is gone from the save, recorded beside the ship after the undock and once more half an hour
        /// later.</summary>
        internal const string DepotAgain = "kerbin-depot-recorded-again";
        internal const double AgainAfterSeconds = 1800.0;

        internal static readonly string[] Names = { LongWait, DepotAgain };

        internal static ForgedFlights.Entry Get(string name) => new ForgedFlights.Entry
        {
            Name = name,
            Stops = name == LongWait ? (Func<Stop[]>)(() => new[] { Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit("Kerbin", 100e3, 400), Stop.Orbit("Jool", 2000e3, 2) })
                : name == DepotAgain ? (Func<Stop[]>)(() => new[] { Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Station("A", "Kerbin", 150e3), Stop.Orbit("Kerbin", 320e3, 3) })
                : throw new ArgumentException("no such flight: " + name),
        };

        internal static ForgedFlight Make(LoopWorld world, string name)
        {
            Stop[] stops = Get(name).Stops();
            ForgedFlight f;
            ForgeWriter.StationAgainAfter = name == DepotAgain ? AgainAfterSeconds : 0.0;
            try { f = FlightForge.Forge(world, ForgedFlights.FromUT, stops); }
            finally { ForgeWriter.StationAgainAfter = 0.0; }
            f.Name = name;
            if (name == LongWait) LeaveTheFirstOrbitAtOnce(f);
            else foreach (ForgedStation s in f.Stations) s.Gone = true;
            return f;
        }

        /// <summary>The first wait of over 100 laps round Kerbin begins with 0.76 s on an orbit 20 cm higher, as in mission 20 of
        /// the career: a lap counted there is a millisecond longer than those the ship flew.</summary>
        internal static void LeaveTheFirstOrbitAtOnce(ForgedFlight f)
        {
            bool IsTheWait(OrbitSegment s) => s.bodyName == "Kerbin" && s.endUT - s.startUT > 100.0 * 1958.0;
            void Leave(List<OrbitSegment> orbits)
            {
                int at = orbits.FindIndex(IsTheWait);
                OrbitSegment left = orbits[at], stayed = left;
                left.endUT = stayed.startUT = left.startUT + 0.76;
                left.semiMajorAxis += 0.2;
                orbits[at] = stayed;
                orbits.Insert(at, left);
            }
            Recording r = f.Committed.First(c => c.OrbitSegments.Any(IsTheWait));
            Leave(r.OrbitSegments);
            // The save keeps the orbits of the section, and the list is read back from them.
            foreach (List<OrbitSegment> stored in r.TrackSections.Select(s => s.checkpoints).Where(c => c != null && c != r.OrbitSegments && c.Any(IsTheWait)))
                Leave(stored);
        }
    }
}
