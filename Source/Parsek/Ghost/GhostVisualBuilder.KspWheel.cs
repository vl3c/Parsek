using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // The Unity half of KspWheelSpec: the moving pieces of a KSPWheel part, found on the ghost.
    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// The fold of a KSPWheel leg: the state is the base module's, the clip the deployment module's.
        /// A leg whose clip is an empty stand-in (its sliders do the moving) still needs the info, for its
        /// fraction.
        /// </summary>
        private static DeployableGhostInfo BuildKspWheelFold(
            Part prefab, Transform modelNode, uint persistentId, string partName)
        {
            KspWheelSpec spec = KspWheelSpec.Parse(prefab.partInfo?.partConfig, null);
            if (spec == null || !spec.folds) return null;
            float stowed = spec.foldInverted ? 1f : 0f;
            DeployableGhostInfo info = ResolveSampledStatesToDeployableInfo(
                prefab, SampleModPartClipStates(prefab, spec.foldClip, stowed, 1f - stowed),
                modelNode, persistentId, partName, KspWheelSpec.DeploymentModuleName, logUnresolved: false);
            if (info == null)
                info = new DeployableGhostInfo
                {
                    partPersistentId = persistentId, transforms = new List<DeployableTransformState>(),
                };
            float seconds = ResolveDeployableClipSeconds(ClipLengthKey(ProceduralPartCopy.CacheName(prefab), spec.foldClip));
            info.clipLengthSeconds = spec.foldSpeed > 0f ? seconds / spec.foldSpeed : seconds;
            info.startSeedSnaps = true;
            return info;
        }

        /// <summary>
        /// Finds what a KSPWheel part's modules move. <paramref name="partScale"/> is the part's drawn size
        /// over its prefab's, which the library multiplies its radii and travels by as well.
        /// </summary>
        private static void BuildKspWheels(Part prefab, ConfigNode partNode, Transform modelRoot,
            Transform modelNode, Transform partRoot, Dictionary<Transform, Transform> cloneMap, float partScale,
            uint persistentId, string partName, ref SynthesizedMotionGhostInfos synthesizedMotionInfos)
        {
            KspWheelSpec spec = KspWheelSpec.Parse(prefab.partInfo?.partConfig, partNode);
            if (spec == null) return;
            float meters = prefab.rescaleFactor * partScale;
            int missing = 0;
            var info = new KspWheelPartGhostInfo
            {
                partPersistentId = persistentId, partRoot = partRoot, folds = spec.folds,
                springSum = SumSprings(spec, modelRoot),
            };

            Transform Ghost(string name, int index)
            {
                List<Transform> found = string.IsNullOrEmpty(name) ? null : FindTransformsRecursive(modelRoot, name);
                if (found != null && index >= 0 && index < found.Count)
                    return MapToGhost(found[index], modelRoot, modelNode, cloneMap);
                missing++;
                return null;
            }

            for (int i = 0; i < spec.steers.Count; i++)
            {
                KspWheelPieceSpec piece = spec.steers[i].piece;
                KspWheelColliderSpec wheel = spec.WheelOf(piece);
                if (wheel == null || string.IsNullOrEmpty(piece.transformName) || spec.steers[i].maxDegrees <= 0f) continue;
                Transform t = Ghost(piece.transformName, wheel.duplicateIndex);
                Transform collider = Ghost(wheel.colliderName, wheel.duplicateIndex);
                if (t == null || collider == null) continue;
                info.steers.Add(new KspWheelSteer
                {
                    t = t, rest = t.localRotation, axisLocal = piece.axis, maxDegrees = spec.steers[i].maxDegrees,
                    position = partRoot.InverseTransformPoint(collider.position),
                    forward = partRoot.InverseTransformDirection(collider.forward),
                    right = partRoot.InverseTransformDirection(collider.right),
                });
            }
            for (int i = 0; i < spec.rollers.Count; i++)
            {
                KspWheelPieceSpec piece = spec.rollers[i];
                KspWheelColliderSpec wheel = spec.WheelOf(piece);
                if (wheel == null) continue;
                Transform t = Ghost(piece.transformName, wheel.duplicateIndex);
                Transform collider = Ghost(wheel.colliderName, wheel.duplicateIndex);
                if (t == null || collider == null) continue;
                Vector3 position = partRoot.InverseTransformPoint(collider.position);
                info.rollers.Add(new KspWheelRoller
                {
                    t = t, axisLocal = piece.axis, radius = wheel.radius * meters, position = position,
                    forward = partRoot.InverseTransformDirection(collider.forward),
                    right = partRoot.InverseTransformDirection(collider.right),
                    steer = info.steers.Find(s => s.position == position),
                });
            }
            for (int i = 0; i < spec.struts.Count; i++)
            {
                KspWheelStrutSpec strut = spec.struts[i];
                KspWheelColliderSpec wheel = spec.WheelOf(strut.piece);
                Transform t = wheel != null ? Ghost(strut.piece.transformName, wheel.duplicateIndex) : null;
                if (t == null) continue;
                info.struts.Add(new KspWheelStrut
                {
                    t = t, rest = t.localPosition,
                    perMeter = -t.parent.InverseTransformVector(t.TransformDirection(strut.piece.axis)),
                    travel = MeanTravel(spec, strut, wheel) * meters, offset = strut.offset * meters,
                    retractedPosition = strut.retractedPosition,
                    deployStart = strut.deployStart, deployEnd = strut.deployEnd,
                });
            }
            for (int i = 0; i < spec.sliders.Count; i++)
            {
                KspWheelSliderSpec slider = spec.sliders[i];
                Transform t = Ghost(slider.transformName, 0);
                if (t == null) continue;
                var built = new KspWheelSlider
                {
                    t = t, restPosition = t.localPosition, restRotation = t.localRotation, restScale = t.localScale,
                    position = slider.position, eulerAngles = slider.eulerAngles, scale = slider.scale,
                };
                if (slider.followsDeploy && spec.folds)
                {
                    info.sliders.Add(built);
                    continue;
                }
                // The slider never moves in flight on its own: it is part of the build.
                t.localPosition += slider.position;
                t.localRotation *= Quaternion.Euler(slider.eulerAngles);
                t.localScale += slider.scale;
            }

            if (synthesizedMotionInfos == null) synthesizedMotionInfos = new SynthesizedMotionGhostInfos();
            if (synthesizedMotionInfos.kspWheels == null) synthesizedMotionInfos.kspWheels = new KspWheelGhostSet();
            synthesizedMotionInfos.kspWheels.parts.Add(info);
            string line = $"KSPWheel part '{partName}' pid={persistentId}: rolling={info.rollers.Count} " +
                $"steering={info.steers.Count} suspension={info.struts.Count} sliders={info.sliders.Count} " +
                $"folds={info.folds} springs={info.springSum.ToString("0.##", CultureInfo.InvariantCulture)} missing={missing}";
            if (missing > 0) ParsekLog.WarnRateLimited("GhostVisual", $"ksp-wheel-{partName}", line, 60.0);
            else ParsekLog.VerboseRateLimited("GhostVisual", $"ksp-wheel-{partName}", line, 60.0);
        }

        /// <summary>
        /// The part's loadShare * springRating over the wheels that can stand on the ground: a track also
        /// has wheels that point the other way, along its top.
        /// </summary>
        private static float SumSprings(KspWheelSpec spec, Transform modelRoot)
        {
            var ups = new List<Vector3>();
            var springs = new List<float>();
            Vector3 mean = Vector3.zero;
            for (int b = 0; b < spec.bases.Count; b++)
                foreach (KspWheelColliderSpec wheel in spec.bases[b])
                {
                    List<Transform> found = FindTransformsRecursive(modelRoot, wheel.colliderName);
                    if (wheel.duplicateIndex < 0 || wheel.duplicateIndex >= found.Count) continue;
                    ups.Add(found[wheel.duplicateIndex].up);
                    springs.Add(wheel.loadShare * spec.springRatings[b]);
                    mean += ups[ups.Count - 1];
                }
            float sum = 0f;
            for (int i = 0; i < ups.Count; i++)
                if (Vector3.Dot(ups[i], mean) > 0f) sum += springs[i];
            return sum;
        }

        private static float MeanTravel(KspWheelSpec spec, KspWheelStrutSpec strut, KspWheelColliderSpec wheel)
        {
            float travel = wheel.travel;
            int count = 1;
            for (int i = 0; strut.secondaryWheels != null && i < strut.secondaryWheels.Length; i++)
            {
                KspWheelPieceSpec other = strut.piece;
                other.wheelIndex = strut.secondaryWheels[i];
                KspWheelColliderSpec second = spec.WheelOf(other);
                if (second == null) continue;
                travel += second.travel;
                count++;
            }
            return travel / count;
        }

        /// <summary>Gives the part the linkages it runs again after it moved something, and poses it once as
        /// the start snapshot has it, for the scenes that drive no wheels.</summary>
        private static void BindKspWheelConstraints(SynthesizedMotionGhostInfos synthesizedMotionInfos,
            ConfigNode partNode, uint persistentId, List<LookAtConstraintGhostInfo> constraints)
        {
            KspWheelPartGhostInfo part =
                synthesizedMotionInfos?.kspWheels?.parts.Find(p => p.partPersistentId == persistentId);
            if (part == null) return;
            part.constraints = constraints;
            string saved = GhostPartScale.FindModule(partNode, KspWheelSpec.BaseModuleName)?.GetValue(KspWheelSpec.StateField);
            part.deployed = !part.folds || !KspWheelSpec.IsFoldedState(saved);
            part.deployFraction = part.deployed ? 1f : 0f;
            GhostPlaybackLogic.PoseKspWheelPartOnce(part);
        }
    }
}
