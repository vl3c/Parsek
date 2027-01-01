using System;
using System.Collections.Generic;
using UnityEngine;
using static Parsek.InGameTests.ModPartModuleGhostTests;
using static Parsek.InGameTests.PartPackGhostTests;
using static Parsek.InGameTests.SterlingPartGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The drills and refineries of Stockalike Mining Extension on ghosts (todo
    /// STOCKALIKE-MINING-EXTENSION): what they do while they work, which the part ghost parity sweep
    /// leaves out (it photographs the fold, not the running loop).
    /// </summary>
    public class MiningPartGhostTests
    {
        private const string Category = "MiningParts";
        private const string AnimationGroup = "ModuleAnimationGroup";
        private const int SurfaceDrills = 7;
        private const string FlapDrill = "SMX.2mStackDrill";
        private static readonly string[] Flaps = { "Housing1", "Housing2", "Housing3" };

        private static string ClipName(Part prefab, string key)
        {
            foreach (ConfigNode module in prefab.partInfo.partConfig.GetNodes("MODULE"))
                if (module.GetValue("name") == AnimationGroup) return module.GetValue(key);
            return null;
        }

        /// <summary>
        /// The 2.5 m drill's flaps that stay shut, or null: its model holds each under one of three
        /// pieces that share a name, and a walk that stops at the first of them opens one flap.
        /// </summary>
        private static string ShutFlaps(Dictionary<Transform, (Vector3, Quaternion, Vector3)> folded)
        {
            var shut = new List<string>();
            foreach (string flap in Flaps)
            {
                var own = new Dictionary<Transform, (Vector3, Quaternion, Vector3)>();
                foreach (var kvp in folded)
                    if (kvp.Key.name == flap) own[kvp.Key] = kvp.Value;
                if (MovedSince(own) == 0) shut.Add(flap);
            }
            return shut.Count > 0 ? string.Join(", ", shut) : null;
        }

        /// <summary>Whether the part moves or changes colour over one length of its loop from the time on.</summary>
        private static bool Runs(Recording rec, GhostPlaybackState state, ConverterLoopGhostInfo loop, double from)
        {
            Play(rec, state, from);
            Dictionary<Transform, (Vector3, Quaternion, Vector3)> poses = Poses(state);
            List<Color> colors = loop.colorClip != null ? ColorsOf(loop.colorClip) : null;
            for (int i = 1; i < 8; i++)
            {
                Play(rec, state, from + loop.clipLengthSeconds * i / 8.0);
                if (MovedSince(poses) > 0) return true;
                if (colors != null && MostChanged(colors, ColorsOf(loop.colorClip)) > 0.01f) return true;
            }
            return false;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every Stockalike Mining Extension drill folds out, turns while it mines and not before or after")]
        public void EveryDrillFoldsOutAndTurnsWhileItMines()
        {
            int drills = 0, running = 0;
            OnEveryPart("drills", new[] { AnimationGroup }, prefab =>
            {
                if (!(prefab.partInfo.partUrl?.StartsWith("MiningExpansion/", StringComparison.Ordinal) ?? false))
                    return null;
                bool folds = !string.IsNullOrEmpty(ClipName(prefab, "deployAnimationName"));
                bool runs = !string.IsNullOrEmpty(ClipName(prefab, "activeAnimationName"));
                var harvester = prefab.FindModuleImplementing<ModuleResourceHarvester>();
                if (harvester != null && harvester.HarvesterType == 0) drills++;

                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0);
                AddEvent(rec, t0 + 50.0, PartEventType.DeployableExtended);
                AddEvent(rec, t0 + 200.0, PartEventType.ConverterActivated);
                AddEvent(rec, t0 + 300.0, PartEventType.ConverterDeactivated);
                string problem = null;
                WithGhost(rec, state =>
                {
                    Play(rec, state, t0 + 1.0);
                    Dictionary<Transform, (Vector3, Quaternion, Vector3)> folded = Poses(state);
                    Play(rec, state, t0 + 180.0);
                    if (folds && MovedSince(folded) == 0) problem = "it does not fold out";
                    string shut = prefab.partInfo.name == FlapDrill ? ShutFlaps(folded) : null;
                    if (shut != null) problem = "flaps that stay shut: " + shut;
                    if (!runs) return;
                    ConverterLoopGhostInfo loop = state.synthesizedMotionInfos?.converterLoops?
                        .Find(l => l.partPersistentId == PartPid && !l.followsDeploy);
                    if (loop == null)
                    {
                        problem = "no running loop on the ghost";
                        return;
                    }
                    running++;
                    if (Runs(rec, state, loop, t0 + 185.0)) problem = "it turns before it works";
                    if (!Runs(rec, state, loop, t0 + 210.0)) problem = "at work, it stands still";
                    if (Runs(rec, state, loop, t0 + 310.0)) problem = "stopped, it still turns";
                });
                return problem;
            }, Category);
            ParsekLog.Info("TestRunner", $"{Category} drills: {drills} surface drills, {running} parts run");
            if (drills == 0) InGameAssert.Skip("Stockalike Mining Extension is not installed");
            InGameAssert.AreEqual(SurfaceDrills, drills, "surface drills of the pack");
        }
    }
}
