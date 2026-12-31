using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>A span of game time (seconds), used for the parts of a rival flight that are not
    /// drawn.</summary>
    internal struct RivalUtWindow
    {
        public double StartUT;
        public double EndUT;
    }

    /// <summary>
    /// What a rival's tree file says about one recorded flight: everything the lane needs before
    /// the trajectory file is opened. A plain value; <see cref="RivalFlight"/> keeps its own copy.
    /// </summary>
    internal struct RivalFlightHeader
    {
        /// <summary>The rival who flew it (the race player id). Required.</summary>
        public string PlayerId;
        /// <summary>The recording id in the rival's own save. Required, and never assumed to differ
        /// from an id of this save: a copied save carries the same ids.</summary>
        public string RecordingId;
        public string TreeId;
        public string VesselName;
        public int RecordingFormatVersion;
        public double StartUT;
        public double EndUT;

        /// <summary>False when this install cannot draw the flight (a missing body, a newer format);
        /// <see cref="UnplayableReason"/> says why.</summary>
        public bool Playable;
        public string UnplayableReason;

        public bool IsDebris;
        /// <summary>The flight came off another one through a decoupler (the tree file names a parent
        /// anchor). An own ghost of that kind is hidden where its own samples do not cover the time.</summary>
        public bool ParentAnchored;
        public TerminalState? TerminalStateValue;
        /// <summary>A Destroyed ending that is drawn without the explosion.</summary>
        public bool QuietDestroyedEnd;
        /// <summary>The date another ship took the craft along, before the crash its recording predicts: the flight is over
        /// then and nothing crashes. A loop of it flies as recorded, crash and all, as its owner's does. Null for none.</summary>
        public double? CaughtUT;
        /// <summary>The rival flew the craft on in a later recording, so the ending this row keeps
        /// (often a predicted crash) never happened and must not be played. The rows of the whole
        /// tree decide it (<see cref="LinkedOldTip.Is(Recording, IReadOnlyList{Recording})"/>), so
        /// only the reader of the tree file can fill it.</summary>
        public bool EndIsLinkedOldTip;
        /// <summary>Where the flight ended, when it ended on a surface.</summary>
        public SurfacePosition? TerminalPosition;
        public SurfacePosition? SurfacePos;
        /// <summary>Where on the ground the flight ended; null when the file gives no such place.</summary>
        internal SurfacePosition? EndPlace => TerminalPosition ?? SurfacePos;
        /// <summary>Terrain height under the end, NaN when unknown (as on an own recording).</summary>
        public double TerrainHeightAtEnd;
        public RecordingEndpointPhase EndpointPhase;
        public string EndpointBodyName;

        public string TerminalOrbitBody;
        public double TerminalOrbitSemiMajorAxis;
        public double TerminalOrbitEccentricity;
        public double TerminalOrbitInclination;
        public double TerminalOrbitLAN;
        public double TerminalOrbitArgumentOfPeriapsis;
        public double TerminalOrbitMeanAnomalyAtEpoch;
        public double TerminalOrbitEpoch;

        /// <summary>The date the craft goes that the flight left behind (<see cref="RivalLeftover"/>), after
        /// <see cref="EndUT"/> and finite; null when it leaves none that is shown.</summary>
        public double? LeftoverUntilUT;
        /// <summary>What other ships broke off that craft, in the order of the dates; null for nothing.</summary>
        internal List<StandingLoss> LeftoverLost;
        /// <summary>When the next piece of the same flight begins, where nobody recorded the time between the two
        /// (<see cref="RivalPauses"/>); null for no such pause.</summary>
        public double? GoesOnUT;
        /// <summary>The craft's type as its owner sees it, which is its map icon; null when not known.</summary>
        public VesselType? LeftoverType;

        /// <summary>Where the flight goes on in the next one (<see cref="RivalSeams"/>), as on a <c>Recording</c>: the pieces
        /// of one flight that was cut, and the branch points it began and ended at. Null for none.</summary>
        public string ChainId;
        public int ChainIndex;
        public int ChainBranch;
        public string ParentBranchPointId;
        public string ChildBranchPointId;
        /// <summary>For a flight that ended Destroyed: the branch points at which it came apart there
        /// (<see cref="RivalBreakups"/>). Null for none.</summary>
        public string[] EndSplitIds;
    }

    /// <summary>
    /// The heavy part of a rival flight, decoded from its trajectory and ghost files. The lists are
    /// handed over: the giver keeps no reference and changes nothing afterwards.
    /// </summary>
    internal sealed class RivalFlightPayload
    {
        public List<TrajectoryPoint> Points;
        /// <summary>The recorded segments alone; <see cref="RivalFlight.AttachPayload"/> adds the
        /// coast bridges.</summary>
        public List<OrbitSegment> OrbitSegments;
        /// <summary>Body-fixed and checkpoint sections only: a Relative section is refused.</summary>
        public List<TrackSection> TrackSections;
        public List<PartEvent> PartEvents;
        public ConfigNode GhostVisualSnapshot;
        /// <summary>Stretches the loader could not place: a relative stretch with no body-fixed copy, and
        /// where a decoupled piece's own samples do not cover the time.</summary>
        public List<RivalUtWindow> NotDrawnWindows;
        /// <summary>See <see cref="RivalFlight.MissingParts"/>. Null for none.</summary>
        public List<string> MissingParts;
    }

    /// <summary>How a <see cref="RivalFlight"/> is shown again at another date. The dates are those of the viewer's clock.</summary>
    internal struct RivalMove
    {
        /// <summary>How much later than flown.</summary>
        public double Seconds;
        /// <summary>Nothing of it is drawn before the first and from the second on; infinite for no such limit.</summary>
        public double ShownFromUT;
        public double ShownUntilUT;
        /// <summary>Up to when it stays where the flight left it, which needs no file; null for not at all.</summary>
        public double? DrawnUntilUT;
        /// <summary>For a launch told by itself: how it flies, and this ship's part of it, in place of
        /// <see cref="Seconds"/> and <see cref="DrawnUntilUT"/>. Null for the flight moved in time and nothing else.</summary>
        public StandingLoopLaunch Told;
        public StandingLoopWayShip Flies;
        /// <summary>With <see cref="Told"/>: every ship of that launch. Null for not known.</summary>
        public StandingLoopWay Way;
        /// <summary>With <see cref="Told"/>: the parts that are not drawn; null for none.</summary>
        public List<uint> Hides;
    }

    /// <summary>
    /// One rival's recorded flight, as the ghost playback engine reads it. Design 15.5: a rival's
    /// flight is never a <c>Recording</c>, so no method that takes one (the store, the ledger, the
    /// CommNet and spawn code) can be handed it. The header is set at construction, the payload is
    /// attached once, and nothing changes afterwards.
    ///
    /// <para>
    /// The answers a rival gives differently from an own recording are fixed here, each with its
    /// reason beside the member. Two more things are decided here because nothing downstream can:
    /// the id playback sees (<see cref="RecordingId"/>) is the pair of recording and player, and an
    /// unrecorded coast is bridged or left undrawn at attach (<see cref="RivalCoastHoles"/>),
    /// because <see cref="CoastBridgePlayback"/> bridges a <c>Recording</c> only.
    /// </para>
    /// </summary>
    internal sealed partial class RivalFlight : IOrbitsJoinPoints, IStandsPastItsFlight
    {
        internal const string LogTag = "RivalLane";

        internal const string RefusedAlreadyAttached = "already-attached";
        internal const string RefusedNoPayload = "no-payload";
        internal const string RefusedUnplayable = "unplayable";
        internal const string RefusedRelativeSection = "relative-section";
        internal const string LogPrefixUnplayable = "Flight unplayable:";

        private readonly RivalFlightHeader header;
        private readonly string playbackId;
        private bool attached;
        private string loadFailure;
        private double startUT;
        private double endUT;
        private double flightEndUT;
        // Where the orbit of what the flight left begins; NaN for none.
        private double leftoverFromUT = double.NaN;
        // Past its end it is on the ground, at its last sample.
        private bool standsOnTheGround;
        private readonly RivalFlight copyOf;
        private readonly double shownFromUT = double.NegativeInfinity;
        private readonly double shownUntilUT = double.PositiveInfinity;

        // Empty, never null, until the payload is attached: the engine reads the lists of an entry
        // it is about to skip.
        private List<TrajectoryPoint> points = new List<TrajectoryPoint>();
        private List<OrbitSegment> orbitSegments = new List<OrbitSegment>();
        // Without the orbit of what the flight left, and how many of the windows are not of that either.
        private List<OrbitSegment> flownOrbits;
        private int flownNotDrawn;
        private List<TrackSection> trackSections = new List<TrackSection>();
        private List<PartEvent> partEvents = new List<PartEvent>();
        // Without what happened to the craft after the flight: a copy at another date begins whole.
        private List<PartEvent> flownEvents;
        private readonly List<FlagEvent> flagEvents = new List<FlagEvent>();
        // In order of time, no two of them overlapping.
        private List<RivalUtWindow> notDrawnWindows = new List<RivalUtWindow>();
        private ConfigNode ghostVisualSnapshot;
        private IReadOnlyList<string> missingParts = new string[0];

        internal RivalFlight(RivalFlightHeader header)
        {
            if (string.IsNullOrEmpty(header.PlayerId))
                throw new ArgumentException("a rival flight needs its player id", nameof(header));
            if (string.IsNullOrEmpty(header.RecordingId))
                throw new ArgumentException("a rival flight needs its recording id", nameof(header));
            this.header = header;
            playbackId = header.RecordingId + "/" + header.PlayerId;
            LaunchUT = startUT = header.StartUT;
            flightEndUT = header.EndUT;
            shownUntilUT = header.CaughtUT ?? double.PositiveInfinity;
            // How it gets through a pause its files say: until they are open the date alone, so that they are opened.
            endUT = Math.Max(flightEndUT, header.LeftoverUntilUT ?? header.GoesOnUT ?? flightEndUT);
        }

        /// <summary>
        /// The flight once more at another date: the same places over the ground and the same orbits, later, or a launch
        /// that is told by itself (<see cref="RivalMove.Told"/>, RivalFlight.Launch.cs). Which
        /// date is asked for is <see cref="RivalLoopShip"/>'s to say; to the engine it is a flight like any other,
        /// that is flown once. Before the flight has its payload the copy has none either, and never gets one: a
        /// new copy is made then.
        /// </summary>
        /// <param name="over">The copy it takes the place of, whose lists are written over so that a fast clock
        /// leaves no garbage behind; nobody may read it any more. Null for none.</param>
        /// <param name="flights">Where a station that the ship docks with is found; null for nowhere.</param>
        /// <param name="number">Of the ship (<see cref="RivalLoopShip.Number"/>): several copies are flown at once then.</param>
        internal RivalFlight MovedCopy(RivalMove move, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, RivalFlight over = null, int number = 0, FlightOf flights = null)
        {
            if (copyOf != null)
                throw new InvalidOperationException("a copy is made of the flight itself");
            return new RivalFlight(this, move, bodies, over, number, flights);
        }

        private RivalFlight(RivalFlight flown, RivalMove move, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, RivalFlight over, int number, FlightOf flights)
        {
            double by = move.Seconds;
            bool isTold = move.Flies != null;
            copyOf = flown;
            header = isTold ? LaunchHeader(flown.header, move, bodies) : flown.header;
            header.LeftoverUntilUT = move.DrawnUntilUT;
            // The next launch of the piece after this one is not the one its flight went on in.
            header.GoesOnUT = null;
            // The same for every date: the map keeps one vessel for it, and nothing that is kept by this id
            // outlives the ghost, which goes with each copy.
            playbackId = flown.playbackId + CopySuffix + (number > 0 ? number.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");
            shownFromUT = move.ShownFromUT;
            shownUntilUT = move.ShownUntilUT;
            if (isTold)
            {
                startUT = header.StartUT;
                endUT = flightEndUT = header.EndUT;
                LaunchUT = LaunchUTOf(flown.LaunchUT, move) ?? startUT;
                if (!flown.attached)
                    return;
                WriteLaunch(flown, move, bodies, over, flights);
                ghostVisualSnapshot = flown.ghostVisualSnapshot;
                missingParts = flown.missingParts;
                attached = true;
                return;
            }
            header.StartUT += by;
            header.EndUT += by;
            header.TerminalOrbitEpoch += by;
            startUT = flown.startUT + by;
            LaunchUT = flown.LaunchUT + by;
            flightEndUT = flown.flightEndUT + by;
            endUT = Math.Max(flightEndUT, move.DrawnUntilUT ?? flightEndUT);
            if (!flown.attached)
                return;

            points = Moved(flown.points, over?.points, by, MovedPoint);
            orbitSegments = Moved(flown.flownOrbits, over?.orbitSegments, by, MovedOrbit);
            partEvents = Moved(flown.flownEvents, over?.partEvents, by, MovedEvent);
            notDrawnWindows = Moved(flown.notDrawnWindows, over?.notDrawnWindows, by, MovedWindow);
            notDrawnWindows.RemoveRange(flown.flownNotDrawn, notDrawnWindows.Count - flown.flownNotDrawn);
            var sections = new List<TrackSection>(flown.trackSections.Count);
            for (int i = 0; i < flown.trackSections.Count; i++)
            {
                TrackSection section = flown.trackSections[i];
                TrackSection old = over != null && i < over.trackSections.Count ? over.trackSections[i] : default(TrackSection);
                section.startUT += by;
                section.endUT += by;
                section.frames = Moved(section.frames, old.frames, by, MovedPoint);
                section.bodyFixedFrames = Moved(section.bodyFixedFrames, old.bodyFixedFrames, by, MovedPoint);
                section.checkpoints = Moved(section.checkpoints, old.checkpoints, by, MovedOrbit);
                sections.Add(section);
            }
            trackSections = sections;
            ghostVisualSnapshot = flown.ghostVisualSnapshot;
            missingParts = flown.missingParts;
            attached = true;
            if (header.LeftoverUntilUT.HasValue && endUT > flightEndUT)
                AddLeftover(bodies);
        }

        internal const string CopySuffix = "/again";

        private static readonly Func<TrajectoryPoint, double, TrajectoryPoint> MovedPoint = (point, by) => { point.ut += by; return point; };
        private static readonly Func<PartEvent, double, PartEvent> MovedEvent = (evt, by) => { evt.ut += by; return evt; };
        private static readonly Func<RivalUtWindow, double, RivalUtWindow> MovedWindow = (window, by) =>
        {
            window.StartUT += by;
            window.EndUT += by;
            return window;
        };
        // Its elements are those of the stars, so it is over the same ground after whole turns of the body only.
        private static readonly Func<OrbitSegment, double, OrbitSegment> MovedOrbit = (orbit, by) =>
        {
            orbit.startUT += by;
            orbit.endUT += by;
            orbit.epoch += by;
            return orbit;
        };

        private static List<T> Moved<T>(List<T> from, List<T> into, double by, Func<T, double, T> moved)
        {
            if (from == null)
                return null;
            if (into == null)
                into = new List<T>(from.Count);
            into.Clear();
            for (int i = 0; i < from.Count; i++)
                into.Add(moved(from[i], by));
            return into;
        }

        /// <summary>The flight this is a copy of at another date (<see cref="MovedCopy"/>); null for a flight itself.</summary>
        internal RivalFlight CopyOf => copyOf;

        /// <summary>False outside the dates a copy is shown at. A flight itself has one only when it was called off (<see cref="RivalFlightHeader.CaughtUT"/>).</summary>
        internal bool IsShownAt(double ut) => ut >= shownFromUT && ut < shownUntilUT;

        /// <summary>The flight's header (a copy). Its <c>RecordingId</c> is the bare id in the
        /// rival's save; use it with <c>PlayerId</c>, never alone.</summary>
        internal RivalFlightHeader Header => header;

        internal bool HasPayload => attached;

        /// <summary>When the flight itself is over. <see cref="EndUT"/> is later when it left something.</summary>
        internal double FlightEndUT => flightEndUT;

        /// <summary>The place its header ends at, in numbers: only a listed loader file names a recording's own types (design 15.4).</summary>
        private bool TryGetEndPlace(out string body, out double latitude, out double longitude, out double altitude)
        {
            SurfacePosition? place = header.EndPlace;
            body = place?.body;
            latitude = place?.latitude ?? double.NaN;
            longitude = place?.longitude ?? double.NaN;
            altitude = place?.altitude ?? double.NaN;
            return place.HasValue;
        }

        double IOrbitsJoinPoints.LastFlownUT => flightEndUT;

        bool IOrbitsJoinPoints.IsPastItsEnd(in OrbitSegment segment) => segment.startUT >= leftoverFromUT;

        ShipAside? IOrbitsJoinPoints.BeginsAside => beginsAside;

        /// <summary>Whether the flight is over and what it left still stands.</summary>
        internal bool IsLeftoverAt(double ut) => header.LeftoverUntilUT.HasValue && ut > flightEndUT && ut <= endUT;

        /// <summary>Whether it is drawn past its own end, as what it left or in a pause of its recording
        /// (<see cref="RivalPauses"/>): it gives way to flights under way.</summary>
        internal bool IsDrawnOnAt(double ut) => ut > flightEndUT && ut <= endUT;

        /// <summary>Whether it is parked past its own end: like a parked ship inside a flight it stays drawn at every warp.</summary>
        public bool StandsOnTheGroundAt(double ut) => standsOnTheGround && IsDrawnOnAt(ut);

        /// <summary>The names, each once, of the parts of this craft that this install lacks and the ghost
        /// is drawn without. Empty, never null.</summary>
        internal IReadOnlyList<string> MissingParts => missingParts;

        /// <summary>False when the header says this install cannot play the flight, and from the
        /// moment its payload failed to load.</summary>
        internal bool Playable => copyOf != null ? copyOf.Playable : header.Playable && loadFailure == null;

        /// <summary>Why the flight is not <see cref="Playable"/>, null while it is.</summary>
        internal string UnplayableReason => copyOf != null ? copyOf.UnplayableReason
            : loadFailure ?? (header.Playable ? null : header.UnplayableReason);

        /// <summary>
        /// Gives the flight up for the session because its payload cannot be loaded. Without it the
        /// flight would stay without a payload and still wanted, so it would take the one open a
        /// frame has (<see cref="RivalLaneFrame.SelectOpens"/>) for good. Does nothing to a flight
        /// that has its payload or is already unplayable; the first reason stands.
        /// </summary>
        internal void MarkUnplayable(string reason)
        {
            if (attached || !Playable)
                return;
            loadFailure = string.IsNullOrEmpty(reason) ? "unknown" : reason;
            ParsekLog.Warn(LogTag, LogPrefixUnplayable + " player=" + header.PlayerId
                + " rec=" + header.RecordingId + " reason=" + loadFailure);
        }

        /// <summary>
        /// Fills the payload, once. Refused (false, with a reason, logged) when a payload is
        /// already attached, when the header says this install cannot play the flight, and when a
        /// Relative section is left in it: its points are metres beside another vessel, which a
        /// rival flight has no way to find, and read as latitude and longitude they lie deep inside
        /// the body. <paramref name="bodies"/> gives the body constants the coast bridges need
        /// (<see cref="CoastBridgePlayback.LiveBodies"/> in the game). <paramref name="budget"/> is that of
        /// the load; when it runs out nothing is attached.
        /// </summary>
        internal bool AttachPayload(
            RivalFlightPayload payload, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, out string reason,
            RivalWorkBudget budget = null)
        {
            reason = attached ? RefusedAlreadyAttached
                : payload == null ? RefusedNoPayload
                : !Playable ? RefusedUnplayable
                : HasRelativeSection(payload.TrackSections) ? RefusedRelativeSection
                : null;
            if (reason != null)
            {
                ParsekLog.Info(LogTag, "Payload refused: player=" + header.PlayerId
                    + " rec=" + header.RecordingId + " reason=" + reason);
                return false;
            }

            List<TrajectoryPoint> newPoints = payload.Points ?? points;
            List<TrackSection> newSections = payload.TrackSections ?? trackSections;
            List<OrbitSegment> recorded = payload.OrbitSegments ?? orbitSegments;
            RivalCoastHoles.Result coast = RivalCoastHoles.Resolve(newSections, recorded, newPoints, bodies, budget);
            // A stretch the loader could not place is placed after all where a bridge covers it, as
            // an own ghost is drawn there.
            List<RivalUtWindow> newNotDrawn = payload.NotDrawnWindows ?? notDrawnWindows;
            if (coast.Bridges.Count > 0)
            {
                var bridged = new RivalSpanCover(coast.Bridges.ConvertAll(
                    b => new RivalUtWindow { StartUT = b.startUT, EndUT = b.endUT }));
                var open = new List<RivalUtWindow>(newNotDrawn.Count);
                for (int i = 0; i < newNotDrawn.Count; i++)
                    bridged.AddOpenParts(newNotDrawn[i], open, budget);
                newNotDrawn = open;
            }
            newNotDrawn.AddRange(coast.NotDrawn);
            // Asked in every frame. Two windows that only touch stay two: the sample between them is drawn.
            newNotDrawn = RivalSpanCover.SortAndMerge(newNotDrawn, joinTouching: false);

            points = newPoints;
            trackSections = newSections;
            partEvents = flownEvents = payload.PartEvents ?? partEvents;
            ghostVisualSnapshot = payload.GhostVisualSnapshot;
            missingParts = payload.MissingParts ?? missingParts;
            orbitSegments = UnrecordedCoastBridge.MergeForPlayback(recorded, coast.Bridges);
            notDrawnWindows = newNotDrawn;
            flownOrbits = orbitSegments;
            flownNotDrawn = notDrawnWindows.Count;
            if (VesselSnapshotOps.TryReadLaunchTime(ghostVisualSnapshot, header.EndUT, out double launchUT))
                LaunchUT = launchUT;
            attached = true;

            if (!header.LeftoverUntilUT.HasValue)
                endUT = flightEndUT;
            // The interface promises StartUT / EndUT never lie inside the playable payload. A tree
            // file can say less than the trajectory holds, so the payload may widen the header.
            if (PlaybackTrajectoryBoundsResolver.TryGetGhostPlayablePayloadBounds(
                    this, out double payloadStartUT, out double payloadEndUT))
            {
                startUT = Math.Min(startUT, payloadStartUT);
                flightEndUT = Math.Max(flightEndUT, payloadEndUT);
                endUT = Math.Max(endUT, payloadEndUT);
            }
            if (header.LeftoverUntilUT.HasValue && endUT > flightEndUT)
            {
                AddLeftover(bodies);
                AddLosses();
            }
            else if (header.GoesOnUT > flightEndUT)
                GetThroughThePause(header.GoesOnUT.Value, bodies);

            ParsekLog.Verbose(LogTag, string.Format(CultureInfo.InvariantCulture,
                "Payload attached: player={0} rec={1} points={2} segments={3} sections={4} partEvents={5} "
                + "coastHoles={6} bridged={7} notDrawn={8} startUT={9:R} endUT={10:R}",
                header.PlayerId, header.RecordingId, points.Count, orbitSegments.Count, trackSections.Count,
                partEvents.Count, coast.HoleCount, coast.Bridges.Count, notDrawnWindows.Count, startUT, endUT));
            return true;
        }

        /// <summary>How far the last recorded point may lie from the place the header gives for the end.</summary>
        internal const double MaxLeftoverOffsetMeters = 1000.0;

        // On an orbit the engine moves the ghost along a segment past its last point; on the ground it holds
        // the last point, so nothing is added there.
        private void AddLeftover(Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            if (!RivalLeftover.StandsOnGround(header))
            {
                AddOrbitPastTheEnd(RivalLeftover.OrbitOf(header, flightEndUT, endUT));
                return;
            }
            // The points stop short of the end when the last stretch could not be placed. The craft did not stay
            // there, and maybe it was still in the air.
            SurfacePosition place = header.EndPlace.Value;
            double radius = bodies(place.body)?.Rotation.Radius ?? double.NaN;
            TrajectoryPoint last = points.Count > 0 ? points[points.Count - 1] : default(TrajectoryPoint);
            bool isThere = points.Count > 0 && string.Equals(last.bodyName, place.body, StringComparison.Ordinal)
                && Math.Abs(last.altitude - place.altitude) <= MaxLeftoverOffsetMeters
                && LaunchAreaGeometry.SurfaceDistanceMeters(last.latitude, last.longitude, place.latitude, place.longitude, radius)
                    <= MaxLeftoverOffsetMeters;
            standsOnTheGround = isThere;
            if (!isThere)
                notDrawnWindows.Add(new RivalUtWindow { StartUT = flightEndUT, EndUT = endUT });
        }

        // They are gone from the date on, with no explosion: nothing says how the ship that hit it came.
        private void AddLosses()
        {
            if (header.LeftoverLost == null)
                return;
            partEvents = new List<PartEvent>(flownEvents);
            foreach (StandingLoss loss in header.LeftoverLost)
                partEvents.AddRange(loss.Parts.ConvertAll(pid => new PartEvent
                    { ut = Math.Max(loss.UT, flightEndUT), partPersistentId = pid, eventType = PartEventType.InventoryPartRemoved, partName = "" }));
        }

        // From the last sample on, with the attitude it had there.
        private void AddOrbitPastTheEnd(OrbitSegment orbit)
        {
            double from = points.Count > 0 ? points[points.Count - 1].ut : startUT;
            OrbitSegment before = default(OrbitSegment);
            for (int i = 0; i < orbitSegments.Count; i++)
            {
                if (orbitSegments[i].endUT < from)
                    continue;
                from = orbitSegments[i].endUT;
                before = orbitSegments[i];
            }
            orbit.startUT = from;
            orbit.endUT = endUT;
            orbit.isPredicted = false;
            orbit.orbitalFrameRotation = before.orbitalFrameRotation;
            // A copy at another date is made without it.
            if (copyOf == null)
                orbitSegments = new List<OrbitSegment>(orbitSegments);
            orbitSegments.Add(orbit);
            leftoverFromUT = from;
        }

        // Whether the files say where the flight was as it ended.
        private bool IsPlacedAtItsEnd => notDrawnWindows.Count == 0 || notDrawnWindows[notDrawnWindows.Count - 1].EndUT < flightEndUT;

        /// <summary>Whether it is drawn at its last place until the next piece of its flight begins.</summary>
        internal bool StandsInAPause { get; private set; }

        // As the player's own ghost at a chain pause (ParsekPlaybackPolicy.TryStartChainPauseCoast, SeamCarry.BuildLinks): on
        // its orbit, else where it is. The next piece then takes over at once, as at a cut (RivalSeams).
        private void GetThroughThePause(double untilUT, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            string how = RivalPauses.Decide(this, IsPlacedAtItsEnd, untilUT, bodies, out OrbitSegment orbit, out double drawnUntilUT);
            if (drawnUntilUT > flightEndUT)
            {
                endUT = drawnUntilUT;
                StandsInAPause = how == RivalPauses.Stands;
                standsOnTheGround = StandsInAPause && SeamCarry.EndsOnTheGround(this);
                if (!StandsInAPause)
                    AddOrbitPastTheEnd(orbit);
            }
            ParsekLog.Verbose(LogTag, string.Format(CultureInfo.InvariantCulture,
                "Pause before the next piece: player={0} rec={1} endUT={2:R} nextUT={3:R} drawnUntilUT={4:R} how={5}",
                header.PlayerId, header.RecordingId, flightEndUT, untilUT, endUT, how));
        }

        /// <summary>
        /// Whether the flight has no trustworthy place at <paramref name="ut"/>, so the host must
        /// skip it. A window's own two ends are recorded samples and are drawn.
        /// </summary>
        internal bool IsNotDrawnAt(double ut)
        {
            if (!IsShownAt(ut))
                return true;
            // The last window that starts before the time: they are in order and none reaches into the next.
            int low = 0;
            int high = notDrawnWindows.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (notDrawnWindows[middle].StartUT < ut)
                    low = middle + 1;
                else
                    high = middle;
            }
            return low > 0 && ut < notDrawnWindows[low - 1].EndUT;
        }

        private static bool HasRelativeSection(List<TrackSection> sections)
        {
            if (sections == null)
                return false;
            for (int i = 0; i < sections.Count; i++)
                if (sections[i].referenceFrame == ReferenceFrame.Relative)
                    return true;
            return false;
        }

        // === From the payload ===
        public List<TrajectoryPoint> Points => points;
        /// <summary>The recorded segments plus the coast bridges, sorted by start.</summary>
        public List<OrbitSegment> OrbitSegments => orbitSegments;
        public bool HasOrbitSegments => orbitSegments.Count > 0;
        public List<TrackSection> TrackSections => trackSections;
        public List<PartEvent> PartEvents => partEvents;
        public ConfigNode GhostVisualSnapshot => ghostVisualSnapshot;

        /// <summary>When the ship left, for its mission time on the map: what stock saved with it, so that a later piece of
        /// a flight counts from the launch; the start of this piece until its files are open and where they do not
        /// say.</summary>
        internal double LaunchUT { get; private set; }

        // === From the header (widened by the payload where it holds more) ===
        public double StartUT => startUT;
        public double EndUT => endUT;
        public int RecordingFormatVersion => header.RecordingFormatVersion;
        public string VesselName => header.VesselName;
        public TerminalState? TerminalStateValue => copyOf == null && header.CaughtUT.HasValue ? null : header.TerminalStateValue;
        // Read from the rival's tree file, not defaulted: a fixed false would blow up a chuted
        // stage that landed quietly. Meaningless without a Destroyed ending, as on a Recording.
        public bool QuietDestroyedEnd =>
            header.QuietDestroyedEnd && header.TerminalStateValue == TerminalState.Destroyed;
        public SurfacePosition? SurfacePos => header.SurfacePos;
        public double TerrainHeightAtEnd => header.TerrainHeightAtEnd;
        public bool IsDebris => header.IsDebris;
        public string TerminalOrbitBody => header.TerminalOrbitBody;
        public double TerminalOrbitSemiMajorAxis => header.TerminalOrbitSemiMajorAxis;
        public double TerminalOrbitEccentricity => header.TerminalOrbitEccentricity;
        public double TerminalOrbitInclination => header.TerminalOrbitInclination;
        public double TerminalOrbitLAN => header.TerminalOrbitLAN;
        public double TerminalOrbitArgumentOfPeriapsis => header.TerminalOrbitArgumentOfPeriapsis;
        public double TerminalOrbitMeanAnomalyAtEpoch => header.TerminalOrbitMeanAnomalyAtEpoch;
        public double TerminalOrbitEpoch => header.TerminalOrbitEpoch;
        public RecordingEndpointPhase EndpointPhase => header.EndpointPhase;
        public string EndpointBodyName => header.EndpointBodyName;

        // === Fixed answers ===

        // Recording id and player id together. Playback code looks trajectories up in the player's
        // own stores and per-recording caches by this id (the focus recording of the relative
        // resolver, the smoothing splines), and a rival who copied a save has the same bare ids; with
        // the player id in it no such lookup can answer with an own recording. The slash keeps it
        // from ever passing as a sidecar file name (RecordingPaths.ValidateRecordingId).
        public string RecordingId => playbackId;

        // Null: the guid joins vessels of the own timeline ("same vessel" for the loop watch
        // camera), and craft of a copied save can share it.
        public string RecordedVesselGuid => null;

        // Empty: the engine plants a real, saved flag vessel for each one. Rival flags are drawn
        // by their own presenter.
        public List<FlagEvent> FlagEvents => flagEvents;

        // Null: the vessel snapshot is what spawning builds a real vessel from. The ghost is built
        // from GhostVisualSnapshot alone.
        public ConfigNode VesselSnapshot => null;

        // Always true. Showing and hiding a rival is the host's skip flag; a false here reads as a
        // recording the player hid, whose past end the engine still reports as completed
        // (GhostPlaybackLogic.ShouldFireHiddenPastEndCompletion).
        public bool PlaybackEnabled => true;

        // Null: the anchor would be searched for in the player's own trees. The loader flattens
        // relative stretches instead.
        public string ParentAnchorRecordingId => null;

        // No loop, ever: a loop anchors to a live vessel of this game by its id, and a rival plays
        // once at its own date. The bounds and unit are only read for a looping flight.
        public bool LoopPlayback => false;
        public double LoopIntervalSeconds => 0.0;
        public LoopTimeUnit LoopTimeUnit => LoopTimeUnit.Sec;
        public uint LoopAnchorVesselId => 0u;
        public double LoopStartUT => 0.0;
        public double LoopEndUT => 0.0;

        // Null, "not known": only the loop schedule asks how a flight began (ReadGroundEnds), and a
        // rival never loops.
        public string StartSituation => null;

        // -1: a position in the player's own recording list, which a rival is never in.
        public int LoopSyncParentIdx => -1;
    }
}
