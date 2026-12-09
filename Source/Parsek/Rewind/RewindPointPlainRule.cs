using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Owner ruling R10 (design-recorder-format-step.md 8.6.3, re-traced in 8.6.4): a Re-Fly
    /// point whose slots name a recording of an older layout is written as a plain
    /// <c>.sfs</c>, so a build before the compressed points keeps it open exactly as it keeps
    /// any plain point. Pure: reads only the slots' origin recording ids
    /// (<c>RewindPointAuthor.SlotOriginRecordingIds</c>) and the layout resolver the authoring
    /// site captured at the split. It takes the ids, not the point, so it stays out of the
    /// architecture type knot the rewind point types sit in.
    /// </summary>
    internal static class RewindPointPlainRule
    {
        /// <summary>A slot names a recording whose layout is below the current one.</summary>
        internal const string ReasonOldLayoutSlot = "old-layout-slot";

        /// <summary>A slot names no recording, or one the resolver does not know.</summary>
        internal const string ReasonUnresolvedSlot = "unresolved-slot";

        /// <summary>
        /// True (write the point plain) when any of the point's slots, a disabled one included
        /// (one id per <c>ChildSlots</c> entry, in list order), has an empty origin recording
        /// id, an id <paramref name="slotLayoutOf"/> cannot resolve, or an id whose layout is
        /// below <see cref="RecordingSchema.CurrentRecordingFormatVersion"/>. A null id list
        /// (no point) or a null resolver resolves nothing and reads plain: a plain point works
        /// on every build, so the safe side costs bytes, never a point. Names the first slot that decided it: its reason (<see cref="ReasonOldLayoutSlot"/>
        /// or <see cref="ReasonUnresolvedSlot"/>), its list position (-1 when no slot decided
        /// it) and its origin recording id.
        /// </summary>
        internal static bool MustWritePlain(
            IList<string> slotRecordingIds, Func<string, int?> slotLayoutOf,
            out string reason, out int slotIndex, out string recordingId)
        {
            reason = null;
            slotIndex = -1;
            recordingId = null;
            if (slotRecordingIds == null || slotLayoutOf == null)
            {
                reason = ReasonUnresolvedSlot;
                return true;
            }
            for (int i = 0; i < slotRecordingIds.Count; i++)
            {
                string recId = slotRecordingIds[i];
                int? layout = string.IsNullOrEmpty(recId) ? null : slotLayoutOf(recId);
                if (!layout.HasValue)
                {
                    reason = ReasonUnresolvedSlot;
                    slotIndex = i;
                    recordingId = recId;
                    return true;
                }
                if (layout.Value < RecordingSchema.CurrentRecordingFormatVersion)
                {
                    reason = ReasonOldLayoutSlot;
                    slotIndex = i;
                    recordingId = recId;
                    return true;
                }
            }
            return false;
        }
    }
}
