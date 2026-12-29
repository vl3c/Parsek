using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The station's port a looped or supply ship docks at or leaves (todo TURNED-PORT-VISITS): which part it is,
    /// and where the recording had it on the station's root. The player may have turned the part of the station
    /// that carries it since (stock port rotation, Dock Rotate, a servo), so near the port the ship is drawn on the
    /// port as it stands now (<see cref="StationPortTurn"/>), not on the station's root alone.
    ///
    /// <para>The port is the one station part that hangs on a part of the ship, either way round, in the snapshot
    /// of the docked pair. Its recorded place is read from a snapshot of that moment. Both are read on first use:
    /// the plan is built often, and most ships are far from any station.</para>
    /// </summary>
    internal sealed class StationDockPort
    {
        private readonly ConfigNode pair;
        private readonly ICollection<uint> shipParts;
        private readonly ConfigNode station;
        private readonly Vector3d shipOnStation;
        private Dictionary<uint, ConfigNode> stationParts;
        private bool resolved;

        /// <param name="pair">The snapshot of ship and station docked, for the port.</param>
        /// <param name="shipParts">The ship's own parts.</param>
        /// <param name="station">A snapshot with the station's parts as they stood at the dock or undock.</param>
        /// <param name="shipOnStation">Where the ship stands docked, from the station's root.</param>
        internal StationDockPort(ConfigNode pair, ICollection<uint> shipParts, ConfigNode station, Vector3d shipOnStation)
        {
            this.pair = pair;
            this.shipParts = shipParts;
            this.station = station;
            this.shipOnStation = shipOnStation;
        }

        private uint partPid;
        // The numbers a respawned station's port goes by (SpawnIdentityMap), read again when a spawn adds one.
        private List<uint> otherPids;
        private int otherPidsVersion = -1;

        /// <summary>The place of the port among the live station's parts at the last read, a hint for the next.</summary>
        internal int LiveIndexHint = -1;
        /// <summary>When the ship left this port; NaN for the port a ship docks at.</summary>
        internal double LeftUT = double.NaN;
        /// <summary>The turn at the last read, for the way round it takes (<see cref="StationPortTurn.WayRound"/>).</summary>
        internal Quaternion LastTurn;
        /// <summary>The turn was logged; reset when the port is back.</summary>
        internal bool TurnLogged;

        /// <summary>The port's recorded persistentId, 0 when the snapshot does not name one.</summary>
        internal uint PartPid
        {
            get
            {
                Resolve();
                return partPid;
            }
        }

        /// <summary>Whether <paramref name="livePartPid"/> is the port.</summary>
        internal bool IsPort(uint livePartPid)
        {
            Resolve();
            if (partPid == 0u || livePartPid == 0u)
                return false;
            if (livePartPid == partPid)
                return true;
            if (otherPidsVersion != SpawnIdentityMap.Version)
            {
                otherPidsVersion = SpawnIdentityMap.Version;
                otherPids = SpawnIdentityMap.SamePartPids(partPid);
            }
            return otherPids.Contains(livePartPid);
        }

        private void Resolve()
        {
            if (resolved)
                return;
            resolved = true;
            partPid = FindStationSide(pair, shipParts);
        }

        /// <summary>
        /// The station's part of the one joint between ship and station in <paramref name="pair"/>: a vessel's
        /// parts are a tree, so two ships docked together hang on each other at exactly one joint. 0 when there is
        /// none or more than one (the ship's parts are not known well enough). Pure.
        /// </summary>
        internal static uint FindStationSide(ConfigNode pair, ICollection<uint> shipParts)
        {
            if (pair == null || shipParts == null || shipParts.Count == 0)
                return 0u;
            ConfigNode[] parts = pair.GetNodes("PART");
            uint found = 0u;
            for (int i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i].GetValue("parent"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parent)
                    || parent == i || parent < 0 || parent >= parts.Length)
                    continue;
                uint own = PidOf(parts[i]);
                uint other = PidOf(parts[parent]);
                bool ownIsShip = shipParts.Contains(own);
                if (ownIsShip == shipParts.Contains(other))
                    continue;
                if (found != 0u)
                    return 0u;
                found = ownIsShip ? other : own;
            }
            return found;
        }

        private static uint PidOf(ConfigNode part)
            => uint.TryParse(part.GetValue("persistentId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint pid)
                ? pid : 0u;

        /// <summary>
        /// Where the recording had the port on the station's root part, which the live station still calls
        /// <paramref name="liveRootPid"/>. False when either is not in the snapshot. Pure apart from the spawn ids.
        /// </summary>
        internal bool TryRecordedPose(uint liveRootPid, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            Resolve();
            if (partPid == 0u || station == null)
                return false;
            if (recordedRootPid != liveRootPid)
            {
                recordedRootPid = liveRootPid;
                haveRecordedPose = TryPoseOn(liveRootPid, out recordedPosition, out recordedRotation);
            }
            position = recordedPosition;
            rotation = recordedRotation;
            return haveRecordedPose;
        }

        private uint recordedRootPid;
        private bool haveRecordedPose;
        private Vector3 recordedPosition;
        private Quaternion recordedRotation = Quaternion.identity;

        private bool TryPoseOn(uint liveRootPid, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            if (stationParts == null)
            {
                stationParts = new Dictionary<uint, ConfigNode>();
                foreach (ConfigNode part in station.GetNodes("PART"))
                    stationParts[PidOf(part)] = part;
            }
            ConfigNode root = null;
            if (liveRootPid != 0u && !stationParts.TryGetValue(liveRootPid, out root))
                foreach (uint same in SpawnIdentityMap.SamePartPids(liveRootPid))
                    if (stationParts.TryGetValue(same, out root))
                        break;
            if (root == null || !stationParts.TryGetValue(partPid, out ConfigNode port)
                || !TryReadPose(root, out Vector3 rootPosition, out Quaternion rootRotation)
                || !TryReadPose(port, out Vector3 portPosition, out Quaternion portRotation))
                return false;
            Quaternion toRoot = TrajectoryMath.PureInverse(rootRotation);
            position = TrajectoryMath.PureRotateVector(toRoot, portPosition - rootPosition);
            rotation = TrajectoryMath.PureMultiply(toRoot, portRotation);
            return true;
        }

        // Read here, not through GhostVisualBuilder: the approach plan holds this class, and must not hang on the ghost builder.
        private static bool TryReadPose(ConfigNode part, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            if (!TryReadNumbers(part.GetValue("pos") ?? part.GetValue("position"), 3, out float[] p)
                || !TryReadNumbers(part.GetValue("rot") ?? part.GetValue("rotation"), 4, out float[] r))
                return false;
            position = new Vector3(p[0], p[1], p[2]);
            rotation = new Quaternion(r[0], r[1], r[2], r[3]);
            return true;
        }

        private static bool TryReadNumbers(string value, int count, out float[] numbers)
        {
            numbers = new float[count];
            string[] fields = value?.Split(',');
            if (fields == null || fields.Length != count)
                return false;
            for (int i = 0; i < count; i++)
                if (!float.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]))
                    return false;
            return true;
        }

        /// <summary>How much of the port's turn a ship at <paramref name="offset"/> from the station's root takes:
        /// all of it at the port and on the first metres away from it, none from
        /// <see cref="StationPortTurn.FarMeters"/> on.</summary>
        internal double WeightAt(Vector3d offset, Vector3 recordedPort)
            => StationPortTurn.Weight(
                (offset - (Vector3d)recordedPort).magnitude - (shipOnStation - (Vector3d)recordedPort).magnitude);
    }

    /// <summary>
    /// The turn of a station's port since the recording, as a motion of the whole station the ship is drawn on: the
    /// recorded place of the port goes over to where the port is now, and the ship with it. Pure.
    /// </summary>
    internal static class StationPortTurn
    {
        /// <summary>Up to this much farther from the port than docked, the ship takes the whole turn.</summary>
        internal const double NearMeters = 10.0;
        /// <summary>From this much farther on it takes none of it, and flies in as recorded.</summary>
        internal const double FarMeters = 100.0;
        /// <summary>A port nearer to its recorded place than this was not turned: a loaded station flexes.</summary>
        internal const double StillMeters = 0.05;
        internal const double StillDegrees = 1.0;

        /// <summary>The share of the turn at <paramref name="metersOut"/> farther from the port than docked. Pure.</summary>
        internal static double Weight(double metersOut)
        {
            if (double.IsNaN(metersOut) || metersOut >= FarMeters)
                return 0.0;
            if (metersOut <= NearMeters)
                return 1.0;
            double x = (FarMeters - metersOut) / (FarMeters - NearMeters);
            return x * x * (3.0 - 2.0 * x);
        }

        /// <summary>Whether the port stands elsewhere on the station than recorded. Pure.</summary>
        internal static bool IsTurned(Vector3 recordedPos, Quaternion recordedRot, Vector3 livePos, Quaternion liveRot)
            => (livePos - recordedPos).magnitude > StillMeters
                || TrajectoryMath.ComputeQuaternionAngleDegrees(recordedRot, liveRot) > StillDegrees;

        /// <summary>
        /// The turn of the port on the station's root, with the sign that says which way round a part of it goes: the
        /// shorter one. Near half a circle both are as short and noise would pick one anew every frame, with the ship on
        /// the other side of the station, so there it keeps to the way of <paramref name="last"/> (all zero: none yet).
        /// Pure.
        /// </summary>
        internal static Quaternion WayRound(Quaternion recordedRot, Quaternion liveRot, Quaternion last)
        {
            Quaternion q = TrajectoryMath.PureNormalize(
                TrajectoryMath.PureMultiply(liveRot, TrajectoryMath.PureInverse(recordedRot)));
            float side = q.w;
            if (Math.Abs(q.w) < NearHalfTurnW)
            {
                side = q.x * last.x + q.y * last.y + q.z * last.z + q.w * last.w;
                if (side == 0f)
                    side = Math.Abs(q.x) > 0.5f ? q.x : Math.Abs(q.y) > 0.5f ? q.y : q.z;
            }
            return side < 0f ? new Quaternion(-q.x, -q.y, -q.z, -q.w) : q;
        }

        // Within about 11 degrees of half a circle.
        private const float NearHalfTurnW = 0.1f;

        // The share w of a turn, about its own axis and the way round its sign says.
        private static Quaternion Part(Quaternion turn, float w)
        {
            double sin = Math.Sqrt((double)turn.x * turn.x + (double)turn.y * turn.y + (double)turn.z * turn.z);
            if (sin < 1e-6)
                return Quaternion.identity;
            double half = Math.Atan2(sin, turn.w) * w;
            float k = (float)(Math.Sin(half) / sin);
            return new Quaternion(turn.x * k, turn.y * k, turn.z * k, (float)Math.Cos(half));
        }

        /// <summary>
        /// Moves the station's pose, <paramref name="stationPos"/> and <paramref name="stationRot"/>, so that a place
        /// recorded on it follows the port: with <paramref name="weight"/> 1 what stood on the recorded port stands on
        /// the live one, with less it is that far on the way, turned about the port by that share of
        /// <paramref name="fullTurn"/> (<see cref="WayRound"/>). Pure.
        /// </summary>
        internal static void Apply(
            Vector3 recordedPos, Vector3 livePos, Quaternion fullTurn, double weight,
            ref Vector3d stationPos, ref Quaternion stationRot)
        {
            if (!(weight > 0.0))
                return;
            float w = (float)Math.Min(1.0, weight);
            Quaternion turn = Part(fullTurn, w);
            Vector3 port = recordedPos + (livePos - recordedPos) * w;
            Vector3 shift = port - TrajectoryMath.PureRotateVector(turn, recordedPos);
            stationPos += TrajectoryMath.PureRotateVector(stationRot, shift);
            stationRot = TrajectoryMath.PureMultiply(stationRot, turn);
        }
    }
}
