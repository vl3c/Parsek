using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// What KSP has loaded of <see cref="RaceWorldValues"/>, read anew at every call: a slider of stock's
    /// debug menu moves a physics setting until KSP is closed, through every save. Never read from
    /// <c>Physics.cfg</c>, which misses that menu and what ModuleManager patched.
    /// </summary>
    internal static class WorldValuesProbe
    {
        /// <summary>Throws, naming it, for a setting or a curve this KSP does not have.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static RaceWorldReading Read()
        {
            var reading = new RaceWorldReading();
            foreach (string name in RaceWorldValues.Settings)
                reading.Physics[name] = new[] { Convert.ToDouble(Property(name).GetValue(null, null)) };
            foreach (string name in RaceWorldValues.DragCurves)
                reading.Physics[name] = ReadCurve((FloatCurve)Property(name).GetValue(null, null));
            foreach (string set in RaceWorldValues.LiftSets)
            {
                PhysicsGlobals.LiftingSurfaceCurve curves = PhysicsGlobals.GetLiftingSurfaceCurve(set);
                if (curves == null)
                    throw new InvalidDataException("PhysicsGlobals has no lift curves " + set);
                foreach (string curve in RaceWorldValues.LiftCurves)
                    reading.Physics[RaceWorldValues.LiftCurveName(set, curve)] =
                        ReadCurve((FloatCurve)LiftCurveField(curve).GetValue(curves));
            }
            Dictionary<string, string> grounds = ReadGrounds();
            foreach (CelestialBody body in FlightGlobals.Bodies)
            {
                string name = GameplayFingerprint.Clean(body.bodyName);
                reading.Planets[name] = ReadPlanet(body);
                reading.Places[name] = ReadPlace(body, grounds);
            }
            return reading;
        }

        /// <summary>The settings alone, which is little enough to do once a second.</summary>
        internal static double[] ReadSettings()
        {
            return RaceWorldValues.Settings.Select(name => Convert.ToDouble(Property(name).GetValue(null, null))).ToArray();
        }

        internal static PropertyInfo Property(string name)
        {
            return typeof(PhysicsGlobals).GetProperty(name, BindingFlags.Public | BindingFlags.Static)
                ?? throw new InvalidDataException("PhysicsGlobals has no " + name);
        }

        internal static FieldInfo LiftCurveField(string name)
        {
            return typeof(PhysicsGlobals.LiftingSurfaceCurve).GetField(name)
                ?? throw new InvalidDataException("LiftingSurfaceCurve has no " + name);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double[] ReadCurve(FloatCurve curve)
        {
            return RaceWorldValues.Points.Select(p => (double)curve.Evaluate(p)).ToArray();
        }

        /// <param name="grounds">Of <see cref="PlanetGround.Read"/>.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static RacePlanetPlace ReadPlace(CelestialBody body, Dictionary<string, string> grounds)
        {
            Orbit orbit = body.orbitDriver != null ? body.orbitDriver.orbit : null;
            string ground;
            // Decompiled CelestialBody: rotationAngle = initialRotation + 360 * UT / rotationPeriod.
            var place = new RacePlanetPlace { StartRotation = body.initialRotation };
            if (body.pqsController == null)
                place.Terrain = RacePlanetPlace.NoGround;
            else if (grounds.TryGetValue(GameplayFingerprint.Clean(body.bodyName), out ground))
                place.Terrain = ground;
            if (orbit == null)
                return place;
            place.Parent = GameplayFingerprint.Clean(body.referenceBody.bodyName);
            place.Lan = orbit.LAN;
            place.ArgumentOfPeriapsis = orbit.argumentOfPeriapsis;
            place.MeanAnomaly = orbit.meanAnomalyAtEpoch;
            place.Epoch = orbit.epoch;
            return place;
        }

        /// <summary>The terrain of the planets as mods made it, by planet; Kopernicus reads the first config of its name alone.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Dictionary<string, string> ReadGrounds()
        {
            return PlanetGround.Read(GameDatabase.Instance.GetConfigNodes(RaceModCatalog.PlanetConfig).FirstOrDefault());
        }

        /// <summary>In the order of <see cref="RaceWorldValues.PlanetValues"/>.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double[] ReadPlanet(CelestialBody body)
        {
            // The Sun has no orbit.
            Orbit orbit = body.orbitDriver != null ? body.orbitDriver.orbit : null;
            // A body that keeps one face to its parent gets its orbit's period once the planets move
            // (decompiled CelestialBody.CBUpdate), which at the main menu they may not have done.
            double rotation = body.tidallyLocked && orbit != null && orbit.period != 0 ? orbit.period : body.rotationPeriod;
            return new[]
            {
                body.Radius, body.GeeASL, rotation, body.atmosphere ? body.atmosphereDepth : 0, body.atmosphere ? body.atmDensityASL : 0,
                body.atmosphere && body.atmosphereContainsOxygen ? 1 : 0,
                orbit != null ? orbit.semiMajorAxis : 0, orbit != null ? orbit.eccentricity : 0, orbit != null ? orbit.inclination : 0,
            };
        }
    }
}
