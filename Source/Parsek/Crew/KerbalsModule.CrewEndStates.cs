using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Crew end states: crew-name reverse mapping and seated stand-ins, end-state inference and population, split departures, terminal-stamp invalidation and the death respawn policy.
    internal partial class KerbalsModule : IResourceModule
    {
        // ────────────────────────────────────────────────────────
        // End-state inference (static utilities — no module state)
        // ────────────────────────────────────────────────────────

        /// <summary>
        /// Infers the end state for a single crew member based on the recording's
        /// terminal state and whether the crew member is present in the end-of-recording
        /// vessel snapshot.
        ///
        /// Decision table:
        ///   TerminalState == null           -> Unknown (recording still active or legacy)
        ///   TerminalState == Destroyed      -> Dead (vessel destroyed with crew aboard, whether
        ///                                      KSP destroyed it or Parsek predicted the crash:
        ///                                      owner ruling Q6c)
        ///   Destroyed, remnant survives     -> Aboard (an identity loss over a wreck KSP still
        ///                                      keeps), except Dead when KSP destroyed the
        ///                                      kerbal's part or the end snapshot lacks him (Q6b)
        ///   TerminalState == Recovered      -> Recovered
        ///   TerminalState == Boarded        -> if in snapshot: Aboard, else Unknown
        ///   TerminalState == Docked         -> if in snapshot: Aboard, else Unknown
        ///   TerminalState is intact state   -> if in snapshot: Aboard, else Dead (EVA'd and lost)
        ///   (Orbiting/Landed/Splashed/SubOrbital)
        /// </summary>

        /// <summary>
        /// Replaces stand-in names in a crew list with their original kerbal names (#254).
        /// The replacements dict maps original→stand-in; this reverses the lookup.
        /// </summary>
        internal static void ReverseMapCrewNames(List<string> crew,
            IReadOnlyDictionary<string, string> replacements, string vesselNameForLog)
        {
            for (int i = 0; i < crew.Count; i++)
            {
                string originalName = null;
                foreach (var kvp in replacements)
                {
                    if (kvp.Value == crew[i])
                    {
                        originalName = kvp.Key;
                        break;
                    }
                }

                if (originalName == null)
                    originalName = TryReverseMapCrewNameFromSlots(crew[i]);

                if (originalName == null)
                    continue;

                if (vesselNameForLog != null)
                {
                    ParsekLog.Info(Tag,
                        $"PopulateCrewEndStates: reverse-mapped stand-in '{crew[i]}' " +
                        $"back to original '{originalName}' in recording '{vesselNameForLog}'");
                }

                crew[i] = originalName;
            }
        }

        private static string TryReverseMapCrewNameFromSlots(string crewName)
        {
            var kerbals = LedgerOrchestrator.Kerbals;
            var slotsMap = kerbals != null ? kerbals.Slots : null;
            if (slotsMap == null || string.IsNullOrEmpty(crewName))
                return null;

            foreach (var slot in slotsMap.Values)
            {
                if (slot == null || string.IsNullOrEmpty(slot.OwnerName) || slot.Chain == null)
                    continue;

                for (int i = 0; i < slot.Chain.Count; i++)
                {
                    if (string.Equals(slot.Chain[i], crewName, System.StringComparison.Ordinal))
                        return slot.OwnerName;
                }
            }

            return null;
        }

        /// <summary>
        /// The stand-in the snapshot recorded in <paramref name="ownerName"/>'s seat, or null.
        /// </summary>
        internal static string ReadSeatedStandIn(ConfigNode snapshot, string ownerName)
        {
            return TakeStandInOf(ReadSeatRecord(snapshot), ownerName);
        }

        private static void RecordSeatedStandIn(ConfigNode snapshot, string ownerName, string standInName)
        {
            ConfigNode seats = snapshot.GetNode(SeatedStandInNodeName) ?? snapshot.AddNode(SeatedStandInNodeName);
            string entry = ownerName + "|" + standInName;
            string[] values = seats.GetValues(SeatedStandInValueName);
            if (values != null)
                for (int i = 0; i < values.Length; i++)
                    if (string.Equals(values[i], entry, System.StringComparison.Ordinal))
                        return;
            seats.AddValue(SeatedStandInValueName, entry);
        }

        /// <summary>
        /// The inverse of <see cref="ReverseMapCrewNamesInSnapshot"/>, for a spawn copy: gives the
        /// seats stand-ins flew back to them. The recorder writes the slot owner's name in such a
        /// seat and keeps the seat record beside it; the owner was not aboard, and his own
        /// committed flight may still be ahead. A seat with no record stays with the kerbal named
        /// in it. The crew inventory captured with the seat follows its name.
        /// <para>The record names no seat. When the owner was aboard as well, his name is there once
        /// more than he has stand-ins recorded: each stand-in takes one seat, in order, and the
        /// owner keeps the last, so nobody is seated twice. The record leaves the copy with the
        /// seats, so a second pass over the same copy changes nothing.</para>
        /// Returns the number of seats given back.
        /// </summary>
        internal static int SeatStandInsWhoFlew(ConfigNode snapshot, string contextForLog)
        {
            List<KeyValuePair<string, string>> seatsToGive = ReadSeatRecord(snapshot);
            if (seatsToGive.Count == 0)
                return 0;
            var inventoriesToGive = new List<KeyValuePair<string, string>>(seatsToGive);

            // One pass over the names as recorded: a stand-in who owns a slot of his own is
            // never renamed again after he got his seat.
            int seated = 0;
            ConfigNode[] parts = snapshot.GetNodes("PART");
            for (int p = 0; p < parts.Length; p++)
            {
                string[] crew = parts[p].GetValues("crew");
                for (int i = 0; i < crew.Length; i++)
                {
                    string standIn = TakeStandInOf(seatsToGive, crew[i]);
                    if (standIn == null) continue;
                    parts[p].SetValue("crew", standIn, i);
                    seated++;
                    ParsekLog.Info(Tag,
                        $"SeatStandInsWhoFlew: '{standIn}' flew the seat recorded under '{crew[i]}' " +
                        $"in PART[{p.ToString(CultureInfo.InvariantCulture)}] and takes it ({contextForLog ?? "no-context"})");
                }
            }
            seated += FrozenCrewSnapshot.RenameKerbals(snapshot, name => TakeStandInOf(seatsToGive, name));
            CrewInventorySnapshot.RenameKerbals(snapshot, name => TakeStandInOf(inventoriesToGive, name));
            snapshot.RemoveNodes(SeatedStandInNodeName);
            return seated;
        }

        /// <summary>One crew seat of a recorded flight: whose seat it is and who sat in it.</summary>
        internal struct CrewSeat
        {
            /// <summary>The kerbal the seat belongs to: himself, or the slot owner he stood in
            /// for. The name crew end states are keyed by.</summary>
            public string Owner;

            /// <summary>The kerbal who sat there.</summary>
            public string Flier;

            /// <summary>The recording itself says who sat there: a seat record, or an EVA, which
            /// names its kerbal. False for a flight an older build recorded without one; its crew
            /// rows stay as they are.</summary>
            public bool Recorded;
        }

        /// <summary>
        /// The seats of a recorded flight, in the order of its crew
        /// (<see cref="ExtractRawCrewFromRecording"/>). The recorder writes the slot owner's name in
        /// a stand-in's seat and keeps the seat record beside it (2026-11-03). The record names no
        /// seat: when the owner was aboard as well, his name is there once more than he has
        /// stand-ins recorded, each stand-in takes one seat, in order, and the owner keeps the last
        /// (as <see cref="SeatStandInsWhoFlew"/> gives them back). The start snapshot's record wins,
        /// as its crew does; a stand-in seated after it is only in the end snapshot's.
        /// <para>Pass <paramref name="rawCrew"/> when it is already read.</para>
        /// </summary>
        internal static List<CrewSeat> ReadCrewSeats(Recording rec, List<string> rawCrew = null)
        {
            var seats = new List<CrewSeat>();
            if (rec == null) return seats;
            rawCrew = rawCrew ?? ExtractRawCrewFromRecording(rec);
            if (rawCrew.Count == 0) return seats;

            var owners = new List<string>(rawCrew);
            ReverseMapCrewNames(owners, CrewReservationManager.CrewReplacements, null);

            List<KeyValuePair<string, string>> record = ReadSeatRecord(rec.GhostVisualSnapshot, rec.VesselSnapshot);
            var recordedOwners = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < record.Count; i++) recordedOwners.Add(record[i].Key);

            bool eva = rawCrew.Count == 1 && !string.IsNullOrEmpty(rec.EvaCrewName)
                && string.Equals(LedgerOrchestrator.CrewSlotOwnerName(rec.EvaCrewName), owners[0], StringComparison.Ordinal);
            for (int i = 0; i < rawCrew.Count; i++)
                seats.Add(new CrewSeat
                {
                    Owner = owners[i],
                    Flier = eva ? rec.EvaCrewName : TakeStandInOf(record, rawCrew[i]) ?? rawCrew[i],
                    Recorded = eva || recordedOwners.Contains(rawCrew[i])
                });
            return seats;
        }

        /// <summary>
        /// Who sat in the seat of <paramref name="owner"/> on this flight, for a reader of the crew
        /// end states, which are keyed by the owner, that says who flew or who died.
        /// Both of them when the owner and his stand-in were aboard; the owner himself when the
        /// recording does not say. Never empty.
        /// </summary>
        internal static List<string> WhoSatInSeatOf(Recording rec, string owner)
        {
            var fliers = new List<string>();
            foreach (CrewSeat seat in ReadCrewSeats(rec))
                if (string.Equals(seat.Owner, owner, StringComparison.Ordinal) && !fliers.Contains(seat.Flier))
                    fliers.Add(seat.Flier);
            if (fliers.Count == 0) fliers.Add(owner);
            return fliers;
        }

        /// <summary>The seat record of a whole flight: the start snapshot's, and of the end snapshot's
        /// that of an owner the start has none for.</summary>
        internal static List<KeyValuePair<string, string>> ReadSeatRecord(ConfigNode start, ConfigNode end)
        {
            List<KeyValuePair<string, string>> record = ReadSeatRecord(start);
            int atStart = record.Count;
            foreach (KeyValuePair<string, string> atEnd in ReadSeatRecord(end))
                if (record.FindIndex(0, atStart, s => s.Key == atEnd.Key) < 0) record.Add(atEnd);
            return record;
        }

        /// <summary>The seat record of one snapshot, as owner and stand-in pairs in recorded
        /// order. Empty when there is none.</summary>
        internal static List<KeyValuePair<string, string>> ReadSeatRecord(ConfigNode snapshot)
        {
            var seats = new List<KeyValuePair<string, string>>();
            string[] values = snapshot?.GetNode(SeatedStandInNodeName)?.GetValues(SeatedStandInValueName);
            for (int i = 0; values != null && i < values.Length; i++)
            {
                int bar = values[i] == null ? -1 : values[i].IndexOf('|');
                if (bar > 0 && bar < values[i].Length - 1)
                    seats.Add(new KeyValuePair<string, string>(
                        values[i].Substring(0, bar), values[i].Substring(bar + 1)));
            }
            return seats;
        }

        /// <summary>
        /// The kerbals a crew row filed under <paramref name="rowName"/> is about, read from the
        /// flight's recorded <paramref name="seats"/>, or null when the name stands. A row filed
        /// before the crew rows named who flew carries the owner of the seat and is never
        /// rewritten; it is read as the kerbal who sat there. When the owner was aboard too, a row
        /// of his own is his: a kerbal another row of the flight names
        /// (<paramref name="namedByRows"/>) is left to that row. Pure.
        /// </summary>
        internal static List<string> FliersOfRow(
            string rowName, List<CrewSeat> seats, ICollection<string> namedByRows)
        {
            List<string> fliers = null;
            bool satThereToo = seats != null && seats.Exists(s => s.Recorded && s.Owner == rowName && s.Flier == rowName);
            for (int i = 0; seats != null && i < seats.Count; i++)
            {
                CrewSeat seat = seats[i];
                if (!seat.Recorded || !string.Equals(seat.Owner, rowName, StringComparison.Ordinal)) continue;
                if (satThereToo && !string.Equals(seat.Flier, rowName, StringComparison.Ordinal)
                    && namedByRows != null && namedByRows.Contains(seat.Flier)) continue;
                if (fliers == null) fliers = new List<string>();
                if (!fliers.Contains(seat.Flier)) fliers.Add(seat.Flier);
            }
            return fliers == null || (fliers.Count == 1 && fliers[0] == rowName) ? null : fliers;
        }

        /// <summary>
        /// <paramref name="rows"/> with every crew row (a flight's crew, a recovery that ends a
        /// hold) read as the kerbals it is about (<see cref="FliersOfRow"/>): the list itself when
        /// nothing changes, else a new list with a copy per kerbal in place of such a row. The
        /// stored rows are never touched.
        /// </summary>
        internal static IReadOnlyList<GameAction> RowsByWhoFlew(
            IReadOnlyList<GameAction> rows, Func<string, List<CrewSeat>> seatsOf)
        {
            if (rows == null || seatsOf == null) return rows;
            Dictionary<string, HashSet<string>> named = null;
            List<GameAction> read = null;
            HashSet<string> filed = null;
            for (int i = 0; i < rows.Count; i++)
            {
                GameAction row = rows[i];
                List<string> fliers = null;
                if (row != null && !string.IsNullOrEmpty(row.RecordingId) && !string.IsNullOrEmpty(row.KerbalName)
                    && (row.Type == GameActionType.KerbalAssignment || row.Type == GameActionType.KerbalRecovered))
                {
                    List<CrewSeat> seats = seatsOf(row.RecordingId);
                    if (seats != null)
                    {
                        named = named ?? KerbalsNamedByCrewRows(rows);
                        HashSet<string> namedHere;
                        named.TryGetValue(row.RecordingId, out namedHere);
                        fliers = FliersOfRow(row.KerbalName, seats, namedHere);
                    }
                }
                if (fliers == null)
                {
                    if (read != null) read.Add(row);
                    continue;
                }
                if (read == null)
                {
                    read = new List<GameAction>(rows.Count + 1);
                    for (int k = 0; k < i; k++) read.Add(rows[k]);
                    filed = new HashSet<string>(StringComparer.Ordinal);
                }
                // Two rows of one owner (he and his stand-in were both aboard) are read as the two
                // of them once, not twice.
                for (int f = 0; f < fliers.Count; f++)
                    if (filed.Add(row.Type + "|" + row.RecordingId + "|" + fliers[f] + "|" +
                        row.UT.ToString("R", CultureInfo.InvariantCulture)))
                        read.Add(row.CopyForKerbal(fliers[f]));
            }
            return read ?? rows;
        }

        /// <summary><see cref="RowsByWhoFlew(IReadOnlyList{GameAction}, Func{string, List{CrewSeat}})"/>
        /// over the seats of <paramref name="recordings"/>.</summary>
        internal static IReadOnlyList<GameAction> RowsByWhoFlew(
            IReadOnlyList<GameAction> rows, IReadOnlyList<Recording> recordings)
        {
            if (recordings == null) return rows;
            var seats = new Dictionary<string, List<CrewSeat>>(StringComparer.Ordinal);
            for (int i = 0; i < recordings.Count; i++)
                if (HasRecordedSeats(recordings[i]))
                    seats[recordings[i].RecordingId] = ReadCrewSeats(recordings[i]);
            List<CrewSeat> of;
            return seats.Count == 0 ? rows : RowsByWhoFlew(rows, id => seats.TryGetValue(id, out of) ? of : null);
        }

        /// <summary>Whether any seat of the recording can differ from the name in it: it carries a
        /// seat record or is an EVA.</summary>
        internal static bool HasRecordedSeats(Recording rec)
        {
            return rec != null && !string.IsNullOrEmpty(rec.RecordingId)
                && (!string.IsNullOrEmpty(rec.EvaCrewName)
                    || rec.GhostVisualSnapshot?.GetNode(SeatedStandInNodeName) != null
                    || rec.VesselSnapshot?.GetNode(SeatedStandInNodeName) != null);
        }

        private static Dictionary<string, HashSet<string>> KerbalsNamedByCrewRows(IReadOnlyList<GameAction> rows)
        {
            var named = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            for (int i = 0; i < rows.Count; i++)
            {
                GameAction row = rows[i];
                if (row == null || row.Type != GameActionType.KerbalAssignment
                    || string.IsNullOrEmpty(row.RecordingId) || string.IsNullOrEmpty(row.KerbalName)) continue;
                HashSet<string> names;
                if (!named.TryGetValue(row.RecordingId, out names))
                    named[row.RecordingId] = names = new HashSet<string>(StringComparer.Ordinal);
                names.Add(row.KerbalName);
            }
            return named;
        }

        /// <summary>Takes the first stand-in recorded for <paramref name="ownerName"/> off the
        /// list, or returns null when none is left for him.</summary>
        internal static string TakeStandInOf(List<KeyValuePair<string, string>> seats, string ownerName)
        {
            for (int i = 0; i < seats.Count; i++)
            {
                if (!string.Equals(seats[i].Key, ownerName, System.StringComparison.Ordinal))
                    continue;
                string standIn = seats[i].Value;
                seats.RemoveAt(i);
                return standIn;
            }
            return null;
        }

        internal static int ReverseMapCrewNamesInSnapshot(
            ConfigNode snapshot,
            IReadOnlyDictionary<string, string> replacements,
            string contextForLog)
        {
            if (snapshot == null)
                return 0;

            string ResolveOriginal(string name)
            {
                string found = null;
                if (replacements != null)
                {
                    foreach (var kvp in replacements)
                    {
                        if (string.Equals(kvp.Value, name, System.StringComparison.Ordinal))
                        {
                            found = kvp.Key;
                            break;
                        }
                    }
                }

                if (found == null)
                    found = TryReverseMapCrewNameFromSlots(name);
                return found;
            }

            int rewritten = 0;
            foreach (ConfigNode partNode in snapshot.GetNodes("PART"))
            {
                if (partNode == null) continue;

                string[] crewNames = partNode.GetValues("crew");
                if (crewNames == null || crewNames.Length == 0) continue;

                // Built only once a seat is renamed: a part whose crew all keep their names
                // (every periodic backup without a stand-in) allocates nothing here.
                List<string> rewrittenList = null;

                for (int i = 0; i < crewNames.Length; i++)
                {
                    string name = crewNames[i];
                    if (string.IsNullOrEmpty(name))
                    {
                        if (rewrittenList != null) rewrittenList.Add(name);
                        continue;
                    }

                    string original = ResolveOriginal(name);

                    if (original != null && !string.Equals(original, name, System.StringComparison.Ordinal))
                    {
                        if (rewrittenList == null)
                        {
                            rewrittenList = new List<string>(crewNames.Length);
                            for (int k = 0; k < i; k++)
                                rewrittenList.Add(crewNames[k]);
                        }
                        rewrittenList.Add(original);
                        RecordSeatedStandIn(snapshot, original, name);
                        rewritten++;
                    }
                    else if (rewrittenList != null)
                    {
                        rewrittenList.Add(name);
                    }
                }

                if (rewrittenList != null)
                {
                    partNode.RemoveValues("crew");
                    for (int i = 0; i < rewrittenList.Count; i++)
                        partNode.AddValue("crew", rewrittenList[i]);
                }
            }

            rewritten += FrozenCrewSnapshot.RenameKerbals(snapshot, ResolveOriginal,
                (standIn, owner) => RecordSeatedStandIn(snapshot, owner, standIn));

            // The captured crew inventories are keyed by the seat's name, so they follow
            // the same reverse map: the seat (and what its occupant carried) belongs to
            // the original kerbal. Not counted in the return value (crew entries only).
            int inventoryKeysRenamed = CrewInventorySnapshot.RenameKerbals(snapshot, ResolveOriginal);

            if (rewritten > 0 || inventoryKeysRenamed > 0)
            {
                // VerboseRateLimited (not Info): TryBackupSnapshot fires often (the
                // recorder's periodic snapshot refresh drives it ~1100+ times across a
                // long time-warped recording), and any vessel carrying a seated stand-in
                // rewrites a crew name on every one. Routine, not a notable event, so it
                // must not log unconditionally. The zero-rewrite case stays silent.
                ParsekLog.VerboseRateLimited(Tag, "reverse-map-crew",
                    () => $"ReverseMapCrewNamesInSnapshot: rewrote {rewritten} stand-in crew name(s) " +
                    $"back to originals in snapshot, {inventoryKeysRenamed} crew inventory key(s) " +
                    $"({contextForLog ?? "no-context"})");
            }

            return rewritten;
        }

        internal static KerbalEndState InferCrewEndState(
            string crewName,
            TerminalState? terminalState,
            HashSet<string> snapshotCrew,
            bool remnantSurvives = false,
            bool partDestroyed = false)
        {
            // No terminal state -> recording still active or legacy data
            if (!terminalState.HasValue)
            {
                ParsekLog.Verbose(Tag,
                    $"InferCrewEndState: crew='{crewName}' terminalState=null -> Unknown (no terminal state)");
                return KerbalEndState.Unknown;
            }

            var ts = terminalState.Value;

            // A Destroyed ending sealed over a remnant KSP still keeps (a breakup wreck that
            // lost the recorded controllers): the vessel was not destroyed, so the ending kills
            // no one by itself. A kerbal dies only when KSP destroyed the part he sat in
            // (owner ruling Q6b), read from the recording's part deaths, or when the remnant's
            // end snapshot no longer carries him (his part died, or he left it). With no end
            // snapshot he stays with the remnant.
            if (ts == TerminalState.Destroyed && remnantSurvives)
            {
                if (partDestroyed)
                {
                    ParsekLog.Verbose(Tag,
                        $"InferCrewEndState: crew='{crewName}' terminalState=Destroyed remnantSurvives=True " +
                        "part destroyed -> Dead (KSP destroyed his part)");
                    return KerbalEndState.Dead;
                }
                if (snapshotCrew != null && !snapshotCrew.Contains(crewName))
                {
                    ParsekLog.Verbose(Tag,
                        $"InferCrewEndState: crew='{crewName}' terminalState=Destroyed remnantSurvives=True " +
                        "inSnapshot=False -> Dead (not aboard the remnant KSP still has)");
                    return KerbalEndState.Dead;
                }
                ParsekLog.Verbose(Tag,
                    $"InferCrewEndState: crew='{crewName}' terminalState=Destroyed remnantSurvives=True -> Aboard " +
                    "(identity lost, the remnant and his part survive)");
                return KerbalEndState.Aboard;
            }

            // Vessel destroyed -> all crew aboard are dead. A crash Parsek predicted counts
            // the same as one KSP carried out (owner ruling Q6c: if it's destroyed, the crew
            // is dead).
            if (ts == TerminalState.Destroyed)
            {
                ParsekLog.Verbose(Tag,
                    $"InferCrewEndState: crew='{crewName}' terminalState=Destroyed -> Dead");
                return KerbalEndState.Dead;
            }

            // Vessel recovered -> all crew are recovered
            if (ts == TerminalState.Recovered)
            {
                // Except a kerbal whose part KSP destroyed before the recovery (a breakup
                // remnant the player recovered): stock killed him, so he stays dead (owner
                // rulings Q6b, P-STOCK). The recovery nulls the end snapshot, so his part is
                // his start seat, unless the recovered vessel's crew names him (the caller
                // then passes partDestroyed false: stock recovered him).
                if (partDestroyed)
                {
                    ParsekLog.Verbose(Tag,
                        $"InferCrewEndState: crew='{crewName}' terminalState=Recovered " +
                        "part destroyed -> Dead (KSP destroyed his part before the recovery)");
                    return KerbalEndState.Dead;
                }
                ParsekLog.Verbose(Tag,
                    $"InferCrewEndState: crew='{crewName}' terminalState=Recovered -> Recovered");
                return KerbalEndState.Recovered;
            }

            bool inSnapshot = snapshotCrew != null && snapshotCrew.Contains(crewName);

            // Boarded/Docked -> crew transferred to another vessel
            // If still in snapshot: aboard this vessel. If not: transferred (unknown where).
            if (ts == TerminalState.Boarded || ts == TerminalState.Docked)
            {
                var result = inSnapshot ? KerbalEndState.Aboard : KerbalEndState.Unknown;
                ParsekLog.Verbose(Tag,
                    $"InferCrewEndState: crew='{crewName}' terminalState={ts} inSnapshot={inSnapshot} -> {result}");
                return result;
            }

            // Intact terminal states: Orbiting, Landed, Splashed, SubOrbital
            // If in snapshot: aboard. If not: EVA'd and lost -> Dead.
            {
                var result = inSnapshot ? KerbalEndState.Aboard : KerbalEndState.Dead;
                ParsekLog.Verbose(Tag,
                    $"InferCrewEndState: crew='{crewName}' terminalState={ts} inSnapshot={inSnapshot} -> {result}");
                return result;
            }
        }

        /// <summary>
        /// The kerbals a child of one of <paramref name="rec"/>'s split branch points carried
        /// away: each child's start crew (its ghost snapshot, or its EVA kerbal), reverse-mapped
        /// like the parent's. A decoupled crew cabin with no command module, an undocked half,
        /// an EVA. Empty when the tree is unknown. Pure given the tree.
        /// </summary>
        internal static HashSet<string> CollectCrewCarriedAwayBySplit(
            Recording rec, RecordingTree tree, IReadOnlyDictionary<string, string> replacements)
        {
            return CollectCrewCarriedAwayBySplit(rec, tree, replacements, out _);
        }

        /// <summary>
        /// As above, and also the seats a BREAKUP piece (a Breakup or JointBreak child) took:
        /// <see cref="CrewSeatKey"/> of each kerbal and the part he sat in at the child's start.
        /// A parent end snapshot that still lists the kerbal in that very part is older than the
        /// breakup (a breakup never hands a part back), so the piece, not the parent, holds him
        /// (owner ruling Q6b). An undock or EVA child can come back (dock, board), so its seats
        /// are not collected. Pure given the tree.
        /// </summary>
        internal static HashSet<string> CollectCrewCarriedAwayBySplit(
            Recording rec, RecordingTree tree, IReadOnlyDictionary<string, string> replacements,
            out HashSet<string> breakupSeats)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            breakupSeats = new HashSet<string>(StringComparer.Ordinal);
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId)
                || tree?.BranchPoints == null || tree.Recordings == null)
                return result;

            // The recording itself and its earlier chain segments: an optimizer split keeps a
            // split before its cut on the earlier segment and copies the start crew to the later.
            var parentIds = new HashSet<string>(StringComparer.Ordinal) { rec.RecordingId };
            if (!string.IsNullOrEmpty(rec.ChainId))
            {
                foreach (Recording other in tree.Recordings.Values)
                {
                    if (other != null && !string.IsNullOrEmpty(other.RecordingId)
                        && Recording.IsEarlierChainSegment(other, rec))
                        parentIds.Add(other.RecordingId);
                }
            }
            double recEndUT = rec.EndUT;

            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                BranchPoint bp = tree.BranchPoints[b];
                if (bp == null || !BranchPoint.IsSplit(bp.Type)
                    || bp.ParentRecordingIds == null || bp.ChildRecordingIds == null)
                    continue;
                bool isParent = false;
                for (int p = 0; p < bp.ParentRecordingIds.Count && !isParent; p++)
                    isParent = bp.ParentRecordingIds[p] != null && parentIds.Contains(bp.ParentRecordingIds[p]);
                if (!isParent)
                    continue;
                if (!double.IsNaN(recEndUT) && !double.IsNaN(bp.UT)
                    && bp.UT > recEndUT + RecoveryClosureEndToleranceSeconds)
                    continue;
                for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                {
                    string childId = bp.ChildRecordingIds[c];
                    Recording child;
                    if (string.IsNullOrEmpty(childId)
                        || string.Equals(childId, rec.RecordingId, StringComparison.Ordinal)
                        || !tree.Recordings.TryGetValue(childId, out child) || child == null)
                        continue;
                    var crew = CrewReservationManager.ExtractCrewFromSnapshot(child.GhostVisualSnapshot);
                    if (crew.Count == 0 && !string.IsNullOrEmpty(child.EvaCrewName))
                        crew.Add(child.EvaCrewName);
                    ReverseMapCrewNames(crew, replacements, null);
                    for (int k = 0; k < crew.Count; k++)
                        result.Add(crew[k]);
                    if (bp.Type == BranchPointType.Breakup || bp.Type == BranchPointType.JointBreak)
                    {
                        foreach (var seat in ExtractCrewPartPids(child.GhostVisualSnapshot, replacements))
                            breakupSeats.Add(CrewSeatKey(seat.Key, seat.Value));
                    }
                }
            }
            return result;
        }

        /// <summary>The key of one kerbal in one part, for the breakup seat set.</summary>
        internal static string CrewSeatKey(string crewName, uint partPid)
        {
            return (crewName ?? "") + "\n" + partPid.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Each kerbal of a vessel snapshot mapped to the persistentId of the first PART that
        /// lists him, stand-ins reverse-mapped to their originals. A part with no readable
        /// persistentId maps to 0. Empty for a null snapshot.
        /// </summary>
        internal static Dictionary<string, uint> ExtractCrewPartPids(
            ConfigNode snapshot, IReadOnlyDictionary<string, string> replacements)
        {
            var result = new Dictionary<string, uint>(StringComparer.Ordinal);
            if (snapshot == null)
                return result;
            foreach (ConfigNode partNode in snapshot.GetNodes("PART"))
            {
                string[] names = partNode.GetValues("crew");
                if (names == null || names.Length == 0)
                    continue;
                uint pid;
                string pidText = partNode.GetValue("persistentId");
                if (pidText == null
                    || !uint.TryParse(pidText, NumberStyles.Integer, CultureInfo.InvariantCulture, out pid))
                    pid = 0;
                var crew = new List<string>(names.Length);
                for (int i = 0; i < names.Length; i++)
                {
                    if (!string.IsNullOrEmpty(names[i]))
                        crew.Add(names[i]);
                }
                if (replacements != null)
                    ReverseMapCrewNames(crew, replacements, null);
                for (int i = 0; i < crew.Count; i++)
                {
                    if (!result.ContainsKey(crew[i]))
                        result[crew[i]] = pid;
                }
            }
            foreach (KeyValuePair<string, uint> frozen in FrozenCrewSnapshot.NamesWithPartPids(snapshot))
            {
                var name = new List<string> { frozen.Key };
                if (replacements != null)
                    ReverseMapCrewNames(name, replacements, null);
                if (!result.ContainsKey(name[0]))
                    result[name[0]] = frozen.Value;
            }
            return result;
        }

        /// <summary>
        /// The parts KSP destroyed while this recording recorded them: the persistentId of
        /// every <see cref="PartEventType.Destroyed"/> and
        /// <see cref="PartEventType.ParachuteDestroyed"/> part event. Pure.
        /// </summary>
        internal static HashSet<uint> CollectDestroyedPartPids(Recording rec)
        {
            var result = new HashSet<uint>();
            if (rec?.PartEvents == null)
                return result;
            for (int i = 0; i < rec.PartEvents.Count; i++)
            {
                PartEvent evt = rec.PartEvents[i];
                if (evt.partPersistentId != 0
                    && (evt.eventType == PartEventType.Destroyed
                        || evt.eventType == PartEventType.ParachuteDestroyed))
                    result.Add(evt.partPersistentId);
            }
            return result;
        }

        /// <summary>
        /// A kerbal missing from the end of a recording reads as lost (<see cref="InferCrewEndState"/>:
        /// Dead), unless a split child carried him away first: then he left this vessel alive and
        /// the child's own row decides the rest, so this recording's answer is Unknown, which the
        /// walk ends at the split (SPLIT-OF-A-CREWED-COMMANDLESS-PART-READS-AS-DEBRIS). A kerbal
        /// still in the end snapshot keeps his answer. Pure.
        /// </summary>
        internal static KerbalEndState ApplySplitDeparture(
            string crewName,
            KerbalEndState inferred,
            HashSet<string> endCrew,
            HashSet<string> carriedAway,
            string recordingIdForLog)
        {
            if (inferred != KerbalEndState.Dead || carriedAway == null || string.IsNullOrEmpty(crewName)
                || !carriedAway.Contains(crewName)
                || (endCrew != null && endCrew.Contains(crewName)))
                return inferred;
            ParsekLog.Verbose(Tag,
                $"InferCrewEndState: crew='{crewName}' recording='{recordingIdForLog}' left through a " +
                "split child before the end -> Unknown (not Dead)");
            return KerbalEndState.Unknown;
        }

        /// <summary>
        /// A kerbal a crew mod took out of the ship alive (<see cref="Recording.CrewTakenOutAlive"/>)
        /// was not aboard for whatever became of the ship and of his seat after that, so he is not
        /// lost: this recording's answer is Unknown, as for one a split child carried away, and the
        /// walk ends that hold with the recording (<see cref="CollectTakenOutClosures"/>). Not
        /// Recovered: a recovery is something the flight earned and would seal its Re-Fly. The end
        /// snapshot has the last word when it still names him in a ship that is there: he is aboard.
        /// A crew that came home with the ship keeps its answer. A kerbal who stays with the ship
        /// without a seat (a frozen one) is no case here: the end crew names him
        /// (<see cref="FrozenCrewSnapshot"/>). Pure.
        /// </summary>
        internal static KerbalEndState ApplyTakenOutAlive(
            string crewName,
            KerbalEndState inferred,
            HashSet<string> endCrew,
            List<CrewTakenOut> takenOut,
            string recordingIdForLog)
        {
            int at = CrewTakenOutList.IndexOf(takenOut, crewName);
            if (at < 0 || inferred == KerbalEndState.Recovered || inferred == KerbalEndState.Unknown
                || (inferred == KerbalEndState.Aboard && endCrew != null && endCrew.Contains(crewName)))
                return inferred;
            ParsekLog.Verbose(Tag,
                $"InferCrewEndState: crew='{crewName}' recording='{recordingIdForLog}' was taken out of the ship " +
                $"alive at ut={takenOut[at].UT.ToString("F2", CultureInfo.InvariantCulture)} -> Unknown (not {inferred})");
            return KerbalEndState.Unknown;
        }

        internal static List<string> ExtractRawCrewFromRecording(Recording rec)
        {
            var result = new List<string>();
            if (rec == null)
                return result;

            var snapshot = rec.GhostVisualSnapshot ?? rec.VesselSnapshot;
            var crew = CrewReservationManager.ExtractCrewFromSnapshot(snapshot);
            for (int i = 0; i < crew.Count; i++)
                result.Add(crew[i]);

            if (result.Count == 0 && !string.IsNullOrEmpty(rec.EvaCrewName))
                result.Add(rec.EvaCrewName);

            return result;
        }

        /// <summary>
        /// The one condition under which <see cref="PopulateCrewEndStates(Recording)"/>
        /// can reach an answer at all: it reads the recording-START crew from the
        /// ghost visual snapshot, falling back to the EVA crew name. With neither
        /// present the method returns leaving the recording unresolved, so
        /// <see cref="InvalidateCrewEndStatesForTerminalStamp"/> must refuse to drop
        /// end states it could not have re-derived.
        /// </summary>
        internal static bool HasStartCrewSource(Recording rec)
        {
            return rec != null
                && (rec.GhostVisualSnapshot != null || !string.IsNullOrEmpty(rec.EvaCrewName));
        }

        /// <summary>
        /// Single invalidation seam behind <see cref="Recording.StampTerminalState"/>.
        ///
        /// <para>WHY: <c>PopulateCrewEndStates</c> latches BOTH <c>CrewEndStates</c> and the
        /// serialized <c>CrewEndStatesResolved</c> flag, and
        /// <c>LedgerOrchestrator.NeedsCrewEndStatePopulation</c> treats EITHER as a permanent
        /// skip. A re-fly fork gets its <c>VesselSnapshot</c> at rewind time, while
        /// <c>TerminalStateValue</c> is still null, so the very next recalc infers every crew
        /// member as <c>Unknown</c> (<c>InferCrewEndState</c>'s null-terminal answer) and latches
        /// that for the life of the recording. <c>Unknown</c> and <c>Aboard</c> produce identical
        /// reservations, but <c>Recovered</c> — the ONLY end state carrying a finite
        /// <c>endUT</c> — is unreachable once latched, so a re-flown-and-recovered kerbal stays
        /// reserved forever (the D12 <c>missed-endut-auto-free</c> surface).</para>
        ///
        /// <para>TRANSITION GUARD: fires on any stamp of a NON-NULL terminal that DIFFERS from
        /// the previous value — both null-&gt;X (the filed finding) and X-&gt;Y. X-&gt;Y is a real
        /// production transition, not a hypothetical: <c>ParsekScenario.CanOverwriteTerminalState</c>
        /// deliberately lets a situation-based verdict (Landed/Orbiting/Splashed/SubOrbital) be
        /// overwritten by Recovered or Destroyed, and
        /// <c>ParsekFlight.TryApplyActiveRecorderDestructionOverride</c> overrides any prior
        /// verdict with Destroyed. Those are exactly the transitions where re-inference matters
        /// (Aboard -&gt; Recovered buys the finite endUT; Aboard -&gt; Dead makes the reservation
        /// permanent).</para>
        ///
        /// <para>RETRACTIONS (stamping null) deliberately do NOT invalidate. A null terminal can
        /// only ever re-infer to <c>Unknown</c>, which is the latched state this seam exists to
        /// escape, and a retraction site (ClearStaleDestroyedTerminalForResume) would otherwise wipe end
        /// states derived from a real flight. Any later stamp runs this seam again.
        /// A split's first half is not a retraction through this seam: its end states move to
        /// the second half with the terminal (<c>RecordingOptimizer.MoveCrewEndStatesToSecondHalf</c>)
        /// and the first half re-derives through the chain-handoff rule.</para>
        ///
        /// <para>NON-LOSSY: end states are dropped only when the same predicate that drives
        /// population (<c>NeedsCrewEndStatePopulation</c>) re-admits the recording AND a start
        /// crew source still exists. Otherwise the previous answer is restored, because a
        /// dropped-and-never-re-derived recording would read as crewless everywhere
        /// (ledger rows and the Kerbals window alike).</para>
        ///
        /// <para>RE-INFERENCE IS IMMEDIATE, not deferred to the next recalc. The admission
        /// predicate reads the recording's snapshot surface, and several stamp sites go on to
        /// MUTATE that surface after stamping (the ghost-only commit paths null
        /// <c>VesselSnapshot</c> a few steps later). Deferring would let the guard judge a
        /// surface that no longer exists when population finally runs, stranding the recording
        /// unresolved for terminal states the ghost-visual-only branch does not admit. Inferring
        /// here, against the surface the guard actually judged, closes that window and leaves the
        /// recording consistent for every later reader.</para>
        ///
        /// Returns true when end states were actually invalidated and re-inferred.
        /// </summary>
        internal static bool InvalidateCrewEndStatesForTerminalStamp(
            Recording rec,
            TerminalState? previous,
            TerminalState? updated,
            string context)
        {
            return InvalidateCrewEndStatesForTerminalStamp(rec, previous, updated, context, false);
        }

        /// <summary>
        /// The observer itself. <paramref name="predictedChanged"/> is true when the stamp
        /// moved <see cref="Recording.TerminalPredicted"/> or
        /// <see cref="Recording.TerminalRemnantSurvives"/>: a Destroyed verdict that turned
        /// from a surviving remnant to a destroyed vessel (or back) is a real change of the crew
        /// answer even when the terminal value did not change, so it re-infers like an X->Y stamp.
        /// </summary>
        internal static bool InvalidateCrewEndStatesForTerminalStamp(
            Recording rec,
            TerminalState? previous,
            TerminalState? updated,
            string context,
            bool predictedChanged)
        {
            if (rec == null) return false;

            // Retraction, or no actual change: nothing to re-infer against.
            if (!updated.HasValue) return false;
            if (previous.HasValue && previous.Value == updated.Value && !predictedChanged) return false;

            // Nothing to invalidate. A crewless recording resolves with a null dictionary
            // (PopulateCrewEndStates' "no crew in ghost snapshot" branch) — re-running it
            // would produce the identical answer, so leave the resolved flag alone.
            if (rec.CrewEndStates == null || rec.CrewEndStates.Count == 0) return false;

            var savedStates = rec.CrewEndStates;
            bool savedResolved = rec.CrewEndStatesResolved;
            bool invalidated = false;

            // The admission predicate is a one-shot skip on either field, so both have to be
            // cleared before it can answer. The finally restores them on every path that does
            // NOT complete the re-inference — refusal or exception alike.
            rec.CrewEndStates = null;
            rec.CrewEndStatesResolved = false;
            try
            {
                if (!HasStartCrewSource(rec)
                    || !LedgerOrchestrator.NeedsCrewEndStatePopulation(rec))
                {
                    ParsekLog.Verbose(Tag,
                        CrewEndStateStaleAfterTerminalStampKey +
                        $": kept {savedStates.Count} end state(s) on recording " +
                        $"'{rec.RecordingId ?? "(null)"}' — {previous?.ToString() ?? "null"}->" +
                        $"{updated.Value} is not re-derivable " +
                        $"(startCrewSource={HasStartCrewSource(rec)}, context={context ?? "(none)"})");
                    return false;
                }

                PopulateCrewEndStates(rec);
                invalidated = rec.CrewEndStatesResolved;
                if (!invalidated)
                {
                    // Population declined to answer after all — keep the old verdict rather
                    // than leaving the recording permanently unresolved.
                    ParsekLog.Verbose(Tag,
                        CrewEndStateStaleAfterTerminalStampKey +
                        $": kept {savedStates.Count} end state(s) on recording " +
                        $"'{rec.RecordingId ?? "(null)"}' — re-inference against " +
                        $"{updated.Value} produced no answer (context={context ?? "(none)"})");
                    return false;
                }

                ParsekLog.Info(Tag,
                    CrewEndStateStaleAfterTerminalStampKey +
                    $": recording='{rec.RecordingId ?? "(null)"}' ({rec.VesselName ?? "(null)"}) " +
                    $"terminal {previous?.ToString() ?? "null"}->{updated.Value} — dropped " +
                    $"{savedStates.Count} end state(s) inferred against the old verdict and " +
                    $"re-inferred {rec.CrewEndStates?.Count ?? 0} " +
                    $"(context={context ?? "(none)"})");
                return true;
            }
            finally
            {
                if (!invalidated)
                {
                    rec.CrewEndStates = savedStates;
                    rec.CrewEndStatesResolved = savedResolved;
                }
            }
        }

        // ────────────────────────────────────────────────────────
        // Crew death respawn policy (stock Difficulty.MissingCrewsRespawn / RespawnTimer)
        // ────────────────────────────────────────────────────────

        /// <summary>Reads the live stock crew respawn policy. See
        /// <see cref="CrewRespawnPolicyProviderForTesting"/>.</summary>
        internal delegate bool CrewRespawnPolicyReader(out bool respawns, out double timerSeconds);

        /// <summary>Reads one kerbal's stock roster respawn state: true when the roster holds
        /// the kerbal as Missing, with stock's respawn instant <c>UTaR</c>.</summary>
        internal delegate bool MissingRespawnReader(string kerbalName, out double utar);

        /// <summary>
        /// True when stock's roster holds <paramref name="kerbalName"/> as Missing, with its
        /// respawn instant: stock started the respawn period at the death
        /// (<c>StartRespawnPeriod</c>, only with respawn on), and <c>UTaR</c> is the death
        /// plus the timer as it stood then. False with no roster (headless host).
        /// </summary>
        internal static bool TryReadMissingRespawnUT(string kerbalName, out double utar)
        {
            var provider = MissingRespawnProviderForTesting;
            if (provider != null)
                return provider(kerbalName, out utar);
            try
            {
                return ReadMissingRespawnUTCore(kerbalName, out utar);
            }
            catch (Exception)
            {
                utar = double.NaN;
                return false;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool ReadMissingRespawnUTCore(string kerbalName, out double utar)
        {
            utar = double.NaN;
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null || string.IsNullOrEmpty(kerbalName))
                return false;
            ProtoCrewMember pcm = roster[kerbalName];
            if (pcm == null || pcm.rosterStatus != ProtoCrewMember.RosterStatus.Missing)
                return false;
            utar = pcm.UTaR;
            return !double.IsNaN(utar) && !double.IsInfinity(utar);
        }

        /// <summary>
        /// Career settings audit 2026-11-04 section 3.6: the respawn timer a recorded death
        /// stamps is stock's own decision at the death, read from the roster, never the live
        /// slider at commit (the difficulty dialog is reachable from the flight pause menu, so
        /// the timer can change between the death and the commit). Pure over
        /// <paramref name="readMissing"/>: when any dead kerbal is Missing in the roster the
        /// death respawns, and the timer is the longest <c>UTaR - deathUT</c> among them
        /// (never below 0), so the respawn instant is stock's own. False when no dead kerbal
        /// is Missing: the caller falls back to the live policy.
        /// </summary>
        internal static bool TryResolveRespawnStampFromRoster(
            IEnumerable<string> deadNames, double deathUT, MissingRespawnReader readMissing,
            out double respawnSeconds, out string evidence)
        {
            respawnSeconds = double.NaN;
            evidence = null;
            if (deadNames == null || readMissing == null || double.IsNaN(deathUT))
                return false;
            foreach (string name in deadNames)
            {
                double utar;
                if (!readMissing(name, out utar))
                    continue;
                double seconds = Math.Max(0.0, utar - deathUT);
                if (double.IsNaN(respawnSeconds) || seconds > respawnSeconds)
                {
                    respawnSeconds = seconds;
                    evidence = name + " Missing until UTaR=" + utar.ToString("R", CultureInfo.InvariantCulture);
                }
            }
            return !double.IsNaN(respawnSeconds);
        }

        /// <summary>
        /// The live stock crew respawn policy: <c>Difficulty.MissingCrewsRespawn</c> and
        /// <c>Difficulty.RespawnTimer</c> (seconds). Stock's crew death (decompiled
        /// <c>Part</c> death path) calls <c>Die()</c> and then, only when the flag is on,
        /// <c>StartRespawnPeriod()</c> (Missing until death + RespawnTimer, then
        /// Available). False when no game is loaded (null-guarded).
        /// </summary>
        internal static bool TryReadStockCrewRespawnPolicy(out bool respawns, out double timerSeconds)
        {
            var provider = CrewRespawnPolicyProviderForTesting;
            if (provider != null)
                return provider(out respawns, out timerSeconds);
            try
            {
                return ReadStockCrewRespawnPolicyCore(out respawns, out timerSeconds);
            }
            catch (Exception)
            {
                // Headless host (xUnit / mono) where HighLogic cannot initialise.
                respawns = false;
                timerSeconds = double.NaN;
                return false;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool ReadStockCrewRespawnPolicyCore(out bool respawns, out double timerSeconds)
        {
            respawns = false;
            timerSeconds = double.NaN;
            var difficulty = HighLogic.CurrentGame?.Parameters?.Difficulty;
            if (difficulty == null)
                return false;
            respawns = difficulty.MissingCrewsRespawn;
            timerSeconds = difficulty.RespawnTimer;
            return true;
        }

        /// <summary>
        /// Who was lost with the ship <paramref name="rec"/> left in the world, pipe-separated:
        /// everybody in <paramref name="crewAboard"/> (stock reports the end of a vessel before it
        /// kills the crew) and the kerbals the recording names whom <paramref name="isLost"/> already
        /// counts as dead or missing (they died in a part that went first). One who left the ship
        /// alive is neither. A stand-in goes by his own name, as his crew row does. Empty when nobody was. Pure.
        /// </summary>
        internal static string LostCrewNames(Recording rec, IEnumerable<string> crewAboard, Func<string, bool> isLost)
        {
            var names = new List<string>();
            foreach (string name in crewAboard ?? new string[0])
                if (!string.IsNullOrEmpty(name) && !names.Contains(name)) names.Add(name);
            var recorded = new List<string>(ExtractRawCrewFromRecording(rec));
            foreach (CrewSeat seat in ReadCrewSeats(rec)) recorded.Add(seat.Flier);
            if (rec?.CrewEndStates != null) recorded.AddRange(rec.CrewEndStates.Keys);
            foreach (string name in recorded)
                if (!string.IsNullOrEmpty(name) && !names.Contains(name) && isLost(name)) names.Add(name);
            return string.Join("|", names);
        }

        internal static Func<string, bool> RosterLossProbeForTesting;

        /// <summary>Live <c>isLost</c> of <see cref="LostCrewNames"/>: Dead or Missing in the roster.</summary>
        internal static bool IsLostInRoster(string kerbalName)
        {
            if (RosterLossProbeForTesting != null)
                return RosterLossProbeForTesting(kerbalName);
            try
            {
                return IsLostInRosterCore(kerbalName);
            }
            catch (Exception)
            {
                // Headless host (xUnit / mono) where HighLogic cannot initialise.
                return false;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool IsLostInRosterCore(string kerbalName)
        {
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            ProtoCrewMember pcm = roster != null && roster.Exists(kerbalName) ? roster[kerbalName] : null;
            return pcm != null && (pcm.rosterStatus == ProtoCrewMember.RosterStatus.Dead
                || pcm.rosterStatus == ProtoCrewMember.RosterStatus.Missing);
        }

        /// <summary>
        /// Owner ruling S8 (2026-09-26): a recorded crew death follows the stock respawn
        /// policy AS IT STOOD AT THE DEATH. Stamps the live policy onto
        /// <paramref name="rec"/> the first time its end states record a death, and never
        /// again: a stamp already present is kept (a re-inference after a terminal re-stamp,
        /// a merge that carried the absorbed segment's stamp), so a difficulty edit after
        /// the death does not rewrite it. With no readable game the recording stays
        /// unstamped and its deaths stay permanent. Returns true when a stamp was written.
        /// </summary>
        internal static bool StampCrewDeathRespawnPolicy(Recording rec, int deadCount)
        {
            if (rec == null || deadCount <= 0) return false;
            if (rec.CrewDeathRespawns.HasValue)
            {
                ParsekLog.Verbose(Tag,
                    $"Crew death respawn policy kept: recording='{rec.RecordingId}' " +
                    $"respawn={rec.CrewDeathRespawns.Value} " +
                    $"timer={rec.CrewDeathRespawnSeconds.ToString("R", CultureInfo.InvariantCulture)} " +
                    "(stamped at the first recorded death)");
                return false;
            }

            bool respawns;
            double timerSeconds;
            string rosterEvidence;
            if (TryResolveRespawnStampFromRoster(DeadCrewNames(rec), rec.EndUT,
                    TryReadMissingRespawnUT, out timerSeconds, out rosterEvidence))
            {
                rec.CrewDeathRespawns = true;
                rec.CrewDeathRespawnSeconds = timerSeconds;
                ParsekLog.Info(Tag,
                    $"Crew death respawn policy stamped from the roster: recording='{rec.RecordingId}' " +
                    $"({rec.VesselName}) deadCrew={deadCount.ToString(CultureInfo.InvariantCulture)} " +
                    $"respawn=True timer={timerSeconds.ToString("R", CultureInfo.InvariantCulture)} " +
                    $"({rosterEvidence}; stock's own respawn instant, whatever the slider reads now)");
                return true;
            }
            if (!TryReadStockCrewRespawnPolicy(out respawns, out timerSeconds))
            {
                ParsekLog.Verbose(Tag,
                    $"Crew death respawn policy not stamped: recording='{rec.RecordingId}' " +
                    $"deadCrew={deadCount.ToString(CultureInfo.InvariantCulture)} - no game difficulty " +
                    "readable; the death stays permanent");
                return false;
            }

            rec.CrewDeathRespawns = respawns;
            rec.CrewDeathRespawnSeconds = timerSeconds;
            ParsekLog.Info(Tag,
                $"Crew death respawn policy stamped: recording='{rec.RecordingId}' " +
                $"({rec.VesselName}) deadCrew={deadCount.ToString(CultureInfo.InvariantCulture)} " +
                $"respawn={respawns} timer={timerSeconds.ToString("R", CultureInfo.InvariantCulture)}");
            return true;
        }

        private static IEnumerable<string> DeadCrewNames(Recording rec)
        {
            if (rec?.CrewEndStates == null)
                yield break;
            foreach (KeyValuePair<string, KerbalEndState> kv in rec.CrewEndStates)
                if (kv.Value == KerbalEndState.Dead)
                    foreach (string flier in WhoSatInSeatOf(rec, kv.Key))
                        yield return flier;
        }

        /// <summary>
        /// The instant a recorded death releases its kerbal under the stamped respawn
        /// policy: <paramref name="deathUT"/> + <paramref name="respawnSeconds"/> when the
        /// policy was stamped ON with a usable timer, else NaN (a permanent death).
        /// <paramref name="reason"/> names the decision for the walk's log line. Pure.
        /// </summary>
        internal static double ResolveDeathRespawnUT(
            bool? respawns, double respawnSeconds, double deathUT, out string reason)
        {
            if (!respawns.HasValue)
            {
                reason = "no respawn policy stamped at the death";
                return double.NaN;
            }
            if (!respawns.Value)
            {
                reason = "stock crew respawn was off at the death";
                return double.NaN;
            }
            if (double.IsNaN(respawnSeconds) || double.IsInfinity(respawnSeconds) || respawnSeconds < 0.0)
            {
                reason = "stamped respawn timer is not usable";
                return double.NaN;
            }
            if (double.IsNaN(deathUT) || double.IsInfinity(deathUT))
            {
                reason = "death UT is not usable";
                return double.NaN;
            }
            reason = "stock crew respawn was on at the death";
            return deathUT + respawnSeconds;
        }

        /// <summary>
        /// Populates CrewEndStates on a recording by extracting crew from the
        /// ghost visual snapshot (start-of-recording crew roster) and inferring
        /// each crew member's end state.
        /// </summary>
        internal static void PopulateCrewEndStates(Recording rec, RecordingTree ownerTree = null)
        {
            if (rec == null)
            {
                ParsekLog.Verbose(Tag, "PopulateCrewEndStates: null recording -- skipping");
                return;
            }

            bool hasStartCrewSource = HasStartCrewSource(rec);

            // Extract starting crew from ghost visual snapshot (recording-start state)
            var startingCrew = CrewReservationManager.ExtractCrewFromSnapshot(rec.GhostVisualSnapshot);

            // EVA kerbals: the vessel IS the kerbal. Snapshot crew extraction returns
            // empty because EVA ConfigNode structure has no PART/crew values.
            // Fall back to the EvaCrewName field set at branch time.
            if (startingCrew.Count == 0 && !string.IsNullOrEmpty(rec.EvaCrewName))
                startingCrew.Add(rec.EvaCrewName);

            if (startingCrew.Count == 0)
            {
                if (!hasStartCrewSource)
                {
                    ParsekLog.Verbose(Tag,
                        $"PopulateCrewEndStates: recording='{rec.VesselName}' (id={rec.RecordingId}) " +
                        "has no start crew source -- leaving unresolved");
                    return;
                }

                rec.CrewEndStatesResolved = true;
                ParsekLog.Verbose(Tag,
                    $"PopulateCrewEndStates: recording='{rec.VesselName}' (id={rec.RecordingId}) " +
                    "has no crew in ghost snapshot -- resolved");
                return;
            }

            // Reverse-map stand-in names back to originals (#254). The recording snapshot
            // may contain stand-in kerbals (e.g., Leia instead of Jeb) if a prior recording
            // committed and swapped crew on the live vessel. The end states, and the crew rows
            // made from them, are keyed by the owner of the seat; who sat there comes from the
            // seat record (ReadCrewSeats), and his crew row and his hold are his own.
            var replacements = CrewReservationManager.CrewReplacements;
            ReverseMapCrewNames(startingCrew, replacements, rec.VesselName);

            // Extract end-of-recording crew from vessel snapshot (if available)
            var endCrew = CrewReservationManager.ExtractCrewFromSnapshot(rec.VesselSnapshot);
            ReverseMapCrewNames(endCrew, replacements, null);
            var endCrewSet = new HashSet<string>(endCrew);
            bool useGhostOnlyChainHandoffFallback = ShouldUseGhostOnlyChainHandoffEndState(rec);
            // The tree that owns the recording: a commit preview passes its pending tree, whose
            // split branch points are not committed yet.
            HashSet<string> breakupSeats;
            RecordingTree crewTree = ownerTree ?? RecordingStore.FindCommittedTreeById(rec.TreeId);
            HashSet<string> carriedAway = CollectCrewCarriedAwayBySplit(
                rec, crewTree, replacements,
                out breakupSeats);
            // Split rule version 4 (design-split-rule-v4.md 5.4): an old tip a later flight
            // extended keeps its terminal fields as commit evidence, not an ending, so its crew
            // read as a chain middle's (no terminal: Unknown), never Aboard from the kept terminal.
            TerminalState? endTerminal = rec.TerminalStateValue;
            HashSet<string> recordedDeaths = null;
            if (crewTree?.Recordings != null && SplitRuleV4.IsLinkedOldTip(rec, crewTree.Recordings.Values))
            {
                endTerminal = null;
                if (IsTakenOverPredictedEnding(rec))
                    recordedDeaths = CollectRecordedCrewDeaths(rec, crewTree);
                ParsekLog.Verbose(Tag,
                    $"PopulateCrewEndStates: recording='{rec.RecordingId}' is a split rules v4 old tip a later " +
                    "flight extended - its kept terminal is commit evidence, crew read as a chain middle's");
            }

            // Owner ruling Q6b: where each kerbal sat. The end snapshot names his last seat; a
            // kerbal it does not list keeps his start seat. A seat a breakup piece took is not
            // on this vessel any more, whatever an older end snapshot says, and a part KSP
            // destroyed is a death for the kerbal in it.
            Dictionary<string, uint> startSeats = ExtractCrewPartPids(rec.GhostVisualSnapshot, replacements);
            Dictionary<string, uint> endSeats = ExtractCrewPartPids(rec.VesselSnapshot, replacements);
            HashSet<uint> destroyedParts = CollectDestroyedPartPids(rec);
            // The crew stock recovered with the vessel (read from the recovered vessel at the
            // recovery, when the end snapshot that names the last seats was dropped): a kerbal
            // stock recovered is Recovered whatever his start seat says.
            HashSet<string> stockRecovered = null;
            if (rec.TerminalStateValue == TerminalState.Recovered && rec.RecoveredCrewNames != null)
            {
                var recoveredList = new List<string>(rec.RecoveredCrewNames);
                ReverseMapCrewNames(recoveredList, replacements, null);
                stockRecovered = new HashSet<string>(recoveredList);
            }
            for (int i = 0; i < startingCrew.Count; i++)
            {
                string name = startingCrew[i];
                uint endSeat;
                if (endSeats.TryGetValue(name, out endSeat) && endSeat != 0
                    && breakupSeats.Contains(CrewSeatKey(name, endSeat))
                    && endCrewSet.Remove(name))
                {
                    ParsekLog.Verbose(Tag,
                        $"PopulateCrewEndStates: crew='{name}' part={endSeat.ToString(CultureInfo.InvariantCulture)} " +
                        $"recording='{rec.RecordingId}' was carried away by a breakup piece -- the end " +
                        "snapshot predates the breakup, the piece's recording holds him");
                }
            }
            // No end snapshot: the surviving-remnant inference keeps the crew aboard rather than
            // reading "absent from a snapshot that does not exist" as lost.
            HashSet<string> inferenceEndCrew = rec.VesselSnapshot != null ? endCrewSet : null;

            rec.CrewEndStates = new Dictionary<string, KerbalEndState>();
            int aboardCount = 0, deadCount = 0, recoveredCount = 0, unknownCount = 0;

            for (int i = 0; i < startingCrew.Count; i++)
            {
                string name = startingCrew[i];
                uint seat;
                if (!endSeats.TryGetValue(name, out seat) || !endCrewSet.Contains(name))
                    startSeats.TryGetValue(name, out seat);
                bool partDestroyed = seat != 0 && destroyedParts.Contains(seat);
                if (partDestroyed && stockRecovered != null && stockRecovered.Contains(name))
                {
                    partDestroyed = false;
                    ParsekLog.Verbose(Tag,
                        $"PopulateCrewEndStates: crew='{name}' part={seat.ToString(CultureInfo.InvariantCulture)} " +
                        $"recording='{rec.RecordingId}' start seat was destroyed, but stock recovered him " +
                        "with the vessel (he left that part before it died)");
                }
                if (partDestroyed)
                {
                    ParsekLog.Verbose(Tag,
                        $"PopulateCrewEndStates: crew='{name}' part={seat.ToString(CultureInfo.InvariantCulture)} " +
                        $"recording='{rec.RecordingId}' sat in a part KSP destroyed");
                }
                var state = useGhostOnlyChainHandoffFallback
                    ? InferGhostOnlyChainHandoffEndState(endTerminal)
                    : InferCrewEndState(name, endTerminal, inferenceEndCrew,
                        rec.TerminalRemnantSurvives, partDestroyed);
                if (recordedDeaths != null && state != KerbalEndState.Dead && recordedDeaths.Contains(name))
                {
                    // A linked old tip reads its crew as a chain middle's, but a death the
                    // recording itself carries (his part destroyed, or gone from the end snapshot
                    // with no split child taking him) happened before the seam and stays.
                    ParsekLog.Verbose(Tag,
                        $"PopulateCrewEndStates: crew='{name}' recording='{rec.RecordingId}' linked old tip " +
                        $"was {state} -> Dead (the recording carries his death before its seam)");
                    state = KerbalEndState.Dead;
                }
                state = ApplySplitDeparture(name, state, endCrewSet, carriedAway, rec.RecordingId);
                state = ApplyTakenOutAlive(name, state, endCrewSet, rec.CrewTakenOutAlive, rec.RecordingId);
                rec.CrewEndStates[name] = state;

                switch (state)
                {
                    case KerbalEndState.Aboard: aboardCount++; break;
                    case KerbalEndState.Dead: deadCount++; break;
                    case KerbalEndState.Recovered: recoveredCount++; break;
                    case KerbalEndState.Unknown: unknownCount++; break;
                }
            }

            ParsekLog.Info(Tag,
                $"PopulateCrewEndStates: recording='{rec.VesselName}' (id={rec.RecordingId}) " +
                $"crew={startingCrew.Count} aboard={aboardCount} dead={deadCount} " +
                $"recovered={recoveredCount} unknown={unknownCount}");
            rec.CrewEndStatesResolved = true;
            StampCrewDeathRespawnPolicy(rec, deadCount);
        }

        /// <summary>
        /// Batch overload: populates CrewEndStates on all recordings in a list.
        /// Skips recordings that already have CrewEndStates populated.
        /// </summary>
        internal static void PopulateCrewEndStates(List<Recording> recordings)
        {
            if (recordings == null)
            {
                ParsekLog.Verbose(Tag, "PopulateCrewEndStates(batch): null list -- skipping");
                return;
            }

            int populated = 0;
            int skipped = 0;

            for (int i = 0; i < recordings.Count; i++)
            {
                var rec = recordings[i];
                if (rec.CrewEndStatesResolved || rec.CrewEndStates != null)
                {
                    skipped++;
                    continue;
                }
                PopulateCrewEndStates(rec);
                if (rec.CrewEndStates != null)
                    populated++;
            }

            ParsekLog.Info(Tag,
                $"PopulateCrewEndStates(batch): processed={recordings.Count} populated={populated} skipped={skipped}");
        }

        // ────────────────────────────────────────────────────────
        // Chain and reservation helpers (instance — access module state)
        // ────────────────────────────────────────────────────────

        /// <summary>
        /// Whether <paramref name="rec"/> holds a predicted ending a link took over and dropped
        /// (design-split-rule-v4.md 5.4, owner ruling Q1b): a predicted, predictable terminal kept as
        /// commit evidence with no predicted tail left past its last flown instant. Only such a
        /// linked old tip lost a forecast that decided its crew's fate, so only it re-reads the
        /// deaths the recording itself carries (<see cref="CollectRecordedCrewDeaths"/>); an ordinary
        /// chain middle keeps the chain middle's read. Pure.
        /// </summary>
        internal static bool IsTakenOverPredictedEnding(Recording rec)
        {
            return rec != null && rec.TerminalPredicted
                && Recording.IsPredictableTerminal(rec.TerminalStateValue)
                && !PredictedEndingTakeover.HasPredictedTailPast(rec, SplitRuleV4.CommitEndOf(rec));
        }

        /// <summary>
        /// The kerbals of <paramref name="rec"/>'s start crew (slot owner names, as the crew end
        /// states key them) whose death the recording itself carries, independent of its ending,
        /// read from its end snapshot: he is gone from it, no split child carried him away and no mod took him out alive, or
        /// the part it names as his seat was destroyed (owner ruling Q6b). With no end snapshot
        /// nothing is read: the start seat says nothing about where he sat when a part died (he
        /// may have moved), so no death is inferred from it. A death decided only by the ending
        /// (a crash with the crew still aboard) is not in the set. Read for an old tip whose
        /// predicted ending a link dropped (<see cref="IsTakenOverPredictedEnding"/>), whose ending
        /// is commit evidence and decides nobody's fate. An EVA recording carries none.
        /// </summary>
        internal static HashSet<string> CollectRecordedCrewDeaths(Recording rec, RecordingTree crewTree)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if (rec == null || !string.IsNullOrEmpty(rec.EvaCrewName) || rec.VesselSnapshot == null)
                return result;
            var startingCrew = CrewReservationManager.ExtractCrewFromSnapshot(rec.GhostVisualSnapshot);
            if (startingCrew.Count == 0)
                return result;
            var replacements = CrewReservationManager.CrewReplacements;
            ReverseMapCrewNames(startingCrew, replacements, rec.VesselName);
            var endCrew = CrewReservationManager.ExtractCrewFromSnapshot(rec.VesselSnapshot);
            ReverseMapCrewNames(endCrew, replacements, null);
            var endCrewSet = new HashSet<string>(endCrew);
            HashSet<string> breakupSeats;
            HashSet<string> carriedAway = CollectCrewCarriedAwayBySplit(
                rec, crewTree ?? RecordingStore.FindCommittedTreeById(rec.TreeId), replacements, out breakupSeats);
            Dictionary<string, uint> endSeats = ExtractCrewPartPids(rec.VesselSnapshot, replacements);
            HashSet<uint> destroyedParts = CollectDestroyedPartPids(rec);
            for (int i = 0; i < startingCrew.Count; i++)
            {
                string name = startingCrew[i];
                uint endSeat;
                if (endSeats.TryGetValue(name, out endSeat) && endSeat != 0
                    && breakupSeats.Contains(CrewSeatKey(name, endSeat)))
                    endCrewSet.Remove(name);
            }
            for (int i = 0; i < startingCrew.Count; i++)
            {
                string name = startingCrew[i];
                if (!endCrewSet.Contains(name))
                {
                    if (!carriedAway.Contains(name) && !CrewTakenOutList.Contains(rec.CrewTakenOutAlive, name))
                        result.Add(name);
                    continue;
                }
                uint seat;
                if (endSeats.TryGetValue(name, out seat) && seat != 0 && destroyedParts.Contains(seat))
                    result.Add(name);
            }
            return result;
        }

        /// <summary>
        /// How the kerbal of seat owner <paramref name="owner"/> stands now, where the recording
        /// stores <paramref name="stored"/> for him. The two differ only for a predicted crash
        /// another ship called off by taking the craft along in a flight nothing committed
        /// (<see cref="PredictedTouchdownStockFate.IsMergedAwayCrash"/>): the forecast crash killed
        /// nobody, so its Dead read Aboard. A death the recording carries by itself stays: gone
        /// from the end snapshot, or his part destroyed (<see cref="CollectRecordedCrewDeaths"/>;
        /// with no end snapshot his start seat decides, so a doubt keeps him dead). The recording is
        /// not changed: when a load takes the merge back, the stored answer counts again.
        /// </summary>
        internal static KerbalEndState CrewEndStateNow(Recording rec, string owner, KerbalEndState stored)
        {
            if (stored != KerbalEndState.Dead || !PredictedTouchdownStockFate.IsMergedAwayCrash(rec))
                return stored;
            if (rec.VesselSnapshot == null)
            {
                Dictionary<string, uint> startSeats = ExtractCrewPartPids(
                    rec.GhostVisualSnapshot, CrewReservationManager.CrewReplacements);
                return startSeats.TryGetValue(owner, out uint seat) && seat != 0
                    && CollectDestroyedPartPids(rec).Contains(seat)
                    ? stored : KerbalEndState.Aboard;
            }
            return CollectRecordedCrewDeaths(rec, null).Contains(owner) ? stored : KerbalEndState.Aboard;
        }

        internal static bool ShouldUseGhostOnlyChainHandoffEndState(Recording rec)
        {
            return rec != null
                && !string.IsNullOrEmpty(rec.ChainId)
                && rec.VesselSnapshot == null
                && (rec.GhostVisualSnapshot != null || !string.IsNullOrEmpty(rec.EvaCrewName))
                && (!rec.TerminalStateValue.HasValue
                    || rec.TerminalStateValue == TerminalState.Boarded
                    // A predicted crash takes the handoff's Dead like a confirmed one (owner
                    // ruling Q6c); only a surviving remnant (Q6b) is decided per part.
                    || (rec.TerminalStateValue == TerminalState.Destroyed && !rec.TerminalRemnantSurvives)
                    || rec.TerminalStateValue == TerminalState.Recovered);
        }

        internal static KerbalEndState InferGhostOnlyChainHandoffEndState(TerminalState? terminalState)
        {
            // Ghost-only chain segments end at an internal handoff, not at a final
            // spawn/resolution point. Keep their reservation finite so later committed
            // segments extend the chain instead of inheriting an indefinite Unknown.
            return terminalState == TerminalState.Destroyed
                ? KerbalEndState.Dead
                : KerbalEndState.Recovered;
        }
    }
}
