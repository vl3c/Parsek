using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// KSP's physics settings and planets as one install has them loaded, or as the race content table
    /// holds them: a setting's one value or a curve's at <see cref="RaceWorldValues.Points"/>, and a
    /// planet's <see cref="RaceWorldValues.PlanetValues"/>, by name.
    /// </summary>
    internal sealed class RaceWorldReading
    {
        internal readonly Dictionary<string, double[]> Physics = new Dictionary<string, double[]>(StringComparer.Ordinal);
        internal readonly Dictionary<string, double[]> Planets = new Dictionary<string, double[]>(StringComparer.Ordinal);
        /// <summary>Of each of <see cref="Planets"/>.</summary>
        internal readonly Dictionary<string, RacePlanetPlace> Places = new Dictionary<string, RacePlanetPlace>(StringComparer.Ordinal);
    }

    /// <summary>One value that is another one than the table's. <see cref="What"/> is null for a planet that is not there.</summary>
    internal struct RaceValueDifference
    {
        /// <summary>The setting or the planet.</summary>
        internal string Name;
        /// <summary>A curve's point, or which of the planet's values; empty for a plain setting.</summary>
        internal string What;
        internal double Here, There;
        /// <summary>What a player reads in their place, for a value that is no number.</summary>
        internal string HereText, ThereText;
    }

    /// <summary>
    /// The short list of physics settings and planet values every flight of a race is flown under
    /// (design 7.2): what makes flying easier or harder, never what only looks other. The list is frozen
    /// with the first content table, as <see cref="GameplayFingerprint"/>'s is.
    /// </summary>
    internal static class RaceWorldValues
    {
        /// <summary>
        /// Public static properties of stock's <c>PhysicsGlobals</c>; a switch is 1 or 0. Each is read by the
        /// classes behind it (decompiled KSP 1.12.5).
        /// </summary>
        internal static readonly string[] Settings =
        {
            // Air: FlightIntegrator, ModuleParachute, PartBuoyancy, ModuleLiftingSurface.
            "DragMultiplier", "DragCubeMultiplier", "AngularDragMultiplier", "BodyLiftMultiplier", "LiftMultiplier", "LiftDragMultiplier",
            "ApplyDrag", "ApplyDragToNonPhysicsParts", "DragUsesAcceleration", "DragCubesUseSpherical",
            // Heat: FlightIntegrator, ModuleEngines, Part.
            "StandardSpecificHeatCapacity", "InternalHeatProductionFactor", "RadiationFactor", "ConductionFactor",
            "SkinInternalConductionFactor", "SkinSkinConductionFactor", "NewtonianTemperatureFactor", "NewtonianConvectionFactorBase",
            "NewtonianConvectionFactorTotal", "NewtonianMachTempLerpStartMach", "NewtonianMachTempLerpEndMach",
            "NewtonianMachTempLerpExponent", "MachTemperatureScalar", "MachTemperatureVelocityExponent", "MachConvectionFactor",
            "MachConvectionDensityExponent", "MachConvectionVelocityExponent", "TurbulentConvectionStart", "TurbulentConvectionEnd",
            "TurbulentConvectionMult", "FullConvectionAreaMin",
            "ThermalRadiationEnabled", "ThermalConductionEnabled", "ThermalConvectionEnabled",
            // Breaking: PartJoint, PartBuoyancy.
            "JointBreakForceFactor", "JointBreakTorqueFactor", "RigidJointBreakForceFactor", "RigidJointBreakTorqueFactor",
            "BuoyancyCrashToleranceMult", "BuoyancyMinCrashMult",
            // The crew's mass: Part, PartLoader, KerbalEVA.
            "KerbalCrewMass", "PerSeatReduction", "PerCommandSeatReduction",
        };

        /// <summary>Curves that are properties of <c>PhysicsGlobals</c> themselves.</summary>
        internal static readonly string[] DragCurves =
        {
            "DragCurveTip", "DragCurveSurface", "DragCurveTail", "DragCurveMultiplier", "DragCurveCd", "DragCurveCdPower",
            "DragCurvePseudoReynolds",
        };

        /// <summary>Stock's sets of <c>PhysicsGlobals.GetLiftingSurfaceCurve</c>.</summary>
        internal static readonly string[] LiftSets = { "Default", "BodyLift", "CapsuleBottom", "SpeedBrake" };

        /// <summary>The fields of a lift set.</summary>
        internal static readonly string[] LiftCurves = { "liftCurve", "liftMachCurve", "dragCurve", "dragMachCurve" };

        /// <summary>
        /// Where a curve is read. They follow the curves' own keys (Mach up to 25, angles and coefficients 0
        /// to 1, the Reynolds curve far above); behind its last key a curve stays flat. Values and not
        /// keys, because a file written anew with other rounding is the same curve.
        /// </summary>
        internal static readonly float[] Points = { 0f, 0.3f, 0.5f, 0.7f, 0.85f, 1f, 1.1f, 1.5f, 2f, 5f, 10f, 25f, 100f, 1000f };

        /// <summary>A planet's values, in this order, as a player reads them. What a body has none of is 0.</summary>
        internal static readonly string[] PlanetValues =
        {
            "radius", "gravity", "rotation", "air height", "air density", "oxygen", "orbit", "eccentricity", "inclination",
        };

        internal static string LiftCurveName(string set, string curve) => set + "." + curve;

        /// <summary>Every name a table must have, with how many values it has.</summary>
        internal static readonly Dictionary<string, int> PhysicsNames = Settings.ToDictionary(s => s, s => 1, StringComparer.Ordinal);

        static RaceWorldValues()
        {
            foreach (string curve in DragCurves.Concat(LiftSets.SelectMany(s => LiftCurves.Select(c => LiftCurveName(s, c)))))
                PhysicsNames.Add(curve, Points.Length);
        }

        /// <summary>
        /// Equal but for what nobody can feel (owner, 2026-12-22: small differences are accepted): 0.1
        /// percent, and next to nothing for a value that is 0 in stock. False for a value that is no number.
        /// </summary>
        internal static bool Near(double a, double b)
        {
            return Math.Abs(a - b) <= 0.001 * Math.Max(Math.Abs(a), Math.Abs(b)) + 0.000001;
        }

        /// <summary>A line of the dump and the table, behind its name: seven digits, as KSP's own file has them.</summary>
        internal static string LineOf(double[] values)
        {
            return string.Join("|", values.Select(v => v == 0 ? "0" : v.ToString("G7", CultureInfo.InvariantCulture)));
        }

        internal static bool TryReadLine(IEnumerable<string> cells, int count, out double[] values)
        {
            values = null;
            var read = new List<double>();
            foreach (string cell in cells)
            {
                double value;
                if (!double.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || double.IsNaN(value)
                    || double.IsInfinity(value))
                    return false;
                read.Add(value);
            }
            if (read.Count == count)
                values = read.ToArray();
            return values != null;
        }

        /// <summary>The planets here that the table does not have, by name.</summary>
        internal static List<string> PlanetsNotIn(RaceWorldReading table, RaceWorldReading here)
        {
            return here.Planets.Keys.Where(p => !table.Planets.ContainsKey(p)).OrderBy(p => p, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// Every value that is another one here: a setting once, a curve at its first point that is, a planet
        /// once per value, and then its <see cref="RacePlanetPlace"/>. Only the table's planets are asked for; <see cref="PlanetsNotIn"/> has the others.
        /// </summary>
        internal static void Compare(RaceWorldReading table, RaceWorldReading here, List<RaceValueDifference> physics,
            List<RaceValueDifference> planets)
        {
            foreach (string name in PhysicsNames.Keys)
            {
                double[] seen = here.Physics[name], known = table.Physics[name];
                int at = 0;
                while (at < known.Length && Near(seen[at], known[at]))
                    at++;
                if (at < known.Length)
                    physics.Add(new RaceValueDifference
                    {
                        Name = name, What = known.Length == 1 ? "" : Points[at].ToString(CultureInfo.InvariantCulture),
                        Here = seen[at], There = known[at],
                    });
            }
            foreach (KeyValuePair<string, double[]> known in table.Planets)
            {
                double[] seen;
                if (!here.Planets.TryGetValue(known.Key, out seen))
                {
                    planets.Add(new RaceValueDifference { Name = known.Key });
                    continue;
                }
                for (int i = 0; i < PlanetValues.Length; i++)
                {
                    if (!Near(seen[i], known.Value[i]))
                        planets.Add(new RaceValueDifference { Name = known.Key, What = PlanetValues[i], Here = seen[i], There = known.Value[i] });
                }
                foreach (string[] other in RacePlanetPlace.Differences(here.Places[known.Key], table.Places[known.Key]))
                    planets.Add(new RaceValueDifference { Name = known.Key, What = other[0], HereText = other[1], ThereText = other[2] });
            }
        }
    }
}
