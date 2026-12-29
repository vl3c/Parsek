using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Pure: the set of assets one owner must free. An asset is held once however often it is
    /// added, handed to another owner at most once, and released exactly once.
    /// </summary>
    internal sealed class OwnedAssetSet<T> where T : class
    {
        private readonly HashSet<T> assets = new HashSet<T>();

        internal int Count => assets.Count;

        internal bool Contains(T asset) => asset != null && assets.Contains(asset);

        internal bool Add(T asset) => asset != null && assets.Add(asset);

        internal void CopyTo(List<T> into) => into.AddRange(assets);

        /// <summary>Hands one asset to another owner; false when this one does not hold it.</summary>
        internal bool MoveTo(T asset, OwnedAssetSet<T> other)
        {
            if (other == null || ReferenceEquals(other, this) || asset == null || !assets.Remove(asset))
                return false;
            other.assets.Add(asset);
            return true;
        }

        /// <summary>Frees everything held and forgets it, so a second call frees nothing.</summary>
        internal int ReleaseAll(Action<T> release)
        {
            int count = assets.Count;
            foreach (T asset in assets)
                release(asset);
            assets.Clear();
            return count;
        }
    }

    /// <summary>
    /// The one home of every material, mesh and texture Parsek makes for a ghost. Unity frees none
    /// of them with the GameObject that draws them, so each is registered here when it is made and
    /// destroyed when the owner's GameObject goes: whatever removes the ghost (destroy, unload,
    /// overlap copy, Space Center ghost, pending build, scene change) needs no list of its own.
    /// Only registered objects are ever destroyed, so prefab materials and the session caches are
    /// safe. A copy site that bypasses this class reds <c>GhostAssetOwnershipGateTests</c>.
    ///
    /// Unity calls <c>OnDestroy</c> only on a component that was awake once, so an owner must be
    /// attached while its GameObject is active (the ghost root gets it before it is hidden).
    ///
    /// The entry points are <c>NoInlining</c> and take the renderer itself: the builders that call
    /// them have early-out cells in the headless suite, which cannot JIT a Unity internal call.
    /// </summary>
    internal sealed class GhostAssetOwner : MonoBehaviour
    {
        private readonly OwnedAssetSet<UnityEngine.Object> assets = new OwnedAssetSet<UnityEngine.Object>();

        /// <summary>The owner on this very object, added when it has none.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static GhostAssetOwner Attach(GameObject go)
        {
            if (go == null) return null;
            GhostAssetOwner owner = go.GetComponent<GhostAssetOwner>();
            return owner != null ? owner : go.AddComponent<GhostAssetOwner>();
        }

        /// <summary>
        /// The nearest owner at or above this transform; null when there is none. Walks the parents
        /// itself because <c>GetComponentInParent</c> skips inactive objects and a ghost is built
        /// hidden.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static GhostAssetOwner FindFor(Transform user)
        {
            for (Transform t = user; t != null; t = t.parent)
            {
                GhostAssetOwner owner = t.GetComponent<GhostAssetOwner>();
                if (owner != null) return owner;
            }
            return null;
        }

        /// <summary>
        /// The nearest owner at or above this transform. With none above (a root built outside the
        /// ghost builder) the object itself gets one, so its assets still go with it.
        /// </summary>
        internal static GhostAssetOwner Resolve(Transform user)
        {
            GhostAssetOwner owner = FindFor(user);
            if (owner == null)
            {
                owner = Attach(user.gameObject);
                ParsekLog.VerboseRateLimited("GhostVisual", "asset-owner-missing",
                    $"No asset owner above '{user.name}' (root '{user.root.name}'); it owns its own copies", 60.0);
            }
            return owner;
        }

        /// <summary>Registers an asset Parsek made with the owner of its user, and returns it.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static T Own<T>(T asset, Component user) where T : UnityEngine.Object
        {
            if (asset != null && user != null)
                Resolve(user.transform).assets.Add(asset);
            return asset;
        }

        /// <summary>A copy of a (shared) material held by this owner, for a loop that has it at hand.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal Material Copy(Material source)
        {
            var copy = new Material(source);
            assets.Add(copy);
            return copy;
        }

        /// <summary>A copy of a (shared) mesh held by this owner, for a ghost that recolours its vertices.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal Mesh Copy(Mesh source)
        {
            Mesh copy = Instantiate(source);
            assets.Add(copy);
            return copy;
        }

        /// <summary>A per-ghost copy of a (shared) material.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Material CopyMaterial(Material source, Component user)
            => Own(new Material(source), user);

        /// <summary>A new per-ghost material on a shader.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Material NewMaterial(Shader shader, Component user)
            => Own(new Material(shader), user);

        /// <summary>
        /// The renderer's own material instance. <c>Renderer.material</c> copies the shared material
        /// on the first read and hands back that copy afterwards; nothing but this frees it.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Material InstanceMaterial(Renderer renderer)
            => renderer != null ? Own(renderer.material, renderer) : null;

        /// <summary>
        /// Hands the owned materials drawn at or under <paramref name="subtree"/> to an owner on the
        /// subtree itself, for an object that outlives or leaves before its ghost. Shared materials
        /// stay where they are. Nothing moves while the subtree is inactive: an owner added there
        /// would never wake, so the ghost keeps them. Returns the number moved.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal int MoveMaterialsDrawnUnder(GameObject subtree)
        {
            if (subtree == null || assets.Count == 0 || !subtree.activeInHierarchy) return 0;
            GhostAssetOwner target = null;
            int moved = 0;
            Renderer[] renderers = subtree.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Material[] slots = renderers[r].sharedMaterials;
                for (int s = 0; s < slots.Length; s++)
                {
                    if (!assets.Contains(slots[s])) continue;
                    if (target == null) target = Attach(subtree);
                    if (assets.MoveTo(slots[s], target.assets)) moved++;
                }
            }
            return moved;
        }

        /// <summary>What this owner frees, for a check of who holds what.</summary>
        internal void CopyOwnedTo(List<UnityEngine.Object> into) => assets.CopyTo(into);

        internal bool Holds(UnityEngine.Object asset) => assets.Contains(asset);

        private void OnDestroy()
        {
            assets.ReleaseAll(DestroyAsset);
        }

        private static void DestroyAsset(UnityEngine.Object asset)
        {
            if (asset != null) Destroy(asset);
        }
    }
}
