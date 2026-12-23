using System;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// An inner SuppressionGuard must not switch the outer one off (LED2-3 of
    /// PROJECT-REVIEW-2026-12-22): Dispose puts back the value each flag had when the guard opened.
    /// </summary>
    [Collection("Sequential")]
    public class SuppressionGuardNestingTests : IDisposable
    {
        public SuppressionGuardNestingTests() { GameStateRecorder.ResetForTesting(); }

        public void Dispose() { GameStateRecorder.ResetForTesting(); }

        [Fact]
        public void InnerCrewGuard_LeavesTheOuterOneOn()
        {
            using (SuppressionGuard.Crew())
            {
                using (SuppressionGuard.Crew()) { }
                Assert.True(GameStateRecorder.SuppressCrewEvents);
            }
            Assert.False(GameStateRecorder.SuppressCrewEvents);
        }

        [Fact]
        public void InnerReplayGuard_LeavesTheOuterOneOn()
        {
            using (SuppressionGuard.ResourcesAndReplay())
            {
                using (SuppressionGuard.ResourcesAndReplay()) { }
                Assert.True(GameStateRecorder.SuppressResourceEvents);
                Assert.True(GameStateRecorder.IsReplayingActions);
            }
            Assert.False(GameStateRecorder.SuppressResourceEvents);
            Assert.False(GameStateRecorder.IsReplayingActions);
        }

        [Fact]
        public void InnerResourcesGuard_InsideReplay_KeepsTheReplayFlagsOn()
        {
            using (SuppressionGuard.ResourcesAndReplay())
            {
                using (SuppressionGuard.Resources())
                {
                    Assert.True(GameStateRecorder.SuppressResourceEvents);
                }
                Assert.True(GameStateRecorder.SuppressResourceEvents);
                Assert.True(GameStateRecorder.IsReplayingActions);
            }
            Assert.False(GameStateRecorder.SuppressResourceEvents);
            Assert.False(GameStateRecorder.IsReplayingActions);
        }

        [Fact]
        public void MixedKinds_EachGuardRestoresOnlyItsOwnFlags()
        {
            using (SuppressionGuard.Crew())
            {
                using (SuppressionGuard.ResourcesAndReplay())
                {
                    Assert.True(GameStateRecorder.SuppressCrewEvents);
                    Assert.True(GameStateRecorder.SuppressResourceEvents);
                    Assert.True(GameStateRecorder.IsReplayingActions);
                }
                // The inner replay guard is gone; the outer crew guard is still on.
                Assert.True(GameStateRecorder.SuppressCrewEvents);
                Assert.False(GameStateRecorder.SuppressResourceEvents);
                Assert.False(GameStateRecorder.IsReplayingActions);

                using (SuppressionGuard.Crew()) { }
                Assert.True(GameStateRecorder.SuppressCrewEvents);
            }
            Assert.False(GameStateRecorder.SuppressCrewEvents);
            Assert.False(GameStateRecorder.SuppressResourceEvents);
            Assert.False(GameStateRecorder.IsReplayingActions);
        }

        [Fact]
        public void InnerScopeThrows_OuterStaysOn_ThenEverythingIsOff()
        {
            using (SuppressionGuard.Crew())
            {
                using (SuppressionGuard.ResourcesAndReplay())
                {
                    Assert.Throws<InvalidOperationException>((Action)InnerScopeThatThrows);
                    Assert.True(GameStateRecorder.SuppressCrewEvents);
                    Assert.True(GameStateRecorder.SuppressResourceEvents);
                    Assert.True(GameStateRecorder.IsReplayingActions);
                }
                Assert.True(GameStateRecorder.SuppressCrewEvents);
                Assert.False(GameStateRecorder.IsReplayingActions);
            }
            Assert.False(GameStateRecorder.SuppressCrewEvents);
            Assert.False(GameStateRecorder.SuppressResourceEvents);
            Assert.False(GameStateRecorder.IsReplayingActions);
        }

        [Fact]
        public void OuterScopeThrows_AfterANestedGuard_AllFlagsEndOff()
        {
            Assert.Throws<InvalidOperationException>((Action)OuterScopeThatThrowsAfterANest);
            Assert.False(GameStateRecorder.SuppressCrewEvents);
        }

        private static void InnerScopeThatThrows()
        {
            using (SuppressionGuard.Crew())
            using (SuppressionGuard.ResourcesAndReplay())
            {
                throw new InvalidOperationException("inner scope failed");
            }
        }

        private static void OuterScopeThatThrowsAfterANest()
        {
            using (SuppressionGuard.Crew())
            {
                using (SuppressionGuard.Crew()) { }
                throw new InvalidOperationException("outer scope failed");
            }
        }

        [Fact]
        public void SingleGuard_ClearsItsFlagOnDispose()
        {
            using (SuppressionGuard.Resources())
            {
                Assert.True(GameStateRecorder.SuppressResourceEvents);
                Assert.False(GameStateRecorder.IsReplayingActions);
            }
            Assert.False(GameStateRecorder.SuppressResourceEvents);
        }
    }
}
