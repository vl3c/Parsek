using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// One vessel of the pre-rewind world (<see cref="PreRewindWorldCapture"/>), read from its
    /// saved VESSEL node: what the restored-world copy pass
    /// (<c>UnrecordedWorldVessels</c>) decides on.
    /// </summary>
    internal sealed class CapturedWorldVessel
    {
        /// <summary>No <c>DISCOVERY</c> node on the captured vessel.</summary>
        internal const int NoDiscoveryLevel = int.MinValue;

        internal uint Pid;
        /// <summary>Normalized "N" launch guid, null when unknown.</summary>
        internal string Guid;
        internal string Name;
        /// <summary>The stock <c>VesselType</c> name as saved (<c>type</c>).</summary>
        internal string TypeName;
        /// <summary>Stock <c>launchTime</c> (<c>lct</c>): when this vessel object came into being. NaN when unknown.</summary>
        internal double LaunchUT = double.NaN;
        /// <summary>The <c>DISCOVERY</c> node's <c>state</c>, or <see cref="NoDiscoveryLevel"/>.</summary>
        internal int DiscoveryLevel = NoDiscoveryLevel;
        /// <summary>True when the live capture saw a Parsek ghost map vessel or the camera drone.</summary>
        internal bool IsGhost;
        /// <summary>True when the capture saw a vessel a recording's end spawn made (its spawned pid).</summary>
        internal bool IsParsekSpawn;
        internal readonly List<string> Crew = new List<string>();
        internal ConfigNode Node;

        /// <summary>
        /// Pure: reads a captured vessel from its saved VESSEL node (<c>ProtoVessel.Save</c>
        /// layout: <c>persistentId</c>, <c>pid</c> = launch guid, <c>name</c>, <c>type</c>,
        /// <c>lct</c>, <c>DISCOVERY/state</c>, <c>PART/crew</c>). Null for a null node.
        /// </summary>
        internal static CapturedWorldVessel FromVesselNode(ConfigNode node, bool isGhost, bool isParsekSpawn = false)
        {
            if (node == null)
                return null;
            CultureInfo ic = CultureInfo.InvariantCulture;
            var c = new CapturedWorldVessel { Node = node, IsGhost = isGhost, IsParsekSpawn = isParsekSpawn };
            uint pid;
            if (uint.TryParse(node.GetValue("persistentId"), NumberStyles.Integer, ic, out pid))
                c.Pid = pid;
            c.Guid = VesselLaunchIdentity.TryReadVesselGuid(node);
            c.Name = node.GetValue("name");
            c.TypeName = node.GetValue("type");
            double lct;
            if (double.TryParse(node.GetValue("lct"), NumberStyles.Float, ic, out lct))
                c.LaunchUT = lct;
            ConfigNode discovery = node.GetNode("DISCOVERY");
            int level;
            if (discovery != null && int.TryParse(discovery.GetValue("state"), NumberStyles.Integer, ic, out level))
                c.DiscoveryLevel = level;
            ConfigNode[] parts = node.GetNodes("PART");
            for (int p = 0; parts != null && p < parts.Length; p++)
            {
                string[] crew = parts[p].GetValues("crew");
                for (int k = 0; crew != null && k < crew.Length; k++)
                    if (!string.IsNullOrEmpty(crew[k]) && !c.Crew.Contains(crew[k]))
                        c.Crew.Add(crew[k]);
            }
            return c;
        }
    }
}
