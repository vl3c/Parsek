using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using KSP.UI;

namespace Parsek.Patches
{
    /// <summary>
    /// Removes reserved kerbals from auto-assigned crew slots in the VAB/SPH
    /// crew assignment dialog, replacing them with their stand-ins.
    ///
    /// KSP's KerbalRoster.DefaultCrewForVessel auto-assigns Available kerbals
    /// into command pod seats BEFORE the crew dialog is displayed. Reserved
    /// kerbals remain at Available status (by design — changing rosterStatus
    /// caused tug-of-war bugs), so they get auto-assigned into the manifest.
    ///
    /// The available-crew list shows reserved kerbals greyed and refused
    /// (<see cref="StockUiCrewDialogDecoration"/>, <see cref="CrewDialogAvailItemPatch"/>),
    /// but a kerbal already written into a seat by the manifest never passes
    /// through that list, so the seat itself is fixed here.
    ///
    /// This patch intercepts RefreshCrewLists (called before UI list creation)
    /// and walks the VesselCrewManifest to replace any reserved crew with their
    /// stand-ins. If no stand-in exists for a reserved kerbal, or the stand-in
    /// is not Available (already Assigned aboard a live vessel from a previous
    /// launch, or Dead), the next free kerbal gets the seat, a pilot first when
    /// nobody aboard is one, and it stays empty when nobody is free (design
    /// 9.4.1) — placing an Assigned stand-in would seat the same kerbal on two
    /// vessels at once. A Missing stand-in
    /// is rescued to Available first (the shared Missing-rescue convention)
    /// and then placed.
    ///
    /// A kerbal whose next flight closes a Re-Fly for good (rewind design 1.8, rule 10,
    /// <see cref="ReFlyClosingCrew"/>) gets such a seat only when nobody else is free. The seats stock
    /// fills by itself are <see cref="CrewDefaultManifestPatch"/>'s: this walk also runs after the
    /// player seated somebody, and a kerbal the player chose stays.
    /// </summary>
    [HarmonyPatch]
    internal static class CrewAutoAssignPatch
    {
        private const string Tag = "CrewAutoAssign";

        /// <summary>
        /// Result of evaluating a single crew slot for auto-assign filtering.
        /// </summary>
        internal enum SlotAction
        {
            /// <summary>Crew member is not reserved — leave in seat.</summary>
            Keep,
            /// <summary>Crew member is reserved and has a stand-in — swap.</summary>
            Swap,
            /// <summary>Crew member is reserved but no stand-in available — clear seat.</summary>
            Clear
        }

        /// <summary>
        /// Pure decision method: given a crew name, determines what action the
        /// auto-assign patch should take. Testable without Unity or KSP UI types.
        /// </summary>
        /// <param name="crewName">Name of the crew member in the seat.</param>
        /// <param name="kerbals">KerbalsModule for reservation checks.</param>
        /// <param name="replacements">Reserved-name to stand-in-name mapping.</param>
        /// <param name="standInName">Output: stand-in name if action is Swap, null otherwise.</param>
        /// <returns>The action to take for this crew slot.</returns>
        internal static SlotAction DecideSlotAction(
            string crewName,
            KerbalsModule kerbals,
            IReadOnlyDictionary<string, string> replacements,
            out string standInName)
        {
            standInName = null;

            if (string.IsNullOrEmpty(crewName))
                return SlotAction.Keep;

            if (kerbals == null)
                return SlotAction.Keep;

            if (!kerbals.ShouldFilterFromCrewDialog(crewName))
                return SlotAction.Keep;

            // Crew is reserved — check for stand-in
            if (replacements != null && replacements.TryGetValue(crewName, out standInName)
                && !string.IsNullOrEmpty(standInName))
            {
                return SlotAction.Swap;
            }

            // A stand-in held for his own flight gives the seat to the one who covers it now.
            standInName = kerbals.ResolveHeldStandInReplacement(crewName);
            return standInName != null ? SlotAction.Swap : SlotAction.Clear;
        }

