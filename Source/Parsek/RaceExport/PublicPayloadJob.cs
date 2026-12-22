using System;
using System.Collections.Generic;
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
        internal const string ReasonTooLarge = "too-large";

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
                Fail(ex is IOException || ex is UnauthorizedAccessException ? ReasonFileUnread : ReasonUnreadable,
                    ex.GetType().Name + ": " + ex.Message);
            }
            return true;
        }

        /// <summary>Why a file is not shared that was read but not understood.</summary>
        protected abstract string ReasonUnreadable { get; }

        /// <summary>The work, each piece ended by a yield. It ends in <see cref="Finish"/> or <see cref="Fail"/>.</summary>
        protected abstract IEnumerator<bool> Steps();

        protected void Finish(byte[] bytes)
        {
            Bytes = bytes;
            Name = RaceHash.Name64(bytes);
        }

        protected void Fail(string reason, string detail)
        {
            Reason = reason;
            ParsekLog.Warn(PublicPayloadPass.Tag, "payload not derived: rec=" + Id + " source=" + Source
                + " hash=" + SourceHash + " reason=" + reason + " detail=" + (detail ?? "none"));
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
            : base(RaceExportSource.GhostKind(fromVessel), id, sourceHash)
        {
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
                Fail(ReasonTooLarge, null);
                yield break;
            }
            var deflate = new PortableDeflate(shared);
            while (!Compressed(deflate))
                yield return true;
            Finish(SnapshotSidecarCodec.AssembleFile(shared, deflate.ToArray()));
        }
    }
}
