"""Fixture + spec gates for the mid-career install lanes (MCI-1..MCI-4, PPB-4).

WHAT THIS FILE GUARDS.

  1. The five fixtures are DERIVED by `tools/build_preparsek_midcareer.py` from two
     committed careers. A re-harvest of a donor that is not followed by a re-run of the
     builder would leave the lanes flying a subject nobody meant; the drift cells below
     rebuild every file in memory and compare bytes.
  2. The shape each lane rests on, read off the committed files: the inert node and no
     Parsek folder where the lane needs a save Parsek has never seen, the folder's own
     GameState files where it needs a pre-install save in a Parsek folder, the sentinel
     naming the source save, and the stamp 600 s behind the clock on the gap save.
  3. THE DRY CHECK. Every logContract regex the five specs pin is run against a sample
     log rendered from the C# format strings that write those lines (the success the
     lane expects): every `required` pattern must match it and no `forbidden` pattern
     may. Every forbidden pattern must also match a sample of the failure it names, so
     none is vacuous. And every C# literal the samples were rendered from must still be
     in the source, so a rewording reds here instead of on a flight.

IT READS OUTSIDE `harness/` (the C# sources under Source/Parsek), read-only, like
`test_preparsek_fixtures.py`.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import importlib.util
import os
import re
import unittest

from _fixture_corpus import load_toml

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS = os.path.dirname(_HERE)
_REPO = os.path.dirname(_HARNESS)

SAVES = os.path.join(_HARNESS, "fixtures", "saves")
SCENARIOS = os.path.join(_HARNESS, "scenarios")
PARSEK_SRC = os.path.join(_REPO, "Source", "Parsek")

SPEC_MCI1 = "MCI-1-midcareer-install.toml"
SPEC_MCI2 = "MCI-2-preinstall-save-fresh-start.toml"
SPEC_MCI3 = "MCI-3-reinstall-gap-takeover.toml"
SPEC_MCI4 = "MCI-4-parsek-career-upgrade.toml"
SPEC_PPB4 = "PPB-4-backup-folder-hold.toml"

RELAUNCH = "[harness] ---- relaunch: boot 2 of this attempt starts here ----"


def _load_builder():
    path = os.path.join(_HARNESS, "tools", "build_preparsek_midcareer.py")
    spec = importlib.util.spec_from_file_location("build_preparsek_midcareer", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _spec(name):
    return load_toml(os.path.join(SCENARIOS, name))


def _read(path):
    with open(path, "r", encoding="utf-8", errors="replace") as fh:
        return fh.read()


def _p(level, tag, msg):
    """One KSP.log line as ParsekLog.Write renders it, behind KSP's own prefix."""
    return "[LOG 12:00:00.000] [Parsek][%s][%s] %s" % (level, tag, msg)


# ---------------------------------------------------------------------------
# Sample logs: the success each lane expects, rendered from the C# formats.
# ---------------------------------------------------------------------------

_FRESH = ("Cold load starts Parsek fresh: reason=save-has-no-parsek-data (its ParsekScenario node is "
          "missing or empty) parsekFolder=%s - the folder's Parsek/GameState files are not read: "
          "empty ledger (seeded from this save's own funds, science and reputation), no game-state "
          "events, milestones or baselines, and the save names no recordings; the folder's files "
          "stay on disk for the saves that name them")
_ADOPT = ("Contract adoption: took over the contracts Active at install as Space Center accepts at "
          "ut=185734.04058351662 (no advance): observed=12 adopted=1 notActive=11 ownedByLedgerRow=0 "
          "ownedByEvent=0 noGuid=0 duplicate=0 convertFailed=0 titles=[Test RT-5 at Kerbin]")
_SEEDROWS = "Showed 3 seed row(s) at the Parsek start ut=185734.04058351662 (mid-career install)"
_PATCH_OK = ("PatchContracts: removedStale=0, removedFinishedTombstoned=0, restored=0, registered=0, "
             "skippedExisting=1, noSnapshot=0, noType=0, typeNotFound=0, loadFailed=0, "
             "archivedToFinished=0, archiveAlreadyFinished=0, archiveNoFinishedState=0, "
             "archiveOutcomeLater=0, archiveNoClock=0, archiveFailed=0, archiveLateFiled=0, "
             "archiveLateFailed=0, ledgerActive=1, ledgerTerminal=0, kspTotal=12, kspFinished=0")
_TECH_OK = ("PatchTechTree: available=9, madeAvailable=0, madeUnavailable=0, alreadyAvailable=9, "
            "alreadyUnavailable=0, missingTargets=0, relockRefused=0, utCutoff=185734.04, baselineUt=185734.04")

_INSTALL_FACILITIES = ("facility levels: 10 read, 10 from the save's facility node, 4 above level 1 "
                      "[SpaceCenter/AstronautComplex:2,SpaceCenter/LaunchPad:2,"
                      "SpaceCenter/MissionControl:2,SpaceCenter/TrackingStation:2]")
_BASELINE = ("Captured baseline at ut=0: tech=9, facilities=10, buildings=11, contracts=1, crew=6, "
             "science=48.5, reputation=12.3 (currency singletons expected=ResearchAndDevelopment, "
             "Reputation, loaded=ResearchAndDevelopment, Reputation); " + _INSTALL_FACILITIES)
