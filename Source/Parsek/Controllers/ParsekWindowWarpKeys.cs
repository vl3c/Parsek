using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>What a pressed stock warp key does while the TIMEWARP control is locked.</summary>
    internal enum WindowWarpKeyDecision
    {
        /// <summary>TIMEWARP is not locked: stock reads the key itself.</summary>
        NotLocked = 0,
        /// <summary>A text field has the keyboard: the character is the field's.</summary>
        Typing,
        /// <summary>Something other than a Parsek window locks TIMEWARP too.</summary>
        OtherLock,
        /// <summary>Only Parsek windows lock it: stock may read the key this frame.</summary>
        LetThrough,
    }

    /// <summary>
    /// Stock's time warp keys (<c>,</c> <c>.</c> <c>/</c> by default) while the pointer is over a
    /// Parsek window (owner request 2026-12-30, todo WARP-KEYS-OVER-PARSEK-WINDOWS).
    ///
    /// <para>A Parsek window under the pointer locks every control but the cameras, so a click on
    /// the window does not also press what is behind it (ClickThroughBlocker's lock at UI scale 1,
    /// Parsek's own under another scale, the Watching box's own). That mask holds TIMEWARP, and
    /// stock's <c>TimeWarp.Update</c> returns at once while TIMEWARP is locked (decompiled KSP
    /// 1.12.5), so the warp keys were dead too. The lock itself stays whole, because the stock
    /// warp gauge's buttons read the same bit (<c>UITimeWarpController.CanSetHighRate</c>): without
    /// it a click on a Parsek window over the gauge would change the warp. Instead
    /// <c>WindowWarpKeysPatch</c> opens the bit for the one <c>TimeWarp.Update</c> call of a frame
    /// in which a warp key went down.</para>
    ///
    /// <para>At the Space Center the same mask also stopped the clock: stock pauses
    /// <c>Planetarium</c> while KSC_UI, KSC_FACILITIES and TIMEWARP are all locked
    /// (<c>SpaceCenterMain.onInputLockModified</c>), which is meant for its own full-screen
    /// screens. A Parsek window alone does not pause it (<see cref="SpaceCenterPausedByOthers"/>).</para>
    /// </summary>
    internal static class ParsekWindowWarpKeys
    {
        internal const string Tag = "WarpKeys";

        /// <summary>ClickThroughBlocker's lock over ANY IMGUI window, set only with its
        /// "universal click blocking" option on.</summary>
        internal const string ClickThroughUniversalLockId = "CTB_universal_IMGUI";

        /// <summary>The three locks whose union pauses the clock at the Space Center.</summary>
        internal static readonly ControlTypes[] SpaceCenterPauseLocks =
            { ControlTypes.KSC_UI, ControlTypes.KSC_FACILITIES, ControlTypes.TIMEWARP };

        // ----- pure -----

        /// <summary>
        /// The input mask without the click-block locks of Parsek windows. ClickThroughBlocker's
        /// lock over any IMGUI window counts as Parsek's only while a Parsek window holds its
        /// own lock too; alone it belongs to another mod's window.
        /// </summary>
        internal static ulong MaskOfOtherLocks(IEnumerable<KeyValuePair<string, ulong>> locks,
            Func<string, bool> isParsekWindowLock)
        {
            ulong others = 0uL;
            ulong universal = 0uL;
            bool parsekWindow = false;
            foreach (KeyValuePair<string, ulong> held in locks)
            {
                if (isParsekWindowLock(held.Key))
                    parsekWindow = true;
                else if (held.Key == ClickThroughUniversalLockId)
                    universal = held.Value;
                else
                    others |= held.Value;
            }
            return parsekWindow ? others : others | universal;
        }

        internal static WindowWarpKeyDecision Decide(ulong lockMask, ulong maskOfOtherLocks, bool typing)
        {
            const ulong TimeWarpBit = (ulong)ControlTypes.TIMEWARP;
            if ((lockMask & TimeWarpBit) == 0uL) return WindowWarpKeyDecision.NotLocked;
            if ((maskOfOtherLocks & TimeWarpBit) != 0uL) return WindowWarpKeyDecision.OtherLock;
            return typing ? WindowWarpKeyDecision.Typing : WindowWarpKeyDecision.LetThrough;
        }

        /// <summary>Stock's own Space Center pause rule over the locks that are not a Parsek
        /// window's.</summary>
        internal static bool SpaceCenterPausedByOthers(ulong maskOfOtherLocks)
        {
            for (int i = 0; i < SpaceCenterPauseLocks.Length; i++)
                if ((maskOfOtherLocks & (ulong)SpaceCenterPauseLocks[i]) == 0uL) return false;
            return true;
        }

        /// <summary>The union of every held lock, as stock computes it
        /// (<c>InputLockManager.RecalcMask</c>).</summary>
        internal static ulong MaskOfAllLocks(IEnumerable<KeyValuePair<string, ulong>> locks)
        {
            ulong mask = 0uL;
            foreach (KeyValuePair<string, ulong> held in locks) mask |= held.Value;
            return mask;
        }

        /// <summary>Whether a lock is the click block of a Parsek window or the Watching box.</summary>
        internal static bool IsParsekWindowLock(string lockId)
        {
            return lockId == WatchOverlayBox.LockId || ParsekUiScale.IsWindowLockId(lockId);
        }

        // ----- live -----

        /// <summary>
        /// Called before stock's <c>TimeWarp.Update</c>. Opens TIMEWARP in the live mask when a
        /// warp key went down this frame and only Parsek windows lock it. Returns whether it
        /// did; the caller then calls <see cref="CloseAfterUpdate"/>.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool OpenForUpdate()
        {
            ulong mask = InputLockManager.lockMask;
            if ((mask & (ulong)ControlTypes.TIMEWARP) == 0uL || !ReadWarpKeyDown()) return false;
            WindowWarpKeyDecision decision = Decide(mask,
                MaskOfOtherLocks(InputLockManager.lockStack, IsParsekWindowLock),
                ImguiTextFieldFocus.IsFocused(GUIUtility.keyboardControl, Time.frameCount));
            if (decision != WindowWarpKeyDecision.LetThrough)
            {
                ParsekLog.VerboseRateLimited(Tag, "kept-" + decision,
                    "Warp key left alone: reason=" + decision + " locks="
                    + string.Join(",", new List<string>(InputLockManager.lockStack.Keys).ToArray()), 1.0);
                return false;
            }
            InputLockManager.lockMask = mask & ~(ulong)ControlTypes.TIMEWARP;
            return true;
        }

        /// <summary>Puts the live mask back to the union of the locks held now, which a lock
        /// change inside the Update may have moved.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void CloseAfterUpdate(int rateIndexBefore, int rateIndexAfter)
        {
            InputLockManager.lockMask = MaskOfAllLocks(InputLockManager.lockStack);
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Warp key let through over a Parsek window: rateIndex={0}->{1} scene={2}",
                rateIndexBefore, rateIndexAfter, HighLogic.LoadedScene));
        }

        /// <summary>Called after stock decided the Space Center pause on a lock change.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void KeepSpaceCenterClockRunning()
        {
            Planetarium clock = Planetarium.fetch;
            if (clock == null || !clock.pause) return;
            if (SpaceCenterPausedByOthers(MaskOfOtherLocks(InputLockManager.lockStack, IsParsekWindowLock)))
                return;
            clock.pause = false;
            ParsekLog.VerboseRateLimited(Tag, "ksc-clock",
                "Space Center clock kept running under the pointer over a Parsek window", 5.0);
        }

        // The locks are ignored: the key binding itself carries none, and the mask is what is
        // being decided.
        private static bool ReadWarpKeyDown()
        {
            return GameSettings.TIME_WARP_INCREASE.GetKeyDown(true)
                || GameSettings.TIME_WARP_DECREASE.GetKeyDown(true)
                || GameSettings.TIME_WARP_STOP.GetKeyDown(true);
        }
    }
}
