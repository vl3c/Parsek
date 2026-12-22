using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The live Kerbin behind <see cref="IRaceSitesWorld"/>, one partial per kind of object. Runs at
    /// a scene request only. This file: the flat ground of the sites.
    ///
    /// <para>The ground of a site is a copy of the patch that flattens the stock KSC, with only its
    /// place, angle and height changed (spike S5: the same heights to the bit in every process).
    /// Stock's own patch is never touched, so the stock KSC's ground stays as it is. The next scene
    /// builds its terrain from the sphere's list of such parts, which stock reads again whenever it
    /// starts the sphere (<c>PQS.StartSphere</c>: every Space Center, every flight), so nothing is
    /// rebuilt here.</para>
    /// </summary>
    internal sealed partial class RaceSitesWorld : IRaceSitesWorld
    {
        private const string Tag = "RaceSites";
        private const string PatchName = "ParsekRaceSiteDecal";

        // The KSC's patch is centred within a few hundred metres of it; the next one, the island
        // airfield's, is some 28 km away.
        private const double StockPatchReachMeters = 10000.0;

        private readonly List<GameObject> patches = new List<GameObject>();

        public string AddGround(IReadOnlyList<SiteRow> sites)
        {
            CelestialBody home = FlightGlobals.GetHomeBody();
            PQS sphere = home != null ? home.pqsController : null;
            if (sphere == null)
                return "no-home-terrain";
            PQSMod_MapDecalTangent stock = FindStockPatch(sphere);
            if (stock == null)
                return "no-stock-ground-patch";
            // A patch that adds to the natural ground cannot be laid at a chosen height.
            if (!stock.absolute)
                return "stock-ground-patch-not-absolute";

            FieldInfo[] fields = typeof(PQSMod_MapDecalTangent).GetFields(BindingFlags.Instance | BindingFlags.Public);
            foreach (SiteRow site in sites)
            {
                // Not a copy of the stock object: whatever else hangs on that would come along.
                var go = new GameObject(PatchName + site.Slot.ToString(CultureInfo.InvariantCulture));
                patches.Add(go);
                go.transform.SetParent(sphere.transform, false);
                RaceSitePatch patch = go.AddComponent<RaceSitePatch>();
                foreach (FieldInfo field in fields)
                    field.SetValue(patch, field.GetValue(stock));
                SitePlacementMath.TurnEast(stock.position.x, stock.position.z, site.LongitudeShift,
                    out double x, out double z);
                patch.position = new Vector3((float)x, stock.position.y, (float)z);
                patch.angle = (float)SitePlacementMath.PatchAngle(stock.angle, site);
                patch.absoluteOffset = stock.absoluteOffset + site.HeightAboveStockMeters;
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Ground laid: slot={0} position={1:F1},{2:F1},{3:F1} angle={4:F4} offset={5:F2}",
                    site.Slot, patch.position.x, patch.position.y, patch.position.z, patch.angle, patch.absoluteOffset));
            }
            return ReadTerrainParts(sphere);
        }

        public void RemoveGround()
        {
            if (patches.Count == 0)
                return;
            PQS sphere = null;
            foreach (GameObject go in patches)
            {
                if (go == null)
                    continue;
                sphere = go.GetComponentInParent<PQS>();
                // Destroy waits for the end of the frame; an inactive part leaves the list now.
                go.SetActive(false);
                UnityEngine.Object.Destroy(go);
            }
            patches.Clear();
            if (sphere != null)
            {
                string reason = ReadTerrainParts(sphere);
                if (reason != null)
                    throw new InvalidOperationException(reason);
            }
        }

        /// <summary>
        /// Makes the sphere read its list of terrain parts now. The Tracking Station and the editors
        /// start no terrain, and height queries answer there too.
        /// </summary>
        private static string ReadTerrainParts(PQS sphere)
        {
            // Internal in stock, which calls it after adding a launch site or a surface feature.
            MethodInfo read = typeof(PQS).GetMethod("ResetModList",
                BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (read == null)
                return "no-terrain-part-reader";
            read.Invoke(sphere, null);
            return null;
        }

        /// <summary>The nearest ground patch to the stock KSC, never one of ours.</summary>
        private static PQSMod_MapDecalTangent FindStockPatch(PQS sphere)
        {
            PQSMod_MapDecalTangent nearest = null;
            double nearestMeters = StockPatchReachMeters;
            foreach (PQSMod_MapDecalTangent patch in sphere.GetComponentsInChildren<PQSMod_MapDecalTangent>(true))
            {
                if (patch is RaceSitePatch)
                    continue;
                SitePlacementMath.LatLonOf(patch.position.x, patch.position.y, patch.position.z,
                    out double latitude, out double longitude);
                double meters = LaunchAreaGeometry.SurfaceDistanceMeters(latitude, longitude,
                    SiteRow.StockCentreLatitude, SiteRow.StockCentreLongitude, sphere.radius);
                if (!(meters < nearestMeters))
                    continue;
                nearest = patch;
                nearestMeters = meters;
            }
            return nearest;
        }
    }
}
