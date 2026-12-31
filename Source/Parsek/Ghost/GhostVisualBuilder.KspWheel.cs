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
            DeployableGhostInfo info = spec.gear != null ? null : ResolveSampledStatesToDeployableInfo(
                prefab, SampleModPartClipStates(prefab, spec.foldClip, stowed, 1f - stowed),
                modelNode, persistentId, partName, KspWheelModule.DeploymentModuleName, logUnresolved: false);
            if (info == null)
                info = new DeployableGhostInfo
                {
                    partPersistentId = persistentId, transforms = new List<DeployableTransformState>(),
                };
            float seconds = spec.gear != null ? 1f : ResolveDeployableClipSeconds(ClipLengthKey(ProceduralPartCopy.CacheName(prefab), spec.foldClip));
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
            uint persistentId, string partName, DeployableGhostInfo fold,
            ref SynthesizedMotionGhostInfos synthesizedMotionInfos)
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

            // Out first: the wheel of a gear is read where it stands on the ground.
            if (spec.gear != null) info.gear = BuildKspWheelGear(spec, Ghost, meters, partScale);
            Dictionary<Transform, KspWheelStand> stands = ReadKspWheelStands(
                spec, modelRoot, modelNode, partRoot, cloneMap, spec.folds ? fold : null);
            for (int i = 0; i < spec.steers.Count; i++)
            {
                KspWheelPieceSpec piece = spec.steers[i].piece;
                KspWheelColliderSpec wheel = spec.WheelOf(piece);
                bool byGear = info.gear != null && string.IsNullOrEmpty(piece.transformName);
                if (wheel == null || spec.steers[i].maxDegrees <= 0f
                    || (!byGear && string.IsNullOrEmpty(piece.transformName))) continue;
                Transform t = byGear ? info.gear.wheelContainer : Ghost(piece.transformName, wheel.duplicateIndex);
                Transform collider = Ghost(wheel.colliderName, wheel.duplicateIndex);
                if (t == null || collider == null) continue;
                info.steers.Add(new KspWheelSteer
                {
                    t = t, byGear = byGear, rest = t.localRotation, axisLocal = piece.axis, maxDegrees = spec.steers[i].maxDegrees,
                    position = stands[collider].position, forward = stands[collider].forward, right = stands[collider].right,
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
                Vector3 position = stands[collider].position;
                info.rollers.Add(new KspWheelRoller
                {
                    t = t, axisLocal = piece.axis, radius = wheel.radius * meters, position = position,
                    forward = stands[collider].forward, right = stands[collider].right,
                    steer = info.steers.Find(s => s.position == position),
                });
            }
            SkinnedMeshRenderer[] skinned = KspWheelBeltMeshes(modelRoot);
            // Kerbal Foundries' screw drives are tracks without a belt: the module finds no mesh and stops.
            for (int i = 0; skinned.Length > 0 && i < spec.belts.Count; i++)
            {
                KspWheelBelt belt = BuildKspWheelBelt(spec, spec.belts[i], Ghost, skinned, modelRoot, modelNode,
                    stands, cloneMap, meters);
                if (belt != null) info.belts.Add(belt);
                else missing++;
            }
            for (int i = 0; i < spec.driveClips.Count; i++)
            {
                KspWheelDriveClip clip = BuildKspDriveClip(spec, spec.driveClips[i], Ghost,
                    GetModClipSamples(modelRoot, ProceduralPartCopy.CacheName(prefab), spec.driveClips[i].clipName),
                    modelRoot, modelNode, stands, cloneMap, fold);
                if (clip != null) info.driveClips.Add(clip);
                else missing++;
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
                $"steering={info.steers.Count} suspension={info.struts.Count} gear={info.gear != null} belts={info.belts.Count} drive clips={info.driveClips.Count} sliders={info.sliders.Count} " +
                $"folds={info.folds} springs={info.springSum.ToString("0.##", CultureInfo.InvariantCulture)} missing={missing}";
            if (missing > 0) ParsekLog.WarnRateLimited("GhostVisual", $"ksp-wheel-{partName}", line, 60.0);
            else ParsekLog.VerboseRateLimited("GhostVisual", $"ksp-wheel-{partName}", line, 60.0);
        }

        /// <summary>Where a wheel's collider stands and faces, in the ghost part's own frame.</summary>
        private struct KspWheelStand
        {
            public Vector3 position, forward, right;
        }

        /// <summary>
        /// Reads the part's wheel colliders as they stand on the ground: with the fold's clip at its end, which
        /// is not how a model of a folding part comes (Critter Crawler's feet are drawn in under it). Leaves
        /// the model as it was.
        /// </summary>
        private static Dictionary<Transform, KspWheelStand> ReadKspWheelStands(KspWheelSpec spec, Transform modelRoot,
            Transform modelNode, Transform partRoot, Dictionary<Transform, Transform> cloneMap, DeployableGhostInfo fold)
        {
            var before = new List<(Transform t, Vector3 pos, Quaternion rot, Vector3 scale)>();
            for (int i = 0; fold?.transforms != null && i < fold.transforms.Count; i++)
            {
                DeployableTransformState moved = fold.transforms[i];
                if (moved.t == null) continue;
                before.Add((moved.t, moved.t.localPosition, moved.t.localRotation, moved.t.localScale));
                moved.t.localPosition = moved.deployedPos;
                moved.t.localRotation = moved.deployedRot;
                moved.t.localScale = moved.deployedScale;
            }
            var stands = new Dictionary<Transform, KspWheelStand>();
            foreach (List<KspWheelColliderSpec> wheels in spec.bases)
                foreach (KspWheelColliderSpec wheel in wheels)
                {
                    List<Transform> found = FindTransformsRecursive(modelRoot, wheel.colliderName);
                    if (wheel.duplicateIndex < 0 || wheel.duplicateIndex >= found.Count) continue;
                    Transform collider = MapToGhost(found[wheel.duplicateIndex], modelRoot, modelNode, cloneMap);
                    if (collider == null) continue;
                    stands[collider] = new KspWheelStand
                    {
                        position = partRoot.InverseTransformPoint(collider.position),
                        forward = partRoot.InverseTransformDirection(collider.forward),
                        right = partRoot.InverseTransformDirection(collider.right),
                    };
                }
            foreach (var (t, pos, rot, scale) in before)
            {
                t.localPosition = pos;
                t.localRotation = rot;
                t.localScale = scale;
            }
            return stands;
        }

        /// <summary>The skinned meshes a tracks module counts through. A loaded part's prefab and a mirrored
        /// model's copy are both switched off, so the search must not leave out what is off.</summary>
        internal static SkinnedMeshRenderer[] KspWheelBeltMeshes(Transform modelRoot)
            => modelRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);

        /// <summary>A track's belt with a material of its own, its tread turned to its side of the craft.</summary>
        private static KspWheelBelt BuildKspWheelBelt(KspWheelSpec spec, KspWheelBeltSpec belt,
            System.Func<string, int, Transform> find, SkinnedMeshRenderer[] skinned, Transform modelRoot,
            Transform modelNode, Dictionary<Transform, KspWheelStand> stands,
            Dictionary<Transform, Transform> cloneMap, float meters)
        {
            KspWheelColliderSpec wheel = spec.WheelOf(belt.piece);
            Transform collider = wheel != null ? find(wheel.colliderName, wheel.duplicateIndex) : null;
            if (collider == null || belt.meshIndex < 0 || belt.meshIndex >= skinned.Length) return null;
            Transform ghost = MapToGhost(skinned[belt.meshIndex].transform, modelRoot, modelNode, cloneMap);
            SkinnedMeshRenderer renderer = ghost != null ? ghost.GetComponent<SkinnedMeshRenderer>() : null;
            Material[] slots = renderer != null ? renderer.sharedMaterials : null;
            if (slots == null || slots.Length == 0 || slots[0] == null) return null;
            slots[0] = GhostAssetOwner.CopyMaterial(slots[0], renderer);
            renderer.sharedMaterials = slots;
            Vector2 scale = slots[0].mainTextureScale;
            slots[0].SetTextureScale("_MainTex", new Vector2(belt.direction, scale.y));
            slots[0].SetFloat("_NormalFlipX", belt.direction);
            return new KspWheelBelt
            {
                renderer = renderer, length = belt.length * meters, direction = belt.direction,
                position = stands[collider].position, forward = stands[collider].forward,
            };
        }

        /// <summary>A clip the wheels of one base play, beside the part's fold. Null for a clip or a wheel
        /// the model lacks.</summary>
        private static KspWheelDriveClip BuildKspDriveClip(KspWheelSpec spec, KspWheelDriveClipSpec drive,
            System.Func<string, int, Transform> find, ModClipSamples samples, Transform modelRoot,
            Transform modelNode, Dictionary<Transform, KspWheelStand> stands,
            Dictionary<Transform, Transform> cloneMap, DeployableGhostInfo fold)
        {
            ModClipGhostInfo clip = samples == null || spec.WheelOf(drive.piece) == null ? null
                : BindModClip(samples, modelRoot, modelNode, cloneMap, new HashSet<Material>());
            if (clip == null) return null;
            // Held: the clip's own start is a pose too, and not the model's rest.
            clip.kind = ModClipKind.Held;
            var built = new KspWheelDriveClip
            {
                clip = clip, wraps = drive.wraps, clipsPerMeter = drive.clipSecondsPerMeter / samples.seconds,
                leader = drive.piece.wheelIndex,
            };
            foreach (KspWheelColliderSpec wheel in spec.bases[drive.piece.baseIndex])
            {
                Transform collider = find(wheel.colliderName, wheel.duplicateIndex);
                if (collider == null) return null;
                built.positions.Add(stands[collider].position);
                built.forwards.Add(stands[collider].forward);
            }
            var folded = new HashSet<Transform>();
            for (int i = 0; fold?.transforms != null && i < fold.transforms.Count; i++) folded.Add(fold.transforms[i].t);
            List<ModClipTransform> beside = clip.transforms.FindAll(m => !folded.Contains(m.t));
            if (beside.Count + clip.colors.Count > 0)
                built.besideFold = new ModClipGhostInfo { kind = clip.kind, transforms = beside, colors = clip.colors };
            return built;
        }

        /// <summary>The landing gear's transforms, posed out. Null, with a count of what is missing in the
        /// part's own line, when the model lacks one.</summary>
        private static KspWheelGearRig BuildKspWheelGear(KspWheelSpec spec, System.Func<string, int, Transform> find,
            float meters, float partScale)
        {
            KspWheelGearSpec gear = spec.gear;
            var rig = new KspWheelGearRig
            {
                spec = gear, strut = find(gear.strutName, 0), targetArm = find(gear.targetArmName, 0),
                target = find(gear.targetName, 0), targetRotator = find(gear.targetRotatorName, 0),
                wheelContainer = find(gear.wheelContainerName, 0), leftDoor = find(gear.leftDoorName, 0),
                rightDoor = find(gear.rightDoorName, 0), rearDoor = find(gear.rearDoorName, 0),
                rearDoorFlip = find(gear.rearDoorFlipName, 0),
                travel = spec.bases[0][0].travel * meters,
            };
            if (rig.strut == null || rig.targetArm == null || rig.target == null || rig.targetRotator == null
                || rig.wheelContainer == null || rig.leftDoor == null || rig.rightDoor == null
                || rig.rearDoor == null || rig.rearDoorFlip == null) return null;
            rig.strutRest = rig.strut.localRotation;
            rig.targetArmRest = rig.targetArm.localRotation;
            rig.containerRest = rig.wheelContainer.localRotation;
            rig.containerPosition = rig.wheelContainer.localPosition;
            rig.leftDoorRest = rig.leftDoor.localRotation;
            rig.rightDoorRest = rig.rightDoor.localRotation;
            rig.rearDoorRest = rig.rearDoor.localRotation;
            rig.rearDoorFlipRest = rig.rearDoorFlip.localRotation;
            rig.extension = -rig.wheelContainer.parent.InverseTransformVector(
                rig.wheelContainer.up * (gear.extension * partScale));
            GhostPlaybackLogic.PoseKspWheelGear(rig, 1f, 0f, 0f);
            return rig;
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
            string saved = GhostPartScale.FindModule(partNode, KspWheelModule.BaseModuleName)?.GetValue(KspWheelModule.StateField);
            part.deployed = !part.folds || !KspWheelModule.IsFoldedState(saved);
            part.deployFraction = part.deployed ? 1f : 0f;
            GhostPlaybackLogic.PoseKspWheelPartOnce(part);
        }
    }
}