_INSTALL_LEVELS = ("FacilityInstallLevels: 10 facility level(s) from the earliest baseline, 4 above level 1 "
                   "[SpaceCenter/Administration:1,SpaceCenter/AstronautComplex:2,SpaceCenter/FlagPole:1,"
                   "SpaceCenter/LaunchPad:2,SpaceCenter/MissionControl:2,SpaceCenter/ResearchAndDevelopment:1,"
                   "SpaceCenter/Runway:1,SpaceCenter/SpaceplaneHangar:1,SpaceCenter/TrackingStation:2,"
                   "SpaceCenter/VehicleAssemblyBuilding:1]")

SAMPLE_MCI1 = [
    _p("INFO", "Backup", "First-contact backup: save='preparsek-midcareer' footprint=False brandNew=False"),
    _p("INFO", "Backup", "Captured pre-Parsek backup: save='preparsek-midcareer' -> "
       "'preparsek-midcareer (pre-Parsek 2026-12-18 12-00)' files=2 bytes=227791 "
       "dir='C:/KSP/saves/preparsek-midcareer (pre-Parsek 2026-12-18 12-00)' pristineVerdict=Pristine"),
    _p("INFO", "LoadPolicy", _FRESH % "present"),
    _p("INFO", "Baseline", _BASELINE),
    _p("VERBOSE", "UninstallGap", "No gap: reason=fresh-start saveUT=185734.04058351662 lastParsekSaveUT=NaN"),
    _p("INFO", "LedgerOrchestrator", "PreLedgerSubjectSeed: captured from the live R&D subjects: subjects=14 "
       "withScience=14 seeded=14 seededScience=48.5 ownedByLedger=0 belowNoise=0 ledgerActions=3 pendingSubjects=0"),
    _p("INFO", "LedgerOrchestrator", "PreLedgerProgressSeed: captured from the live ProgressTracking tree: "
       "nodes=24 liveComplete=20 seededNodes=20 excludedByLedgerRow=0 excludedByEvent=0 seededRecords=2 "
       "seededRecordThresholds=4 recordsOwnedByLedger=0 recordsUnresolved=0 ledgerActions=3"),
    _p("INFO", "ContractAdoption", _ADOPT),
    _p("VERBOSE", "LedgerOrchestrator", _INSTALL_LEVELS),
    _p("INFO", "KspStatePatcher", _TECH_OK),
    _p("INFO", "KspStatePatcher", _PATCH_OK),
    _p("VERBOSE", "Timeline", _SEEDROWS),
    _p("INFO", "TestCommands", "flushandquit: saved=true game-loaded=true; quitting"),
    RELAUNCH,
    _p("INFO", "Backup", "Skip: reason=marker-present save='preparsek-midcareer' "
       "marker='C:/KSP/saves/preparsek-midcareer/Parsek/pre-parsek-backup.txt'"),
    _p("VERBOSE", "UninstallGap", "No gap: reason=saveUT-not-after-stamp saveUT=185790.5 lastParsekSaveUT=185790.5"),
    _p("VERBOSE", "LedgerOrchestrator", _INSTALL_LEVELS),
    _p("INFO", "KspStatePatcher", _TECH_OK),
    _p("INFO", "KspStatePatcher", _PATCH_OK),
    _p("VERBOSE", "Timeline", _SEEDROWS),
]

SAMPLE_MCI2 = [
    _p("INFO", "Backup", "Skip: reason=already-parsek-footprint save='preparsek-midcareer-folder'"),
    _p("INFO", "LoadPolicy", _FRESH % "present"),
    _p("VERBOSE", "Ledger", "Ledger cleared for a fresh start (the save has no Parsek data): no rows; "
       "the progress seed, the subject seed and the contract adoption start uncaptured"),
    _p("VERBOSE", "UninstallGap", "No gap: reason=fresh-start saveUT=185734.04058351662 lastParsekSaveUT=NaN"),
    _p("INFO", "ContractAdoption", _ADOPT),
    _p("INFO", "KspStatePatcher", _TECH_OK),
    _p("INFO", "KspStatePatcher", _PATCH_OK),
    _p("VERBOSE", "Timeline", _SEEDROWS),
]

_GAP_ID = "gap_0123456789ab"
_FOLD = ("Folded 3 uninstall gap takeover row(s) of 1 takeover(s) into 1 'Parsek resumed' row(s)")
_WARP_NO = ("Warp to time not pressed: button disabled (targetUT=0.0 reason=Parsek was removed and "
            "reinstalled after this point, so you can't go back to before the reinstall)")
_WARP_REJ = ("uiaction rejected reason=warp-button-disabled window=timeline date=Y1 D1 0:00 targetUT=0.0 "
             "plan=unreachable disabledReason=Parsek was removed and reinstalled after this point, so "
             "you can't go back to before the reinstall")
_TECH_GAP = ("PatchTechTree: available=3, madeAvailable=0, madeUnavailable=0, alreadyAvailable=3, "
             "alreadyUnavailable=0, missingTargets=0, relockRefused=0, utCutoff=951.64, baselineUt=345.18")

