using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Ghosts keep their paint when a mod unloads the textures of parts that are on no ship
    /// (todo KOE-STRIPS-GHOST-PART-TEXTURES). Kerbal OverEngineering is not installed for this: a stand-in
    /// does to each part what the mod does, empties the texture slots on the prefab's materials and in the
    /// game database and fills them again only when the database is asked for the texture by name.
    /// </summary>
    public class EmptiedPartTexturesInGameTests
    {
        private const string Category = "EmptiedPartTextures";
        private const int PartsPerFrame = 10;

        private sealed class Unloaded : IDisposable
        {
            private static Unloaded current;
            private readonly Harmony harmony = new Harmony("parsek.test.emptied-part-textures");
            private readonly List<(EmptiedPartTextures.Slot slot, Texture texture)> slots =
                new List<(EmptiedPartTextures.Slot, Texture)>();
            private readonly Dictionary<string, (GameDatabase.TextureInfo info, Texture2D texture)> infos =
                new Dictionary<string, (GameDatabase.TextureInfo, Texture2D)>();

            internal Unloaded()
            {
                current = this;
                harmony.Patch(AccessTools.Method(typeof(GameDatabase), "GetTextureInfo", new[] { typeof(string) }),
                    prefix: new HarmonyMethod(typeof(Unloaded), nameof(BeforeByName)));
                harmony.Patch(AccessTools.Method(typeof(GameDatabase), "GetTexture", new[] { typeof(string), typeof(bool) }),
                    prefix: new HarmonyMethod(typeof(Unloaded), nameof(BeforeByName)));
            }

            private static void BeforeByName(string __0)
            {
                if (current != null && __0 != null) current.Restore(__0);
            }

            internal void Empty(EmptiedPartTextures.Slot[] part, Dictionary<string, GameDatabase.TextureInfo> database)
            {
                foreach (EmptiedPartTextures.Slot slot in part)
                {
                    slots.Add((slot, slot.material.GetTexture(slot.property)));
                    slot.material.SetTexture(slot.property, null);
                    if (infos.ContainsKey(slot.url)) continue;
                    GameDatabase.TextureInfo info = database[slot.url];
                    infos[slot.url] = (info, info.texture);
                    info.texture = null;
                }
            }

            private void Restore(string url)
            {
                if (!infos.TryGetValue(url, out var entry)) return;
                infos.Remove(url);
                entry.info.texture = entry.texture;
                for (int i = slots.Count - 1; i >= 0; i--)
                {
                    if (slots[i].slot.url != url) continue;
                    slots[i].slot.material.SetTexture(slots[i].slot.property, slots[i].texture);
                    slots.RemoveAt(i);
                }
            }

            internal void RestoreAll()
            {
                foreach (string url in new List<string>(infos.Keys)) Restore(url);
            }

            public void Dispose()
            {
                RestoreAll();
                current = null;
                harmony.UnpatchAll(harmony.Id);
            }
        }

        /// <summary>The part's own textures its ghost draws, slot by slot; null when it has no ghost.</summary>
        private static List<Texture> Paint(Part prefab, HashSet<Texture> own)
        {
            Recording rec = ModPartModuleGhostTests.Fixture(prefab, Planetarium.GetUniversalTime());
            GhostBuildResult build = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(rec, "ParsekTest_Emptied");
            if (build?.root == null) return null;
            try
            {
                var paint = new List<Texture>();
                var properties = new List<int>();
                foreach (Renderer renderer in build.root.GetComponentsInChildren<Renderer>(true))
                    foreach (Material material in renderer.sharedMaterials)
                    {
                        if (material == null) continue;
                        material.GetTexturePropertyNameIDs(properties);
                        foreach (int property in properties)
                        {
                            Texture texture = material.GetTexture(property);
                            paint.Add(texture != null && own.Contains(texture) ? texture : null);
                        }
                    }
                return paint;
            }
            finally
            {
                UnityEngine.Object.Destroy(build.root);
            }
        }

        private static int Missing(List<Texture> whole, List<Texture> seen)
        {
            if (seen == null || seen.Count != whole.Count) return whole.Count;
            int missing = 0;
            for (int i = 0; i < whole.Count; i++)
                if (!ReferenceEquals(whole[i], seen[i])) missing++;
            return missing;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The ghost of every part keeps its paint when the part's textures were unloaded before")]
        public IEnumerator EveryPartKeepsItsPaint()
        {
            if (EmptiedPartTextures.IsUnloaderLoaded())
                InGameAssert.Skip("a mod that unloads part textures is loaded; this test brings a stand-in for it");

            var database = new Dictionary<string, GameDatabase.TextureInfo>();
            foreach (GameDatabase.TextureInfo info in GameDatabase.Instance.databaseTexture)
                if (info?.texture != null) database[info.name] = info;

            EmptiedPartTextures.Read();
            var parts = new List<(Part prefab, EmptiedPartTextures.Slot[] slots, HashSet<Texture> own, List<Texture> whole)>();
            var wrong = new List<string>();
            int bare = 0, built = 0;
            using (var unloaded = new Unloaded())
            {
                try
                {
                    foreach (AvailablePart ap in PartLoader.LoadedPartsList.ToArray())
                    {
                        Part prefab = ap?.partPrefab;
                        if (prefab == null || ap.partConfig == null || !GhostVisualBuilder.IsSetUp(prefab)) continue;
                        EmptiedPartTextures.Slot[] slots = EmptiedPartTextures.SlotsOf(prefab);
                        if (slots == null) continue;
                        var own = new HashSet<Texture>();
                        foreach (EmptiedPartTextures.Slot slot in slots) own.Add(slot.material.GetTexture(slot.property));
                        List<Texture> whole = Paint(prefab, own);
                        if (whole == null || !whole.Exists(t => t != null)) continue;
                        parts.Add((prefab, slots, own, whole));

                        unloaded.Empty(slots, database);
                        int missing = Missing(whole, Paint(prefab, own));
                        unloaded.RestoreAll();
                        if (missing > 0) wrong.Add($"{ap.name}: {missing} of {whole.Count} slots");
                        if (++built % PartsPerFrame == 0) yield return null;
                    }

                    // The same without Parsek's request: the stand-in has to take the paint away.
                    EmptiedPartTextures.Forget();
                    foreach (var part in parts)
                    {
                        unloaded.Empty(part.slots, database);
                        if (Missing(part.whole, Paint(part.prefab, part.own)) > 0) bare++;
                        unloaded.RestoreAll();
                        if (++built % PartsPerFrame == 0) yield return null;
                    }
                }
                finally
                {
                    EmptiedPartTextures.Forget();
                }
            }

            foreach (string line in wrong) ParsekLog.Info("TestRunner", "EmptiedPartTextures wrong: " + line);
            ParsekLog.Info("TestRunner",
                $"EmptiedPartTextures: parts={parts.Count} withoutPaint={wrong.Count} withoutPaintUnasked={bare}");
            InGameAssert.IsTrue(parts.Count > 0, "no part with a texture of its own");
            InGameAssert.IsTrue(bare > parts.Count / 2,
                $"the stand-in took the paint from {bare} of {parts.Count} ghosts only, so the test shows nothing");
            InGameAssert.IsTrue(wrong.Count == 0,
                $"{wrong.Count} of {parts.Count} ghosts lost paint, first {(wrong.Count > 0 ? wrong[0] : "")}");
        }
    }
}