        /// <summary>
        /// How a Swap-decided slot actually resolves once the stand-in's roster
        /// state is known. Pure companion to <see cref="DecideSlotAction"/>:
        /// that method decides WHETHER a registered stand-in exists; this one
        /// decides whether that stand-in can actually take the seat.
        /// </summary>
        internal enum StandInPlacement
        {
            /// <summary>Stand-in is Available and not already in the manifest — place them.</summary>
            Place,
            /// <summary>Stand-in name not found in the roster — clear the seat.</summary>
            ClearNotInRoster,
            /// <summary>Stand-in is not Available (Assigned aboard a live vessel, Dead, or Missing) — clear the seat.</summary>
            ClearNotAvailable,
            /// <summary>Stand-in already occupies a seat in this manifest — clear the seat.</summary>
            ClearAlreadyInManifest
        }

        /// <summary>
        /// Pure decision: given the stand-in's roster presence/status and whether
        /// they already sit in the current manifest, decide whether the swap can
        /// place them. An Assigned stand-in is aboard a live vessel; writing them
        /// into a new launch manifest seats the same kerbal on two vessels at
        /// once when the manifest commits (the Barton-Kerman duplication bug).
        /// Ordering: roster presence, then roster status, then manifest
        /// occupancy. Missing maps to ClearNotAvailable here; the swap body
        /// rescues Missing stand-ins to Available BEFORE calling this, so a
        /// Missing verdict only fires for callers that skipped the rescue.
        /// </summary>
        internal static StandInPlacement DecideStandInPlacement(
            bool standInInRoster,
            ProtoCrewMember.RosterStatus standInStatus,
            bool standInAlreadyInManifest)
        {
            if (!standInInRoster)
                return StandInPlacement.ClearNotInRoster;
            if (!CrewReservationManager.IsStandInPlaceable(standInStatus))
                return StandInPlacement.ClearNotAvailable;
            if (standInAlreadyInManifest)
                return StandInPlacement.ClearAlreadyInManifest;
            return StandInPlacement.Place;
        }

        /// <summary>
        /// Who gets a seat a reserved kerbal had to leave: stock's own order
        /// (<c>KerbalRoster.DefaultCrewForVessel</c>, KSP 1.12.5: the first pilot when the crew has
        /// none yet, else the first of the roster). A kerbal whose next flight closes a Re-Fly comes
        /// after everybody else, whatever his trade. Null when nobody is free. Pure.
        /// </summary>
        /// <param name="free">The free kerbals not seated yet, in roster order.</param>
        /// <param name="isPilot">Whether a free kerbal is a pilot.</param>
        /// <param name="needsPilot">Nobody seated is a pilot.</param>
        /// <param name="closesReFly">Whether his next flight closes a Re-Fly.</param>
        internal static string PickNextFree(
            IReadOnlyList<string> free, Func<string, bool> isPilot, bool needsPilot, Func<string, bool> closesReFly)
        {
            for (int closing = 0; free != null && closing < 2; closing++)
            {
                string first = null;
                for (int i = 0; i < free.Count; i++)
                {
                    if (closesReFly(free[i]) != (closing == 1)) continue;
                    if (!needsPilot || isPilot(free[i])) return free[i];
                    first = first ?? free[i];
                }
                if (first != null) return first;
            }
            return null;
        }

        /// <summary>The kerbals at home who may fly and sit in none of the manifests, in roster
        /// order.</summary>
        internal static List<string> FreeKerbals(
            KerbalRoster roster, KerbalsModule kerbals, VesselCrewManifest manifest, VesselCrewManifest previous)
        {
            var free = new List<string>();
            foreach (ProtoCrewMember pcm in roster.Kerbals(
                ProtoCrewMember.KerbalType.Crew, ProtoCrewMember.RosterStatus.Available))
            {
                if (pcm != null && !pcm.inactive && !manifest.Contains(pcm)
                    && (previous == null || !previous.Contains(pcm))
                    && (kerbals == null || !kerbals.ShouldFilterFromCrewDialog(pcm.name)))
                    free.Add(pcm.name);
            }
            return free;
        }

