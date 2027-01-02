using System;
using System.Collections;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Process-lifetime addon that consumes a pending <see cref="WarpToTimeRequest"/> once
    /// the Space Center scene has loaded and settled, running the final forward time-jump.
    /// Also hosts a one-frame defer helper used by the flight warp paths so the in-flight
    /// commit's spawned leaves are not materialized into a scene that the follow-up rewind
    /// / scene-load is about to discard.
    ///
    /// <para>Hosted as <c>[KSPAddon(Instantly, true)]</c> + <c>DontDestroyOnLoad</c> so it
    /// survives the flight->Space Center transition and is alive in the Space Center scene
    /// (mirrors <see cref="InGameTests.TestRunnerShortcut"/>). It must NOT live on a
    /// scene-scoped component (ParsekScenario / ParsekFlight / ParsekKSC), which would be
    /// destroyed mid-warp.</para>
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class WarpToTimeConsumer : MonoBehaviour
    {
        private const string Tag = "WarpTime";
        // ~5s at 60fps: upper bound on waiting for the rewind UT adjustment to settle.
        private const int RewindSettleGuardFrames = 300;

        private static WarpToTimeConsumer instance;
        internal static WarpToTimeConsumer Instance => instance;

        /// <summary>Whether a Warp to time jump armed in this process is still to come.</summary>
        internal static bool IsWarpPending()
        {
            return WarpToTimeRequest.HasPending && !WarpToTimeRequest.IsStale();
        }

        void Awake()
        {
            if (instance != null)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
            DontDestroyOnLoad(gameObject);
            GameEvents.onLevelWasLoaded.Add(HandleLevelWasLoaded);
            ParsekLog.Verbose(Tag, "WarpToTimeConsumer initialized");
        }

        void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
                GameEvents.onLevelWasLoaded.Remove(HandleLevelWasLoaded);
            }
        }

        // Renamed off the Unity magic-method name "OnLevelWasLoaded": a MonoBehaviour
        // method called OnLevelWasLoaded collides with Unity's deprecated magic
        // message of the same name, which Unity scans for by name. Our handler takes
        // GameScenes (not the magic int), so Unity logs a spurious
        // "[ERR] Script error: OnLevelWasLoaded ... has to be of type: int" on every
        // scene load and ignores it. The real subscription is the KSP GameEvent
        // GameEvents.onLevelWasLoaded above; renaming the handler removes the bogus ERR.
        private void HandleLevelWasLoaded(GameScenes scene)
        {
            if (scene != GameScenes.SPACECENTER)
                return;

            // S9 game-mode gate: no career-start snapshot and no Parsek warp in a mission /
            // scenario game (a pending request is not consumed here; the main-menu transition
            // that led to this game already dropped any request of the previous one).
            if (ParsekGameModeGate.CheckInert("WarpToTimeConsumer.LevelWasLoaded"))
                return;

            // Capture the career-start snapshot once for a brand-new career (independent of any
            // pending warp). Idempotent: skips if a snapshot already exists or this is not a
            // fresh career (see CareerStartSnapshot.ShouldCapture).
            StartCoroutine(MaybeCaptureCareerStart());

            // A flight warp deferred the whole operation here (after the scene-exit
            // Merge / Discard dialog). Execute it KSC-side once; it takes priority over and is
            // distinct from the post-rewind forward-jump below (a backward deferred warp arms
            // that for the rewind reload's later arrival).
            if (WarpToTimeRequest.HasDeferredKscWarp)
            {
                if (WarpToTimeRequest.IsDeferredKscWarpStale())
                {
                    ParsekLog.Info(Tag,
                        "Deferred flight warp ignored: armed by a different process session — clearing");
                    WarpToTimeRequest.ClearDeferredKscWarp();
                    return;
                }
                StartCoroutine(ConsumeDeferredKscWarp());
                return;
            }

            if (!WarpToTimeRequest.HasPending)
                return;

            if (WarpToTimeRequest.IsStale())
            {
                ParsekLog.Info(Tag,
                    "Pending warp ignored: armed by a different process session " +
                    "(orphaned across restart) — clearing");
                WarpToTimeRequest.Clear();
                return;
            }

            ParsekLog.Verbose(Tag,
                string.Format(CultureInfo.InvariantCulture,
                    "Space Center loaded with pending warp targetUT={0:F1} — starting consumer",
                    WarpToTimeRequest.TargetUT));
            StartCoroutine(ConsumePendingWarp());
        }

        private IEnumerator ConsumeDeferredKscWarp()
        {
            // Let the Space Center scene + singletons settle before re-resolving the warp.
            yield return null;

            // The ships on the pads and runways are asked about first (owner ruling 2027-01-02). Fly in that
            // dialog drops the request and leaves the scene.
            bool waited = false;
            while (WarpToTimeRequest.HasDeferredKscWarp && LaunchSiteRecoverPrompt.HoldsWarp())
            {
                if (!waited)
                    ParsekLog.Info(Tag, "Deferred flight warp waits for the launch site question");
                waited = true;
                yield return null;
            }

            if (!TakeDeferredKscWarp(HighLogic.LoadedScene, out int year, out int day, out int hour, out int minute))
                yield break;

            ParsekLog.Info(Tag,
                $"Consuming deferred flight warp at Space Center: Y{year} D{day} {hour}:{minute:00}");
            WarpToTimeController.ExecuteAtKsc(year, day, hour, minute);
        }

        /// <summary>
        /// Takes the deferred warp to run it now; false when there is none any more. This addon outlives the scene,
        /// so a request the player walked away from while it waited is dropped here: it was for the Space Center.
        /// </summary>
        internal static bool TakeDeferredKscWarp(GameScenes scene, out int year, out int day, out int hour, out int minute)
        {
            year = WarpToTimeRequest.DeferYear;
            day = WarpToTimeRequest.DeferDay;
            hour = WarpToTimeRequest.DeferHour;
            minute = WarpToTimeRequest.DeferMinute;
            if (RequestDroppedWhileSettling(WarpToTimeRequest.HasDeferredKscWarp, "Deferred flight warp"))
                return false;
            WarpToTimeRequest.ClearDeferredKscWarp();
            if (scene == GameScenes.SPACECENTER)
                return true;
            ParsekLog.Info(Tag, "Deferred flight warp not run: the player has left the Space Center for " + scene);
            return false;
        }

        /// <summary>
        /// onLevelWasLoaded fires before the scene's Start methods, so the scenario's OnLoad
        /// runs between the handler's check and the coroutine's first resume. A Cold load (a
        /// save loaded from the menu, F9) drops both requests there
        /// (<see cref="WarpToTimeRequest.DropAll"/>), so the coroutine re-reads the request
        /// after its first yield and stops when it is gone.
        /// </summary>
        internal static bool RequestDroppedWhileSettling(bool stillArmed, string what)
        {
            if (stillArmed)
                return false;
            ParsekLog.Info(Tag,
                what + " not run: the request was dropped while the Space Center loaded");
            return true;
        }

        private IEnumerator MaybeCaptureCareerStart()
        {
            // Defer a frame so the recording store + Planetarium are settled, then run the
            // (yield-free) capture check in a try/catch — yield cannot live inside a try/catch.
            yield return null;
            DoMaybeCaptureCareerStart();
        }

        private static void DoMaybeCaptureCareerStart()
        {
            try
            {
                bool exists = CareerStartSnapshot.Exists();
                // ERS-routed recording count (raw CommittedRecordings reads trip the grep audit);
                // a fresh career has 0 visible recordings either way.
                int recCount = EffectiveState.ComputeERS()?.Count ?? 0;
                double now = Planetarium.GetUniversalTime();
                if (!CareerStartSnapshot.ShouldCapture(exists, recCount, now, ParsekTimeFormat.SecsPerDay))
                {
                    ParsekLog.Verbose(Tag,
                        string.Format(CultureInfo.InvariantCulture,
                            "Career-start snapshot not captured (exists={0} recordings={1} now={2:F1})",
                            exists, recCount, now));
                    return;
                }

                ParsekLog.Info(Tag,
                    string.Format(CultureInfo.InvariantCulture,
                        "Capturing career-start snapshot for new career (recordings={0} now={1:F1})",
                        recCount, now));
                CareerStartSnapshot.Capture();
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag,
                    $"Career-start capture check failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private IEnumerator ConsumePendingWarp()
        {
            // Let new-scene singletons (Planetarium, resource singletons) spin up.
            yield return null;

            if (RequestDroppedWhileSettling(WarpToTimeRequest.HasPending, "Pending warp"))
                yield break;

            double target = WarpToTimeRequest.TargetUT;
            ParsekLog.Verbose(Tag,
                string.Format(CultureInfo.InvariantCulture,
                    "Consumer entry: target={0:F1} now={1:F1} rewindPending={2}",
                    target, Planetarium.GetUniversalTime(), RecordingStore.RewindUTAdjustmentPending));

            // Sequence AFTER any in-flight rewind UT adjustment. The plain Rewind-to-Launch
            // path (InitiateRewind -> HandleRewindOnLoad) sets RewindUTAdjustmentPending
            // synchronously in OnLoad (before any yield), and ApplyRewindResourceAdjustment
            // clears it ONLY after it has set Planetarium UT to the post-rewind (launch
            // lead-time) point. So flag==false is a reliable "UT is settled" signal: we never
            // observe it false while the UT is still pre-rewind. For the non-rewind
            // flight->KSC forward case the flag is already false and this loop is a no-op.
            int guard = RewindSettleGuardFrames;
            int waited = 0;
            while (RecordingStore.RewindUTAdjustmentPending && guard-- > 0)
            {
                waited++;
                yield return null;
            }

            if (RecordingStore.RewindUTAdjustmentPending)
            {
                // Guard expired with the rewind still unsettled — refuse to jump from a stale
                // (pre-rewind) UT rather than risk landing at the wrong time.
                ParsekLog.Error(Tag,
                    string.Format(CultureInfo.InvariantCulture,
                        "Pending warp aborted: rewind UT adjustment did not settle within {0} frames (target={1:F1})",
                        RewindSettleGuardFrames, target));
                WarpToTimeRequest.Clear();
                yield break;
            }

            WarpToTimeRequest.Clear();

            double now = Planetarium.GetUniversalTime();
            if (now < target - WarpToTimeMath.AtTargetEpsilonSeconds)
            {
                ParsekLog.Info(Tag,
                    string.Format(CultureInfo.InvariantCulture,
                        "Consuming pending warp: forward jump now={0:F1} -> target={1:F1} (delta={2:F1}s, waited={3} frames)",
                        now, target, target - now, waited));
                WarpToTimeController.JumpForward("Warp to Time after a rewind", target);
            }
            else
            {
                ParsekLog.Info(Tag,
                    string.Format(CultureInfo.InvariantCulture,
                        "Consuming pending warp: already at/after target (now={0:F1} target={1:F1}, waited={2} frames) — no forward jump",
                        now, target, waited));
            }
        }

        /// <summary>
        /// Runs <paramref name="action"/> after one frame. Used by the flight warp paths to
        /// defer the rewind / scene-load until after the in-flight commit's synchronous work
        /// (including throwaway leaf spawns) is past. Falls back to running immediately if no
        /// addon instance exists (should not happen in a normal game).
        /// </summary>
        internal static void RunNextFrame(Action action)
        {
            if (action == null) return;
            if (instance == null)
            {
                ParsekLog.Warn(Tag, "RunNextFrame: no consumer instance — running immediately");
                action();
                return;
            }
            instance.StartCoroutine(instance.DeferOneFrame(action));
        }

        private IEnumerator DeferOneFrame(Action action)
        {
            yield return null;
            try
            {
                action();
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, $"Deferred warp action failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        internal static void ResetForTesting()
        {
            instance = null;
        }
    }
}
