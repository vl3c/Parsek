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

        /// <summary>
        /// Largest value a file may hold. Vectors are floats once they are placed, so a finite number
        /// whose square is not a finite float becomes an infinite length there.
        /// </summary>
        internal const double MaxAbsNumber = 1e18;
        /// <summary>Most track sections and orbit segments together. The scans over them are quadratic;
        /// the largest recording of the committed fixture saves holds 376.</summary>
        internal const int MaxSpans = 5000;
        /// <summary>Most (spans x samples): the time the scans of the points against the spans may
        /// take, about a second at the worst.</summary>
        internal const long MaxSpanSamples = 200L * 1000 * 1000;

        /// <summary>
        /// Loads the flight's payload and attaches it: decode, check every number, flatten the relative
        /// stretches, mark what cannot be placed, read the ghost and drop the parts this install does
        /// not have, then <see cref="RivalFlight.AttachPayload"/>, which bridges the unrecorded coasts.
        /// Main thread only. A load that fails for any reason marks the flight unplayable
        /// (<see cref="RivalFlight.MarkUnplayable"/>), so it is never asked for again; the one exception
        /// is a flight that already has its payload, which stays as it is.
        /// </summary>
        /// <param name="bodies">The install's bodies (<see cref="CoastBridgePlayback.LiveBodies"/>).</param>
        /// <param name="hasPart">Whether this install has a part
        /// (<see cref="GhostVisualBuilder.IsPartInstalled"/>).</param>
        internal static bool TryLoadPayload(
            RivalFlight flight, RivalPayloadPaths paths,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, Func<string, bool> hasPart, out string reason)
        {
            if (flight.HasPayload || !flight.Playable)
            {
                reason = flight.HasPayload ? RivalFlight.RefusedAlreadyAttached : RivalFlight.RefusedUnplayable;
                return false;
            }
            string detail = null;
            try
            {
                reason = Load(flight, paths, bodies, hasPart, ref detail);
            }
            catch (Exception ex)
            {
                reason = ReasonUnreadable;
                detail = ex.GetType().Name + ": " + ex.Message;
            }
            if (reason == null)
                return true;
            ParsekLog.Info(RivalFlight.LogTag, "Payload load failed: player=" + flight.Header.PlayerId
                + " rec=" + flight.Header.RecordingId + " reason=" + reason + " detail=" + ForLog(detail ?? "none"));
            flight.MarkUnplayable(reason);
            return false;
        }

        private static string Load(
            RivalFlight flight, RivalPayloadPaths paths,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, Func<string, bool> hasPart, ref string detail)
        {
            Stopwatch clock = Stopwatch.StartNew();
            string reason = DecodeTrajectory(flight.Header, paths.TrajectoryPath,
                    out RecordingTrajectoryPayload decoded, ref detail)
                ?? CheckTrajectory(decoded, bodies, ref detail);
            if (reason != null)
                return reason;
            double decodeMs = clock.Elapsed.TotalMilliseconds;

            RivalRelativeSections.Result flat = RivalRelativeSections.Flatten(decoded.TrackSections);
            // An own ghost anchored to its parent plays the body-fixed copy too, as it was recorded.
            if (!flight.Header.ParentAnchored)
                RivalRelativeSections.RepairStaleEnds(ref flat, bodies);
            var payload = new RivalFlightPayload
            {
                Points = BodyFixedPoints(decoded, flat.Sections),
                OrbitSegments = decoded.OrbitSegments,
                TrackSections = flat.Sections,
                PartEvents = decoded.PartEvents,
                NotDrawnWindows = flat.NotDrawn
            };
            if (flight.Header.ParentAnchored)
                AddUncoveredSpans(flight, decoded, flat.NotDrawn);
            RivalRelativeSections.CloseEnds(flat);
            double flattenMs = clock.Elapsed.TotalMilliseconds - decodeMs;

            reason = ReadGhost(paths.GhostPath, hasPart, out payload.GhostVisualSnapshot,
                out int parts, out List<string> missing, ref detail);
            if (reason != null)
                return reason;
            double ghostMs = clock.Elapsed.TotalMilliseconds - decodeMs - flattenMs;
            int notDrawn = flat.NotDrawn.Count;
            if (!flight.AttachPayload(payload, bodies, out reason))
                return reason;

            ParsekLog.Info(RivalFlight.LogTag, string.Format(CultureInfo.InvariantCulture,
                "Payload loaded: player={0} rec={1} format={2} sections={3} flattened={4} unplaced={5} repaired={6} "
                + "notDrawn={7} points={8} parts={9} missingParts={10} ms={11:F1} (decode={12:F1} flatten={13:F1} "
                + "ghost={14:F1}){15}",
                flight.Header.PlayerId, flight.Header.RecordingId, decoded.FormatVersion, flat.Sections.Count,
                flat.FlattenedCount, flat.UnplacedCount, flat.RepairedCount, notDrawn, payload.Points.Count, parts, missing.Count,
                clock.Elapsed.TotalMilliseconds, decodeMs, flattenMs, ghostMs, DescribeMissing(missing)));
            return null;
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
            ref string detail)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            string bad = BadPoints(decoded.Points, names) ? "point"
                : BadSegments(decoded.OrbitSegments, names) ? "orbit segment"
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
                    || BadSegments(s.checkpoints, names))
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
            if (spans > MaxSpans || spans * samples > MaxSpanSamples)
            {
                detail = string.Format(CultureInfo.InvariantCulture, "spans={0} samples={1}", spans, samples);
                return ReasonTooLarge;
            }
            if (samples + spans == 0)
                return ReasonEmpty;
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

        private static bool Bad(double value) => !(Math.Abs(value) <= MaxAbsNumber);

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

        private static bool BadSegments(List<OrbitSegment> segments, HashSet<string> names)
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
                    || Bad(s.angularVelocity.x) || Bad(s.angularVelocity.y) || Bad(s.angularVelocity.z))
                    return true;
                AddName(names, ref lastName, s.bodyName);
            }
            return false;
        }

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
            RecordingTrajectoryPayload decoded, List<TrackSection> flattened)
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
                for (int i = 0; i < decoded.Points.Count; i++)
                    if (FlatPointFrameDispatch.Classify(decoded.TrackSections, decoded.Points[i],
                            out TrajectoryPoint bodyFixed) != FlatPointFrame.RelativeNoShadow)
                        points.Add(bodyFixed);
            }
            TrajectoryTextSidecarCodec.DropNonMonotonicTrajectoryPoints(points);
            return points;
        }

        // An own ghost that is anchored to a parent is hidden wherever its samples do not cover the time
        // (DebrisRelativePlaybackPolicy), a rule that asks for the parent's id, which a rival flight
        // answers with null. So the rule is asked here, about the sections as recorded, once per span
        // between two times at which its answer can change.
        private static void AddUncoveredSpans(
            RivalFlight flight, RecordingTrajectoryPayload decoded, List<RivalUtWindow> notDrawn)
        {
            var asOwn = new Recording
            {
                RecordingId = flight.RecordingId,
                ParentAnchorRecordingId = "parent",
                Points = decoded.Points,
                OrbitSegments = decoded.OrbitSegments,
                TrackSections = decoded.TrackSections
            };
            var edges = new List<double> { flight.StartUT, flight.EndUT };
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
                if (endUT - startUT <= 4e-6
                    || !GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                        asOwn, startUT + (endUT - startUT) * 0.5))
                    continue;
                int last = notDrawn.Count - 1;
                if (last >= 0 && notDrawn[last].EndUT == startUT)
                    notDrawn[last] = new RivalUtWindow { StartUT = notDrawn[last].StartUT, EndUT = endUT };
                else
                    RivalRelativeSections.AddWindow(notDrawn, startUT, endUT);
            }
        }

        private static void AddEnds(List<double> edges, List<TrajectoryPoint> points)
        {
            if (Count(points) == 0)
                return;
            edges.Add(points[0].ut);
            edges.Add(points[points.Count - 1].ut);
        }

        // ----- the ghost file -----

        private static string ReadGhost(
            string path, Func<string, bool> hasPart, out ConfigNode ghost, out int parts,
            out List<string> missing, ref string detail)
        {
            ghost = null;
            parts = 0;
            missing = new List<string>();
            string size = CheckFile(path, SnapshotSidecarCodec.MaxPayloadBytes, ref detail);
            if (size != null)
                return size;
            if (!SnapshotSidecarCodec.TryLoadUntrusted(path, out ConfigNode node, out SnapshotSidecarProbe probe)
                || node == null)
            {
                detail = probe.FailureReason;
                return probe.UncompressedLength > SnapshotSidecarCodec.MaxPayloadBytes ? ReasonTooLarge
                    : probe.Success && !probe.Supported
                        && (probe.FormatVersion > SnapshotSidecarCodec.CurrentFormatVersion
                            || probe.SchemaGeneration > RecordingSchema.CurrentRecordingSchemaGeneration)
                        ? ReasonNewerFormat
                    : ReasonUnreadable;
            }
            if (!KeepFiniteNumbers(node))
            {
                detail = "ghost snapshot";
                return ReasonBadNumber;
            }
            parts = StripMissingParts(node, hasPart, missing);
            if (parts == 0)
            {
                detail = "missing=" + missing.Count.ToString(CultureInfo.InvariantCulture);
                return ReasonNoParts;
            }
            ghost = node;
            return null;
        }

        /// <summary>
        /// Takes out of the snapshot every value that is not a usable number (stock itself writes
        /// Infinity into the DISCOVERY node). False when it is one that places the craft or one of its
        /// parts: leaving that out would put the part somewhere else.
        /// </summary>
        internal static bool KeepFiniteNumbers(ConfigNode snapshot)
        {
            if (DropBadNumbers(snapshot) > 0)
                return false;
            foreach (ConfigNode child in snapshot.nodes)
            {
                bool part = child.name == "PART";
                if (DropBadNumbers(child) > 0 && part)
                    return false;
                foreach (ConfigNode below in child.nodes)
                    DropBadNumbersBelow(below);
            }
            return true;
        }

        private static void DropBadNumbersBelow(ConfigNode node)
        {
            DropBadNumbers(node);
            foreach (ConfigNode child in node.nodes)
                DropBadNumbersBelow(child);
        }

        private static int DropBadNumbers(ConfigNode node)
        {
            int dropped = 0;
            for (int i = node.values.Count - 1; i >= 0; i--)
            {
                ConfigNode.Value value = node.values[i];
                if (!HoldsBadNumber(value.value))
                    continue;
                node.values.Remove(value);
                dropped++;
            }
            return dropped;
        }

        // One number or a comma separated vector of them, as the ghost builder reads them.
        private static bool HoldsBadNumber(string text)
        {
            if (string.IsNullOrEmpty(text))
                return false;
            foreach (string token in text.Split(','))
            {
                string number = token.Trim();
                if (number.Length == 0 || char.IsLetter(number[0]) && "NnIi".IndexOf(number[0]) < 0)
                    continue;
                if (double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                        ? Bad(value)
                        : IsOverflow(number))
                    return true;
            }
            return false;
        }

        // The Windows runtime refuses a number past the double range where mono reads infinity.
        private static bool IsOverflow(string number)
        {
            int exponent = number.IndexOfAny(new[] { 'e', 'E' });
            return exponent > 0 && exponent < number.Length - 1
                && double.TryParse(number.Substring(0, exponent), NumberStyles.Float, CultureInfo.InvariantCulture, out _)
                && IsDigits(number, number[exponent + 1] == '+' ? exponent + 2 : exponent + 1);
        }

        private static bool IsDigits(string text, int from)
        {
            for (int i = from; i < text.Length; i++)
                if (text[i] < '0' || text[i] > '9')
                    return false;
            return from < text.Length;
        }

        /// <summary>
        /// Blanks every PART this install does not have and returns how many are left. The node keeps
        /// its place, id and position, because the other parts name their parent by its position in the
        /// list; without a name the ghost build passes it over. A kerbal on EVA always stays: the ghost
        /// dresser puts a part this install has in place of a suit it lacks (multiplayer design 7.4 and 7.6).
        /// </summary>
        internal static int StripMissingParts(ConfigNode snapshot, Func<string, bool> hasPart, List<string> missing)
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
                    here = GhostPlaybackLogic.IsSplashKerbalPartName(name) || hasPart(name);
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

        private static string DescribeMissing(List<string> missing)
        {
            const int MaxNamed = 10;
            if (missing.Count == 0)
                return "";
            return " missing=" + ForLog(string.Join(",", missing.GetRange(0, Math.Min(MaxNamed, missing.Count)).ToArray()))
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
