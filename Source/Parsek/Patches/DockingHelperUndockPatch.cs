using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Undock of an Infernal Robotics ConnectionSystem end (latching end, grapple fixture, berthing
    /// mechanism), at the one method of its library both kinds go through:
    /// <c>DockingFunctions.DockingHelper.UndockVessels(IDockable part, IDockable targetPart)</c>
    /// (DockingFunctions 1.0.11, public static). It does one of three things: takes a joint between
    /// two parts of one vessel away; hangs an arm that is docked at both ends on its other end,
    /// inside the call; or starts the real undock, which splits the vessel at the end of the frame
    /// through <c>Part.Undock</c>, or through <c>Part.decouple</c> for ends joined in the editor.
    ///
    /// <para>The prefix arms the click note for that last case
    /// (<see cref="DockingPortSeparation"/>); the postfix finds the arm that changed ends and gives
    /// it to the recording (<see cref="DockedEndSwitch"/>). When the library is not loaded, Prepare
    /// answers false and Harmony skips the class without an error.</para>
    /// </summary>
    [HarmonyPatch]
    internal static class DockingHelperUndockPatch
    {
        internal const string HelperTypeName = "DockingFunctions.DockingHelper";
        internal const string MethodName = "UndockVessels";
        private const string Tag = "DockUndockIntent";

        internal sealed class CallState
        {
            /// <summary>The end lower in the part tree, and the one it hangs by.</summary>
            internal Part child;
            internal Part parent;
            /// <summary>The child and every part below it before the call.</summary>
            internal HashSet<Part> below;
        }

        static bool Prepare()
        {
            if (AccessTools.TypeByName(HelperTypeName) == null) return false;
            if (Resolve() != null) return true;
            ParsekLog.Warn(Tag, "DockingFunctions is loaded but " + MethodName
                + " was not found: an arm that changes its docked end replays as it was before");
            return false;
        }

        static MethodBase TargetMethod() => Resolve();

        private static MethodBase Resolve()
        {
            Type helper = AccessTools.TypeByName(HelperTypeName);
            if (helper == null) return null;
            foreach (MethodInfo method in helper.GetMethods(BindingFlags.Public | BindingFlags.Static))
                if (method.Name == MethodName && method.GetParameters().Length == 2) return method;
            return null;
        }

        static void Prefix(object __0, object __1, out CallState __state)
        {
            __state = null;
            if (ParsekGameModeGate.CheckInert("DockingHelperUndockPatch.Prefix")) return;
            var first = __0 as PartModule;
            var second = __1 as PartModule;
            Part a = first != null ? first.part : null;
            Part b = second != null ? second.part : null;
            if (a == null || b == null || a.vessel == null || a.vessel != b.vessel) return;

            Part child = b.parent == a ? b : a;
            Part parent = child == b ? a : b;
            DockedEndSwitchCall.Begin(child.vessel.persistentId);
            if (child.parent != parent)
            {
                ParsekLog.Verbose(Tag, $"Undock of a joint inside one vessel: pids={a.persistentId}/{b.persistentId}, " +
                    "no part leaves the vessel");
                return;
            }

            __state = new CallState { child = child, parent = parent, below = CollectBelow(child) };
            bool dockedInFlight =
                (DockingPortModules.TryRead(first, out DockingPortModules.PortState firstPort) && firstPort.VesselInfo != null)
                || (DockingPortModules.TryRead(second, out DockingPortModules.PortState secondPort) && secondPort.VesselInfo != null);
            if (dockedInFlight)
                ParsekLog.Verbose(Tag, $"Undock of ends docked in flight: pids={child.persistentId}/{parent.persistentId}, " +
                    "intent not armed");
            else
                DockingPortSeparation.ArmPreAttachedUndock(child.persistentId, parent.persistentId,
                    Planetarium.GetUniversalTime(), DockingPortSeparation.EndOfFrameWindowSeconds);
        }

        static void Postfix(CallState __state)
        {
            if (__state == null || ParsekGameModeGate.CheckInert("DockingHelperUndockPatch.Postfix")) return;
            Part released = __state.child;
            if (released == null || released.vessel == null || released.parent == __state.parent) return;
            DockingPortSeparation.Clear();

            Part holding = released;
            while (holding.parent != null && __state.below.Contains(holding.parent)) holding = holding.parent;
            Part on = holding.parent;
            if (on == null)
            {
                ParsekLog.Warn(Tag, $"A docked arm changed ends but its new end was not found: released " +
                    $"pid={released.persistentId}");
                return;
            }
            var change = new DockedEndSwitch
            {
                HoldingPid = holding.persistentId,
                OnPid = on.persistentId,
                ReleasedPid = released.persistentId,
            };
            DockedEndSwitch.RelativePose(on.orgPos, on.orgRot, holding.orgPos, holding.orgRot,
                out change.Pos, out change.Rot);
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight != null)
                flight.SurfaceCapture.CaptureDockedEndSwitch(
                    change, released.vessel.persistentId, Planetarium.GetUniversalTime());
        }

        static void Finalizer() => DockedEndSwitchCall.End();

        private static HashSet<Part> CollectBelow(Part top)
        {
            var found = new HashSet<Part>();
            var open = new Stack<Part>();
            open.Push(top);
            while (open.Count > 0)
            {
                Part part = open.Pop();
                if (part == null || !found.Add(part)) continue;
                for (int i = 0; i < part.children.Count; i++) open.Push(part.children[i]);
            }
            return found;
        }
    }
}
