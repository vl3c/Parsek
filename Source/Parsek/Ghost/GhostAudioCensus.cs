using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A diagnostic census of the sounds playing around a ghost change near the camera (todo
    /// REWATCH-EVA-BLEEP): a short sound plays at every EVA exit and board in a rewatch and the
    /// log does not name it. When a timeline ghost finishes building or is destroyed within
    /// <see cref="NearCameraMeters"/> of the flight camera, or a watch moves to another ghost,
    /// the census reads every playing AudioSource on every frame for
    /// <see cref="WindowFrames"/> frames: the first frame's list in full, then a line only on a
    /// frame whose playing set differs from the frame before (what started, what stopped), and
    /// a closing count. A request inside a running window extends it. At most
    /// <see cref="MaxSequencesPerScene"/> windows a scene; nothing runs unless Verbose logging
    /// is on.
    /// </summary>
    internal static class GhostAudioCensus
    {
        internal const string Tag = "GhostAudio";
        internal const double NearCameraMeters = 2500.0;
        internal const int MaxSequencesPerScene = 200;
        internal const int MaxEntriesPerLine = 24;
        // About 2 s at 60 fps: a one-shot blip of a fraction of a second starts and ends
        // inside it, on frames the census reads.
        internal const int WindowFrames = 120;
        internal const string GhostRootPrefix = "Parsek_";

        // Window state: one window at a time; a scene change drops it.
        private static int sequenceId;
        private static int sequencesThisScene;
        private static string sequenceReason;
        private static int sequenceStartFrame = -1;
        private static int sequenceEndFrame = -1;
        private static int lastSampledFrame = -1;
        private static int changeLines;
        private static readonly Dictionary<int, string> lastPlaying = new Dictionary<int, string>();

        /// <summary>
        /// What a request does: start a window, extend the running one, or nothing. Pure.
        /// </summary>
        internal static CensusRequestAction DecideRequest(bool verbose, bool inFlight, double distanceToCamera,
            bool windowRunning, int sequencesSoFar)
        {
            if (!verbose || !inFlight) return CensusRequestAction.None;
            if (double.IsNaN(distanceToCamera) || distanceToCamera > NearCameraMeters) return CensusRequestAction.None;
            if (windowRunning) return CensusRequestAction.Extend;
            if (sequencesSoFar >= MaxSequencesPerScene) return CensusRequestAction.None;
            return CensusRequestAction.Start;
        }

        /// <summary>
        /// The sources that started and stopped between two frames' playing sets (instance id to
        /// formatted entry). Pure.
        /// </summary>
        internal static void DiffPlaying(Dictionary<int, string> before, Dictionary<int, string> now,
            List<string> started, List<string> stopped)
        {
            foreach (KeyValuePair<int, string> kv in now)
                if (before == null || !before.ContainsKey(kv.Key)) started.Add(kv.Value);
            if (before == null) return;
            foreach (KeyValuePair<int, string> kv in before)
                if (!now.ContainsKey(kv.Key)) stopped.Add(kv.Value);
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

        /// <summary>A census line: the window's first frame (kind full) or a frame that changed. Pure.</summary>
        internal static string FormatLine(int sequence, string kind, int frameOffset, string reason,
            int sources, int playingTotal, List<string> started, List<string> stopped)
        {
            var sb = new StringBuilder();
            sb.Append("Audio census seq=").Append(sequence.ToString(CultureInfo.InvariantCulture))
              .Append(' ').Append(kind)
              .Append(" frame=+").Append(frameOffset.ToString(CultureInfo.InvariantCulture))
              .Append(" reason=").Append(reason ?? "<none>")
              .Append(" sources=").Append(sources.ToString(CultureInfo.InvariantCulture))
              .Append(" playing=").Append(playingTotal.ToString(CultureInfo.InvariantCulture));
            AppendList(sb, kind == "full" ? " list=" : " started=", started);
            AppendList(sb, " stopped=", stopped);
            return sb.ToString();
        }

        private static void AppendList(StringBuilder sb, string label, List<string> entries)
        {
            if (entries == null || entries.Count == 0) return;
            sb.Append(label);
            int n = Math.Min(entries.Count, MaxEntriesPerLine);
            for (int i = 0; i < n; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(entries[i]);
            }
            if (entries.Count > n)
                sb.Append(" (+").Append((entries.Count - n).ToString(CultureInfo.InvariantCulture)).Append(" more)");
        }

        /// <summary>
        /// A ghost near the camera was built or destroyed, or a watch moved to another ghost:
        /// start (or extend) a census window and read this frame. A null ghost (a watch
        /// transfer) counts as at the camera.
        /// </summary>
        internal static void Request(string reason, GameObject ghost)
        {
            if (!ParsekLog.WritesVerbose) return;
            try
            {
                RequestCore(reason, ghost);
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose(Tag, "Audio census skipped: " + ex.GetType().Name + " " + ex.Message);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RequestCore(string reason, GameObject ghost)
        {
            bool inFlight = HighLogic.LoadedScene == GameScenes.FLIGHT;
            double distance = 0.0;
            if (ghost != null)
            {
                FlightCamera cam = FlightCamera.fetch;
                distance = cam != null
                    ? Vector3.Distance(cam.transform.position, ghost.transform.position)
                    : double.NaN;
            }
            bool running = sequenceStartFrame >= 0;
            CensusRequestAction action = DecideRequest(true, inFlight, distance, running, sequencesThisScene);
            if (action == CensusRequestAction.None) return;
            int frame = Time.frameCount;
            string what = reason + (ghost != null ? "@" + distance.ToString("F0", CultureInfo.InvariantCulture) + "m" : "");
            if (action == CensusRequestAction.Extend)
            {
                sequenceEndFrame = frame + WindowFrames;
                ParsekLog.Verbose(Tag, "Audio census seq=" + sequenceId.ToString(CultureInfo.InvariantCulture)
                    + " extended frame=+" + (frame - sequenceStartFrame).ToString(CultureInfo.InvariantCulture)
                    + " reason=" + what);
                return;
            }
            sequenceId++;
            sequencesThisScene++;
            sequenceReason = what;
            sequenceStartFrame = frame;
            sequenceEndFrame = frame + WindowFrames;
            lastSampledFrame = -1;
            changeLines = 0;
            lastPlaying.Clear();
            Tick();
        }

        /// <summary>
        /// Reads this frame's playing sources while a window runs (once a frame). Called from
        /// the flight controller's Update and by a request for its own frame.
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
            int frame = Time.frameCount;
            if (frame == lastSampledFrame) return;
            lastSampledFrame = frame;
            int since = frame - sequenceStartFrame;
            AudioSource[] all = UnityEngine.Object.FindObjectsOfType<AudioSource>();
            var now = new Dictionary<int, string>();
            for (int i = 0; i < all.Length; i++)
            {
                AudioSource s = all[i];
                if (s == null || !s.isPlaying) continue;
                now[s.GetInstanceID()] = FormatEntry(PathOf(s.transform), s.clip != null ? s.clip.name : null,
                    s.volume, s.mute, s.loop, s.playOnAwake, s.time, s.spatialBlend);
            }
            bool first = since <= 0;
            var started = new List<string>();
            var stopped = new List<string>();
            if (first)
            {
                started.AddRange(now.Values);
                ParsekLog.Verbose(Tag, FormatLine(sequenceId, "full", since, sequenceReason, all.Length, now.Count, started, null));
            }
            else
            {
                DiffPlaying(lastPlaying, now, started, stopped);
                if (started.Count > 0 || stopped.Count > 0)
                {
                    changeLines++;
                    ParsekLog.Verbose(Tag, FormatLine(sequenceId, "changed", since, sequenceReason, all.Length, now.Count, started, stopped));
                }
            }
            lastPlaying.Clear();
            foreach (KeyValuePair<int, string> kv in now) lastPlaying[kv.Key] = kv.Value;
            if (frame >= sequenceEndFrame)
            {
                ParsekLog.Verbose(Tag, "Audio census seq=" + sequenceId.ToString(CultureInfo.InvariantCulture)
                    + " done frames=" + (since + 1).ToString(CultureInfo.InvariantCulture)
                    + " changes=" + changeLines.ToString(CultureInfo.InvariantCulture)
                    + " playing=" + now.Count.ToString(CultureInfo.InvariantCulture));
                sequenceStartFrame = -1;
                lastPlaying.Clear();
            }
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

        /// <summary>A scene change: drop the running window and the per-scene count.</summary>
        internal static void ResetForScene()
        {
            sequenceStartFrame = -1;
            sequenceEndFrame = -1;
            lastSampledFrame = -1;
            changeLines = 0;
            sequencesThisScene = 0;
            sequenceReason = null;
            lastPlaying.Clear();
        }
    }

    internal enum CensusRequestAction
    {
        None = 0,
        Start,
        Extend,
    }
}