SAMPLE_MCI3 = [
    _p("INFO", "UninstallGap", "Gap detected: saveUT=951.64 lastParsekSaveUT=351.63999999997014 gap=600.0s id=" + _GAP_ID),
    _p("INFO", "UninstallGap", "Takeover %s armed (mode=CAREER, categoriesNotInMode=0): id=%s resumeUT=951.64 "
       "lastParsekSaveUT=351.63999999997014 captured=False open=[contracts,tech,facilities,milestones,"
       "subjects,strategies,kerbals]" % (_GAP_ID, _GAP_ID)),
    _p("INFO", "UninstallGap", "took over contracts for %s at ut=951.64: observed=3 filed=0 duplicates=0 skipped=0" % _GAP_ID),
    _p("INFO", "UninstallGap", "took over tech for %s at ut=951.64: observed=3 filed=1 duplicates=0 skipped=0 "
       "ids=[engineering101]" % _GAP_ID),
    _p("INFO", "UninstallGap", "took over facilities for %s at ut=951.64: observed=10 filed=2 duplicates=0 "
       "skipped=0 ids=[SpaceCenter/TrackingStation->2, SpaceCenter/LaunchPad/Facility/Flag->repaired]" % _GAP_ID),
    _p("INFO", "UninstallGap", "takeover complete id=%s rows=4 resumeUT=951.64" % _GAP_ID),
    _p("INFO", "KspStatePatcher", _TECH_GAP),
    _p("VERBOSE", "Timeline", _FOLD),
    _p("INFO", "WarpTime", _WARP_NO),
    _p("WARN", "TestCommands", _WARP_REJ),
    _p("INFO", "TestCommands", "flushandquit: saved=true game-loaded=true; quitting"),
    RELAUNCH,
    _p("VERBOSE", "UninstallGap", "No gap: reason=saveUT-not-after-stamp saveUT=990.12 lastParsekSaveUT=990.12"),
    _p("INFO", "KspStatePatcher", _TECH_GAP),
    _p("VERBOSE", "Timeline", _FOLD),
    _p("INFO", "WarpTime", _WARP_NO),
    _p("WARN", "TestCommands", _WARP_REJ),
]

SAMPLE_MCI4 = [
    _p("INFO", "Backup", "Skip: reason=already-parsek-footprint save='mci-upgrade-career'"),
    _p("VERBOSE", "UninstallGap", "No gap: reason=no-stamp saveUT=351.63999999997014 lastParsekSaveUT=NaN"),
    _p("INFO", "KspStatePatcher", _TECH_GAP),
    _p("INFO", "Scenario", "OnSave: saving 1 committed recordings"),
]

_HOLD_ARM = ("Backup-folder hold armed: save='preparsek-backup-folder' reason=pre-parsek-backup-folder - "
             "this folder is a pre-Parsek backup (parsek_backup_source.txt), so Parsek stays inert in it "
             "(no recording, no career changes, no Parsek/ folder, its node saved back as loaded); delete "
             "parsek_backup_source.txt from the folder to use Parsek in it")
_GATE = ("Parsek inert: save 'preparsek-backup-folder' is a pre-Parsek backup (parsek_backup_source.txt) "
         "scene=SPACECENTER site=ParsekScenario.OnLoad - Parsek saves the save's Parsek node back as "
         "loaded and changes nothing")
_STASH = ("OnLoad: pre-Parsek backup folder - Parsek node kept verbatim for save pass-through "
          "(0 value(s), 0 node(s)); nothing loaded")
_HELD_SAVE = ("OnSave: pre-Parsek backup folder - wrote the loaded Parsek node back verbatim (0 entries); "
              "no Parsek state saved")
_NOTICE = ("Startup notice posted in SPACECENTER after 0 dropped attempt(s): This is the pre-Parsek "
           "backup of preparsek-midcareer. Parsek stays off in it so it stays as it was.")

SAMPLE_PPB4 = [
    _p("INFO", "Backup", _HOLD_ARM),
    _p("INFO", "GameModeGate", _GATE),
    _p("INFO", "Scenario", _STASH),
    _p("INFO", "Init", _NOTICE),
    _p("INFO", "Scenario", _HELD_SAVE),
    _p("INFO", "Scenario", _STASH),
    _p("INFO", "Scenario", _HELD_SAVE),
    _p("INFO", "TestCommands", "flushandquit: saved=true game-loaded=true; quitting"),
    RELAUNCH,
    _p("INFO", "Backup", _HOLD_ARM),
    _p("INFO", "GameModeGate", _GATE),
    _p("INFO", "Scenario", _STASH),
    _p("INFO", "Init", _NOTICE),
    _p("INFO", "Scenario", _HELD_SAVE),
]

SAMPLES = {
    SPEC_MCI1: SAMPLE_MCI1,
    SPEC_MCI2: SAMPLE_MCI2,
    SPEC_MCI3: SAMPLE_MCI3,
    SPEC_MCI4: SAMPLE_MCI4,
    SPEC_PPB4: SAMPLE_PPB4,
}

# Per spec, per forbidden pattern: a line set showing the failure it names, appended to the
# success sample. Keyed by the pattern text, so a reworded pattern reds as unmapped.
_RELOCK = _p("INFO", "KspStatePatcher", _TECH_OK.replace("madeUnavailable=0", "madeUnavailable=1"))
_REMOVE = _p("INFO", "KspStatePatcher", _PATCH_OK.replace("removedStale=0", "removedStale=1"))
_FACW = _p("VERBOSE", "KspStatePatcher", "PatchFacilities: 'SpaceCenter/LaunchPad' level 1 -> 0 "
           "(ledgerLevel=1, destroyed=False)")
