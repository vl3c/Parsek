using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner request 2026-12-09 (docs/parsek-timeline-design.md 4.2, todo FLAG-PLANT-EVENTS):
    /// a kerbal planting a flag on a body is a Timeline event in the Details section.
    /// </summary>
    [Collection("Sequential")]
    public class TimelineFlagPlantRowsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public TimelineFlagPlantRowsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            ParsekTimeFormat.ResetForTesting();
        }

        private static Recording Eva(string kerbal, double start, double end, params FlagEvent[] flags)
        {
            return new Recording
            {
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                VesselName = kerbal,
                EvaCrewName = kerbal,
                TerminalStateValue = TerminalState.Landed,
                RecordingId = Guid.NewGuid().ToString("N"),
                FlagEvents = flags.ToList(),
            };
        }

        private static FlagEvent Flag(double ut, string name, string by, string body)
        {
            return new FlagEvent { ut = ut, flagSiteName = name, placedBy = by, bodyName = body };
        }

        private static List<TimelineEntry> Build(params Recording[] recs)
        {
            return TimelineBuilder.Build(recs.ToList(), new List<GameAction>(),
                new List<Milestone>(), null, Game.Modes.CAREER);
        }

        private static bool InView(TimelineWindowUI.TimelineTierFilterMode mode, TimelineEntry e)
        {
            return TimelineWindowUI.IsEntryVisibleInView(mode, e, false, true, true, true, null, null);
        }

        private static List<TimelineEntry> FlagRows(List<TimelineEntry> entries)
            => entries.Where(e => e.Type == TimelineEntryType.FlagPlant).ToList();

        [Fact]
        public void FlagPlant_IsOneDetailsRowAtItsOwnTime()
        {
            var rec = Eva("Jebediah Kerman", 100, 400, Flag(250, "Mun Base", "Jebediah Kerman", "Mun"));

            var rows = FlagRows(Build(rec));

            var row = Assert.Single(rows);
            Assert.Equal(250, row.UT);
            Assert.Equal("Flag: Mun Base planted by Jebediah Kerman on Mun", row.DisplayText);
            Assert.Equal(SignificanceTier.T2, row.Tier);
            Assert.Equal(TimelineSource.Recording, row.Source);
            Assert.Equal(rec.RecordingId, row.RecordingId);
            Assert.False(row.IsPlayerAction);
            Assert.False(InView(TimelineWindowUI.TimelineTierFilterMode.Overview, row));
            Assert.True(InView(TimelineWindowUI.TimelineTierFilterMode.Details, row));
            Assert.Contains(logLines, l => l.Contains("[Timeline]")
                && l.Contains("Recording collector:") && l.Contains("flags=1 flagTwins=0)"));
        }

        [Fact]
        public void TwoFlagsOnOneWalk_AreTwoRows()
        {
            var rec = Eva("Bob Kerman", 100, 400,
                Flag(150, "First", "Bob Kerman", "Minmus"),
                Flag(300, "Second", "Bob Kerman", "Minmus"));

            var rows = FlagRows(Build(rec));

            Assert.Equal(new[] { "Flag: First planted by Bob Kerman on Minmus",
                "Flag: Second planted by Bob Kerman on Minmus" }, rows.Select(r => r.DisplayText));
        }

        [Fact]
        public void SamePlantCarriedByTwoRecordings_IsOneRow()
        {
            var a = Eva("Val Kerman", 100, 400, Flag(250, "Twin", "Val Kerman", "Duna"));
            var b = Eva("Val Kerman", 100, 400, Flag(250, "Twin", "Val Kerman", "Duna"));

            var rows = FlagRows(Build(a, b));

            Assert.Single(rows);
            Assert.Contains(logLines, l => l.Contains("flags=1 flagTwins=1)"));
        }

        [Fact]
        public void HiddenOrDebrisRecording_AddsNoFlagRow()
        {
            var hidden = Eva("Jebediah Kerman", 100, 400, Flag(250, "Gone", "Jebediah Kerman", "Mun"));
            hidden.Hidden = true;
            var debris = Eva("Debris", 100, 400, Flag(260, "Junk", "Nobody", "Mun"));
            debris.IsDebris = true;

            Assert.Empty(FlagRows(Build(hidden, debris)));
        }

        [Fact]
        public void NoFlags_NoRows()
        {
            Assert.Empty(FlagRows(Build(Eva("Jebediah Kerman", 100, 400))));
        }

        [Theory]
        [InlineData("Mun Base", "Jebediah Kerman", "Mun", "Flag: Mun Base planted by Jebediah Kerman on Mun")]
        [InlineData("Mun Base", null, "Mun", "Flag: Mun Base on Mun")]
        [InlineData(null, "Jebediah Kerman", "Mun", "Flag planted by Jebediah Kerman on Mun")]
        [InlineData("", "", "", "Flag planted")]
        [InlineData("Mun Base", "Jebediah Kerman", null, "Flag: Mun Base planted by Jebediah Kerman")]
        public void FlagPlantText_LeavesOutWhatWasNotRecorded(string name, string by, string body, string expected)
        {
            Assert.Equal(expected, TimelineEntryDisplay.GetFlagPlantText(name, by, body));
        }
    }
}
