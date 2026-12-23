using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Pure, headless-testable diff between a parsed ground-truth save
    /// (<see cref="CareerSaveSnapshot"/>) and a ledger reconstruction
    /// (<see cref="LedgerReconstructionSnapshot"/>). Emits a
    /// <see cref="LedgerDivergenceReport"/> tagging each disagreement by facet
    /// and kind. No Unity scene access; the facility maxLevel map is injected so
    /// the fraction&lt;-&gt;int conversion stays Unity-free and testable.
    ///
    /// Facet policy (see design Behavior):
    ///   - Funds / SciencePool / Reputation: HARD (seeded pools; within tolerance).
    ///   - Per-identity facets (subject science, facilities, contracts, milestones)
    ///     and phantoms: REPORT-ONLY by default, promoted to hard only when
    ///     StrictPerIdentityForTesting is true.
    ///   - Vessel recovery consistency: HARD when guid-corroborated, else report-only.
    ///   - Roster / TechNode: REPORT-ONLY, same promotion rule as the other
    ///     per-identity facets. Each ALSO requires the reconstruction to declare a
    ///     surface (recon.HasXSurface); with no surface the facet logs the save-side
    ///     census and is left UNCOMPARED rather than diffing against an invented
    ///     reconstruction.
    ///   - Strategy: REPORT-ONLY, ledger-managed ids only, compared only when the walk
    ///     manages at least one strategy.
    ///   - PartPurchase: save-side CENSUS ONLY. Nothing on the reconstruction side
    ///     produces that set, so there is no compare half at all (see the method doc
    ///     for why an unreachable one is worse than none).
    ///   - A facet is skipped entirely when the save lacks it (save.HasX FLAG false).
    ///     The flag is the whole gate: an EMPTY parsed collection is a real state (a
    ///     wiped facet) and must still reach the compare, so recon phantoms fire
    ///     against it.
    ///
    /// See docs/dev/design-ledger-groundtruth-harness.md.
    /// </summary>
    internal static class LedgerGroundTruthDiff
    {
        private const string Tag = "LedgerGroundTruth";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// Promotes ALL report-only per-identity / phantom / uncorroborated
        /// divergences to hard failures. Default false: only the seeded pools
        /// and guid-corroborated recovery consistency fail on a real
        /// mixed-history career. Set true only on a clean test career flown
        /// entirely under Parsek tracking.
        ///
        /// <para>
        /// THE ONLY WRITER OF <c>true</c> is the <c>RunTests</c> verb's <c>strict</c>
        /// arg (career-ledger B.4,
        /// <see cref="TestCommands.TestCommandRunTests.TryParseStrictArg"/>), which
        /// assigns it unconditionally from the parsed value before starting the batch -
        /// so an unattended scenario declares strictness on the step that starts the
        /// batch, and a batch with no <c>strict</c> arg always runs at the default.
        /// (xUnit cells write both values and restore the default in Dispose.) The seam
        /// is not the only ENTRY POINT, so the three AUTORUN dispatches in
        /// <c>TestRunnerShortcut</c> (all / single category / the multi-category driver)
        /// reset it to <c>false</c> immediately before their own
        /// <c>RunBatchSelector</c> call: a strict seam batch cannot latch the static for
        /// a later autorun batch in the same process. The hand-driven Ctrl+Shift+T and
        /// Settings buttons are deliberately NOT covered - they call the four entry
        /// points directly (see
        /// <c>IsolatedBatchDispatchWiringTests.TheInteractiveSurfacesStillCallTheEntryPointsDirectly</c>),
        /// and a human pressing one after an unattended strict batch in the same process
        /// is not a route any driven run takes.
        /// It is deliberately NOT a <c>SettingWhitelist</c> entry: every name in that
        /// table is a real player-visible <c>ParsekSettings</c> field, and the
        /// strictness of a diff that runs only inside one in-game test category is a
        /// test seam, not a preference.
        /// </para>
        ///
        /// <para>
        /// NO COMMITTED SCENARIO ARMS IT (career-ledger B.4, 2026-08-18). The one
        /// committed spec that drives the ground-truth category,
        /// <c>L2-ledger-groundtruth-career</c>, measured <c>reportOnly=0</c> on
        /// <c>career-pad-craft</c>: with nothing to promote, strict there adds NO
        /// coverage for a value-drift regression. It would still catch a
        /// recon-invents-an-identity regression (a phantom is fixture-independent), so
        /// the gate is not inert - the deferral stands because the SUBJECT is thin, not
        /// because the gate could never bite. Arming waits on a subject with populated
        /// per-identity facets.
        /// </para>
        /// </summary>
        internal static bool StrictPerIdentityForTesting = false;

        /// <summary>
        /// Compares the reconstruction against the parsed save. Pure. The
        /// <paramref name="facilityMaxLevels"/> map (facilityId -&gt; 0-based max
        /// index, e.g. 2 for a 3-tier facility) is injected from live KSP so the
        /// facility fraction&lt;-&gt;int conversion stays testable.
        /// </summary>
        /// <summary>
        /// Sums the walked effect of the <see cref="GameActionType.StockPoolAdjustment"/> rows
        /// of <paramref name="pool"/>: a row counts only when the walk dispatched it (its id is
        /// in <paramref name="walkedEffects"/>, the module's per-row effects), so a row past the
        /// walk's cutoff or withheld from it adds nothing.
        /// </summary>
        internal static double SumWalkedStockPoolAdjustments(
            StockPool pool, IEnumerable<GameAction> actions,
            IReadOnlyDictionary<string, double> walkedEffects, out int rows)
        {
            rows = 0;
            double total = 0.0;
            if (actions == null || walkedEffects == null)
                return total;
            foreach (GameAction a in actions)
            {
                if (a == null || a.Type != GameActionType.StockPoolAdjustment || a.AdjustmentPool != pool)
                    continue;
                double effect;
                if (string.IsNullOrEmpty(a.ActionId) || !walkedEffects.TryGetValue(a.ActionId, out effect))
                    continue;
                if (double.IsNaN(effect) || double.IsInfinity(effect))
                    continue;
                rows++;
                total += effect;
            }
            return total;
        }

        /// <summary>The funds the ledger's own rows reconstruct: the walk's running value
        /// with its stock pool adjustment rows left out.</summary>
        internal static double FundsExcludingAdjustments(LedgerReconstructionSnapshot recon)
            => recon.Funds - recon.FundsAdjustment;

        /// <summary>The science pool with the walk's adjustment rows left out.</summary>
        internal static double ScienceExcludingAdjustments(LedgerReconstructionSnapshot recon)
            => recon.SciencePool - recon.ScienceAdjustment;

        /// <summary>The reputation with the walk's adjustment rows left out. Reputation
        /// adjustments are stored post-curve, so this removes exactly what they added; a
        /// later row's curve evaluated at the adjusted value is not re-evaluated.</summary>
        internal static double ReputationExcludingAdjustments(LedgerReconstructionSnapshot recon)
            => recon.Reputation - recon.ReputationAdjustment;

        /// <summary>
        /// One output line per pool naming the adjustment rows the diff left out, so a
        /// divergence they explain (a leak the stock pool reference measured and filed) reads
        /// as such.
        /// </summary>
        internal static string FormatStockPoolAdjustmentLine(
            string pool, int rows, double total, double reconWithAdjustments, double reconCompared)
        {
            return $"stock pool adjustments left out of the comparison: pool={pool} " +
                   $"rows={rows.ToString(IC)} total={total.ToString("R", IC)} " +
                   $"reconWithAdjustments={reconWithAdjustments.ToString("R", IC)} " +
                   $"reconCompared={reconCompared.ToString("R", IC)}";
        }

        internal static LedgerDivergenceReport Compare(
            CareerSaveSnapshot save,
            LedgerReconstructionSnapshot recon,
            FacetTolerances tol,
            IReadOnlyDictionary<string, int> facilityMaxLevels,
            bool authoritativeReduction = false)
        {
            var report = new LedgerDivergenceReport();

            if (save == null || recon == null)
            {
                ParsekLog.Verbose(Tag,
                    $"Compare: null input (save={(save == null ? "null" : "ok")}, " +
                    $"recon={(recon == null ? "null" : "ok")}) -> empty report");
                return report;
            }

            CompareFunds(save, recon, tol, report, authoritativeReduction);
            CompareSciencePool(save, recon, tol, report, authoritativeReduction);
            CompareReputation(save, recon, tol, report, authoritativeReduction);
            CompareSubjectScience(save, recon, tol, report);
            CompareFacilities(save, recon, facilityMaxLevels, report);
            CompareContracts(save, recon, report);
            CompareMilestones(save, recon, report);
            CompareRecovery(save, recon, report);
            CompareKerbalCareerLogs(save, recon, report);
            CompareRoster(save, recon, report);
            CompareTechNodes(save, recon, report);
            ComparePartPurchases(save, recon, report);
            CompareStrategies(save, recon, report);

            int hard = report.HardFailures(StrictPerIdentityForTesting).Count;
            int reportOnly = report.All.Count - hard;
            ParsekLog.Verbose(Tag,
                $"Compare: result divergences={report.All.Count.ToString(IC)} " +
                $"hardFailures={hard.ToString(IC)} reportOnly={reportOnly.ToString(IC)} " +
                $"facetsCompared={report.FacetsCompared.ToString(IC)} " +
                $"strict={StrictPerIdentityForTesting.ToString(IC)}");

            return report;
        }

        // ----------------------------------------------------------------
        // Kerbal career log (REPORT-ONLY, P9a)
        // ----------------------------------------------------------------

        /// <summary>
        /// Compares the reconstruction's career-log accumulator against the save's roster.
        ///
        /// <para>
        /// ONE-DIRECTIONAL by design: it reports entries the recon credits that the save does
        /// NOT have (<see cref="DivergenceKind.PhantomInRecon"/>), and does not report the
        /// reverse. A kerbal's save-side career log legitimately carries entries the ledger
        /// never saw - pre-Parsek flights, stand-in careers, mod-written entries - so
        /// "the save has more" is the normal state and reporting it would bury the signal.
        /// The production re-assert is monotone in exactly the same direction, so this facet
        /// measures precisely what the patcher would act on.
        /// </para>
        /// </summary>
        private static void CompareKerbalCareerLogs(
            CareerSaveSnapshot save, LedgerReconstructionSnapshot recon,
            LedgerDivergenceReport report)
        {
            if (recon.KerbalCareerLog == null || recon.KerbalCareerLog.Count == 0)
            {
                ParsekLog.Verbose(Tag, "CompareKerbalCareerLogs: recon credits no entries -> skip");
                return;
            }
            report.FacetsCompared++;

            int kerbalsCompared = 0;
            int divergent = 0;
            foreach (var kvp in recon.KerbalCareerLog)
            {
                if (kvp.Value == null || kvp.Value.Count == 0) continue;
                kerbalsCompared++;

                HashSet<KerbalCareerLogEntry> saveEntries = null;
                bool inSave = save.KerbalCareerLog != null
                    && save.KerbalCareerLog.TryGetValue(kvp.Key, out saveEntries);
                if (!inSave) saveEntries = null;

                int missing = 0;
                foreach (var entry in kvp.Value)
                {
                    if (saveEntries == null || !saveEntries.Contains(entry))
                        missing++;
                }

                if (missing == 0) continue;
                divergent++;

                report.All.Add(new LedgerDivergence
                {
                    Facet = DivergenceFacet.KerbalXp,
                    Kind = DivergenceKind.PhantomInRecon,
                    Identity = kvp.Key,
                    ExpectedFromSave = saveEntries != null ? saveEntries.Count : 0,
                    Reconstructed = kvp.Value.Count,
                    Detail = $"kerbalXp kerbal='{kvp.Key}' reconEntries={kvp.Value.Count.ToString(IC)} " +
                             $"saveEntries={(saveEntries != null ? saveEntries.Count : 0).ToString(IC)} " +
                             $"missingInSave={missing.ToString(IC)} inSaveRoster={inSave.ToString(IC)}"
                });
            }

            ParsekLog.Verbose(Tag,
                $"CompareKerbalCareerLogs: kerbals={kerbalsCompared.ToString(IC)} " +
                $"divergent={divergent.ToString(IC)}");
        }

        // ----------------------------------------------------------------
        // Scalar pools (HARD, within tolerance)
        // ----------------------------------------------------------------

        // Classifies a seeded-pool divergence kind. Mirrors the production drawdown guard
        // (KspStatePatcher.ApplyDrawdownGuard / IsGuardableUplift): when no authoritative
        // time-travel context is active and the reconstruction (RAW running balance) runs ABOVE
        // the live save (reconValue beyond tol), the guard would UPLIFT-clamp the patch DOWN to
        // live, so the divergence is the expected missing-channel surplus and is tagged
        // UpliftClampedExpected (report-only). Every other case -- a downward divergence (recon
        // below save), or any divergence while authoritativeReduction is true (guard does not
        // clamp) -- is a hard ValueMismatch. Pure: no Unity / live state.
        internal static DivergenceKind ClassifySeededPoolKind(
            double saveValue, double reconValue, double tol, bool authoritativeReduction)
        {
            if (!authoritativeReduction && reconValue > saveValue + tol)
                return DivergenceKind.UpliftClampedExpected;
            return DivergenceKind.ValueMismatch;
        }

        private static void CompareFunds(
            CareerSaveSnapshot save, LedgerReconstructionSnapshot recon,
            FacetTolerances tol, LedgerDivergenceReport report, bool authoritativeReduction)
        {
            if (!save.HasFunds)
            {
                ParsekLog.Verbose(Tag, "CompareFunds: save has no funds facet -> skip");
                return;
            }
            report.FacetsCompared++;
            double reconValue = FundsExcludingAdjustments(recon);

            double delta = Math.Abs(save.Funds - reconValue);
            bool within = delta <= tol.Funds;
            ParsekLog.Verbose(Tag,
                $"funds save={save.Funds.ToString("R", IC)} recon={reconValue.ToString("R", IC)} " +
                $"delta={delta.ToString("R", IC)} within tol={within.ToString(IC)}");

            if (!within)
            {
                DivergenceKind kind = ClassifySeededPoolKind(
                    save.Funds, reconValue, tol.Funds, authoritativeReduction);
                report.All.Add(new LedgerDivergence
                {
                    Facet = DivergenceFacet.Funds,
                    Kind = kind,
                    Identity = "",
                    ExpectedFromSave = save.Funds,
                    Reconstructed = reconValue,
                    Detail = $"funds delta={delta.ToString("R", IC)} tol={tol.Funds.ToString("R", IC)} " +
                             $"kind={kind} authoritativeReduction={authoritativeReduction.ToString(IC)} " +
                             $"adjustmentsLeftOut={recon.FundsAdjustment.ToString("R", IC)}"
                });
            }
        }

        private static void CompareSciencePool(
            CareerSaveSnapshot save, LedgerReconstructionSnapshot recon,
            FacetTolerances tol, LedgerDivergenceReport report, bool authoritativeReduction)
        {
            if (!save.HasScience)
            {
                ParsekLog.Verbose(Tag, "CompareSciencePool: save has no science facet -> skip");
                return;
            }
            report.FacetsCompared++;
            double reconValue = ScienceExcludingAdjustments(recon);

            double delta = Math.Abs(save.SciencePool - reconValue);
            bool within = delta <= tol.SciencePool;
            ParsekLog.Verbose(Tag,
                $"sciencePool save={save.SciencePool.ToString("R", IC)} recon={reconValue.ToString("R", IC)} " +
                $"delta={delta.ToString("R", IC)} within tol={within.ToString(IC)}");

            if (!within)
            {
                DivergenceKind kind = ClassifySeededPoolKind(
                    save.SciencePool, reconValue, tol.SciencePool, authoritativeReduction);
                report.All.Add(new LedgerDivergence
                {
                    Facet = DivergenceFacet.SciencePool,
                    Kind = kind,
                    Identity = "",
                    ExpectedFromSave = save.SciencePool,
                    Reconstructed = reconValue,
                    Detail = $"sciencePool delta={delta.ToString("R", IC)} tol={tol.SciencePool.ToString("R", IC)} " +
                             $"kind={kind} authoritativeReduction={authoritativeReduction.ToString(IC)} " +
                             $"adjustmentsLeftOut={recon.ScienceAdjustment.ToString("R", IC)}"
                });
            }
        }

        private static void CompareReputation(
            CareerSaveSnapshot save, LedgerReconstructionSnapshot recon,
            FacetTolerances tol, LedgerDivergenceReport report, bool authoritativeReduction)
        {
            if (!save.HasRep)
            {
                ParsekLog.Verbose(Tag, "CompareReputation: save has no rep facet -> skip");
                return;
            }
            report.FacetsCompared++;
            double reconValue = ReputationExcludingAdjustments(recon);

            double delta = Math.Abs(save.Reputation - reconValue);
            bool within = delta <= tol.Reputation;
            ParsekLog.Verbose(Tag,
                $"reputation save={save.Reputation.ToString("R", IC)} recon={reconValue.ToString("R", IC)} " +
                $"delta={delta.ToString("R", IC)} within tol={within.ToString(IC)}");

            if (!within)
            {
                DivergenceKind kind = ClassifySeededPoolKind(
                    save.Reputation, reconValue, tol.Reputation, authoritativeReduction);
                report.All.Add(new LedgerDivergence
                {
                    Facet = DivergenceFacet.Reputation,
                    Kind = kind,
                    Identity = "",
                    ExpectedFromSave = save.Reputation,
                    Reconstructed = reconValue,
                    Detail = $"reputation delta={delta.ToString("R", IC)} tol={tol.Reputation.ToString("R", IC)} " +
                             $"kind={kind} authoritativeReduction={authoritativeReduction.ToString(IC)} " +
                             $"adjustmentsLeftOut={recon.ReputationAdjustment.ToString("R", IC)}"
                });
            }
        }

        // ----------------------------------------------------------------
        // Per-subject science (REPORT-ONLY by default)
        // ----------------------------------------------------------------

        private static void CompareSubjectScience(
            CareerSaveSnapshot save, LedgerReconstructionSnapshot recon,
            FacetTolerances tol, LedgerDivergenceReport report)
        {
            // Per-identity facet: only diff when the save actually has the
            // ResearchAndDevelopment facet (HasScience also gates the subject
            // dict, since both come from the same SCENARIO).
            if (!save.HasScience)
            {
                ParsekLog.Verbose(Tag, "CompareSubjectScience: save has no R&D facet -> skip");
                return;
            }
            report.FacetsCompared++;

            int mismatches = 0;
            int phantoms = 0;

            // Recon subject vs save subject.
            foreach (var kvp in recon.SubjectScience)
            {
                string id = kvp.Key;
                double reconSci = kvp.Value;
                if (save.SubjectScience.TryGetValue(id, out double saveSci))
                {
                    if (Math.Abs(saveSci - reconSci) > tol.Subject)
                    {
                        report.All.Add(new LedgerDivergence
                        {
                            Facet = DivergenceFacet.SubjectScience,
                            Kind = DivergenceKind.ValueMismatch,
                            Identity = id,
                            ExpectedFromSave = saveSci,
                            Reconstructed = reconSci,
                            Detail = $"subject science mismatch tol={tol.Subject.ToString("R", IC)}"
                        });
                        mismatches++;
                    }
                }
                else
                {
                    report.All.Add(new LedgerDivergence
                    {
                        Facet = DivergenceFacet.SubjectScience,
                        Kind = DivergenceKind.PhantomInRecon,
                        Identity = id,
                        ExpectedFromSave = double.NaN,
                        Reconstructed = reconSci,
                        Detail = "subject credited in recon but absent from save"
                    });
                    phantoms++;
                }
            }

            ParsekLog.Verbose(Tag,
                $"CompareSubjectScience: reconSubjects={recon.SubjectScience.Count.ToString(IC)} " +
                $"saveSubjects={save.SubjectScience.Count.ToString(IC)} " +
                $"mismatches={mismatches.ToString(IC)} phantoms={phantoms.ToString(IC)}");
        }

        // ----------------------------------------------------------------
        // Facilities (REPORT-ONLY by default); compare in 0-based int space
        // ----------------------------------------------------------------

        private static void CompareFacilities(
            CareerSaveSnapshot save, LedgerReconstructionSnapshot recon,
            IReadOnlyDictionary<string, int> facilityMaxLevels,
            LedgerDivergenceReport report)
        {
            if (save.FacilityLevelFrac.Count == 0)
            {
                ParsekLog.Verbose(Tag, "CompareFacilities: save has no facility facet -> skip");
                return;
            }
            report.FacetsCompared++;

            int mismatches = 0;
            int phantoms = 0;
            int buildingsSkipped = 0;

            foreach (var kvp in recon.FacilityLevel)
            {
                string facilityId = kvp.Key;
                // A destroyed or repaired building's id (FacilityDestruction / FacilityRepair key)
                // also lands in the module's map, but the save's ScenarioUpgradeableFacilities
                // carries upgradeable facilities only, and the level patcher skips building ids
                // the same way; comparing it as a level would read every repair as a phantom.
                if (FacilityStatePatcher.IsDestructibleBuildingId(facilityId))
                {
                    buildingsSkipped++;
                    continue;
                }
                int reconLevel1 = kvp.Value;
                int reconLevel0 = FacilityStatePatcher.ToKspFacilityLevel(reconLevel1);

                if (save.FacilityLevelFrac.TryGetValue(facilityId, out double saveFrac))
                {
                    int maxLevel0 = 0;
                    if (facilityMaxLevels != null)
                        facilityMaxLevels.TryGetValue(facilityId, out maxLevel0);
                    // A row above the building's own highest level means that level, as the
                    // facility patch applies it (FacilityStatePatcher.ResolveFacilityLevelPatch).
                    if (maxLevel0 > 0 && reconLevel0 > maxLevel0)
                        reconLevel0 = maxLevel0;

                    int saveLevel0 = (int)Math.Round(saveFrac * maxLevel0, MidpointRounding.AwayFromZero);

                    if (saveLevel0 != reconLevel0)
                    {
                        report.All.Add(new LedgerDivergence
                        {
                            Facet = DivergenceFacet.Facility,
                            Kind = DivergenceKind.ValueMismatch,
                            Identity = facilityId,
                            ExpectedFromSave = saveLevel0,
                            Reconstructed = reconLevel0,
                            Detail = $"facility level mismatch saveFrac={saveFrac.ToString("R", IC)} " +
                                     $"maxLevel0={maxLevel0.ToString(IC)} reconLevel1={reconLevel1.ToString(IC)}"
                        });
                        mismatches++;
                    }
                }
                else
                {
                    report.All.Add(new LedgerDivergence
                    {
                        Facet = DivergenceFacet.Facility,
                        Kind = DivergenceKind.PhantomInRecon,
                        Identity = facilityId,
                        ExpectedFromSave = double.NaN,
                        Reconstructed = reconLevel0,
                        Detail = "facility tracked in recon but absent from save"
                    });
                    phantoms++;
                }
            }

            ParsekLog.Verbose(Tag,
                $"CompareFacilities: reconFacilities={recon.FacilityLevel.Count.ToString(IC)} " +
                $"saveFacilities={save.FacilityLevelFrac.Count.ToString(IC)} " +
                $"mismatches={mismatches.ToString(IC)} phantoms={phantoms.ToString(IC)} " +
                $"buildingsSkipped={buildingsSkipped.ToString(IC)}");
        }

        // ----------------------------------------------------------------
        // Contracts (REPORT-ONLY by default)
        // ----------------------------------------------------------------

        private static void CompareContracts(
            CareerSaveSnapshot save, LedgerReconstructionSnapshot recon,
            LedgerDivergenceReport report)
        {
            if (save.ContractGuidsAllStates.Count == 0 && save.ActiveContractGuids.Count == 0)
            {
                ParsekLog.Verbose(Tag, "CompareContracts: save has no contract facet -> skip");
                return;
            }
            report.FacetsCompared++;

            int phantoms = 0;
            int mismatches = 0;
            int missing = 0;

            // Recon-active guids absent from save's all-states set => phantom.
            // (Absent from active but present in all-states is a benign
            // state-transition the recon may legitimately not have captured;
            // surface it as a ValueMismatch report entry.)
            foreach (string guid in recon.ActiveContractGuids)
            {
                if (!save.ContractGuidsAllStates.Contains(guid))
                {
                    report.All.Add(new LedgerDivergence
                    {
                        Facet = DivergenceFacet.Contract,
                        Kind = DivergenceKind.PhantomInRecon,
                        Identity = guid,
                        ExpectedFromSave = double.NaN,
                        Reconstructed = double.NaN,
                        Detail = "contract active in recon but absent from save"
                    });
                    phantoms++;
                }
                else if (!save.ActiveContractGuids.Contains(guid))
                {
                    report.All.Add(new LedgerDivergence
                    {
                        Facet = DivergenceFacet.Contract,
                        Kind = DivergenceKind.ValueMismatch,
                        Identity = guid,
                        ExpectedFromSave = double.NaN,
                        Reconstructed = double.NaN,
                        Detail = "contract active in recon but not Active in save"
                    });
                    mismatches++;
                }
            }

            // Save-active guids the recon does not consider active => missing.
            foreach (string guid in save.ActiveContractGuids)
            {
                if (!recon.ActiveContractGuids.Contains(guid))
                {
                    report.All.Add(new LedgerDivergence
                    {
                        Facet = DivergenceFacet.Contract,
                        Kind = DivergenceKind.MissingInRecon,
                        Identity = guid,
                        ExpectedFromSave = double.NaN,
                        Reconstructed = double.NaN,
                        Detail = "contract Active in save but not active in recon"
                    });
                    missing++;
                }
            }

            ParsekLog.Verbose(Tag,
                $"CompareContracts: reconActive={recon.ActiveContractGuids.Count.ToString(IC)} " +
                $"saveActive={save.ActiveContractGuids.Count.ToString(IC)} " +
                $"phantoms={phantoms.ToString(IC)} mismatches={mismatches.ToString(IC)} " +
                $"missing={missing.ToString(IC)}");
        }

        // ----------------------------------------------------------------
        // Milestones (REPORT-ONLY by default)
        // ----------------------------------------------------------------

        private static void CompareMilestones(
            CareerSaveSnapshot save, LedgerReconstructionSnapshot recon,
            LedgerDivergenceReport report)
        {
            if (save.AllMilestoneIds.Count == 0 && save.CompletedMilestoneIds.Count == 0)
            {
                ParsekLog.Verbose(Tag, "CompareMilestones: save has no milestone facet -> skip");
                return;
            }
            report.FacetsCompared++;

            int phantoms = 0;
            int missing = 0;

            // Recon-credited ids that match NEITHER the qualified NOR bare save
            // id form => phantom. (The parser already emitted both forms, so a
            // single Contains check against AllMilestoneIds covers both.)
            foreach (string id in recon.CreditedMilestoneIds)
            {
                if (!save.AllMilestoneIds.Contains(id))
                {
                    report.All.Add(new LedgerDivergence
                    {
                        Facet = DivergenceFacet.Milestone,
                        Kind = DivergenceKind.PhantomInRecon,
                        Identity = id,
                        ExpectedFromSave = double.NaN,
                        Reconstructed = double.NaN,
                        Detail = "milestone credited in recon but absent from save"
                    });
                    phantoms++;
                }
            }

            // Save-completed ids the recon did not credit => missing.
            //
            // FORM-AGNOSTIC IN BOTH DIRECTIONS, which the phantom loop above already
            // was and this one was not. The parser emits BOTH the qualified
            // ("Kerbin/Science") and the bare ("Science") spelling of every milestone,
            // so the phantom check's single Contains against AllMilestoneIds matches a
            // recon id in either form. The reverse loop had no such symmetry: it
            // demanded the recon credit EVERY spelling the save emitted, so a nested
            // milestone the recon credits qualified would still be reported "missing"
            // for its bare twin. That asymmetry was latent only because no career
            // fixture carried a completed NESTED milestone until 2026-08-20; the
            // parser fix that made `Kerbin/Science` visible is exactly what would have
            // surfaced it, as a manufactured divergence strict then promotes to hard.
            // THE SUPPRESSION IS KEYED ON THE SAVE'S OWN DOUBLE EMISSION, not on a
            // last-segment match against the recon, and the difference is the only
            // thing this loop weakens. Expanding RECON ids to their bare form would
            // also silence a completed TOP-LEVEL milestone `X` whenever the recon
            // credited any `Body/X` - unreachable on stock data (no stock top-level
            // Progress id collides with a body-child id) but a real hole. Keying on
            // the save instead makes the rule exactly "a bare twin the PARSER itself
            // minted from a qualified id it also emitted is not an independent
            // claim", so a genuine top-level miss still fires.
            var saveBareTwins = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in save.CompletedMilestoneIds)
            {
                if (string.IsNullOrEmpty(id)) continue;
                int slash = id.LastIndexOf('/');
                if (slash >= 0 && slash + 1 < id.Length)
                    saveBareTwins.Add(id.Substring(slash + 1));
            }

            foreach (string id in save.CompletedMilestoneIds)
            {
                // A bare id the save also emitted in qualified form is the parser's
                // twin, not a second milestone. (If a save ever completes BOTH a
                // top-level `X` and some `Body/X`, the bare one is ambiguous and is
                // suppressed - an ambiguity inherent to the double emission, and
                // strictly narrower than silencing it from the recon side.)
                if (!string.IsNullOrEmpty(id)
                    && id.IndexOf('/') < 0
                    && saveBareTwins.Contains(id))
                {
                    continue;
                }

                if (!recon.CreditedMilestoneIds.Contains(id))
                {
                    report.All.Add(new LedgerDivergence
                    {
                        Facet = DivergenceFacet.Milestone,
                        Kind = DivergenceKind.MissingInRecon,
                        Identity = id,
                        ExpectedFromSave = double.NaN,
                        Reconstructed = double.NaN,
                        Detail = "milestone completed in save but not credited in recon"
                    });
                    missing++;
                }
            }

            ParsekLog.Verbose(Tag,
                $"CompareMilestones: reconCredited={recon.CreditedMilestoneIds.Count.ToString(IC)} " +
                $"saveCompleted={save.CompletedMilestoneIds.Count.ToString(IC)} " +
                $"phantoms={phantoms.ToString(IC)} missing={missing.ToString(IC)}");
        }

        // ----------------------------------------------------------------
        // Vessel recovery consistency (HARD when guid-corroborated)
        // ----------------------------------------------------------------

        private static void CompareRecovery(
            CareerSaveSnapshot save, LedgerReconstructionSnapshot recon,
            LedgerDivergenceReport report)
        {
            if (recon.RecoveryCredits == null || recon.RecoveryCredits.Count == 0)
            {
                ParsekLog.Verbose(Tag, "CompareRecovery: no recovery credits -> skip");
                return;
            }
            report.FacetsCompared++;

            int hardViolations = 0;
            int reportOnly = 0;
            int consistent = 0;

            foreach (var credit in recon.RecoveryCredits)
            {
                // A recovered vessel must be ABSENT from save.Vessels. Correlate
                // by guid (preferred) or pid (craft-baked caveat: pid-only is not
                // proof of identity).
                bool guidMatch = false;
                bool pidMatch = false;

                if (!string.IsNullOrEmpty(credit.VesselGuid))
                {
                    foreach (var v in save.Vessels)
                    {
                        if (!string.IsNullOrEmpty(v.Pid)
                            && string.Equals(v.Pid, credit.VesselGuid, StringComparison.OrdinalIgnoreCase))
                        {
                            guidMatch = true;
                            break;
                        }
                    }
                }

                if (!guidMatch && credit.VesselPid != 0)
                {
                    foreach (var v in save.Vessels)
                    {
                        if (v.PersistentId == credit.VesselPid)
                        {
                            pidMatch = true;
                            break;
                        }
                    }
                }

                if (guidMatch)
                {
                    // Recovered vessel still present, identity corroborated by
                    // guid => HARD consistency divergence.
                    report.All.Add(new LedgerDivergence
                    {
                        Facet = DivergenceFacet.Vessel,
                        Kind = DivergenceKind.Consistency,
                        Identity = credit.VesselGuid,
                        ExpectedFromSave = double.NaN,
                        Reconstructed = credit.Amount,
                        Detail = $"recovery credit for recordingId={credit.RecordingId ?? "(none)"} " +
                                 $"vessel='{credit.VesselName ?? "(none)"}' but vessel still present in save " +
                                 $"guidCorroborated=true"
                    });
                    hardViolations++;
                }
                else if (pidMatch)
                {
                    // pid-only match: not proof of identity (craft-baked-pid
                    // caveat) => report-only consistency entry.
                    report.All.Add(new LedgerDivergence
                    {
                        Facet = DivergenceFacet.Vessel,
                        Kind = DivergenceKind.Consistency,
                        Identity = credit.VesselPid.ToString(IC),
                        ExpectedFromSave = double.NaN,
                        Reconstructed = credit.Amount,
                        Detail = $"recovery credit for recordingId={credit.RecordingId ?? "(none)"} " +
                                 $"vessel='{credit.VesselName ?? "(none)"}' matched a present vessel by pid only " +
                                 $"guidCorroborated=false"
                    });
                    reportOnly++;
                }
                else
                {
                    consistent++;
                }
            }

            ParsekLog.Verbose(Tag,
                $"CompareRecovery: credits={recon.RecoveryCredits.Count.ToString(IC)} " +
                $"hardViolations={hardViolations.ToString(IC)} " +
                $"reportOnly={reportOnly.ToString(IC)} consistent={consistent.ToString(IC)}");
        }

        // ----------------------------------------------------------------
        // Roster (REPORT-ONLY)
        // ----------------------------------------------------------------

        /// <summary>
        /// Compares the ledger's kerbal claims against the save's ROSTER.
        ///
        /// WHAT IS ACTUALLY COMPARED (the reconstruction has no full roster, so
        /// this is deliberately not a roster-vs-roster diff):
        ///   - every kerbal the ledger believes IT created must EXIST in the save
        ///     roster; one that does not is a <see cref="DivergenceKind.PhantomInRecon"/>;
        ///   - every kerbal the ledger holds permanently reserved (dead) must NOT
        ///     be listed in the save roster in a state the reservation cannot
        ///     explain; see the RESPAWN carve-out below.
        /// The opposite direction (save kerbals the ledger never mentions) is NOT a
        /// divergence: the ledger is delta-only and the stock starting four plus
        /// every applicant are legitimately unmentioned.
        ///
        /// THE AVAILABLE CARVE-OUT. A permanently-reserved kerbal listed
        /// <c>Available</c> is an explained production state, not a divergence:
        /// <see cref="KerbalsModule.ApplyToRoster"/> never writes rosterStatus, so the
        /// kerbal is Available and held when (a) his committed death lies in the save
        /// clock's FUTURE (a rewind to before it), or (b) the death was recorded before
        /// the respawn policy stamp existed (unstamped, so permanent) and stock's own
        /// respawn flipped him back. A death recorded with stock respawn ON is no longer
        /// permanent (owner ruling S8: it holds until death UT + the stamped timer) and
        /// never reaches this facet. The state is counted in the census line
        /// (<c>availableButPermanentlyHeld</c>), so the signal stays observable without
        /// being a divergence. What DOES still raise is a state the reservation
        /// cannot explain at all (Assigned, Hired, an unrecognized value).
        ///
        /// The gate is the <see cref="CareerSaveSnapshot.HasRoster"/> FLAG ALONE. An
        /// EMPTY parsed roster is a real state (a wiped facet), and must reach the
        /// compare so a recon that claims kerbals raises phantoms against it - the
        /// exact case an <c>|| Count == 0</c> gate silently greened.
        /// With no reconstruction surface the facet logs the save-side census and
        /// is left UNCOMPARED (FacetsCompared is not incremented).
        /// </summary>
        private static void CompareRoster(
            CareerSaveSnapshot save, LedgerReconstructionSnapshot recon,
            LedgerDivergenceReport report)
        {
            if (!save.HasRoster)
            {
                ParsekLog.Verbose(Tag, "CompareRoster: save has no roster facet -> skip");
                return;
            }

            // Save-side census, emitted whether or not a reconstruction exists.
            int crew = 0;
            int deadInSave = 0;
            var rosterNames = new HashSet<string>(StringComparer.Ordinal);
            var stateByName = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var k in save.Roster)
            {
                if (string.IsNullOrEmpty(k.Name))
                    continue;
                rosterNames.Add(k.Name);
                stateByName[k.Name] = k.State ?? "";
                if (string.Equals(k.Type, "Crew", StringComparison.Ordinal))
                    crew++;
                if (string.Equals(k.State, "Dead", StringComparison.Ordinal))
                    deadInSave++;
            }

            if (!recon.HasRosterSurface)
            {
                ParsekLog.Verbose(Tag,
                    $"CompareRoster: no reconstruction roster surface -> save-side census only " +
                    $"(saveRoster={rosterNames.Count.ToString(IC)} crew={crew.ToString(IC)} " +
                    $"dead={deadInSave.ToString(IC)}) uncompared");
                return;
            }
            report.FacetsCompared++;

            int phantoms = 0;
            foreach (string name in recon.LedgerCreatedKerbals)
            {
                if (string.IsNullOrEmpty(name))
                    continue;
                if (!rosterNames.Contains(name))
                {
                    report.All.Add(new LedgerDivergence
                    {
                        Facet = DivergenceFacet.Roster,
                        Kind = DivergenceKind.PhantomInRecon,
                        Identity = name,
                        ExpectedFromSave = double.NaN,
                        Reconstructed = double.NaN,
                        Detail = "kerbal created in recon but absent from the save roster"
                    });
                    phantoms++;
                }
            }

            int aliveButGone = 0;
            int availableButPermanentlyHeld = 0;
            foreach (string name in recon.PermanentlyGoneKerbals)
            {
                if (string.IsNullOrEmpty(name))
                    continue;
                if (!stateByName.TryGetValue(name, out string state))
                    continue; // absent from the roster is exactly what "gone" means.
                if (string.Equals(state, "Dead", StringComparison.Ordinal)
                    || string.Equals(state, "Missing", StringComparison.Ordinal))
                {
                    continue;
                }
                if (string.Equals(state, "Available", StringComparison.Ordinal))
                {
                    // Explained production state (see the AVAILABLE CARVE-OUT above): a
                    // death still in the save clock's future, or an unstamped death stock
                    // respawned. Parsek never writes rosterStatus; the hold persists and
                    // the crew-dialog filter refuses the kerbal. Counted, not flagged.
                    availableButPermanentlyHeld++;
                    continue;
                }

                report.All.Add(new LedgerDivergence
                {
                    Facet = DivergenceFacet.Roster,
                    Kind = DivergenceKind.Consistency,
                    Identity = name,
                    ExpectedFromSave = double.NaN,
                    Reconstructed = double.NaN,
                    Detail = $"recon holds kerbal permanently gone but the save roster lists " +
                             $"state='{state}' guidCorroborated=false"
                });
                aliveButGone++;
            }

            ParsekLog.Verbose(Tag,
                $"CompareRoster: saveRoster={rosterNames.Count.ToString(IC)} crew={crew.ToString(IC)} " +
                $"deadInSave={deadInSave.ToString(IC)} " +
                $"reconCreated={recon.LedgerCreatedKerbals.Count.ToString(IC)} " +
                $"reconPermanentlyGone={recon.PermanentlyGoneKerbals.Count.ToString(IC)} " +
                $"phantoms={phantoms.ToString(IC)} aliveButGone={aliveButGone.ToString(IC)} " +
                $"availableButPermanentlyHeld={availableButPermanentlyHeld.ToString(IC)} (future or unstamped death, expected)");
        }

        // ----------------------------------------------------------------
        // Tech nodes (REPORT-ONLY)
        // ----------------------------------------------------------------

        /// <summary>
        /// Compares the tech nodes the ledger claims were researched against the
        /// save's unlocked set.
        ///
        /// ONE DIRECTION ONLY, deliberately: the reconstruction's set comes from the
        /// ledger's ScienceSpending rows, which are a DELTA (nodes researched while
        /// Parsek was installed), while the save's set is ABSOLUTE (every node ever
        /// unlocked). "Unlocked in the save but not claimed by recon" is therefore
        /// the NORMAL state of every mixed-history career and would emit one noise
        /// entry per pre-Parsek node; it is counted in the summary log instead. The
        /// meaningful claim is the other way round: a node the ledger says it
        /// researched that the save does NOT list unlocked
        /// (<see cref="DivergenceKind.PhantomInRecon"/>).
        ///
        /// The gate is the <see cref="CareerSaveSnapshot.HasTechTree"/> FLAG ALONE.
        /// An EMPTY parsed unlock set is a real state (a wiped tech tree), and must
        /// reach the compare so a recon claiming researched nodes raises phantoms
        /// against it - the exact case an <c>|| Count == 0</c> gate silently greened.
        /// </summary>
        private static void CompareTechNodes(
            CareerSaveSnapshot save, LedgerReconstructionSnapshot recon,
            LedgerDivergenceReport report)
        {
            if (!save.HasTechTree)
            {
                ParsekLog.Verbose(Tag, "CompareTechNodes: save has no tech facet -> skip");
                return;
            }

            if (!recon.HasTechSurface)
            {
                ParsekLog.Verbose(Tag,
                    $"CompareTechNodes: no reconstruction tech surface -> save-side count only " +
                    $"(saveUnlocked={save.UnlockedTechIds.Count.ToString(IC)}) uncompared");
                return;
            }
            report.FacetsCompared++;

            int phantoms = 0;
            foreach (string id in recon.ResearchedTechIds)
            {
                if (string.IsNullOrEmpty(id))
                    continue;
                if (!save.UnlockedTechIds.Contains(id))
                {
                    report.All.Add(new LedgerDivergence
                    {
                        Facet = DivergenceFacet.TechNode,
                        Kind = DivergenceKind.PhantomInRecon,
                        Identity = id,
                        ExpectedFromSave = double.NaN,
                        Reconstructed = double.NaN,
                        Detail = "tech node researched in recon but not unlocked in the save"
                    });
                    phantoms++;
                }
            }

            // Counted, NOT emitted per id (see the method doc): the delta-vs-absolute
            // asymmetry makes this number expected, not a divergence.
            int unlockedNotClaimed = 0;
            foreach (string id in save.UnlockedTechIds)
            {
                if (!recon.ResearchedTechIds.Contains(id))
                    unlockedNotClaimed++;
            }

            ParsekLog.Verbose(Tag,
                $"CompareTechNodes: saveUnlocked={save.UnlockedTechIds.Count.ToString(IC)} " +
                $"reconResearched={recon.ResearchedTechIds.Count.ToString(IC)} " +
                $"phantoms={phantoms.ToString(IC)} " +
                $"unlockedNotClaimedByRecon={unlockedNotClaimed.ToString(IC)} (expected: recon is delta-only)");
        }

        // ----------------------------------------------------------------
        // Part purchases (REPORT-ONLY census; no reconstruction surface exists)
        // ----------------------------------------------------------------

        /// <summary>
        /// Reports the save's purchased-part totals. CENSUS ONLY - there is no
        /// compare half, because there is nothing on the reconstruction side to
        /// compare against.
        ///
        /// WHY NO COMPARE HALF (the CompareTechNodes one-direction lesson, applied
        /// one step earlier). The recalc models tech-node RESEARCH; part unlock is
        /// derived at patch time from KSP's own part list
        /// (KspStatePatcher.AddPurchasedPartsForTech), so no ledger-side purchase set
        /// exists and none is planned. A compare half written against a surface
        /// nothing produces is unreachable code that reads like coverage: it can
        /// never execute, so it can never catch anything, while implying the facet is
        /// diffed. CompareTechNodes earned its ONE direction by naming exactly what
        /// the recon can and cannot state; the honest answer here is that it states
        /// nothing. Add the compare half back WITH the producer, not before it.
        /// </summary>
        private static void ComparePartPurchases(
            CareerSaveSnapshot save, LedgerReconstructionSnapshot recon,
            LedgerDivergenceReport report)
        {
            if (!save.HasTechTree)
            {
                ParsekLog.Verbose(Tag, "ComparePartPurchases: save has no part-purchase facet -> skip");
                return;
            }

            ParsekLog.Verbose(Tag,
                $"ComparePartPurchases: save-side census only (saveParts=" +
                $"{save.PurchasedPartNames.Count.ToString(IC)} techNodesWithParts=" +
                $"{save.TechNodePartCounts.Count.ToString(IC)}) uncompared " +
                $"(no reconstruction part-purchase surface exists)");
        }

        // ----------------------------------------------------------------
        // Strategies (REPORT-ONLY)
        // ----------------------------------------------------------------

        /// <summary>
        /// Compares the strategies the ledger has active at the walk's cutoff against the
        /// save's active set, both ways, for the ledger-MANAGED ids only (those the walk saw
        /// a StrategyActivate row for). A strategy stock had on before the save had a
        /// ledger is not the ledger's to state, so a save-active unmanaged id is counted in
        /// the log and never emitted. The two directions:
        ///   - managed, active in the ledger, absent from the save:
        ///     <see cref="DivergenceKind.PhantomInRecon"/> (a committed activation the
        ///     clock reached that stock never switched on, or a one-shot exchanger the
        ///     ledger never saw end);
        ///   - managed, active in the save, inactive in the ledger:
        ///     <see cref="DivergenceKind.MissingInRecon"/> (a committed deactivation stock
        ///     never applied, or an activation switched on before its committed UT).
        ///
        /// Compared only when the walk manages at least one strategy, so a career that
        /// never activated one through the ledger keeps its facet count (no committed spec
        /// pinning <c>facetsCompared=</c> changes). The save carries a STRATEGY node for a
        /// strategy stock has on (presence is the active signal), so the save side is
        /// exact.
        /// </summary>
        private static void CompareStrategies(
            CareerSaveSnapshot save, LedgerReconstructionSnapshot recon,
            LedgerDivergenceReport report)
        {
            if (!save.HasStrategySystem)
            {
                ParsekLog.Verbose(Tag, "CompareStrategies: save has no StrategySystem facet -> skip");
                return;
            }

            if (!recon.HasStrategySurface || recon.ManagedStrategyIds.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"CompareStrategies: no ledger-managed strategy -> save-side census only (saveStrategies=" +
                    $"{save.Strategies.Count.ToString(IC)} saveActive=" +
                    $"{save.ActiveStrategyIds.Count.ToString(IC)} surface=" +
                    $"{recon.HasStrategySurface.ToString(IC)}) uncompared");
                return;
            }
            report.FacetsCompared++;

            var managed = new List<string>(recon.ManagedStrategyIds);
            managed.Sort(StringComparer.Ordinal);
            var diverged = new List<string>();
            foreach (string id in managed)
            {
                if (string.IsNullOrEmpty(id)) continue;
                bool ledgerActive = recon.LedgerActiveStrategyIds.Contains(id);
                bool saveActive = save.ActiveStrategyIds.Contains(id);
                if (ledgerActive == saveActive) continue;
                diverged.Add(id);
                report.All.Add(new LedgerDivergence
                {
                    Facet = DivergenceFacet.Strategy,
                    Kind = ledgerActive ? DivergenceKind.PhantomInRecon : DivergenceKind.MissingInRecon,
                    Identity = id,
                    ExpectedFromSave = saveActive ? 1.0 : 0.0,
                    Reconstructed = ledgerActive ? 1.0 : 0.0,
                    Detail = ledgerActive
                        ? "strategy active in the ledger at the clock but not active in the save"
                        : "strategy active in the save but not active in the ledger at the clock"
                });
            }

            int unmanagedSaveActive = 0;
            foreach (string id in save.ActiveStrategyIds)
            {
                if (!recon.ManagedStrategyIds.Contains(id))
                    unmanagedSaveActive++;
            }

            ParsekLog.Info(Tag,
                $"CompareStrategies: managed=[{string.Join(",", managed.ToArray())}] " +
                $"ledgerActive=[{JoinSorted(recon.LedgerActiveStrategyIds)}] " +
                $"saveActive=[{JoinSorted(save.ActiveStrategyIds)}] " +
                $"diverged={diverged.Count.ToString(IC)} [{string.Join(",", diverged.ToArray())}] " +
                $"unmanagedSaveActive={unmanagedSaveActive.ToString(IC)}");
        }

        private static string JoinSorted(HashSet<string> ids)
        {
            if (ids == null || ids.Count == 0) return "";
            var list = new List<string>(ids);
            list.Sort(StringComparer.Ordinal);
            return string.Join(",", list.ToArray());
        }
    }
}
