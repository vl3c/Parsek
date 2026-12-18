using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// One uninstall gap Parsek detected on a cold load: the stretch between the last save
    /// Parsek wrote (<see cref="LastParsekSaveUT"/>) and the save the reinstall loaded
    /// (<see cref="ResumeUT"/>), during which stock ran without Parsek. What the player did in
    /// it is taken over at <see cref="ResumeUT"/> (owner ruling V 2026-12-18: the same rule as
    /// an install, dated at the reinstall moment, nothing before it rewritten). Design:
    /// <c>docs/dev/design-uninstall-gap-takeover.md</c>.
    ///
    /// <para>Created when the gap is detected (<c>UninstallGapDetector</c>, armed by
    /// <c>ParsekScenario</c>), so a save written before every category ran still carries it
    /// with <see cref="Captured"/> false and the next load finishes the takeover. Each
    /// category is captured once, on its own stock readiness; a category the game mode does
    /// not have is captured at creation with nothing to take over.</para>
    ///
    /// <para>Persisted as a <c>GAP_TAKEOVER</c> child of the ledger root (additive, 0..n);
    /// every row the takeover files carries <see cref="GameAction.TakeoverId"/> = <see cref="Id"/>.</para>
    /// </summary>
    internal sealed class GapTakeoverRecord
    {
        internal const string NodeName = "GAP_TAKEOVER";
        internal const string IdKey = "id";
        internal const string ResumeUTKey = "resumeUT";
        internal const string LastParsekSaveUTKey = "lastParsekSaveUT";
        internal const string CapturedKey = "captured";
        internal const string CategoryCapturedSuffix = "Captured";
        internal const string CategoryCountSuffix = "Count";
        internal const string DeadInGapKey = "deadInGap";

        // Category names, also the persisted key prefixes (<cat>Captured / <cat>Count).
        internal const string Contracts = "contracts";
        internal const string Tech = "tech";
        internal const string Facilities = "facilities";
        internal const string Milestones = "milestones";
        internal const string Subjects = "subjects";
        internal const string Strategies = "strategies";
        internal const string Kerbals = "kerbals";
        internal const string FundsPool = "funds";
        internal const string SciencePool = "science";
        internal const string ReputationPool = "reputation";

        /// <summary>Every category, in the order the takeover runs them.</summary>
        internal static readonly string[] AllCategories =
        {
            Contracts, Tech, Facilities, Milestones, Subjects, Strategies, Kerbals,
            FundsPool, SciencePool, ReputationPool,
        };

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly Dictionary<string, bool> captured = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<string> deadInGap = new List<string>();

        internal GapTakeoverRecord(string id, double resumeUT, double lastParsekSaveUT)
        {
            Id = string.IsNullOrEmpty(id) ? NewId() : id;
            ResumeUT = resumeUT;
            LastParsekSaveUT = lastParsekSaveUT;
            for (int i = 0; i < AllCategories.Length; i++)
            {
                captured[AllCategories[i]] = false;
                counts[AllCategories[i]] = 0;
            }
        }

        internal static string NewId()
        {
            return "gap_" + Guid.NewGuid().ToString("N").Substring(0, 12);
        }

        internal string Id { get; }

        /// <summary>The loaded save's UT: the reinstall moment every takeover row is dated at.</summary>
        internal double ResumeUT { get; }

        /// <summary>The <c>savedAtUT</c> stamp of the last save Parsek wrote before the gap.</summary>
        internal double LastParsekSaveUT { get; }

        /// <summary>True once every category is captured (the takeover is complete).</summary>
        internal bool Captured
        {
            get
            {
                for (int i = 0; i < AllCategories.Length; i++)
                    if (!captured[AllCategories[i]])
                        return false;
                return true;
            }
        }

        internal bool IsCategoryCaptured(string category)
        {
            return category != null && captured.TryGetValue(category, out bool c) && c;
        }

        internal int CategoryCount(string category)
        {
            return category != null && counts.TryGetValue(category, out int n) ? n : 0;
        }

        /// <summary>
        /// The kerbals who died (or went missing) in the gap while a later committed flight
        /// uses them (owner ruling 8, 2026-12-18): they stay dead from the gap on and that
        /// flight only replays (its end spawn is refused). Persisted as repeated
        /// <see cref="DeadInGapKey"/> values (additive).
        /// </summary>
        internal IReadOnlyList<string> DeadInGap => deadInGap;

        /// <summary>Adds a dead-in-gap kerbal once; false when the name is empty or already listed.</summary>
        internal bool AddDeadInGap(string kerbalName)
        {
            if (string.IsNullOrEmpty(kerbalName) || deadInGap.Contains(kerbalName))
                return false;
            deadInGap.Add(kerbalName);
            return true;
        }

        /// <summary>Marks a category captured with the number of rows it filed.</summary>
        internal void MarkCaptured(string category, int count)
        {
            if (category == null || !captured.ContainsKey(category))
                throw new ArgumentOutOfRangeException(nameof(category), category, "unknown gap takeover category");
            captured[category] = true;
            counts[category] = count < 0 ? 0 : count;
        }

        /// <summary>Closes every category still open (a later gap took this one over).</summary>
        internal void CloseRemaining()
        {
            for (int i = 0; i < AllCategories.Length; i++)
                captured[AllCategories[i]] = true;
        }

        /// <summary>Pure: whether a UT lies inside the gap (after the last Parsek save, up to the reinstall).</summary>
        internal bool IsInsideGap(double ut)
        {
            return ut > LastParsekSaveUT && ut <= ResumeUT;
        }

        /// <summary>The categories still open, comma separated ("none" when complete).</summary>
        internal string DescribeOpenCategories()
        {
            var open = new List<string>();
            for (int i = 0; i < AllCategories.Length; i++)
                if (!captured[AllCategories[i]])
                    open.Add(AllCategories[i]);
            return open.Count == 0 ? "none" : string.Join(",", open.ToArray());
        }

        internal string FormatSummary()
        {
            return string.Format(IC, "id={0} resumeUT={1} lastParsekSaveUT={2} captured={3} open=[{4}]",
                Id, ResumeUT.ToString("R", IC), LastParsekSaveUT.ToString("R", IC), Captured,
                DescribeOpenCategories());
        }

        /// <summary>
        /// Pure: the categories a game mode has nothing to take over in. Career has every
        /// category; Science sandbox only tech, subject science and the science pool; any other
        /// mode (sandbox) none. A null mode (headless) is treated as Career.
        /// </summary>
        internal static bool IsCategoryApplicable(string category, Game.Modes? mode)
        {
            if (!mode.HasValue || mode.Value == Game.Modes.CAREER)
                return true;
            if (mode.Value == Game.Modes.SCIENCE_SANDBOX)
                return category == Tech || category == Subjects || category == SciencePool;
            return false;
        }

        // ================================================================
        // Persistence (a child node of the ledger file root)
        // ================================================================

        internal void SerializeInto(ConfigNode ledgerRoot)
        {
            if (ledgerRoot == null)
                return;
            ConfigNode node = ledgerRoot.AddNode(NodeName);
            node.AddValue(IdKey, Id);
            node.AddValue(ResumeUTKey, ResumeUT.ToString("R", IC));
            node.AddValue(LastParsekSaveUTKey, LastParsekSaveUT.ToString("R", IC));
            node.AddValue(CapturedKey, Captured.ToString());
            for (int i = 0; i < AllCategories.Length; i++)
            {
                string c = AllCategories[i];
                node.AddValue(c + CategoryCapturedSuffix, captured[c].ToString());
                node.AddValue(c + CategoryCountSuffix, counts[c].ToString(IC));
            }
            for (int i = 0; i < deadInGap.Count; i++)
                node.AddValue(DeadInGapKey, deadInGap[i]);
        }

        /// <summary>
        /// Reads every <c>GAP_TAKEOVER</c> child back. A record without a readable id or UTs is
        /// dropped and counted as malformed. A category key missing or unreadable reads as not
        /// captured (the takeover runs it again, which files nothing for what it already filed:
        /// those rows name their identities). A record saved complete stays complete.
        /// </summary>
        internal static List<GapTakeoverRecord> LoadFrom(ConfigNode ledgerRoot, out int malformed)
        {
            malformed = 0;
            var result = new List<GapTakeoverRecord>();
            if (ledgerRoot == null)
                return result;
            ConfigNode[] nodes = ledgerRoot.GetNodes(NodeName);
            for (int n = 0; n < nodes.Length; n++)
            {
                ConfigNode node = nodes[n];
                string id = node.GetValue(IdKey);
                double resume, last;
                if (string.IsNullOrEmpty(id)
                    || !TryParseFinite(node.GetValue(ResumeUTKey), out resume)
                    || !TryParseFinite(node.GetValue(LastParsekSaveUTKey), out last))
                {
                    malformed++;
                    continue;
                }
                var rec = new GapTakeoverRecord(id, resume, last);
                bool allCaptured;
                bool savedComplete = bool.TryParse(node.GetValue(CapturedKey), out allCaptured) && allCaptured;
                for (int i = 0; i < AllCategories.Length; i++)
                {
                    string c = AllCategories[i];
                    bool cap;
                    bool hasCap = bool.TryParse(node.GetValue(c + CategoryCapturedSuffix), out cap);
                    int count;
                    if (!int.TryParse(node.GetValue(c + CategoryCountSuffix), NumberStyles.Integer, IC, out count))
                        count = 0;
                    if ((hasCap && cap) || savedComplete)
                        rec.MarkCaptured(c, count);
                    else
                        rec.counts[c] = count < 0 ? 0 : count;
                }
                string[] dead = node.GetValues(DeadInGapKey);
                for (int d = 0; d < dead.Length; d++)
                    rec.AddDeadInGap(dead[d]);
                result.Add(rec);
            }
            return result;
        }

        private static bool TryParseFinite(string s, out double v)
        {
            v = double.NaN;
            return s != null && double.TryParse(s, NumberStyles.Float, IC, out v)
                && !double.IsNaN(v) && !double.IsInfinity(v);
        }
    }

    /// <summary>
    /// Pure queries over the save's uninstall gap takeovers (<see cref="GapTakeoverRecord"/>).
    /// </summary>
    internal static partial class UninstallGapTakeover
    {
        internal const string Tag = "UninstallGap";

        /// <summary>The GameAction sparse key every takeover row carries.</summary>
        internal const string RowKey = GameAction.TakeoverIdKey;

        /// <summary>
        /// The refusal of every way back to a UT before the latest reinstall (owner ruling 7,
        /// 2026-12-18: going back to before a reinstall is blocked, as before a first install).
        /// Shown in the existing greyed-reason slots (Rewind, Re-Fly Fly, Warp to time) and the
        /// seams' refusals; constant so it fits the Timeline strip (<c>DisabledReasonWordingTests</c>).
        /// </summary>
        internal const string BeforeReinstallReason =
            "Parsek was removed and reinstalled after this point, so you can't go back to before the reinstall";

        /// <summary>Slack for a UT read back from a save at the reinstall moment itself.</summary>
        internal const double BeforeReinstallToleranceSeconds = 0.001;

        /// <summary>
        /// Pure: true when <paramref name="targetUT"/> lies before the latest reinstall moment
        /// (<paramref name="latestResumeUT"/>, NaN when Parsek never saw a gap). A target at the
        /// reinstall or later, an unknown target and a save with no gap are not refused.
        /// </summary>
        internal static bool IsBeforeReinstall(double targetUT, double latestResumeUT)
        {
            if (double.IsNaN(latestResumeUT) || double.IsInfinity(latestResumeUT)
                || double.IsNaN(targetUT) || double.IsInfinity(targetUT))
                return false;
            return targetUT < latestResumeUT - BeforeReinstallToleranceSeconds;
        }

        /// <summary>
        /// Pure: the lead-time wind-back of a launch save never lands before the reinstall it
        /// was written after. A save written at or after <paramref name="latestResumeUT"/> winds
        /// back no further than it; any other save (and a save with no gap) keeps
        /// <paramref name="woundBackUT"/>.
        /// </summary>
        internal static double ClampWindBackToReinstall(double woundBackUT, double saveOwnUT, double latestResumeUT)
        {
            if (double.IsNaN(latestResumeUT) || double.IsInfinity(latestResumeUT)
                || double.IsNaN(saveOwnUT) || double.IsNaN(woundBackUT))
                return woundBackUT;
            if (saveOwnUT < latestResumeUT - BeforeReinstallToleranceSeconds)
                return woundBackUT;
            return woundBackUT < latestResumeUT ? Math.Min(saveOwnUT, latestResumeUT) : woundBackUT;
        }

        /// <summary>
        /// Pure: the latest reinstall moment of the save's gaps, or NaN when Parsek never saw a
        /// gap. Every way back in time refuses a target before it (<see cref="IsBeforeReinstall"/>).
        /// </summary>
        internal static double LatestResumeUT(IReadOnlyList<GapTakeoverRecord> records)
        {
            double latest = double.NaN;
            if (records == null)
                return latest;
            for (int i = 0; i < records.Count; i++)
            {
                GapTakeoverRecord r = records[i];
                if (r == null)
                    continue;
                if (double.IsNaN(latest) || r.ResumeUT > latest)
                    latest = r.ResumeUT;
            }
            return latest;
        }

        /// <summary>
        /// Pure: true when any of the save's takeovers lists <paramref name="kerbalName"/> as
        /// dead in its gap and used by a later committed flight (owner ruling 8): that flight's
        /// end spawn is refused, so the flight only replays and the kerbal stays dead.
        /// </summary>
        internal static bool IsKerbalDeadInGap(IReadOnlyList<GapTakeoverRecord> records, string kerbalName)
        {
            if (records == null || string.IsNullOrEmpty(kerbalName))
                return false;
            for (int i = 0; i < records.Count; i++)
            {
                GapTakeoverRecord r = records[i];
                if (r == null)
                    continue;
                IReadOnlyList<string> dead = r.DeadInGap;
                for (int k = 0; k < dead.Count; k++)
                    if (string.Equals(dead[k], kerbalName, StringComparison.Ordinal))
                        return true;
            }
            return false;
        }

        /// <summary>Pure: the names of <paramref name="crewNames"/> a takeover lists dead in its gap, in order.</summary>
        internal static List<string> FindDeadInGap(IReadOnlyList<GapTakeoverRecord> records, IEnumerable<string> crewNames)
        {
            var result = new List<string>();
            if (records == null || records.Count == 0 || crewNames == null)
                return result;
            foreach (string name in crewNames)
                if (IsKerbalDeadInGap(records, name) && !result.Contains(name))
                    result.Add(name);
            return result;
        }

        /// <summary>True while the save's open takeover (<paramref name="open"/>, the ledger's
        /// <c>OpenGapTakeover</c>) has not captured <paramref name="category"/>.</summary>
        internal static bool IsCategoryPending(GapTakeoverRecord open, string category)
        {
            return open != null && !open.IsCategoryCaptured(category);
        }

        /// <summary>
        /// The patch gate: while the open takeover (<paramref name="open"/>, the ledger's
        /// <c>OpenGapTakeover</c>) has not captured <paramref name="category"/>,
        /// the stock patch of that state is skipped (the walk does not know what stock gained
        /// in the gap yet, so a write would take it away). Logs once per change; true = skip.
        /// </summary>
        internal static bool SkipPatchWhilePending(GapTakeoverRecord open, string category, string patchName)
        {
            // No open takeover (every save but a reinstall's first walks): the gate is silent.
            // The takeover's own completion line closes the last skip.
            if (open == null)
                return false;
            bool pending = !open.IsCategoryCaptured(category);
            ParsekLog.VerboseOnChange(Tag, "patch-gate|" + patchName,
                pending ? "skip|" + open.Id : "run",
                pending
                    ? patchName + ": skipped while takeover " + open.Id + " has not captured " + category
                    : patchName + ": no takeover pending for " + category);
            return pending;
        }

        /// <summary>Pure: the takeover category of a stock pool, or null.</summary>
        internal static string PoolCategory(StockPool pool)
        {
            switch (pool)
            {
                case StockPool.Funds: return GapTakeoverRecord.FundsPool;
                case StockPool.Science: return GapTakeoverRecord.SciencePool;
                case StockPool.Reputation: return GapTakeoverRecord.ReputationPool;
            }
            return null;
        }

        /// <summary>What the cold load's takeover retry does next (<see cref="DecideRetry"/>).</summary>
        internal enum RetryDecision
        {
            /// <summary>No takeover open, or the open one is complete: nothing to retry.</summary>
            Done,
            /// <summary>A category is still open: run the takeover (one ledger walk) again.</summary>
            Retry,
            /// <summary>Still open after the bound: stop, the next load runs it again.</summary>
            GiveUp,
        }

        /// <summary>Attempts the cold load's takeover retry makes after the load's own walk.</summary>
        internal const int RetryMaxAttempts = 10;

        /// <summary>Seconds (real time) between two retries.</summary>
        internal const float RetryIntervalSeconds = 1f;

        /// <summary>
        /// Pure: whether the cold load retries the open takeover after
        /// <paramref name="attemptsDone"/> retries. Every category defers on a stock readiness
        /// probe, and only some have a stock hook that runs the takeover again (contracts from
        /// the contract patch, strategies from <c>StrategySystem.LoadStrategies</c>); a
        /// category whose stock state becomes readable later in the scene, with no ledger walk
        /// after it, would stay open (and its patch skipped) until the next load. The retry is
        /// bounded: <see cref="RetryMaxAttempts"/> walks, then <see cref="RetryDecision.GiveUp"/>.
        /// A ledger held unreadable is <see cref="RetryDecision.Done"/>: the takeover waits for a
        /// build that can read it, and no walk in this session changes that.
        /// </summary>
        internal static RetryDecision DecideRetry(GapTakeoverRecord open, int attemptsDone, int maxAttempts,
            bool ledgerHeldUnreadable = false)
        {
            // A held ledger defers the whole takeover until a build can read it; no walk here changes that.
            if (open == null || open.Captured || ledgerHeldUnreadable)
                return RetryDecision.Done;
            return attemptsDone >= maxAttempts ? RetryDecision.GiveUp : RetryDecision.Retry;
        }

        /// <summary>Logs the one completion line when the record's last category is captured.</summary>
        internal static void LogCompleteIfDone(GapTakeoverRecord record)
        {
            if (record == null || !record.Captured)
                return;
            int rows = 0;
            for (int i = 0; i < GapTakeoverRecord.AllCategories.Length; i++)
                rows += record.CategoryCount(GapTakeoverRecord.AllCategories[i]);
            ParsekLog.Info(Tag, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "takeover complete id={0} rows={1} resumeUT={2}",
                record.Id, rows, record.ResumeUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
        }

        /// <summary>Pure: the open (not fully captured) record, the latest one when several are.</summary>
        internal static GapTakeoverRecord FindOpen(IReadOnlyList<GapTakeoverRecord> records)
        {
            if (records == null)
                return null;
            for (int i = records.Count - 1; i >= 0; i--)
                if (records[i] != null && !records[i].Captured)
                    return records[i];
            return null;
        }

        /// <summary>Pure: the record with this id, or null.</summary>
        internal static GapTakeoverRecord FindById(IReadOnlyList<GapTakeoverRecord> records, string id)
        {
            if (records == null || string.IsNullOrEmpty(id))
                return null;
            for (int i = 0; i < records.Count; i++)
                if (records[i] != null && string.Equals(records[i].Id, id, StringComparison.Ordinal))
                    return records[i];
            return null;
        }
    }
}
