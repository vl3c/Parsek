using System;
using System.Collections.Generic;

namespace Parsek.InGameTests.Spikes
{
    // R0 spike branch only. Spike S5, pure part: which components a KSC copy may keep.
    // An allow list, so an unknown behaviour (a DLC's, a mod's) is dropped, never kept.
    internal static class SpikeS5Policy
    {
        private static readonly HashSet<string> Kept = new HashSet<string>(StringComparer.Ordinal)
        {
            "Transform", "MeshFilter", "MeshRenderer", "SkinnedMeshRenderer", "LODGroup",
        };

        private static readonly HashSet<string> Solid = new HashSet<string>(StringComparer.Ordinal)
        {
            "BoxCollider", "MeshCollider", "SphereCollider", "CapsuleCollider",
        };

        internal static bool Keep(string typeName, bool isTrigger)
            => Kept.Contains(typeName ?? "") || (!isTrigger && Solid.Contains(typeName ?? ""));

        /// <summary>
        /// 50 height points per site: a 7 x 7 grid over 14 km (the flat part, its smoothed edge
        /// and the ground outside) and one off-grid point.
        /// </summary>
        internal static List<double[]> HeightPoints(SpikeSite site, double radius)
        {
            List<double[]> p = SpikeS4Math.Grid(site.Latitude, site.Longitude, 7000.0, 7, radius);
            p.Add(new[] { site.Latitude + 0.0131, SpikeS4Math.WrapLon(site.Longitude - 0.0277) });
            return p;
        }

        /// <summary>FNV-1a over the raw bits of every height, in order: two processes agree or they do not.</summary>
        internal static string Digest(IList<double> heights)
        {
            ulong h = 14695981039346656037UL;
            foreach (double d in heights)
            {
                ulong bits = (ulong)BitConverter.DoubleToInt64Bits(d);
                for (int i = 0; i < 8; i++)
                {
                    h ^= (bits >> (8 * i)) & 0xffUL;
                    h *= 1099511628211UL;
                }
            }
            return h.ToString("X16");
        }

        /// <summary>A landed-at name that would pay KSC recovery or KSC science.</summary>
        internal static bool IsKscName(string landedAt)
        {
            if (string.IsNullOrEmpty(landedAt)) return false;
            foreach (string s in new[] { "KSC", "LaunchPad", "Runway" })
                if (landedAt.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
    }
}
