using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Tests for <see cref="SpawnWarningUI"/> pure static methods: chain status text and
    /// the in-world ghost label. The warning-decision and warning-text cells went with
    /// ShouldShowWarning / FormatWarningText, which had no call site (GUI census D2).
    /// </summary>
    [Collection("Sequential")]
    public class SpawnWarningUITests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public SpawnWarningUITests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekTimeFormat.FormatterOverrideForTesting = new ModdedCalendarTests.FakeFormatter();
        }

        public void Dispose()
        {
            ParsekTimeFormat.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ────────────────────────────────────────────────────────────
        //  FormatChainStatus
        // ────────────────────────────────────────────────────────────

        [Fact]
        public void FormatChainStatus_ActiveChain_ShowsTheDateTheRealShipAppears()
        {
            var chain = new GhostChain
            {
                OriginalVesselPid = 100,
                SpawnUT = 18500.0,
                TipRecordingId = "rec-1",
                IsTerminated = false,
                SpawnBlocked = false
            };

            string status = SpawnWarningUI.FormatChainStatus(chain, "Station Alpha", ParsekTimeFormat.PrintGameDate);

            // A calendar date, never a raw UT (owner, 2026-12-29).
            Assert.Equal("Ghost until Y1, D01, 5:08, then the real ship appears.", status);
            Assert.Contains(logLines, l => l.Contains("[SpawnWarning]") && l.Contains("FormatChainStatus"));
        }

        [Fact]
        public void FormatChainStatus_TerminatedChain_SaysTheShipDoesNotComeBack()
        {
            var chain = new GhostChain
            {
                OriginalVesselPid = 100,
                SpawnUT = 18500.0,
                TipRecordingId = "rec-1",
                IsTerminated = true,
                SpawnBlocked = false
            };

            string status = SpawnWarningUI.FormatChainStatus(chain, "Station Alpha", ParsekTimeFormat.PrintGameDate);

            Assert.Equal("Ghost: this ship was lost, recovered or dismantled later, so it does not come back.", status);
            Assert.Contains(logLines, l => l.Contains("[SpawnWarning]") && l.Contains("FormatChainStatus"));
        }

        [Fact]
        public void FormatChainStatus_BlockedChain_ShowsBlocked()
        {
            var chain = new GhostChain
            {
                OriginalVesselPid = 100,
                SpawnUT = 18500.0,
                TipRecordingId = "rec-1",
                IsTerminated = false,
                SpawnBlocked = true
            };

            string status = SpawnWarningUI.FormatChainStatus(chain, "Station Alpha", ParsekTimeFormat.PrintGameDate);

            Assert.Contains("blocked", status.ToLowerInvariant());
            Assert.Contains("appears when the spot is clear", status);
            Assert.Contains(logLines, l => l.Contains("[SpawnWarning]") && l.Contains("FormatChainStatus"));
        }

        // catches: a game whose calendar cannot be read leaving a hole in the sentence.
        [Fact]
        public void FormatChainStatus_ActiveChain_NoCalendar_LeavesTheDateOut()
        {
            ParsekTimeFormat.FormatterOverrideForTesting = new ModdedCalendarTests.FakeFormatter
            {
                DateText = _ => throw new InvalidOperationException("no calendar"),
            };
            Assert.Equal("Ghost until the real ship appears.",
                SpawnWarningUI.FormatChainStatus(new GhostChain { SpawnUT = 18500.0 }, "Station Alpha", ParsekTimeFormat.PrintGameDate));
        }

        [Fact]
        public void FormatChainStatus_NullChain_ReturnsNull()
        {
            string status = SpawnWarningUI.FormatChainStatus(null, "Station Alpha", ParsekTimeFormat.PrintGameDate);
            Assert.Null(status);
        }

        [Theory]
        [InlineData(0f, 0f, 1f, true)]
        [InlineData(800f, 600f, 1f, true)]
        [InlineData(400f, 300f, 0f, true)]
        [InlineData(400f, 300f, -1f, false)]
        [InlineData(-1f, 300f, 1f, false)]
        [InlineData(801f, 300f, 1f, false)]
        [InlineData(400f, -1f, 1f, false)]
        [InlineData(400f, 601f, 1f, false)]
        public void TryPlaceGhostLabel_InViewOnly(float x, float y, float z, bool placed)
        {
            Assert.Equal(placed, SpawnWarningUI.TryPlaceGhostLabel(new Vector3(x, y, z), 800f, 600f, out Rect rect));
            // Centered over the ghost, its lower edge on it, in GUI units that count from the top.
            Assert.Equal(x, rect.center.x);
            Assert.Equal(600f - y, rect.yMax);
        }

        [Fact]
        public void FormatChainStatus_BlockedTakesPriorityOverTerminated()
        {
            // If both blocked and terminated are set, blocked takes priority
            // (blocked is an active runtime state that the user needs to act on)
            var chain = new GhostChain
            {
                OriginalVesselPid = 100,
                SpawnUT = 18500.0,
                TipRecordingId = "rec-1",
                IsTerminated = true,
                SpawnBlocked = true
            };

            string status = SpawnWarningUI.FormatChainStatus(chain, "Station", ParsekTimeFormat.PrintGameDate);

            Assert.Contains("blocked", status.ToLowerInvariant());
        }
    }
}
