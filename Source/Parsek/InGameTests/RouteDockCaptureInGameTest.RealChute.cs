using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Parsek.TestCommands;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The two canopies of one RealChute part in a real recording. <see cref="RealChuteGhostVisualTests"/>
    /// checks the ghost of written events; this checks that both recorders write them.
    /// </summary>
    public sealed partial class RouteDockCaptureInGameTest
    {
        private const string TwoCanopyPart = "RC.cone.double";

        [InGameTest(Category = "RealChuteRecording", Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "The two canopies of one RealChute part open, are cut and are packed again on the recorded ship and on a ship in the background, each canopy with its own events")]
        public IEnumerator EachCanopyOfOnePartIsRecordedOnItsOwn()
        {
            if (PrefabPart(TwoCanopyPart) == null) InGameAssert.Skip("RealChute is not installed");
            var ctx = new CellContext("realchute");
            IEnumerator pre = ctx.Begin(needsCargo: false);
            while (pre.MoveNext()) yield return pre.Current;
            try
            {
                Part[] parts = null;
                IEnumerator rig = ctx.HangShips(new[]
                {
                    new JointTurnGhostTests.Link { part = JointTurnGhostTests.CorePart },
                    new JointTurnGhostTests.Link { part = TwoCanopyPart, ownNode = "bottom", parentNode = "top" },
                }, "chutes", p => parts = p);
                while (rig.MoveNext()) yield return rig.Current;
                Part chute = parts[1];
                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;
                string flown = ctx.Tree.ActiveRecordingId;

                // In orbit RealChute's own step leaves an unstaged part alone, so a canopy stays as put.
                // Canopy 1 is the drogue, canopy 0 the main one.
                IEnumerator act = MoveCanopies(chute, "1:PreDeploy", "0:PreDeploy", "0:Deploy", "1:Cut", "1:Repack");
                while (act.MoveNext()) yield return act.Current;
                IEnumerator leave = ctx.LetGo(parts[0]);
                while (leave.MoveNext()) yield return leave.Current;
                AssertCanopies(ctx.Tree.Recordings[flown], chute, double.NegativeInfinity, "the flown ship",
                    "1:ParachuteSemiDeployed,0:ParachuteSemiDeployed,0:ParachuteDeployed,1:ParachuteCut,1:ParachuteRepacked");

                InGameAssert.IsTrue(ctx.Tree.BackgroundMap.TryGetValue(chute.vessel.persistentId, out string background),
                    "the ship that left is recorded in the background");
                double from = Planetarium.GetUniversalTime();
                act = MoveCanopies(chute, "1:PreDeploy", "0:Cut", "0:Repack");
                while (act.MoveNext()) yield return act.Current;
                AssertCanopies(ctx.Tree.Recordings[background], chute, from, "the ship in the background",
                    "1:ParachuteSemiDeployed,0:ParachuteCut,0:ParachuteRepacked");
            }
            finally
            {
                ctx.Teardown();
            }
        }

        /// <summary>Calls RealChute's own methods, "canopy:method", with a second between them.</summary>
        private static IEnumerator MoveCanopies(Part part, params string[] steps)
        {
            foreach (string step in steps)
            {
                string[] at = step.Split(':');
                object canopy = PartParityRealChute.Canopy(
                    PartParityRealChute.ModuleOf(part), int.Parse(at[0], IC), out string failure);
                InGameAssert.IsNotNull(canopy, step + ": " + failure);
                MethodInfo method = canopy.GetType().GetMethod(at[1], Type.EmptyTypes);
                InGameAssert.IsNotNull(method, "RealChute's canopy has " + at[1]);
                method.Invoke(canopy, null);
                IEnumerator settle = Wait(1f);
                while (settle.MoveNext()) yield return settle.Current;
            }
        }

        private static void AssertCanopies(Recording rec, Part chute, double fromUT, string what, string expected)
        {
            string recorded = string.Join(",", rec.PartEvents
                .Where(e => e.partPersistentId == chute.persistentId && e.ut >= fromUT)
                .Select(e => e.moduleIndex.ToString(IC) + ":" + e.eventType).ToArray());
            ParsekLog.Info("TestRunner", "RealChute canopies recorded on " + what + ": " + recorded);
            InGameAssert.AreEqual(expected, recorded, what + ": each canopy's own events, in order");
        }
    }
}
