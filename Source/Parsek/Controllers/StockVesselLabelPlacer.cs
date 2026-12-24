using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Stock places its flight labels (the name and distance beside a nearby ship) in
    /// VesselLabels.LateUpdate with the main camera of that moment. A picture then drawn from
    /// another place has them at the wrong spots, so the same per-label step runs once more for
    /// the camera as it stands: <c>ProcessLabel(BaseLabel, Vessel, ITargetable, Vector3)</c> with
    /// the arguments stock's own loop passes (decompiled, KSP 1.12.5). Stock's LateUpdate itself
    /// is not called again, because it reads the F4 key.
    /// </summary>
    internal sealed class StockVesselLabelPlacer
    {
        private delegate void ProcessLabelCall(VesselLabels owner, BaseLabel label, Vessel active,
            ITargetable target, Vector3 activePosition);

        private bool resolved;
        private FieldInfo labelsField;
        private ProcessLabelCall processLabel;

        internal void PlaceForCurrentCamera()
        {
            if (!GameSettings.FLT_VESSEL_LABELS) return;
            VesselLabels owner = VesselLabels.Instance;
            if (owner == null || !Resolve()) return;
            var labels = labelsField.GetValue(owner) as List<BaseLabel>;
            if (labels == null) return;
            Vessel active = FlightGlobals.ActiveVessel;
            ITargetable target = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            Vector3 activePosition = active != null ? active.transform.position : Vector3.zero;
            for (int i = 0; i < labels.Count; i++)
                processLabel(owner, labels[i], active, target, activePosition);
        }

        private bool Resolve()
        {
            if (!resolved)
            {
                resolved = true;
                labelsField = AccessTools.DeclaredField(typeof(VesselLabels), "labels");
                MethodInfo method = AccessTools.DeclaredMethod(typeof(VesselLabels), "ProcessLabel",
                    new[] { typeof(BaseLabel), typeof(Vessel), typeof(ITargetable), typeof(Vector3) });
                if (method != null)
                    processLabel = (ProcessLabelCall)Delegate.CreateDelegate(typeof(ProcessLabelCall), method);
                if (labelsField == null || processLabel == null)
                    ParsekLog.Warn("CameraFollow", "Stock ship labels cannot be placed for a mounted camera view: labels="
                        + (labelsField != null) + " step=" + (processLabel != null));
            }
            return labelsField != null && processLabel != null;
        }
    }
}
