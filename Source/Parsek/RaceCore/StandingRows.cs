using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// One effective recording of a standing (design 6.1, <c>REC</c>). A board is checked from these
    /// rows alone; the proofs of the two payload files are in the tree file.
    /// </summary>
    internal sealed class StandingRecording
    {
        internal string Id;
        internal string TreeId;
        internal double StartUT;
        internal double EndUT;
        /// <summary>The hash name of its trajectory file.</summary>
        internal string Prec;
        /// <summary>The hash name of its ghost snapshot; null when the flight has none.</summary>
        internal string Ghost;
        /// <summary>The layout of the SHARED trajectory file.</summary>
        internal int FormatVersion;
        internal int SchemaGeneration;
        /// <summary>The name of the place it was launched from; null for a flight that does not begin at a launch.</summary>
        internal string LaunchSite;
        /// <summary>Cheat, debug and test tools used while it was flown (<c>TOOL</c>).</summary>
        internal readonly List<StandingMark> Tools = new List<StandingMark>();
        /// <summary>Parts outside the counted sets on its path (<c>UNCOUNTED</c>).</summary>
        internal readonly List<StandingMark> Uncounted = new List<StandingMark>();
    }

    /// <summary>A tree file of a standing (<c>TREE</c>).</summary>
    internal struct StandingTree
    {
        internal string Id;
        internal string Hash;
        internal string Proof;
    }

    /// <summary>
    /// One time a player reached a once-ever stock milestone. A player has more than one row for a
    /// milestone after a rewind and an earlier flight that reached it again.
    /// </summary>
    internal struct StandingMilestone
    {
        /// <summary>As the ledger spells it (<see cref="LadderMilestone.StockIds"/>).</summary>
        internal string MilestoneId;
        internal double UT;
        /// <summary>The flight that shows it; empty when no recording ran.</summary>
        internal string RecordingId;
        /// <summary>The share number of the player's first standing with this date.</summary>
        internal int Since;
        /// <summary>Of a docking: the flight's record has the docked ship in orbit at that moment.</summary>
        internal bool InOrbit;
        /// <summary>The way to the body when nobody flew the ship then; null for any other date.</summary>
        internal CoastToBody Coast;
    }

    /// <summary>
    /// A row that takes the score from every date at or after its own. Its kind is kept as the text it
    /// was written as: a kind this build does not know marks the date all the same, so an older build
    /// never scores what a newer one does not.
    /// </summary>
    internal struct StandingMark
    {
        /// <summary>The tool's kind, the uncounted part's <c>why</c>, or the save mark's kind.</summary>
        internal string MarkKind;
        /// <summary>The tool's detail or the part's name; may be null.</summary>
        internal string Detail;
        internal double UT;
    }

    /// <summary>A milestone date that a button or a command of KSP's debug menu made (<c>DEBUG_COMPLETION</c>). The board drops it.</summary>
    internal struct StandingDebugCompletion
    {
        /// <summary>As <see cref="StandingMilestone.MilestoneId"/>.</summary>
        internal string MilestoneId;
        internal double UT;
    }

    /// <summary>A vessel a flight left in the world, and how long it stood there (<c>L</c>). One row at most for a flight.</summary>
    internal struct StandingLeftover
    {
        internal string RecordingId;
        /// <summary>The flight's end.</summary>
        internal double FromUT;
        /// <summary>Null while it still stands.</summary>
        internal double? UntilUT;
        /// <summary>Stock's name of the vessel's type, for its map icon; null when it is not known.</summary>
        internal string TypeName;
        /// <summary>What other ships broke off it since, in the order of the dates; null for nothing.</summary>
        internal List<StandingLoss> Lost;

        internal static int Compare(StandingLeftover a, StandingLeftover b)
        {
            return string.CompareOrdinal(a.RecordingId, b.RecordingId);
        }
    }

    /// <summary>Parts that a standing vessel lost at one date, by their numbers in the shared craft (<c>lost</c>).</summary>
    internal struct StandingLoss
    {
        internal double UT;
        internal List<uint> Parts;
    }

    /// <summary>A flag planted during a flight (<c>F</c>). Its texts are as the player typed them, line ends too.</summary>
    internal struct StandingFlag
    {
        internal string RecordingId;
        internal string SiteName;
        /// <summary>The one place where a kerbal's name is shared (design 4.3).</summary>
        internal string PlacedBy;
        internal string Plaque;
        /// <summary>The texture's path in the writer's install.</summary>
        internal string FlagUrl;
        internal string BodyName;
        internal double Latitude;
        internal double Longitude;
        internal double Altitude;
        /// <summary>Relative to the surface: x, y, z, w.</summary>
        internal double[] Rotation;
        internal double UT;
        /// <summary>When it was taken away; null while it stands.</summary>
        internal double? PickupUT;

        internal static int Compare(StandingFlag a, StandingFlag b)
        {
            int order = string.CompareOrdinal(a.RecordingId, b.RecordingId);
            order = order != 0 ? order : a.UT.CompareTo(b.UT);
            order = order != 0 ? order : a.Latitude.CompareTo(b.Latitude);
            return order != 0 ? order : a.Longitude.CompareTo(b.Longitude);
        }
    }

    /// <summary>
    /// One mission a player flies in a loop (<c>LOOP</c>, design 6.1, 7.7), from <see cref="FromUT"/> up to
    /// <see cref="UntilUT"/>. A changed loop is a new row, and the one before it keeps the date of the change, so an
    /// old date shows what flew then. Of two kinds. The plain one is the flown flight again: launch number n (from 0)
    /// leaves at <see cref="FirstUT"/> + n x <see cref="EverySeconds"/> and shows it from <see cref="StartUT"/> on. The
    /// listed one (<see cref="IsListed"/>) says each launch by itself (<see cref="Launches"/>), in one of a few
    /// <see cref="LoopWays"/>, and leaves the plain one's four fields empty. A plain row is shared once; a listed one again
    /// when its launches run low (<see cref="LoopLaunches"/>), never once for each launch.
    /// </summary>
    internal sealed class StandingLoop
    {
        internal string TreeId;
        internal double FirstUT;
        internal double EverySeconds;
        /// <summary>The recorded date each launch begins with.</summary>
        internal double StartUT;
        internal double FromUT;
        /// <summary>When it was turned off, changed or deleted; null while it flies.</summary>
        internal double? UntilUT;
        /// <summary>Which of the ships that fly one listed loop at the same time: a flight longer than the time between two
        /// launches has several under way, each with a row of its own (<c>number</c>); 0 for the first or only one.</summary>
        internal int Number;
        internal readonly List<StandingLoopShip> Ships = new List<StandingLoopShip>();
        internal readonly List<StandingLoopWay> LoopWays = new List<StandingLoopWay>();
        /// <summary>In order of date, one over before the next leaves.</summary>
        internal readonly List<StandingLoopLaunch> Launches = new List<StandingLoopLaunch>();
        /// <summary>The parts that no launch of a listed loop shows; for each recording one at most.</summary>
        internal readonly List<StandingLoopHides> Hides = new List<StandingLoopHides>();

        internal bool IsListed => Launches.Count > 0;

        /// <summary>The first launch it tells of.</summary>
        internal double FirstLaunchUT => IsListed ? Launches[0].UT : FirstUT;

        /// <summary>Every recording it shows.</summary>
        internal IEnumerable<string> RecordingIds()
        {
            foreach (StandingLoopShip ship in Ships)
                yield return ship.RecordingId;
            foreach (StandingLoopWay way in LoopWays)
                foreach (StandingLoopWayShip ship in way.Ships)
                    yield return ship.RecordingId;
        }

        /// <summary>The parts of a recording that its launches do not show; null for none.</summary>
        internal List<uint> HiddenPartsOf(string recordingId) => Hides.Find(h => h.RecordingIds.Contains(recordingId))?.Parts;

        internal static int Compare(StandingLoop a, StandingLoop b)
        {
            int order = string.CompareOrdinal(a.TreeId, b.TreeId);
            if (order == 0)
                order = a.FromUT.CompareTo(b.FromUT);
            return order != 0 ? order : a.Number.CompareTo(b.Number);
        }

        /// <summary>What at most one row that has not ended tells of.</summary>
        internal string Key => KeyOf(TreeId, Number);

        internal static string KeyOf(string treeId, int number)
            => number == 0 ? treeId : treeId + "#" + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>One recording of a looped mission and the part of it each launch shows (<c>SHIP</c>), in recorded dates.</summary>
    internal struct StandingLoopShip
    {
        internal string RecordingId;
        internal double StartUT;
        internal double EndUT;
        /// <summary>How long the ship is drawn on where its recording left it: <see cref="EndUT"/>, or later.</summary>
        internal double DrawnUntilUT;
    }

    /// <summary>Parts that were there in the flown flight and are none of the ship's (<c>HIDES</c>): while it is docked on its way,
    /// its recording has the station too, which stands there by itself.</summary>
    internal sealed class StandingLoopHides
    {
        internal readonly List<string> RecordingIds = new List<string>();
        /// <summary>By the numbers they have in the shared craft, from the lowest.</summary>
        internal readonly List<uint> Parts = new List<uint>();
    }

    /// <summary>
    /// One launch of a listed loop (<c>LAUNCH</c>): at <see cref="UT"/> + s the ships are where <see cref="Way"/> says for
    /// s, all turned by <see cref="TurnDegrees"/> eastward about the axis of the body they are at.
    /// </summary>
    internal sealed class StandingLoopLaunch
    {
        internal double UT;
        internal double TurnDegrees;
        /// <summary>Which of <see cref="StandingLoop.LoopWays"/>.</summary>
        internal int Way;
        /// <summary>Orbits this launch flies in place of recorded ones, which the parts of the way name by their place here.
        /// They are read at the recorded dates too; their first and last dates are not told.</summary>
        internal readonly List<OrbitSegment> Orbits = new List<OrbitSegment>();
        /// <summary>How what was recorded at a body is turned before that, into the tilted orbit of a station there. A flight that is
        /// at a body twice may have several there, and the part says which (<see cref="StandingLoopPart.Tilt"/>). Not for <see cref="Orbits"/>, which are flown as they are.</summary>
        internal readonly List<StandingLoopTilt> Tilts = new List<StandingLoopTilt>();
        /// <summary>By recording: where the ship flies faster or slower, in dates of the game. The seconds of its parts are those of
        /// its own clock then.</summary>
        internal readonly Dictionary<string, List<StationHurry>> Hurries = new Dictionary<string, List<StationHurry>>(System.StringComparer.Ordinal);

        /// <summary>By recording: where the ship begins to go round an orbit beside it, in dates of the game.</summary>
        internal readonly Dictionary<string, ShipAside> Asides = new Dictionary<string, ShipAside>(System.StringComparer.Ordinal);

        internal ShipAside? AsideOf(string recordingId) => Asides.TryGetValue(recordingId, out ShipAside of) ? of : (ShipAside?)null;

        internal List<StationHurry> HurriesOf(string recordingId) => Hurries.TryGetValue(recordingId, out List<StationHurry> of) ? of : null;

        /// <summary>The date at which the clock of a ship has run so many seconds from the launch on.</summary>
        internal double WhenAt(StandingLoopWayShip ship, double seconds) => StationHurry.WhenAt(HurriesOf(ship.RecordingId), UT + seconds);
    }

    /// <summary>A turn by <see cref="Degrees"/> about an axis through the middle of a body, right-handed, in the frame of the
    /// orbits (<c>tilt</c> of a <c>LAUNCH</c>).</summary>
    internal struct StandingLoopTilt
    {
        internal string BodyName;
        internal double AxisLatitude, AxisLongitude, Degrees;
    }

    /// <summary>How launches fly (<c>WAY</c>): which recordings, and which part of each when. Many launches share one.</summary>
    internal sealed class StandingLoopWay
    {
        internal readonly List<StandingLoopWayShip> Ships = new List<StandingLoopWayShip>();

        /// <summary>The highest <see cref="StandingLoopPart.Tilt"/> of a part.</summary>
        internal int MostTilt
        {
            get
            {
                int most = 0;
                foreach (StandingLoopWayShip ship in Ships)
                    foreach (StandingLoopPart part in ship.Parts)
                        most = System.Math.Max(most, part.Tilt);
                return most;
            }
        }

        /// <summary>When nothing of a launch is drawn any more.</summary>
        internal double OverUT(StandingLoopLaunch launch)
        {
            double ut = launch.UT;
            foreach (StandingLoopWayShip ship in Ships)
                ut = System.Math.Max(ut, launch.WhenAt(ship, ship.Parts[ship.Parts.Count - 1].UntilSeconds));
            return ut;
        }
    }

    /// <summary>One recording of a way (<c>SHIP</c>). Between two parts, and outside them, it is not drawn.</summary>
    internal sealed class StandingLoopWayShip
    {
        internal string RecordingId;
        internal readonly List<StandingLoopPart> Parts = new List<StandingLoopPart>();
        /// <summary>The stations it is drawn from for some of the parts.</summary>
        internal readonly List<StandingLoopBeside> Besides = new List<StandingLoopBeside>();
    }

    /// <summary>
    /// For <see cref="Seconds"/> from <see cref="AfterSeconds"/> after the launch on, the ship is where its recording had it
    /// round its body from <see cref="RecordedUT"/> on: in space, not over the ground, and turned.
    /// </summary>
    internal struct StandingLoopPart
    {
        internal double AfterSeconds;
        internal double RecordedUT;
        internal double Seconds;
        /// <summary>Beside the turn of the launch.</summary>
        internal double TurnDegrees;
        /// <summary>It stays at <see cref="RecordedUT"/> and goes round with the ground, from the turn it begins with on.</summary>
        internal bool Stands;
        /// <summary>With <see cref="Stands"/>: it hangs in space at that place, of the recording or of <see cref="Orbit"/>, while
        /// the ground turns on.</summary>
        internal bool InSpace;
        /// <summary>Which of the launch's orbits it flies in place of the recording; -1 for the recording itself.</summary>
        internal int Orbit;
        /// <summary>Which of the ship's <see cref="StandingLoopWayShip.Besides"/> it is drawn from in place of its own path, from 1;
        /// 0 for none. With <see cref="Stands"/> it is docked there.</summary>
        internal int Beside;
        /// <summary>Which of the turns its launch has at the body (<see cref="StandingLoopLaunch.Tilts"/>), from 0.</summary>
        internal int Tilt;

        internal double UntilSeconds => AfterSeconds + Seconds;
    }
}
