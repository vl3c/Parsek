using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The teleport test mode's hooks against live KSP (docs/dev/design-teleport-test-mode.md).
    /// xUnit proves the decisions headless; these cells prove that every hook binds to its stock
    /// target on this build, and that a teleport call from outside the player scope still
    /// reaches stock while the same call inside it is taken over (here, at the Space Center,
    /// refused for want of a vessel, so no dialog opens and nothing is saved or loaded).
    /// </summary>
    public class CheatTeleportTestModeInGameTests
    {
        private const string Category = "CheatMenuBlocks";
        private const string Tag = "CheatMenuBlocksTest";
        private const string ParsekHarmonyId = "com.parsek.mod";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private static List<KeyValuePair<string, KeyValuePair<MethodBase, Type>>> HookExpectations()
        {
            var list = new List<KeyValuePair<string, KeyValuePair<MethodBase, Type>>>();
            Action<string, MethodBase, Type> add = (label, target, patch) =>
                list.Add(new KeyValuePair<string, KeyValuePair<MethodBase, Type>>(
                    label, new KeyValuePair<MethodBase, Type>(target, patch)));
            add("SetOrbit.OnSetOrbitClick (Set Orbit button scope)",
                AccessTools.Method(typeof(SetOrbit), "OnSetOrbitClick"), typeof(CheatTeleportSetOrbitClickScopePatch));
            add("SetOrbit.OnRendezvousClick (Rendezvous button scope)",
                AccessTools.Method(typeof(SetOrbit), "OnRendezvousClick"), typeof(CheatTeleportRendezvousClickScopePatch));
            add("SetPosition.OnSetPositionClick (Set Position button scope)",
                AccessTools.Method(typeof(SetPosition), "OnSetPositionClick"), typeof(CheatTeleportSetPositionClickScopePatch));
            add("ConsoleCommands.OnRendezvousCommand (console /rendezvous scope)",
                AccessTools.Method(typeof(ConsoleCommands), "OnRendezvousCommand", new[] { typeof(string) }),
                typeof(CheatTeleportConsoleRendezvousScopePatch));
            add("FlightGlobals.SetShipOrbit (intercept)",
                AccessTools.Method(typeof(FlightGlobals), nameof(FlightGlobals.SetShipOrbit)),
                typeof(CheatTeleportSetShipOrbitInterceptPatch));
            add("FlightGlobals.SetShipOrbitRendezvous (intercept)",
                AccessTools.Method(typeof(FlightGlobals), nameof(FlightGlobals.SetShipOrbitRendezvous)),
                typeof(CheatTeleportRendezvousInterceptPatch));
            add("FlightGlobals.SetVesselPosition Vector3 overload (intercept)",
                AccessTools.Method(typeof(FlightGlobals), nameof(FlightGlobals.SetVesselPosition),
                    new[] { typeof(int), typeof(double), typeof(double), typeof(double), typeof(Vector3),
                        typeof(bool), typeof(bool), typeof(double) }),
                typeof(CheatTeleportSetVesselPositionInterceptPatch));
            return list;
        }

        private static bool IsBoundBy(MethodBase target, Type patchClass, out string detail)
        {
            detail = null;
            if (target == null)
            {
                detail = "stock target did not resolve";
                return false;
            }
            HarmonyLib.Patches info = Harmony.GetPatchInfo(target);
            if (info == null)
            {
                detail = "no Harmony patch on the target";
                return false;
            }
            foreach (Patch p in info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers))
            {
                if (p != null && p.owner == ParsekHarmonyId && p.PatchMethod != null
                    && p.PatchMethod.DeclaringType == patchClass)
                    return true;
            }
            detail = "no " + patchClass.Name + " method among the target's patches";
            return false;
        }

        [InGameTest(Category = Category,
            Description = "Every teleport test mode hook (the Set Orbit, Rendezvous and Set Position buttons, the console /rendezvous, and the three FlightGlobals teleport calls) is bound by Parsek's Harmony instance to its real stock target on this KSP build.")]
        public void EveryTeleportTestModeHookBindsToItsStockTarget()
        {
            var expected = HookExpectations();
            var unbound = new List<string>();
            for (int i = 0; i < expected.Count; i++)
            {
                if (!IsBoundBy(expected[i].Value.Key, expected[i].Value.Value, out string detail))
                    unbound.Add(expected[i].Key + ": " + detail);
            }
            ParsekLog.Info(Tag, "Teleport test mode binding: bound=" + (expected.Count - unbound.Count).ToString(IC)
                + "/" + expected.Count.ToString(IC)
                + (unbound.Count > 0 ? " unbound=[" + string.Join("; ", unbound.ToArray()) + "]" : ""));
            InGameAssert.AreEqual(0, unbound.Count,
                "Every teleport test mode hook must bind; unbound: " + string.Join("; ", unbound.ToArray()));
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "A direct FlightGlobals.SetShipOrbitRendezvous call (outside the player scope) reaches stock, which throws for want of an active vessel; the same call inside the player scope is taken over by Parsek and refused for want of a vessel in flight, so stock never runs and no confirm dialog opens.")]
        public void TeleportCallReachesStockOutsideThePlayerScopeOnly()
        {
            if (ParsekGameModeGate.IsInertForCurrentGame)
            {
                InGameAssert.Skip("Parsek is inert in this game, so no teleport is taken over");
                return;
            }
            FlightGlobals globals = FlightGlobals.fetch;
            if (globals == null)
            {
                InGameAssert.Skip("no FlightGlobals instance in this scene");
                return;
            }
            if (FlightGlobals.ActiveVessel != null)
            {
                InGameAssert.Skip("an active vessel exists; this cell needs a scene without one so stock cannot move it");
                return;
            }
            int dialogsBefore = CheatTeleportTestMode.DialogsShown;

            Exception outside = null;
            try
            {
                globals.SetShipOrbitRendezvous(null, Vector3d.zero, Vector3d.zero);
            }
            catch (Exception ex)
            {
                outside = ex;
            }
            InGameAssert.IsTrue(outside != null,
                "outside the player scope stock's SetShipOrbitRendezvous must run (and throw with no active vessel)");

            Exception inside = null;
            CheatTeleportPlayerScope.Open("in-game test");
            try
            {
                globals.SetShipOrbitRendezvous(null, Vector3d.zero, Vector3d.zero);
            }
            catch (Exception ex)
            {
                inside = ex;
            }
            finally
            {
                CheatTeleportPlayerScope.Close();
            }
            InGameAssert.IsTrue(inside == null,
                "inside the player scope Parsek must take the call over, so stock never runs; it threw "
                + (inside != null ? inside.GetType().Name + ": " + inside.Message : ""));
            InGameAssert.AreEqual(dialogsBefore, CheatTeleportTestMode.DialogsShown,
                "a teleport refused for want of a vessel must open no confirm dialog");
            InGameAssert.IsFalse(CheatTeleportTestMode.HasPendingReplay || CheatTeleportTestMode.HasEntryIntent,
                "a refused teleport must arm nothing");
            ParsekLog.Info(Tag, "Teleport scope: outside=stock(" + outside.GetType().Name
                + ") inside=taken-over refused=NotInFlight dialogs=0");
        }
    }
}
