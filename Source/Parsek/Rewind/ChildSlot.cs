using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// A controllable slot captured by a <see cref="RewindPoint"/> at a
    /// multi-controllable split (design doc section 5.2).
    ///
    /// The slot carries the origin recording id that was spawned at split time;
    /// <see cref="EffectiveRecordingId"/> walks forward through
    /// <see cref="RecordingSupersedeRelation"/> entries to find the currently
    /// effective recording for this slot.
    /// </summary>
    public class ChildSlot
    {
        /// <summary>Zero-based position within the parent <see cref="RewindPoint.ChildSlots"/>.</summary>
        public int SlotIndex;

        /// <summary>Immutable: the recording originally created for this slot at split time.</summary>
        public string OriginChildRecordingId;

        /// <summary>
        /// True if the slot is considered controllable (has a command module or is an
        /// EVA kerbal). The slot is always "Controllable" in v1 because only controllable
        /// entities produce child slots; the field is reserved for future classifier churn.
        /// </summary>
        public bool Controllable = true;

        /// <summary>
        /// True if the Rewind button for this slot must be grayed out. Set when the
        /// split-time PidSlotMap lookup fails for this slot (design section 6.1 partial
        /// map failure) or when loader sanity checks fail at invocation time.
        /// </summary>
        public bool Disabled;

        /// <summary>
        /// Human-readable disable reason shown in the UI tooltip (null when
        /// <see cref="Disabled"/> is false).
        /// </summary>
        public string DisabledReason;

        /// <summary>
        /// True when a default-excluded stable slot was stashed into Unfinished
        /// Flights: by the player's Stash button of 1.0.5 and older, or by the
        /// StashSlot test command. Stash opens the slot by demoting its
        /// effective tip recording to CommittedProvisional; this bit is the
        /// monotonic re-stash guard. Recovered, docked/merged, boarded, and
        /// downstream-branch outcomes still use the classifier's normal
        /// closed-path rules. Open/closed itself is read from the slot's
        /// effective tip MergeState, not from a slot bit.
        /// </summary>
        public bool Stashed;

        /// <summary>
        /// ISO-8601 UTC timestamp for the Stash action. Diagnostic only;
        /// null when <see cref="Stashed"/> is false.
        /// </summary>
        public string StashedRealTime;

        /// <summary>
        /// True once this slot was sealed: the player pressed Seal, or a Re-Fly merge sealed it
        /// by itself. A slot whose ship ended safely is already closed, so there the seal
        /// changes no MergeState: this bit is what records it, and it ends the offer of
        /// Fly for good. Written only through <see cref="UnfinishedFlightSealHandler.MarkSealedForGood"/>,
        /// because one ship can hold a slot in several rewind points. It never says whether the
        /// slot is open; that is read from the slot's effective tip MergeState.
        /// </summary>
        public bool SealedForGood;

        private const string NodeName = "CHILD_SLOT";

        /// <summary>Appends a <c>CHILD_SLOT</c> child node to the given parent ConfigNode.</summary>
        public void SaveInto(ConfigNode parent)
        {
            if (parent == null) throw new ArgumentNullException(nameof(parent));
            var ic = CultureInfo.InvariantCulture;
            ConfigNode node = parent.AddNode(NodeName);
            node.AddValue("slotIndex", SlotIndex.ToString(ic));
            node.AddValue("originChildRecordingId", OriginChildRecordingId ?? "");
            node.AddValue("controllable", Controllable.ToString());
            if (Disabled)
                node.AddValue("disabled", Disabled.ToString());
            if (!string.IsNullOrEmpty(DisabledReason))
                node.AddValue("disabledReason", DisabledReason);
            if (Stashed)
                node.AddValue("stashed", Stashed.ToString());
            if (!string.IsNullOrEmpty(StashedRealTime))
                node.AddValue("stashedRealTime", StashedRealTime);
            if (SealedForGood)
                node.AddValue("sealedForGood", SealedForGood.ToString());
        }

        /// <summary>Loads a single <c>CHILD_SLOT</c> ConfigNode into a new <see cref="ChildSlot"/>.</summary>
        public static ChildSlot LoadFrom(ConfigNode node)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            var ic = CultureInfo.InvariantCulture;
            var slot = new ChildSlot();

            string slotIndexStr = node.GetValue("slotIndex");
            int slotIndex;
            if (int.TryParse(slotIndexStr, NumberStyles.Integer, ic, out slotIndex))
                slot.SlotIndex = slotIndex;

            string origin = node.GetValue("originChildRecordingId");
            slot.OriginChildRecordingId = string.IsNullOrEmpty(origin) ? null : origin;

            string controllableStr = node.GetValue("controllable");
            bool controllable;
            if (!string.IsNullOrEmpty(controllableStr) && bool.TryParse(controllableStr, out controllable))
                slot.Controllable = controllable;

            string disabledStr = node.GetValue("disabled");
            bool disabled;
            if (!string.IsNullOrEmpty(disabledStr) && bool.TryParse(disabledStr, out disabled))
                slot.Disabled = disabled;

            slot.DisabledReason = node.GetValue("disabledReason");

            string stashedStr = node.GetValue("stashed");
            bool stashedValue;
            if (!string.IsNullOrEmpty(stashedStr) && bool.TryParse(stashedStr, out stashedValue))
                slot.Stashed = stashedValue;

            slot.StashedRealTime = node.GetValue("stashedRealTime");

            string sealedForGoodStr = node.GetValue("sealedForGood");
            bool sealedForGood;
            if (!string.IsNullOrEmpty(sealedForGoodStr) && bool.TryParse(sealedForGoodStr, out sealedForGood))
                slot.SealedForGood = sealedForGood;

            return slot;
        }

        /// <summary>
        /// Walks forward from <see cref="OriginChildRecordingId"/> through both
        /// chain links AND supersede edges to the slot's current logical tip.
        /// Delegates to <see cref="EffectiveState.EffectiveTipRecordingId"/> so
        /// the composite walker handles rewind-UT splits (where the slot's origin
        /// remains the HEAD half while the supersede edge attaches to the chain
        /// TIP) in addition to plain supersede chains. Design section 5.2 +
        /// fix-supersede-identity-scope plan §4.
        /// </summary>
        public string EffectiveRecordingId(IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            return EffectiveState.EffectiveTipRecordingId(OriginChildRecordingId, supersedes);
        }
    }
}
