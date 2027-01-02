using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Pure: the outline of a supercavitator's bubble at one size (Sunk Works Maritime 1.4.4): from a small opening
    /// it rounds out to its full radius, runs straight, and closes to a point behind the ship. Metres.
    /// </summary>
    internal struct SupercavityShape
    {
        internal float tipRadius, radius, noseLength, straightEnd, length;

        /// <summary>The bubble at a size from 0 to 1. The length goes with the radius it has now.</summary>
        internal static SupercavityShape At(SupercavityGhost g, double size)
        {
            float share = (float)Math.Min(Math.Max(size, 0.0), 1.0);
            float radius = g.smallestRadius + (g.largestRadius - g.smallestRadius) * share;
            float length = radius * g.lengthInRadii;
            float nose = Math.Min(Math.Max(length * g.noseShare, 0.01f), Math.Max(0.01f, length - 0.01f));
            return new SupercavityShape
            {
                tipRadius = g.tipRadius, radius = radius, noseLength = nose, length = length,
                straightEnd = Math.Min(nose + radius * g.straightInRadii, Math.Max(nose, length - 0.01f)),
            };
        }

        internal float RadiusAt(float distance)
        {
            if (distance < noseLength)
            {
                float left = 1f - Math.Max(distance, 0f) / noseLength;
                return tipRadius + (radius - tipRadius) * (float)Math.Sqrt(1f - left * left);
            }
            if (distance <= straightEnd) return radius;
            float closed = Math.Min((distance - straightEnd) / Math.Max(length - straightEnd, 1e-4f), 1f);
            return radius * (1f - closed * closed * (3f - 2f * closed));
        }

        /// <summary>Where the rings of the mesh stand: close together where the outline bends.</summary>
        internal float RingAt(int ring)
        {
            const int nose = 8, straight = 2, tail = SupercavityGhost.Rings - nose - straight;
            if (ring <= nose)
            {
                // Even steps of the quarter turn the nose makes, not of its length.
                return noseLength * (1f - (float)Math.Cos(0.5 * Math.PI * ring / nose));
            }
            if (ring <= nose + straight) return noseLength + (straightEnd - noseLength) * (ring - nose) / straight;
            return straightEnd + (length - straightEnd) * (ring - nose - straight) / tail;
        }
    }

    /// <summary>The bubble half of a <see cref="ModPoseGhostInfo"/>: what <see cref="SupercavityModule"/>'s two
    /// modules name, and the objects the ghost draws.</summary>
    internal sealed class SupercavityGhost
    {
        internal const int Rings = 28, Sides = 24;

        public Transform nose;
        public float smallestRadius, largestRadius, tipRadius, lengthInRadii, straightInRadii, noseShare;
        /// <summary>How far the bubble's axis turns from the nose's own to the way the ship moves, 0 to 1.</summary>
        public float flowShare;
        /// <summary>The bubble; null when the game lacks the shader. <see cref="foam"/> is the moving layer on it,
        /// null for a part that shows none.</summary>
        public GameObject shell;
        public Mesh mesh;
        public Material foam;
        public float foamRepeat, foamSlow, foamFast, foamSlowSpeed, foamFastSpeed;
        /// <summary>The jets at the nose; null when the part's config names none.</summary>
        public RcsGhostInfo jets;

        public double writtenSize = double.NaN;
        public double writtenFoamUT = double.NaN;
        public float writtenFoamOffset;

        /// <summary>Pure: metres a second the foam runs aft at a ship's speed.</summary>
        internal static float FoamSpeed(SupercavityGhost g, float shipSpeed)
        {
            float share = (shipSpeed - g.foamSlowSpeed) / Math.Max(g.foamFastSpeed - g.foamSlowSpeed, 0.01f);
            return g.foamSlow + (g.foamFast - g.foamSlow) * Math.Min(Math.Max(share, 0f), 1f);
        }
    }

    internal static partial class GhostPlaybackLogic
    {
        /// <summary>Poses every bubble of the ghost; the KSC-scene ghosts reach only this one. A second call in
        /// one frame writes the same.</summary>
        internal static void UpdateSupercavities(GhostPlaybackState state, double ut)
        {
            List<ModPoseGhostInfo> poses = ModPosesOf(state);
            for (int i = 0; poses != null && i < poses.Count; i++)
                if (poses[i].bubble != null) DriveSupercavity(state, poses[i], ModPoseValueAt(poses[i], ut), ut);
        }

        /// <summary>Draws the bubble at a value. While there is one it is written every frame, because it points
        /// where the ship goes; without one it is written once.</summary>
        private static bool DriveSupercavity(GhostPlaybackState state, ModPoseGhostInfo p, double value, double ut)
        {
            bool changed = value != p.writtenValue;
            if (!changed && value == 0.0) return false;
            if (changed) LogSupercavity(state, p, value);
            p.writtenValue = value;
            if (changed && p.bubble.jets != null) WriteEffectGroup(p.bubble.jets, (float)Math.Abs(value));
            if (p.bubble.nose != null) PoseSupercavity(state, p.bubble, value, ut);
            return true;
        }

        private static void LogSupercavity(GhostPlaybackState state, ModPoseGhostInfo p, double value)
        {
            bool starts = !(Math.Abs(p.writtenValue) > 0.0);
            if (starts == (value == 0.0)) return;
            ParsekLog.VerboseRateLimited("GhostVisual",
                "supercavity-" + p.partPersistentId.ToString(CultureInfo.InvariantCulture) + (value == 0.0 ? "-gone" : "-shown"),
                string.Format(CultureInfo.InvariantCulture, "Supercavity {0}: pid={1} jets={2} vessel='{3}'",
                    value == 0.0 ? "gone" : value < 0.0 ? "hidden, jets only" : "shown", p.partPersistentId,
                    p.bubble.jets != null, state?.vesselName ?? "unknown"), 1.0);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PoseSupercavity(GhostPlaybackState state, SupercavityGhost g, double value, double ut)
        {
            if (g.shell == null) return;
            bool shown = value > 0.0;
            if (g.shell.activeSelf != shown) g.shell.SetActive(shown);
            if (!shown)
            {
                g.writtenFoamUT = double.NaN;
                return;
            }
            Vector3 aft = -g.nose.forward;
            float speed = 0f;
            if (state.lastInterpolatedSurfaceVelocitySource != GhostSurfaceVelocitySource.None)
            {
                speed = state.lastInterpolatedSurfaceVelocity.magnitude;
                if (speed > 1f) aft = Vector3.Slerp(aft, -state.lastInterpolatedSurfaceVelocity / speed, g.flowShare);
            }
            g.shell.transform.rotation = Quaternion.LookRotation(aft, g.nose.up);
            if (!(Math.Abs(value - g.writtenSize) < 0.005))
            {
                g.writtenSize = value;
                WriteSupercavityMesh(g.mesh, SupercavityShape.At(g, value), g.foamRepeat);
            }
            if (g.foam == null) return;
            double elapsed = ut - g.writtenFoamUT;
            g.writtenFoamUT = ut;
            // A jump of the clock (a scrub, a fast warp) leaves the foam where it is.
            if (elapsed > 0.0 && elapsed < 1.0)
                g.writtenFoamOffset = Mathf.Repeat(
                    g.writtenFoamOffset + SupercavityGhost.FoamSpeed(g, speed) * (float)elapsed / g.foamRepeat, 1f);
            g.foam.SetTextureOffset("_MainTex", new Vector2(0f, -g.writtenFoamOffset));
        }

        /// <summary>The bubble's mesh: its axis is the object's own Z, aft, and its opening is at the origin.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteSupercavityMesh(Mesh mesh, SupercavityShape shape, float foamRepeat)
        {
            const int across = SupercavityGhost.Sides + 1;
            var vertices = new Vector3[(SupercavityGhost.Rings + 1) * across];
            var uv = new Vector2[vertices.Length];
            for (int ring = 0; ring <= SupercavityGhost.Rings; ring++)
            {
                float z = shape.RingAt(ring), radius = shape.RadiusAt(z);
                for (int side = 0; side < across; side++)
                {
                    float turn = side / (float)SupercavityGhost.Sides;
                    double angle = 2.0 * Math.PI * turn;
                    vertices[ring * across + side] = new Vector3(
                        radius * (float)Math.Cos(angle), radius * (float)Math.Sin(angle), z);
                    uv[ring * across + side] = new Vector2(turn, z / foamRepeat);
                }
            }
            bool first = mesh.vertexCount == 0;
            mesh.vertices = vertices;
            mesh.uv = uv;
            if (first) mesh.triangles = SupercavityTriangles();
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        /// <summary>Pure: two triangles for each side of each pair of rings. Like the mod's they face the axis, so a
        /// shader that skips back faces shows the far wall of the bubble.</summary>
        internal static int[] SupercavityTriangles()
        {
            const int across = SupercavityGhost.Sides + 1;
            var triangles = new List<int>(SupercavityGhost.Rings * SupercavityGhost.Sides * 6);
            for (int ring = 0; ring < SupercavityGhost.Rings; ring++)
                for (int side = 0; side < SupercavityGhost.Sides; side++)
                {
                    int here = ring * across + side, aft = here + across;
                    triangles.AddRange(new[] { here, aft, here + 1, here + 1, aft, aft + 1 });
                }
            return triangles.ToArray();
        }

        /// <summary>The particles of an EFFECTS group (<see cref="GhostVisualBuilder.BuildEffectGroup"/>) at a
        /// power, as stock's <c>Part.Effect</c> sets them.</summary>
        private static void WriteEffectGroup(RcsGhostInfo group, float power)
        {
            group.currentPower = power;
            ApplyRcsFxRules(group);
            ApplyRcsEmissionToLiveParticles(group, power, -1, fade: false);
        }
    }

    internal static partial class GhostVisualBuilder
    {
        /// <summary>Binds a supercavitator: its numbers are the saved part's where it saves them.</summary>
        private static ModPoseGhostInfo BindSupercavity(
            ModPoseRow pose, PartModule module, ConfigNode saved, ConfigNode partNode, Part prefab, uint persistentId, string partName,
            Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap,
            GhostPartScaleResult partSize, out string missing)
        {
            missing = ModPartMember.ReadText(module, pose.transformField);
            Transform nose = ResolveModPartTransform(missing, modelRoot, modelNode, cloneMap, out _);
            if (nose == null) return null;
            PartModule drawer = SupercavityModule.Drawer(prefab);
            ConfigNode savedDrawer = FindModuleNode(partNode, SupercavityModule.DrawerModuleName, 0);
            float Number(string field, float none) => TryReadSaved(saved, module, field, out float v) ? v : none;
            float Drawn(string field, float none) => TryReadSaved(savedDrawer, drawer, field, out float v) ? v : none;
            var g = new SupercavityGhost
            {
                nose = nose,
                smallestRadius = Number("cavitatorRadius", 0.25f), largestRadius = Number("maximumCavityRadius", 2.5f),
                tipRadius = Number("cavityTipRadius", 0f), lengthInRadii = Number("cavityLengthRadiusMultiplier", 10f),
                straightInRadii = Number("cavityStraightRadiusMultiplier", 2f),
                noseShare = Number("cavityExpansionFraction", 0.2f), flowShare = Number("velocityAlignment", 0.75f),
                foamRepeat = Math.Max(Drawn("foamRepeatLength", 3f), 0.1f),
                foamSlow = Drawn("foamMinimumFlowSpeed", 8f), foamFast = Drawn("foamFlowSpeed", 18f),
                foamSlowSpeed = Number("minimumCavitySpeed", 20f),
                foamFastSpeed = Number("fullCavitySpeed", 40f) * Drawn("foamMaximumVesselSpeedMultiplier", 2.5f),
            };
            if (drawer != null)
            {
                bool foam = ModPartPoses.IsTrue(savedDrawer?.GetValue("showFoamAnimation")?.Trim()
                    ?? ModPartMember.ReadText(drawer, "showFoamAnimation"));
                MakeSupercavityShell(g, ReadColor(drawer, "cavityColor", Drawn("cavityOpacity", 0.12f)),
                    foam ? ModPartMember.ReadText(drawer, "foamTextureURL") : null,
                    ReadColor(drawer, "foamColor", Drawn("foamOpacity", 0.35f)));
                g.jets = BuildEffectGroup(prefab, ModPartMember.ReadText(drawer, "runningEffect"), persistentId, partName,
                    modelRoot, modelNode, cloneMap, partSize);
            }
            return new ModPoseGhostInfo { transform = nose, bubble = g };
        }

        private static Color ReadColor(PartModule module, string field, float alpha)
        {
            string text = ModPartMember.ReadText(module, field);
            Color color = Color.white;
            if (!string.IsNullOrEmpty(text) && !ConfigNode.CheckAndParseColor(text, out color)) color = Color.white;
            color.a = Mathf.Clamp01(alpha);
            return color;
        }

        private static void MakeSupercavityShell(SupercavityGhost g, Color color, string foamTexture, Color foamColor)
        {
            Shader shader = Shader.Find("KSP/Alpha/Translucent");
            if (shader == null)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", "supercavity-no-shader",
                    "Supercavity not drawn: shader 'KSP/Alpha/Translucent' not found", 60.0);
                return;
            }
            g.shell = new GameObject(GhostNotHull.BubbleObjectName) { layer = g.nose.gameObject.layer };
            g.shell.transform.SetParent(g.nose, false);
            // The module sizes its bubble in metres, whatever the scale of the part's model.
            Vector3 scale = g.nose.lossyScale;
            g.shell.transform.localScale = new Vector3(
                1f / (scale.x != 0f ? scale.x : 1f), 1f / (scale.y != 0f ? scale.y : 1f), 1f / (scale.z != 0f ? scale.z : 1f));
            g.mesh = GhostAssetOwner.Own(new Mesh { name = GhostNotHull.BubbleObjectName }, g.nose);
            g.mesh.MarkDynamic();
            DrawSupercavityLayer(g.shell, g.mesh, shader, color, 3000);
            Texture2D texture = string.IsNullOrEmpty(foamTexture) ? null : GameDatabase.Instance.GetTexture(foamTexture, false);
            if (texture != null)
            {
                var layer = new GameObject(GhostNotHull.BubbleObjectName) { layer = g.shell.layer };
                layer.transform.SetParent(g.shell.transform, false);
                g.foam = DrawSupercavityLayer(layer, g.mesh, shader, foamColor, 3001);
                g.foam.SetTexture("_MainTex", texture);
            }
            g.shell.SetActive(false);
        }

        private static Material DrawSupercavityLayer(GameObject on, Mesh mesh, Shader shader, Color color, int queue)
        {
            on.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = on.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            Material material = GhostAssetOwner.NewMaterial(shader, renderer);
            material.renderQueue = queue;
            material.color = color;
            // Seen from inside too, where the shader lets a material choose.
            foreach (string property in new[] { "_Cull", "_ZWrite" })
                if (material.HasProperty(property)) material.SetFloat(property, 0f);
            renderer.sharedMaterial = material;
            return material;
        }

        /// <summary>
        /// The particles of one EFFECTS group a mod module plays with <c>Part.Effect</c>, off; null when the part
        /// has no such group or it holds no particle model. Kept as an RCS module's are, with one nozzle: stock
        /// drives both with the same class.
        /// </summary>
        internal static RcsGhostInfo BuildEffectGroup(
            Part prefab, string groupName, uint persistentId, string partName, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, GhostPartScaleResult partSize)
        {
            ConfigNode config = prefab.partInfo?.partConfig;
            ConfigNode group = config == null || string.IsNullOrEmpty(groupName) ? null
                : PristinePartFxResolver.ReadEffectsNode(config)?.GetNode(groupName);
            if (group == null) return null;
            var definitions = new List<FxModelDefinition>();
            FloatCurve emissionCurve = null, speedCurve = null;
            ScanRcsEffectGroupModelNodes(group, definitions, ref emissionCurve, ref speedCurve);
            var info = new RcsGhostInfo { partPersistentId = persistentId };
            foreach (FxModelDefinition d in definitions)
            {
                GameObject model = string.IsNullOrEmpty(d.modelName) ? null : GameDatabase.Instance.GetModelPrefab(d.modelName);
                List<Transform> mounts = FindTransformsRecursive(prefab.transform, d.transformName);
                for (int t = 0; model != null && t < mounts.Count; t++)
                {
                    Transform parent = ResolveGhostFxParent(mounts[t], prefab.transform, modelRoot, modelNode, cloneMap);
                    if (parent == null) continue;
                    GameObject fx = UnityEngine.Object.Instantiate(model);
                    fx.SetActive(true);
                    fx.transform.SetParent(parent, false);
                    fx.transform.localPosition = d.localOffset;
                    fx.transform.localRotation = d.localRotation;
                    fx.transform.localScale = NestedModelFxScale(model.transform.localScale,
                        FxMountLossyScale(mounts[0], modelRoot, partSize.Factor),
                        FxMountLossyScale(mounts[t], modelRoot, partSize.Factor), t == 0, d.localScale);
                    ApplyPlumeScale(fx, GhostPartScalePlume.ModelMultiParticle, partSize);
                    StripKspFxControllers(fx, info.kspEmitters);
                    AddRcsFxRule(info, fx, d.curves);
                    ConfigureGhostEngineParticleSystems(fx, info.particleSystems);
                }
            }
            MarkStockRuledRcsFx(info, partName);
            ParsekLog.VerboseRateLimited("GhostVisual", $"effect-group-{partName}-{groupName}",
                $"    Effect group '{partName}' pid={persistentId}: group='{groupName}' models={definitions.Count} " +
                $"systems={info.particleSystems.Count}", 60.0);
            return info.particleSystems.Count > 0 ? info : null;
        }
    }
}
