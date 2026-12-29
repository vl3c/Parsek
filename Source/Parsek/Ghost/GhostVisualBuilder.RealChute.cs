using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // RealChute parts (RealChuteModule, no ModuleParachute): one canopy info per canopy, built
    // from the part config and the snapshot's module nodes with no RealChute assembly reference.
    // Ferram's chutes (RealChuteFAR) build the same way, one canopy from the prefab's module.
    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// Builds the ghost canopies of a RealChute part: the case size the craft picked, then
        /// for each canopy the cloned canopy and cap, both clips sampled and re-timed to the
        /// craft's own seconds, RealChute's canopy rescale where it applies, and RealChute's aim
        /// inputs. Each canopy starts packed (hidden), as RealChute's Initialize leaves a STOWED
        /// canopy. Null when the part has no RealChuteModule or a ModuleParachute (a stock chute
        /// keeps the stock builder).
        /// </summary>
        private static List<ParachuteGhostInfo> TryBuildRealChuteInfos(
            Part prefab, ConfigNode partNode, string partName, uint persistentId,
            Dictionary<Transform, Transform> cloneMap, Transform partRootTransform, GhostPartDressing dressing)
        {
            if (prefab == null || prefab.FindModuleImplementing<ModuleParachute>() != null)
                return null;
            PartModule chute = PartStatePoller.FindRealChuteModule(prefab);
            if (chute == null)
                return null;
            RealChuteGhostSpec spec = FerramChuteRead.IsModuleType(chute.GetType())
                ? RealChuteGhostSpecReader.ReadFerram(chute)
                : RealChuteGhostSpecReader.Read(prefab.partInfo?.partConfig, partNode);
            if (spec == null || spec.canopies.Count == 0)
                return null;

            ApplyRealChuteCaseScale(prefab, spec, cloneMap, partName, persistentId);

            RealChuteTextureLibrary library = !string.IsNullOrEmpty(spec.textureLibrary)
                ? LoadRealChuteTextureLibrary(spec.textureLibrary) : null;
            bool textureLibraryFound = library != null;
            RealChuteLookPlan looks = RealChuteLibraryLooks.Plan(spec, library);
            List<string> lookLog = looks != null ? new List<string>() : null;

            var infos = new List<ParachuteGhostInfo>();
            int unresolved = 0;
            for (int i = 0; i < spec.canopies.Count; i++)
            {
                RealChuteCanopySpec canopy = spec.canopies[i];
                ParachuteGhostInfo info = TryBuildRealChuteCanopy(prefab, spec, canopy, textureLibraryFound,
                    RealChuteLibraryLooks.LookFor(looks, canopy.index), lookLog,
                    partName, persistentId, cloneMap, partRootTransform, dressing);
                if (info != null) infos.Add(info);
                else unresolved++;
            }
            for (int i = 0; i < infos.Count; i++)
                infos[i].realChuteCanopiesOnPart = spec.canopies.Count;

            if (looks != null)
            {
                string caseLook = ApplyRealChuteCaseTexture(partRootTransform, infos, looks, partName, persistentId);
                ParsekLog.Verbose("GhostVisual",
                    $"  RealChute looks '{partName}' pid={persistentId.ToString(CultureInfo.InvariantCulture)}: " +
                    $"library='{looks.libraryName}' type='{looks.chuteType}' " +
                    $"caseId={looks.caseId.ToString(CultureInfo.InvariantCulture)} case={caseLook} " +
                    $"chutes={looks.canopies.Count.ToString(CultureInfo.InvariantCulture)}" +
                    (lookLog.Count > 0 ? " | " + string.Join(" | ", lookLog.ToArray()) : ""));
            }

            ParsekLog.VerboseRateLimited("GhostVisual", "realchute-build-" + partName,
                $"  RealChute part '{partName}' pid={persistentId.ToString(CultureInfo.InvariantCulture)}: " +
                $"canopies={spec.canopies.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"built={infos.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"unresolved={unresolved.ToString(CultureInfo.InvariantCulture)} " +
                $"reverse={spec.reverseOrientation} procedural={spec.hasProceduralChute} " +
                $"textureLibrary='{spec.textureLibrary}' libraryLoaded={textureLibraryFound}", 60.0);
            return infos.Count > 0 ? infos : null;
        }

        /// <summary>
        /// RealChute's case size: the part's first child (its model root) scaled to
        /// <c>Scale(originalSize, SIZE[size].size)</c> (<c>ProceduralChute.UpdateScale</c>), or,
        /// for a part whose <c>originalSize</c> is missing or zero, the size the VAB would give it
        /// (<see cref="RealChuteGhostSpecReader.ResolveCaseScale"/>, logged), never a zero case. Runs
        /// before the canopy samples move into the ghost's frame, so they read the sized model.
        /// </summary>
        private static void ApplyRealChuteCaseScale(Part prefab, RealChuteGhostSpec spec,
            Dictionary<Transform, Transform> cloneMap, string partName, uint persistentId)
        {
            Transform sizedRoot = prefab.transform.childCount > 0 ? prefab.transform.GetChild(0) : null;
            Vector3 prefabRootScale = sizedRoot != null ? sizedRoot.localScale : Vector3.one;
            RealChuteCaseScaleSource source = RealChuteGhostSpecReader.ResolveCaseScale(spec, prefabRootScale, out Vector3 scale);
            if (source == RealChuteCaseScaleSource.None)
                return;
            Transform ghostRoot = null;
            if (sizedRoot != null) cloneMap.TryGetValue(sizedRoot, out ghostRoot);
            if (ghostRoot == null)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", "realchute-case-unmapped-" + partName,
                    $"  RealChute part '{partName}' pid={persistentId.ToString(CultureInfo.InvariantCulture)}: " +
                    $"case size {spec.sizeIndex.ToString(CultureInfo.InvariantCulture)} not applied " +
                    $"(model root '{(sizedRoot != null ? sizedRoot.name : "none")}' has no ghost clone)", 60.0);
                return;
            }
            ghostRoot.localScale = scale;
            if (source == RealChuteCaseScaleSource.PrefabRoot)
            {
                ParsekLog.InfoRateLimited("GhostVisual", "realchute-case-uninitiated-" + partName,
                    $"RealChute part '{partName}' pid={persistentId.ToString(CultureInfo.InvariantCulture)}: " +
                    $"originalSize {(spec.originalSizeRead ? "is zero" : "is missing")} (a part RealChute's editor never " +
                    "initiated; RealChute's flight Update scales its case to zero); the ghost draws the case the " +
                    $"way the VAB initiates it, prefab model root x size {(spec.sizeIndex < 0 ? 0 : spec.sizeIndex).ToString(CultureInfo.InvariantCulture)} = " +
                    $"({scale.x.ToString("0.###", CultureInfo.InvariantCulture)}," +
                    $"{scale.y.ToString("0.###", CultureInfo.InvariantCulture)}," +
                    $"{scale.z.ToString("0.###", CultureInfo.InvariantCulture)})", 60.0);
                return;
            }
            ParsekLog.VerboseRateLimited("GhostVisual", "realchute-case-" + partName + "-" + spec.sizeIndex,
                $"  RealChute part '{partName}' pid={persistentId.ToString(CultureInfo.InvariantCulture)}: " +
                $"case size {spec.sizeIndex.ToString(CultureInfo.InvariantCulture)} scale=" +
                $"({scale.x.ToString("0.###", CultureInfo.InvariantCulture)}," +
                $"{scale.y.ToString("0.###", CultureInfo.InvariantCulture)}," +
                $"{scale.z.ToString("0.###", CultureInfo.InvariantCulture)})", 60.0);
        }

        private static ParachuteGhostInfo TryBuildRealChuteCanopy(
            Part prefab, RealChuteGhostSpec spec, RealChuteCanopySpec canopy, bool textureLibraryFound,
            RealChuteCanopyLook look, List<string> lookLog,
            string partName, uint persistentId,
            Dictionary<Transform, Transform> cloneMap, Transform partRootTransform, GhostPartDressing dressing)
        {
            RealChuteCanopyNames names = null;
            Transform srcCanopy = null, ghostCanopy = null;
            for (int c = 0; c < canopy.nameCandidates.Count && ghostCanopy == null; c++)
            {
                RealChuteCanopyNames candidate = canopy.nameCandidates[c];
                Transform src = !string.IsNullOrEmpty(candidate.canopyName)
                    ? prefab.FindModelTransform(candidate.canopyName) : null;
                if (src != null && cloneMap.TryGetValue(src, out Transform clone) && clone != null)
                {
                    names = candidate;
                    srcCanopy = src;
                    ghostCanopy = clone;
                }
            }
            if (ghostCanopy == null)
            {
                ParsekLog.VerboseRateLimited("GhostVisual",
                    "realchute-canopy-missing-" + partName + "-" + canopy.index.ToString(CultureInfo.InvariantCulture),
                    $"  RealChute part '{partName}' pid={persistentId.ToString(CultureInfo.InvariantCulture)} " +
                    $"canopy={canopy.index.ToString(CultureInfo.InvariantCulture)}: no cloned canopy for " +
                    $"{canopy.nameCandidates.Count.ToString(CultureInfo.InvariantCulture)} name set(s); its events draw nothing", 60.0);
                return null;
            }
            // A texture library's canopy model replaces the prefab canopy (ChuteTemplate.UpdateCanopy).
            RealChuteLibrarySwap swap = look?.parameters != null
                ? TrySwapRealChuteLibraryCanopy(prefab, srcCanopy, ghostCanopy, names, look, cloneMap,
                    partName, persistentId, dressing)
                : null;
            bool libraryModelMissing = look?.parameters != null && swap == null;
            Dictionary<Transform, Transform> canopyCloneMap = cloneMap;
            if (swap != null)
            {
                names = swap.names;
                srcCanopy = swap.srcCanopy;
                ghostCanopy = swap.ghostCanopy;
                canopyCloneMap = swap.cloneMap;
            }

            Transform ghostCap = null;
            Transform srcCap = !string.IsNullOrEmpty(names.capName) ? prefab.FindModelTransform(names.capName) : null;
            if (srcCap != null) cloneMap.TryGetValue(srcCap, out ghostCap);

            CanopySample sample = swap != null
                ? swap.sample
                : SampleRealChuteCanopyStates(prefab, canopy.index, names);
            var info = new ParachuteGhostInfo
            {
                partPersistentId = persistentId,
                canopyIndex = canopy.index,
                isRealChute = true,
                forcedOrientationDeg = canopy.forcedOrientationDeg,
                canopyTransform = ghostCanopy,
                capTransform = ghostCap,
                deployedCanopyScale = sample.dScale,
                deployedCanopyPos = sample.dPos,
                deployedCanopyRot = sample.dRot,
                semiDeployedCanopyScale = sample.sdScale,
                semiDeployedCanopyPos = sample.sdPos,
                semiDeployedCanopyRot = sample.sdRot,
                semiDeployedSampled = sample.semiDeployedSampled,
                semiGrowth = CopyGrowthCurve(sample.semiCurve),
                deployedGrowth = CopyGrowthCurve(sample.deployedCurve),
                growthStage = CanopyPoseStage.Stowed,
                shownStage = CanopyPoseStage.Stowed,
                partTransform = partRootTransform,
                aimCanopy = true,
                // RealChute aims +drag unless the module reverses it (the ghost's invertCanopy
                // carries the same sign: true = canopy forward along the airflow's opposite).
                invertCanopy = !spec.reverseOrientation,
                rotationSpeedDegPerSec = RealChuteGhostSpecReader.AimRateDegPerSec(canopy.maxRotationDegPerSec),
                spreadAngleDeg = 0f,
                symmetryCount = 0,
                canopyAimStage = CanopyPoseStage.Stowed
            };

            // RealChute's clip seconds are the craft's own, whatever the clip's length.
            if (info.semiGrowth != null)
                info.semiGrowth.durationSeconds = RealChuteGhostSpecReader.StageSeconds(
                    canopy.preDeploymentSeconds, GhostPlaybackLogic.MaxCanopyStageSeconds);
            if (info.deployedGrowth != null)
                info.deployedGrowth.durationSeconds = RealChuteGhostSpecReader.StageSeconds(
                    canopy.deploymentSeconds, GhostPlaybackLogic.MaxCanopyStageSeconds);

            float moduleScale = RealChuteGhostSpecReader.UsesModuleCanopyScale(spec.hasProceduralChute,
                textureLibraryFound, canopy.referenceDiameter, canopy.canopyCount)
                ? RealChuteGhostSpecReader.CanopyScale(canopy.deployedDiameter, canopy.canopyCount, canopy.referenceDiameter)
                : float.NaN;
            bool clipScalesRoot = ClipAnimatesCanopyRootScale(sample);
            bool appliedModuleScale = false;
            if (!float.IsNaN(moduleScale) && moduleScale > 0f && !clipScalesRoot)
            {
                ApplyUniformCanopyScale(info, new Vector3(moduleScale, moduleScale, moduleScale));
                appliedModuleScale = true;
            }

            if (swap != null)
                MoveCanopySampleToGhostModelFrame(swap.ghostRoot, ghostCanopy, sample, info, partName, persistentId);
            else
                MoveCanopySampleToParentFrame(prefab, partRootTransform, cloneMap, ghostCanopy,
                    sample, info, partName, persistentId);

            // A packed canopy: hidden, as RealChute's Parachute.Load / Initialize leave it.
            ghostCanopy.localScale = Vector3.zero;
            info.stowedCanopyScale = ghostCanopy.localScale;
            info.stowedCanopyPos = ghostCanopy.localPosition;
            info.stowedCanopyRot = ghostCanopy.localRotation;
            GhostPlaybackLogic.SetGhostCanopyActive(info, GhostPlaybackLogic.StowedCanopyActive, "build-stowed");
            info.canopyBones = ResolveCanopyBonePoses(sample.bones, srcCanopy, canopyCloneMap, partName, persistentId);

            if (look != null && lookLog != null)
                lookLog.Add(ApplyRealChuteCanopyLook(ghostCanopy, look, swap, libraryModelMissing,
                    partName, persistentId));

            ParsekLog.VerboseRateLimited("GhostVisual",
                "realchute-canopy-" + partName + "-" + canopy.index.ToString(CultureInfo.InvariantCulture),
                $"  RealChute part '{partName}' pid={persistentId.ToString(CultureInfo.InvariantCulture)} " +
                $"canopy={canopy.index.ToString(CultureInfo.InvariantCulture)}: names={names.source} " +
                $"canopy='{names.canopyName}' cap='{names.capName}' cap={(ghostCap != null ? "yes" : "none")} " +
                $"pre={FormatSeconds(info.semiGrowth)} dep={FormatSeconds(info.deployedGrowth)} " +
                $"moduleScale={(float.IsNaN(moduleScale) ? "none" : moduleScale.ToString("0.###", CultureInfo.InvariantCulture))} " +
                $"clipScalesRoot={clipScalesRoot} appliedModuleScale={appliedModuleScale} " +
                $"forced={canopy.forcedOrientationDeg.ToString("0.##", CultureInfo.InvariantCulture)}deg " +
                $"bones={(info.canopyBones != null ? info.canopyBones.Count : 0).ToString(CultureInfo.InvariantCulture)}", 60.0);
            return info;
        }

        private static string FormatSeconds(CanopyGrowthCurve curve)
            => curve == null ? "none" : curve.durationSeconds.ToString("0.###", CultureInfo.InvariantCulture) + "s";

        /// <summary>
        /// Whether either clip moves the canopy root's scale away from its rest scale (stock-style
        /// canopies grow from zero; ReStock's rigged canopies leave the root to RealChute's rescale).
        /// </summary>
        internal static bool ClipAnimatesCanopyRootScale(CanopySample sample)
        {
            if (sample == null) return false;
            Vector3 rest = sample.restScale;
            if (CurveScaleDiffers(sample.semiCurve, rest) || CurveScaleDiffers(sample.deployedCurve, rest))
                return true;
            if (sample.semiDeployedSampled && !SameScale(sample.sdScale, rest)) return true;
            return sample.deployedInModelFrame && !SameScale(sample.dScale, rest);
        }

        private static bool CurveScaleDiffers(CanopyGrowthCurve curve, Vector3 rest)
        {
            if (curve?.scale == null) return false;
            for (int k = 0; k < curve.scale.Length; k++)
                if (!SameScale(curve.scale[k], rest)) return true;
            return false;
        }

        private static bool SameScale(Vector3 a, Vector3 b)
        {
            const float eps = 1e-4f;
            return System.Math.Abs(a.x - b.x) <= eps && System.Math.Abs(a.y - b.y) <= eps
                && System.Math.Abs(a.z - b.z) <= eps;
        }

        /// <summary>Writes one canopy root scale over both stages' end poses and curves (the ghost's own copies).</summary>
        internal static void ApplyUniformCanopyScale(ParachuteGhostInfo info, Vector3 scale)
        {
            if (info == null) return;
            info.semiDeployedCanopyScale = scale;
            info.deployedCanopyScale = scale;
            FillCurveScale(info.semiGrowth, scale);
            FillCurveScale(info.deployedGrowth, scale);
        }

        private static void FillCurveScale(CanopyGrowthCurve curve, Vector3 scale)
        {
            if (curve?.scale == null) return;
            for (int k = 0; k < curve.scale.Length; k++) curve.scale[k] = scale;
        }

        /// <summary>RealChute's TEXTURE_LIBRARY of this name from the game database, null when none.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static RealChuteTextureLibrary LoadRealChuteTextureLibrary(string libraryName)
        {
            if (GameDatabase.Instance == null) return null;
            ConfigNode[] libraries = GameDatabase.Instance.GetConfigNodes(RealChuteLibraryLooks.TextureLibraryNodeName);
            RealChuteTextureLibrary library = RealChuteLibraryLooks.FindLibrary(libraries, libraryName);
            if (library == null)
                ParsekLog.WarnRateLimited("GhostVisual", "realchute-library-missing-" + libraryName,
                    $"RealChute texture library '{libraryName}' is not in the game database; " +
                    "its parts' ghosts keep their own case and canopy looks", 300.0);
            return library;
        }
    }
}
