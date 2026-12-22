using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Detects a save that was played on while Parsek was uninstalled (an uninstall gap) and
    /// arms its takeover (<see cref="GapTakeoverRecord"/>). Design:
    /// <c>docs/dev/design-uninstall-gap-takeover.md</c> section 1.
    ///
    /// <para>The evidence is the <c>savedAtUT</c> stamp every Parsek save writes into the PARSEK
    /// node beside FLIGHTSTATE/UT (<see cref="SavedAtUTStamp.Write"/>; stock's <c>Game.Updated</c>
    /// builds the flight state before it runs the scenario modules' saves, so the two are
    /// equal). With the DLL removed stock carries the PARSEK node verbatim through every save
    /// while the clock advances, so a cold load that finds the save's clock past the stamp
    /// read a save stock wrote without Parsek.</para>
    /// </summary>
    internal static class UninstallGapDetector
    {
        /// <summary>The PARSEK node key: the clock of the save Parsek last wrote.</summary>
        internal const string SavedAtUTKey = SavedAtUTStamp.Key;

        /// <summary>A save clock this far past the stamp is a gap (stock's double formatting).</summary>
        internal const double ToleranceSeconds = 1.0;

        internal const string ReasonNotCold = "not-cold";
        internal const string ReasonInert = "inert";
        internal const string ReasonFreshStart = "fresh-start";
        internal const string ReasonLedgerHeld = "ledger-held";
        internal const string ReasonNoStamp = "no-stamp";
        internal const string ReasonStampUnparseable = "stamp-unparseable";
        internal const string ReasonSaveUTNotReady = "saveUT-not-ready";
        internal const string ReasonNotAfterStamp = "saveUT-not-after-stamp";
        internal const string ReasonGap = "gap";

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>The detector's answer for one load.</summary>
        internal struct Decision
        {
            internal bool IsGap;
            internal string Reason;
            internal double SaveUT;
            internal double StampUT;

            internal double GapSeconds => IsGap ? SaveUT - StampUT : 0.0;
        }

        /// <summary>
        /// Pure: whether this load read a save played on without Parsek. A gap needs a Cold
        /// load (every in-session kind keeps memory, in which Parsek ran the whole time), a
        /// live timeline (no inert game), Parsek data in the save (a fresh start is the install
        /// path, not a reinstall), a readable ledger, a finite stamp and a ready clock more than
        /// <see cref="ToleranceSeconds"/> past it.
        /// </summary>
        internal static Decision Decide(
            LoadKind refinedKind,
            bool inert,
            bool freshStart,
            bool ledgerHeldUnreadable,
            string stampText,
            double saveUT)
        {
            var d = new Decision { IsGap = false, SaveUT = saveUT, StampUT = double.NaN };
            if (refinedKind != LoadKind.Cold) { d.Reason = ReasonNotCold; return d; }
            if (inert) { d.Reason = ReasonInert; return d; }
            if (freshStart) { d.Reason = ReasonFreshStart; return d; }
            if (ledgerHeldUnreadable) { d.Reason = ReasonLedgerHeld; return d; }
            if (string.IsNullOrEmpty(stampText)) { d.Reason = ReasonNoStamp; return d; }
            double stamp;
            if (!double.TryParse(stampText, NumberStyles.Float, IC, out stamp)
                || double.IsNaN(stamp) || double.IsInfinity(stamp))
            {
                d.Reason = ReasonStampUnparseable;
                return d;
            }
            d.StampUT = stamp;
            // Boot loads read a clock of 0 or NaN before the planetarium is set.
            if (double.IsNaN(saveUT) || double.IsInfinity(saveUT) || saveUT <= 0.0)
            {
                d.Reason = ReasonSaveUTNotReady;
                return d;
            }
            if (!(saveUT - stamp > ToleranceSeconds))
            {
                d.Reason = ReasonNotAfterStamp;
                return d;
            }
            d.IsGap = true;
            d.Reason = ReasonGap;
            return d;
        }

        /// <summary>Formats the decision as the one log line the load writes.</summary>
        internal static string FormatDecision(Decision d, string id)
        {
            if (d.IsGap)
                return string.Format(IC, "Gap detected: saveUT={0} lastParsekSaveUT={1} gap={2}s id={3}",
                    d.SaveUT.ToString("R", IC), d.StampUT.ToString("R", IC),
                    d.GapSeconds.ToString("0.0", IC), id ?? "(none)");
            return string.Format(IC, "No gap: reason={0} saveUT={1} lastParsekSaveUT={2}",
                d.Reason ?? "(none)", d.SaveUT.ToString("R", IC), d.StampUT.ToString("R", IC));
        }

        /// <summary>
        /// Builds the takeover record for a detected gap, with every category the game mode
        /// lacks captured empty. The caller adds it to the ledger at once
        /// (<c>Ledger.AddGapTakeover</c>), so a save written before the takeover ran, such as the
        /// flight start's own save that restamps <c>savedAtUT</c>, still carries it. Returns the
        /// record, or null when there is no gap.
        /// </summary>
        internal static GapTakeoverRecord Arm(Decision d, Game.Modes? mode)
        {
            if (!d.IsGap)
                return null;
            var record = new GapTakeoverRecord(null, d.SaveUT, d.StampUT);
            int notApplicable = 0;
            for (int i = 0; i < GapTakeoverRecord.AllCategories.Length; i++)
            {
                string c = GapTakeoverRecord.AllCategories[i];
                if (!GapTakeoverRecord.IsCategoryApplicable(c, mode))
                {
                    record.MarkCaptured(c, 0);
                    notApplicable++;
                }
            }
            ParsekLog.Info(UninstallGapTakeover.Tag,
                string.Format(IC, "Takeover {0} armed (mode={1}, categoriesNotInMode={2}): {3}",
                    record.Id, mode.HasValue ? mode.Value.ToString() : "(none)", notApplicable,
                    record.FormatSummary()));
            return record;
        }
    }
}
