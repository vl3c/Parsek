using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // What stood or flew beside a ship in the world it was taken out of. It comes back exactly where it stood,
    // so those ships are no obstacle for it as long as they have not moved (todo
    // HELD-SHIPS-AND-CHAIN-TIPS-SPAWN-UNCHECKED). Saved with the hold (additive): nothing else tells it later.
    internal static partial class RewindVesselHold
    {
        internal const string BesideNodeName = "BESIDE";

        /// <summary>A ship farther off than this is never an obstacle at the place, so it is not noted.</summary>
        internal const double BesideRangeMeters = 200.0;

        /// <summary>How far a ship standing beside may have moved or turned and still count as unmoved: the
        /// numbers of a ship that stood on another one (recorder design 13.7).</summary>
        internal const double BesideMovedMeters = 0.3;
        internal const float BesideTurnedDegrees = 1f;

        private static readonly string[] PlaceKeys =
            { "persistentId", "pid", "name", "type", "sit", "lat", "lon", "alt", "rot" };

        /// <summary>Identity and place alone of the saved vessel <paramref name="vessel"/>: its ORBIT where that
        /// says where it is, else the body only. Pure.</summary>
        internal static CapturedWorldVessel PlaceOf(ConfigNode vessel)
        {
            if (vessel == null) return null;
            var node = new ConfigNode(BesideNodeName);
            foreach (string key in PlaceKeys)
                if (vessel.GetValue(key) is string value)
                    node.AddValue(key, value);
            CapturedWorldVessel place = CapturedWorldVessel.FromVesselNode(node, isGhost: false);
            ConfigNode orbit = vessel.GetNode("ORBIT");
            if (orbit == null) return place;
            if (place.IsOnSurface)
                node.AddNode("ORBIT").AddValue("REF", orbit.GetValue("REF") ?? "");
            else
                orbit.CopyTo(node.AddNode("ORBIT"));
            return CapturedWorldVessel.FromVesselNode(node, isGhost: false);
        }

        private static CapturedWorldVessel PlaceOfHeld(Hold hold)
        {
            CapturedWorldVessel place = PlaceOf(hold?.Snapshot);
            if (place == null) return null;
            place.Pid = hold.Entry.Pid;
            place.Guid = VesselLaunchIdentity.NormalizeGuid(hold.Entry.LaunchGuid) ?? place.Guid;
            place.Node.SetValue("persistentId", place.Pid.ToString(ic), true);
            if (place.Guid != null) place.Node.SetValue("pid", place.Guid, true);
            return place;
        }

        /// <summary>
        /// Notes with <paramref name="hold"/> which ships of <paramref name="world"/>, the world it is taken out
        /// of, stand or fly near its place, and those already held that had it beside them when they were
        /// taken. <paramref name="orbitPosition"/>: where a ship's own orbit has it at the moment. Pure.
        /// </summary>
        internal static void NoteBeside(
            Hold hold, IReadOnlyList<CapturedWorldVessel> world, IReadOnlyList<Hold> alreadyHeld,
            Func<int, double> bodyRadius, Func<CapturedWorldVessel, Vector3d?> orbitPosition)
        {
            CapturedWorldVessel self = PlaceOfHeld(hold);
            if (self == null) return;
            for (int i = 0; world != null && i < world.Count; i++)
            {
                CapturedWorldVessel w = world[i];
                if (w != null && !w.IsGhost && w.Pid != 0u && w.Pid != self.Pid && w.TypeName != nameof(VesselType.Flag)
                    && w.TypeName != nameof(VesselType.SpaceObject)
                    && Apart(self, w, bodyRadius, orbitPosition) < BesideRangeMeters)
                    hold.Beside.Add(PlaceOf(w.Node));
            }
            var alone = new[] { self };
            for (int i = 0; alreadyHeld != null && i < alreadyHeld.Count; i++)
            {
                Hold other = alreadyHeld[i];
                if (other?.Entry == null || other.Snapshot == null || hold.Beside.Exists(b => b.Pid == other.Entry.Pid)
                    || !StillBeside(other.Beside, alone, bodyRadius, orbitPosition).Contains(self.Pid))
                    continue;
                hold.Beside.Add(PlaceOfHeld(other));
            }
            if (hold.Beside.Count > 0)
                ParsekLog.Verbose(Tag, string.Format(ic, "Held ship stood beside {0} ship(s): pid={1} name='{2}' beside={3}",
                    hold.Beside.Count, self.Pid, hold.VesselName ?? "(unnamed)",
                    string.Join(",", hold.Beside.ConvertAll(b => b.Pid.ToString(ic)).ToArray())));
        }

        /// <summary>
        /// The pids of the ships of <paramref name="world"/> that stood beside the held ship
        /// (<paramref name="beside"/>) and are still in that very place: the same launch, or the ship put back
        /// for it, unmoved and not turned. One that the world shows in two places is not. Pure.
        /// </summary>
        internal static HashSet<uint> StillBeside(
            IReadOnlyList<CapturedWorldVessel> beside, IReadOnlyList<CapturedWorldVessel> world,
            Func<int, double> bodyRadius, Func<CapturedWorldVessel, Vector3d?> orbitPosition)
        {
            var still = new HashSet<uint>();
            if (beside == null || beside.Count == 0 || world == null) return still;
            var elsewhere = new HashSet<uint>();
            foreach (CapturedWorldVessel w in world)
            {
                if (w == null || w.Pid == 0u) continue;
                bool there = false;
                foreach (CapturedWorldVessel b in beside)
                    there |= IsSameShipInTheWorld(b, w) && IsUnmoved(b, w, bodyRadius, orbitPosition);
                (there ? still : elsewhere).Add(w.Pid);
            }
            still.ExceptWith(elsewhere);
            return still;
        }

        // A ship put back at the end of its own recording has a new pid and launch id; the link rows name the old one.
        private static bool IsSameShipInTheWorld(CapturedWorldVessel noted, CapturedWorldVessel now)
            => (noted.Pid == now.Pid && !VesselLaunchIdentity.GuidsConclusivelyDiffer(noted.Guid, now.Guid))
                || IsPutBackAlready(noted.Guid, new[] { (now.Pid, now.Guid) });

        private static bool IsUnmoved(
            CapturedWorldVessel noted, CapturedWorldVessel now, Func<int, double> bodyRadius,
            Func<CapturedWorldVessel, Vector3d?> orbitPosition)
        {
            double moved = Apart(noted, now, bodyRadius, orbitPosition);
            if (!noted.IsOnSurface) return moved < UnrecordedWorldVessels.SameSpotMeters;
            return moved <= BesideMovedMeters
                && (noted.TypeName == nameof(VesselType.EVA)
                    || (TryReadAttitude(noted, out Quaternion a) && TryReadAttitude(now, out Quaternion b)
                        && TrajectoryMath.ComputeQuaternionAngleDegrees(a, b) <= BesideTurnedDegrees));
        }

        private static bool TryReadAttitude(CapturedWorldVessel v, out Quaternion attitude)
        {
            attitude = default;
            string[] q = v.Node?.GetValue("rot")?.Split(',');
            return q != null && q.Length == 4
                && float.TryParse(q[0], NumberStyles.Float, ic, out attitude.x)
                && float.TryParse(q[1], NumberStyles.Float, ic, out attitude.y)
                && float.TryParse(q[2], NumberStyles.Float, ic, out attitude.z)
                && float.TryParse(q[3], NumberStyles.Float, ic, out attitude.w);
        }

        // NaN, which is no distance at all, when they are on different bodies, one stands and the other flies,
        // or a place is not known.
        private static double Apart(
            CapturedWorldVessel a, CapturedWorldVessel b, Func<int, double> bodyRadius,
            Func<CapturedWorldVessel, Vector3d?> orbitPosition)
        {
            if (a.BodyIndex < 0 || a.BodyIndex != b.BodyIndex || a.IsOnSurface != b.IsOnSurface) return double.NaN;
            if (a.IsOnSurface)
                return UnrecordedWorldVessels.SurfaceDistanceMeters(
                    a.Latitude, a.Longitude, b.Latitude, b.Longitude, bodyRadius(a.BodyIndex));
            Vector3d? pa = orbitPosition(a), pb = orbitPosition(b);
            return pa.HasValue && pb.HasValue ? (pa.Value - pb.Value).magnitude : double.NaN;
        }

        internal static void SaveBeside(ConfigNode holdNode, Hold h)
        {
            foreach (CapturedWorldVessel b in h.Beside)
                b.Node.CopyTo(holdNode.AddNode(BesideNodeName));
        }

        internal static List<CapturedWorldVessel> LoadBeside(ConfigNode holdNode)
        {
            var result = new List<CapturedWorldVessel>();
            foreach (ConfigNode n in holdNode.GetNodes(BesideNodeName))
                if (PlaceOf(n) is CapturedWorldVessel place && place.Pid != 0u)
                    result.Add(place);
            return result;
        }

        /// <summary><see cref="NoteBeside"/> with the running game's bodies, at the clock <paramref name="ut"/>.
        /// A world that cannot be read notes nothing, and the ship asks for its place as any other.</summary>
        internal static void NoteBesideLive(Hold hold, IReadOnlyList<CapturedWorldVessel> world, double ut)
        {
            try
            {
                NoteBeside(hold, world, holds, BodyRadius, v => OrbitPosition(v, ut));
            }
            catch (Exception ex)
            {
                hold.Beside.Clear();
                ParsekLog.Warn(Tag, string.Format(ic,
                    "What stood beside the held ship pid={0} could not be read ({1}: {2}); it counts as an obstacle",
                    hold.Entry.Pid, ex.GetType().Name, ex.Message));
            }
        }

        /// <summary><see cref="StillBeside"/> against the world as it is now.</summary>
        internal static HashSet<uint> StillBesideNow(Hold hold, double ut)
            => hold.Beside.Count == 0 ? new HashSet<uint>()
                : StillBeside(hold.Beside, ReadWorldNow(), BodyRadius, v => OrbitPosition(v, ut));

        /// <summary>Test seams for what only the running game knows: the radius of a body by its index, and the
        /// world as it is now.</summary>
        internal static Func<int, double> BodyRadiusForTesting;
        internal static Func<List<CapturedWorldVessel>> WorldNowForTesting;

        private static double BodyRadius(int index)
            => BodyRadiusForTesting != null ? BodyRadiusForTesting(index) : ReadBodyRadius(index);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadBodyRadius(int index)
        {
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            return bodies != null && index >= 0 && index < bodies.Count && bodies[index] != null
                ? bodies[index].Radius : double.NaN;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector3d? OrbitPosition(CapturedWorldVessel v, double ut)
        {
            ConfigNode orbit = v.Node?.GetNode("ORBIT");
            return orbit == null ? null : (Vector3d?)new OrbitSnapshot(orbit).Load()?.getPositionAtUT(ut);
        }

        /// <summary>What <paramref name="read"/> gives, or null when the world cannot be read: then nothing is
        /// noted beside the ship.</summary>
        internal static List<CapturedWorldVessel> WorldOrNull(Func<List<CapturedWorldVessel>> read)
        {
            try
            {
                return read();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "The world a ship is held out of could not be read, nothing is noted beside it: "
                    + ex.GetType().Name + ": " + ex.Message);
                return null;
            }
        }

        /// <summary>Identity and place of every ship of a saved world.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<CapturedWorldVessel> ReadSavedWorld(IReadOnlyList<ProtoVessel> saved)
        {
            var world = new List<CapturedWorldVessel>();
            for (int i = 0; saved != null && i < saved.Count; i++)
            {
                ProtoVessel pv = saved[i];
                if (pv == null || GhostMapPresence.IsGhostMapVessel(pv.persistentId)) continue;
                var orbit = new ConfigNode("ORBIT");
                pv.orbitSnapShot?.Save(orbit);
                world.Add(ReadPlace(pv.persistentId, pv.vesselID, pv.vesselName, pv.vesselType, pv.situation,
                    pv.latitude, pv.longitude, pv.rotation, orbit));
            }
            return world;
        }

        /// <summary>The live ships, and the saved ones as well where the live list is not all there is.</summary>
        internal static List<CapturedWorldVessel> ReadWorldNow()
            => WorldNowForTesting != null ? WorldNowForTesting() : ReadLiveWorld();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<CapturedWorldVessel> ReadLiveWorld()
        {
            var world = new List<CapturedWorldVessel>();
            List<Vessel> live = FlightGlobals.Vessels;
            for (int i = 0; live != null && i < live.Count; i++)
            {
                Vessel v = live[i];
                if (v == null || v.orbit == null || GhostMapPresence.IsGhostMapVessel(v.persistentId)) continue;
                var orbit = new ConfigNode("ORBIT");
                new OrbitSnapshot(v.orbit).Save(orbit);
                world.Add(ReadPlace(v.persistentId, v.id, v.vesselName, v.vesselType, v.situation,
                    v.latitude, v.longitude, v.srfRelRotation, orbit));
            }
            if (!HighLogic.LoadedSceneIsFlight || world.Count == 0)
                world.AddRange(ReadSavedWorld(HighLogic.CurrentGame?.flightState?.protoVessels));
            return world;
        }

        private static CapturedWorldVessel ReadPlace(
            uint pid, Guid launch, string name, VesselType type, Vessel.Situations situation,
            double lat, double lon, Quaternion attitude, ConfigNode orbit)
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("persistentId", pid.ToString(ic));
            node.AddValue("pid", launch.ToString("N", ic));
            node.AddValue("name", name ?? "");
            node.AddValue("type", type.ToString());
            node.AddValue("sit", situation.ToString());
            node.AddValue("lat", lat.ToString("R", ic));
            node.AddValue("lon", lon.ToString("R", ic));
            node.AddValue("rot", string.Format(ic, "{0:R},{1:R},{2:R},{3:R}", attitude.x, attitude.y, attitude.z, attitude.w));
            orbit.CopyTo(node.AddNode("ORBIT"));
            return CapturedWorldVessel.FromVesselNode(node, isGhost: false);
        }
    }
}
