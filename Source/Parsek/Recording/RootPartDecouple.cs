using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The guard for a Decoupled event whose part is the ghost snapshot's ROOT part. The root has
    /// no parent, so it can never separate from its own vessel; such an event is a false joint
    /// break the recorder wrote before it learned to skip them (KSP destroys the root's autostrut
    /// and same-vessel docking joints, firing <c>onPartJointBreak</c> with the root as the child,
    /// on every unpack, staging and undock). Recorded data is immutable, so every reader that
    /// would act on a Decoupled event skips this shape instead: applied, it hides the whole ghost
    /// (the subtree under the root is every part). Pure: ConfigNode reads only.
    /// </summary>
    internal static class RootPartDecouple
    {
        /// <summary>
        /// The persistentId of the snapshot's root part: the PART the vessel node's <c>root</c>
        /// index names (0 when the key is missing or out of range, as the ghost builder reads it).
        /// False for a null node, a node with no PART, or a root part with no non-zero persistentId.
        /// </summary>
        internal static bool TryReadSnapshotRootPartPid(ConfigNode snapshot, out uint rootPid)
        {
            rootPid = 0u;
            if (snapshot == null) return false;
            ConfigNode[] parts = snapshot.GetNodes("PART");
            if (parts == null || parts.Length == 0) return false;

            int rootIndex = 0;
            string rootIndexRaw = snapshot.GetValue("root");
            if (!string.IsNullOrEmpty(rootIndexRaw)
                && !int.TryParse(rootIndexRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out rootIndex))
                rootIndex = 0;
            if (rootIndex < 0 || rootIndex >= parts.Length) rootIndex = 0;

            ConfigNode rootPart = parts[rootIndex];
            string pidRaw = rootPart?.GetValue("persistentId");
            return pidRaw != null
                && uint.TryParse(pidRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out rootPid)
                && rootPid != 0u;
        }

        /// <summary>The snapshot's root part pid, or 0 when it cannot be read.</summary>
        internal static uint ReadSnapshotRootPartPid(ConfigNode snapshot)
            => TryReadSnapshotRootPartPid(snapshot, out uint pid) ? pid : 0u;

        /// <summary>
        /// True for a Decoupled event on the root part <paramref name="rootPid"/> (0 = unknown root:
        /// never true, so a ghost without a readable snapshot keeps the old behaviour).
        /// </summary>
        internal static bool IsRootPartDecoupled(PartEventType eventType, uint partPid, uint rootPid)
            => eventType == PartEventType.Decoupled && rootPid != 0u && partPid == rootPid;

        /// <inheritdoc cref="IsRootPartDecoupled(PartEventType, uint, uint)"/>
        internal static bool IsRootPartDecoupled(PartEvent evt, uint rootPid)
            => IsRootPartDecoupled(evt.eventType, evt.partPersistentId, rootPid);

        /// <summary>
        /// The root part pid of the snapshot a recording's ghost is built from (the recording-start
        /// ghost snapshot, else the vessel snapshot); 0 when neither has a readable root.
        /// </summary>
        internal static uint ReadRecordingRootPartPid(Recording rec)
        {
            if (rec == null) return 0u;
            return ReadSnapshotRootPartPid(rec.GhostVisualSnapshot ?? rec.VesselSnapshot);
        }
    }
}
