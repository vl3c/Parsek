using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    public enum SurfaceSituation
    {
        Landed   = 0,
        Splashed = 1
    }

    public struct SurfacePosition
    {
        public string body;
        public double latitude;
        public double longitude;
        public double altitude;
        public Quaternion rotation;
        // Null means "not explicitly annotated". In that case infer from the quaternion itself:
        // default(Quaternion) means "missing", while any concrete value (including identity)
        // means the caller intentionally populated a recorded surface-frame rotation.
        public bool? rotationRecorded;
        public SurfaceSituation situation;
        /// <summary>
        /// The other real ships that stood here at the end when this one touched any of them
        /// (<see cref="StandingShipCapture"/>); null for none and for a recording made before them.
        /// Part of the place on purpose: a recording whose end moves or goes loses them with it.
        /// </summary>
        internal List<StandingShipNote> standingShips;

        public bool HasRecordedRotation => rotationRecorded ?? HasImplicitRecordedRotation(rotation);

        public override string ToString()
        {
            return $"body={body ?? "?"} lat={latitude:F4} lon={longitude:F4} " +
                   $"alt={altitude:F1} sit={situation}";
        }

        public static void SaveInto(ConfigNode node, SurfacePosition pos)
        {
            var ic = CultureInfo.InvariantCulture;
            node.AddValue("body", pos.body ?? "");
            node.AddValue("lat", pos.latitude.ToString("R", ic));
            node.AddValue("lon", pos.longitude.ToString("R", ic));
            node.AddValue("alt", pos.altitude.ToString("R", ic));
            node.AddValue("rotX", pos.rotation.x.ToString("R", ic));
            node.AddValue("rotY", pos.rotation.y.ToString("R", ic));
            node.AddValue("rotZ", pos.rotation.z.ToString("R", ic));
            node.AddValue("rotW", pos.rotation.w.ToString("R", ic));
            node.AddValue("rotationRecorded", pos.HasRecordedRotation.ToString());
            node.AddValue("situation", ((int)pos.situation).ToString(ic));
            StandingShipNotes.SaveInto(node, pos.standingShips);
        }

        public static SurfacePosition LoadFrom(ConfigNode node)
        {
            var inv = NumberStyles.Float;
            var ic = CultureInfo.InvariantCulture;
            var pos = new SurfacePosition();
            bool hasRotationFields = node.HasValue("rotX")
                || node.HasValue("rotY")
                || node.HasValue("rotZ")
                || node.HasValue("rotW");
            pos.body = node.GetValue("body") ?? "Kerbin";
            double.TryParse(node.GetValue("lat"), inv, ic, out pos.latitude);
            double.TryParse(node.GetValue("lon"), inv, ic, out pos.longitude);
            double.TryParse(node.GetValue("alt"), inv, ic, out pos.altitude);
            float rx = 0, ry = 0, rz = 0, rw = 1;  // default to identity quaternion
            float.TryParse(node.GetValue("rotX"), inv, ic, out rx);
            float.TryParse(node.GetValue("rotY"), inv, ic, out ry);
            float.TryParse(node.GetValue("rotZ"), inv, ic, out rz);
            if (!float.TryParse(node.GetValue("rotW"), inv, ic, out rw))
                rw = 1;  // preserve identity if only rotW fails to parse
            pos.rotation = new Quaternion(rx, ry, rz, rw);
            bool rotationRecorded;
            if (bool.TryParse(node.GetValue("rotationRecorded"), out rotationRecorded))
                pos.rotationRecorded = rotationRecorded;
            else
                pos.rotationRecorded = hasRotationFields ? (bool?)true : false;
            int sitInt;
            if (int.TryParse(node.GetValue("situation"), NumberStyles.Integer, ic, out sitInt)
                && Enum.IsDefined(typeof(SurfaceSituation), sitInt))
                pos.situation = (SurfaceSituation)sitInt;
            pos.standingShips = StandingShipNotes.LoadFrom(node);
            return pos;
        }

        private static bool HasImplicitRecordedRotation(Quaternion rotation)
        {
            return rotation.x != 0f || rotation.y != 0f || rotation.z != 0f || rotation.w != 0f;
        }
    }
}
