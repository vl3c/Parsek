using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>What the live game says of its home world; read by <c>RaceSitesWorld.ReadKerbin</c>.</summary>
    internal sealed class KerbinReading
    {
        /// <summary>The loaded plugin that changes planets or moves the space center; null for none.</summary>
        internal string PlanetMod;

        /// <summary>False when there is no home world with terrain; then nothing below is read.</summary>
        internal bool HasTerrain;
        internal double RadiusMeters;
        internal double RotationSeconds;
        internal double GravParameter;

        /// <summary>The numbers stock places the space center by; false when it is not there.</summary>
        internal bool HasSpaceCenter;
        internal double SpaceCenterX;
        internal double SpaceCenterY;
        internal double SpaceCenterZ;
        internal double SpaceCenterRise;
        internal double SpaceCenterAngle;

        /// <summary>Ground heights at <c>KerbinFingerprint.Points</c>, in that order, metres above
        /// sea level.</summary>
        internal double[] Heights;
    }

    /// <summary>
    /// Whether Kerbin is the stock one (multiplayer design 7.2, 7.3, case 24). The site tables and
    /// everything players share are places on stock Kerbin, so a race runs on no other. The other planets may
    /// be a planet mod's (<see cref="RacePlanetPlace"/>).
    /// </summary>
    internal static class KerbinFingerprint
    {
        /// <summary>One place and its stock ground height.</summary>
        internal readonly struct GroundPoint
        {
            internal readonly double Latitude;
            internal readonly double Longitude;
            internal readonly double HeightMeters;

            internal GroundPoint(double latitude, double longitude, double heightMeters)
            {
                Latitude = latitude;
                Longitude = longitude;
                HeightMeters = heightMeters;
            }
        }

        internal const double RadiusMeters = 600000.0;
        internal const double RotationSeconds = 21549.425183089825;
        internal const double GravParameter = 3.5316e12;

        // The stock KSC's own placement, as spike S4a read it.
        internal const double SpaceCenterX = 157000.0;
        internal const double SpaceCenterY = -1000.0;
        internal const double SpaceCenterZ = -570000.0;
        internal const double SpaceCenterRise = 42.7;
        internal const double SpaceCenterAngle = -15.0;

        /// <summary>
        /// Heights are equal to the bit in every process and on every install measured (spike S5), so
        /// this only allows for another machine's rounding. A different ground differs by far more
        /// somewhere among the points.
        /// </summary>
        internal const double HeightToleranceMeters = 1.0;

        private const double RelativeTolerance = 1e-5;
        private const double PlaceToleranceMeters = 1.0;
        private const double AngleToleranceDegrees = 0.1;

        /// <summary>
        /// The first one is the stock launch pad, which stock's own flat ground makes; the others lie
        /// far from every site of a race and from the opposite side of the stock KSC, where its flat
        /// ground answers too. Heights read in stock KSP 1.12.5 on 2026-12-23, the same to the last bit in
        /// race and single-player saves of three processes.
        /// </summary>
        internal static readonly GroundPoint[] Points =
        {
            new GroundPoint(HomeSpaceCenter.StockPadLatitude, HomeSpaceCenter.StockPadLongitude, 64.78),
            new GroundPoint(20.6709, -146.4968, 426.0148620622931),
            new GroundPoint(45.29, 136.11, 734.38047425658442),
            new GroundPoint(-45.0, 60.0, 1063.7283642762341),
            new GroundPoint(80.0, -30.0, 30.0),
            new GroundPoint(-1.52, -71.91, 114.75211689784192),
            new GroundPoint(2.0, 18.8, 386.16006973630283),
            new GroundPoint(6.0, 106.7, -861.182124482817),
            new GroundPoint(-5.0, -162.3, 770.30439933482558),
        };

        // KSC Switcher moves the space center when the player says so, also after this was read. Kopernicus is
        // not one: it builds Kerbin anew from KSP's own numbers, and what a pack changes on it is measured below.
        private static readonly string[] PlanetMods = { "KSCSwitcher" };

        internal static bool IsPlanetMod(string assemblyName)
            => Array.Exists(PlanetMods, m => string.Equals(m, assemblyName, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Null when <paramref name="kerbin"/> is stock Kerbin, else the first difference, without
        /// blanks: <c>mod:KSCSwitcher</c>, <c>radius:1200000</c>, <c>height:45.29,136.11=903.1</c>.
        /// </summary>
        internal static string FindDifference(KerbinReading kerbin)
        {
            if (kerbin.PlanetMod != null)
                return "mod:" + kerbin.PlanetMod.Replace(' ', '_');
            if (!kerbin.HasTerrain)
                return "no-terrain";
            if (!Near(kerbin.RadiusMeters, RadiusMeters, RadiusMeters * RelativeTolerance))
                return "radius:" + F(kerbin.RadiusMeters);
            if (!Near(kerbin.RotationSeconds, RotationSeconds, RotationSeconds * RelativeTolerance))
                return "rotation:" + F(kerbin.RotationSeconds);
            if (!Near(kerbin.GravParameter, GravParameter, GravParameter * RelativeTolerance))
                return "gravity:" + F(kerbin.GravParameter);
            if (!kerbin.HasSpaceCenter)
                return "no-space-center";
            if (!Near(kerbin.SpaceCenterX, SpaceCenterX, PlaceToleranceMeters)
                || !Near(kerbin.SpaceCenterY, SpaceCenterY, PlaceToleranceMeters)
                || !Near(kerbin.SpaceCenterZ, SpaceCenterZ, PlaceToleranceMeters)
                || !Near(kerbin.SpaceCenterRise, SpaceCenterRise, PlaceToleranceMeters)
                || !Near(kerbin.SpaceCenterAngle, SpaceCenterAngle, AngleToleranceDegrees))
                return "space-center:" + F(kerbin.SpaceCenterX, kerbin.SpaceCenterY, kerbin.SpaceCenterZ,
                    kerbin.SpaceCenterRise, kerbin.SpaceCenterAngle);
            for (int i = 0; i < Points.Length; i++)
                if (!Near(kerbin.Heights[i], Points[i].HeightMeters, HeightToleranceMeters))
                    return "height:" + F(Points[i].Latitude, Points[i].Longitude) + "=" + F(kerbin.Heights[i]);
            return null;
        }

        /// <summary>Every number of <paramref name="kerbin"/> in full, for the log.</summary>
        internal static string Describe(KerbinReading kerbin)
            => "mod=" + (kerbin.PlanetMod ?? "none") + " radius=" + F(kerbin.RadiusMeters)
                + " rotation=" + F(kerbin.RotationSeconds) + " gravity=" + F(kerbin.GravParameter)
                + " center=" + (kerbin.HasSpaceCenter ? F(kerbin.SpaceCenterX, kerbin.SpaceCenterY,
                    kerbin.SpaceCenterZ, kerbin.SpaceCenterRise, kerbin.SpaceCenterAngle) : "none")
                + " heights=" + (kerbin.Heights != null ? F(kerbin.Heights) : "none");

        // False for a value that is no number.
        private static bool Near(double value, double stock, double tolerance)
            => Math.Abs(value - stock) <= tolerance;

        /// <summary>The numbers in full, with commas between.</summary>
        private static string F(params double[] values)
            => string.Join(",", Array.ConvertAll(values, v => v.ToString("R", CultureInfo.InvariantCulture)));
    }
}
