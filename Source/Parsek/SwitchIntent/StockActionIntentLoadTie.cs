using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>How far the scene load that a stock Fly click asked for has come.</summary>
    internal enum StockActionIntentLoadStage
    {
        /// <summary>No Fly click is on its way to a flight.</summary>
        None = 0,

        /// <summary>The click armed its intent; stock has not started the FLIGHT load.</summary>
        Clicked = 1,

        /// <summary>Stock started the click's own FLIGHT load.</summary>
        Loading = 2,

        /// <summary>That load reached <see cref="ParsekScenario.OnLoad"/> in FLIGHT.</summary>
        Loaded = 3,

        /// <summary>That flight fired its first <c>onFlightReady</c>; the limit runs from here.</summary>
        FlightReady = 4,
    }

    /// <summary>The Fly click on its way to a flight, as <see cref="StockActionIntentLoadTie"/> holds it.</summary>
    internal struct StockActionIntentLoadState
    {
        internal Guid IntentId;
        internal StockActionIntentLoadStage Stage;
        internal int ClickFrame;
        internal float FlightReadyRealtime;

        /// <summary>Whether the flight being entered is the one the click of
        /// <paramref name="intentId"/> asked for.</summary>
        internal bool IsLoadOf(Guid intentId)
        {
            return IntentId == intentId
                && Stage >= StockActionIntentLoadStage.Loading;
        }
    }

    /// <summary>
    /// Ties a Tracking Station / Space Center Fly click to the one FLIGHT load it causes, so the
    /// intent lives exactly as long as that load however slow the PC is, and never reaches
    /// another flight (todo FLY-INTENT-EXPIRES-ON-SLOW-LOAD).
    ///
    /// <para>Decompiled KSP 1.12.5: every stock control that arms a Fly intent
    /// (<c>SpaceTracking.FlyVessel</c>, <c>KSCVesselMarkers.FlyVessel</c>, the alarm dialog's
    /// Jump, the Alarm Clock app's Switch To and the console's <c>/switch</c>) saves and calls
    /// <c>FlightDriver.StartAndFocusVessel</c> -> <c>HighLogic.LoadScene(FLIGHT)</c> inside the
    /// patched call, so the load starts in the frame of the click. A click that starts none in
    /// its frame was refused (<c>SpaceTracking.FlyVessel</c> on an object that is not
    /// <c>Owned</c>) and its intent belongs to no flight. A mod that plays its own transition
    /// refuses the click's load and repeats it seconds later: the click asked for a flight all the
    /// same, so it waits for that repeat (<see cref="NoteSceneLoadRefused"/>).</para>
    ///
    /// <para>Not saved: a marker read back from a file counts only while this process is still
    /// inside the load its click started.</para>
    /// </summary>
    internal static class StockActionIntentLoadTie
    {
        private const string LogTag = "SwitchIntent";

        /// <summary>Test seam for the current frame (Unity's <c>Time.frameCount</c> otherwise).</summary>
        internal static Func<int> FrameForTesting;

        /// <summary>Test seam for real time (Unity's <c>Time.realtimeSinceStartup</c> otherwise).</summary>
        internal static Func<float> RealtimeForTesting;

        private static StockActionIntentLoadState current;

        internal static StockActionIntentLoadState Current => current;

        /// <summary>
        /// Pure: the stage after stock started a load of <paramref name="destination"/>;
        /// <see cref="StockActionIntentLoadStage.None"/> with a <paramref name="dropReason"/>
        /// when that load is not the click's own.
        /// </summary>
        internal static StockActionIntentLoadStage AfterSceneLoadStarted(
            StockActionIntentLoadStage stage, int clickFrame, int frame, GameScenes destination,
            out string dropReason)
        {
            dropReason = null;
            if (stage == StockActionIntentLoadStage.None)
                return stage;
            if (destination != GameScenes.FLIGHT)
            {
                dropReason = "other-scene-load";
                return StockActionIntentLoadStage.None;
            }
            switch (stage)
            {
                case StockActionIntentLoadStage.Clicked:
                    if (clickFrame >= 0 && clickFrame == frame)
                        return StockActionIntentLoadStage.Loading;
                    dropReason = "click-started-no-load";
                    return StockActionIntentLoadStage.None;
                case StockActionIntentLoadStage.Loading:
                    // The old scene is still up: a second press on the way out asks for the same
                    // flight again. Another target is refused by its pid at the consume.
                    return stage;
                default:
                    dropReason = "later-flight-load";
                    return StockActionIntentLoadStage.None;
            }
        }

        /// <summary>Pure: the stage after a scenario load in <paramref name="scene"/>.</summary>
        internal static StockActionIntentLoadStage AfterScenarioLoaded(
            StockActionIntentLoadStage stage, GameScenes scene, out string dropReason)
        {
            dropReason = null;
            if (stage == StockActionIntentLoadStage.None)
                return stage;
            if (scene != GameScenes.FLIGHT)
            {
                dropReason = "loaded-other-scene";
                return StockActionIntentLoadStage.None;
            }
            if (stage == StockActionIntentLoadStage.Clicked)
            {
                dropReason = "click-started-no-load";
                return StockActionIntentLoadStage.None;
            }
            return stage == StockActionIntentLoadStage.Loading ? StockActionIntentLoadStage.Loaded : stage;
        }

        internal static void NoteArmed(StockActionIntentMarker marker)
        {
            if (current.Stage != StockActionIntentLoadStage.None)
                Drop("superseded");
            // A map Switch-To is consumed inside its own click and never crosses a load.
            if (marker == null || !StockActionIntentMarker.IsFlyAction(marker.Action))
                return;
            current = new StockActionIntentLoadState
            {
                IntentId = marker.IntentId,
                Stage = StockActionIntentLoadStage.Clicked,
                ClickFrame = CurrentFrame(),
            };
        }

        /// <summary>
        /// Called after every <c>HighLogic.LoadScene</c> that ran (not one a prefix refused),
        /// still in its frame and before the new scene loads.
        /// </summary>
        internal static void NoteSceneLoadStarted(GameScenes destination)
        {
            if (current.Stage == StockActionIntentLoadStage.None)
                return;
            int frame = CurrentFrame();
            StockActionIntentLoadStage next = AfterSceneLoadStarted(
                current.Stage, current.ClickFrame, frame, destination, out string dropReason);
            Apply(next, dropReason, "scene-load dest=" + destination + " frame=" + Text(frame));
        }

        /// <summary>
        /// Called after a <c>HighLogic.LoadScene</c> that a prefix refused. The click's own load is
        /// as good as started: a repeat brings the flight, any other scene drops the click, and a
        /// flight of another ship is refused by its pid at the consume.
        /// </summary>
        internal static void NoteSceneLoadRefused(GameScenes destination)
        {
            if (current.Stage != StockActionIntentLoadStage.Clicked || destination != GameScenes.FLIGHT)
                return;
            int frame = CurrentFrame();
            if (frame < 0 || frame != current.ClickFrame)
                return;
            Apply(StockActionIntentLoadStage.Loading, null, "held scene-load frame=" + Text(frame));
        }

        /// <summary>Called by every scenario load, before it reads the saved marker.</summary>
        internal static void NoteScenarioLoaded()
        {
            if (current.Stage == StockActionIntentLoadStage.None)
            {
                current = default(StockActionIntentLoadState);
                return;
            }
            GameScenes scene = HighLogic.LoadedScene;
            StockActionIntentLoadStage next = AfterScenarioLoaded(current.Stage, scene, out string dropReason);
            Apply(next, dropReason, "OnLoad scene=" + scene);
        }

        /// <summary>Starts the limit at the first <c>onFlightReady</c> of the click's flight.</summary>
        internal static void NoteFlightReady(float realtime)
        {
            if (current.Stage != StockActionIntentLoadStage.Loading
                && current.Stage != StockActionIntentLoadStage.Loaded)
            {
                return;
            }
            current.FlightReadyRealtime = realtime;
            Apply(StockActionIntentLoadStage.FlightReady, null, "onFlightReady");
        }

        /// <summary>The marker was consumed or refused: its saved copy counts for nothing from now on.</summary>
        internal static void NoteCleared(StockActionIntentMarker marker)
        {
            if (marker != null && current.IntentId == marker.IntentId)
                current = default(StockActionIntentLoadState);
        }

        private static void Apply(StockActionIntentLoadStage next, string dropReason, string site)
        {
            if (dropReason != null)
            {
                Drop(dropReason + " " + site);
                return;
            }
            if (next == current.Stage)
                return;
            ParsekLog.Verbose(LogTag,
                $"click load stage {current.Stage} -> {next}: intentId={current.IntentId:D} at {site}");
            current.Stage = next;
        }

        private static void Drop(string reason)
        {
            ParsekLog.Info(LogTag,
                $"click no longer waits for a flight: intentId={current.IntentId:D} stage={current.Stage} " +
                $"clickFrame={Text(current.ClickFrame)} reason={reason}");
            current = default(StockActionIntentLoadState);
        }

        private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

        // -1 outside KSP: a click with no known frame starts no load.
        private static int CurrentFrame()
        {
            if (FrameForTesting != null)
                return FrameForTesting();
            try
            {
                return UnityFrameCount();
            }
            catch (Exception)
            {
                return -1;
            }
        }

        internal static float CurrentRealtime()
        {
            return RealtimeForTesting != null ? RealtimeForTesting() : UnityRealtime();
        }

        // Kept out of their callers: the .NET Framework JIT refuses a method whose body calls a
        // Unity ECall outside Unity (SecurityException).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int UnityFrameCount() => Time.frameCount;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float UnityRealtime() => Time.realtimeSinceStartup;

        internal static void ResetForTesting()
        {
            FrameForTesting = null;
            RealtimeForTesting = null;
            current = default(StockActionIntentLoadState);
        }
    }
}
