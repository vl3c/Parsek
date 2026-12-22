using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The stock details of a progress node that the replay patch writes back with its
    /// reached / complete flags (todo REPLAY-MILESTONE-DETAILS-LOST): the achieve date, how the
    /// node was completed (stock's <c>IsCompleteManned</c> / <c>IsCompleteUnmanned</c>, which
    /// stock saves as <c>completedManned</c> / <c>completedUnmanned</c> / <c>completed</c> and
    /// its contract generation reads), and the first vessel and crew the node names
    /// (<c>KSPAchievements.VesselRef</c> / <c>CrewRef</c> fields, decompiled KSP 1.12.5: every
    /// node subclass has at most one of each).
    ///
    /// <para>The date comes from the ledger row that credits the node (its UT is the
    /// <c>Planetarium</c> UT of stock's <c>Complete()</c>, the same instant stock stamps
    /// <c>AchieveDate</c> with). The rest is not in the event that made the row, so it is
    /// read from the live node: whenever the patch walk finds a credited node complete with
    /// an achieve date equal to its crediting row's UT, the node's details are copied onto
    /// that row (additive <see cref="GameAction"/> keys). A rewind then loses the live node,
    /// and the replay restores it from the row. A row never read that way (the node was never
    /// seen complete at its UT by this build) restores the date only.</para>
    ///
    /// <para>No stock method runs: the fields are written by reflection, no
    /// <c>Reach()</c> / <c>Complete()</c>, no GameEvents, no reward.</para>
    /// </summary>
    internal static class MilestoneNodeDetails
    {
        private const string Tag = "KspStatePatcher";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        internal const string Manned = "manned";
        internal const string Unmanned = "unmanned";
        internal const string Both = "both";
        internal const string Neither = "neither";

        /// <summary>Two achieve dates closer than this are the same instant (a ledger UT and
        /// the saved AchieveDate of one completion differ only by round-trip formatting).</summary>
        internal const double SameDateTolerance = 1e-3;

        private const string VesselRefTypeName = "KSPAchievements.VesselRef";
        private const string CrewRefTypeName = "KSPAchievements.CrewRef";

        private static readonly FieldInfo AchieveDateField = typeof(ProgressNode).GetField(
            "AchieveDate", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly PropertyInfo MannedProperty = typeof(ProgressNode).GetProperty(
            "IsCompleteManned", BindingFlags.Public | BindingFlags.Instance);
        private static readonly PropertyInfo UnmannedProperty = typeof(ProgressNode).GetProperty(
            "IsCompleteUnmanned", BindingFlags.Public | BindingFlags.Instance);

        private static readonly Dictionary<Type, RefFields> refFieldsByType = new Dictionary<Type, RefFields>();

        /// <summary>Test seam: resolves a crew name to a roster member (null reads the live roster).</summary>
        internal static Func<string, ProtoCrewMember> CrewLookupForTesting;

        internal static void ResetForTesting()
        {
            CrewLookupForTesting = null;
        }

        /// <summary>Per-walk counts for the patch's one summary line.</summary>
        internal sealed class Counts
        {
            internal int DatesRestored;
            internal int DetailsRestored;
            internal int RowsRead;
            internal int ParentDates;
            internal int RecordDates;
            internal int KindsObserved;
            internal int KindsUpgraded;
            /// <summary>Unpaid world records dated from their reach row (todo
            /// REPLAY-RECORD-UNPAID-REACH-LOST).</summary>
            internal int RecordReachDates;

            internal bool Any => DatesRestored > 0 || DetailsRestored > 0 || RowsRead > 0
                || ParentDates > 0 || RecordDates > 0 || KindsObserved > 0 || KindsUpgraded > 0
                || RecordReachDates > 0;

            internal string Describe()
            {
                return string.Format(IC,
                    "datesRestored={0} detailsRestored={1} rowsRead={2} parentDates={3} recordDates={4} " +
                    "kindsObserved={5} kindsUpgraded={6} recordReachDates={7}",
                    DatesRestored, DetailsRestored, RowsRead, ParentDates, RecordDates,
                    KindsObserved, KindsUpgraded, RecordReachDates);
            }
        }

        private sealed class RefFields
        {
            internal FieldInfo Vessel;
            internal FieldInfo Crew;
        }

        // ------------------------------------------------------------------
        // Pure helpers
        // ------------------------------------------------------------------

        internal static string FormatCompletedAs(bool manned, bool unmanned)
        {
            if (manned && unmanned) return Both;
            if (manned) return Manned;
            if (unmanned) return Unmanned;
            return Neither;
        }

        internal static bool TryParseCompletedAs(string value, out bool manned, out bool unmanned)
        {
            manned = false;
            unmanned = false;
            switch (value)
            {
                case Both: manned = true; unmanned = true; return true;
                case Manned: manned = true; return true;
                case Unmanned: unmanned = true; return true;
                case Neither: return true;
                default: return false;
            }
        }

        internal static bool IsSameDate(double a, double b)
        {
            return !double.IsNaN(a) && !double.IsNaN(b) && Math.Abs(a - b) <= SameDateTolerance;
        }

        internal static bool IsRealDate(double ut)
        {
            return !double.IsNaN(ut) && !double.IsInfinity(ut) && ut > 0.0;
        }

        /// <summary>Splits a stock crew list ("a, b") the way <c>CrewRef.Load</c> does.</summary>
        internal static List<string> SplitCrewNames(string crew)
        {
            var names = new List<string>();
            if (string.IsNullOrEmpty(crew))
                return names;
            string[] parts = crew.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string name = parts[i].Trim();
                if (name.Length > 0)
                    names.Add(name);
            }
            return names;
        }

        // ------------------------------------------------------------------
        // Crewed / uncrewed completion kinds (todo REPLAY-MANNED-UPGRADE-LOST)
        // ------------------------------------------------------------------

        /// <summary>
        /// When a node first held each completion kind: the earliest UT, NaN when not held.
        /// Its default is not a value (zeros would read as held at UT 0): start from
        /// <see cref="None"/>.
        /// </summary>
        internal struct NodeKinds
        {
            internal double MannedUT;
            internal double UnmannedUT;

            internal static NodeKinds None => new NodeKinds { MannedUT = double.NaN, UnmannedUT = double.NaN };

            internal bool Known => !double.IsNaN(MannedUT) || !double.IsNaN(UnmannedUT);
            internal bool Manned => !double.IsNaN(MannedUT);
            internal bool Unmanned => !double.IsNaN(UnmannedUT);
        }

        /// <summary>Pure: <paramref name="kinds"/> with <paramref name="kind"/> held from
        /// <paramref name="ut"/> (an earlier UT wins). An unknown kind changes nothing.</summary>
        internal static NodeKinds AddKind(NodeKinds kinds, string kind, double ut)
        {
            if (kind == Manned)
                kinds.MannedUT = EarlierOf(kinds.MannedUT, ut);
            else if (kind == Unmanned)
                kinds.UnmannedUT = EarlierOf(kinds.UnmannedUT, ut);
            return kinds;
        }

        internal static bool HasKindUTs(GameAction row)
        {
            return row != null
                && (!double.IsNaN(row.MilestoneMannedUT) || !double.IsNaN(row.MilestoneUnmannedUT));
        }

        /// <summary>
        /// Pure: the kinds a replay writes. <paramref name="walk"/> is what the walk's own
        /// <see cref="GameActionType.MilestoneKindAchieved"/> rows give (every one at or before
        /// the walk's clock, of a flight the effective ledger keeps); a crediting row an older
        /// build captured adds the kinds a cold load of its save showed
        /// (<see cref="ObserveKinds"/>), those held by <paramref name="legacyClockUT"/> (no
        /// trusted clock: by the row's own UT).
        /// </summary>
        internal static NodeKinds ResolveHeldKinds(NodeKinds walk, GameAction row, double legacyClockUT)
        {
            NodeKinds held = walk;
            if (row == null || !HasKindUTs(row))
                return held;
            double at = IsRealDate(legacyClockUT) ? legacyClockUT : row.UT;
            if (!double.IsNaN(row.MilestoneMannedUT) && row.MilestoneMannedUT <= at + SameDateTolerance)
                held.MannedUT = EarlierOf(held.MannedUT, row.MilestoneMannedUT);
            if (!double.IsNaN(row.MilestoneUnmannedUT) && row.MilestoneUnmannedUT <= at + SameDateTolerance)
                held.UnmannedUT = EarlierOf(held.UnmannedUT, row.MilestoneUnmannedUT);
            return held;
        }

        /// <summary>
        /// The legacy read, for a crediting row an older build captured (no kind row of this
        /// milestone, no kind UT yet): records on the row when each completion kind is held,
        /// from the node of a cold-loaded save that is the completion the row recorded (same
        /// achieve date). Stock sets exactly one kind when it completes a node and never clears
        /// one, so a node holding one kind holds the completion kind, known from the row's UT;
        /// a node holding both shows the other kind was added by <paramref name="observedUT"/>,
        /// the loaded save's UT (an upper bound). A UT only moves earlier. Returns true when
        /// the row changed.
        /// </summary>
        internal static bool ObserveKinds(ProgressNode node, GameAction row, double observedUT,
            string qualifiedId, string source, Counts counts)
        {
            if (node == null || row == null || !node.IsComplete)
                return false;
            if (!TryReadAchieveDate(node, out double date) || !IsSameDate(date, row.UT))
                return false;
            bool manned = node.IsCompleteManned;
            bool unmanned = node.IsCompleteUnmanned;
            if (!manned && !unmanned)
                return false;

            double mannedBefore = row.MilestoneMannedUT;
            double unmannedBefore = row.MilestoneUnmannedUT;
            if (manned != unmanned)
            {
                if (manned)
                    row.MilestoneMannedUT = EarlierOf(row.MilestoneMannedUT, row.UT);
                else
                    row.MilestoneUnmannedUT = EarlierOf(row.MilestoneUnmannedUT, row.UT);
            }
            else if (IsRealDate(observedUT))
            {
                double heldBy = Math.Max(observedUT, row.UT);
                row.MilestoneMannedUT = EarlierOf(row.MilestoneMannedUT, heldBy);
                row.MilestoneUnmannedUT = EarlierOf(row.MilestoneUnmannedUT, heldBy);
            }

            if (SameUT(mannedBefore, row.MilestoneMannedUT) && SameUT(unmannedBefore, row.MilestoneUnmannedUT))
                return false;
            if (counts != null)
                counts.KindsObserved++;
            ParsekLog.Verbose(Tag,
                $"Milestone kinds: '{qualifiedId}' held manned={(manned ? "true" : "false")} " +
                $"unmanned={(unmanned ? "true" : "false")} at {source} ut={FormatUT(observedUT)}: " +
                $"row mannedUT {FormatUT(mannedBefore)}->{FormatUT(row.MilestoneMannedUT)} " +
                $"unmannedUT {FormatUT(unmannedBefore)}->{FormatUT(row.MilestoneUnmannedUT)} " +
                $"(rowUT={row.UT.ToString("R", IC)}, actionId={row.ActionId ?? "(none)"})");
            return true;
        }

        /// <summary>
        /// Adds to a complete node the completion kinds <paramref name="held"/> names and it
        /// lacks (a node a loaded save completed before a later flight that added the other
        /// kind, which the replay's clock has passed). Only the completion its crediting row
        /// records (same achieve date). Never clears a kind: one the node holds is the loaded
        /// save's own state. Returns true when a flag was set.
        /// </summary>
        internal static bool UpgradeKinds(ProgressNode node, GameAction row, NodeKinds held,
            string qualifiedId, Counts counts)
        {
            if (node == null || row == null || !node.IsComplete || !held.Known)
                return false;
            if (!TryReadAchieveDate(node, out double date) || !IsSameDate(date, row.UT))
                return false;
            bool addManned = held.Manned && !node.IsCompleteManned;
            bool addUnmanned = held.Unmanned && !node.IsCompleteUnmanned;
            if (!addManned && !addUnmanned)
                return false;
            if (addManned && MannedProperty != null) MannedProperty.SetValue(node, true, null);
            if (addUnmanned && UnmannedProperty != null) UnmannedProperty.SetValue(node, true, null);
            if (counts != null)
                counts.KindsUpgraded++;
            ParsekLog.Verbose(Tag,
                $"Milestone kinds: '{qualifiedId}' set {(addManned ? "manned" : "")}" +
                $"{(addManned && addUnmanned ? "+" : "")}{(addUnmanned ? "unmanned" : "")} " +
                $"(held mannedUT={FormatUT(held.MannedUT)} unmannedUT={FormatUT(held.UnmannedUT)}; " +
                "the loaded save predates it)");
            return true;
        }

        private static double EarlierOf(double current, double candidate)
        {
            if (double.IsNaN(current)) return candidate;
            return candidate < current ? candidate : current;
        }

        private static bool SameUT(double a, double b)
        {
            return (double.IsNaN(a) && double.IsNaN(b)) || a == b;
        }

        private static string FormatUT(double ut)
        {
            return double.IsNaN(ut) ? "unknown" : ut.ToString("R", IC);
        }

        // ------------------------------------------------------------------
        // Live node access (reflection)
        // ------------------------------------------------------------------

        internal static bool TryReadAchieveDate(ProgressNode node, out double ut)
        {
            ut = double.NaN;
            if (node == null || AchieveDateField == null)
                return false;
            object value = AchieveDateField.GetValue(node);
            if (!(value is double d))
                return false;
            ut = d;
            return true;
        }

        internal static bool TrySetAchieveDate(ProgressNode node, double ut)
        {
            if (node == null || AchieveDateField == null)
                return false;
            AchieveDateField.SetValue(node, ut);
            return true;
        }

        private static RefFields GetRefFields(Type type)
        {
            RefFields fields;
            if (refFieldsByType.TryGetValue(type, out fields))
                return fields;
            fields = new RefFields();
            for (Type t = type; t != null && t != typeof(ProgressNode) && t != typeof(object); t = t.BaseType)
            {
                FieldInfo[] declared = t.GetFields(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                for (int i = 0; i < declared.Length; i++)
                {
                    string typeName = declared[i].FieldType.FullName;
                    if (fields.Vessel == null && typeName == VesselRefTypeName)
                        fields.Vessel = declared[i];
                    else if (fields.Crew == null && typeName == CrewRefTypeName)
                        fields.Crew = declared[i];
                }
            }
            refFieldsByType[type] = fields;
            return fields;
        }

        /// <summary>The node's details as stock holds them now, in the row's encoding.</summary>
        internal static void ReadLive(ProgressNode node,
            out string completedAs, out string vesselName, out string vesselFlag, out string crew)
        {
            completedAs = FormatCompletedAs(node.IsCompleteManned, node.IsCompleteUnmanned);
            vesselName = null;
            vesselFlag = null;
            crew = null;

            RefFields fields = GetRefFields(node.GetType());
            if (fields.Vessel != null)
            {
                var vessel = fields.Vessel.GetValue(node) as KSPAchievements.VesselRef;
                vesselName = vessel != null ? (vessel.Name ?? "") : "";
                vesselFlag = vessel != null ? (vessel.FlagURL ?? "") : "";
            }
            if (fields.Crew != null)
            {
                var crewRef = fields.Crew.GetValue(node) as KSPAchievements.CrewRef;
                var names = new List<string>();
                if (crewRef != null && crewRef.Crews != null)
                {
                    for (int i = 0; i < crewRef.Crews.Count; i++)
                    {
                        ProtoCrewMember member = crewRef.Crews[i];
                        if (member != null && !string.IsNullOrEmpty(member.name))
                            names.Add(member.name);
                    }
                }
                crew = string.Join(", ", names.ToArray());
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ProtoCrewMember LookupLiveRosterCore(string name)
        {
            Game game = HighLogic.CurrentGame;
            if (game == null || game.CrewRoster == null)
                return null;
            return game.CrewRoster[name];
        }

        private static ProtoCrewMember LookupCrew(string name)
        {
            var seam = CrewLookupForTesting;
            if (seam != null)
                return seam(name);
            return LookupLiveRosterCore(name);
        }

        // ------------------------------------------------------------------
        // Row <- live node
        // ------------------------------------------------------------------

        /// <summary>
        /// Copies a complete node's details onto its crediting row when the node's achieve
        /// date is the row's UT (the node is the completion the row recorded, not a later
        /// re-completion or an undated node a patch set). Returns true when the row changed.
        /// </summary>
        internal static bool TryReadIntoRow(ProgressNode node, GameAction row, string qualifiedId)
        {
            if (node == null || row == null || !node.IsComplete)
                return false;
            if (!TryReadAchieveDate(node, out double date) || !IsSameDate(date, row.UT))
                return false;

            ReadLive(node, out string completedAs, out string vesselName,
                out string vesselFlag, out string crew);
            if (string.Equals(row.MilestoneCompletedAs, completedAs, StringComparison.Ordinal)
                && string.Equals(row.MilestoneVesselName, vesselName, StringComparison.Ordinal)
                && string.Equals(row.MilestoneVesselFlag, vesselFlag, StringComparison.Ordinal)
                && string.Equals(row.MilestoneCrew, crew, StringComparison.Ordinal))
            {
                return false;
            }

            string before = row.MilestoneCompletedAs ?? "(unread)";
            row.MilestoneCompletedAs = completedAs;
            row.MilestoneVesselName = vesselName;
            row.MilestoneVesselFlag = vesselFlag;
            row.MilestoneCrew = crew;
            ParsekLog.Verbose(Tag,
                $"PatchMilestones: read stock details of '{qualifiedId}' into its ledger row " +
                $"(actionId={row.ActionId ?? "(none)"}, ut={row.UT.ToString("R", IC)}, " +
                $"completedAs={before}->{completedAs}, vessel='{vesselName ?? "(none)"}', " +
                $"crew='{crew ?? "(none)"}')");
            return true;
        }

        // ------------------------------------------------------------------
        // Live node <- row
        // ------------------------------------------------------------------

        /// <summary>
        /// Writes the crediting row's date and, when the row carries them, its completion
        /// kind, vessel and crew onto a node the patch has just set complete. Returns whether
        /// the details (beyond the date) were written; <paramref name="counts"/> may be null.
        /// </summary>
        internal static bool ApplyRow(ProgressNode node, GameAction row, string qualifiedId, Counts counts,
            NodeKinds held)
        {
            if (node == null || row == null)
                return false;

            if (IsRealDate(row.UT) && TrySetAchieveDate(node, row.UT) && counts != null)
                counts.DatesRestored++;

            // The kinds held at the replay's clock (REPLAY-MANNED-UPGRADE-LOST); a milestone
            // with no kind known falls back to the kinds last read.
            bool kindsKnown = held.Known;
            bool manned = held.Manned;
            bool unmanned = held.Unmanned;
            if (kindsKnown)
            {
                if (MannedProperty != null) MannedProperty.SetValue(node, manned, null);
                if (UnmannedProperty != null) UnmannedProperty.SetValue(node, unmanned, null);
            }

            if (!TryParseCompletedAs(row.MilestoneCompletedAs, out bool readManned, out bool readUnmanned))
            {
                ParsekLog.Verbose(Tag,
                    $"PatchMilestones: restored date of '{qualifiedId}' ut={row.UT.ToString("R", IC)} " +
                    (kindsKnown
                        ? $"and kinds manned={(manned ? "true" : "false")} unmanned={(unmanned ? "true" : "false")} "
                          + "(its ledger row holds no vessel or crew)"
                        : "(its ledger row holds no stock details; vessel, crew and manned flags stay unset)"));
                return false;
            }

            if (!kindsKnown)
            {
                manned = readManned;
                unmanned = readUnmanned;
                if (MannedProperty != null) MannedProperty.SetValue(node, manned, null);
                if (UnmannedProperty != null) UnmannedProperty.SetValue(node, unmanned, null);
            }

            RefFields fields = GetRefFields(node.GetType());
            if (fields.Vessel != null && row.MilestoneVesselName != null)
            {
                var vessel = new KSPAchievements.VesselRef
                {
                    Name = row.MilestoneVesselName,
                    FlagURL = row.MilestoneVesselFlag ?? ""
                };
                fields.Vessel.SetValue(node, vessel);
            }

            int crewWanted = 0;
            int crewResolved = 0;
            if (fields.Crew != null && row.MilestoneCrew != null)
            {
                List<string> names = SplitCrewNames(row.MilestoneCrew);
                crewWanted = names.Count;
                var members = new List<ProtoCrewMember>();
                for (int i = 0; i < names.Count; i++)
                {
                    ProtoCrewMember member = LookupCrew(names[i]);
                    if (member == null)
                        continue;
                    members.Add(member);
                    crewResolved++;
                }
                fields.Crew.SetValue(node, new KSPAchievements.CrewRef { Crews = members });
            }

            if (counts != null)
                counts.DetailsRestored++;
            ParsekLog.Verbose(Tag,
                $"PatchMilestones: restored stock details of '{qualifiedId}' from its ledger row " +
                $"(ut={row.UT.ToString("R", IC)}, kinds={FormatCompletedAs(manned, unmanned)}, " +
                $"vessel='{row.MilestoneVesselName ?? "(none)"}', crew='{row.MilestoneCrew ?? "(none)"}', " +
                $"crewResolved={crewResolved.ToString(IC)}/{crewWanted.ToString(IC)})");
            return true;
        }

        /// <summary>
        /// A credited node the patch found already complete: read its details into the row
        /// when its date is the row's UT, else restore the row onto it when it has no date
        /// (an earlier replay set the flags alone). A node with another real date is a live
        /// completion this pass does not own, and is left alone.
        /// </summary>
        internal static void SyncCompleteNode(ProgressNode node, GameAction row, string qualifiedId, Counts counts,
            NodeKinds walkKinds, double kindClockUT, double legacyObserveUT)
        {
            if (node == null || row == null || !node.IsComplete)
                return;
            if (!TryReadAchieveDate(node, out double date))
                return;
            if (IsSameDate(date, row.UT))
            {
                // A row an older build captured is read once, from a cold-loaded save (the
                // caller arms legacyObserveUT only then); then the kinds the walk's rows (and
                // that read) hold by the replay's clock; then the details as they now stand.
                if (IsRealDate(legacyObserveUT) && !walkKinds.Known && !HasKindUTs(row))
                    ObserveKinds(node, row, legacyObserveUT, qualifiedId, "cold load", counts);
                UpgradeKinds(node, row, ResolveHeldKinds(walkKinds, row, kindClockUT), qualifiedId, counts);
                if (TryReadIntoRow(node, row, qualifiedId) && counts != null)
                    counts.RowsRead++;
                return;
            }
            if (!IsRealDate(date))
                ApplyRow(node, row, qualifiedId, counts, ResolveHeldKinds(walkKinds, row, kindClockUT));
        }

        /// <summary>
        /// Stock reaches a body node with the first achievement under it, so its date is the
        /// earliest date of its reached children. Set when the patch has just reached it
        /// (<paramref name="justReached"/>) or when it is reached with no date. Returns
        /// whether the date was written.
        /// </summary>
        internal static bool SyncParentReachDate(ProgressNode node, bool justReached, string qualifiedId, Counts counts)
        {
            if (node == null || !node.IsReached || node.IsComplete || node.Subtree == null)
                return false;
            if (!justReached && TryReadAchieveDate(node, out double current) && IsRealDate(current))
                return false;

            double earliest = double.NaN;
            for (int i = 0; i < node.Subtree.Count; i++)
            {
                ProgressNode child = node.Subtree[i];
                if (child == null || !child.IsReached)
                    continue;
                if (TryReadAchieveDate(child, out double childDate) && IsRealDate(childDate)
                    && (double.IsNaN(earliest) || childDate < earliest))
                {
                    earliest = childDate;
                }
            }
            if (double.IsNaN(earliest))
                return false;
            if (TryReadAchieveDate(node, out double before) && IsSameDate(before, earliest))
                return false;

            TrySetAchieveDate(node, earliest);
            if (counts != null)
                counts.ParentDates++;
            ParsekLog.Verbose(Tag,
                $"PatchMilestones: set reached date of parent '{qualifiedId ?? node.Id}' " +
                $"ut={earliest.ToString("R", IC)} (its earliest reached subtree node)");
            return true;
        }

        /// <summary>
        /// A world-record node's date is when its band was last raised: set to the UT of the
        /// last row that credited a threshold when the patch moved the band
        /// (<paramref name="bandMoved"/>) or the reached node has no date. A live in-band
        /// improvement the patch kept keeps its own date.
        /// </summary>
        internal static bool SyncRecordDate(ProgressNode node, double lastCreditUT, bool bandMoved,
            string qualifiedId, Counts counts)
        {
            if (node == null || !node.IsReached || !IsRealDate(lastCreditUT))
                return false;
            TryReadAchieveDate(node, out double current);
            if (!bandMoved && IsRealDate(current))
                return false;
            if (IsSameDate(current, lastCreditUT))
                return false;
            TrySetAchieveDate(node, lastCreditUT);
            if (counts != null)
                counts.RecordDates++;
            ParsekLog.Verbose(Tag,
                $"PatchMilestones: set date of record '{qualifiedId}' ut={lastCreditUT.ToString("R", IC)} " +
                $"(the last ledger row that credited a threshold; bandMoved={(bandMoved ? "true" : "false")})");
            return true;
        }

        /// <summary>
        /// An unpaid world record (todo REPLAY-RECORD-UNPAID-REACH-LOST) holding a committed
        /// reach row's value gets that row's UT, the last improvement stock dated it with: set
        /// when the patch moved the record (<paramref name="bandMoved"/>) or the reached node has
        /// no date. A live improvement the patch kept keeps its own date.
        /// </summary>
        internal static bool SyncRecordReachDate(ProgressNode node, double reachUT, bool bandMoved,
            string qualifiedId, Counts counts)
        {
            if (node == null || !node.IsReached || node.IsComplete || !IsRealDate(reachUT))
                return false;
            TryReadAchieveDate(node, out double current);
            if (!bandMoved && IsRealDate(current))
                return false;
            if (IsSameDate(current, reachUT))
                return false;
            TrySetAchieveDate(node, reachUT);
            if (counts != null)
                counts.RecordReachDates++;
            ParsekLog.Verbose(Tag,
                $"PatchMilestones: set date of unpaid record '{qualifiedId}' ut={reachUT.ToString("R", IC)} " +
                $"(the committed reach row it holds; bandMoved={(bandMoved ? "true" : "false")})");
            return true;
        }
    }
}
