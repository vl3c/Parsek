using System;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>The mod's settings a ghost's trail follows, as the player has them now.</summary>
    internal struct ContrailSettings
    {
        internal float minAltitude, maxAltitude, fadeBand, emitInterval;
        /// <summary>How long a point of a trail lives in the look chosen now (s).</summary>
        internal float lifetime;
    }

    /// <summary>
    /// Reads the player's installed Contrails (1.5, source fe279f1) by name and hands it trails to
    /// draw. The mod keeps every trail in one public list: a trail with a source transform grows from
    /// it, one without fades by itself. Held by the flight scene's <see cref="GhostContrails"/>.
    /// </summary>
    internal sealed class ContrailsBinding
    {
        internal const string AssemblyName = "Contrails";
        internal const string ManagerTypeName = "Contrails.ContrailManager";
        internal const string SettingsTypeName = "Contrails.Settings";
        internal const string LookTypeName = "Contrails.ModeSettings";
        internal const string TrailTypeName = "Contrails.Trail";
        /// <summary>The part module the mod's own patch puts on every engine part.</summary>
        internal const string ModuleName = "ModuleContrail";
        internal const string DiameterField = "diameter";

        private const BindingFlags Statics = BindingFlags.Public | BindingFlags.Static;
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.Instance;

        private readonly FieldInfo instanceField, settingsField, trailsField;
        private readonly FieldInfo minAltitude, maxAltitude, fadeBand, emitInterval, lifetime;
        private readonly PropertyInfo look;
        private readonly FieldInfo trailSource, trailPoints;
        private readonly ConstructorInfo newTrail;
        private readonly MethodInfo emit;
        private readonly object[] emitArgs = new object[3];

        /// <summary>The first member this version of the mod no longer has; null when usable.</summary>
        internal string Missing { get; }

        internal ContrailsBinding(Assembly assembly)
        {
            Type manager = assembly.GetType(ManagerTypeName), settings = assembly.GetType(SettingsTypeName),
                trail = assembly.GetType(TrailTypeName), lookType = assembly.GetType(LookTypeName);
            string missing = null;
            FieldInfo Field(Type type, string typeName, string name, BindingFlags flags, Type of)
            {
                FieldInfo field = type?.GetField(name, flags);
                if (field != null && of != null && !of.IsAssignableFrom(field.FieldType)) field = null;
                if (field == null && missing == null) missing = typeName + "." + name;
                return field;
            }
            instanceField = Field(manager, "ContrailManager", "Instance", Statics, typeof(MonoBehaviour));
            settingsField = Field(manager, "ContrailManager", "S", Statics, settings);
            trailsField = Field(manager, "ContrailManager", "trails", Members, typeof(IList));
            minAltitude = Field(settings, "Settings", "minAltitude", Members, typeof(float));
            maxAltitude = Field(settings, "Settings", "maxAltitude", Members, typeof(float));
            fadeBand = Field(settings, "Settings", "fadeBand", Members, typeof(float));
            emitInterval = Field(settings, "Settings", "emitInterval", Members, typeof(float));
            look = settings?.GetProperty("Cur", Members);
            if ((look == null || lookType == null || !lookType.IsAssignableFrom(look.PropertyType)) && missing == null)
                missing = "Settings.Cur";
            lifetime = Field(lookType, "ModeSettings", "lifetime", Members, typeof(float));
            trailSource = Field(trail, "Trail", "source", Members, typeof(Transform));
            trailPoints = Field(trail, "Trail", "pts", Members, typeof(ICollection));
            newTrail = trail?.GetConstructor(new[] { typeof(CelestialBody), typeof(Transform), typeof(float) });
            if (newTrail == null && missing == null) missing = "Trail constructor";
            emit = trail?.GetMethod("Emit", new[] { typeof(double), typeof(float), typeof(bool) });
            if (emit == null && missing == null) missing = "Trail.Emit";
            Missing = missing;
        }

        /// <summary>The mod's trail list and settings; false while its flight object is not there.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal bool TryRead(out IList trails, out ContrailSettings settings)
        {
            trails = null;
            settings = default;
            var manager = instanceField.GetValue(null) as MonoBehaviour;
            object s = settingsField.GetValue(null);
            object now = s != null ? look.GetValue(s, null) : null;
            if (manager == null || now == null) return false;
            trails = trailsField.GetValue(manager) as IList;
            settings.minAltitude = (float)minAltitude.GetValue(s);
            settings.maxAltitude = (float)maxAltitude.GetValue(s);
            settings.fadeBand = (float)fadeBand.GetValue(s);
            settings.emitInterval = (float)emitInterval.GetValue(s);
            settings.lifetime = (float)lifetime.GetValue(now);
            return trails != null;
        }

        internal object NewTrail(CelestialBody body, Transform source, float width)
            => newTrail.Invoke(new object[] { body, source, width });

        internal ICollection PointsOf(object trail) => (ICollection)trailPoints.GetValue(trail);

        internal Transform SourceOf(object trail) => trailSource.GetValue(trail) as Transform;

        internal void Emit(object trail, double ut, float strength, bool castShadow)
        {
            emitArgs[0] = ut;
            emitArgs[1] = strength;
            emitArgs[2] = castShadow;
            emit.Invoke(trail, emitArgs);
        }

        /// <summary>Cuts the trail off its nozzle: the mod fades it where it is and then drops it.</summary>
        internal void LetGo(object trail) => trailSource.SetValue(trail, null);
    }
}
