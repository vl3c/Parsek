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

        /// <summary>Recording id -> its seats (<see cref="ReadCrewSeats"/>), for the recordings that
        /// say who sat in one.</summary>
        private readonly Dictionary<string, List<CrewSeat>> recordedSeats =
            new Dictionary<string, List<CrewSeat>>(StringComparer.Ordinal);

        /// <summary>Recording id -> the kerbals this walk's crew rows name for it, null when no
        /// recording says who sat in a seat.</summary>
        private Dictionary<string, HashSet<string>> kerbalsNamedByRows;

        /// <summary>Stand-in -> the latest EndUT of the effective flights he is recorded in.</summary>
        private readonly Dictionary<string, double> seatedFlightEndUT =
            new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>Kerbal -> his latest reached roster row (walk order): a dismissal, or a row
        /// that put a kerbal of that name on the roster.</summary>
        private readonly Dictionary<string, GameAction> latestReachedRosterRow =
            new Dictionary<string, GameAction>(StringComparer.Ordinal);

        /// <summary>Kerbal -> his earliest roster row still ahead of the ledger's now.</summary>
        private readonly Dictionary<string, GameAction> nextRosterRow =
            new Dictionary<string, GameAction>(StringComparer.Ordinal);

        /// <summary>Kerbal the timeline hires or rescues again later -> the latest end of the holds
        /// of the flights he began before that (<see cref="IsHeldBeforeHeJoinsAgain"/>).</summary>
        private readonly Dictionary<string, double> heldUntilBeforeHeJoinsAgain =
            new Dictionary<string, double>(StringComparer.Ordinal);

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
            recordedSeats.Clear();
            kerbalsNamedByRows = null;
            seatedFlightEndUT.Clear();
            latestReachedRosterRow.Clear();
            nextRosterRow.Clear();
            heldUntilBeforeHeJoinsAgain.Clear();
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
            foreach (KeyValuePair<string, string> seat in StandInSeatRecord.Read(snapshot))
            {
                if (names == null) names = new List<string>();
                if (!names.Contains(seat.Value)) names.Add(seat.Value);
            }
        }

        /// <summary>Keeps who sat in the seats of one recording: the seats themselves, and the
        /// stand-ins among them (an EVA of one names him, not his seat).</summary>
        private void NoteRecordedSeats(Recording rec, List<string> rawCrew)
        {
            if (!HasRecordedSeats(rec)) return;
            List<CrewSeat> seats = ReadCrewSeats(rec, rawCrew);
            recordedSeats[rec.RecordingId] = seats;
            List<string> standIns = ReadSeatedStandIns(rec.GhostVisualSnapshot, rec.VesselSnapshot);
            foreach (CrewSeat seat in seats)
            {
                if (seat.Flier == seat.Owner || !seat.Recorded) continue;
                if (standIns == null) standIns = new List<string>();
                if (!standIns.Contains(seat.Flier)) standIns.Add(seat.Flier);
            }
            if (standIns != null)
                seatedStandInsByRecording[rec.RecordingId] = standIns;
        }

        private List<CrewSeat> RecordedSeatsOf(string recordingId)
        {
            List<CrewSeat> seats;
            recordedSeats.TryGetValue(recordingId, out seats);
            return seats;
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

        /// <summary>Notes the roster rows of the whole walk before any flight is judged: a flight
        /// of a stand-in who is gone holds nobody of his name.</summary>
        private void NoteRosterRows(IReadOnlyList<GameAction> actions)
        {
            string joined;
            for (int i = 0; actions != null && i < actions.Count; i++)
                if (actions[i] != null && (actions[i].Type == GameActionType.KerbalDismissal
                        || TryGetRosterCreatedKerbalName(actions[i], out joined)))
                    NoteRosterRow(actions[i]);
        }

        /// <summary>
        /// Keeps the latest roster row the ledger's now has reached for its kerbal
        /// (<see cref="RecalculationEngine.CompareWalkOrder"/>, as in the pass that makes reached
        /// dismissals), and the earliest one still ahead of it.
        /// </summary>
        private void NoteRosterRow(GameAction action)
        {
            if (string.IsNullOrEmpty(action.KerbalName)) return;
            double nowUT = LedgerHeldWindow.ResolveLedgerNowUT(walkClockUT);
            if (!string.IsNullOrEmpty(action.RecordingId) && !recordingMeta.ContainsKey(action.RecordingId)) return;
            GameAction held;
            if (action.UT > nowUT)
            {
                if (!nextRosterRow.TryGetValue(action.KerbalName, out held)
                    || RecalculationEngine.CompareWalkOrder(action, held) < 0)
                    nextRosterRow[action.KerbalName] = action;
                return;
            }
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

        /// <summary>
        /// Whether the kerbal is not on the crew yet: the next roster row of his name is the hire
        /// that brings him. One who is on the crew now has a dismissal, or nothing, ahead of him.
        /// An unknown clock answers false.
        /// </summary>
        private bool IsHireStillAhead(string kerbalName, out double hireUT)
        {
            GameAction next;
            bool ahead = nextRosterRow.TryGetValue(kerbalName, out next) && next.Type == GameActionType.KerbalHire;
            hireUT = ahead ? next.UT : double.NaN;
            return ahead;
        }

        /// <summary>
        /// Whether a flight belongs to a stand-in who is gone while another kerbal carries his name:
        /// it ended before the hire or rescue that brought the new one. It holds nobody. A death
        /// stays with the name.
        /// </summary>
        private bool IsFlightOfAGoneStandIn(string kerbalName, RecordingMeta flight, string recordingId,
            KerbalEndState endState)
        {
            GameAction row;
            if (endState == KerbalEndState.Dead || !latestReachedRosterRow.TryGetValue(kerbalName, out row)
                || (row.Type != GameActionType.KerbalHire && row.Type != GameActionType.KerbalRescue)
                || !(flight.EndUT <= row.UT) || !IsInAnyChain(kerbalName)) return false;
            ParsekLog.Verbose(Tag,
                $"Stand-in hold skipped: '{kerbalName}' flew recording '{recordingId}' (endUT={FormatClockUT(flight.EndUT)}) " +
                $"before another kerbal of that name joined ({row.Type} rowUT={FormatClockUT(row.UT)})");
            return true;
        }

        /// <summary>
        /// Decides every chain member's exit. Runs before any chain is walked. Only his own death
        /// counts as a hold here: a flight still under way and a ship still to appear are asked
        /// for by themselves, and the ship of an open-ended hold may never appear. One dismissed
        /// for good is held for nothing.
        /// </summary>
        private void ResolveChainExits()
        {
            foreach (var slot in slots.Values)
            {
                for (int i = 0; i < slot.Chain.Count; i++)
                {
                    string name = slot.Chain[i];
                    GameAction row;
                    if (string.IsNullOrEmpty(name) || !latestReachedRosterRow.TryGetValue(name, out row)) continue;
                    KerbalReservation held;
                    reservations.TryGetValue(name, out held);
                    bool leaves = LeavesChain(row.Type, IsLossHoldAt(held, walkClockUT),
                        HasSeatedFlightAhead(name) || HasShipStillToAppear(name));
                    if (leaves) leftChain.Add(name);
                    if (leaves && held != null && row.Type == GameActionType.KerbalDismissal)
                    {
                        reservations.Remove(name);
                        ParsekLog.Verbose(Tag,
                            $"Stand-in hold skipped: '{name}' left the chain of '{slot.OwnerName}' " +
                            $"(endUT={FormatClockUT(held.ReservedUntilUT)} rowUT={FormatClockUT(row.UT)})");
                    }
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

        /// <summary>Whether the timeline puts a kerbal of this name on the crew again later: his
        /// next roster row is a hire or a rescue.</summary>
        private bool JoinsAgainLater(string kerbalName, out double joinUT)
        {
            GameAction next;
            bool joins = nextRosterRow.TryGetValue(kerbalName, out next)
                && (next.Type == GameActionType.KerbalHire || next.Type == GameActionType.KerbalRescue);
            joinUT = joins ? next.UT : double.NaN;
            return joins;
        }

        /// <summary>Notes a hold of a flight begun before the kerbal joins the crew again.</summary>
        private void NoteHoldBeforeHeJoinsAgain(string kerbalName, double flightStartUT, double holdEndUT)
        {
            double joinUT, known;
            if (!JoinsAgainLater(kerbalName, out joinUT) || !(flightStartUT < joinUT)) return;
            if (!heldUntilBeforeHeJoinsAgain.TryGetValue(kerbalName, out known) || holdEndUT > known)
                heldUntilBeforeHeJoinsAgain[kerbalName] = holdEndUT;
        }

        /// <summary>
        /// Whether a flight, or his loss in one, still holds the kerbal a reached dismissal names.
        /// A flight he begins after the timeline hires him again does not count: the hold a walk
        /// reports runs to the end of his last flight (<see cref="IsReservedNow"/>).
        /// </summary>
        private bool IsHeldBeforeHeJoinsAgain(string kerbalName)
        {
            double joinUT, untilUT;
            if (!IsReservedNow(kerbalName)) return false;
            if (!JoinsAgainLater(kerbalName, out joinUT)) return true;
            return heldUntilBeforeHeJoinsAgain.TryGetValue(kerbalName, out untilUT) && !(walkClockUT >= untilUT);
        }

        /// <summary>
        /// Whether a reached dismissal must leave him where he is for now (design 9.12.1, owner
        /// ruling 2026-12-29: one inside a flight takes effect when he is home): he is still a
        /// stand-in (<see cref="LeavesChain"/>), a flight still holds him, or he is aboard a ship,
        /// whose seat would lose its kerbal. His roster status does not say the last after a rewind.
        /// </summary>
        internal bool MustDismissalWait(string kerbalName, Func<string, bool> isAboardAnyVessel)
        {
            return (IsInAnyChain(kerbalName) ? !HasLeftChain(kerbalName) : IsHeldBeforeHeJoinsAgain(kerbalName))
                || isAboardAnyVessel(kerbalName);
        }

        /// <summary>One dismissal on the timeline (<see cref="FindDismissal"/>).</summary>
        internal struct TimelineDismissal
        {
            public double UT;
            /// <summary>The clock has reached it. He may still be on the crew: it can wait
            /// (<see cref="MustDismissalWait"/>).</summary>
            public bool Reached;
        }

        /// <summary>
        /// The dismissal the timeline has for this kerbal, or null: the one ahead of the walk's
        /// clock when it is the next thing that happens to him, else his latest roster row when
        /// that is a dismissal.
        /// </summary>
        internal TimelineDismissal? FindDismissal(string kerbalName)
        {
            GameAction row;
            if (string.IsNullOrEmpty(kerbalName)) return null;
            if (nextRosterRow.TryGetValue(kerbalName, out row) && row.Type == GameActionType.KerbalDismissal)
                return new TimelineDismissal { UT = row.UT };
            if (latestReachedRosterRow.TryGetValue(kerbalName, out row) && row.Type == GameActionType.KerbalDismissal)
                return new TimelineDismissal { UT = row.UT, Reached = true };
            return null;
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
        /// Takes the kerbals whose reached dismissal must wait (<see cref="MustDismissalWait"/>) off
        /// <paramref name="dismissedNames"/>, and the stand-ins whose dismissal need not wait off
        /// the roster and the list. Every other name is left to the pass that makes ordinary
        /// dismissals (<see cref="ApplyReachedCommittedDismissals"/>). The next pass names a
        /// kerbal who waits again, and the end of his hold brings one.
        /// </summary>
        internal void RemoveDismissedStandIns(KerbalRoster roster, List<string> dismissedNames)
        {
            HashSet<string> aboard = null;
            for (int i = dismissedNames.Count - 1; i >= 0 && roster != null; i--)
            {
                string name = dismissedNames[i];
                bool standIn = IsInAnyChain(name);
                ProtoCrewMember pcm = roster[name];
                // An ordinary kerbal who is an applicant already is settled, whatever holds the name.
                if (pcm == null || (!standIn && pcm.type != ProtoCrewMember.KerbalType.Crew)) continue;
                if (MustDismissalWait(name, n => (aboard ?? (aboard = KspStatePatcher.ReadCrewAboardAnyVessel())).Contains(n)))
                {
                    ParsekLog.VerboseRateLimited(Tag, "dismissal-waits|" + name,
                        $"Committed dismissal reached but '{name}' still {(standIn ? "stands in" : "is held by a flight")} " +
                        "or is aboard a ship; he leaves after it");
                    dismissedNames.RemoveAt(i);
                }
                else if (standIn && IsTheDismissedStandIn(pcm.type, pcm.rosterStatus, pcm.UTaR))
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
                KerbalSlot copy = new KerbalSlot
                {
                    OwnerName = kvp.Value.OwnerName,
                    OwnerTrait = kvp.Value.OwnerTrait,
                    OwnerPermanentlyGone = kvp.Value.OwnerPermanentlyGone,
                    OwnerNotOnCrewYet = kvp.Value.OwnerNotOnCrewYet,
                    Chain = kvp.Value.Chain.FindAll(name => !HasLeftChain(name)),
                    Marks = kvp.Value.Marks,
                    PendingMark = kvp.Value.PendingMark,
                    CoverPath = kvp.Value.CoverPath,
                    CoverActiveIndex = kvp.Value.CoverActiveIndex
                };
                if (copy.CoverPath != null && copy.CoverActiveIndex >= 0)
                    copy.CoverActiveIndex = copy.Chain.IndexOf(kvp.Value.Chain[kvp.Value.CoverActiveIndex]);
                shown[kvp.Key] = copy;
            }
            return shown;
        }
    }
}
