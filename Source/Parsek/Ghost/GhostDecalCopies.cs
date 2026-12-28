using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>One look and size of a decal, read off a hidden copy of its part.</summary>
    internal sealed class GhostDecalLook
    {
        internal Part copy;
        internal Material material;
        internal Matrix4x4 projectorToPart;
        internal Matrix4x4 partToProjector;
        internal Bounds projectorBox;
        internal bool useBaseNormal;
        internal Func<Shader, bool> isBlacklisted;
        internal int users;
        internal long lastUse;

        internal bool Failed => ReferenceEquals(copy, null);
    }

    /// <summary>
    /// Hidden copies of decal parts, loaded from the saved part by the mod's own code (by reflection), so a
    /// ghost's decal has the picture, colours and size the installed version gives it. Kept inactive and
    /// never started, for the reasons <see cref="ProceduralPartCopy"/> gives. The mod destroys a decal's
    /// material and text picture with its part, so a copy a living ghost uses is never dropped.
    /// </summary>
    internal static class GhostDecalCopies
    {
        private const string Tag = "GhostVisual";
        internal const int MaxCopies = 200;
        // The mod draws no text in the first frame of a scene, where it comes out wrong, and keeps each
        // drawn text for every decal that asks for it, the real ones too.
        internal const float TextReadyAfterSeconds = 0.1f;

        private static readonly Dictionary<string, GhostDecalLook> looks =
            new Dictionary<string, GhostDecalLook>(StringComparer.Ordinal);
        private static long useCounter;

        /// <summary>The look of a saved decal part; a failed one for a decal that cannot be made (tried once,
        /// logged). Null while it is too early in the scene to draw a text.</summary>
        internal static GhostDecalLook Resolve(Part prefab, ConfigNode partNode, string partName, uint persistentId)
        {
            ConfigNode config = GhostDecalPlan.FindDecalModule(prefab.partInfo?.partConfig);
            ConfigNode saved = GhostDecalPlan.FindDecalModule(partNode);
            string moduleName = config?.GetValue("name");
            ConfigNode subtypeData = config == null ? null : GhostB9Subtypes.FindModuleData(
                GhostB9Subtypes.Resolve(prefab.partInfo.partConfig, partNode), config, out _);
            string shipFlag = GhostDecalPlan.ShipFlagFor(
                moduleName, saved, partNode, HighLogic.CurrentGame?.flagURL, FlagExists);
            string key = GhostDecalPlan.CopyKey(partName, saved, subtypeData, shipFlag);

            if (!looks.TryGetValue(key, out GhostDecalLook look) || (!look.Failed && look.copy == null))
            {
                if (moduleName == GhostDecalPlan.TextModuleName && Time.timeSinceLevelLoad < TextReadyAfterSeconds)
                    return null;
                if (looks.Count >= MaxCopies) DropOldest();
                look = Build(prefab, moduleName, saved, subtypeData, shipFlag, partName, persistentId);
                looks[key] = look;
            }
            look.lastUse = ++useCounter;
            return look;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool FlagExists(string url) => GameDatabase.Instance.ExistsTexture(url);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GhostDecalLook Build(Part prefab, string moduleName, ConfigNode saved, ConfigNode subtypeData,
            string shipFlag, string partName, uint persistentId)
        {
            Stopwatch clock = Stopwatch.StartNew();
            Part copy = null;
            try
            {
                copy = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
                copy.gameObject.name = partName;
                copy.partInfo = prefab.partInfo;
                UnityEngine.Object.DontDestroyOnLoad(copy.gameObject);
                copy.gameObject.SetActive(true);
                PartModule decal = null;
                foreach (PartModule m in copy.Modules)
                    if (decal == null && m != null && m.moduleName == moduleName) decal = m;
                if (decal == null) throw new MissingMemberException(moduleName ?? "decal module");

                // As a live part: its saved fields, then what the chosen subtype puts over them.
                if (saved != null) decal.Load(saved);
                if (subtypeData != null) decal.Load(subtypeData);
                if (shipFlag != null)
                {
                    // Outside flight the mod answers with its default flag for "the ship's flag".
                    ProceduralPartCopy.Set(decal, GhostDecalPlan.FlagUrlField, shipFlag);
                    ProceduralPartCopy.Set(decal, GhostDecalPlan.CustomFlagField, true);
                    ProceduralPartCopy.Call(decal, GhostDecalPlan.UpdateFlagMethod, false);
                }
                // The mod's own load draws the text a frame later, when this copy is off again.
                if (moduleName == GhostDecalPlan.TextModuleName)
                    ProceduralPartCopy.Call(decal, GhostDecalPlan.UpdateTextMethod, false);
                // The mod's load works out the size after it has filled the material; a live decal fills it
                // again when it is attached.
                ProceduralPartCopy.Call(decal, GhostDecalPlan.UpdateMaterialsMethod);

                GhostDecalLook look = Read(copy, decal);
                copy.gameObject.SetActive(false);
                ParsekLog.Verbose(Tag, $"Decal copy built part='{partName}' " +
                    $"pid={persistentId.ToString(CultureInfo.InvariantCulture)} module={moduleName} " +
                    $"ms={clock.Elapsed.TotalMilliseconds.ToString("F1", CultureInfo.InvariantCulture)} " +
                    $"kept={(looks.Count + 1).ToString(CultureInfo.InvariantCulture)}");
                return look;
            }
            catch (Exception ex)
            {
                Exception cause = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                ParsekLog.WarnRateLimited(Tag, "decal-copy-failed|" + partName,
                    $"Decal copy failed part='{partName}' pid={persistentId.ToString(CultureInfo.InvariantCulture)}: " +
                    $"{cause.GetType().Name}: {cause.Message}; the ghost shows no decal there");
                if (copy != null)
                {
                    copy.gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(copy.gameObject);
                }
                return new GhostDecalLook();
            }
        }

        // The mod sizes the paper of a decal that hangs on nothing, and the projector only of one that is
        // attached, so the copy's projector takes the paper's width and height here.
        private static GhostDecalLook Read(Part copy, PartModule decal)
        {
            var model = ProceduralPartCopy.Get(decal, GhostDecalPlan.ModelField) as Transform;
            var projector = ProceduralPartCopy.Get(decal, GhostDecalPlan.ProjectorField) as Transform;
            object materials = ProceduralPartCopy.Get(decal, GhostDecalPlan.MaterialsField);
            var material = materials?.GetType().GetProperty(GhostDecalPlan.DecalMaterialProperty)
                ?.GetValue(materials, null) as Material;
            MeshFilter box = projector != null ? projector.GetComponent<MeshFilter>() : null;
            if (model == null || box == null || box.sharedMesh == null || material == null
                || !(ProceduralPartCopy.Get(decal, GhostDecalPlan.DepthField) is float depth))
                throw new MissingMemberException("decal model, projector or material");

            Vector3 size = model.localScale;
            projector.localScale = new Vector3(size.x, size.y, depth);
            Matrix4x4 projectorToPart = copy.transform.worldToLocalMatrix * projector.localToWorldMatrix;
            MethodInfo blacklist = decal.GetType().Assembly.GetType(GhostDecalPlan.ConfigTypeName)
                ?.GetMethod(GhostDecalPlan.BlacklistMethod, new[] { typeof(Shader) });
            return new GhostDecalLook
            {
                copy = copy,
                material = material,
                projectorToPart = projectorToPart,
                partToProjector = projectorToPart.inverse,
                projectorBox = box.sharedMesh.bounds,
                useBaseNormal = !(ProceduralPartCopy.Get(decal, GhostDecalPlan.BaseNormalField) is bool use) || use,
                isBlacklisted = blacklist == null ? null
                    : (Func<Shader, bool>)Delegate.CreateDelegate(typeof(Func<Shader, bool>), blacklist),
            };
        }

        private static void DropOldest()
        {
            string oldest = null;
            foreach (KeyValuePair<string, GhostDecalLook> e in looks)
                if (e.Value.users <= 0 && (oldest == null || e.Value.lastUse < looks[oldest].lastUse)) oldest = e.Key;
            if (oldest == null) return;
            Part copy = looks[oldest].copy;
            looks.Remove(oldest);
            if (copy != null) UnityEngine.Object.Destroy(copy.gameObject);
        }
    }
}