_DEMOLISH = _p("INFO", "KspStatePatcher", "PatchDestructionState: demolished "
               "'SpaceCenter/LaunchPad/Facility/Flag' (ledger: destroyed at or before 951.6)")
_GAP = _p("INFO", "UninstallGap", "Gap detected: saveUT=5 lastParsekSaveUT=1 gap=4.0s id=" + _GAP_ID)
_FILES = _p("INFO", "Scenario", "OnLoad game state from files (no GAME_STATE node)")
_ERR = _p("ERROR", "Scenario", "OnLoad: exception phase=ledger-load")
_ADOPT_OWNED = _p("INFO", "ContractAdoption", _ADOPT.replace("adopted=1", "adopted=0")
                  .replace("ownedByLedgerRow=0", "ownedByLedgerRow=1"))

COMMON_FAILURES = {
    "PatchTechTree: available=[0-9]+, madeAvailable=[0-9]+, madeUnavailable=[1-9]": [_RELOCK],
    "PatchContracts: removedStale=[1-9]": [_REMOVE],
    "PatchFacilities: '[^']+' level [0-9]+ -> ": [_FACW],
    "PatchDestructionState: demolished '": [_DEMOLISH],
    "Gap detected: ": [_GAP],
    "\\[Parsek\\]\\[ERROR\\]": [_ERR],
    "OnLoad game state from files \\(no GAME_STATE node\\)": [_FILES],
    "Cold load starts Parsek fresh: ": [_p("INFO", "LoadPolicy", _FRESH % "absent")],
    "Captured pre-Parsek backup": [_p("INFO", "Backup", "Captured pre-Parsek backup: save='x' -> 'y'")],
    "Contract adoption: took over [^\\n]* adopted=[1-9]": [_p("INFO", "ContractAdoption", _ADOPT)],
}

FAILURES = {
    SPEC_MCI1: {
        "(?s)Cold load starts Parsek fresh: .*Cold load starts Parsek fresh: ":
            [_p("INFO", "LoadPolicy", _FRESH % "present")],
        "(?s)Contract adoption: took over .*Contract adoption: took over ":
            [_p("INFO", "ContractAdoption", _ADOPT)],
        "(?s)PreLedgerSubjectSeed: captured .*PreLedgerSubjectSeed: captured ": [SAMPLE_MCI1[5]],
        "(?s)PreLedgerProgressSeed: captured .*PreLedgerProgressSeed: captured ": [SAMPLE_MCI1[6]],
        "Install baseline at ut=[0-9]+ still has no facility levels after ":
            [_p("WARN", "Baseline", "Install baseline at ut=185734 still has no facility levels after 10 tries "
                "(stock's facility scenario holds no facility yet): a facility whose rows leave the walk "
                "defaults to level 1")],
        "(?s)Captured pre-Parsek backup: .*Captured pre-Parsek backup: ": [SAMPLE_MCI1[1]],
    },
    SPEC_MCI2: {
        "ownedByLedgerRow=[1-9]": [_ADOPT_OWNED],
    },
    SPEC_MCI3: {
        "\\[UninstallGap\\] takeover gap_[0-9a-f]{12} still open after ":
            [_p("WARN", "UninstallGap", "takeover %s still open after 10 retry walk(s) (open=[facilities]): "
                "stock's state for them never became readable in this scene" % _GAP_ID)],
        "(?s)Gap detected: .*Gap detected: ": [SAMPLE_MCI3[0]],
        "(?s)Takeover gap_[0-9a-f]{12} armed .*Takeover gap_[0-9a-f]{12} armed ": [SAMPLE_MCI3[1]],
        "uiaction warp pressed window=timeline":
            [_p("INFO", "TestCommands", "uiaction warp pressed window=timeline date=Y1 D1 0:00 "
                "targetUT=0.0 plan=rewind rewindKind=launch inFlight=false")],
    },
    SPEC_MCI4: {
        "Takeover gap_[0-9a-f]{12} armed ": [SAMPLE_MCI3[1]],
    },
    SPEC_PPB4: {
        "First-contact backup: save='preparsek-backup-folder'":
            [_p("INFO", "Backup", "First-contact backup: save='preparsek-backup-folder' footprint=False brandNew=False")],
        "Contract adoption: took over ": [_p("INFO", "ContractAdoption", _ADOPT)],
        "OnSave: saving [0-9]+ committed": [_p("INFO", "Scenario", "OnSave: saving 0 committed recordings")],
        "Backup folder loads normally":
            [_p("INFO", "Backup", "Backup folder loads normally: save='preparsek-backup-folder' has the sentinel")],
        "OnSave: pre-Parsek backup folder - wrote the loaded Parsek node back verbatim \\((?!0 entries\\))":
            [_p("INFO", "Scenario", _HELD_SAVE.replace("(0 entries)", "(3 entries)"))],
        "(?s)Backup-folder hold armed: (?:(?!---- relaunch: boot 2 ).)*Backup-folder hold armed: ":
            [_p("INFO", "Backup", _HOLD_ARM)],
        "(?s)Startup notice posted [^\\n]*This is the pre-Parsek backup(?:(?!---- relaunch: boot 2 ).)*"
        "Startup notice posted [^\\n]*This is the pre-Parsek backup": [_p("INFO", "Init", _NOTICE)],
        "Backup-folder hold cleared: ":
            [_p("INFO", "Backup", "Backup-folder hold cleared: save='preparsek-backup-folder' reason=fresh load "
                "from the main menu: checking the backup folder again")],
    },
}

