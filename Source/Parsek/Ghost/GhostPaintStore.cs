using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// What one mod's saved skin and paint make of a part. A reader names the look and paints it; the
    /// <see cref="GhostPaintStore"/> keeps and shares the materials and knows no mod.
    /// </summary>
    internal interface IGhostPaintReader
    {
        /// <summary>Everything the painted materials hang on besides the part's own prefab: two parts of
        /// one kind with the same key look the same.</summary>
        string LookKey { get; }

        /// <summary>Puts the look on a throwaway copy, once per look. May throw: the ghost then keeps
        /// the part's default look.</summary>
        void Paint(GhostPaintCopy copy);
    }

    /// <summary>
    /// A throwaway stand-in for a part: its transforms with their names and on/off states, and for each
    /// renderer an empty one with the same materials. No mesh and none of the part's scripts, so nothing
    /// wakes up, and a mod that swaps materials by mesh name finds what it looks for. The copy is active
    /// (a prefab is not): some mods skip renderers that are off.
    /// </summary>
    internal sealed class GhostPaintCopy
    {
        private readonly List<Renderer> sources = new List<Renderer>();
        private readonly List<Renderer> copies = new List<Renderer>();

        /// <summary>The part's own transform; its models are below.</summary>
        internal Transform Root { get; private set; }

        /// <summary>The renderers whose first material the game no longer reaches through the stock variant
        /// module (<see cref="MarkReplaced"/>).</summary>
        internal readonly HashSet<Renderer> Replaced = new HashSet<Renderer>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static GhostPaintCopy Of(Part prefab)
        {
            var copy = new GhostPaintCopy();
            copy.Root = copy.Mirror(prefab.transform, null);
            copy.Root.gameObject.SetActive(true);
            return copy;
        }

        private Transform Mirror(Transform source, Transform parent)
        {
            var go = new GameObject(source.name);
            go.transform.SetParent(parent, false);
            Renderer renderer = source.GetComponent<Renderer>();
            if (renderer != null)
            {
                MeshRenderer empty = go.AddComponent<MeshRenderer>();
                empty.sharedMaterials = renderer.sharedMaterials;
                sources.Add(renderer);
                copies.Add(empty);
            }
            for (int i = 0; i < source.childCount; i++) Mirror(source.GetChild(i), go.transform);
            go.SetActive(source.gameObject.activeSelf);
            return go.transform;
        }

        /// <summary>What each renderer draws now, for <see cref="MarkReplaced"/>.</summary>
        internal Material[] FirstMaterials()
        {
            var first = new Material[copies.Count];
            for (int i = 0; i < first.Length; i++) first[i] = copies[i].sharedMaterial;
            return first;
        }

        /// <summary>
        /// Notes that every material changed since <paramref name="before"/> is a new one, not the old one
        /// with new values. Stock's
        /// variant module takes hold of a part's materials when it wakes up (decompiled
        /// <c>ModulePartVariants.OnAwake</c>), before a mod replaces them, so a variant's TEXTURE rules
        /// no longer show on such a mesh.
        /// </summary>
        internal void MarkReplaced(Material[] before)
        {
            for (int i = 0; i < sources.Count; i++)
                if (!ReferenceEquals(copies[i].sharedMaterial, before[i])) Replaced.Add(sources[i]);
        }

        /// <summary>
        /// Stock puts the materials a part variant holds back on the part's own ones (decompiled
        /// <c>ModulePartVariants.OnStart</c> to <c>ApplyVariant</c>: shader and values, by name). A paint mod may
        /// have painted the PREFAB and then not paint the part, so its shader must not stay on the ghost. The
        /// variant's TEXTURE rules still reach such a mesh and come later. Only another shader counts: a material
        /// that is the variant's already gets no copy.
        /// </summary>
        internal void WearVariantMaterials(List<Material> variantMaterials)
        {
            if (variantMaterials == null) return;
            List<string> names = variantMaterials.ConvertAll(m => m != null ? m.name : null);
            for (int i = 0; i < copies.Count; i++)
            {
                Material now = copies[i].sharedMaterial;
                if (now == null || Replaced.Contains(sources[i])) continue;
                int held = VariantMaterialFor(now.name, names);
                if (held < 0 || ReferenceEquals(variantMaterials[held].shader, now.shader)) continue;
                Material[] all = copies[i].sharedMaterials;
                all[0] = new Material(variantMaterials[held]) { name = now.name };
                copies[i].sharedMaterials = all;
            }
        }

        /// <summary>Pure: which of a variant's materials a part material ends up with, -1 for none. Stock writes
        /// every one whose name the part material's starts with, in order, so the last wins; it never takes hold
        /// of flags and the automatic truss.</summary>
        internal static int VariantMaterialFor(string materialName, IList<string> variantNames)
        {
            string lower = materialName.ToLowerInvariant();
            if (lower.Contains("flag") || lower.Contains("auto truss")) return -1;
            for (int i = variantNames.Count - 1; i >= 0; i--)
                if (variantNames[i] != null && materialName.StartsWith(variantNames[i], StringComparison.Ordinal)) return i;
            return -1;
        }

        /// <summary>The materials of every renderer the paint changed, by the prefab's renderer.
        /// <paramref name="made"/> receives the new ones among them.</summary>
        internal Dictionary<Renderer, Material[]> Changed(HashSet<Material> made)
        {
            var changed = new Dictionary<Renderer, Material[]>();
            for (int i = 0; i < sources.Count; i++)
            {
                Material[] now = copies[i].sharedMaterials, before = sources[i].sharedMaterials;
                bool differs = now.Length != before.Length;
                foreach (Material material in now)
                {
                    if (material == null || Array.IndexOf(before, material) >= 0) continue;
                    made.Add(material);
                    differs = true;
                }
                if (differs) changed[sources[i]] = now;
            }
            return changed;
        }

        internal void Discard()
        {
            if (Root == null) return;
            Root.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(Root.gameObject);
        }
    }

    /// <summary>
    /// The materials of painted parts, one set per distinct look, shared by every ghost with that look:
    /// a look costs one build, and a painted ghost no work per frame. The painting mod makes the materials,
    /// so no ghost owns them and none is destroyed while the game runs. Past <see cref="MaxLooks"/> a look
    /// is no longer kept: its ghost owns the materials and frees them with itself.
    ///
    /// <para>Only materials that hang on nothing but the look come in here. One that the B9PartSwitch or
    /// variant rules made for a single ghost must stay out, and those rules copy a shared material before
    /// they change it (<see cref="GhostAssetOwner.CopyMaterial"/>).</para>
    /// </summary>
    internal static class GhostPaintStore
    {
        private const string Tag = "GhostVisual";
        internal const int MaxLooks = 500;
        internal const int MaxCopies = 2000;

        private sealed class PaintLook
        {
            internal Dictionary<Renderer, Material[]> Materials;
            internal HashSet<Renderer> Replaced;
            // Never holds one of the part's own materials, which nobody here may destroy.
            internal readonly HashSet<Material> Made = new HashSet<Material>();
        }

        // A null value is a look that could not be painted: its ghosts take the default look without another try.
        private static readonly Dictionary<string, PaintLook> looks = new Dictionary<string, PaintLook>(StringComparer.Ordinal);

        /// <summary>
        /// Paints a ghost part: every cloned renderer the look changes gets the look's materials. False when
        /// the look could not be made or reaches no mesh of this ghost; a look that changes no mesh of the part at all
        /// (the skin of a shroud the part does not carry) is worn. <paramref name="replaced"/> receives the ghost's
        /// renderers a stock variant no longer re-skins (<see cref="GhostPaintCopy.MarkReplaced"/>).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Apply(Part prefab, IGhostPaintReader reader, Dictionary<Transform, Transform> cloneMap,
            Transform ghostPart, string partName, uint persistentId, HashSet<Renderer> replaced)
        {
            string key = StoreKey(partName, prefab.GetInstanceID(), reader.LookKey);
            bool kept = true;
            if (!looks.TryGetValue(key, out PaintLook look) || HasLostMaterial(look))
            {
                look = TryPaint(prefab, reader, partName, persistentId);
                kept = looks.Count < MaxLooks || looks.ContainsKey(key);
                if (kept) looks[key] = look;
            }
            if (look == null) return false;

            if (!kept)
                foreach (Material material in look.Made) GhostAssetOwner.Own(material, ghostPart);
            int painted = 0;
            foreach (KeyValuePair<Renderer, Material[]> change in look.Materials)
            {
                if (change.Key == null || !cloneMap.TryGetValue(change.Key.transform, out Transform clone)
                    || clone == null) continue;
                Renderer ghost = clone.GetComponent<Renderer>();
                if (ghost == null) continue;
                ghost.sharedMaterials = change.Value;
                if (look.Replaced.Contains(change.Key)) replaced.Add(ghost);
                painted++;
            }
            ParsekLog.VerboseRateLimited(Tag, "paint-applied-" + partName,
                $"  Part '{partName}' pid={persistentId.ToString(CultureInfo.InvariantCulture)}: paint on " +
                $"{painted.ToString(CultureInfo.InvariantCulture)} of " +
                $"{look.Materials.Count.ToString(CultureInfo.InvariantCulture)} painted mesh(es) " +
                $"({reader.LookKey})", 60.0);
            return painted > 0 || look.Materials.Count == 0;
        }

        // One material in one look (SharedCopy).
        private static readonly Dictionary<(int source, string look), Material> copies
            = new Dictionary<(int source, string look), Material>();

        internal static int CopyCount => copies.Count;

        /// <summary>
        /// A copy of a material nobody owns with a look written on it, one per material and look, for a paint
        /// that only sets values (<see cref="TechnicolorPaint"/>). A material of <paramref name="user"/>'s own
        /// ghost must not come in here: its copy would outlive it, once per ghost. Past
        /// <see cref="MaxCopies"/> the copy belongs to the ghost.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Material SharedCopy(Material source, string look, Component user, Action<Material> write)
        {
            var key = (source.GetInstanceID(), look);
            if (copies.TryGetValue(key, out Material copy) && copy != null) return copy;
            bool kept = copies.Count < MaxCopies || copies.ContainsKey(key);
            copy = kept ? new Material(source) : GhostAssetOwner.CopyMaterial(source, user);
            write(copy);
            if (kept) copies[key] = copy;
            return copy;
        }

        /// <summary>Pure: a look belongs to one prefab (a procedural part's hidden copy is another one).</summary>
        internal static string StoreKey(string partName, int prefabId, string lookKey)
            => partName + "#" + prefabId.ToString(CultureInfo.InvariantCulture) + "|" + lookKey;

        private static bool HasLostMaterial(PaintLook look)
        {
            if (look == null) return false;
            foreach (Material material in look.Made)
                if (material == null) return true;
            return false;
        }

        private static PaintLook TryPaint(Part prefab, IGhostPaintReader reader, string partName, uint persistentId)
        {
            Stopwatch clock = Stopwatch.StartNew();
            GhostPaintCopy copy = null;
            try
            {
                copy = GhostPaintCopy.Of(prefab);
                reader.Paint(copy);
                var look = new PaintLook { Replaced = copy.Replaced };
                look.Materials = copy.Changed(look.Made);
                ParsekLog.Verbose(Tag, $"GhostPaint made part='{partName}' " +
                    $"pid={persistentId.ToString(CultureInfo.InvariantCulture)} look={reader.LookKey} " +
                    $"meshes={look.Materials.Count.ToString(CultureInfo.InvariantCulture)} " +
                    $"ms={clock.Elapsed.TotalMilliseconds.ToString("F1", CultureInfo.InvariantCulture)} " +
                    $"kept={looks.Count.ToString(CultureInfo.InvariantCulture)}");
                return look;
            }
            catch (Exception ex)
            {
                Exception cause = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                ParsekLog.WarnRateLimited(Tag, "paint-failed|" + partName,
                    $"GhostPaint failed part='{partName}' " +
                    $"pid={persistentId.ToString(CultureInfo.InvariantCulture)} look={reader.LookKey}: " +
                    $"{cause.GetType().Name}: {cause.Message}; the ghost keeps the default look");
                return null;
            }
            finally
            {
                copy?.Discard();
            }
        }
    }
}
