using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Makes a rewind point's ship with no usable stored orbit loadable (todo
    /// REFLY-PAD-SPLIT-NAN-ORBIT). Pure over the save's <c>VESSEL</c> nodes.
    /// <para>
    /// How the orbit is lost: a part released while its ship is still packed (the first moments on
    /// the pad) becomes a vessel whose <c>OrbitDriver</c> tracks a kinematic rigidbody, and stock's
    /// <c>OrbitDriver.TrackRigidbody</c> then keeps the driver's initial zero velocity.
    /// <c>Orbit.UpdateFromFixedVectors</c> makes of it a conic through the body's centre: SMA =
    /// 0/0 when the eccentricity rounds to 1, else half the radius. The rewind point is saved one
    /// frame later with the vessel reading FLYING, and on load stock propagates a FLYING vessel
    /// along its orbit (<c>ProtoVessel.Load</c>: update mode UPDATE) and removes it when the
    /// position is NaN (<c>OrbitDriver.updateFromParameters</c>).
    /// </para>
    /// <para>
    /// Why the repair is a LANDED ship and not a new orbit: stock keeps a loaded vessel packed for
    /// at least 25 frames (<c>Vessel.PhysicsHoldExpired</c>), and a packed FLYING vessel falls
    /// along its orbit for that time, straight into the pad it stands on. A LANDED one is held at
    /// its stored latitude, longitude and altitude (<c>VesselPrecalculate.SetLandedPosRot</c>),
    /// which is what the split itself did, and <c>Vessel.checkLanded</c> reads the ground contact
    /// again once physics runs. <c>skipGroundPositioning</c> keeps the unpack from moving it to
    /// the ground (<c>Vessel.GoOffRails</c>). Its velocity is then the ground's, so this holds only
    /// for a part of a ship that stood on the ground.
    /// </para>
    /// </summary>
    internal static class RewindPointOrbitRepair
    {
        /// <summary>
        /// A periapsis this close to the body's centre (m) is a conic of a ship at rest against
        /// the stars. A ship at rest on the ground is far above it (0.14 m/s at Kerbin's surface).
        /// </summary>
        internal const double MinPeriapsisRadius = 1e-3;

        /// <summary>How far from the standing ship of the split a ship may be to be part of it.</summary>
        internal const double MaxSplitDistanceDegrees = 0.1;

        internal enum Outcome
        {
            NotNeeded = 0,
            HeldInPlace = 1,
            /// <summary>No ship of the split stands on the ground, and stock will remove this one.</summary>
            CannotLoad = 2,
            /// <summary>As CannotLoad, but the orbit is finite: stock loads the ship with a wrong velocity.</summary>
            LeftAsStored = 3,
        }

        /// <summary>
        /// Repairs <paramref name="vessel"/> in place when stock would propagate it along an
        /// unusable orbit. <paramref name="splitVessels"/> are the rewind point's own ships.
        /// </summary>
        internal static Outcome Repair(ConfigNode vessel, IReadOnlyList<ConfigNode> splitVessels)
        {
            if (vessel == null || StandsOnTheGround(vessel))
                return Outcome.NotNeeded;
            string problem = DescribeUnusableOrbit(vessel.GetNode("ORBIT"), out bool nonFinite);
            if (problem == null)
                return Outcome.NotNeeded;

            string label = $"'{vessel.GetValue("name") ?? "<unnamed>"}' pid={vessel.GetValue("persistentId") ?? "<none>"} " +
                $"sit={vessel.GetValue("sit") ?? "<none>"} alt={vessel.GetValue("alt") ?? "<none>"} orbit={problem}";
            ConfigNode standing = FindStandingSplitVessel(vessel, splitVessels);
            if (standing == null)
            {
                ParsekLog.Warn("Rewind",
                    $"Re-Fly stored orbit unusable and no ship of the split stands on the ground: {label}" +
                    (nonFinite ? " - stock would remove it on load" : " - left as stored"));
                return nonFinite ? Outcome.CannotLoad : Outcome.LeftAsStored;
            }

            HoldInPlace(vessel, standing);
            ParsekLog.Info("Rewind",
                $"Re-Fly stored orbit unusable, ship held in place as LANDED until physics starts: {label} " +
                $"standingShipPid={standing.GetValue("persistentId") ?? "<none>"}");
            return Outcome.HeldInPlace;
        }

        /// <summary>
        /// The problem with a stored orbit, or null when stock can propagate it.
        /// <paramref name="nonFinite"/>: stock would remove the vessel. A missing key is not
        /// judged: stock reads it as zero.
        /// </summary>
        internal static string DescribeUnusableOrbit(ConfigNode orbit, out bool nonFinite)
        {
            nonFinite = false;
            if (orbit == null)
                return null;
            double Read(string key) =>
                double.TryParse(orbit.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                    ? value : 0.0;
            double sma = Read("SMA");
            double ecc = Read("ECC");
            nonFinite = OrbitReseed.HasNonFiniteOrbitElement(
                sma, ecc, Read("INC"), Read("LPE"), Read("LAN"), Read("MNA"), Read("EPH"), out string elements);
            if (nonFinite)
                return "non-finite(" + elements + ")";
            if (!orbit.HasValue("SMA") || !orbit.HasValue("ECC"))
                return null;
            return Math.Abs(sma * (1.0 - ecc)) < MinPeriapsisRadius ? "through-the-centre" : null;
        }

        /// <summary>
        /// Stock does not propagate such a vessel (<c>ProtoVessel.Load</c>: update mode IDLE), so
        /// its stored orbit does not matter; stock itself saves pad ships with a NaN one.
        /// </summary>
        internal static bool StandsOnTheGround(ConfigNode vessel)
        {
            return IsTrue(vessel.GetValue("landed")) || IsTrue(vessel.GetValue("splashed"));
        }

        private static bool IsTrue(string value) => bool.TryParse(value, out bool parsed) && parsed;

        private static ConfigNode FindStandingSplitVessel(ConfigNode vessel, IReadOnlyList<ConfigNode> splitVessels)
        {
            for (int i = 0; i < (splitVessels?.Count ?? 0); i++)
            {
                ConfigNode candidate = splitVessels[i];
                if (candidate != null && !ReferenceEquals(candidate, vessel)
                    && StandsOnTheGround(candidate) && AreClose(vessel, candidate))
                    return candidate;
            }
            return null;
        }

        private static bool AreClose(ConfigNode a, ConfigNode b)
        {
            string bodyA = a.GetNode("ORBIT")?.GetValue("REF");
            if (bodyA == null || !string.Equals(bodyA, b.GetNode("ORBIT")?.GetValue("REF"), StringComparison.Ordinal))
                return false;
            if (!VesselSnapshotOps.TryGetSnapshotDouble(a, "lat", out double latA)
                || !VesselSnapshotOps.TryGetSnapshotDouble(a, "lon", out double lonA)
                || !VesselSnapshotOps.TryGetSnapshotDouble(b, "lat", out double latB)
                || !VesselSnapshotOps.TryGetSnapshotDouble(b, "lon", out double lonB))
                return false;
            double dLat = latA - latB;
            double dLon = OrbitReseed.WrapLongitudeDegrees(lonA - lonB) * Math.Cos(latA * Math.PI / 180.0);
            return Math.Sqrt(dLat * dLat + dLon * dLon) <= MaxSplitDistanceDegrees;
        }

        private static void HoldInPlace(ConfigNode vessel, ConfigNode standing)
        {
            vessel.SetValue("sit", "LANDED", true);
            vessel.SetValue("landed", "True", true);
            vessel.SetValue("skipGroundPositioning", "True", true);
            // Without it Vessel.GoOffRails moves a one-part vessel to the ground all the same.
            vessel.SetValue("skipGroundPositioningForDroppedPart", "True", true);

            // The orbit a standing ship is stored with; the first tick computes its own.
            ConfigNode orbit = standing.GetNode("ORBIT").CreateCopy();
            if (DescribeUnusableOrbit(orbit, out _) != null)
            {
                int.TryParse(orbit.GetValue("REF"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int body);
                orbit = new ConfigNode("ORBIT");
                VesselSnapshotOps.WriteCanonicalSurfaceOrbitValues(orbit, body);
            }
            ConfigNode stored = vessel.GetNode("ORBIT");
            stored.ClearData();
            orbit.CopyTo(stored);
        }
    }
}
