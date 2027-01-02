using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Unity does not free a material, mesh or texture with the GameObject that draws it, so one
    /// made for a ghost leaks unless somebody destroys it. <see cref="GhostAssetOwner"/> is that
    /// somebody. This gate reads the compiled IL of Parsek.dll and lists every method that makes
    /// such an asset itself instead of through the owner; a new one reds here.
    /// </summary>
    public class GhostAssetOwnershipGateTests
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        /// <summary>
        /// Every production method that makes an asset outside the owner, with how often and why it
        /// may. To add a ghost's copy site, call GhostAssetOwner (CopyMaterial, NewMaterial,
        /// InstanceMaterial, Copy, Own) instead of adding a row; a row is for a session-wide asset
        /// made once, or a maker whose caller registers the result.
        /// </summary>
        private static readonly Dictionary<string, string> AllowedMakers = new Dictionary<string, string>
        {
            { "Parsek.CableMesh::.ctor new Mesh x1", "destroyed by CableMesh.Destroy when the cable ends or the scene is left" },
            { "Parsek.GhostAeroFxRenderer::AcquireDepthMap new RenderTexture x1", "the sheath's pooled depth maps, one set per session" },
            { "Parsek.GhostAeroFxRenderer::BuildGlowTexture new Texture2D x1", "the sheath's one glow sprite" },
            { "Parsek.GhostAeroFxRenderer::CreateFireflyParticles new Material x1", "destroyed by DestroyFireflyGhost, after the ghost's last smoke" },
            { "Parsek.GhostAeroFxRenderer::DrawFirefly new Material x1", "destroyed by DestroyFireflyGhost" },
            { "Parsek.GhostAeroFxRenderer::DrawFirefly new RenderTexture x1", "destroyed by DestroyFireflyGhost" },
            { "Parsek.GhostAeroFxRenderer::EnsureGlowAssets new Material x1", "the sheath's one glow material" },
            { "Parsek.GhostAeroFxRenderer::EnsureGlowAssets new Mesh x1", "the sheath's one glow quad" },
            { "Parsek.GhostAeroFxRenderer::ReadBack new Texture2D x1", "a diagnostic read-back, destroyed by the same method" },
            { "Parsek.GhostAeroFxRenderer::SanityMaterial new Material x1", "one diagnostic material" },
            { "Parsek.GhostPaintCopy::WearVariantMaterials new Material x1", "kept per look by GhostPaintStore; past its limit the ghost owns it" },
            { "Parsek.GhostVisualBuilder::BuildFairingBaseMaterial new Material x1", "fairingBaseMaterialCache, shared per part and variant; ApplyFairingVariantToBase registers a dressed ghost's own" },
            { "Parsek.GhostVisualBuilder::CreateExplosionPuffTexture new Texture2D x1", "cachedExplosionPuffTexture, one per session" },
            { "Parsek.GhostVisualBuilder::CreateSoftCircleTexture new Texture2D x1", "registered by its dust and jetpack callers; the explosion caches one" },
            { "Parsek.GhostVisualBuilder::GenerateFairingConeMesh new Mesh x1", "registered by BuildFairingVisual" },
            { "Parsek.GhostVisualBuilder::GetFairingPanelMaterial new Material x1", "fairingPanelMaterialCache, shared per part and variant" },
            { "Parsek.GhostVisualBuilder::MakeSupercavityShell new Mesh x1", "owned in the same line" },
            { "Parsek.KasLinkVisual::TubeMaterial new Material x1", "destroyed by KasLinkVisual.Destroy with the link" },
            { "Parsek.KspTethersLook::Plain new Material x2", "one plain look for all cables, destroyed by KspTethersLook.Destroy" },
            { "Parsek.GhostVisualBuilder::GetPaintedPanelMaterial new Material x1", "fairingPanelMaterialCache, shared per look" },
            { "Parsek.GhostPaintStore::SharedCopy new Material x1", "GhostPaintStore.copies, shared per material and look" },
            { "Parsek.TechnicolorPaint::NewPanelMaterial new Material x1", "fairingPanelMaterialCache, shared per look" },
            { "Parsek.MapMarkerRenderer::EnsureResources new Texture2D x1", "not a ghost's: one map icon" },
            { "Parsek.ParsekUI::CreateRuleLineStyle new Texture2D x1", "not a ghost's: a window style" },
            { "Parsek.ParsekUI::MakeOpaqueCopy new Texture2D x1", "not a ghost's: a window style" },
            { "Parsek.RaceSuitPictures::SetUp new RenderTexture x2", "not a ghost's: the setup window's pictures, freed with the scene" },
            { "Parsek.RivalFilterButtons::Square new Texture2D x1", "not a ghost's: two squares per filter button, destroyed by RivalFilterButtons.Drop" },
            { "Parsek.SpaceObjectGhostVisual::CaptureVisual Instantiate<Mesh> x1", "the generated rock, cached per seed" },
        };

        private static bool IsAssetType(Type t)
            => t != null && (typeof(Material).IsAssignableFrom(t) || typeof(Mesh).IsAssignableFrom(t)
                || typeof(Texture).IsAssignableFrom(t));

        /// <summary>What a named method makes, or null when it makes no asset.</summary>
        private static string MadeBy(MethodBase target)
        {
            if (target == null) return null;
            if (target.IsConstructor)
                return IsAssetType(target.DeclaringType) ? "new " + target.DeclaringType.Name : null;
            if (target.DeclaringType == typeof(Renderer)
                && (target.Name == "get_material" || target.Name == "get_materials"))
                return "Renderer." + target.Name.Substring(4);
            if (target.DeclaringType == typeof(Renderer) && target.Name == "GetMaterials")
                return "Renderer.GetMaterials"; // the list form of .materials, same copies
            if (target.DeclaringType == typeof(MeshFilter) && target.Name == "get_mesh")
                return "MeshFilter.mesh";
            if (target.DeclaringType == typeof(SkinnedMeshRenderer) && target.Name == "BakeMesh")
                return null; // fills a mesh the caller made
            if (target.DeclaringType == typeof(UnityEngine.Object) && target.Name == "Instantiate"
                && target.IsGenericMethod && target.GetGenericArguments().Any(IsAssetType))
                return "Instantiate<" + target.GetGenericArguments()[0].Name + ">";
            // The plain overload hides what it copies, so it is listed whatever that is.
            if (target.DeclaringType == typeof(UnityEngine.Object) && target.Name == "Instantiate"
                && !target.IsGenericMethod)
                return "Instantiate(Object)";
            return null;
        }

        /// <summary>Production only: the in-game tests and the test command drivers free their own.</summary>
        private static bool IsProduction(Type t)
        {
            while (t.DeclaringType != null) t = t.DeclaringType;
            string ns = t.Namespace ?? "";
            return ns != "Parsek.InGameTests" && ns != "Parsek.TestCommands"
                && !t.Name.StartsWith("PartParity", StringComparison.Ordinal);
        }

        private static List<string> Makers(out int methodsScanned)
        {
            var makers = new SortedDictionary<string, int>(StringComparer.Ordinal);
            methodsScanned = 0;
            Type[] types;
            try { types = typeof(GhostAssetOwner).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
            foreach (Type t in types)
            {
                if (t == typeof(GhostAssetOwner) || !IsProduction(t)) continue;
                foreach (MethodBase m in t.GetMethods(All).Cast<MethodBase>().Concat(t.GetConstructors(All)))
                {
                    methodsScanned++;
                    foreach (MethodBase target in IlFieldWriteWalk.NamedMethods(m))
                    {
                        string made = MadeBy(target);
                        if (made == null) continue;
                        string key = t.FullName + "::" + m.Name + " " + made;
                        makers.TryGetValue(key, out int n);
                        makers[key] = n + 1;
                    }
                }
            }
            return makers.Select(kv => kv.Key + " x" + kv.Value).ToList();
        }

        [Fact]
        public void EveryGhostAssetIsMadeThroughTheOwner()
        {
            List<string> makers = Makers(out int scanned);
            Assert.True(scanned > 10000, "scanned " + scanned + " methods");
            List<string> added = makers.Where(m => !AllowedMakers.ContainsKey(m)).ToList();
            Assert.True(added.Count == 0,
                "made outside GhostAssetOwner (register it there, or it leaks with every ghost):\n"
                + string.Join("\n", added.ToArray()));
            List<string> gone = AllowedMakers.Keys.Where(k => !makers.Contains(k)).ToList();
            Assert.True(gone.Count == 0, "no longer made, drop the row:\n" + string.Join("\n", gone.ToArray()));
        }

        // Never run, only read: one copying form each.
        private static void CopiesThroughGetMaterials(Renderer r, List<Material> into) => r.GetMaterials(into);
        private static UnityEngine.Object CopiesThroughPlainInstantiate(Material m)
            => UnityEngine.Object.Instantiate((UnityEngine.Object)m);

        // Fails if: the gate does not know one of the copying forms that name no asset type.
        [Theory]
        [InlineData(nameof(CopiesThroughGetMaterials), "Renderer.GetMaterials")]
        [InlineData(nameof(CopiesThroughPlainInstantiate), "Instantiate(Object)")]
        public void CopyingFormsWithoutAnAssetType_AreSeen(string probe, string made)
        {
            MethodBase m = ILCallSet.Method(typeof(GhostAssetOwnershipGateTests), probe);
            Assert.Equal(new[] { made }, IlFieldWriteWalk.NamedMethods(m).Select(MadeBy).Where(x => x != null));
        }

        // Fails if: a fairing shell's meshes are made and not registered. The generated cone is drawn
        // only where the stock panel builder declines (outside FLIGHT), which no in-game cell covers.
        [Theory]
        [InlineData("BuildFairingVisual", "GenerateFairingConeMesh")]
        [InlineData("TryBuildStockFairingPanels", "BuildMesh")]
        public void FairingShellMeshes_AreRegisteredWhereTheyAreMade(string builder, string maker)
        {
            List<MethodBase> calls = ILCallSet.CalledMethods(ILCallSet.Method(typeof(GhostVisualBuilder), builder));
            int made = calls.FindIndex(m => m.Name == maker);
            int owned = made < 0 ? -1 : calls.FindIndex(made, m => m.DeclaringType == typeof(GhostAssetOwner)
                && m.Name == nameof(GhostAssetOwner.Own) && m.GetGenericArguments()[0] == typeof(Mesh));
            Assert.True(made >= 0 && owned > made, $"made={made} owned={owned}");
        }

        private static int IndexOfCall(List<MethodBase> calls, Type declaring, string name, int from = 0)
            => calls.FindIndex(from, m => m.Name == name && m.DeclaringType == declaring);

        // Fails if: the ghost root is hidden before it gets its owner. Unity never wakes a component
        // added to an inactive object, so OnDestroy would not run for a ghost that is never shown.
        [Fact]
        public void GhostRoot_GetsItsOwnerBeforeItIsHidden()
        {
            List<MethodBase> calls = ILCallSet.CalledMethods(
                ILCallSet.Method(typeof(GhostVisualBuilder), "TryBeginTimelineGhostBuild"));
            int attach = IndexOfCall(calls, typeof(GhostAssetOwner), nameof(GhostAssetOwner.Attach));
            int hide = IndexOfCall(calls, typeof(GameObject), nameof(GameObject.SetActive));
            Assert.True(attach >= 0 && hide > attach, $"attach={attach} hide={hide}");
        }

        // Fails if: a lingering trail is detached without its material, or the move runs before the
        // detach (the trail would still hang on the ghost and hand the material to the wrong object).
        [Fact]
        public void LingeringTrail_TakesItsMaterialAfterItLeavesTheGhost()
        {
            List<MethodBase> calls = ILCallSet.CalledMethods(
                ILCallSet.Method(typeof(GhostPlaybackLogic), nameof(GhostPlaybackLogic.DetachAndLingerParticleSystems)));
            int find = IndexOfCall(calls, typeof(GhostAssetOwner), nameof(GhostAssetOwner.FindFor));
            int detach = IndexOfCall(calls, typeof(Transform), nameof(Transform.SetParent));
            int move = IndexOfCall(calls, typeof(GhostAssetOwner), nameof(GhostAssetOwner.MoveMaterialsDrawnUnder));
            Assert.True(find >= 0 && detach > find && move > detach, $"find={find} detach={detach} move={move}");
        }

        [Fact]
        public void AssetSet_HoldsAnAssetOnceAndFreesItOnce()
        {
            var set = new OwnedAssetSet<string>();
            Assert.True(set.Add("a"));
            Assert.False(set.Add("a"));
            Assert.True(set.Add("b"));
            Assert.False(set.Add(null));
            Assert.Equal(2, set.Count);

            var freed = new List<string>();
            Assert.Equal(2, set.ReleaseAll(freed.Add));
            Assert.Equal(new[] { "a", "b" }, freed.OrderBy(x => x));
            Assert.Equal(0, set.ReleaseAll(freed.Add));
            Assert.Equal(2, freed.Count);
        }

        [Fact]
        public void AssetSet_MovedAssetIsFreedByTheNewOwnerOnly()
        {
            var ghost = new OwnedAssetSet<string>();
            var trail = new OwnedAssetSet<string>();
            ghost.Add("smoke");
            ghost.Add("lens");
            Assert.True(ghost.MoveTo("smoke", trail));
            Assert.False(ghost.MoveTo("smoke", trail));

            var freed = new List<string>();
            ghost.ReleaseAll(freed.Add);
            Assert.Equal(new[] { "lens" }, freed);
            trail.ReleaseAll(freed.Add);
            Assert.Equal(new[] { "lens", "smoke" }, freed);
        }

        // Fails if: a shared (prefab) material the ghost never registered can be moved and freed.
        [Fact]
        public void AssetSet_NeverTakesWhatItDoesNotHold()
        {
            var ghost = new OwnedAssetSet<string>();
            var trail = new OwnedAssetSet<string>();
            ghost.Add("smoke");
            Assert.False(ghost.Contains("prefab"));
            Assert.False(ghost.MoveTo("prefab", trail));
            Assert.False(ghost.MoveTo("smoke", ghost));
            Assert.False(ghost.MoveTo("smoke", null));
            Assert.False(ghost.Contains(null));
            Assert.Equal(1, ghost.Count);
            Assert.Equal(0, trail.Count);
        }
    }
}
