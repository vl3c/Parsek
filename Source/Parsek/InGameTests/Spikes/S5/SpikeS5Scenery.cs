using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Parsek.InGameTests.Spikes
{
    // R0 spike branch only. Spike S5: copies of the KSC as inert scenery, each on its own
    // flattened ground. Armed by PARSEK_SPIKE=S5; the copies live only in this process.
    //
    // The copy is made under an INACTIVE holder, so no Awake runs on it: a DestructibleBuilding
    // would register itself by the stock id and hook the scene events (DestructibleBuilding.Awake
    // / Start), an UpgradeableFacility would enter ScenarioUpgradeableFacilities, and a second
    // SpaceCenter would destroy itself in Awake. Everything not on SpikeS5Policy's list is
    // removed before the copy is parented to the planet, so stock never sees it.
    internal static class SpikeS5Scenery
    {
        internal const string Id = "S5";
        internal static string Tag => SpikeArming.SpikeTag(Id);
        internal const string CopyPrefix = "ParsekSpikeS5Copy_";
        private const string DecalPrefix = "ParsekSpikeS5Ground_";

        internal static readonly List<Copy> Copies = new List<Copy>();
        internal static int DamageCalls, DemolishCalls;
        internal static double CloneMs = double.NaN, TerrainMs = double.NaN;

        internal sealed class Copy
        {
            internal SpikeSite Site;
            internal GameObject Root;
            internal PQSMod_MapDecalTangent Ground;
            internal int Renderers, Colliders, Removed, Upgraded, Leftover;
            internal long Triangles;
        }

        internal static void Apply(Harmony harmony)
        {
            SpikeS4Move.Sites = SpikeS4Math.ParseSites(Environment.GetEnvironmentVariable(SpikeS4Math.SitesEnvVar));
            Patch(harmony, "AddDamage", nameof(OnAddDamage), typeof(float));
            Patch(harmony, "Demolish", nameof(OnDemolish));
        }

        private static void Patch(Harmony harmony, string method, string prefix, params Type[] args)
        {
            MethodInfo target = AccessTools.Method(typeof(DestructibleBuilding), method, args);
            if (target == null)
            {
                ParsekLog.Warn(Tag, "hook missing: DestructibleBuilding." + method);
                return;
            }
            harmony.Patch(target, prefix: new HarmonyMethod(
                typeof(SpikeS5Scenery).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic)));
        }

        private static void OnAddDamage(DestructibleBuilding __instance, float d)
        {
            DamageCalls++;
            ParsekLog.Info(Tag, SpikeCheck.F("facility damage id={0} d={1} call={2}", __instance != null ? __instance.id : "?", d, DamageCalls));
        }

        private static void OnDemolish(DestructibleBuilding __instance)
        {
            DemolishCalls++;
            ParsekLog.Info(Tag, "facility demolish id=" + (__instance != null ? __instance.id : "?"));
        }

        /// <summary>
        /// Copies the KSC to every site and lays its ground. The terrain is restarted once at the
        /// end, as PSystemSetup.SetSpaceCentre does it, because PQS reads its mod list only then.
        /// </summary>
        internal static void Build(IList<SpikeSite> sites)
        {
            SpikeS4Move.StockState s = SpikeS4Move.Capture();
            InGameAssert.IsTrue(s != null, "KSC not found");
            InGameAssert.IsTrue(SpikeS4Move.Applied.Index == 0, "the KSC is moved; copies are taken from the stock KSC");
            InGameAssert.IsTrue(Copies.Count == 0, "copies already built");
            var holder = new GameObject("ParsekSpikeS5Holder");
            holder.SetActive(false);
            var watch = Stopwatch.StartNew();
            foreach (SpikeSite site in sites)
            {
                double before = watch.Elapsed.TotalMilliseconds;
                Copy c = BuildOne(s, site, holder.transform);
                Copies.Add(c);
                ParsekLog.Info(Tag, SpikeCheck.F(
                    "copy {0} ms={1:F1} renderers={2} colliders={3} triangles={4} removedComponents={5} raisedBuildings={6} leftoverScripts={7}",
                    site.Label, watch.Elapsed.TotalMilliseconds - before, c.Renderers, c.Colliders, c.Triangles, c.Removed,
                    c.Upgraded, c.Leftover));
            }
            CloneMs = watch.Elapsed.TotalMilliseconds;
            UnityEngine.Object.Destroy(holder);
            RestartTerrain();
        }

        internal static void RestartTerrain()
        {
            var watch = Stopwatch.StartNew();
            PSystemSetup.Instance.SetPQSActive(SpikeS4Move.Stock.Sphere);
            TerrainMs = watch.Elapsed.TotalMilliseconds;
            ParsekLog.Info(Tag, SpikeCheck.F("terrain restart ms={0:F1}", TerrainMs));
        }

        private static Copy BuildOne(SpikeS4Move.StockState s, SpikeSite site, Transform holder)
        {
            Transform city = s.City.transform;
            GameObject root = UnityEngine.Object.Instantiate(city.gameObject, holder, false);
            root.name = CopyPrefix + site.Label;
            var c = new Copy { Site = site, Root = root };

            // Same hierarchy, same order: transform i of the copy is transform i of the original.
            Transform[] from = city.GetComponentsInChildren<Transform>(true);
            Transform[] to = root.GetComponentsInChildren<Transform>(true);
            InGameAssert.IsTrue(from.Length == to.Length, "the copy's hierarchy differs from the original's");
            var map = new Dictionary<Transform, Transform>();
            for (int i = 0; i < from.Length; i++) map[from[i]] = to[i];
            foreach (Upgradeables.UpgradeableObject u in city.GetComponentsInChildren<Upgradeables.UpgradeableObject>(true))
                if (RaiseToTopLevel(u, map)) c.Upgraded++;

            c.Removed = Strip(root);
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.tag = "Untagged";
            c.Leftover = root.GetComponentsInChildren<MonoBehaviour>(true).Length;
            c.Colliders = root.GetComponentsInChildren<Collider>(true).Length;
            foreach (MeshRenderer _ in root.GetComponentsInChildren<MeshRenderer>(true)) c.Renderers++;
            foreach (MeshFilter f in root.GetComponentsInChildren<MeshFilter>(true))
                if (f.sharedMesh != null)
                    for (int i = 0; i < f.sharedMesh.subMeshCount; i++) c.Triangles += f.sharedMesh.GetIndexCount(i) / 3;

            SpikeMat3 q = SpikeS4Math.SiteRotation(SpikeS4Math.Stock, site);
            double dh = site.GroundHeight - SpikeS4Math.Stock.GroundHeight;
            Transform sphere = s.Sphere.transform;
            Vector3d p = q.Mul(city.localPosition);
            double[] r = q.ToQuaternion();
            root.transform.SetParent(sphere, false);
            root.transform.localPosition = SpikeS4Move.ToFloat(p + SpikeS4Math.Unit(p) * dh);
            root.transform.localRotation = new Quaternion((float)r[0], (float)r[1], (float)r[2], (float)r[3]) * city.localRotation;
            root.transform.localScale = city.localScale;
            root.SetActive(true);

            c.Ground = LayGround(s.Decals[0], site, q, dh, sphere);
            return c;
        }

        /// <summary>
        /// Swaps the copied current level for the top level's prefab at the same local pose
        /// (UpgradeLevel.Spawn does the same). False when the original already shows its top level.
        /// </summary>
        private static bool RaiseToTopLevel(Upgradeables.UpgradeableObject original, Dictionary<Transform, Transform> map)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            Type t = typeof(Upgradeables.UpgradeableObject);
            var levels = t.GetField("upgradeLevels", flags).GetValue(original) as Upgradeables.UpgradeableObject.UpgradeLevel[];
            var current = t.GetField("facilityTransform", flags).GetValue(original) as Transform;
            if (levels == null || levels.Length == 0 || current == null) return false;
            GameObject prefab = levels[levels.Length - 1].facilityPrefab;
            if (prefab == null) return false;
            if (original.FacilityLevel == levels.Length - 1 && levels[levels.Length - 1].Spawned) return false;
            if (!map.TryGetValue(current, out Transform old) || old == null) return false;
            GameObject top = UnityEngine.Object.Instantiate(prefab, old.parent, false);
            top.name = old.name;
            top.transform.localPosition = old.localPosition;
            top.transform.localRotation = old.localRotation;
            top.transform.localScale = old.localScale;
            UnityEngine.Object.DestroyImmediate(old.gameObject);
            return true;
        }

        // Several passes: Unity refuses to destroy a component another one requires.
        private static int Strip(GameObject root)
        {
            int removed = 0;
            for (int pass = 0; pass < 6; pass++)
            {
                int thisPass = 0;
                Component[] all = root.GetComponentsInChildren<Component>(true);
                for (int i = all.Length - 1; i >= 0; i--)
                {
                    Component c = all[i];
                    if (c == null) continue;
                    var col = c as Collider;
                    if (SpikeS5Policy.Keep(c.GetType().Name, col != null && col.isTrigger)) continue;
                    UnityEngine.Object.DestroyImmediate(c);
                    if (c == null) thisPass++;
                }
                removed += thisPass;
                if (thisPass == 0) break;
            }
            return removed;
        }

        private static PQSMod_MapDecalTangent LayGround(SpikeS4Move.DecalState stock, SpikeSite site, SpikeMat3 q, double dh, Transform sphere)
        {
            // Instantiating the stock decal's own object would also copy whatever else hangs on
            // it, so the new mod gets the stock mod's public fields and nothing more.
            var go = new GameObject(DecalPrefix + site.Label);
            go.transform.SetParent(sphere, false);
            var mod = go.AddComponent<PQSMod_MapDecalTangent>();
            foreach (FieldInfo f in typeof(PQSMod_MapDecalTangent).GetFields(BindingFlags.Instance | BindingFlags.Public))
                f.SetValue(mod, f.GetValue(stock.Mod));
            SpikeDecalPlacement p = SpikeS4Math.PlaceDecal(q, dh, stock.Position, stock.Angle, stock.AbsoluteOffset);
            mod.position = SpikeS4Move.ToFloat(p.Position);
            mod.angle = (float)p.Angle;
            mod.absoluteOffset = p.AbsoluteOffset;
            return mod;
        }

        internal static void SetShown(bool shown)
        {
            foreach (Copy c in Copies) if (c.Root != null) c.Root.SetActive(shown);
        }

        internal static void DestroyAll()
        {
            foreach (Copy c in Copies)
            {
                if (c.Root != null) UnityEngine.Object.DestroyImmediate(c.Root);
                if (c.Ground != null) UnityEngine.Object.DestroyImmediate(c.Ground.gameObject);
            }
            Copies.Clear();
            RestartTerrain();
        }

        /// <summary>The copy's counterpart of a stock KSC object, by its path under the city.</summary>
        internal static Transform Counterpart(Copy c, Transform stock)
        {
            string path = SpikeS4Probe.PathOf(stock, SpikeS4Move.Stock.City.transform);
            return c.Root.transform.Find(path);
        }
    }
}
