using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Display helpers for timeline entries — tier classification, display text generation,
    /// and type mapping. Analogous to <see cref="GameActionDisplay"/> for game actions.
    /// </summary>
    internal static class TimelineEntryDisplay
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// Returns the default significance tier for the given entry type.
        /// T1 = Overview (mission structure), T2 = Detail (resource transactions).
        /// </summary>
        internal static SignificanceTier GetTier(TimelineEntryType type)
        {
            switch (type)
            {
                case TimelineEntryType.RecordingStart:
                case TimelineEntryType.VesselSpawn:
                case TimelineEntryType.CrewDeath:
                case TimelineEntryType.UnfinishedFlightSeparation:
                case TimelineEntryType.MilestoneAchievement:
                case TimelineEntryType.ContractComplete:
                case TimelineEntryType.ContractFail:
                case TimelineEntryType.FacilityUpgrade:
                case TimelineEntryType.FacilityDestruction:
                case TimelineEntryType.FundsInitial:
                case TimelineEntryType.ScienceInitial:
                case TimelineEntryType.ReputationInitial:
                    return SignificanceTier.T1;

                default:
                    return SignificanceTier.T2;
            }
        }

        /// <summary>
        /// The default tier of a ledger action's row. A tech node unlock
        /// (<see cref="GameActionType.ScienceSpending"/>) is a headline career step and
        /// shows in Overview, although its entry type is T2: the strategy science debit
        /// shares that entry type and stays a Details row, as do part purchases.
        /// </summary>
        internal static SignificanceTier GetGameActionTier(GameActionType actionType,
            TimelineEntryType entryType)
        {
            if (actionType == GameActionType.ScienceSpending)
                return SignificanceTier.T1;
            return GetTier(entryType);
        }

        /// <summary>
        /// The tier of a legacy GameStateEvent row (one with no ledger twin): a tech node
        /// unlock is T1 like its ledger form; every other legacy row is T2.
        /// </summary>
        internal static SignificanceTier GetLegacyEventTier(GameStateEventType eventType)
        {
            return eventType == GameStateEventType.TechResearched
                ? SignificanceTier.T1
                : SignificanceTier.T2;
        }

        /// <summary>
        /// Returns true if this game action type is a deliberate player action (KSC decisions).
        /// Returns false for gameplay events (consequences of flight, milestones, etc.).
        /// </summary>
        internal static bool IsPlayerAction(TimelineEntryType type)
        {
            switch (type)
            {
                case TimelineEntryType.ScienceSpending:      // tech unlock
                case TimelineEntryType.FundsSpending:        // vessel build, facility, hire
                case TimelineEntryType.ContractAccept:       // accepted contract
                case TimelineEntryType.ContractCancel:       // cancelled contract
                case TimelineEntryType.KerbalHire:           // hired kerbal
                case TimelineEntryType.FacilityUpgrade:      // upgraded facility
                case TimelineEntryType.FacilityRepair:       // repaired facility
                case TimelineEntryType.StrategyActivate:     // activated strategy
                case TimelineEntryType.StrategyDeactivate:   // deactivated strategy
                case TimelineEntryType.FundsInitial:         // career seed
                case TimelineEntryType.ScienceInitial:       // career seed
                case TimelineEntryType.ReputationInitial:    // career seed
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Display text for a recording start event, including mission duration and location.
        /// <paramref name="missionName"/> is the launch's mission display name
        /// (<c>MissionStore.DisplayNameForTree</c>): on a Launch row whose mission name differs
        /// from the vessel name the row reads "Launch: Mission (Vessel) ...", because one mission
        /// can carry several ships and a mission rename never renames a ship (owner ruling
        /// 2026-12-04). Equal, blank or an EVA row: the vessel name alone, as before.
        /// </summary>
        internal static string GetRecordingStartText(string vesselName, double durationSeconds,
            bool isEva, string parentVesselName,
            string startBodyName = null, string startBiome = null, string launchSiteName = null,
            string missionName = null)
        {
            string prefix = isEva ? "EVA" : "Launch";
            string duration = FormatDuration(durationSeconds);

            var sb = new System.Text.StringBuilder();
            sb.Append(prefix);
            sb.Append(": ");
            if (LaunchRowShowsMissionName(isEva, missionName, vesselName))
            {
                sb.Append(missionName);
                sb.Append(" (");
                sb.Append(vesselName);
                sb.Append(")");
            }
            else
            {
                sb.Append(vesselName);
            }

            // EVA shows source vessel: "EVA: Jeb from Mun Lander"
            if (isEva && !string.IsNullOrEmpty(parentVesselName))
                sb.Append($" from {parentVesselName}");

            // Location context: prefer launch site name over biome for launches
            // "from Launch Pad on Kerbin" > "at KSC on Kerbin" > "on Kerbin"
            string locationName = !string.IsNullOrEmpty(launchSiteName) ? launchSiteName : startBiome;
            if (!string.IsNullOrEmpty(locationName) && !string.IsNullOrEmpty(startBodyName))
            {
                string prep = !string.IsNullOrEmpty(launchSiteName) ? "from" : "at";
                sb.Append($" {prep} {locationName} on {startBodyName}");
            }
            else if (!string.IsNullOrEmpty(startBodyName))
                sb.Append($" on {startBodyName}");

            if (!string.IsNullOrEmpty(duration))
                sb.Append($" (MET {duration})");

            return sb.ToString();
        }

        /// <summary>
        /// Whether a start row names its mission ahead of the vessel: a Launch row (never an
        /// EVA row) whose mission display name is set and differs from the vessel name (raw
        /// ordinal compare, the vessel-name rule).
        /// </summary>
        internal static bool LaunchRowShowsMissionName(bool isEva, string missionName, string vesselName)
        {
            return !isEva
                && !string.IsNullOrEmpty(missionName)
                && !string.Equals(missionName, vesselName, System.StringComparison.Ordinal);
        }

        /// <summary>
        /// Formats a duration in seconds as a human-readable string showing only non-zero components.
        /// E.g., 90061 seconds -> "1d 1h 1m 1s". Returns empty string for zero or negative.
        /// </summary>
        internal static string FormatDuration(double seconds)
            => ParsekTimeFormat.FormatDurationFull(seconds);

        /// <summary>
        /// Display text for an Unfinished-Flight separation event:
        /// "Unfinished Flight: Booster Y" — the row keeps Fly and Seal
        /// buttons so the player can either re-fly the sibling directly
        /// from the timeline or close the slot. Once the player merges (or
        /// otherwise finalizes) the re-flight, the recording is no longer
        /// an Unfinished Flight and TimelineBuilder emits a plain
        /// <see cref="GetSeparationText"/> entry instead.
        /// </summary>
        internal static string GetUnfinishedFlightSeparationText(string vesselName)
        {
            string name = string.IsNullOrEmpty(vesselName) ? "<unnamed>" : vesselName;
            return $"Unfinished Flight: {name}";
        }

        /// <summary>
        /// Display text for a regular separation event (post-merge or any
        /// non-UF tree-child): "Separation: Booster Y" — same shape the
        /// table uses for "Launch: Vessel Name", just for the staging
        /// split that produced this child.
        /// </summary>
        internal static string GetSeparationText(string vesselName)
        {
            string name = string.IsNullOrEmpty(vesselName) ? "<unnamed>" : vesselName;
            return $"Separation: {name}";
        }

        /// <summary>
        /// Display text for a crew death event: "Lost: Bob Kerman (Vessel Name)". When the
        /// stock crew respawn was on at the death (owner ruling S8), a finite
        /// <paramref name="respawnSeconds"/> appends when he is back:
        /// "Lost: Bob Kerman (Vessel Name), respawns after 2h 0m".
        /// </summary>
        internal static string GetCrewDeathText(
            string kerbalName, string vesselName, double respawnSeconds = double.NaN)
        {
            string text = string.IsNullOrEmpty(vesselName)
                ? $"Lost: {kerbalName ?? "unknown"}"
                : $"Lost: {kerbalName ?? "unknown"} ({vesselName})";
            if (!double.IsNaN(respawnSeconds) && !double.IsInfinity(respawnSeconds) && respawnSeconds >= 0.0)
                text += ", respawns after " + ParsekTimeFormat.FormatDuration(respawnSeconds);
            return text;
        }

        /// <summary>
        /// Display text for a vessel spawn event with situation context.
        /// Uses VesselSituation if available ("Orbiting Kerbin", "Landed on Mun"),
        /// falls back to terminal state name, falls back to no parenthetical.
        /// </summary>
        internal static string GetVesselSpawnText(string vesselName, TerminalState? state,
            string vesselSituation, bool isEva, string parentVesselName,
            string terminalOrbitBody, string segmentBodyName, string endBiome = null)
        {
            // Boarded EVA: "Board: Jeb (Mun Lander)" - kerbal returned to parent vessel
            if (isEva && state == TerminalState.Boarded && !string.IsNullOrEmpty(parentVesselName))
                return $"Board: {vesselName} ({parentVesselName})";

            // Prefer the full situation string (includes body name)
            // Inject biome if available: "Landed Mun" -> "Landed at Midlands on Mun"
            if (!string.IsNullOrEmpty(vesselSituation))
            {
                if (!string.IsNullOrEmpty(endBiome))
                    return $"Spawn: {vesselName} ({InjectBiomeIntoSituation(vesselSituation, endBiome)})";
                return $"Spawn: {vesselName} ({vesselSituation})";
            }

            // Fall back to terminal state with body context
            string stateText = FormatTerminalState(state);
            if (!string.IsNullOrEmpty(stateText))
            {
                string body = !string.IsNullOrEmpty(terminalOrbitBody) ? terminalOrbitBody : segmentBodyName;
                if (!string.IsNullOrEmpty(body))
                {
                    bool usesOn = state == TerminalState.Landed || state == TerminalState.Splashed;
                    if (usesOn && !string.IsNullOrEmpty(endBiome))
                        return $"Spawn: {vesselName} ({stateText} at {endBiome} on {body})";
                    return usesOn
                        ? $"Spawn: {vesselName} ({stateText} on {body})"
                        : $"Spawn: {vesselName} ({stateText} {body})";
                }
                return $"Spawn: {vesselName} ({stateText})";
            }

            return $"Spawn: {vesselName}";
        }

        /// <summary>
        /// Injects biome into a VesselSituation string like "Landed Mun" -> "Landed at Midlands on Mun".
        /// Only applies to surface situations (Landed, Splashed, Prelaunch). Orbital situations pass through unchanged.
        /// </summary>
        internal static string InjectBiomeIntoSituation(string vesselSituation, string biome)
        {
            if (string.IsNullOrEmpty(vesselSituation) || string.IsNullOrEmpty(biome))
                return vesselSituation;

            // VesselSituation format is "{situation} {bodyName}" e.g. "Landed Mun", "ORBITING Kerbin"
            // For surface situations, insert "at {biome} on" before body
            int spaceIdx = vesselSituation.IndexOf(' ');
            if (spaceIdx < 0) return vesselSituation;

            string sit = vesselSituation.Substring(0, spaceIdx);
            string body = vesselSituation.Substring(spaceIdx + 1);

            // Only inject biome for surface situations
            string sitUpper = sit.ToUpperInvariant();
            if (sitUpper == "LANDED" || sitUpper == "SPLASHED" || sitUpper == "PRELAUNCH")
                return $"{sit} at {biome} on {body}";

            return vesselSituation;
        }

        /// <summary>Maps a terminal state to human-readable text. Null returns empty string.</summary>
        internal static string FormatTerminalState(TerminalState? state)
        {
            if (state == null) return "";
            switch (state.Value)
            {
                case TerminalState.Orbiting:   return "Orbiting";
                case TerminalState.Landed:     return "Landed";
                case TerminalState.Splashed:   return "Splashed";
                case TerminalState.SubOrbital: return "Sub-orbital";
                case TerminalState.Destroyed:  return "Destroyed";
                case TerminalState.Recovered:  return "Recovered";
                case TerminalState.Docked:     return "Docked";
                case TerminalState.Boarded:    return "Boarded";
                case TerminalState.Disassembled: return "Disassembled";
                default:                       return "";
            }
        }

        /// <summary>
        /// Humanizes a KSP science subject ID.
        /// "crewReport@KerbinSrfLaunchpad" → "Crew Report @ Kerbin Srf Launchpad"
        /// </summary>
        internal static string HumanizeSubjectId(string subjectId)
        {
            if (string.IsNullOrEmpty(subjectId)) return subjectId;

            // Split at @ into experiment and location
            int atIdx = subjectId.IndexOf('@');
            string experiment = atIdx >= 0 ? subjectId.Substring(0, atIdx) : subjectId;
            string location = atIdx >= 0 ? subjectId.Substring(atIdx + 1) : "";

            // Insert spaces before uppercase letters (camelCase → spaced)
            experiment = InsertSpacesBeforeUppercase(experiment);
            location = InsertSpacesBeforeUppercase(location);

            // Capitalize first letter
            if (experiment.Length > 0)
                experiment = char.ToUpper(experiment[0]) + experiment.Substring(1);

            // Clean up redundant KSP situation prefixes
            // "Srf Landed" → "Landed", "Srf Splashed" → "Splashed" (Srf is redundant with these)
            location = location.Replace("Srf Landed ", "Landed ");
            location = location.Replace("Srf Splashed ", "Splashed ");
            // "Srf" without Landed/Splashed (e.g. "KerbinSrf" → "Kerbin Srf") — strip standalone Srf
            location = location.Replace(" Srf ", " ");
            if (location.EndsWith(" Srf"))
                location = location.Substring(0, location.Length - 4);

            if (string.IsNullOrEmpty(location))
                return experiment;
            return $"{experiment} @ {location}";
        }

        /// <summary>A strategy's display name: stock's localized title, else the humanized
        /// config name (<see cref="StrategyDisplayNames.Resolve"/>, shared with the Career
        /// window).</summary>
        internal static string HumanizeStrategyId(string strategyId)
            => StrategyDisplayNames.Resolve(strategyId);

        private static string InsertSpacesBeforeUppercase(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new System.Text.StringBuilder(s.Length + 8);
            sb.Append(s[0]);
            for (int i = 1; i < s.Length; i++)
            {
                if (char.IsUpper(s[i]) && !char.IsUpper(s[i - 1]))
                    sb.Append(' ');
                sb.Append(s[i]);
            }
            return sb.ToString();
        }


        /// <summary>
        /// Display text for a game action timeline entry.
        /// Custom handling for science subjects (humanized), kerbal assignments (with vessel),
        /// ScienceInitial, and ReputationInitial. All others delegate to GameActionDisplay.
        /// </summary>
        internal static string GetGameActionText(GameAction action, string vesselName, Game.Modes? currentMode)
        {
            if (action == null)
                return "";

            // A live-only gain or loss (a cheat, design 3.15 step 9) reads as in the Actions
            // window ("Loss (Cheating) -500"), never as a tech or a part purchase.
            if (action.IsLiveOnlyIncome && action.Type != GameActionType.KerbalHire)
            {
                string liveOnly = GameActionDisplay.FormatLiveOnlyIncome(action);
                if (liveOnly != null)
                    return liveOnly;
            }

            switch (action.Type)
            {
                case GameActionType.ScienceInitial:
                    return string.Format(IC, "Starting science: {0:F1}", action.InitialScience);

                case GameActionType.ReputationInitial:
                    return string.Format(IC, "Starting reputation: {0:F0}", action.InitialReputation);

                case GameActionType.MilestoneAchievement:
                    return GetMilestoneAchievementText(
                        action.MilestoneId,
                        action.MilestoneFundsAwarded,
                        action.MilestoneRepAwarded,
                        action.MilestoneScienceAwarded);

                case GameActionType.StrategyActivate:
                {
                    string sid = HumanizeStrategyId(action.StrategyId);
                    return string.Format(IC, "Activate: {0} ({1:P0} {2}\u2192{3})",
                        sid, action.Commitment, action.SourceResource, action.TargetResource);
                }

                case GameActionType.StrategyDeactivate:
                    return "Deactivate: " + HumanizeStrategyId(action.StrategyId);

                case GameActionType.FundsSpending:
                {
                    // Part purchases (source==Other) carry the part name in DedupKey.
                    // Render it inline so the row is self-describing: the legacy
                    // PartPurchased twin that used to supply the name is now de-duped
                    // away in TimelineBuilder.
                    if (action.FundsSpendingSource == FundsSpendingSource.Other)
                    {
                        string part = string.IsNullOrEmpty(action.DedupKey) ? "part" : action.DedupKey;
                        return string.Format(IC, "Part: {0} -{1:0}", part, action.FundsSpent);
                    }
                    if (action.FundsSpendingSource == FundsSpendingSource.PartUpgrade)
                    {
                        string upgrade = string.IsNullOrEmpty(action.DedupKey) ? "upgrade" : action.DedupKey;
                        return string.Format(IC, "Part upgrade: {0} -{1:0}", upgrade, action.FundsSpent);
                    }

                    string source;
                    switch (action.FundsSpendingSource)
                    {
                        case FundsSpendingSource.VesselBuild:     source = "Build"; break;
                        case FundsSpendingSource.FacilityUpgrade: source = "Facility upgrade"; break;
                        case FundsSpendingSource.FacilityRepair:  source = "Facility repair"; break;
                        case FundsSpendingSource.KerbalHire:      source = "Hire"; break;
                        case FundsSpendingSource.ContractPenalty:  source = "Contract penalty"; break;
                        case FundsSpendingSource.Strategy:        source = "Strategy"; break;
                        case FundsSpendingSource.StrategyConverter:
                            source = "Strategy converter"; break;
                        default:                                  source = "Expense"; break;
                    }
                    string label = string.Format(IC, "{0} -{1:0}", source, action.FundsSpent);
                    // Bug #452: distinguish unclaimed cancelled-rollout entries from
                    // adopted (recording-tagged) build costs in the timeline view.
                    if (GameActionDisplay.IsUnclaimedRolloutAction(action))
                        label += GameActionDisplay.CancelledRolloutSuffix;
                    return label;
                }

                case GameActionType.ScienceSpending:
                {
                    string node = InsertSpacesBeforeUppercase(action.NodeId ?? "unknown");
                    if (node.Length > 0) node = char.ToUpper(node[0]) + node.Substring(1);
                    return string.Format(IC, "Tech: {0} -{1:0.#} sci", node, action.Cost);
                }

                case GameActionType.ScienceEarning:
                    return string.Format(IC, "{0} +{1:0.#} sci",
                        HumanizeSubjectId(action.SubjectId ?? "unknown"), action.GetScienceAwardedPoolCredit());

                case GameActionType.KerbalAssignment:
                {
                    string crew = string.Format(IC, "Assign: {0} ({1})",
                        action.KerbalName ?? "unknown", action.KerbalRole ?? "unknown");
                    if (!string.IsNullOrEmpty(vesselName))
                        crew += $" on {vesselName}";
                    return crew;
                }

                case GameActionType.KerbalHire:
                    return GameActionDisplay.GetKerbalHireDescription(action, currentMode);

                default:
                    return GameActionDisplay.GetDescription(action, currentMode);
            }
        }

        internal static string GetMilestoneAchievementText(
            string milestoneId,
            float fundsAwarded,
            float repAwarded,
            float scienceAwarded)
        {
            string desc = "Milestone: " + HumanizeMilestoneId(milestoneId);
            if (fundsAwarded != 0)
                desc += string.Format(IC, " +{0:0} funds", fundsAwarded);
            if (repAwarded != 0)
                desc += string.Format(IC, " +{0:0.#} rep", repAwarded);
            if (scienceAwarded != 0)
                desc += string.Format(IC, " +{0:0.#} sci", scienceAwarded);
            return desc;
        }

        internal static string HumanizeMilestoneId(string milestoneId)
        {
            string rawId = milestoneId ?? "unknown";
            string[] parts = rawId.Split('/');
            for (int i = 0; i < parts.Length; i++)
            {
                string humanized = InsertSpacesBeforeUppercase(parts[i]);
                if (humanized.Length > 0)
                    humanized = char.ToUpper(humanized[0]) + humanized.Substring(1);
                parts[i] = humanized;
            }

            return string.Join(" - ", parts);
        }

        /// <summary>
        /// Maps a <see cref="GameActionType"/> to the corresponding <see cref="TimelineEntryType"/>.
        /// The mapping is 1:1 for all 23 game action types. Unknown types log a warning
        /// and return <see cref="TimelineEntryType.LegacyEvent"/>.
        /// </summary>
        internal static TimelineEntryType MapGameActionType(GameActionType type)
        {
            switch (type)
            {
                case GameActionType.ScienceEarning:       return TimelineEntryType.ScienceEarning;
                case GameActionType.ScienceSpending:      return TimelineEntryType.ScienceSpending;
                // Strategy currency-exchange science leg reuses the ScienceSpending
                // display bucket: no new TimelineEntryType, no GetTier / IsPlayerAction /
                // colour-table edits, and it IS accurate (the player took this action at
                // the Administration building). Without this arm every such row hits the
                // default below and WARNs on every timeline build.
                case GameActionType.StrategyScienceDebit: return TimelineEntryType.ScienceSpending;
                case GameActionType.StrategyScienceCredit: return TimelineEntryType.ScienceEarning;
                case GameActionType.ScienceLabEarning:    return TimelineEntryType.ScienceEarning;
                case GameActionType.FundsEarning:         return TimelineEntryType.FundsEarning;
                case GameActionType.FundsSpending:        return TimelineEntryType.FundsSpending;
                case GameActionType.ReputationEarning:    return TimelineEntryType.ReputationEarning;
                case GameActionType.ReputationPenalty:     return TimelineEntryType.ReputationPenalty;
                case GameActionType.MilestoneAchievement: return TimelineEntryType.MilestoneAchievement;
                // A resource scan is career progress like a milestone; it reuses that
                // bucket rather than adding an entry type.
                case GameActionType.ResourceScanUnlocked: return TimelineEntryType.MilestoneAchievement;
                case GameActionType.ContractAccept:       return TimelineEntryType.ContractAccept;
                case GameActionType.ContractComplete:     return TimelineEntryType.ContractComplete;
                // A parameter's own reward is part of the contract's completion; it reuses that
                // bucket (and its outcome hover) rather than adding an entry type.
                case GameActionType.ContractParameterComplete: return TimelineEntryType.ContractComplete;
                case GameActionType.ContractFail:         return TimelineEntryType.ContractFail;
                case GameActionType.ContractCancel:       return TimelineEntryType.ContractCancel;
                case GameActionType.KerbalAssignment:     return TimelineEntryType.KerbalAssignment;
                case GameActionType.KerbalHire:           return TimelineEntryType.KerbalHire;
                // A dismissal is the hire's opposite roster step: the same bucket.
                case GameActionType.KerbalDismissal:      return TimelineEntryType.KerbalHire;
                case GameActionType.KerbalRescue:         return TimelineEntryType.KerbalRescue;
                case GameActionType.KerbalStandIn:        return TimelineEntryType.KerbalStandIn;
                // A crew member's recovery is a kerbal event on an existing flight; it
                // reuses the assignment bucket rather than adding an entry type.
                case GameActionType.KerbalRecovered:      return TimelineEntryType.KerbalAssignment;
                // A kerbal's career-log (XP) entries from a recovery: the same bucket.
                case GameActionType.KerbalExperience:     return TimelineEntryType.KerbalAssignment;
                case GameActionType.FacilityUpgrade:      return TimelineEntryType.FacilityUpgrade;
                case GameActionType.FacilityDestruction:  return TimelineEntryType.FacilityDestruction;
                case GameActionType.FacilityRepair:       return TimelineEntryType.FacilityRepair;
                case GameActionType.StrategyActivate:     return TimelineEntryType.StrategyActivate;
                case GameActionType.StrategyDeactivate:   return TimelineEntryType.StrategyDeactivate;
                case GameActionType.FundsInitial:         return TimelineEntryType.FundsInitial;
                case GameActionType.ScienceInitial:       return TimelineEntryType.ScienceInitial;
                case GameActionType.ReputationInitial:    return TimelineEntryType.ReputationInitial;
                // The timeline builder filters these out (bookkeeping, not an event); mapped
                // here only so a direct caller gets no unknown-type WARN.
                case GameActionType.StockPoolAdjustment:  return TimelineEntryType.LegacyEvent;
                case GameActionType.MilestoneKindAchieved: return TimelineEntryType.LegacyEvent;
                case GameActionType.MilestoneRecordReached: return TimelineEntryType.LegacyEvent;

                default:
                    ParsekLog.Warn("Timeline",
                        $"Unknown GameActionType '{type}' — mapping to LegacyEvent");
                    return TimelineEntryType.LegacyEvent;
            }
        }
    }
}
