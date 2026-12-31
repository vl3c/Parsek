using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Display helpers for GameAction — category labels, descriptions, and colors
    /// for rendering ledger actions in the Actions window.
    /// Analogous to <see cref="GameStateEventDisplay"/> for GameStateEvents.
    /// </summary>
    internal static class GameActionDisplay
    {
        /// <summary>
        /// Inserts a space before a capital letter unless the previous character is
        /// also uppercase. Preserves acronyms like "VAB" (stays "VAB") while
        /// expanding camel/pascal-cased names like "FirstMunFlyby" -> "First Mun Flyby".
        /// Returns the input unchanged if null or empty. Shared by the contract, facility
        /// and strategy display names (FacilityDisplayNames, StrategyDisplayNames).
        /// </summary>
        internal static string SpaceBeforeCapitals(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new System.Text.StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                // Space only when the previous character is not also uppercase, which
                // keeps runs of caps together ("VAB", "SPH", "RCS").
                if (i > 0 && char.IsUpper(c) && !char.IsUpper(s[i - 1]))
                    sb.Append(' ');
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// Pure: the label of a live-only row, e.g. <c>Income (Cheating) +500</c> or
        /// <c>Loss (Cheating) -500</c>; null for a row of another shape (a contract a debug
        /// menu completed, a strategy leg inside that completion), which reads as its usual
        /// description with the reason appended (<see cref="GetDescription"/>).
        /// </summary>
        internal static string FormatLiveOnlyIncome(GameAction action)
        {
            string reason = ModMoneyScope.DisplayReason(action.IncomeReason) ?? "unknown";
            switch (action.Type)
            {
                case GameActionType.KerbalHire:
                    // A kerbal the debug menu made (CheatKerbalCreation): free, live-only.
                    return string.Format(IC, "Hire ({0}): {1}", reason, action.KerbalName ?? "unknown");
                case GameActionType.ScienceLabEarning:
                    return string.Format(IC, "Income ({0}) +{1:0.#} sci", reason, action.ScienceAwarded);
                case GameActionType.ReputationEarning:
                    if (action.RepSource != ReputationSource.Other && action.RepSource != ReputationSource.LiveOnly)
                        return null;
                    return string.Format(IC, "Income ({0}) +{1:0.#} rep", reason, action.NominalRep);
                case GameActionType.FundsEarning:
                    if (action.FundsSource != FundsEarningSource.Other)
                        return null;
                    return string.Format(IC, "Income ({0}) +{1:0}", reason, action.FundsAwarded);
                case GameActionType.FundsSpending:
                    if (action.FundsSpendingSource != FundsSpendingSource.LiveOnly)
                        return null;
                    return string.Format(IC, "Loss ({0}) -{1:0}", reason, action.FundsSpent);
                case GameActionType.ScienceSpending:
                    if (!string.IsNullOrEmpty(action.NodeId))
                        return null;
                    return string.Format(IC, "Loss ({0}) -{1:0.#} sci", reason, action.Cost);
                case GameActionType.ReputationPenalty:
                    if (action.RepPenaltySource != ReputationPenaltySource.LiveOnly)
                        return null;
                    return string.Format(IC, "Loss ({0}) -{1:0.#} rep", reason, action.NominalPenalty);
                default:
                    return null;
            }
        }

        /// <summary>Human-readable description of the action.</summary>
        internal static string GetDescription(GameAction action, Game.Modes? currentMode)
        {
            if (action == null)
                return "";

            // A live-only row (design 3.15 step 9) names the stock reason it was filed under.
            if (action.IsLiveOnlyIncome)
            {
                string liveOnly = FormatLiveOnlyIncome(action);
                if (liveOnly != null)
                    return liveOnly;
                return GetDescriptionCore(action, currentMode) + " (" + ModMoneyScope.DisplayReason(action.IncomeReason) + ")";
            }
            return GetDescriptionCore(action, currentMode);
        }

        private static string FormatScienceLegSource(GameAction action)
        {
            return action.AwardCorrection ? "Mod's science correction" : "Strategy exchange";
        }

        private static string GetDescriptionCore(GameAction action, Game.Modes? currentMode)
        {
            switch (action.Type)
            {
                case GameActionType.ScienceEarning:
                    return string.Format(IC, "{0} +{1:0.#} sci",
                        action.SubjectId ?? "unknown", action.GetScienceAwardedPoolCredit());

                case GameActionType.ScienceSpending:
                    return string.Format(IC, "Tech: {0} -{1:0.#} sci",
                        action.NodeId ?? "unknown", action.Cost);

                case GameActionType.StrategyScienceDebit:
                    return string.Format(IC, "{0} -{1:0.#} sci", FormatScienceLegSource(action), action.Cost);

                case GameActionType.StrategyScienceCredit:
                    return string.Format(IC, "{0} +{1:0.#} sci", FormatScienceLegSource(action), action.ScienceAwarded);

                case GameActionType.ScienceLabEarning:
                    if (!string.IsNullOrEmpty(action.ScanBodyName))
                        return string.Format(IC, "Orbital survey of {0} +{1:0.#} sci",
                            action.ScanBodyName, action.ScienceAwarded);
                    return string.Format(IC, "Lab science {0} +{1:0.#} sci",
                        action.Method == ScienceMethod.Recovered ? "recovered" : "transmitted",
                        action.ScienceAwarded);

                case GameActionType.FundsEarning:
                    return string.Format(IC, "{0} +{1:0}",
                        FormatFundsSource(action.FundsSource), action.FundsAwarded);

                case GameActionType.FundsSpending:
                {
                    string label = string.Format(IC, "{0} -{1:0}",
                        FormatFundsSpendingSource(action.FundsSpendingSource), action.FundsSpent);
                    if (IsUnclaimedRolloutAction(action))
                        label += CancelledRolloutSuffix;
                    return label;
                }

                case GameActionType.FundsInitial:
                    return string.Format(IC, "Starting funds: {0:0}", action.InitialFunds);

                case GameActionType.ReputationEarning:
                    return string.Format(IC, "{0} +{1:0.#} rep",
                        FormatRepSource(action.RepSource), action.NominalRep);

                case GameActionType.ReputationPenalty:
                    return string.Format(IC, "{0} -{1:0.#} rep",
                        FormatRepPenaltySource(action.RepPenaltySource), action.NominalPenalty);

                case GameActionType.MilestoneAchievement:
                {
                    string desc = action.MilestoneId ?? "unknown";
                    if (action.MilestoneFundsAwarded != 0)
                        desc += string.Format(IC, " +{0:0} funds", action.MilestoneFundsAwarded);
                    if (action.MilestoneRepAwarded != 0)
                        desc += string.Format(IC, " +{0:0.#} rep", action.MilestoneRepAwarded);
                    if (action.MilestoneScienceAwarded != 0)
                        desc += string.Format(IC, " +{0:0.#} sci", action.MilestoneScienceAwarded);
                    return desc;
                }

                case GameActionType.ContractAccept:
                case GameActionType.ContractComplete:
                case GameActionType.ContractParameterComplete:
                case GameActionType.ContractFail:
                case GameActionType.ContractCancel:
                {
                    ContractNameSource ignored;
                    return GetContractDescription(action,
                        ResolveContractDisplayName(action, null, out ignored));
                }

                case GameActionType.KerbalAssignment:
                    return string.Format(IC, "{0} ({1})",
                        action.KerbalName ?? "unknown", action.KerbalRole ?? "unknown");

                case GameActionType.KerbalHire:
                    return GetKerbalHireDescription(action, currentMode);

                case GameActionType.KerbalRescue:
                    return "Rescue: " + (action.KerbalName ?? "unknown");

                case GameActionType.KerbalDismissal:
                    return "Dismiss: " + (action.KerbalName ?? "unknown");

                case GameActionType.KerbalRecovered:
                    return "Recovered: " + (action.KerbalName ?? "unknown");

                case GameActionType.VesselRecovered:
                    return "Vessel recovered: " + ResolveRecoveredVesselDisplayName(action);

                case GameActionType.VesselTerminated:
                    return "Vessel terminated: " + ResolveRecoveredVesselDisplayName(action);

                case GameActionType.VesselDestroyed:
                    return "Vessel destroyed: " + ResolveRecoveredVesselDisplayName(action);

                case GameActionType.VesselDamaged:
                    return "Vessel damaged: " + ResolveRecoveredVesselDisplayName(action);

                case GameActionType.MilestoneKindAchieved:
                    return "Milestone " + (action.MilestoneKind ?? "unknown") + ": " +
                        (action.MilestoneId ?? "unknown");

                case GameActionType.MilestoneRecordReached:
                    return "Record reached: " + (action.MilestoneId ?? "unknown") + " " +
                        (double.IsNaN(action.MilestoneRecordReach)
                            ? "unknown"
                            : action.MilestoneRecordReach.ToString("R", System.Globalization.CultureInfo.InvariantCulture));

                case GameActionType.VesselEnded:
                    return "Vessel lost: " + (action.EndedVesselName ?? "unknown");

                case GameActionType.ModProgress:
                    return string.IsNullOrEmpty(action.ModLabel)
                        ? "Mod progress: " + (action.ModId ?? "unknown") + " " + (action.ModSubject ?? "unknown")
                        : action.ModLabel;

                case GameActionType.ResourceScanUnlocked:
                    return string.IsNullOrEmpty(action.ScanBiomeName)
                        ? "Resource scan: " + (action.ScanBodyName ?? "unknown")
                        : "Resource scan: " + (action.ScanBodyName ?? "unknown") +
                          " (" + action.ScanBiomeName + ")";

                case GameActionType.KerbalExperience:
                    return GetKerbalExperienceDescription(action);

                case GameActionType.KerbalStandIn:
                    return string.Format("Stand-in: {0} for {1}",
                        action.KerbalName ?? "unknown", action.ReplacesKerbal ?? "unknown");

                case GameActionType.FacilityUpgrade:
                    // A downgrade row (stock's paid "Rebuild lvl N") is the same level-change
                    // row type; only the verb differs.
                    return string.Format(IC,
                        action.FacilityDowngrade
                            ? "Downgrade {0} \u2192 Lv.{1} -{2:0}"
                            : "Upgrade {0} \u2192 Lv.{1} -{2:0}",
                        FacilityDisplayNames.ResolveBuildingDisplayName(action.FacilityId),
                        action.FacilityLevelNumber, action.FacilityCost);

                case GameActionType.FacilityDestruction:
                    return FacilityDisplayNames.ResolveBuildingDisplayName(action.FacilityId) + " destroyed";

                case GameActionType.FacilityRepair:
                    return string.Format(IC, "Repair {0} -{1:0}",
                        FacilityDisplayNames.ResolveBuildingDisplayName(action.FacilityId),
                        action.FacilityCost);

                case GameActionType.StrategyActivate:
                    return string.Format(IC, "Activate: {0} ({1:P0} {2}\u2192{3})",
                        action.StrategyId ?? "unknown", action.Commitment,
                        action.SourceResource, action.TargetResource);

                case GameActionType.StrategyDeactivate:
                    return "Deactivate: " + (action.StrategyId ?? "unknown");

                case GameActionType.StockPoolAdjustment:
                    return string.Format(IC, "Pool adjustment ({0}) {1}{2}",
                        action.AdjustmentPool,
                        action.AdjustmentAmount >= 0 ? "+" : "",
                        action.AdjustmentPool == StockPool.Funds
                            ? action.AdjustmentAmount.ToString("0", IC)
                            : action.AdjustmentAmount.ToString("0.#", IC));

                default:
                    return action.Type.ToString();
            }
        }

        /// <summary>
        /// "XP: Jebediah Kerman (Landed Kerbin, Flight Kerbin, Recovered)" for a
        /// KerbalExperience row, from its encoded career-log entries. The ledger stores
        /// the entries, not an XP amount, so the row names what was logged.
        /// </summary>
        internal static string GetKerbalExperienceDescription(GameAction action)
        {
            string name = action != null && !string.IsNullOrEmpty(action.KerbalName) ? action.KerbalName : "unknown";
            List<KerbalCareerLogEntry> entries = action != null
                ? KerbalCareerLogEntry.ParseSet(action.KerbalCareerEntries)
                : null;
            if (entries == null || entries.Count == 0)
                return "XP: " + name;
            var parts = new List<string>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                string verb = HumanizeCareerLogType(entries[i].Type);
                parts.Add(string.IsNullOrEmpty(entries[i].Target) ? verb : verb + " " + entries[i].Target);
            }
            return "XP: " + name + " (" + string.Join(", ", parts.ToArray()) + ")";
        }

        private static string HumanizeCareerLogType(string type)
        {
            switch (type)
            {
                case "Land": return "Landed";
                case "Recover": return "Recovered";
                case "Orbit": return "Orbited";
                case "Suborbit": return "Suborbital";
                case "Flyby": return "Flew by";
                case "Escape": return "Escaped";
                case "PlantFlag": return "Planted flag";
                case "Die": return "Died";
                case "Flight": return "Flight";
                default: return string.IsNullOrEmpty(type) ? "Logged" : type;
            }
        }

        /// <summary>Where a contract row's name came from (for the Timeline's summary log).</summary>
        internal enum ContractNameSource
        {
            /// <summary>The action's own <see cref="GameAction.ContractTitle"/>.</summary>
            OwnTitle,
            /// <summary>The title of the same contract's accept action in the ledger passed in.</summary>
            AcceptTitle,
            /// <summary>No title anywhere; the contract type (own, else the accept's), humanized.</summary>
            ContractType,
            /// <summary>Only the contract id: its accept is outside the ledger (pre-Parsek or tombstoned).</summary>
            IdFallback
        }

        /// <summary>
        /// Contract id -> that contract's accept action, over the ledger the caller shows
        /// (the Timeline passes <c>EffectiveState.ComputeELS()</c>, so a tombstoned accept
        /// is absent and its outcome rows fall back). Ledger rows converted before outcome
        /// actions carried their own title find their name here. An accept with a title
        /// wins over one without.
        /// </summary>
        internal static Dictionary<string, GameAction> BuildContractAcceptIndex(
            IReadOnlyList<GameAction> actions)
        {
            var index = new Dictionary<string, GameAction>(StringComparer.Ordinal);
            if (actions == null) return index;
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null || a.Type != GameActionType.ContractAccept) continue;
                if (string.IsNullOrEmpty(a.ContractId)) continue;
                GameAction existing;
                if (index.TryGetValue(a.ContractId, out existing)
                    && !string.IsNullOrEmpty(existing.ContractTitle))
                    continue;
                index[a.ContractId] = a;
            }
            return index;
        }

        /// <summary>
        /// The name a contract row shows, never "unknown": the action's own title, else
        /// the title of the contract's accept in <paramref name="acceptIndex"/> (may be
        /// null), else the humanized contract type, else <see cref="FormatContractIdFallback"/>.
        /// </summary>
        internal static string ResolveContractDisplayName(
            GameAction action,
            IReadOnlyDictionary<string, GameAction> acceptIndex,
            out ContractNameSource source)
        {
            if (action != null && !string.IsNullOrEmpty(action.ContractTitle))
            {
                source = ContractNameSource.OwnTitle;
                return action.ContractTitle;
            }

            GameAction accept = null;
            if (action != null && acceptIndex != null && !string.IsNullOrEmpty(action.ContractId))
                acceptIndex.TryGetValue(action.ContractId, out accept);

            if (accept != null && !string.IsNullOrEmpty(accept.ContractTitle))
            {
                source = ContractNameSource.AcceptTitle;
                return accept.ContractTitle;
            }

            string type = action != null && !string.IsNullOrEmpty(action.ContractType)
                ? action.ContractType
                : accept?.ContractType;
            if (!string.IsNullOrEmpty(type))
            {
                source = ContractNameSource.ContractType;
                // Stock class names already end in "Contract" (SatelliteContract), so the
                // suffix is dropped before " contract" is appended once.
                string baseType = type.EndsWith("Contract", StringComparison.Ordinal) && type.Length > "Contract".Length
                    ? type.Substring(0, type.Length - "Contract".Length)
                    : type;
                return SpaceBeforeCapitals(baseType) + " contract";
            }

            source = ContractNameSource.IdFallback;
            return FormatContractIdFallback(action?.ContractId);
        }

        /// <summary>
        /// Readable text for a contract known only by its id: <c>Contract 7a726c83</c> (the
        /// first block of the stock GUID, enough to tell two contracts apart in one list).
        /// </summary>
        internal static string FormatContractIdFallback(string contractId)
        {
            if (string.IsNullOrEmpty(contractId)) return "Unnamed contract";
            string shortId = contractId;
            int dash = shortId.IndexOf('-');
            if (dash > 0) shortId = shortId.Substring(0, dash);
            if (shortId.Length > 8) shortId = shortId.Substring(0, 8);
            return "Contract " + shortId;
        }

        /// <summary>
        /// Every contract accept in <paramref name="actions"/>, grouped by contract id in
        /// list order, for <see cref="FindAcceptForOutcome"/>. Unlike
        /// <see cref="BuildContractAcceptIndex"/> (one titled accept per id, for the name)
        /// it keeps each re-accept, whose deadline is its own.
        /// </summary>
        internal static Dictionary<string, List<GameAction>> BuildContractAcceptHistory(
            IReadOnlyList<GameAction> actions)
        {
            var history = new Dictionary<string, List<GameAction>>(StringComparer.Ordinal);
            if (actions == null) return history;
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null || a.Type != GameActionType.ContractAccept) continue;
                if (string.IsNullOrEmpty(a.ContractId)) continue;
                List<GameAction> accepts;
                if (!history.TryGetValue(a.ContractId, out accepts))
                {
                    accepts = new List<GameAction>();
                    history[a.ContractId] = accepts;
                }
                accepts.Add(a);
            }
            return history;
        }

        /// <summary>
        /// The accept an outcome row closes: the latest accept of the same contract at or
        /// before the outcome's UT. Null when the ledger holds none.
        /// </summary>
        internal static GameAction FindAcceptForOutcome(
            IReadOnlyDictionary<string, List<GameAction>> acceptHistory, GameAction outcome)
        {
            if (acceptHistory == null || outcome == null || string.IsNullOrEmpty(outcome.ContractId))
                return null;
            List<GameAction> accepts;
            if (!acceptHistory.TryGetValue(outcome.ContractId, out accepts)) return null;
            GameAction best = null;
            for (int i = 0; i < accepts.Count; i++)
            {
                if (accepts[i].UT <= outcome.UT && (best == null || accepts[i].UT >= best.UT))
                    best = accepts[i];
            }
            return best;
        }

        /// <summary>
        /// Pure: true when a <c>ContractFail</c> row is the contract's deadline running
        /// out (stock's <c>DeadlineExpired</c>, which fires the same <c>onFailed</c>
        /// event), judged against the accept it closes with the ledger's own test
        /// (<see cref="ContractsModule.IsDeadlineExpiryFail"/>). A fail with no accept on
        /// the ledger, or before its deadline, is a failure.
        /// </summary>
        internal static bool IsExpiredContractFail(GameAction fail, GameAction accept)
        {
            if (fail == null || accept == null || fail.Type != GameActionType.ContractFail)
                return false;
            return ContractsModule.IsDeadlineExpiryFail(fail.UT, accept.DeadlineUT, accept.UT);
        }

        /// <summary>Row text for the four contract action types, given the resolved name.</summary>
        internal static string GetContractDescription(GameAction action, string displayName)
        {
            return GetContractDescription(action, displayName, null);
        }

        /// <summary>
        /// Row text for the four contract action types, given the resolved name and the
        /// accept the row closes (may be null): a fail at or after that accept's deadline
        /// reads <c>Expired: name</c>, any other fail <c>Fail: name</c>.
        /// </summary>
        internal static string GetContractDescription(GameAction action, string displayName,
                                                      GameAction closedAccept)
        {
            if (action == null) return "";
            switch (action.Type)
            {
                case GameActionType.ContractAccept:
                    return "Accept: " + displayName;

                case GameActionType.ContractComplete:
                {
                    string desc = "Complete: " + displayName;
                    if (action.FundsReward != 0)
                        desc += string.Format(IC, " +{0:0} funds", action.FundsReward);
                    return desc;
                }

                case GameActionType.ContractParameterComplete:
                {
                    string desc = "Contract objective done: " + displayName;
                    if (action.FundsReward != 0)
                        desc += string.Format(IC, " +{0:0} funds", action.FundsReward);
                    return desc;
                }

                case GameActionType.ContractFail:
                    return (IsExpiredContractFail(action, closedAccept) ? "Expired: " : "Fail: ")
                        + displayName;

                case GameActionType.ContractCancel:
                    return (action.ContractRequirementsLost ? "Ended: " : "Cancel: ") + displayName;

                default:
                    return displayName;
            }
        }

        internal static bool IsContractActionType(GameActionType type)
        {
            return type == GameActionType.ContractAccept
                || type == GameActionType.ContractComplete
                || type == GameActionType.ContractParameterComplete
                || type == GameActionType.ContractFail
                || type == GameActionType.ContractCancel;
        }

        internal static string GetKerbalHireDescription(GameAction action, Game.Modes? currentMode)
        {
            string kerbalName = action?.KerbalName ?? "unknown";
            if (!ShouldShowFundsForKerbalHire(action, currentMode))
                return "Hire: " + kerbalName;

            return string.Format(IC, "Hire: {0} -{1:0} funds", kerbalName, action.HireCost);
        }

        internal static bool ShouldShowFundsForKerbalHire(GameAction action, Game.Modes? currentMode)
        {
            if (action == null || action.HireCost <= 0f)
                return false;

            if (!currentMode.HasValue)
                return true;

            switch (currentMode.Value)
            {
                case Game.Modes.SANDBOX:
                case Game.Modes.SCIENCE_SANDBOX:
                case Game.Modes.MISSION_BUILDER:
                case Game.Modes.MISSION:
                    return false;

                default:
                    return true;
            }
        }

        /// <summary>Color for the action type: green for earnings, red for spending, white for neutral.</summary>
        internal static Color GetColor(GameActionType type)
        {
            switch (type)
            {
                // Earnings — green
                case GameActionType.ScienceEarning:
                case GameActionType.StrategyScienceCredit:
                case GameActionType.ScienceLabEarning:
                case GameActionType.FundsEarning:
                case GameActionType.ReputationEarning:
                case GameActionType.MilestoneAchievement:
                case GameActionType.ResourceScanUnlocked:
                case GameActionType.ModProgress:
                case GameActionType.ContractComplete:
                case GameActionType.ContractParameterComplete:
                case GameActionType.KerbalRescue:
                    return new Color(0.5f, 1f, 0.5f);

                // Spending / penalties — red
                case GameActionType.ScienceSpending:
                case GameActionType.StrategyScienceDebit:
                case GameActionType.FundsSpending:
                case GameActionType.ReputationPenalty:
                case GameActionType.ContractFail:
                case GameActionType.ContractCancel:
                case GameActionType.KerbalHire:
                case GameActionType.FacilityUpgrade:
                case GameActionType.FacilityRepair:
                case GameActionType.FacilityDestruction:
                    return new Color(1f, 0.5f, 0.5f);

                // Neutral — white
                default:
                    return Color.white;
            }
        }

        // ---- Formatting helpers ----

        /// <summary>
        /// Bug #452: a <see cref="FundsSpendingSource.VesselBuild"/> action that has no
        /// owning recording but carries the <c>"rollout:"</c> dedup tag set by
        /// <see cref="LedgerOrchestrator.OnVesselRolloutSpending"/> represents a rollout
        /// the player never adopted by launching+committing a recording (typically a
        /// rolled-out vessel cancelled before launch). We render those with a
        /// <c>"(cancelled rollout)"</c> suffix so they're visibly distinguishable from
        /// adopted (recording-tagged) build costs in the Actions / Ledger UI.
        /// </summary>
        internal static bool IsUnclaimedRolloutAction(GameAction action)
        {
            if (action == null) return false;
            if (action.Type != GameActionType.FundsSpending) return false;
            // VesselBuild check is defensive — currently the only "rollout:" producer is
            // OnVesselRolloutSpending, but pin the contract to prevent future misclassification.
            if (action.FundsSpendingSource != FundsSpendingSource.VesselBuild) return false;
            if (!string.IsNullOrEmpty(action.RecordingId)) return false;
            if (string.IsNullOrEmpty(action.DedupKey)) return false;
            return action.DedupKey.StartsWith(LedgerOrchestrator.RolloutDedupPrefix, StringComparison.Ordinal);
        }

        /// <summary>
        /// The vessel name a <see cref="GameActionType.VesselRecovered"/> /
        /// <see cref="GameActionType.VesselTerminated"/> row shows: the ship's CURRENT display
        /// name, read through the row's <see cref="GameAction.RecordingId"/> (the owning
        /// committed recording's <see cref="Recording.VesselName"/>, which the vessel-name apply
        /// pass keeps equal to the player's name decision), else the stored
        /// <see cref="GameAction.RecoveredVesselName"/>, else <c>"unknown"</c>. The stored value
        /// is never rewritten (design-vessel-and-mission-names.md 7.11), so a cache that bakes
        /// this text keys on <see cref="DisplayNames.Version"/>. A
        /// <see cref="GameActionType.VesselDestroyed"/> or
        /// <see cref="GameActionType.VesselDamaged"/> row's ship is its
        /// <see cref="GameAction.LostRecordingId"/>'s.
        /// </summary>
        internal static string ResolveRecoveredVesselDisplayName(GameAction action)
        {
            if (action == null) return "unknown";
            string ownerId = action.Type == GameActionType.VesselDestroyed
                || action.Type == GameActionType.VesselDamaged
                ? action.LostRecordingId : action.RecordingId;
            Recording owner = string.IsNullOrEmpty(ownerId)
                ? null
                : RecordingStore.FindRecordingById(ownerId);
            if (owner != null && !string.IsNullOrEmpty(owner.VesselName))
                return owner.VesselName;
            return action.RecoveredVesselName ?? "unknown";
        }

        /// <summary>
        /// Suffix appended to <see cref="FundsSpending"/>(VesselBuild) entries that
        /// match <see cref="IsUnclaimedRolloutAction"/>. Shared between the Actions
        /// renderer (<see cref="GetDescription"/>) and the Timeline renderer
        /// (<see cref="TimelineEntryDisplay.GetGameActionText"/>) so both views agree.
        /// </summary>
        internal const string CancelledRolloutSuffix = " (cancelled rollout)";

        private static string FormatFundsSource(FundsEarningSource source)
        {
            switch (source)
            {
                case FundsEarningSource.ContractComplete: return "Contract";
                case FundsEarningSource.ContractAdvance:  return "Advance";
                case FundsEarningSource.Recovery:         return "Recovery";
                case FundsEarningSource.Milestone:        return "Milestone";
                case FundsEarningSource.Strategy:         return "Strategy";
                default:                                  return "Funds";
            }
        }

        private static string FormatFundsSpendingSource(FundsSpendingSource source)
        {
            switch (source)
            {
                case FundsSpendingSource.VesselBuild:     return "Vessel build";
                case FundsSpendingSource.FacilityUpgrade: return "Facility upgrade";
                case FundsSpendingSource.FacilityRepair:  return "Facility repair";
                case FundsSpendingSource.KerbalHire:      return "Hire";
                case FundsSpendingSource.ContractPenalty:  return "Contract penalty";
                case FundsSpendingSource.Strategy:        return "Strategy";
                case FundsSpendingSource.StrategyConverter:
                    return "Strategy converter";
                case FundsSpendingSource.Other:           return "Part";
                case FundsSpendingSource.PartUpgrade:     return "Part upgrade";
                case FundsSpendingSource.LiveOnly:        return "Loss";
                default:                                  return "Expense";
            }
        }

        private static string FormatRepSource(ReputationSource source)
        {
            switch (source)
            {
                case ReputationSource.ContractComplete: return "Contract";
                case ReputationSource.Milestone:        return "Milestone";
                case ReputationSource.Strategy:         return "Strategy";
                case ReputationSource.LiveOnly:         return "Income";
                default:                                return "Rep";
            }
        }

        private static string FormatRepPenaltySource(ReputationPenaltySource source)
        {
            switch (source)
            {
                case ReputationPenaltySource.ContractFail:    return "Contract fail";
                case ReputationPenaltySource.ContractDecline: return "Contract decline";
                case ReputationPenaltySource.KerbalDeath:     return "Kerbal death";
                case ReputationPenaltySource.Strategy:        return "Strategy";
                case ReputationPenaltySource.StrategyConverter:
                    return "Strategy converter";
                case ReputationPenaltySource.LiveOnly:        return "Loss";
                default:                                      return "Penalty";
            }
        }
    }
}
