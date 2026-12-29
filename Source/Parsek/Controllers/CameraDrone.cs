using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>Result of the per-tick drone state validation (design-far-watch.md 6.3 step 4).</summary>
    internal enum CameraDroneStateCheck
    {
        Valid,
        NonFinite,
        BelowBody,
        /// <summary>Energy within rounding of zero: stock's elements lose the position.</summary>
        Parabolic,
        /// <summary>Too little sideways speed: the eccentricity rounds to 1 and the orbit can read NaN.</summary>
        Radial,
    }

    /// <summary>
    /// The far-watch camera drone (design-far-watch.md section 6): a one-part, unowned,
    /// invisible, collider-less Debris vessel that becomes the active vessel while a far ghost is
    /// watched, so the player ship can stay packed on rails. Pure helpers (node shape, placement,
    /// terrain floor, state validation) are internal static and unit-tested; the live calls are
    /// thin and keep every Unity / FlightGlobals read inside a NoInlining core.
    /// </summary>
    internal static class CameraDrone
    {
        private const string Tag = "CameraDrone";
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        internal const string PartName = "strutCube";
        internal const double SpawnOffsetMeters = 50.0;
        internal const double HandbackOffsetMeters = 300.0;
        internal const double HandbackRetryOffsetMeters = 100.0;
        internal const double FloorBaseMeters = FarWatchWarpLimits.CameraDroneFloorBaseMeters;
        internal const double OriginShiftMeters = 500.0;
        internal const double BelowRadiusToleranceMeters = 1000.0;
        /// <summary>
        /// An orbit is parabolic to stock when its energy, as <c>v^2 r / mu - 2</c>, is this close
        /// to zero: the semi-major axis then keeps too few digits (about 1 km off at 1e-7).
        /// </summary>
        internal const double ParabolicEnergyBand = 2e-6;
        /// <summary>
        /// The least <c>|1 - e^2|</c> a written bound orbit may have. Stock's element round trip
        /// places a vessel to about <c>1e-15 r / |1 - e^2|</c>, so this keeps it within
        /// centimetres; at 0 (no sideways speed at all) the semi-major axis or the anomaly is NaN.
        /// </summary>
        internal const double MinBoundEccentricityGap = 1e-8;
        /// <summary>
        /// The same for an open orbit, whose hyperbolic Kepler solve in stock overflows to NaN when
        /// e is too near 1 for where the vessel is on it, at the write or ticks later. Measured on
        /// stock's <c>Orbit</c> from Gilly to the Sun over ticks of 0.02 s to 20,000 s, it fails
        /// up to 4.8e-7, whatever the body and the tick.
        /// </summary>
        internal const double MinOpenEccentricityGap = 1e-6;

        /// <summary>
        /// The stock part modules the strutCube carries (KOSNameTag is a mod's module and is
        /// install-dependent, so it is allowed but not required). A new stock module on the part
        /// reds <c>CameraDroneBuildNodeTests</c> and the in-game build check.
        /// </summary>
        internal static readonly string[] ExpectedStockPartModules = { "ModuleCargoPart" };

        /// <summary>Module names allowed on the drone part on top of the stock list (mods).</summary>
        internal static readonly string[] AllowedModPartModules = { "KOSNameTag" };

        internal static readonly string[] ExpectedVesselModules =
            { "FlightIntegrator", "AxisGroupsModule", "SuspensionLoadBalancer" };

        /// <summary>Vessel modules a mod adds to every ship, harmless on the drone (it has no tanks).</summary>
        internal static readonly string[] AllowedModVesselModules = { BackgroundResourceBridge.ModuleName };

        // ------------------------------------------------------------------ identity

        /// <summary>True when <paramref name="v"/> is the drone (pid AND guid).</summary>
        internal static bool Is(Vessel v)
        {
            if (ReferenceEquals(v, null))
                return false;
            return CameraDroneIdentity.IsDrone(v.persistentId, v.id);
        }

        /// <summary>True while the drone exists and is the active vessel.</summary>
        internal static bool IsActive()
        {
            if (!CameraDroneIdentity.Exists)
                return false;
            return IsActiveCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsActiveCore()
        {
            try
            {
                Vessel active = FlightGlobals.ActiveVessel;
                return active != null && Is(active);
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ------------------------------------------------------------------ node shape (pure)

        /// <summary>
        /// The DISCOVERY node of the drone: level None with an infinite unobserved and reference
        /// lifetime, written with the keys <c>DiscoveryInfo.Save</c> writes. A finite lifetime
        /// would let <c>ScenarioDiscoverableObjects</c> kill the active drone (section 5).
        /// </summary>
        internal static ConfigNode BuildDiscoveryNode(double ut)
        {
            var node = new ConfigNode("DISCOVERY");
            node.AddValue("state", ((int)DiscoveryLevels.None).ToString(ic));
            node.AddValue("lastObservedTime", ut.ToString("G17", ic));
            node.AddValue("lifetime", double.PositiveInfinity.ToString("G17", ic));
            node.AddValue("refTime", double.PositiveInfinity.ToString("G17", ic));
            node.AddValue("size", ((int)UntrackedObjectClass.A).ToString(ic));
            return node;
        }

        /// <summary>
        /// Applies the drone's flags over a stock <c>ProtoVessel.CreateVesselNode</c> node
        /// (section 6.2): no spawn settle, no ground positioning, persistent, never autocleaned,
        /// never landed or splashed, the given non-landed situation, the drone name and type
        /// Debris, no crew, and the discovery node of <see cref="BuildDiscoveryNode"/>.
        /// </summary>
        internal static void ApplyDroneNodeFlags(ConfigNode vesselNode, string situation, double ut)
        {
            if (vesselNode == null)
                return;
            vesselNode.SetValue("name", CameraDroneIdentity.DroneVesselName, true);
            vesselNode.SetValue("type", VesselType.Debris.ToString(), true);
            vesselNode.SetValue("vesselSpawning", "False", true);
            vesselNode.SetValue("skipGroundPositioning", "True", true);
            vesselNode.SetValue("prst", "True", true);
            vesselNode.SetValue("cln", "False", true);
            vesselNode.SetValue("landed", "False", true);
            vesselNode.SetValue("splashed", "False", true);
            vesselNode.SetValue("landedAt", "", true);
            vesselNode.SetValue("sit", string.IsNullOrEmpty(situation) ? "ORBITING" : situation, true);
            vesselNode.RemoveNodes("DISCOVERY");
            vesselNode.AddNode(BuildDiscoveryNode(ut));
            ConfigNode[] parts = vesselNode.GetNodes("PART");
            for (int i = 0; i < parts.Length; i++)
                parts[i].RemoveValues("crew");
        }

        /// <summary>
        /// Every way <paramref name="vesselNode"/> differs from the drone contract of section 6.2;
        /// empty when it matches. The live build refuses a node with any problem, and the unit
        /// test pins the same function.
        /// </summary>
        internal static List<string> DescribeNodeProblems(ConfigNode vesselNode)
        {
            var problems = new List<string>();
            if (vesselNode == null)
            {
                problems.Add("node-null");
                return problems;
            }
            Expect(problems, vesselNode, "name", CameraDroneIdentity.DroneVesselName);
            Expect(problems, vesselNode, "type", VesselType.Debris.ToString());
            Expect(problems, vesselNode, "vesselSpawning", "False");
            Expect(problems, vesselNode, "skipGroundPositioning", "True");
            Expect(problems, vesselNode, "prst", "True");
            Expect(problems, vesselNode, "cln", "False");
            Expect(problems, vesselNode, "landed", "False");
            Expect(problems, vesselNode, "splashed", "False");
            string sit = vesselNode.GetValue("sit");
            if (sit == "LANDED" || sit == "SPLASHED" || sit == "PRELAUNCH")
                problems.Add("sit=" + sit);
            ConfigNode[] discs = vesselNode.GetNodes("DISCOVERY");
            if (discs.Length != 1)
            {
                problems.Add("discovery-count=" + discs.Length.ToString(ic));
            }
            else
            {
                ConfigNode d = discs[0];
                if (d.GetValue("state") != ((int)DiscoveryLevels.None).ToString(ic))
                    problems.Add("discovery-state=" + (d.GetValue("state") ?? "(none)"));
                if (!IsPositiveInfinity(d.GetValue("lifetime")))
                    problems.Add("discovery-lifetime=" + (d.GetValue("lifetime") ?? "(none)"));
                if (!IsPositiveInfinity(d.GetValue("refTime")))
                    problems.Add("discovery-refTime=" + (d.GetValue("refTime") ?? "(none)"));
            }
            ConfigNode[] parts = vesselNode.GetNodes("PART");
            if (parts.Length != 1)
                problems.Add("part-count=" + parts.Length.ToString(ic));
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].HasValue("crew"))
                    problems.Add("crew-on-part-" + i.ToString(ic));
                string pn = parts[i].GetValue("name");
                if (pn != PartName && pn != "sensorBarometer")
                    problems.Add("part-name=" + (pn ?? "(none)"));
            }
            return problems;
        }

        private static void Expect(List<string> problems, ConfigNode node, string key, string want)
        {
            string got = node.GetValue(key);
            if (!string.Equals(got, want, StringComparison.Ordinal))
                problems.Add(key + "=" + (got ?? "(none)"));
        }

        private static bool IsPositiveInfinity(string value)
        {
            double d;
            return value != null
                && double.TryParse(value, NumberStyles.Float, ic, out d)
                && double.IsPositiveInfinity(d);
        }

        /// <summary>
        /// Module names present on the built drone that the contract does not allow, plus the
        /// expected stock part and vessel modules that are missing. Empty when the build matches.
        /// </summary>
        internal static List<string> DescribeModuleProblems(
            IList<string> partModules, IList<string> vesselModules)
        {
            var problems = new List<string>();
            var part = new HashSet<string>(partModules ?? new string[0], StringComparer.Ordinal);
            var vessel = new HashSet<string>(vesselModules ?? new string[0], StringComparer.Ordinal);
            foreach (string m in part)
            {
                if (Array.IndexOf(ExpectedStockPartModules, m) < 0 && Array.IndexOf(AllowedModPartModules, m) < 0)
                    problems.Add("unexpected-part-module=" + m);
            }
            foreach (string m in ExpectedStockPartModules)
                if (!part.Contains(m)) problems.Add("missing-part-module=" + m);
            foreach (string m in vessel)
                if (Array.IndexOf(ExpectedVesselModules, m) < 0 && Array.IndexOf(AllowedModVesselModules, m) < 0)
                    problems.Add("unexpected-vessel-module=" + m);
            foreach (string m in ExpectedVesselModules)
                if (!vessel.Contains(m)) problems.Add("missing-vessel-module=" + m);
            return problems;
        }

        // ------------------------------------------------------------------ placement (pure)

        /// <summary>
        /// Where the drone stands beside the ship (sections 6.2 and 7.2 step 1): in flight,
        /// <paramref name="offsetMeters"/> along the ship's orbit normal with the ship's velocity;
        /// landed or splashed, straight up along the body radius and surface-held, because the
        /// orbit normal is horizontal there and a free Kepler arc falls into the ground.
        /// Returns false on a degenerate input (zero radius, zero or radial velocity in flight).
        /// </summary>
        internal static bool TryComputeBesideShip(
            Vector3d shipWorldPos, Vector3d bodyWorldPos, Vector3d shipObtVelWorld,
            bool shipLandedOrSplashed, double offsetMeters,
            out Vector3d droneWorldPos, out bool surfaceHeld)
        {
            droneWorldPos = shipWorldPos;
            surfaceHeld = shipLandedOrSplashed;
            Vector3d r = new Vector3d(
                shipWorldPos.x - bodyWorldPos.x, shipWorldPos.y - bodyWorldPos.y, shipWorldPos.z - bodyWorldPos.z);
            double rLen = Length(r);
            if (!(rLen > 0.0) || double.IsNaN(rLen) || double.IsInfinity(rLen))
                return false;
            Vector3d dir;
            if (shipLandedOrSplashed)
            {
                dir = Scale(r, 1.0 / rLen);
            }
            else
            {
                Vector3d n = Cross(r, shipObtVelWorld);
                double nLen = Length(n);
                if (!(nLen > 1e-9 * rLen) || double.IsNaN(nLen) || double.IsInfinity(nLen))
                    return false;
                dir = Scale(n, 1.0 / nLen);
            }
            droneWorldPos = new Vector3d(
                shipWorldPos.x + dir.x * offsetMeters,
                shipWorldPos.y + dir.y * offsetMeters,
                shipWorldPos.z + dir.z * offsetMeters);
            return true;
        }

        private static Vector3d Cross(Vector3d a, Vector3d b)
        {
            return new Vector3d(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        }

        private static double Length(Vector3d a)
        {
            return Math.Sqrt(a.x * a.x + a.y * a.y + a.z * a.z);
        }

        private static Vector3d Scale(Vector3d a, double s)
        {
            return new Vector3d(a.x * s, a.y * s, a.z * s);
        }

        // ------------------------------------------------------------------ terrain floor (pure)

        /// <summary>
        /// The floor above the ground the drone is kept at (section 6.3 step 3):
        /// <c>20 m + max(0, -v_up * dt) + 0.5 * g * dt^2</c>, with <paramref name="gameDtSeconds"/>
        /// the game time until the next write. A non-finite input reads as 0.
        /// </summary>
        internal static double TerrainFloorMeters(double verticalSpeed, double gameDtSeconds, double gravity)
        {
            return FarWatchWarpLimits.TerrainFloorMeters(verticalSpeed, gameDtSeconds, gravity);
        }

        /// <summary>
        /// The altitude written for the drone: the target altitude raised to the floor above the
        /// ground (sea level over an ocean). <paramref name="clamped"/> is true when it was raised.
        /// </summary>
        internal static double ClampAltitudeToFloor(
            double targetAltitude, double terrainAltitude, bool overOcean, double floorMeters, out bool clamped)
        {
            double ground = overOcean ? Math.Max(0.0, terrainAltitude) : terrainAltitude;
            if (double.IsNaN(ground) || double.IsInfinity(ground)) ground = 0.0;
            double min = ground + floorMeters;
            clamped = !(targetAltitude >= min);
            return clamped ? min : targetAltitude;
        }

        /// <summary>
        /// The altitude an unwritten follow tick holds the drone at: where it stands, but never
        /// under the ground plus the drone's terrain floor (<see cref="TerrainFloorMeters"/>
        /// for a drone standing still, as a landed ghost's follow writes). Stock has already moved
        /// the drone along its arc this tick, kilometres into the ground at a high warp.
        /// </summary>
        internal static double UnwrittenHoldAltitude(double altitudeM, double terrainM, bool overOcean,
            double gravity, double tickGameSeconds)
        {
            bool raised;
            return ClampAltitudeToFloor(altitudeM, terrainM, overOcean,
                TerrainFloorMeters(0.0, tickGameSeconds, gravity), out raised);
        }

        // ------------------------------------------------------------------ validation (pure)

        /// <summary>
        /// Section 6.3 step 4: a state is written only when position and velocity are finite,
        /// the radius is above the body radius less 1 km, and stock's <c>Orbit</c> can hold the
        /// orbit (a NaN orbit makes <c>OrbitDriver</c> destroy the active vessel): its energy is
        /// not zero, and it has enough sideways speed, which <see cref="MakeHoldable"/> gives it.
        /// An eccentricity near 1 is not the test: a vessel standing near a pole of a slowly
        /// turning body has one, and stock holds it to under a millimetre.
        /// </summary>
        internal static CameraDroneStateCheck ValidateState(
            Vector3d relPos, Vector3d relVel, double bodyRadius, double gravParameter)
        {
            if (!IsFinite(relPos) || !IsFinite(relVel) || double.IsNaN(bodyRadius) || double.IsNaN(gravParameter))
                return CameraDroneStateCheck.NonFinite;
            double r = Length(relPos);
            if (!(r > 0.0) || r <= bodyRadius - BelowRadiusToleranceMeters)
                return CameraDroneStateCheck.BelowBody;
            if (gravParameter > 0.0)
            {
                double ecc = Eccentricity(relPos, relVel, gravParameter);
                if (double.IsNaN(ecc) || double.IsInfinity(ecc))
                    return CameraDroneStateCheck.NonFinite;
                double energy = EnergyFromEscape(relPos, relVel, gravParameter);
                if (Math.Abs(energy) < ParabolicEnergyBand)
                    return CameraDroneStateCheck.Parabolic;
                if (Math.Abs(energy) * SidewaysShare(relPos, relVel, gravParameter) < RequiredEccentricityGap(energy))
                    return CameraDroneStateCheck.Radial;
            }
            return CameraDroneStateCheck.Valid;
        }

        /// <summary>
        /// Gives a state too little sideways speed to be held (<see cref="CameraDroneStateCheck.Radial"/>)
        /// the least that stock holds, along the sideways direction it has or any when it has
        /// none, at the same total speed where there is one (the energy is kept). Under 0.2 m/s
        /// for a ghost at rest at a pole, or one whose own motion cancels the body's turning; the
        /// next write replaces it. True when <paramref name="relVel"/>
        /// changed.
        /// </summary>
        internal static bool MakeHoldable(Vector3d relPos, ref Vector3d relVel, double gravParameter)
        {
            if (!IsFinite(relPos) || !IsFinite(relVel) || !(gravParameter > 0.0))
                return false;
            double r = Length(relPos);
            if (!(r > 0.0))
                return false;
            double energy = EnergyFromEscape(relPos, relVel, gravParameter);
            double size = Math.Abs(energy);
            double gap = RequiredEccentricityGap(energy);
            if (double.IsNaN(energy) || double.IsInfinity(energy) || size < ParabolicEnergyBand
                || size * SidewaysShare(relPos, relVel, gravParameter) >= gap)
                return false;
            Vector3d up = Scale(relPos, 1.0 / r);
            double vUp = relVel.x * up.x + relVel.y * up.y + relVel.z * up.z;
            var side = new Vector3d(relVel.x - up.x * vUp, relVel.y - up.y * vUp, relVel.z - up.z * vUp);
            double sideSpeed = Length(side);
            double v2 = relVel.x * relVel.x + relVel.y * relVel.y + relVel.z * relVel.z;
            // Under a billionth of the speed the remainder is rounding and not sideways at all.
            if (!(sideSpeed > 1e-9 * Math.Sqrt(v2)))
            {
                side = Cross(up, Math.Abs(up.z) < 0.9 ? new Vector3d(0, 0, 1) : new Vector3d(1, 0, 0));
                sideSpeed = Length(side);
            }
            double wanted = Math.Sqrt(1.05 * gap / size * gravParameter / r);
            double newUp = Math.Sqrt(Math.Max(0.0, v2 - wanted * wanted)) * (vUp < 0.0 ? -1.0 : 1.0);
            side = Scale(side, wanted / sideSpeed);
            relVel = new Vector3d(side.x + up.x * newUp, side.y + up.y * newUp, side.z + up.z * newUp);
            return true;
        }

        /// <summary><c>v^2 r / mu - 2</c>: under 0 bound, 0 at escape speed, over 0 open.</summary>
        private static double EnergyFromEscape(Vector3d r, Vector3d v, double mu)
        {
            return (v.x * v.x + v.y * v.y + v.z * v.z) * Length(r) / mu - 2.0;
        }

        /// <summary>The sideways speed squared over the circular speed squared, <c>|r x v|^2 / (r mu)</c>.</summary>
        private static double SidewaysShare(Vector3d r, Vector3d v, double mu)
        {
            double h = Length(Cross(r, v));
            return h * h / (Length(r) * mu);
        }

        /// <summary>The least <c>|1 - e^2|</c> (which is <c>|energy| * sideways share</c>) stock holds at this energy.</summary>
        internal static double RequiredEccentricityGap(double energyFromEscape)
        {
            return energyFromEscape > 0.0 ? MinOpenEccentricityGap : MinBoundEccentricityGap;
        }

        internal static double Eccentricity(Vector3d r, Vector3d v, double mu)
        {
            double rLen = Length(r);
            double v2 = v.x * v.x + v.y * v.y + v.z * v.z;
            double rv = r.x * v.x + r.y * v.y + r.z * v.z;
            double a = v2 - mu / rLen;
            double ex = (a * r.x - rv * v.x) / mu;
            double ey = (a * r.y - rv * v.y) / mu;
            double ez = (a * r.z - rv * v.z) / mu;
            return Math.Sqrt(ex * ex + ey * ey + ez * ez);
        }

        private static bool IsFinite(Vector3d a)
        {
            return !(double.IsNaN(a.x) || double.IsNaN(a.y) || double.IsNaN(a.z)
                || double.IsInfinity(a.x) || double.IsInfinity(a.y) || double.IsInfinity(a.z));
        }

        // ------------------------------------------------------------------ live build / inert / write / die

        /// <summary>
        /// Builds and loads the drone at <paramref name="worldPos"/> with world orbital velocity
        /// <paramref name="worldObtVel"/>. The identity is registered BEFORE <c>pv.Load</c>, so
        /// the vessel GameEvents the load fires already skip it. Returns null with a reason on
        /// failure, leaving no identity behind.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Vessel TryBuild(
            CelestialBody body, Vector3d worldPos, Vector3d worldObtVel, bool surfaceHeld, out string why)
        {
            why = null;
            ProtoVessel pv = null;
            try
            {
                Game game = HighLogic.CurrentGame;
                if (game == null || game.flightState == null || body == null)
                {
                    why = "no-game";
                    return null;
                }
                double ut = Planetarium.GetUniversalTime();
                MakeHoldableForWrite(worldPos - body.position, ref worldObtVel, body, "build");
                var orbit = new Orbit();
                orbit.UpdateFromStateVectors((worldPos - body.position).xzy, worldObtVel.xzy, body, ut);
                string part;
                ConfigNode vn = BuildDroneVesselNode(orbit, ut, surfaceHeld ? "FLYING" : "ORBITING", out part, out why);
                if (vn == null)
                {
                    ParsekLog.Error(Tag, "build refused: " + why);
                    return null;
                }
                pv = new ProtoVessel(vn, game);
                CameraDroneIdentity.SetDrone(pv.persistentId, pv.vesselID);
                game.flightState.protoVessels.Add(pv);
                pv.Load(game.flightState);
                if (pv.vesselRef == null)
                {
                    why = "no-vesselRef";
                    game.flightState.protoVessels.Remove(pv);
                    CameraDroneIdentity.Clear("build-failed");
                    return null;
                }
                pv.vesselRef.vesselType = VesselType.Debris;
                ParsekLog.Info(Tag, string.Format(ic,
                    "built drone pid={0} guid={1} part={2} body={3} surfaceHeld={4} sit={5}",
                    pv.persistentId, pv.vesselID.ToString("N"), part, body.bodyName, surfaceHeld,
                    vn.GetValue("sit")));
                return pv.vesselRef;
            }
            catch (Exception ex)
            {
                why = "threw:" + ex.GetType().Name;
                ParsekLog.Error(Tag, "build threw " + ex.GetType().Name + ": " + ex.Message);
                try
                {
                    if (pv != null && HighLogic.CurrentGame != null && HighLogic.CurrentGame.flightState != null)
                        HighLogic.CurrentGame.flightState.protoVessels.Remove(pv);
                }
                catch (Exception) { }
                CameraDroneIdentity.Clear("build-threw");
                return null;
            }
        }

        /// <summary>
        /// The drone's VESSEL node on <paramref name="orbit"/>: stock's own node builders, the
        /// drone flags of <see cref="ApplyDroneNodeFlags"/> and the defensive child nodes,
        /// checked against <see cref="DescribeNodeProblems"/>. Shared by <see cref="TryBuild"/>
        /// (a drone loaded beside the ship) and Mission Rewatch (a drone added to the rewound
        /// game's flight state before the flight start, design-mission-rewatch.md 5.3). Null
        /// with a reason when the node breaks the contract.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static ConfigNode BuildDroneVesselNode(Orbit orbit, double ut, string situation,
            out string part, out string why)
        {
            why = null;
            part = PartLoader.getPartInfoByName(PartName) != null ? PartName : "sensorBarometer";
            ConfigNode partNode = ProtoVessel.CreatePartNode(part, 0);
            ConfigNode vn = ProtoVessel.CreateVesselNode(
                CameraDroneIdentity.DroneVesselName, VesselType.Debris, orbit, 0,
                new[] { partNode }, BuildDiscoveryNode(ut));
            ApplyDroneNodeFlags(vn, situation, ut);
            GhostMapPresence.EnsureDefensiveVesselNodes(vn);
            List<string> problems = DescribeNodeProblems(vn);
            if (problems.Count > 0)
            {
                why = "node-contract:" + string.Join(",", problems.ToArray());
                return null;
            }
            return vn;
        }

        /// <summary>
        /// The Mission Rewatch drone's VESSEL node (design-mission-rewatch.md 5.3): parked on a
        /// circular equatorial orbit of <paramref name="body"/> at
        /// <see cref="RewatchDecisions.ParkingAltitudeMeters"/> above its radius, clear of the
        /// atmosphere and terrain. Its pid and guid are read back from the built ProtoVessel.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static ConfigNode BuildRewatchDroneNode(CelestialBody body, double ut, out string why)
        {
            why = null;
            if (body == null)
            {
                why = "no-body";
                return null;
            }
            double sma = body.Radius + RewatchDecisions.ParkingAltitudeMeters(body.atmosphere, body.atmosphereDepth);
            var orbit = new Orbit(0.0, 0.0, sma, 0.0, 0.0, 0.0, ut, body);
            string part;
            ConfigNode vn = BuildDroneVesselNode(orbit, ut, "ORBITING", out part, out why);
            if (vn != null)
            {
                vn.SetValue("lct", ut.ToString("R", ic), true);
                vn.SetValue("met", "0", true);
            }
            return vn;
        }

        /// <summary>
        /// Colliders and renderers off, parts hardened (the inert twin of the ghost marker's). A
        /// rewatch adopts a drone that already carries the flight camera, whose rig is left alone.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void MakeInert(Vessel v, string context)
        {
            if (v == null || v.parts == null) return;
            int colliders, renderers, cameraKept;
            GhostMapPresence.DisableOwnCollidersAndRenderers(v, out colliders, out renderers, out cameraKept);
            int parts = GhostMapPresence.HardenGhostVesselPartPhysics(v, "CameraDrone." + context);
            ParsekLog.Info(Tag, string.Format(ic,
                "drone made inert pid={0} context={1} parts={2} collidersDisabled={3} renderersDisabled={4} cameraKept={5}",
                v.persistentId, context ?? "(none)", parts, colliders, renderers, cameraKept));
        }

        /// <summary>The module names on the live drone, for the build contract check.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void CollectModuleNames(Vessel v, List<string> partModules, List<string> vesselModules)
        {
            if (v == null) return;
            if (v.parts != null)
            {
                for (int i = 0; i < v.parts.Count; i++)
                {
                    Part p = v.parts[i];
                    if (p == null || p.Modules == null) continue;
                    for (int m = 0; m < p.Modules.Count; m++)
                        if (p.Modules[m] != null) partModules.Add(p.Modules[m].GetType().Name);
                }
            }
            if (v.vesselModules != null)
            {
                for (int i = 0; i < v.vesselModules.Count; i++)
                    if (v.vesselModules[i] != null) vesselModules.Add(v.vesselModules[i].GetType().Name);
            }
        }

        /// <summary>One body whose stale rotating-frame flag a cross-body jump clears (6.3 step 2).</summary>
        internal struct CrossBodyFrameClear
        {
            internal string BodyName;
            /// <summary>True: through stock's <c>OrbitPhysicsManager.SetRotatingFrame(false)</c> (the body is dominant).</summary>
            internal bool ViaStock;
        }

        /// <summary>
        /// The rotating-frame flags a cross-body jump of the active drone clears before its first
        /// write at <paramref name="targetBody"/> (design-far-watch.md 6.3 step 2): every body but
        /// the target whose <c>inverseRotation</c> is set. Stock writes only the dominant body's
        /// flag (<c>OrbitPhysicsManager.setRotatingFrame</c>) and never clears the old body's at a
        /// dominant-body change, and a body with the flag set keeps driving
        /// <c>Planetarium.InverseRotAngle</c> and <c>Zup</c> (<c>CelestialBody.CBUpdate</c>). The
        /// dominant body is cleared through stock's own setter (it also fires
        /// <c>onRotatingFrameTransition</c> and moves unpacked vessels' velocities); any other is a
        /// direct field write. The target's flag is left to <c>CheckReferenceFrame</c> after the
        /// write, which sets or clears it by the drone's altitude as stock would.
        /// </summary>
        internal static List<CrossBodyFrameClear> PlanCrossBodyFrameClears(
            IList<string> bodyNames, IList<bool> inverseRotation, string targetBody, string dominantBody)
        {
            var plan = new List<CrossBodyFrameClear>();
            if (bodyNames == null || inverseRotation == null)
                return plan;
            int n = Math.Min(bodyNames.Count, inverseRotation.Count);
            for (int i = 0; i < n; i++)
            {
                string name = bodyNames[i];
                if (!inverseRotation[i] || string.IsNullOrEmpty(name)
                    || string.Equals(name, targetBody, StringComparison.Ordinal))
                    continue;
                plan.Add(new CrossBodyFrameClear
                {
                    BodyName = name,
                    ViaStock = string.Equals(name, dominantBody, StringComparison.Ordinal),
                });
            }
            return plan;
        }

        /// <summary>The SOI line of 16.2: <c>drone body from -> to recordingBody=b match=b</c>.</summary>
        internal static string FormatBodyChangeLine(string fromBody, string toBody, string recordingBody, uint pid)
        {
            string match = string.IsNullOrEmpty(recordingBody)
                ? "n/a"
                : (string.Equals(recordingBody, toBody, StringComparison.Ordinal) ? "True" : "False");
            return string.Format(ic, "drone body {0} -> {1} recordingBody={2} match={3} pid={4}",
                fromBody ?? "(none)", toBody ?? "(none)", string.IsNullOrEmpty(recordingBody) ? "none" : recordingBody,
                match, pid);
        }

        /// <summary>
        /// Writes a state onto the drone (section 6.3 step 5): orbit from Zup body-relative state
        /// vectors, orbit driver update, then the floating-origin shift and reference-frame check
        /// when the drone is the active vessel and far from the origin. A cross-body write of the
        /// active drone first clears the stale rotating-frame flags (6.3 step 2,
        /// <see cref="PlanCrossBodyFrameClears"/>) and logs both bodies' flags and
        /// <c>RefFrameIsRotating</c> before and after. <paramref name="recordingBody"/> is the
        /// watched recording's own body at this UT for the SOI line (null for a hold or hand-back
        /// write). Every writer (follow, hold point, hand-back) goes through here, so here a state
        /// with too little sideways speed is made holdable, and a non-finite one is refused
        /// (false, nothing written).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool WriteState(Vessel drone, CelestialBody body, Vector3d worldPos, Vector3d worldObtVel,
            string recordingBody = null, Quaternion? worldRotation = null)
        {
            if (drone == null || drone.orbitDriver == null || drone.orbit == null || body == null)
                return false;
            Vector3d rel = worldPos - body.position;
            if (!IsFinite(rel) || !IsFinite(worldObtVel))
            {
                ParsekLog.WarnRateLimited(Tag, "write-refused-non-finite", "state write refused: non-finite position or velocity body="
                    + body.bodyName + " pid=" + drone.persistentId.ToString(ic), 5.0);
                return false;
            }
            MakeHoldableForWrite(rel, ref worldObtVel, body, "write");
            // 6.3 step 5: the attitude goes first, because the orbit driver places the vessel by
            // its rotated local CoM (precedent TimeJumpManager.Placement). The navball reads the
            // active vessel's ReferenceTransform, which is the drone's one part.
            if (worldRotation.HasValue)
                drone.SetRotation(worldRotation.Value);
            double ut = Planetarium.GetUniversalTime();
            CelestialBody before = drone.orbit.referenceBody;
            bool crossBody = FarWatchDecisions.IsCrossBodyWrite(before != null ? before.bodyName : null, body.bodyName);
            bool active = drone == FlightGlobals.ActiveVessel;
            if (active && crossBody)
                ClearStaleRotatingFrames(before, body);
            drone.orbit.UpdateFromStateVectors(rel.xzy, worldObtVel.xzy, body, ut);
            drone.orbitDriver.updateFromParameters();
            bool far = active && drone.transform.position.magnitude > OriginShiftMeters;
            if (far)
                FloatingOrigin.SetOffset(drone.transform.position);
            if (active && (far || crossBody))
                OrbitPhysicsManager.CheckReferenceFrame();
            if (crossBody)
            {
                ParsekLog.Info(Tag, FormatBodyChangeLine(before != null ? before.bodyName : null, body.bodyName,
                    recordingBody, drone.persistentId));
                if (active)
                    ParsekLog.Info(Tag, "cross-body frame after: " + DescribeFrame(before, body));
            }
            return true;
        }

        /// <summary><see cref="MakeHoldable"/> on a state about to be written, with its log line.</summary>
        private static void MakeHoldableForWrite(Vector3d relPos, ref Vector3d velocity, CelestialBody body, string context)
        {
            Vector3d asked = velocity;
            if (!MakeHoldable(relPos, ref velocity, body.gravParameter))
                return;
            ParsekLog.InfoRateLimited(Tag, "made-holdable-" + context, string.Format(ic,
                "state given sideways speed so stock can hold it context={0} body={1} askedSpeed={2:F4} addedSpeed={3:F4} radiusM={4:F0}",
                context, body.bodyName, Length(asked), Length(velocity - asked), Length(relPos)), 30.0);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ClearStaleRotatingFrames(CelestialBody before, CelestialBody target)
        {
            ParsekLog.Info(Tag, "cross-body frame before: " + DescribeFrame(before, target));
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            if (bodies == null)
                return;
            var names = new List<string>(bodies.Count);
            var flags = new List<bool>(bodies.Count);
            for (int i = 0; i < bodies.Count; i++)
            {
                names.Add(bodies[i] != null ? bodies[i].bodyName : null);
                flags.Add(bodies[i] != null && bodies[i].inverseRotation);
            }
            CelestialBody dominant = OrbitPhysicsManager.DominantBody;
            List<CrossBodyFrameClear> plan = PlanCrossBodyFrameClears(names, flags, target.bodyName,
                dominant != null ? dominant.bodyName : null);
            var done = new List<string>(plan.Count);
            for (int p = 0; p < plan.Count; p++)
            {
                CelestialBody b = FlightGlobals.GetBodyByName(plan[p].BodyName);
                if (b == null)
                    continue;
                if (plan[p].ViaStock && b == OrbitPhysicsManager.DominantBody)
                    OrbitPhysicsManager.SetRotatingFrame(false);
                else
                    b.inverseRotation = false;
                done.Add(plan[p].BodyName + (plan[p].ViaStock ? "(stock)" : "(direct)"));
            }
            ParsekLog.Info(Tag, string.Format(ic, "cross-body frame cleared={0} target={1}",
                done.Count == 0 ? "none" : string.Join(",", done.ToArray()), target.bodyName));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string DescribeFrame(CelestialBody from, CelestialBody to)
        {
            CelestialBody dominant = OrbitPhysicsManager.DominantBody;
            return string.Format(ic, "from={0} fromInverseRotation={1} to={2} toInverseRotation={3} dominant={4} refFrameIsRotating={5}",
                from != null ? from.bodyName : "(none)", from != null && from.inverseRotation,
                to != null ? to.bodyName : "(none)", to != null && to.inverseRotation,
                dominant != null ? dominant.bodyName : "(none)", FlightGlobals.RefFrameIsRotating);
        }

        /// <summary>Destroys the drone. Only called once the ship is active again (section 6.5).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Destroy(Vessel drone, string reason)
        {
            if (drone == null) return;
            uint pid = drone.persistentId;
            bool active = drone == FlightGlobals.ActiveVessel;
            ParsekLog.Info(Tag, string.Format(ic, "destroying drone pid={0} active={1} reason={2}",
                pid, active, reason ?? "(none)"));
            GhostMapPresence.BeginGhostTeardown(); // GhostVesselDiePatch refuses every other Die()
            try
            {
                drone.Die();
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, "drone Die threw " + ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                GhostMapPresence.EndGhostTeardown();
            }
        }

        // ------------------------------------------------------------------ leak checks

        /// <summary>
        /// One line on whether a camera drone is in the flight's vessel list: after the teardown
        /// (the identity still names the destroyed drone's pid) and at every flight-ready (the
        /// identity is cleared on load, so only the name signature matches). Clean is Info at
        /// the teardown and Verbose at a flight load; a drone found is a Warn (design 7.2, 9).
        /// </summary>
        internal static void LogDronesLeft(string context, uint dronePid, uint expectedDronePid = 0u)
        {
            int vessels;
            int found;
            string detail;
            try
            {
                found = CountDronesInFlightCore(dronePid, expectedDronePid, out vessels, out detail);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, string.Format(ic, "{0} drone check read failed: {1}: {2}",
                    context ?? "(none)", ex.GetType().Name, ex.Message));
                return;
            }
            string line = FarWatchReturnChecks.FormatDroneCheckLine(context, found, vessels, detail);
            if (found > 0)
                ParsekLog.Warn(Tag, line);
            else if (string.Equals(context, FarWatchReturnChecks.DroneCheckTeardown, StringComparison.Ordinal))
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.Verbose(Tag, line);
        }

        // A ghost map vessel never carries the drone's name, so no ghost guard is needed here.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int CountDronesInFlightCore(uint dronePid, uint expectedDronePid, out int vessels, out string detail)
        {
            detail = null;
            List<Vessel> list = FlightGlobals.Vessels;
            vessels = list != null ? list.Count : 0;
            if (list == null)
                return 0;
            int found = 0;
            var parts = new List<string>();
            for (int i = 0; i < list.Count; i++)
            {
                Vessel v = list[i];
                if (ReferenceEquals(v, null))
                    continue;
                if (!FarWatchReturnChecks.IsLeftDrone(v.vesselName, v.vesselType, v.persistentId, dronePid, expectedDronePid))
                    continue;
                found++;
                if (parts.Count < 8)
                    parts.Add(string.Format(ic, "pid={0} sit={1} state={2}", v.persistentId, v.situation, v.state));
            }
            if (parts.Count > 0)
                detail = string.Join("; ", parts.ToArray());
            return found;
        }
    }
}
