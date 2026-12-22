using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Parsek
{
    /// <summary>
    /// Derives one shared file from the save's own, a small piece of work per <see cref="Step"/>: a
    /// large flight takes tens of milliseconds, and the game draws a frame every sixteen. It only
    /// reads the save.
    /// </summary>
    internal abstract class PublicPayloadJob
    {
        /// <summary>The save holds no file with the bytes that the recording names.</summary>
        internal const string ReasonFileMissing = "file-missing";
        /// <summary>The file cannot be read now; another program may hold it.</summary>
        internal const string ReasonFileUnread = "file-unread";
        internal const string Tag = "RaceExport";

        /// <summary>
        /// Bytes compressed in one step. With 32 KiB the compressor's step is no longer than the one
        /// that reads the file, which cannot be cut.
        /// </summary>
        private const int CompressStep = 32 * 1024;

        internal readonly SidecarKind Source;
        internal readonly string Id;
        internal readonly string SourceHash;
        private IEnumerator<bool> steps;

        protected PublicPayloadJob(SidecarKind source, string id, string sourceHash)
        {
            Source = source;
            Id = id;
            SourceHash = sourceHash;
        }

        /// <summary>What ends the file's name (<see cref="RaceFileNames"/>).</summary>
        internal abstract string Suffix { get; }

        /// <summary>The file to share, once <see cref="Step"/> is through; null with a <see cref="Reason"/>.</summary>
        internal byte[] Bytes { get; private set; }
        internal string Name { get; private set; }
        internal string Reason { get; private set; }
        internal string Detail { get; private set; }

        /// <summary>The failure lies outside the file's bytes, so the same file may be read another time.</summary>
        internal bool CanPass => Reason == ReasonFileMissing || Reason == ReasonFileUnread;

        /// <summary>How the exchange names the bytes of the save a file is derived from. It is written into the own index.</summary>
        internal static string From(SidecarKind source, string sourceHash)
        {
            return source + ":" + sourceHash;
        }

        /// <summary>One piece of the work. True when there is nothing left to do.</summary>
        internal bool Step()
        {
            if (steps == null)
                steps = Steps();
            try
            {
                if (steps.MoveNext() && Reason == null)
                    return false;
            }
            catch (Exception ex)
            {
                // A file that this build cannot take apart costs its own mission, never the scene.
                // A file that ends too early was read: it is damaged, not held by another program.
                Fail(ex is IOException && !(ex is EndOfStreamException) || ex is UnauthorizedAccessException ? ReasonFileUnread : ReasonUnreadable,
                    ex.GetType().Name + ": " + ex.Message);
            }
            return true;
        }

        /// <summary>Why a file is not shared that was read but not understood.</summary>
        protected abstract string ReasonUnreadable { get; }

        /// <summary>The work, each piece ended by a yield. It ends in <see cref="Finish"/> or <see cref="Fail"/>.</summary>
        protected abstract IEnumerator<bool> Steps();

        /// <param name="maxBytes">Largest file of the kind that a reader opens.</param>
        protected void Finish(byte[] bytes, int maxBytes)
        {
            if (bytes.Length > maxBytes)
            {
                Fail(RacePayloadLimits.ReasonTooLarge, "bytes=" + bytes.Length.ToString(CultureInfo.InvariantCulture));
                return;
            }
            Bytes = bytes;
            Name = RaceHash.Name64(bytes);
        }

        protected void Fail(string reason, string detail)
        {
            Reason = reason;
            Detail = detail;
        }

        /// <summary>The save's own file whose bytes the recording names, or null after a <see cref="Fail"/>.</summary>
        protected string SourcePath(string headRelativePath)
        {
            string path = SidecarVersionResolution.Resolve(
                RecordingPaths.ResolveSaveScopedPath(headRelativePath), Id, Source, SourceHash).ReadPath;
            if (path == null)
                Fail(ReasonFileMissing, null);
            return path;
        }

        /// <summary>One step of a compression; true at its end.</summary>
        protected static bool Compressed(PortableDeflate deflate)
        {
            return deflate.Step(CompressStep);
        }
    }

    /// <summary>The ghost file: <see cref="PublicGhostProjection"/> of the snapshot the ghost is drawn from.</summary>
    internal sealed class PublicGhostJob : PublicPayloadJob
    {
        private const int ReadStep = 64 * 1024;

        internal PublicGhostJob(string id, bool fromVessel, string sourceHash)
            : base(SourceKind(fromVessel), id, sourceHash)
        {
        }

        /// <summary>Which of the save's files the ghost comes from.</summary>
        internal static SidecarKind SourceKind(bool fromVessel)
        {
            return fromVessel ? SidecarKind.Vessel : SidecarKind.Ghost;
        }

        internal override string Suffix => RaceFileNames.GhostSuffix;

        protected override string ReasonUnreadable => PublicGhostProjection.ReasonUnreadable;

        protected override IEnumerator<bool> Steps()
        {
            string path = SourcePath(Source == SidecarKind.Vessel
                ? RecordingPaths.BuildVesselSnapshotRelativePath(Id)
                : RecordingPaths.BuildGhostSnapshotRelativePath(Id));
            if (path == null)
                yield break;
            yield return true;

            byte[] text;
            SnapshotSidecarProbe probe;
            if (!SnapshotSidecarCodec.TryReadVerifiedPayload(path, out text, out probe))
            {
                Fail(ReasonUnreadable, probe.FailureReason);
                yield break;
            }
            yield return true;

            var projection = new PublicGhostProjection(text);
            while (!projection.Step(ReadStep))
                yield return true;
            if (projection.Reason != null)
            {
                Fail(projection.Reason, null);
                yield break;
            }
            yield return true;

            byte[] shared = projection.ToArray();
            if (shared.Length > SnapshotSidecarCodec.MaxPayloadBytes)
            {
                Fail(RacePayloadLimits.ReasonTooLarge, null);
                yield break;
            }
            string unsafeText = SnapshotSidecarCodec.DescribeUnsafeText(shared);
            if (unsafeText != null)
            {
                Fail(PublicGhostProjection.ReasonUnsafeText, unsafeText);
                yield break;
            }
            yield return true;

            var deflate = new PortableDeflate(shared);
            while (!Compressed(deflate))
                yield return true;
            Finish(SnapshotSidecarCodec.AssembleFile(shared, deflate.ToArray()), SnapshotSidecarCodec.MaxPayloadBytes);
        }
    }

    /// <summary>
    /// The trajectory file: the recording's own, whatever its layout, without what is private
    /// (<see cref="PublicTrajectoryProjection"/>), in the one layout a race shares
    /// (<see cref="RaceFormat.RecordingLayout"/>) and with no save's number in its header, so one flight
    /// has one file however often the game was saved.
    /// </summary>
    internal sealed class PublicTrajectoryJob : PublicPayloadJob
    {
        private readonly bool parentAnchored;
        private readonly Func<string, double> gravParameterOf;

        /// <param name="gravParameterOf">Of a body by its name; 0 for one this install does not have.</param>
        internal PublicTrajectoryJob(string id, string sourceHash, bool parentAnchored, Func<string, double> gravParameterOf)
            : base(SidecarKind.Prec, id, sourceHash)
        {
            this.parentAnchored = parentAnchored;
            this.gravParameterOf = gravParameterOf;
        }

        internal override string Suffix => RaceFileNames.TrajectorySuffix;

        protected override string ReasonUnreadable => PublicTrajectoryProjection.ReasonUnreadable;

        protected override IEnumerator<bool> Steps()
        {
            string path = SourcePath(RecordingPaths.BuildTrajectoryRelativePath(Id));
            if (path == null)
                yield break;
            yield return true;

            TrajectorySidecarProbe probe;
            if (!TrajectorySidecarBinary.TryProbe(path, out probe) || !probe.Supported)
            {
                Fail(ReasonUnreadable, probe.FailureReason);
                yield break;
            }
            if (probe.RecordingId != Id)
            {
                Fail(ReasonUnreadable, "the file names another recording");
                yield break;
            }
            var flight = new RecordingTrajectoryPayload();
            if (probe.FormatVersion == TrajectorySidecarV2.FormatVersion)
            {
                // TrajectorySidecarV2.Decode, a piece at a time.
                byte[] file = File.ReadAllBytes(path);
                TrajectorySidecarV2.V2Header header = TrajectorySidecarV2.ParseHeader(file, TrajectorySidecarV2.MaxBodyBytes);
                byte[] ownBody = TrajectorySidecarV2.InflateAndVerify(file, header);
                yield return true;
                TrajectorySidecarV2.ParseBody(ownBody, flight);
                yield return true;
                TrajectorySidecarV2.ApplyFlatRule(flight, header);
            }
            else
                TrajectorySidecarBinary.Decode(path, probe, flight);
            yield return true;

            PublicTrajectoryProjection.TakeOutPrivate(flight);
            string reason = PublicTrajectoryProjection.ReasonNotShared(flight, gravParameterOf);
            if (reason != null)
            {
                Fail(reason, null);
                yield break;
            }
            yield return true;

            // The writer takes a recording. This one is never committed: it only carries the lists.
            var carrier = new Recording
            {
                RecordingId = Id,
                Points = flight.Points,
                OrbitSegments = flight.OrbitSegments,
                PartEvents = flight.PartEvents,
                FlagEvents = flight.FlagEvents,
                SegmentEvents = flight.SegmentEvents,
                TrackSections = flight.TrackSections,
            };
            TrajectorySidecarV2.WritePlan plan = TrajectorySidecarV2.PlanWrite(carrier);
            long work = PublicTrajectoryProjection.LoadWork(flight, !plan.SectionAuthoritative, parentAnchored);
            if (work > RacePayloadLimits.MaxTrajectoryWork)
            {
                Fail(RacePayloadLimits.ReasonTooLarge, "work=" + work.ToString(CultureInfo.InvariantCulture));
                yield break;
            }
            yield return true;
            byte[] body = TrajectorySidecarV2.EncodeBody(carrier, plan);
            if (body.Length > TrajectorySidecarV2.MaxBodyBytes)
            {
                Fail(RacePayloadLimits.ReasonTooLarge, null);
                yield break;
            }
            yield return true;

            var deflate = new PortableDeflate(body);
            while (!Compressed(deflate))
                yield return true;
            Finish(TrajectorySidecarV2.AssembleFile(0, Id, plan.HeaderFlags, body, deflate.ToArray()),
                TrajectorySidecarV2.MaxBodyBytes);
        }
    }
}
