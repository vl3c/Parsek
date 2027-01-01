using System;
using System.Globalization;

namespace Parsek
{
    // A ship beside a station of its own player (StandingLoopBeside), in the SHIP of a WAY:
    //   BESIDE
    //   {
    //     recordingId = <the flight that left the station there; may be missing>
    //     orbit = <the place of the station's orbit among the launch's own, from 0>
    //     clock = ship (the station goes by the ship's clock; missing for the game's)
    //     from = <the number of the BESIDE it comes over from, one before this; missing for its own path>
    //     comes = <recorded date> <recorded date>
    //     leaves = <recorded date> <recorded date>
    //     then = <the station's orbit when the ship was recorded, as an orbit of the launch> <x> <y> <z beside it>
    //     slides = <recorded date> <recorded date> (over to where "then" has it; missing for a ship that is there all the time)
    //     slidesBack = <recorded date> <recorded date> (from there to its own path; at most one of the two)
    //     circlesAside = <x> <y> <z> <x> <y> <z> (it circles as far beside its own path as the second place is from the first, in the frame of
    //             "then": from the station to there between the dates of "slides", back from there between those of "slidesBack")
    //     wayIn = <recorded date of the meeting> <radius> (with "slides": its path is moved over by this rule in place of a plain slide, and it
    //             is taken no lower than that; StationWayIn)
    //     ahead = <seconds> (how far after the ship's clock "then" is moved to where the station is; missing for 0)
    //     at = <recorded date> <x> <y> <z> <the ship's attitude beside the station's: x y z w>
    //     along = <recorded date> <x away from the planet> <y forward> <z out of the plane of the station's orbit>
    //   }
    // A part drawn from it has a sixth word, the number of the BESIDE from 1; with an orbit as its fifth, the samples of the
    // recording lie on that. A build that knows no such word leaves out the
    // row, and the flight is shown once there, as it is for every loop it cannot read. One that knows it and not "along" reads the
    // row and has the ship come straight over to the first "at".
    internal static partial class StandingCodec
    {
        internal const string NodeLoopBeside = "BESIDE";
        internal const string KeyComes = "comes";
        internal const string KeyLeaves = "leaves";
        internal const string KeyThen = "then";
        internal const string KeySlides = "slides";
        internal const string KeySlidesBack = "slidesBack";
        internal const string KeyCirclesAside = "circlesAside";
        internal const string KeyWayIn = "wayIn";
        internal const string KeyAhead = "ahead";
        internal const string KeyAt = "at";
        internal const string KeyAlong = "along";
        internal const string KeyClock = "clock";
        internal const string KeyFrom = "from";
        private const string ClockOfShip = "ship";
        internal const int MaxLoopBesides = 20;
        internal const int MaxLoopPlaces = 1000;
        /// <summary>No ship is told beside a station from farther away.</summary>
        internal const double MaxLoopPlaceMeters = 100000.0;

        private static void AddBesides(ConfigNode ship, StandingLoopWayShip of)
        {
            foreach (StandingLoopBeside beside in of.Besides)
            {
                ConfigNode node = ship.AddNode(NodeLoopBeside);
                if (beside.RecordingId != null)
                    node.AddValue(KeyRecordingId, beside.RecordingId);
                node.AddValue(KeyOrbit, Number(beside.Orbit));
                if (beside.ByShipsClock)
                    node.AddValue(KeyClock, ClockOfShip);
                if (beside.From > 0)
                    node.AddValue(KeyFrom, Number(beside.From));
                if (beside.ComesFromUT.HasValue)
                    node.AddValue(KeyComes, Number(beside.ComesFromUT.Value) + " " + Number(beside.ComesUntilUT.Value));
                if (beside.LeavesFromUT.HasValue)
                    node.AddValue(KeyLeaves, Number(beside.LeavesFromUT.Value) + " " + Number(beside.LeavesUntilUT.Value));
                if (beside.Then.HasValue)
                    node.AddValue(KeyThen, string.Join(" ", TextOf(beside.Then.Value), Number(Rounded(beside.ThenX)), Number(Rounded(beside.ThenY)), Number(Rounded(beside.ThenZ))));
                if (beside.SlidesFromUT.HasValue)
                    node.AddValue(beside.SlidesBack ? KeySlidesBack : KeySlides, Number(beside.SlidesFromUT.Value) + " " + Number(beside.SlidesUntilUT.Value));
                if (beside.Aside.HasValue)
                    node.AddValue(KeyCirclesAside, TextOf(beside.Aside.Value.From) + " " + TextOf(beside.Aside.Value.To));
                if (beside.WayIn.HasValue)
                    node.AddValue(KeyWayIn, Number(beside.WayIn.Value.MeetingUT) + " " + Number(beside.WayIn.Value.LowestRadius));
                if (beside.AheadSeconds.HasValue)
                    node.AddValue(KeyAhead, Number(Rounded(beside.AheadSeconds.Value)));
                foreach (StandingLoopPlace p in beside.Places)
                    node.AddValue(KeyAt, string.Join(" ", Number(Rounded(p.RecordedUT)), Number(Rounded(p.X)), Number(Rounded(p.Y)), Number(Rounded(p.Z)),
                        Short(p.RotationX), Short(p.RotationY), Short(p.RotationZ), Short(p.RotationW)));
                foreach (StandingLoopPlace p in beside.Along)
                    node.AddValue(KeyAlong, string.Join(" ", Number(Rounded(p.RecordedUT)), Number(Rounded(p.X)), Number(Rounded(p.Y)), Number(Rounded(p.Z))));
            }
        }

