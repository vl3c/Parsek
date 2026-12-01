using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>Where a ghost's final attitude comes from on one frame.</summary>
    internal enum GhostAttitudeClass
    {
        /// <summary>The recorded attitude (physics frames, surface, relative, body-fixed).</summary>
        Recorded,
        /// <summary>The aligned attitude of an orbit-driven placement (nose along velocity).</summary>
        Aligned,
    }

    /// <summary>One controllable ghost's final pose for one frame, as the seam ease reads it.</summary>
    internal struct GhostAttitudeFrame
    {
        public int GhostId;
        public string RecordingId;
        public bool Aligned;
        /// <summary>The attitude the placement decoded this frame (world).</summary>
        public Quaternion Target;
        /// <summary>The placement body's <c>bodyTransform.rotation</c>; identity when no body.</summary>
        public Quaternion BodyRotation;
        /// <summary>The placement body's name; null when the placement has no body.</summary>
        public string BodyName;
        /// <summary>The ghost's position minus the body's (floating-origin free).</summary>
        public Vector3d BodyRelativePosition;
        public double PlaybackUT;
        /// <summary>Real seconds (Unity unscaled time), so the ease reads the same at any warp.</summary>
        public float RealTime;
        public int FrameCount;
        public bool Watched;
    }

    /// <summary>
    /// The ghost attitude seam ease (docs/dev/design-ghost-attitude-seams.md): when a
    /// controllable ghost's attitude source changes between Recorded and Aligned, its final
    /// attitude eases from the last shown one to the new target over <see cref="EaseSeconds"/>
    /// of real time; a watch moving from ghost A to a new ghost B seeds B's ease from A's last
    /// attitude. Owned by the flight playback host and driven only by its final writer
    /// (<c>ParsekFlightPlaybackHost.ApplyGhostReapplyTransform</c>), so the ease happens in one
    /// place. Display-only: nothing here is saved, and uncontrolled ghosts never reach it.
    /// The decision core (<see cref="BeginFrame(int, float)"/>, <see cref="Resolve"/>)
    /// is pure; the live adapters keep every Unity read in NoInlining helpers.
    /// </summary>
    internal sealed class GhostAttitudeSeams
    {
        internal const float EaseSeconds = 1.5f;
        /// <summary>A source change smaller than this is not a visible snap: no ease.</summary>
        internal const float MinSeamJumpDegrees = 0.5f;
        /// <summary>A ghost not written for longer than this starts over as a first frame.</summary>
        internal const float StaleSeconds = 1.0f;
        internal const float HandoffMaxRealSeconds = 2.0f;
        internal const double HandoffMaxDistanceMeters = 1000.0;
        /// <summary>A position jump past base + speed * |dUT| is a teleport, not motion.</summary>
        internal const double TeleportBaseMeters = 1000.0;
        internal const double TeleportMaxSpeedMetersPerSecond = 30000.0;
        internal const float PruneAfterSeconds = 5.0f;
        private const float PruneIntervalSeconds = 2.0f;
        private const double UtBackwardsEpsilon = 1e-3;

        private sealed class Track
        {
            public string recordingId;
            public GhostAttitudeClass cls;
            public Quaternion lastAppliedWorld;
            public Quaternion lastAppliedBodyFixed;
            public string bodyName;
            public Vector3d lastBodyRelativePosition;
            public double lastUT;
            public float lastRealTime;
            public int lastFrame;

            public bool easing;
            public Quaternion fromBodyFixed;
            public Quaternion fromWorld;
            public string fromBodyName;
            public float easeStartRealTime;
            public float maxStepDeg;
            public int easeFrames;
        }

        private sealed class PendingHandoff
        {
            public int fromGhostId;
            public string fromRecordingId;
            public float createdRealTime;
        }

        private struct AxisEntry
        {
            public GameObject ghost;
            public bool controllable;
            public Quaternion alignedFrameRotation;
        }

        private readonly Dictionary<int, Track> tracks = new Dictionary<int, Track>();
        private readonly Dictionary<int, AxisEntry> axes = new Dictionary<int, AxisEntry>();
        private readonly List<int> pruneScratch = new List<int>();
        private PendingHandoff pendingHandoff;
        private int watchedGhostId;
        private float lastPruneRealTime = float.NegativeInfinity;
        private float frameRealTime;
        private int frameCount = -1;

        internal int TrackCountForTesting => tracks.Count;
        internal bool HasPendingHandoffForTesting => pendingHandoff != null;
        internal bool IsEasingForTesting(int ghostId) => tracks.TryGetValue(ghostId, out Track t) && t.easing;

        // ------------------------------------------------------------------
        // Pure decision core
        // ------------------------------------------------------------------

        /// <summary>
        /// Starts a frame: notes a watch change (the source of a possible hand-off seed),
        /// expires an old hand-off and prunes ghosts not written for a while.
        /// </summary>
        internal void BeginFrame(int watchedId, float realTime)
        {
            if (watchedId != watchedGhostId)
            {
                if (watchedGhostId != 0 && tracks.ContainsKey(watchedGhostId))
                {
                    pendingHandoff = new PendingHandoff
                    {
                        fromGhostId = watchedGhostId,
                        fromRecordingId = tracks[watchedGhostId].recordingId,
                        createdRealTime = realTime,
                    };
                }
                watchedGhostId = watchedId;
            }

            if (pendingHandoff != null
                && realTime - pendingHandoff.createdRealTime > 2f * HandoffMaxRealSeconds)
            {
                ParsekLog.Verbose("GhostAttitude",
                    "Attitude seam: watch handoff expired from=" + FormatId(pendingHandoff.fromRecordingId)
                    + " reason=no-new-ghost");
                pendingHandoff = null;
            }

            if (realTime - lastPruneRealTime >= PruneIntervalSeconds)
            {
                lastPruneRealTime = realTime;
                PruneTracks(realTime);
            }
        }

        private void PruneTracks(float realTime)
        {
            pruneScratch.Clear();
            foreach (KeyValuePair<int, Track> kv in tracks)
            {
                if (realTime - kv.Value.lastRealTime > PruneAfterSeconds)
                    pruneScratch.Add(kv.Key);
            }
            for (int i = 0; i < pruneScratch.Count; i++)
                tracks.Remove(pruneScratch[i]);
            if (pruneScratch.Count > 0)
                ParsekLog.Verbose("GhostAttitude", string.Format(CultureInfo.InvariantCulture,
                    "Attitude seam tracks pruned: removed={0} kept={1}", pruneScratch.Count, tracks.Count));
        }

        /// <summary>
        /// The attitude to show for one controllable ghost on one frame: the target, or the
        /// eased blend toward it while a seam ease runs.
        /// </summary>
        internal Quaternion Resolve(GhostAttitudeFrame f)
        {
            GhostAttitudeClass cls = f.Aligned ? GhostAttitudeClass.Aligned : GhostAttitudeClass.Recorded;
            Track t;
            bool fresh = !tracks.TryGetValue(f.GhostId, out t)
                || f.RealTime - t.lastRealTime > StaleSeconds;
            if (fresh)
                return ResolveFirstFrame(f, cls);

            if (f.FrameCount == t.lastFrame)
                return t.lastAppliedWorld;

            Quaternion prevNow = WorldFromStored(t.lastAppliedBodyFixed, t.bodyName, t.lastAppliedWorld, f);
            string discontinuity = DetectDiscontinuity(t, f);
            if (discontinuity != null)
            {
                if (t.easing || t.cls != cls)
                {
                    ParsekLog.VerboseRateLimited("GhostAttitude", "attitude-seam-skip|" + FormatId(f.RecordingId),
                        string.Format(CultureInfo.InvariantCulture,
                            "Attitude seam skipped: rec={0} reason={1} from={2} to={3} ut={4:F1}",
                            FormatId(f.RecordingId), discontinuity, t.cls, cls, f.PlaybackUT), 1.0);
                }
                t.easing = false;
                t.cls = cls;
                return Store(t, f, f.Target);
            }

            if (t.cls != cls)
            {
                float jump = TrajectoryMath.ComputeQuaternionAngleDegrees(prevNow, f.Target);
                GhostAttitudeClass fromCls = t.cls;
                t.cls = cls;
                if (jump >= MinSeamJumpDegrees)
                {
                    StartEase(t, f, prevNow);
                    LogSeamStart(f, fromCls, cls, jump);
                }
            }

            Quaternion applied = f.Target;
            if (t.easing)
                applied = AdvanceEase(t, f, prevNow);
            return Store(t, f, applied);
        }

        private Quaternion ResolveFirstFrame(GhostAttitudeFrame f, GhostAttitudeClass cls)
        {
            Track t;
            if (!tracks.TryGetValue(f.GhostId, out t))
            {
                t = new Track();
                tracks[f.GhostId] = t;
            }
            t.recordingId = f.RecordingId;
            t.cls = cls;
            t.easing = false;
            t.lastUT = f.PlaybackUT;

            Quaternion applied = f.Target;
            if (f.Watched && pendingHandoff != null && pendingHandoff.fromGhostId != f.GhostId)
            {
                PendingHandoff h = pendingHandoff;
                pendingHandoff = null;
                if (TryAcceptHandoff(h, f, out Quaternion fromWorld, out string refusal))
                {
                    float jump = TrajectoryMath.ComputeQuaternionAngleDegrees(fromWorld, f.Target);
                    if (jump >= MinSeamJumpDegrees)
                    {
                        StartEase(t, f, fromWorld);
                        ParsekLog.Info("GhostAttitude", string.Format(CultureInfo.InvariantCulture,
                            "Attitude seam: watch handoff from={0} to={1} jumpDeg={2:F1} ease={3:F1}s ut={4:F1}",
                            FormatId(h.fromRecordingId), FormatId(f.RecordingId), jump, EaseSeconds, f.PlaybackUT));
                        applied = AdvanceEase(t, f, fromWorld);
                    }
                }
                else
                {
                    ParsekLog.Verbose("GhostAttitude", string.Format(CultureInfo.InvariantCulture,
                        "Attitude seam: watch handoff refused from={0} to={1} reason={2} ut={3:F1}",
                        FormatId(h.fromRecordingId), FormatId(f.RecordingId), refusal, f.PlaybackUT));
                }
            }
            return Store(t, f, applied);
        }

        private bool TryAcceptHandoff(PendingHandoff h, GhostAttitudeFrame f,
            out Quaternion fromWorld, out string refusal)
        {
            fromWorld = f.Target;
            refusal = null;
            if (!tracks.TryGetValue(h.fromGhostId, out Track a))
            {
                refusal = "source-gone";
                return false;
            }
            if (f.RealTime - a.lastRealTime > HandoffMaxRealSeconds)
            {
                refusal = "time";
                return false;
            }
            if (string.IsNullOrEmpty(a.bodyName) || a.bodyName != f.BodyName)
            {
                refusal = "body";
                return false;
            }
            if ((f.BodyRelativePosition - a.lastBodyRelativePosition).magnitude > HandoffMaxDistanceMeters)
            {
                refusal = "distance";
                return false;
            }
            fromWorld = WorldFromStored(a.lastAppliedBodyFixed, a.bodyName, a.lastAppliedWorld, f);
            return true;
        }

        private static string DetectDiscontinuity(Track t, GhostAttitudeFrame f)
        {
            if (f.PlaybackUT < t.lastUT - UtBackwardsEpsilon)
                return "ut-backwards";
            if (!string.IsNullOrEmpty(f.BodyName) && f.BodyName == t.bodyName)
            {
                double allowed = TeleportBaseMeters
                    + System.Math.Abs(f.PlaybackUT - t.lastUT) * TeleportMaxSpeedMetersPerSecond;
                if ((f.BodyRelativePosition - t.lastBodyRelativePosition).magnitude > allowed)
                    return "teleport";
            }
            return null;
        }

        private static void StartEase(Track t, GhostAttitudeFrame f, Quaternion fromWorldNow)
        {
            t.easing = true;
            t.fromWorld = fromWorldNow;
            t.fromBodyName = f.BodyName;
            t.fromBodyFixed = string.IsNullOrEmpty(f.BodyName)
                ? fromWorldNow
                : TrajectoryMath.PureMultiply(TrajectoryMath.PureInverse(f.BodyRotation), fromWorldNow);
            t.easeStartRealTime = f.RealTime;
            t.maxStepDeg = 0f;
            t.easeFrames = 0;
        }

        private static Quaternion AdvanceEase(Track t, GhostAttitudeFrame f, Quaternion prevNow)
        {
            float elapsed = f.RealTime - t.easeStartRealTime;
            Quaternion from = WorldFromStored(t.fromBodyFixed, t.fromBodyName, t.fromWorld, f);
            Quaternion applied;
            bool done = elapsed >= EaseSeconds;
            if (done)
            {
                applied = f.Target;
            }
            else
            {
                float w = EaseWeight(elapsed);
                applied = TrajectoryMath.PureSlerp(from, f.Target, w);
            }

            float step = TrajectoryMath.ComputeQuaternionAngleDegrees(prevNow, applied);
            if (step > t.maxStepDeg)
                t.maxStepDeg = step;
            t.easeFrames++;

            if (done)
            {
                t.easing = false;
                string message = string.Format(CultureInfo.InvariantCulture,
                    "Attitude ease done: rec={0} maxStepDeg={1:F2} frames={2}",
                    FormatId(f.RecordingId), t.maxStepDeg, t.easeFrames);
                if (f.Watched)
                    ParsekLog.InfoRateLimited("GhostAttitude", "attitude-ease-done|" + FormatId(f.RecordingId), message, 0.25);
                else
                    ParsekLog.VerboseRateLimited("GhostAttitude", "attitude-ease-done|" + FormatId(f.RecordingId), message, 0.25);
            }
            return applied;
        }

        /// <summary>Smoothstep weight of an ease <paramref name="elapsedSeconds"/> in; 0..1, monotone.</summary>
        internal static float EaseWeight(float elapsedSeconds)
        {
            float x = elapsedSeconds / EaseSeconds;
            if (x <= 0f) return 0f;
            if (x >= 1f) return 1f;
            return x * x * (3f - 2f * x);
        }

        private static Quaternion WorldFromStored(
            Quaternion bodyFixed, string storedBodyName, Quaternion storedWorld, GhostAttitudeFrame f)
        {
            if (!string.IsNullOrEmpty(storedBodyName) && storedBodyName == f.BodyName)
                return TrajectoryMath.PureMultiply(f.BodyRotation, bodyFixed);
            return storedWorld;
        }

        private static Quaternion Store(Track t, GhostAttitudeFrame f, Quaternion applied)
        {
            t.recordingId = f.RecordingId;
            t.lastAppliedWorld = applied;
            t.lastAppliedBodyFixed = string.IsNullOrEmpty(f.BodyName)
                ? applied
                : TrajectoryMath.PureMultiply(TrajectoryMath.PureInverse(f.BodyRotation), applied);
            t.bodyName = f.BodyName;
            t.lastBodyRelativePosition = f.BodyRelativePosition;
            t.lastUT = f.PlaybackUT;
            t.lastRealTime = f.RealTime;
            t.lastFrame = f.FrameCount;
            return applied;
        }

        private static void LogSeamStart(GhostAttitudeFrame f, GhostAttitudeClass from, GhostAttitudeClass to, float jump)
        {
            string message = string.Format(CultureInfo.InvariantCulture,
                "Attitude seam: rec={0} from={1} to={2} jumpDeg={3:F1} ease={4:F1}s ut={5:F1}",
                FormatId(f.RecordingId), from, to, jump, EaseSeconds, f.PlaybackUT);
            if (f.Watched)
                ParsekLog.InfoRateLimited("GhostAttitude", "attitude-seam|" + FormatId(f.RecordingId), message, 0.25);
            else
                ParsekLog.VerboseRateLimited("GhostAttitude", "attitude-seam|" + FormatId(f.RecordingId), message, 0.25);
        }

        private static string FormatId(string recordingId)
            => string.IsNullOrEmpty(recordingId) ? "<none>" : recordingId;

        // ------------------------------------------------------------------
        // Live adapters (flight scene only; tests drive the core above)
        // ------------------------------------------------------------------

        /// <summary>
        /// The aligned orbital-frame rotation for a CONTROLLABLE ghost (its build tagged it with
        /// a command part); false for an uncontrolled or untagged ghost, which keeps today's
        /// attitude. Cached per ghost instance, so the tag is read once.
        /// </summary>
        internal bool TryGetAlignedFrameRotation(GameObject ghost, out Quaternion alignedFrameRotation)
        {
            alignedFrameRotation = Quaternion.identity;
            if (ReferenceEquals(ghost, null))
                return false;
            AxisEntry entry = ResolveAxisEntry(ghost);
            alignedFrameRotation = entry.alignedFrameRotation;
            return entry.controllable;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private AxisEntry ResolveAxisEntry(GameObject ghost)
        {
            int id = ghost.GetInstanceID();
            if (axes.TryGetValue(id, out AxisEntry cached))
                return cached;
            GhostAttitudeAxisTag tag = ghost.GetComponent<GhostAttitudeAxisTag>();
            var entry = new AxisEntry
            {
                ghost = ghost,
                controllable = tag != null && tag.controllable,
                alignedFrameRotation = tag != null ? tag.alignedFrameRotation : Quaternion.identity,
            };
            axes[id] = entry;
            return entry;
        }

        /// <summary>LateUpdate start: the watched ghost, the frame's real time, the caches' prune.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void BeginFrame(ParsekFlight host)
        {
            frameRealTime = Time.unscaledTime;
            frameCount = Time.frameCount;
            int watchedId = 0;
            WatchModeController watch = host != null ? host.WatchMode : null;
            if (watch != null && watch.IsWatchingGhost && host.Engine != null
                && host.Engine.TryGetGhostState(watch.WatchedRecordingIndex, out GhostPlaybackState ws)
                && ws != null && ws.ghost != null)
            {
                watchedId = ws.ghost.GetInstanceID();
            }
            if (frameRealTime - lastPruneRealTime >= PruneIntervalSeconds)
                PruneDestroyedAxes();
            BeginFrame(watchedId, frameRealTime);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void PruneDestroyedAxes()
        {
            pruneScratch.Clear();
            foreach (KeyValuePair<int, AxisEntry> kv in axes)
            {
                if (kv.Value.ghost == null)
                    pruneScratch.Add(kv.Key);
            }
            for (int i = 0; i < pruneScratch.Count; i++)
                axes.Remove(pruneScratch[i]);
        }

        /// <summary>
        /// The final writer's attitude for one re-apply entry: unchanged for an uncontrolled
        /// ghost, else the target eased across an attitude seam.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal Quaternion ResolveFinalRotation(
            ParsekFlight.GhostPosEntry entry, Vector3d targetPosition, Quaternion targetRotation)
        {
            if (entry.ghost == null || frameCount < 0)
                return targetRotation;
            AxisEntry axis = ResolveAxisEntry(entry.ghost);
            if (!axis.controllable)
                return targetRotation;

            CelestialBody body = ResolveAttitudeBody(entry);
            bool hasBody = body != null && body.bodyTransform != null;
            int id = entry.ghost.GetInstanceID();
            var f = new GhostAttitudeFrame
            {
                GhostId = id,
                RecordingId = ParsekFlightPlaybackHost.ResolveGhostPosEntryRecordingId(entry),
                Aligned = entry.attitudeAligned,
                Target = targetRotation,
                BodyRotation = hasBody ? body.bodyTransform.rotation : Quaternion.identity,
                BodyName = hasBody ? body.bodyName : null,
                BodyRelativePosition = hasBody ? targetPosition - body.position : targetPosition,
                PlaybackUT = entry.mode == ParsekFlight.GhostPosMode.Orbit ? entry.orbitUT : entry.pointUT,
                RealTime = frameRealTime,
                FrameCount = frameCount,
                Watched = id == watchedGhostId,
            };
            return Resolve(f);
        }

        private static CelestialBody ResolveAttitudeBody(ParsekFlight.GhostPosEntry entry)
        {
            switch (entry.mode)
            {
                case ParsekFlight.GhostPosMode.Orbit:
                    return entry.orbitBody;
                case ParsekFlight.GhostPosMode.CheckpointPoint:
                    return entry.orbitBody ?? entry.bodyBefore;
                default:
                    return entry.bodyBefore;
            }
        }
    }
}
