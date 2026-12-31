using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    // The aligned-attitude nose axis (design-ghost-attitude-seams.md): per part, the engines'
    // push direction and the command parts' up axis in the ghost root frame, summed during the
    // build and chosen once when it completes.
    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// Adds one snapshot part's contribution: an engine part (any <c>ModuleEngines</c>) adds
        /// the direction it pushes (minus its prefab thrust transform's forward, expressed in the
        /// part frame, else the part's +Y), a command part (<c>ModuleCommand</c>) adds its +Y;
        /// both are turned into the ghost root frame by the part's snapshot rotation.
        /// </summary>
        internal static void AccumulateAttitudeAxisContribution(
            GhostAttitudeAxisAccumulator sink, ConfigNode partNode, Part prefab)
        {
            if (sink == null || partNode == null || prefab == null)
                return;

            Quaternion partRot;
            if (!TryParseQuaternion(GetPartRotationRaw(partNode), out partRot))
                partRot = Quaternion.identity;

            List<ModuleEngines> engines = prefab.FindModulesImplementing<ModuleEngines>();
            if (engines != null && engines.Count > 0)
                sink.AddEngine(partRot * ResolvePrefabPushDirectionPartFrame(prefab, engines));

            if (prefab.FindModuleImplementing<ModuleCommand>() != null)
                sink.AddCommand(partRot * Vector3.up);
        }

        private static Vector3 ResolvePrefabPushDirectionPartFrame(Part prefab, List<ModuleEngines> engines)
        {
            for (int i = 0; i < engines.Count; i++)
            {
                if (EngineFxBuilder.TryResolvePrefabExhaustAnchor(prefab, engines[i], out Transform anchor)
                    && anchor != null)
                {
                    Vector3 push = prefab.transform.InverseTransformDirection(-anchor.forward);
                    if (push.sqrMagnitude > 1e-8f)
                        return push.normalized;
                }
            }
            return Vector3.up;
        }

        /// <summary>
        /// Chooses the ghost's nose axis from the build's sums and tags the ghost root with it,
        /// so the flight positioner can show a controllable ghost aligned with its path on
        /// orbit-driven placements. One Verbose line per ghost.
        /// </summary>
        internal static void AttachAttitudeAxisTag(PendingGhostVisualBuild build, IPlaybackTrajectory rec)
        {
            if (build == null || build.root == null)
                return;
            GhostAttitudeAxisAccumulator sums = build.attitudeAxes ?? new GhostAttitudeAxisAccumulator();
            Vector3 nose = GhostAttitudeAxes.ChooseNoseAxis(
                sums.engineSum, sums.engineCount, sums.commandSum, sums.commandCount,
                out GhostNoseAxisSource source);
            bool controllable = sums.commandCount > 0;

            GhostAttitudeAxisTag tag = build.root.GetComponent<GhostAttitudeAxisTag>()
                ?? build.root.AddComponent<GhostAttitudeAxisTag>();
            tag.controllable = controllable;
            tag.source = source;
            tag.noseLocal = nose;
            tag.alignedFrameRotation = GhostAttitudeAxes.ComputeAlignedFrameRotation(nose);
            tag.rootPart = TryGetSnapshotRootPartInfo(build.snapshotNode, out _, out uint rootPart, out _, out _) ? rootPart : 0u;

            ParsekLog.Verbose("GhostAttitude", GhostAttitudeAxes.FormatAxisChosenLine(
                rec?.RecordingId, source, controllable, nose, sums.engineCount, sums.commandCount));
        }
    }
}
