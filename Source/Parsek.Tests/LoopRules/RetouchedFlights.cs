using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Parsek.Reaim;
using static Parsek.BallisticExtrapolator;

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
        /// <summary>The same with a depot on the ground of the Mun that the player has driven away since: the save has it
        /// <see cref="MovedByDegrees"/> east of where the flight docked with it.</summary>
        internal const string DepotMoved = "mun-depot-moved-recorded-again";
        internal const double MovedByDegrees = 0.5;

        /// <summary>Past Eve to an orbit of Moho, and committed on the way out of it: the ship's record goes on along predicted orbits.</summary>
        internal const string OutOfMoho = "kerbin-past-eve-out-of-moho";
        /// <summary>The same out of an orbit of Eve, on a flight to that planet only.</summary>
        internal const string OutOfEve = "kerbin-eve-orbit-out-of-eve";
        /// <summary>How long the predicted orbit round the Sun is.</summary>
        internal const double GoesOnSeconds = 3e6;
        /// <summary>And out of Moho: longer than from one launch of that flight to the next, so that the ship of the launch
        /// before is still on it when the next one gets there.</summary>
        internal const double GoesOnToTheNextSeconds = 3.2e7;

        /// <summary>To a base on Duna and back, with a probe let go half way out round the Sun; and the same past Eve.</summary>
        internal const string DunaBaseAndBackProbe = "kerbin-duna-base-and-back-probe";
        internal const string PastEveDunaBaseAndBackProbe = "kerbin-past-eve-duna-base-and-back-probe";

        /// <summary>From a station round Minmus down to the ground, where it makes fuel, and back up to the same station, which the
        /// flight has recorded all the while. Nothing is moved at the first dock.</summary>
        internal const string FuelMadeForItsStation = "minmus-station-fuel-made-on-the-ground-same-station";
        internal const double FuelMade = 60.0;

        internal static readonly string[] Names = { LongWait, DepotAgain, DepotMoved, OutOfMoho, OutOfEve, DunaBaseAndBackProbe, PastEveDunaBaseAndBackProbe, FuelMadeForItsStation };

        private static bool LetsAProbeGo(string name) => name == DunaBaseAndBackProbe || name == PastEveDunaBaseAndBackProbe;

        internal static ForgedFlights.Entry Get(string name) => new ForgedFlights.Entry
        {
            Name = name,
            Stops = name == LongWait ? (Func<Stop[]>)(() => new[] { Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit("Kerbin", 100e3, 400), Stop.Orbit("Jool", 2000e3, 2) })
                : name == DepotAgain ? (Func<Stop[]>)(() => new[] { Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Station("A", "Kerbin", 150e3), Stop.Orbit("Kerbin", 320e3, 3) })
                : name == DepotMoved ? (Func<Stop[]>)(() => new[] { Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.AtBase("Depot", "Mun"), Stop.Orbit("Mun", 50e3, 3) })
                : name == OutOfMoho ? ForgedFlights.Get("kerbin-past-eve-moho").Stops
                : name == OutOfEve ? ForgedFlights.Get("kerbin-eve-orbit").Stops
                : name == DunaBaseAndBackProbe ? ForgedFlights.Get("kerbin-duna-base-and-back").Stops
                : name == PastEveDunaBaseAndBackProbe ? (Func<Stop[]>)(() => new[] { Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.FlyBy("Eve", 120e3), Stop.AtBase("Duna Base", "Duna"), Stop.Ground("Kerbin") })
                : name == FuelMadeForItsStation ? (Func<Stop[]>)(() => new[] { Stop.Station("A", "Minmus", 25e3), Stop.Ground("Minmus", waitSeconds: 3600.0), Stop.Again("A") })
                : throw new ArgumentException("no such flight: " + name),
        };

        internal static ForgedFlight Make(LoopWorld world, string name)
        {
            Stop[] stops = Get(name).Stops();
            ForgedFlight f;
            ForgeWriter.StationAgainAfter = name == DepotAgain || name == DepotMoved ? AgainAfterSeconds : 0.0;
            ForgeWriter.StationStaysRecorded = name == FuelMadeForItsStation;
            try { f = FlightForge.Forge(world, ForgedFlights.FromUT, stops); }
            finally { ForgeWriter.StationAgainAfter = 0.0; ForgeWriter.StationStaysRecorded = false; }
            f.Name = name;
            if (name == LongWait) LeaveTheFirstOrbitAtOnce(f);
            else if (name == FuelMadeForItsStation) MakeFuelOnTheGround(f);
            else if (LetsAProbeGo(name))
            {
                OrbitSegment outward = f.Committed.SelectMany(r => r.OrbitSegments).Where(s => s.bodyName == "Sun").OrderBy(s => s.startUT).First();
                ProbeLetGo.AddAsRecorded(world, f, 0.5 * (outward.startUT + outward.endUT), ProbeLetGo.Faster(100.0), 2e6);
            }
            else if (name == OutOfMoho || name == OutOfEve) f.OtherShipsEndUT = LeaveTheLastPlanet(f.Committed, (ITourBodies)world.Bodies, name == OutOfEve ? "Eve" : "Moho", out _, name == OutOfEve ? GoesOnSeconds : GoesOnToTheNextSeconds).ExplicitEndUT;
            else foreach (ForgedStation s in f.Stations)
                    if (name == DepotMoved) s.Lon += MovedByDegrees;
                    else s.Gone = true;
            return f;
        }

        /// <summary>The ship takes nothing on at its first dock and runs a refinery from ten minutes after its landing to ten before
        /// it lifts off. Its parts are those of the ghost <see cref="ForgedSave"/> gives it.</summary>
        internal static void MakeFuelOnTheGround(ForgedFlight f)
        {
            Dictionary<string, ResourceAmount> Fuel(double amount, double max) => new Dictionary<string, ResourceAmount>
            { ["LiquidFuel"] = new ResourceAmount { amount = amount, maxAmount = max } };
            Recording ground = f.Committed.Single(r => r.VesselPersistentId != f.Stations[0].Pid && r.TrackSections.Any(s => s.environment == SegmentEnvironment.SurfaceStationary));
            TrackSection stay = ground.TrackSections.Single(s => s.environment == SegmentEnvironment.SurfaceStationary);
            TrajectoryPoint at = stay.frames[0];
            ground.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                new RouteHarvestWindow
                {
                    WindowId = "refinery", StartUT = stay.startUT + 600.0, EndUT = stay.endUT - 600.0, BodyName = at.bodyName,
                    Latitude = at.latitude, Longitude = at.longitude, Altitude = at.altitude, SituationAtOpen = 1,
                    StartTransportResources = Fuel(0.0, 100.0), EndTransportResources = Fuel(FuelMade, 100.0),
                },
            };
            foreach (Recording docked in f.Committed.Where(r => r.RouteConnectionWindows != null))
                foreach (RouteConnectionWindow w in docked.RouteConnectionWindows)
                {
                    w.TransportPartPersistentIds = ForgedSave.ShipParts.ToList();
                    if (docked.RouteOriginProof == null) continue;
                    docked.RouteOriginProof.StartDockedOriginPickupValidated = false;
                    w.DockTransportResources = Fuel(0.0, 100.0);
                    w.UndockTransportResources = Fuel(0.0, 100.0);
                    w.UndockEndpointResources = w.DockEndpointResources;
                }
        }

        /// <summary>The ship that flew longest burns out of its last orbit, round <paramref name="planetName"/>, as its recording ends.
        /// It goes on along predicted orbits, 700 m/s faster than it has to be: out of the planet's space at <paramref name="edge"/>
        /// and <paramref name="goesOnSeconds"/> round the Sun, as a scene left on the way writes them.</summary>
        internal static Recording LeaveTheLastPlanet(IEnumerable<Recording> committed, ITourBodies bodies, string planetName, out double edge, double goesOnSeconds = GoesOnSeconds)
        {
            TourBody planet = bodies.Find(planetName), sun = bodies.Find("Sun");
            Recording ship = committed.Where(r => r.OrbitSegments.Count > 0).OrderBy(r => r.EndUT).Last();
            OrbitSegment last = ship.OrbitSegments[ship.OrbitSegments.Count - 1];
            double from = ship.EndUT;
            bool Made(bool made) => made ? true : throw new InvalidOperationException("no way out of " + planetName);
            Made(last.bodyName == planetName);
            Made(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(last, planet.Mu, out TwoBodyOrbit low));
            low.GetStateAtUT(from, out Vector3d at, out Vector3d v);
            Made(TwoBodyOrbit.TryCreate(at, v.normalized * Math.Sqrt(2.0 * planet.Mu / at.magnitude + 700.0 * 700.0), planet.Mu, from, out TwoBodyOrbit away));
            edge = from;
            do
                away.GetStateAtUT(edge += 1.0, out at, out v);
            while (at.magnitude < planet.SoiRadius);
            planet.StateAt(edge, out Vector3d planetPos, out Vector3d planetVel);
            Made(TwoBodyOrbit.TryCreate(planetPos + at, planetVel + v, sun.Mu, edge, out TwoBodyOrbit round));
            foreach (OrbitSegment s in new[] { BallisticExtrapolator.CreateSegmentStoredFrame(away, planetName, from, edge),
                BallisticExtrapolator.CreateSegmentStoredFrame(round, "Sun", edge, edge + goesOnSeconds) })
            {
                OrbitSegment predicted = s;
                predicted.isPredicted = true;
                ship.OrbitSegments.Add(predicted);
            }
            ship.ExplicitEndUT = edge + goesOnSeconds;
            return ship;
        }

        /// <summary>The last third of the predicted orbit round the Sun is one past <paramref name="planet"/> instead.</summary>
        internal static void MeetAnotherPlanet(Recording ship, TourBody planet)
        {
            OrbitSegment round = ship.OrbitSegments[ship.OrbitSegments.Count - 1];
            double untilUT = round.endUT, meets = round.endUT = untilUT - GoesOnSeconds / 3.0;
            ship.OrbitSegments[ship.OrbitSegments.Count - 1] = round;
            var at = new Vector3d(0.5 * planet.SoiRadius, 0.0, 0.0);
            if (!TwoBodyOrbit.TryCreate(at, new Vector3d(0.0, 1.2 * Math.Sqrt(2.0 * planet.Mu / at.magnitude), 0.0), planet.Mu, meets, out TwoBodyOrbit past))
                throw new InvalidOperationException("no way past " + planet.Name);
            OrbitSegment there = BallisticExtrapolator.CreateSegmentStoredFrame(past, planet.Name, meets, untilUT);
            there.isPredicted = true;
            ship.OrbitSegments.Add(there);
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
