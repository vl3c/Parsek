using System;
using System.Collections.Generic;
using System.Reflection;
using Contracts;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A contract pack's own limits after a rewind (todo STRATEGIA-SUPPORT): a contract the
    /// committed timeline accepts later takes its place in them, so Contract Configurator neither
    /// offers nor accepts on its own a second copy. The stand-in types carry the member names of
    /// Contract Configurator 2.14.0.0.
    /// </summary>
    [Collection("Sequential")]
    public class ContractPackRuleTests : IDisposable
    {
        private const string G1 = "6a7b0c3e-0000-4000-8000-000000000001";
        private const string G2 = "6a7b0c3e-0000-4000-8000-000000000002";
        private const string G3 = "6a7b0c3e-0000-4000-8000-000000000003";
        private const double Now = 500;
        private const double Never = double.PositiveInfinity;

        private readonly List<string> logLines = new List<string>();

        public ContractPackRuleTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateStore.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            Reset();
            CommittedFutureIndexCache.NowUtProviderForTesting = () => Now;
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.ResetTestOverrides();
        }

        private static void Reset()
        {
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ContractPackLive.ResetForTesting();
            KspStatePatcher.ResetPackCaches();
            FakeContractType.All.Clear();
            FakePreLoader.Instance = null;
            FakeConfiguredContract.Cleared = 0;
        }

        // ---------------------------------------------------------------- stand-ins

        private enum FakeUniqueness { NONE, CONTRACT_ACTIVE, CONTRACT_ALL, GROUP_ACTIVE, GROUP_ALL }

        private sealed class FakeGroup
        {
            public string name;
            public FakeGroup parent;
            public int maxSimultaneous;
            public int maxCompletions;
        }

        private sealed class FakeContractType
        {
            internal static readonly Dictionary<string, FakeContractType> All = new Dictionary<string, FakeContractType>();

            public string name;
            public FakeGroup group;
            public int maxSimultaneous;
            public int maxCompletions;
            public float deadline;
            public Dictionary<string, FakeUniqueness> uniquenessChecks = new Dictionary<string, FakeUniqueness>();

            internal FakeContractType(string name)
            {
                this.name = name;
                All[name] = this;
            }

            public static FakeContractType GetContractType(string name)
            {
                FakeContractType type;
                return name != null && All.TryGetValue(name, out type) ? type : null;
            }

            public bool MeetBasicRequirements(FakeConfiguredContract contract) => true;
            public bool MeetExtendedRequirements(FakeConfiguredContract contract, FakeContractType contractType) => true;
            public bool NotACheck(string other) => true;
        }

        private sealed class FakeConfiguredContract : Contract
        {
            internal static int Cleared;

            public FakeContractType contractType { get; set; }
            public string subType { get; set; }
            public Dictionary<string, object> uniqueData = new Dictionary<string, object>();

            internal FakeConfiguredContract(FakeContractType type, string guid, State state)
            {
                contractType = type;
                subType = type.name;
                typeof(Contract).GetField("contractGuid", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(this, new Guid(guid));
                typeof(Contract).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(this, state);
            }

            protected override string GetTitle() => subType;

            internal static void ClearStaticState() => Cleared++;
        }

        private sealed class FakePreLoader
        {
            public static FakePreLoader Instance { get; internal set; }
            private readonly List<FakeConfiguredContract> contracts = new List<FakeConfiguredContract>();
            internal List<FakeConfiguredContract> Offered => contracts;
        }

        private static class FakeDataStore
        {
            public static void StoreToConfigNode(ConfigNode node, string key, object value) =>
                node.AddValue(key, value.GetType().Name + ":" + value);
        }

        private static class ChangedDataStore { }

        private static ContractPackLive Live()
        {
            ContractPackLive live = ContractPackLive.Bind(typeof(FakeContractType), typeof(FakeConfiguredContract),
                typeof(FakePreLoader), typeof(FakeGroup), typeof(FakeDataStore));
            FakePreLoader.Instance = new FakePreLoader();
            return live;
        }

        private static ContractPackLive.PackTimeline Timeline(double? ut = null) =>
            KspStatePatcher.ReadPackTimeline(ut ?? CommittedFutureIndexCache.CurrentUT());

        /// <summary>A committed accept with its saved contract, as the accept handler leaves them.</summary>
        private static void Commit(string guid, string type, double acceptUT, double completeUT = Never, string unique = null)
        {
            var node = new ConfigNode("CONTRACT");
            node.AddValue("type", "ConfiguredContract");
            node.AddValue("subtype", type);
            if (unique != null)
                node.AddNode("UNIQUE_DATA").AddValue("target", unique);
            GameStateStore.AddContractSnapshot(guid, node, acceptUT);
            Ledger.AddAction(new GameAction
            {
                UT = acceptUT, Type = GameActionType.ContractAccept, ContractId = guid, ContractTitle = "Committed " + type
            });
            if (completeUT < Never)
                Ledger.AddAction(new GameAction { UT = completeUT, Type = GameActionType.ContractComplete, ContractId = guid });
        }

        private static ContractPackRule.Holder Held(string guid, string type, double start, double end = Never,
            Dictionary<string, string> unique = null, bool completed = false) =>
            new ContractPackRule.Holder
            {
                Guid = guid, TypeName = type, StartUT = start, EndUT = end, UniqueData = unique, EndsCompleted = completed
            };

        private static ContractPackRule.Limit LimitOf(string type, int simultaneous, int completions, int completed = 0) =>
            new ContractPackRule.Limit
            {
                Label = "type " + type, Covers = t => t == type,
                MaxSimultaneous = simultaneous, MaxCompletions = completions, Completed = completed
            };

        private static List<ContractPackRule.Holder> List(params ContractPackRule.Holder[] holders) =>
            new List<ContractPackRule.Holder>(holders);

        private static ContractPackRule.Holder Find(ContractPackRule.Limit limit,
            List<ContractPackRule.Holder> open, List<ContractPackRule.Holder> future, double release = Never)
        {
            string reason;
            return ContractPackRule.FindLimitHolder(limit, open, future, Now, release, out reason);
        }

        // ---------------------------------------------------------------- the limits

        // catches: a program that is one at a time started a second time after a rewind.
        [Fact]
        public void OneAtATime_ACommittedAcceptHoldsThePlace()
        {
            ContractPackRule.Holder holder = Find(LimitOf("A", 1, 0), List(), List(Held(G1, "A", 1000)));
            Assert.Equal(G1, holder.Guid);
        }

        // catches: a pack with no limit of its own losing its repeats.
        [Fact]
        public void NoLimit_NothingIsHeld()
        {
            Assert.Null(Find(LimitOf("A", 0, 0), List(), List(Held(G1, "A", 1000))));
        }

        // catches: another contract type, or a career that never rewound, being judged.
        [Fact]
        public void OnlyACommittedAcceptOfTheTypeHoldsAPlace()
        {
            Assert.Null(Find(LimitOf("A", 1, 1), List(), List(Held(G1, "B", 1000))));
            Assert.Null(Find(LimitOf("A", 1, 1), List(Held(G1, "A", Now)), List()));
        }

        // catches: two contracts that never overlap filling a limit of two.
        [Fact]
        public void SimultaneousLimit_CountsTheMostOpenAtOneMoment()
        {
            var oneAfterTheOther = List(Held(G1, "A", 1000, 2000), Held(G2, "A", 2000, 3000));
            Assert.Null(Find(LimitOf("A", 2, 0), List(), oneAfterTheOther));
            var together = List(Held(G1, "A", 1000, 2001), Held(G2, "A", 2000, 3000));
            Assert.Equal(G1, Find(LimitOf("A", 2, 0), List(), together).Guid);
            // One open now that ends before the committed accept leaves its place.
            Assert.Null(Find(LimitOf("A", 2, 0), List(Held(G2, "A", Now, 900)), List(Held(G1, "A", 1000))));
            Assert.NotNull(Find(LimitOf("A", 2, 0), List(Held(G2, "A", Now)), List(Held(G1, "A", 1000))));
        }

        // catches: a contract that ends by its deadline before the committed accept refused its
        // place, unlike a Mission Control slot (design 8.2).
        [Fact]
        public void SimultaneousLimit_TheJudgedContractHoldsItsPlaceUntilItsDeadline()
        {
            var future = List(Held(G1, "A", 1000));
            Assert.Null(Find(LimitOf("A", 1, 0), List(), future, release: 1000));
            Assert.NotNull(Find(LimitOf("A", 1, 0), List(), future, release: 1001));
            // How often it may be completed has no deadline.
            Assert.NotNull(Find(LimitOf("A", 1, 1), List(), future, release: 1000));
        }

        // catches: a once-only contract offered again because it is completed only later.
        [Fact]
        public void CompletionLimit_CountsCompletedOpenAndCommitted()
        {
            var future = List(Held(G1, "A", 1000, 2000));
            Assert.NotNull(Find(LimitOf("A", 0, 1), List(), future));
            Assert.Null(Find(LimitOf("A", 0, 2), List(), future));
            Assert.NotNull(Find(LimitOf("A", 0, 2, completed: 1), List(), future));
            Assert.NotNull(Find(LimitOf("A", 0, 2), List(Held(G2, "A", Now)), future));
        }

        // catches: the committed contract's own offer from the rewound save counted twice, or
        // counted from now on.
        [Fact]
        public void AnOfferedCopyOfTheCommittedContractCountsOnceFromItsAccept()
        {
            var own = List(Held(G1.ToUpperInvariant(), "A", Now));
            Assert.Null(Find(LimitOf("A", 2, 2), own, List(Held(G1, "A", 1000))));
            Assert.Null(Find(LimitOf("A", 1, 0), own, List(Held(G1, "A", 1000)), release: 900));
        }

        [Fact]
        public void PeakOpen_NothingOpen_IsZero()
        {
            double at;
            Assert.Equal(0, ContractPackRule.PeakOpen(List(), Now, Never, out at));
            Assert.Equal(0, ContractPackRule.PeakOpen(null, Now, Never, out at));
            Assert.Equal(0, ContractPackRule.PeakOpen(List(Held(G1, "A", 100, 200)), Now, Never, out at));
        }

        // catches: a contract accepted on the timeline a moment ago, in a flight whose recorder
        // holds the contract patch back, taken again by a pack that accepts on its own.
        [Fact]
        public void NotInTheGame_TakesTheReachedAcceptsOnlyWhileThePatchWaits()
        {
            var accepts = List(Held(G1, "A", 1000), Held(G2, "A", 400), Held(G3, "A", 400, 450));
            Assert.Equal(new[] { G1 }, Guids(ContractPackRule.SelectNotInTheGame(accepts, Now, null)));
            Assert.Equal(new[] { G1, G2 }, Guids(ContractPackRule.SelectNotInTheGame(accepts, Now, new HashSet<string>())));
            Assert.Equal(new[] { G1 }, Guids(ContractPackRule.SelectNotInTheGame(accepts, Now, new HashSet<string> { G2 })));
            accepts[2].EndsCompleted = true;
            Assert.Equal(new[] { G1, G2, G3 },
                Guids(ContractPackRule.SelectNotInTheGame(accepts, Now, new HashSet<string>())));
        }

        private static List<string> Guids(List<ContractPackRule.Holder> holders) => holders.ConvertAll(h => h.Guid);

        // ---------------------------------------------------------------- unique values

        [Fact]
        public void UniqueValue_HeldByACommittedAccept()
        {
            var keys = new Dictionary<string, ContractPackRule.UniqueKey> { { "target", new ContractPackRule.UniqueKey { Covers = t => t == "A" } } };
            var future = List(Held(G1, "A", 1000, Never, new Dictionary<string, string> { { "target", "CelestialBody:Mun" } }),
                Held(G2, "A", 1000), Held(G3, "B", 1000, Never, new Dictionary<string, string> { { "target", "CelestialBody:Ike" } }));
            string reason;
            Func<string, ContractPackRule.Holder> find = value => ContractPackRule.FindUniqueHolder(
                keys, new Dictionary<string, string> { { "target", value } }, future, Now, Never, out reason);

            Assert.Equal(G1, find("CelestialBody:Mun").Guid);
            Assert.Null(find("CelestialBody:Duna"));
            Assert.Null(find("CelestialBody:Ike"));
            Assert.Null(find(""));
            Assert.Null(ContractPackRule.FindUniqueHolder(keys, new Dictionary<string, string>(), future, Now, Never, out reason));
        }

        // catches: a value that is unique among open contracts taken while the committed
        // contract with it is open, or refused when the two are never open together.
        [Fact]
        public void UniqueAmongOpenContracts_HeldOnlyWhileBothAreOpen()
        {
            var values = new Dictionary<string, string> { { "target", "CelestialBody:Mun" } };
            string reason;
            Func<ContractPackRule.Holder, double, bool, ContractPackRule.Holder> find = (committed, release, onlyWhileOpen) =>
                ContractPackRule.FindUniqueHolder(new Dictionary<string, ContractPackRule.UniqueKey>
                {
                    { "target", new ContractPackRule.UniqueKey { Covers = t => t == "A", OnlyWhileOpen = onlyWhileOpen } }
                }, values, List(committed), Now, release, out reason);

            Assert.NotNull(find(Held(G1, "A", 1000, Never, values), Never, true));
            Assert.NotNull(find(Held(G1, "A", 1000, Never, values), 1001, true));
            Assert.Null(find(Held(G1, "A", 1000, Never, values), 1000, true));
            Assert.Null(find(Held(G1, "A", 400, Now, values, completed: true), Never, true));
            Assert.NotNull(find(Held(G1, "A", 1000, Never, values), 1000, false));
        }

        [Fact]
        public void FromSnapshot_ReadsOnlyAPackContract()
        {
            var node = new ConfigNode("CONTRACT");
            node.AddValue("type", "PartTest");
            node.AddValue("subtype", "A");
            Assert.Null(ContractPackRule.FromSnapshot(G1, node));
            Assert.Null(ContractPackRule.FromSnapshot(G1, null));
            node.SetValue("type", "ConfiguredContract");
            node.AddNode("UNIQUE_DATA").AddValue("target", "CelestialBody:Mun");
            ContractPackRule.Holder holder = ContractPackRule.FromSnapshot(G1, node);
            Assert.Equal("A", holder.TypeName);
            Assert.Equal("CelestialBody:Mun", holder.UniqueData["target"]);
            node.RemoveValue("subtype");
            Assert.Null(ContractPackRule.FromSnapshot(G1, node));
        }

        // ---------------------------------------------------------------- the live half

        [Fact]
        public void Bind_AnotherShape_WarnsAndStaysOff()
        {
            Assert.Null(ContractPackLive.Bind(typeof(FakeContractType), typeof(FakeConfiguredContract),
                typeof(FakePreLoader), typeof(FakeGroup), typeof(ChangedDataStore)));
            Assert.Null(ContractPackLive.Bind(null, null, null, null, null));
            Assert.Contains(logLines, l => l.Contains("[WARN]") || l.Contains("[WRN]"));
            Assert.Contains(logLines, l => l.Contains("[ContractPack]") && l.Contains("was not found"));
        }

        // catches: the whole defect. The committed accept lies ahead: no second copy of the type,
        // but its own offer stays, an Active one is never judged, and once the date has passed
        // the pack decides alone again.
        [Fact]
        public void HasPlace_CommittedAcceptAhead_RefusesASecondCopy()
        {
            ContractPackLive live = Live();
            var type = new FakeContractType("Program") { maxSimultaneous = 1 };
            Commit(G1, "Program", 1000);

            Assert.False(live.HasPlace(type, new FakeConfiguredContract(type, G2, Contract.State.Withdrawn), Timeline()));
            Assert.False(live.HasPlace(type, new FakeConfiguredContract(type, G2, Contract.State.Offered), Timeline()));
            Assert.Contains(logLines, l => l.Contains("[ContractPack]") && l.Contains("'Program' not offered")
                && l.Contains("maxSimultaneous=1") && l.Contains(G1));
            Assert.True(live.HasPlace(type, new FakeConfiguredContract(type, G1, Contract.State.Offered), Timeline()));
            Assert.True(live.HasPlace(type, new FakeConfiguredContract(type, G2, Contract.State.Active), Timeline()));
            Assert.True(live.HasPlace(new FakeContractType("Other") { maxSimultaneous = 1 },
                new FakeConfiguredContract(type, G2, Contract.State.Withdrawn), Timeline()));

            CommittedFutureIndexCache.NowUtProviderForTesting = () => 1000;
            Assert.True(live.HasPlace(type, new FakeConfiguredContract(type, G2, Contract.State.Withdrawn), Timeline()));
        }

        // catches: the offers in the pack's own list not counted as open.
        [Fact]
        public void HasPlace_CountsThePacksOwnOffers()
        {
            ContractPackLive live = Live();
            var type = new FakeContractType("Tour") { maxSimultaneous = 2 };
            Commit(G1, "Tour", 1000);
            var judged = new FakeConfiguredContract(type, G2, Contract.State.Offered);

            FakePreLoader.Instance.Offered.Add(judged);
            Assert.True(live.HasPlace(type, judged, Timeline()));
            FakePreLoader.Instance.Offered.Add(new FakeConfiguredContract(type, G3, Contract.State.Withdrawn));
            Assert.True(live.HasPlace(type, judged, Timeline()));
            FakePreLoader.Instance.Offered.Add(new FakeConfiguredContract(type, G3, Contract.State.Offered));
            Assert.False(live.HasPlace(type, judged, Timeline()));
        }

        [Fact]
        public void HasPlace_ReadsTheTypesDeadline_AndTheCommittedContractsOwn()
        {
            ContractPackLive live = Live();
            ContractPackLive.DaySecondsForTesting = () => 100;
            var type = new FakeContractType("Survey") { maxSimultaneous = 1, deadline = 5f };
            var judged = new FakeConfiguredContract(type, G2, Contract.State.Withdrawn);
            Commit(G1, "Survey", 1000);

            Assert.True(live.HasPlace(type, judged, Timeline(500)));
            Assert.False(live.HasPlace(type, judged, Timeline(501)));
        }

        // catches: an offer from the rewound save still in Mission Control when the player
        // opens it, before Contract Configurator has looked at it again.
        [Fact]
        public void WithdrawRefusedOffers_WithdrawsOnlyTheRefusedOnes()
        {
            ContractPackLive live = Live();
            var type = new FakeContractType("Program") { maxSimultaneous = 1 };
            var other = new FakeContractType("Other") { maxSimultaneous = 1 };
            var own = new FakeConfiguredContract(type, G1, Contract.State.Offered);
            var refused = new FakeConfiguredContract(type, G2, Contract.State.Offered);
            var kept = new FakeConfiguredContract(other, G3, Contract.State.Offered);
            FakePreLoader.Instance.Offered.AddRange(new[] { own, refused, kept });

            Assert.Equal(0, live.WithdrawRefusedOffers(Timeline()));
            Commit(G1, "Program", 1000);
            Assert.Equal(1, live.WithdrawRefusedOffers(Timeline()));
            Assert.Equal(Contract.State.Withdrawn, refused.ContractState);
            Assert.Equal(Contract.State.Offered, own.ContractState);
            Assert.Equal(Contract.State.Offered, kept.ContractState);
        }

        // catches: every offer of a type withdrawn because each one counts the others, when the
        // committed accept takes only one place.
        [Fact]
        public void WithdrawRefusedOffers_LeavesAsManyAsStillHaveAPlace()
        {
            ContractPackLive live = Live();
            var type = new FakeContractType("Tour") { maxSimultaneous = 2 };
            var first = new FakeConfiguredContract(type, G2, Contract.State.Offered);
            var second = new FakeConfiguredContract(type, G3, Contract.State.Offered);
            FakePreLoader.Instance.Offered.AddRange(new[] { first, second });
            Commit(G1, "Tour", 1000);

            Assert.Equal(1, live.WithdrawRefusedOffers(Timeline()));
            Assert.Equal(Contract.State.Withdrawn, first.ContractState);
            Assert.Equal(Contract.State.Offered, second.ContractState);
        }

        // catches: the withdrawal never running in the game, because the contract patch runs
        // inside the replay guard.
        [Fact]
        public void SettleContractPack_InsideTheReplayGuard_Withdraws()
        {
            ContractPackLive.InstanceForTesting = Live();
            var type = new FakeContractType("Program") { maxSimultaneous = 1 };
            var refused = new FakeConfiguredContract(type, G2, Contract.State.Offered);
            FakePreLoader.Instance.Offered.Add(refused);
            Commit(G1, "Program", 1000);

            using (SuppressionGuard.ResourcesAndReplay())
                KspStatePatcher.SettleContractPack(new HashSet<Guid>(), new HashSet<Guid>(), double.NaN);
            Assert.Equal(Contract.State.Offered, refused.ContractState);
            using (SuppressionGuard.ResourcesAndReplay())
                KspStatePatcher.SettleContractPack(new HashSet<Guid>(), new HashSet<Guid>(), Now);
            Assert.Equal(Contract.State.Withdrawn, refused.ContractState);
            Assert.Contains(logLines, l => l.Contains("[ContractPack]") && l.Contains("withdrew the offer 'Program'"));
        }

        // catches: a group's limit (Strategia allows one program of a family) read off the type alone.
        [Fact]
        public void HasPlace_AParentGroupsLimitCountsItsOtherTypes()
        {
            ContractPackLive live = Live();
            var root = new FakeGroup { name = "Root", maxSimultaneous = 1 };
            var type = new FakeContractType("Low") { group = new FakeGroup { name = "Child", parent = root } };
            new FakeContractType("High") { group = root };
            new FakeContractType("Elsewhere") { group = new FakeGroup { name = "Root2" } };
            var judged = new FakeConfiguredContract(type, G2, Contract.State.Withdrawn);

            Commit(G3, "Elsewhere", 900);
            Assert.True(live.HasPlace(type, judged, Timeline()));
            Commit(G1, "High", 1000);
            Assert.False(live.HasPlace(type, judged, Timeline()));
            Assert.Contains(logLines, l => l.Contains("group Root maxSimultaneous=1"));
        }

        [Fact]
        public void HasUniqueValues_ACommittedAcceptHasTheValue()
        {
            ContractPackLive live = Live();
            var type = new FakeContractType("Survey");
            var judged = new FakeConfiguredContract(type, G2, Contract.State.Withdrawn);
            judged.uniqueData["target"] = "Mun";
            Commit(G1, "Survey", 1000, unique: "String:Mun");

            Assert.True(live.HasUniqueValues(type, judged, Timeline()));
            type.uniquenessChecks["target"] = FakeUniqueness.NONE;
            Assert.True(live.HasUniqueValues(type, judged, Timeline()));
            foreach (FakeUniqueness scope in new[] { FakeUniqueness.CONTRACT_ACTIVE, FakeUniqueness.GROUP_ACTIVE })
            {
                type.uniquenessChecks["target"] = scope;
                Assert.False(live.HasUniqueValues(type, judged, Timeline()));
            }
            // Its deadline ends it before the committed contract opens.
            ContractPackLive.DaySecondsForTesting = () => 100;
            type.deadline = 5f;
            Assert.True(live.HasUniqueValues(type, judged, Timeline()));
            type.uniquenessChecks["target"] = FakeUniqueness.CONTRACT_ALL;
            Assert.False(live.HasUniqueValues(type, judged, Timeline()));
            type.uniquenessChecks["target"] = FakeUniqueness.GROUP_ALL;
            Assert.False(live.HasUniqueValues(type, judged, Timeline()));
            type.group = new FakeGroup { name = "Alone" };
            Assert.False(live.HasUniqueValues(type, judged, Timeline()));
            judged.uniqueData["target"] = "Duna";
            Assert.True(live.HasUniqueValues(type, judged, Timeline()));
            judged.uniqueData["target"] = null;
            Assert.True(live.HasUniqueValues(type, judged, Timeline()));
        }

        // catches: the accepted contract's own offered copy left in the pack's list, to be
        // accepted again for a second advance.
        [Fact]
        public void RemoveOfferedCopies_TakesOnlySettledContracts()
        {
            ContractPackLive live = Live();
            var type = new FakeContractType("Program");
            FakePreLoader.Instance.Offered.Add(new FakeConfiguredContract(type, G1, Contract.State.Offered));
            FakePreLoader.Instance.Offered.Add(new FakeConfiguredContract(type, G2, Contract.State.Offered));

            Assert.Equal(1, live.RemoveOfferedCopies(new HashSet<Guid> { new Guid(G1), new Guid(G3) }));
            Assert.Equal(new Guid(G2), Assert.Single(FakePreLoader.Instance.Offered).ContractGuid);
            Assert.Contains(logLines, l => l.Contains("[ContractPack]") && l.Contains("took the offered copy") && l.Contains(G1));
            Assert.Equal(0, live.RemoveOfferedCopies(new HashSet<Guid>()));
            FakePreLoader.Instance = null;
            Assert.Equal(0, live.RemoveOfferedCopies(new HashSet<Guid> { new Guid(G2) }));
        }

        [Fact]
        public void RecountCompleted_ClearsThePacksCounts()
        {
            ContractPackLive live = Live();
            live.RecountCompletedIfOwed();
            Assert.Equal(0, FakeConfiguredContract.Cleared);
            live.RecountCompleted();
            Assert.Equal(1, FakeConfiguredContract.Cleared);
            live.RecountCompletedIfOwed();
            Assert.Equal(1, FakeConfiguredContract.Cleared);
        }

        // catches: a once-only contract offered again in the moment between its completion and
        // stock filing it among the finished ones, also in a career that never rewound.
        [Fact]
        public void RecountCompleted_WaitsUntilStockFiledTheCompletedContract()
        {
            ContractPackLive live = Live();
            var type = new FakeContractType("Once") { maxCompletions = 1 };
            var completed = new FakeConfiguredContract(type, G1, Contract.State.Completed);

            Assert.False(live.CanRecount(new List<Contract> { null, completed }));
            Assert.True(live.CanRecount(new List<Contract> { new FakeConfiguredContract(type, G2, Contract.State.Active) }));
            Assert.True(live.CanRecount(null));
        }

        // ---------------------------------------------------------------- the patch

        [Fact]
        public void ResolveCheck_FindsBothOfferChecks()
        {
            Assert.NotNull(ContractPackOfferPatch.ResolveCheck(typeof(FakeContractType), ContractPackOfferPatch.LimitsMethod));
            Assert.NotNull(ContractPackOfferPatch.ResolveCheck(typeof(FakeContractType), ContractPackOfferPatch.UniqueValuesMethod));
            Assert.Null(ContractPackOfferPatch.ResolveCheck(typeof(FakeContractType), nameof(FakeContractType.NotACheck)));
            Assert.Null(ContractPackOfferPatch.ResolveCheck(typeof(FakeContractType), "Missing"));
            Assert.Null(ContractPackOfferPatch.ResolveCheck(null, ContractPackOfferPatch.LimitsMethod));
        }
    }
}
