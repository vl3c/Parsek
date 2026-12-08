using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Revert epochs and the revert undo (design-vessel-and-mission-names.md 7.6, ruling 5):
    /// a stock rename made inside a flight the player then reverts is cancelled with it, a
    /// Parsek rename always survives, and rewinds / F9 keep every rename.
    ///
    /// <para>A flight epoch is the span the stock Revert button would cancel. Stock rebuilds
    /// <c>FlightDriver.PostInitState</c> in <c>FlightDriver.PostInit</c> on every flight
    /// start, just before <c>onFlightReady</c>, and both revert buttons go back to it (or to
    /// the pre-launch state of that same flight), so the epoch moves exactly when that
    /// object changes (<see cref="NoteFlightReady"/>). A Re-Fly attempt start moves it too:
    /// Discard Re-fly and Retry cancel the attempt the way a revert cancels a flight.</para>
    ///
    /// <para>Every decision pushes an undo entry (full copy of the decision it replaced, or
    /// none, plus the added decision's seq) onto its epoch. Only the current epoch can be
    /// cancelled, so a bump drops the older entries. Memory only: a revert never crosses a
    /// cold load.</para>
    /// </summary>
    internal static partial class VesselNameStore
    {
        /// <summary>One decision recorded during a flight epoch, as the undo needs it.</summary>
        internal sealed class UndoEntry
        {
            internal int Epoch;
            internal VesselNameSource Source;
            internal long AddedSeq;
            internal string AddedName;
            /// <summary>The decision the added one replaced, as it was before (null: none).</summary>
            internal VesselNameDecision ReplacedCopy;
        }

        /// <summary>What one undo did, for its summary line and the tests.</summary>
        internal struct UndoResult
        {
            internal int Entries;
            internal int Undone;
            internal int KeptParsekRename;
            internal int KeptReplacedLater;
            /// <summary>Rows (name or type) a stock entry set that a later decision carried on, undone alone.</summary>
            internal int RowsUndone;
            internal int LegsRestored;
        }

        private static readonly List<UndoEntry> undoEntries = new List<UndoEntry>();
        private static object lastPostInitState;
        // The Re-Fly session whose attempt started the current epoch, or null.
        private static string reFlyEpochSessionId;

        /// <summary>
        /// The session id of the live Re-Fly marker, or null (production:
        /// <c>ParsekScenario.Instance.ActiveReFlySessionMarker</c>). Test seam.
        /// </summary>
        internal static Func<string> ActiveReFlySessionIdProviderForTesting;

        internal static string ReFlyEpochSessionId => reFlyEpochSessionId;

        /// <summary>The current flight epoch (memory only; starts at 0 each session).</summary>
        internal static int FlightEpoch { get; private set; }

        internal static IReadOnlyList<UndoEntry> UndoEntries => undoEntries;

        /// <summary>
        /// The epoch moves when stock's revert target is a different object than at the
        /// previous <c>onFlightReady</c>. A null target never moves it. Pure.
        /// </summary>
        internal static bool ShouldBumpFlightEpoch(object lastPostInitState, object currentPostInitState)
            => currentPostInitState != null && !ReferenceEquals(lastPostInitState, currentPostInitState);

        /// <summary>
        /// <c>onFlightReady</c> hook: bumps the epoch when <paramref name="postInitState"/>
        /// (<c>FlightDriver.PostInitState</c>) changed. True when it bumped.
        /// </summary>
        internal static bool NoteFlightReady(object postInitState)
        {
            // A Re-Fly attempt's epoch spans every flight entry inside the attempt (F9, a Tracking
            // Station round trip): Discard / Retry cancel the whole attempt (ruling 8), and stock
            // rebuilds PostInitState on each of those entries.
            if (reFlyEpochSessionId != null)
            {
                string active = ReadActiveReFlySessionId();
                if (string.Equals(active, reFlyEpochSessionId, StringComparison.Ordinal))
                {
                    if (postInitState != null) lastPostInitState = postInitState;
                    ParsekLog.Verbose(Tag, "Flight epoch kept at " + FlightEpoch.ToString(CultureInfo.InvariantCulture) +
                        " on flight ready: inside Re-Fly attempt sess=" + reFlyEpochSessionId);
                    return false;
                }
                ParsekLog.Verbose(Tag, "Re-Fly attempt epoch ended (sess=" + reFlyEpochSessionId +
                    " no longer active, live=" + (active ?? "<none>") + ")");
                reFlyEpochSessionId = null;
            }
            if (!ShouldBumpFlightEpoch(lastPostInitState, postInitState))
            {
                ParsekLog.Verbose(Tag, "Flight epoch kept at " + FlightEpoch.ToString(CultureInfo.InvariantCulture) +
                    " on flight ready (" + (postInitState == null ? "no revert target" : "same revert target") + ")");
                return false;
            }
            lastPostInitState = postInitState;
            BumpFlightEpoch("flight-ready:new-revert-target");
            return true;
        }

        /// <summary>
        /// Starts the epoch of a Re-Fly attempt (end of the post-load strip): it lasts until the
        /// attempt ends (merge, Discard Re-fly, Retry, the marker cleared), whatever flight
        /// entries happen inside it.
        /// </summary>
        internal static void BeginReFlyAttemptEpoch(string sessionId)
        {
            BumpFlightEpoch("refly-attempt-start sess=" + (sessionId ?? "<none>"));
            reFlyEpochSessionId = string.IsNullOrEmpty(sessionId) ? null : sessionId;
        }

        private static string ReadActiveReFlySessionId()
        {
            Func<string> provider = ActiveReFlySessionIdProviderForTesting;
            if (provider != null) return provider();
            try
            {
                ParsekScenario scenario = ParsekScenario.Instance;
                return ReferenceEquals(scenario, null) ? null : scenario.ActiveReFlySessionMarker?.SessionId;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Starts a new flight epoch and drops the undo entries of every older one.</summary>
        internal static void BumpFlightEpoch(string reason)
        {
            reFlyEpochSessionId = null;
            unchecked { FlightEpoch++; }
            int dropped = undoEntries.RemoveAll(e => e.Epoch != FlightEpoch);
            ParsekLog.Info(Tag, "Flight epoch -> " + FlightEpoch.ToString(CultureInfo.InvariantCulture) +
                " reason=" + (reason ?? "<none>") + " droppedUndoEntries=" + dropped.ToString(CultureInfo.InvariantCulture));
        }

        private static void PushUndoEntry(VesselNameSource source, VesselNameDecision added, VesselNameDecision replacedCopy)
        {
            undoEntries.Add(new UndoEntry
            {
                Epoch = FlightEpoch,
                Source = source,
                AddedSeq = added.Seq,
                AddedName = added.Name,
                ReplacedCopy = replacedCopy,
            });
        }

        /// <summary>A deep copy of a decision (every set and list copied).</summary>
        internal static VesselNameDecision CloneDecision(VesselNameDecision d)
        {
            if (d == null) return null;
            var c = new VesselNameDecision
            {
                Seq = d.Seq,
                Name = d.Name,
                Source = d.Source,
                DecidedUT = d.DecidedUT,
                FlightEpoch = d.FlightEpoch,
                NameChosen = d.NameChosen,
                NameRowSeq = d.NameRowSeq,
                TypeRow = CloneTypeRow(d.TypeRow),
            };
            c.Guids.AddRange(d.Guids);
            c.PriorNames.AddRange(d.PriorNames);
            foreach (string id in d.CoveredLegIds) c.CoveredLegIds.Add(id);
            foreach (string id in d.UncoveredLegIds) c.UncoveredLegIds.Add(id);
            foreach (KeyValuePair<string, string> kv in d.CapturedNames) c.CapturedNames[kv.Key] = kv.Value;
            return c;
        }

        private static VesselNameDecision FindBySeq(long seq)
        {
            for (int i = 0; i < decisions.Count; i++)
                if (decisions[i].Seq == seq) return decisions[i];
            return null;
        }

        private static void RemoveDecision(VesselNameDecision d)
        {
            decisions.Remove(d);
            var stale = new List<string>();
            foreach (KeyValuePair<string, VesselNameDecision> kv in byGuid)
                if (ReferenceEquals(kv.Value, d)) stale.Add(kv.Key);
            foreach (string g in stale) byGuid.Remove(g);
        }

        /// <summary>
        /// Undoes the current epoch (a stock revert, Discard Re-fly or a Re-Fly Retry cancelled
        /// it) over the live recordings. Never throws.
        /// </summary>
        internal static UndoResult UndoCurrentFlightEpoch(string reason)
        {
            try
            {
                VesselIdentity.Resolution res = null;
                if (HasCurrentEpochStockEntries())
                {
                    List<RecordingTree> trees = GatherTrees();
                    res = ResolveUniverse(trees, GatherLoose(trees));
                }
                UndoResult r = UndoEpoch(FlightEpoch, res, reason);
                // A cancelled Re-Fly attempt is over (a Retry starts a new one at its strip).
                reFlyEpochSessionId = null;
                return r;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Revert undo (" + (reason ?? "<none>") + ") threw: " +
                    ex.GetType().Name + ": " + ex.Message);
                return default;
            }
        }

        private static bool HasCurrentEpochStockEntries()
        {
            for (int i = 0; i < undoEntries.Count; i++)
                if (undoEntries[i].Epoch == FlightEpoch && undoEntries[i].Source != VesselNameSource.ParsekRename)
                    return true;
            return false;
        }

        /// <summary>
        /// Walks <paramref name="epoch"/>'s entries newest first. A ParsekRename entry stays. A
        /// stock entry whose added decision is no longer current undoes only the rows of it a
        /// later decision carried on (a type-only choice keeps the name row it replaced, a
        /// name-only choice the type row; <see cref="UndoRowsCarriedOn"/>), keeping the rows the
        /// later decision set; with no such row it stays. Otherwise the added decision is removed and the
        /// decision it replaced comes back exactly as it was (coverage sets included), and a row of it
        /// another decision carried on (one that took a guid the identity no longer has, a ship that
        /// split off) is undone the same way; a guid
        /// another current decision holds now stays with that one. The legs the removed decision
        /// had renamed get their own captured name back, then the apply pass over
        /// <paramref name="res"/> (null: no recordings to touch) re-applies what is current.
        /// The epoch's entries are consumed.
        /// </summary>
        internal static UndoResult UndoEpoch(int epoch, VesselIdentity.Resolution res, string reason)
        {
            var result = new UndoResult();
            var legRestores = new List<KeyValuePair<string, KeyValuePair<string, string>>>();
            for (int i = undoEntries.Count - 1; i >= 0; i--)
            {
                UndoEntry e = undoEntries[i];
                if (e.Epoch != epoch) continue;
                result.Entries++;
                if (e.Source == VesselNameSource.ParsekRename)
                {
                    result.KeptParsekRename++;
                    continue;
                }
                VesselNameDecision added = FindBySeq(e.AddedSeq);
                if (added == null)
                {
                    // A later decision replaced it but may carry one of its rows on (a type-only
                    // choice copies the name row, a name-only choice the type row): undo exactly
                    // those rows.
                    int rows = UndoRowsCarriedOn(e, legRestores);
                    if (rows > 0)
                    {
                        result.RowsUndone += rows;
                        continue;
                    }
                    result.KeptReplacedLater++;
                    ParsekLog.Info(Tag, "Revert undo kept: stock decision seq=" +
                        e.AddedSeq.ToString(CultureInfo.InvariantCulture) + " '" + (e.AddedName ?? "") +
                        "' is no longer current (a later decision replaced it)");
                    continue;
                }

                // A decision that took a guid off the added one (the ship split off it) may
                // carry one of its rows on; that row goes with the added decision.
                int carried = UndoRowsCarriedOn(e, legRestores, added);
                result.RowsUndone += carried;
                RemoveDecision(added);
                // Every covered leg goes back to the name it was recorded with (the leg's own
                // RecordedVesselName; the decision's captured entry for a leg that has none).
                foreach (string legId in added.CoveredLegIds)
                {
                    added.CapturedNames.TryGetValue(legId, out string captured);
                    legRestores.Add(new KeyValuePair<string, KeyValuePair<string, string>>(
                        legId, new KeyValuePair<string, string>(
                            string.IsNullOrEmpty(captured) ? null : captured, added.Name)));
                }

                string restoredDesc = "none";
                if (e.ReplacedCopy != null)
                {
                    VesselNameDecision remainder = FindBySeq(e.ReplacedCopy.Seq);
                    if (remainder != null) RemoveDecision(remainder);
                    VesselNameDecision restored = CloneDecision(e.ReplacedCopy);
                    int taken = 0;
                    for (int g = restored.Guids.Count - 1; g >= 0; g--)
                    {
                        string guid = restored.Guids[g];
                        if (byGuid.TryGetValue(guid, out VesselNameDecision holder) && !ReferenceEquals(holder, restored))
                        {
                            restored.Guids.RemoveAt(g);
                            taken++;
                        }
                    }
                    if (restored.Guids.Count > 0)
                    {
                        decisions.Add(restored);
                        foreach (string guid in restored.Guids) byGuid[guid] = restored;
                    }
                    restoredDesc = "seq=" + restored.Seq.ToString(CultureInfo.InvariantCulture) + " '" + restored.Name +
                        "' guids=" + restored.Guids.Count.ToString(CultureInfo.InvariantCulture) +
                        (taken > 0 ? " heldElsewhere=" + taken.ToString(CultureInfo.InvariantCulture) : "");
                }
                result.Undone++;
                ParsekLog.Info(Tag, "Revert undo: dropped " + added.Source + " decision seq=" +
                    added.Seq.ToString(CultureInfo.InvariantCulture) + " '" + added.Name + "', restored " + restoredDesc);
            }
            undoEntries.RemoveAll(x => x.Epoch == epoch);
            if (result.Undone > 0 || result.RowsUndone > 0)
            {
                decisions.Sort((a, b) => a.Seq.CompareTo(b.Seq));
                Version++;
                if (res != null)
                {
                    foreach (KeyValuePair<string, KeyValuePair<string, string>> r in legRestores)
                    {
                        List<Recording> copies = res.Copies(r.Key);
                        if (copies == null) continue;
                        foreach (Recording copy in copies)
                        {
                            if (copy == null || !string.Equals(copy.VesselName, r.Value.Value, StringComparison.Ordinal))
                                continue;
                            string recorded = copy.RecordedVesselName ?? r.Value.Key;
                            if (string.IsNullOrEmpty(recorded)
                                || string.Equals(recorded, copy.VesselName, StringComparison.Ordinal))
                                continue;
                            copy.SetDisplayVesselName(recorded);
                            result.LegsRestored++;
                        }
                    }
                    ApplyTo(res, "revert-undo");
                }
                DisplayNames.NoteChanged("vessel-names-revert-undo", reason);
            }
            ParsekLog.Info(Tag, "Revert undo (" + (reason ?? "<none>") + "): epoch=" +
                epoch.ToString(CultureInfo.InvariantCulture) +
                " entries=" + result.Entries.ToString(CultureInfo.InvariantCulture) +
                " undone=" + result.Undone.ToString(CultureInfo.InvariantCulture) +
                " keptParsekRename=" + result.KeptParsekRename.ToString(CultureInfo.InvariantCulture) +
                " keptReplacedLater=" + result.KeptReplacedLater.ToString(CultureInfo.InvariantCulture) +
                " rowsUndone=" + result.RowsUndone.ToString(CultureInfo.InvariantCulture) +
                " legsRestored=" + result.LegsRestored.ToString(CultureInfo.InvariantCulture) +
                " decisions=" + decisions.Count.ToString(CultureInfo.InvariantCulture));
            return result;
        }

        /// <summary>
        /// The rows stock entry <paramref name="e"/> set that a later, still current decision
        /// carried on (<see cref="VesselNameDecision.NameRowSeq"/> /
        /// <see cref="VesselTypeRow.OriginSeq"/> equal to its seq): each goes back to the row the
        /// entry replaced (<see cref="UndoEntry.ReplacedCopy"/>; none: the row is dropped). The
        /// rows the later decision set itself stay (a Parsek choice survives the revert, ruling 5).
        /// <paramref name="skip"/> (the entry's own decision, when it is still current) is not walked.
        /// A decision left with neither a name row nor a type row is removed. A dropped or replaced
        /// name row's covered legs are queued in <paramref name="legRestores"/> to get their own
        /// recorded name back. Returns the rows undone.
        /// </summary>
        private static int UndoRowsCarriedOn(
            UndoEntry e, List<KeyValuePair<string, KeyValuePair<string, string>>> legRestores,
            VesselNameDecision skip = null)
        {
            int rows = 0;
            VesselNameDecision before = e.ReplacedCopy;
            var current = new List<VesselNameDecision>(decisions);
            foreach (VesselNameDecision d in current)
            {
                if (ReferenceEquals(d, skip)) continue;
                bool nameRow = d.NameChosen && d.NameRowSeq == e.AddedSeq;
                bool typeRow = d.TypeRow != null && d.TypeRow.OriginSeq == e.AddedSeq;
                if (!nameRow && !typeRow) continue;
                string undoneName = d.Name;
                VesselType? undoneType = d.TypeRow?.Type;
                if (nameRow)
                {
                    foreach (string legId in d.CoveredLegIds)
                    {
                        d.CapturedNames.TryGetValue(legId, out string captured);
                        legRestores.Add(new KeyValuePair<string, KeyValuePair<string, string>>(
                            legId, new KeyValuePair<string, string>(
                                string.IsNullOrEmpty(captured) ? null : captured, d.Name)));
                    }
                    RestoreNameRow(d, before);
                    rows++;
                }
                if (typeRow)
                {
                    d.TypeRow = before != null ? CloneTypeRow(before.TypeRow) : null;
                    rows++;
                }
                bool removed = !d.NameChosen && d.TypeRow == null;
                if (removed) RemoveDecision(d);
                ParsekLog.Info(Tag, "Revert undo: stock decision seq=" + e.AddedSeq.ToString(CultureInfo.InvariantCulture) +
                    " carried on by seq=" + d.Seq.ToString(CultureInfo.InvariantCulture) + " (" + d.Source + "):" +
                    (nameRow ? " name '" + undoneName + "' -> " + (d.NameChosen ? "'" + d.Name + "'" : "none") : "") +
                    (typeRow ? " type " + undoneType + " -> " + (d.TypeRow != null ? d.TypeRow.Type.ToString() : "none") : "") +
                    (removed ? ", decision removed (no row left)" : ", its own rows kept"));
            }
            return rows;
        }

        // Puts the name row of <before> (as it was before the undone stock choice) on <d>, or,
        // when there was none, leaves <d> carrying only its type: no leg covered, no live write,
        // the name kept for logs and the codec is the one the ship was recorded with.
        private static void RestoreNameRow(VesselNameDecision d, VesselNameDecision before)
        {
            string fallbackName = null;
            if (before == null || !before.NameChosen)
            {
                var legs = new List<string>(d.CapturedNames.Keys);
                legs.Sort(StringComparer.Ordinal);
                if (legs.Count > 0) fallbackName = d.CapturedNames[legs[0]];
            }
            d.CoveredLegIds.Clear();
            d.UncoveredLegIds.Clear();
            d.CapturedNames.Clear();
            d.PriorNames.Clear();
            if (before != null && before.NameChosen)
            {
                d.Name = before.Name;
                d.NameChosen = true;
                d.NameRowSeq = before.NameRowSeq;
                d.PriorNames.AddRange(before.PriorNames);
                foreach (string id in before.CoveredLegIds) d.CoveredLegIds.Add(id);
                foreach (string id in before.UncoveredLegIds) d.UncoveredLegIds.Add(id);
                foreach (KeyValuePair<string, string> kv in before.CapturedNames) d.CapturedNames[kv.Key] = kv.Value;
                return;
            }
            d.Name = before?.Name ?? fallbackName ?? d.Name;
            d.NameChosen = false;
            d.NameRowSeq = 0;
        }

        /// <summary>
        /// The live write rule found the open current leg's vessel under a name nobody chose
        /// (stock's automatic rename after the leg opened): the leg is stock-named, not covered.
        /// </summary>
        internal static void MarkLegUncoveredByStockName(VesselNameDecision d, string legId)
        {
            if (d == null || string.IsNullOrEmpty(legId)) return;
            d.CoveredLegIds.Remove(legId);
            d.CapturedNames.Remove(legId);
            d.UncoveredLegIds.Add(legId);
            Version++;
        }

        private static void ClearRevertUndoState(bool resetEpoch)
        {
            undoEntries.Clear();
            reFlyEpochSessionId = null;
            if (!resetEpoch) return;
            FlightEpoch = 0;
            lastPostInitState = null;
            ActiveReFlySessionIdProviderForTesting = null;
        }
    }
}
