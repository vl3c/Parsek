using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A diagnostic census of the sounds playing around a ghost build near the camera (todo
    /// REWATCH-EVA-BLEEP): a short sound plays at every EVA exit and board in a rewatch and the
    /// log does not name it. When a timeline ghost finishes building within
    /// <see cref="NearCameraMeters"/> of the flight camera, the census lists every AudioSource
    /// that is playing, at the build itself and a few frames after it
    /// (<see cref="SampleFrameOffsets"/>), with its object path, clip, volume and whether it sits
    /// under a Parsek ghost. One line per sample, a bounded entry list, at most one sequence per
    /// <see cref="MinSecondsBetweenSequences"/> and <see cref="MaxSequencesPerScene"/> per
    /// scene; nothing runs unless Verbose logging is on.
    /// </summary>
    internal static class GhostAudioCensus
    {
        internal const string Tag = "GhostAudio";
        internal const double NearCameraMeters = 2500.0;
        internal const double MinSecondsBetweenSequences = 1.0;
        internal const int MaxSequencesPerScene = 200;
        internal const int MaxEntriesPerLine = 24;
        // The build frame, then 1, 3, 10 and 30 frames after it: a one-shot blip of a fraction
        // of a second is still playing on one of them.
        internal static readonly int[] SampleFrameOffsets = { 0, 1, 3, 10, 30 };
        internal const string GhostRootPrefix = "Parsek_";

        // Sequence state: one sequence at a time; a scene change drops it.
        private static int sequenceId;
        private static int sequencesThisScene;
        private static string sequenceReason;
        private static int sequenceStartFrame = -1;
        private static int nextSampleIndex;
        private static double lastSequenceStartRealtime = double.NegativeInfinity;

        /// <summary>
        /// Whether a ghost build starts a new census sequence. Pure.
        /// </summary>
        internal static bool ShouldStartSequence(bool verbose, bool inFlight, double distanceToCamera,
            bool sequenceRunning, double nowRealtime, double lastStartRealtime, int sequencesSoFar)
        {
            if (!verbose || !inFlight) return false;
            if (double.IsNaN(distanceToCamera) || distanceToCamera > NearCameraMeters) return false;
            if (sequenceRunning) return false;
            if (sequencesSoFar >= MaxSequencesPerScene) return false;
            return nowRealtime - lastStartRealtime >= MinSecondsBetweenSequences;
        }

        /// <summary>The sample index due at <paramref name="framesSinceStart"/>, or -1. Pure.</summary>
        internal static int DueSample(int nextIndex, int framesSinceStart)
        {
            if (nextIndex < 0 || nextIndex >= SampleFrameOffsets.Length) return -1;
            return framesSinceStart >= SampleFrameOffsets[nextIndex] ? nextIndex : -1;
        }

        /// <summary>One playing source as the census line names it. Pure.</summary>
        internal static string FormatEntry(string path, string clip, float volume, bool mute, bool loop,
            bool playOnAwake, float time, float spatialBlend)
        {
            bool ghost = !string.IsNullOrEmpty(path) && path.StartsWith(GhostRootPrefix, StringComparison.Ordinal);
            return string.Format(CultureInfo.InvariantCulture,
                "{{path='{0}' clip='{1}' vol={2:F2} mute={3} loop={4} playOnAwake={5} t={6:F2} blend={7:F2} ghost={8}}}",
                path ?? "<null>", clip ?? "<none>", volume, mute, loop, playOnAwake, time, spatialBlend, ghost);
        }

        /// <summary>The census line of one sample. Pure.</summary>
        internal static string FormatLine(int sequence, int sample, int frameOffset, string reason,
            int sources, List<string> playing, int playingTotal)
        {
            var sb = new StringBuilder();
            sb.Append("Audio census seq=").Append(sequence.ToString(CultureInfo.InvariantCulture))
              .Append(" sample=").Append(sample.ToString(CultureInfo.InvariantCulture))
              .Append(" frame=+").Append(frameOffset.ToString(CultureInfo.InvariantCulture))
              .Append(" reason=").Append(reason ?? "<none>")
              .Append(" sources=").Append(sources.ToString(CultureInfo.InvariantCulture))
              .Append(" playing=").Append(playingTotal.ToString(CultureInfo.InvariantCulture));
            if (playing != null && playing.Count > 0)
            {
                sb.Append(" list=");
                sb.Append(string.Join(" ", playing.ToArray()));
                if (playingTotal > playing.Count)
                    sb.Append(" (+").Append((playingTotal - playing.Count).ToString(CultureInfo.InvariantCulture)).Append(" more)");
            }
            return sb.ToString();
        }

        /// <summary>
        /// A timeline ghost finished building: start a census sequence when it is near the
        /// camera (and nothing else holds the census), and take the build-frame sample now.
        /// </summary>
        internal static void RequestAfterGhostBuild(string ghostName, GameObject ghost)
        {
            if (!ParsekLog.WritesVerbose || ghost == null) return;
            try
            {
                RequestAfterGhostBuildCore(ghostName, ghost);
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose(Tag, "Audio census skipped: " + ex.GetType().Name + " " + ex.Message);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RequestAfterGhostBuildCore(string ghostName, GameObject ghost)
        {
            bool inFlight = HighLogic.LoadedScene == GameScenes.FLIGHT;
            double distance = double.NaN;
            FlightCamera cam = FlightCamera.fetch;
            if (cam != null)
                distance = Vector3.Distance(cam.transform.position, ghost.transform.position);
            int frame = Time.frameCount;
            double now = Time.realtimeSinceStartup;
            bool running = sequenceStartFrame >= 0;
            if (!ShouldStartSequence(true, inFlight, distance, running, now, lastSequenceStartRealtime, sequencesThisScene))
                return;
            sequenceId++;
            sequencesThisScene++;
            sequenceReason = "ghost-build:'" + (ghostName ?? ghost.name) + "'@"
                + distance.ToString("F0", CultureInfo.InvariantCulture) + "m";
            sequenceStartFrame = frame;
            nextSampleIndex = 0;
            lastSequenceStartRealtime = now;
            Tick();
        }

        /// <summary>
        /// Takes the sequence's due sample, if any. Called once per frame from the flight
        /// controller's Update, and by a request for its build-frame sample.
        /// </summary>
        internal static void Tick()
        {
            if (sequenceStartFrame < 0) return;
            if (!ParsekLog.WritesVerbose)
            {
                sequenceStartFrame = -1;
                return;
            }
            try
            {
                TickCore();
            }
            catch (Exception ex)
            {
                sequenceStartFrame = -1;
                ParsekLog.Verbose(Tag, "Audio census stopped: " + ex.GetType().Name + " " + ex.Message);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TickCore()
        {
            int since = Time.frameCount - sequenceStartFrame;
            int due = DueSample(nextSampleIndex, since);
            if (due < 0) return;
            AudioSource[] all = UnityEngine.Object.FindObjectsOfType<AudioSource>();
            var entries = new List<string>();
            int playing = 0;
            for (int i = 0; i < all.Length; i++)
            {
                AudioSource s = all[i];
                if (s == null || !s.isPlaying) continue;
                playing++;
                if (entries.Count >= MaxEntriesPerLine) continue;
                entries.Add(FormatEntry(PathOf(s.transform), s.clip != null ? s.clip.name : null,
                    s.volume, s.mute, s.loop, s.playOnAwake, s.time, s.spatialBlend));
            }
            ParsekLog.Verbose(Tag, FormatLine(sequenceId, due, since, sequenceReason, all.Length, entries, playing));
            nextSampleIndex = due + 1;
            if (nextSampleIndex >= SampleFrameOffsets.Length) sequenceStartFrame = -1;
        }

        private static string PathOf(Transform t)
        {
            if (t == null) return null;
            var parts = new List<string>();
            for (int guard = 0; t != null && guard < 12; guard++, t = t.parent)
                parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }

        /// <summary>A scene change: drop the running sequence and the per-scene count.</summary>
        internal static void ResetForScene()
        {
            sequenceStartFrame = -1;
            nextSampleIndex = 0;
            sequencesThisScene = 0;
            sequenceReason = null;
            lastSequenceStartRealtime = double.NegativeInfinity;
        }
    }
}
