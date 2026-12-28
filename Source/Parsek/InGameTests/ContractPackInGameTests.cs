using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Contracts;
using HarmonyLib;
using Parsek.Patches;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Contract packs after a rewind (todo STRATEGIA-SUPPORT), on the <c>modded-discovery</c>
    /// install at the end of lane CCR-1: the lane has accepted the three test contracts
    /// (<c>harness/provision/gamedata/ParsekTestContractPack</c>), gone back to a launch before
    /// that and let the clock pass their dates again. The xUnit layer runs the rules on
    /// stand-ins; only the real mod proves that it holds each contract once.
    /// </summary>
    public class ContractPackInGameTests
    {
        private const string Category = "ContractPack";
        private const string Tag = "ContractPackTest";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly string[] TestTypes = { "ParsekTestOffer", "ParsekTestKept", "ParsekTestProgram" };

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "Contract Configurator's two offer checks carry Parsek's postfix")]
        public void OfferChecksAreHooked()
        {
            RequireLive();
            Type contractType = ContractConfiguratorCompat.ResolveType(ContractPackLive.ContractTypeTypeName);
            foreach (string name in new[] { ContractPackOfferPatch.LimitsMethod, ContractPackOfferPatch.UniqueValuesMethod })
            {
                MethodInfo check = ContractPackOfferPatch.ResolveCheck(contractType, name);
                InGameAssert.IsNotNull(check, "ContractType." + name + " was not found");
                HarmonyLib.Patches info = Harmony.GetPatchInfo(check);
                InGameAssert.IsTrue(info != null
                    && info.Postfixes.Any(p => p.PatchMethod.DeclaringType == typeof(ContractPackOfferPatch)),
                    "ContractType." + name + " carries no Parsek postfix");
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "After the rewind each test contract is open once, under the guid the timeline accepted, and the pack offers no second one (needs lane CCR-1's steps first)")]
        public void EachAcceptedContractIsOpenOnce()
        {
            ContractPackLive live = RequireLive();
            foreach (string type in TestTypes)
                AssertOpenOnce(live, type);
            ParsekLog.Info(Tag, "open once live check passed: types=" + TestTypes.Length.ToString(IC));
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "A recalculation leaves the funds and the three contracts as they are (needs lane CCR-1's steps first)")]
        public void RecalculationChangesNothing()
        {
            ContractPackLive live = RequireLive();
            AssertOpenOnce(live, TestTypes[0]);
            double before = Funding.Instance.Funds;
            LedgerOrchestrator.RecalculateAndPatch();
            InGameAssert.ApproxEqual(before, Funding.Instance.Funds, 0.5, "the recalculation moved the funds");
            foreach (string type in TestTypes)
                AssertOpenOnce(live, type);
            ParsekLog.Info(Tag, "recalculation live check passed: funds=" + before.ToString("R", IC));
        }

        private static void AssertOpenOnce(ContractPackLive live, string type)
        {
            List<ContractPackRule.Holder> accepts = KspStatePatcher
                .CommittedPackAccepts(CommittedFutureIndexCache.Current, GameStateStore.GetContractSnapshot)
                .Where(a => a.TypeName == type).ToList();
            if (accepts.Count == 0)
                InGameAssert.Skip("no committed accept of " + type + ": run lane CCR-1");
            InGameAssert.AreEqual(1, accepts.Count, "accept rows of " + type + ": " + string.Join(", ", accepts.Select(a => a.Guid)));
            InGameAssert.IsTrue(accepts[0].StartUT <= Planetarium.GetUniversalTime(), type + " is accepted only later");
            List<string> open = ContractSystem.Instance.Contracts
                .Where(c => c != null && c.ContractState == Contract.State.Active && live.IsPackContract(c)
                    && live.TypeNameOf(c) == type)
                .Select(c => c.ContractGuid.ToString()).ToList();
            InGameAssert.AreEqual(1, open.Count, "open contracts of " + type + ": " + string.Join(", ", open));
            InGameAssert.IsTrue(string.Equals(accepts[0].Guid, open[0], StringComparison.OrdinalIgnoreCase),
                type + " is open as " + open[0] + ", accepted as " + accepts[0].Guid);
            InGameAssert.IsNull(live.FirstOffered(type), type + " is on offer beside the open one");
        }

        private static ContractPackLive RequireLive()
        {
            if (Funding.Instance == null || ContractSystem.Instance == null || !LedgerOrchestrator.IsInitialized)
                InGameAssert.Skip("needs a career with the ledger loaded");
            if (ContractConfiguratorCompat.ResolveType(ContractPackLive.ContractTypeTypeName) == null)
                InGameAssert.Skip("needs the modded-discovery install (Contract Configurator)");
            ContractPackLive live = ContractPackLive.Instance;
            InGameAssert.IsNotNull(live, "Parsek could not bind to the loaded Contract Configurator");
            return live;
        }
    }
}
