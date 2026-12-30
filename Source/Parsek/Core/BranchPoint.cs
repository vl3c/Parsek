using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    public enum BranchPointType
    {
        Undock     = 0,
        EVA        = 1,
        Dock       = 2,
        Board      = 3,
        JointBreak = 4,
        Launch     = 5,
        Breakup    = 6,
        Terminal   = 7,

        // Non-claiming boundary marker emitted when an active focused recording
        // is segmented because the player switched focus (or otherwise crossed
        // an observation boundary) onto / off the recorded vessel. Like
        // BranchPointType.Launch this is metadata-free: it carries no
        // SplitCause / DecouplerPartId (no parts transfer), no MergeCause /
        // TargetVesselPersistentId (no vessels merge), no BreakupCause / debris
        // metadata, and no TerminalCause (the recording is not ending). It
        // records an observation/recording boundary, NOT a physical vessel
        // ownership transfer. See docs/dev/plans/segment-scoped-switch-fly-autorecord.md
        // §"Segment Creation".
        VesselSwitchContinuation = 8,

        // An EVA kerbal placed a ground part (Breaking Ground experiment, power or comms
        // unit, Central Station), which stock makes its OWN new vessel. Parent = the
        // kerbal's recording, which does NOT end here (its ChildBranchPointId is left
        // alone); child = the placed part's recording. No split / merge / breakup /
        // terminal metadata. Purely additive: no schema generation bump. See
        // docs/parsek-flight-recorder-design.md section 4.11.
        GroundPartPlaced = 9,

        // An EVA kerbal moved a stored part into or out of an inventory container on a
        // FOREIGN vessel (one that is not a member of the kerbal's tree), so that vessel
        // joins the tree as a background member with its own recording. Parent = the
        // kerbal's recording, which does NOT end here (same shape as GroundPartPlaced);
        // child = the foreign vessel's recording, which carries the transfer as a
        // PartAdded / PartRemoved SegmentEvent and so claims the vessel for the ghost
        // chain (design section 12.6). Purely additive: no schema generation bump. See
        // docs/parsek-flight-recorder-design.md section 4.12.
        InventoryTransfer = 10
    }

    public class BranchPoint
    {
        public string Id;
        public double UT;
        public BranchPointType Type;
        // The type number a newer build wrote that this one does not define: Type then reads as
        // Undock, and the save writes this number back (save-format policy section 4).
        public int? UnknownTypeNumber;
        public List<string> ParentRecordingIds = new List<string>();
        public List<string> ChildRecordingIds = new List<string>();

        // SPLIT metadata (for Undock, EVA, JointBreak)
        // "DECOUPLE" (background split, crash coalescer), "UNDOCK" (every docking-port
        // undock: background, focused, or a clicked pre-attached port's Undock in either
        // recorder; a JointBreak when the half let go has no command part and no kerbal) or "BROKE_OFF" (a joint that broke under force, either recorder); null
        // elsewhere (an EVA reads by its type). An Undock branch point also names the undocked
        // port in DecouplerPartId. A background undock of a docked pair recorded before 1.0.6
        // reads JointBreak + "UNDOCK" with DecouplerPartId 0.
        // SHIPYARD on an InventoryTransfer: its child is the base that built the parent's ship.
        public string SplitCause;
        internal const string ShipyardSplitCause = "SHIPYARD";
        internal bool IsShipyardBuild => Type == BranchPointType.InventoryTransfer
            && string.Equals(SplitCause, ShipyardSplitCause, System.StringComparison.Ordinal);
        public uint DecouplerPartId;           // Part that triggered separation (0 if not applicable)

        // BREAKUP metadata (for Breakup type)
        public string BreakupCause;            // "CRASH", "OVERHEAT", "STRUCTURAL_FAILURE"
        public double BreakupDuration;         // Time window of the breakup
        public int DebrisCount;                // Number of non-tracked debris fragments
        public double CoalesceWindow;          // Time threshold used for grouping (default 0.5s)

        // True on a separation whose parent recording keeps recording past it (the crash
        // coalescer's Breakup / JointBreak wired by ParsekFlight.WireBreakupIntoTree, for the
        // focused vessel and for a background one). The vessel-line reader uses it instead of
        // inferring "closed at the split" from the parent's ExplicitEndUT, which equals the
        // branch UT until the parent's next sample. Optional key "parentContinues"; absence
        // reads false (today's reading), so no schema generation bump.
        public bool ParentContinues;

        // MERGE metadata (for Dock, Board)
        // "DOCK" or "BOARD" (ParsekFlight.GetMergeCauseForBranchType). A claw couple is a Dock
        // with MergeCause "DOCK"; only the merged child recording's TransferKind = Grapple
        // tells it apart from a docking-port couple.
        public string MergeCause;
        public uint TargetVesselPersistentId;  // Pre-existing vessel if applicable (0 if not)
        // Launch guid (the live Vessel.id, "N" form) of the vessel TargetVesselPersistentId
        // names, captured at couple time. The pid is craft-baked and freed when the partner is
        // absorbed, so a relaunch of the same craft can reuse it; this guid tells the two
        // launches apart even when no recording in the claiming tree carries the partner's
        // pid. Null when unknown (older saves, a couple whose partner vessel could not be
        // read): consumers then fall back to the pid-only resolution. Optional key
        // "targetVesselGuid"; absence reads as null, so no schema generation bump.
        public string TargetVesselGuid;

        // TERMINAL metadata (for Terminal type)
        public string TerminalCause;           // "RECOVERED", "DESTROYED", "RECYCLED", "DESPAWNED"

        // Rewind-to-Staging (design section 5.4). Non-null on multi-controllable
        // split branch points once a RewindPoint has been written for the split.
        // Null for single-controllable splits, pre-feature saves, and before the
        // deferred quicksave coroutine succeeds.
        public string RewindPointId;

        /// <summary>The branch point types that SPLIT a vessel (a child carries part of it, and
        /// any crew aboard that part, away from its parent).</summary>
        internal static bool IsSplit(BranchPointType type)
        {
            return type == BranchPointType.Undock
                || type == BranchPointType.EVA
                || type == BranchPointType.JointBreak
                || type == BranchPointType.Breakup;
        }

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            var s = $"BP id={Id ?? "?"} type={Type} ut={UT.ToString("F1", ic)} " +
                    $"parents={ParentRecordingIds.Count} children={ChildRecordingIds.Count}";
            if (Type == BranchPointType.Breakup)
                s += $" cause={BreakupCause ?? "?"} debris={DebrisCount} duration={BreakupDuration.ToString("F3", ic)}s";
            else if (Type == BranchPointType.Terminal && TerminalCause != null)
                s += $" terminal={TerminalCause}";
            else if (SplitCause != null)
                s += $" splitCause={SplitCause}";
            else if (MergeCause != null)
                s += $" mergeCause={MergeCause}";
            return s;
        }
    }
}
