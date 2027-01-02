using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ghost's dresser (R5-02) must be asked for every renderer the build copies from a model,
    /// in whichever step the copy is made. Unity types cannot run here, so the sites are read
    /// from the compiled IL; the effect is the in-game cell DresserMaterialReachesEvaBodyRenderer.
    /// </summary>
    public class GhostBuildDresserSourceGateTests
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        /// <summary>Methods that add a renderer for something the build makes itself, no model copy.</summary>
        private static readonly HashSet<string> GeneratedMeshes = new HashSet<string>
        {
            "GhostVisualBuilder::BuildFairingVisual",  // the generated cone
            "SpaceObjectGhostVisual::Attach",          // the generated rock
            "GhostVisualBuilder::DrawSupercavityLayer", // the gas bubble of a supercavitator, generated
            "GhostDecal::Cover",                       // a decal's own material over a dressed hull
            "ProceduralPartCopy::AttachShroud",        // on the hidden part copy; AddPartVisuals copies and dresses it
            "GhostPaintCopy::Mirror",                  // a hidden part copy for a paint mod; GhostPaintStore puts its paint on the dressed ghost
        };

        /// <summary>Methods that copy what a kerbal holds, from a prefab of its own. A dresser is asked for the renderers of a
        /// part and changes a kerbal's suit alone (<c>RaceLookDresser</c>): a golf club has no color of a player.</summary>
        private static readonly HashSet<string> HeldProps = new HashSet<string>
        {
            "GhostKerbalProps::CopyMeshes",
            "GhostKerbalFlag::Build",
        };

        private static bool AddsModelRenderer(MethodBase m)
            => m.DeclaringType == typeof(GameObject) && m.Name == nameof(GameObject.AddComponent)
                && m.IsGenericMethod
                && (m.GetGenericArguments()[0] == typeof(MeshRenderer)
                    || m.GetGenericArguments()[0] == typeof(SkinnedMeshRenderer));

        private static bool IsApply(MethodBase m)
            => m.DeclaringType == typeof(GhostPartDressing) && m.Name == nameof(GhostPartDressing.Apply);

        private static bool SetsMaterials(MethodBase m)
            => m.DeclaringType == typeof(Renderer) && m.Name == "set_sharedMaterials";

        // Fails if: a copy site takes the model's materials and does not ask the dresser right after.
        [Fact]
        public void EveryCopiedRenderer_IsDressedRightAfterItTakesTheSharedMaterials()
        {
            var sites = new List<string>();
            var bad = new List<string>();
            foreach (Type t in ProductionTypes())
            {
                foreach (MethodInfo m in t.GetMethods(All))
                {
                    List<MethodBase> calls = IlFieldWriteWalk.NamedMethods(m).ToList();
                    string name = t.Name + "::" + m.Name;
                    for (int add = calls.FindIndex(AddsModelRenderer); add >= 0;
                        add = calls.FindIndex(add + 1, AddsModelRenderer))
                    {
                        if (GeneratedMeshes.Contains(name) || HeldProps.Contains(name)) continue;
                        sites.Add(name);
                        int set = calls.FindIndex(add, SetsMaterials);
                        if (set < 0 || set + 1 >= calls.Count || !IsApply(calls[set + 1])) bad.Add(name);
                    }
                }
            }
            Assert.True(bad.Count == 0, "copies a renderer and never asks the dresser: " + string.Join(", ", bad));
            Assert.Equal(new[]
            {
                "GhostVisualBuilder::AddPartVisuals",
                "GhostVisualBuilder::CloneShownRenderers",
                "GhostVisualBuilder::CloneSkinnedMeshRenderers",
                "GhostVisualBuilder::MirrorRealChuteLibraryRenderers",
                "GhostVisualBuilder::TryBuildParachuteInfo",
            }, sites.OrderBy(s => s, StringComparer.Ordinal));
        }

        // Fails if: the variant, flag, heat or colour stage runs before the copies are dressed, so
        // it would work on the model's look and the dresser's material would replace its result.
        [Fact]
        public void LaterMaterialStages_RunAfterTheDresser()
        {
            List<MethodBase> calls = ILCallSet.CalledMethods(ILCallSet.Method(typeof(GhostVisualBuilder), "AddPartVisuals"));
            int skinned = calls.FindIndex(m => m.Name == "CloneSkinnedMeshRenderers");
            Assert.True(calls.FindIndex(IsApply) >= 0 && calls.FindIndex(IsApply) < skinned);
            foreach (string stage in new[]
                {
                    "ApplyVariantTextureRules", "ApplyFlagDecals", "BuildFairingVisual", "ApplyB9MaterialRules",
                    "TryBuildModPartGlow", "AppendModPartLight", "AppendModPartLamps", "ApplyResourceLamps", "BuildModPartClips",
                })
                Assert.True(calls.FindIndex(m => m.Name == stage) > skinned, stage);
        }

        // Fails if: the build frees, registers or stores what a dresser returned. A material of its
        // own that a dresser shares between ghosts would then die with the first of them.
        [Fact]
        public void Apply_OnlyAssignsWhatTheDresserReturned()
        {
            Assert.Equal(new[]
                {
                    "Renderer.get_sharedMaterials", "IGhostPartDresser.DressMaterials", "Renderer.set_sharedMaterials",
                },
                ILCallSet.CalledMethods(ILCallSet.Method(typeof(GhostPartDressing), nameof(GhostPartDressing.Apply)))
                    .Select(m => m.DeclaringType.Name + "." + m.Name));
        }

        // Fails if: a part built outside the main loop (a lent shroud, a held part) skips the dresser. The donor of a repaint
        // is asked for a part's own paint and thrown away: a dresser changes a kerbal's suit, and no kerbal is repainted.
        [Fact]
        public void EveryPartBuild_PassesTheDressing()
        {
            string[] calls = GhostSource().SelectMany(s => Regex.Matches(s, @"(?<!static bool )AddPartVisuals\([^;]*;")
                .Cast<Match>()).Select(m => m.Value).ToArray();
            Assert.Equal(4, calls.Length);
            Assert.Single(calls, c => c.Contains("ap.partPrefab, persistentId, partName, null, out _"));
            Assert.Equal(3, calls.Count(c => Regex.IsMatch(c, @"[ .]dressing, out meshCount")));
        }

        // Fails if: a fairing ring built from a dressed material enters the session cache that every
        // undressed ghost of the same part and variant reads.
        [Fact]
        public void DressedFairingRing_StaysOutOfTheSharedCache()
        {
            string[] writes = GhostSource().SelectMany(s => Regex.Matches(s, @"[^\n]*fairingBaseMaterialCache\[[^\n]*")
                .Cast<Match>()).Select(m => m.Value.Trim()).ToArray();
            Assert.Equal(new[] { "if (shared) fairingBaseMaterialCache[key] = mat;" }, writes);
        }

        // Fails if: a build with no dresser carries a dressing, and with it the cost of one.
        [Fact]
        public void NoDresser_MeansNoDressing()
        {
            Assert.Null(GhostPartDressing.Attach(null, null));
            Assert.Null(GhostPartDressing.Attach(new GhostBuildOptions(null), null));
        }

        /// <summary>The in-game tests and the part parity drivers copy renderers for their own rigs.</summary>
        private static IEnumerable<Type> ProductionTypes()
        {
            Type[] types;
            try { types = typeof(GhostVisualBuilder).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
            return types.Where(t => t.Namespace != "Parsek.InGameTests" && t.Namespace != "Parsek.TestCommands"
                && (t.DeclaringType ?? t).Name.StartsWith("PartParity", StringComparison.Ordinal) == false);
        }

        private static IEnumerable<string> GhostSource()
            => Directory.GetFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost"), "GhostVisualBuilder*.cs")
                .Select(SourceTextCache.ReadAllText);
    }
}
