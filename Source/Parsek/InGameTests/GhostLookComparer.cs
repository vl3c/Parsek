using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Compares two live ghosts of one recording: first what they show (the object trees with
    /// their meshes, materials, property blocks, lamps, particles and sounds), then every field
    /// their states and part infos hold, walked by reflection so that a field added later is
    /// compared too. A material is compared by everything its shader declares, which holds
    /// whatever Parsek writes (glow, lamp, char and variant colours, Waterfall floats, textures).
    /// Differences read "where this / the other".
    /// </summary>
    internal static class GhostLookComparer
    {
        private const float PositionTolerance = 0.002f;
        private const float AngleToleranceDegrees = 0.1f;
        private const float ColorTolerance = 0.02f;
        private const int MaxDifferences = 400;
        private const int MaxDepth = 8;

        // What KSP and the fairing build put into a property block, declared by the shader or not.
        private static readonly string[] BlockProperties =
        {
            "_Opacity", "_RimFalloff", "_RimColor", "_TemperatureColor", "_BurnColor", "_UnderwaterFogFactor",
        };

        // The same thing under another number, or a word for the log.
        private static readonly HashSet<string> NotCompared = new HashSet<string>(StringComparer.Ordinal)
        {
            "engineAirSerial", "thrustAirSerial", "lastDecoupleBurstFrame",
            "followerReposeLogged", "rotorSpinLogged", "interpolationLogged",
            // A hand-over keeps the live entry glow and the dust in the air on purpose.
            "reentryFxInfo", "reentryFxPendingBuild", "reentryMpb", "launchDustInfo",
            "launchDustLogSignature", "launchDustLogKind",
            // The air and body last looked up, for an engine or a smoke that may be out by now.
            "engineAir", "smokeDensityBodyName", "smokeDensityAltitude", "smokeDensity",
            "cachedAudioBody", "cachedAudioBodyName",
            // The last heading with a usable speed; the test ghosts have none.
            "lastValidHorizonForward",
            // Which parts a build left out; what they held is left out of the comparison below.
            "partsLeftOutOfBuild",
            // What was last written to a material, whose colour is compared itself.
            "lensFlareWritten", "lensFlareWrittenOn", "writtenLevel",
        };

        // Numbers playback reads only while another field is on: what an ended motion or a stopped
        // engine left in them is no difference. GhostSeamHandoverStateTests holds its table to this.
        internal static readonly Dictionary<string, string> ReadOnlyWhile = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "segStartUT", "hasSegment" }, { "segStartValue", "hasSegment" },
            { "segEndUT", "hasSegment" }, { "segEndValue", "hasSegment" },
            { "transitionStartUT", "transitionActive" }, { "transitionStartFraction", "transitionActive" },
            { "transitionTargetFraction", "transitionActive" },
            { "builtSurfaceClipLengthSeconds", "builtSurfaceDeployedRots" },
            { "builtSurfaceClipAngleDeg", "builtSurfaceDeployedRots" },
            { "canopyAimWorldRot", "canopyAimSeeded" }, { "canopyAimUT", "canopyAimSeeded" },
            { "canopyAimLastSource", "canopyAimSeeded" },
            { "thrustFraction", "currentPower" }, { "thrustThrottle", "currentPower" },
        };

        internal static void Compare(GhostPlaybackState x, GhostPlaybackState y, string when, List<string> differences)
        {
            if (x?.ghost == null || y?.ghost == null)
            {
                differences.Add(when + ": ghost " + (x?.ghost == null ? "missing" : "present") + " / "
                    + (y?.ghost == null ? "missing" : "present"));
                return;
            }
            CompareTransforms(x.ghost.transform, y.ghost.transform, when + ":", true, GlowingMaterials(x, y), differences);
            var leftOut = new HashSet<uint>();
            if (x.partsLeftOutOfBuild != null) leftOut.UnionWith(x.partsLeftOutOfBuild);
            if (y.partsLeftOutOfBuild != null) leftOut.UnionWith(y.partsLeftOutOfBuild);
            CompareManaged(x, y, when + ":state", typeof(GhostPlaybackState),
                new Walk(leftOut), 0, differences);
        }

        /// <summary>One walk over the managed half: the objects seen, and the parts one of the two
        /// ghosts was built without (GhostGoneParts). The other one holds infos for those, hidden;
        /// whether they are hidden is compared in the object tree.</summary>
        private sealed class Walk
        {
            public readonly HashSet<object> Seen = new HashSet<object>(ReferenceComparer.Instance);
            private readonly HashSet<uint> leftOut;
            public Walk(HashSet<uint> leftOut) { this.leftOut = leftOut; }

            public bool IsOfALeftOutPart(object key, object value)
            {
                if (leftOut.Count == 0) return false;
                if (key is uint pid) return leftOut.Contains(pid);
                if (key is ulong engineKey) return leftOut.Contains((uint)(engineKey >> 8));
                return value?.GetType().GetField("partPersistentId")?.GetValue(value) is uint own && leftOut.Contains(own);
            }

            public List<object> OfBuiltParts(IList list)
            {
                var kept = new List<object>(list.Count);
                foreach (object item in list)
                    if (!IsOfALeftOutPart(null, item)) kept.Add(item);
                return kept;
            }

            public int CountBuilt(IDictionary d)
            {
                int n = 0;
                foreach (DictionaryEntry entry in d)
                    if (!IsOfALeftOutPart(entry.Key, null)) n++;
                return n;
            }
        }

        // Entry glow and launch dust stay out: a hand-over lets both run on from the flight before
        // the seam, where a fresh build starts them from nothing.
        private static HashSet<Material> GlowingMaterials(GhostPlaybackState x, GhostPlaybackState y)
        {
            var glowing = new HashSet<Material>();
            foreach (ReentryFxInfo info in new[] { x.reentryFxInfo, y.reentryFxInfo })
                if (info != null && info.lastIntensity > 0f)
                    foreach (HeatMaterialState m in info.glowMaterials)
                        glowing.Add(m.material);
            return glowing;
        }

        private static void CompareTransforms(
            Transform x, Transform y, string path, bool root, HashSet<Material> glowing, List<string> differences)
        {
            if (x.name == GhostVisualBuilder.LaunchDustObjectName) return;
            if (x.gameObject.activeSelf != y.gameObject.activeSelf)
            {
                differences.Add(path + " shown " + x.gameObject.activeSelf + " / " + y.gameObject.activeSelf);
                return;
            }
            if (!root)
            {
                if ((x.localPosition - y.localPosition).magnitude > PositionTolerance)
                    differences.Add(path + " position " + x.localPosition.ToString("F4") + " / " + y.localPosition.ToString("F4"));
                if (Quaternion.Angle(x.localRotation, y.localRotation) > AngleToleranceDegrees)
                    differences.Add(path + " rotation " + x.localRotation.eulerAngles.ToString("F2") + " / "
                        + y.localRotation.eulerAngles.ToString("F2"));
                if ((x.localScale - y.localScale).magnitude > PositionTolerance)
                    differences.Add(path + " scale " + x.localScale.ToString("F4") + " / " + y.localScale.ToString("F4"));
            }
            // What is hidden in both is compared no further here; its numbers are, in the state.
            if (!x.gameObject.activeSelf) return;
            CompareComponents(x.gameObject, y.gameObject, path, glowing, differences);

            Dictionary<string, Transform> xs = ChildrenByName(x), ys = ChildrenByName(y);
            foreach (KeyValuePair<string, Transform> kvp in xs)
            {
                if (ys.TryGetValue(kvp.Key, out Transform other))
                    CompareTransforms(kvp.Value, other, path + "/" + kvp.Key, false, glowing, differences);
                else if (IsCountedAlone(kvp.Value))
                    differences.Add(path + "/" + kvp.Key + " present / missing");
            }
            foreach (KeyValuePair<string, Transform> kvp in ys)
                if (!xs.ContainsKey(kvp.Key) && IsCountedAlone(kvp.Value))
                    differences.Add(path + "/" + kvp.Key + " missing / present");
        }

        private static bool IsCountedAlone(Transform t)
            => t.gameObject.activeSelf && t.name != GhostVisualBuilder.LaunchDustObjectName;

        private static Dictionary<string, Transform> ChildrenByName(Transform t)
        {
            var children = new Dictionary<string, Transform>(StringComparer.Ordinal);
            for (int i = 0; i < t.childCount; i++)
            {
                Transform child = t.GetChild(i);
                int n = 0;
                string key = child.name;
                while (children.ContainsKey(key))
                    key = child.name + "#" + (++n).ToString(CultureInfo.InvariantCulture);
                children[key] = child;
            }
            return children;
        }

        private static void CompareComponents(
            GameObject x, GameObject y, string path, HashSet<Material> glowing, List<string> differences)
        {
            ParticleSystem px = x.GetComponent<ParticleSystem>(), py = y.GetComponent<ParticleSystem>();
            KSPParticleEmitter kx = x.GetComponent<KSPParticleEmitter>(), ky = y.GetComponent<KSPParticleEmitter>();

            // A particle renderer is switched with its emission, which is compared below.
            Renderer rx = x.GetComponent<Renderer>(), ry = y.GetComponent<Renderer>();
            if (rx != null && ry != null && px == null && kx == null)
            {
                if (rx.enabled != ry.enabled) differences.Add(path + " renderer " + rx.enabled + " / " + ry.enabled);
                else if (rx.enabled)
                {
                    CompareMesh(MeshOf(rx), MeshOf(ry), path, differences);
                    CompareMaterials(rx, ry, path, glowing, differences);
                }
            }

            Light lx = x.GetComponent<Light>(), ly = y.GetComponent<Light>();
            if (lx != null && ly != null)
            {
                if (lx.enabled != ly.enabled) differences.Add(path + " light " + lx.enabled + " / " + ly.enabled);
                else if (lx.enabled) CompareNumber(lx.intensity, ly.intensity, path + " light intensity", differences, 0.02);
            }

            if (px != null && py != null)
            {
                bool ex = px.isEmitting && px.emission.enabled, ey = py.isEmitting && py.emission.enabled;
                if (ex != ey) differences.Add(path + " particles emit " + ex + " / " + ey);
                else if (ex)
                {
                    CompareNumber(px.emission.rateOverTimeMultiplier, py.emission.rateOverTimeMultiplier, path + " particle rate", differences);
                    CompareNumber(px.main.startSpeedMultiplier, py.main.startSpeedMultiplier, path + " particle speed", differences);
                    CompareNumber(px.main.startSizeMultiplier, py.main.startSizeMultiplier, path + " particle size", differences);
                    // The smoke trail's fade is a tint on its own material.
                    if (rx != null && ry != null && rx.enabled && ry.enabled)
                        CompareMaterials(rx, ry, path, glowing, differences);
                }
            }

            if (kx != null && ky != null)
            {
                bool ex = kx.enabled && kx.emit, ey = ky.enabled && ky.emit;
                if (ex != ey) differences.Add(path + " emitter emits " + ex + " / " + ey);
                else if (ex)
                {
                    CompareNumber(kx.minEmission, ky.minEmission, path + " emitter min", differences);
                    CompareNumber(kx.maxEmission, ky.maxEmission, path + " emitter max", differences);
                    CompareNumber(kx.localVelocity.magnitude, ky.localVelocity.magnitude, path + " emitter speed", differences, 0.02);
                }
            }

            AudioSource[] ax = x.GetComponents<AudioSource>(), ay = y.GetComponents<AudioSource>();
            if (ax.Length != ay.Length) differences.Add(path + " sounds " + ax.Length + " / " + ay.Length);
            for (int i = 0; i < ax.Length && i < ay.Length; i++)
            {
                if (ax[i].isPlaying != ay[i].isPlaying)
                {
                    differences.Add(path + " sound plays " + ax[i].isPlaying + " / " + ay[i].isPlaying);
                    continue;
                }
                if (!ax[i].isPlaying) continue;
                CompareNumber(ax[i].volume, ay[i].volume, path + " sound volume", differences, 0.05);
                CompareNumber(ax[i].pitch, ay[i].pitch, path + " sound pitch", differences, 0.05);
            }
        }

        private static Mesh MeshOf(Renderer r)
        {
            if (r is SkinnedMeshRenderer skinned) return skinned.sharedMesh;
            MeshFilter filter = r.GetComponent<MeshFilter>();
            return filter != null ? filter.sharedMesh : null;
        }

        private static void CompareMesh(Mesh x, Mesh y, string path, List<string> differences)
        {
            if (ReferenceEquals(x, y)) return;
            string dx = Describe(x), dy = Describe(y);
            if (dx != dy) differences.Add(path + " mesh " + dx + " / " + dy);
        }

        private static string Describe(Mesh mesh)
            => mesh == null ? "none" : NameOf(mesh) + " (" + mesh.vertexCount.ToString(CultureInfo.InvariantCulture)
                + " vertices, size " + mesh.bounds.size.ToString("F3") + ")";

        /// <summary>Unity marks a private copy of a mesh or material in its name; the copy shows the
        /// same thing.</summary>
        private static string NameOf(UnityEngine.Object asset)
            => asset == null ? "none" : asset.name.Replace(" (Instance)", "").Replace(" Instance", "");

        private static void CompareMaterials(
            Renderer rx, Renderer ry, string path, HashSet<Material> glowing, List<string> differences)
        {
            Material[] xs = rx.sharedMaterials, ys = ry.sharedMaterials;
            if (xs.Length != ys.Length)
            {
                differences.Add(path + " materials " + xs.Length + " / " + ys.Length);
                return;
            }
            for (int m = 0; m < xs.Length; m++)
            {
                if (xs[m] == null || ys[m] == null)
                {
                    if ((xs[m] == null) != (ys[m] == null))
                        differences.Add(path + " material " + m + " missing on one");
                    continue;
                }
                if (ReferenceEquals(xs[m], ys[m])) continue;
                CompareMaterial(xs[m], ys[m], path + (xs.Length > 1 ? " material " + m : ""),
                    glowing.Contains(xs[m]) || glowing.Contains(ys[m]), differences);
            }
            ComparePropertyBlocks(rx, ry, xs.Length > 0 && xs[0] != null ? xs[0].shader : null, path, differences);
        }

        /// <summary>Shader, keywords, draw order, and every colour, number, vector and texture the
        /// shader declares. <paramref name="glows"/>: the entry glow drives the colours now.</summary>
        private static void CompareMaterial(Material x, Material y, string path, bool glows, List<string> differences)
        {
            if (!ReferenceEquals(x.shader, y.shader) && NameOf(x.shader) != NameOf(y.shader))
            {
                differences.Add(path + " shader " + NameOf(x.shader) + " / " + NameOf(y.shader));
                return;
            }
            if (x.renderQueue != y.renderQueue)
                differences.Add(path + " draw order " + x.renderQueue + " / " + y.renderQueue);
            string kx = Keywords(x), ky = Keywords(y);
            if (kx != ky) differences.Add(path + " keywords " + kx + " / " + ky);
            Shader shader = x.shader;
            int count = shader != null ? shader.GetPropertyCount() : 0;
            for (int i = 0; i < count; i++)
            {
                string property = shader.GetPropertyName(i);
                if (!x.HasProperty(property) || !y.HasProperty(property)) continue;
                string at = path + " " + property;
                switch (shader.GetPropertyType(i))
                {
                    case ShaderPropertyType.Color:
                        if (!glows) CompareVector(x.GetColor(property), y.GetColor(property), at, differences);
                        break;
                    case ShaderPropertyType.Vector:
                        CompareVector(x.GetVector(property), y.GetVector(property), at, differences);
                        break;
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range:
                        CompareNumber(x.GetFloat(property), y.GetFloat(property), at, differences, ColorTolerance);
                        break;
                    case ShaderPropertyType.Texture:
                        CompareTexture(x.GetTexture(property), y.GetTexture(property), at, differences);
                        Vector2 sx = x.GetTextureScale(property), sy = y.GetTextureScale(property);
                        Vector2 ox = x.GetTextureOffset(property), oy = y.GetTextureOffset(property);
                        CompareVector(new Vector4(sx.x, sx.y, ox.x, ox.y), new Vector4(sy.x, sy.y, oy.x, oy.y), at + " placing", differences);
                        break;
                }
            }
        }

        private static void ComparePropertyBlocks(Renderer rx, Renderer ry, Shader shader, string path, List<string> differences)
        {
            bool hasX = rx.HasPropertyBlock(), hasY = ry.HasPropertyBlock();
            if (hasX != hasY)
            {
                differences.Add(path + " property block " + hasX + " / " + hasY);
                return;
            }
            if (!hasX) return;
            var x = new MaterialPropertyBlock();
            var y = new MaterialPropertyBlock();
            rx.GetPropertyBlock(x);
            ry.GetPropertyBlock(y);
            // A block cannot say what it holds: one that does not hold a property reads 0 for it,
            // and so does a number asked for as a colour. So both are asked.
            foreach (string property in BlockProperties)
                CompareBlockValue(x, y, property, path, differences);
            int count = shader != null ? shader.GetPropertyCount() : 0;
            for (int i = 0; i < count; i++)
            {
                string property = shader.GetPropertyName(i);
                if (Array.IndexOf(BlockProperties, property) >= 0) continue;
                if (shader.GetPropertyType(i) == ShaderPropertyType.Texture)
                    CompareTexture(x.GetTexture(property), y.GetTexture(property), path + " block " + property, differences);
                else
                    CompareBlockValue(x, y, property, path, differences);
            }
        }

        private static void CompareBlockValue(
            MaterialPropertyBlock x, MaterialPropertyBlock y, string property, string path, List<string> differences)
        {
            CompareVector(x.GetVector(property), y.GetVector(property), path + " block " + property, differences);
            CompareNumber(x.GetFloat(property), y.GetFloat(property), path + " block number " + property, differences, ColorTolerance);
        }

        private static string Keywords(Material m)
        {
            string[] keywords = m.shaderKeywords ?? new string[0];
            Array.Sort(keywords, StringComparer.Ordinal);
            return string.Join("|", keywords);
        }

        private static void CompareTexture(Texture x, Texture y, string path, List<string> differences)
        {
            if (ReferenceEquals(x, y)) return;
            string dx = Describe(x), dy = Describe(y);
            if (dx != dy) differences.Add(path + " texture " + dx + " / " + dy);
        }

        private static string Describe(Texture t)
            => t == null ? "none" : NameOf(t) + " " + t.width.ToString(CultureInfo.InvariantCulture)
                + "x" + t.height.ToString(CultureInfo.InvariantCulture);

        private static void CompareVector(Vector4 x, Vector4 y, string path, List<string> differences)
        {
            for (int i = 0; i < 4; i++)
                if (Mathf.Abs(x[i] - y[i]) > ColorTolerance)
                {
                    differences.Add(path + " " + x.ToString("F3") + " / " + y.ToString("F3"));
                    return;
                }
        }

        private static void CompareNumber(double x, double y, string path, List<string> differences, double tolerance = 1e-3)
        {
            if ((double.IsNaN(x) && double.IsNaN(y)) || x == y) return;
            if (Math.Abs(x - y) <= tolerance * Math.Max(1.0, Math.Abs(y))) return;
            differences.Add(path + " " + x.ToString("R", CultureInfo.InvariantCulture)
                + " / " + y.ToString("R", CultureInfo.InvariantCulture));
        }

        /// <summary>The managed half alone, over two values of one type.</summary>
        internal static void CompareValues(object x, object y, string path, List<string> differences)
            => CompareManaged(x, y, path, x.GetType(), new Walk(new HashSet<uint>()), 0, differences);

        private static bool IsOff(object owner, string field)
        {
            object value = owner.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(owner);
            return value == null || (value is bool on && !on) || (value is float power && !(power > 0f));
        }

        private static void CompareManaged(
            object x, object y, string path, Type type, Walk walk, int depth, List<string> differences)
        {
            if (differences.Count > MaxDifferences || depth > MaxDepth) return;
            if (typeof(UnityEngine.Object).IsAssignableFrom(type))
            {
                // What the object shows is compared in the tree; here only whether there is one.
                bool hasX = (x as UnityEngine.Object) != null, hasY = (y as UnityEngine.Object) != null;
                if (hasX != hasY) differences.Add(path + " " + (hasX ? "set" : "null") + " / " + (hasY ? "set" : "null"));
                return;
            }
            if (x == null || y == null)
            {
                // An emptied list is as good as none.
                if (!ReferenceEquals(x, y) && !((x ?? y) is ICollection left && left.Count == 0))
                    differences.Add(path + " " + (x == null ? "null" : "set") + " / " + (y == null ? "null" : "set"));
                return;
            }
            if (type.IsEnum || type == typeof(bool) || type == typeof(string))
            {
                if (!x.Equals(y)) differences.Add(path + " " + x + " / " + y);
                return;
            }
            if (type.IsPrimitive)
            {
                CompareNumber(Convert.ToDouble(x, CultureInfo.InvariantCulture),
                    Convert.ToDouble(y, CultureInfo.InvariantCulture), path, differences);
                return;
            }
            if (x is Quaternion qx)
            {
                // One never set is all zeros, which Unity measures as half a turn from itself.
                if (!qx.Equals((Quaternion)y) && Quaternion.Angle(qx, (Quaternion)y) > AngleToleranceDegrees) differences.Add(path + " " + x + " / " + y);
                return;
            }
            if (!type.IsValueType && !walk.Seen.Add(x)) return;
            if (x is IDictionary dx && y is IDictionary dy)
            {
                CompareDictionaries(dx, dy, path, walk, depth, differences);
                return;
            }
            if (x is IList ix && y is IList iy)
            {
                ix = walk.OfBuiltParts(ix);
                iy = walk.OfBuiltParts(iy);
                if (ix.Count != iy.Count)
                {
                    differences.Add(path + " count " + ix.Count + " / " + iy.Count);
                    return;
                }
                for (int i = 0; i < ix.Count; i++)
                    CompareManaged(ix[i], iy[i], path + "[" + i + "]", TypeOf(ix[i], iy[i]), walk, depth + 1, differences);
                return;
            }
            if (x is HashSet<uint> hx)
            {
                if (!hx.SetEquals((HashSet<uint>)y))
                    differences.Add(path + " set of " + hx.Count + " / " + ((HashSet<uint>)y).Count);
                return;
            }
            // Beyond the ghost's own types only plain vectors and colours are walked.
            bool own = type.Namespace != null && type.Namespace.StartsWith("Parsek", StringComparison.Ordinal)
                && !typeof(IPlaybackTrajectory).IsAssignableFrom(type);
            if (!own && !(type.IsValueType && type.Namespace == "UnityEngine")) return;
            foreach (FieldInfo f in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (NotCompared.Contains(f.Name)) continue;
                if (ReadOnlyWhile.TryGetValue(f.Name, out string flag) && IsOff(x, flag) && IsOff(y, flag)) continue;
                CompareManaged(f.GetValue(x), f.GetValue(y), path + "." + f.Name, f.FieldType, walk, depth + 1, differences);
            }
        }

        private static void CompareDictionaries(
            IDictionary x, IDictionary y, string path, Walk walk, int depth, List<string> differences)
        {
            int nx = walk.CountBuilt(x), ny = walk.CountBuilt(y);
            if (nx != ny) differences.Add(path + " count " + nx + " / " + ny);
            foreach (DictionaryEntry entry in x)
            {
                if (walk.IsOfALeftOutPart(entry.Key, null)) continue;
                string at = path + "[" + entry.Key + "]";
                if (!y.Contains(entry.Key))
                {
                    differences.Add(at + " present / missing");
                    continue;
                }
                object other = y[entry.Key];
                CompareManaged(entry.Value, other, at, TypeOf(entry.Value, other), walk, depth + 1, differences);
            }
        }

        private static Type TypeOf(object x, object y) => x?.GetType() ?? y?.GetType() ?? typeof(object);

        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceComparer Instance = new ReferenceComparer();
            bool IEqualityComparer<object>.Equals(object x, object y) => ReferenceEquals(x, y);
            int IEqualityComparer<object>.GetHashCode(object obj)
                => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }
    }
}
