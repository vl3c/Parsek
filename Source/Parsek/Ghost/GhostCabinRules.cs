using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>One crewed cabin of a replayed ship: the part, its stock interior and who sits in it.</summary>
    internal sealed class GhostCabinSpec
    {
        /// <summary>The part's persistentId in the snapshot the ghost was built from.</summary>
        internal uint PartPid;
        internal string PartName;
        /// <summary>The name of the part's <c>INTERNAL</c> config, stock's key for the interior.</summary>
        internal string InteriorName;
        /// <summary>The part's crew in the snapshot's order; stock seats an unseated crew in that order.</summary>
        internal readonly List<string> Crew = new List<string>();
        /// <summary>Whose eyes the view uses: a place in <see cref="Crew"/>, and the seat of that number.</summary>
        internal int Viewer;

        /// <summary>The same cabin with the same crew, so the one that is built can stay.</summary>
        internal bool SameCabin(GhostCabinSpec other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other == null || PartPid != other.PartPid || InteriorName != other.InteriorName || Crew.Count != other.Crew.Count) return false;
            for (int i = 0; i < Crew.Count; i++)
                if (Crew[i] != other.Crew[i]) return false;
            return true;
        }
    }

    /// <summary>
    /// Pure rules of the cabin (IVA) view of a replayed ship (docs/dev/design-far-watch.md 7.9).
    /// The instrument formulas are stock's own (decompiled KSP 1.12.5, the class named at each).
    /// </summary>
    internal static class GhostCabinRules
    {
        /// <summary>The crewed parts that have an interior, in the order of the ship's parts.</summary>
        internal static List<GhostCabinSpec> ReadCabins(ConfigNode snapshot,
            Func<string, string> partNameOf, Func<string, string> interiorOf)
        {
            var found = new List<GhostCabinSpec>();
            ConfigNode[] parts = snapshot != null ? snapshot.GetNodes("PART") : null;
            for (int i = 0; parts != null && i < parts.Length; i++)
            {
                string[] crew = parts[i].GetValues("crew");
                if (crew == null || crew.Length == 0) continue;
                if (!uint.TryParse(parts[i].GetValue("persistentId"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out uint pid) || pid == 0)
                    continue;
                string name = partNameOf(parts[i].GetValue("name") ?? parts[i].GetValue("part"));
                string interior = string.IsNullOrEmpty(name) ? null : interiorOf(name);
                if (string.IsNullOrEmpty(interior)) continue;
                var spec = new GhostCabinSpec { PartPid = pid, PartName = name, InteriorName = interior };
                for (int c = 0; c < crew.Length; c++)
                    if (!string.IsNullOrEmpty(crew[c]))
                        spec.Crew.Add(crew[c]);
                if (spec.Crew.Count > 0)
                    found.Add(spec);
            }
            return found;
        }

        /// <summary>The name of a cabin's view: "IVA, Jebediah Kerman".</summary>
        internal static string ViewName(GhostCabinSpec cabin) => "IVA, " + cabin.Crew[0];

        /// <summary>
        /// Whether the speed reads orbital, as stock switches it (<c>FlightGlobals.UpdateSpeedMode</c>):
        /// up at <paramref name="switchUp"/> body radii, back down at <paramref name="switchDown"/>.
        /// </summary>
        internal static bool OrbitSpeedShown(bool shownNow, double altitude, double bodyRadius, double switchUp, double switchDown)
        {
            return shownNow ? !(altitude < bodyRadius * switchDown) : altitude > bodyRadius * switchUp;
        }

        /// <summary>The unit of a speed on the cabin's display (<c>InternalSpeed.OnUpdate</c>).</summary>
        internal enum SpeedUnit { MetersPerSecond, KilometersPerSecond, MegametersPerSecond }

        /// <summary>The number, format and unit of a speed on the cabin's display (<c>InternalSpeed.OnUpdate</c>).</summary>
        internal static double SpeedNumber(double speed, out string format, out SpeedUnit unit)
        {
            unit = SpeedUnit.MetersPerSecond;
            if (speed >= 10000000.0)
            {
                unit = SpeedUnit.MegametersPerSecond;
                speed /= 1000000.0;
            }
            else if (speed >= 10000.0)
            {
                unit = SpeedUnit.KilometersPerSecond;
                speed /= 1000.0;
            }
            format = speed >= 1000.0 ? "N0" : speed >= 100.0 ? "F1" : "F2";
            return speed;
        }

        /// <summary>The turn in degrees, 0 to 360, of an altimeter hand that goes round once in
        /// <paramref name="metersPerTurn"/> (<c>InternalAltimeterThreeHands</c>: 1, 10 and 100 km).</summary>
        internal static float AltimeterHandDegrees(double altitude, double metersPerTurn)
        {
            double turns = altitude / metersPerTurn;
            return (float)((turns - Math.Floor(turns)) * 360.0);
        }

        /// <summary>The atmosphere gauge's place, 0 (no air) to 1 (sea level) (<c>InternalAtmosphereDepth</c>).</summary>
        internal static float AirGauge(double density, double seaLevelDensity)
        {
            if (!(density > 0.0) || !(seaLevelDensity > 0.0)) return 0f;
            return (float)Math.Pow(Math.Min(1.0, density / seaLevelDensity), 0.25);
        }

        /// <summary>The radar altimeter's height: over the ground, or over the sea where the ground is below it.</summary>
        internal static double RadarHeight(double altitude, double terrainAltitude)
        {
            return terrainAltitude > 0.0 ? altitude - terrainAltitude : altitude;
        }

        /// <summary>One step of the head's turn, kept inside stock's limits (<c>InternalCamera</c>).</summary>
        internal static void StepLook(ref float pitch, ref float yaw, float pitchStep, float yawStep,
            float minPitch, float maxPitch, float maxYaw)
        {
            pitch = Math.Max(minPitch, Math.Min(maxPitch, pitch + pitchStep));
            yaw = Math.Max(-maxYaw, Math.Min(maxYaw, yaw + yawStep));
        }
    }
}
