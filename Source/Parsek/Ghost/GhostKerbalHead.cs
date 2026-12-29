using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace Parsek
{
    /// <summary>
    /// The head of one ghost kerbal, for a view from his own eyes (docs/dev/design-far-watch.md 7.11):
    /// where his eyes are, and which of his meshes are in front of them. Those are drawn as shadows
    /// alone while he is looked out of, so his shadow keeps its head.
    /// </summary>
    internal sealed class GhostKerbalHead
    {
        // The same in all eight stock suits (read from the game's own model files, 2026-12-28).
        private const string NeckBone = "bn_neck01";
        private const string LeftEyeBone = "jntDrv_l_eye01";
        private const string RightEyeBone = "jntDrv_r_eye01";

        private struct HiddenMesh
        {
            public Renderer renderer;
            public ShadowCastingMode shadows;
        }

        private readonly Transform leftEye, rightEye;
        private readonly List<Renderer> meshes;
        private readonly List<HiddenMesh> hidden = new List<HiddenMesh>();

        /// <summary>The kerbal this head belongs to; Unity's null once his ghost is gone.</summary>
        internal Transform Part { get; }
        internal bool Hidden => hidden.Count > 0;
        internal IReadOnlyList<Renderer> Meshes => meshes;

        private GhostKerbalHead(Transform part, Transform leftEye, Transform rightEye, List<Renderer> meshes)
        {
            Part = part;
            this.leftEye = leftEye;
            this.rightEye = rightEye;
            this.meshes = meshes;
        }

        /// <summary>Whether a part name is a kerbal outside a ship: stock's suits are all named so.</summary>
        internal static bool IsKerbalPart(string partName)
            => partName != null && partName.StartsWith("kerbalEVA", StringComparison.Ordinal);

        internal static bool HasEyes(Transform part)
            => part.GetComponent<GhostKerbalRig>() != null && GhostKerbalRig.FindBelow(part, LeftEyeBone) != null && GhostKerbalRig.FindBelow(part, RightEyeBone) != null;

        /// <summary>The head of a ghost kerbal, null for a model without stock's eye bones, or without the
        /// rig: which meshes are his helmet is known from the suit it was built from.</summary>
        internal static GhostKerbalHead Of(Transform part)
        {
            if (!HasEyes(part)) return null;
            Transform left = GhostKerbalRig.FindBelow(part, LeftEyeBone);
            Transform right = GhostKerbalRig.FindBelow(part, RightEyeBone);
            GhostKerbalRig rig = part.GetComponent<GhostKerbalRig>();
            Transform helmet = DrawnFor(rig, rig.prefab.helmetTransform);
            Transform neckRing = DrawnFor(rig, rig.prefab.neckRingTransform);
            Transform neck = GhostKerbalRig.FindBelow(part, NeckBone);
            var found = new List<Renderer>();
            foreach (Renderer renderer in part.GetComponentsInChildren<Renderer>(true))
                if (IsBelow(renderer.transform, helmet) || IsBelow(renderer.transform, neckRing)
                    || (renderer is SkinnedMeshRenderer skinned && Array.Exists(skinned.bones, bone => IsBelow(bone, neck))))
                    found.Add(renderer);
            return new GhostKerbalHead(part, left, right, found);
        }

        private static Transform DrawnFor(GhostKerbalRig rig, Transform ofSuit)
            => ofSuit != null ? rig.DrawnFor(ofSuit) : null;

        private static bool IsBelow(Transform one, Transform top)
            => one != null && top != null && one.IsChildOf(top);

        /// <summary>Between his eyes, in the pose he is in now.</summary>
        internal Vector3 EyePosition => (leftEye.position + rightEye.position) * 0.5f;

        internal void Hide()
        {
            if (Hidden) return;
            foreach (Renderer renderer in meshes)
            {
                if (renderer == null) continue;
                hidden.Add(new HiddenMesh { renderer = renderer, shadows = renderer.shadowCastingMode });
                // One that casts no shadow (a lamp's flare) would start to as "shadows only".
                if (renderer.shadowCastingMode == ShadowCastingMode.Off) renderer.forceRenderingOff = true;
                else renderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
            ParsekLog.Verbose(GhostKerbalRig.Tag, string.Format(CultureInfo.InvariantCulture,
                "Kerbal head hidden for his own view: part='{0}' meshes={1}", Part != null ? Part.name : "?", hidden.Count));
        }

        internal void Show()
        {
            if (!Hidden) return;
            int gone = 0;
            foreach (HiddenMesh mesh in hidden)
            {
                if (mesh.renderer == null)
                {
                    gone++;
                    continue;
                }
                if (mesh.shadows == ShadowCastingMode.Off) mesh.renderer.forceRenderingOff = false;
                else mesh.renderer.shadowCastingMode = mesh.shadows;
            }
            ParsekLog.Verbose(GhostKerbalRig.Tag, string.Format(CultureInfo.InvariantCulture,
                "Kerbal head shown again: part='{0}' meshes={1} gone={2}", Part != null ? Part.name : "?", hidden.Count, gone));
            hidden.Clear();
        }
    }
}