# Every C# literal a sample line above was rendered from: (path under Source/Parsek, text).
SOURCE_LITERALS = (
    ("LogIO/ParsekLog.cs", "[Parsek][{level}][{safeSubsystem}] {safeMessage}"),
    ("LogIO/PreParsekBackup.cs", "First-contact backup: save='{saveName}' footprint={footprint} brandNew={brandNew}"),
    ("LogIO/PreParsekBackup.cs", "Captured pre-Parsek backup: save='{saveName}' -> '{finalName}' files={files} "
                                 "bytes={bytes} dir='{finalPath}' pristineVerdict={pristine}"),
    ("LogIO/PreParsekBackup.cs", "Skip: reason={reason} save='{saveName}'"),
    ("LogIO/PreParsekBackup.cs", "Skip: reason=marker-present save='{saveName}' marker="),
    ("LogIO/PreParsekBackup.cs", "\"already-parsek-footprint\""),
    ("LogIO/PreParsekBackup.cs", "\"Backup-folder hold\""),
    ("LogIO/PreParsekBackup.cs", "{label} armed: save='{saveFolder}' reason={reason} - this folder is a pre-Parsek backup "),
    ("LogIO/PreParsekBackup.cs", "{HoldLabel(heldKind)} cleared: save='{heldSaveFolder}' reason={reason}"),
    ("LogIO/PreParsekBackup.cs", "BackupFolderHoldReason = \"pre-parsek-backup-folder\""),
    ("LogIO/PreParsekBackup.cs", "SentinelName = \"parsek_backup_source.txt\""),
    ("LogIO/PreParsekBackup.cs", "\"This is the pre-Parsek backup of \" + name + \". Parsek stays off in it so it stays as it was.\""),
    ("Controllers/ParsekScenario.InertPassthrough.cs", "\"fresh load from the main menu: checking the backup folder again\""),
    ("Controllers/ParsekScenario.InertPassthrough.cs", "BackupFolderInertReason = \"pre-Parsek backup folder\""),
    ("Controllers/ParsekScenario.InertPassthrough.cs", "\" - Parsek node kept verbatim for save pass-through (\""),
    ("Controllers/ParsekScenario.InertPassthrough.cs", "\" - wrote the loaded Parsek node back verbatim (\""),
    ("Controllers/ParsekScenario.InertPassthrough.cs", "(copied == 1 ? \" entry\" : \" entries\") + \"); no Parsek state saved\""),
    ("Controllers/ParsekScenario.InertPassthrough.cs", "\"Backup folder loads normally: save='\""),
    ("Patches/ParsekGameModeGate.cs", "\"Parsek inert: save '\" + (saveFolder ?? \"\") + \"' is a pre-Parsek backup\""),
    ("Patches/ParsekGameModeGate.cs", "+ \" scene=\" + scene"),
    ("Controllers/StartupNotices.cs", "\"Startup notice posted in {0} after {1} dropped attempt(s): {2}\""),
    ("Controllers/ParsekScenario.SessionReset.cs", "\"Cold load starts Parsek fresh: reason=save-has-no-parsek-data (its ParsekScenario node is \""),
    ("Controllers/ParsekScenario.SessionReset.cs", "+ \"missing or empty) parsekFolder=\""),
    ("Controllers/ParsekScenario.SessionReset.cs", "+ \" - the folder's Parsek/GameState files are not read: empty ledger"),
    ("Controllers/ParsekScenario.SessionReset.cs", "\"OnLoad game state from files (no GAME_STATE node)\""),
    ("Controllers/LoadReconcilePolicy.cs", "LogTag = \"LoadPolicy\""),
    ("GameActions/Ledger.cs", "\"Ledger cleared for a fresh start (the save has no Parsek data): no rows; the progress seed, \""),
    ("GameActions/LedgerOrchestrator.cs", "Tag = \"LedgerOrchestrator\""),
    ("GameActions/LedgerOrchestrator.Seeds.cs", "\"PreLedgerSubjectSeed: captured from the live R&D subjects: \""),
    ("GameActions/LedgerOrchestrator.Seeds.cs", "\"subjects={0} withScience={1} seeded={2} seededScience={3} ownedByLedger={4} \""),
    ("GameActions/LedgerOrchestrator.Seeds.cs", "\"PreLedgerProgressSeed: captured from the live ProgressTracking tree: \""),
    ("GameActions/LedgerOrchestrator.Seeds.cs", "\"nodes={0} liveComplete={1} seededNodes={2} excludedByLedgerRow={3} \""),
    ("GameActions/PreLedgerContractAdoption.cs", "Tag = \"ContractAdoption\""),
    ("GameActions/PreLedgerContractAdoption.cs", "\"observed={0} adopted={1} notActive={2} ownedByLedgerRow={3} ownedByEvent={4} \""),
    ("GameActions/PreLedgerContractAdoption.cs", "\"noGuid={5} duplicate={6} convertFailed={7}\""),
    ("GameActions/LedgerOrchestrator.ContractAdoption.cs", "\"Contract adoption: took over the contracts Active at install as Space Center accepts at ut=\""),
    ("GameActions/LedgerOrchestrator.ContractAdoption.cs", "\" (no advance): \""),
    ("GameActions/KspStatePatcher.Tech.cs", "$\"PatchTechTree: available={target.Count.ToString(IC)}, \""),
    ("GameActions/KspStatePatcher.Tech.cs", "$\"madeAvailable={madeAvailable.ToString(IC)}, \""),
    ("GameActions/KspStatePatcher.Tech.cs", "$\"madeUnavailable={madeUnavailable.ToString(IC)}, \""),
    ("GameActions/FacilityStatePatcher.cs", "$\"PatchDestructionState: demolished '{db.id}'"),
    ("GameActions/LedgerOrchestrator.UninstallGapTakeover.cs", "r.Type == GameActionType.FacilityRepair ? \"repaired\""),
    ("GameActions/KspStatePatcher.Contracts.cs", "$\"PatchContracts: removedStale={removedStale.ToString(IC)}, \""),
    ("GameActions/KspStatePatcher.Contracts.cs", "$\"ledgerActive={activeIds.Count.ToString(IC)}, \""),
    ("GameActions/FacilityStatePatcher.cs", "$\"PatchFacilities: '{facilityId}' level {currentLevel.ToString(IC)} -> \""),
    ("GameActions/GameStateBaseline.cs", "ParsekLog.Info(\"Baseline\","),
    ("GameActions/GameStateBaseline.cs", "$\"Captured baseline at ut={baseline.ut:F0}: tech={baseline.researchedTechIds.Count}, \""),
    ("GameActions/GameStateBaseline.cs", "$\"loaded={CurrencyScenarioReadiness.Format(loadedCurrencies)}); \" +"),
    ("GameActions/StockFacilityLevels.cs", "return \"facility levels: \" + count.ToString(CultureInfo.InvariantCulture) + \" read, \""),
    ("GameActions/StockFacilityLevels.cs", "+ \" from the save's facility node, \" + names.Count.ToString(CultureInfo.InvariantCulture)"),
    ("GameActions/StockFacilityLevels.cs", "+ \" above level 1 [\" + string.Join(\",\", names.ToArray()) + \"]\";"),
    ("GameActions/StockFacilityLevels.cs", "names.Add(kvp.Key + \":\" + ledgerLevel.ToString(CultureInfo.InvariantCulture));"),
    ("GameActions/StockFacilityLevels.cs", "names.Sort(StringComparer.Ordinal);"),
    ("GameActions/GameStateStore.cs", "\"Install baseline at ut=\" + baseline.ut.ToString(\"F0\", CultureInfo.InvariantCulture)"),
    ("GameActions/GameStateStore.cs", "+ \" completed after \" + attempt.ToString(CultureInfo.InvariantCulture) + \" try(s): \""),
    ("GameActions/GameStateStore.cs", "+ \" still has no facility levels after \""),
    ("GameActions/LedgerOrchestrator.cs", "\"FacilityInstallLevels: \" + levels.Count.ToString(CultureInfo.InvariantCulture) +"),
    ("GameActions/LedgerOrchestrator.cs", "\" facility level(s) from the earliest baseline, \" +"),
    ("GameActions/LedgerOrchestrator.cs", "aboveOne.ToString(CultureInfo.InvariantCulture) + \" above level 1 [\" + summary + \"]\" +"),
    ("GameActions/LedgerOrchestrator.cs", "parts.Add(keys[i] + \":\" + level.ToString(CultureInfo.InvariantCulture));"),
    ("GameActions/LedgerOrchestrator.cs", "string summary = string.Join(\",\", parts.ToArray())"),
    ("Timeline/TimelineBuilder.cs", "$\"Showed {parsekStartRows.ToString(IC)} seed row(s) at the Parsek start \""),
    ("Timeline/TimelineBuilder.cs", "$\"ut={parsekStartUT.ToString(\"R\", IC)} (mid-career install)\""),
    ("Timeline/TimelineBuilder.cs", "$\"Folded {gapRowsFolded.ToString(IC)} uninstall gap takeover row(s) of \""),
    ("Timeline/TimelineBuilder.cs", "$\"{gapRowsByTakeover.Count.ToString(IC)} takeover(s) into {gapEntries.ToString(IC)} \""),
    ("Timeline/TimelineBuilder.cs", "\"'Parsek resumed' row(s)\""),
    ("Controllers/UninstallGapDetector.cs", "\"Gap detected: saveUT={0} lastParsekSaveUT={1} gap={2}s id={3}\""),
    ("Controllers/UninstallGapDetector.cs", "\"No gap: reason={0} saveUT={1} lastParsekSaveUT={2}\""),
    ("Controllers/UninstallGapDetector.cs", "\"Takeover {0} armed (mode={1}, categoriesNotInMode={2}): {3}\""),
    ("GameActions/UninstallGapTakeover.cs", "\"id={0} resumeUT={1} lastParsekSaveUT={2} captured={3} open=[{4}]\""),
    ("GameActions/UninstallGapTakeover.cs", "Tag = \"UninstallGap\""),
    ("GameActions/UninstallGapTakeover.cs", "\"takeover complete id={0} rows={1} resumeUT={2}\""),
    ("Controllers/ParsekScenario.UninstallGap.cs", "\"takeover \" + open.Id + \" still open after \""),
    ("GameActions/UninstallGapTakeover.cs", "\"Parsek was removed and reinstalled after this point, so you can't go back to before the reinstall\""),
    ("GameActions/UninstallGapTakeover.Select.cs", "\"observed={0} filed={1} duplicates={2} skipped={3}\""),
    ("GameActions/LedgerOrchestrator.UninstallGapTakeover.cs", "\"took over \" + category + \" for \" + gap.Id + \" at ut=\""),
    ("GameActions/LedgerOrchestrator.UninstallGapTakeover.cs", "\" ids=[\" + KspStatePatcher.ComposeBoundedIdentitySample(sample, 10) + \"]\""),
    ("GameActions/LedgerOrchestrator.UninstallGapTakeover.cs", "r => r.FacilityId + \"->\""),
    ("GameActions/LedgerOrchestrator.UninstallGapTakeover.cs", ": r.ToLevel.ToString(CultureInfo.InvariantCulture)));"),
    ("GameActions/StockFacilityLevels.cs", "result[p.Id] = p.RefLevelIndex + 1;"),
    ("GameActions/StockFacilityLevels.cs", "result[p.Id] = LedgerLevelFromNormalized(p.Id, norm);"),
    ("GameActions/StockFacilityLevels.cs", "probe.SavedLvl = proto.configNode.GetValue(\"lvl\");"),
    ("UI/TimelineWindowUI.cs", "\"Warp to time not pressed: button disabled (targetUT={0:F1} reason={1})\""),
    ("UI/TimelineWindowUI.cs", "WarpToTimeRefusalButtonDisabled = \"warp-button-disabled\""),
    ("TestCommands/ParsekTestCommandAddon.UiWarp.cs", "$\"uiaction rejected reason={refusal} window={spec.Name}{detail}\""),
    ("TestCommands/ParsekTestCommandAddon.UiWarp.cs", "$\" date={dateText} targetUT={WarpUtF1(targetUT)} \""),
    ("TestCommands/ParsekTestCommandAddon.UiWarp.cs", "$\"plan={TestCommandUiWarpTime.PlanToken(warpPlan.Kind)} \""),
    ("TestCommands/ParsekTestCommandAddon.UiWarp.cs", "$\"disabledReason={disabledReason ?? string.Empty}\""),
    ("TestCommands/ParsekTestCommandAddon.UiWarp.cs", "$\"uiaction warp pressed window={spec.Name} date={dateText} \""),
    ("TestCommands/TestCommandUiWarpTime.cs", "default: return \"unreachable\";"),
    ("TestCommands/ParsekTestCommandAddon.cs", "private const string Tag = \"TestCommands\";"),
    ("TestCommands/ParsekTestCommandAddon.cs", "flushandquit: saved="),
    ("Controllers/ParsekScenario.cs", "$\"OnSave: saving {recordings.Count} committed recordings\""),
)


