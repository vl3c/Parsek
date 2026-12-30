using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The kerbals whose next flight closes a Re-Fly for good (owner ruling 2026-12-29, rule 10 of
    /// design section 1.8, <c>docs/parsek-rewind-to-separation-design.md</c>): the forward side of
    /// <see cref="SlotInteractionSeal.TryFindCrewClaim"/>, which closes it once that flight is saved.
    /// The crew dialog's row reads it to say so before the kerbal is seated, and every place where
    /// Parsek picks a kerbal by itself reads it to pick somebody else first.
    /// <para>
    /// Worked out when a crew list is built or a crew is picked (<see cref="Refresh"/>), never per
    /// frame: an open slot reads merge states and endings no version number covers.
    /// </para>
    /// </summary>
    internal static class ReFlyClosingCrew
    {
        private const string Tag = "UnfinishedFlights";

        /// <summary>What a kerbal's next flight closes.</summary>
        internal struct Closing
        {
            /// <summary>The ship of the latest separation he can still be re-flown from.</summary>
            public string VesselName;
            /// <summary>The time of that separation.</summary>
            public double SeparationUT;
            /// <summary>How many flights can still be re-flown with him aboard.</summary>
            public int Flights;
        }

        private static readonly Dictionary<string, Closing> none = new Dictionary<string, Closing>();
        private static Dictionary<string, Closing> current = none;
        private static object currentScenario;

        /// <summary>
        /// Works the answer out anew for <paramref name="nowUT"/>. A rewind point that is still ahead
        /// after a plain rewind is left out: a flight that starts before it closes nothing.
        /// </summary>
        internal static void Refresh(double nowUT, string context)
        {
            currentScenario = EffectiveState.CurrentScenarioIdentity();
            current = none;
            int checkedSlots = 0, open = 0;
            try
            {
                current = Compute(nowUT, out checkedSlots, out open);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "closing-crew-failed",
                    $"Re-Fly crew note: {ex.GetType().Name}: {ex.Message} - no kerbal is marked " +
                    $"({context ?? "<none>"}); the seal still applies");
            }
            var ic = CultureInfo.InvariantCulture;
            string names = string.Join(", ", SortedNames(current));
            ParsekLog.VerboseOnChange(Tag, "closing-crew", names + "|" + open.ToString(ic),
                () => $"Re-Fly crew note: slots={checkedSlots.ToString(ic)} open={open.ToString(ic)} " +
                    $"kerbals whose next flight closes a Re-Fly=[{names}] context={context ?? "<none>"}");
        }

        /// <summary>What a new flight of <paramref name="kerbalName"/> closes, as of the last
        /// <see cref="Refresh"/> in this save.</summary>
        internal static bool TryGet(string kerbalName, out Closing closing)
        {
            closing = default(Closing);
            return !string.IsNullOrEmpty(kerbalName)
                && ReferenceEquals(currentScenario, EffectiveState.CurrentScenarioIdentity())
                && current.TryGetValue(kerbalName, out closing);
        }

        /// <summary><see cref="TryGet"/>, yes or no.</summary>
        internal static bool Closes(string kerbalName) => TryGet(kerbalName, out _);

        internal static void ResetForTesting()
        {
            current = none;
            currentScenario = null;
        }

        private static Dictionary<string, Closing> Compute(double nowUT, out int checkedSlots, out int open)
        {
            checkedSlots = 0;
            open = 0;
            var result = new Dictionary<string, Closing>(StringComparer.Ordinal);
            IReadOnlyList<RecordingSupersedeRelation> supersedes = EffectiveState.CurrentSupersedesOrEmpty();
            var claims = new EffectiveState.RewindSlotClaims();
            foreach (RewindPoint rp in EffectiveState.CurrentRewindPointsOrEmpty())
            {
                if (rp?.ChildSlots == null || !(rp.UT <= nowUT)) continue;
                foreach (ChildSlot slot in rp.ChildSlots)
                {
                    if (slot == null || !slot.Controllable) continue;
                    checkedSlots++;
                    HashSet<string> crew = SlotInteractionSeal.ReadCurrentSlotCrew(rp, slot);
                    if (crew.Count == 0 || !CanStillBeReFlown(rp, slot, supersedes, claims)) continue;
                    open++;
                    string vessel = EffectiveState.FindCommittedRecordingByIdRaw(
                        slot.OriginChildRecordingId)?.VesselName;
                    foreach (string kerbal in crew)
                    {
                        Closing closing;
                        bool known = result.TryGetValue(kerbal, out closing);
                        if (!known || rp.UT > closing.SeparationUT)
                        {
                            closing.VesselName = vessel;
                            closing.SeparationUT = rp.UT;
                        }
                        closing.Flights++;
                        result[kerbal] = closing;
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// Whether a row offers Fly for this very slot: an Unfinished Flight, or a safely ended ship
        /// that can be flown again. The row is the slot's origin recording, or its tip once a Re-Fly
        /// replaced that. A slot whose rewind save is damaged, gone, or from before a reinstall is not
        /// offered to fly.
        /// </summary>
        private static bool CanStillBeReFlown(
            RewindPoint rp, ChildSlot slot, IReadOnlyList<RecordingSupersedeRelation> supersedes,
            EffectiveState.RewindSlotClaims claims)
        {
            if (rp.Corrupted
                || RewindLauncher.IsBeforeLatestReinstall(rp.UT, "crew note rp=" + (rp.RewindPointId ?? "(none)"))
                || string.IsNullOrEmpty(RewindInvoker.ResolveStoredQuicksavePath(rp)))
                return false;
            string tipId = slot.EffectiveRecordingId(supersedes);
            return RowOffers(EffectiveState.FindCommittedRecordingByIdRaw(slot.OriginChildRecordingId), rp, slot, claims)
                || (!string.Equals(tipId, slot.OriginChildRecordingId, StringComparison.Ordinal)
                    && RowOffers(EffectiveState.FindCommittedRecordingByIdRaw(tipId), rp, slot, claims));
        }

        private static bool RowOffers(
            Recording row, RewindPoint rp, ChildSlot slot, EffectiveState.RewindSlotClaims claims)
        {
            if (row == null) return false;
            RewindPoint offered;
            int index;
            if (!EffectiveState.TryResolveUnfinishedFlight(row, out offered, out index, claims)
                && !UnfinishedFlightClassifier.TryResolveStashableRewindPointForRecording(
                    row, out offered, out index, out _, claims))
                return false;
            return ReferenceEquals(offered, rp) && index >= 0 && index < rp.ChildSlots.Count
                && ReferenceEquals(rp.ChildSlots[index], slot);
        }

        private static List<string> SortedNames(Dictionary<string, Closing> closings)
        {
            var names = new List<string>(closings.Keys);
            names.Sort(StringComparer.Ordinal);
            return names;
        }
    }
}