        // A tenth of a millimetre and of a millisecond: a date and a place take a third of the bytes then.
        private static double Rounded(double value) => Math.Round(value, 4);

        private static string Short(float value) => Math.Round(value, 5).ToString("R", CultureInfo.InvariantCulture);

        /// <param name="orbits">How many orbits of its launch the way has named so far.</param>
        private static bool TryReadBesides(ConfigNode node, StandingLoopWayShip ship, ref int orbits, out string reason)
        {
            reason = null;
            foreach (ConfigNode of in Rows(node, NodeLoopBeside))
            {
                var beside = new StandingLoopBeside();
                if (ship.Besides.Count == MaxLoopBesides)
                    return Bad(NodeLoopBeside, out reason);
                if (of.HasValue(KeyRecordingId) && !TryReadId(of, KeyRecordingId, out beside.RecordingId, out reason))
                    return false;
                if (!RaceLinkCodec.TryReadInt(of, KeyOrbit, out beside.Orbit, out reason))
                    return false;
                if (beside.Orbit < 0 || beside.Orbit >= MaxLoopOrbits)
                    return Bad(KeyOrbit, out reason);
                orbits = Math.Max(orbits, beside.Orbit + 1);
                beside.ByShipsClock = of.HasValue(KeyClock);
                if (beside.ByShipsClock && of.GetValue(KeyClock) != ClockOfShip)
                    return Bad(KeyClock, out reason);
                if (of.HasValue(KeyFrom) && !RaceLinkCodec.TryReadInt(of, KeyFrom, out beside.From, out reason))
                    return false;
                if (of.HasValue(KeyFrom) && (beside.From < 1 || beside.From > ship.Besides.Count || !of.HasValue(KeyComes)))
                    return Bad(KeyFrom, out reason);
                if (!TryReadBetween(of, KeyComes, out beside.ComesFromUT, out beside.ComesUntilUT, out reason)
                    || !TryReadBetween(of, KeyLeaves, out beside.LeavesFromUT, out beside.LeavesUntilUT, out reason))
                    return false;
                if (of.HasValue(KeyThen) && !TryReadThen(of.GetValue(KeyThen), beside, out reason))
                    return false;
                beside.SlidesBack = of.HasValue(KeySlidesBack);
                string slides = beside.SlidesBack ? KeySlidesBack : KeySlides;
                if (!TryReadBetween(of, slides, out beside.SlidesFromUT, out beside.SlidesUntilUT, out reason))
                    return false;
                if (beside.SlidesFromUT.HasValue && (!beside.Then.HasValue || (beside.SlidesBack && of.HasValue(KeySlides))))
                    return Bad(slides, out reason);
                if (of.HasValue(KeyCirclesAside) && !TryReadAside(of.GetValue(KeyCirclesAside), beside, out reason))
                    return false;
                if (of.HasValue(KeyWayIn) && !TryReadWayIn(of.GetValue(KeyWayIn), beside, out reason))
                    return false;
                if (of.HasValue(KeyAhead))
                {
                    if (!TryReadNumbers(KeyAhead, of.GetValue(KeyAhead).Split(' '), 0, 1, out double[] ahead, out reason))
                        return false;
                    if (!beside.Then.HasValue || RacePayloadLimits.IsBad(ahead[0]))
                        return Bad(KeyAhead, out reason);
                    beside.AheadSeconds = ahead[0];
                }
                foreach (string text in of.GetValues(KeyAt))
                {
                    string[] words = text.Split(' ');
                    if (words.Length != 8 || beside.Places.Count == MaxLoopPlaces)
                        return Bad(KeyAt, out reason);
                    if (!TryReadNumbers(KeyAt, words, 0, 8, out double[] n, out reason))
                        return false;
                    double turned = n[4] * n[4] + n[5] * n[5] + n[6] * n[6] + n[7] * n[7];
                    if ((beside.Places.Count > 0 && !(n[0] > beside.Places[beside.Places.Count - 1].RecordedUT))
                        || !(n[1] * n[1] + n[2] * n[2] + n[3] * n[3] <= MaxLoopPlaceMeters * MaxLoopPlaceMeters) || !(turned > 0.9 && turned < 1.1))
                        return Bad(KeyAt, out reason);
                    beside.Places.Add(new StandingLoopPlace
                    {
                        RecordedUT = n[0], X = n[1], Y = n[2], Z = n[3], RotationX = (float)n[4], RotationY = (float)n[5], RotationZ = (float)n[6], RotationW = (float)n[7],
                    });
                }
                if (!TryReadAlong(of, beside, out reason))
                    return false;
                // Without a place beside the station it must be on its own path, moved with the station's.
                if (beside.Places.Count == 0 && beside.Along.Count == 0 && !(beside.Then.HasValue && beside.ComesFromUT.HasValue))
                    return Refuse(RaceLinkCodec.MissingPrefix + KeyAt, out reason);
                ship.Besides.Add(beside);
            }
            return true;
        }

