using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Todo TARGET-MARKER-BESIDE-THE-HULL: the target marker of a replayed ship on its hull.</summary>
    public class GhostHullMarkerTests
    {
        // The station of the report: its root part is a cupola at one end, the hull runs from 4.0 to -17.3 m.
        [Fact]
        public void Centre_OfAStraightStation_IsTheMiddleOfItsParts()
        {
            var middle = new Vector3(0f, -6.68f, 0f);
            Assert.Equal(middle, GhostHullCentre.Choose(middle, new Vector3(0f, -7.9f, 0f)));
        }

        [Fact]
        public void Centre_OfAShipWithAnEmptyMiddle_IsItsNearestPart()
        {
            var part = new Vector3(0f, 6f, 1f);
            Assert.Equal(part, GhostHullCentre.Choose(new Vector3(5f, 5f, 0f), part));
            // The limit belongs to the middle.
            var middle = new Vector3(1f, 0f, 0f);
            Assert.Equal(middle, GhostHullCentre.Choose(middle, new Vector3(1f + GhostHullCentre.OnPartMeters, 0f, 0f)));
        }

        [Theory]
        [InlineData(0.0, true)]
        [InlineData(17.0, true)]
        [InlineData(GhostHullMarker.MaxMeters, true)]
        [InlineData(GhostHullMarker.MaxMeters + 1.0, false)]
        [InlineData(double.NaN, false)]
        [InlineData(double.PositiveInfinity, false)]
        public void Offset_IsTakenOnlyForAHullAtTheOrbitPlace(double meters, bool accepted)
        {
            Assert.Equal(accepted, GhostHullMarker.AcceptsOffset(new Vector3d(0.0, meters, 0.0)));
        }

        [Theory]
        [InlineData(100, 100, true)]
        [InlineData(100, 101, true)]
        [InlineData(100, 102, false)]
        [InlineData(100, 99, false)]
        public void Offset_IsUsedInItsFrameAndTheNext(int written, int now, bool fresh)
        {
            Assert.Equal(fresh, GhostHullMarker.IsFresh(written, now));
        }

        [Fact]
        public void Pass_RunsAfterTheLastWriteToTheGhostsPlaces()
        {
            string body = FarWatchSource.Body(
                FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekFlight.cs")), "void LateUpdate()");
            // The own ghosts are placed and clamped to the ground in the first (GhostSampleLogTests holds that order).
            // The rivals' lane puts its own marks, and the pass drops every mark that nobody put this frame.
            int own = body.IndexOf("PlaybackHost.ReapplyGhostsAtLateUpdate(", System.StringComparison.Ordinal);
            int rivals = body.IndexOf("rivalLane?.ReapplyAtLateUpdate()", System.StringComparison.Ordinal);
            int pass = body.IndexOf("GhostHullMarkerPass.Run(", System.StringComparison.Ordinal);
            Assert.True(own >= 0 && rivals > own && pass > rivals, own + " " + rivals + " " + pass);
        }
    }
}
