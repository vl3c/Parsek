using System;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// An arm that walks: docked at both ends, it lets go of one, and from then on it hangs by the
    /// other. DockingFunctions (IR ConnectionSystem's library) does that inside ONE vessel: it turns
    /// the arm's part tree round and re-attaches it by the end that still holds, so nothing splits
    /// and no stock docking event fires. Every joint of the arm keeps its recorded angle, but the
    /// angles now move the OTHER end, while a ghost still hangs the arm where its snapshot did.
    ///
    /// <para>The recorder writes one <see cref="PartEventType.DockedEndSwitched"/>: the part that
    /// holds from now on, and in the event's text the part it holds on to, the part that let go, and
    /// how the holding part stands on the held one. Playback then shifts the whole arm rigidly after
    /// every joint write, so that the holding part stays there
    /// (<c>GhostPlaybackLogic.DockedEnds</c>).</para>
    /// Pure: Unity math is only used as data (headless-safe).
    /// </summary>
    internal struct DockedEndSwitch
    {
        /// <summary>The arm's part that holds from now on (the new top of the arm's part tree).</summary>
        internal uint HoldingPid;
        /// <summary>The part it holds on to.</summary>
        internal uint OnPid;
        /// <summary>The arm's part that let go (the top of the arm's part tree until now).</summary>
        internal uint ReleasedPid;
        /// <summary>The holding part's pose in the frame of the part it holds on to.</summary>
        internal Vector3 Pos;
        internal Quaternion Rot;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>
        /// The event. <c>partName</c> carries the details: a part event has no other text, and it is
        /// kept, split, re-timed and handed on like every other one. No ',', ':' or '#', which are the
        /// separators of the optimizer's seed list line.
        /// </summary>
        internal PartEvent ToEvent(double ut)
        {
            return new PartEvent
            {
                ut = ut,
                partPersistentId = HoldingPid,
                eventType = PartEventType.DockedEndSwitched,
                partName = "on=" + OnPid.ToString(ic) + ";released=" + ReleasedPid.ToString(ic)
                    + ";pos=" + F(Pos.x) + "/" + F(Pos.y) + "/" + F(Pos.z)
                    + ";rot=" + F(Rot.x) + "/" + F(Rot.y) + "/" + F(Rot.z) + "/" + F(Rot.w),
            };
        }

        internal static bool TryParse(PartEvent evt, out DockedEndSwitch s)
        {
            s = default(DockedEndSwitch);
            if (evt.eventType != PartEventType.DockedEndSwitched || evt.partPersistentId == 0
                || string.IsNullOrEmpty(evt.partName)) return false;
            s.HoldingPid = evt.partPersistentId;
            float[] pos = null, rot = null;
            string[] fields = evt.partName.Split(';');
            for (int i = 0; i < fields.Length; i++)
            {
                int eq = fields[i].IndexOf('=');
                if (eq <= 0) continue;
                string value = fields[i].Substring(eq + 1);
                switch (fields[i].Substring(0, eq))
                {
                    case "on": uint.TryParse(value, NumberStyles.Integer, ic, out s.OnPid); break;
                    case "released": uint.TryParse(value, NumberStyles.Integer, ic, out s.ReleasedPid); break;
                    case "pos": pos = Floats(value, 3); break;
                    case "rot": rot = Floats(value, 4); break;
                }
            }
            if (s.OnPid == 0 || s.ReleasedPid == 0 || pos == null || rot == null) return false;
            float norm = (float)Math.Sqrt(rot[0] * rot[0] + rot[1] * rot[1] + rot[2] * rot[2] + rot[3] * rot[3]);
            if (!(norm > 0.9f && norm < 1.1f)) return false;
            s.Pos = new Vector3(pos[0], pos[1], pos[2]);
            s.Rot = new Quaternion(rot[0] / norm, rot[1] / norm, rot[2] / norm, rot[3] / norm);
            return true;
        }

        /// <summary>
        /// The pose of a part in another's frame, from the two poses in the vessel's own
        /// (<c>Part.orgPos</c> / <c>orgRot</c>, which the mod keeps current as its joints move).
        /// </summary>
        internal static void RelativePose(Vector3 onPos, Quaternion onRot, Vector3 partPos, Quaternion partRot,
            out Vector3 pos, out Quaternion rot)
        {
            var inverse = new Quaternion(-onRot.x, -onRot.y, -onRot.z, onRot.w);
            pos = inverse * (partPos - onPos);
            rot = inverse * partRot;
        }

        private static string F(float v) => v.ToString("0.######", ic);

        private static float[] Floats(string value, int count)
        {
            string[] raw = value.Split('/');
            if (raw.Length != count) return null;
            var parsed = new float[count];
            for (int i = 0; i < count; i++)
                if (!float.TryParse(raw[i], NumberStyles.Float, ic, out parsed[i])
                    || float.IsNaN(parsed[i]) || float.IsInfinity(parsed[i])) return null;
            return parsed;
        }
    }

    /// <summary>
    /// The vessel on which <c>DockingHelper.UndockVessels</c> is running. In that call the mod breaks
    /// the attach joint of an arm's part and hangs the arm on its other end: a joint break, but no
    /// part leaves the vessel. A real undock breaks its joint later, at the end of the frame.
    /// </summary>
    internal static class DockedEndSwitchCall
    {
        private static uint runningVesselPid;

        internal static void Begin(uint vesselPid) => runningVesselPid = vesselPid;
        internal static void End() => runningVesselPid = 0;
        internal static bool IsRunningOn(uint vesselPid) => vesselPid != 0 && runningVesselPid == vesselPid;

        internal static void LogJointBreakSkipped(string tag, uint childPid, uint vesselPid)
        {
            ParsekLog.Verbose(tag, "Joint break of part pid=" + childPid.ToString(CultureInfo.InvariantCulture)
                + " on vessel pid=" + vesselPid.ToString(CultureInfo.InvariantCulture)
                + " skipped: a docked arm is changing the end it hangs by, no part leaves the vessel");
        }
    }
}
