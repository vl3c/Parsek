using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// The "Switch to Target" button of the mod Kerbal Engineer Redux, read from version 1.1.9.5.
    /// The button calls <c>FlightEngineerCore.SwitchToVessel(target, activeVessel)</c>, which only
    /// stores the request in three private statics; the mod's next <c>Update</c> gives the target
    /// ship the old ship as its target and calls <c>FlightGlobals.SetActiveVessel</c>. No Parsek
    /// switch rule sits on that path, so the request is read at the start of that
    /// <c>Update</c> and takes the rules of the alarm dialog's Jump in FLIGHT
    /// (<see cref="AlarmJumpSwitchPatch"/>), which switches with the same call. The rules run in
    /// <c>Update</c> and not at the button, because they can switch themselves and the mod keeps
    /// switches out of OnGUI on purpose.
    /// </summary>
    internal sealed class KerbalEngineerSwitch
    {
        internal const string Tag = "KerbalEngineer";
        internal const string Label = "Kerbal Engineer Switch to Target";
        internal const string CoreTypeName = "KerbalEngineer.Flight.FlightEngineerCore";
        internal const string UpdateMethodName = "Update";

        private readonly AccessTools.FieldRef<bool> pending;
        private readonly AccessTools.FieldRef<Vessel> target;
        private readonly AccessTools.FieldRef<ITargetable> handOver;

        internal KerbalEngineerSwitch(Type coreType)
        {
            pending = StaticField<bool>(coreType, "switchVesselOnUpdate");
            target = StaticField<Vessel>(coreType, "switchVesselTarget");
            handOver = StaticField<ITargetable>(coreType, "switchVesselTargetTarget");
        }

        /// <summary>Whether the mod still keeps its request where this class reads it.</summary>
        internal bool CanRead => pending != null && target != null && handOver != null;

        internal bool IsPending => pending();
        internal Vessel Target => target();
        internal ITargetable HandOver => handOver();

        /// <summary>Drops the request, so the mod's <c>Update</c> switches nothing.</summary>
        internal void Drop()
        {
            pending() = false;
            target() = null;
            handOver() = null;
        }

        internal static MethodBase ResolveUpdate(Type coreType)
        {
            return coreType != null
                ? AccessTools.DeclaredMethod(coreType, UpdateMethodName, Type.EmptyTypes)
                : null;
        }

        private static AccessTools.FieldRef<T> StaticField<T>(Type type, string name)
        {
            FieldInfo field = type != null ? AccessTools.DeclaredField(type, name) : null;
            return field != null && field.IsStatic && field.FieldType == typeof(T)
                ? AccessTools.StaticFieldRefAccess<T>(field)
                : null;
        }

        /// <summary>Where one press of the button goes.</summary>
        internal enum PressPath
        {
            /// <summary>The mod's own switch runs: no live target, or a ghost, whose
            /// <c>SetActiveVessel</c> opens the watch (<c>GhostVesselSwitchPatch</c>).</summary>
            LeaveToMod,
            /// <summary>A Mission Rewatch never switches ships (design-mission-rewatch.md 2).</summary>
            RefuseRewatch,
            /// <summary>The ship is not the Re-Fly session's (<see cref="ReFlySwitchGate"/>).</summary>
            RefuseReFly,
            /// <summary>The Switch-To gates decide
            /// (<see cref="MapFocusObjectOnSelectPatch.PrepareOwnedVesselSwitch"/>).</summary>
            FlightGates,
        }

        /// <summary>Pure: the route of one press. In a rewatch only a ghost of the watched
        /// mission is left to the mod, as on the map.</summary>
        internal static PressPath Decide(bool targetLive, bool inRewatch, bool missionGhost, bool ghost, bool reFlyRefused)
        {
            if (!targetLive) return PressPath.LeaveToMod;
            if (inRewatch) return missionGhost ? PressPath.LeaveToMod : PressPath.RefuseRewatch;
            if (ghost) return PressPath.LeaveToMod;
            return reFlyRefused ? PressPath.RefuseReFly : PressPath.FlightGates;
        }

        /// <summary><see cref="Decide"/> over the live game. <paramref name="reFlyPath"/> names
        /// the button to the Re-Fly gate (<see cref="HaystackGo"/> and <see cref="KerbalAlarmClockSwitch"/> ask too).</summary>
        internal static PressPath DecideLive(Vessel target, string reFlyPath, bool log = true)
        {
            bool live = target != null;
            uint pid = live ? target.persistentId : 0u;
            string visit = RewatchMapFocusGate.VisitTreeId();
            bool missionGhost = live && visit != null
                && RewatchMapFocusGate.ClassifyVessel(visit, target) == RewatchMapFocusKind.MissionGhost;
            bool ghost = live && GhostMapPresence.IsGhostOrDroneVessel(pid);
            bool reFlyRefused = live && visit == null && !ghost && ReFlySwitchGate.IsRefused(pid, reFlyPath, log);
            return Decide(live, visit != null, missionGhost, ghost, reFlyRefused);
        }
    }

    /// <summary>
    /// Reads the mod's switch request at the start of its <c>Update</c>
    /// (<see cref="KerbalEngineerSwitch"/>). When the mod is not loaded, Prepare answers false and
    /// Harmony skips the class without an error.
    /// </summary>
    [HarmonyPatch]
    internal static class KerbalEngineerSwitchPatch
    {
        private static readonly Type Core = AccessTools.TypeByName(KerbalEngineerSwitch.CoreTypeName);
        private static readonly KerbalEngineerSwitch Request = new KerbalEngineerSwitch(Core);

        /// <summary>The mod's next <c>Update</c> switches ships.</summary>
        internal static bool IsRequestPending => Request.CanRead && Request.IsPending;

        static bool Prepare(MethodBase original)
        {
            if (Core == null) return false;
            bool known = Request.CanRead && KerbalEngineerSwitch.ResolveUpdate(Core) != null;
            if (original != null) return known; // Harmony's second call, for the found method
            if (known)
                ParsekLog.Info(KerbalEngineerSwitch.Tag,
                    "Kerbal Engineer found: version=" + Core.Assembly.GetName().Version);
            else
                ParsekLog.Warn(KerbalEngineerSwitch.Tag,
                    "Kerbal Engineer has another shape than the version read: its Switch to Target button skips the switch rules");
            return known;
        }

        static MethodBase TargetMethod() => KerbalEngineerSwitch.ResolveUpdate(Core);

        static void Prefix(out Guid __state)
        {
            __state = Guid.Empty;
            if (!Request.IsPending) return;
            if (ParsekGameModeGate.CheckInert("KerbalEngineerSwitchPatch.Prefix")) return; // S9 game-mode gate
            if (!HighLogic.LoadedSceneIsFlight) return;

            Vessel target = Request.Target;
            uint pid = target != null ? target.persistentId : 0u;
            KerbalEngineerSwitch.PressPath route =
                KerbalEngineerSwitch.DecideLive(target, ReFlySwitchGate.PathKerbalEngineer);
            bool modSwitches = route == KerbalEngineerSwitch.PressPath.LeaveToMod;
            try
            {
                if (route == KerbalEngineerSwitch.PressPath.FlightGates)
                {
                    HandTargetOver(target, Request.HandOver);
                    modSwitches = MapFocusObjectOnSelectPatch.PrepareOwnedVesselSwitch(
                        target, ReFlySwitchGate.PathKerbalEngineer, KerbalEngineerSwitch.Label, out __state);
                }
            }
            finally
            {
                // Also when a gate throws: a request left set would come back every frame.
                if (!modSwitches)
                    Request.Drop();
            }
            ParsekLog.Info(KerbalEngineerSwitch.Tag,
                $"{KerbalEngineerSwitch.Label} targetPid={pid} route={route} modSwitches={modSwitches} " +
                $"intentArmed={__state != Guid.Empty}");
        }

        /// <summary>
        /// The mod's own hand-over of the target (the ship switched to gets the ship left as its
        /// target), written before the gates because they may make the switch themselves. The
        /// far-watch camera, which is the active vessel during such a watch, is never handed over.
        /// </summary>
        private static void HandTargetOver(Vessel target, ITargetable oldShip)
        {
            Vessel old = oldShip != null ? oldShip.GetVessel() : null;
            if (old == null || target.protoVessel == null || CameraDroneIdentity.IsDrone(old.persistentId, old.id))
                return;
            target.protoVessel.targetInfo = new ProtoTargetInfo(oldShip);
            target.pTI = target.protoVessel.targetInfo;
            target.targetObject = oldShip;
        }

        static void Postfix(Guid __state)
        {
            if (__state == Guid.Empty) return;
            MapFocusObjectOnSelectPatch.ClearUnconsumedIntent(__state, KerbalEngineerSwitch.Label);
        }
    }
}
