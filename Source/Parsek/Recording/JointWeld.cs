using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A weld of two docked ships by the mod Dock Rotate, told apart from a separation. The mod
    /// (<c>JointWelder.doWeld</c>, read from 1.12.1.57) hangs the part behind one port straight on
    /// the part in front of the other, builds its joint again, which fires stock's joint break, and
    /// then lets both ports die. Recorded as it looks, the replay would hide everything behind the
    /// ports and blow both ports up. The mod does each step inside one call, so what those calls
    /// raise is known by the call (<see cref="Patches.DockRotateWeldJointsPatch"/>,
    /// <see cref="Patches.DockRotateWeldPortPatch"/>).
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

        internal static void LogBreakSkipped(string recorderTag, uint childPid, uint vesselPid)
            => ParsekLog.Info(Tag, $"{recorderTag}: joint of part pid={childPid} on vessel pid={vesselPid} is built " +
                "again by a weld, no separation recorded");
    }
}
