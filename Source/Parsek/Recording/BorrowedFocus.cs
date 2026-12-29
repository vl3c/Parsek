using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>What a stock focus change means while a mod may be borrowing the focus.</summary>
    internal enum BorrowedFocusSwitch
    {
        /// <summary>No mod is borrowing the focus: an ordinary switch.</summary>
        Ordinary,
        /// <summary>The mod moved the focus to a ship of its own business; the player still flies the lender.</summary>
        Borrowed,
        /// <summary>The focus is back on the ship the player flies.</summary>
        Returned,
        /// <summary>The player switched ships himself meanwhile: the loan is over and the switch is an ordinary one.</summary>
        TakenByPlayer,
    }

    /// <summary>What to do after a step of the borrowing mod.</summary>
    internal enum BorrowedFocusStepEnd
    {
        /// <summary>The focus did not move.</summary>
        Idle,
        Lent,
        /// <summary>The mod kept the focus for good, or the lender is gone: handle it as an ordinary switch.</summary>
        BecameSwitch,
    }

    /// <summary>
    /// The focus lent to a mod for a moment. Physics Range Extender makes a far landed ship the
    /// active vessel for about two seconds so that KSP builds the ground under it, and then gives
    /// the focus back (docs/dev/mod-compatibility-notes.md, "Physics Range Extender"). That is
    /// not the player switching ships: the recorder stays on the ship he flies, and every site that
    /// means that ship reads <see cref="FlownVessel"/>. With no loan it answers
    /// <c>FlightGlobals.ActiveVessel</c>, the camera drone of a far watch included.
    /// The driver is <c>Patches/PhysicsRangeExtenderPatches.cs</c>; without the mod nothing here
    /// ever leaves its idle state.
    /// </summary>
    internal static class BorrowedFocus
    {
        private const string Tag = "RangeExtender";

        private static Vessel lender;
        private static bool insideStep;
        private static bool lent;
        private static readonly HashSet<uint> heldShips = new HashSet<uint>();

        /// <summary>True while the focus is on a ship the mod chose.</summary>
        internal static bool IsLent => lent;

        /// <summary>True while the mod lifts and sets down ships.</summary>
        internal static bool HoldsShips => heldShips.Count > 0;

        /// <summary>The ship the player flies; the active vessel whenever the focus is not lent.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Vessel FlownVessel()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            // A lender that was destroyed meanwhile compares equal to null.
            return lent && lender != null ? lender : active;
        }

        /// <summary>
        /// Pure: is this ship being lifted and set down by the mod? Its samples would put a jump
        /// into the air into its recording.
        /// </summary>
        internal static bool IsHeldByMod(uint pid)
        {
            return heldShips.Count > 0 && heldShips.Contains(pid);
        }

        /// <summary>Pure. <paramref name="targetIsLender"/> is false while no lender is known.</summary>
        internal static BorrowedFocusSwitch Classify(bool insideModStep, bool isLent, bool targetIsLender)
        {
            if (isLent && targetIsLender) return BorrowedFocusSwitch.Returned;
            if (insideModStep && !targetIsLender) return BorrowedFocusSwitch.Borrowed;
            return isLent ? BorrowedFocusSwitch.TakenByPlayer : BorrowedFocusSwitch.Ordinary;
        }

        /// <summary>
        /// Pure. <paramref name="modWillReturnIt"/>: the mod still remembers the ship it put the
        /// focus on (it forgets it once it gave the focus back or gave up).
        /// </summary>
        internal static BorrowedFocusStepEnd DecideStepEnd(bool isLent, bool lenderUsable, bool modWillReturnIt)
        {
            if (!isLent) return BorrowedFocusStepEnd.Idle;
            return lenderUsable && modWillReturnIt ? BorrowedFocusStepEnd.Lent : BorrowedFocusStepEnd.BecameSwitch;
        }

        /// <summary>True when a focus change now starting towards <paramref name="to"/> is the mod's own.</summary>
        internal static bool IsModMove(Vessel to)
        {
            BorrowedFocusSwitch kind = Classify(insideStep, lent, to != null && ReferenceEquals(to, lender));
            return kind == BorrowedFocusSwitch.Borrowed || kind == BorrowedFocusSwitch.Returned;
        }

        /// <summary>The mod's step starts: from here a focus change is the mod's.</summary>
        internal static void BeginStep()
        {
            insideStep = true;
            if (!lent) lender = FlownVessel();
        }

        /// <summary>
        /// The mod's step ended. Answers the vessel to handle as an ordinary switch when the mod
        /// keeps the focus or the lender is gone, else null.
        /// </summary>
        internal static Vessel EndStep(bool modWillReturnIt)
        {
            insideStep = false;
            bool usable = lent && LenderIsUsable();
            BorrowedFocusStepEnd end = DecideStepEnd(lent, usable, modWillReturnIt);
            if (end == BorrowedFocusStepEnd.Lent) return null;
            bool becameSwitch = end == BorrowedFocusStepEnd.BecameSwitch;
            lender = null;
            lent = false;
            if (!becameSwitch) return null;
            Vessel active = FlownVessel();
            ParsekLog.Warn(Tag, "Focus not given back (flown ship " + (usable ? "still there" : "gone")
                + "): handled as a switch to " + Describe(active));
            return active;
        }

        /// <summary>A stock focus change arrived; updates the loan and says what the change means.</summary>
        internal static BorrowedFocusSwitch OnFocusChanged(Vessel target)
        {
            BorrowedFocusSwitch kind = Classify(insideStep, lent, target != null && ReferenceEquals(target, lender));
            switch (kind)
            {
                case BorrowedFocusSwitch.Borrowed:
                    lent = true;
                    ParsekLog.Info(Tag, "Focus lent: " + Describe(target) + " is active for the ground under it, still flying "
                        + Describe(lender));
                    break;
                case BorrowedFocusSwitch.Returned:
                    lent = false;
                    ParsekLog.Info(Tag, "Focus back on " + Describe(target));
                    break;
                case BorrowedFocusSwitch.TakenByPlayer:
                    ParsekLog.Info(Tag, "Focus taken by the player: from " + Describe(lender) + " to " + Describe(target));
                    lent = false;
                    lender = null;
                    break;
            }
            return kind;
        }

        /// <summary>
        /// The ships the mod is lifting and setting down now. Answers the ones it let go of since
        /// the last call, null when there are none.
        /// </summary>
        internal static List<uint> SetHeldShips(ICollection<uint> pids)
        {
            int count = pids != null ? pids.Count : 0;
            if (count == 0 && heldShips.Count == 0) return null;
            if (count == heldShips.Count && heldShips.SetEquals(pids)) return null;
            List<uint> released = null;
            foreach (uint pid in heldShips)
            {
                if (pids != null && pids.Contains(pid)) continue;
                (released ?? (released = new List<uint>())).Add(pid);
            }
            heldShips.Clear();
            if (pids != null) heldShips.UnionWith(pids);
            ParsekLog.Info(Tag, "Ships held for their ground: count=" + heldShips.Count.ToString(CultureInfo.InvariantCulture)
                + (heldShips.Count > 0 ? " pids=" + string.Join(",", heldShips) : string.Empty));
            return released;
        }

        /// <summary>A flight scene starts or ends: nothing is lent.</summary>
        internal static void Reset(string reason)
        {
            if (lent || heldShips.Count > 0)
                ParsekLog.Info(Tag, "Focus loan dropped: " + reason);
            lender = null;
            lent = false;
            insideStep = false;
            heldShips.Clear();
        }

        internal static void SetForTesting(bool isLent, bool insideModStep)
        {
            lent = isLent;
            insideStep = insideModStep;
        }

        private static string Describe(Vessel v)
        {
            return ReferenceEquals(v, null) ? "(none)"
                : "'" + v.vesselName + "' pid=" + v.persistentId.ToString(CultureInfo.InvariantCulture);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool LenderIsUsable() => lender != null && lender.loaded && lender.state != Vessel.State.DEAD;
    }
}