class MidCareerFixtureDriftTests(unittest.TestCase):
    """Wires `build_preparsek_midcareer.py --check` into the suite."""

    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()

    def test_the_target_set_is_the_five_lanes_fixtures(self):
        self.assertEqual(
            ["mci-reinstall-gap", "mci-upgrade-career", "preparsek-backup-folder",
             "preparsek-midcareer", "preparsek-midcareer-folder"],
            sorted(t for t, _b, _k in self.builder.TARGETS))

    def test_every_committed_fixture_is_byte_identical_to_a_fresh_build(self):
        for target, base, kind in self.builder.TARGETS:
            with self.subTest(fixture=target):
                self.assertEqual([], self.builder.build_one(target, base, kind, check_only=True))


class MidCareerFixtureShapeTests(unittest.TestCase):
    """The shape each lane rests on, read off the committed files."""

    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()

    def _lines(self, name):
        return self.builder.read_lines(os.path.join(SAVES, name, "persistent.sfs"))

    def test_the_pre_install_saves_carry_the_inert_node_only(self):
        for name in ("preparsek-midcareer", "preparsek-midcareer-folder", "preparsek-backup-folder"):
            with self.subTest(fixture=name):
                lines = self._lines(name)
                start, end = self.builder.scenario_node(lines, "ParsekScenario")
                body = [l.strip() for l in lines[start + 2:end - 1]]
                self.assertEqual(["name = ParsekScenario", "scene = 7, 5, 8, 6"], body)
                self.assertNotIn("\t\t\tname = ParsekSettings", lines)

    def test_only_the_folder_fixture_carries_parsek_files(self):
        self.assertFalse(os.path.exists(os.path.join(SAVES, "preparsek-midcareer", "Parsek")))
        self.assertFalse(os.path.exists(os.path.join(SAVES, "preparsek-backup-folder", "Parsek")))
        ledger = os.path.join(SAVES, "preparsek-midcareer-folder", "Parsek", "GameState", "ledger.pgld")
        self.assertTrue(os.path.isfile(ledger))
        # The folder's ledger owns the save's one Active contract: the discriminator
        # between a load that read the folder and the fresh start.
        self.assertIn("1a9762e8-8c97-495b-b451-ad62726c08cb", _read(ledger))
        self.assertIn("1a9762e8-8c97-495b-b451-ad62726c08cb",
                      _read(os.path.join(SAVES, "preparsek-midcareer", "persistent.sfs")))

    def test_the_backup_folder_sentinel_names_the_source_save(self):
        path = os.path.join(SAVES, "preparsek-backup-folder", "parsek_backup_source.txt")
        with open(path, "rb") as fh:
            data = fh.read()
        self.assertIn(b"\r\nSource save: preparsek-midcareer\r\n", data)
        self.assertTrue(data.startswith(b"This folder is a Parsek pre-installation backup"))

    def test_the_gap_save_stamp_is_600_seconds_behind_its_clock(self):
        lines = self._lines("mci-reinstall-gap")
        node = self.builder.scenario_node(lines, "ParsekScenario")
        stamp = self.builder.get_value(lines, node, "savedAtUT")
        self.assertEqual("351.63999999997014", stamp)
        self.assertEqual("951.64", self.builder.flightstate_ut(lines))
        self.assertAlmostEqual(600.0, float("951.64") - float(stamp), places=6)
        self.assertIn("\t\t\tid = engineering101", lines)

    def test_the_gap_repaired_a_pad_building_the_ledger_has_destroyed(self):
        row = ["GAME_ACTION", "{", "\tut = 351.5", "\ttype = 16",
               "\tactionId = %s" % self.builder.GAP_BUILDING_ACTION_ID, "\tseq = 29", "\tcseq = 87",
               "\tfacilityId = SpaceCenter/LaunchPad/Facility/Flag", "}"]
        # The load reads the save's embedded ledger; the file is its twin.
        for leaf, pad in ((os.path.join("Parsek", "GameState", "ledger.pgld"), ""),
                          ("persistent.sfs", "\t" * 4)):
            with self.subTest(file=leaf):
                text = _read(os.path.join(SAVES, "mci-reinstall-gap", leaf))
                self.assertEqual(1, text.count("\n" + "".join(pad + l + "\n" for l in row)))
                self.assertEqual(1, text.count(self.builder.GAP_BUILDING_ACTION_ID))
        lines = self._lines("mci-reinstall-gap")
        node = self.builder.find_node(lines, self.builder.GAP_BUILDING,
                                      *self.builder.scenario_node(lines, "ScenarioDestructibles"))
        self.assertEqual("True", self.builder.get_value(lines, node, "intact"))

    def test_the_upgrade_save_has_no_stamp(self):
        lines = self._lines("mci-upgrade-career")
        node = self.builder.scenario_node(lines, "ParsekScenario")
        self.assertIsNone(self.builder.get_value(lines, node, "savedAtUT"))

    def test_each_spec_stages_its_own_fixture(self):
        want = {
            SPEC_MCI1: "fixtures/saves/preparsek-midcareer",
            SPEC_MCI2: "fixtures/saves/preparsek-midcareer-folder",
            SPEC_MCI3: "fixtures/saves/mci-reinstall-gap",
            SPEC_MCI4: "fixtures/saves/mci-upgrade-career",
            SPEC_PPB4: "fixtures/saves/preparsek-backup-folder",
        }
        for name, template in want.items():
            with self.subTest(spec=name):
                spec = _spec(name)
                self.assertEqual(template, spec["fixture"]["saveTemplate"])
                self.assertEqual("none", spec["fixture"]["injectedRecordings"])


