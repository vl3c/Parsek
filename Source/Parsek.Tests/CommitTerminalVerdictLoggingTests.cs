using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Tests for the commit-path terminal verdict log emitted by
    /// <c>ParsekFlight.CommitTreeFlight</c> via
    /// <c>ParsekFlight.LogCommitTerminalVerdicts</c>.
    ///
    /// WHY THIS EXISTS: "CommitTreeFlight: starting tree commit at UT=" is logged
    /// unconditionally the moment the path is entered, and the test-command seam's
    /// "committree committed=true" only proves the call returned without throwing.
    /// Neither observes the foreign-SOI-sensitive outputs, so a tree that ended
    /// around the Mun and one that ended around Kerbin used to produce identical
    /// evidence. These lines name the terminal classification and the terminal
    /// orbit body per recording, which is what the autotest ORBIT lane (B11/B12)
    /// asserts as a log contract.
    ///
    /// <c>CommitTreeFlight</c> itself needs a live flight scene, so the message
    /// construction lives in pure <c>internal static</c> formatters (the established
    /// repo pattern) and those are what these tests drive; the live site calls the
    /// same formatters through <c>LogCommitTerminalVerdicts</c>, which is also
    /// exercised here through the log sink.
    /// </summary>
    [Collection("Sequential")]
    public class CommitTerminalVerdictLoggingTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public CommitTerminalVerdictLoggingTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording Rec(
            string id,
            TerminalState? terminal = null,
            string terminalBody = null,
            string surfaceBody = null)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = "Test " + id,
                TerminalStateValue = terminal,
                TerminalOrbitBody = terminalBody,
            };
            if (surfaceBody != null)
            {
                rec.TerminalPosition = new SurfacePosition { body = surfaceBody };
            }
            return rec;
        }

        private static RecordingTree TreeWith(params Recording[] recordings)
        {
            var tree = new RecordingTree
            {
                Id = "tree-1",
                TreeName = "Kerbal X",
            };
            foreach (var rec in recordings)
                tree.Recordings[rec.RecordingId] = rec;
            if (recordings.Length > 0)
            {
                tree.RootRecordingId = recordings[0].RecordingId;
                tree.ActiveRecordingId = recordings[0].RecordingId;
            }
            return tree;
        }

        // --- Formatter ---------------------------------------------------------

        [Fact]
        public void FormatCommitTerminalLine_NamesStateAndBody()
        {
            string line = ParsekFlight.FormatCommitTerminalLine(
                Rec("abc123", TerminalState.Orbiting, "Mun"));

            Assert.Equal(
                "CommitTreeFlight terminal: rec=abc123 terminalState=Orbiting terminalOrbitBody=Mun",
                line);
        }

        [Fact]
        public void FormatCommitTerminalLine_LandedRecordingNamesItsSurfaceBody()
        {
            // A LANDED recording never carries TerminalOrbitBody (CaptureTerminalOrbit
            // returns early for surface situations), so without the TerminalPosition
            // fallback this line would read "(null)" and the landing lane's whole
            // claim - that the recording ended on MUN - would be unprovable from logs.
            string line = ParsekFlight.FormatCommitTerminalLine(
                Rec("lander1", TerminalState.Landed, terminalBody: null, surfaceBody: "Mun"));

            Assert.Equal(
                "CommitTreeFlight terminal: rec=lander1 terminalState=Landed terminalOrbitBody=Mun",
                line);
        }

        [Fact]
        public void FormatCommitTerminalLine_LandedOnMunIsDistinguishableFromMinmusAndKerbin()
        {
            string mun = ParsekFlight.FormatCommitTerminalLine(
                Rec("r1", TerminalState.Landed, terminalBody: null, surfaceBody: "Mun"));
            string minmus = ParsekFlight.FormatCommitTerminalLine(
                Rec("r1", TerminalState.Landed, terminalBody: null, surfaceBody: "Minmus"));
            string kerbin = ParsekFlight.FormatCommitTerminalLine(
                Rec("r1", TerminalState.Landed, terminalBody: null, surfaceBody: "Kerbin"));

            Assert.Contains("terminalOrbitBody=Mun", mun);
            Assert.Contains("terminalOrbitBody=Minmus", minmus);
            Assert.Contains("terminalOrbitBody=Kerbin", kerbin);
            Assert.NotEqual(mun, minmus);
            Assert.NotEqual(mun, kerbin);
        }

        [Fact]
        public void FormatCommitTerminalLine_OrbitBodyWinsOverSurfaceBody()
        {
            // Orbit metadata stays authoritative for a NON-surface terminal when both
            // are somehow populated, so the fallback can never rewrite an ORBITING
            // recording's body.
            string line = ParsekFlight.FormatCommitTerminalLine(
                Rec("r1", TerminalState.Orbiting, terminalBody: "Mun", surfaceBody: "Kerbin"));

            Assert.Contains("terminalOrbitBody=Mun", line);
        }

        [Fact]
        public void FormatCommitTerminalLine_LandedPrefersSurfaceBodyOverStaleOrbitBody()
        {
            // THE PRECEDENCE BUG (review 2026-07-26). NOTHING ever CLEARS
            // TerminalOrbitBody - CaptureTerminalOrbit, CopyTerminalOrbitFromSegment
            // and the ballistic scene-exit finalizer only ever WRITE it. So a craft
            // that orbited the Mun, came home and landed on KERBIN still carries
            // TerminalOrbitBody="Mun", and an orbit-body-first rule printed
            // "terminalState=Landed terminalOrbitBody=Mun" - confidently wrong in the
            // one line an operator reads to answer "where did this recording end".
            string line = ParsekFlight.FormatCommitTerminalLine(
                Rec("r1", TerminalState.Landed, terminalBody: "Mun", surfaceBody: "Kerbin"));

            Assert.Equal(
                "CommitTreeFlight terminal: rec=r1 terminalState=Landed terminalOrbitBody=Kerbin",
                line);
        }

        [Fact]
        public void FormatCommitTerminalLine_SplashedPrefersSurfaceBodyOverStaleOrbitBody()
        {
            // Splashed is the other surface terminal and takes the same branch: a
            // reentry that splashes down on Kerbin after a Mun orbit must not report
            // the Mun.
            string line = ParsekFlight.FormatCommitTerminalLine(
                Rec("r1", TerminalState.Splashed, terminalBody: "Mun", surfaceBody: "Kerbin"));

            Assert.Contains("terminalOrbitBody=Kerbin", line);
        }

        [Fact]
        public void FormatCommitTerminalLine_LandedWithOnlyOrbitBodyStillNamesIt()
        {
            // The surface-first rule must not LOSE information: with no
            // TerminalPosition at all, the orbit body is still better than "(null)".
            string line = ParsekFlight.FormatCommitTerminalLine(
                Rec("r1", TerminalState.Landed, terminalBody: "Mun"));

            Assert.Contains("terminalOrbitBody=Mun", line);
        }

        [Fact]
        public void IsSurfaceTerminalState_CoversExactlyLandedAndSplashed()
        {
            Assert.True(ParsekFlight.IsSurfaceTerminalState(TerminalState.Landed));
            Assert.True(ParsekFlight.IsSurfaceTerminalState(TerminalState.Splashed));
            foreach (var other in new TerminalState?[]
                     {
                         TerminalState.Orbiting, TerminalState.SubOrbital,
                         TerminalState.Destroyed, TerminalState.Recovered,
                         TerminalState.Docked, TerminalState.Boarded, null,
                     })
            {
                Assert.False(ParsekFlight.IsSurfaceTerminalState(other),
                    $"{other?.ToString() ?? "null"} must not take the surface-first branch");
            }
        }

        [Fact]
        public void FormatCommitTerminalLine_LandedWithNoSurfaceBodyStillRendersNullToken()
        {
            string line = ParsekFlight.FormatCommitTerminalLine(
                Rec("r1", TerminalState.Landed));

            Assert.Contains("terminalOrbitBody=(null)", line);
        }

        [Fact]
        public void FormatCommitTerminalLine_ForeignBodyIsDistinguishableFromHome()
        {
            string mun = ParsekFlight.FormatCommitTerminalLine(
                Rec("r1", TerminalState.Orbiting, "Mun"));
            string kerbin = ParsekFlight.FormatCommitTerminalLine(
                Rec("r1", TerminalState.Orbiting, "Kerbin"));

            // The regression this guards: a commit in a FOREIGN SOI must not read
            // identically to one at the home body.
            Assert.NotEqual(mun, kerbin);
            Assert.Contains("terminalOrbitBody=Mun", mun);
            Assert.Contains("terminalOrbitBody=Kerbin", kerbin);
        }

        [Fact]
        public void FormatCommitTerminalLine_SubOrbitalIsDistinguishableFromOrbiting()
        {
            string orbiting = ParsekFlight.FormatCommitTerminalLine(
                Rec("r1", TerminalState.Orbiting, "Minmus"));
            string subOrbital = ParsekFlight.FormatCommitTerminalLine(
                Rec("r1", TerminalState.SubOrbital, "Minmus"));

            Assert.NotEqual(orbiting, subOrbital);
            Assert.Contains("terminalState=Orbiting", orbiting);
            Assert.Contains("terminalState=SubOrbital", subOrbital);
        }

        [Fact]
        public void FormatCommitTerminalLine_NullTerminalFieldsRenderAsNullToken()
        {
            string line = ParsekFlight.FormatCommitTerminalLine(Rec("r1"));

            Assert.Equal(
                "CommitTreeFlight terminal: rec=r1 terminalState=(null) terminalOrbitBody=(null)",
                line);
        }

        [Fact]
        public void FormatCommitTerminalLine_NullRecordingDoesNotThrow()
        {
            string line = ParsekFlight.FormatCommitTerminalLine(null);

            Assert.Equal(
                "CommitTreeFlight terminal: rec=(null) terminalState=(null) terminalOrbitBody=(null)",
                line);
        }

        [Fact]
        public void FormatCommitTerminalSummaryLine_NamesRootRecording()
        {
            var root = Rec("root-1", TerminalState.Orbiting, "Mun");
            var tree = TreeWith(root, Rec("debris-1", TerminalState.Destroyed));

            string line = ParsekFlight.FormatCommitTerminalSummaryLine(tree);

            Assert.Contains("2 recordings", line);
            Assert.Contains("rec=root-1", line);
            Assert.Contains("terminalState=Orbiting", line);
            Assert.Contains("terminalOrbitBody=Mun", line);
        }

        [Fact]
        public void FormatCommitTerminalSummaryLine_KeepsTheHarnessLogContractTokenShape()
        {
            // The B11/B12/B13/B14/B16 specs pin
            // "CommitTreeFlight terminal: rec=[\w-]+ terminalState=... terminalOrbitBody=..."
            // as required commit evidence. Above the per-line cap the summary REPLACES
            // the per-recording lines, so it must still satisfy that regex for the
            // root recording or a debris-heavy tree reds a green flight with
            // "required pattern not matched".
            var root = Rec("abc123def456", TerminalState.Orbiting, "Mun");
            var tree = TreeWith(root, Rec("debris0", TerminalState.Destroyed));

            string line = ParsekFlight.FormatCommitTerminalSummaryLine(tree);

            Assert.Matches(
                @"CommitTreeFlight terminal: rec=[\w-]+ terminalState=Orbiting terminalOrbitBody=Mun",
                line);
        }

        [Fact]
        public void FormatCommitTerminalSummaryLine_UsesTheSameSurfaceFirstPrecedence()
        {
            // The summary REPLACES the per-recording lines above the cap, so it must
            // not report a different body for the same root recording.
            var root = Rec("root-1", TerminalState.Landed,
                           terminalBody: "Mun", surfaceBody: "Kerbin");
            var tree = TreeWith(root, Rec("debris-1", TerminalState.Destroyed));

            string line = ParsekFlight.FormatCommitTerminalSummaryLine(tree);

            Assert.Contains("terminalState=Landed", line);
            Assert.Contains("terminalOrbitBody=Kerbin", line);
            Assert.Contains(
                "terminalOrbitBody=Kerbin",
                ParsekFlight.FormatCommitTerminalLine(root));
        }

        // --- Live-site batching ------------------------------------------------

        [Fact]
        public void LogCommitTerminalVerdicts_BoundedTree_LogsOneLinePerRecording()
        {
            var tree = TreeWith(
                Rec("root-1", TerminalState.Orbiting, "Mun"),
                Rec("debris-1", TerminalState.SubOrbital, "Kerbin"),
                Rec("debris-2", TerminalState.Destroyed));

            ParsekFlight.LogCommitTerminalVerdicts(tree);

            Assert.Equal(3, logLines.Count(l => l.Contains("CommitTreeFlight terminal: rec=")));
            Assert.Contains(logLines, l =>
                l.Contains("[Flight]")
                && l.Contains("CommitTreeFlight terminal: rec=root-1")
                && l.Contains("terminalState=Orbiting")
                && l.Contains("terminalOrbitBody=Mun"));
            Assert.Contains(logLines, l =>
                l.Contains("CommitTreeFlight terminal: rec=debris-2")
                && l.Contains("terminalState=Destroyed")
                && l.Contains("terminalOrbitBody=(null)"));
            Assert.DoesNotContain(logLines, l => l.Contains("per-line cap"));
        }

        [Fact]
        public void LogCommitTerminalVerdicts_OverCap_LogsSingleSummaryNamingRoot()
        {
            var recordings = new List<Recording>
            {
                Rec("root-1", TerminalState.Orbiting, "Minmus"),
            };
            for (int i = 0; i < ParsekFlight.CommitTerminalLogLimit; i++)
                recordings.Add(Rec("debris-" + i, TerminalState.Destroyed));

            var tree = TreeWith(recordings.ToArray());
            Assert.True(tree.Recordings.Count > ParsekFlight.CommitTerminalLogLimit);

            ParsekFlight.LogCommitTerminalVerdicts(tree);

            // The single summary line carries the per-recording token shape for the
            // root recording (the harness logContract evidence), plus the cap marker.
            Assert.Single(logLines.Where(l => l.Contains("CommitTreeFlight terminal: rec=")));
            Assert.Single(logLines.Where(l => l.Contains("per-line cap")));
            Assert.Contains(logLines, l =>
                l.Contains("[Flight]")
                && l.Contains("CommitTreeFlight terminal: rec=root-1")
                && l.Contains("terminalState=Orbiting")
                && l.Contains("terminalOrbitBody=Minmus")
                && l.Contains("21 recordings"));
        }

        [Fact]
        public void LogCommitTerminalVerdicts_EmptyOrNullTree_LogsWithoutThrowing()
        {
            ParsekFlight.LogCommitTerminalVerdicts(new RecordingTree { TreeName = "Empty" });
            ParsekFlight.LogCommitTerminalVerdicts(null);

            Assert.Equal(
                2,
                logLines.Count(l => l.Contains("CommitTreeFlight terminal: no recordings in tree")));
            Assert.Contains(logLines, l => l.Contains("'Empty'"));
            Assert.Contains(logLines, l => l.Contains("'(null)'"));
        }
    }
}
