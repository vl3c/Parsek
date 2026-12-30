using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    // The mission time stock shows for a map ghost (its Tracking Station row, the map's vessel info):
    // Vessel.missionTime = now - Vessel.launchTime. A node of ProtoVessel.CreateVesselNode has the
    // moment it was built as its launch time ("lct", stock ProtoVessel), and a map vessel is built at
    // the first orbit of a flight and kept through its later pieces and a loop's later runs, so the
    // launch time is set here from the recording and the loop clock (todo GHOST-ROW-MET-FROM-BUILD).
    internal static partial class GhostMapPresence
    {
        private const float LaunchTimeRefreshIntervalSeconds = 0.5f;

        /// <summary>A launch time that is off by less than this is left as it is.</summary>
        internal const double LaunchTimeToleranceSeconds = 0.5;

        // Real time of the next pass; 0 = at once (set where a map vessel is built).
        private static float nextLaunchTimeRefresh;

        /// <summary>
        /// When the ship of <paramref name="rec"/> left, in recorded time: the launch time stock saved with
        /// it (<c>lct</c>, the moment it left the pad or, for a stage, came off), so that a later piece of a
        /// flight still counts from its launch. <paramref name="rec"/>'s own start where a snapshot has none
        /// that fits. NaN without a recording. Pure.
        /// </summary>
        internal static double RecordedLaunchUT(Recording rec)
        {
            if (rec == null)
                return double.NaN;
            // The end snapshot first: one taken on the pad has the moment it was taken (stock moves the
            // launch time of a PRELAUNCH ship along).
            double endUT = rec.EndUT;
            if (TryReadLaunchTime(rec.VesselSnapshot, endUT, out double launchUT)
                || TryReadLaunchTime(rec.GhostVisualSnapshot, endUT, out launchUT))
                return launchUT;
            return rec.StartUT;
        }

        private static bool TryReadLaunchTime(ConfigNode snapshot, double endUT, out double launchUT)
        {
            launchUT = double.NaN;
            return snapshot != null
                && double.TryParse(snapshot.GetValue("lct"), NumberStyles.Float, ic, out launchUT)
                && launchUT > 0.0 && launchUT <= endUT;
        }

        /// <summary>
        /// When the ship drawn for row <paramref name="index"/> left, in live time: its recorded launch, moved
        /// for a loop to the run that is drawn, the copy of launch <paramref name="copyCycle"/> or, with none, the
        /// row's own ghost. NaN when no run of the loop has left yet. Pure.
        /// </summary>
        internal static double ResolveGhostLaunchUT(
            int index, Recording rec, long? copyCycle, double currentUT, GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            double recordedUT = RecordedLaunchUT(rec);
            if (double.IsNaN(recordedUT) || index < 0)
                return recordedUT;
            double headUT = ResolveMapPresenceSampleUT(
                index, rec.StartUT, rec.EndUT, currentUT, loopUnits, out _, out double shiftSeconds);
            if (loopUnits == null || !loopUnits.TryGetUnitForMember(index, out GhostPlaybackLogic.LoopUnit unit))
                return copyCycle.HasValue ? double.NaN : recordedUT + shiftSeconds;
            return GhostPlaybackLogic.LiveUTOfARecordedLaunch(
                unit, copyCycle, GhostPlaybackLogic.LiveUTOfTheLaunchDrawn(index, loopUnits, currentUT, headUT), recordedUT);
        }

        /// <summary>
        /// Sets the launch time of every map ghost that is off (<see cref="ResolveGhostLaunchUT"/>), twice a
        /// second and right after one was built. Stock counts on from it.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RefreshGhostLaunchTimes(double currentUT, GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            if (vesselsByRecordingIndex.Count == 0 && overlapInstanceVessels.Count == 0 && vesselsByChainPid.Count == 0)
                return;
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (nextLaunchTimeRefresh > now && nextLaunchTimeRefresh - now <= LaunchTimeRefreshIntervalSeconds)
                return;
            nextLaunchTimeRefresh = now + LaunchTimeRefreshIntervalSeconds;

            IReadOnlyList<Recording> rows = PlaybackRows.All;
            int scanned = 0, set = 0, unresolved = 0;
            foreach (KeyValuePair<int, Vessel> kv in vesselsByRecordingIndex)
                SetGhostLaunchTime(kv.Value, kv.Key, null, rows, currentUT, loopUnits, ref scanned, ref set, ref unresolved);
            foreach (KeyValuePair<(int recIdx, long cycle), Vessel> kv in overlapInstanceVessels)
                SetGhostLaunchTime(kv.Value, kv.Key.recIdx, kv.Key.cycle, rows, currentUT, loopUnits, ref scanned, ref set, ref unresolved);
            foreach (KeyValuePair<uint, Vessel> kv in vesselsByChainPid)
                SetGhostLaunchTime(kv.Value, -1, null, rows, currentUT, loopUnits, ref scanned, ref set, ref unresolved);
            if (set > 0)
                ParsekLog.VerboseRateLimited(Tag, "ghost-launch-times", string.Format(ic,
                    "Ghost mission times: scanned={0} set={1} unresolved={2} ut={3:F1}", scanned, set, unresolved, currentUT), 5.0);
        }

        private static void SetGhostLaunchTime(
            Vessel vessel, int index, long? copyCycle, IReadOnlyList<Recording> rows, double currentUT,
            GhostPlaybackLogic.LoopUnitSet loopUnits, ref int scanned, ref int set, ref int unresolved)
        {
            if (vessel == null)
                return;
            scanned++;
            Recording rec = index >= 0 && index < rows.Count ? rows[index] : null;
            if (rec == null && vesselPidToRecordingId.TryGetValue(vessel.persistentId, out string recordingId))
                TryGetCommittedRecordingById(recordingId, out _, out rec);
            if (rec == null)
                rec = RecordingOfHeldShipGhost(vessel.persistentId);
            double launchUT = ResolveGhostLaunchUT(index, rec, copyCycle, currentUT, loopUnits);
            if (double.IsNaN(launchUT))
            {
                unresolved++;
                return;
            }
            if (Math.Abs(vessel.launchTime - launchUT) <= LaunchTimeToleranceSeconds)
                return;
            vessel.launchTime = launchUT;
            vessel.missionTime = currentUT - launchUT;
            if (vessel.protoVessel != null)
            {
                vessel.protoVessel.launchTime = launchUT;
                vessel.protoVessel.missionTime = vessel.missionTime;
            }
            set++;
        }
    }
}
