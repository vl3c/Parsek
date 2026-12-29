using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Parsek
{
    /// <summary>How a cable looks: the mod's own materials and measures.</summary>
    internal sealed class CableLook
    {
        internal Material rope, fitting;
        /// <summary>Half the thickness, or half the width of a flat strap; metres.</summary>
        internal float radius = 0.022f;
        /// <summary>Thickness as a share of the width; 1 is round.</summary>
        internal float aspect = 1f;
        internal float tilesPerMeter = 7f;
        /// <summary>The rope alone, with no collars; <see cref="fitting"/> is unset.</summary>
        internal bool bare;
    }

    /// <summary>
    /// The object that draws one replayed cable: a tube along the nodes of <see cref="CableShape"/> with
    /// a metal collar at each end, and a small plate where it is clipped to a hull.
    /// </summary>
    internal sealed class CableMesh
    {
        private const int Sides = 8;

        private readonly GameObject drawn;
        private readonly Mesh mesh;
        private readonly MeshRenderer renderer;
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector3> normals = new List<Vector3>();
        private readonly List<Vector4> tangents = new List<Vector4>();
        private readonly List<Vector2> uvs = new List<Vector2>();
        private readonly List<int> ropeTriangles = new List<int>();
        private readonly List<int> fittingTriangles = new List<int>();
        private CableLook look;

        internal CableMesh(string name)
        {
            // Layer 0, like the parts, with no collider: nothing can touch it.
            drawn = new GameObject(name);
            mesh = new Mesh { name = name };
            mesh.MarkDynamic();
            drawn.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = drawn.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.On;
        }

        internal bool Visible => drawn != null && drawn.activeSelf;

        internal void Hide()
        {
            if (drawn != null && drawn.activeSelf) drawn.SetActive(false);
        }

        internal void Destroy()
        {
            if (drawn != null) UnityEngine.Object.Destroy(drawn);
            if (mesh != null) UnityEngine.Object.Destroy(mesh);
        }

        /// <param name="origin">Where end A is; the nodes count from there.</param>
        internal void Show(Vector3 origin, Vector3[] nodes, int count, Vector3 dirA, Vector3 dirB, Vector3 upA,
            bool plateA, bool plateB, CableLook with)
        {
            if (drawn == null) return;
            if (!ReferenceEquals(look, with))
            {
                look = with;
                renderer.sharedMaterials = with.bare ? new[] { with.rope } : new[] { with.rope, with.fitting };
            }
            vertices.Clear();
            normals.Clear();
            tangents.Clear();
            uvs.Clear();
            ropeTriangles.Clear();
            fittingTriangles.Clear();

            AddRope(nodes, count, upA);
            if (!with.bare) AddFittings(nodes[count - 1], dirA, dirB, upA, plateA, plateB, with.radius);

            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTangents(tangents);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = with.bare ? 1 : 2;
            mesh.SetTriangles(ropeTriangles, 0);
            if (!with.bare) mesh.SetTriangles(fittingTriangles, 1);
            mesh.RecalculateBounds();
            drawn.transform.SetPositionAndRotation(origin, Quaternion.identity);
            if (!drawn.activeSelf) drawn.SetActive(true);
        }

        private void AddFittings(Vector3 b, Vector3 dirA, Vector3 dirB, Vector3 upA, bool plateA, bool plateB, float r)
        {
            float collar = Math.Max(0.05f, r * 3f);
            AddCylinder(dirA * -0.01f, dirA * collar, r * 1.75f, upA);
            AddCylinder(b + dirB * collar, b - dirB * 0.005f, r * 1.75f, CableShape.Perpendicular(dirB));
            if (plateA) AddCylinder(dirA * -0.004f, dirA * 0.012f, r * 3.4f, upA);
            if (plateB) AddCylinder(b + dirB * 0.012f, b - dirB * 0.004f, r * 3.4f, CableShape.Perpendicular(dirB));
        }

        private void AddRope(Vector3[] nodes, int count, Vector3 upA)
        {
            Vector3 n = upA;
            float arc = 0f;
            for (int i = 0; i < count; i++)
            {
                if (i > 0) arc += (nodes[i] - nodes[i - 1]).magnitude;
                Vector3 t = nodes[Math.Min(i + 1, count - 1)] - nodes[Math.Max(i - 1, 0)];
                t = t.sqrMagnitude > 1e-10f ? t.normalized : Vector3.up;
                // The ring's first direction goes along from node to node, so the texture does not twist.
                n -= t * CableShape.Dot(n, t);
                n = n.sqrMagnitude > 1e-6f ? n.normalized : CableShape.Perpendicular(t);
                Vector3 across = CableShape.Cross(t, n);
                for (int s = 0; s <= Sides; s++)
                {
                    double angle = 2.0 * Math.PI * s / Sides;
                    float co = (float)Math.Cos(angle), si = (float)Math.Sin(angle);
                    vertices.Add(nodes[i] + (n * co + across * (si * look.aspect)) * look.radius);
                    normals.Add((n * (co * look.aspect) + across * si).normalized);
                    Vector3 around = (across * (co * look.aspect) - n * si).normalized;
                    tangents.Add(new Vector4(around.x, around.y, around.z, 1f));
                    uvs.Add(new Vector2(s / (float)Sides, arc * look.tilesPerMeter));
                }
            }
            AddWalls(ropeTriangles, 0, count - 1, Sides);
        }

        private void AddCylinder(Vector3 from, Vector3 to, float radius, Vector3 up)
        {
            Vector3 axis = (to - from).normalized;
            Vector3 n = up - axis * CableShape.Dot(up, axis);
            n = n.sqrMagnitude > 1e-6f ? n.normalized : CableShape.Perpendicular(axis);
            Vector3 across = CableShape.Cross(axis, n);
            int first = vertices.Count;
            for (int ring = 0; ring < 4; ring++)
            {
                // Two rings for the wall, one for each cap, whose light falls the other way.
                Vector3 centre = ring == 0 || ring == 2 ? from : to;
                for (int s = 0; s <= Sides; s++)
                {
                    double angle = 2.0 * Math.PI * s / Sides;
                    Vector3 out1 = n * (float)Math.Cos(angle) + across * (float)Math.Sin(angle);
                    vertices.Add(centre + out1 * radius);
                    normals.Add(ring < 2 ? out1 : ring == 2 ? -axis : axis);
                    tangents.Add(new Vector4(axis.x, axis.y, axis.z, 1f));
                    uvs.Add(Vector2.zero);
                }
            }
            AddWalls(fittingTriangles, first, 1, Sides);
            int capFrom = first + 2 * (Sides + 1), capTo = capFrom + Sides + 1;
            for (int s = 1; s < Sides - 1; s++)
            {
                fittingTriangles.Add(capFrom);
                fittingTriangles.Add(capFrom + s + 1);
                fittingTriangles.Add(capFrom + s);
                fittingTriangles.Add(capTo);
                fittingTriangles.Add(capTo + s);
                fittingTriangles.Add(capTo + s + 1);
            }
        }

        // Unity's front faces are clockwise.
        private static void AddWalls(List<int> triangles, int first, int rows, int sides)
        {
            for (int row = 0; row < rows; row++)
            {
                int r0 = first + row * (sides + 1), r1 = r0 + sides + 1;
                for (int s = 0; s < sides; s++)
                {
                    triangles.Add(r0 + s);
                    triangles.Add(r0 + s + 1);
                    triangles.Add(r1 + s);
                    triangles.Add(r0 + s + 1);
                    triangles.Add(r1 + s + 1);
                    triangles.Add(r1 + s);
                }
            }
        }
    }
}
