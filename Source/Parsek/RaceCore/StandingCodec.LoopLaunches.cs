using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    // A loop whose launches differ from the flown flight by more than their date (design 6.1, 7.7). The launches of one
    // loop fly alike but for the orbits they are aimed on, so what they share is written once, as a WAY:
    //   part = <seconds after the launch> <recorded date> <seconds> <degrees beside the launch's turn> <orbit>
    // with the orbit "-" for the recording itself, "stands" for a ship that waits on the ground, "hangs" for one that waits in
    // space where it is recorded, else the place of one of the launch's own orbits, from 0, or "hangs" and that place for one
    // that waits there:
    //   orbit = <body> <sma> <ecc> <inc> <lan> <argPe> <mna> <epoch>
    // What was recorded at a body where the launch is turned into the tilted orbit of a station takes that turn first, about an
    // axis in the frame of the orbits:
    //   tilt = <body> <latitude of the axis> <longitude of it> <degrees>
    // A flight that is at a body twice may have several there. A part that takes another one than the first has its number, from 1,
    // as a seventh word, after the BESIDE it is drawn from (0 for none); 0 degrees are no turn. A build that does not know this
    // leaves out the row.
    // A ship that flies faster or slower to meet a station has a clock of its own, which the seconds of its parts are read on. From
    // one date to another it gains some seconds on the game's, or loses them, slowly at first and at the end (StationHurry):
    //   hurry = <number of the SHIP in the WAY, from 1> <seconds> <seconds after the launch, of the game> <and until when>
    // A ship that begins to go round an orbit of its own while it is still beside the station it left is off that orbit then, along
    // the orbit's axes (radial, forward, normal), and moves over to it slowly at first and at the end (ShipAside). One a ship:
    //   aside = <number of the SHIP in the WAY, from 1> <seconds after the launch, of the game> <and until when> <x> <y> <z>
    // A build that does not know it draws the ship on the orbit.
    // Parts of a recording that no launch shows, by their numbers in the shared craft:
    //   HIDES { recordingId = <one of the ships>, any number of times; parts = <number> <number> ... }
    // A build that does not know "hangs" leaves out the row. The ships that fly one loop at the same time have a row each; a
    // build that does not know their "number" reads the first of them and passes over the others as overlapping it.
    internal static partial class StandingCodec
    {
        internal const string NodeLoopWay = "WAY";
        internal const string NodeLoopLaunch = "LAUNCH";
        internal const string NodeLoopHides = "HIDES";
        internal const string KeyWay = "way";
        internal const string KeyTurn = "turn";
        internal const string KeyPart = "part";
        internal const string KeyOrbit = "orbit";
        internal const string KeyTilt = "tilt";
        internal const string KeyHurry = "hurry";
        internal const string KeyAside = "aside";
        /// <summary>A ship has two for each station it flies to.</summary>
        internal const int MaxLoopHurries = 40;
        internal const string KeyHiddenParts = "parts";
        private const string PartAsRecorded = "-", PartStands = "stands", PartHangs = "hangs";
        internal const string KeyLoopNumber = "number";
        /// <summary>One for each transfer window that passes on the way: more than the game sends.</summary>
        internal const int MaxLoopNumber = 99;

        /// <summary>The most launches of one loop: more than a writer keeps (<see cref="LoopLaunches"/>).</summary>
        internal const int MaxLoopLaunches = 100;
        /// <summary>The most parts of one ship.</summary>
        internal const int MaxLoopParts = 200;
        /// <summary>The most orbits of one launch: a slide over to a station takes up to 40 of them.</summary>
        internal const int MaxLoopOrbits = 1000;
        /// <summary>A flight goes to a station round a few moons at most.</summary>
        internal const int MaxLoopTilts = 10;
        /// <summary>The most hidden parts of one recording: a station of so many is more than the game runs.</summary>
        internal const int MaxLoopHiddenParts = 2000;
        internal const double LoopPartSlack = LoopLaunches.PartSlack;

        private static void AddLaunches(ConfigNode row, StandingLoop loop)
        {
            foreach (StandingLoopWay way in loop.LoopWays)
            {
                ConfigNode node = row.AddNode(NodeLoopWay);
                foreach (StandingLoopWayShip ship in way.Ships)
                {
                    ConfigNode of = node.AddNode(NodeLoopShip);
                    of.AddValue(KeyRecordingId, ship.RecordingId);
                    foreach (StandingLoopPart part in ship.Parts)
                        of.AddValue(KeyPart, string.Join(" ", Number(part.AfterSeconds), Number(part.RecordedUT), Number(part.Seconds), Number(part.TurnDegrees),
                            part.Stands && !part.InSpace ? PartStands : (part.Stands ? PartHangs : part.Orbit < 0 ? PartAsRecorded : "") + (part.Orbit < 0 ? "" : Number(part.Orbit)))
                            + (part.Beside == 0 && part.Tilt == 0 ? "" : " " + Number(part.Beside)) + (part.Tilt == 0 ? "" : " " + Number(part.Tilt)));
                    AddBesides(of, ship);
                }
            }
            foreach (StandingLoopHides hides in loop.Hides)
            {
                ConfigNode node = row.AddNode(NodeLoopHides);
                foreach (string id in hides.RecordingIds)
                    node.AddValue(KeyRecordingId, id);
                node.AddValue(KeyHiddenParts, string.Join(" ", hides.Parts.ConvertAll(pid => pid.ToString(CultureInfo.InvariantCulture))));
            }
            foreach (StandingLoopLaunch launch in loop.Launches)
            {
                ConfigNode node = row.AddNode(NodeLoopLaunch);
                node.AddValue(KeyUT, Number(launch.UT));
                node.AddValue(KeyTurn, Number(launch.TurnDegrees));
                node.AddValue(KeyWay, Number(launch.Way));
                foreach (OrbitSegment o in launch.Orbits)
                    node.AddValue(KeyOrbit, TextOf(o));
                foreach (StandingLoopTilt t in launch.Tilts)
                    node.AddValue(KeyTilt, string.Join(" ", t.BodyName, Number(t.AxisLatitude), Number(t.AxisLongitude), Number(t.Degrees)));
                List<StandingLoopWayShip> ships = loop.LoopWays[launch.Way].Ships;
                for (int i = 0; i < ships.Count && launch.Hurries.Count > 0; i++)
                    foreach (StationHurry h in launch.HurriesOf(ships[i].RecordingId) ?? new List<StationHurry>())
                        node.AddValue(KeyHurry, string.Join(" ", Number(i + 1), Number(h.Seconds), Number(h.FromUT - launch.UT), Number(h.UntilUT - launch.UT)));
                for (int i = 0; i < ships.Count; i++)
                    if (launch.AsideOf(ships[i].RecordingId) is ShipAside a)
                        node.AddValue(KeyAside, string.Join(" ", Number(i + 1), Number(a.FromUT - launch.UT), Number(a.UntilUT - launch.UT), Number(a.Offset.x), Number(a.Offset.y), Number(a.Offset.z)));
            }
        }

        private static string TextOf(OrbitSegment o)
            => string.Join(" ", o.bodyName, Number(o.semiMajorAxis), Number(o.eccentricity), Number(o.inclination),
                Number(o.longitudeOfAscendingNode), Number(o.argumentOfPeriapsis), Number(o.meanAnomalyAtEpoch), Number(o.epoch));

        private static bool TryReadLoopNumber(ConfigNode row, StandingLoop loop, out string reason)
        {
            reason = null;
            return !row.HasValue(KeyLoopNumber) || (RaceLinkCodec.TryReadInt(row, KeyLoopNumber, out loop.Number, out reason)
                && (loop.Number > 0 && loop.Number <= MaxLoopNumber || Bad(KeyLoopNumber, out reason)));
        }

        private static bool TryReadLaunches(ConfigNode row, StandingLoop loop, Dictionary<string, StandingRecording> shared, out string reason)
        {
            reason = null;
            var orbits = new List<int>();
            foreach (ConfigNode node in Rows(row, NodeLoopWay))
            {
                var way = new StandingLoopWay();
                int needs = 0;
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (ConfigNode of in Rows(node, NodeLoopShip))
                {
                    StandingLoopWayShip ship;
                    if (!TryReadWayShip(of, loop.TreeId, shared, out ship, ref needs, out reason))
                        return false;
                    if (!ids.Add(ship.RecordingId))
                        return Refuse(DuplicatePrefix + NodeLoopShip, out reason);
                    way.Ships.Add(ship);
                }
                if (way.Ships.Count == 0)
                    return Refuse(RaceLinkCodec.MissingPrefix + NodeLoopShip, out reason);
                loop.LoopWays.Add(way);
                orbits.Add(needs);
            }
            foreach (ConfigNode node in Rows(row, NodeLoopHides))
            {
                if (!TryReadHides(node, loop, out reason))
                    return false;
            }
            StandingLoopLaunch before = null;
            foreach (ConfigNode node in Rows(row, NodeLoopLaunch))
            {
                var launch = new StandingLoopLaunch();
                if (!TryReadNumber(node, KeyUT, out launch.UT, out reason) || !TryReadNumber(node, KeyTurn, out launch.TurnDegrees, out reason)
                    || !RaceLinkCodec.TryReadInt(node, KeyWay, out launch.Way, out reason))
                    return false;
                if (before != null && LoopLaunches.LeavesTooSoon(loop, before, launch.UT) || loop.Launches.Count == MaxLoopLaunches)
                    return Bad(KeyUT, out reason);
                if (Math.Abs(launch.TurnDegrees) > 360.0)
                    return Bad(KeyTurn, out reason);
                if (launch.Way < 0 || launch.Way >= loop.LoopWays.Count)
                    return Bad(KeyWay, out reason);
                foreach (string text in node.GetValues(KeyOrbit))
                {
                    OrbitSegment orbit;
                    if (!TryReadLaunchOrbit(text, out orbit, out reason))
                        return false;
                    launch.Orbits.Add(orbit);
                }
                if (launch.Orbits.Count != orbits[launch.Way])
                    return Bad(KeyOrbit, out reason);
                int mostTilt = loop.LoopWays[launch.Way].MostTilt;
                foreach (string text in node.GetValues(KeyTilt))
                {
                    StandingLoopTilt tilt;
                    if (!TryReadTilt(text, out tilt, out reason))
                        return false;
                    // More than one at a body only where a part names it.
                    if (launch.Tilts.Count(t => t.BodyName == tilt.BodyName) > mostTilt || launch.Tilts.Count == MaxLoopTilts)
                        return Bad(KeyTilt, out reason);
                    launch.Tilts.Add(tilt);
                }
                foreach (string text in node.GetValues(KeyHurry))
                {
                    if (!TryReadHurry(text, loop.LoopWays[launch.Way], launch, out reason))
                        return false;
                }
                foreach (string text in node.GetValues(KeyAside))
                {
                    if (!TryReadAside(text, loop.LoopWays[launch.Way], launch, out reason))
                        return false;
                }
                before = launch;
                loop.Launches.Add(launch);
            }
            return loop.Launches.Count > 0 || Refuse(RaceLinkCodec.MissingPrefix + NodeLoopLaunch, out reason);
        }

        private static bool TryReadAside(string text, StandingLoopWay way, StandingLoopLaunch launch, out string reason)
        {
            string[] words = text.Split(' ');
            if (words.Length != 6 || !int.TryParse(words[0], NumberStyles.None, CultureInfo.InvariantCulture, out int ship) || ship < 1 || ship > way.Ships.Count
                || launch.Asides.ContainsKey(way.Ships[ship - 1].RecordingId))
                return Bad(KeyAside, out reason);
            if (!TryReadNumbers(KeyAside, words, 1, 5, out double[] n, out reason))
                return false;
            var aside = new ShipAside { FromUT = launch.UT + n[0], UntilUT = launch.UT + n[1], Offset = new Vector3d(n[2], n[3], n[4]) };
            if (n[0] < -LoopPartSlack || RacePayloadLimits.IsBad(n[0]) || RacePayloadLimits.IsBad(n[1]) || !(aside.UntilUT > aside.FromUT) || !(aside.Offset.magnitude <= MaxLoopPlaceMeters))
                return Bad(KeyAside, out reason);
            launch.Asides.Add(way.Ships[ship - 1].RecordingId, aside);
            return true;
        }

        private static bool TryReadHurry(string text, StandingLoopWay way, StandingLoopLaunch launch, out string reason)
        {
            string[] words = text.Split(' ');
            if (words.Length != 4 || !int.TryParse(words[0], NumberStyles.None, CultureInfo.InvariantCulture, out int ship) || ship < 1 || ship > way.Ships.Count
                || launch.Hurries.Sum(h => h.Value.Count) == MaxLoopHurries)
                return Bad(KeyHurry, out reason);
            if (!TryReadNumbers(KeyHurry, words, 1, 3, out double[] n, out reason))
                return false;
            var hurry = new StationHurry { Seconds = n[0], FromUT = launch.UT + n[1], UntilUT = launch.UT + n[2] };
            string id = way.Ships[ship - 1].RecordingId;
            List<StationHurry> before = launch.HurriesOf(id);
            if (n[1] < -LoopPartSlack || RacePayloadLimits.IsBad(n[1]) || RacePayloadLimits.IsBad(n[2]) || !hurry.IsFlown || (before != null && hurry.FromUT < before[before.Count - 1].UntilUT - LoopPartSlack))
                return Bad(KeyHurry, out reason);
            if (before == null)
                launch.Hurries.Add(id, before = new List<StationHurry>());
            before.Add(hurry);
            return true;
        }

        /// <param name="orbits">How many orbits of its launch the way has named so far.</param>
        private static bool TryReadWayShip(ConfigNode node, string treeId, Dictionary<string, StandingRecording> shared,
            out StandingLoopWayShip ship, ref int orbits, out string reason)
        {
            ship = new StandingLoopWayShip();
            if (!TryReadId(node, KeyRecordingId, out ship.RecordingId, out reason))
                return false;
            StandingRecording rec;
            if (!shared.TryGetValue(ship.RecordingId, out rec) || rec.TreeId != treeId)
                return Refuse(NotSharedPrefix + ship.RecordingId, out reason);
            if (!TryReadBesides(node, ship, ref orbits, out reason))
                return false;
            double free = 0.0;
            foreach (string text in node.GetValues(KeyPart))
            {
                string[] words = text.Split(' ');
                var part = new StandingLoopPart { Orbit = -1 };
                if (words.Length < 5 || words.Length > 7 || ship.Parts.Count == MaxLoopParts)
                    return Bad(KeyPart, out reason);
                if (!TryReadNumbers(KeyPart, words, 0, 4, out double[] n, out reason))
                    return false;
                part.AfterSeconds = n[0];
                part.RecordedUT = n[1];
                part.Seconds = n[2];
                part.TurnDegrees = n[3];
                part.InSpace = words[4].StartsWith(PartHangs, StringComparison.Ordinal);
                part.Stands = part.InSpace || words[4] == PartStands;
                string at = part.InSpace ? words[4].Substring(PartHangs.Length) : words[4];
                if (words[4] != PartStands && words[4] != PartAsRecorded && words[4] != PartHangs
                    && !(int.TryParse(at, NumberStyles.None, CultureInfo.InvariantCulture, out part.Orbit) && part.Orbit < MaxLoopOrbits))
                    return Bad(KeyPart, out reason);
                if (words.Length >= 6 && !(int.TryParse(words[5], NumberStyles.None, CultureInfo.InvariantCulture, out part.Beside)
                    && (part.Beside > 0 || words.Length == 7) && part.Beside <= ship.Besides.Count))
                    return Bad(KeyPart, out reason);
                if (words.Length == 7 && !(int.TryParse(words[6], NumberStyles.None, CultureInfo.InvariantCulture, out part.Tilt)
                    && part.Tilt > 0 && part.Tilt < MaxLoopTilts))
                    return Bad(KeyPart, out reason);
                if (part.AfterSeconds < 0.0 || part.AfterSeconds < free - LoopPartSlack || !(part.Seconds > 0.0) || Math.Abs(part.TurnDegrees) > 360.0)
                    return Bad(KeyPart, out reason);
                free = part.UntilSeconds;
                orbits = Math.Max(orbits, part.Orbit + 1);
                ship.Parts.Add(part);
            }
            return ship.Parts.Count > 0 || Refuse(RaceLinkCodec.MissingPrefix + KeyPart, out reason);
        }

        private static bool TryReadHides(ConfigNode node, StandingLoop loop, out string reason)
        {
            reason = null;
            var hides = new StandingLoopHides();
            foreach (string id in node.GetValues(KeyRecordingId))
            {
                if (hides.RecordingIds.Contains(id) || loop.HiddenPartsOf(id) != null || !loop.RecordingIds().Contains(id))
                    return Bad(KeyRecordingId, out reason);
                hides.RecordingIds.Add(id);
            }
            if (hides.RecordingIds.Count == 0)
                return Refuse(RaceLinkCodec.MissingPrefix + KeyRecordingId, out reason);
            string[] words = (node.GetValue(KeyHiddenParts) ?? "").Split(' ');
            if (words.Length > MaxLoopHiddenParts)
                return Bad(KeyHiddenParts, out reason);
            foreach (string word in words)
            {
                if (!uint.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out uint pid))
                    return Bad(KeyHiddenParts, out reason);
                hides.Parts.Add(pid);
            }
            loop.Hides.Add(hides);
            return true;
        }

        private static bool TryReadLaunchOrbit(string text, out OrbitSegment orbit, out string reason)
        {
            orbit = new OrbitSegment();
            // A body of a planet pack may have a blank in its name.
            string[] words = text.Split(' ');
            int first = words.Length - 7;
            if (first < 1)
                return Bad(KeyOrbit, out reason);
            if (!TryReadNumbers(KeyOrbit, words, first, 7, out double[] n, out reason))
                return false;
            orbit.bodyName = string.Join(" ", words, 0, first);
            orbit.semiMajorAxis = n[0];
            orbit.eccentricity = n[1];
            orbit.inclination = n[2];
            orbit.longitudeOfAscendingNode = n[3];
            orbit.argumentOfPeriapsis = n[4];
            orbit.meanAnomalyAtEpoch = n[5];
            orbit.epoch = n[6];
            // A closed orbit is wide, an open one is less than nothing wide: no other can be flown.
            return orbit.bodyName.Length > 0 && orbit.eccentricity >= 0.0 && (orbit.eccentricity < 1.0 ? orbit.semiMajorAxis > 0.0 : orbit.semiMajorAxis < 0.0)
                || Bad(KeyOrbit, out reason);
        }

        private static bool TryReadTilt(string text, out StandingLoopTilt tilt, out string reason)
        {
            tilt = new StandingLoopTilt();
            string[] words = text.Split(' ');
            int first = words.Length - 3;
            if (first < 1)
                return Bad(KeyTilt, out reason);
            if (!TryReadNumbers(KeyTilt, words, first, 3, out double[] n, out reason))
                return false;
            tilt.BodyName = string.Join(" ", words, 0, first);
            tilt.AxisLatitude = n[0];
            tilt.AxisLongitude = n[1];
            tilt.Degrees = n[2];
            return tilt.BodyName.Length > 0 && Math.Abs(n[0]) <= 90.0 && Math.Abs(n[1]) <= 360.0 && Math.Abs(n[2]) <= 180.0 || Bad(KeyTilt, out reason);
        }

        private static bool TryReadNumbers(string key, string[] words, int from, int count, out double[] values, out string reason)
        {
            values = new double[count];
            reason = null;
            for (int i = 0; i < count; i++)
            {
                if (!double.TryParse(words[from + i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
                    return Bad(key, out reason);
                if (double.IsNaN(values[i]) || double.IsInfinity(values[i]))
                    return Refuse(BadNumberPrefix + key, out reason);
            }
            return true;
        }
    }
}
