using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The ship's chosen type (design-vessel-and-mission-names.md 6.1, ruling 11): a separate
    /// row of a vessel decision, with its own coverage mirroring the name row. A leg's captured
    /// type is the <c>type</c> of its own snapshot (read, never written; ruling 4 of the rules
    /// the type follows: recordings never change). Covered legs show <see cref="Type"/> (ghost
    /// icons, later spawns, the live ship); an uncovered leg keeps its captured type (stock
    /// retyped it automatically, or it is a kind a type never lands on).
    /// </summary>
    internal sealed class VesselTypeRow
    {
        internal VesselType Type;
        /// <summary>
        /// The <see cref="VesselNameDecision.Seq"/> of the choice that set this row. A name-only
        /// choice copies the row of the decision it replaces, so the row keeps the seq of the
        /// choice that made it (the revert undo, design 7.6). Memory only: a cold load sets it
        /// to the decision's own seq.
        /// </summary>
        internal long OriginSeq;
        /// <summary>The types the ship's legs and live vessel carried before the choice.</summary>
        internal readonly List<VesselType> PriorTypes = new List<VesselType>();
        internal readonly HashSet<string> CoveredLegIds = new HashSet<string>(StringComparer.Ordinal);
        internal readonly HashSet<string> UncoveredLegIds = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Each covered leg's own captured type (leg id -> type), when it had one.</summary>
        internal readonly Dictionary<string, VesselType> CapturedTypes = new Dictionary<string, VesselType>(StringComparer.Ordinal);

        internal bool IsClassified(string legId)
            => legId != null && (CoveredLegIds.Contains(legId) || UncoveredLegIds.Contains(legId));

        /// <summary>The chosen type or one it replaced. Pure.</summary>
        internal bool CoversCapturedType(VesselType t)
            => t == Type || PriorTypes.Contains(t);
    }

    internal static partial class VesselNameStore
    {
        internal const string RefusalTypeKind = "type-kind";
        internal const string RefusalTypeRowKind = "type-row-kind";
        internal const string RefusalTypeUnchanged = "type-unchanged";

        // Display type cache: covered leg id -> chosen type, rebuilt when Version moves.
        private static readonly Dictionary<string, VesselType> displayTypeByLeg =
            new Dictionary<string, VesselType>(StringComparer.Ordinal);
        private static int displayTypeCacheVersion = int.MinValue;

        /// <summary>The kinds a chosen type never lands on (<see cref="VesselTypeKinds.IsRefused"/>). Pure.</summary>
        internal static bool IsRefusedTypeKind(VesselType t) => VesselTypeKinds.IsRefused(t);

        /// <summary>
        /// A snapshot's stock <c>type</c> value, parsed as stock does (enum name, any case).
        /// False when the snapshot or the value is missing or unknown. Pure.
        /// </summary>
        internal static bool TryParseSnapshotType(ConfigNode snapshot, out VesselType type)
        {
            type = VesselType.Ship;
            string raw = snapshot?.GetValue("type");
            if (string.IsNullOrEmpty(raw)) return false;
            if (!Enum.TryParse(raw, true, out VesselType parsed) || !Enum.IsDefined(typeof(VesselType), parsed))
                return false;
            type = parsed;
            return true;
        }

        /// <summary>
        /// The type a leg was recorded with: its vessel snapshot's type, else its ghost visual
        /// snapshot's. Read only; snapshots are never edited. Pure.
        /// </summary>
        internal static bool TryReadCapturedType(Recording r, out VesselType type)
        {
            type = VesselType.Ship;
            if (r == null) return false;
            return TryParseSnapshotType(r.VesselSnapshot, out type)
                || TryParseSnapshotType(r.GhostVisualSnapshot, out type);
        }

        /// <summary>The first captured type any copy of a leg carries. Pure.</summary>
        internal static bool TryFirstCapturedType(List<Recording> copies, out VesselType type)
        {
            type = VesselType.Ship;
            if (copies == null) return false;
            for (int i = 0; i < copies.Count; i++)
                if (TryReadCapturedType(copies[i], out type)) return true;
            return false;
        }

        /// <summary>
        /// A fresh type row choosing <paramref name="type"/> for <paramref name="identity"/>
        /// (ruling 11, mirroring ruling 7): every leg the identity has now is covered, except a
        /// debris leg and a leg whose captured type is a refused kind, which keep their type. The
        /// covered legs' captured types, the replaced row's type and priors and
        /// <paramref name="extraPriorTypes"/> (the live ship's type before the choice) become prior
        /// types; refused kinds never do. Pure over the resolution.
        /// </summary>
        internal static VesselTypeRow BuildTypeRow(
            VesselIdentity.Resolution res, VesselIdentity.Identity identity, VesselType type,
            VesselTypeRow replaced, IEnumerable<VesselType> extraPriorTypes)
        {
            var row = new VesselTypeRow { Type = type };
            var priors = new List<VesselType>();
            if (identity != null && res != null)
                foreach (string legId in identity.LegIds)
                {
                    List<Recording> copies = res.Copies(legId);
                    bool known = TryFirstCapturedType(copies, out VesselType captured);
                    if (IsDebrisLeg(copies) || (known && IsRefusedTypeKind(captured)))
                    {
                        row.UncoveredLegIds.Add(legId);
                        continue;
                    }
                    row.CoveredLegIds.Add(legId);
                    if (known)
                    {
                        row.CapturedTypes[legId] = captured;
                        priors.Add(captured);
                    }
                }
            if (replaced != null)
            {
                priors.Add(replaced.Type);
                priors.AddRange(replaced.PriorTypes);
            }
            if (extraPriorTypes != null) priors.AddRange(extraPriorTypes);
            foreach (VesselType p in priors) AddPriorType(row, p);
            return row;
        }

        private static void AddPriorType(VesselTypeRow row, VesselType t)
        {
            if (t == row.Type || IsRefusedTypeKind(t) || row.PriorTypes.Contains(t)) return;
            row.PriorTypes.Add(t);
            row.PriorTypes.Sort();
        }

        /// <summary>A deep copy of a type row, or null. Pure.</summary>
        internal static VesselTypeRow CloneTypeRow(VesselTypeRow row)
        {
            if (row == null) return null;
            var c = new VesselTypeRow { Type = row.Type, OriginSeq = row.OriginSeq };
            c.PriorTypes.AddRange(row.PriorTypes);
            foreach (string id in row.CoveredLegIds) c.CoveredLegIds.Add(id);
            foreach (string id in row.UncoveredLegIds) c.UncoveredLegIds.Add(id);
            foreach (KeyValuePair<string, VesselType> kv in row.CapturedTypes) c.CapturedTypes[kv.Key] = kv.Value;
            return c;
        }

        private static void FoldTypeRowInto(VesselNameDecision winner, VesselNameDecision loser)
        {
            if (loser.TypeRow == null) return;
            if (winner.TypeRow == null)
            {
                winner.TypeRow = CloneTypeRow(loser.TypeRow);
                return;
            }
            VesselTypeRow w = winner.TypeRow, l = loser.TypeRow;
            foreach (string id in l.CoveredLegIds)
                if (!w.UncoveredLegIds.Contains(id)) w.CoveredLegIds.Add(id);
            foreach (string id in l.UncoveredLegIds)
                if (!w.CoveredLegIds.Contains(id)) w.UncoveredLegIds.Add(id);
            foreach (KeyValuePair<string, VesselType> kv in l.CapturedTypes)
                if (!w.CapturedTypes.ContainsKey(kv.Key)) w.CapturedTypes[kv.Key] = kv.Value;
            AddPriorType(w, l.Type);
            foreach (VesselType p in l.PriorTypes) AddPriorType(w, p);
        }

        /// <summary>
        /// Apply pass step 1 for the type row (ruling 11): classifies every leg of
        /// <paramref name="identity"/> the row has not seen, once, by its own captured type: a
        /// debris leg, a refused kind or a type the row neither chose nor replaced (stock retyped
        /// the ship automatically) is uncovered; the chosen type or a prior one is covered. A leg
        /// with no captured type yet (an open leg, no snapshot) stays unclassified until it has
        /// one. Returns the legs newly covered.
        /// </summary>
        internal static int ClassifyTypeLegs(
            VesselTypeRow row, VesselIdentity.Identity identity, VesselIdentity.Resolution res, out int newlyUncovered)
        {
            newlyUncovered = 0;
            int newlyCovered = 0;
            if (row == null || identity == null || res == null) return 0;
            foreach (string legId in identity.LegIds)
            {
                if (row.IsClassified(legId)) continue;
                List<Recording> copies = res.Copies(legId);
                if (copies == null || copies.Count == 0) continue;
                if (IsDebrisLeg(copies))
                {
                    row.UncoveredLegIds.Add(legId);
                    newlyUncovered++;
                    continue;
                }
                if (!TryFirstCapturedType(copies, out VesselType captured)) continue;
                if (!IsRefusedTypeKind(captured) && row.CoversCapturedType(captured))
                {
                    row.CoveredLegIds.Add(legId);
                    row.CapturedTypes[legId] = captured;
                    newlyCovered++;
                }
                else
                {
                    row.UncoveredLegIds.Add(legId);
                    newlyUncovered++;
                }
            }
            return newlyCovered;
        }

        /// <summary>
        /// The type <paramref name="rec"/>'s ship shows now: its decision's chosen type when the
        /// type row covers the leg, else the leg's captured type. False when neither is known.
        /// Pure over the resolution and the store.
        /// </summary>
        internal static bool TryResolveShipType(VesselIdentity.Resolution res, Recording rec, out VesselType type)
        {
            type = VesselType.Ship;
            if (rec == null) return false;
            if (res != null && !string.IsNullOrEmpty(rec.RecordingId)
                && res.TryGetIdentity(rec.RecordingId, out VesselIdentity.Identity identity))
            {
                VesselNameDecision d = ResolveDecision(identity);
                if (d?.TypeRow != null && d.TypeRow.CoveredLegIds.Contains(rec.RecordingId))
                {
                    type = d.TypeRow.Type;
                    return true;
                }
            }
            return TryReadCapturedType(rec, out type);
        }

        /// <summary>
        /// The chosen type a leg shows (ghost icons, map markers): the type of the decision whose
        /// type row covers <paramref name="recordingId"/>. False when none does (the caller
        /// falls back to the leg's snapshot). O(1); the leg map is rebuilt when
        /// <see cref="Version"/> moved.
        /// </summary>
        internal static bool TryGetDisplayType(string recordingId, out VesselType type)
        {
            type = VesselType.Ship;
            if (string.IsNullOrEmpty(recordingId) || decisions.Count == 0) return false;
            if (displayTypeCacheVersion != Version)
            {
                displayTypeByLeg.Clear();
                foreach (VesselNameDecision d in decisions)
                    if (d?.TypeRow != null)
                        foreach (string legId in d.TypeRow.CoveredLegIds)
                            displayTypeByLeg[legId] = d.TypeRow.Type;
                displayTypeCacheVersion = Version;
            }
            return displayTypeByLeg.TryGetValue(recordingId, out type);
        }

        /// <summary>
        /// Records a player's TYPE choice for the identity of <paramref name="rec"/> without
        /// naming it (ruling 11): the stock dialog accepted with only the type changed, or a ghost
        /// renamed with only its type changed. The decision naming the identity (if any) is
        /// replaced by a copy with a new seq whose name row is unchanged and whose type row is
        /// fresh; with no decision, a type-only decision (<see cref="VesselNameDecision.NameChosen"/>
        /// false) is added. Refused (nothing written) for an EVA row, a chosen refused kind, a row
        /// whose ship is debris or of a refused kind, an identity with no known guid, and (with
        /// <paramref name="refuseUnchanged"/>) the type the ship already shows.
        /// </summary>
        internal static bool TryRecordTypeDecision(
            VesselIdentity.Resolution res, Recording rec, VesselType type, VesselNameSource source, double ut,
            out VesselNameDecision decision, out string refusal,
            IEnumerable<VesselType> extraPriorTypes = null, bool refuseUnchanged = true)
        {
            decision = null;
            refusal = null;
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) refusal = RefusalNoRecording;
            else if (!string.IsNullOrEmpty(rec.EvaCrewName)) refusal = RefusalEva;
            else if (IsRefusedTypeKind(type)) refusal = RefusalTypeKind;
            else if (rec.IsDebris || (TryReadCapturedType(rec, out VesselType own) && IsRefusedTypeKind(own)))
                refusal = RefusalTypeRowKind;
            if (refusal != null) return false;
            if (res == null || !res.TryGetIdentity(rec.RecordingId, out VesselIdentity.Identity identity))
            {
                refusal = RefusalNoRecording;
                return false;
            }
            if (!identity.HasGuid)
            {
                refusal = RefusalNoGuid;
                return false;
            }
            if (refuseUnchanged && TryResolveShipType(res, rec, out VesselType shown) && shown == type)
            {
                refusal = RefusalTypeUnchanged;
                return false;
            }

            VesselNameDecision replaced = ResolveDecision(identity);
            VesselNameDecision replacedCopy = replaced != null ? CloneDecision(replaced) : null;
            VesselNameDecision d;
            if (replaced != null)
            {
                // The name row is the replaced decision's, unchanged: a type choice never moves
                // a name's coverage (a leg stock named automatically stays uncovered). It keeps
                // the seq of the choice that made it (NameRowSeq), so a revert of the flight a
                // stock rename was made in still undoes that name and keeps this type.
                d = CloneDecision(replaced);
                d.Guids.Clear();
            }
            else
            {
                d = new VesselNameDecision { Name = rec.VesselName ?? rec.RecordedName ?? "", NameChosen = false };
            }
            d.Seq = nextSeq++;
            d.Source = source;
            d.DecidedUT = ut;
            d.FlightEpoch = FlightEpoch;
            var guids = new List<string>(identity.Guids);
            guids.Sort(StringComparer.OrdinalIgnoreCase);
            d.Guids.AddRange(guids);
            d.TypeRow = BuildTypeRow(res, identity, type, replaced?.TypeRow, extraPriorTypes);
            d.TypeRow.OriginSeq = d.Seq;
            InstallReplacing(d, replaced, identity);
            PushUndoEntry(source, d, replacedCopy);

            ParsekLog.Info(Tag,
                "Vessel type decision recorded: identity=" + (identity.Key ?? "<none>") +
                " '" + (rec.VesselName ?? "") + "' type=" + DescribeTypeRow(d.TypeRow) +
                " source=" + source +
                " seq=" + d.Seq.ToString(CultureInfo.InvariantCulture) +
                " nameChosen=" + (d.NameChosen ? "true" : "false") +
                " replacedSeq=" + (replaced != null ? replaced.Seq.ToString(CultureInfo.InvariantCulture) : "none") +
                " epoch=" + FlightEpoch.ToString(CultureInfo.InvariantCulture) +
                " rec=" + rec.RecordingId +
                " ut=" + ut.ToString("F1", CultureInfo.InvariantCulture));
            DisplayNames.NoteChanged("vessel-type-decision", rec.RecordingId);
            decision = d;
            return true;
        }

        /// <summary>
        /// The live write rule found the open current leg's vessel under a type nobody chose
        /// (stock's automatic retype after the leg opened): the leg is stock-typed, not covered.
        /// </summary>
        internal static void MarkLegTypeUncovered(VesselTypeRow row, string legId)
        {
            if (row == null || string.IsNullOrEmpty(legId)) return;
            row.CoveredLegIds.Remove(legId);
            row.CapturedTypes.Remove(legId);
            row.UncoveredLegIds.Add(legId);
            Version++;
        }

        /// <summary>Log form of a type row: "none", or "Probe covered=2 uncovered=1 priors=[Ship]".</summary>
        internal static string DescribeTypeRow(VesselTypeRow row)
        {
            if (row == null) return "none";
            var ic = CultureInfo.InvariantCulture;
            return row.Type + " covered=" + row.CoveredLegIds.Count.ToString(ic) +
                " uncovered=" + row.UncoveredLegIds.Count.ToString(ic) +
                " priors=[" + string.Join(",", row.PriorTypes) + "]";
        }

        // ------------------------------------------------------------------ codec

        /// <summary>
        /// Writes the type row as the decision's <c>TYPE</c> child (additive: an older build
        /// ignores it). Every value is an enum name or a leg id.
        /// </summary>
        internal static void EncodeTypeRow(ConfigNode decisionNode, VesselTypeRow row)
        {
            if (decisionNode == null || row == null) return;
            ConfigNode tn = decisionNode.AddNode(TypeNodeName);
            tn.AddValue("type", row.Type.ToString());
            foreach (VesselType p in row.PriorTypes) tn.AddValue("prior", p.ToString());
            foreach (string id in Sorted(row.CoveredLegIds)) tn.AddValue("covered", id);
            foreach (string id in Sorted(row.UncoveredLegIds)) tn.AddValue("uncovered", id);
            var capturedIds = new List<string>(row.CapturedTypes.Keys);
            capturedIds.Sort(StringComparer.Ordinal);
            foreach (string id in capturedIds)
            {
                ConfigNode cn = tn.AddNode(CapturedNodeName);
                cn.AddValue("leg", id);
                cn.AddValue("type", row.CapturedTypes[id].ToString());
            }
        }

        /// <summary>
        /// Reads a decision's <c>TYPE</c> child. Null for an absent node; an unreadable or
        /// refused-kind type drops the row with a Warn (the decision keeps its name row).
        /// </summary>
        internal static VesselTypeRow DecodeTypeRow(ConfigNode tn, long seq)
        {
            if (tn == null) return null;
            string raw = tn.GetValue("type");
            if (raw == null || !Enum.TryParse(raw, false, out VesselType type)
                || !Enum.IsDefined(typeof(VesselType), type) || IsRefusedTypeKind(type))
            {
                ParsekLog.Warn(Tag, "Load: dropped the TYPE row of DECISION seq=" +
                    seq.ToString(CultureInfo.InvariantCulture) + " (type='" + (raw ?? "<null>") + "')");
                return null;
            }
            var row = new VesselTypeRow { Type = type, OriginSeq = seq };
            foreach (string p in tn.GetValues("prior"))
                if (Enum.TryParse(p, false, out VesselType pt) && Enum.IsDefined(typeof(VesselType), pt))
                    AddPriorType(row, pt);
            foreach (string id in tn.GetValues("covered")) if (!string.IsNullOrEmpty(id)) row.CoveredLegIds.Add(id);
            foreach (string id in tn.GetValues("uncovered"))
                if (!string.IsNullOrEmpty(id) && !row.CoveredLegIds.Contains(id)) row.UncoveredLegIds.Add(id);
            foreach (ConfigNode cn in tn.GetNodes(CapturedNodeName))
            {
                string leg = cn.GetValue("leg");
                string ct = cn.GetValue("type");
                if (!string.IsNullOrEmpty(leg) && ct != null && Enum.TryParse(ct, false, out VesselType captured)
                    && Enum.IsDefined(typeof(VesselType), captured))
                    row.CapturedTypes[leg] = captured;
            }
            return row;
        }

        private static void ClearTypeCacheState()
        {
            displayTypeByLeg.Clear();
            displayTypeCacheVersion = int.MinValue;
        }
    }
}
