using System;
using System.Collections.Generic;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Stock's warp keys while the pointer is over a Parsek window (todo
    /// WARP-KEYS-OVER-PARSEK-WINDOWS): which locks count as a Parsek window's, when a key goes
    /// through, and when the Space Center clock runs. The live keys and pointer are lane KEY-3's.
    /// </summary>
    [Collection("Sequential")]
    public class ParsekWindowWarpKeysTests : IDisposable
    {
        private const string Main = "Parsek";
        private const ulong Window = (ulong)ControlTypes.ALLBUTCAMERAS;

        public ParsekWindowWarpKeysTests()
        {
            ParsekUiScale.ResetForTesting();
            ParsekUiScale.NoteClickThroughDrawForTesting(1, Main, 10);
        }

        public void Dispose() => ParsekUiScale.ResetForTesting();

        private static Dictionary<string, ulong> Locks(params (string id, ulong mask)[] held)
        {
            var locks = new Dictionary<string, ulong>();
            foreach (var h in held) locks[h.id] = h.mask;
            return locks;
        }

        private static WindowWarpKeyDecision Decide(Dictionary<string, ulong> locks, bool typing = false)
            => ParsekWindowWarpKeys.Decide(ParsekWindowWarpKeys.MaskOfAllLocks(locks),
                ParsekWindowWarpKeys.MaskOfOtherLocks(locks, ParsekWindowWarpKeys.IsParsekWindowLock), typing);

        private static bool SpaceCenterPaused(Dictionary<string, ulong> locks)
            => ParsekWindowWarpKeys.SpaceCenterPausedByOthers(
                ParsekWindowWarpKeys.MaskOfOtherLocks(locks, ParsekWindowWarpKeys.IsParsekWindowLock));

        [Fact]
        public void TheWindowLockIsWhatStopsTheKeysAndTheSpaceCenterClock()
        {
            // The premise: the mask holds the warp control and the three locks stock pauses for.
            Assert.NotEqual(0uL, Window & (ulong)ControlTypes.TIMEWARP);
            Assert.True(ParsekWindowWarpKeys.SpaceCenterPausedByOthers(Window));
        }

        [Fact]
        public void AKeyGoesThroughOverEachKindOfParsekWindow()
        {
            Assert.Equal(WindowWarpKeyDecision.LetThrough, Decide(Locks((Main, Window))));
            Assert.Equal(WindowWarpKeyDecision.LetThrough, Decide(Locks((ParsekUiScale.ScaledLockId(7), Window))));
            Assert.Equal(WindowWarpKeyDecision.LetThrough, Decide(Locks((WatchOverlayBox.LockId, Window))));
            Assert.Equal(WindowWarpKeyDecision.LetThrough, Decide(Locks((Main, Window),
                ("ParsekMissions", (ulong)ControlTypes.CAMERACONTROLS))));
        }

        [Fact]
        public void NothingIsDecidedWithTheControlUnlocked()
        {
            Assert.Equal(WindowWarpKeyDecision.NotLocked, Decide(Locks()));
            Assert.Equal(WindowWarpKeyDecision.NotLocked,
                Decide(Locks(("other", (ulong)ControlTypes.STAGING)), typing: true));
        }

        [Fact]
        public void ATextFieldKeepsTheKey()
        {
            Assert.Equal(WindowWarpKeyDecision.Typing, Decide(Locks((Main, Window)), typing: true));
        }

        [Fact]
        public void AnotherLockOnTheWarpStands()
        {
            // A dialog, the end countdown of a Mission Rewatch, another mod's window.
            Assert.Equal(WindowWarpKeyDecision.OtherLock,
                Decide(Locks((Main, Window), ("ParsekMergeDialog", (ulong)ControlTypes.All))));
            Assert.Equal(WindowWarpKeyDecision.OtherLock,
                Decide(Locks((Main, Window), (RewatchSession.EndingWarpLockId, (ulong)ControlTypes.TIMEWARP))));
            Assert.Equal(WindowWarpKeyDecision.OtherLock, Decide(Locks(("MechJeb", Window))));
        }

        [Fact]
        public void ClickThroughBlockersLockOverAnyWindowCountsWithAParsekWindowOnly()
        {
            string any = ParsekWindowWarpKeys.ClickThroughUniversalLockId;
            Assert.Equal(WindowWarpKeyDecision.LetThrough, Decide(Locks((any, Window), (Main, Window))));
            Assert.Equal(WindowWarpKeyDecision.LetThrough, Decide(Locks((Main, Window), (any, Window))));
            Assert.Equal(WindowWarpKeyDecision.OtherLock, Decide(Locks((any, Window))));
        }

        [Fact]
        public void TheSpaceCenterClockRunsUnlessSomethingElsePausesIt()
        {
            Assert.False(SpaceCenterPaused(Locks((Main, Window))));
            Assert.True(SpaceCenterPaused(Locks((Main, Window), ("dialog", (ulong)ControlTypes.All))));
            // Two of the three locks pause nothing in stock.
            Assert.False(SpaceCenterPaused(Locks((Main, Window),
                ("a", (ulong)(ControlTypes.KSC_UI | ControlTypes.KSC_FACILITIES)))));
            // The three may come from different holders.
            Assert.True(SpaceCenterPaused(Locks(("a", (ulong)(ControlTypes.KSC_UI | ControlTypes.KSC_FACILITIES)),
                ("b", (ulong)ControlTypes.TIMEWARP))));
        }

        [Fact]
        public void AWindowWhoseTitleChangesKeepsTheNameOfItsFirstDraw()
        {
            // ClickThroughBlocker names the lock after the title of the first draw.
            ParsekUiScale.NoteClickThroughDrawForTesting(2, "Parsek - Profile: A", 10);
            ParsekUiScale.NoteClickThroughDrawForTesting(2, "Parsek - Profile: B", 11);
            Assert.True(ParsekUiScale.IsWindowLockId("Parsek - Profile: A"));
            Assert.False(ParsekUiScale.IsWindowLockId("Parsek - Profile: B"));
            Assert.False(ParsekUiScale.IsWindowLockId(null));
            Assert.False(ParsekUiScale.IsWindowLockId(""));
        }

        [Fact]
        public void ThePatchesFindTheirStockMethods()
        {
            MethodBase update = Target(typeof(WindowWarpKeysPatch));
            Assert.Equal(typeof(TimeWarp), update.DeclaringType);
            Assert.Equal("Update", update.Name);
            MethodBase lockChange = Target(typeof(SpaceCenterWindowPausePatch));
            Assert.Equal(typeof(SpaceCenterMain), lockChange.DeclaringType);
        }

        private static MethodBase Target(Type patch)
        {
            var target = (MethodBase)patch.GetMethod("TargetMethod", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, null);
            Assert.NotNull(target);
            return target;
        }
    }
}
