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
        /// <summary>Stock <c>launchTime</c> (<c>lct</c>): when this vessel object came into being, or
        /// lifted off. Stock rewrites it to the current UT every frame the vessel is PRELAUNCH
        /// (<c>Vessel.Update</c>), so for a ship still on the pad or runway it is the capture
        /// time, not its creation. NaN when unknown.</summary>
        internal double LaunchUT = double.NaN;
        /// <summary>The saved situation (<c>sit</c>), e.g. <c>PRELAUNCH</c>; null when absent.</summary>
        internal string Situation;
        /// <summary>Saved surface position (<c>lat</c>, <c>lon</c>), NaN when absent.</summary>
        internal double Latitude = double.NaN;
        internal double Longitude = double.NaN;
        /// <summary>The body index of its orbit (<c>ORBIT/REF</c>), -1 when absent.</summary>
        internal int BodyIndex = -1;
        /// <summary>The UT of the vessel's rollout (its <c>VesselRollout</c> ledger row, matched by
        /// launch guid), set by the copy pass's caller; NaN when no row names it.</summary>
        internal double RolloutUT = double.NaN;

        internal bool IsPrelaunch => string.Equals(Situation, "PRELAUNCH", System.StringComparison.Ordinal);
        /// <summary>Standing on a surface: landed, splashed or on its launch site.</summary>
        internal bool IsOnSurface => IsPrelaunch
            || string.Equals(Situation, "LANDED", System.StringComparison.Ordinal)
            || string.Equals(Situation, "SPLASHED", System.StringComparison.Ordinal);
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
        /// <c>lct</c>, <c>sit</c>, <c>lat</c>, <c>lon</c>, <c>ORBIT/REF</c>, <c>DISCOVERY/state</c>,
        /// <c>PART/crew</c>), and the kerbals frozen aboard (<see cref="FrozenCrewSnapshot"/>). Null for
        /// a null node.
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
            c.Situation = node.GetValue("sit");
            double coord;
            if (double.TryParse(node.GetValue("lat"), NumberStyles.Float, ic, out coord))
                c.Latitude = coord;
            if (double.TryParse(node.GetValue("lon"), NumberStyles.Float, ic, out coord))
                c.Longitude = coord;
            int body;
            ConfigNode orbit = node.GetNode("ORBIT");
            if (orbit != null && int.TryParse(orbit.GetValue("REF"), NumberStyles.Integer, ic, out body))
                c.BodyIndex = body;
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
            foreach (string frozen in FrozenCrewSnapshot.Names(node))
                if (!c.Crew.Contains(frozen))
                    c.Crew.Add(frozen);
            return c;
        }
    }
}
