using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo PARTPARITY-STOWED-CANOPY-RENDERED: stock ModuleParachute deactivates the canopy
    /// GameObject of a stowed chute (OnStart, CutParachute, Repack) and activates it on a
    /// deploy; the ghost now does the same. These pin the pure decisions; the GameObject writes
    /// are proven in game (RecordedSignals ParachuteRepackRestoresTheCapAtTransformLevel) and
    /// by the part parity sweep's structure.renderedDiffers (lanes PP-1 / PP-2).
    /// </summary>
    public class StowedCanopyActiveTests
    {
        [Fact]
        public void StowedCanopy_IsInactive_AsStockOnStartLeavesIt()
        {
            Assert.False(GhostPlaybackLogic.StowedCanopyActive);
        }

        [Theory]
        [InlineData(PartEventType.ParachuteSemiDeployed)]
        [InlineData(PartEventType.ParachuteDeployed)]
        public void DeployEvents_ActivateTheCanopy(PartEventType type)
        {
            Assert.True(GhostPlaybackLogic.TryResolveParachuteCanopyActive(type, out bool active));
            Assert.True(active);
        }

        [Theory]
        [InlineData(PartEventType.ParachuteCut)]
        [InlineData(PartEventType.ParachuteRepacked)]
        [InlineData(PartEventType.ParachuteDestroyed)]
        public void CutRepackAndDestroyed_DeactivateTheCanopy(PartEventType type)
        {
            Assert.True(GhostPlaybackLogic.TryResolveParachuteCanopyActive(type, out bool active));
            Assert.False(active);
        }

        [Theory]
        [InlineData(PartEventType.EngineIgnited)]
        [InlineData(PartEventType.GearDeployed)]
        [InlineData(PartEventType.Decoupled)]
        [InlineData(PartEventType.Destroyed)]
        public void NonParachuteEvent_SaysNothingAboutACanopy(PartEventType type)
        {
            Assert.False(GhostPlaybackLogic.TryResolveParachuteCanopyActive(type, out _));
            Assert.False(GhostPlaybackLogic.IsParachutePartEvent(type));
        }

        [Theory]
        [InlineData(PartEventType.ParachuteSemiDeployed)]
        [InlineData(PartEventType.ParachuteDeployed)]
        [InlineData(PartEventType.ParachuteCut)]
        [InlineData(PartEventType.ParachuteRepacked)]
        [InlineData(PartEventType.ParachuteDestroyed)]
        public void EveryParachuteEvent_SaysSomethingAboutBothCanopyAndCap(PartEventType type)
        {
            // The two tables cover the same family, so a new parachute event type cannot be
            // wired into one and forgotten in the other.
            Assert.True(GhostPlaybackLogic.IsParachutePartEvent(type));
            Assert.True(GhostPlaybackLogic.TryResolveParachuteCapActive(type, out bool cap));
            Assert.True(GhostPlaybackLogic.TryResolveParachuteCanopyActive(type, out bool canopy));
            // Stock never shows an open canopy under its cap: every deploy blows the cap off.
            Assert.False(cap && canopy);
        }

        [Theory]
        [InlineData(0, true, true)]
        [InlineData(0, false, false)]
        [InlineData(3, true, false)]
        [InlineData(3, false, false)]
        public void WalkRestart_RestowsOnlyAGhostAnEarlierWalkPosed(
            int cursor, bool parachuteEventsApplied, bool expected)
        {
            Assert.Equal(expected,
                GhostPlaybackLogic.ShouldRestoreParachuteSpawnLookOnWalkRestart(cursor, parachuteEventsApplied));
        }

        [Fact]
        public void FreshState_HasNoParachuteEventsApplied()
        {
            Assert.False(new GhostPlaybackState().parachuteEventsApplied);
        }
    }
}
