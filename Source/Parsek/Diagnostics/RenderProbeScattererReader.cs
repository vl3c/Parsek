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
    /// reported by ONE Warn naming it, then skipped (its value reads as unknown); the
    /// member lookup is the shared <see cref="RenderProbeMemberReader"/>.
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

        private readonly Type rootType;
        private readonly RenderProbeMemberReader members;
        private PropertyInfo instanceProperty;
        private bool instanceResolved;

        internal RenderProbeScattererReader(Type rootType, Action<string> warn)
        {
            this.rootType = rootType;
            members = new RenderProbeMemberReader("Scatterer", warn);
        }

        internal bool Installed => rootType != null;

        /// <summary>See <see cref="RenderProbeMemberReader.FindType"/>.</summary>
        internal static Type FindType(IList<Assembly> assemblies, IList<string> fullNames)
        {
            return RenderProbeMemberReader.FindType(assemblies, fullNames);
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

        internal bool? ReadBool(object target, string member) => members.ReadBool(target, member);

        internal int? ReadInt(object target, string member) => members.ReadInt(target, member);

        internal float? ReadFloat(object target, string member) => members.ReadFloat(target, member);

        /// <summary>A field or property of <paramref name="target"/>; null for a null target or an unknown member.</summary>
        internal object Read(object target, string member) => members.Read(target, member);

        /// <summary>A parameterless instance method of <paramref name="target"/>; null on any failure.</summary>
        internal object Call(object target, string method) => members.Call(target, method);

        private void Warn(string member, string why)
        {
            members.WarnMember(member, why);
        }
    }
}
