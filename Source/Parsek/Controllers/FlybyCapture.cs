using System.Globalization;
using System.Runtime.CompilerServices;
using KSPAchievements;

namespace Parsek
{
    /// <summary>
    /// Notes which ship reached a body first, in a multiplayer save (plan R7-05). Stock tells it for every ship in the
    /// game, also with nobody flying it, and the ledger's row names the flight that happens to be recorded then, or none.
    /// Only the patch calls in here (<see cref="Patches.MilestoneKindCapturePatch"/>).
    /// </summary>
    internal static class FlybyCapture
    {
        /// <summary>
        /// Stock is about to complete a fly-by for <paramref name="vessel"/>. Decompiled KSP 1.12.5,
        /// <c>CelestialBodyFlyby.OnVesselSOIChange</c>: the crew kinds are set first, and then the node, on one clock.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Report(ProgressNode node, Vessel vessel)
        {
            if (!(node is CelestialBodyFlyby) || vessel == null || GhostMapPresence.IsGhostOrDroneVessel(vessel.persistentId))
                return;
            double ut = Planetarium.GetUniversalTime();
            Note(GameStateRecorder.QualifyMilestoneId(node), ut,
                CrossedAt(vessel.orbit != null ? vessel.orbit.epoch : double.NaN, ut, TimeWarp.fixedDeltaTime),
                VesselEndCapture.IsRecordedNow(ParsekFlight.Instance, vessel.persistentId), vessel.persistentId,
                vessel.id != System.Guid.Empty ? vessel.id.ToString("N") : null, vessel.vesselName, MissionOf(vessel));
        }

        /// <summary>
        /// The number stock gives every part of one launch (<c>ShipConstruction.AssembleForLaunch</c>), which a dropped
        /// piece keeps. The parts of a ship that is not loaded are in its snapshot alone.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint MissionOf(Vessel vessel)
        {
            if (vessel.loaded && vessel.rootPart != null)
                return vessel.rootPart.missionID;
            var parts = vessel.protoVessel?.protoPartSnapshots;
            return parts != null && parts.Count > 0 ? parts[0].missionID : 0;
        }

        /// <summary>
        /// When a ship crossed the border. On rails stock has looked for it within the last time step and given the
        /// new orbit that epoch (<c>OrbitDriver.OnRailsSOITransition</c>); the epoch of a ship in physics is now.
        /// </summary>
        internal static double CrossedAt(double orbitEpoch, double ut, double timeStep)
        {
            return orbitEpoch <= ut && orbitEpoch >= ut - timeStep - 1 ? orbitEpoch : ut;
        }

        internal static void Note(string milestoneId, double ut, double crossedUT, bool recordedNow, uint pid, string launchGuid, string name,
            uint missionId = 0)
        {
            Recording flight = recordedNow ? null : RaceExportSource.FlightOf(EffectiveState.ComputeERS(), pid, launchGuid, crossedUT);
            if (!FactCapture.NoteFlyby(new FlybyFact
                {
                    MilestoneId = milestoneId, UT = ut, CrossedUT = crossedUT, RecordedNow = recordedNow,
                    Pid = recordedNow ? 0 : pid, LaunchGuid = recordedNow ? null : launchGuid, RecordingId = flight?.RecordingId,
                    MissionId = recordedNow || flight != null ? 0 : missionId,
                }))
                return;
            var ic = CultureInfo.InvariantCulture;
            // harness/lib/raceboard.py reads the date out of this line.
            ParsekLog.Info(FactCapture.Tag, "Fly-by noted: id=" + milestoneId + " ut=" + ut.ToString("F2", ic) + " crossed="
                + crossedUT.ToString("F2", ic) + " recordedNow=" + recordedNow + " flight=" + (flight?.RecordingId ?? "<none>")
                + " pid=" + pid.ToString(ic) + " vessel='" + name + "'");
        }
    }
}
