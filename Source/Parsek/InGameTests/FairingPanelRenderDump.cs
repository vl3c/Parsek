using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Diagnostic for todo GHOST-FAIRING-OPEN-TOP-SEAM: lays the render state of every live
    /// fairing panel beside the ghost panel built for the same slot (stock SetupPanelArray
    /// order on both sides) and logs what differs. Per panel it reads the renderer flags, the
    /// per-renderer property block, the material (shader, keywords, render queue, every shader
    /// property including each texture's object, size, wrap, filter, mip and scale / offset)
    /// and the mesh (digests of vertices, normals, tangents, uv, uv2, colours and triangles,
    /// plus the first differing vertex of a channel whose digests differ). Report-only: it
    /// adds no failure, so the FGV-1 lane's tally is unchanged and the log line is the evidence.
    /// </summary>
    internal static class FairingPanelRenderDump
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        internal const int Decimals = 4;

        /// <summary>Keys that name an object rather than describe its look: the ghost's shared
        /// material has its own name and instance, by design.</summary>
        internal static readonly string[] IdentityOnlyKeys = { "mat.name", "mat.id" };

        private static readonly string[] MeshChannels =
            { "mesh.vertices", "mesh.normals", "mesh.tangents", "mesh.uv", "mesh.uv2", "mesh.colors" };

        /// <summary>The live part's panel renderers in stock's Panels order.</summary>
        internal static List<Renderer> RealPanelRenderers(Part fairingPart)
        {
            var list = new List<Renderer>();
            ModuleProceduralFairing f = fairingPart != null
                ? fairingPart.FindModuleImplementing<ModuleProceduralFairing>() : null;
            if (f == null || f.Panels == null) return list;
            for (int i = 0; i < f.Panels.Count; i++)
            {
                GameObject go = f.Panels[i] != null ? f.Panels[i].go : null;
                Renderer r = go != null ? go.GetComponent<MeshRenderer>() : null;
                if (r != null) list.Add(r);
            }
            return list;
        }

        /// <summary>The ghost shell's panel renderers in spawn (hierarchy) order.</summary>
        internal static List<Renderer> GhostPanelRenderers(GameObject shell)
        {
            var list = new List<Renderer>();
            if (shell == null) return list;
            MeshRenderer[] all = shell.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < all.Length; i++) list.Add(all[i]);
            return list;
        }

        /// <summary>Logs one line per panel pair (bounded: a fairing has at most a few dozen
        /// panels), the whole field set of the first pair, and one summary line.</summary>
        internal static void Log(string tag, string label, IList<Renderer> real, IList<Renderer> ghost)
        {
            int n = Math.Min(real.Count, ghost.Count);
            int identical = 0;
            var ignored = new HashSet<string>(IdentityOnlyKeys);
            for (int i = 0; i < n; i++)
            {
                var realArrays = new Dictionary<string, float[]>();
                var ghostArrays = new Dictionary<string, float[]>();
                Dictionary<string, string> rf = Collect(real[i], realArrays);
                Dictionary<string, string> gf = Collect(ghost[i], ghostArrays);
                if (i == 0)
                {
                    ParsekLog.Info(tag, $"{label}: panel render dump panel=0 real {FairingGhostVisualMath.FormatFields(rf)}");
                    ParsekLog.Info(tag, $"{label}: panel render dump panel=0 ghost {FairingGhostVisualMath.FormatFields(gf)}");
                }
                List<string> diffs = FairingGhostVisualMath.PanelFieldDiffs(rf, gf, ignored);
                if (diffs.Count == 0) identical++;
                ParsekLog.Info(tag, $"{label}: panel render diff panel={i.ToString(IC)} differing={diffs.Count.ToString(IC)} " +
                    $"[{DescribeDiffs(diffs, rf, gf, realArrays, ghostArrays)}]");
            }
            ParsekLog.Info(tag, $"{label}: panel render dump realPanels={real.Count.ToString(IC)} " +
                $"ghostPanels={ghost.Count.ToString(IC)} identical={identical.ToString(IC)}/{n.ToString(IC)} " +
                $"realMaterials={DistinctMaterials(real).ToString(IC)} ghostMaterials={DistinctMaterials(ghost).ToString(IC)}");
        }

        private static string DescribeDiffs(List<string> diffs, Dictionary<string, string> rf, Dictionary<string, string> gf,
            Dictionary<string, float[]> realArrays, Dictionary<string, float[]> ghostArrays)
        {
            var parts = new List<string>();
            for (int k = 0; k < diffs.Count; k++)
            {
                string key = diffs[k];
                rf.TryGetValue(key, out string rv);
                gf.TryGetValue(key, out string gv);
                string text = key + ": real=" + (rv ?? "<absent>") + " ghost=" + (gv ?? "<absent>");
                realArrays.TryGetValue(key, out float[] ra);
                ghostArrays.TryGetValue(key, out float[] ga);
                if (ra != null && ga != null)
                    text += " " + DescribeFirstDifference(key, ra, ga);
                parts.Add(text);
            }
            return string.Join("; ", parts.ToArray());
        }

        private static string DescribeFirstDifference(string key, float[] a, float[] b)
        {
            int width = ChannelWidth(key);
            int at = FairingGhostVisualMath.FirstDifferenceIndex(a, b, Decimals);
            if (at < 0) return "firstDiff=none";
            int vertex = at / width;
            return $"firstDiffVertex={vertex.ToString(IC)} real=({Slice(a, vertex, width)}) ghost=({Slice(b, vertex, width)})";
        }

        private static int ChannelWidth(string key)
        {
            switch (key)
            {
                case "mesh.uv":
                case "mesh.uv2": return 2;
                case "mesh.tangents":
                case "mesh.colors": return 4;
                default: return 3;
            }
        }

        private static string Slice(float[] a, int vertex, int width)
        {
            var s = new List<string>();
            for (int c = 0; c < width; c++)
            {
                int i = vertex * width + c;
                s.Add(i < a.Length ? a[i].ToString("0.#####", IC) : "-");
            }
            return string.Join(",", s.ToArray());
        }

        private static int DistinctMaterials(IList<Renderer> rs)
        {
            var seen = new HashSet<int>();
            for (int i = 0; i < rs.Count; i++)
                if (rs[i] != null && rs[i].sharedMaterial != null) seen.Add(rs[i].sharedMaterial.GetInstanceID());
            return seen.Count;
        }

        /// <summary>Every field the dump compares for one panel renderer; the mesh channels'
        /// raw values go to <paramref name="arrays"/> under the same keys as their digests.</summary>
        internal static Dictionary<string, string> Collect(Renderer r, Dictionary<string, float[]> arrays)
        {
            var f = new Dictionary<string, string>(StringComparer.Ordinal);
            if (r == null) { f["renderer"] = "null"; return f; }
            Transform t = r.transform;
            f["go.layer"] = r.gameObject.layer.ToString(IC);
            f["go.activeInHierarchy"] = r.gameObject.activeInHierarchy ? "1" : "0";
            f["tf.localPosition"] = Vec(t.localPosition);
            f["tf.localRotation"] = Vec(t.localRotation.eulerAngles);
            f["tf.localScale"] = Vec(t.localScale);
            f["r.enabled"] = r.enabled ? "1" : "0";
            f["r.shadowCasting"] = r.shadowCastingMode.ToString();
            f["r.receiveShadows"] = r.receiveShadows ? "1" : "0";
            f["r.reflectionProbes"] = r.reflectionProbeUsage.ToString();
            f["r.lightProbes"] = r.lightProbeUsage.ToString();
            f["r.staticBatch"] = r.isPartOfStaticBatch ? "1" : "0";
            f["r.materialCount"] = r.sharedMaterials != null ? r.sharedMaterials.Length.ToString(IC) : "0";
            Material m = r.sharedMaterial;
            CollectMaterial(m, f);
            CollectPropertyBlock(r, m != null ? m.shader : null, f);
            MeshFilter mf = r.GetComponent<MeshFilter>();
            CollectMesh(mf != null ? mf.sharedMesh : null, f, arrays);
            return f;
        }

        private static void CollectMaterial(Material m, Dictionary<string, string> f)
        {
            if (m == null) { f["mat"] = "null"; return; }
            f["mat.name"] = m.name;
            f["mat.id"] = m.GetInstanceID().ToString(IC);
            f["mat.shader"] = m.shader != null ? m.shader.name : "null";
            f["mat.renderQueue"] = m.renderQueue.ToString(IC);
            f["mat.passCount"] = m.passCount.ToString(IC);
            f["mat.instancing"] = m.enableInstancing ? "1" : "0";
            f["mat.gi"] = m.globalIlluminationFlags.ToString();
            string[] kw = m.shaderKeywords ?? new string[0];
            Array.Sort(kw, StringComparer.Ordinal);
            f["mat.keywords"] = string.Join("|", kw);
            Shader s = m.shader;
            if (s == null) return;
            int count = s.GetPropertyCount();
            for (int i = 0; i < count; i++)
            {
                string name = s.GetPropertyName(i);
                string key = "mat." + name;
                switch (s.GetPropertyType(i))
                {
                    case UnityEngine.Rendering.ShaderPropertyType.Color: f[key] = Col(m.GetColor(name)); break;
                    case UnityEngine.Rendering.ShaderPropertyType.Vector: f[key] = Vec4(m.GetVector(name)); break;
                    case UnityEngine.Rendering.ShaderPropertyType.Float:
                    case UnityEngine.Rendering.ShaderPropertyType.Range: f[key] = Num(m.GetFloat(name)); break;
                    case UnityEngine.Rendering.ShaderPropertyType.Texture:
                        f[key] = Tex(m.GetTexture(name)) + " st=" + Vec2(m.GetTextureScale(name)) + "/" + Vec2(m.GetTextureOffset(name));
                        break;
                }
            }
        }

        private static void CollectPropertyBlock(Renderer r, Shader s, Dictionary<string, string> f)
        {
            bool has = r.HasPropertyBlock();
            f["mpb.has"] = has ? "1" : "0";
            if (!has || s == null) return;
            var block = new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            f["mpb.empty"] = block.isEmpty ? "1" : "0";
            if (block.isEmpty) return;
            // MaterialPropertyBlock has no HasProperty on this Unity: an unset property reads
            // its default (0, zero vector, null), so both sides read the same set of names.
            int count = s.GetPropertyCount();
            for (int i = 0; i < count; i++)
            {
                int id = s.GetPropertyNameId(i);
                string key = "mpb." + s.GetPropertyName(i);
                switch (s.GetPropertyType(i))
                {
                    case UnityEngine.Rendering.ShaderPropertyType.Color:
                    case UnityEngine.Rendering.ShaderPropertyType.Vector: f[key] = Vec4(block.GetVector(id)); break;
                    case UnityEngine.Rendering.ShaderPropertyType.Float:
                    case UnityEngine.Rendering.ShaderPropertyType.Range: f[key] = Num(block.GetFloat(id)); break;
                    case UnityEngine.Rendering.ShaderPropertyType.Texture: f[key] = Tex(block.GetTexture(id)); break;
                }
            }
            // KSP's per-part properties, read whether or not the shader declares them.
            string[] partProps = { "_Opacity", "_RimFalloff", "_RimColor", "_TemperatureColor", "_BurnColor", "_UnderwaterFogFactor" };
            for (int i = 0; i < partProps.Length; i++)
                f["mpb.part." + partProps[i]] = Vec4(block.GetVector(partProps[i]));
        }

        private static void CollectMesh(Mesh mesh, Dictionary<string, string> f, Dictionary<string, float[]> arrays)
        {
            if (mesh == null) { f["mesh"] = "null"; return; }
            f["mesh.readable"] = mesh.isReadable ? "1" : "0";
            f["mesh.vertexCount"] = mesh.vertexCount.ToString(IC);
            f["mesh.subMeshCount"] = mesh.subMeshCount.ToString(IC);
            f["mesh.bounds"] = Vec(mesh.bounds.center) + "+" + Vec(mesh.bounds.extents);
            if (!mesh.isReadable) return;
            Put(f, arrays, "mesh.vertices", Flatten(mesh.vertices));
            Put(f, arrays, "mesh.normals", Flatten(mesh.normals));
            Put(f, arrays, "mesh.tangents", Flatten(mesh.tangents));
            Put(f, arrays, "mesh.uv", Flatten(mesh.uv));
            Put(f, arrays, "mesh.uv2", Flatten(mesh.uv2));
            Put(f, arrays, "mesh.colors", Flatten(mesh.colors));
            int[] tris = mesh.triangles;
            var tf = new float[tris.Length];
            for (int i = 0; i < tris.Length; i++) tf[i] = tris[i];
            f["mesh.triangles"] = FairingGhostVisualMath.DigestFloats(tf, 0);
        }

        private static void Put(Dictionary<string, string> f, Dictionary<string, float[]> arrays, string key, float[] values)
        {
            f[key] = FairingGhostVisualMath.DigestFloats(values, Decimals);
            arrays[key] = values;
        }

        private static float[] Flatten(Vector3[] v)
        {
            if (v == null) return new float[0];
            var a = new float[v.Length * 3];
            for (int i = 0; i < v.Length; i++) { a[i * 3] = v[i].x; a[i * 3 + 1] = v[i].y; a[i * 3 + 2] = v[i].z; }
            return a;
        }

        private static float[] Flatten(Vector4[] v)
        {
            if (v == null) return new float[0];
            var a = new float[v.Length * 4];
            for (int i = 0; i < v.Length; i++) { a[i * 4] = v[i].x; a[i * 4 + 1] = v[i].y; a[i * 4 + 2] = v[i].z; a[i * 4 + 3] = v[i].w; }
            return a;
        }

        private static float[] Flatten(Vector2[] v)
        {
            if (v == null) return new float[0];
            var a = new float[v.Length * 2];
            for (int i = 0; i < v.Length; i++) { a[i * 2] = v[i].x; a[i * 2 + 1] = v[i].y; }
            return a;
        }

        private static float[] Flatten(Color[] v)
        {
            if (v == null) return new float[0];
            var a = new float[v.Length * 4];
            for (int i = 0; i < v.Length; i++) { a[i * 4] = v[i].r; a[i * 4 + 1] = v[i].g; a[i * 4 + 2] = v[i].b; a[i * 4 + 3] = v[i].a; }
            return a;
        }

        private static string Tex(Texture t)
        {
            if (t == null) return "null";
            string s = t.name + "#" + t.GetInstanceID().ToString(IC) + " " + t.GetType().Name + " " +
                t.width.ToString(IC) + "x" + t.height.ToString(IC) +
                " wrap=" + t.wrapModeU + "/" + t.wrapModeV + " filter=" + t.filterMode +
                " aniso=" + t.anisoLevel.ToString(IC) + " bias=" + Num(t.mipMapBias);
            var t2 = t as Texture2D;
            if (t2 != null) s += " fmt=" + t2.format + " mips=" + t2.mipmapCount.ToString(IC);
            return s;
        }

        private static string Num(float v) => v.ToString("0.####", IC);
        private static string Vec2(Vector2 v) => Num(v.x) + "," + Num(v.y);
        private static string Vec(Vector3 v) => Num(v.x) + "," + Num(v.y) + "," + Num(v.z);
        private static string Vec4(Vector4 v) => Num(v.x) + "," + Num(v.y) + "," + Num(v.z) + "," + Num(v.w);
        private static string Col(Color c) => Num(c.r) + "," + Num(c.g) + "," + Num(c.b) + "," + Num(c.a);
    }
}
