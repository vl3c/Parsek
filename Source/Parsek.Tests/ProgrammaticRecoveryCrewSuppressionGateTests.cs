using System;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The H2 guard on the P9a kerbal-experience handler
    /// (<c>GameStateRecorder.OnVesselRecoveryProcessingForExperience</c>) reads
    /// <c>SuppressCrewEvents</c> so Parsek's OWN programmatic recoveries do not credit
    /// career XP for a recovery the player never performed. That guard is only worth
    /// anything if the recoveries it is meant to catch actually set the flag — and when the
    /// facet shipped, none of the three did, so the guard guarded nothing.
    ///
    /// <para>
    /// Stock <c>VesselRecovery</c> archives every crew member's flight log and fires
    /// <c>onVesselRecoveryProcessing</c> unconditionally on every path, so there is no way to
    /// tell a Parsek housekeeping recovery from a player one at the handler. The
    /// discrimination has to happen at the call site, which is what these cells hold in
    /// place: one behavioural cell on the pure guard, and a source gate over the three
    /// production <c>ShipConstruction.RecoverVesselFromFlight</c> call sites.
    /// </para>
    /// </summary>
    public class ProgrammaticRecoveryCrewSuppressionGateTests
    {
        // ================================================================
        // Behaviour: a suppressed recovery emits no ExperienceGained event.
        // ================================================================

        [Fact]
        public void SuppressedRecovery_SkipsTheExperienceCapture()
        {
            // The handler's only exit before any GameStateEvent is emitted. With
            // SuppressCrewEvents set, a recovery produces no ExperienceGained row.
            Assert.True(GameStateRecorder.ShouldSkipExperienceCapture(
                isReplayingActions: false,
                suppressCrewEvents: true,
                isGhostMapVessel: false,
                isRewinding: false));
        }

        [Fact]
        public void UnsuppressedPlayerRecovery_StillCaptures()
        {
            // The counterweight: the guard must not swallow a real player recovery.
            Assert.False(GameStateRecorder.ShouldSkipExperienceCapture(
                isReplayingActions: false,
                suppressCrewEvents: false,
                isGhostMapVessel: false,
                isRewinding: false));
        }

        [Fact]
        public void EveryOtherGuardStillSkipsIndependently()
        {
            Assert.True(GameStateRecorder.ShouldSkipExperienceCapture(true, false, false, false));
            Assert.True(GameStateRecorder.ShouldSkipExperienceCapture(false, false, true, false));
            Assert.True(GameStateRecorder.ShouldSkipExperienceCapture(false, false, false, true));
        }

        // ================================================================
        // Source gate: the three production call sites stay wrapped.
        // ================================================================

        [Theory]
        [InlineData("Controllers/ParsekFlight.cs", 2)]
        [InlineData("Controllers/VesselSpawner.cs", 1)]
        public void EveryProductionRecoverVesselFromFlightCallIsCrewSuppressed(
            string relPath, int expectedCallSites)
        {
            string src = ReadParsekSource(relPath);
            var lines = src.Split('\n');

            int found = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int idx = line.IndexOf("ShipConstruction.RecoverVesselFromFlight", StringComparison.Ordinal);
                if (idx < 0) continue;
                // Skip the token when it only appears inside a comment.
                int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
                if (commentIdx >= 0 && commentIdx < idx) continue;

                found++;

                // Walk back over the preceding lines looking for the guard that opens
                // this call's block. A short window is enough: the guard is written
                // immediately above the call, and stopping at the enclosing statement
                // keeps an unrelated guard further up from counting.
                bool suppressed = false;
                for (int back = i - 1; back >= 0 && back >= i - 6; back--)
                {
                    if (lines[back].Contains("SuppressionGuard.Crew()"))
                    {
                        suppressed = true;
                        break;
                    }
                }

                Assert.True(suppressed,
                    $"{relPath} line {i + 1}: ShipConstruction.RecoverVesselFromFlight must be "
                    + "wrapped in `using (SuppressionGuard.Crew())`. Stock VesselRecovery fires "
                    + "onVesselRecoveryProcessing unconditionally, so an unwrapped Parsek "
                    + "housekeeping recovery credits the crew career XP for a recovery the "
                    + "player never performed.");
            }

            Assert.True(found == expectedCallSites,
                $"{relPath}: expected {expectedCallSites} production "
                + $"ShipConstruction.RecoverVesselFromFlight call site(s), found {found}. "
                + "A new call site needs its own crew suppression and this count updated.");
        }

        // ================================================================
        // SPAWNED-VESSEL-RECOVERED-OUTSIDE-FLIGHT-RESPAWNS-ON-SANDBOX (ruling 3): the
        // VesselRecovered row is written only for PLAYER recoveries. The writer refuses
        // under SuppressCrewEvents itself (VesselRecoveredRowTests pins that); this gate
        // holds the single production call site inside the else-branch of the same
        // SuppressCrewEvents filter in ParsekScenario.OnVesselRecovered.
        // ================================================================

        [Fact]
        public void VesselRecoveredRowWriter_IsCalledOnlyOnTheUnsuppressedBranch()
        {
            string src = ReadParsekSource("Controllers/ParsekScenario.cs");
            var lines = src.Replace("\r\n", "\n").Split('\n');

            int callLine = -1;
            int calls = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int idx = line.IndexOf("LedgerOrchestrator.OnRealVesselRecovered(", StringComparison.Ordinal);
                if (idx < 0) continue;
                int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
                if (commentIdx >= 0 && commentIdx < idx) continue;
                calls++;
                callLine = i;
            }
            Assert.True(calls == 1,
                $"ParsekScenario.cs: expected exactly 1 LedgerOrchestrator.OnRealVesselRecovered call, found {calls}");

            int elseLine = -1;
            int ifLine = -1;
            for (int back = callLine - 1; back >= 0 && back >= callLine - 30; back--)
            {
                string trimmed = lines[back].Trim();
                if (elseLine < 0 && trimmed == "else")
                    elseLine = back;
                if (elseLine >= 0 && trimmed == "if (GameStateRecorder.SuppressCrewEvents)")
                {
                    ifLine = back;
                    break;
                }
            }

            Assert.True(elseLine > 0 && ifLine >= 0 && ifLine < elseLine,
                $"ParsekScenario.cs line {callLine + 1}: LedgerOrchestrator.OnRealVesselRecovered "
                + "must sit in the else-branch of `if (GameStateRecorder.SuppressCrewEvents)`. "
                + "Parsek's own programmatic recoveries run crew-suppressed and must not write "
                + "vessel recovery evidence (owner ruling 3, 2026-10-03).");
        }

        private static string ReadParsekSource(string relPath)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string path = Path.Combine(
                root, "Source", "Parsek", relPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                path = Path.Combine(root, "Parsek", relPath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "Source file not found at " + path);
            // VesselSpawner, ParsekFlight and ParsekScenario are partial classes; each gate reads
            // every split file as one text.
            if (relPath == "Controllers/VesselSpawner.cs")
                return SourceScanText.StripCSharpComments(VesselSpawnerSourceFiles.ReadAll(Path.GetDirectoryName(path)));
            if (relPath == "Controllers/ParsekFlight.cs")
                return SourceScanText.StripCSharpComments(ParsekFlightSourceFiles.ReadAll(Path.GetDirectoryName(path)));
            return SourceScanText.StripCSharpComments(ParsekScenarioSourceFiles.ReadText(path));
        }
    }
}