        private static bool TryReadWayIn(string text, StandingLoopBeside beside, out string reason)
        {
            string[] words = text.Split(' ');
            if (words.Length != 2)
                return Bad(KeyWayIn, out reason);
            if (!TryReadNumbers(KeyWayIn, words, 0, 2, out double[] n, out reason))
                return false;
            if (!beside.SlidesFromUT.HasValue || beside.SlidesBack || beside.Aside.HasValue || !(n[0] > beside.SlidesFromUT.Value)
                || !(n[1] > 0.0) || RacePayloadLimits.IsBad(n[1]))
                return Bad(KeyWayIn, out reason);
            beside.WayIn = new StationWayIn { MeetingUT = n[0], LowestRadius = n[1] };
            return true;
        }

        private static bool TryReadAlong(ConfigNode node, StandingLoopBeside beside, out string reason)
        {
            reason = null;
            foreach (string text in node.GetValues(KeyAlong))
            {
                string[] words = text.Split(' ');
                if (words.Length != 4 || beside.Along.Count == MaxLoopPlaces)
                    return Bad(KeyAlong, out reason);
                if (!TryReadNumbers(KeyAlong, words, 0, 4, out double[] n, out reason))
                    return false;
                if (RacePayloadLimits.IsBad(n[1]) || RacePayloadLimits.IsBad(n[2]) || RacePayloadLimits.IsBad(n[3])
                    || (beside.Along.Count > 0 && !(n[0] > beside.Along[beside.Along.Count - 1].RecordedUT)))
                    return Bad(KeyAlong, out reason);
                beside.Along.Add(new StandingLoopPlace { RecordedUT = n[0], X = n[1], Y = n[2], Z = n[3], RotationW = 1f });
            }
            return beside.Along.Count != 1 || Bad(KeyAlong, out reason);
        }

        private static bool TryReadThen(string text, StandingLoopBeside beside, out string reason)
        {
            string[] words = text.Split(' ');
            int orbit = words.Length - 3;
            if (orbit < 1)
                return Bad(KeyThen, out reason);
            if (!TryReadNumbers(KeyThen, words, orbit, 3, out double[] n, out reason) || !TryReadLaunchOrbit(string.Join(" ", words, 0, orbit), out OrbitSegment then, out reason))
                return false;
            if (RacePayloadLimits.IsBad(n[0]) || RacePayloadLimits.IsBad(n[1]) || RacePayloadLimits.IsBad(n[2]))
                return Refuse(BadNumberPrefix + KeyThen, out reason);
            beside.Then = then;
            beside.ThenX = n[0];
            beside.ThenY = n[1];
            beside.ThenZ = n[2];
            return true;
        }

        private static string TextOf(Vector3d place) => Number(Rounded(place.x)) + " " + Number(Rounded(place.y)) + " " + Number(Rounded(place.z));

        private static bool TryReadAside(string text, StandingLoopBeside beside, out string reason)
        {
            string[] words = text.Split(' ');
            if (words.Length != 6 || !beside.SlidesFromUT.HasValue)
                return Bad(KeyCirclesAside, out reason);
            if (!TryReadNumbers(KeyCirclesAside, words, 0, 6, out double[] n, out reason))
                return false;
            foreach (double number in n)
                if (RacePayloadLimits.IsBad(number))
                    return Refuse(BadNumberPrefix + KeyCirclesAside, out reason);
            Vector3d from = new Vector3d(n[0], n[1], n[2]), to = new Vector3d(n[3], n[4], n[5]);
            beside.Aside = new StationAside(from, to);
            return (from.magnitude > 1.0 && to.magnitude > 1.0) || Bad(KeyCirclesAside, out reason);
        }

        private static bool TryReadBetween(ConfigNode node, string key, out double? from, out double? until, out string reason)
        {
            from = until = null;
            reason = null;
            if (!node.HasValue(key))
                return true;
            string[] words = node.GetValue(key).Split(' ');
            if (words.Length != 2)
                return Bad(key, out reason);
            if (!TryReadNumbers(key, words, 0, 2, out double[] n, out reason))
                return false;
            from = n[0];
            until = n[1];
            return n[1] > n[0] || Bad(key, out reason);
        }
    }
}
