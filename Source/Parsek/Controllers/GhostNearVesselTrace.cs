using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Measuring line for a ghost that flies beside a real vessel in space: one
    /// <c>[GhostNearVessel]</c> Verbose line per rendered frame with the drawn ghost's position
    /// minus the vessel's, split radial / along / cross. A real vessel on rails of its own or in
    /// physics follows its orbit, so a ghost that does not shows here as a swing
    /// (todo GHOST-COAST-CHORD-BOB). Written only while the <c>ghostRenderTracing</c> diagnostic
    /// is on and verbose logging is on (both off by default), and at most
    /// <see cref="MaxLinesPerFlight"/> lines per flight scene.
    /// </summary>
    internal sealed class GhostNearVesselTrace
    {
        internal const string Tag = "GhostNearVessel";
        internal const double MaxDistanceMeters = 500.0;
        internal const int MaxLinesPerFlight = 8000;

        private int lines;

        /// <summary>
        /// Samples every active ghost against the nearest loaded real vessel above the atmosphere
        /// and within <see cref="MaxDistanceMeters"/>. Called after the frame's last ghost
        /// position write (LateUpdate, after the terrain clamp).
        /// </summary>
        internal void Sample(Dictionary<int, GhostPlaybackState> ghosts, double ut, int frame)
        {
            if (ghosts == null || lines >= MaxLinesPerFlight
                || ParsekSettings.Current == null || !ParsekSettings.Current.ghostRenderTracing
                || !ParsekLog.IsVerboseEnabled)
                return;
            SampleCore(ghosts, ut, frame);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SampleCore(Dictionary<int, GhostPlaybackState> ghosts, double ut, int frame)
        {
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            if (loaded == null || loaded.Count == 0)
                return;

            foreach (KeyValuePair<int, GhostPlaybackState> kv in ghosts)
            {
                GhostPlaybackState state = kv.Value;
                if (state?.ghost == null || !state.ghost.activeSelf)
                    continue;
                Vector3d ghostPos = state.ghost.transform.position;
                Vessel nearest = null;
                double nearestMeters = MaxDistanceMeters;
                for (int i = 0; i < loaded.Count; i++)
                {
                    Vessel v = loaded[i];
                    if (v == null || v.LandedOrSplashed || v.mainBody == null
                        || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)
                        || (v.mainBody.atmosphere && v.altitude < v.mainBody.atmosphereDepth))
                        continue;
                    double meters = Vector3d.Distance(ghostPos, v.transform.position);
                    if (meters < nearestMeters)
                    {
                        nearest = v;
                        nearestMeters = meters;
                    }
                }
                if (nearest == null)
                    continue;

                Vector3d vesselPos = nearest.transform.position;
                if (!TrySplit(ghostPos - vesselPos, vesselPos - nearest.mainBody.position,
                        nearest.obt_velocity, out double radial, out double along, out double cross))
                    continue;
                ParsekLog.Verbose(Tag, FormatLine(
                    state.recordingId, nearest.persistentId, nearest.packed, ut, frame, radial, along, cross));
                if (++lines >= MaxLinesPerFlight)
                {
                    ParsekLog.Verbose(Tag, "line budget reached: no more samples this flight");
                    return;
                }
            }
        }

        /// <summary>
        /// Splits <paramref name="offset"/> into metres away from the body, along the orbital
        /// motion (the velocity's part square to the radial) and across it. False when the axes
        /// are undefined (no radius, or a purely radial velocity). Pure.
        /// </summary>
        internal static bool TrySplit(Vector3d offset, Vector3d fromBody, Vector3d velocity,
            out double radial, out double along, out double cross)
        {
            radial = along = cross = double.NaN;
            double r = fromBody.magnitude;
            if (!(r > 0.0))
                return false;
            Vector3d up = fromBody / r;
            Vector3d horizontal = velocity - up * Vector3d.Dot(velocity, up);
            double h = horizontal.magnitude;
            if (!(h > 1e-6))
                return false;
            Vector3d forward = horizontal / h;
            radial = Vector3d.Dot(offset, up);
            along = Vector3d.Dot(offset, forward);
            cross = Vector3d.Dot(offset, Vector3d.Cross(up, forward));
            return true;
        }

        internal static string FormatLine(string recordingId, uint vesselPid, bool packed, double ut, int frame,
            double radial, double along, double cross)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "sample ghostRec={0} vesselPid={1} packed={2} ut={3:F4} frame={4} radialM={5:F4} alongM={6:F4} crossM={7:F4}",
                string.IsNullOrEmpty(recordingId) ? "(none)" : recordingId,
                vesselPid, packed ? "True" : "False", ut, frame, radial, along, cross);
        }
    }
}
