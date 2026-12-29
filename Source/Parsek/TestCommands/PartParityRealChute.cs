using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The live RealChute reads and writes of the part parity sweep's canopy cases (design
    /// D.4 for RealChute, todo REALCHUTE-SUPPORT), by reflection with no reference to the
    /// RealChute assembly. RealChute 1.4.10.1 (<c>RealChuteModule.cs</c>, <c>Parachute.cs</c>):
    /// the module's public <c>parachutes</c> list holds one <c>Parachute</c> per canopy, whose
    /// public <c>PreDeploy()</c> opens the canopy to its semi pose and whose public float
    /// <c>deploymentAlt</c> is the true altitude at or under which RealChute's own
    /// <c>UpdateParachute</c> opens a pre-deployed canopy fully. The module runs
    /// <c>UpdateParachute</c> on every canopy each physics frame only while its public bools
    /// read <c>staged</c> true, <c>armed</c> false and <c>wait</c> false; the press sets those
    /// three, which skips RealChute's ElectricCharge wait (the case part carries none) the way
    /// a charged, staged and disarmed module stands after its own <c>CheckForWait</c>.
    /// Ferram's <c>RealChuteFAR</c> (<see cref="FerramChuteRead"/>) is its own canopy 0: the same
    /// <c>PreDeploy()</c>, <c>staged</c> and <c>armed</c>, no <c>wait</c>, and the canopy's name and
    /// height under its own field names.
    /// A stock install has neither module, so nothing here runs there.
    /// </summary>
    internal static class PartParityRealChute
    {
        private const BindingFlags InstanceMembers =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        internal const string FieldStaged = "staged";
        internal const string FieldArmed = "armed";
        internal const string FieldWait = "wait";
        internal const string FieldReverseOrientation = "reverseOrientation";
        internal const string CanopyFieldDeploymentAlt = "deploymentAlt";
        internal const string CanopyFieldParachuteName = "parachuteName";

        /// <summary>The part's RealChute module (the poller's own lookup); null for none.</summary>
        internal static PartModule ModuleOf(Part part) => PartStatePoller.FindRealChuteModule(part);

        /// <summary>Canopy <paramref name="index"/> of a live module; null with a reason when
        /// the list or the canopy cannot be read.</summary>
        internal static object Canopy(object module, int index, out string failure)
        {
            failure = null;
            if (module == null) { failure = "no RealChuteModule"; return null; }
            if (IsFerram(module) && index == 0) return module;
            FieldInfo f = module.GetType().GetField(RealChuteLiveRead.CanopyListFieldName, InstanceMembers);
            IList list = f != null ? f.GetValue(module) as IList : null;
            if (list == null) { failure = "canopy list unreadable"; return null; }
            if (index < 0 || index >= list.Count)
            {
                failure = "canopy " + index.ToString(CultureInfo.InvariantCulture) + " of " +
                          list.Count.ToString(CultureInfo.InvariantCulture);
                return null;
            }
            object canopy = list[index];
            if (canopy == null) failure = "canopy " + index.ToString(CultureInfo.InvariantCulture) + " is null";
            return canopy;
        }

        /// <summary>The canopy's <c>depState</c> (RealChute keeps it in step with its state);
        /// null when unreadable.</summary>
        internal static string CanopyState(Part part, int index)
        {
            var states = new System.Collections.Generic.List<string>();
            if (!RealChuteLiveRead.TryReadCanopyStates(ModuleOf(part), states, out _)) return null;
            return index >= 0 && index < states.Count ? states[index] : null;
        }

        /// <summary>
        /// The canopy case's press: canopy <paramref name="index"/>'s own <c>PreDeploy()</c>,
        /// then the module's <c>staged = true</c>, <c>armed = false</c>, <c>wait = false</c>, so
        /// RealChute's FixedUpdate drives the canopy from here (drag, aim, full at its
        /// <c>deploymentAlt</c>). <see cref="PartParityStateRules.ActionInvoked"/> or the
        /// missing / threw result with a detail.
        /// </summary>
        internal static string PressPreDeploy(Part part, int index, out string detail)
        {
            detail = null;
            PartModule module = ModuleOf(part);
            object canopy = Canopy(module, index, out string failure);
            if (canopy == null) { detail = failure; return PartParityStateRules.ActionMissing; }
            MethodInfo pre = canopy.GetType().GetMethod(PartParityStateRules.ActionPreDeploy,
                InstanceMembers, null, Type.EmptyTypes, null);
            if (pre == null) { detail = "no Parachute.PreDeploy()"; return PartParityStateRules.ActionMissing; }
            try
            {
                pre.Invoke(canopy, null);
                if (!SetField(module, FieldStaged, true) || !SetField(module, FieldArmed, false)
                    || (!IsFerram(module) && !SetField(module, FieldWait, false)))
                {
                    detail = "RealChuteModule staged / armed / wait not writable";
                    return PartParityStateRules.ActionMissing;
                }
                return PartParityStateRules.ActionInvoked;
            }
            catch (Exception ex)
            {
                Exception inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                detail = inner.GetType().Name + ": " + inner.Message;
                return PartParityStateRules.ActionThrew;
            }
        }

        /// <summary>
        /// Both sides' open canopy at the capture frame, in the real part's frame (todo
        /// REALCHUTE-OPEN-CANOPY-PARITY): where it sits, its size and axes, how far the real part's
        /// clips have played and the ghost's own stage poses. Read-only.
        /// </summary>
        internal static void LogCanopyPoses(string caseId, Part part, int index, ParachuteGhostInfo ghost)
        {
            object canopyObj = Canopy(ModuleOf(part), index, out _);
            string name = CanopyName(canopyObj);
            Transform real = string.IsNullOrEmpty(name) ? null : part.FindModelTransform(name);
            var clips = new StringBuilder();
            foreach (Animation anim in part.GetComponentsInChildren<Animation>(true))
                foreach (AnimationState s in anim)
                    if (s.enabled || s.normalizedTime != 0f)
                        clips.Append(' ').Append(s.name).Append('@').Append(s.normalizedTime.ToString("0.000", CultureInfo.InvariantCulture))
                            .Append(s.enabled ? "" : "(off)");
            string stages = ghost == null ? "none"
                : $"shown={ghost.shownStage} semiPos={V(ghost.semiDeployedCanopyPos)} semiScale={V(ghost.semiDeployedCanopyScale)} " +
                  $"fullPos={V(ghost.deployedCanopyPos)} fullScale={V(ghost.deployedCanopyScale)}";
            ParsekLog.Info(PartParitySweepRunner.Tag,
                $"case {caseId}: RealChute canopy poses canopy={index.ToString(CultureInfo.InvariantCulture)} transform={name ?? "none"} " +
                $"real=[{Pose(part.transform, real)}] ghost=[{Pose(part.transform, ghost?.canopyTransform)}] " +
                $"realClips=[{clips.ToString().Trim()}] ghostStages=[{stages}]");
        }

        private static string Pose(Transform part, Transform canopy)
        {
            if (canopy == null) return "none";
            string parent = canopy.parent != null
                ? $" parent={canopy.parent.name} parentPos={V(part.InverseTransformPoint(canopy.parent.position))} parentScale={V(canopy.parent.lossyScale)}" : "";
            return $"pos={V(part.InverseTransformPoint(canopy.position))} localPos={V(canopy.localPosition)} " +
                $"localScale={V(canopy.localScale)} worldScale={V(canopy.lossyScale)} " +
                $"up={V(part.InverseTransformDirection(canopy.up))} forward={V(part.InverseTransformDirection(canopy.forward))}{parent}";
        }

        private static string V(Vector3 v)
            => string.Format(CultureInfo.InvariantCulture, "({0:0.0000},{1:0.0000},{2:0.0000})", v.x, v.y, v.z);

        private static bool IsFerram(object owner) => FerramChuteRead.IsModuleType(owner?.GetType());

        /// <summary>The field holding the height a canopy opens fully at.</summary>
        internal static string DeployAltitudeField(object canopy)
            => IsFerram(canopy) ? FerramChuteRead.DeployAltitudeName : CanopyFieldDeploymentAlt;

        /// <summary>The canopy's transform name; null when unreadable.</summary>
        internal static string CanopyName(object canopy)
            => ReadString(canopy, IsFerram(canopy) ? FerramChuteRead.CanopyNameName : CanopyFieldParachuteName);

        /// <summary>The module points its canopies along the airflow instead of against it.</summary>
        internal static bool IsReversed(object module)
            => IsFerram(module) ? FerramChuteRead.IsReversed(module) : ReadBool(module, FieldReverseOrientation);

        /// <summary>Reads a canopy's float field; NaN when unreadable.</summary>
        internal static float ReadFloat(object owner, string name)
        {
            FieldInfo f = owner?.GetType().GetField(name, InstanceMembers);
            return f != null && f.FieldType == typeof(float) ? (float)f.GetValue(owner) : float.NaN;
        }

        /// <summary>Reads a string field; null when unreadable.</summary>
        internal static string ReadString(object owner, string name)
        {
            FieldInfo f = owner?.GetType().GetField(name, InstanceMembers);
            return f != null && f.FieldType == typeof(string) ? (string)f.GetValue(owner) : null;
        }

        /// <summary>Reads a bool field; false when unreadable.</summary>
        internal static bool ReadBool(object owner, string name)
        {
            FieldInfo f = owner?.GetType().GetField(name, InstanceMembers);
            return f != null && f.FieldType == typeof(bool) && (bool)f.GetValue(owner);
        }

        /// <summary>Writes a field of the field's own type; false when it is missing or of
        /// another type.</summary>
        internal static bool SetField(object owner, string name, object value)
        {
            FieldInfo f = owner?.GetType().GetField(name, InstanceMembers);
            if (f == null || value == null || f.FieldType != value.GetType()) return false;
            f.SetValue(owner, value);
            return true;
        }
    }
}
