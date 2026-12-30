using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Mission Controller 3's own stage recovery. It pays for a dropped stage under stock's
    /// <c>VesselRecovery</c> reason like StageRecovery, but fires no recovery event, so the stage's
    /// recording ended destroyed: its separation stayed open for a Re-Fly, which paid for the stage
    /// a second time. A payment here is now the recovery of that stage
    /// (<see cref="ParsekScenario.OnStageRecoveredByMod"/>), and the fee for a lost stage a cost of
    /// the mod, counted once per launch. A replayed stage is neither.
    /// </summary>
    [HarmonyPatch]
    internal static class MissionControllerStagePatch
    {
        internal const string TypeName = "MissionControllerEC.StageRecoveryEngine";
        internal const string SceneExitMethod = "ProcessSuborbitalStagesOnSceneExit";

        /// <summary>The methods that decide about one stage and pay; each takes the vessel first.</summary>
        internal static readonly string[] StageMethods =
            { "EvaluateAndApplyRecovery", "HandleCrewedVesselDestroy", "TryProcessOrbitalStageUnload" };

        /// <summary>One stage while the mod decides about it.</summary>
        internal sealed class HeldStage
        {
            internal int Scope;
            internal ProtoVessel Vessel;
            internal double FundsBefore;
        }

        static bool Prepare()
        {
            return PayingMods.Prepare(nameof(MissionControllerStagePatch), PayingMods.MissionControllerMod,
                PayingMods.MissionControllerAssemblies);
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return PayingMods.Resolve(TypeName, StageMethods, "a recovered stage may be paid for twice");
        }

        [HarmonyPriority(Priority.First)]
        static bool Prefix(Vessel __0, out HeldStage __state)
        {
            __state = null;
            if (__0 == null || ParsekGameModeGate.CheckInert("MissionControllerStagePatch.Prefix")) // S9 game-mode gate
                return true;
            if (GhostMapPresence.IsGhostOrDroneVessel(__0.persistentId))
            {
                ParsekLog.VerboseRateLimited(PayingMods.Tag, "stage-" + __0.persistentId,
                    "Mission Controller stage recovery skipped for a replay, pid=" + __0.persistentId, 60.0);
                return false;
            }
            __state = new HeldStage
            {
                Scope = ModMoneyScope.Open(CleanupReason(RecoveryDispatchScope.ReadRootFlightId(__0.protoVessel)), costsAlone: true),
                Vessel = __0.protoVessel,
                FundsBefore = ReadFunds(),
            };
            return true;
        }

        static void Finalizer(HeldStage __state)
        {
            if (__state == null)
                return;
            ModMoneyScope.CloseTo(__state.Scope);
            if (WasPaid(__state.FundsBefore, ReadFunds(), GameStateRecorder.SuppressResourceEvents))
                ParsekScenario.OnStageRecoveredByMod(__state.Vessel, PayingMods.MissionControllerMod);
        }

        /// <summary>Pure: the reason of the fee for one lost stage.</summary>
        internal static string CleanupReason(uint rootFlightId)
            => ModMoneyScope.BuildVesselReason(PayingMods.MissionControllerMod, "lost stage cleanup", rootFlightId);

        /// <summary>Pure: whether the mod paid for the stage. Not when nothing is recorded
        /// (<see cref="MissionControllerSceneExitPatch"/>).</summary>
        internal static bool WasPaid(double before, double after, bool suppressed)
            => !suppressed && after - before > 0.5;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadFunds() => Funding.Instance != null ? Funding.Instance.Funds : double.NaN;
    }

    /// <summary>
    /// When the player leaves the flight, Mission Controller 3 pays for the stages still falling from
    /// <c>onGameSceneLoadRequested</c>. Stock has saved the game before it fires that event
    /// (<c>PauseMenu</c> saves, then calls <c>HighLogic.LoadScene</c>, decompiled 1.12.5), and the
    /// next scene loads that save: the money and the removed stages are gone with it. So none of it
    /// is recorded.
    /// </summary>
    [HarmonyPatch]
    internal static class MissionControllerSceneExitPatch
    {
        static bool Prepare()
        {
            return PayingMods.Prepare(nameof(MissionControllerSceneExitPatch), PayingMods.MissionControllerMod,
                PayingMods.MissionControllerAssemblies);
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return PayingMods.Resolve(MissionControllerStagePatch.TypeName,
                new[] { MissionControllerStagePatch.SceneExitMethod },
                "money the game does not keep may be put on the timeline");
        }

        static void Prefix(out SuppressionGuard __state)
        {
            ParsekLog.Verbose(PayingMods.Tag, "Mission Controller settles falling stages after the save - not recorded");
            __state = SuppressionGuard.Resources();
        }

        static void Finalizer(SuppressionGuard __state)
        {
            __state.Dispose();
        }
    }

    /// <summary>
    /// The vessels Mission Controller 3 builds its contracts around (a satellite to join, debris to
    /// collect, a rover to drive), without the replayed ones: a contract for a ship that is only
    /// replayed cannot be flown.
    /// </summary>
    [HarmonyPatch]
    internal static class MissionControllerReplayFilterPatch
    {
        internal static readonly KeyValuePair<string, string>[] ListMethods =
        {
            new KeyValuePair<string, string>("MissionControllerEC.MCEContracts.MCE_Constellation_Contract", "FindValidCircularAnchors"),
            new KeyValuePair<string, string>("MissionControllerEC.MCEContracts.MCE_DebrisSalvage_Contract", "FindQualifyingDebris"),
            new KeyValuePair<string, string>("MissionControllerEC.MCEContracts.RoverContractsDrive", "FindEligibleLandedRovers"),
        };

        static bool Prepare()
        {
            return PayingMods.Prepare(nameof(MissionControllerReplayFilterPatch), PayingMods.MissionControllerMod,
                PayingMods.MissionControllerAssemblies);
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            var found = new List<MethodBase>();
            for (int i = 0; i < ListMethods.Length; i++)
                found.AddRange(PayingMods.Resolve(ListMethods[i].Key, new[] { ListMethods[i].Value },
                    "a contract may ask for a replayed ship"));
            return found;
        }

        static void Postfix(ref List<Vessel> __result)
        {
            __result = PayingMods.DropReplays(__result, PayingMods.MissionControllerMod) ?? __result;
        }
    }
}
