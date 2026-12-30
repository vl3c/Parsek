using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// A Deploy Limit slider moved in flight (todo DEPLOY-SLIDER-MOVED-IN-FLIGHT), on every loaded part whose
    /// clip has the slider: a ghost whose limit the event moves must stand like one built at the new limit,
    /// like a shut one after a move to the shut end, and like the built one again when its replay starts over.
    /// </summary>
    public class DeployLimitInGameTests
    {
        private const string Category = "DeployLimitGhost";
        // Local poses, over the tolerances a sampled clip is thinned with (GhostPlaybackLogic.DeployCurve).
        private const float PositionTolerance = 0.005f;
        private const float AngleTolerance = 1f;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // From one limit to another: closing, opening, and from the end of the clip.
        private static readonly float[][] Moves = { new[] { 100f, 30f }, new[] { 40f, 80f }, new[] { 40f, 100f } };

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "A ghost whose Deploy Limit slider is moved in flight stands like one built at the new limit, and like the old one after a restart")]
        public IEnumerator AMovedLimitLooksLikeOneBuiltAtIt()
        {
            var problems = new List<string>();
            int parts = 0, bays = 0, moved = 0;
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                Part prefab = ap?.partPrefab;
                if (prefab?.Modules == null) continue;
                RecordedCargoBay bay = GhostVisualBuilder.ResolveRecordedCargoBay(prefab, null);
                ModuleAnimateGeneric bayClip = bay != null ? GhostVisualBuilder.ResolvePrefabCargoAnimateGeneric(prefab, bay) : null;
                for (int m = 0; m < prefab.Modules.Count; m++)
                {
                    if (!(prefab.Modules[m] is ModuleAnimateGeneric clip) || !clip.allowDeployLimit) continue;
                    bool isBay = clip == bayClip;
                    // Stock's speed clamp opens a clip past its limit, so the recorder writes no stop for it.
                    if (!isBay && clip.revClampSpeed) continue;
                    parts++;
                    if (isBay) bays++;
                    foreach (float[] move in Moves)
                        if (Compare(prefab, clip, m, isBay ? bay : null, move[0], move[1], problems)) moved++;
                    yield return null;
                }
            }
            if (parts == 0) InGameAssert.Skip("no loaded part has a Deploy Limit slider");
            ParsekLog.Info("TestRunner", string.Format(IC, "Deploy limit cell: parts={0} bays={1} moved={2} of {3} problems={4}",
                parts, bays, moved, parts * Moves.Length, problems.Count));
            InGameAssert.IsTrue(problems.Count == 0, string.Join(" | ", problems.GetRange(0, Math.Min(12, problems.Count)).ToArray()));
            // A clip the ghost does not play cannot differ; most must, or the cell proves nothing.
            InGameAssert.IsTrue(2 * moved > parts * Moves.Length, "too few parts look different at another limit");
        }

        // True when the two limits look different on the part at all.
        private static bool Compare(
            Part prefab, ModuleAnimateGeneric clip, int moduleIndex, RecordedCargoBay bay, float from, float to, List<string> problems)
        {
            double t0 = Planetarium.GetUniversalTime(), late = t0 + 200.0;
            bool isBay = bay != null;
            float shut = isBay && bay.closedPosition > 0.5f ? 1f : 0f;
            PartEventType opens = isBay ? PartEventType.CargoBayOpened : PartEventType.DeployableExtended;
            PartEventType shuts = isBay ? PartEventType.CargoBayClosed : PartEventType.DeployableRetracted;
            int stateIndex = isBay ? 0 : moduleIndex, limitIndex = isBay ? DeployLimitEvents.BayClipIndex : moduleIndex;

            Recording old = At(prefab, moduleIndex, from, t0), wanted = At(prefab, moduleIndex, to, t0);
            Recording got = At(prefab, moduleIndex, from, t0), closed = At(prefab, moduleIndex, from, t0);
            Recording never = At(prefab, moduleIndex, from, t0);
            ModPartModuleGhostTests.AddEvent(old, t0 + 10.0, opens, 0f, stateIndex);
            ModPartModuleGhostTests.AddEvent(wanted, t0 + 10.0, opens, 0f, stateIndex);
            float stop = DeployLimitEvents.StopTime(to, clip.revClampPercent);
            foreach (Recording rec in new[] { got, closed })
            {
                ModPartModuleGhostTests.AddEvent(rec, t0 + 10.0, PartEventType.DeployLimitSet, stop, limitIndex);
                ModPartModuleGhostTests.AddEvent(rec, t0 + 10.0, opens, 0f, stateIndex);
            }
            ModPartModuleGhostTests.AddEvent(closed, t0 + 100.0, PartEventType.DeployLimitSet, shut, limitIndex);
            ModPartModuleGhostTests.AddEvent(closed, t0 + 100.0, shuts, 0f, stateIndex);

            string name = string.Format(IC, "{0} midx={1} {2:F0}->{3:F0}", prefab.partInfo.name, moduleIndex, from, to);
            List<Pose> oldPose = Played(old, late), wantedPose = Played(wanted, late), shutPose = Played(never, late);
            Different(wantedPose, Played(closed, t0 + 50.0), name + " before it is shut", problems);
            Different(shutPose, Played(closed, late), name + " moved to shut", problems);
            ModPartModuleGhostTests.WithGhost(got, state =>
            {
                ModPartModuleGhostTests.Play(got, state, late);
                Different(wantedPose, Poses(state), name + " moved", problems);
                GhostPlaybackLogic.RestoreBuiltDeployLimits(state);
                Different(oldPose, Poses(state), name + " restarted", problems);
            });
            return Different(oldPose, wantedPose, name, new List<string>());
        }

        private static Recording At(Part prefab, int moduleIndex, float percent, double t0)
        {
            Recording rec = ModPartModuleGhostTests.Fixture(prefab, t0);
            // Every module by name, so that the saved one stands at its own index.
            ConfigNode part = rec.GhostVisualSnapshot.GetNode("PART");
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                ConfigNode saved = part.AddNode("MODULE");
                saved.AddValue("name", prefab.Modules[m].moduleName);
                if (m == moduleIndex) saved.AddValue("deployPercent", percent.ToString("R", IC));
            }
            return rec;
        }

        private struct Pose
        {
            internal string Name;
            internal Vector3 Position, Scale;
            internal Quaternion Rotation;
        }

        private static List<Pose> Played(Recording rec, double ut)
        {
            List<Pose> poses = null;
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                ModPartModuleGhostTests.Play(rec, state, ut);
                poses = Poses(state);
            });
            return poses;
        }

        private static List<Pose> Poses(GhostPlaybackState state)
        {
            var poses = new List<Pose>();
            foreach (Transform t in state.ghost.GetComponentsInChildren<Transform>(true))
                if (t != state.ghost.transform)
                    poses.Add(new Pose { Name = t.name, Position = t.localPosition, Rotation = t.localRotation, Scale = t.localScale });
            return poses;
        }

        private static bool Different(List<Pose> wanted, List<Pose> got, string what, List<string> problems)
        {
            if (wanted.Count != got.Count)
            {
                problems.Add(string.Format(IC, "{0}: {1} transforms, not {2}", what, got.Count, wanted.Count));
                return true;
            }
            int before = problems.Count;
            for (int i = 0; i < wanted.Count && problems.Count == before; i++)
            {
                Pose a = wanted[i], b = got[i];
                float metres = (a.Position - b.Position).magnitude, degrees = Quaternion.Angle(a.Rotation, b.Rotation);
                if (metres > PositionTolerance || degrees > AngleTolerance || (a.Scale - b.Scale).magnitude > PositionTolerance)
                    problems.Add(string.Format(IC, "{0}: {1} is {2:F3} m and {3:F1} deg off", what, a.Name, metres, degrees));
            }
            return problems.Count != before;
        }
    }
}
