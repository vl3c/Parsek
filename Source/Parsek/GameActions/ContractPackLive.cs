using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Contracts;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// The live half of <see cref="ContractPackRule"/>: reads Contract Configurator (CC) by
    /// reflection (todo STRATEGIA-SUPPORT; members read from the sources of 1.31 and of the
    /// maintained 2.14.0.0, docs/dev/mod-compatibility-notes.md "Contract Configurator").
    ///
    /// <para>CC keeps the contracts it offers in a list of its own
    /// (<c>ContractPreLoader.contracts</c>), outside <c>ContractSystem.Contracts</c>, until they
    /// are accepted. A rewind loads that list from the save, so the offered copy of a contract
    /// Parsek puts back as accepted is there and nowhere in stock's lists. CC also keeps counts
    /// of completed contracts in static dictionaries it clears at a scene change only.</para>
    /// </summary>
    internal sealed class ContractPackLive
    {
        internal const string AssemblyName = "ContractConfigurator";
        internal const string ContractTypeTypeName = "ContractConfigurator.ContractType";
        internal const string ConfiguredContractTypeName = "ContractConfigurator.ConfiguredContract";
        internal const string PreLoaderTypeName = "ContractConfigurator.ContractPreLoader";
        internal const string GroupTypeName = "ContractConfigurator.ContractGroup";
        internal const string DataStoreTypeName = "ContractConfigurator.PersistentDataStore";

        private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Instances = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly Type configuredContract;
        private readonly PropertyInfo contractTypeOf;
        private readonly PropertyInfo subTypeOf;
        private readonly FieldInfo uniqueDataOf;
        private readonly FieldInfo typeName;
        private readonly FieldInfo typeGroup;
        private readonly FieldInfo typeMaxSimultaneous;
        private readonly FieldInfo typeMaxCompletions;
        private readonly FieldInfo typeUniqueness;
        private readonly FieldInfo typeDeadline;
        private readonly MethodInfo getContractType;
        private readonly FieldInfo groupName;
        private readonly FieldInfo groupParent;
        private readonly FieldInfo groupMaxSimultaneous;
        private readonly FieldInfo groupMaxCompletions;
        private readonly PropertyInfo preLoaderInstance;
        private readonly FieldInfo preLoaderContracts;
        private readonly MethodInfo storeToConfigNode;
        // Absent before CC kept counts (2.3.0): nothing to clear there.
        private readonly MethodInfo clearCompletedCounts;

        private ContractPackLive(Type contractType, Type configured, Type preLoader, Type group, Type dataStore)
        {
            configuredContract = configured;
            contractTypeOf = configured.GetProperty("contractType", Instances);
            subTypeOf = configured.GetProperty("subType", Instances);
            uniqueDataOf = configured.GetField("uniqueData", Instances);
            clearCompletedCounts = configured.GetMethod("ClearStaticState", Statics, null, Type.EmptyTypes, null);
            typeName = contractType.GetField("name", Instances);
            typeGroup = contractType.GetField("group", Instances);
            typeMaxSimultaneous = contractType.GetField("maxSimultaneous", Instances);
            typeMaxCompletions = contractType.GetField("maxCompletions", Instances);
            typeUniqueness = contractType.GetField("uniquenessChecks", Instances);
            typeDeadline = contractType.GetField("deadline", Instances);
            getContractType = contractType.GetMethod("GetContractType", Statics, null, new[] { typeof(string) }, null);
            groupName = group.GetField("name", Instances);
            groupParent = group.GetField("parent", Instances);
            groupMaxSimultaneous = group.GetField("maxSimultaneous", Instances);
            groupMaxCompletions = group.GetField("maxCompletions", Instances);
            preLoaderInstance = preLoader.GetProperty("Instance", Statics);
            preLoaderContracts = preLoader.GetField("contracts", Instances);
            storeToConfigNode = dataStore.GetMethod("StoreToConfigNode", Statics, null,
                new[] { typeof(ConfigNode), typeof(string), typeof(object) }, null);
        }

        private bool IsComplete =>
            contractTypeOf != null && subTypeOf != null && uniqueDataOf != null && typeName != null && typeGroup != null
            && typeMaxSimultaneous != null && typeMaxCompletions != null && typeUniqueness != null
            && typeDeadline != null
            && getContractType != null && groupName != null && groupParent != null && groupMaxSimultaneous != null
            && groupMaxCompletions != null && preLoaderInstance != null && preLoaderContracts != null
            && storeToConfigNode != null;

        private static readonly Lazy<ContractPackLive> bound = new Lazy<ContractPackLive>(TryBind);
        internal static ContractPackLive InstanceForTesting;

        /// <summary>The binding to the loaded CC, or null when it is not loaded.</summary>
        internal static ContractPackLive Instance => InstanceForTesting ?? bound.Value;

        private static ContractPackLive TryBind()
        {
            Type contractType = AccessTools.TypeByName(ContractTypeTypeName);
            if (contractType == null && !LoadedMods.IsLoaded(AssemblyName))
                return null;
            return Bind(contractType, AccessTools.TypeByName(ConfiguredContractTypeName),
                AccessTools.TypeByName(PreLoaderTypeName), AccessTools.TypeByName(GroupTypeName),
                AccessTools.TypeByName(DataStoreTypeName));
        }

        /// <summary>The binding to these types, or null with one Warn when CC has another shape.</summary>
        internal static ContractPackLive Bind(Type contractType, Type configured, Type preLoader, Type group, Type dataStore)
        {
            ContractPackLive live = contractType == null || configured == null || preLoader == null || group == null
                || dataStore == null
                ? null
                : new ContractPackLive(contractType, configured, preLoader, group, dataStore);
            if (live != null && live.IsComplete)
                return live;
            ParsekLog.Warn(ContractPackRule.Tag,
                "Contract Configurator is loaded but a type or member Parsek reads was not found - after a rewind it can " +
                "offer a contract the timeline accepts later a second time");
            return null;
        }

        /// <summary>The committed timeline at one moment, as the pack's limits read it. The
        /// contract patcher builds it (<see cref="KspStatePatcher.ReadPackTimeline"/>).</summary>
        internal sealed class PackTimeline
        {
            internal double NowUT;
            /// <summary>The committed accepts the game does not show; never empty.</summary>
            internal List<ContractPackRule.Holder> NotInTheGame;
            /// <summary>When the timeline or its deadline ends a contract that is open now.</summary>
            internal Func<Contract, double> EndOf;
            /// <summary>The end that a deadline gives a contract accepted now.</summary>
            internal Func<double, double> EndByDeadline;
        }

        internal static void ResetForTesting()
        {
            InstanceForTesting = null;
            DaySecondsForTesting = null;
        }

        // ------------------------------------------------------------------ the two doors

        /// <summary>
        /// The limits door, after CC allowed the contract: false when the committed future takes
        /// the last place of the type or of one of its groups. An Active contract is never judged:
        /// it has its place.
        /// </summary>
        internal bool HasPlace(object contractType, Contract contract, PackTimeline timeline)
        {
            if (!IsJudged(contract, timeline))
                return true;
            List<ContractPackRule.Holder> future = timeline.NotInTheGame;

            List<ContractPackRule.Holder> open = null;
            string judged = (string)typeName.GetValue(contractType);
            foreach (ContractPackRule.Limit limit in LimitsOf(contractType, future))
            {
                if (open == null)
                    open = OpenContracts(contract, timeline);
                string reason;
                ContractPackRule.Holder holder = ContractPackRule.FindLimitHolder(
                    limit, open, future, timeline.NowUT, ReleaseUT(contractType, timeline), out reason);
                if (holder != null)
                    return Refuse(judged, contract, holder, reason, timeline.NowUT);
            }
            return true;
        }

        /// <summary>When a contract of the type accepted now would end by its deadline;
        /// +infinity for none. CC gives a contract its deadline only after these checks, so the
        /// type's own is read (days of the game's calendar, stock's <c>SetDeadlineDays</c>).</summary>
        private double ReleaseUT(object contractType, PackTimeline timeline)
        {
            float days = (float)typeDeadline.GetValue(contractType);
            return days > 0f
                ? timeline.EndByDeadline(timeline.NowUT + days * DaySeconds())
                : double.PositiveInfinity;
        }

        internal static Func<double> DaySecondsForTesting;

        private static double DaySeconds()
        {
            return DaySecondsForTesting != null ? DaySecondsForTesting() : ReadDaySeconds();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadDaySeconds()
        {
            return KSPUtil.dateTimeFormatter.Day;
        }

        /// <summary>
        /// The uniqueness door, after CC allowed the contract: false when a committed future
        /// accept already has a value the pack allows once per career, or once among the
        /// contracts open together.
        /// </summary>
        internal bool HasUniqueValues(object contractType, Contract contract, PackTimeline timeline)
        {
            if (!IsJudged(contract, timeline))
                return true;
            Dictionary<string, ContractPackRule.UniqueKey> keys = UniqueKeysOf(contractType);
            if (keys.Count == 0)
                return true;
            string reason;
            ContractPackRule.Holder holder = ContractPackRule.FindUniqueHolder(
                keys, UniqueValuesOf(contract, keys.Keys), timeline.NotInTheGame, timeline.NowUT,
                ReleaseUT(contractType, timeline), out reason);
            return holder == null || Refuse((string)typeName.GetValue(contractType), contract, holder, reason, timeline.NowUT);
        }

        /// <summary>False for an Active contract and for a committed accept's own offer: each has
        /// its place. Also with nothing committed ahead (a null <paramref name="timeline"/>).</summary>
        private static bool IsJudged(Contract contract, PackTimeline timeline)
        {
            return timeline != null && contract != null && contract.ContractState != Contract.State.Active
                && !ContractPackRule.IsCommittedFutureAccept(timeline.NotInTheGame, contract.ContractGuid.ToString());
        }

        private static bool Refuse(string judged, Contract contract, ContractPackRule.Holder holder, string reason, double nowUT)
        {
            ParsekLog.InfoRateLimited(ContractPackRule.Tag, "refused|" + judged + "|" + contract.ContractState + "|" + holder.Guid,
                $"'{judged}' not offered (guid={contract.ContractGuid} state={contract.ContractState}) at " +
                $"ut={nowUT.ToString("R", IC)}: {reason}, counting '{holder.Title ?? holder.TypeName}' (guid={holder.Guid}) " +
                $"the timeline accepts at ut={holder.StartUT.ToString("R", IC)}", 60.0);
            return false;
        }

        /// <summary>The limits of the type and of its groups that count one of the committed
        /// accepts; the others would only repeat CC's own answer.</summary>
        private IEnumerable<ContractPackRule.Limit> LimitsOf(object contractType, List<ContractPackRule.Holder> future)
        {
            string name = (string)typeName.GetValue(contractType);
            int typeCompletions = (int)typeMaxCompletions.GetValue(contractType);
            Func<string, bool> ofType = other => string.Equals(other, name, StringComparison.Ordinal);
            if (future.Exists(f => ofType(f.TypeName)))
                yield return NewLimit("type " + name, ofType, (int)typeMaxSimultaneous.GetValue(contractType), typeCompletions);

            for (object group = typeGroup.GetValue(contractType); group != null; group = groupParent.GetValue(group))
            {
                int simultaneous = (int)groupMaxSimultaneous.GetValue(group);
                int completions = (int)groupMaxCompletions.GetValue(group);
                if (simultaneous <= 0 && completions <= 0)
                    continue;
                object counted = group;
                Func<string, bool> inGroup = other => IsInGroup(other, counted);
                if (!future.Exists(f => inGroup(f.TypeName)))
                    continue;
                yield return NewLimit("group " + groupName.GetValue(group), inGroup, simultaneous, completions);
            }
        }

        private ContractPackRule.Limit NewLimit(string label, Func<string, bool> covers, int simultaneous, int completions)
        {
            return new ContractPackRule.Limit
            {
                Label = label,
                Covers = covers,
                MaxSimultaneous = simultaneous,
                MaxCompletions = completions,
                Completed = completions > 0 ? CountCompleted(covers) : 0
            };
        }

        private bool IsInGroup(string contractTypeName, object group)
        {
            object type = TypeNamed(contractTypeName);
            for (object g = type != null ? typeGroup.GetValue(type) : null; g != null; g = groupParent.GetValue(g))
                if (ReferenceEquals(g, group))
                    return true;
            return false;
        }

        private object TypeNamed(string contractTypeName)
        {
            return getContractType.Invoke(null, new object[] { contractTypeName });
        }

        /// <summary>Completed pack contracts, those stock has still to file among the finished
        /// ones included.</summary>
        private int CountCompleted(Func<string, bool> covers)
        {
            ContractSystem system = ContractSystem.Instance;
            return system == null ? 0 : CountCompleted(system.ContractsFinished, covers) + CountCompleted(system.Contracts, covers);
        }

        private int CountCompleted(List<Contract> contracts, Func<string, bool> covers)
        {
            int count = 0;
            for (int i = 0; contracts != null && i < contracts.Count; i++)
                if (IsCompleted(contracts[i]) && covers(TypeNameOf(contracts[i])))
                    count++;
            return count;
        }

        /// <summary>The pack contracts open now other than <paramref name="judged"/>: accepted
        /// ones in stock's list and offered ones in CC's.</summary>
        private List<ContractPackRule.Holder> OpenContracts(Contract judged, PackTimeline timeline)
        {
            var open = new List<ContractPackRule.Holder>();
            List<Contract> current = ContractSystem.Instance != null ? ContractSystem.Instance.Contracts : null;
            for (int i = 0; current != null && i < current.Count; i++)
                if (current[i] != null && current[i].ContractState == Contract.State.Active)
                    AddOpen(open, current[i], judged, timeline);
            IList offered = OfferedList();
            for (int i = 0; offered != null && i < offered.Count; i++)
            {
                var contract = offered[i] as Contract;
                if (contract != null && contract.ContractState == Contract.State.Offered)
                    AddOpen(open, contract, judged, timeline);
            }
            return open;
        }

        private void AddOpen(List<ContractPackRule.Holder> open, Contract contract, Contract judged, PackTimeline timeline)
        {
            if (contract == null || ReferenceEquals(contract, judged) || !IsPackContract(contract))
                return;
            open.Add(new ContractPackRule.Holder
            {
                Guid = contract.ContractGuid.ToString(),
                TypeName = TypeNameOf(contract),
                StartUT = timeline.NowUT,
                EndUT = timeline.EndOf(contract)
            });
        }

        /// <summary>The first contract of the type CC offers now, or null.</summary>
        internal Contract FirstOffered(string contractTypeName)
        {
            IList offered = OfferedList();
            for (int i = 0; offered != null && i < offered.Count; i++)
            {
                var contract = offered[i] as Contract;
                if (contract != null && contract.ContractState == Contract.State.Offered
                    && string.Equals(TypeNameOf(contract), contractTypeName, StringComparison.Ordinal))
                    return contract;
            }
            return null;
        }

        internal bool IsPackContract(Contract contract)
        {
            return contract != null && configuredContract.IsInstanceOfType(contract);
        }

        internal string TypeNameOf(Contract contract)
        {
            return (string)subTypeOf.GetValue(contract, null);
        }

        /// <summary>CC's own list of the contracts it offers; null when it is not running.</summary>
        private IList OfferedList()
        {
            object preLoader = preLoaderInstance.GetValue(null, null);
            return preLoader != null ? preLoaderContracts.GetValue(preLoader) as IList : null;
        }

        /// <summary>The keys the pack marks unique, each with the contract types it is compared
        /// with (CC's <c>MeetExtendedRequirements</c>).</summary>
        private Dictionary<string, ContractPackRule.UniqueKey> UniqueKeysOf(object contractType)
        {
            var keys = new Dictionary<string, ContractPackRule.UniqueKey>(StringComparer.Ordinal);
            var checks = typeUniqueness.GetValue(contractType) as IDictionary;
            if (checks == null)
                return keys;
            string name = (string)typeName.GetValue(contractType);
            foreach (DictionaryEntry check in checks)
            {
                string scope = check.Value.ToString();
                Func<string, bool> covers;
                if (scope == "CONTRACT_ALL" || scope == "CONTRACT_ACTIVE")
                    covers = other => string.Equals(other, name, StringComparison.Ordinal);
                else if (scope == "GROUP_ALL" || scope == "GROUP_ACTIVE")
                    covers = other => SameGroup(TypeNamed(other), contractType);
                else
                    continue;
                keys[(string)check.Key] = new ContractPackRule.UniqueKey
                {
                    Covers = covers,
                    OnlyWhileOpen = scope == "CONTRACT_ACTIVE" || scope == "GROUP_ACTIVE"
                };
            }
            return keys;
        }

        private bool SameGroup(object otherType, object contractType)
        {
            if (otherType == null)
                return false;
            object a = typeGroup.GetValue(otherType);
            object b = typeGroup.GetValue(contractType);
            return a == null || b == null
                ? a == null && b == null
                : string.Equals((string)groupName.GetValue(a), (string)groupName.GetValue(b), StringComparison.Ordinal);
        }

        /// <summary>The contract's values as CC would save them (<c>UNIQUE_DATA</c>), so they
        /// compare with an accept snapshot's.</summary>
        private Dictionary<string, string> UniqueValuesOf(Contract contract, IEnumerable<string> keys)
        {
            var data = uniqueDataOf.GetValue(contract) as IDictionary;
            var node = new ConfigNode();
            if (data != null)
                foreach (string key in keys)
                    if (data.Contains(key) && data[key] != null)
                        storeToConfigNode.Invoke(null, new[] { node, key, data[key] });
            return ContractPackRule.ReadValues(node) ?? new Dictionary<string, string>();
        }

        // ------------------------------------------------------------------ the contract patch

        /// <summary>
        /// Takes the offered copies of the contracts in <paramref name="settled"/> (accepted by
        /// the ledger, or already ended) out of CC's offer list, without a word to the contract:
        /// withdrawing the copy would undo what the accepted contract did (remove its kerbals and
        /// vessels). A copy left there could be accepted again, for a second advance. Returns how many.
        /// </summary>
        internal int RemoveOfferedCopies(ICollection<Guid> settled)
        {
            IList offered = OfferedList();
            if (offered == null || settled == null || settled.Count == 0)
                return 0;
            int removed = 0;
            for (int i = offered.Count - 1; i >= 0; i--)
            {
                var contract = offered[i] as Contract;
                if (contract == null || contract.ContractState == Contract.State.Active
                    || !settled.Contains(contract.ContractGuid))
                    continue;
                offered.RemoveAt(i);
                removed++;
                contract.Unregister();
                ParsekLog.Info(ContractPackRule.Tag,
                    $"took the offered copy of '{contract.Title}' (guid={contract.ContractGuid}) off the pack's offer " +
                    "list: the timeline already accepted that contract");
            }
            return removed;
        }

        /// <summary>
        /// Withdraws the offers CC still lists that the two doors refuse, with stock's own
        /// <c>Contract.Withdraw</c>, as CC does at its next look at each of them: a player who
        /// opens Mission Control right after a rewind never meets one. One at a time, because
        /// each withdrawn offer leaves its place to the next. Returns how many.
        /// </summary>
        internal int WithdrawRefusedOffers(PackTimeline timeline)
        {
            IList offered = OfferedList();
            if (offered == null || offered.Count == 0 || timeline == null)
                return 0;
            // A copy: CC takes a withdrawn offer off its list itself, on stock's onFinished.
            var offers = new List<Contract>();
            foreach (object item in offered)
                if (item is Contract offer && offer.ContractState == Contract.State.Offered)
                    offers.Add(offer);
            int withdrawn = 0;
            foreach (Contract contract in offers)
            {
                object type = contractTypeOf.GetValue(contract, null);
                if (type == null || (HasPlace(type, contract, timeline) && HasUniqueValues(type, contract, timeline)))
                    continue;
                contract.Withdraw();
                withdrawn++;
                ParsekLog.Info(ContractPackRule.Tag,
                    $"withdrew the offer '{contract.Title}' (guid={contract.ContractGuid} type={TypeNameOf(contract)}): a contract " +
                    "the timeline accepts later takes its place");
            }
            return withdrawn;
        }

        /// <summary>
        /// Makes CC count completed contracts again. It counts once per scene, so without this a
        /// contract Parsek files as completed when the clock reaches it, or takes back out, would
        /// not count until the next scene: a once-only contract would be offered again, and a
        /// contract that needs the other one could be failed. CC counts the finished contracts,
        /// and stock files a completed one there a moment after it completed: until then CC's own
        /// count, which already has it, stays, and the recount is owed
        /// (<see cref="RecountCompletedIfOwed"/>).
        /// </summary>
        internal void RecountCompleted()
        {
            recountOwed = true;
            RecountCompletedIfOwed();
        }

        private bool recountOwed;

        /// <summary>Does the recount that waited for stock to file a completed contract. Called
        /// before each look CC takes at its limits.</summary>
        internal void RecountCompletedIfOwed()
        {
            if (!recountOwed || clearCompletedCounts == null)
                return;
            if (!CanRecount(ContractSystem.Instance != null ? ContractSystem.Instance.Contracts : null))
                return;
            recountOwed = false;
            clearCompletedCounts.Invoke(null, null);
        }

        /// <summary>False while a completed pack contract is still in stock's open list.</summary>
        internal bool CanRecount(List<Contract> current)
        {
            return current == null || !current.Exists(IsCompleted);
        }

        private bool IsCompleted(Contract contract)
        {
            return contract != null && contract.ContractState == Contract.State.Completed && IsPackContract(contract);
        }
    }
}
