using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A space center as scenery at a race's other sites (design 7.3): the KSC's look at its top level,
    /// solid, and nothing else. No stock list knows it, a craft on it is not at the KSC, and it cannot be
    /// clicked, damaged or upgraded.
    /// </summary>
    internal static class RaceScenery
    {
        private const string Tag = "RaceSites";
        internal const string NamePrefix = "ParsekRaceSiteCopy";

        /// <summary>
        /// Builds the copy for <paramref name="site"/> from the live space center, which stands at
        /// <paramref name="standing"/>. The space center itself is only read.
        /// </summary>
        internal static GameObject Build(PQSCity city, SiteRow standing, SiteRow site)
        {
            var watch = Stopwatch.StartNew();
            // Under an inactive parent no Awake or Start of a stock behaviour runs before it is taken off.
            var holder = new GameObject("ParsekRaceSiteHolder");
            holder.SetActive(false);
            GameObject root;
            RaceSceneryCopy copy;
            int raised = 0, removed;
            try
            {
                root = Object.Instantiate(city.gameObject, holder.transform, false);
                root.name = NamePrefix + site.SiteSlot.ToString(CultureInfo.InvariantCulture);

                // Same hierarchy, same order: transform i of the copy is transform i of the original.
                Transform[] from = city.GetComponentsInChildren<Transform>(true);
                Transform[] to = root.GetComponentsInChildren<Transform>(true);
                var twin = new Dictionary<Transform, Transform>();
                for (int i = 0; i < from.Length; i++)
                    twin[from[i]] = to[i];
                float range = DrawAsFromNear(city, root, twin);
                foreach (Upgradeables.UpgradeableObject building in
                    city.GetComponentsInChildren<Upgradeables.UpgradeableObject>(true))
                    if (RaiseToTopLevel(building, twin))
                        raised++;
                StandUpright(root);
                removed = Strip(root);
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    t.gameObject.tag = "Untagged";

                var drawn = new List<Renderer>();
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                    if (r.enabled)
                        drawn.Add(r);
                copy = root.AddComponent<RaceSceneryCopy>();
                copy.Setup(range, drawn.ToArray());

                Vector3 at = city.transform.localPosition;
                SitePlacementMath.ToSite(at.x, at.y, at.z, standing, site, out double x, out double y, out double z);
                root.transform.SetParent(city.transform.parent, false);
                root.transform.localPosition = new Vector3((float)x, (float)y, (float)z);
                // About the same axis as TurnEast; Unity's angle about it runs west.
                root.transform.localRotation = Quaternion.AngleAxis(
                    (float)(standing.LongitudeShift - site.LongitudeShift), Vector3.up) * city.transform.localRotation;
                root.transform.localScale = city.transform.localScale;
                root.SetActive(true);
            }
            finally
            {
                // With whatever a failed build left under it.
                Object.Destroy(holder);
            }
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Scenery copy built: slot={0} ms={1:F1} renderers={2} colliders={3} topLevelBuildings={4} removed={5} behaviours={6}",
                site.SiteSlot, watch.Elapsed.TotalMilliseconds, copy.RendererCount,
                root.GetComponentsInChildren<Collider>(true).Length, raised, removed,
                root.GetComponentsInChildren<MonoBehaviour>(true).Length));
            return root;
        }

        internal static void Destroy(GameObject copy)
        {
            if (copy == null)
                return;
            ParsekLog.Verbose(Tag, "Scenery copy removed: " + copy.name);
            // Destroy waits for the end of the frame; an inactive one is out of every search and collision now.
            copy.SetActive(false);
            Object.Destroy(copy);
        }

        /// <summary>
        /// Switches on in the copy what stock has switched off in the original because the view is far
        /// from it, and says from how far away stock draws it.
        /// </summary>
        private static float DrawAsFromNear(PQSCity city, GameObject root, Dictionary<Transform, Transform> twin)
        {
            foreach (Transform child in root.transform)
                child.gameObject.SetActive(true);
            FieldInfo list = typeof(PQSCity.LODRange).GetField("rendererList", BindingFlags.Instance | BindingFlags.NonPublic);
            float range = 0f;
            foreach (PQSCity.LODRange lod in city.lod)
            {
                range = Mathf.Max(range, lod.visibleRange);
                foreach (GameObject part in lod.objects)
                    if (part != null && twin.TryGetValue(part.transform, out Transform t))
                        t.gameObject.SetActive(true);
                var drawn = list != null ? list.GetValue(lod) as List<Renderer> : null;
                if (drawn == null)
                    continue;
                foreach (Renderer r in drawn)
                    if (r != null && twin.TryGetValue(r.transform, out Transform t))
                        foreach (Renderer own in t.GetComponents<Renderer>())
                            own.enabled = true;
            }
            return range > 0f ? range : float.PositiveInfinity;
        }

        /// <summary>
        /// Puts the prefab of a building's last level where the copy has its present one, with the same
        /// local pose (<c>UpgradeLevel.Spawn</c> does the same). Always, so that every copy looks alike
        /// whatever the player's own space center has been built up to or lost.
        /// </summary>
        private static bool RaiseToTopLevel(Upgradeables.UpgradeableObject building, Dictionary<Transform, Transform> twin)
        {
            Upgradeables.UpgradeableObject.UpgradeLevel[] levels = building.UpgradeLevels;
            GameObject top = levels != null && levels.Length > 0 ? levels[levels.Length - 1].facilityPrefab : null;
            if (top == null || building.FacilityTransform == null
                || !twin.TryGetValue(building.FacilityTransform, out Transform present) || present == null)
            {
                ParsekLog.Warn(Tag, "Building kept as it is in the copy: " + building.name);
                return false;
            }
            GameObject raised = Object.Instantiate(top, present.parent, false);
            raised.name = present.name;
            raised.transform.localPosition = present.localPosition;
            raised.transform.localRotation = present.localRotation;
            raised.transform.localScale = present.localScale;
            Object.DestroyImmediate(present.gameObject);
            return true;
        }

        /// <summary>
        /// Every building whole. Stock hides a building's ruins only once its own Start has run, which
        /// it never does here (<c>DestructibleBuilding.CollapsibleObject.SetDestroyed</c>).
        /// </summary>
        private static void StandUpright(GameObject root)
        {
            foreach (DestructibleBuilding building in root.GetComponentsInChildren<DestructibleBuilding>(true))
                foreach (DestructibleBuilding.CollapsibleObject part in building.CollapsibleObjects)
                {
                    if (part.replacementObject != null)
                        part.replacementObject.SetActive(false);
                    if (part.collapseObject != null)
                        part.collapseObject.SetActive(true);
                }
        }

        // Several passes: Unity refuses to take off a component that another one requires.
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
                    if (c == null)
                        continue;
                    var solid = c as Collider;
                    if (SceneryStripPolicy.Keeps(c.GetType().Name, solid != null && solid.isTrigger))
                        continue;
                    Object.DestroyImmediate(c);
                    if (c == null)
                        thisPass++;
                }
                removed += thisPass;
                if (thisPass == 0)
                    break;
            }
            return removed;
        }
    }
}
