using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// ScrapYard hooks (used parts and build counts, todo SCRAPYARD-PARTS-LOST-AFTER-A-REWIND),
    /// resolved by type name so Parsek has no compile-time reference to the mod. Shapes read
    /// from its source, version 2.2.2.1 and the newer source on GitHub:
    /// <list type="bullet">
    /// <item><c>public void EventListeners.VesselRecovered(ProtoVessel, bool)</c>, on
    /// <c>onVesselRecovered</c>: stores every part of a recovered ship.</item>
    /// <item><c>public void EventListeners.VesselRolloutEvent(ShipConstruct)</c>, on
    /// <c>OnVesselRollout</c>: takes the launched ship's used parts and counts the build.</item>
    /// <item><c>public override void ScrapYard.OnLoad(ConfigNode)</c>.</item>
    /// </list>
    /// When the mod is not loaded each patch class's <c>Prepare</c> answers false and Harmony
    /// skips it without an error. Everything else that changes the store (a sale in the editor,
    /// another mod) is seen by the next poll of <see cref="ModProgressKeeper"/>.
    /// </summary>
    internal static class ScrapYardCompat
    {
        internal const string ListenersTypeName = "ScrapYard.EventListeners";
        internal const string ScenarioTypeName = "ScrapYard.ScrapYard";
        internal const string RecoveredMethod = "VesselRecovered";
        internal const string RolloutMethod = "VesselRolloutEvent";

        internal static bool IsLoaded(string typeName) => AccessTools.TypeByName(typeName) != null;

        internal static MethodInfo Resolve(string typeName, string method, params Type[] args)
        {
            Type type = AccessTools.TypeByName(typeName);
            MethodInfo found = type == null ? null : AccessTools.DeclaredMethod(type, method, args);
            if (found == null)
                ParsekLog.Warn(ScrapYardLive.Tag, "ScrapYard is loaded but " + typeName + "." + method
                    + " was not found - Harmony will skip this patch, and what it changes is dated by the next look");
            else
                ParsekLog.Info(ScrapYardLive.Tag, "hook resolved: " + method);
            return found;
        }

        /// <summary>Never blocks the mod: a failed look leaves the change to the next poll.</summary>
        internal static void Look(string why, bool recovery)
        {
            try
            {
                if (!ParsekGameModeGate.CheckInert("ScrapYardCompat.Look"))
                    ModProgressKeeper.Look(why, recovery, ScrapYardPartsAdapter.Id, ScrapYardBuildsAdapter.Id);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(ScrapYardLive.Tag, "look (" + why + ") threw " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>
        /// Why ScrapYard must not store the parts of a recovered vessel, or null to let it:
        /// the recovery is Parsek's own clean-up of a copy, a rewind's strip or a replayed
        /// ship, and no player got anything back.
        /// </summary>
        internal static string DecideFence(bool inert, bool isGhost, bool isRewinding, bool suppressCrewEvents)
        {
            return inert ? null
                : RecoveryDispatchScope.DecideOpenSkipReason(true, true, isGhost, isRewinding, suppressCrewEvents);
        }
    }

    /// <summary>A recovery's parts are filed under the recovered flight at the moment they are
    /// stored; Parsek's own clean-up of a ship stores nothing.</summary>
    [HarmonyPatch]
    internal static class ScrapYardRecoveryPatch
    {
        static bool Prepare() => ScrapYardCompat.IsLoaded(ScrapYardCompat.ListenersTypeName);

        static MethodBase TargetMethod() => ScrapYardCompat.Resolve(
            ScrapYardCompat.ListenersTypeName, ScrapYardCompat.RecoveredMethod, typeof(ProtoVessel), typeof(bool));

        static bool Prefix(ProtoVessel __0, out bool __state)
        {
            __state = false;
            string fence = ScrapYardCompat.DecideFence(
                ParsekGameModeGate.CheckInert("ScrapYardRecoveryPatch.Prefix"),
                __0 != null && GhostMapPresence.IsGhostOrDroneVessel(__0.persistentId),
                RewindContext.IsRewinding, GameStateRecorder.SuppressCrewEvents);
            if (fence != null)
            {
                ParsekLog.Info(ScrapYardLive.Tag, "parts of '" + (__0 != null ? __0.vesselName : "(none)")
                    + "' not stored: " + fence);
                return false;
            }
            ScrapYardCompat.Look("before a recovery", recovery: false);
            __state = true;
            return true;
        }

        static void Finalizer(bool __state)
        {
            if (__state)
                ScrapYardCompat.Look("recovery", recovery: true);
        }
    }

    /// <summary>A launch's used parts and its build are filed at the launch's own clock, so a
    /// revert to the launch keeps them and a revert to the editor drops them, as the launch's
    /// price.</summary>
    [HarmonyPatch]
    internal static class ScrapYardRolloutPatch
    {
        static bool Prepare() => ScrapYardCompat.IsLoaded(ScrapYardCompat.ListenersTypeName);

        static MethodBase TargetMethod() => ScrapYardCompat.Resolve(
            ScrapYardCompat.ListenersTypeName, ScrapYardCompat.RolloutMethod, typeof(ShipConstruct));

        static void Prefix() => ScrapYardCompat.Look("before a launch", recovery: false);

        static void Finalizer() => ScrapYardCompat.Look("launch", recovery: false);
    }

    /// <summary>Tells the adapter which parts the save held.</summary>
    [HarmonyPatch]
    internal static class ScrapYardLoadPatch
    {
        static bool Prepare() => ScrapYardCompat.IsLoaded(ScrapYardCompat.ScenarioTypeName);

        static MethodBase TargetMethod() => ScrapYardCompat.Resolve(
            ScrapYardCompat.ScenarioTypeName, "OnLoad", typeof(ConfigNode));

        static void Postfix(object __instance)
        {
            try
            {
                ScrapYardPartsAdapter.Instance.NoteLoaded(__instance);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(ScrapYardLive.Tag, "reading the store with the save threw "
                    + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
