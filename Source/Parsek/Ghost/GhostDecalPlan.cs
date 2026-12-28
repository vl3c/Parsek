using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// What a saved PART node says about a decal part, and the arithmetic of laying its picture on the
    /// part below. Pure: the mod's module and member names live here, its calls in
    /// <see cref="GhostDecalCopies"/>. Read from Conformal Decals 0.4.2. Everything the player chose is
    /// saved on the part, so a recording made before this support carries all of it.
    /// </summary>
    internal static class GhostDecalPlan
    {
        internal const string DecalModuleName = "ModuleConformalDecal";
        internal const string FlagModuleName = "ModuleConformalFlag";
        internal const string TextModuleName = "ModuleConformalText";

        internal const string MaterialsField = "materialProperties";
        internal const string DecalMaterialProperty = "DecalMaterial";
        internal const string ModelField = "decalModelTransform";
        internal const string ProjectorField = "decalProjectorTransform";
        internal const string DepthField = "depth";
        internal const string BaseNormalField = "useBaseNormal";
        internal const string FlagUrlField = "flagUrl";
        internal const string CustomFlagField = "useCustomFlag";
        internal const string UpdateFlagMethod = "UpdateFlag";
        internal const string UpdateTextMethod = "UpdateText";
        internal const string UpdateMaterialsMethod = "UpdateMaterials";
        internal const string ConfigTypeName = "ConformalDecals.DecalConfig";
        internal const string BlacklistMethod = "IsBlacklisted";

        // The mod gives each decal of a scene the next queue of this range, so a later one lies on top.
        internal const int FirstQueue = 2100;
        internal const int LastQueue = 2400;

        internal static bool IsDecalModule(string moduleName)
            => moduleName == DecalModuleName || moduleName == FlagModuleName || moduleName == TextModuleName;

        /// <summary>The first decal module of a part config or a saved part, null for any other part.</summary>
        internal static ConfigNode FindDecalModule(ConfigNode part)
        {
            ConfigNode[] modules = part?.GetNodes("MODULE");
            for (int i = 0; modules != null && i < modules.Length; i++)
                if (IsDecalModule(modules[i].GetValue("name"))) return modules[i];
            return null;
        }

        /// <summary>
        /// The flag a flag decal shows when the player picked none for it: the part's own, else the
        /// game's. Null for a decal with its own picture, whose saved fields name it.
        /// </summary>
        internal static string ShipFlagFor(string moduleName, ConfigNode savedModule, ConfigNode partNode,
            string gameFlag, Func<string, bool> flagExists)
        {
            if (moduleName != FlagModuleName) return null;
            if (bool.TryParse(savedModule?.GetValue(CustomFlagField), out bool custom) && custom) return null;
            string flag = partNode?.GetValue("flag");
            return !string.IsNullOrEmpty(flag) && flagExists(flag) ? flag : gameFlag;
        }

        /// <summary>Names one look and size: two decals with one key share a hidden copy.</summary>
        internal static string CopyKey(string partName, ConfigNode savedModule, ConfigNode subtypeData, string shipFlag)
        {
            var key = new StringBuilder(partName);
            if (savedModule != null)
                foreach (ConfigNode.Value v in savedModule.values)
                    if (ProceduralPartShape.IsShapeField(v.name))
                        key.Append(';').Append(v.name).Append('=').Append(v.value);
            if (subtypeData != null) key.Append("|subtype=").Append(subtypeData);
            if (shipFlag != null) key.Append("|flag=").Append(shipFlag);
            return key.ToString();
        }

        /// <summary>The index of the PART node a part hangs on, -1 for a root part or a bad value.</summary>
        internal static int ParentIndex(ConfigNode partNode, int ownIndex, int partCount)
            => int.TryParse(partNode?.GetValue("parent"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parent)
                && parent >= 0 && parent < partCount && parent != ownIndex ? parent : -1;

        internal static int QueueFor(int order) => FirstQueue + order % (LastQueue - FirstQueue + 1);

        /// <summary>The matrix the decal shader takes a mesh point to the picture with: the projector is one
        /// unit wide and high around its middle, the picture runs from 0 to 1.</summary>
        internal static Matrix4x4 ProjectionMatrix(Matrix4x4 meshToProjector)
        {
            for (int row = 0; row < 2; row++)
                for (int column = 0; column < 4; column++)
                    meshToProjector[row, column] += 0.5f * meshToProjector[3, column];
            return meshToProjector;
        }

        /// <summary>
        /// Whether two boxes may touch, each given in its own axes. True too often is harmless: the
        /// shader draws nothing outside the projector.
        /// </summary>
        internal static bool MayTouch(Bounds projector, Bounds mesh, Matrix4x4 meshToProjector, Matrix4x4 projectorToMesh)
            => Overlap(projector, mesh, meshToProjector) && Overlap(mesh, projector, projectorToMesh);

        // The box around `other`, taken into the axes of `box`, against `box`.
        private static bool Overlap(Bounds box, Bounds other, Matrix4x4 otherToBox)
        {
            Vector3 center = otherToBox.MultiplyPoint3x4(other.center);
            Vector3 e = other.extents;
            for (int axis = 0; axis < 3; axis++)
            {
                float reach = Math.Abs(otherToBox[axis, 0]) * e.x + Math.Abs(otherToBox[axis, 1]) * e.y
                    + Math.Abs(otherToBox[axis, 2]) * e.z + box.extents[axis];
                if (!(Math.Abs(center[axis] - box.center[axis]) <= reach)) return false;
            }
            return true;
        }
    }
}
