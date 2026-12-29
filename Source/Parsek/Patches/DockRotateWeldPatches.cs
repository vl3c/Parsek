using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>The two steps of a Dock Rotate weld that look like a separation (<see cref="JointWeld"/>).</summary>
    internal static class DockRotateWelder
    {
        internal const string AssemblyName = "DockRotate";
        internal const string TypeName = "DockRotate.JointWelder";
        internal const string JointsMethod = "staticizeJoints";
        internal const string PortMethod = "destroy";

        internal static MethodBase Resolve(Type welder, string method)
            => welder == null ? null : AccessTools.DeclaredMethod(welder, method,
                method == PortMethod ? new[] { typeof(Part) } : Type.EmptyTypes);

        internal static MethodBase Find(string method) => Resolve(AccessTools.TypeByName(TypeName), method);

        /// <summary>False without the mod, or when it no longer has the method (said once).</summary>
        internal static bool CanPatch(string method)
        {
            if (AccessTools.TypeByName(TypeName) == null) return false;
            if (Find(method) != null) return true;
            ParsekLog.Warn(JointWeld.Tag, "Dock Rotate is loaded but " + TypeName + "." + method
                + " was not found: ships welded at their ports replay as parted");
            return false;
        }
    }

    [HarmonyPatch]
    internal static class DockRotateWeldJointsPatch
    {
        static bool Prepare() => DockRotateWelder.CanPatch(DockRotateWelder.JointsMethod);

        static MethodBase TargetMethod() => DockRotateWelder.Find(DockRotateWelder.JointsMethod);

        static void Prefix()
        {
            if (ParsekGameModeGate.CheckInert("DockRotateWeldJointsPatch.Prefix")) return; // S9 game-mode gate
            JointWeld.BeginHangAgain();
        }

        static void Finalizer() => JointWeld.EndHangAgain();
    }

    [HarmonyPatch]
    internal static class DockRotateWeldPortPatch
    {
        static bool Prepare() => DockRotateWelder.CanPatch(DockRotateWelder.PortMethod);

        static MethodBase TargetMethod() => DockRotateWelder.Find(DockRotateWelder.PortMethod);

        static void Prefix(Part __0)
        {
            if (ParsekGameModeGate.CheckInert("DockRotateWeldPortPatch.Prefix")) return; // S9 game-mode gate
            if (__0 == null) return;
            JointWeld.BeginRemovePort(__0.persistentId);
            ParsekLog.Info(JointWeld.Tag, $"Welded: port '{__0.partInfo?.name}' pid={__0.persistentId} is removed");
        }

        static void Finalizer() => JointWeld.EndRemovePort();
    }
}
