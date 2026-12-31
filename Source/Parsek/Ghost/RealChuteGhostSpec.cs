using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// One RealChute canopy as the ghost builds it: where its meshes and clips are on the part
    /// prefab, how fast RealChute plays them, how it aims and sizes the canopy, and the state
    /// the snapshot saved. Built by <see cref="RealChuteGhostSpecReader.Read"/>.
    /// </summary>
    internal sealed class RealChuteCanopySpec
    {
        /// <summary>The canopy's index in the module's canopy list (PartEvent.moduleIndex).</summary>
        public int index;

        /// <summary>
        /// Name sets to try on the prefab, first match wins: the part config's own names (the
        /// prefab's model), then the snapshot's (a flight may have renamed them).
        /// </summary>
        public List<RealChuteCanopyNames> nameCandidates = new List<RealChuteCanopyNames>();

        /// <summary>
        /// RealChute's <c>preDeploymentSpeed</c> / <c>deploymentSpeed</c>: the SECONDS each clip
        /// takes (<c>Part.PlayAnimation(clip, 1 / x)</c> sets the clip's <c>normalizedSpeed</c>).
        /// </summary>
        public float preDeploymentSeconds = 2f;
        public float deploymentSeconds = 6f;

        /// <summary>Tilt (deg) of each canopy away from the part when several are open.</summary>
        public float forcedOrientationDeg;

        /// <summary>RealChute's <c>maxRotation</c> (deg/s), read for the log only (see <see cref="RealChuteGhostSpecReader.AimRateDegPerSec"/>).</summary>
        public float maxRotationDegPerSec = 90f;

        public float deployedDiameter = 25f;
        public float referenceDiameter = -1f;
        public int canopyCount = 1;

        /// <summary>The canopy's persisted <c>depState</c>, upper-cased; null when absent.</summary>
        public string depState;
    }

    /// <summary>The transform and clip names one RealChute canopy uses.</summary>
    internal sealed class RealChuteCanopyNames
    {
        public string canopyName;
        public string capName;
        public string preDeploymentAnimation;
        public string deploymentAnimation;
        public string source;
    }

    /// <summary>What the ghost reads of a part's RealChute modules.</summary>
    /// <summary>Where the ghost's RealChute case size comes from
    /// (<see cref="RealChuteGhostSpecReader.ResolveCaseScale"/>).</summary>
    internal enum RealChuteCaseScaleSource
    {
        /// <summary>The model root keeps the prefab's scale (one SIZE, or an index out of range).</summary>
        None,
        /// <summary>RealChute's own <c>Scale(originalSize, SIZE[size])</c>.</summary>
        OriginalSize,
        /// <summary><c>originalSize</c> missing or zero: the prefab model root scale times SIZE[size].</summary>
        PrefabRoot
    }

    internal sealed class RealChuteGhostSpec
    {
        public List<RealChuteCanopySpec> canopies = new List<RealChuteCanopySpec>();

        /// <summary>RealChuteModule's config field <c>reverseOrientation</c>.</summary>
        public bool reverseOrientation;

        /// <summary>The part has RealChute's <c>ProceduralChute</c> module (its canopy templates).</summary>
        public bool hasProceduralChute;

        /// <summary>ProceduralChute's config <c>textureLibrary</c> (empty when none).</summary>
        public string textureLibrary = string.Empty;

        /// <summary>ProceduralChute's persisted <c>size</c> index into the config's SIZE nodes.</summary>
        public int sizeIndex = -1;

        /// <summary>ProceduralChute's persisted <c>originalSize</c> (the model root's scale at first edit).</summary>
        public Vector3 originalSize;
        public bool originalSizeRead;

        /// <summary>The config's SIZE nodes' <c>size</c> vectors, in order.</summary>
        public List<Vector3> sizes = new List<Vector3>();

        /// <summary>ProceduralChute's config <c>type</c> (its case types filter), RealChute's default <c>Cone</c>.</summary>
        public string chuteType = "Cone";

        /// <summary>ProceduralChute's persisted <c>caseId</c> (an index into the cases of <see cref="chuteType"/>), -1 when unset.</summary>
        public int caseId = -1;

        /// <summary>
        /// The snapshot ProceduralChute's <c>CHUTE</c> nodes in order (one ChuteTemplate per
        /// canopy index): each canopy's persisted <c>chuteID</c> / <c>modelID</c>. Empty when the
        /// snapshot carries none (RealChute then builds templates with both ids -1).
        /// </summary>
        public List<RealChuteChuteSelection> chuteSelections = new List<RealChuteChuteSelection>();
    }

    /// <summary>One persisted ChuteTemplate: the canopy texture and canopy model the player picked.</summary>
    internal sealed class RealChuteChuteSelection
    {
        public int chuteId = -1;
        public int modelId = -1;
    }

    /// <summary>
    /// Pure reads of RealChute (github.com/StupidChris/RealChute, <c>Parachute.cs</c>,
    /// <c>RealChuteModule.cs</c>, <c>ProceduralChute.cs</c>, <c>ChuteTemplate.cs</c>,
    /// <c>RCUtils.cs</c>) for the ghost: ConfigNode reads of the part config and the snapshot
    /// PART node, and RealChute's own sizing formulas. No reflection, no live module.
    /// </summary>
    internal static class RealChuteGhostSpecReader
    {
        internal const string ProceduralChuteModuleName = "ProceduralChute";

        /// <summary>
        /// Reads a part's RealChute canopies: names and clip names from the part config's
        /// <c>RealChuteModule</c> (the prefab's), RealChute's field defaults where a node leaves
        /// one out, then each snapshot canopy's numbers and state over them (the editor tunes
        /// diameters and speeds per craft). Null when neither node carries a RealChuteModule.
        /// </summary>
        internal static RealChuteGhostSpec Read(ConfigNode partConfig, ConfigNode snapshotPartNode)
        {
            ConfigNode configModule = FindModule(partConfig, ParachuteProtoModuleRead.RealChuteModuleName);
            ConfigNode snapshotModule = FindModule(snapshotPartNode, ParachuteProtoModuleRead.RealChuteModuleName);
            if (configModule == null && snapshotModule == null)
                return null;

            ConfigNode[] configCanopies = configModule != null
                ? configModule.GetNodes(ParachuteProtoModuleRead.RealChuteCanopyNodeName) : new ConfigNode[0];
            ConfigNode[] snapshotCanopies = snapshotModule != null
                ? snapshotModule.GetNodes(ParachuteProtoModuleRead.RealChuteCanopyNodeName) : new ConfigNode[0];

            var spec = new RealChuteGhostSpec();
            spec.reverseOrientation = ReadBool(snapshotModule, "reverseOrientation")
                ?? ReadBool(configModule, "reverseOrientation") ?? false;

            int count = Math.Max(configCanopies.Length, snapshotCanopies.Length);
            for (int i = 0; i < count && i <= 255; i++)
            {
                ConfigNode cfg = i < configCanopies.Length ? configCanopies[i] : null;
                ConfigNode snap = i < snapshotCanopies.Length ? snapshotCanopies[i] : null;
                var canopy = new RealChuteCanopySpec { index = i };
                if (cfg != null) canopy.nameCandidates.Add(ReadNames(cfg, "config"));
                if (snap != null)
                {
                    RealChuteCanopyNames snapNames = ReadNames(snap, "snapshot");
                    if (!SameNames(canopy.nameCandidates, snapNames))
                        canopy.nameCandidates.Add(snapNames);
                    string baseName = snap.GetValue("baseParachuteName");
                    if (!string.IsNullOrEmpty(baseName) && baseName != snapNames.canopyName)
                    {
                        canopy.nameCandidates.Add(new RealChuteCanopyNames
                        {
                            canopyName = baseName,
                            capName = snapNames.capName,
                            preDeploymentAnimation = snapNames.preDeploymentAnimation,
                            deploymentAnimation = snapNames.deploymentAnimation,
                            source = "snapshot-base"
                        });
                    }
                }
                ApplyNumbers(canopy, cfg);
                ApplyNumbers(canopy, snap);
                string depState = snap?.GetValue("depState");
                canopy.depState = string.IsNullOrEmpty(depState) ? null : depState.Trim().ToUpperInvariant();
                spec.canopies.Add(canopy);
            }

            ConfigNode configProcedural = FindModule(partConfig, ProceduralChuteModuleName);
            ConfigNode snapshotProcedural = FindModule(snapshotPartNode, ProceduralChuteModuleName);
            spec.hasProceduralChute = configProcedural != null || snapshotProcedural != null;
            spec.textureLibrary = (configProcedural?.GetValue("textureLibrary") ?? string.Empty).Trim();
            if (configProcedural != null)
            {
                ConfigNode[] sizeNodes = configProcedural.GetNodes("SIZE");
                for (int i = 0; i < sizeNodes.Length; i++)
                {
                    // SizeNode's default size is Vector3.one when the node names none.
                    Vector3 size = TryParseVector3(sizeNodes[i].GetValue("size"), out Vector3 v) ? v : Vector3.one;
                    spec.sizes.Add(size);
                }
            }
            if (snapshotProcedural != null)
            {
                if (int.TryParse(snapshotProcedural.GetValue("size"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out int sizeIndex))
                    spec.sizeIndex = sizeIndex;
                spec.originalSizeRead = TryParseVector3(snapshotProcedural.GetValue("originalSize"), out spec.originalSize);
            }
            ReadLookSelection(spec, configProcedural, snapshotProcedural);
            return spec;
        }

        /// <summary>
        /// Ferram's chute (<see cref="FerramChuteRead"/>) as a spec of one canopy, from the part
        /// prefab's module: its names and speeds are the part's own, never the craft's. It aims
        /// the canopy as RealChute does, <c>invertCanopy</c> false being RealChute's reversed one
        /// (<c>RealChuteFAR.FollowDragDirection</c>), and never rescales or retextures it.
        /// </summary>
        internal static RealChuteGhostSpec ReadFerram(object prefabModule)
        {
            var canopy = new RealChuteCanopySpec
            {
                preDeploymentSeconds = (float)FerramChuteRead.ClipSeconds(
                    FerramChuteRead.ReadNumber(prefabModule, FerramChuteRead.SemiDeploymentSpeedName)),
                deploymentSeconds = (float)FerramChuteRead.ClipSeconds(
                    FerramChuteRead.ReadNumber(prefabModule, FerramChuteRead.DeploymentSpeedName)),
            };
            canopy.nameCandidates.Add(new RealChuteCanopyNames
            {
                canopyName = FerramChuteRead.ReadField(prefabModule, FerramChuteRead.CanopyNameName) as string,
                capName = FerramChuteRead.ReadField(prefabModule, FerramChuteRead.CapNameName) as string,
                preDeploymentAnimation =
                    FerramChuteRead.ReadField(prefabModule, FerramChuteRead.SemiDeployedAnimationName) as string,
                deploymentAnimation =
                    FerramChuteRead.ReadField(prefabModule, FerramChuteRead.FullyDeployedAnimationName) as string,
                source = "ferram-prefab"
            });
            var spec = new RealChuteGhostSpec
            {
                reverseOrientation = FerramChuteRead.IsReversed(prefabModule)
            };
            spec.canopies.Add(canopy);
            return spec;
        }

        /// <summary>
        /// The library choices (<c>ProceduralChute</c>): <c>type</c> from the part config (a
        /// KSPField, not persisted), <c>caseId</c> and each <c>CHUTE</c> node's <c>chuteID</c> /
        /// <c>modelID</c> from the snapshot (RealChute's flight OnLoad builds its templates from
        /// the persisted module node only). An unreadable number keeps RealChute's default -1.
        /// </summary>
        private static void ReadLookSelection(RealChuteGhostSpec spec, ConfigNode configProcedural,
            ConfigNode snapshotProcedural)
        {
            string type = configProcedural?.GetValue("type");
            if (type != null) spec.chuteType = type;
            if (snapshotProcedural == null) return;
            spec.caseId = ReadInt(snapshotProcedural, "caseId") ?? -1;
            ConfigNode[] chutes = snapshotProcedural.GetNodes("CHUTE");
            for (int i = 0; i < chutes.Length; i++)
            {
                spec.chuteSelections.Add(new RealChuteChuteSelection
                {
                    chuteId = ReadInt(chutes[i], "chuteID") ?? -1,
                    modelId = ReadInt(chutes[i], "modelID") ?? -1
                });
            }
        }

        private static int? ReadInt(ConfigNode node, string key)
        {
            string raw = node?.GetValue(key);
            if (string.IsNullOrEmpty(raw)) return null;
            return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
                ? v : (int?)null;
        }

        private static RealChuteCanopyNames ReadNames(ConfigNode node, string source)
        {
            // RealChute's Parachute field defaults (Parachute.cs "Fields").
            return new RealChuteCanopyNames
            {
                canopyName = NonEmpty(node.GetValue("parachuteName"), "parachute"),
                capName = NonEmpty(node.GetValue("capName"), "cap"),
                preDeploymentAnimation = NonEmpty(node.GetValue("preDeploymentAnimation"), "semiDeploy"),
                deploymentAnimation = NonEmpty(node.GetValue("deploymentAnimation"), "fullyDeploy"),
                source = source
            };
        }

        private static bool SameNames(List<RealChuteCanopyNames> list, RealChuteCanopyNames names)
        {
            for (int i = 0; i < list.Count; i++)
            {
                RealChuteCanopyNames n = list[i];
                if (n.canopyName == names.canopyName && n.capName == names.capName
                    && n.preDeploymentAnimation == names.preDeploymentAnimation
                    && n.deploymentAnimation == names.deploymentAnimation)
                    return true;
            }
            return false;
        }

        private static void ApplyNumbers(RealChuteCanopySpec canopy, ConfigNode node)
        {
            if (node == null) return;
            canopy.preDeploymentSeconds = ReadFloat(node, "preDeploymentSpeed") ?? canopy.preDeploymentSeconds;
            canopy.deploymentSeconds = ReadFloat(node, "deploymentSpeed") ?? canopy.deploymentSeconds;
            canopy.forcedOrientationDeg = ReadFloat(node, "forcedOrientation") ?? canopy.forcedOrientationDeg;
            canopy.maxRotationDegPerSec = ReadFloat(node, "maxRotation") ?? canopy.maxRotationDegPerSec;
            canopy.deployedDiameter = ReadFloat(node, "deployedDiameter") ?? canopy.deployedDiameter;
            canopy.referenceDiameter = ReadFloat(node, "referenceDiameter") ?? canopy.referenceDiameter;
            if (int.TryParse(node.GetValue("canopyCount"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int c))
                canopy.canopyCount = c;
        }

        /// <summary>
        /// RealChute's canopy rescale from the module's own numbers
        /// (<c>ChuteTemplate.TryUpdateCanopyScaleFromModule</c> / <c>UpdateCanopyScale</c>):
        /// <c>GetDiameter(DeployedArea / canopyCount) / referenceDiameter</c>, in RealChute's own
        /// float arithmetic (<c>RCUtils.GetArea</c> / <c>GetDiameter</c>). NaN when RealChute would
        /// not rescale (<c>referenceDiameter &lt;= 0</c> or <c>canopyCount &lt;= 0</c>).
        /// </summary>
        internal static float CanopyScale(float deployedDiameter, int canopyCount, float referenceDiameter)
        {
            if (referenceDiameter <= 0f || canopyCount <= 0 || float.IsNaN(referenceDiameter))
                return float.NaN;
            float deployedArea = GetArea(deployedDiameter);
            return GetDiameter(deployedArea / canopyCount) / referenceDiameter;
        }

        /// <summary>RCUtils.GetArea: <c>(float)((PI * d * d) / 4d)</c>.</summary>
        internal static float GetArea(float diameter) => (float)((Math.PI * diameter * diameter) / 4d);

        /// <summary>RCUtils.GetDiameter: <c>(float)(Sqrt(area / PI) * 2d)</c>.</summary>
        internal static float GetDiameter(float area) => (float)(Math.Sqrt(area / Math.PI) * 2d);

        /// <summary>
        /// Whether RealChute rescales this canopy from the module numbers: only a part with a
        /// <c>ProceduralChute</c> (which owns the canopy templates) and NO texture library, whose
        /// canopy is RealChute's <c>referenceDiameter</c> rescale (ReStock's patched chutes). A
        /// part with a texture library sizes the library model it swaps in instead
        /// (<c>ChuteTemplate.UpdateCanopy</c>, <see cref="RealChuteLibraryLooks"/>) and leaves a
        /// canopy it does not swap at its prefab size.
        /// </summary>
        internal static bool UsesModuleCanopyScale(bool hasProceduralChute, bool textureLibraryFound,
            float referenceDiameter, int canopyCount)
        {
            return hasProceduralChute && !textureLibraryFound
                && referenceDiameter > 0f && canopyCount > 0;
        }

        /// <summary>
        /// The ghost's case size (<see cref="RealChuteCaseScaleSource"/>): with an initiated
        /// <c>originalSize</c>, RealChute's own <see cref="TryResolveCaseScale"/>. With
        /// <c>originalSize</c> missing or zero (a part RealChute's editor never initiated: a craft
        /// written by something other than the VAB) on a part with several SIZEs, RealChute's
        /// flight <c>Update</c> scales the case to zero and the real part draws nothing; the ghost
        /// draws it instead the way the VAB would initiate it, <c>Scale(prefab model root scale,
        /// SIZE[size])</c> (an unread <c>size</c> is RealChute's default 0), so it never builds a
        /// zero-size case. <see cref="RealChuteCaseScaleSource.None"/> leaves the model alone.
        /// </summary>
        internal static RealChuteCaseScaleSource ResolveCaseScale(RealChuteGhostSpec spec, Vector3 prefabRootScale,
            out Vector3 scale)
        {
            if (TryResolveCaseScale(spec, out scale)) return RealChuteCaseScaleSource.OriginalSize;
            scale = Vector3.one;
            if (spec == null || spec.sizes == null || spec.sizes.Count <= 1) return RealChuteCaseScaleSource.None;
            if (!IsUninitiatedOriginalSize(spec)) return RealChuteCaseScaleSource.None;
            int index = spec.sizeIndex < 0 ? 0 : spec.sizeIndex;
            if (index >= spec.sizes.Count) return RealChuteCaseScaleSource.None;
            Vector3 s = spec.sizes[index];
            scale = new Vector3(prefabRootScale.x * s.x, prefabRootScale.y * s.y, prefabRootScale.z * s.z);
            return RealChuteCaseScaleSource.PrefabRoot;
        }

        /// <summary><c>originalSize</c> unread or zero: the part never went through RealChute's
        /// editor start.</summary>
        internal static bool IsUninitiatedOriginalSize(RealChuteGhostSpec spec)
        {
            if (spec == null || !spec.originalSizeRead) return true;
            Vector3 o = spec.originalSize;
            return o.x == 0f && o.y == 0f && o.z == 0f;
        }

        /// <summary>
        /// RealChute's case size (<c>ProceduralChute.UpdateScale</c>): the part's model root
        /// scale is <c>Scale(originalSize, SIZE[size].size)</c>, applied only when the config has
        /// more than one SIZE. False when RealChute would leave the root alone, the size index is
        /// out of range, or <c>originalSize</c> is unread or zero (a part never initiated).
        /// </summary>
        internal static bool TryResolveCaseScale(RealChuteGhostSpec spec, out Vector3 scale)
        {
            scale = Vector3.one;
            if (spec == null || spec.sizes == null || spec.sizes.Count <= 1) return false;
            if (spec.sizeIndex < 0 || spec.sizeIndex >= spec.sizes.Count) return false;
            if (!spec.originalSizeRead) return false;
            Vector3 o = spec.originalSize;
            if (o.x == 0f && o.y == 0f && o.z == 0f) return false;
            Vector3 s = spec.sizes[spec.sizeIndex];
            scale = new Vector3(o.x * s.x, o.y * s.y, o.z * s.z);
            return true;
        }

        /// <summary>
        /// The seconds one RealChute clip plays for: RealChute sets the clip's
        /// <c>normalizedSpeed</c> to <c>1 / seconds</c>, so the whole clip takes that many
        /// seconds whatever its length, capped at <paramref name="maxSeconds"/> (the ghost's
        /// stage cap). NaN (snap) for a value that is not a positive number.
        /// </summary>
        internal static float StageSeconds(float seconds, float maxSeconds)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds <= 0f)
                return float.NaN;
            return Math.Min(seconds, maxSeconds);
        }

        /// <summary>
        /// The ghost's aim rate for a RealChute canopy: 0 (snap to the airflow every frame).
        /// RealChute's <c>Parachute.FollowDragDirection</c> rate-limits by <c>maxRotation</c> only
        /// while <c>lastRotation</c> is set, and that field is assigned only inside the limited
        /// branch itself (and cleared by <c>Repack</c>), so the limit never engages: the live
        /// canopy points along the airflow every tick.
        /// </summary>
        internal static float AimRateDegPerSec(float maxRotationDegPerSec) => 0f;

        /// <summary>
        /// RealChute's tilt vector for one canopy (<c>Parachute.ForcedVector</c>): the direction
        /// from the part to the canopy's anchor times <c>tan(forcedOrientation)</c>, added to the
        /// drag direction when more than one canopy of the part is open
        /// (<c>RealChuteModule.ManyDeployed</c>, only for a part with several canopies). Zero when
        /// the anchor sits on the part's origin.
        /// </summary>
        internal static Vector3 ForcedVector(Vector3 canopyAnchorWorld, Vector3 partWorld, float forcedOrientationDeg)
        {
            Vector3 follow = canopyAnchorWorld - partWorld;
            float m = (float)Math.Sqrt((double)follow.x * follow.x + (double)follow.y * follow.y + (double)follow.z * follow.z);
            if (!(m > 1e-6f)) return Vector3.zero;
            float length = (float)Math.Tan(forcedOrientationDeg * (Math.PI / 180.0));
            return new Vector3(follow.x / m * length, follow.y / m * length, follow.z / m * length);
        }

        /// <summary>
        /// The world forward RealChute aims a canopy along (<c>Parachute.FollowDragDirection</c>):
        /// <c>LookRotation(±normalize(dragVector + orient))</c>, minus when the module sets
        /// <c>reverseOrientation</c>. <paramref name="dragDirection"/> is RealChute's
        /// <c>dragVector</c> (the unit vector against the part's velocity). False when the sum
        /// is zero (RealChute then leaves the canopy as it is).
        /// </summary>
        internal static bool TryResolveAimForward(Vector3 dragDirection, Vector3 orient, bool reverseOrientation,
            out Vector3 forward)
        {
            Vector3 follow = new Vector3(dragDirection.x + orient.x, dragDirection.y + orient.y, dragDirection.z + orient.z);
            double sq = (double)follow.x * follow.x + (double)follow.y * follow.y + (double)follow.z * follow.z;
            if (!(sq > 0.0) || double.IsInfinity(sq))
            {
                forward = Vector3.zero;
                return false;
            }
            float inv = (float)(1.0 / Math.Sqrt(sq)) * (reverseOrientation ? -1f : 1f);
            forward = new Vector3(follow.x * inv, follow.y * inv, follow.z * inv);
            return true;
        }

        /// <summary>
        /// Below this angle (degrees) between a RealChute canopy's own up and the way it is about
        /// to be aimed, or within it of the opposite way, <c>LookRotation(forward, parachute.up)</c>
        /// has no roll of its own to keep: the roll then comes from the last fraction of a degree
        /// (the fall's angle of attack, RealChute's noise) or from Unity's fallback, on the real
        /// part and on the ghost alike. A library canopy RealChute swaps in starts that way on an
        /// upright fall (its model root takes the old canopy's turn and the canopy is turned
        /// again inside it, so its up points down the part).
        /// </summary>
        internal const double RollUndefinedWithinDeg = 1.0;

        /// <summary>The angle (degrees, 0..180) between a canopy's up and its aim; NaN for a zero or non-finite vector.</summary>
        internal static double AimUpAngleDeg(Vector3 forward, Vector3 up)
        {
            double fm = Math.Sqrt((double)forward.x * forward.x + (double)forward.y * forward.y + (double)forward.z * forward.z);
            double um = Math.Sqrt((double)up.x * up.x + (double)up.y * up.y + (double)up.z * up.z);
            if (!(fm > 1e-9) || !(um > 1e-9) || double.IsInfinity(fm) || double.IsInfinity(um)) return double.NaN;
            double c = ((double)forward.x * up.x + (double)forward.y * up.y + (double)forward.z * up.z) / (fm * um);
            if (c > 1.0) c = 1.0;
            if (c < -1.0) c = -1.0;
            return Math.Acos(c) * (180.0 / Math.PI);
        }

        /// <summary>Whether the aim's roll is undefined (see <see cref="RollUndefinedWithinDeg"/>).</summary>
        internal static bool IsAimRollUndefined(double aimUpAngleDeg)
            => double.IsNaN(aimUpAngleDeg) || aimUpAngleDeg < RollUndefinedWithinDeg
               || aimUpAngleDeg > 180.0 - RollUndefinedWithinDeg;

        /// <summary>Whether the forced tilt applies: a part with several canopies, more than one of them open.</summary>
        internal static bool ForcedTiltApplies(int canopiesOnPart, int openCanopiesOnPart)
            => canopiesOnPart > 1 && openCanopiesOnPart > 1;

        private static ConfigNode FindModule(ConfigNode partNode, string moduleName)
        {
            if (partNode == null) return null;
            ConfigNode[] modules = partNode.GetNodes("MODULE");
            for (int i = 0; i < modules.Length; i++)
            {
                if (string.Equals(modules[i].GetValue("name"), moduleName, StringComparison.Ordinal))
                    return modules[i];
            }
            return null;
        }

        private static string NonEmpty(string value, string fallback)
            => string.IsNullOrEmpty(value) ? fallback : value.Trim();

        private static float? ReadFloat(ConfigNode node, string key)
        {
            string raw = node?.GetValue(key);
            if (string.IsNullOrEmpty(raw)) return null;
            if (!float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v)
                || float.IsNaN(v) || float.IsInfinity(v))
                return null;
            return v;
        }

        private static bool? ReadBool(ConfigNode node, string key)
        {
            string raw = node?.GetValue(key);
            if (string.IsNullOrEmpty(raw)) return null;
            if (bool.TryParse(raw.Trim(), out bool v)) return v;
            return null;
        }

        /// <summary>A Vector3 in either of KSP's written forms: "(x, y, z)", what stock saves for a module's
        /// persistent field (<c>BaseField.GetStringValue</c>, RealChute's <c>originalSize</c>), and "x,y,z",
        /// a config's own.</summary>
        internal static bool TryParseVector3(string raw, out Vector3 value)
        {
            value = Vector3.zero;
            if (string.IsNullOrEmpty(raw)) return false;
            string text = raw.Trim();
            if (text.Length > 1 && text[0] == '(' && text[text.Length - 1] == ')') text = text.Substring(1, text.Length - 2);
            string[] parts = text.Split(',');
            if (parts.Length != 3) return false;
            float[] f = new float[3];
            for (int i = 0; i < 3; i++)
            {
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out f[i])
                    || float.IsNaN(f[i]) || float.IsInfinity(f[i]))
                    return false;
            }
            value = new Vector3(f[0], f[1], f[2]);
            return true;
        }
    }
}
