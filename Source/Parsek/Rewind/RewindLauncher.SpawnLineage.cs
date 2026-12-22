using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The live read behind <see cref="PreRewindWorldCapture"/>'s spawn lineage (todo
    /// REWIND-RESTORED-WORLD-PHASE-3 part A, review blocker 2): every live vessel a Parsek
    /// spawn made (an effective recording's <c>SpawnedVesselPersistentId</c>), paired with the
    /// recorded snapshot it was spawned from. A ground-science station Parsek spawned before
    /// carries regenerated part ids in its stock cluster; the restored world's spawn of the
    /// same recording starts from the snapshot's ids, so the capture is keyed by those. The
    /// pairing itself is pure (<see cref="GroundScienceClusterCopy.BuildSpawnLineage"/>).
    /// A partial of the rewind launcher (the Re-Fly start reads it too), so the read adds no
    /// type to the dependency knot.
    /// </summary>
    internal static partial class RewindLauncher
    {
        /// <summary>
        /// The persistent ids of the vessels Parsek's end spawns made, read before a restored-world
        /// load (todo REWIND-RESTORED-WORLD-PHASE-3 part B): every path that lands in a restored
        /// world zeroes the recordings' <c>SpawnedVesselPersistentId</c> before the copy pass
        /// runs, so the pre-rewind capture marks those vessels here. Only a GENUINE spawn pid
        /// counts (<see cref="VesselLaunchIdentity.IsGenuineSpawnPidMatch"/>: KSP made it unique,
        /// so a pid alone names that vessel). An adoption stamp is the craft-baked pid that every
        /// relaunch of the craft carries, so it is left out: a relaunch the player never recorded
        /// must not read as a Parsek spawn, and the adopted vessel itself still classifies as
        /// recorded through its pid and launch guid.
        /// </summary>
        internal static Func<uint, bool> ReadPreRewindParsekSpawnPids()
        {
            return BuildParsekSpawnPidPredicate(EffectiveState.ComputeERS());
        }

        /// <summary>Pure half of <see cref="ReadPreRewindParsekSpawnPids"/>.</summary>
        internal static Func<uint, bool> BuildParsekSpawnPidPredicate(IReadOnlyList<Recording> recordings)
        {
            var pids = new HashSet<uint>();
            int adoptionStamps = 0;
            for (int i = 0; recordings != null && i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                uint pid = rec?.SpawnedVesselPersistentId ?? 0u;
                if (pid == 0u)
                    continue;
                if (VesselLaunchIdentity.IsGenuineSpawnPidMatch(rec, pid))
                    pids.Add(pid);
                else
                    adoptionStamps++;
            }
            ParsekLog.Verbose("Rewind",
                string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Pre-rewind Parsek spawn pids: genuine={0} adoptionStampsSkipped={1}",
                    pids.Count, adoptionStamps));
            return pid => pid != 0u && pids.Contains(pid);
        }

        /// <summary>Live: the lineage of every Parsek-spawned vessel in the current world.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static GroundScienceSpawnLineage ReadPreRewindSpawnLineage()
        {
            var bySpawnedPid = new Dictionary<uint, List<Recording>>();
            IReadOnlyList<Recording> recordings = EffectiveState.ComputeERS();
            if (recordings != null)
                for (int i = 0; i < recordings.Count; i++)
                {
                    Recording rec = recordings[i];
                    if (rec == null || rec.SpawnedVesselPersistentId == 0 || rec.VesselSnapshot == null)
                        continue;
                    if (!bySpawnedPid.TryGetValue(rec.SpawnedVesselPersistentId, out List<Recording> list))
                    {
                        list = new List<Recording>();
                        bySpawnedPid[rec.SpawnedVesselPersistentId] = list;
                    }
                    list.Add(rec);
                }
            var vessels = new List<LiveSpawnedVessel>();
            int collisions = 0;
            List<Vessel> live = FlightGlobals.Vessels;
            if (live != null && bySpawnedPid.Count > 0)
                for (int i = 0; i < live.Count; i++)
                {
                    Vessel v = live[i];
                    if (v == null || GhostMapPresence.IsGhostMapVessel(v.persistentId))
                        continue;
                    if (!bySpawnedPid.TryGetValue(v.persistentId, out List<Recording> candidates))
                        continue;
                    string linkedLaunchGuid = null;
                    if (candidates.Count > 1
                        && VesselNameStore.TryGetLink(v.id.ToString("N"), out VesselIdentityLink link))
                        linkedLaunchGuid = link.ToGuid;
                    Recording rec = GroundScienceClusterCopy.PickSpawnSource(candidates, linkedLaunchGuid, out bool collision);
                    if (rec == null)
                        continue;
                    if (collision)
                    {
                        collisions++;
                        ParsekLog.Verbose(PreRewindWorldCapture.Tag, string.Format(
                            System.Globalization.CultureInfo.InvariantCulture,
                            "Pre-rewind spawn lineage: {0} recordings name spawned pid={1} '{2}'; using rec={3} ({4})",
                            candidates.Count, v.persistentId, v.vesselName, rec.RecordingId ?? "(null)",
                            linkedLaunchGuid != null ? "its spawn link's launch" : "first, no spawn link"));
                    }
                    var entry = new LiveSpawnedVessel
                    {
                        LiveGuid = v.id,
                        RecordedSnapshot = rec.VesselSnapshot,
                        RecordingId = rec.RecordingId
                    };
                    if (v.loaded && v.parts != null && v.parts.Count > 0)
                    {
                        for (int p = 0; p < v.parts.Count; p++)
                        {
                            Part part = v.parts[p];
                            entry.LiveParts.Add(new KeyValuePair<uint, string>(
                                part != null ? part.persistentId : 0u, part?.partInfo?.name));
                        }
                    }
                    else if (v.protoVessel?.protoPartSnapshots != null)
                    {
                        for (int p = 0; p < v.protoVessel.protoPartSnapshots.Count; p++)
                        {
                            ProtoPartSnapshot pps = v.protoVessel.protoPartSnapshots[p];
                            entry.LiveParts.Add(new KeyValuePair<uint, string>(
                                pps != null ? pps.persistentId : 0u, pps?.partName));
                        }
                    }
                    vessels.Add(entry);
                }
            GroundScienceSpawnLineage lineage = GroundScienceClusterCopy.BuildSpawnLineage(vessels);
            ParsekLog.Verbose(PreRewindWorldCapture.Tag, string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "Pre-rewind spawn lineage read: spawnedPids={0} liveSpawned={1} paired={2} refused={3} pidCollisions={4}",
                bySpawnedPid.Count, vessels.Count, lineage.Vessels, lineage.Refused, collisions));
            return lineage;
        }
    }
}
