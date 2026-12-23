using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The watched ghost's camera centre (todo WATCH-PIVOT-JUMPS-AT-STAGING): a decouple or a lost
    /// part moves the middle of the parts still shown by metres in one frame, and the camera hangs
    /// on that point. The centre shown runs to the new one over <see cref="Seconds"/> of real time.
    /// </summary>
    internal struct WatchPivotEaseState
    {
        public bool HasCentre;
        public Vector3 Centre;      // where the parts' middle is, ghost-local
        public Vector3 Shown;       // where the camera's centre is drawn
        public bool Active;
        public Vector3 From;
        public float StartReal;
    }

    internal enum WatchPivotEaseEvent
    {
        None,
        Started,
        Ended,
    }

    internal static class WatchPivotEase
    {
        internal const float Seconds = 0.5f;

        /// <summary>A centre that moved by less than this is the same centre up to rounding.</summary>
        internal const float SameCentreMeters = 0.01f;

        /// <summary>
        /// One frame. <paramref name="sameGhost"/> false (another ghost on screen, or the same one
        /// put back to its start for the next loop) takes the centre at once. A move during an
        /// ease goes on from the point on screen. Returns the ghost-local point to draw.
        /// </summary>
        internal static Vector3 Step(ref WatchPivotEaseState ease, bool sameGhost, Vector3 centre, float nowReal,
            out WatchPivotEaseEvent happened)
        {
            happened = WatchPivotEaseEvent.None;
            if (!ease.HasCentre || !sameGhost)
            {
                ease = new WatchPivotEaseState { HasCentre = true, Centre = centre, Shown = centre };
                return centre;
            }
            if (!((centre - ease.Centre).sqrMagnitude < SameCentreMeters * SameCentreMeters))
            {
                ease.From = ease.Shown;
                ease.Centre = centre;
                ease.StartReal = nowReal;
                ease.Active = true;
                happened = WatchPivotEaseEvent.Started;
            }
            if (ease.Active)
            {
                float w = WatchCameraModeEase.Weight(nowReal - ease.StartReal, Seconds);
                ease.Shown = ease.From + (ease.Centre - ease.From) * w;
                if (w >= 1f)
                {
                    ease.Active = false;
                    ease.Shown = ease.Centre;
                    happened = WatchPivotEaseEvent.Ended;
                }
            }
            return ease.Shown;
        }
    }
}