        /// <summary>Gives the seats reserved crew members had to leave to the next free kerbals.
        /// Returns how many were filled.</summary>
        private static int FillClearedSeats(List<KeyValuePair<PartCrewManifest, int>> clearedSeats,
            VesselCrewManifest crewManifest, KerbalRoster roster, KerbalsModule kerbals)
        {
            if (clearedSeats.Count == 0) return 0;
            List<string> free = FreeKerbals(roster, kerbals, crewManifest, null);

            int filled = 0;
            foreach (KeyValuePair<PartCrewManifest, int> seat in clearedSeats)
            {
                string next = PickNextFree(free, name => roster[name].trait == KerbalRoster.pilotTrait,
                    !crewManifest.GetAllCrew(false, roster).Exists(c => c.trait == KerbalRoster.pilotTrait),
                    ReFlyClosingCrew.Closes);
                if (next == null) break;
                free.Remove(next);
                seat.Key.AddCrewToSeat(roster[next], seat.Value);
                filled++;
                ParsekLog.Verbose(Tag,
                    $"Seated the next free kerbal '{next}' in part " +
                    $"'{seat.Key.PartInfo?.title ?? "unknown"}' seat {seat.Value}");
            }
            return filled;
        }

        static MethodBase TargetMethod()
        {
            var method = AccessTools.Method(
                typeof(BaseCrewAssignmentDialog),
                nameof(BaseCrewAssignmentDialog.RefreshCrewLists),
                new[]
                {
                    typeof(VesselCrewManifest),
                    typeof(bool),
                    typeof(bool),
                    typeof(Func<PartCrewManifest, bool>)
                });

            if (method == null)
                ParsekLog.Warn(Tag,
                    "BaseCrewAssignmentDialog.RefreshCrewLists not found " +
                    "— crew auto-assign filtering will not apply. " +
                    "Harmony will skip this patch (caught by ParsekHarmony try/catch).");

            return method;
        }

        /// <summary>
        /// Prefix that walks the incoming VesselCrewManifest and replaces any
        /// reserved kerbals with their stand-ins before the UI lists are built.
        /// Thin wrapper around <see cref="ApplyCrewAssignmentSwaps"/> so the
        /// body is exercisable from in-game tests without Harmony.
        /// </summary>
        static void Prefix(VesselCrewManifest crewManifest)
        {
            if (ParsekGameModeGate.CheckInert("CrewAutoAssignPatch.Prefix")) return; // S9 game-mode gate
            // The dialog answers against the LIVE clock when it opens: if game time has
            // reached a Recovered flight's end since the last walk, re-walk first so the
            // returning owner is offered (and not swapped out) and his stand-in's
            // displacement is applied. A no-op compare otherwise. RefreshCrewLists runs
            // before CreateAvailList, so the available-list decoration sees the fresh walk too.
            try
            {
                LedgerOrchestrator.RecalculateIfKerbalReservationReleaseDue(
                    Planetarium.GetUniversalTime(), "crew-dialog");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    $"crew dialog reservation release check failed: {ex.GetType().Name}: {ex.Message}");
            }
            // The rows built after this read the same answer.
            ReFlyClosingCrew.Refresh(CommittedFutureIndexCache.CurrentUT(), "crew-dialog");
            ApplyCrewAssignmentSwaps(crewManifest);
        }

        /// <summary>
        /// Core swap logic extracted from <c>Prefix</c>. Walks each part manifest
        /// in <paramref name="crewManifest"/>, and for every occupied seat holding
        /// a reserved kerbal, swaps the seat for the registered stand-in (or
        /// clears it if no stand-in is available / already seated elsewhere).
        /// Pulls its own state (kerbals module, replacements, roster) so callers
        /// don't have to thread four arguments through the Harmony prefix.
        /// </summary>
        internal static void ApplyCrewAssignmentSwaps(VesselCrewManifest crewManifest)
        {
            if (crewManifest == null) return;

            var kerbals = LedgerOrchestrator.Kerbals;
            if (kerbals == null) return;

            // No early return on an empty replacement map: a reserved kerbal with no
            // stand-in must still leave his seat (DecideSlotAction answers Clear), or a
            // saved craft that names him launches him.
            var replacements = CrewReservationManager.CrewReplacements;

            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null) return;

