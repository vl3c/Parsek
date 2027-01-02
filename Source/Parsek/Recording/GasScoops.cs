using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// SpaceDust's gas scoops (<c>ModuleSpaceDustHarvester</c>, also on Far Future Technologies' scoops;
    /// SpaceDustNext and SpaceDustUnbound add resources to the same modules): what they gather is mined
    /// cargo like a drill's. The module is no stock <c>BaseConverter</c>, so it is read by name (SpaceDust
    /// 0.5.5 source).
    ///
    /// <para>A scoop works in its own fixed update only and never catches up time it was unloaded: an
    /// unloaded ship is filled by SpaceDust's vessel module as the clock runs. So its gain is never a
    /// burst, and it changes with the speed, the altitude and the band the ship flies through, which one
    /// reading at the start of a stay does not bound. Its resources are therefore credited without a limit
    /// (<see cref="AddRates"/>), while the rate read is kept for the frame a window can miss at its
    /// edges.</para>
    /// </summary>
    internal static class GasScoops
    {
        private const string Tag = "Recorder";
        internal const string ModuleName = "ModuleSpaceDustHarvester";
        internal const string EnabledField = "Enabled";
        internal const string ResourcesField = "resources";
        internal const string HarvestTypeField = "HarvestType";
        internal const string IntakeAreaField = "IntakeArea";
        internal const string IntakeSpeedStaticField = "IntakeSpeedStatic";
        internal const string IntakeVelocityScaleField = "IntakeVelocityScale";
        internal const string PowerCostField = "PowerCost";
        internal const string MinimumPowerField = "minResToLeave";
        internal const string HarvestMethod = "DoFocusedHarvesting";
        internal const string HeatModuleField = "systemHeatModule";
        internal const string HeatEfficiencyField = "SystemEfficiency";
        internal const string HeatTemperatureField = "currentLoopTemperature";

        internal const string ResourceTypeName = "SpaceDust.HarvestedResource";
        internal const string ResourceNameField = "Name";
        internal const string ResourceEfficiencyField = "BaseEfficiency";
        internal const string ResourceDensityField = "density";

        internal const string MapTypeName = "SpaceDust.SpaceDustResourceMap";
        internal const string MapInstance = "Instance";
        internal const string MapSampleMethod = "SampleResource";

        internal const string VesselModuleTypeName = "SpaceDust.SpaceDustVessel";
        internal const string BackgroundListField = "backgroundHarvesters";
        internal const string BackgroundTypeName = "SpaceDust.SpaceDustHarvesterBackground";
        internal const string BackgroundMethod = "Process";

        private const string Atmosphere = "Atmosphere";
        private const string Exosphere = "Exosphere";
        private const BindingFlags Members =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Dictionary<Type, AccessTools.FieldRef<object, bool>> enabledByType =
            new Dictionary<Type, AccessTools.FieldRef<object, bool>>();

        /// <summary>One resource a scoop gathers and the most it can gather of it where the ship is now,
        /// units/s (the intake facing straight ahead, full power, a cool scoop).</summary>
        internal struct Rate
        {
            internal string Resource;
            internal double UnitsPerSecond;
        }

        internal static bool IsScoop(object module)
            => !ReferenceEquals(module, null) && module.GetType().Name == ModuleName;

        /// <summary>Is the scoop switched on. Read every physics frame: no allocation.</summary>
        internal static bool IsOn(object scoop)
        {
            if (ReferenceEquals(scoop, null))
                return false;
            Type type = scoop.GetType();
            if (!enabledByType.TryGetValue(type, out AccessTools.FieldRef<object, bool> enabled))
            {
                FieldInfo field = AccessTools.Field(type, EnabledField);
                enabled = field != null && field.FieldType == typeof(bool)
                    ? AccessTools.FieldRefAccess<object, bool>(field) : null;
                enabledByType[type] = enabled;
                if (enabled == null)
                    ParsekLog.Warn(Tag, $"Gas scoop: {type.FullName} has no switch named {EnabledField}; " +
                        "what it gathers has no recorded source");
            }
            return enabled != null && enabled(scoop);
        }

        /// <summary>Is the scoop switched on, false for one that is gone with its part.</summary>
        internal static bool IsOnAndAlive(PartModule scoop) => scoop != null && IsOn(scoop);

        /// <summary>The air or space a scoop takes in, cubic metres a second, its intake facing straight
        /// ahead: SpaceDust's own formula. Pure.</summary>
        internal static double IntakeVolume(double speed, double speedScale, double staticSpeed, double area)
            => (speed * speedScale + staticSpeed) * area;

        /// <summary>Units a second of a gas that weighs <paramref name="tonsPerUnit"/> a unit and is
        /// <paramref name="tonsPerCubicMetre"/> thick; NaN for a figure that cannot be used. Pure.</summary>
        internal static double UnitsPerSecond(
            double tonsPerCubicMetre, double intakeVolume, double efficiency, double tonsPerUnit)
        {
            double rate = tonsPerUnit > 0.0
                ? tonsPerCubicMetre * intakeVolume * efficiency / tonsPerUnit : double.NaN;
            return rate >= 0.0 && !double.IsInfinity(rate) ? rate : double.NaN;
        }

        /// <summary>
        /// Folds a scoop's resources into a window's rates. One that is switched on lifts the limit of each
        /// (<paramref name="plausible"/> infinite), except of a resource another converter aboard makes
        /// while the scoop finds none of it here: a refinery's catch-up after a load stays limited beside
        /// it. What the scoop can gather now, with what the others make, goes to
        /// <paramref name="uncapped"/> also when it is off, as at a window's close; a rate that could not
        /// be read counts as 0 there. Pure.
        /// </summary>
        internal static void AddRates(
            IList<Rate> scoops, bool on, Dictionary<string, double> plausible, Dictionary<string, double> uncapped)
        {
            for (int i = 0; scoops != null && i < scoops.Count; i++)
            {
                string name = scoops[i].Resource;
                if (string.IsNullOrEmpty(name))
                    continue;
                double rate = scoops[i].UnitsPerSecond;
                if (!uncapped.TryGetValue(name, out double sum))
                {
                    double others = 0.0;
                    if (plausible != null && plausible.TryGetValue(name, out double made) && !double.IsInfinity(made))
                        others = made;
                    sum = others;
                }
                uncapped[name] = sum + (rate > 0.0 && !double.IsInfinity(rate) ? rate : 0.0);
                if (on && plausible != null
                    && (rate > 0.0 || !plausible.TryGetValue(name, out double limit) || !(limit > 0.0)))
                    plausible[name] = double.PositiveInfinity;
            }
        }

        /// <summary>The gathering rates a window keeps: those of the resources without a limit in it.
        /// Null when none is left. Pure.</summary>
        internal static Dictionary<string, double> KeepUnlimited(
            Dictionary<string, double> plausible, Dictionary<string, double> uncapped)
        {
            if (plausible == null || uncapped == null)
                return uncapped;
            Dictionary<string, double> kept = null;
            foreach (KeyValuePair<string, double> rate in uncapped)
                if (plausible.TryGetValue(rate.Key, out double limit) && double.IsInfinity(limit))
                    (kept = kept ?? new Dictionary<string, double>(StringComparer.Ordinal))[rate.Key] = rate.Value;
            return kept;
        }

        /// <summary>Which scoops of the list are on, one bit each (the first 64). No allocation.</summary>
        internal static ulong SwitchedOn(IList<PartModule> scoops)
        {
            ulong on = 0;
            for (int i = 0; scoops != null && i < scoops.Count && i < 64; i++)
                if (IsOnAndAlive(scoops[i]))
                    on |= 1UL << i;
            return on;
        }

        /// <summary>What the scoop can gather where the ship is now. Empty when it names no resource.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<Rate> ReadRates(PartModule scoop, Vessel v)
        {
            string type = ModPartMember.ReadText(scoop, HarvestTypeField);
            bool air = v.atmDensity > 0.0;
            double volume = 0.0;
            if ((type == Atmosphere && air) || (type == Exosphere && !air))
            {
                ModPartMember.TryReadFloat(scoop, IntakeAreaField, out float area);
                ModPartMember.TryReadFloat(scoop, IntakeSpeedStaticField, out float staticSpeed);
                double scale = 1.0;
                if (type == Atmosphere
                    && ModPartMember.Resolve(scoop, IntakeVelocityScaleField)?.ReadValue(scoop) is FloatCurve curve)
                    scale = curve.Evaluate((float)v.mach);
                volume = IntakeVolume(
                    type == Atmosphere ? v.srf_velocity.magnitude : v.obt_velocity.magnitude,
                    scale, staticSpeed, area);
            }
            double radius = v.mainBody != null ? v.altitude + v.mainBody.Radius : 0.0;
            return ReadRates(scoop, volume, Sampler(scoop, v.mainBody, radius, v.latitude, v.longitude));
        }

        /// <summary>The same for a known intake volume and a reading of the gas around the ship.</summary>
        internal static List<Rate> ReadRates(object scoop, double intakeVolume, Func<string, double> tonsPerCubicMetre)
        {
            var rates = new List<Rate>();
            if (!(ModPartMember.Resolve(scoop, ResourcesField)?.ReadValue(scoop) is IEnumerable resources))
                return rates;
            foreach (object resource in resources)
            {
                string name = ModPartMember.ReadText(resource, ResourceNameField);
                if (string.IsNullOrEmpty(name))
                    continue;
                ModPartMember.TryReadFloat(resource, ResourceEfficiencyField, out float efficiency);
                double density = ModPartMember.Resolve(resource, ResourceDensityField)?.ReadValue(resource) is double d
                    ? d : double.NaN;
                double rate = intakeVolume > 0.0 && tonsPerCubicMetre != null
                    ? UnitsPerSecond(tonsPerCubicMetre(name), intakeVolume, efficiency, density) : 0.0;
                rates.Add(new Rate { Resource = name, UnitsPerSecond = rate });
            }
            return rates;
        }

        // SpaceDust's own reading of how much of a gas there is at a place, null when it cannot be asked.
        private static Func<string, double> Sampler(
            object scoop, CelestialBody body, double radius, double latitude, double longitude)
        {
            Type mapType = scoop.GetType().Assembly.GetType(MapTypeName);
            object map = mapType?.GetProperty(MapInstance, BindingFlags.Public | BindingFlags.Static)?.GetValue(null, null);
            MethodInfo sample = mapType?.GetMethod(MapSampleMethod, Members);
            if (map == null || sample == null || body == null)
                return null;
            return name => (double)sample.Invoke(map, new object[] { name, body, radius, latitude, longitude });
        }

        /// <summary>
        /// Lets every running scoop of a ship work through a time jump (owner ruling 2026-12-29, "Like stock
        /// time warp"), which it would not notice: it has no clock to catch up. SpaceDust's own code gathers
        /// the gas, a loaded ship's scoop over its usual step made as long as the jump, an unloaded ship's
        /// through the mod's own background work. Taken at the place and speed the ship has at the jump;
        /// a loaded scoop must have power then, and uses none for the jump, as the mod's background work
        /// uses none. Returns how many scoops worked.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int WorkThroughJump(Vessel v, double seconds)
        {
            if (v == null || !(seconds > 0.0) || double.IsInfinity(seconds))
                return 0;
            if (!v.loaded)
                return WorkUnloaded(v.vesselModules, seconds);
            int worked = 0;
            for (int i = 0; v.parts != null && i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                for (int m = 0; p != null && p.Modules != null && m < p.Modules.Count; m++)
                {
                    PartModule module = p.Modules[m];
                    if (IsScoop(module) && IsOn(module) && HasPower(v, module)
                        && WorkLoaded(module, seconds, TimeWarp.fixedDeltaTime, HeatEfficiency(module)))
                        worked++;
                }
            }
            return worked;
        }

        private static bool HasPower(Vessel v, PartModule scoop)
        {
            if (!ModPartMember.TryReadFloat(scoop, PowerCostField, out float cost))
                return false;
            ModPartMember.TryReadFloat(scoop, MinimumPowerField, out float leave);
            v.GetConnectedResourceTotals(PartResourceLibrary.ElectricityHashcode, out double charge, out double _);
            return charge > cost * TimeWarp.fixedDeltaTime + leave;
        }

        // With SystemHeat a hot scoop gathers less: its own curve over its loop's temperature.
        private static double HeatEfficiency(PartModule scoop)
        {
            var heat = ModPartMember.Resolve(scoop, HeatModuleField)?.ReadValue(scoop) as PartModule;
            var curve = ModPartMember.Resolve(scoop, HeatEfficiencyField)?.ReadValue(scoop) as FloatCurve;
            if (heat == null || curve == null
                || !ModPartMember.TryReadFloat(heat, HeatTemperatureField, out float temperature))
                return 1.0;
            return curve.Evaluate(temperature);
        }

        /// <summary>One scoop's own step, made <paramref name="seconds"/> long by the factor the method
        /// takes. False when the mod has no such method or it threw.</summary>
        internal static bool WorkLoaded(object scoop, double seconds, double stepSeconds, double efficiency)
        {
            if (!(stepSeconds > 0.0))
                return false;
            MethodInfo work = scoop.GetType().GetMethod(
                HarvestMethod, Members, null, new[] { typeof(double) }, null);
            return Invoke(work, scoop, efficiency * seconds / stepSeconds);
        }

        /// <summary>The unloaded ship's scoops through SpaceDust's own background work.</summary>
        internal static int WorkUnloaded(IEnumerable vesselModules, double seconds)
        {
            int worked = 0;
            foreach (object vesselModule in vesselModules ?? new object[0])
            {
                if (ReferenceEquals(vesselModule, null) || vesselModule.GetType().FullName != VesselModuleTypeName)
                    continue;
                if (!(AccessTools.Field(vesselModule.GetType(), BackgroundListField)?.GetValue(vesselModule)
                        is IEnumerable scoops))
                    continue;
                foreach (object scoop in scoops)
                {
                    MethodInfo work = scoop?.GetType().GetMethod(
                        BackgroundMethod, Members, null, new[] { typeof(float) }, null);
                    if (Invoke(work, scoop, (float)seconds))
                        worked++;
                }
            }
            return worked;
        }

        private static bool Invoke(MethodInfo work, object scoop, object amount)
        {
            if (work == null)
                return false;
            try
            {
                work.Invoke(scoop, new[] { amount });
                return true;
            }
            catch (Exception ex)
            {
                Exception cause = ex.InnerException ?? ex;
                ParsekLog.Warn(Tag, $"Gas scoop over a time jump: {scoop.GetType().Name}.{work.Name} threw " +
                    $"{cause.GetType().Name}: {cause.Message}");
                return false;
            }
        }
    }
}
