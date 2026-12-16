using System;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// One eased turn of the watch camera's up direction (design-far-watch.md 7.7, todo
    /// WATCH-MODE-EASE-SNAPS-ROLL). A change of the held frame keeps the line of sight but swaps
    /// what is up on screen; the roll between the two runs out over the mode ease's time.
    /// </summary>
    internal struct WatchCameraRollEaseState
    {
        public bool Pending;            // armed; the next camera write measures the roll
        public bool Active;
        public Vector3 FromForward, FromUp;   // world, the last view on screen before the change
        public float StartReal;
        public float Seconds;
        public float RollDeg;           // at the start, about the line of sight
        public string Context;
    }

    /// <summary>
    /// Pure helpers of the roll ease. Stock blends the whole frame of an AUTO mode change, up
    /// included; the watch camera applies the new frame at once and eases only pitch and heading
    /// (<see cref="WatchCameraModeEase"/>), so the roll is eased here, on top of stock's own
    /// rotation and never in the camera's angles: the player can turn the camera meanwhile.
    /// </summary>
    internal static class WatchCameraRollEase
    {
        /// <summary>Under this roll there is nothing to ease.</summary>
        internal const float NegligibleDeg = 0.5f;

        /// <summary>
        /// A line of sight that jumped by more than this is a new view: its roll is not eased. Stock
        /// raises a pitch under its own limit (<c>FlightCamera.minPitch</c>, -54.4 degrees) in the
        /// first write in the new frame, which moves the sight by up to 35.6 degrees; the default
        /// Horizon view over an equatorial orbit reads -69.4 against the stars, a 15 degree step.
        /// </summary>
        internal const float MaxViewJumpDeg = 45f;

        /// <summary>The last view on screen may be this many frames old (the map closes the flight camera).</summary>
        internal const int MaxSampleAgeFrames = 1;

        internal static WatchCameraRollEaseState Arm(Vector3 fromForward, Vector3 fromUp, float nowReal,
            float seconds, string context)
        {
            return new WatchCameraRollEaseState
            {
                Pending = true,
                FromForward = fromForward,
                FromUp = fromUp,
                StartReal = nowReal,
                Seconds = seconds,
                Context = context,
            };
        }

        /// <summary>
        /// The roll about <paramref name="forward"/>, degrees in (-180, 180], that turns a view with
        /// <paramref name="up"/> into one with <paramref name="fromUp"/>.
        /// </summary>
        internal static float RollBetweenDeg(Vector3 forward, Vector3 up, Vector3 fromUp)
        {
            Vector3 right = Vector3.Cross(up, forward);
            double x = Vector3.Dot(fromUp, right);
            double y = Vector3.Dot(fromUp, up);
            return (float)(Math.Atan2(-x, y) * 180.0 / Math.PI);
        }

        /// <summary>The local rotation of a roll about the line of sight (the pivot's z axis).</summary>
        internal static Quaternion Roll(float deg)
        {
            double half = deg * Math.PI / 360.0;
            return new Quaternion(0f, 0f, (float)Math.Sin(half), (float)Math.Cos(half));
        }

        internal static float AngleDeg(Vector3 a, Vector3 b)
        {
            double d = Vector3.Dot(a, b) / Math.Sqrt((double)a.sqrMagnitude * b.sqrMagnitude);
            return (float)(Math.Acos(Math.Max(-1.0, Math.Min(1.0, d))) * 180.0 / Math.PI);
        }

        /// <summary>
        /// <paramref name="up"/> of a view along <paramref name="from"/>, turned with the line of
        /// sight the shortest way to <paramref name="to"/> (unit vectors, not opposite): the up a
        /// view keeps when its sight moves and it does not roll.
        /// </summary>
        internal static Vector3 TurnUpWithSight(Vector3 from, Vector3 to, Vector3 up)
        {
            float k = Vector3.Dot(to, up) / (1f + Vector3.Dot(from, to));
            return up - (from + to) * k;
        }

        /// <summary>
        /// The first camera write after the change: measures the roll against the rotation stock
        /// just wrote. Null when the ease starts, else why it does not.
        /// </summary>
        internal static string Begin(ref WatchCameraRollEaseState ease, Vector3 forward, Vector3 up, out float viewJumpDeg)
        {
            ease.Pending = false;
            viewJumpDeg = AngleDeg(ease.FromForward, forward);
            ease.FromUp = TurnUpWithSight(ease.FromForward, forward, ease.FromUp);
            ease.RollDeg = RollBetweenDeg(forward, up, ease.FromUp);
            if (!(viewJumpDeg <= MaxViewJumpDeg))
                return "new-view";
            if (!(Math.Abs(ease.RollDeg) >= NegligibleDeg))
                return "level";
            ease.Active = true;
            return null;
        }

        /// <summary>The roll left at <paramref name="nowReal"/>; the ease turns itself off at 0.</summary>
        internal static float Tick(ref WatchCameraRollEaseState ease, float nowReal)
        {
            float w = WatchCameraModeEase.Weight(nowReal - ease.StartReal, ease.Seconds);
            if (w >= 1f)
            {
                ease.Active = false;
                return 0f;
            }
            return ease.RollDeg * (1f - w);
        }

        internal static string FormatStartLine(WatchCameraRollEaseState ease, float viewJumpDeg, float upStepDeg, bool farWatch)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Watch camera roll ease started: rollDeg={0:F1} seconds={1:F2} upStepDeg={2:F1} viewJumpDeg={3:F1} context={4} farWatch={5}",
                ease.RollDeg, ease.Seconds, upStepDeg, viewJumpDeg, ease.Context ?? "?", farWatch);
        }

        internal static string FormatEndLine(WatchCameraRollEaseState ease, float nowReal, string reason, bool farWatch)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Watch camera roll ease ended: reason={0} rollDeg={1:F1} elapsed={2:F2} context={3} farWatch={4}",
                reason ?? "?", ease.RollDeg, nowReal - ease.StartReal, ease.Context ?? "?", farWatch);
        }
    }
}
