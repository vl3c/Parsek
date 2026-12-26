using System;
using System.Collections.Generic;
using System.IO;

namespace Parsek
{
    /// <summary>
    /// Remembers, per recording sidecar set, that the save gate's deep check
    /// (<c>RecordingSidecarStore.AreRecordingFilesCurrentAtPaths</c>) passed, so a later save
    /// whose inputs are unchanged reads no file contents (todo SAVE-CLEAN-RECORDINGS-RECHECKED).
    /// <para>The deep check is a function of: the recording id, its in-memory
    /// <c>Recording.SidecarEpoch</c>, its own <c>Recording.RecordingFormatVersion</c> (the layout
    /// the header must name), whether a vessel / ghost snapshot is expected (which
    /// only decides about a missing file), the three paths, and the bytes of the three files. A
    /// stamp holds all of them, with each file's bytes stood in for by (exists, length, LastWriteTimeUtc ticks), read BEFORE the deep check so a
    /// change during it reads as a miss. Every Parsek sidecar write goes through a temp file and a
    /// replace, which gives the file a fresh write time; a truncation, append or external rewrite
    /// changes the length or the write time too.</para>
    /// <para>A file whose write time is within <see cref="RacyWindow"/> of now is never stamped: a
    /// second write inside the file system's clock granularity could keep the same time and length
    /// (the "racily clean" case), so such a set is deep-checked again on the next save.</para>
    /// <para>What a stamp cannot see: a change that keeps both the length and the write time, which
    /// needs a tool that restores the time on purpose, or bit rot under an unchanged directory entry.
    /// The load path still reads and checks every file in full.</para>
    /// </summary>
    internal static class SidecarVerifiedStamps
    {
        internal static TimeSpan RacyWindow => TimeSpan.FromSeconds(2);

        internal struct FileState
        {
            public bool Exists;
            public long Length;
            public long WriteTicksUtc;

            public bool SameAs(FileState other)
            {
                return Exists == other.Exists
                    && Length == other.Length
                    && WriteTicksUtc == other.WriteTicksUtc;
            }
        }

        internal sealed class Stamp
        {
            public string RecordingId;
            public int SidecarEpoch;
            // The trajectory format / schema generation and snapshot format the deep check
            // accepted: the recording's own layout (design-recorder-format-step.md 4.1; a v1
            // recording keeps 1, a v2 recording 2), the build's current generation and snapshot
            // format. A stamp is only honoured while those are still what the deep check would
            // accept, so a stamp never answers "current" for a version today's check would
            // rewrite (a lifted merge target whose number moved 1 -> 2 misses), or the other
            // way round.
            public int AcceptedFormatVersion;
            public int AcceptedSchemaGeneration;
            public int AcceptedSnapshotFormatVersion;
            public bool VesselExpected;
            public bool GhostExpected;
            public string PrecPath;
            public string VesselPath;
            public string GhostPath;
            public FileState Prec;
            public FileState Vessel;
            public FileState Ghost;

            public void ReadFileStates()
            {
                Prec = ReadFileState(PrecPath);
                Vessel = ReadFileState(VesselPath);
                Ghost = ReadFileState(GhostPath);
            }

            public bool Matches(Stamp other)
            {
                return other != null
                    && string.Equals(RecordingId, other.RecordingId, StringComparison.Ordinal)
                    && SidecarEpoch == other.SidecarEpoch
                    && AcceptedFormatVersion == other.AcceptedFormatVersion
                    && AcceptedSchemaGeneration == other.AcceptedSchemaGeneration
                    && AcceptedSnapshotFormatVersion == other.AcceptedSnapshotFormatVersion
                    && string.Equals(PrecPath, other.PrecPath, StringComparison.Ordinal)
                    && string.Equals(VesselPath, other.VesselPath, StringComparison.Ordinal)
                    && string.Equals(GhostPath, other.GhostPath, StringComparison.Ordinal)
                    && Prec.SameAs(other.Prec)
                    && Vessel.SameAs(other.Vessel)
                    && Ghost.SameAs(other.Ghost)
                    // The deep check verifies a snapshot file that exists whether or not one is
                    // expected, so what is expected only decides about a file that is not there. A
                    // load outside the Space Center drops the vessel snapshot of every past flight
                    // from memory, and their files need no second read for it.
                    && (!other.VesselExpected || other.Vessel.Exists)
                    && (!other.GhostExpected || other.Ghost.Exists);
            }
        }

        // Keyed by the resolved .prec path (it names the save folder and the recording id).
        private static readonly Dictionary<string, Stamp> stamps =
            new Dictionary<string, Stamp>(StringComparer.Ordinal);

