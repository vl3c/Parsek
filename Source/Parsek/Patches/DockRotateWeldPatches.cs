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
        /// <summary>The port that hung on the other one, and the two parts behind the ports.</summary>
        internal const string PortField = "childPart", HoldingField = "newChildPart", OnField = "newParentPart";

        internal static MethodBase Resolve(Type welder, string method)
            => welder == null ? null : AccessTools.DeclaredMethod(welder, method,
                method == PortMethod ? new[] { typeof(Part) } : Type.EmptyTypes);

        internal static MethodBase Find(string method) => Resolve(AccessTools.TypeByName(TypeName), method);

        /// <summary>The part one of the welder's fields holds; null when the field is gone or empty.</summary>
        internal static Part ReadPart(object welder, string field)
            => welder == null ? null : AccessTools.DeclaredField(welder.GetType(), field)?.GetValue(welder) as Part;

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

        // The mod has moved the welded half (its last step before this one) and hung it on its new part.
        static void Postfix(object __instance)
        {
            if (ParsekGameModeGate.CheckInert("DockRotateWeldJointsPatch.Postfix")) return; // S9 game-mode gate
            Part port = DockRotateWelder.ReadPart(__instance, DockRotateWelder.PortField);
            Part holding = DockRotateWelder.ReadPart(__instance, DockRotateWelder.HoldingField);
            Part on = DockRotateWelder.ReadPart(__instance, DockRotateWelder.OnField);
            if (port == null || holding == null || on == null || holding.vessel == null)
            {
                ParsekLog.Warn(JointWeld.Tag, $"Welded, but the welded parts were not read (port={port != null} " +
                    $"holding={holding != null} on={on != null}): the replay keeps a gap where the ports were");
                return;
            }
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null)
            {
                ParsekLog.Verbose(JointWeld.Tag, "Welded outside a flight Parsek runs in: nothing to record");
                return;
            }
            flight.SurfaceCapture.CaptureDockedEndSwitch(
                JointWeld.Closed(holding.persistentId, on.persistentId, port.persistentId,
                    on.orgPos, on.orgRot, holding.orgPos, holding.orgRot),
                holding.vessel.persistentId, Planetarium.GetUniversalTime());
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
