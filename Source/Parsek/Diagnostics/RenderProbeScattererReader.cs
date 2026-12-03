using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace Parsek
{
    /// <summary>
    /// Reads Scatterer's render state by reflection for the render probe. Scatterer is
    /// not a compile-time reference: the root type is found by name once, each member is
    /// resolved on first use and cached, and a member that cannot be resolved or read is
    /// reported by ONE Warn naming it, then skipped (its value reads as unknown).
    ///
    /// <para>Members used, from Scatterer 0.0908 (decompiled; every type sits in the
    /// <c>Scatterer</c> namespace, so the root is <c>Scatterer.Scatterer</c>; a bare
    /// <c>Scatterer</c> is tried second for builds without the namespace):
    /// <c>Scatterer.Instance</c> (static property);
    /// <c>Scatterer.isActive</c>, <c>unifiedCameraMode</c>, <c>nearCamera</c>, <c>farCamera</c>,
    /// <c>scaledSpaceCamera</c>, <c>mainSettings</c>, <c>planetsConfigsReader</c>,
    /// <c>scattererCelestialBodiesManager</c> (fields);
    /// <c>MainSettingsReadWrite.useOceanShaders</c>, <c>overrideNearClipPlane</c>,
    /// <c>nearClipPlane</c>, <c>quarterResScattering</c>, <c>mergeDepthPrePass</c>,
    /// <c>terrainShadows</c>;
    /// <c>ScattererCelestialBodiesManager.underwater</c> (field),
    /// <c>isPQSEnabledOnScattererPlanet</c>, <c>isCustomOceanEnabledOnScattererPlanet</c>
    /// (properties);
    /// <c>ConfigReader.scattererCelestialBodies</c> (a list);
    /// <c>ScattererCelestialBody.celestialBodyName</c>, <c>isFound</c>, <c>active</c>,
    /// <c>hasOcean</c>, <c>currentDistanceFromCamera</c>, <c>prolandManager</c>;
    /// <c>ProlandManager.skyNode</c> (field), <c>GetOceanNode()</c> (method);
    /// <c>SkyNode.inScaledSpace</c>, <c>postprocessingEnabled</c>, <c>currentConfigPoint</c>,
    /// <c>altitude</c>, <c>simulateOceanInteraction</c>, and the private <c>skyNodeInitiated</c>.
    /// SkyNode.inScaledSpace is what Scatterer itself switches between its scaled and local
    /// effects on (SkyNode.UpdateNode: <c>inScaledSpace = !pqsController.isActive</c>).</para>
    ///
    /// <para>Object references (cameras, managers, nodes) are compared by reference only;
    /// a destroyed Unity object reads as present here, and the caller names cameras through
    /// its own Unity-side helper. Nothing in this class calls Unity.</para>
    /// </summary>
    internal sealed class RenderProbeScattererReader
    {
        /// <summary>The root type's full names, tried in order.</summary>
        internal static readonly string[] RootTypeNames = { "Scatterer.Scatterer", "Scatterer" };

        private const BindingFlags InstanceAll =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly Type rootType;
        private readonly Action<string> warn;
        private readonly Dictionary<string, MemberInfo> resolved = new Dictionary<string, MemberInfo>(StringComparer.Ordinal);
        private readonly HashSet<string> dead = new HashSet<string>(StringComparer.Ordinal);
        private PropertyInfo instanceProperty;
        private bool instanceResolved;

        internal RenderProbeScattererReader(Type rootType, Action<string> warn)
        {
            this.rootType = rootType;
            this.warn = warn;
        }

        internal bool Installed => rootType != null;

        /// <summary>
        /// The first loaded type with one of <paramref name="fullNames"/> (name order first,
        /// then assembly order), or null. Assemblies that throw are skipped.
        /// </summary>
        internal static Type FindType(IList<Assembly> assemblies, IList<string> fullNames)
        {
            if (assemblies == null || fullNames == null)
                return null;
            for (int n = 0; n < fullNames.Count; n++)
            {
                string fullName = fullNames[n];
                if (string.IsNullOrEmpty(fullName))
                    continue;
                for (int i = 0; i < assemblies.Count; i++)
                {
                    Assembly asm = assemblies[i];
                    if (asm == null)
                        continue;
                    try
                    {
                        Type t = asm.GetType(fullName, false);
                        if (t != null)
                            return t;
                    }
                    catch (Exception)
                    {
                        // A dynamic or half-loaded assembly; Scatterer is neither.
                    }
                }
            }
            return null;
        }

        /// <summary>The live Scatterer instance, or null (not created yet, or Instance unreadable).</summary>
        internal object ReadInstance()
        {
            if (rootType == null)
                return null;
            if (!instanceResolved)
            {
                instanceResolved = true;
                try
                {
                    instanceProperty = rootType.GetProperty("Instance",
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                }
                catch (Exception)
                {
                    instanceProperty = null;
                }
                if (instanceProperty == null)
                    Warn(rootType.Name + ".Instance", "static property not found");
            }
            if (instanceProperty == null)
                return null;
            try
            {
                return instanceProperty.GetValue(null, null);
            }
            catch (Exception ex)
            {
                Warn(rootType.Name + ".Instance", "read threw " + ex.GetType().Name);
                instanceProperty = null;
                return null;
            }
        }

        internal RenderProbe.ScattererGlobalState ReadGlobal(object instance)
        {
            var s = new RenderProbe.ScattererGlobalState();
            if (instance == null)
                return s;
            s.InstancePresent = true;
            s.IsActive = ReadBool(instance, "isActive");
            s.UnifiedCameraMode = ReadBool(instance, "unifiedCameraMode");
            s.NearCamera = Read(instance, "nearCamera");
            s.FarCamera = Read(instance, "farCamera");
            s.ScaledSpaceCamera = Read(instance, "scaledSpaceCamera");

            object settings = Read(instance, "mainSettings");
            s.UseOceanShaders = ReadBool(settings, "useOceanShaders");
            s.OverrideNearClipPlane = ReadBool(settings, "overrideNearClipPlane");
            s.NearClipPlane = ReadFloat(settings, "nearClipPlane");
            s.QuarterResScattering = ReadBool(settings, "quarterResScattering");
            s.MergeDepthPrePass = ReadBool(settings, "mergeDepthPrePass");
            s.TerrainShadows = ReadBool(settings, "terrainShadows");

            object manager = Read(instance, "scattererCelestialBodiesManager");
            s.Underwater = ReadBool(manager, "underwater");
            s.PqsEnabledOnScattererPlanet = ReadBool(manager, "isPQSEnabledOnScattererPlanet");
            s.CustomOceanEnabledOnScattererPlanet = ReadBool(manager, "isCustomOceanEnabledOnScattererPlanet");
            return s;
        }

        /// <summary>
        /// Every configured body, at most <see cref="RenderProbe.MaxScattererBodies"/>;
        /// <paramref name="configured"/> counts the list as Scatterer holds it.
        /// </summary>
        internal List<RenderProbe.ScattererBodyState> ReadBodies(object instance, out int configured)
        {
            var bodies = new List<RenderProbe.ScattererBodyState>();
            configured = 0;
            object reader = Read(instance, "planetsConfigsReader");
            var list = Read(reader, "scattererCelestialBodies") as IEnumerable;
            if (list == null)
                return bodies;
            foreach (object body in list)
            {
                configured++;
                if (body == null || bodies.Count >= RenderProbe.MaxScattererBodies)
                    continue;
                var b = new RenderProbe.ScattererBodyState
                {
                    Name = Read(body, "celestialBodyName") as string,
                    Found = ReadBool(body, "isFound"),
                    Active = ReadBool(body, "active"),
                    HasOcean = ReadBool(body, "hasOcean"),
                    DistanceFromCamera = ReadFloat(body, "currentDistanceFromCamera"),
                };
                object proland = Read(body, "prolandManager");
                b.ManagerPresent = proland != null;
                if (proland != null)
                {
                    object sky = Read(proland, "skyNode");
                    b.SkyPresent = sky != null;
                    if (sky != null)
                    {
                        b.InScaledSpace = ReadBool(sky, "inScaledSpace");
                        b.PostProcessing = ReadBool(sky, "postprocessingEnabled");
                        b.ConfigPoint = ReadInt(sky, "currentConfigPoint");
                        b.Altitude = ReadFloat(sky, "altitude");
                        b.SkyInitiated = ReadBool(sky, "skyNodeInitiated");
                        b.SimulateOceanInteraction = ReadBool(sky, "simulateOceanInteraction");
                    }
                    b.OceanPresent = Call(proland, "GetOceanNode") != null;
                }
                bodies.Add(b);
            }
            return bodies;
        }

        internal bool? ReadBool(object target, string member)
        {
            object v = Read(target, member);
            if (v is bool b) return b;
            return null;
        }

        internal int? ReadInt(object target, string member)
        {
            object v = Read(target, member);
            if (v is int i) return i;
            return null;
        }

        internal float? ReadFloat(object target, string member)
        {
            object v = Read(target, member);
            if (v is float f) return f;
            if (v is double d) return (float)d;
            return null;
        }

        /// <summary>A field or property of <paramref name="target"/>; null for a null target or an unknown member.</summary>
        internal object Read(object target, string member)
        {
            if (target == null)
                return null;
            Type type = target.GetType();
            string key = type.Name + "." + member;
            MemberInfo info = Resolve(type, key, member, false);
            if (info == null)
                return null;
            try
            {
                if (info is FieldInfo f)
                    return f.GetValue(target);
                return ((PropertyInfo)info).GetValue(target, null);
            }
            catch (Exception ex)
            {
                MarkDead(key, "read threw " + ex.GetType().Name);
                return null;
            }
        }

        /// <summary>A parameterless instance method of <paramref name="target"/>; null on any failure.</summary>
        internal object Call(object target, string method)
        {
            if (target == null)
                return null;
            Type type = target.GetType();
            string key = type.Name + "." + method + "()";
            var info = Resolve(type, key, method, true) as MethodInfo;
            if (info == null)
                return null;
            try
            {
                return info.Invoke(target, null);
            }
            catch (Exception ex)
            {
                MarkDead(key, "call threw " + ex.GetType().Name);
                return null;
            }
        }

        private MemberInfo Resolve(Type type, string key, string member, bool method)
        {
            if (dead.Contains(key))
                return null;
            if (resolved.TryGetValue(key, out MemberInfo cached))
                return cached;
            MemberInfo found = null;
            for (Type t = type; t != null && found == null; t = t.BaseType)
            {
                try
                {
                    if (method)
                    {
                        found = t.GetMethod(member, InstanceAll | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                    }
                    else
                    {
                        found = t.GetField(member, InstanceAll | BindingFlags.DeclaredOnly);
                        if (found == null)
                        {
                            PropertyInfo p = t.GetProperty(member, InstanceAll | BindingFlags.DeclaredOnly);
                            if (p != null && p.GetIndexParameters().Length == 0 && p.CanRead)
                                found = p;
                        }
                    }
                }
                catch (Exception)
                {
                    found = null;
                }
            }
            if (found == null)
            {
                MarkDead(key, method ? "method not found" : "field or property not found");
                return null;
            }
            resolved[key] = found;
            return found;
        }

        private void MarkDead(string key, string why)
        {
            resolved.Remove(key);
            if (dead.Add(key))
                Warn(key, why);
        }

        private void Warn(string member, string why)
        {
            if (warn != null)
                warn("Scatterer member " + member + ": " + why + "; skipped");
        }
    }
}
