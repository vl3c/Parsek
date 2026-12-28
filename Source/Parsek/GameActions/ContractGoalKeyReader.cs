using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Contracts;

namespace Parsek
{
    /// <summary>
    /// Reads a live contract's goal key (<see cref="ContractGoalKey"/>) through the
    /// contract's own public members, the same values stock saves (no <c>Contract.Save</c> on
    /// a contract still being generated). The twin doors read it only when a committed future
    /// accept of that type carries a goal key (<see cref="ReadIfJudged"/>).
    /// </summary>
    internal static class ContractGoalKeyReader
    {
        /// <summary>The live contract's goal key, or null for a type with none.</summary>
        internal static string FromLiveContract(Contract contract)
        {
            if (contract == null)
                return null;
            switch (contract.GetType().Name)
            {
                case ContractGoalKey.ExplorationType:
                {
                    var exploration = contract as FinePrint.Contracts.ExplorationContract;
                    if (exploration == null || exploration.TrackingParameters == null)
                        return null;
                    var milestones = new List<KeyValuePair<string, int>>();
                    for (int i = 0; i < exploration.TrackingParameters.Count; i++)
                    {
                        var p = exploration.TrackingParameters[i];
                        if (p == null || p.milestone == null || p.milestone.body == null)
                            continue;
                        milestones.Add(new KeyValuePair<string, int>(
                            p.milestone.type.ToString(), p.milestone.body.flightGlobalsIndex));
                    }
                    return ContractGoalKey.ForExploration(milestones);
                }
                case ContractGoalKey.PlantFlagType:
                {
                    var flag = contract as Contracts.Templates.PlantFlag;
                    if (flag == null || flag.TargetBody == null)
                        return null;
                    return ContractGoalKey.ForPlantFlag((int)flag.Prestige, flag.TargetBody.flightGlobalsIndex);
                }
                case ContractGoalKey.CometSampleType:
                {
                    var comet = contract as FinePrint.Contracts.CometSampleContract;
                    return comet == null ? null : ContractGoalKey.ForCometSample(comet.CometPersistentId);
                }
                case ContractGoalKey.StationExperimentType:
                {
                    string experiment;
                    int bodyIndex;
                    IList<Contract> finished = FinishedContracts();
                    if (finished == null || !TryReadStationExperiment(contract, out experiment, out bodyIndex))
                    {
                        ParsekLog.VerboseRateLimited(ContractTwinRule.Tag, "station-goal-unreadable",
                            $"{ContractGoalKey.StationExperimentType}: no goal key, " +
                            (finished == null ? "no contract system" : "its experiment or body is unreadable"));
                        return null;
                    }
                    return ContractGoalKey.ForStationExperiment(experiment, bodyIndex,
                        AnyCompletedStationExperiment(finished, contract, experiment, bodyIndex));
                }
                default:
                    return null;
            }
        }

        /// <summary>Station Science's contract and the members of it read here by name.</summary>
        internal const string StationExperimentTypeName = "StationScience.Contracts.StnSciContract";
        internal const string StationExperimentPartMethod = "GetPartType";
        internal const string StationExperimentBodyMethod = "GetBody";

        /// <summary>Test seam: the game's finished contracts.</summary>
        internal static Func<IList<Contract>> FinishedContractsForTesting;

        /// <summary>Stock's finished contracts, the list the mod itself asks for its first-time
        /// bonus; null when there is no contract system (then no contract is judged first).</summary>
        private static IList<Contract> FinishedContracts()
        {
            if (FinishedContractsForTesting != null)
                return FinishedContractsForTesting();
            return LiveFinishedContracts();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IList<Contract> LiveFinishedContracts()
        {
            ContractSystem system = ContractSystem.Instance;
            return system != null ? system.ContractsFinished : null;
        }

        /// <summary>The mod's own first-time test (<c>StnSciContract.CompletedCount</c>).</summary>
        private static bool AnyCompletedStationExperiment(
            IList<Contract> finished, Contract self, string experiment, int bodyIndex)
        {
            for (int i = 0; i < finished.Count; i++)
            {
                Contract c = finished[i];
                string otherExperiment;
                int otherBody;
                if (c == null || ReferenceEquals(c, self) || c.ContractState != Contract.State.Completed
                    || c.GetType() != self.GetType()
                    || !TryReadStationExperiment(c, out otherExperiment, out otherBody))
                    continue;
                if (otherBody == bodyIndex && string.Equals(otherExperiment, experiment, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>The experiment part's name and the body's index of a Station Science contract,
        /// through its public getters; false when the mod no longer has them or either is unset.</summary>
        private static bool TryReadStationExperiment(Contract contract, out string experiment, out int bodyIndex)
        {
            experiment = null;
            bodyIndex = -1;
            Type type = contract.GetType();
            var part = type.GetMethod(StationExperimentPartMethod, Type.EmptyTypes)?.Invoke(contract, null) as AvailablePart;
            var body = type.GetMethod(StationExperimentBodyMethod, Type.EmptyTypes)?.Invoke(contract, null) as CelestialBody;
            if (part == null || ReferenceEquals(body, null))
                return false;
            experiment = part.name;
            bodyIndex = body.flightGlobalsIndex;
            return true;
        }

        /// <summary>
        /// The doors' read: the contract's goal key when a committed future accept of its type
        /// carries one at <paramref name="nowUT"/>
        /// (<see cref="ContractTwinRule.AnyFutureGoalHolderOfType"/>), else null without
        /// touching the contract. A read that throws is logged and judged on the stock id only.
        /// </summary>
        internal static string ReadIfJudged(Contract contract, CommittedFutureIndex index, double nowUT, string door)
        {
            if (contract == null)
                return null;
            string typeName = contract.GetType().Name;
            if (!ContractTwinRule.AnyFutureGoalHolderOfType(index, typeName, nowUT))
                return null;
            try
            {
                return FromLiveContract(contract);
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited(ContractTwinRule.Tag, "goal-read-" + door,
                    $"{door}: reading the goal key of a {typeName} threw ({ex.Message}) - judged on the stock id only");
                return null;
            }
        }
    }
}
