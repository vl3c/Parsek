using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class RewindSpawnScope
    {
        /// <summary>
        /// A ship of the rewind save that stands between two of its committed flights at the
        /// landing (<see cref="TryFindShipWaitingForLaterFlight"/>).
        /// </summary>
        internal sealed class WaitingShip
        {
            internal uint Pid;

            /// <summary>Launch guid of the save's copy (always known: the later flight matches by it).</summary>
            internal string LaunchGuid;

            /// <summary>The latest flight of it that is over in the save's world.</summary>
            internal Recording Ended;

            /// <summary>Its first flight that starts after the landing.</summary>
            internal Recording Ahead;
        }

        /// <summary>
        /// Pure: does the save's vessel <paramref name="pid"/> wait between two committed flights at
        /// the landing? One flight of it is over in the save's world (it ends at or before the save's
        /// own clock, <see cref="RewindSaveInventory.ClockUT"/>, a lead time ahead of the landing)
        /// and another starts after the landing. The strip then leaves it to the vessel hold
        /// (<see cref="RewindVesselHold"/>), which takes it out of the world just the same but draws
        /// it until that flight starts; the strip drew nothing (todo
        /// REWIND-BETWEEN-TWO-FLIGHTS-OF-A-SHIP-SHOWS-NOTHING).
        /// <para>The later flight counts only by the hold's own identity test (pid equal, both launch
        /// guids known and equal, <see cref="VesselLaunchIdentity.LiveVesselIsPositivelyRecordedLaunch"/>),
        /// so the hold finds what this finds. The flight that is over may also be the one that spawned
        /// the vessel, by its unique spawn pid in memory or in the save. False when no flight of it is
        /// over yet (a rewind to before its first flight), when a flight of it is under way in the
        /// save's world or replays its last seconds from the landing, and when the flight that spawns
        /// the save's copy is itself still ahead (an early copy, stripped).
        /// <paramref name="effective"/> is the effective recording set: a flight a Re-Fly replaced
        /// neither ends nor continues the ship.</para>
        /// </summary>
        internal static bool TryFindShipWaitingForLaterFlight(
            uint pid,
            RewindSaveInventory saveInventory,
            IReadOnlyList<Recording> effective,
            double adjustedUT,
            out WaitingShip ship,
            out string refused)
        {
            ship = null;
            refused = null;
            if (pid == 0 || saveInventory == null || effective == null
                || double.IsNaN(adjustedUT) || double.IsInfinity(adjustedUT)
                || !saveInventory.TryGetVessel(pid, out string guid))
                return false;
            double saveClockUT = double.IsNaN(saveInventory.ClockUT)
                ? adjustedUT
                : Math.Max(adjustedUT, saveInventory.ClockUT);

            Recording ended = null;
            Recording ahead = null;
            double aheadStartUT = double.PositiveInfinity;
            string blocked = null;
            for (int i = 0; i < effective.Count; i++)
            {
                Recording rec = effective[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                    continue;
                bool flies = VesselLaunchIdentity.LiveVesselIsPositivelyRecordedLaunch(rec, pid, guid);
                if (!flies && !SpawnedTheSaveVessel(rec, pid, saveInventory))
                    continue;

                if (RewindLandsBeforeFlight(rec, adjustedUT))
                {
                    if (!flies)
                    {
                        blocked = blocked ?? "the flight that spawns it is still ahead: " + rec.RecordingId;
                        continue;
                    }
                    double startUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(rec);
                    if (rec.EndUT > adjustedUT && startUT < aheadStartUT)
                    {
                        ahead = rec;
                        aheadStartUT = startUT;
                    }
                }
                else if (rec.EndUT <= saveClockUT)
                {
                    // Over in the save's world but not yet at the landing: when it replays, its own
                    // ghost flies to that end and coasts on to the later flight.
                    if (rec.EndUT > adjustedUT && WillReplayAfterRewind(rec, adjustedUT))
                        blocked = blocked ?? "the end of its flight replays and its ghost goes on from there: "
                            + rec.RecordingId;
                    if (ended == null || rec.EndUT > ended.EndUT)
                        ended = rec;
                }
                else
                {
                    blocked = blocked ?? "a flight of it is under way: " + rec.RecordingId;
                }
            }

            if (ahead == null)
                return false;
            if (blocked == null && ended == null)
                blocked = "no flight of it is over";
            if (blocked != null)
            {
                refused = blocked;
                return false;
            }
            ship = new WaitingShip { Pid = pid, LaunchGuid = guid, Ended = ended, Ahead = ahead };
            return true;
        }

        /// <summary>
        /// Pure: <paramref name="rec"/>'s end spawn made the save's vessel <paramref name="pid"/>, by a
        /// unique spawn pid (one that is not the craft-baked pid it flew) in memory or in the save.
        /// </summary>
        private static bool SpawnedTheSaveVessel(Recording rec, uint pid, RewindSaveInventory saveInventory)
        {
            if (VesselLaunchIdentity.IsGenuineSpawnPidMatch(rec, pid))
                return true;
            return saveInventory.SavedSpawnStamps.TryGetValue(rec.RecordingId, out var stamp)
                && stamp.spawnedPid == pid && stamp.vesselPid != pid;
        }

        /// <summary>
        /// Leaves <paramref name="pid"/>, which the strip would take because of
        /// <paramref name="via"/>, in the rewind save for the vessel hold when it waits between two
        /// flights (<see cref="TryFindShipWaitingForLaterFlight"/>), and says so once per pid.
        /// </summary>
        private static bool TryLeaveForVesselHold(
            RewindSpawnStripScope scope, Recording holder, uint pid, string via,
            RewindSaveInventory saveInventory, IReadOnlyList<Recording> effective, double adjustedUT)
        {
            if (scope.WaitingShips.ContainsKey(pid))
                return true;
            bool waits = TryFindShipWaitingForLaterFlight(
                pid, saveInventory, effective, adjustedUT, out WaitingShip ship, out string refused);
            if (waits)
                scope.WaitingShips[pid] = ship;
            if (RecordingStore.SuppressLogging || (!waits && (refused == null || scope.StripPids.Contains(pid))))
                return waits;

            var ic = CultureInfo.InvariantCulture;
            string name = holder.VesselName ?? "<unnamed>";
            if (waits)
                ParsekLog.Verbose("Rewind", string.Format(ic,
                    "Rewind strip scope: leave spawned pid={0} of '{1}' (id={2}) in the rewind save for the vessel hold: " +
                    "its flight {3} is over (endUT={4:F1}) and its next one {5} is still ahead (startUT={6:F1}), so it is " +
                    "held and drawn until then (instead of the strip via {7})",
                    pid, name, holder.RecordingId ?? "<no-id>", ship.Ended.RecordingId, ship.Ended.EndUT,
                    ship.Ahead.RecordingId, ship.Ahead.StartUT, via ?? "unknown"));
            else
                ParsekLog.Verbose("Rewind", string.Format(ic,
                    "Rewind strip scope: spawned pid={0} of '{1}' (id={2}) has a flight ahead but is not left to the " +
                    "vessel hold: {3}",
                    pid, name, holder.RecordingId ?? "<no-id>", refused));
            return waits;
        }
    }
}
