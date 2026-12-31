using System;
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
        /// <summary>Seconds the orbit was read ahead of <see cref="PlaybackUT"/> (a direct hop's
        /// held coast, 0 otherwise): the playback UT stands still while the ghost flies on, so the
        /// distance a frame may cover counts both.</summary>
        public double OrbitLeadSeconds;
        /// <summary>Real seconds (Unity unscaled time), so the ease reads the same at any warp.</summary>
        public float RealTime;
        public int FrameCount;
        public bool Watched;
        /// <summary>The aligned placement's coast run, segment and pre-turn target; empty for a recorded one.</summary>
        public GhostCoastPlacement Coast;
        /// <summary>The ship's centre of mass in its root part's axes, where the placement knows it (an orbit).</summary>
        public Vector3? MassCentre;
        /// <summary>The persistent id of the root part (0 unknown): two ghosts with the same one share their axes.</summary>
        public uint RootPart;
        /// <summary>The time warp rate this frame (1 at normal speed), for the pre-turn's start.</summary>
        public float WarpRate;
    }

    /// <summary>
    /// The ghost attitude seam ease (docs/dev/design-ghost-attitude-seams.md): when a
    /// controllable ghost's attitude source changes between Recorded and Aligned, its final
    /// attitude eases from the last shown one to the new target over <see cref="EaseSeconds"/>
    /// of real time; a watch moving from ghost A to a new ghost B seeds B's ease from A's last
    /// attitude. Held by the engine's playback lane and driven only by the final writer
    /// (the playback host's ApplyGhostReapplyTransform, through the positioner's ResolveFinalAttitude), so the ease happens in one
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
        /// <summary>Hand-off distance allowance: this base plus the teleport speed bound times |dUT|.</summary>
        internal const double HandoffMaxDistanceMeters = 1000.0;
        /// <summary>A position jump past base + speed * |dUT| is a teleport, not motion.</summary>
        internal const double TeleportBaseMeters = 1000.0;
        internal const double TeleportMaxSpeedMetersPerSecond = 30000.0;
        internal const float PruneAfterSeconds = 5.0f;
        /// <summary>
        /// The most real time one frame advances an ease (seam, hand-off, pre-turn): a long
        /// frame (warp change, hitch, a busy ghost spawn) cannot finish a turn in one step.
        /// </summary>
        internal const float MaxEaseStepSeconds = 0.1f;
        /// <summary>The pre-turn starts no later than this much game time before the run end.</summary>
        internal const double PreTurnMinLeadGameSeconds = 3.0;
        /// <summary>
        /// The pre-turn window's cap in game time. The pre-turn holds an attitude fixed to the
        /// body while the orbit carries the ghost on: 60 s is about 12 deg of a low Kerbin orbit
        /// and well under a degree of a high one, still a "turn before the burn", where an
        /// uncapped 1.5 s x rate is 75 s at 50x and 150,000 s at 100,000x (many orbits on a
        /// held attitude). Ghosts draw only up to 50x, so the cap acts from 40x on; above it the
        /// turn is not done at the seam and the seam ease finishes it from what is on screen.
        /// </summary>
        internal const double PreTurnMaxLeadGameSeconds = 60.0;
        /// <summary>The pre-turn window is also at most this share of the run, so a short coast is not all turn.</summary>
        internal const double PreTurnMaxRunFraction = 0.25;
        /// <summary>A coast plan not asked for in this long is dropped.</summary>
        internal const float PlanPruneAfterSeconds = 30.0f;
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
            public double lastOrbitLeadSeconds;
            public float lastRealTime;
            public int lastFrame;

            // The centre of mass the last orbit placement knew: the turn that goes on after the coast is about it too.
            public Vector3 massCentre;
            public uint rootPart;

            public bool easing;
            public Quaternion fromBodyFixed;
            public Quaternion fromWorld;
            public string fromBodyName;
            public float easeElapsed;
            public float maxStepDeg;
            public int easeFrames;

            // The aligned placement keys of the last frame (rule 4) and the last logged run.
            public bool hasCoastKeys;
            public double coastRunStartUT;
            public int coastLead;
            public double coastRollDeg;
            public double coastSegmentStartUT;
            public bool hasLoggedRun;
            public double loggedRunStartUT;
            public int loggedLead;
            public GhostCoastLeadSource loggedSource;
            public double loggedRollDeg;

            public PreTurnPhase preTurn;
            public double preTurnRunStartUT;
            public float preTurnElapsed;
            public float preTurnMaxStepDeg;
            public int preTurnFrames;
        }

        private enum PreTurnPhase
        {
            None,
            Turning,
            Holding,
            /// <summary>The run's end attitude was already on screen: nothing to turn.</summary>
            Skipped,
        }

        /// <summary>
        /// A plan's cache key: the recording id and the trajectory's runtime type. A re-aimed
        /// trajectory wraps its recording and shares its id, and the same ghost's placements read
        /// both (the re-aimed one for the transfer, the raw one for a continuation coast and the
        /// trace), so an id-only key would rebuild on every alternation. Not the object itself:
        /// a wrapper may be rebuilt for the same window and would then never hit.
        /// </summary>
        private struct PlanKey : IEquatable<PlanKey>
        {
            public string RecordingId;
            public Type Kind;
            // A re-aimed launch plans its own coasts (its turns); 0 on every other trajectory.
            public double DepartureTurnDeg;
            public double ArrivalTurnDeg;

            public static PlanKey Of(string recordingId, IPlaybackTrajectory traj)
            {
                var window = traj as Reaim.ReaimedTrajectory;
                return new PlanKey
                {
                    RecordingId = recordingId,
                    Kind = traj.GetType(),
                    DepartureTurnDeg = window?.DepartureTurnDeg ?? 0.0,
                    ArrivalTurnDeg = window?.ArrivalTurnDeg ?? 0.0,
                };
            }

            public bool Equals(PlanKey o)
                => string.Equals(RecordingId, o.RecordingId, StringComparison.Ordinal) && Kind == o.Kind
                    && DepartureTurnDeg.Equals(o.DepartureTurnDeg) && ArrivalTurnDeg.Equals(o.ArrivalTurnDeg);

            public override bool Equals(object obj) => obj is PlanKey o && Equals(o);

            public override int GetHashCode()
                => ((((RecordingId != null ? StringComparer.Ordinal.GetHashCode(RecordingId) : 0) * 397)
                    ^ (Kind != null ? Kind.GetHashCode() : 0)) * 397
                    ^ DepartureTurnDeg.GetHashCode()) * 397 ^ ArrivalTurnDeg.GetHashCode();
        }

        private sealed class PlanEntry
        {
            public GhostCoastAttitudePlan plan;
            public float lastUsedRealTime;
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
            public Quaternion reversedFrameRotation;
            public Vector3 noseLocal;
            public uint rootPart;
        }

        private readonly Dictionary<int, Track> tracks = new Dictionary<int, Track>();
        private readonly Dictionary<int, AxisEntry> axes = new Dictionary<int, AxisEntry>();
        private readonly Dictionary<PlanKey, PlanEntry> plans = new Dictionary<PlanKey, PlanEntry>();
        private readonly List<PlanKey> planPruneScratch = new List<PlanKey>();
        private readonly List<int> pruneScratch = new List<int>();
        private PendingHandoff pendingHandoff;
        private int watchedGhostId;
        private float lastPruneRealTime = float.NegativeInfinity;
        private float frameRealTime;
        private float frameWarpRate = 1f;
        private int frameCount = -1;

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
                PrunePlans(realTime);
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

        private void PrunePlans(float realTime)
        {
            planPruneScratch.Clear();
            foreach (KeyValuePair<PlanKey, PlanEntry> kv in plans)
            {
                if (realTime - kv.Value.lastUsedRealTime > PlanPruneAfterSeconds)
                    planPruneScratch.Add(kv.Key);
            }
            for (int i = 0; i < planPruneScratch.Count; i++)
                plans.Remove(planPruneScratch[i]);
            if (planPruneScratch.Count > 0)
                ParsekLog.Verbose("GhostAttitude", string.Format(CultureInfo.InvariantCulture,
                    "Coast attitude plans pruned: removed={0} kept={1}", planPruneScratch.Count, plans.Count));
        }

        /// <summary>
        /// The coast run of an aligned placement (design 5.1 rules 1-2): from the plan of
        /// <paramref name="traj"/> for a ghost whose nose axis is <paramref name="noseLocal"/>,
        /// cached per recording id and trajectory type and rebuilt when the trajectory grows.
        /// With no trajectory, a run of the placement's own segment alone.
        /// </summary>
        internal GhostCoastRun ResolveCoastRun(IPlaybackTrajectory traj, Vector3 noseLocal,
            double placementUT, OrbitSegment placementSegment, Func<string, double> bodyRadius,
            Func<string, double> bodyRotationPeriod)
        {
            if (traj == null)
                return GhostCoastAttitudePlan.Build(null, noseLocal, bodyRadius, bodyRotationPeriod)
                    .Resolve(placementUT, placementSegment);
            string id = traj.RecordingId ?? "<none>";
            PlanKey key = PlanKey.Of(id, traj);
            if (!plans.TryGetValue(key, out PlanEntry entry) || !entry.plan.IsCurrentFor(traj, noseLocal))
            {
                bool rebuilt = entry != null;
                entry = new PlanEntry
                {
                    plan = GhostCoastAttitudePlan.Build(traj, noseLocal, bodyRadius, bodyRotationPeriod),
                };
                plans[key] = entry;
                PlanBuildsForTesting++;
                ParsekLog.VerboseRateLimited("GhostAttitude", "coast-plan|" + id + "|" + key.Kind.Name,
                    string.Format(CultureInfo.InvariantCulture,
                        "Coast attitude plan {0}: rec={1} runs={2} sections={3} segments={4} endUT={5:F1}",
                        rebuilt ? "rebuilt" : "built", id, entry.plan.RunCountForTesting,
                        traj.TrackSections?.Count ?? 0, traj.OrbitSegments?.Count ?? 0, traj.EndUT), 5.0);
            }
            entry.lastUsedRealTime = frameRealTime;
            return entry.plan.Resolve(placementUT, placementSegment);
        }

        internal int CachedPlanCountForTesting => plans.Count;
        internal int PlanBuildsForTesting { get; private set; }

        /// <summary>
        /// The attitude to show for one controllable ghost on one frame: the target, or the
        /// eased blend toward it while a seam ease runs, turned toward the run's end
        /// attitude while a pre-turn runs.
        /// </summary>
        internal Quaternion Resolve(GhostAttitudeFrame f)
        {
            GhostAttitudeClass cls = f.Aligned ? GhostAttitudeClass.Aligned : GhostAttitudeClass.Recorded;
            Track t;
            // A ghost written on the frame right before this one is continuous however long that
            // frame took (rule 5 caps the ease step instead); otherwise a long gap starts over.
            bool fresh = !tracks.TryGetValue(f.GhostId, out t)
                || (f.FrameCount != t.lastFrame + 1 && f.RealTime - t.lastRealTime > StaleSeconds);
            if (fresh)
                return ResolveFirstFrame(f, cls);

            if (f.FrameCount == t.lastFrame)
                return t.lastAppliedWorld;

            float clockStep = ClockStep(f.RealTime - t.lastRealTime);
            if (t.easing)
                t.easeElapsed += clockStep;
            if (t.preTurn == PreTurnPhase.Turning)
                t.preTurnElapsed += clockStep;

            Quaternion prevNow = WorldFromStored(t.lastAppliedBodyFixed, t.bodyName, t.lastAppliedWorld, f);
            string discontinuity = DetectDiscontinuity(t, f);
            if (discontinuity != null)
            {
                if (t.easing || t.cls != cls || t.preTurn == PreTurnPhase.Turning)
                    LogSeamSkipped(t, f, cls, discontinuity, prevNow);
                t.easing = false;
                t.cls = cls;
                ResetPreTurn(t);
                NoteCoast(t, f);
                return Store(t, f, f.Target);
            }

            // The attitude this frame asks for before any ease: the target, turned toward the
            // run's end attitude while a pre-turn runs. An ease always blends from what was on
            // screen to this, so a change during a pre-turn eases too instead of jumping.
            Quaternion desired;
            if (t.cls != cls)
            {
                GhostAttitudeClass fromCls = t.cls;
                t.cls = cls;
                // What is on screen, an unfinished pre-turn included, hands over to this ease.
                ResetPreTurn(t);
                desired = cls == GhostAttitudeClass.Aligned ? ApplyPreTurn(t, f, f.Target, prevNow) : f.Target;
                float jump = TrajectoryMath.ComputeQuaternionAngleDegrees(prevNow, desired);
                if (jump >= MinSeamJumpDegrees)
                {
                    StartEase(t, f, prevNow);
                    LogSeamStart(f, fromCls, cls, jump, null);
                }
            }
            else if (cls == GhostAttitudeClass.Aligned)
            {
                string reason = AlignedChangeReason(t, f);
                if (reason == "run")
                    ResetPreTurn(t);
                desired = ApplyPreTurn(t, f, f.Target, prevNow);
                if (reason != null)
                {
                    // A held pre-turn shows the run's end attitude whatever the segment or lead
                    // does, so such a change measures no jump and needs no ease.
                    float jump = TrajectoryMath.ComputeQuaternionAngleDegrees(prevNow, desired);
                    if (jump >= MinSeamJumpDegrees)
                    {
                        StartEase(t, f, prevNow);
                        LogSeamStart(f, GhostAttitudeClass.Aligned, GhostAttitudeClass.Aligned, jump, reason);
                    }
                }
            }
            else
            {
                desired = f.Target;
            }
            NoteCoast(t, f);

            Quaternion applied = t.easing ? AdvanceEase(t, f, prevNow, desired) : desired;
            return Store(t, f, applied);
        }

        /// <summary>The centre of mass a ghost turns about on a frame that <see cref="Resolve"/> has answered: the
        /// placement's own, else the one its last coast knew (zero when none did).</summary>
        internal Vector3 MassCentreOf(GhostAttitudeFrame f)
        {
            if (!tracks.TryGetValue(f.GhostId, out Track t))
                return f.MassCentre ?? Vector3.zero;
            if (f.MassCentre.HasValue)
                t.massCentre = f.MassCentre.Value;
            return t.massCentre;
        }

        /// <summary>One frame's advance of an ease clock: the real frame time, at most <see cref="MaxEaseStepSeconds"/>.</summary>
        internal static float ClockStep(float realDeltaSeconds)
        {
            if (!(realDeltaSeconds > 0f))
                return 0f;
            return realDeltaSeconds > MaxEaseStepSeconds ? MaxEaseStepSeconds : realDeltaSeconds;
        }

        /// <summary>
        /// Rule 4: what changed between two aligned frames (run, lead, roll, segment), or null.
        /// A run's roll changes only with its run, except when a growing recording's plan is
        /// rebuilt and the run reads a new source with the same lead.
        /// </summary>
        private static string AlignedChangeReason(Track t, GhostAttitudeFrame f)
        {
            if (!t.hasCoastKeys)
                return null;
            GhostCoastPlacement c = f.Coast;
            double runStart = c.Has ? c.Run.StartUT : double.NaN;
            int lead = c.Has ? c.Run.Lead : 1;
            double roll = c.Has ? c.Run.RollDeg : 0.0;
            double segStart = c.Has ? c.SegmentStartUT : double.NaN;
            if (!SameKey(runStart, t.coastRunStartUT))
                return "run";
            if (lead != t.coastLead)
                return "lead";
            if (!SameKey(roll, t.coastRollDeg))
                return "roll";
            if (!SameKey(segStart, t.coastSegmentStartUT))
                return "segment";
            return null;
        }

        private static bool SameKey(double a, double b)
            => a.Equals(b) || (double.IsNaN(a) && double.IsNaN(b));

        /// <summary>Notes this frame's aligned keys and logs a run the first time this ghost shows it.</summary>
        private static void NoteCoast(Track t, GhostAttitudeFrame f)
        {
            if (!f.Aligned)
            {
                t.hasCoastKeys = false;
                return;
            }
            GhostCoastPlacement c = f.Coast;
            t.hasCoastKeys = true;
            t.coastRunStartUT = c.Has ? c.Run.StartUT : double.NaN;
            t.coastLead = c.Has ? c.Run.Lead : 1;
            t.coastRollDeg = c.Has ? c.Run.RollDeg : 0.0;
            t.coastSegmentStartUT = c.Has ? c.SegmentStartUT : double.NaN;
            if (!c.Has)
                return;
            if (t.hasLoggedRun && SameKey(t.loggedRunStartUT, c.Run.StartUT)
                && t.loggedLead == c.Run.Lead && t.loggedSource == c.Run.Source
                && SameKey(t.loggedRollDeg, c.Run.RollDeg))
                return;
            t.hasLoggedRun = true;
            t.loggedRunStartUT = c.Run.StartUT;
            t.loggedLead = c.Run.Lead;
            t.loggedSource = c.Run.Source;
            t.loggedRollDeg = c.Run.RollDeg;
            string message = FormatCoastLine(f.RecordingId, c.Run);
            if (f.Watched)
                ParsekLog.Info("GhostAttitude", message);
            else
                ParsekLog.Verbose("GhostAttitude", message);
        }

        internal static string FormatCoastLine(string recordingId, GhostCoastRun run)
        {
            return "Coast attitude: rec=" + FormatId(recordingId)
                + " run=" + GhostCoastAttitudePlan.FormatRunBounds(run)
                + " lead=" + GhostCoastAttitudePlan.LeadToken(run.Lead)
                + " source=" + GhostCoastAttitudePlan.SourceToken(run.Source)
                + " cos=" + GhostCoastAttitudePlan.FormatCos(run.Cos)
                + " rollDeg=" + run.RollDeg.ToString("F1", CultureInfo.InvariantCulture);
        }

        private static void ResetPreTurn(Track t)
        {
            t.preTurn = PreTurnPhase.None;
            t.preTurnElapsed = 0f;
        }

        /// <summary>
        /// Rule 3: the last part of a run turns from the aligned attitude to the recorded
        /// attitude the run ends in, held fixed to the body. Starts once the game time left is
        /// within <see cref="PreTurnWindowGameSeconds"/>; runs <see cref="EaseSeconds"/> of capped real
        /// time; never goes back; holds the target when done.
        /// </summary>
        private Quaternion ApplyPreTurn(Track t, GhostAttitudeFrame f, Quaternion baseRot, Quaternion prevNow)
        {
            GhostCoastPlacement c = f.Coast;
            if (!c.Has || !c.Run.HasPreTurn || string.IsNullOrEmpty(f.BodyName)
                || f.BodyName != c.Run.PreTurnBodyName)
                return baseRot;
            if (t.preTurn != PreTurnPhase.None && !SameKey(t.preTurnRunStartUT, c.Run.StartUT))
                ResetPreTurn(t);

            Quaternion target = TrajectoryMath.PureMultiply(f.BodyRotation, c.PreTurnTargetBodyFixed);
            double remaining = c.Run.EndUT - f.PlaybackUT;
            if (t.preTurn == PreTurnPhase.None)
            {
                if (!ShouldStartPreTurn(remaining, f.WarpRate, c.Run.EndUT - c.Run.StartUT))
                    return baseRot;
                float jump = TrajectoryMath.ComputeQuaternionAngleDegrees(baseRot, target);
                t.preTurnRunStartUT = c.Run.StartUT;
                if (jump < MinSeamJumpDegrees)
                {
                    t.preTurn = PreTurnPhase.Skipped;
                    ParsekLog.Verbose("GhostAttitude", string.Format(CultureInfo.InvariantCulture,
                        "Attitude pre-turn skipped: rec={0} runEnd={1:F1} jumpDeg={2:F2} reason=already-there",
                        FormatId(f.RecordingId), c.Run.EndUT, jump));
                    return baseRot;
                }
                t.preTurn = PreTurnPhase.Turning;
                t.preTurnElapsed = 0f;
                t.preTurnMaxStepDeg = 0f;
                t.preTurnFrames = 0;
                string message = string.Format(CultureInfo.InvariantCulture,
                    "Attitude pre-turn: rec={0} runEnd={1:F1} remainingGame={2:F1} rate={3:F0} jumpDeg={4:F1} ut={5:F1}",
                    FormatId(f.RecordingId), c.Run.EndUT, remaining, f.WarpRate, jump, f.PlaybackUT);
                if (f.Watched)
                    ParsekLog.Info("GhostAttitude", message);
                else
                    ParsekLog.Verbose("GhostAttitude", message);
            }

            if (t.preTurn == PreTurnPhase.Skipped)
                return baseRot;
            if (t.preTurn == PreTurnPhase.Holding)
                return target;

            bool done = t.preTurnElapsed >= EaseSeconds;
            Quaternion applied = done
                ? target
                : TrajectoryMath.PureSlerp(baseRot, target, EaseWeight(t.preTurnElapsed));
            float step = TrajectoryMath.ComputeQuaternionAngleDegrees(prevNow, applied);
            if (step > t.preTurnMaxStepDeg)
                t.preTurnMaxStepDeg = step;
            t.preTurnFrames++;
            if (done)
            {
                t.preTurn = PreTurnPhase.Holding;
                string message = string.Format(CultureInfo.InvariantCulture,
                    "Attitude pre-turn done: rec={0} maxStepDeg={1:F2} frames={2} leftGame={3:F1}",
                    FormatId(f.RecordingId), t.preTurnMaxStepDeg, t.preTurnFrames, remaining);
                if (f.Watched)
                    ParsekLog.Info("GhostAttitude", message);
                else
                    ParsekLog.Verbose("GhostAttitude", message);
            }
            return applied;
        }

        /// <summary>
        /// The pre-turn's start: the game time left to the run end is within
        /// <see cref="PreTurnWindowGameSeconds"/>.
        /// </summary>
        internal static bool ShouldStartPreTurn(double remainingGameSeconds, float warpRate, double runLengthGameSeconds)
        {
            if (double.IsNaN(remainingGameSeconds) || double.IsInfinity(remainingGameSeconds)
                || remainingGameSeconds < 0.0)
                return false;
            return remainingGameSeconds <= PreTurnWindowGameSeconds(warpRate, runLengthGameSeconds);
        }

        /// <summary>
        /// The pre-turn window in game time: max(3 s, <see cref="EaseSeconds"/> x warp rate), so
        /// the turn ends about when the run does, capped at the smaller of
        /// <see cref="PreTurnMaxLeadGameSeconds"/> and <see cref="PreTurnMaxRunFraction"/> of the
        /// run, never under 3 s (a run shorter than that turns over all of it). A run with no
        /// known start (NaN or infinite length) takes the game-time cap alone.
        /// </summary>
        internal static double PreTurnWindowGameSeconds(float warpRate, double runLengthGameSeconds)
        {
            double rate = warpRate > 1f ? warpRate : 1.0;
            double window = Math.Max(PreTurnMinLeadGameSeconds, EaseSeconds * rate);
            double cap = PreTurnMaxLeadGameSeconds;
            if (!double.IsNaN(runLengthGameSeconds) && !double.IsInfinity(runLengthGameSeconds)
                && runLengthGameSeconds > 0.0)
                cap = Math.Min(cap, PreTurnMaxRunFraction * runLengthGameSeconds);
            return Math.Min(window, Math.Max(PreTurnMinLeadGameSeconds, cap));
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
            t.massCentre = Vector3.zero;
            t.rootPart = f.RootPart;
            t.easing = false;
            t.lastUT = f.PlaybackUT;
            ResetPreTurn(t);
            t.hasLoggedRun = false;
            NoteCoast(t, f);

            Quaternion desired = cls == GhostAttitudeClass.Aligned ? ApplyPreTurn(t, f, f.Target, f.Target) : f.Target;
            Quaternion applied = desired;
            if (f.Watched && pendingHandoff != null && pendingHandoff.fromGhostId != f.GhostId)
            {
                PendingHandoff h = pendingHandoff;
                pendingHandoff = null;
                if (TryAcceptHandoff(h, f, out Quaternion fromWorld, out string refusal))
                {
                    float jump = TrajectoryMath.ComputeQuaternionAngleDegrees(fromWorld, desired);
                    if (jump >= MinSeamJumpDegrees)
                    {
                        // The same ship, turning on from how the ghost before it was shown. After a docking the root
                        // part can be another one, and the old centre is not in its axes.
                        if (!f.MassCentre.HasValue && f.RootPart != 0u
                            && tracks.TryGetValue(h.fromGhostId, out Track from) && from.rootPart == f.RootPart)
                            t.massCentre = from.massCentre;
                        StartEase(t, f, fromWorld);
                        ParsekLog.Info("GhostAttitude", string.Format(CultureInfo.InvariantCulture,
                            "Attitude seam: watch handoff from={0} to={1} jumpDeg={2:F1} ease={3:F1}s ut={4:F1}",
                            FormatId(h.fromRecordingId), FormatId(f.RecordingId), jump, EaseSeconds, f.PlaybackUT));
                        applied = AdvanceEase(t, f, fromWorld, desired);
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
            // B's first drawn frame comes a few frames after A's last (B starts hidden for its
            // activation settle), so the vessel has moved on along its path meanwhile.
            double handoffAllowed = HandoffMaxDistanceMeters
                + System.Math.Abs(f.PlaybackUT - a.lastUT) * TeleportMaxSpeedMetersPerSecond;
            if ((f.BodyRelativePosition - a.lastBodyRelativePosition).magnitude > handoffAllowed)
            {
                refusal = "distance";
                return false;
            }
            fromWorld = WorldFromStored(a.lastAppliedBodyFixed, a.bodyName, a.lastAppliedWorld, f);
            return true;
        }

        private static string DetectDiscontinuity(Track t, GhostAttitudeFrame f)
        {
            // Some entry modes carry no playback UT (0): unknown, not backwards.
            if (f.PlaybackUT > 0.0 && t.lastUT > 0.0 && f.PlaybackUT < t.lastUT - UtBackwardsEpsilon)
                return "ut-backwards";
            if (!string.IsNullOrEmpty(f.BodyName) && f.BodyName == t.bodyName)
            {
                double allowed = TeleportBaseMeters
                    + (System.Math.Abs(f.PlaybackUT - t.lastUT)
                        + System.Math.Abs(f.OrbitLeadSeconds - t.lastOrbitLeadSeconds)) * TeleportMaxSpeedMetersPerSecond;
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
            t.easeElapsed = 0f;
            t.maxStepDeg = 0f;
            t.easeFrames = 0;
        }

        private static Quaternion AdvanceEase(Track t, GhostAttitudeFrame f, Quaternion prevNow, Quaternion target)
        {
            float elapsed = t.easeElapsed;
            Quaternion from = WorldFromStored(t.fromBodyFixed, t.fromBodyName, t.fromWorld, f);
            Quaternion applied;
            bool done = elapsed >= EaseSeconds;
            if (done)
            {
                applied = target;
            }
            else
            {
                float w = EaseWeight(elapsed);
                applied = TrajectoryMath.PureSlerp(from, target, w);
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
            t.lastOrbitLeadSeconds = f.OrbitLeadSeconds;
            t.lastRealTime = f.RealTime;
            t.lastFrame = f.FrameCount;
            return applied;
        }

        /// <summary>
        /// A source change or a running ease cut short by a discontinuity: the ghost shows the
        /// new target at once. The line carries the attitude jump that was not eased and the
        /// position jump that ruled it a discontinuity, so a skip at a watched warp-out can be
        /// read as the snap it is. Info for a watched ghost's Aligned -> Recorded change (the
        /// burn-side seam a player sees), Verbose otherwise; rate-limited per recording.
        /// </summary>
        private static void LogSeamSkipped(Track t, GhostAttitudeFrame f, GhostAttitudeClass cls,
            string discontinuity, Quaternion prevNow)
        {
            float jump = TrajectoryMath.ComputeQuaternionAngleDegrees(prevNow, f.Target);
            // Positions on two bodies are relative to different centres: no distance between them.
            double posJump = !string.IsNullOrEmpty(f.BodyName) && f.BodyName == t.bodyName
                ? (f.BodyRelativePosition - t.lastBodyRelativePosition).magnitude
                : double.NaN;
            string message = FormatSeamSkippedLine(f.RecordingId, discontinuity, t.cls, cls, f.PlaybackUT, jump, posJump);
            string key = "attitude-seam-skip|" + FormatId(f.RecordingId);
            if (f.Watched && t.cls == GhostAttitudeClass.Aligned && cls == GhostAttitudeClass.Recorded)
                ParsekLog.InfoRateLimited("GhostAttitude", key, message, 1.0);
            else
                ParsekLog.VerboseRateLimited("GhostAttitude", key, message, 1.0);
        }

        internal static string FormatSeamSkippedLine(string recordingId, string reason,
            GhostAttitudeClass from, GhostAttitudeClass to, double ut, float jumpDeg, double posJumpMeters)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Attitude seam skipped: rec={0} reason={1} from={2} to={3} ut={4:F1} jumpDeg={5:F1} posJumpM={6}",
                FormatId(recordingId), reason, from, to, ut, jumpDeg,
                double.IsNaN(posJumpMeters) || double.IsInfinity(posJumpMeters)
                    ? "n/a"
                    : posJumpMeters.ToString("F0", CultureInfo.InvariantCulture));
        }

        private static void LogSeamStart(GhostAttitudeFrame f, GhostAttitudeClass from, GhostAttitudeClass to,
            float jump, string reason)
        {
            string message = string.Format(CultureInfo.InvariantCulture,
                "Attitude seam: rec={0} from={1} to={2}{3} jumpDeg={4:F1} ease={5:F1}s ut={6:F1}",
                FormatId(f.RecordingId), from, to, reason != null ? " reason=" + reason : "",
                jump, EaseSeconds, f.PlaybackUT);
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

        /// <summary>
        /// The aligned facts of a CONTROLLABLE ghost: both signed aligned orbital-frame
        /// rotations (nose along the velocity, nose against it; the top reference is the same
        /// for both ends) and the nose axis the coast plan reads the lead with.
        /// </summary>
        internal bool TryGetAlignedAxes(GameObject ghost, out Quaternion forwardFrameRotation,
            out Quaternion reversedFrameRotation, out Vector3 noseLocal)
        {
            forwardFrameRotation = Quaternion.identity;
            reversedFrameRotation = Quaternion.identity;
            noseLocal = Vector3.up;
            if (ReferenceEquals(ghost, null))
                return false;
            AxisEntry entry = ResolveAxisEntry(ghost);
            forwardFrameRotation = entry.alignedFrameRotation;
            reversedFrameRotation = entry.reversedFrameRotation;
            noseLocal = entry.noseLocal;
            return entry.controllable;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private AxisEntry ResolveAxisEntry(GameObject ghost)
        {
            int id = ghost.GetInstanceID();
            if (axes.TryGetValue(id, out AxisEntry cached))
                return cached;
            GhostAttitudeAxisTag tag = ghost.GetComponent<GhostAttitudeAxisTag>();
            Vector3 nose = tag != null && tag.noseLocal.sqrMagnitude > 1e-12f ? tag.noseLocal : Vector3.up;
            var entry = new AxisEntry
            {
                ghost = ghost,
                controllable = tag != null && tag.controllable,
                alignedFrameRotation = tag != null ? tag.alignedFrameRotation : Quaternion.identity,
                reversedFrameRotation = GhostAttitudeAxes.ComputeAlignedFrameRotation(-nose),
                noseLocal = nose,
                rootPart = tag != null ? tag.rootPart : 0u,
            };
            axes[id] = entry;
            return entry;
        }

        /// <summary>
        /// LateUpdate start: the watched ghost (null when none), the frame's real time, the
        /// caches' prune. The flight positioner resolves the watched ghost and calls this.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void BeginLiveFrame(GameObject watchedGhost)
        {
            frameRealTime = Time.unscaledTime;
            frameCount = Time.frameCount;
            frameWarpRate = TimeWarp.CurrentRate;
            int watchedId = watchedGhost != null ? watchedGhost.GetInstanceID() : 0;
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
        /// The final writer's attitude for one ghost: <paramref name="frame"/>'s target
        /// unchanged for an uncontrolled ghost (or before the first <see cref="BeginLiveFrame"/>),
        /// else eased across an attitude seam. The caller fills the placement fields of
        /// <paramref name="frame"/>; this fills the ghost id, the clock and the watched flag.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal Quaternion ResolveLive(GameObject ghost, GhostAttitudeFrame frame, out Vector3 massCentre)
        {
            massCentre = frame.MassCentre ?? Vector3.zero;
            if (ghost == null || frameCount < 0)
                return frame.Target;
            AxisEntry axis = ResolveAxisEntry(ghost);
            if (!axis.controllable)
                return frame.Target;
            frame.RootPart = axis.rootPart;
            frame.GhostId = ghost.GetInstanceID();
            frame.RealTime = frameRealTime;
            frame.FrameCount = frameCount;
            frame.Watched = frame.GhostId == watchedGhostId;
            frame.WarpRate = frameWarpRate;
            Quaternion shown = Resolve(frame);
            massCentre = MassCentreOf(frame);
            return shown;
        }
    }
}
