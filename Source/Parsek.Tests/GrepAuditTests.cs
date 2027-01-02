using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Allowlist-shaped grep-audit CI gates.
    ///
    /// <para><b>ERS/ELS</b> (Phase 3 of Rewind-to-Staging, design §11.7): runs
    /// <c>scripts/grep-audit-ers-els.ps1</c> against the current source tree and
    /// asserts exit 0 — i.e. every <c>RecordingStore.CommittedRecordings</c> and
    /// <c>Ledger.Actions</c> reader outside the allowlist is a build break.</para>
    ///
    /// <para><b>UI complexity mode</b> (Phase 8 of Basic / Advanced UI mode,
    /// design §13.4): runs <c>scripts/grep-audit-ui-complexity-mode.ps1</c> and
    /// asserts exit 0 — i.e. the mode vocabulary appearing in any file outside
    /// the UI / deferred-apply / settings allowlist is a build break. That is the
    /// mechanical enforcement of the design §9 visibility-only invariant.</para>
    ///
    /// <para><b>Background threads</b>: runs
    /// <c>scripts/grep-audit-background-threads.ps1</c> and asserts exit 0, i.e.
    /// any thread-start site (<c>new Thread</c>, <c>Task.Run</c>,
    /// <c>Task.Factory.StartNew</c>, <c>new Task</c> / <c>ContinueWith</c>,
    /// <c>ThreadPool.*QueueUserWorkItem</c>,
    /// <c>Parallel.*</c>, <c>System.Threading.Timer</c> / <c>System.Timers.Timer</c>)
    /// in <c>Source/Parsek</c> outside the (empty) allowlist is a build break.
    /// KSP pins <c>CultureInfo.CreateSpecificCulture("en")</c> on the MAIN thread
    /// only, and the InvariantCulture rule in <c>.claude/CLAUDE.md</c> lets the
    /// culture-sensitive <c>ParsekLog.*</c> format specifiers stand on that pin;
    /// this gate is what keeps the "Parsek starts no threads" premise true.</para>
    ///
    /// <para><b>Rewind file paths</b> (design-recorder-format-step.md R-6): runs
    /// <c>scripts/grep-audit-rewind-file-paths.ps1</c>, i.e. a <c>File.Exists</c> /
    /// <c>File.Copy</c> / <c>ConfigNode.Load</c> in a file that builds a rewind point or
    /// launch save path, outside the pinned allowlist, is a build break: a reader on the
    /// logical <c>.sfs</c> path misses every compressed file.</para>
    ///
    /// <para>When <c>pwsh</c> is unavailable on PATH, each gate falls back to an
    /// equivalent managed scan (same patterns, same allowlist semantics) so the
    /// gate still runs instead of silently skipping — e.g. on a future CI runner
    /// image without PowerShell. Mirrors the fallback shape of the other
    /// GrepAudit* gate files.</para>
    /// </summary>
    public partial class GrepAuditTests
    {
        [Fact]
        public void GrepAudit_AllRawAccessIsAllowlisted()
        {
            RunGrepAuditScript("grep-audit-ers-els.ps1", RunManagedErsElsAudit);
        }

        [Fact]
        public void GrepAudit_UiComplexityModeVocabularyIsAllowlisted()
        {
            RunGrepAuditScript("grep-audit-ui-complexity-mode.ps1", RunManagedUiComplexityModeAudit);
        }

        [Fact]
        public void GrepAudit_SourceParsekStartsNoBackgroundThreads()
        {
            RunGrepAuditScript("grep-audit-background-threads.ps1", RunManagedBackgroundThreadsAudit);
        }

        [Fact]
        public void GrepAudit_OnlyTheCollectorDeletesParsekFiles()
        {
            RunGrepAuditScript("grep-audit-parsek-file-deletes.ps1", RunManagedParsekFileDeletesAudit);
        }

        [Fact]
        public void GrepAudit_RewindFilePathReadsAreAllowlisted()
        {
            RunGrepAuditScript("grep-audit-rewind-file-paths.ps1", RunManagedRewindFilePathsAudit);
        }

        [Fact]
        public void RewindFilePaths_PlantedPlainPathRead_IsRed()
        {
            // The gate's own red (design-recorder-format-step.md R-6): a .sfs-only read of a
            // rewind point planted in an unlisted file, and a second one planted in a pinned
            // file (its count moves), both fail; the unplanted tree passes.
            string repoRoot = ResolveRepoRoot();
            string[] allowlist = File.ReadAllLines(
                Path.Combine(repoRoot, "scripts", "rewind-file-paths-allowlist.txt"));
            var files = LoadParsekSourceFiles(repoRoot);
            Assert.Empty(RewindFilePathViolations(allowlist, files));

            var planted = new Dictionary<string, string[]>(files, StringComparer.OrdinalIgnoreCase);
            planted["Source/Parsek/Missions/MissionStore.cs"] = new[]
            {
                "string p = RecordingPaths.ResolveSaveScopedPath(rp.QuicksaveFilename);",
                "bool present = File.Exists(p);",
            };
            var unlisted = RewindFilePathViolations(allowlist, planted);
            Assert.Contains(unlisted, v => v.StartsWith("Source/Parsek/Missions/MissionStore.cs:2:", StringComparison.Ordinal));

            var pinned = new Dictionary<string, string[]>(files, StringComparer.OrdinalIgnoreCase);
            var gate = new List<string>(pinned["Source/Parsek/Rewind/RewindInvoker.Gate.cs"]);
            gate.Add("ConfigNode extra = ConfigNode.Load(ResolveAbsoluteQuicksavePath(rp));");
            pinned["Source/Parsek/Rewind/RewindInvoker.Gate.cs"] = gate.ToArray();
            var moved = RewindFilePathViolations(allowlist, pinned);
            Assert.Contains(moved, v => v.Contains("Source/Parsek/Rewind/RewindInvoker.Gate.cs: pinned 1"));

            // The scan reads code, not comments: the same read inside comments passes.
            var commented = new Dictionary<string, string[]>(files, StringComparer.OrdinalIgnoreCase);
            commented["Source/Parsek/Missions/MissionStore.cs"] = new[]
            {
                "string p = RecordingPaths.ResolveSaveScopedPath(rp.QuicksaveFilename);",
                "// bool present = File.Exists(p);",
                "/* File.Copy(p, q); */ int x = 0;",
                "string s = \"//\" + \"x\"; bool b = File.Exists(p); /* a",
                "   ConfigNode.Load(p) */",
            };
            var stillRed = RewindFilePathViolations(allowlist, commented);
            Assert.Contains(stillRed, v => v.StartsWith("Source/Parsek/Missions/MissionStore.cs:4:", StringComparison.Ordinal));
            Assert.DoesNotContain(stillRed, v => v.StartsWith("Source/Parsek/Missions/MissionStore.cs:2:", StringComparison.Ordinal));
            Assert.DoesNotContain(stillRed, v => v.StartsWith("Source/Parsek/Missions/MissionStore.cs:3:", StringComparison.Ordinal));
            Assert.DoesNotContain(stillRed, v => v.StartsWith("Source/Parsek/Missions/MissionStore.cs:5:", StringComparison.Ordinal));
        }

        [Fact]
        public void ParsekFileDeletes_PlantedDeleteUnderRecordings_IsRed()
        {
            // The gate's own red: a delete planted in an unlisted file, and a second delete
            // planted in a pinned file (its count moves), both fail; the unplanted tree passes.
            string repoRoot = ResolveRepoRoot();
            string[] allowlist = File.ReadAllLines(
                Path.Combine(repoRoot, "scripts", "parsek-file-deletes-allowlist.txt"));
            var files = LoadParsekSourceFiles(repoRoot);
            Assert.Empty(ParsekFileDeleteViolations(allowlist, files));

            var planted = new Dictionary<string, string[]>(files, StringComparer.OrdinalIgnoreCase);
            planted["Source/Parsek/Missions/MissionStore.cs"] = new[]
            {
                "string p = RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildTrajectoryRelativePath(id));",
                "File.Delete(p);",
            };
            var unlisted = ParsekFileDeleteViolations(allowlist, planted);
            Assert.Contains(unlisted, v => v.StartsWith("Source/Parsek/Missions/MissionStore.cs:2:", StringComparison.Ordinal));

            var pinned = new Dictionary<string, string[]>(files, StringComparer.OrdinalIgnoreCase);
            var recorder = new List<string>(pinned["Source/Parsek/Recording/FlightRecorder.StartRecording.cs"]);
            recorder.Add("System.IO.File.Delete(RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildRewindSaveRelativePath(name)));");
            pinned["Source/Parsek/Recording/FlightRecorder.StartRecording.cs"] = recorder.ToArray();
            var moved = ParsekFileDeleteViolations(allowlist, pinned);
            Assert.Contains(moved, v => v.Contains("Source/Parsek/Recording/FlightRecorder.StartRecording.cs: pinned 3"));
        }

        [Fact]
        public void UiComplexityMode_ProbeInAFileTheFolderMoveBroughtIntoUi_IsRed()
        {
            // The UI/ prefix exempts the gated draw paths. The 2026-11-14 folder move put 22
            // scanned root files (stock-screen annotations, budget and reservation helpers,
            // formatting, the toolbar registration) into UI/, and the prefix exempted them
            // silently until '!' entries kept them scanned. A mode read planted in one of them
            // must red, like one in a root file or another module; one planted in a draw path
            // the prefix has always exempted must not.
            string repoRoot = ResolveRepoRoot();
            string[] allowlist = File.ReadAllLines(
                Path.Combine(repoRoot, "scripts", "ui-complexity-mode-audit-allowlist.txt"));
            var files = LoadParsekSourceFiles(repoRoot);
            int hits;
            Assert.Empty(AllowlistAuditViolations(allowlist, files, UiComplexityModeLineMatches, out hits, UiComplexityModeTokens));
            Assert.True(hits > 0, "the UI complexity-mode scan saw no hit at all");

            const string probe = "            bool basic = ParsekUI.AppliedUiComplexityMode == UiComplexityMode.Basic;";
            foreach (string target in new[]
                     {
                         "Source/Parsek/UI/ResourceBudget.cs",
                         "Source/Parsek/UI/StockUiDecorationQuery.cs",
                         "Source/Parsek/UI/CurrencyReservationOverlay.cs",
                         "Source/Parsek/GameActions/LedgerTrace.cs",
                         "Source/Parsek/UiModeProbe.cs",
                     })
            {
                var planted = new Dictionary<string, string[]>(files, StringComparer.OrdinalIgnoreCase);
                string[] body;
                var lines = new List<string>(planted.TryGetValue(target, out body) ? body : new string[0]);
                lines.Add(probe);
                planted[target] = lines.ToArray();
                List<string> red = AllowlistAuditViolations(allowlist, planted, UiComplexityModeLineMatches, out hits, UiComplexityModeTokens);
                Assert.True(red.Any(v => v.StartsWith(target + ":", StringComparison.Ordinal)),
                    "a mode read planted in " + target + " passes the UI complexity-mode gate");
            }

            var exempt = new Dictionary<string, string[]>(files, StringComparer.OrdinalIgnoreCase);
            const string drawPath = "Source/Parsek/UI/TimelineWindowUI.cs";
            Assert.True(exempt.ContainsKey(drawPath), "the exempt draw path moved: " + drawPath);
            exempt[drawPath] = new List<string>(exempt[drawPath]) { probe }.ToArray();
            Assert.Empty(AllowlistAuditViolations(allowlist, exempt, UiComplexityModeLineMatches, out hits, UiComplexityModeTokens));

            // Each '!' entry names a file that exists and that a prefix would otherwise exempt.
            foreach (string raw in allowlist)
            {
                string entry = raw.Trim();
                if (!entry.StartsWith("!", StringComparison.Ordinal)) continue;
                string path = entry.Substring(1).Trim();
                Assert.True(files.ContainsKey(path), "still-scanned entry names no file: " + path);
                Assert.StartsWith("Source/Parsek/UI/", path, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void GrepAudit_GuiMockWriteSetIsUiOnly()
        {
            RunGrepAuditScript("grep-audit-gui-mock-writeset.ps1", RunManagedGuiMockWriteSetAudit);
        }

        [Fact]
        public void GrepAudit_GuiMockWriteSetScanIsNotVacuous()
        {
            // Anti-vacuity for the gate above, over SYNTHETIC lines rather than over the
            // tree: the gallery files' own headers name every store they do not touch, so
            // a scan that read comments would fire on the prose that documents the rule
            // and would have to be silenced by deleting the explanation.
            Assert.Empty(GuiMockLineViolations(
                "            // RecordingStore.CommittedRecordings is never read here."));
            Assert.Empty(GuiMockLineViolations(
                "        /// <para>Never calls MissionStore.Missions.</para>"));
            // A literal is not code either: a state's Covers keys are literals like
            // "RosterStatus.Lost", and the mask is what keeps them from reading as types.
            Assert.Empty(GuiMockLineViolations(
                "                new[] { \"RosterStatus.Lost\", \"KerbalEndState.Dead\" },"));
            // An allowlisted type is clean.
            Assert.Empty(GuiMockLineViolations(
                "            return MissionStructureListBuilder.Build(tree, structure);"));
        }

        [Fact]
        public void GrepAudit_GuiMockWriteSetCatchesEveryWriteTheDenylistMissed()
        {
            // THE REGRESSION CELLS. Each of these three passed the first version of this
            // gate - the denylist - and each is a real write into shared state. They are
            // pinned as NEGATIVE cases so the allowlist cannot quietly become a denylist
            // again.
            foreach (string line in new[]
                     {
                         "            Ledger.AddActions(actions);",
                         "            CrewReservationManager.ClearReplacementsInternal();",
                         "            RS.ResetForTesting();",
                         "            RecordingStore.ClearCommittedInternal();",
                         "            MissionStore.Missions.Clear();",
                         "            RouteStore.CommittedRoutes.Clear();",
                         "            EffectiveState.ComputeERS();",
                         "            GamePersistence.SaveGame(\"x\", \"y\", SaveMode.OVERWRITE);",
                     })
            {
                List<string> hits = GuiMockLineViolations(line);
                Assert.True(hits.Count > 0,
                    "the write-set gate accepts '" + line.Trim()
                    + "', which reaches shared state from a gallery file");
            }

            // And the ALIAS, which is how RS.ResetForTesting() got in: banned outright,
            // because an alias defeats a name-based gate by construction.
            List<string> aliasHits = GuiMockLineViolations(
                "using RS = Parsek.RecordingStore;");
            Assert.Single(aliasHits);
            Assert.StartsWith("[alias]", aliasHits[0], StringComparison.Ordinal);
        }

        [Fact]
        public void GrepAudit_GuiMockAllowlistMirrorsTheScriptsOwn()
        {
            // Two copies of one list, so a type added to the script and not here (or the
            // reverse) would make the managed fallback and the pwsh gate disagree - and on
            // a runner without pwsh only the fallback runs.
            string path = Path.Combine(ResolveRepoRoot(), "scripts",
                                       "grep-audit-gui-mock-writeset.ps1");
            Assert.True(File.Exists(path), "the script moved: " + path);
            string src = File.ReadAllText(path);
            int at = src.IndexOf("$allowedTypes = @(", StringComparison.Ordinal);
            Assert.True(at > 0, "the $allowedTypes initializer moved");
            int end = src.IndexOf("\n)", at, StringComparison.Ordinal);
            Assert.True(end > at, "the $allowedTypes initializer has no terminator");
            var scriptTypes = new List<string>();
            foreach (Match m in Regex.Matches(src.Substring(at, end - at), @"'([A-Za-z0-9_]+)'"))
                scriptTypes.Add(m.Groups[1].Value);

            Assert.Equal(
                GuiMockAllowedTypes.OrderBy(t => t, StringComparer.Ordinal).ToArray(),
                scriptTypes.OrderBy(t => t, StringComparer.Ordinal).ToArray());
        }

        private static void RunGrepAuditScript(string scriptFileName, Action<string> managedFallback)
        {
            // Cross-platform pwsh probe (PowerShell 7 ships on ubuntu-latest CI
            // runners, so this gate runs there too); when the binary is genuinely
            // absent from PATH, fall back to an equivalent managed scan so the
            // gate still runs instead of silently skipping. Mirrors the probe +
            // fallback shape of the other GrepAudit* gate files.
            string pwshPath;
            if (!TryFindExecutable("pwsh", out pwshPath)
                && !TryFindExecutable("pwsh.exe", out pwshPath))
            {
                managedFallback(ResolveRepoRoot());
                return;
            }

            string repoRoot = ResolveRepoRoot();
            string scriptPath = Path.Combine(repoRoot, "scripts", scriptFileName);
            Assert.True(File.Exists(scriptPath),
                "grep-audit script missing: " + scriptPath);

            var psi = new ProcessStartInfo
            {
                FileName = pwshPath,
                Arguments = string.Format(
                    "-NoProfile -File \"{0}\" -RepoRoot \"{1}\"",
                    scriptPath, repoRoot),
                WorkingDirectory = repoRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            var stdout = new StringBuilder();
            var stderr = new StringBuilder();

            using (var proc = new Process { StartInfo = psi })
            {
                proc.OutputDataReceived += (_, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
                proc.ErrorDataReceived += (_, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };
                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                bool finished = proc.WaitForExit(60_000);
                Assert.True(finished,
                    "grep-audit script did not finish within 60s: " + scriptFileName);
                // Flush async reads.
                proc.WaitForExit();

                string combined = "stdout:\n" + stdout + "\nstderr:\n" + stderr;
                Assert.True(proc.ExitCode == 0,
                    "grep-audit script " + scriptFileName + " exited with "
                        + proc.ExitCode + ".\n" + combined);
            }
        }

        // Managed mirror of scripts/grep-audit-ers-els.ps1: the same two regexes,
        // one hit per line maximum (the script breaks after the first matching
        // pattern), allowlisted via scripts/ers-els-audit-allowlist.txt.
        // IgnoreCase mirrors PowerShell's -match, which is case-insensitive by
        // default — the script also fires on e.g. an instance-variable read
        // spelled 'ledger.Actions', and so must this fallback.
        private static void RunManagedErsElsAudit(string repoRoot)
        {
            var patterns = new[]
            {
                new Regex(@"\.CommittedRecordings\b", RegexOptions.IgnoreCase),
                new Regex(@"\bLedger\.Actions\b", RegexOptions.IgnoreCase),
            };
            RunManagedAllowlistAudit(
                repoRoot, "ers-els-audit-allowlist.txt", "ERS/ELS raw-access",
                line =>
                {
                    foreach (Regex pattern in patterns)
                    {
                        if (pattern.IsMatch(line)) return true;
                    }
                    return false;
                });
        }

        // Managed mirror of scripts/grep-audit-ui-complexity-mode.ps1: the same
        // five case-sensitive SUBSTRING tokens (deliberately not word-boundary
        // matches — see the script header), allowlisted via
        // scripts/ui-complexity-mode-audit-allowlist.txt.
        private static void RunManagedUiComplexityModeAudit(string repoRoot)
        {
            RunManagedAllowlistAudit(
                repoRoot, "ui-complexity-mode-audit-allowlist.txt", "UI complexity-mode",
                UiComplexityModeLineMatches, anyOfTokens: UiComplexityModeTokens);
        }

        private static readonly string[] UiComplexityModeTokens =
        {
            "UiComplexityMode",
            "UiSurfaceVisibility",
            "UiSurface",
            "uiComplexityMode",
        };

        internal static bool UiComplexityModeLineMatches(string line)
        {
            foreach (string token in UiComplexityModeTokens)
            {
                if (line.IndexOf(token, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        // Managed mirror of scripts/grep-audit-background-threads.ps1: the same
        // case-sensitive SUBSTRING tokens over RAW lines (comments included, like
        // the sibling gates), allowlisted via
        // scripts/background-threads-audit-allowlist.txt. Zero hits is the
        // healthy state here, so the shared walk runs with expectHits: false.
        private static readonly string[] BackgroundThreadTokens =
        {
            "new Thread(",
            "Task.Run(",
            "Task.Factory.StartNew(",
            "new Task(",
            ".ContinueWith(",
            "ThreadPool.QueueUserWorkItem(",
            "ThreadPool.UnsafeQueueUserWorkItem(",
            "Parallel.",
            "System.Threading.Timer",
            "System.Timers.Timer",
            "new Timer(",
        };

        private static void RunManagedBackgroundThreadsAudit(string repoRoot)
        {
            string[] tokens = BackgroundThreadTokens;
            RunManagedAllowlistAudit(
                repoRoot, "background-threads-audit-allowlist.txt", "background-thread",
                line =>
                {
                    foreach (string token in tokens)
                    {
                        if (line.IndexOf(token, StringComparison.Ordinal) >= 0) return true;
                    }
                    return false;
                },
                expectHits: false,
                anyOfTokens: tokens,
                failureHint:
                    "Parsek must run on KSP's main thread only: the CultureInfo.CreateSpecificCulture(\"en\") "
                    + "pin from HighLogic.Awake is PER-THREAD, so code on any other thread formats ParsekLog "
                    + "output under the OS culture. See the InvariantCulture rule under 'KSP API & code "
                    + "gotchas' in .claude/CLAUDE.md.");
        }

        internal static readonly string[] ParsekFileDeleteTokens =
        {
            "File.Delete(",
            "File.Move(",
            "File.Replace(",
            "Directory.Delete(",
        };

        // Every caller here replaces a planted file's array with a new one and never writes
        // into an array, so the arrays are read once per process and shared; each caller gets
        // its own dictionary. Shared arrays keep their joined text (RawLinesHoldAny) too.
        private static readonly object ParsekSourceFilesLock = new object();
        private static string parsekSourceFilesRoot;
        private static Dictionary<string, string[]> parsekSourceFiles;

        private static Dictionary<string, string[]> LoadParsekSourceFiles(string repoRoot)
        {
            lock (ParsekSourceFilesLock)
            {
                if (parsekSourceFiles == null || parsekSourceFilesRoot != repoRoot)
                {
                    parsekSourceFiles = ReadParsekSourceFiles(repoRoot);
                    parsekSourceFilesRoot = repoRoot;
                }
                return new Dictionary<string, string[]>(parsekSourceFiles, StringComparer.OrdinalIgnoreCase);
            }
        }

        private static Dictionary<string, string[]> ReadParsekSourceFiles(string repoRoot)
        {
            string sourceRoot = Path.Combine(repoRoot, "Source", "Parsek");
            Assert.True(Directory.Exists(sourceRoot), "source root not found: " + sourceRoot);
            string repoRootNorm = repoRoot.Replace('\\', '/');
            var files = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in Directory.EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories))
            {
                string rel = path.Replace('\\', '/');
                if (rel.StartsWith(repoRootNorm, StringComparison.OrdinalIgnoreCase))
                    rel = rel.Substring(repoRootNorm.Length).TrimStart('/');
                files[rel] = SourceTextCache.ReadAllLines(path);
            }
            return files;
        }

        /// <summary>
        /// Managed mirror of <c>scripts/grep-audit-parsek-file-deletes.ps1</c>, pure over the
        /// allowlist lines and the (repo-relative path, raw lines) set: an unlisted file with a
        /// hit, a pinned file whose count differs, and a pinned entry with no hits are
        /// violations. Owner entries and directory prefixes allow any count.
        /// </summary>
        internal static List<string> ParsekFileDeleteViolations(
            IEnumerable<string> allowlistLines, IDictionary<string, string[]> files)
        {
            var owners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pins = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var prefixes = new List<string>();
            var violations = new List<string>();
            foreach (string rawLine in allowlistLines)
            {
                string entry = rawLine.Trim();
                if (entry.Length == 0 || entry.StartsWith("#", StringComparison.Ordinal))
                    continue;
                string[] parts = entry.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                string path = parts[0].Replace('\\', '/');
                if (parts.Length > 2)
                {
                    violations.Add("bad allowlist entry: " + entry);
                    continue;
                }
                if (path.EndsWith("/", StringComparison.Ordinal))
                    prefixes.Add(path);
                else if (parts.Length == 2)
                {
                    if (int.TryParse(parts[1], out int n)) pins[path] = n;
                    else violations.Add("bad allowlist count: " + entry);
                }
                else
                    owners.Add(path);
            }

            var filesWithHits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in files.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                string rel = kvp.Key;
                if (!RawLinesHoldAny(kvp.Value, ParsekFileDeleteTokens)) continue;
                var hits = new List<string>();
                string[] lines = kvp.Value;
                for (int i = 0; i < lines.Length; i++)
                {
                    foreach (string token in ParsekFileDeleteTokens)
                    {
                        if (lines[i].IndexOf(token, StringComparison.Ordinal) >= 0)
                        {
                            hits.Add(string.Format("{0}:{1}: {2}", rel, i + 1, lines[i].Trim()));
                            break;
                        }
                    }
                }
                if (hits.Count == 0)
                    continue;
                filesWithHits.Add(rel);
                if (owners.Contains(rel) || prefixes.Any(p => rel.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                    continue;
                if (pins.TryGetValue(rel, out int pin))
                {
                    if (pin != hits.Count)
                    {
                        violations.Add(string.Format(
                            "{0}: pinned {1} delete-family hit(s), found {2}", rel, pin, hits.Count));
                        violations.AddRange(hits.Select(h => "  " + h));
                    }
                    continue;
                }
                violations.AddRange(hits);
            }

            foreach (var kvp in pins)
            {
                if (!filesWithHits.Contains(kvp.Key))
                    violations.Add(string.Format(
                        "{0}: pinned {1} delete-family hit(s), found 0 (stale entry)", kvp.Key, kvp.Value));
            }
            return violations;
        }

        internal static readonly string[] RewindFilePathTokens =
        {
            "BuildRewindPointRelativePath",
            "RewindPointsSubdir",
            "QuicksaveFilename",
            "BuildRewindSaveRelativePath",
            "ResolveAbsoluteQuicksavePath",
            "ResolveQuicksaveAbsolutePath",
            "\"RewindPoints\"",
        };

        internal static readonly string[] RewindFileReadTokens =
        {
            "File.Exists(",
            "File.Copy(",
            "ConfigNode.Load(",
        };

        /// <summary>
        /// Strips C# line and block comments outside string and char literals (regular,
        /// verbatim and interpolated strings), line by line with the block state carried
        /// across lines; the mirror of <c>Remove-CSharpComments</c> in
        /// <c>scripts/grep-audit-rewind-file-paths.ps1</c>.
        /// </summary>
        internal static string[] StripCSharpComments(string[] lines)
        {
            var output = new string[lines.Length];
            bool inBlock = false;
            for (int n = 0; n < lines.Length; n++)
            {
                string line = lines[n] ?? string.Empty;
                var sb = new StringBuilder();
                bool inStr = false, verbatim = false, inChar = false;
                int i = 0;
                while (i < line.Length)
                {
                    char c = line[i];
                    if (inBlock)
                    {
                        if (c == '*' && i + 1 < line.Length && line[i + 1] == '/') { inBlock = false; i += 2; continue; }
                        i++;
                        continue;
                    }
                    if (inStr)
                    {
                        sb.Append(c);
                        if (verbatim)
                        {
                            if (c == '"')
                            {
                                if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i += 2; continue; }
                                inStr = false;
                            }
                        }
                        else
                        {
                            if (c == '\\')
                            {
                                if (i + 1 < line.Length) sb.Append(line[i + 1]);
                                i += 2;
                                continue;
                            }
                            if (c == '"') inStr = false;
                        }
                        i++;
                        continue;
                    }
                    if (inChar)
                    {
                        sb.Append(c);
                        if (c == '\\')
                        {
                            if (i + 1 < line.Length) sb.Append(line[i + 1]);
                            i += 2;
                            continue;
                        }
                        if (c == '\'') inChar = false;
                        i++;
                        continue;
                    }
                    if (c == '/' && i + 1 < line.Length && line[i + 1] == '/') break;
                    if (c == '/' && i + 1 < line.Length && line[i + 1] == '*') { inBlock = true; i += 2; continue; }
                    if (c == '"')
                    {
                        inStr = true;
                        verbatim = (i > 0 && line[i - 1] == '@')
                            || (i > 1 && (line.Substring(i - 2, 2) == "$@" || line.Substring(i - 2, 2) == "@$"));
                        sb.Append(c);
                        i++;
                        continue;
                    }
                    if (c == '\'') { inChar = true; sb.Append(c); i++; continue; }
                    sb.Append(c);
                    i++;
                }
                output[n] = sb.ToString();
            }
            return output;
        }

        /// <summary>
        /// Managed mirror of <c>scripts/grep-audit-rewind-file-paths.ps1</c>, pure over the
        /// allowlist lines and the (repo-relative path, raw lines) set: in a file whose
        /// comment-stripped text names a rewind file path builder, every
        /// <c>File.Exists(</c> / <c>File.Copy(</c> / <c>ConfigNode.Load(</c> line counts; an
        /// unlisted file with a hit, a pinned file whose count differs and a pinned entry with
        /// no hits are violations. Owner entries allow any count.
        /// </summary>
        internal static List<string> RewindFilePathViolations(
            IEnumerable<string> allowlistLines, IDictionary<string, string[]> files)
        {
            var owners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pins = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var violations = new List<string>();
            foreach (string rawLine in allowlistLines)
            {
                string entry = rawLine.Trim();
                if (entry.Length == 0 || entry.StartsWith("#", StringComparison.Ordinal))
                    continue;
                string[] parts = entry.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                string path = parts[0].Replace('\\', '/');
                if (parts.Length > 2)
                {
                    violations.Add("bad allowlist entry: " + entry);
                    continue;
                }
                if (parts.Length == 2)
                {
                    if (int.TryParse(parts[1], out int n)) pins[path] = n;
                    else violations.Add("bad allowlist count: " + entry);
                }
                else
                    owners.Add(path);
            }

            var filesWithHits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in files.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                string rel = kvp.Key;
                // Stripping removes comment text and keeps every other character in order, so a
                // token in a stripped line is in the raw line too, unless a block comment opened
                // on that line sat inside it. A file with no "/*" and without both a path token
                // and a read token in its raw lines therefore has no hit; it is not stripped
                // (the strip walked every character of every file and was most of the cost).
                if (!RawLinesHoldAny(kvp.Value, BlockCommentOpen)
                    && !(RawLinesHoldAny(kvp.Value, RewindFilePathTokens) && RawLinesHoldAny(kvp.Value, RewindFileReadTokens)))
                    continue;
                string[] lines = StrippedFiles.GetValue(kvp.Value, StripCSharpComments);
                bool namesPath = lines.Any(l => RewindFilePathTokens.Any(t => l.IndexOf(t, StringComparison.Ordinal) >= 0));
                if (!namesPath)
                    continue;
                var hits = new List<string>();
                for (int i = 0; i < lines.Length; i++)
                {
                    foreach (string token in RewindFileReadTokens)
                    {
                        if (lines[i].IndexOf(token, StringComparison.Ordinal) >= 0)
                        {
                            hits.Add(string.Format("{0}:{1}: {2}", rel, i + 1, lines[i].Trim()));
                            break;
                        }
                    }
                }
                if (hits.Count == 0)
                    continue;
                filesWithHits.Add(rel);
                if (owners.Contains(rel))
                    continue;
                if (pins.TryGetValue(rel, out int pin))
                {
                    if (pin != hits.Count)
                    {
                        violations.Add(string.Format(
                            "{0}: pinned {1} rewind-path read hit(s), found {2}", rel, pin, hits.Count));
                        violations.AddRange(hits.Select(h => "  " + h));
                    }
                    continue;
                }
                violations.AddRange(hits);
            }

            foreach (var kvp in pins)
            {
                if (!filesWithHits.Contains(kvp.Key))
                    violations.Add(string.Format(
                        "{0}: pinned {1} rewind-path read hit(s), found 0 (stale entry)", kvp.Key, kvp.Value));
            }
            return violations;
        }

        private sealed class JoinedLines { internal string Text; }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string[], JoinedLines> JoinedFiles =
            new System.Runtime.CompilerServices.ConditionalWeakTable<string[], JoinedLines>();

        private static readonly string[] BlockCommentOpen = { "/*" };

        // The comment-stripped lines of an array, once per array, for the same reason.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string[], string[]> StrippedFiles =
            new System.Runtime.CompilerServices.ConditionalWeakTable<string[], string[]>();

        /// <summary>Whether any line holds any of <paramref name="tokens"/> (none of which holds
        /// a line break). Asked of the file's lines joined once per array (the gates ask the
        /// same arrays again for every planted variant), which a token in a line is in, so a
        /// false answer is exact and a true one sends the caller to its own line scan.</summary>
        private static bool RawLinesHoldAny(string[] lines, string[] tokens)
        {
            string text = JoinedFiles.GetValue(lines, l => new JoinedLines { Text = string.Join("\n", l) }).Text;
            foreach (string token in tokens)
                if (text.IndexOf(token, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        private static void RunManagedRewindFilePathsAudit(string repoRoot)
        {
            string allowlistPath = Path.Combine(repoRoot, "scripts", "rewind-file-paths-allowlist.txt");
            Assert.True(File.Exists(allowlistPath), "allowlist not found: " + allowlistPath);
            var files = LoadParsekSourceFiles(repoRoot);
            var violations = RewindFilePathViolations(File.ReadAllLines(allowlistPath), files);
            Assert.True(violations.Count == 0,
                "managed rewind file path audit failed. A rewind point or launch save is stored as "
                    + "<name>.sfs.gz or <name>.sfs while its record keeps the logical .sfs name "
                    + "(design-recorder-format-step.md 8.2, 8.6.2, R-6); resolve the stored file and read it "
                    + "through RewindFileContainer, or re-read the site and update its pin.\n"
                    + string.Join("\n", violations));
        }

        private static void RunManagedParsekFileDeletesAudit(string repoRoot)
        {
            string allowlistPath = Path.Combine(repoRoot, "scripts", "parsek-file-deletes-allowlist.txt");
            Assert.True(File.Exists(allowlistPath), "allowlist not found: " + allowlistPath);
            var files = LoadParsekSourceFiles(repoRoot);
            var violations = ParsekFileDeleteViolations(File.ReadAllLines(allowlistPath), files);
            Assert.True(violations.Count == 0,
                "managed Parsek-file delete audit failed. Only ParsekFileCollector deletes files under "
                    + "Parsek/Recordings, Parsek/RewindPoints or Parsek/Saves (design-load-restores-the-save.md "
                    + "4.5); route the delete through the collector, or re-read the site and update its pin.\n"
                    + string.Join("\n", violations));
        }

        // Shared allowlist-audit walk mirroring both scripts' semantics: scan
        // Source/Parsek/**/*.cs, compute repo-relative forward-slash paths, and
        // allow a hit when its file is an exact allowlist entry or under a
        // trailing-slash directory-prefix entry (both OrdinalIgnoreCase, matching
        // the scripts). With expectHits (the ERS/ELS and UI-mode gates) hits are
        // EXPECTED (the allowlisted definitions alone guarantee a nonzero count),
        // so a zero total means the scan itself broke and fails loud rather than
        // passing vacuously. A zero-reference gate (background threads) passes
        // expectHits: false, where zero hits is the healthy state; its scan is
        // kept honest by the source-root existence assert instead.
        private static void RunManagedAllowlistAudit(
            string repoRoot, string allowlistFileName, string label, Func<string, bool> lineMatches,
            bool expectHits = true, string failureHint = null, string[] anyOfTokens = null)
        {
            string allowlistPath = Path.Combine(repoRoot, "scripts", allowlistFileName);
            Assert.True(File.Exists(allowlistPath),
                "managed " + label + " audit: allowlist not found: " + allowlistPath);
            var files = LoadParsekSourceFiles(repoRoot);

            int hitsTotal;
            List<string> violations = AllowlistAuditViolations(
                File.ReadAllLines(allowlistPath), files, lineMatches, out hitsTotal, anyOfTokens);

            Assert.True(violations.Count == 0,
                "managed " + label + " audit failed (un-allowlisted reference(s), total pattern hits: "
                    + hitsTotal + ")."
                    + (failureHint == null ? string.Empty : "\n" + failureHint)
                    + "\n" + string.Join("\n", violations));
            if (expectHits)
            {
                Assert.True(hitsTotal > 0,
                    "managed " + label + " audit saw ZERO pattern hits — the allowlisted definitions alone "
                        + "should match, so the scan is broken (wrong root or dead patterns), not clean.");
            }
        }

        /// <summary>
        /// The allowlist semantics every managed mirror shares, pure over the allowlist lines
        /// and the (repo-relative path, raw lines) set: an entry ending in '/' allows every file
        /// under it, a plain entry allows that file, and an entry starting with '!' keeps that
        /// file SCANNED even when a prefix covers it (it wins over every allowing entry; a '!'
        /// entry naming no file is itself a violation, so a rename cannot silently exempt the
        /// file). Every matching line of a file that is not allowed is a violation.
        /// </summary>
        internal static List<string> AllowlistAuditViolations(
            IEnumerable<string> allowlistLines, IDictionary<string, string[]> files,
            Func<string, bool> lineMatches, out int hitsTotal, string[] anyOfTokens = null)
        {
            var allowedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var scannedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var allowedPrefixes = new List<string>();
            foreach (string rawLine in allowlistLines)
            {
                string entry = rawLine.Trim();
                if (entry.Length == 0) continue;
                if (entry.StartsWith("#", StringComparison.Ordinal)) continue;
                string normalized = entry.Replace('\\', '/');
                if (normalized.StartsWith("!", StringComparison.Ordinal))
                    scannedFiles.Add(normalized.Substring(1).Trim());
                else if (normalized.EndsWith("/", StringComparison.Ordinal))
                    allowedPrefixes.Add(normalized);
                else
                    allowedFiles.Add(normalized);
            }

            var violations = new List<string>();
            foreach (string scanned in scannedFiles.OrderBy(f => f, StringComparer.Ordinal))
            {
                if (!files.ContainsKey(scanned))
                    violations.Add("still-scanned allowlist entry names no file: " + scanned);
            }

            hitsTotal = 0;
            foreach (var file in files.OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                string rel = file.Key;
                // A file none of whose lines can match has no hit and no violation.
                if (anyOfTokens != null && !RawLinesHoldAny(file.Value, anyOfTokens)) continue;
                bool allowed = !scannedFiles.Contains(rel) && IsAllowedByEntries(rel, allowedFiles, allowedPrefixes);
                int lineNumber = 0;
                foreach (string line in file.Value)
                {
                    lineNumber++;
                    if (!lineMatches(line)) continue;
                    hitsTotal++;
                    if (!allowed)
                    {
                        violations.Add(string.Format(
                            "{0}:{1}: {2}", rel, lineNumber, line.Trim()));
                    }
                }
            }
            return violations;
        }

        private static bool IsAllowedByEntries(string rel, HashSet<string> allowedFiles, List<string> allowedPrefixes)
        {
            if (allowedFiles.Contains(rel)) return true;
            foreach (string prefix in allowedPrefixes)
            {
                if (rel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Every type a GUI-state-gallery file may reference, mirroring
        /// <c>$allowedTypes</c> in <c>scripts/grep-audit-gui-mock-writeset.ps1</c>. A cell
        /// below asserts the two lists are EQUAL, so neither can drift.
        ///
        /// <para>AN ALLOWLIST RATHER THAN A DENYLIST, and the reason is measured: the
        /// first version banned a list of store names and a review walked three writes
        /// straight through it - <c>Ledger.AddActions(...)</c>,
        /// <c>CrewReservationManager.ClearReplacementsInternal()</c> and
        /// <c>RS.ResetForTesting()</c> behind <c>using RS = Parsek.RecordingStore;</c>.
        /// A denylist can only ban the writers somebody thought of.</para>
        /// </summary>
        internal static readonly string[] GuiMockAllowedTypes =
        {
            "GuiMockSession", "GuiMockCatalogue", "GuiMockState", "GuiMockPayload",
            "GuiMockStructure", "GuiMockWitness", "GuiMockSuppressionSite",
            "GuiMockKerbalsStates", "GuiMockStructureStates",
            "MissionInputs", "RosterInputs", "FlightShape",

            "TestCommandUiMock", "TestCommandUiAction", "TestCommandUiState",
            "TestCommandUiFind", "TestCommandCaptureScreenshot", "TestCommandDumpGuiTree",
            "TestCommandSaveGame", "TestCommandScene", "UiActionOp", "UiActionRect",
            "UiWindowSpec", "UiWindowHandle", "UiActionPending", "UiActionSettleOutcome",
            "GuiTreeDumpPollOutcome", "ParsedCommand", "DeferralBudget",
            "ParsekTestCommandAddon", "MockIntent",

            "KerbalsWindowUI", "KerbalsPresentation",
            "StructureListWindowUI", "ParsekUI", "UiComplexityMode", "UiSurface",
            // The scene's typed window holder the applier asks for the window.
            "ParsekWindowSet",
            "UiSurfaceVisibility",

            "KerbalsModule", "KerbalEndState", "GameAction", "GameActionType",
            "StrategyResource", "ContractsModule", "StrategiesModule", "FacilitiesModule",
            "MilestonesModule", "Game",
            "Recording", "RecordingTree", "BranchPoint", "BranchPointType", "PartEvent",
            "PartEventType", "TerminalState", "StructureStep", "StructureStepKind",
            "MissionStructure", "MissionStructureBuilder", "MissionStructureListBuilder",
            "MissionCompositionBuilder", "StructureLocationFormatter",

            // The Mission Profile window (gallery P1b): its builder family, the window, the
            // pure profile builder and row kind, and the pure track-section enums.
            "GuiMockProfile", "GuiMockProfileStates", "PieceInputs",
            "MissionProfileWindowUI", "MissionProfileBuilder", "MissionProfileRowKind",
            "SegmentEnvironment", "ReferenceFrame", "TrackSectionSource", "DeltaVTrigger",
            "DeltaVSnapshotStatus",

            // The Space Race window (multiplayer R4-12): its builder family, the window, and the
            // pure board and text code the states run.
            "GuiMockSpaceRace", "GuiMockSpaceRaceStates", "RaceInputs", "SpaceRaceWindowUI", "SpaceRaceText",
            "RaceColumn", "RaceTimeline", "TimelineRowKind", "PlayerManifest", "RaceDisclosure", "UncountedPathWalk",
            "RaceBoardPresentation", "RaceBoard", "RaceFinal", "RaceStages", "RacePlayerRecords", "RacePlayerRecord", "RaceCalendar", "GameCalendar",
            "RaceFormat", "RaceFormatClass", "Array",
            "SpaceRaceTab", "SpaceRaceTable", "SpaceRaceColumns", "StatBoard", "StatTable", "StatWorld", "StatUnit", "StatUnits", "FlightHandover",

            "ParsekLog", "GuiTreeRecorder", "GuiTreeResult", "GuiTreeNode",
            "GuiTreeAssembler",

            "System", "Parsek", "Logistics", "Gallery", "TestCommands", "UI",
            "Action", "Func", "List", "Dictionary", "HashSet", "IEnumerable",
            "IReadOnlyList", "IReadOnlyCollection", "IReadOnlyDictionary",
            "KeyValuePair", "StringComparer", "StringComparison", "CultureInfo",
            "Exception", "InvalidOperationException", "ArgumentOutOfRangeException",
            "DateTime", "Math", "Enum", "StringBuilder", "Guid", "Globalization",
            "Rect", "Time", "UnityEngine", "Object",
        };

        /// <summary>The GUI-state-gallery write set, as absolute paths. Named once so the
        /// managed fallback and the negative cells cannot describe different sets.</summary>
        internal static List<string> GuiMockScanSet(string repoRoot)
        {
            string sourceRoot = Path.Combine(repoRoot, "Source", "Parsek");
            string galleryDir = Path.Combine(sourceRoot, "UI", "Gallery");
            Assert.True(Directory.Exists(galleryDir),
                "gui-mock write-set audit: gallery directory not found (this gate is "
                + "vacuous): " + galleryDir);
            var files = new List<string>(
                Directory.EnumerateFiles(galleryDir, "*.cs", SearchOption.AllDirectories));
            foreach (string rel in new[]
                     {
                         Path.Combine("TestCommands", "ParsekTestCommandAddon.UiMock.cs"),
                         Path.Combine("TestCommands", "TestCommandUiMock.cs"),
                     })
            {
                string p = Path.Combine(sourceRoot, rel);
                Assert.True(File.Exists(p),
                    "gui-mock write-set audit: scan-set file not found (this gate is "
                    + "vacuous): " + p);
                files.Add(p);
            }
            return files;
        }

        // The three regexes the script uses, mirrored. The LITERAL mask is not optional: a
        // catalogue state's Covers keys are literals like "RosterStatus.Lost", and without
        // it every one reads as a type reference.
        private static readonly Regex GuiMockTypeRef =
            new Regex(@"(?<![A-Za-z0-9_.])([A-Z][A-Za-z0-9_]*)\s*\.",
                      RegexOptions.CultureInvariant);
        private static readonly Regex GuiMockAliasUsing =
            new Regex(@"^\s*using\s+[A-Za-z_][A-Za-z0-9_]*\s*=",
                      RegexOptions.CultureInvariant);
        private static readonly Regex GuiMockStringLiteral =
            new Regex("\"(?:[^\"\\\\]|\\\\.)*\"", RegexOptions.CultureInvariant);

        /// <summary>Strips a C# LINE comment, which is what makes this gate scannable at
        /// all: the gallery files' own headers explain which stores they do not touch, so
        /// a scan over raw text would fire on the prose that documents the rule.</summary>
        internal static string StripLineComment(string line)
        {
            if (line == null) return string.Empty;
            int cut = line.IndexOf("//", StringComparison.Ordinal);
            return cut >= 0 ? line.Substring(0, cut) : line;
        }

        /// <summary>
        /// Every un-allowlisted type reference and every alias on one source line, as the
        /// script would report them. Empty for a clean line.
        /// </summary>
        internal static List<string> GuiMockLineViolations(string rawLine)
        {
            var hits = new List<string>();
            string code = GuiMockStringLiteral.Replace(StripLineComment(rawLine), "\"\"");
            if (code.Trim().Length == 0) return hits;
            if (GuiMockAliasUsing.IsMatch(code))
            {
                hits.Add("[alias] " + code.Trim());
                return hits;
            }
            var allowed = new HashSet<string>(GuiMockAllowedTypes, StringComparer.Ordinal);
            foreach (Match m in GuiMockTypeRef.Matches(code))
            {
                string name = m.Groups[1].Value;
                if (allowed.Contains(name)) continue;
                hits.Add("[type] " + name);
            }
            return hits;
        }

        // Managed mirror of scripts/grep-audit-gui-mock-writeset.ps1: the same scan set,
        // the same allowlist, the same comment stripping and literal masking. INVERTED
        // from the allowlist gates above - this one scans NAMED FILES and allows NAMED
        // TYPES - so it does not reuse RunManagedAllowlistAudit.
        private static void RunManagedGuiMockWriteSetAudit(string repoRoot)
        {
            List<string> files = GuiMockScanSet(repoRoot);
            Assert.True(files.Count >= 5,
                "managed gui-mock write-set audit: only " + files.Count + " file(s) in the "
                + "scan set; the layout moved and this gate is vacuous.");

            string repoRootNorm = repoRoot.Replace('\\', '/');
            var violations = new List<string>();
            int referencesSeen = 0;
            var allowed = new HashSet<string>(GuiMockAllowedTypes, StringComparer.Ordinal);
            foreach (string path in files)
            {
                string rel = path.Replace('\\', '/');
                if (rel.StartsWith(repoRootNorm, StringComparison.OrdinalIgnoreCase))
                    rel = rel.Substring(repoRootNorm.Length).TrimStart('/');

                int lineNumber = 0;
                foreach (string raw in File.ReadLines(path))
                {
                    lineNumber++;
                    Assert.True(raw.IndexOf("/*", StringComparison.Ordinal) < 0,
                        "managed gui-mock write-set audit: block comment in " + rel + ":"
                        + lineNumber + "; the line-based stripper cannot see inside one.");
                    string code = GuiMockStringLiteral.Replace(
                        StripLineComment(raw), "\"\"");
                    if (code.Trim().Length == 0) continue;
                    referencesSeen += GuiMockTypeRef.Matches(code).Count;
                    foreach (string hit in GuiMockLineViolations(raw))
                        violations.Add(rel + ":" + lineNumber + ": " + hit);
                }
            }

            Assert.True(referencesSeen >= 100,
                "managed gui-mock write-set audit parsed only " + referencesSeen
                + " type reference(s); the parse broke and this gate is vacuous");
            Assert.True(violations.Count == 0,
                "managed gui-mock write-set audit failed: a GUI-state-gallery file names a "
                + "type outside the allowlist, or aliases one. A mocked view model must "
                + "reach NO save - every member the applier writes is a UI-layer field no "
                + "writer reads (docs/dev/design-gui-state-gallery.md section 7.5, layer "
                + "1).\n" + string.Join("\n", violations));
        }

        private static bool TryFindExecutable(string fileName, out string path)
        {
            path = null;
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (var dir in pathEnv.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                try
                {
                    string candidate = Path.Combine(dir, fileName);
                    if (File.Exists(candidate))
                    {
                        path = candidate;
                        return true;
                    }
                }
                catch
                {
                    // Skip unreadable PATH entries.
                }
            }
            return false;
        }

        internal static string ResolveRepoRoot()
        {
            // xUnit runs from Source/Parsek.Tests/bin/Debug/net472/ — walk up
            // until we find a directory containing 'scripts/' + 'Source/'.
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "scripts"))
                    && Directory.Exists(Path.Combine(dir, "Source")))
                {
                    return dir;
                }
                dir = Path.GetDirectoryName(dir);
            }
            throw new InvalidOperationException(
                "Could not locate repo root from " + AppContext.BaseDirectory);
        }
    }
}
