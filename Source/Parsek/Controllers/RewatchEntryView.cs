using System;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>What the rewatch entry curtain does this frame (design-mission-rewatch.md 11.18).</summary>
    internal enum RewatchCurtainAction
    {
        /// <summary>Not drawn: no rewatch visit, or the curtain already lifted in this flight scene.</summary>
        Hidden,
        /// <summary>The visit's flight scene shows its first frame: the curtain goes up.</summary>
        Raise,
        /// <summary>Still up: the watch framing is not on screen yet.</summary>
        Hold,
        /// <summary>The pad framing was written and stock placed the camera: the curtain lifts.</summary>
        LiftFramed,
        /// <summary>The framing never came within the bound: the curtain lifts anyway.</summary>
        LiftTimeout,
        /// <summary>The visit ended before the framing (leave, abort): the curtain lifts.</summary>
        LiftLeft,
    }

    /// <summary>
    /// The first view of a Mission Rewatch (design-mission-rewatch.md 11.18, owner approval
    /// 2026-12-01 17:14Z). The visit's flight starts focused on the camera drone parked on its
    /// orbit; until the far watch stood the drone at the root's ghost and the watch camera framed
    /// it, the player would see the empty orbit and then the drone at the pad with stock's framing.
    /// A black curtain covers the view from the flight scene's first frame until the framing is
    /// on screen, and the framing is stock's own pad view (FlightCamera's defaults). Pure: the
    /// curtain decision and the stock framing geometry.
    /// </summary>
    internal static class RewatchEntryView
    {
        /// <summary>Stock <c>FlightCamera.startDistance</c> (decompiled 1.12.5).</summary>
        internal const float StockPadDistanceMeters = 30f;
        /// <summary>Stock's <c>camPitch = 0.2f</c> at flight start (radians, about 11.5 deg).</summary>
        internal const float StockPadPitchRad = 0.2f;
        /// <summary>Stock's <c>camHdg = 0.3f</c> at flight start (radians, about 17.2 deg).</summary>
        internal const float StockPadHeadingRad = 0.3f;

        /// <summary>
        /// The curtain's upper bound in real seconds: a rewatch whose framing never comes (no
        /// ghost, a refused entry) shows whatever the camera shows rather than a black screen.
        /// </summary>
        internal const double CurtainTimeoutSeconds = 20.0;

        /// <summary>
        /// Frames after the framing write before the curtain lifts: stock places the camera in its
        /// LateUpdate, so the first frame after the write can still show the old placement.
        /// </summary>
        internal const int LiftDelayFrames = 3;

        /// <summary>The visit states whose flight scene the curtain covers.</summary>
        internal static bool IsVisitFlightState(RewatchState state)
        {
            return state == RewatchState.Entering || state == RewatchState.Watching;
        }

        /// <summary>
        /// The curtain for this frame. <paramref name="raised"/>: up now;
        /// <paramref name="lifted"/>: already lifted in this flight scene (never raised again);
        /// <paramref name="visit"/>: a rewatch visit's flight is running
        /// (<see cref="IsVisitFlightState"/>); <paramref name="framed"/>: the pad framing was
        /// written <paramref name="framesSinceFramed"/> frames ago; <paramref name="secondsRaised"/>:
        /// real seconds since the curtain went up.
        /// </summary>
        internal static RewatchCurtainAction Decide(bool raised, bool lifted, bool visit, bool framed,
            int framesSinceFramed, double secondsRaised)
        {
            if (lifted)
                return RewatchCurtainAction.Hidden;
            if (!raised)
                return visit && !framed ? RewatchCurtainAction.Raise : RewatchCurtainAction.Hidden;
            if (!visit)
                return RewatchCurtainAction.LiftLeft;
            if (framed && framesSinceFramed >= LiftDelayFrames)
                return RewatchCurtainAction.LiftFramed;
            if (secondsRaised >= CurtainTimeoutSeconds)
                return RewatchCurtainAction.LiftTimeout;
            return RewatchCurtainAction.Hold;
        }

        /// <summary>True while the curtain is drawn after <paramref name="action"/>.</summary>
        internal static bool IsDrawn(RewatchCurtainAction action)
        {
            return action == RewatchCurtainAction.Raise || action == RewatchCurtainAction.Hold;
        }

        /// <summary>
        /// Where stock's FlightCamera puts the camera from its pivot in its frame's local axes
        /// (x right, y up, z forward): the pivot turns by <c>Yaw(hdg) * Pitch(pitch)</c> and the
        /// camera sits at <c>(0, 0, -distance)</c> in it. In the surface-north frame stock uses for
        /// a landed vessel (<c>FoRModes.SRF_NORTH</c>) those axes are east, up and north, so this
        /// is also the offset in the ghost's horizon (<see cref="FarWatchCameraCarry.ToHorizon"/>).
        /// The inverse of <see cref="FarWatchCameraCarry.TryDecomposeOffset"/>.
        /// </summary>
        internal static Vector3 StockFrameOffset(float pitchRad, float hdgRad, float distance)
        {
            double cp = Math.Cos(pitchRad), sp = Math.Sin(pitchRad);
            double ch = Math.Cos(hdgRad), sh = Math.Sin(hdgRad);
            return new Vector3(
                (float)(-distance * cp * sh),
                (float)(distance * sp),
                (float)(-distance * cp * ch));
        }

        /// <summary>The stock pad view as a unit direction in the ghost's horizon (x east, y up, z north).</summary>
        internal static Vector3 StockPadHorizonDirection()
        {
            return StockFrameOffset(StockPadPitchRad, StockPadHeadingRad, 1f);
        }

        /// <summary>The curtain's one Info line when it lifts.</summary>
        internal static string FormatLiftLine(RewatchCurtainAction action, double secondsRaised, int framesSinceFramed)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            string reason;
            switch (action)
            {
                case RewatchCurtainAction.LiftFramed: reason = "framed"; break;
                case RewatchCurtainAction.LiftTimeout: reason = "timeout"; break;
                case RewatchCurtainAction.LiftLeft: reason = "visit-ended"; break;
                default: reason = action.ToString(); break;
            }
            return string.Format(ic, "rewatch entry curtain lifted reason={0} shownS={1} framesAfterFraming={2}",
                reason, secondsRaised.ToString("F2", ic), framesSinceFramed.ToString(ic));
        }
    }
}
