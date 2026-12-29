using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // The Unity half of GhostPartScale: a part resized with TweakScale is drawn at its real size by
    // scaling the ghost's model node. The rules and the mod's own names are in GhostPartScale.cs.
    internal static partial class GhostVisualBuilder
    {
        /// <summary>Multiplies the ghost's model node, which every mesh, bone, effect mount and moving
        /// transform of the part hangs under, by the part's size factor. Multiplied, never set: both
        /// mods keep each axis's sign, and a mirrored part has a negative one.</summary>
        private static void ApplyPartScale(Transform modelNode, GhostPartScaleResult partSize, string partName,
            uint persistentId)
        {
            if (partSize.Factor == 1f) return;
            modelNode.localScale = ScaledModelScale(modelNode.localScale, partSize.Factor);
            ParsekLog.VerboseRateLimited("GhostVisual",
                $"part-scale-{partName}-{partSize.Factor.ToString("R", CultureInfo.InvariantCulture)}",
                $"  Part '{partName}' pid={persistentId.ToString(CultureInfo.InvariantCulture)}: resized x" +
                $"{partSize.Factor.ToString("0.####", CultureInfo.InvariantCulture)} by={partSize.Fork}, model node scale " +
                $"{modelNode.localScale.x.ToString("0.####", CultureInfo.InvariantCulture)}", 60.0);
        }

        /// <summary>Multiplies the ghost's model node by the width and height of a resized test weight
        /// (<see cref="GhostTestWeightSize"/>). No part with that module has an effect to keep in size.
        /// False when there was nothing to change.</summary>
        private static bool ApplyTestWeightSize(Transform modelNode, ConfigNode partNode, string partName, uint persistentId)
        {
            Vector3 size = GhostTestWeightSize.Resolve(partNode);
            if (size == Vector3.one) return false;
            modelNode.localScale = Vector3.Scale(modelNode.localScale, size);
            string pid = persistentId.ToString(CultureInfo.InvariantCulture);
            string drawn = $"x{size.x.ToString("0.####", CultureInfo.InvariantCulture)} wide, " +
                $"x{size.y.ToString("0.####", CultureInfo.InvariantCulture)} high";
            ParsekLog.VerboseRateLimited("GhostVisual", "test-weight-size-" + pid + "|" + drawn,
                $"  Part '{partName}' pid={pid}: test weight drawn {drawn}", 60.0);
            return true;
        }

        internal static Vector3 ScaledModelScale(Vector3 modelScale, float factor) => modelScale * factor;

        /// <summary>The scale a live part's effect mount had when stock nested an effect under it: the
        /// model was already resized. A mount outside the model is not resized.</summary>
        internal static Vector3 FxMountLossyScale(Transform prefabMount, Transform modelRoot, float partScale)
        {
            Vector3 scale = prefabMount.lossyScale;
            return partScale == 1f || !prefabMount.IsChildOf(modelRoot) ? scale : scale * partScale;
        }

        /// <summary>Gives an effect object just parented under a ghost mount the scale its live twin
        /// was nested at. A mount outside the scaled model node needs nothing.</summary>
        internal static void ApplyFxNestScale(Transform fx, Transform ghostParent, Transform ghostModelNode,
            float partScale, bool worldScaleKept, bool inherits)
        {
            if (partScale == 1f || !ghostParent.IsChildOf(ghostModelNode)) return;
            fx.localScale *= GhostPartScale.FxNestFactor(partScale, worldScaleKept, inherits);
        }

        internal static bool LegacyPlumeInheritsPartScale(Part prefab, PartModule engine, GhostPartScaleResult partSize)
        {
            if (partSize.Factor == 1f || prefab == null || prefab.Modules == null) return false;
            int resizeIndex = -1;
            for (int i = 0; i < prefab.Modules.Count && resizeIndex < 0; i++)
                if (prefab.Modules[i] != null && prefab.Modules[i].moduleName == GhostPartScaleFields.ModuleName)
                    resizeIndex = i;
            return GhostPartScaleFields.LegacyPlumeInherits(partSize.Fork, prefab.Modules.IndexOf(engine), resizeIndex);
        }

        /// <summary>
        /// What the mod that resized the part does to the emitter of one plume, on the ghost's copy of
        /// it. Runs before the plume's power rule reads the emitter's own values. An EFFECTS instance
        /// has one emitter stock drives (the first); every system of a legacy group counts.
        /// </summary>
        internal static void ApplyPlumeScale(GameObject fx, GhostPartScalePlume plume, GhostPartScaleResult partSize)
        {
            if (partSize.Factor == 1f) return;
            float local = GhostPartScaleFields.LocalEmitterScale(partSize.Fork, plume, partSize.Factor);
            if (local != 1f)
            {
                ParticleSystem[] systems = fx.GetComponentsInChildren<ParticleSystem>(true);
                int count = plume == GhostPartScalePlume.LegacyGroup ? systems.Length : Mathf.Min(1, systems.Length);
                for (int i = 0; i < count; i++)
                    if (systems[i].main.scalingMode == ParticleSystemScalingMode.Local)
                        systems[i].transform.localScale *= local;
            }
            float values = GhostPartScaleFields.EmitterValueScale(partSize.Fork, plume, partSize.Factor);
            KSPParticleEmitter emitter = values != 1f ? fx.GetComponentInChildren<KSPParticleEmitter>(true) : null;
            if (emitter == null) return;
            emitter.minSize *= values;
            emitter.maxSize *= values;
            emitter.shape1D *= values;
            emitter.shape2D *= values;
            emitter.shape3D *= values;
            emitter.localVelocity *= values;
            emitter.force *= values;
        }
    }
}