class MidCareerLogContractDryCheckTests(unittest.TestCase):
    """Every pinned regex against a log rendered from the C# formats."""

    def test_every_required_pattern_matches_the_success_sample(self):
        for name, sample in SAMPLES.items():
            text = "\n".join(sample) + "\n"
            for pat in _spec(name)["expectations"]["logContracts"]["required"]:
                with self.subTest(spec=name, pattern=pat):
                    self.assertIsNotNone(re.search(pat, text))

    def test_no_forbidden_pattern_matches_the_success_sample(self):
        for name, sample in SAMPLES.items():
            text = "\n".join(sample) + "\n"
            for pat in _spec(name)["expectations"]["logContracts"]["forbidden"]:
                with self.subTest(spec=name, pattern=pat):
                    self.assertIsNone(re.search(pat, text))

    def test_every_forbidden_pattern_catches_the_failure_it_names(self):
        for name, sample in SAMPLES.items():
            mapping = dict(COMMON_FAILURES)
            mapping.update(FAILURES.get(name, {}))
            for pat in _spec(name)["expectations"]["logContracts"]["forbidden"]:
                with self.subTest(spec=name, pattern=pat):
                    self.assertIn(pat, mapping, "no failure sample for this forbidden pattern")
                    text = "\n".join(sample + mapping[pat]) + "\n"
                    self.assertIsNotNone(re.search(pat, text))

    def test_the_relaunch_marker_is_the_one_run_py_writes(self):
        import hlib
        self.assertEqual(RELAUNCH, hlib.RELAUNCH_STITCH_MARKER % 2)

    def test_every_rendered_literal_is_still_in_the_source(self):
        cache = {}
        for rel, literal in SOURCE_LITERALS:
            with self.subTest(file=rel, literal=literal):
                if rel not in cache:
                    cache[rel] = _read(os.path.join(PARSEK_SRC, *rel.split("/")))
                self.assertIn(literal, cache[rel])


if __name__ == "__main__":
    unittest.main()