        // Monotonic counters (never reset): a save logs its own delta, a test reads its own delta.
        internal static long DeepChecks { get; private set; }
        internal static long StampHits { get; private set; }
        internal static long PayloadReads { get; private set; }

        internal static void CountDeepCheck() { DeepChecks++; }
        internal static void CountPayloadRead() { PayloadReads++; }

        /// <summary>Test seam: when set, replaces <see cref="RacyWindow"/>.</summary>
        internal static TimeSpan? RacyWindowOverrideForTesting;

        /// <summary>Test seam: when set, replaces <see cref="DateTime.UtcNow"/>.</summary>
        internal static Func<DateTime> UtcNowProviderForTesting;

        internal static int Count => stamps.Count;

        internal static FileState ReadFileState(string path)
        {
            var state = new FileState();
            if (string.IsNullOrEmpty(path))
                return state;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists)
                    return state;
                state.Exists = true;
                state.Length = info.Length;
                state.WriteTicksUtc = info.LastWriteTimeUtc.Ticks;
            }
            catch (Exception)
            {
                // Unreadable metadata: Exists stays false with Length -1, a state no stamp holds
                // for an existing file, so the set is deep-checked.
                state.Exists = false;
                state.Length = -1;
            }
            return state;
        }

        /// <summary>
        /// A stamp without its file states (<see cref="Stamp.ReadFileStates"/>). The accepted versions are the ones the deep check accepts
        /// (the caller passes the recording's own trajectory format, the build's current schema
        /// generation and snapshot format), so this type names no recording type.
        /// </summary>
        internal static Stamp Describe(
            string recordingId, int sidecarEpoch,
            int acceptedFormatVersion, int acceptedSchemaGeneration, int acceptedSnapshotFormatVersion,
            bool vesselExpected, bool ghostExpected,
            string precPath, string vesselPath, string ghostPath)
        {
            return new Stamp
            {
                RecordingId = recordingId,
                SidecarEpoch = sidecarEpoch,
                AcceptedFormatVersion = acceptedFormatVersion,
                AcceptedSchemaGeneration = acceptedSchemaGeneration,
                AcceptedSnapshotFormatVersion = acceptedSnapshotFormatVersion,
                VesselExpected = vesselExpected,
                GhostExpected = ghostExpected,
                PrecPath = precPath,
                VesselPath = vesselPath,
                GhostPath = ghostPath,
            };
        }

        /// <summary>True when a stamp for this set holds exactly <paramref name="current"/>.</summary>
        internal static bool IsVerified(Stamp current)
        {
            if (current == null || string.IsNullOrEmpty(current.PrecPath))
                return false;
            if (!stamps.TryGetValue(current.PrecPath, out Stamp held) || !held.Matches(current))
                return false;
            StampHits++;
            return true;
        }

        /// <summary>
        /// Records a passed deep check, unless a file in the set is racily fresh. Returns whether a
        /// stamp was stored.
        /// </summary>
        internal static bool Record(Stamp checkedState)
        {
            if (checkedState == null || string.IsNullOrEmpty(checkedState.PrecPath))
                return false;
            DateTime now = UtcNowProviderForTesting != null ? UtcNowProviderForTesting() : DateTime.UtcNow;
            TimeSpan window = RacyWindowOverrideForTesting ?? RacyWindow;
            if (IsRacy(checkedState.Prec, now, window)
                || IsRacy(checkedState.Vessel, now, window)
                || IsRacy(checkedState.Ghost, now, window))
            {
                stamps.Remove(checkedState.PrecPath);
                return false;
            }
            stamps[checkedState.PrecPath] = checkedState;
            return true;
        }

        /// <summary>A file whose write time is not at least the window older than now.</summary>
        internal static bool IsRacy(FileState state, DateTime nowUtc, TimeSpan window)
        {
            if (!state.Exists)
                return false;
            long ageTicks = nowUtc.Ticks - state.WriteTicksUtc;
            return ageTicks < window.Ticks;
        }

        internal static void Forget(string precPath)
        {
            if (!string.IsNullOrEmpty(precPath))
                stamps.Remove(precPath);
        }

        /// <summary>Drops every stamp (a Cold load, a save-folder change, a test reset).</summary>
        internal static int Clear()
        {
            int dropped = stamps.Count;
            stamps.Clear();
            return dropped;
        }

        internal static void ResetForTesting()
        {
            stamps.Clear();
            RacyWindowOverrideForTesting = null;
            UtcNowProviderForTesting = null;
        }
    }
}
