using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Pure linear blend skinning (design-part-ghost-parity.md H.2, "Skinned pieces in the
    /// motion rows"): what Unity's skinning computes from a mesh, its bone weights and each
    /// bone's skin matrix (<c>bone.localToWorldMatrix * bindpose</c>), in world space. No Unity
    /// call beyond the managed Vector / Matrix arithmetic.
    /// </summary>
    internal static class PartParitySkinMath
    {
        /// <summary>
        /// Skins every vertex: position <c>sum w_i * M_i.MultiplyPoint3x4(v)</c>, normal and
        /// tangent direction <c>sum w_i * M_i.MultiplyVector(n)</c> renormalised (the tangent
        /// keeps its handedness <c>w</c>). A vertex with no weight, or a bone index out of
        /// range, keeps the first matrix's transform of it (Unity's own fallback for a weight
        /// of zero is the bind pose under bone 0). <paramref name="normals"/> and
        /// <paramref name="tangents"/> may be null or shorter than the vertices (then left out).
        /// </summary>
        internal static void Skin(IList<Vector3> vertices, IList<Vector3> normals, IList<Vector4> tangents,
            IList<BoneWeight> weights, IList<Matrix4x4> skin,
            Vector3[] outVertices, Vector3[] outNormals, Vector4[] outTangents)
        {
            if (vertices == null || outVertices == null || skin == null || skin.Count == 0) return;
            int n = Math.Min(vertices.Count, outVertices.Length);
            bool doN = normals != null && outNormals != null && normals.Count >= n && outNormals.Length >= n;
            bool doT = tangents != null && outTangents != null && tangents.Count >= n && outTangents.Length >= n;
            for (int i = 0; i < n; i++)
            {
                BoneWeight w = weights != null && i < weights.Count ? weights[i] : default(BoneWeight);
                Vector3 v = vertices[i];
                Vector3 p = Vector3.zero, nr = Vector3.zero, tg = Vector3.zero;
                float total = 0f;
                Accumulate(skin, w.boneIndex0, w.weight0, v, doN ? normals[i] : Vector3.zero, doT ? (Vector3)tangents[i] : Vector3.zero, ref p, ref nr, ref tg, ref total);
                Accumulate(skin, w.boneIndex1, w.weight1, v, doN ? normals[i] : Vector3.zero, doT ? (Vector3)tangents[i] : Vector3.zero, ref p, ref nr, ref tg, ref total);
                Accumulate(skin, w.boneIndex2, w.weight2, v, doN ? normals[i] : Vector3.zero, doT ? (Vector3)tangents[i] : Vector3.zero, ref p, ref nr, ref tg, ref total);
                Accumulate(skin, w.boneIndex3, w.weight3, v, doN ? normals[i] : Vector3.zero, doT ? (Vector3)tangents[i] : Vector3.zero, ref p, ref nr, ref tg, ref total);
                if (total <= 0f)
                {
                    p = skin[0].MultiplyPoint3x4(v);
                    if (doN) nr = skin[0].MultiplyVector(normals[i]);
                    if (doT) tg = skin[0].MultiplyVector(tangents[i]);
                }
                else if (Math.Abs(total - 1f) > 1e-6f)
                {
                    p /= total;
                }
                outVertices[i] = p;
                if (doN) outNormals[i] = Normalized(nr);
                if (doT)
                {
                    Vector3 t = Normalized(tg);
                    outTangents[i] = new Vector4(t.x, t.y, t.z, tangents[i].w);
                }
            }
        }

        private static void Accumulate(IList<Matrix4x4> skin, int bone, float weight, Vector3 v, Vector3 n, Vector3 t,
            ref Vector3 p, ref Vector3 nr, ref Vector3 tg, ref float total)
        {
            if (weight <= 0f || bone < 0 || bone >= skin.Count) return;
            Matrix4x4 m = skin[bone];
            p += m.MultiplyPoint3x4(v) * weight;
            nr += m.MultiplyVector(n) * weight;
            tg += m.MultiplyVector(t) * weight;
            total += weight;
        }

        private static Vector3 Normalized(Vector3 v)
        {
            float mag = (float)Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
            return mag > 1e-12f ? v / mag : v;
        }

        /// <summary>The skin matrices: <c>bone.localToWorld * bindpose</c> per bone; a
        /// renderer with no bones skins rigidly under its own transform (one matrix).</summary>
        internal static Matrix4x4[] SkinMatrices(IList<Matrix4x4> boneLocalToWorld, IList<Matrix4x4> bindposes,
            Matrix4x4 rendererLocalToWorld)
        {
            int bones = boneLocalToWorld != null ? boneLocalToWorld.Count : 0;
            if (bones == 0) return new[] { rendererLocalToWorld };
            var m = new Matrix4x4[bones];
            for (int i = 0; i < bones; i++)
            {
                Matrix4x4 bind = bindposes != null && i < bindposes.Count ? bindposes[i] : Matrix4x4.identity;
                m[i] = boneLocalToWorld[i] * bind;
            }
            return m;
        }
    }

    /// <summary>
    /// The render ghost's skinned pieces, baked per pose (design H.2, "Skinned pieces in the
    /// motion rows"). Unity skins a <see cref="SkinnedMeshRenderer"/> once per frame, before
    /// that frame's cameras render; the motion render poses the ghost at every frame's UT and
    /// photographs each pose inside one Unity frame (the live wave cannot yield there), so a
    /// skinned piece showed the pose of its last skinning (a ghost built this frame: never
    /// skinned, the bind pose) in every frame (triage M10). Each skinned renderer of the shown
    /// side gets a proxy <see cref="MeshRenderer"/> at the world origin whose mesh is the
    /// skinned mesh of the current pose, computed on the CPU from the bones' transforms
    /// (<see cref="PartParitySkinMath"/>); the shot shows the proxy in its renderer's place.
    /// A renderer whose mesh is not readable keeps itself (counted in <see cref="Unbaked"/>).
    /// </summary>
    internal sealed class PartParitySkinBake : IDisposable
    {
        private sealed class Entry
        {
            internal SkinnedMeshRenderer Source;
            internal GameObject Go;
            internal MeshRenderer Proxy;
            internal Mesh Mesh;
            internal Vector3[] Vertices;
            internal Vector3[] Normals;
            internal Vector4[] Tangents;
            internal BoneWeight[] Weights;
            internal Matrix4x4[] Bindposes;
            internal Vector3[] OutVertices;
            internal Vector3[] OutNormals;
            internal Vector4[] OutTangents;
        }

        private readonly List<Entry> entries = new List<Entry>();
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

        /// <summary>The shown side with each baked skinned renderer replaced by its proxy.</summary>
        internal readonly List<Renderer> Shown = new List<Renderer>();

        /// <summary>The proxies (added to the capture's <c>all</c> list).</summary>
        internal readonly List<Renderer> Proxies = new List<Renderer>();

        internal int Baked => entries.Count;
        internal int Unbaked { get; private set; }

        internal PartParitySkinBake(IList<Renderer> shown, string name)
        {
            if (shown == null) return;
            foreach (Renderer r in shown)
            {
                var smr = r as SkinnedMeshRenderer;
                Entry e = smr != null ? TryEntry(smr, name) : null;
                if (smr != null && e == null) Unbaked++;
                if (e == null) { Shown.Add(r); continue; }
                entries.Add(e);
                Shown.Add(e.Proxy);
                Proxies.Add(e.Proxy);
            }
        }

        private static Entry TryEntry(SkinnedMeshRenderer smr, string name)
        {
            Mesh src = smr.sharedMesh;
            if (src == null || !src.isReadable) return null;
            var e = new Entry { Source = smr };
            e.Vertices = src.vertices;
            e.Normals = src.normals;
            e.Tangents = src.tangents;
            e.Weights = src.boneWeights;
            e.Bindposes = src.bindposes;
            if (e.Vertices == null || e.Vertices.Length == 0) return null;
            e.OutVertices = new Vector3[e.Vertices.Length];
            e.OutNormals = e.Normals != null && e.Normals.Length == e.Vertices.Length ? new Vector3[e.Vertices.Length] : null;
            e.OutTangents = e.Tangents != null && e.Tangents.Length == e.Vertices.Length ? new Vector4[e.Vertices.Length] : null;
            e.Mesh = UnityEngine.Object.Instantiate(src);
            e.Mesh.name = src.name + "_partParitySkin";
            e.Go = new GameObject(name + "_skin_" + smr.name);
            e.Go.layer = smr.gameObject.layer;
            e.Go.AddComponent<MeshFilter>().sharedMesh = e.Mesh;
            e.Proxy = e.Go.AddComponent<MeshRenderer>();
            e.Proxy.sharedMaterials = smr.sharedMaterials;
            e.Proxy.shadowCastingMode = smr.shadowCastingMode;
            e.Proxy.receiveShadows = smr.receiveShadows;
            return e;
        }

        /// <summary>Skins every proxy at the bones' current pose and copies each source's
        /// visibility, render-off flag, materials and property block.</summary>
        internal void Refresh()
        {
            foreach (Entry e in entries)
            {
                SkinnedMeshRenderer s = e.Source;
                if (s == null || e.Proxy == null) continue;
                Transform[] bones = s.bones;
                var boneMats = new List<Matrix4x4>();
                bool bonesOk = bones != null && bones.Length > 0;
                if (bonesOk)
                    foreach (Transform b in bones)
                    {
                        if (b == null) { bonesOk = false; break; }
                        boneMats.Add(b.localToWorldMatrix);
                    }
                if (!bonesOk) boneMats.Clear();
                Matrix4x4[] skin = PartParitySkinMath.SkinMatrices(boneMats, e.Bindposes, s.transform.localToWorldMatrix);
                PartParitySkinMath.Skin(e.Vertices, e.Normals, e.Tangents, bonesOk ? e.Weights : null, skin,
                    e.OutVertices, e.OutNormals, e.OutTangents);
                e.Go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                e.Go.transform.localScale = Vector3.one;
                e.Mesh.vertices = e.OutVertices;
                if (e.OutNormals != null) e.Mesh.normals = e.OutNormals;
                if (e.OutTangents != null) e.Mesh.tangents = e.OutTangents;
                e.Mesh.RecalculateBounds();
                e.Go.layer = s.gameObject.layer;
                e.Proxy.sharedMaterials = s.sharedMaterials;
                s.GetPropertyBlock(block);
                e.Proxy.SetPropertyBlock(block);
                e.Proxy.enabled = s.enabled && s.gameObject.activeInHierarchy;
                e.Proxy.forceRenderingOff = s.forceRenderingOff;
            }
        }

        public void Dispose()
        {
            foreach (Entry e in entries)
            {
                if (e.Go != null) UnityEngine.Object.DestroyImmediate(e.Go);
                if (e.Mesh != null) UnityEngine.Object.DestroyImmediate(e.Mesh);
            }
            entries.Clear();
        }

        internal string Describe()
            => "baked=" + Baked.ToString(CultureInfo.InvariantCulture) + " unbaked=" + Unbaked.ToString(CultureInfo.InvariantCulture);
    }
}
