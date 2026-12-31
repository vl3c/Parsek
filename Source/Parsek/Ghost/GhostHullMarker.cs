using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Keeps the target marker of a drawn ghost inside its hull. The marker, the navball's target
    /// markers and the autopilot's target mode read the transform of the ghost's map vessel, which
    /// stands on the recorded orbit: the path of the ship's centre of mass. The hull is drawn from
    /// the ship's root part and turned along its path, so it can lie a ship's length away.
    ///
    /// Only the transform moves. The map icon, the orbit marks and every distance read from
    /// <c>GetWorldPos3D</c> use <c>CoMD</c>, which stays on the orbit, and so does the orbit driver.
    ///
    /// <see cref="ParsekFlight"/>.LateUpdate writes the place each frame once the ghosts stand where
    /// they are drawn. The orbit driver places the vessel again before that (FixedUpdate, Update), so
    /// its writers add the offset of the last frame (<see cref="PlaceTransform"/>).
    /// </summary>
    internal static class GhostHullMarker
    {
        private const string Tag = "GhostHullMarker";

        /// <summary>
        /// A drawn ghost is joined to its orbit at most 1000 m aside (<c>OrbitPointJoin</c>), plus the
        /// ship's own length. Farther off, the map vessel and the hull are not at one place (another
        /// launch of a loop, or a fault in the placement), and the marker stays on the orbit.
        /// </summary>
        internal const double MaxMeters = 2000.0;

        private const double SummaryIntervalSeconds = 30.0;

        private struct Mark
        {
            public Vector3d Offset;
            public int Frame;
        }

        private static readonly Dictionary<uint, Mark> marks = new Dictionary<uint, Mark>();
        private static readonly List<uint> dropped = new List<uint>();

        /// <summary>PURE: true when the hull is near enough to the orbit place to be the same ship's.</summary>
        internal static bool AcceptsOffset(Vector3d offset)
        {
            double sqr = offset.x * offset.x + offset.y * offset.y + offset.z * offset.z;
            return sqr <= MaxMeters * MaxMeters; // false for NaN
        }

        /// <summary>PURE: an offset written in this frame or the one before it.</summary>
        internal static bool IsFresh(int writtenFrame, int frame)
            => frame - writtenFrame >= 0 && frame - writtenFrame <= 1;

        /// <summary>
        /// Where the orbit driver's writers put the transform of a ghost map vessel whose centre of
        /// mass belongs at <paramref name="orbitPlace"/>: on the hull drawn last frame, else there.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void PlaceTransform(Vessel vessel, OrbitDriver driver, Vector3d orbitPlace)
        {
            Vector3d place = marks.Count > 0 && marks.TryGetValue(vessel.persistentId, out Mark mark)
                && IsFresh(mark.Frame, Time.frameCount)
                ? orbitPlace + mark.Offset
                : orbitPlace - (QuaternionD)driver.driverTransform.rotation * (Vector3d)vessel.localCoM;
            vessel.SetPosition(place);
        }

        /// <summary>
        /// Puts the transform of one ghost map vessel at <paramref name="hullCentre"/>, the drawn
        /// hull's centre this frame. False when there is no vessel or the hull is somewhere else.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Put(Vessel vessel, Vector3 hullCentre)
        {
            OrbitDriver driver = vessel != null ? vessel.orbitDriver : null;
            if (driver == null || driver.referenceBody == null)
                return false;
            uint pid = vessel.persistentId;
            Vector3d offset = (Vector3d)hullCentre - (driver.referenceBody.position + driver.pos);
            if (!AcceptsOffset(offset))
            {
                if (ParsekLog.IsVerboseEnabled)
                    ParsekLog.VerboseRateLimited(Tag, "far-" + pid.ToString(CultureInfo.InvariantCulture),
                        string.Format(CultureInfo.InvariantCulture,
                            "Target marker left on the orbit: pid={0} hull is {1:F0} m away (limit {2:F0} m)",
                            pid, offset.magnitude, MaxMeters),
                        SummaryIntervalSeconds);
                return false;
            }
            if (!marks.ContainsKey(pid) && ParsekLog.IsVerboseEnabled)
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Target marker on the hull: pid={0} name='{1}' offset={2:F2} m from the orbit",
                    pid, vessel.vesselName, offset.magnitude));
            marks[pid] = new Mark { Offset = offset, Frame = Time.frameCount };
            vessel.SetPosition(hullCentre);
            return true;
        }

        /// <summary>
        /// After every <see cref="Put"/> of a frame: forgets the ghosts whose hull was not drawn in
        /// it. The orbit driver puts their marker back on the orbit.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void EndFrame()
        {
            if (marks.Count == 0)
                return;
            int frame = Time.frameCount;
            dropped.Clear();
            double worst = 0.0;
            foreach (KeyValuePair<uint, Mark> kv in marks)
            {
                if (kv.Value.Frame != frame)
                    dropped.Add(kv.Key);
                else
                    worst = Math.Max(worst, kv.Value.Offset.magnitude);
            }
            for (int i = 0; i < dropped.Count; i++)
            {
                marks.Remove(dropped[i]);
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Target marker back on the orbit: pid={0} (hull not drawn)", dropped[i]));
            }
            if (marks.Count > 0 && ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseRateLimited(Tag, "summary",
                    string.Format(CultureInfo.InvariantCulture,
                        "Target markers on hulls: count={0} largest offset={1:F2} m", marks.Count, worst),
                    SummaryIntervalSeconds);
        }

        /// <summary>With the ghost map vessels: a scene change or a reset removed them all.</summary>
        internal static void Clear() => marks.Clear();

        /// <summary>For the in-game test: the offset a ghost map vessel has now.</summary>
        internal static bool TryGetOffset(uint pid, out Vector3d offset)
        {
            bool found = marks.TryGetValue(pid, out Mark mark);
            offset = mark.Offset;
            return found;
        }
    }
}
