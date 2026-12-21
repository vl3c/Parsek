using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // The Unity half of GhostPartScale: a part resized with TweakScale is drawn at its real size by
    // scaling the ghost's model node. The rules and the mod's own names are in GhostPartScale.cs.
    internal static partial class GhostVisualBuilder
    {
        /// <summary>Multiplies the ghost's model node, which every mesh, bone, effect mount and moving
        /// transform of the part hangs under, by the part's size factor.</summary>
        private static void ApplyPartScale(Transform modelNode, float partScale, string partName, uint persistentId)
        {
            if (partScale == 1f) return;
            modelNode.localScale *= partScale;
            ParsekLog.VerboseRateLimited("GhostVisual", $"part-scale-{partName}",
                $"  Part '{partName}' pid={persistentId.ToString(CultureInfo.InvariantCulture)}: resized x" +
                $"{partScale.ToString("0.####", CultureInfo.InvariantCulture)}, model node scale " +
                $"{modelNode.localScale.x.ToString("0.####", CultureInfo.InvariantCulture)}", 60.0);
        }

        /// <summary>The scale a live part's effect mount had when stock nested an effect under it. A
        /// mount outside the model is not resized.</summary>
        internal static Vector3 FxMountLossyScale(Transform prefabMount, Transform modelRoot,
            float partScale, bool follows)
        {
            Vector3 scale = prefabMount.lossyScale;
            return partScale == 1f || !prefabMount.IsChildOf(modelRoot)
                ? scale
                : scale * GhostPartScale.FxMountFactor(partScale, follows);
        }

        /// <summary>Gives an effect object just parented under a ghost mount the size its live twin
        /// has. A mount outside the scaled model node needs nothing.</summary>
        internal static void ApplyFxNestScale(Transform fx, Transform ghostParent, Transform ghostModelNode,
            float partScale, bool worldScaleKept, bool follows)
        {
            if (partScale == 1f || !ghostParent.IsChildOf(ghostModelNode)) return;
            fx.localScale *= GhostPartScale.FxNestFactor(partScale, worldScaleKept, follows);
        }
    }
}