            int swapCount = 0;
            int clearCount = 0;
            var clearedSeats = new List<KeyValuePair<PartCrewManifest, int>>();

            foreach (PartCrewManifest pcm in crewManifest.PartManifests)
            {
                // Defensive null guard (review finding): KSP initializes partCrew
                // for every part that can host crew, but a custom part with zero
                // crew capacity or a malformed manifest could theoretically leave
                // it null. Skip rather than NRE.
                if (pcm == null || pcm.partCrew == null) continue;

                for (int i = 0; i < pcm.partCrew.Length; i++)
                {
                    string crewName = pcm.partCrew[i];
                    var action = DecideSlotAction(crewName, kerbals, replacements,
                        out string standInName);
                    int clearedBefore = clearCount;

                    switch (action)
                    {
                        case SlotAction.Swap:
                        {
                            ProtoCrewMember standIn = roster[standInName];

                            // Missing-rescue convention (mirrors
                            // PlaceOrphanedReplacements /
                            // RescueReservedMissingCrewInSnapshot): a Missing
                            // stand-in is alive but orphaned from a removed
                            // vessel — rescue to Available so the swap can
                            // place them, matching the pre-guard behavior where
                            // the blind manifest write let KSP restore them.
                            if (standIn != null && standIn.rosterStatus
                                == ProtoCrewMember.RosterStatus.Missing)
                            {
                                using (SuppressionGuard.Crew())
                                    standIn.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                                ParsekLog.Info(Tag,
                                    $"Rescued Missing stand-in '{standInName}' → Available " +
                                    "for crew manifest swap");
                            }

                            var placement = DecideStandInPlacement(
                                standIn != null,
                                standIn?.rosterStatus ?? ProtoCrewMember.RosterStatus.Missing,
                                standIn != null && crewManifest.Contains(standIn));
                            if (placement == StandInPlacement.Place)
                            {
                                pcm.RemoveCrewFromSeat(i);
                                pcm.AddCrewToSeat(standIn, i);
                                swapCount++;

                                ParsekLog.Verbose(Tag,
                                    $"Swapped reserved '{crewName}' -> stand-in '{standInName}' " +
                                    $"in part '{pcm.PartInfo?.title ?? "unknown"}' seat {i}");
                            }
                            else
                            {
                                // Stand-in not in roster, already in this manifest,
                                // or not Available — an Assigned stand-in is aboard
                                // a live vessel and seating them again would
                                // duplicate the kerbal across vessels.
                                pcm.RemoveCrewFromSeat(i);
                                clearCount++;

                                ParsekLog.Verbose(Tag,
                                    $"Cleared reserved '{crewName}' from part " +
                                    $"'{pcm.PartInfo?.title ?? "unknown"}' seat {i} " +
                                    $"(stand-in '{standInName}' unavailable: {placement}, " +
                                    $"status={(standIn != null ? standIn.rosterStatus.ToString() : "not-in-roster")})");
                            }
                            break;
                        }
                        case SlotAction.Clear:
                        {
                            pcm.RemoveCrewFromSeat(i);
                            clearCount++;

                            ParsekLog.Verbose(Tag,
                                $"Cleared reserved '{crewName}' from part " +
                                $"'{pcm.PartInfo?.title ?? "unknown"}' seat {i} " +
                                "(no stand-in registered)");
                            break;
                        }
                    }
                    // A tourist's place is not a crew member's to take.
                    if (clearCount > clearedBefore
                        && roster[crewName]?.type != ProtoCrewMember.KerbalType.Tourist)
                        clearedSeats.Add(new KeyValuePair<PartCrewManifest, int>(pcm, i));
                }
            }

            int filledCount = FillClearedSeats(clearedSeats, crewManifest, roster, kerbals);
            if (swapCount > 0 || clearCount > 0)
            {
                ParsekLog.Info(Tag,
                    $"Crew manifest adjusted: {swapCount} reserved crew replaced with stand-ins, " +
                    $"{clearCount} seats cleared, {filledCount} of them given to the next free kerbal");
            }
        }
    }
}
