using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Parsek
{
    /// <summary>
    /// One-time safety backup of an existing save the first time Parsek opens it.
    ///
    /// <para>Parsek edits <c>persistent.sfs</c> (ledger patches to funds/science/rep, crew
    /// stand-ins/reservations, facility state, contracts, tech, plus its own ScenarioModule
    /// node). A player who installs Parsek, tries it on an existing career, then uninstalls it,
    /// would be left with an altered save. To protect against that, the first time Parsek
    /// cold-loads a save that has no Parsek footprint yet, it copies that save - BEFORE any
    /// Parsek modification - into a timestamped sibling folder under <c>saves/</c> that appears
    /// in KSP's Load menu as a resumable "pre-Parsek" entry.</para>
    ///
    /// <para><b>Pristine guarantee.</b> A scenario module's <c>OnSave</c> cannot run before its
    /// own <c>OnLoad</c>, so a hook at the top of the cold <c>OnLoad</c> path (see
    /// <see cref="ParsekScenario.OnLoad"/>) runs before Parsek's first <c>persistent.sfs</c>
    /// write. The copied file is therefore <i>gameplay-state-pristine</i> (no Parsek
    /// funds/science/rep/crew/tech/contract/facility footprint). It is NOT necessarily
    /// byte-identical to the pre-install original: KSP injects an empty
    /// <c>SCENARIO{name=ParsekScenario}</c> node into every save (AddToAllGames) and may
    /// reformat the file; that node carries no gameplay data and KSP drops it cleanly if Parsek
    /// is uninstalled.</para>
    ///
    /// <para><b>Idempotency.</b> The authoritative "already touched by Parsek" signal is the
    /// on-disk footprint (a <c>Parsek/</c> subfolder or a populated <c>ParsekScenario</c> node),
    /// which also catches a prior aborted session that wrote a node but never a marker. The
    /// done-marker file is only a fast-path optimization.</para>
    ///
    /// <para><b>Atomicity.</b> The copy is staged into a temp dir under <c>Parsek/</c> and only
    /// <see cref="Directory.Move"/>d into <c>saves/</c> as the final step, so a mid-copy failure
    /// never leaves a visible, half-written save in the Load menu. Orphan staging dirs are swept
    /// on load.</para>
    ///
    /// <para><b>Backup hold.</b> When the backup FAILS (or the attempt throws), Parsek arms a
    /// hold on that save folder and stays inert there (<see cref="ParsekGameModeGate"/>): no
    /// recording, no ledger patching, no stock-control blocks, and the Parsek node is saved
    /// back as KSP's empty one. Owner ruling 2026-11-06: Parsek never changes a save it could
    /// not back up. Writing nothing is also what makes the retry real: Parsek's first OnSave
    /// would otherwise stamp the node, every later load would read that as
    /// <c>already-parsek-footprint</c>, and the backup would never be attempted again. The hold
    /// lasts until the save is loaded again from the main menu, which retries the backup.</para>
    /// </summary>
    internal static class PreParsekBackup
    {
        internal const string Tag = "Backup";
        private const string PersistentSfsName = "persistent.sfs";
        private const string PersistentLoadMetaName = "persistent.loadmeta";
        private const string ParsekSubdirName = "Parsek";
        private const string ParsekScenarioNodeName = "ParsekScenario";

        /// <summary>Advisory done-marker (fast-path only; footprint is authoritative).</summary>
        internal static readonly string DoneMarkerRelative =
            Path.Combine(ParsekSubdirName, "pre-parsek-backup.txt");

        /// <summary>Sentinel dropped in each backup folder root; marks it as a Parsek backup.</summary>
        internal const string SentinelName = "parsek_backup_source.txt";

        /// <summary>Prefix of the transient staging directory (swept on load if orphaned).</summary>
        internal const string StagingPrefix = ".parsek-backup-staging-";

        /// <summary>Player-visible name fragment used as a secondary backup-folder heuristic.</summary>
        private const string BackupNameFragment = "(pre-Parsek";

        /// <summary>What one first-contact attempt did.</summary>
        internal enum BackupAttemptOutcome
        {
            /// <summary>No backup was needed (marker, footprint, brand-new save, backup folder, no file).</summary>
            Skipped,
            /// <summary>The backup was published.</summary>
            Published,
            /// <summary>The backup was needed and did not publish; the caller arms the hold.</summary>
            Failed,
        }

        /// <summary>Why a save is held inert.</summary>
        internal enum HoldKind
        {
            /// <summary>The first-contact backup failed (owner ruling 2026-11-06).</summary>
            BackupFailed,
            /// <summary>
            /// A Cold load threw before every save-scoped store loaded, so Parsek holds the save's
            /// node as loaded rather than saving the half-loaded stores over it (todo
            /// COLD-LOAD-FAULT-SAVES-EMPTY-CAREER).
            /// </summary>
            LoadFault,
            /// <summary>
            /// The save folder is a pre-Parsek backup (its <see cref="SentinelName"/> file), so
            /// Parsek stays off in it and saves its node back as loaded: the backup stays the
            /// save as it was before Parsek (owner ruling 2026-12-18).
            /// </summary>
            BackupFolder,
        }

        /// <summary>The hold reason a backup folder's load arms with.</summary>
        internal const string BackupFolderHoldReason = "pre-parsek-backup-folder";

        /// <summary>The sentinel line naming the save a backup was taken from (<see cref="WriteSentinel"/>).</summary>
        private const string SentinelSourcePrefix = "Source save:";

        /// <summary>
        /// Pure: the one screen message a load of a pre-Parsek backup shows (an event: Parsek
        /// switched itself off for this load).
        /// </summary>
        internal static string FormatBackupFolderScreenMessage(string sourceSaveName)
        {
            string name = string.IsNullOrEmpty(sourceSaveName) ? null : sourceSaveName.Trim();
            return string.IsNullOrEmpty(name)
                ? "This is a pre-Parsek backup save. Parsek stays off in it so it stays as it was."
                : "This is the pre-Parsek backup of " + name + ". Parsek stays off in it so it stays as it was.";
        }

        /// <summary>
        /// Pure: the save a backup was taken from: the sentinel's <c>Source save:</c> line, else
        /// the folder name before its <c>(pre-Parsek</c> fragment, else null.
        /// </summary>
        internal static string ResolveBackupSourceName(string saveFolderName, string sentinelText)
        {
            if (!string.IsNullOrEmpty(sentinelText))
            {
                string[] lines = sentinelText.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.StartsWith(SentinelSourcePrefix, StringComparison.Ordinal))
                    {
                        string name = line.Substring(SentinelSourcePrefix.Length).Trim();
                        if (name.Length > 0)
                            return name;
                    }
                }
            }
            if (!string.IsNullOrEmpty(saveFolderName))
            {
                int at = saveFolderName.IndexOf(" " + BackupNameFragment, StringComparison.OrdinalIgnoreCase);
                if (at > 0)
                    return saveFolderName.Substring(0, at).Trim();
            }
            return null;
        }

        /// <summary>
        /// True when <paramref name="saveFolderAbsPath"/> holds the <see cref="SentinelName"/>
        /// file, the mark Parsek writes into every backup folder it publishes. Unlike
        /// <see cref="IsParsekBackupFolder"/> the folder name does not count: the name is a
        /// player-editable heuristic, and switching Parsek off on a false match would freeze a
        /// live career, while not backing a backup up again (that method's use) is safe either
        /// way. Unreadable path: false.
        /// </summary>
        internal static bool HasBackupSentinel(string saveFolderAbsPath)
        {
            if (string.IsNullOrEmpty(saveFolderAbsPath))
                return false;
            try
            {
                return File.Exists(Path.Combine(saveFolderAbsPath, SentinelName));
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Live: true when the current save folder is a pre-Parsek backup (sentinel only, see
        /// <see cref="HasBackupSentinel"/>), with the save it was taken from when known.
        /// </summary>
        internal static bool IsCurrentSaveAPreParsekBackup(out string sourceSaveName)
        {
            sourceSaveName = null;
            // Resolved like the done-marker: the save folder's own root (the tests' save root).
            string sentinelPath = RecordingPaths.ResolveSaveScopedPath(SentinelName);
            if (string.IsNullOrEmpty(sentinelPath) || !HasBackupSentinel(Path.GetDirectoryName(sentinelPath)))
                return false;
            string sentinelText = null;
            try
            {
                sentinelText = File.ReadAllText(sentinelPath);
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose(Tag, $"Backup sentinel unreadable at '{sentinelPath}': {ex.GetType().Name}:{ex.Message}");
            }
            sourceSaveName = ResolveBackupSourceName(SafeSaveFolder(), sentinelText);
            return true;
        }

        /// <summary>The one screen message a failed load shows (an event: the load failed).</summary>
        internal const string LoadFaultHoldScreenMessage =
            "Parsek could not finish loading this save, so Parsek is switched off for it and keeps "
            + "its saved data unchanged. Load the save again from the main menu to retry.";

        /// <summary>The one screen message a failed backup shows (an event: the attempt failed).</summary>
        internal const string HoldScreenMessage =
            "Parsek could not back up this save, so Parsek is switched off for it and changes nothing. "
            + "Free some disk space (or make the save folder writable), then load the save again "
            + "from the main menu.";

        // The save folder Parsek holds inert because its backup failed, or null. Process-lifetime
        // static: a held save stays held across its scene changes, and only the next load of it
        // from the main menu clears the hold and retries (ParsekScenario.OnLoad).
        private static string heldSaveFolder;

        // Why heldSaveFolder is held; meaningful only while it is set.
        private static HoldKind heldKind;

        /// <summary>True when any save is held (one null check, for the per-frame gate).</summary>
        internal static bool IsAnyHoldArmed => heldSaveFolder != null;

        /// <summary>Why the held save is held (meaningful only while <see cref="IsAnyHoldArmed"/>).</summary>
        internal static HoldKind HeldKind => heldKind;

        /// <summary>True when <paramref name="saveFolder"/> is the held save.</summary>
        internal static bool IsHoldActiveFor(string saveFolder)
        {
            return heldSaveFolder != null
                && !string.IsNullOrEmpty(saveFolder)
                && string.Equals(heldSaveFolder, saveFolder, StringComparison.Ordinal);
        }

        /// <summary>
        /// Holds Parsek inert on <paramref name="saveFolder"/>: a failed backup, or (with
        /// <see cref="HoldKind.LoadFault"/>) a Cold load that threw before every store loaded.
        /// Both kinds share the one gate (<see cref="ParsekGameModeGate"/>) and the one retry (a
        /// load from the main menu clears the hold).
        /// </summary>
        internal static void ArmHold(string saveFolder, string reason, HoldKind kind = HoldKind.BackupFailed)
        {
            string label = HoldLabel(kind);
            if (string.IsNullOrEmpty(saveFolder))
            {
                ParsekLog.Warn(Tag, $"{label} NOT armed: no save folder (reason={reason})");
                return;
            }
            heldSaveFolder = saveFolder;
            heldKind = kind;
            if (kind == HoldKind.BackupFolder)
            {
                // A designed state, not a fault: Info.
                ParsekLog.Info(Tag,
                    $"{label} armed: save='{saveFolder}' reason={reason} - this folder is a pre-Parsek backup "
                    + $"({SentinelName}), so Parsek stays inert in it (no recording, no career changes, no Parsek/ folder, "
                    + $"its node saved back as loaded); delete {SentinelName} from the folder to use Parsek in it");
                return;
            }
            ParsekLog.Warn(Tag,
                $"{label} armed: save='{saveFolder}' reason={reason} - Parsek stays inert in this save "
                + (kind == HoldKind.LoadFault
                    ? "(no recording, no career changes, its node saved back as loaded) until a load from the main menu retries the load"
                    : "(no recording, no career changes, its node saved back empty) until a load from the main menu retries the backup"));
        }

        /// <summary>Releases the hold so the load that called this retries the backup (or the load).</summary>
        internal static void ClearHold(string reason)
        {
            if (heldSaveFolder == null)
                return;
            ParsekLog.Info(Tag, $"{HoldLabel(heldKind)} cleared: save='{heldSaveFolder}' reason={reason}");
            heldSaveFolder = null;
            heldKind = HoldKind.BackupFailed;
        }

        /// <summary>The log name of a hold kind.</summary>
        internal static string HoldLabel(HoldKind kind)
        {
            switch (kind)
            {
                case HoldKind.LoadFault:
                    return "Load-fault hold";
                case HoldKind.BackupFolder:
                    return "Backup-folder hold";
                default:
                    return "Backup hold";
            }
        }

        internal static void ResetHoldForTesting()
        {
            heldSaveFolder = null;
            heldKind = HoldKind.BackupFailed;
            automationFaultArmed = false;
            automationLoadFaultPhase = null;
        }

        // One-shot automation fault (LoadGame backupFault=fail), scoped to the next
        // ParsekScenario.OnLoad. A cold load's attempt consumes it (an attempt that would publish
        // throws inside PerformBackup's try instead; one that skips disarms it with a Warn), and
        // a load that makes no attempt (in-session, held or inert) drops it through
        // DropUnusedAutomationFault, so it can never leak into a later load.
        private static bool automationFaultArmed;

        /// <summary>Drops an armed automation fault that this load will not consume.</summary>
        internal static void DropUnusedAutomationFault(string why)
        {
            if (automationLoadFaultPhase != null)
            {
                ParsekLog.Warn(Tag, $"Load fault disarmed unused (phase={automationLoadFaultPhase}): {why}");
                automationLoadFaultPhase = null;
            }
            if (!automationFaultArmed)
                return;
            automationFaultArmed = false;
            ParsekLog.Warn(Tag, $"Backup fault disarmed unused: {why}");
        }

        internal static bool IsAutomationFaultArmedForTesting => automationFaultArmed;

        /// <summary>Arms the one-shot fault the next backup attempt consumes (automation only).</summary>
        internal static void ArmAutomationFaultForNextAttempt(string source)
        {
            automationFaultArmed = true;
            ParsekLog.Info(Tag, $"Backup fault armed by the automation seam ({source}): the next backup attempt fails");
        }

        // One-shot automation LOAD fault (LoadGame loadFault=<phase>, todo
        // COLD-LOAD-FAULT-SAVES-EMPTY-CAREER's live proof): the Cold OnLoad phase the next
        // ParsekScenario.OnLoad throws entering, or null. Taken by that load's OnLoadContext
        // whether or not it reaches the phase; an inert load (held or a mission game) makes no
        // context and drops it through DropUnusedAutomationFault, so it never leaks into a
        // later load. Only the command seam arms it, and only when PARSEK_TEST_COMMANDS armed
        // the seam (ArmAutomationLoadFault refuses otherwise).
        private static string automationLoadFaultPhase;

        internal static string AutomationLoadFaultPhaseForTesting => automationLoadFaultPhase;

        /// <summary>
        /// Arms the one-shot load fault: the next <c>ParsekScenario.OnLoad</c> throws as it
        /// enters <paramref name="phase"/>. Refused (Warn, false) unless
        /// <paramref name="seamArmed"/> is true (the command addon's own arm flag, read from
        /// <c>PARSEK_TEST_COMMANDS=1</c> at Awake), so no player build can arm it, and refused
        /// for an empty phase.
        /// </summary>
        internal static bool ArmAutomationLoadFault(string phase, bool seamArmed, string source)
        {
            if (!seamArmed || string.IsNullOrEmpty(phase))
            {
                ParsekLog.Warn(Tag,
                    $"Load fault arm refused: seamArmed={seamArmed} phase={(string.IsNullOrEmpty(phase) ? "<empty>" : phase)} source={source ?? "?"}");
                return false;
            }
            automationLoadFaultPhase = phase;
            ParsekLog.Info(Tag,
                $"Load fault armed by the automation seam ({source ?? "?"}): the next OnLoad throws entering phase={phase}");
            return true;
        }

        /// <summary>Takes the armed load fault (null when none): one OnLoad owns it.</summary>
        internal static string TakeAutomationLoadFault()
        {
            string phase = automationLoadFaultPhase;
            automationLoadFaultPhase = null;
            if (phase != null)
                ParsekLog.Info(Tag,
                    $"Load fault taken by this OnLoad: it throws entering phase={phase} (a Cold load reaches it)");
            return phase;
        }

        private static bool TakeAutomationFault()
        {
            bool armed = automationFaultArmed;
            automationFaultArmed = false;
            return armed;
        }

        private static BackupAttemptOutcome SkippedAttempt(bool injectFault)
        {
            if (injectFault)
                ParsekLog.Warn(Tag, "Backup fault disarmed unused: this load needed no backup");
            return BackupAttemptOutcome.Skipped;
        }

        /// <summary>Top-level save subdirs copied into the backup (small; the player's craft).</summary>
        private static readonly string[] CopiedCraftDirs = { "Ships", "Subassemblies" };

        // ---------------------------------------------------------------------
        // Pure decision helpers (xUnit-testable; no KSP globals)
        // ---------------------------------------------------------------------

        /// <summary>
        /// Replaces filesystem-invalid characters in a save name with '_' so it can form a
        /// backup folder name. Parentheses/spaces/dashes are valid and preserved.
        /// </summary>
        internal static string SanitizeSaveName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "save";
            char[] invalid = Path.GetInvalidFileNameChars();
            var chars = name.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (Array.IndexOf(invalid, chars[i]) >= 0)
                    chars[i] = '_';
            }
            string result = new string(chars).Trim();
            return string.IsNullOrEmpty(result) ? "save" : result;
        }

        /// <summary>
        /// The leaf-name PREFIX every backup folder of <paramref name="baseSaveName"/> carries -
        /// <c>"&lt;sanitized name&gt; (pre-Parsek"</c>. Single source of truth shared by
        /// <see cref="BuildBackupFolderName"/> (which writes it) and
        /// <see cref="FindBackupFoldersFor"/> (which reads it back), so a rename of the
        /// player-visible fragment cannot leave the two halves disagreeing.
        /// </summary>
        internal static string BackupFolderPrefixFor(string baseSaveName)
            => $"{SanitizeSaveName(baseSaveName)} {BackupNameFragment}";

        /// <summary>
        /// Every existing backup folder of <paramref name="saveName"/> directly under
        /// <paramref name="savesDirAbsPath"/>, leaf names only, ordinal-sorted. Empty on an
        /// unreadable or absent saves dir (never throws) - the caller decides what zero means.
        /// </summary>
        internal static List<string> FindBackupFoldersFor(string savesDirAbsPath, string saveName)
        {
            var found = new List<string>();
            if (string.IsNullOrEmpty(savesDirAbsPath) || string.IsNullOrEmpty(saveName))
                return found;
            string prefix = BackupFolderPrefixFor(saveName);
            try
            {
                if (!Directory.Exists(savesDirAbsPath)) return found;
                foreach (string dir in Directory.GetDirectories(savesDirAbsPath))
                {
                    string leaf = Path.GetFileName(dir);
                    if (leaf != null && leaf.StartsWith(prefix, StringComparison.Ordinal))
                        found.Add(leaf);
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"FindBackupFoldersFor('{savesDirAbsPath}') failed: {ex.Message}");
                return found;
            }
            found.Sort(StringComparer.Ordinal);
            return found;
        }

        /// <summary>
        /// Builds a collision-free backup folder name of the form
        /// <c>"&lt;name&gt; (pre-Parsek yyyy-MM-dd_HHmm)"</c>, appending <c>_2</c>/<c>_3</c>/... via
        /// the injected <paramref name="folderExists"/> predicate. <paramref name="nowLocal"/>
        /// is injected (local time) so the method stays pure/testable.
        /// </summary>
        internal static string BuildBackupFolderName(
            string baseSaveName, DateTime nowLocal, Func<string, bool> folderExists)
        {
            string ts = nowLocal.ToString("yyyy-MM-dd_HHmm", CultureInfo.InvariantCulture);
            string baseCandidate = $"{BackupFolderPrefixFor(baseSaveName)} {ts})";
            string candidate = baseCandidate;
            int n = 2;
            while (folderExists != null && folderExists(candidate))
            {
                candidate = $"{baseCandidate}_{n}";
                n++;
            }
            return candidate;
        }

        /// <summary>
        /// True if the current save folder is itself a Parsek backup, so it is never backed up
        /// again. Recognized by the <see cref="SentinelName"/> sentinel file (primary) or the
        /// <c>(pre-Parsek</c> name fragment (secondary, for a de-sentineled backup).
        /// </summary>
        internal static bool IsParsekBackupFolder(string saveFolderAbsPath, string saveFolderName)
        {
            if (!string.IsNullOrEmpty(saveFolderName)
                && saveFolderName.IndexOf(BackupNameFragment, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (!string.IsNullOrEmpty(saveFolderAbsPath))
            {
                try
                {
                    if (File.Exists(Path.Combine(saveFolderAbsPath, SentinelName)))
                        return true;
                }
                catch { /* unreadable path -> treat as not-a-backup; ShouldBackup still gated by footprint */ }
            }
            return false;
        }

        /// <summary>
        /// True if the on-disk save already carries a Parsek footprint - a <c>Parsek/</c>
        /// subfolder (<paramref name="parsekSubdirExists"/>) or a populated
        /// <c>SCENARIO{name=ParsekScenario}</c> node in the on-disk <c>persistent.sfs</c>
        /// (<paramref name="onDiskPersistentRoot"/>). The empty node KSP injects on first
        /// AddToAllGames contact (name+scene only, no children) is NOT a footprint. Biases the
        /// caller to skip: a Parsek-touched save must never be captured and mislabeled pristine.
        /// </summary>
        internal static bool HasParsekGameplayFootprint(
            ConfigNode onDiskPersistentRoot, bool parsekSubdirExists)
        {
            if (parsekSubdirExists) return true;
            if (onDiskPersistentRoot == null) return false;

            ConfigNode gameNode = onDiskPersistentRoot.GetNode("GAME") ?? onDiskPersistentRoot;
            ConfigNode[] scenarios = gameNode.GetNodes("SCENARIO");
            if (scenarios == null) return false;
            for (int i = 0; i < scenarios.Length; i++)
            {
                ConfigNode scn = scenarios[i];
                if (scn.GetValue("name") != ParsekScenarioNodeName) continue;
                if (IsPopulatedParsekScenarioNode(scn)) return true;
            }
            return false;
        }

        /// <summary>
        /// True when a <c>SCENARIO{name=ParsekScenario}</c> node carries Parsek data: any child
        /// node, or any value beyond the stock <c>name</c> + <c>scene</c> pair. The empty node KSP
        /// injects into every game (AddToAllGames) is not data. The one footprint test for the
        /// save's own node: the backup decision above, the settings layer and the cold load's
        /// game-state source (<c>ParsekScenario.DecideColdGameStateSource</c>) all read it.
        /// </summary>
        internal static bool IsPopulatedParsekScenarioNode(ConfigNode scenarioNode)
        {
            if (scenarioNode == null) return false;
            return scenarioNode.nodes.Count > 0 || scenarioNode.values.Count > 2;
        }

        /// <summary>
        /// True only for an unambiguously brand-new empty save (no vessels, no gathered science,
        /// no completed milestones, no active contracts) parsed from the on-disk
        /// <c>persistent.sfs</c>. Fail-open: an unparseable/ambiguous save returns false so it is
        /// backed up - the only cost of a false positive is one small folder; a false negative
        /// loses a career.
        /// </summary>
        internal static bool IsBrandNewEmptySave(CareerSaveSnapshot parsed)
        {
            if (parsed == null || !parsed.Parsed) return false;
            return parsed.Vessels.Count == 0
                && parsed.SubjectScience.Count == 0
                && parsed.CompletedMilestoneIds.Count == 0
                && parsed.ActiveContractGuids.Count == 0;
        }

        /// <summary>
        /// Re-reads the PUBLISHED backup folder and answers whether the payload that actually
        /// landed is gameplay-state-pristine: a readable <c>persistent.sfs</c> carrying no
        /// populated <c>SCENARIO{name=ParsekScenario}</c> node and no <c>Parsek/</c> subdir.
        ///
        /// <para>This is the OUTCOME half of the pristine guarantee. The decision half
        /// (<see cref="HasParsekGameplayFootprint"/> over the SOURCE at cold-OnLoad time) states
        /// what the copy was ALLOWED to be; this states what the copy IS, measured off the bytes
        /// in the folder the player will resume. The two are separate facts, and only the second
        /// survives into a log a reader can check after the fact.</para>
        ///
        /// <para>Observation only: it never deletes the published folder - a non-pristine
        /// backup is still the player's data, and retrying would only produce another copy of
        /// the same file.</para>
        ///
        /// <para><b>Three outcomes, not two, and the distinction decides the SEVERITY the
        /// caller logs.</b> "I read it and it is dirty" is a finding about the product; "I
        /// could not read it" is a finding about the disk, and must not be reported as the
        /// first. The done-marker is written on both paths (there is no retry past this
        /// point), so an Error raised on a transient read failure would brand a perfectly
        /// good backup permanently, on a run nothing will ever revisit.</para>
        /// </summary>
        internal enum CapturedPristineVerdict
        {
            /// <summary>Read, and carries no Parsek gameplay state.</summary>
            Pristine,
            /// <summary>Read, and carries Parsek gameplay state. A real finding.</summary>
            NotPristine,
            /// <summary>Could not be read or parsed. States nothing about the payload.</summary>
            Unverified,
        }

        internal static CapturedPristineVerdict EvaluateCapturedPristine(
            string backupFolderAbsPath, out string reason)
        {
            if (string.IsNullOrEmpty(backupFolderAbsPath))
            {
                reason = "no-backup-path";
                return CapturedPristineVerdict.Unverified;
            }
            string persistentPath = Path.Combine(backupFolderAbsPath, PersistentSfsName);
            ConfigNode captured;
            try
            {
                if (!File.Exists(persistentPath))
                {
                    reason = "captured-persistent-missing";
                    return CapturedPristineVerdict.Unverified;
                }
                captured = ConfigNode.Load(persistentPath);
            }
            catch (Exception ex)
            {
                reason = $"captured-persistent-unreadable:{ex.GetType().Name}";
                return CapturedPristineVerdict.Unverified;
            }
            if (captured == null)
            {
                reason = "captured-persistent-unparseable";
                return CapturedPristineVerdict.Unverified;
            }

            bool parsekSubdir;
            try { parsekSubdir = Directory.Exists(Path.Combine(backupFolderAbsPath, ParsekSubdirName)); }
            catch { parsekSubdir = false; }

            if (HasParsekGameplayFootprint(captured, parsekSubdir))
            {
                reason = parsekSubdir ? "captured-parsek-subdir" : "captured-parsek-scenario-node";
                return CapturedPristineVerdict.NotPristine;
            }
            reason = "pristine";
            return CapturedPristineVerdict.Pristine;
        }

        /// <summary>
        /// Pure gate deciding whether to make a pre-Parsek backup, with a grep-stable
        /// <paramref name="reason"/> for the log. Ordered cheapest-first; footprint is checked
        /// before brand-new so a Parsek-touched save is never captured.
        /// </summary>
        internal static bool ShouldBackup(
            bool isColdLoad, bool markerExists, bool footprintPresent,
            bool isBackupFolder, bool isBrandNewEmpty, out string reason)
        {
            if (!isColdLoad) { reason = "not-cold-load"; return false; }
            if (markerExists) { reason = "marker-present"; return false; }
            if (isBackupFolder) { reason = "is-backup-folder"; return false; }
            if (footprintPresent) { reason = "already-parsek-footprint"; return false; }
            if (isBrandNewEmpty) { reason = "brand-new-empty"; return false; }
            reason = "eligible";
            return true;
        }

        // ---------------------------------------------------------------------
        // Impure orchestration (runs inside KSP; not xUnit-driven - in-game tested)
        // ---------------------------------------------------------------------

        /// <summary>Absolute path to the advisory done-marker, or null if context is unavailable.</summary>
        internal static string ResolveDoneMarkerPath()
            => RecordingPaths.ResolveSaveScopedPath(DoneMarkerRelative);

        internal static bool DoneMarkerExists()
        {
            string p = ResolveDoneMarkerPath();
            return !string.IsNullOrEmpty(p) && File.Exists(p);
        }

        /// <summary>
        /// Removes any leftover <see cref="StagingPrefix"/> staging directories in the save
        /// folder (crash-safe cleanup). Cheap no-op when none exist.
        /// </summary>
        internal static void SweepOrphanStagingDirs()
        {
            try
            {
                string saveDir = ResolveSaveDir();
                if (string.IsNullOrEmpty(saveDir) || !Directory.Exists(saveDir)) return;

                int swept = 0;
                foreach (string dir in Directory.GetDirectories(saveDir))
                {
                    string name = Path.GetFileName(dir);
                    if (name == null || !name.StartsWith(StagingPrefix, StringComparison.Ordinal))
                        continue;
                    try
                    {
                        Directory.Delete(dir, true);
                        swept++;
                    }
                    catch (Exception ex)
                    {
                        ParsekLog.Warn(Tag, $"SweepOrphanStagingDirs: failed to delete '{dir}': {ex.Message}");
                    }
                }
                if (swept > 0)
                    ParsekLog.Info(Tag, $"Swept {swept} orphan backup-staging dir(s)");
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose(Tag, $"SweepOrphanStagingDirs: {ex.GetType().Name}:{ex.Message}");
            }
        }

        /// <summary>
        /// Decides and (if eligible) performs the one-time pre-Parsek backup. Called once from
        /// the cold-load path of <see cref="ParsekScenario.OnLoad"/>. Fail-loud: a failed copy
        /// logs an Error, warns the player on-screen, and writes no marker (retry next cold load).
        /// </summary>
        internal static BackupAttemptOutcome MaybeBackupOnFirstColdContact()
        {
            bool injectFault = TakeAutomationFault();
            try
            {
                // The backup is unconditional since the 2026-08-27 settings simplification
                // retired the autoBackupExistingSaves setting: it runs once per save, and a
                // player who does not want the extra Load-menu entry can delete it.

                string root = SafeApplicationRootPath();
                string saveName = SafeSaveFolder();
                if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(saveName))
                {
                    ParsekLog.Verbose(Tag,
                        $"Skip: reason=no-save-context root='{root}' save='{saveName}'");
                    return SkippedAttempt(injectFault);
                }

                // Fast path: a prior successful backup wrote the marker. Logged at INFO with the
                // SAME `reason=` literal ShouldBackup would have produced (`marker-present`), and
                // with the save name, because this line IS the idempotency evidence: it is what a
                // second cold contact on an already-backed-up save must emit, and a Verbose,
                // save-less, reason-less line could neither be required by an automated contract
                // nor told apart from the same skip on a different save.
                if (DoneMarkerExists())
                {
                    ParsekLog.Info(Tag,
                        $"Skip: reason=marker-present save='{saveName}' marker='{ResolveDoneMarkerPath()}'");
                    return SkippedAttempt(injectFault);
                }

                string savesDir = Path.Combine(root, "saves");
                string saveDir = Path.Combine(savesDir, saveName);
                string persistentPath = Path.Combine(saveDir, PersistentSfsName);

                // Nothing pristine to back up if there is no on-disk persistent.sfs (e.g. a save
                // not yet flushed). Skip rather than fabricate a payload-less "backup" + permanent
                // marker that would suppress every future retry.
                if (!File.Exists(persistentPath))
                {
                    ParsekLog.Info(Tag,
                        $"Skip: reason=no-persistent-sfs save='{saveName}' path='{persistentPath}' (nothing pristine to back up)");
                    return SkippedAttempt(injectFault);
                }

                bool isBackupFolder = IsParsekBackupFolder(saveDir, saveName);
                bool parsekSubdir = Directory.Exists(Path.Combine(saveDir, ParsekSubdirName));

                ConfigNode onDisk = null;
                try
                {
                    if (File.Exists(persistentPath))
                        onDisk = ConfigNode.Load(persistentPath);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, $"Could not read on-disk '{persistentPath}': {ex.Message}");
                }

                bool footprint = HasParsekGameplayFootprint(onDisk, parsekSubdir);

                bool brandNew = false;
                try
                {
                    if (onDisk != null)
                        brandNew = IsBrandNewEmptySave(CareerSaveParser.Parse(onDisk));
                }
                catch (Exception ex)
                {
                    ParsekLog.Verbose(Tag, $"Progress parse failed (fail-open -> back up): {ex.Message}");
                    brandNew = false;
                }

                if (!ShouldBackup(true, false, footprint, isBackupFolder, brandNew, out string reason))
                {
                    ParsekLog.Info(Tag, $"Skip: reason={reason} save='{saveName}'");
                    return SkippedAttempt(injectFault);
                }

                ParsekLog.Info(Tag,
                    $"First-contact backup: save='{saveName}' footprint={footprint} brandNew={brandNew}");
                return PerformBackup(savesDir, saveName, saveDir, persistentPath, injectFault)
                    ? BackupAttemptOutcome.Published
                    : BackupAttemptOutcome.Failed;
            }
            catch (Exception ex)
            {
                // Fail closed: an attempt that threw before deciding is treated as a failed
                // backup, so the save is held rather than changed without one.
                ParsekLog.Error(Tag, $"MaybeBackupOnFirstColdContact failed: {ex.GetType().Name}:{ex.Message}");
                return BackupAttemptOutcome.Failed;
            }
        }

        /// <summary>
        /// Stages the backup (persistent.sfs first, then loadmeta + craft dirs + sentinel) into a
        /// temp dir under <c>Parsek/</c>, then atomically moves it into
        /// <c>saves/&lt;final name&gt;</c>. Writes the done-marker only after the move succeeds.
        /// </summary>
        private static bool PerformBackup(
            string savesDir, string saveName, string saveDir, string persistentPath, bool injectFault)
        {
            string finalName = BuildBackupFolderName(
                saveName,
                KSPUtil.SystemDateTime.DateTimeNow(),
                candidate => Directory.Exists(Path.Combine(savesDir, candidate)));
            string finalPath = Path.Combine(savesDir, finalName);

            // Stage inside the SOURCE save folder (same volume -> atomic Directory.Move), but NOT
            // under Parsek/: creating an empty Parsek/ here would make a failed backup look like a
            // Parsek footprint on the next load and suppress the retry. A staging subdir inside the
            // save folder is not a top-level saves/ entry, so it never appears in the Load menu.
            string staging = Path.Combine(saveDir, StagingPrefix + Guid.NewGuid().ToString("N"));

            int files = 0;
            long bytes = 0;
            try
            {
                Directory.CreateDirectory(staging);
                // The automation fault fails the attempt here, inside the real try, so the
                // staging cleanup and the Error below run exactly as for a disk fault.
                if (injectFault)
                    throw new IOException("backup fault injected by the automation seam (LoadGame backupFault=fail)");

                // persistent.sfs first: locks in the pristine capture.
                CopyFileInto(persistentPath, staging, ref files, ref bytes);
                CopyFileInto(Path.Combine(saveDir, PersistentLoadMetaName), staging, ref files, ref bytes);

                // The player's saved craft (small; excludes quicksaves + Parsek/ + KSP Backup/).
                foreach (string craftDir in CopiedCraftDirs)
                {
                    string src = Path.Combine(saveDir, craftDir);
                    if (!Directory.Exists(src)) continue;
                    if (!FileIOUtils.CopyDirectory(src, Path.Combine(staging, craftDir), null, Tag,
                            out int f, out long b))
                        throw new IOException($"CopyDirectory failed for '{craftDir}'");
                    files += f;
                    bytes += b;
                }

                WriteSentinel(staging, saveName);

                // Defense in depth: never publish a backup that failed to capture the pristine
                // payload. CopyFileInto silently no-ops on a missing source, so a nonzero craft
                // file count is NOT proof the sfs landed. If it is absent, throw so the catch
                // cleans staging, warns, and writes no marker (retry next cold load).
                if (!File.Exists(Path.Combine(staging, PersistentSfsName)))
                    throw new IOException($"pristine persistent.sfs not captured into staging for save='{saveName}'");

                if (Directory.Exists(finalPath))
                    throw new IOException($"backup folder '{finalName}' already exists");
                Directory.Move(staging, finalPath);

                // OUTCOME-side pristine check, measured off the bytes that actually landed in the
                // folder the player will resume (see EvaluateCapturedPristine). Reported ON the
                // capture line so one grep answers both "did a backup publish" and "was what
                // published gameplay-pristine"; never a control-flow change - the folder is kept
                // and the marker written on every verdict.
                CapturedPristineVerdict pristine =
                    EvaluateCapturedPristine(finalPath, out string pristineReason);

                ParsekLog.Info(Tag,
                    $"Captured pre-Parsek backup: save='{saveName}' -> '{finalName}' files={files} bytes={bytes} dir='{finalPath}' pristineVerdict={pristine}");
                if (pristine == CapturedPristineVerdict.NotPristine)
                {
                    // A MEASURED finding about the payload: Error.
                    ParsekLog.Error(Tag,
                        $"outcome=captured-not-pristine save='{saveName}' backup='{finalName}' reason={pristineReason}; the published folder is KEPT (it is still the player's data) but it is NOT a clean pre-Parsek restore point");
                }
                else if (pristine == CapturedPristineVerdict.Unverified)
                {
                    // NOT an Error: this says nothing about the backup, only that the check
                    // could not run. The marker is written below either way, so nothing will
                    // revisit this - and branding a good backup permanently on a transient
                    // read failure is worse than saying plainly that it went unchecked.
                    ParsekLog.Warn(Tag,
                        $"outcome=captured-pristine-unverified save='{saveName}' backup='{finalName}' reason={pristineReason}; the backup was published and is KEPT, but its payload could not be re-read to confirm it is Parsek-free");
                }
                WriteDoneMarker(finalName);
                ParsekLog.ScreenMessage(
                    $"Parsek backed up your save as '{finalName}' (resume it from the main menu if needed)", 8f);
                return true;
            }
            catch (Exception ex)
            {
                // The screen message is the caller's (ParsekScenario.OnLoad arms the hold and
                // shows HoldScreenMessage once for every failed attempt).
                ParsekLog.Error(Tag,
                    $"FAILED to back up save='{saveName}': {ex.GetType().Name}:{ex.Message}");
                TryDeleteDir(staging);
                return false;
            }
        }

        private static void CopyFileInto(string srcFile, string dstDir, ref int files, ref long bytes)
        {
            if (string.IsNullOrEmpty(srcFile) || !File.Exists(srcFile)) return;
            var fi = new FileInfo(srcFile);
            File.Copy(srcFile, Path.Combine(dstDir, fi.Name), false);
            files++;
            bytes += fi.Length;
        }

        private static void WriteSentinel(string backupFolder, string saveName)
        {
            try
            {
                string body =
                    "This folder is a Parsek pre-installation backup of your save.\r\n" +
                    $"Source save: {saveName}\r\n" +
                    $"Created: {KSPUtil.SystemDateTime.DateTimeNow().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}\r\n" +
                    "Do not delete this file if you want Parsek to keep recognizing this folder as a backup.\r\n";
                File.WriteAllText(Path.Combine(backupFolder, SentinelName), body);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"WriteSentinel failed: {ex.Message}");
            }
        }

        internal static void WriteDoneMarker(string backupFolderName)
        {
            string path = ResolveDoneMarkerPath();
            if (string.IsNullOrEmpty(path))
            {
                ParsekLog.Warn(Tag, "WriteDoneMarker: could not resolve marker path");
                return;
            }
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                string body =
                    "Parsek made a one-time pre-Parsek backup of this save.\r\n" +
                    $"Backup folder: {backupFolderName}\r\n" +
                    $"Written: {KSPUtil.SystemDateTime.DateTimeNow().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}\r\n";
                File.WriteAllText(path, body);
                ParsekLog.Verbose(Tag, $"Wrote done-marker '{path}'");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"WriteDoneMarker failed: {ex.Message}");
            }
        }

        private static void TryDeleteDir(string dir)
        {
            try
            {
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    Directory.Delete(dir, true);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Failed to delete staging dir '{dir}': {ex.Message}");
            }
        }

        private static string ResolveSaveDir()
        {
            string savesDir = ResolveSavesDir();
            string saveName = SafeSaveFolder();
            if (string.IsNullOrEmpty(savesDir) || string.IsNullOrEmpty(saveName)) return null;
            return Path.Combine(savesDir, saveName);
        }

        /// <summary>Absolute path to the instance's <c>saves/</c> directory, or null.</summary>
        internal static string ResolveSavesDir()
        {
            string root = SafeApplicationRootPath();
            return string.IsNullOrEmpty(root) ? null : Path.Combine(root, "saves");
        }

        /// <summary>The current save folder name, or an empty string when unavailable.</summary>
        internal static string CurrentSaveFolderName() => SafeSaveFolder();

        private static string SafeApplicationRootPath()
        {
            try { return KSPUtil.ApplicationRootPath ?? ""; }
            catch { return ""; }
        }

        private static string SafeSaveFolder()
        {
            try { return HighLogic.SaveFolder ?? ""; }
            catch { return ""; }
        }
    }
}
