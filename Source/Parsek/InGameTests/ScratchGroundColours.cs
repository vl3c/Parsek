using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Parsek.InGameTests
{
    /// <summary>Scratch flight branch only, never merged (R2-16): which materials the space center's grass
    /// plates have, and the colour of the natural ground at each site. Changes nothing.</summary>
    public class ScratchGroundColours
    {
        private const string Tag = "ScratchGround";

        [InGameTest(Category = "ScratchGround", Scene = GameScenes.SPACECENTER, Description = "Writes the materials and the ground's colours.")]
        public void Dump()
        {
            CelestialBody world = FlightGlobals.GetHomeBody();
            PQS sphere = world.pqsController;
            foreach (SiteRow site in SiteTable.Get(RaceFormat.SiteTableKerbinEquator1))
                foreach (double north in new[] { 0.0, 0.05, -0.12, -0.9 })
                    foreach (double east in new[] { 0.0, 0.12, 1.1 })
                        ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture, "ground slot={0} north={1} east={2} colour={3}",
                            site.Slot, north, east, Colour(sphere, world, site.CentreLatitude + north, site.CentreLongitude + east)));

            var seen = new Dictionary<Material, List<Renderer>>();
            foreach (PQSCity city in sphere.GetComponentsInChildren<PQSCity>(true).Where(c => c.name == "KSC"))
                foreach (Renderer r in city.GetComponentsInChildren<Renderer>(true))
                    foreach (Material m in r.sharedMaterials.Where(m => m != null))
                    {
                        if (!seen.TryGetValue(m, out List<Renderer> users))
                            seen[m] = users = new List<Renderer>();
                        users.Add(r);
                    }
            ParsekLog.Info(Tag, "materials=" + seen.Count);
            foreach (KeyValuePair<Material, List<Renderer>> pair in seen.OrderBy(p => p.Key.shader.name + p.Key.name, StringComparer.Ordinal))
            {
                Renderer widest = pair.Value.OrderByDescending(r => r.bounds.size.x * r.bounds.size.z).First();
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "material name='{0}' shader='{1}' used={2} active={3} widest={4:F0}x{5:F0} at={6} {7}", pair.Key.name, pair.Key.shader.name,
                    pair.Value.Count, pair.Value.Count(r => r.enabled && r.gameObject.activeInHierarchy),
                    widest.bounds.size.x, widest.bounds.size.z, Path(widest.transform), Properties(pair.Key)));
            }
        }

        // What stock does for one vertex (PQS.BuildVertex), the way its map maker asks for it.
        private static Color Colour(PQS sphere, CelestialBody world, double latitude, double longitude)
        {
            var data = new PQS.VertexBuildData
            {
                directionFromCenter = world.GetRelSurfaceNVector(latitude, longitude),
                vertHeight = sphere.radius,
            };
            bool maps = sphere.isBuildingMaps, fake = sphere.isFakeBuild;
            sphere.isBuildingMaps = true;
            sphere.isFakeBuild = true;
            try
            {
                PQSMod[] mods = sphere.GetComponentsInChildren<PQSMod>(true).Where(m => m.modEnabled && m.sphere == sphere)
                    .OrderBy(m => m.order).ToArray();
                foreach (PQSMod mod in mods)
                    mod.OnVertexBuildHeight(data);
                foreach (PQSMod mod in mods)
                    mod.OnVertexBuild(data);
            }
            finally
            {
                sphere.isBuildingMaps = maps;
                sphere.isFakeBuild = fake;
            }
            return data.vertColor;
        }

        private static string Path(Transform t)
        {
            var parts = new List<string>();
            for (; t != null && t.GetComponent<PQSCity>() == null; t = t.parent)
                parts.Insert(0, t.name);
            return string.Join("/", parts.ToArray()).Replace(' ', '_');
        }

        private static string Properties(Material m)
        {
            var text = new StringBuilder();
            for (int i = 0; i < m.shader.GetPropertyCount(); i++)
            {
                string name = m.shader.GetPropertyName(i);
                text.Append(name).Append('=');
                switch (m.shader.GetPropertyType(i))
                {
                    case ShaderPropertyType.Color: text.Append(m.GetColor(name)); break;
                    case ShaderPropertyType.Vector: text.Append(m.GetVector(name)); break;
                    case ShaderPropertyType.Texture:
                        Texture texture = m.GetTexture(name);
                        text.Append(texture == null ? "none" : texture.name); break;
                    default: text.Append(m.GetFloat(name).ToString("R", CultureInfo.InvariantCulture)); break;
                }
                text.Append(' ');
            }
            return text.ToString();
        }
    }
}
