using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using static Parsek.InGameTests.ModPartModuleGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Decoupler Shroud on ghosts (todo DECOUPLER-SHROUD-SUPPORT). Each cell builds a one-part ghost of every
    /// loaded part that carries the module through the real pipeline, lists each part that is wrong, and
    /// skips when the mod is not installed.
    /// </summary>
    public class DecouplerShroudGhostTests
    {
        private const string Category = "DecouplerShroud";
        private const string Shroud = ProceduralPartShape.ShroudModuleName;
        private const string Ring = ProceduralPartShape.DecouplerSizeModuleName;

        private static (string, string, string)[] Saved(params string[] keysAndValues)
        {
            var saved = new List<(string, string, string)>();
            for (int i = 0; i < keysAndValues.Length; i += 2) saved.Add((Shroud, keysAndValues[i], keysAndValues[i + 1]));
            return saved.ToArray();
        }

        // Three shells, 1.5 m at the top, 2 m at the bottom, 1.8 m high.
        private static (string, string, string)[] ThreeShells(string enabled) => Saved(
            "shroudEnabled", enabled, "topWidth", "1.5", "botWidth", "2", "height", "1.8", "thickness", "0.1",
            "segmentIndex", "2", "segments", "3", "textureName", "Striped", "jettisoned", "False", "invisibleShroud", "False");

        private static Transform ShroudOf(GhostPlaybackState state)
            => GhostVisualBuilder.FindTransformRecursive(state.ghost.transform, ProceduralPartShape.ShroudObjectName);

        // A decoupler with a stock engine shroud of its own keeps that one's events, and the mod takes its
        // module off a part without the node. A decoupler another mod shapes (Procedural Parts, Procedural
        // Fairings) is saved with that mod's module, which this fixture does not write; the parity sweep's
        // case cylinder-shroud has one.
        private static bool IsLeftOut(Part prefab)
            => prefab.FindModuleImplementing<ModuleJettison>() != null
                || ProceduralPartShape.KindOfModules(prefab.Modules.Count, i => prefab.Modules[i]?.moduleName)
                    != ProceduralPartKind.DecouplerShroud
                || (prefab.FindAttachNode("top") == null && prefab.FindAttachNode("InnerNode") == null);

        private static Bounds MeshBounds(Transform root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(false);
            Bounds b = renderers.Length > 0 ? renderers[0].bounds : new Bounds();
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            return b;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every decoupler shows the saved shroud in its size and texture, and loses it on the jettison event")]
        public void EveryDecouplerShowsItsShroudAndLosesIt()
            => PartPackGhostTests.OnEveryPart("shrouds", new[] { Shroud }, prefab =>
            {
                if (IsLeftOut(prefab)) return null;
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0, ThreeShells("True"));
                AddEvent(rec, t0 + 100.0, PartEventType.ShroudJettisoned);
                string problem = null;
                WithGhost(rec, state =>
                {
                    Transform root = ShroudOf(state);
                    if (root == null)
                    {
                        problem = "no shroud on the ghost";
                        return;
                    }
                    state.ghost.transform.rotation = Quaternion.identity;
                    MeshRenderer[] shells = root.GetComponentsInChildren<MeshRenderer>(false);
                    Vector3 size = MeshBounds(root).size;
                    if (shells.Length != 3) problem = $"{shells.Length} shells instead of 3";
                    else if (Array.Exists(shells, r => r.sharedMaterials.Length != 3
                        || Array.Exists(r.sharedMaterials, m => m == null || m.mainTexture == null))) problem = "a shell has no texture";
                    else if (Mathf.Abs(size.x - 2f) > 0.06f || Mathf.Abs(size.y - 1.8f) > 0.2f)
                        problem = string.Format(CultureInfo.InvariantCulture, "drawn {0:F2} x {1:F2} m, saved 2 x 1.8", size.x, size.y);
                    int before = PartPackGhostTests.DrawnBelow(state.ghost.transform);
                    Play(rec, state, t0 + 99.0);
                    if (PartPackGhostTests.DrawnBelow(state.ghost.transform) != before) problem = "it changes before the event";
                    Play(rec, state, t0 + 101.0);
                    if (PartPackGhostTests.DrawnBelow(state.ghost.transform) != before - shells.Length)
                        problem = "the shroud stays after it was thrown, or takes the decoupler with it";
                });
                return problem;
            }, Category);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A decoupler with its shroud switched off looks as without the mod")]
        public void NoShroudIsDrawnWhenItIsSwitchedOff()
            => PartPackGhostTests.OnEveryPart("bare", new[] { Shroud }, prefab =>
            {
                string problem = null;
                WithGhost(Fixture(prefab, Planetarium.GetUniversalTime(), ThreeShells("False")), state =>
                {
                    if (ShroudOf(state) != null) problem = "a shroud is drawn";
                });
                return problem;
            }, Category);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The mod's own decoupler is drawn in the diameter the player gave it, its shroud in its own")]
        public void TheSizedDecouplerHasItsDiameter()
            => PartPackGhostTests.OnEveryPart("ring", new[] { Ring }, prefab =>
            {
                float Width(string diameter, string shroud, out float shroudWidth)
                {
                    var saved = new List<(string, string, string)>(ThreeShells(shroud)) { (Ring, "diameter", diameter) };
                    float ring = 0f, shell = 0f;
                    WithGhost(Fixture(prefab, Planetarium.GetUniversalTime(), saved.ToArray()), state =>
                    {
                        state.ghost.transform.rotation = Quaternion.identity;
                        Transform root = ShroudOf(state);
                        if (root != null)
                        {
                            shell = MeshBounds(root).size.x;
                            root.gameObject.SetActive(false);
                        }
                        ring = MeshBounds(state.ghost.transform).size.x;
                    });
                    shroudWidth = shell;
                    return ring;
                }
                float small = Width("1.25", "False", out _), large = Width("3.75", "True", out float around);
                ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                    "DecouplerShroud ring '{0}': small={1:F2} large={2:F2} shroud={3:F2}", prefab.partInfo.name, small, large, around));
                if (small <= 0f || Mathf.Abs(large / small - 3f) > 0.05f) return "three times the diameter is not drawn three times as wide";
                return Mathf.Abs(around - 2f) > 0.06f ? "its shroud has the wrong width" : null;
            }, Category);
    }
}
