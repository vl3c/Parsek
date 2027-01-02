using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>One piece of gear on a kerbal: the model of the carried part it is, and where it hangs.</summary>
    internal struct WornGearPiece
    {
        internal string anchorName, meshName, boneName;
        internal Vector3 position, turn;
    }

    /// <summary>
    /// What a kerbal wears of one part in his inventory, by the part's <c>WBIModuleWearableItem</c> modules
    /// (WildBlueCore 1.7.1, which Sunk Works Maritime's diving gear uses): one piece for each module, and for the
    /// whole part which of its objects stay hidden and what becomes of stock's own packs.
    /// </summary>
    internal sealed class WornGearPlan
    {
        internal const string ModuleName = "WBIModuleWearableItem";
        private const string BackOrJetpack = "backOrJetpack";

        private static readonly Dictionary<string, string> Bones = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "back", "bn_jetpack01" }, { BackOrJetpack, "bn_jetpack01" }, { "head", "bn_upperJaw01" }, { "neck", "bn_neck01" },
            { "chest", "bn_spD01" }, { "waist", "bn_spA01" },
            { "leftShoulder", "bn_l_shld01" }, { "rightShoulder", "bn_r_shld01" },
            { "leftBicep", "bn_l_elbow_a01" }, { "rightBicep", "bn_r_elbow_a01" },
            { "leftForearm", "bn_l_elbow_b01" }, { "rightForearm", "bn_r_elbow_b01" },
            { "leftHand", "bn_l_wrist01" }, { "rightHand", "bn_r_wrist01" }, { "leftPalm", "bn_l_mid_a01" }, { "rightPalm", "bn_r_mid_a01" },
            { "leftThigh", "bn_l_hip01" }, { "rightThigh", "bn_r_hip01" }, { "leftCalf", "bn_l_knee_b01" }, { "rightCalf", "bn_r_knee_b01" },
            { "leftFoot", "bn_l_foot01" }, { "rightFoot", "bn_r_foot01" }, { "leftToes", "bn_l_ball01" }, { "rightToes", "bn_r_ball01" },
        };

        internal readonly List<WornGearPiece> pieces = new List<WornGearPiece>();
        internal readonly HashSet<string> hidden = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Stock's packs but the jetpack are not drawn while this is worn.</summary>
        internal bool hidesPacks;
        /// <summary>The parachute pack it asks for (Stock, Standalone, Jetpack or Container), which then stays
        /// drawn; null for none.</summary>
        internal string chuteModel;

        /// <summary>Pure: the plan of a part's wearable modules; null when it has none.</summary>
        internal static WornGearPlan Read(IEnumerable<object> modules, bool hasJetpack)
        {
            WornGearPlan plan = null;
            foreach (object module in modules)
            {
                plan = plan ?? new WornGearPlan();
                plan.hidesPacks |= bool.TryParse(ModPartMember.ReadText(module, "hideStockPacksWhenWorn"), out bool hides) && hides;
                foreach (string name in (ModPartMember.ReadText(module, "hideTransformsWhenWorn") ?? "").Split(';'))
                    if (name.Trim().Length > 0) plan.hidden.Add(name.Trim());
                string location = ModPartMember.ReadText(module, "bodyLocation");
                string anchor = ModPartMember.ReadText(module, "anchorTransform");
                // A module that only hides things, or only changes the kerbal, names no model.
                if (string.IsNullOrEmpty(anchor) || location == null || !Bones.TryGetValue(location, out string bone)) continue;
                string chute = ModPartMember.ReadText(module, "evaChuteModel");
                if (plan.chuteModel == null && bone == Bones["back"] && !string.IsNullOrEmpty(chute)
                    && !string.Equals(chute, "None", StringComparison.OrdinalIgnoreCase)) plan.chuteModel = chute;
                ModPartMember.TryReadVector(module, location == BackOrJetpack && hasJetpack ? "positionOffsetJetpack" : "positionOffset",
                    out Vector3 position);
                ModPartMember.TryReadVector(module, "rotationOffset", out Vector3 turn);
                plan.pieces.Add(new WornGearPiece
                {
                    anchorName = anchor, meshName = ModPartMember.ReadText(module, "meshTransform"), boneName = bone,
                    position = position, turn = turn,
                });
            }
            return plan;
        }

        /// <summary>Pure: the packs stock's kerbal still shows under his gear. The jetpack is never among those the mod hides.</summary>
        internal static EvaPackModels PacksUnder(EvaPackModels shown, IList<WornGearPlan> worn)
        {
            const EvaPackModels chutes = EvaPackModels.ChuteJetpack | EvaPackModels.ChuteSt | EvaPackModels.ChuteContainer;
            bool hides = false;
            string chute = null;
            for (int i = 0; i < worn.Count; i++)
            {
                hides |= worn[i].hidesPacks;
                chute = chute ?? worn[i].chuteModel;
            }
            if ((shown & chutes) != 0 && chute != null)
            {
                EvaPackModels asked = string.Equals(chute, "Standalone", StringComparison.OrdinalIgnoreCase) ? EvaPackModels.ChuteSt
                    : string.Equals(chute, "Jetpack", StringComparison.OrdinalIgnoreCase) ? EvaPackModels.ChuteJetpack
                    : string.Equals(chute, "Container", StringComparison.OrdinalIgnoreCase) ? EvaPackModels.ChuteContainer
                    : shown & chutes;
                shown = (shown & ~chutes) | asked;
            }
            return !hides ? shown : shown & (EvaPackModels.Jetpack | (chute != null ? chutes : EvaPackModels.None));
        }
    }

    internal static partial class GhostVisualBuilder
    {
        private struct WornPart
        {
            internal string partName;
            internal Part prefab;
            internal WornGearPlan plan;
        }

        /// <summary>The gear a kerbal wears of the parts he carries: a part carried twice is worn once.</summary>
        private static List<WornPart> ReadWornGear(List<string> stored)
        {
            var worn = new List<WornPart>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string name in stored)
            {
                if (!seen.Add(name)) continue;
                Part prefab = PartLoader.getPartInfoByName(name)?.partPrefab;
                if (prefab == null || prefab.Modules == null || !prefab.Modules.Contains(WornGearPlan.ModuleName)) continue;
                var modules = new List<object>();
                for (int m = 0; m < prefab.Modules.Count; m++)
                    if (prefab.Modules[m]?.moduleName == WornGearPlan.ModuleName) modules.Add(prefab.Modules[m]);
                worn.Add(new WornPart
                {
                    partName = name, prefab = prefab, plan = WornGearPlan.Read(modules, stored.Contains(EvaJetpackPartName)),
                });
            }
            return worn;
        }

        /// <summary>
        /// Hangs the gear on the bones of the ghost kerbal, which carry it as he moves. The mod sets a piece at the
        /// bone's place and turn and in the gear's own size, then moves and turns the mesh inside it. The skeleton
        /// stands beside <paramref name="modelRoot"/>, not in it. Returns how many meshes were made.
        /// </summary>
        private static int AddWornGear(
            List<WornPart> worn, Part kerbalPrefab, string kerbalName, uint persistentId, Transform modelRoot, Transform modelNode,
            Transform partRoot, Dictionary<Transform, Transform> cloneMap, GhostPartDressing dressing)
        {
            int meshes = 0;
            foreach (WornPart gear in worn)
            {
                int made = 0, missing = 0, boneless = 0;
                foreach (WornGearPiece piece in gear.plan.pieces)
                {
                    Transform anchor = gear.prefab.FindModelTransform(piece.anchorName);
                    List<Transform> bones = FindTransformsRecursive(kerbalPrefab.transform, piece.boneName);
                    bool viaPartRoot = false;
                    Transform bone = bones.Count == 0 ? null
                        : ResolveGhostBone(bones[0], modelRoot, modelNode, partRoot, kerbalPrefab, cloneMap, ref viaPartRoot);
                    if (anchor == null || bone == null)
                    {
                        if (bone == null) boneless++;
                        else missing++;
                        continue;
                    }
                    var holder = new GameObject(piece.anchorName).transform;
                    holder.SetParent(bone, false);
                    Vector3 size = bone.lossyScale, whole = partRoot.lossyScale;
                    Vector3 own = anchor.localScale;
                    holder.localScale = new Vector3(
                        ScaleUnder(own.x * whole.x, size.x), ScaleUnder(own.y * whole.y, size.y), ScaleUnder(own.z * whole.z, size.z));
                    // Its own map: two kerbals of one ghost, or two modules, can wear the same model.
                    var gearMap = new Dictionary<Transform, Transform> { { anchor, holder } };
                    Transform mesh = string.IsNullOrEmpty(piece.meshName) ? null : anchor.Find(piece.meshName);
                    if (mesh != null)
                    {
                        Transform placed = MirrorTransformChain(mesh, anchor, holder, gearMap);
                        placed.localPosition = piece.position;
                        placed.localEulerAngles = piece.turn;
                    }
                    made += CloneShownRenderers(gear.prefab, anchor, gear.plan.hidden, anchor, holder, holder,
                        gear.partName, persistentId, gearMap, dressing);
                }
                meshes += made;
                ParsekLog.VerboseRateLimited("GhostVisual",
                    "worn-gear-" + persistentId.ToString(CultureInfo.InvariantCulture) + "-" + gear.partName,
                    $"  Kerbal '{kerbalName}' pid={persistentId} wears '{gear.partName}': pieces={gear.plan.pieces.Count} " +
                    $"meshes={made} missing={missing} boneless={boneless} hidesPacks={gear.plan.hidesPacks} chute={gear.plan.chuteModel ?? "-"}", 60.0);
            }
            return meshes;
        }

        private static float ScaleUnder(float wanted, float parent) => parent != 0f ? wanted / parent : wanted;
    }
}
