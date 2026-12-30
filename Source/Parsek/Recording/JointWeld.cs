using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A weld of two docked ships by the mod Dock Rotate or Konstruction, told apart from a separation.
    /// Dock Rotate
    /// (<c>JointWelder.doWeld</c>, read from 1.12.1.57) hangs the part behind one port straight on
    /// the part in front of the other, builds its joint again, which fires stock's joint break, and
    /// then lets both ports die. Recorded as it looks, the replay would hide everything behind the
    /// ports and blow both ports up. The mod does each step inside one call, so what those calls
    /// raise is known by the call (<see cref="Patches.DockRotateWeldJointsPatch"/>,
    /// <see cref="Patches.DockRotateWeldPortPatch"/>).
    ///
    /// Konstruction does the whole weld in one call (<c>ModuleWeldablePort.PerformWeld</c>, read from
    /// 112.0.1; <see cref="Patches.KonstructionWeldPatch"/>). It also moves the part behind the second
    /// port, with everything beyond it, up to the first ship by the thickness of the two ports. That
    /// way is recorded as a slide (<see cref="JointTurn.WeldSlideIndex"/>). Its ports really do
    /// explode, with a small blast, and are recorded so.
    /// </summary>
    internal static class JointWeld
    {
        internal const string Tag = "JointWeld";

        private static bool hangsAgain;
        private static uint portPid;

        /// <summary>The mod builds the joint of the welded parts again: a break now parts nothing.</summary>
        internal static bool HangsAgain => hangsAgain;

        internal static void BeginHangAgain() => hangsAgain = true;

        internal static void EndHangAgain() => hangsAgain = false;

        /// <summary>The mod removes this docking port, which the weld has left without a purpose.</summary>
        internal static void BeginRemovePort(uint partPersistentId) => portPid = partPersistentId;

        internal static void EndRemovePort() => portPid = 0;

        /// <summary>
        /// The event for a part that dies: a port the weld removes is gone without an explosion,
        /// every other part keeps <paramref name="deathType"/>.
        /// </summary>
        internal static PartEventType DeathEvent(uint partPersistentId, PartEventType deathType)
            => portPid != 0 && partPersistentId == portPid ? PartEventType.InventoryPartRemoved : deathType;

        /// <summary>
        /// The welded half stands straight on the other from now on, closer by the two ports: on the
        /// replay it changes the part it hangs by, like an arm that walks. The port that held it is
        /// still in its body of parts until the mod removes it. Poses are the ship's own
        /// (<c>Part.orgPos</c> / <c>orgRot</c>), which the mod has moved by now.
        /// </summary>
        internal static DockedEndSwitch Closed(uint holdingPid, uint onPid, uint portPid,
            Vector3 onPos, Quaternion onRot, Vector3 holdingPos, Quaternion holdingRot)
        {
            var closed = new DockedEndSwitch { HoldingPid = holdingPid, OnPid = onPid, ReleasedPid = portPid };
            DockedEndSwitch.RelativePose(onPos, onRot, holdingPos, holdingRot, out closed.Pos, out closed.Rot);
            return closed;
        }

        /// <summary>A shorter way is no slide: the game keeps part positions to about a millimetre.</summary>
        internal const float MinSlideMetres = 0.005f;

        private static Part slidingPart;
        private static uint slidePortPid;
        private static Vector3 slideStart;
        private static Vector3 slideAxis;

        /// <summary>Konstruction starts to weld <paramref name="moved"/>, which hangs on
        /// <paramref name="port"/>, to the ship that has <paramref name="farPort"/>.</summary>
        internal static void BeginWeld(Part moved, Part port, Part farPort)
        {
            hangsAgain = true;
            slidingPart = moved;
            slidePortPid = port.persistentId;
            slideStart = moved.transform.position;
            slideAxis = (farPort.transform.position - port.transform.position).normalized;
        }

        internal static void EndWeld()
        {
            hangsAgain = false;
            slidingPart = null;
            slidePortPid = 0;
        }

        /// <summary>
        /// Called by the recorder that has the ship, for each part that dies: with the second port of a
        /// weld, which dies after the mod moved the half behind it, it writes how far that half moved.
        /// </summary>
        internal static void RecordSlide(Part dying, List<PartEvent> events, double ut)
        {
            if (slidePortPid != 0 && dying.persistentId == slidePortPid) RecordSlideCore(events, ut);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RecordSlideCore(List<PartEvent> events, double ut)
        {
            slidePortPid = 0;
            if (slidingPart == null) return;
            // One call, one frame: neither the ship nor the origin of the scene moved in between.
            float metres = Vector3.Dot(slidingPart.transform.position - slideStart, slideAxis);
            AddSlide(events, slidingPart.persistentId, slidingPart.partInfo?.name, metres, ut);
        }

        internal static void AddSlide(List<PartEvent> events, uint partPid, string partName, float metres, double ut)
        {
            bool slid = metres >= MinSlideMetres;
            ParsekLog.Info(Tag, $"Welded: part '{partName}' pid={partPid} moved up by "
                + metres.ToString("F3", CultureInfo.InvariantCulture) + " m" + (slid ? "" : ", not recorded"));
            if (!slid) return;
            events.Add(Slide(PartEventType.RoboticMotionStarted, partPid, partName, 0f, ut));
            events.Add(Slide(PartEventType.RoboticMotionStopped, partPid, partName, metres, ut));
        }

        private static PartEvent Slide(PartEventType type, uint partPid, string partName, float metres, double ut)
            => new PartEvent
            {
                ut = ut,
                partPersistentId = partPid,
                eventType = type,
                partName = partName,
                value = metres,
                moduleIndex = JointTurn.WeldSlideIndex,
            };

        internal static void LogBreakSkipped(string recorderTag, uint childPid, uint vesselPid)
            => ParsekLog.Info(Tag, $"{recorderTag}: joint of part pid={childPid} on vessel pid={vesselPid} is built " +
                "again by a weld, no separation recorded");
    }
}
