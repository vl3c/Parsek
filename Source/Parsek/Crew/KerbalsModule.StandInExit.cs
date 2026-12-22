using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // How a stand-in's part in an owner's chain ends (design 9.4): who flew, read from the seat record; the reached dismissal or hire that takes him out of the chain; and what a retired stand-in still owes the timeline.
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

        /// <summary>Chain members who are no stand-ins any more: dismissed, or the player's own.</summary>
        private readonly HashSet<string> leftChain = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The leavers the player hired (or rescued) after they stood in.</summary>
        private readonly HashSet<string> playersOwnChainMembers = new HashSet<string>(StringComparer.Ordinal);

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
            playersOwnChainMembers.Clear();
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
        /// Whether a kerbal was the player's own at <paramref name="asOfUT"/> although a chain
        /// lists him: his latest hire, rescue or dismissal by then is no dismissal. Read from the
        /// ledger, not from the last walk: a load files the crew rows before its first walk, and
        /// a flight's date, not the clock, says whose seat he sat in. A rewind winds the clock
        /// back behind the world it loads, so a hire that many seconds later is in that world.
        /// </summary>
        internal static bool FliesForHimself(string kerbalName, double asOfUT)
        {
            GameAction row = LedgerOrchestrator.FindLatestCommittedRosterRow(
                kerbalName, asOfUT + RecordingStore.RewindToLaunchLeadTimeSeconds);
            if (row == null || DecideStandInExit(row.Type, true, true) != StandInExit.PlayersOwn)
                return false;
            ParsekLog.VerboseRateLimited(Tag, "flies-for-himself|" + kerbalName,
                $"'{kerbalName}' is in a stand-in chain but flies for himself: {row.Type} " +
                $"ut={FormatClockUT(row.UT)} asOfUT={FormatClockUT(asOfUT)}");
            return true;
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

        /// <summary>What a chain member's latest reached roster row makes of him.</summary>
        internal enum StandInExit
        {
            /// <summary>Still a member: no such row, or a dismissal that waits.</summary>
            None,
            Dismissed,
            PlayersOwn
        }

        /// <summary>
        /// The chain-exit rule (design 9.4). A stand-in the player hired or rescued since is the
        /// player's own. A dismissed one is gone, but not while a committed flight still has him
        /// aboard: a rewind can put a flight across the dismissal's date, and he leaves when it
        /// is over and the ship it left him in has appeared or never will. Pure.
        /// </summary>
        internal static StandInExit DecideStandInExit(
            GameActionType? latestReachedRow, bool reservedNow, bool flightAhead)
        {
            if (latestReachedRow == GameActionType.KerbalHire || latestReachedRow == GameActionType.KerbalRescue)
                return StandInExit.PlayersOwn;
            if (latestReachedRow == GameActionType.KerbalDismissal && !reservedNow && !flightAhead)
                return StandInExit.Dismissed;
            return StandInExit.None;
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
                    StandInExit exit = DecideStandInExit(row.Type, IsReservedNow(name),
                        HasSeatedFlightAhead(name) || HasShipStillToAppear(name));
                    if (exit != StandInExit.None) leftChain.Add(name);
                    if (exit == StandInExit.PlayersOwn) playersOwnChainMembers.Add(name);
                    ParsekLog.Verbose(Tag,
                        $"Stand-in exit: '{name}' of slot '{slot.OwnerName}' depth={i.ToString(CultureInfo.InvariantCulture)} " +
                        $"-> {exit} (row={row.Type} rowUT={FormatClockUT(row.UT)} walkClockUT={FormatClockUT(walkClockUT)})");
                }
            }
        }

        /// <summary>True while a flight he is recorded in ends after the walk's clock. An unknown
        /// clock answers false: he may be an applicant already, and must not be made again.</summary>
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

        /// <summary>True for a chain member who is no stand-in any more at this walk's clock:
        /// dismissed, or hired by the player since. Every chain walk passes him by.</summary>
        internal bool HasLeftChain(string kerbalName)
        {
            return !string.IsNullOrEmpty(kerbalName) && leftChain.Contains(kerbalName);
        }

        /// <summary>True for a one-time stand-in the player hired since: Parsek never removes him
        /// from the roster and his flights are his own.</summary>
        internal bool IsPlayersOwnChainMember(string kerbalName)
        {
            return !string.IsNullOrEmpty(kerbalName) && playersOwnChainMembers.Contains(kerbalName);
        }

        /// <summary>
        /// Whether the pass that makes a reached dismissal must leave him on the crew list for
        /// now: he is still a stand-in (<see cref="DecideStandInExit"/>), or he is aboard a ship.
        /// His roster status does not say the second after a rewind. Only for chain members.
        /// </summary>
        internal bool MustDismissalWait(string kerbalName, Func<string, bool> isAboardAnyVessel)
        {
            if (FindSlotListing(kerbalName) == null) return false;
            return !HasLeftChain(kerbalName) || (isAboardAnyVessel != null && isAboardAnyVessel(kerbalName));
        }

        /// <summary>The slot whose chain lists the name, whether or not he left it; or null.</summary>
        private KerbalSlot FindSlotListing(string kerbalName)
        {
            if (string.IsNullOrEmpty(kerbalName)) return null;
            foreach (var slot in slots.Values)
                if (slot != null && slot.Chain != null && slot.Chain.Contains(kerbalName)) return slot;
            return null;
        }

        /// <summary>
        /// Whether a retired stand-in's part is over, so the player may dismiss him: no committed
        /// flight he is recorded in still lies ahead, and no ship he is aboard has still to appear. A flight filed under his own name holds him
        /// (<see cref="IsReservedNow"/>), and a held kerbal is not retired.
        /// </summary>
        private bool IsRetiredAndDone(string kerbalName)
        {
            return retiredKerbals.Contains(kerbalName) && !HasSeatedFlightAhead(kerbalName)
                && !HasShipStillToAppear(kerbalName);
        }

        /// <summary>Why the end of a stand-in's cover must leave him on the roster, or null: he
        /// flew a committed flight, or the player hired him since.</summary>
        internal string DescribeWhyKept(string kerbalName)
        {
            if (IsPlayersOwnChainMember(kerbalName)) return "hired by the player";
            return !string.IsNullOrEmpty(kerbalName) && IsKerbalInAnyRecording(kerbalName)
                ? "flew a committed flight"
                : null;
        }

        /// <summary>The slots as the Kerbals window lists them: without the members who left.</summary>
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
