using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // How a stand-in's part in an owner's chain ends (design 9.4): who flew, read from the seat
    // record; the reached dismissal that takes him out of the chain and off the roster for good;
    // and what a retired stand-in still owes the timeline.
    internal partial class KerbalsModule : IResourceModule
    {
        /// <summary>Recording id -> the stand-ins its seat record names. The recorder writes the
        /// owner's name in a stand-in's seat, so only this record says he flew it.</summary>
        private readonly Dictionary<string, List<string>> seatedStandInsByRecording =
            new Dictionary<string, List<string>>(StringComparer.Ordinal);

        /// <summary>Stand-in -> the latest EndUT of the effective flights he is recorded in.</summary>
        private readonly Dictionary<string, double> seatedFlightEndUT =
            new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>Kerbal -> his latest reached roster row (walk order): a dismissal, or a row
        /// that put a kerbal of that name on the roster.</summary>
        private readonly Dictionary<string, GameAction> latestReachedRosterRow =
            new Dictionary<string, GameAction>(StringComparer.Ordinal);

        /// <summary>Chain names that stand in for nobody any more (<see cref="LeavesChain"/>).</summary>
        private readonly HashSet<string> leftChain = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Stand-in -> the effective flights of his that ended with crew aboard (or
        /// unknown).</summary>
        private readonly Dictionary<string, List<string>> flightsLeftAboardBySeatedStandIn =
            new Dictionary<string, List<string>>(StringComparer.Ordinal);

        private void ClearStandInExitState()
        {
            flightsLeftAboardBySeatedStandIn.Clear();
            seatedStandInsByRecording.Clear();
            seatedFlightEndUT.Clear();
            latestReachedRosterRow.Clear();
            leftChain.Clear();
        }

        /// <summary>
        /// The stand-ins the seat records of a recording's two snapshots name, without repeats,
        /// or null when there are none. Both are read: either can be missing, and a stand-in
        /// seated in flight is only in the end snapshot. Pure.
        /// </summary>
        internal static List<string> ReadSeatedStandIns(ConfigNode ghostSnapshot, ConfigNode vesselSnapshot)
        {
            List<string> names = null;
            AddSeatedStandIns(ghostSnapshot, ref names);
            if (!ReferenceEquals(ghostSnapshot, vesselSnapshot))
                AddSeatedStandIns(vesselSnapshot, ref names);
            return names;
        }

        private static void AddSeatedStandIns(ConfigNode snapshot, ref List<string> names)
        {
            string[] seats = snapshot?.GetNode(SeatedStandInNodeName)?.GetValues(SeatedStandInValueName);
            if (seats == null) return;
            for (int i = 0; i < seats.Length; i++)
            {
                int bar = seats[i] == null ? -1 : seats[i].IndexOf('|');
                if (bar <= 0 || bar >= seats[i].Length - 1) continue;
                string standIn = seats[i].Substring(bar + 1);
                if (names == null) names = new List<string>();
                if (!names.Contains(standIn)) names.Add(standIn);
            }
        }

        /// <summary>Counts the stand-ins of one effective flight as having flown it.
        /// Called per crew row: a flight one of whose rows ends aboard left its ship behind.</summary>
        private void NoteSeatedStandIns(string recordingId, double endUT, KerbalEndState endState)
        {
            List<string> seated;
            if (!seatedStandInsByRecording.TryGetValue(recordingId, out seated)) return;
            for (int i = 0; i < seated.Count; i++)
            {
                allRecordingCrew.Add(seated[i]);
                double known;
                if (!seatedFlightEndUT.TryGetValue(seated[i], out known) || endUT > known)
                    seatedFlightEndUT[seated[i]] = endUT;
                if (endState != KerbalEndState.Aboard && endState != KerbalEndState.Unknown) continue;
                List<string> flights;
                if (!flightsLeftAboardBySeatedStandIn.TryGetValue(seated[i], out flights))
                    flightsLeftAboardBySeatedStandIn[seated[i]] = flights = new List<string>();
                if (!flights.Contains(recordingId)) flights.Add(recordingId);
            }
        }

        /// <summary>
        /// Keeps the latest roster row the ledger's now has reached for its kerbal. Rows arrive
        /// in ledger order, so <see cref="RecalculationEngine.CompareWalkOrder"/> decides, as in
        /// the pass that makes reached dismissals.
        /// </summary>
        private void NoteReachedRosterRow(GameAction action)
        {
            if (string.IsNullOrEmpty(action.KerbalName)) return;
            double nowUT = LedgerHeldWindow.ResolveLedgerNowUT(walkClockUT);
            if (action.UT > nowUT) return;
            if (!string.IsNullOrEmpty(action.RecordingId) && !recordingMeta.ContainsKey(action.RecordingId)) return;
            GameAction held;
            if (!latestReachedRosterRow.TryGetValue(action.KerbalName, out held)
                || RecalculationEngine.CompareWalkOrder(action, held) > 0)
                latestReachedRosterRow[action.KerbalName] = action;
        }

        /// <summary>
        /// The chain-exit rule (design 9.4). A dismissed stand-in is gone, but not while a
        /// committed flight still has him aboard: a rewind can put a flight across the
        /// dismissal's date, and he leaves when it is over and the ship it left him in has
        /// appeared or never will. A hire or rescue of the name is a new kerbal stock gave a gone
        /// stand-in's name to, whom no chain rule may touch. Pure.
        /// </summary>
        internal static bool LeavesChain(GameActionType? latestReachedRow, bool reservedNow, bool flightAhead)
        {
            return latestReachedRow == GameActionType.KerbalHire
                || latestReachedRow == GameActionType.KerbalRescue
                || (latestReachedRow == GameActionType.KerbalDismissal && !reservedNow && !flightAhead);
        }

        /// <summary>Decides every chain member's exit. Runs before any chain is walked.</summary>
        private void ResolveChainExits()
        {
            foreach (var slot in slots.Values)
            {
                for (int i = 0; i < slot.Chain.Count; i++)
                {
                    string name = slot.Chain[i];
                    GameAction row;
                    if (string.IsNullOrEmpty(name) || !latestReachedRosterRow.TryGetValue(name, out row)) continue;
                    bool leaves = LeavesChain(row.Type, IsReservedNow(name),
                        HasSeatedFlightAhead(name) || HasShipStillToAppear(name));
                    if (leaves) leftChain.Add(name);
                    ParsekLog.Verbose(Tag,
                        $"Stand-in exit: '{name}' of slot '{slot.OwnerName}' depth={i.ToString(CultureInfo.InvariantCulture)} " +
                        $"left={leaves} (row={row.Type} rowUT={FormatClockUT(row.UT)} walkClockUT={FormatClockUT(walkClockUT)})");
                }
            }
        }

        /// <summary>True while a flight he is recorded in ends after the walk's clock. An unknown
        /// clock answers false: he may be gone already, and must not be made again.</summary>
        private bool HasSeatedFlightAhead(string kerbalName)
        {
            double endUT;
            return seatedFlightEndUT.TryGetValue(kerbalName, out endUT) && walkClockUT < endUT;
        }

        /// <summary>
        /// True while a ship one of his flights left him aboard has still to appear: the
        /// recalculation that crosses the flight's end runs before the spawn, and a ship in orbit
        /// waits for the next flight. An unknown clock answers false, as above.
        /// </summary>
        private bool HasShipStillToAppear(string kerbalName)
        {
            List<string> flights;
            if (!flightsLeftAboardBySeatedStandIn.TryGetValue(kerbalName, out flights)) return false;
            Recording rec = VesselSpawner.FindFlightWhoseShipIsStillDue(flights, walkClockUT);
            if (rec == null) return false;
            ParsekLog.VerboseRateLimited(Tag, "ship-due|" + kerbalName,
                $"Stand-in '{kerbalName}' stays: the ship of recording '{rec.RecordingId}' " +
                $"(\"{rec.VesselName}\") he was left aboard has still to appear");
            return true;
        }

        /// <summary>True for a chain name that stands in for nobody at this walk's clock
        /// (<see cref="LeavesChain"/>). Every chain walk passes him by.</summary>
        internal bool HasLeftChain(string kerbalName)
        {
            return !string.IsNullOrEmpty(kerbalName) && leftChain.Contains(kerbalName);
        }

        /// <summary>
        /// Whether a reached dismissal must leave him where he is for now: he is still a
        /// stand-in (<see cref="LeavesChain"/>), or he is aboard a ship, whose seat would lose its
        /// kerbal. His roster status does not say the second after a rewind.
        /// </summary>
        internal bool MustDismissalWait(string kerbalName, Func<string, bool> isAboardAnyVessel)
        {
            return !HasLeftChain(kerbalName) || isAboardAnyVessel(kerbalName);
        }

        /// <summary>
        /// Whether the roster entry carrying a dismissed stand-in's name is that stand-in, there
        /// to be removed. Stock gives every applicant it draws the date he gives up waiting
        /// (<c>KerbalRoster.AddApplicant</c> sets <c>UTaR</c>) and keeps it when he is hired; a
        /// stand-in is made as crew and has none. An applicant without one is the stand-in too: a
        /// save made inside stock's dismissal call holds him so. Pure.
        /// </summary>
        internal static bool IsTheDismissedStandIn(
            ProtoCrewMember.KerbalType type, ProtoCrewMember.RosterStatus status, double giveUpUT)
        {
            return giveUpUT <= 0
                && (type == ProtoCrewMember.KerbalType.Applicant
                    || (type == ProtoCrewMember.KerbalType.Crew && status == ProtoCrewMember.RosterStatus.Available));
        }

        /// <summary>
        /// Takes the stand-ins off the roster whose dismissal the clock has reached, and their
        /// names off <paramref name="dismissedNames"/>. Every other name is left to the pass that
        /// makes ordinary dismissals (<see cref="ApplyReachedCommittedDismissals"/>).
        /// </summary>
        internal void RemoveDismissedStandIns(KerbalRoster roster, List<string> dismissedNames)
        {
            HashSet<string> aboard = null;
            for (int i = dismissedNames.Count - 1; i >= 0 && roster != null; i--)
            {
                string name = dismissedNames[i];
                ProtoCrewMember pcm = IsInAnyChain(name) ? roster[name] : null;
                if (pcm == null) continue;
                if (MustDismissalWait(name, n => (aboard ?? (aboard = KspStatePatcher.ReadCrewAboardAnyVessel())).Contains(n)))
                {
                    ParsekLog.VerboseRateLimited(Tag, "dismissal-waits|" + name,
                        $"Committed dismissal reached but '{name}' still stands in or is aboard a ship; he leaves after it");
                    dismissedNames.RemoveAt(i);
                }
                else if (IsTheDismissedStandIn(pcm.type, pcm.rosterStatus, pcm.UTaR))
                {
                    RemoveForGood(roster, pcm);
                    dismissedNames.RemoveAt(i);
                }
            }
        }

        /// <summary>The player's own dismissal, right after stock made him an applicant: removed
        /// when he is a retired stand-in (the only chain member stock may dismiss).</summary>
        internal void RemoveIfDismissedStandIn(KerbalRoster roster, ProtoCrewMember dismissed)
        {
            if (roster != null && dismissed != null && dismissed.type == ProtoCrewMember.KerbalType.Applicant
                && retiredKerbals.Contains(dismissed.name) && roster[dismissed.name] == dismissed)
                RemoveForGood(roster, dismissed);
        }

        private static void RemoveForGood(KerbalRoster roster, ProtoCrewMember pcm)
        {
            using (SuppressionGuard.Crew())
                roster.Remove(pcm);
            ParsekLog.Info(Tag, $"Dismissed stand-in '{pcm.name}' removed from the roster for good (was {pcm.type})");
        }

        /// <summary>Whether a slot's chain lists the name, left it or not.</summary>
        private bool IsInAnyChain(string kerbalName)
        {
            foreach (var slot in slots.Values)
                if (slot?.Chain != null && slot.Chain.Contains(kerbalName)) return true;
            return false;
        }

        /// <summary>
        /// Whether a retired stand-in's part is over, so the player may dismiss him: no committed
        /// flight he is recorded in still lies ahead, no ship he was left aboard has still to
        /// appear, and he is aboard none. A flight filed under his own name holds him
        /// (<see cref="IsReservedNow"/>), and a held kerbal is not retired.
        /// </summary>
        private bool IsRetiredAndDone(string kerbalName)
        {
            return retiredKerbals.Contains(kerbalName) && !HasSeatedFlightAhead(kerbalName)
                && !HasShipStillToAppear(kerbalName)
                && !KspStatePatcher.ReadCrewAboardAnyVessel().Contains(kerbalName);
        }

        /// <summary>The slots without the chain members who left, for the Kerbals window and the crew count.</summary>
        internal IReadOnlyDictionary<string, KerbalSlot> SlotsWithoutLeavers()
        {
            if (leftChain.Count == 0) return slots;
            var shown = new Dictionary<string, KerbalSlot>(slots.Count, StringComparer.Ordinal);
            foreach (var kvp in slots)
            {
                shown[kvp.Key] = new KerbalSlot
                {
                    OwnerName = kvp.Value.OwnerName,
                    OwnerTrait = kvp.Value.OwnerTrait,
                    OwnerPermanentlyGone = kvp.Value.OwnerPermanentlyGone,
                    Chain = kvp.Value.Chain.FindAll(name => !HasLeftChain(name))
                };
            }
            return shown;
        }
    }
}
