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
        /// <summary>Live: the lineage of every Parsek-spawned vessel in the current world.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static GroundScienceSpawnLineage ReadPreRewindSpawnLineage()
        {
            var bySpawnedPid = new Dictionary<uint, Recording>();
            IReadOnlyList<Recording> recordings = EffectiveState.ComputeERS();
            if (recordings != null)
                for (int i = 0; i < recordings.Count; i++)
                {
                    Recording rec = recordings[i];
                    if (rec == null || rec.SpawnedVesselPersistentId == 0 || rec.VesselSnapshot == null)
                        continue;
                    if (!bySpawnedPid.ContainsKey(rec.SpawnedVesselPersistentId))
                        bySpawnedPid[rec.SpawnedVesselPersistentId] = rec;
                }
            var vessels = new List<LiveSpawnedVessel>();
            List<Vessel> live = FlightGlobals.Vessels;
            if (live != null && bySpawnedPid.Count > 0)
                for (int i = 0; i < live.Count; i++)
                {
                    Vessel v = live[i];
                    if (v == null || GhostMapPresence.IsGhostMapVessel(v.persistentId))
                        continue;
                    if (!bySpawnedPid.TryGetValue(v.persistentId, out Recording rec))
                        continue;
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
                "Pre-rewind spawn lineage read: spawnedRecordings={0} liveSpawned={1} paired={2} refused={3}",
                bySpawnedPid.Count, vessels.Count, lineage.Vessels, lineage.Refused));
            return lineage;
        }
    }
}
