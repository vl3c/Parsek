using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Parsek
{
    /// <summary>The two files a rival flight's payload is read from (absolute paths).</summary>
    internal struct RivalPayloadPaths
    {
        public string TrajectoryPath;
        public string GhostPath;
    }

    /// <summary>
    /// Reads a rival's files into a <see cref="RivalFlight"/>. They come from another player's machine:
    /// whatever is in them, a load ends in a flight that plays or in a logged refusal, never in an
    /// exception, and it reads the files without writing any.
    /// </summary>
    internal static partial class RivalFlightLoader
    {
        internal const string ReasonMissingFile = "missing-file";
        internal const string ReasonTooLarge = "too-large";
        internal const string ReasonNewerFormat = "newer-format";
        internal const string ReasonUnreadable = "unreadable";
        internal const string ReasonWrongRecording = "wrong-recording";
        internal const string ReasonBadNumber = "bad-number";
        internal const string ReasonMissingBody = "missing-body";
        internal const string ReasonEmpty = "empty";
        internal const string ReasonNoParts = "no-parts";
        internal const string ReasonTooMuchWork = "too-much-work";

        internal const int MaxSpans = RacePayloadLimits.MaxSpans;
        /// <summary>How much of a ghost's text one step parses, ended at a part's end.</summary>
        internal const int GhostPieceBytes = 64 * 1024;
        // Asking the install for a part compares the name with those of the parts it has, one by one
        // (decompiled PartLoader.getPartInfoByName); for one it lacks, with every part there is, and in
        // several spellings.
        internal const long PartFoundUnits = 1000;
        private const long PartMissingUnits = RacePayloadLimits.PartLookupWork;
        // Holding a time against a span that is two numbers in an array.
        private const int SpanTestsPerUnit = 16;
        // What one question of the coverage rule costs per section and per orbit segment: it goes over the
        // sections for the one that holds the time, for a seam, for the row's end and for the predicted
        // tail, and over the segments for the last two.
        private const long SectionUnitsPerQuestion = 2;
        private const long SegmentUnitsPerQuestion = 4;
        // The rule copies the samples it finds in the flat list.
        private const long FlatPointUnitsPerQuestion = 2;

        /// <summary>
        /// Loads the flight's payload and attaches it, all at once: <see cref="PayloadLoad"/> run to its
        /// end. For the callers that have no frame to hold up.
        /// </summary>
        /// <param name="bodies">The install's bodies (<see cref="CoastBridgePlayback.LiveBodies"/>).</param>
        /// <param name="hasPart">Whether this install has a part
        /// (<see cref="GhostVisualBuilder.IsPartInstalled"/>).</param>
        internal static bool TryLoadPayload(
            RivalFlight flight, RivalPayloadPaths paths,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, Func<string, bool> hasPart, out string reason)
        {
            var load = new PayloadLoad(flight, paths, bodies, hasPart);
            while (load.Step()) { }
            reason = load.Reason;
            return reason == null;
        }

        /// <summary>
        /// The load of one flight's payload, cut into steps so that no frame carries all of it: decode,
        /// check every number, flatten the relative stretches, mark what cannot be placed, read the
        /// ghost, parse it a few parts at a time, drop the parts this install does not have, then
        /// <see cref="RivalFlight.AttachPayload"/>, which bridges the unrecorded coasts. The flight has all
        /// of its payload or none of it: a load that is dropped half-way leaves the flight as it was.
        /// Main thread only. A load that fails for any reason marks the flight unplayable
        /// (<see cref="RivalFlight.MarkUnplayable"/>), so it is never asked for again; the one exception
        /// is a flight that already has its payload, which stays as it is.
        /// </summary>
        internal sealed class PayloadLoad
        {
            private readonly RivalFlight flight;
            private readonly RivalPayloadPaths paths;
            private readonly Func<string, UnrecordedCoastBridge.BridgeBody?> bodies;
            private readonly Func<string, bool> hasPart;
            private readonly RivalWorkBudget budget = new RivalWorkBudget();
            private readonly Stopwatch clock = new Stopwatch();
            private readonly IEnumerator<string> steps;
            private string detail;
            private double longestMs;
            private int stepCount;

            internal PayloadLoad(RivalFlight flight, RivalPayloadPaths paths,
                Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, Func<string, bool> hasPart)
            {
                this.flight = flight;
                this.paths = paths;
                this.bodies = bodies;
                this.hasPart = hasPart;
                steps = Steps();
            }

            /// <summary>Why the load failed; null while it runs and when it is done.</summary>
            internal string Reason { get; private set; }

            /// <summary>Does the next step. False when none is left: the load is done or has failed.</summary>
            internal bool Step()
            {
                if (Reason != null)
                    return false;
                double before = clock.Elapsed.TotalMilliseconds;
                clock.Start();
                bool more = false;
                try
                {
                    more = steps.MoveNext();
                    Reason = more ? steps.Current : null;
                }
                catch (RivalWorkBudget.ExceededException ex)
                {
                    Reason = ReasonTooMuchWork;
                    detail = ex.Message;
                }
                catch (Exception ex)
                {
                    Reason = ReasonUnreadable;
                    detail = ex.GetType().Name + ": " + ex.Message;
                }
                clock.Stop();
                stepCount++;
                longestMs = Math.Max(longestMs, clock.Elapsed.TotalMilliseconds - before);
                if (Reason == null)
                    return more;
                if (Reason == RivalFlight.RefusedAlreadyAttached || Reason == RivalFlight.RefusedUnplayable)
                    return false;
                ParsekLog.Info(RivalFlight.LogTag, "Payload load failed: player=" + flight.Header.PlayerId
                    + " rec=" + flight.Header.RecordingId + " reason=" + Reason + " detail=" + ForLog(detail ?? "none"));
                flight.MarkUnplayable(Reason);
                return false;
            }

            // Each yield ends a step: null for one more, else the reason the load fails for.
            private IEnumerator<string> Steps()
            {
                if (flight.HasPayload || !flight.Playable)
                {
                    yield return flight.HasPayload ? RivalFlight.RefusedAlreadyAttached : RivalFlight.RefusedUnplayable;
                    yield break;
                }
                if (!string.IsNullOrEmpty(flight.Header.TerminalOrbitBody)
                    && !CanSolveTerminalOrbit(flight.Header, GravParameterOf(flight.Header.TerminalOrbitBody, bodies)))
                {
                    detail = "terminal orbit";
                    yield return ReasonBadNumber;
                }
                string reason = DecodeTrajectory(flight.Header, paths.TrajectoryPath,
                    out RecordingTrajectoryPayload decoded, ref detail);
                yield return reason;
                yield return CheckTrajectory(decoded, bodies, budget, ref detail);
                double decodeMs = clock.Elapsed.TotalMilliseconds;

                RivalRelativeSections.Result flat = RivalRelativeSections.Flatten(decoded.TrackSections);
                // An own ghost anchored to its parent plays the body-fixed copy too, as it was recorded.
                if (!flight.Header.ParentAnchored)
                    RivalRelativeSections.RepairStaleEnds(ref flat, bodies);
                yield return null;
                var payload = new RivalFlightPayload
                {
                    Points = BodyFixedPoints(decoded, flat.Sections, budget),
                    OrbitSegments = decoded.OrbitSegments,
                    TrackSections = flat.Sections,
                    PartEvents = decoded.PartEvents,
                    NotDrawnWindows = flat.NotDrawn
                };
                yield return null;
                if (flight.Header.ParentAnchored)
                    AddUncoveredSpans(flight, decoded, flat.NotDrawn, budget);
                RivalRelativeSections.CloseEnds(flat);
                double flattenMs = clock.Elapsed.TotalMilliseconds - decodeMs;
                yield return null;

                reason = ReadGhostText(paths.GhostPath, out byte[] text, out SnapshotSidecarProbe probe, ref detail);
                yield return reason;
                List<string> pieces = SnapshotPieces.Cut(text, GhostPieceBytes);
                yield return null;
                if (!SnapshotSidecarCodec.TryParseUntrusted(pieces[0], out ConfigNode ghost, ref probe))
                {
                    detail = probe.FailureReason;
                    yield return ReasonUnreadable;
                }
                for (int i = 1; i < pieces.Count; i++)
                {
                    SnapshotSidecarCodec.AddPiece(ghost, pieces[i]);
                    yield return null;
                }
                yield return FitGhost(ghost, hasPart, budget, out int parts, out List<string> missing, ref detail);
                payload.GhostVisualSnapshot = ghost;
                payload.MissingParts = missing;
                double ghostMs = clock.Elapsed.TotalMilliseconds - decodeMs - flattenMs;
                int notDrawn = flat.NotDrawn.Count;
                if (!flight.AttachPayload(payload, bodies, out reason, budget))
                    yield return reason;

                ParsekLog.Info(RivalFlight.LogTag, string.Format(CultureInfo.InvariantCulture,
                    "Payload loaded: player={0} rec={1} format={2} sections={3} flattened={4} unplaced={5} repaired={6} "
                    + "notDrawn={7} points={8} parts={9} missingParts={10} work={11} ms={12:F1} (decode={13:F1} "
                    + "flatten={14:F1} ghost={15:F1}) steps={16} longestStepMs={17:F1}",
                    flight.Header.PlayerId, flight.Header.RecordingId, decoded.FormatVersion, flat.Sections.Count,
                    flat.FlattenedCount, flat.UnplacedCount, flat.RepairedCount, notDrawn, payload.Points.Count, parts,
                    missing.Count, budget.Spent, clock.Elapsed.TotalMilliseconds, decodeMs, flattenMs, ghostMs,
                    stepCount + 1, longestMs));
                if (flight.MissingParts.Count > 0)
                    ParsekLog.Info(RivalFlight.LogTag, "Missing parts: player=" + flight.Header.PlayerId
                        + " rec=" + flight.Header.RecordingId + DescribeMissing(flight.MissingParts));
            }
        }

        // ----- the trajectory file -----

        private static string DecodeTrajectory(
            RivalFlightHeader header, string path, out RecordingTrajectoryPayload decoded, ref string detail)
        {
            decoded = null;
            string size = CheckFile(path, TrajectorySidecarV2.MaxBodyBytes, ref detail);
            if (size != null)
                return size;
            bool loaded = TrajectorySidecarBinary.TryProbe(path, out TrajectorySidecarProbe probe) && probe.Supported;
            try
            {
                if (loaded)
                {
                    decoded = new RecordingTrajectoryPayload();
                    TrajectorySidecarBinary.Decode(path, probe, decoded);
                }
            }
            catch (InvalidDataException ex) when (
                ex.Message.StartsWith(TrajectorySidecarV2.ReasonBodyTooLarge, StringComparison.Ordinal))
            {
                detail = ex.Message;
                return ReasonTooLarge;
            }
            if (!loaded)
            {
                detail = probe.FailureReason;
                return probe.Success && (probe.FormatVersion > RecordingSchema.CurrentRecordingFormatVersion
                        || probe.SchemaGeneration > RecordingSchema.CurrentRecordingSchemaGeneration)
                    ? ReasonNewerFormat
                    : ReasonUnreadable;
            }
            if (string.Equals(probe.RecordingId, header.RecordingId, StringComparison.Ordinal))
                return null;
            detail = "the file names another recording";
            return ReasonWrongRecording;
        }

        private static string CheckFile(string path, long maxBytes, ref string detail)
        {
            var file = string.IsNullOrEmpty(path) ? null : new FileInfo(path);
            if (file == null || !file.Exists)
            {
                detail = file == null ? "no path" : file.Name;
                return ReasonMissingFile;
            }
            if (file.Length <= maxBytes)
                return null;
            detail = file.Name + " bytes=" + file.Length.ToString(CultureInfo.InvariantCulture);
            return ReasonTooLarge;
        }

        // One position that is not a number moves the whole scene, and a body this install lacks has
        // no place to draw at.
        private static string CheckTrajectory(
            RecordingTrajectoryPayload decoded, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies,
            RivalWorkBudget budget, ref string detail)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            string bad = BadPoints(decoded.Points, names) ? "point"
                : BadSegments(decoded.OrbitSegments, bodies, names) ? "orbit segment"
                : null;
            long samples = decoded.Points.Count;
            long spans = decoded.OrbitSegments.Count + (long)decoded.TrackSections.Count;
            for (int i = 0; bad == null && i < decoded.TrackSections.Count; i++)
            {
                TrackSection s = decoded.TrackSections[i];
                samples += Count(s.frames) + Count(s.bodyFixedFrames);
                spans += Count(s.checkpoints);
                // The altitude range may be NaN (not set); nothing places anything by it.
                if (Bad(s.startUT) || Bad(s.endUT) || Bad(s.sampleRateHz) || Bad(s.boundaryDiscontinuityMeters)
                    || double.IsInfinity(s.minAltitude) || double.IsInfinity(s.maxAltitude)
                    || BadPoints(s.frames, names) || BadPoints(s.bodyFixedFrames, names)
                    || BadSegments(s.checkpoints, bodies, names))
                    bad = "section " + i.ToString(CultureInfo.InvariantCulture);
                else if (s.referenceFrame < ReferenceFrame.Absolute || s.referenceFrame > ReferenceFrame.OrbitalCheckpoint)
                {
                    detail = "reference frame " + ((int)s.referenceFrame).ToString(CultureInfo.InvariantCulture);
                    return ReasonUnreadable;
                }
            }
            for (int i = 0; bad == null && i < decoded.PartEvents.Count; i++)
                if (Bad(decoded.PartEvents[i].ut) || Bad(decoded.PartEvents[i].value))
                    bad = "part event";
            if (bad != null)
            {
                detail = bad;
                return ReasonBadNumber;
            }
            if (spans > MaxSpans)
            {
                detail = string.Format(CultureInfo.InvariantCulture, "spans={0} samples={1}", spans, samples);
                return ReasonTooLarge;
            }
            if (samples + spans == 0)
                return ReasonEmpty;
            budget.Charge(samples + spans);
            foreach (string name in names)
            {
                if (bodies(name).HasValue)
                    continue;
                detail = "body " + name;
                return ReasonMissingBody;
            }
            return null;
        }

        private static int Count<T>(List<T> list) => list?.Count ?? 0;

        private static bool Bad(double value) => RacePayloadLimits.IsBad(value);

        private static bool BadPoints(List<TrajectoryPoint> points, HashSet<string> names)
        {
            string lastName = null;
            for (int i = 0; i < Count(points); i++)
            {
                TrajectoryPoint p = points[i];
                // The ground clearance is NaN where none was measured.
                if (Bad(p.ut) || Bad(p.latitude) || Bad(p.longitude) || Bad(p.altitude)
                    || Bad(p.rotation.x) || Bad(p.rotation.y) || Bad(p.rotation.z) || Bad(p.rotation.w)
                    || Bad(p.velocity.x) || Bad(p.velocity.y) || Bad(p.velocity.z)
                    || Bad(p.funds) || Bad(p.science) || Bad(p.reputation)
                    || !double.IsNaN(p.recordedGroundClearance) && Bad(p.recordedGroundClearance))
                    return true;
                AddName(names, ref lastName, p.bodyName);
            }
            return false;
        }

        private static bool BadSegments(
            List<OrbitSegment> segments, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, HashSet<string> names)
        {
            string lastName = null;
            for (int i = 0; i < Count(segments); i++)
            {
                OrbitSegment s = segments[i];
                if (Bad(s.startUT) || Bad(s.endUT) || Bad(s.inclination) || Bad(s.eccentricity)
                    || Bad(s.semiMajorAxis) || Bad(s.longitudeOfAscendingNode) || Bad(s.argumentOfPeriapsis)
                    || Bad(s.meanAnomalyAtEpoch) || Bad(s.epoch)
                    || Bad(s.orbitalFrameRotation.x) || Bad(s.orbitalFrameRotation.y)
                    || Bad(s.orbitalFrameRotation.z) || Bad(s.orbitalFrameRotation.w)
                    || Bad(s.angularVelocity.x) || Bad(s.angularVelocity.y) || Bad(s.angularVelocity.z)
                    || !StockOrbitLimits.CanSolve(s, GravParameterOf(s.bodyName, bodies)))
                    return true;
                AddName(names, ref lastName, s.bodyName);
            }
            return false;
        }

        // 0 for a body this install lacks: the flight is refused for that.
        private static double GravParameterOf(string body, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
            => bodies(body ?? "")?.Rotation.GravParameter ?? 0.0;

        // The orbit the tree file gives for after the end, asked for from the end on.
        private static bool CanSolveTerminalOrbit(RivalFlightHeader header, double gravParameter)
            => StockOrbitLimits.CanSolve(
                new OrbitSegment
                {
                    startUT = header.EndUT,
                    endUT = header.EndUT,
                    semiMajorAxis = header.TerminalOrbitSemiMajorAxis,
                    eccentricity = header.TerminalOrbitEccentricity,
                    inclination = header.TerminalOrbitInclination,
                    longitudeOfAscendingNode = header.TerminalOrbitLAN,
                    argumentOfPeriapsis = header.TerminalOrbitArgumentOfPeriapsis,
                    meanAnomalyAtEpoch = header.TerminalOrbitMeanAnomalyAtEpoch,
                    epoch = header.TerminalOrbitEpoch
                },
                gravParameter);

        private static void AddName(HashSet<string> names, ref string lastName, string name)
        {
            if (ReferenceEquals(name, lastName) && name != null)
                return;
            lastName = name;
            names.Add(name ?? "");
        }

        // ----- the relative stretches -----

        // The flat list as main builds it for the recording's own layout, from sections that are now all
        // body-fixed. A file whose flat list was stored keeps it, less the entries that are metres beside
        // an anchor and have no body-fixed copy.
        private static List<TrajectoryPoint> BodyFixedPoints(
            RecordingTrajectoryPayload decoded, List<TrackSection> flattened, RivalWorkBudget budget)
        {
            var points = new List<TrajectoryPoint>(decoded.Points.Count);
            if (decoded.SectionAuthoritative)
            {
                if (decoded.FormatVersion == TrajectorySidecarV2.FormatVersion)
                    TrajectorySidecarV2.FrozenFlatRebuilds.RebuildPointsFromTrackSections(flattened, points);
                else
                    TrajectoryTextSidecarCodec.RebuildPointsFromTrackSections(flattened, points);
            }
            else
            {
                List<TrackSection> relative = decoded.TrackSections.FindAll(s => s.referenceFrame == ReferenceFrame.Relative);
                AddPlacedPoints(relative, decoded.Points, points, budget);
            }
            TrajectoryTextSidecarCodec.DropNonMonotonicTrajectoryPoints(points);
            return points;
        }

        // FlatPointFrameDispatch.Classify over every Relative section, asked only of the sections whose
        // span holds the point's time. Sections may overlap, so a point can still be searched for in all
        // of them: each search is charged for before it is made.
        internal static void AddPlacedPoints(
            List<TrackSection> relative, List<TrajectoryPoint> flat, List<TrajectoryPoint> points, RivalWorkBudget budget)
        {
            var starts = new double[relative.Count];
            var ends = new double[relative.Count];
            var alone = new TrackSection[relative.Count][];
            var searchUnits = new long[relative.Count];
            for (int k = 0; k < relative.Count; k++)
            {
                TrackSection section = relative[k];
                starts[k] = section.startUT - FlatPointFrameDispatch.UtToleranceSeconds;
                // A section that ends before it starts counts as still open there.
                ends[k] = section.endUT >= section.startUT
                    ? section.endUT + FlatPointFrameDispatch.UtToleranceSeconds : double.PositiveInfinity;
                alone[k] = new[] { section };
                searchUnits[k] = SearchUnits(section);
            }
            budget.Charge((long)flat.Count * relative.Count / SpanTestsPerUnit);
            for (int i = 0; i < flat.Count; i++)
            {
                TrajectoryPoint point = flat[i];
                FlatPointFrame frame = FlatPointFrame.BodyFixed;
                for (int k = 0; k < starts.Length && frame == FlatPointFrame.BodyFixed; k++)
                {
                    if (point.ut < starts[k] || point.ut > ends[k])
                        continue;
                    budget.Charge(searchUnits[k]);
                    frame = FlatPointFrameDispatch.Classify(alone[k], flat[i], out point);
                }
                if (frame != FlatPointFrame.RelativeNoShadow)
                    points.Add(point);
            }
        }

        // The most samples one search can look at: a halving search in both lists, and every sample that
        // shares the point's time.
        private static long SearchUnits(TrackSection section)
        {
            List<TrajectoryPoint> frames = section.frames;
            int sharing = 1;
            int run = 1;
            for (int k = 1; k < Count(frames); k++)
            {
                // Out of order a search can start anywhere and walk to the end.
                if (frames[k].ut < frames[k - 1].ut)
                {
                    sharing = frames.Count;
                    break;
                }
                run = frames[k].ut - frames[k - 1].ut <= 2.0 * FlatPointFrameDispatch.UtToleranceSeconds
                    ? run + 1 : 1;
                sharing = Math.Max(sharing, run);
            }
            return (SearchSteps(Count(frames)) + SearchSteps(Count(section.bodyFixedFrames))) / RacePayloadLimits.SearchStepsPerUnit
                + 1 + sharing;
        }

        private static int SearchSteps(int count)
        {
            int steps = 1;
            for (; count > 0; count >>= 1)
                steps++;
            return steps;
        }

        // An own ghost that is anchored to a parent is hidden wherever its samples do not cover the time
        // (DebrisRelativePlaybackPolicy), a rule that asks for the parent's id, which a rival flight
        // answers with null. So the rule is asked here, about the sections as recorded, once per span
        // between two times at which its answer can change. The engine also counts a coast bridge as
        // cover; RivalFlight.AttachPayload takes the bridges out of what is found here. Each question
        // walks every section and segment several times, so this step alone grows with the square of
        // their number.
        private static void AddUncoveredSpans(
            RivalFlight flight, RecordingTrajectoryPayload decoded, List<RivalUtWindow> notDrawn, RivalWorkBudget budget)
        {
            var asOwn = new Recording
            {
                RecordingId = flight.RecordingId,
                ParentAnchorRecordingId = "parent",
                Points = decoded.Points,
                OrbitSegments = decoded.OrbitSegments,
                TrackSections = decoded.TrackSections
            };
            var edges = new List<double> { flight.StartUT, flight.FlightEndUT };
            long perQuestion = decoded.OrbitSegments.Count * SegmentUnitsPerQuestion
                + decoded.TrackSections.Count * SectionUnitsPerQuestion;
            AddEnds(edges, decoded.Points);
            for (int i = 0; i < decoded.OrbitSegments.Count; i++)
            {
                edges.Add(decoded.OrbitSegments[i].startUT);
                edges.Add(decoded.OrbitSegments[i].endUT);
            }
            for (int i = 0; i < decoded.TrackSections.Count; i++)
            {
                TrackSection section = decoded.TrackSections[i];
                edges.Add(section.startUT);
                edges.Add(section.endUT);
                AddEnds(edges, section.frames);
                AddEnds(edges, section.bodyFixedFrames);
            }
            edges.Sort();
            for (int i = 0; i + 1 < edges.Count; i++)
            {
                double startUT = edges[i];
                double endUT = edges[i + 1];
                // The rule's own tolerance around an edge.
                if (endUT - startUT <= 4e-6)
                    continue;
                double middle = startUT + (endUT - startUT) * 0.5;
                budget.Charge(perQuestion);
                // The rule looks for the samples of a section that has none in the flat list, for any
                // section, though it hides nothing in one that is not Relative: such a one is not asked about.
                int at = TrajectoryMath.FindTrackSectionForUT(decoded.TrackSections, middle);
                if (at >= 0 && decoded.TrackSections[at].referenceFrame != ReferenceFrame.Relative)
                    continue;
                if (at >= 0 && Count(decoded.TrackSections[at].frames) == 0)
                    budget.Charge(decoded.Points.Count * FlatPointUnitsPerQuestion);
                if (!IsUncovered(asOwn, middle))
                    continue;
                int last = notDrawn.Count - 1;
                if (last >= 0 && notDrawn[last].EndUT == startUT)
                    notDrawn[last] = new RivalUtWindow { StartUT = notDrawn[last].StartUT, EndUT = endUT };
                else
                    RivalRelativeSections.AddWindow(notDrawn, startUT, endUT);
            }
        }

        private static bool IsUncovered(Recording asOwn, double ut)
            => DebrisRelativePlaybackPolicy.ShouldRetireOutsideAuthoredRelativeCoverage(asOwn, ut, out var miss)
                && !(DebrisRelativePlaybackPolicy.IsSectionMissAPredictedTailMayCover(miss)
                    && GhostPlaybackEngine.IsInAcceptedPredictedTail(asOwn, ut));

        private static void AddEnds(List<double> edges, List<TrajectoryPoint> points)
        {
            if (Count(points) == 0)
                return;
            edges.Add(points[0].ut);
            edges.Add(points[points.Count - 1].ut);
        }

        // ----- the ghost file -----

        private static string ReadGhostText(
            string path, out byte[] text, out SnapshotSidecarProbe probe, ref string detail)
        {
            text = null;
            probe = default;
            string size = CheckFile(path, SnapshotSidecarCodec.MaxPayloadBytes, ref detail);
            if (size != null)
                return size;
            if (SnapshotSidecarCodec.TryReadUntrusted(path, out text, out probe))
                return null;
            detail = probe.FailureReason;
            return probe.UncompressedLength > SnapshotSidecarCodec.MaxPayloadBytes ? ReasonTooLarge
                : probe.Success && !probe.Supported
                    && (probe.FormatVersion > SnapshotSidecarCodec.CurrentFormatVersion
                        || probe.SchemaGeneration > RecordingSchema.CurrentRecordingSchemaGeneration)
                    ? ReasonNewerFormat
                : ReasonUnreadable;
        }

        private static string FitGhost(ConfigNode ghost, Func<string, bool> hasPart, RivalWorkBudget budget,
            out int parts, out List<string> missing, ref string detail)
        {
            parts = 0;
            missing = new List<string>();
            if (!DropBadPlaces(ghost))
            {
                detail = "ghost snapshot";
                return ReasonBadNumber;
            }
            parts = StripMissingParts(ghost, hasPart, missing, budget);
            if (parts > 0)
                return null;
            detail = "missing=" + missing.Count.ToString(CultureInfo.InvariantCulture);
            return ReasonNoParts;
        }

        // What the ghost builder places a part, and the craft around its centre of mass, by.
        private static readonly string[] PartPlaceKeys = { "pos", "position", "rot", "rotation" };
        private static readonly string[] CraftPlaceKeys = { "CoM" };
        // What it shapes or turns a piece of a part by: a line's far end, a fairing's rings, a light, a
        // servo, a RealChute canopy, a test weight, a KerBalloon, a Konstruction arm. Everything else in the file is a name, a state or a number it checks itself.
        private static readonly string[] ShapeKeys =
        {
            "pos", "rot", "h", "r", "rotationAngle", "pitchAngle", "originalSize",
            "forcedOrientation", "maxRotation", "deployedDiameter", "referenceDiameter", "servoTransformPosition",
            "baseDiameter", "height", "minScale", "maxScale", "minAtmoPressure", "maxAtmoPressure",
            "cavitatorRadius", "maximumCavityRadius", "cavityOpacity", KonstructionServo.DeltasField
        };

        /// <summary>
        /// Looks at the values the ghost is placed by. False when one that places the craft or one of its
        /// parts is not a usable number: leaving it out would put the part somewhere else. One that shapes a
        /// piece of a part is taken out, and the builder falls back to the part's own. No other value is
        /// read, so a ship may be called Infinity or 1e20.
        /// </summary>
        internal static bool DropBadPlaces(ConfigNode snapshot)
        {
            if (DropBadNumbers(snapshot, CraftPlaceKeys))
                return false;
            foreach (ConfigNode part in snapshot.nodes)
            {
                if (part.name != "PART")
                    continue;
                if (DropBadNumbers(part, PartPlaceKeys))
                    return false;
                foreach (ConfigNode below in part.nodes)
                    DropBadShapes(below);
            }
            return true;
        }

        private static void DropBadShapes(ConfigNode node)
        {
            DropBadNumbers(node, ShapeKeys);
            // A mod's own code builds a mesh from every value this module holds.
            if (node.name == "MODULE" && RacePayloadLimits.IsProceduralShapeModule(node.GetValue("name")))
            {
                bool isHull = node.GetValue("name") == RacePayloadLimits.HullModuleName;
                for (int i = node.values.Count - 1; i >= 0; i--)
                {
                    string key = node.values[i].name, value = node.values[i].value;
                    if (key != "name" && (isHull ? !RacePayloadLimits.MayShapeHull(key, value) : RacePayloadLimits.HoldsBadShapeNumber(key, value)))
                        node.values.Remove(node.values[i]);
                }
            }
            foreach (ConfigNode child in node.nodes)
                DropBadShapes(child);
        }

        private static bool DropBadNumbers(ConfigNode node, string[] keys)
        {
            bool dropped = false;
            foreach (string key in keys)
            {
                // The builder reads the first value of a key.
                string value = node.GetValue(key);
                if (value == null || !RacePayloadLimits.HoldsBadNumber(key, value))
                    continue;
                node.RemoveValues(key);
                dropped = true;
            }
            return dropped;
        }

        /// <summary>
        /// Blanks every PART this install does not have and returns how many are left. The node keeps
        /// its place, id and position, because the other parts name their parent by its position in the
        /// list; without a name the ghost build passes it over. A kerbal on EVA always stays: the ghost
        /// dresser puts a part this install has in place of a suit it lacks (multiplayer design 7.4 and 7.6).
        /// </summary>
        internal static int StripMissingParts(
            ConfigNode snapshot, Func<string, bool> hasPart, List<string> missing, RivalWorkBudget budget)
        {
            int left = 0;
            var known = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (ConfigNode part in snapshot.GetNodes("PART"))
            {
                string name = GhostVisualBuilder.TryExtractPartName(part.GetValue("name") ?? part.GetValue("part"));
                if (string.IsNullOrEmpty(name))
                    continue;
                if (!known.TryGetValue(name, out bool here))
                {
                    here = RaceLookTable.IsKerbalEvaPartName(name) || hasPart(name);
                    budget.Charge(here ? PartFoundUnits : PartMissingUnits);
                    known[name] = here;
                    if (!here)
                        missing.Add(name);
                }
                if (here)
                {
                    left++;
                    continue;
                }
                part.RemoveValues("name");
                part.RemoveValues("part");
                part.ClearNodes();
            }
            return left;
        }

        private static string DescribeMissing(IReadOnlyList<string> missing)
        {
            const int MaxNamed = 10;
            var named = new string[Math.Min(MaxNamed, missing.Count)];
            for (int i = 0; i < named.Length; i++)
                named[i] = missing[i];
            return " count=" + missing.Count.ToString(CultureInfo.InvariantCulture)
                + " names=" + ForLog(string.Join(",", named))
                + (missing.Count > MaxNamed ? ",..." : "");
        }

        // Text out of the file, kept to one short line of the log.
        private static string ForLog(string text)
        {
            const int MaxLength = 200;
            char[] line = text.Substring(0, Math.Min(MaxLength, text.Length)).ToCharArray();
            for (int i = 0; i < line.Length; i++)
                if (char.IsControl(line[i]))
                    line[i] = '?';
            return new string(line);
        }
    }
}
