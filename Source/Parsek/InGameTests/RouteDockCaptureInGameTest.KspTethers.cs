using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// A cable of the mod KSP Tethers between two real ships while one of them is recorded (design
    /// docs/parsek-flight-recorder-design.md section 4.17). Skips without the mod.
    /// </summary>
    public sealed partial class RouteDockCaptureInGameTest
    {
        private const string TethersCategory = "GhostCables";

        [InGameTest(Category = TethersCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A KSP Tethers cable from the recorded ship to another: written when it is clipped on, when its length changes and when it is let go, and it is no dock")]
        public IEnumerator ACableToAnotherShipIsRecorded()
        {
            if (!KspTethersRead.Installed) InGameAssert.Skip("KSP Tethers is not installed");
            var ctx = new CellContext("tethers");
            IEnumerator step = ctx.Begin(needsCargo: false);
            while (step.MoveNext()) yield return step.Current;
            try
            {
                Vessel partner = null;
                step = ctx.SpawnBareProbe("partner", 8.0, v => partner = v);
                while (step.MoveNext()) yield return step.Current;
                step = ctx.StartRecordingAndWait();
                while (step.MoveNext()) yield return step.Current;
                // The recorder's first look says what hung already; the cable comes after it.
                step = Wait(1f);
                while (step.MoveNext()) yield return step.Current;
                int branches = ctx.Tree.BranchPoints.Count;

                int mark = ctx.CapturedCount;
                object cable = AddTetherCable(ctx.ActiveVessel.rootPart, partner.rootPart, 12f);
                step = WaitForLine(ctx, mark, l => l.Contains("Cable: CableHeld") && l.Contains("kind=cable;len=12;")
                    && l.Contains(";farShip=" + partner.persistentId.ToString(IC) + ":") && l.Contains(";new=1"), "the cable in the recording");
                while (step.MoveNext()) yield return step.Current;

                mark = ctx.CapturedCount;
                cable.GetType().GetField("LengthLimit", AnyMember).SetValue(cable, 9f);
                cable.GetType().GetField("RopeLength", AnyMember).SetValue(cable, 9f);
                step = WaitForLine(ctx, mark, l => l.Contains("Cable: CableHeld") && l.Contains("kind=cable;len=9;")
                    && !l.Contains(";new=1"), "the shorter cable in the recording");
                while (step.MoveNext()) yield return step.Current;

                mark = ctx.CapturedCount;
                object scenario = TetherScenarioNow();
                scenario.GetType().GetMethod("ReleaseCable", AnyMember).Invoke(scenario, new[] { cable, false });
                step = WaitForLine(ctx, mark, l => l.Contains("Cable: CableReleased"), "the release in the recording");
                while (step.MoveNext()) yield return step.Current;

                InGameAssert.IsTrue(ctx.Flight.IsRecording && ctx.Tree.BranchPoints.Count == branches, "a cable is no dock and no split");
                ParsekLog.Info("TestRunner", "KSP Tethers cable recorded: partner=" + partner.persistentId.ToString(IC));
            }
            finally
            {
                ctx.Teardown();
            }
        }

        private static IEnumerator WaitForLine(CellContext ctx, int mark, Predicate<string> line, string what)
        {
            IEnumerator wait = WaitUntil(() => ctx.FindFrom(mark, line), 5f, what);
            while (wait.MoveNext()) yield return wait.Current;
            InGameAssert.IsTrue(ctx.FindFrom(mark, line), "missing: " + what);
        }

        private const BindingFlags AnyMember = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        private static Type TetherType(string name) => LoadedMods.Find(KspTethersRead.AssemblyName).assembly.GetType("KSPTethers." + name, true);

        private static object TetherScenarioNow()
        {
            object scenario = TetherType("TetherScenario").GetProperty("Instance", AnyMember).GetValue(null, null);
            InGameAssert.IsNotNull(scenario, "KSP Tethers has no scenario here");
            return scenario;
        }

        /// <summary>What the mod does when a kerbal clips the free end of a cable to a second ship.</summary>
        private static object AddTetherCable(Part a, Part b, float length)
        {
            MethodInfo end = TetherType("TetherEnd").GetMethod("AtPoint", AnyMember);
            Vector3 way = (b.transform.position - a.transform.position).normalized;
            object endA = end.Invoke(null, new object[] { a, a.transform.position + way * 0.3f, way });
            object endB = end.Invoke(null, new object[] { b, b.transform.position - way * 0.3f, -way });
            object scenario = TetherScenarioNow();
            return scenario.GetType().GetMethod("AddCable", AnyMember).Invoke(scenario, new object[] { endA, endB, length, false });
        }

        private sealed partial class CellContext
        {
            internal IEnumerator SpawnBareProbe(string label, double offset, Action<Vessel> onLive)
            {
                uint pid = SpawnSinglePartVessel(CommandPartName, RunId + "-" + label, VesselType.Probe, ActiveVessel, offset);
                if (pid == 0) InGameAssert.Skip("the " + label + " could not be spawned");
                Vessel live = null;
                IEnumerator wait = WaitForSpawnedVesselLive(pid, label, v => live = v);
                while (wait.MoveNext()) yield return wait.Current;
                if (live == null) InGameAssert.Skip("the " + label + " never loaded");
                spawnedVessels.Add(live);
                onLive(live);
            }
        }
    }
}
