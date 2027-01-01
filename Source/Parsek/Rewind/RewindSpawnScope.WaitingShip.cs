using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class RewindSpawnScope
    {
        /// <summary>
        /// A ship of the rewind save that waits at the landing for a saved flight: between two
        /// flights of its own, or for the flight that docks with it, grabs it or boards it
        /// (<see cref="TryFindShipWaitingForLaterFlight"/>).
        /// </summary>
        internal sealed class WaitingShip
        {
            internal uint Pid;

            /// <summary>Launch guid of the save's copy (always known: the later flight matches by it).</summary>
            internal string LaunchGuid;

            /// <summary>The latest flight of it that is over in the save's world; null for a ship that stood
            /// there although no recording covers how it got there.</summary>
            internal Recording Ended;

            /// <summary>The flight that uses it first after the landing: its own, or the one that joins it.</summary>
            internal Recording Ahead;

            /// <summary>When that use begins: the flight's start, or the dock or board.</summary>
            internal double AheadUT;

            /// <summary>The dock or board that is the use (<c>dock</c>, <c>board</c>); null for a flight of its own.</summary>
            internal string JoinKind;
        }

        /// <summary>
        /// The docks, grabs and boardings after the landing onto the ships of the rewind save, read
        /// and identified as the load's hold scan reads them (<c>ParsekScenario.ScanCommittedFutureUses</c>):
        /// a claiming flight that is not in <paramref name="effective"/> (a Re-Fly replaced it) claims
        /// nothing, one that does not replay (under way at the landing) leaves the claim to the joined
        /// flight when that replays, and a claim recorded without the partner's launch id takes it from
        /// the save's ship whose root part the joined ship holds.
        /// </summary>
        internal static List<ReFlyInvokeHold.ChangeClaim> CollectWaitingShipClaims(
            IReadOnlyList<RecordingTree> trees, RewindSaveInventory saveInventory,
            IReadOnlyList<Recording> effective, double adjustedUT)
        {
            List<ReFlyInvokeHold.ChangeClaim> claims = ReFlyInvokeHold.CollectChangeClaims(
                trees, adjustedUT,
                id => !WillReplayAfterRewind(FindRecordingById(effective, id), adjustedUT), out int skipped,
                (claimant, joined) => FindRecordingById(effective, claimant) != null
                    && WillReplayAfterRewind(FindRecordingById(effective, joined), adjustedUT));
            var rootParts = new Dictionary<uint, ReFlyInvokeHold.RootPartWitness>();
            for (int i = 0; saveInventory != null && i < saveInventory.Vessels.Count; i++)
            {
                (uint pid, string guid) = saveInventory.Vessels[i];
                if (!rootParts.ContainsKey(pid) && saveInventory.RootPartUids.TryGetValue(pid, out uint rootUid))
                    rootParts[pid] = new ReFlyInvokeHold.RootPartWitness(guid, rootUid);
            }
            int partWitnessClaims = ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(claims, rootParts, out _);
            if (claims.Count + skipped > 0 && !RecordingStore.SuppressLogging)
                ParsekLog.Verbose("Rewind", string.Format(CultureInfo.InvariantCulture,
                    "Rewind strip scope: docks and boardings ahead of the landing: claims={0} skipped={1} " +
                    "partWitnessClaims={2} adjustedUT={3:F1}",
                    claims.Count, skipped, partWitnessClaims, adjustedUT));
            return claims;
        }

        /// <summary>
        /// Pure: does the save's vessel <paramref name="pid"/> wait for a saved flight at the
        /// landing? One flight of it is over in the save's world (it ends at or before the save's
        /// own clock, <see cref="RewindSaveInventory.ClockUT"/>, a lead time ahead of the landing),
        /// or none was recorded and the save holds the ship before its first recorded flight began,
        /// and after the landing another one starts, or a flight docks with it, grabs it or boards it
        /// (<paramref name="changeClaims"/>). The strip then leaves it to the vessel hold
        /// (<see cref="RewindVesselHold"/>), which takes it out of the world just the same but draws
        /// it until that flight starts; the strip drew nothing (todo
        /// REWIND-BETWEEN-TWO-FLIGHTS-OF-A-SHIP-SHOWS-NOTHING).
        /// <para>The later flight counts only by the hold's own identity test (pid equal, both launch
        /// guids known and equal, <see cref="VesselLaunchIdentity.LiveVesselIsPositivelyRecordedLaunch"/>),
        /// so the hold finds what this finds. A dock counts by the same test. It is the only sign when
        /// the arriving ship keeps the vessel: the joined flight carries that ship's pid, so no later
        /// recording flies this one (todo DOCKED-TO-SHIP-GONE-AFTER-REWIND). The flight that is over may
        /// also be the one that spawned the vessel, by its unique spawn pid in memory or in the save.</para>
        /// <para>A ship with no flight that is over was flown there without a recording: the save holds
        /// this very launch before its first recorded flight begins, so that flight did not make it. One
        /// that begins at or before the save's own clock may have (the ship just launched), so it stays
        /// with the strip.</para>
        /// <para>False when its first flight has begun in the save's world, when a flight of it is under way in the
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
            out string refused,
            IReadOnlyList<ReFlyInvokeHold.ChangeClaim> changeClaims = null)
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
            string joinKind = null;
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

            for (int c = 0; changeClaims != null && c < changeClaims.Count; c++)
            {
                ReFlyInvokeHold.ChangeClaim claim = changeClaims[c];
                if (claim == null || !(claim.UT > adjustedUT) || !(claim.UT < aheadStartUT) || !claim.Names(pid, guid))
                    continue;
                Recording claimant = FindRecordingById(effective, claim.RecordingId);
                if (claimant == null)
                    continue;
                ahead = claimant;
                aheadStartUT = claim.UT;
                joinKind = claim.Kind;
            }

            if (ahead == null)
                return false;
            if (blocked == null && ended == null && !(aheadStartUT > saveClockUT))
                blocked = "no flight of it is over and its first one has begun in the save's world";
            if (blocked != null)
            {
                refused = blocked;
                return false;
            }
            ship = new WaitingShip
            {
                Pid = pid, LaunchGuid = guid, Ended = ended,
                Ahead = ahead, AheadUT = aheadStartUT, JoinKind = joinKind,
            };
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
        /// <paramref name="via"/>, in the rewind save for the vessel hold when it waits for a saved
        /// flight (<see cref="TryFindShipWaitingForLaterFlight"/>), and says so once per pid.
        /// </summary>
        private static bool TryLeaveForVesselHold(
            RewindSpawnStripScope scope, Recording holder, uint pid, string via,
            RewindSaveInventory saveInventory, IReadOnlyList<Recording> effective, double adjustedUT,
            IReadOnlyList<ReFlyInvokeHold.ChangeClaim> changeClaims)
        {
            if (scope.WaitingShips.ContainsKey(pid))
                return true;
            // Only the joined flight's route: it brings the ship back as a part of the joined one, from
            // the docking on. Every other route puts the ship itself back, at the end of its own replay.
            bool joinedLater = via != null && via.StartsWith(SupersedingContinuationRoute, StringComparison.Ordinal);
            bool waits = TryFindShipWaitingForLaterFlight(
                pid, saveInventory, effective, adjustedUT, out WaitingShip ship, out string refused,
                joinedLater ? changeClaims : null);
            if (waits)
                scope.WaitingShips[pid] = ship;
            if (RecordingStore.SuppressLogging || (!waits && (refused == null || scope.StripPids.Contains(pid))))
                return waits;

            var ic = CultureInfo.InvariantCulture;
            string name = holder.VesselName ?? "<unnamed>";
            if (waits)
                ParsekLog.Verbose("Rewind", string.Format(ic,
                    "Rewind strip scope: leave spawned pid={0} of '{1}' (id={2}) in the rewind save for the vessel hold: " +
                    "{3} and {4}, so it is " +
                    "held and drawn until then (instead of the strip via {5})",
                    pid, name, holder.RecordingId ?? "<no-id>",
                    ship.Ended != null
                        ? string.Format(ic, "its flight {0} is over (endUT={1:F1})", ship.Ended.RecordingId, ship.Ended.EndUT)
                        : "it was there with no flight of it recorded yet",
                    ship.JoinKind == null
                        ? string.Format(ic, "its next one {0} is still ahead (startUT={1:F1})",
                            ship.Ahead.RecordingId, ship.Ahead.StartUT)
                        : string.Format(ic, "{0} joins it ({1} at UT {2:F1})",
                            ship.Ahead.RecordingId, ship.JoinKind, ship.AheadUT),
                    via ?? "unknown"));
            else
                ParsekLog.Verbose("Rewind", string.Format(ic,
                    "Rewind strip scope: spawned pid={0} of '{1}' (id={2}) has a flight ahead but is not left to the " +
                    "vessel hold: {3}",
                    pid, name, holder.RecordingId ?? "<no-id>", refused));
            return waits;
        }
    }
}
