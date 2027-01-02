using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests
{
    /// <summary>
    /// Makes a recording by hand, one way after another: each goes on from where the last one ended, with a sample every half second or
    /// at the given times. On the ground the height of the ground is saved, as the recorder does, in the air it is not.
    /// </summary>
    internal sealed class FlightMaker
    {
        internal const double ShipHeight = 2;

        internal readonly Recording Rec;
        private readonly ConfigNode craft = new ConfigNode("VESSEL");
        private double ut, latitude, longitude, altitude;
        private string world = "Kerbin";
        private uint nextPart = 100;

        internal FlightMaker(string id, double startUT = 1000)
        {
            ut = startUT;
            altitude = 70 + ShipHeight;
            Rec = new Recording { RecordingId = id, VesselName = id, FilesDirty = false, PrecHash = "hash of " + id, GhostVisualSnapshot = craft };
            Part("mk1pod.v2");
        }

        internal double UT => ut;

        internal FlightMaker At(string body, double north, double east, double height)
        {
            world = body;
            latitude = north;
            longitude = east;
            altitude = height;
            return this;
        }

        /// <summary>A part with these modules; each hangs on the one before when asked.</summary>
        internal FlightMaker Part(string name, string[] modules = null, double solidFuel = 0, int parent = 0)
        {
            ConfigNode part = craft.AddNode("PART");
            part.AddValue("name", name);
            part.AddValue("persistentId", nextPart++.ToString());
            part.AddValue("parent", parent.ToString());
            foreach (string module in modules ?? new string[0])
                part.AddNode("MODULE").AddValue("name", module);
            if (solidFuel > 0)
            {
                ConfigNode resource = part.AddNode("RESOURCE");
                resource.AddValue("name", "SolidFuel");
                resource.AddValue("maxAmount", solidFuel.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            return this;
        }

        internal FlightMaker Wheels()
        {
            for (int i = 0; i < 4; i++)
                Part("roverWheel1", new[] { "ModuleWheelBase", "ModuleWheelMotor", "ModuleWheelBrakes" });
            return this;
        }

        internal FlightMaker Legs()
        {
            for (int i = 0; i < 4; i++)
                Part("landingLeg1", new[] { "ModuleWheelBase", "ModuleWheelDeployment", "ModuleWheelLock" });
            return this;
        }

        /// <summary>Something happened to part number <paramref name="part"/>, 0 for the first one.</summary>
        internal FlightMaker Event(PartEventType type, int part = 0, float value = 1, string name = null)
        {
            Rec.PartEvents.Add(new PartEvent { ut = ut, eventType = type, partPersistentId = (uint)(100 + part), partName = name ?? "part", value = value });
            return this;
        }

        internal FlightMaker Stand(double seconds) => Down(SegmentEnvironment.SurfaceStationary, seconds, latitude, longitude, altitude - ShipHeight);

        /// <summary>Over the ground to a place, at the height the ground has there.</summary>
        internal FlightMaker Roll(double seconds, double north, double east, double ground) => Down(SegmentEnvironment.SurfaceMobile, seconds, north, east, ground);

        internal FlightMaker Float(double seconds, double seaFloor = -100, double depth = 0)
        {
            altitude = -depth;
            return Way(SegmentEnvironment.SurfaceMobile, seconds, latitude, longitude, -depth, t => -depth - seaFloor);
        }

        private FlightMaker Down(SegmentEnvironment how, double seconds, double north, double east, double ground)
        {
            altitude = altitude > ground + 1000 || altitude < ground - 1000 ? ground + ShipHeight : altitude;
            return Way(how, seconds, north, east, ground + ShipHeight, t => ShipHeight);
        }

        internal FlightMaker Air(double seconds, double north, double east, double height) => Way(SegmentEnvironment.Atmospheric, seconds, north, east, height, t => double.NaN);

        internal FlightMaker Near(double seconds, double height) => Way(SegmentEnvironment.Approach, seconds, latitude, longitude, height, t => double.NaN);

        /// <summary>The recorder's "down" while the ship is off the ground, which lies at this height.</summary>
        internal FlightMaker SaidDown(double seconds, double height, double ground)
        {
            double from = altitude;
            return Way(SegmentEnvironment.SurfaceMobile, seconds, latitude, longitude, height, t => from + (height - from) * t - ground);
        }

        internal FlightMaker Space(double seconds, double height) => Way(SegmentEnvironment.ExoBallistic, seconds, latitude, longitude, height, t => double.NaN);

        /// <summary>What the running game noted at this moment.</summary>
        internal FlightMaker Note(FlightNoteKind kind, double value)
        {
            FlightNoteList.Insert(ref Rec.FlightNotes, FlightNote.Of(kind, ut, value, world));
            return this;
        }

        /// <summary>The three notes of a ship that came into an orbit.</summary>
        internal FlightMaker Weighed(double weight, double value, int parts)
        {
            return Note(FlightNoteKind.OrbitWeight, weight).Note(FlightNoteKind.OrbitValue, value).Note(FlightNoteKind.OrbitParts, parts);
        }

        internal FlightMaker Gap(double seconds)
        {
            ut += seconds;
            return this;
        }

        private FlightMaker Way(SegmentEnvironment how, double seconds, double north, double east, double height, Func<double, double> clearance)
        {
            var frames = new List<TrajectoryPoint>();
            int steps = Math.Max(1, (int)Math.Min(2000, Math.Round(seconds / 0.5)));
            for (int i = 0; i <= steps; i++)
            {
                double t = (double)i / steps;
                frames.Add(new TrajectoryPoint
                {
                    ut = ut + seconds * t, latitude = latitude + (north - latitude) * t, longitude = longitude + (east - longitude) * t,
                    altitude = altitude + (height - altitude) * t, bodyName = world, recordedGroundClearance = clearance(t),
                });
            }
            Rec.TrackSections.Add(new TrackSection { environment = how, referenceFrame = ReferenceFrame.Absolute, source = TrackSectionSource.Active, startUT = ut, endUT = ut + seconds, frames = frames });
            Rec.Points.AddRange(frames);
            ut += seconds;
            latitude = north;
            longitude = east;
            altitude = height;
            return this;
        }

        /// <summary>On rails, from its lowest point on.</summary>
        internal FlightMaker Orbit(double seconds, double lowest, double highest, bool isPredicted = false)
        {
            double radius = FlightFactsBodies.Of(world).Value.Radius;
            var path = new OrbitSegment
            {
                startUT = ut, endUT = ut + seconds, bodyName = world, semiMajorAxis = radius + (lowest + highest) / 2,
                eccentricity = (highest - lowest) / (2 * radius + lowest + highest), epoch = ut, isPredicted = isPredicted,
            };
            Rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.OrbitalCheckpoint, source = TrackSectionSource.Checkpoint, startUT = ut, endUT = ut + seconds,
                checkpoints = new List<OrbitSegment> { path },
            });
            Rec.OrbitSegments.Add(path);
            ut += seconds;
            altitude = lowest;
            return this;
        }

        internal FlightMaker Ends(TerminalState how, bool isPredicted = false)
        {
            Rec.TerminalStateValue = how;
            Rec.TerminalPredicted = isPredicted;
            return this;
        }

        internal FlightFacts Facts()
        {
            FlightFacts facts;
            FlightFactsWalk walk = FlightFactsPass.Open(Rec, FlightFactsBodies.Of, out facts, resource => resource == "LiquidFuel" ? 0.005 : double.NaN);
            while (walk.Step(7))
            {
            }
            return facts;
        }

        /// <summary>One ship out of these flights, launched with the first of them.</summary>
        internal static List<ShipFacts> Ship(params FlightMaker[] flights) => Ship(FlightKind.Craft, id => double.PositiveInfinity, flights);

        internal static List<ShipFacts> Ship(FlightKind kind, Func<string, double> countsUntil, params FlightMaker[] flights)
        {
            var links = new FlightLinks();
            foreach (FlightMaker flight in flights)
                links.Flights.Add(new FlightLink { RecordingId = flight.Rec.RecordingId, CraftKey = "ship", CraftKind = kind, IsLaunch = kind == FlightKind.Craft && flight == flights[0], LaunchId = flights[0].Rec.RecordingId });
            Dictionary<string, FlightFacts> facts = flights.ToDictionary(f => f.Rec.RecordingId, f => f.Facts());
            return ShipJoin.Make(links, id => facts[id], countsUntil);
        }
    }
}
