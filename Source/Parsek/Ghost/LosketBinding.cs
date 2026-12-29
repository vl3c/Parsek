using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Losket's own drawing of scorch, soot and dust, called by name on a ghost's meshes: the player's
    /// installed version draws them, with its shaders and textures (all rights reserved, so nothing of it is
    /// copied). <see cref="Resolve"/> names the first thing missing; ghosts then stay clean.
    /// </summary>
    internal static class LosketBinding
    {
        internal const string ModName = "Losket", AssemblyName = "Losket";
        internal const string RigTypeName = "Losket.LosketOverlayRig", ParamsTypeName = "Losket.BurnParams",
            HullTypeName = "Losket.LosketHull", SettingsTypeName = "Losket.LosketSettings";
        internal const string CreateMethod = "CreateForTiles", ApplyMethod = "Apply", ShaderMethod = "FindForwardShader",
            DefaultsMethod = "Defaults", OverlaysProperty = "Overlays", MaterialsProperty = "Materials",
            HullField = "Hull", DirectionField = "WorldFlowDir", NoTemperField = "NoTemper",
            HullKnownField = "Known", HullTipField = "Tip", HullAxisField = "Axis", HullRadiusField = "Radius";
        // The player's two switches that take marks off again; both read as the mod's default without them.
        internal const string ExhaustSwitch = "ExhaustMarks", OxygenSwitch = "TemperNeedsOxygen";

        private const string Tag = "GhostMarks";
        private const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

        private static bool looked;
        private static string missing;
        private static MethodInfo create, apply, findShader, defaults, exhaustMarks, temperNeedsOxygen;
        private static PropertyInfo overlays, materials;
        private static Type hullType;
        private static readonly Dictionary<string, FieldInfo> fields = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);

        /// <summary>Whether the mod is installed and has everything a ghost needs. Looked up once.</summary>
        internal static bool IsUsable
        {
            get
            {
                if (looked) return missing == null;
                looked = true;
                LoadedMod mod = LoadedMods.Find(AssemblyName);
                if (mod == null)
                {
                    missing = "not installed";
                    return false;
                }
                missing = Resolve(mod.assembly);
                if (missing != null)
                    ParsekLog.Warn(Tag, $"{ModName} is installed but its {missing} was not found; replays show no scorch, soot or dust");
                else
                    ParsekLog.Info(Tag, $"{ModName} found: replays show its scorch, soot and dust");
                return missing == null;
            }
        }

        /// <summary>Binds the mod's members; null when all are there, else the first missing one.</summary>
        internal static string Resolve(Assembly assembly)
        {
            Type rig = assembly.GetType(RigTypeName, false), look = assembly.GetType(ParamsTypeName, false);
            hullType = assembly.GetType(HullTypeName, false);
            if (rig == null) return RigTypeName;
            if (look == null) return ParamsTypeName;
            if (hullType == null) return HullTypeName;
            create = rig.GetMethod(CreateMethod, Public);
            if (create == null || create.GetParameters().Length != 4) return CreateMethod;
            apply = rig.GetMethod(ApplyMethod, Public);
            if (apply == null || apply.GetParameters().Length != 1) return ApplyMethod;
            findShader = rig.GetMethod(ShaderMethod, Public);
            if (findShader == null) return ShaderMethod;
            overlays = rig.GetProperty(OverlaysProperty, Public);
            materials = rig.GetProperty(MaterialsProperty, Public);
            if (overlays == null) return OverlaysProperty;
            if (materials == null) return MaterialsProperty;
            defaults = look.GetMethod(DefaultsMethod, Public);
            if (defaults == null) return DefaultsMethod;
            fields.Clear();
            foreach (string name in GhostMarkLook.Fields)
                if (!Bind(look, name, name)) return ParamsTypeName + "." + name;
            foreach (string name in new[] { HullField, DirectionField, NoTemperField })
                if (!Bind(look, name, name)) return ParamsTypeName + "." + name;
            foreach (string name in new[] { HullKnownField, HullTipField, HullAxisField, HullRadiusField })
                if (!Bind(hullType, HullTypeName + name, name)) return HullTypeName + "." + name;
            Type settings = assembly.GetType(SettingsTypeName, false);
            exhaustMarks = settings?.GetMethod(ExhaustSwitch, Public);
            temperNeedsOxygen = settings?.GetMethod(OxygenSwitch, Public);
            return null;
        }

        private static bool Bind(Type type, string key, string name) => (fields[key] = type.GetField(name, Public)) != null;

        internal static bool ShowsSoot => exhaustMarks == null || !(exhaustMarks.Invoke(null, null) is bool on) || on;

        private static bool TemperNeedsOxygen => temperNeedsOxygen != null && temperNeedsOxygen.Invoke(null, null) is bool on && on;

        /// <summary>
        /// One of the mod's drawings over some meshes of a ghost part. It asks for the part those hang on, to
        /// read its place and its prefab, so a <c>Part</c> stands on the ghost's part object for the length of
        /// the call. The object must be hidden: nothing of that Part ever wakes (stock registers a part with
        /// the game in <c>Awake</c>, <c>OnEnable</c> and <c>Start</c>), and one that never woke is not told
        /// when it is destroyed. Null when the mod's shaders are not loaded.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static LosketMark Create(GameObject partObject, AvailablePart info, List<Renderer> hull, string label)
        {
            if (partObject.activeInHierarchy) throw new InvalidOperationException("the ghost part is not hidden");
            var shader = findShader.Invoke(null, null) as Shader;
            if (shader == null) return null;
            // The mod writes a line for each part it draws on; a loop would fill the log with them.
            LogType filter = Debug.unityLogger.filterLogType;
            Part stand = partObject.AddComponent<Part>();
            try
            {
                Debug.unityLogger.filterLogType = LogType.Warning;
                stand.partInfo = info;
                object rig = create.Invoke(null, new object[] { stand, hull, shader, label });
                return new LosketMark(rig, (IList)overlays.GetValue(rig, null), (IList)materials.GetValue(rig, null));
            }
            finally
            {
                Debug.unityLogger.filterLogType = filter;
                UnityEngine.Object.DestroyImmediate(stand);
            }
        }

        /// <summary>Hands the mod a mark's parameters.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Apply(LosketMark mark, GhostMarkKind kind, GhostMarkPart part, in GhostMarkShown shown, Transform partObject)
        {
            object look = defaults.Invoke(null, null);
            GhostMarkLook.Fill(kind, part, shown, (name, value) => fields[name].SetValue(look, value));
            fields[DirectionField].SetValue(look, partObject.TransformDirection(shown.from));
            if (kind == GhostMarkKind.Scorch)
            {
                fields[NoTemperField].SetValue(look, !(shown.heat > 0f) && TemperNeedsOxygen);
                object hull = Activator.CreateInstance(hullType);
                fields[HullTypeName + HullKnownField].SetValue(hull, GhostMarkLook.HullKnown(part));
                fields[HullTypeName + HullTipField].SetValue(hull, part.hullTip);
                fields[HullTypeName + HullAxisField].SetValue(hull, part.hullAxis);
                fields[HullTypeName + HullRadiusField].SetValue(hull, part.hullRadius);
                fields[HullField].SetValue(look, hull);
            }
            apply.Invoke(mark.Rig, new[] { look });
        }
    }

    /// <summary>The mod's drawing of one kind of mark on one ghost part.</summary>
    internal sealed class LosketMark
    {
        internal readonly object Rig;
        internal readonly List<Renderer> Overlays = new List<Renderer>();
        internal readonly List<Material> Materials = new List<Material>();

        internal LosketMark(object rig, IList overlays, IList materials)
        {
            Rig = rig;
            foreach (object overlay in overlays) Overlays.Add((Renderer)overlay);
            foreach (object material in materials) Materials.Add((Material)material);
        }
    }
}
