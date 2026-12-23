# Flight brief: the mid-career install lanes (MCI-1..MCI-4, PPB-4)

> Archived 2026-12-23: all five lanes are live-proven, MCI-3 and PPB-4 on their re-flights of 2026-12-18.

Five operator lanes, all authored 2026-12-18 on branch `claude/project-thread-qxd6dp`.
None of them flies a vessel: each is one or two cold loads at the Space Center on the
`stock-minimal` profile. Expected wall time is about 2 to 5 minutes per lane (MCI-1, MCI-3
and PPB-4 boot KSP twice). Status rows: `docs/dev/autotest-status.md`.

First flights 2026-12-18 (branch head e01c6e40d): MCI-1, MCI-2 and MCI-4 PASS (now
Live-proven). MCI-3 PARSEK-FAIL on two takeover defects (todo
GAP-TAKEOVER-FACILITIES-NEVER-CAPTURED), fixed in C#; PPB-4 INVALID(seam-timeout) on
`ExitToMainMenu` at the Space Center, reshaped to a relaunch. Owed: the re-flight of MCI-3
and PPB-4 on a build that carries the fix (fly only those two ids; the provision step
below deploys it). MCI-1 also gained pins after its PASS (todo
INSTALL-BASELINE-FACILITY-LEVELS-EMPTY: the install baseline names the four upgraded
facilities), so fly it again with them.

| Lane | Fixture | What a PASS proves |
| --- | --- | --- |
| `MCI-1-midcareer-install` | `preparsek-midcareer` | Installing into a mid-way career: backup taken, fresh start, the Active contract adopted at the install, seeds captured, the four upgraded buildings read as install levels, Timeline shows the Parsek start; a second boot changes nothing again. |
| `MCI-2-preinstall-save-fresh-start` | `preparsek-midcareer-folder` | A save from before the install, in a folder holding Parsek files: fresh start, the folder files never read. |
| `MCI-3-reinstall-gap-takeover` | `mci-reinstall-gap` | A career played on without Parsek: the gap is read, tech and a building taken over as one "Parsek resumed" row, a warp to before the reinstall refused; a second boot keeps it. |
| `MCI-4-parsek-career-upgrade` | `mci-upgrade-career` | An older build's Parsek career: no fresh start, no gap, no contract adopted. |
| `PPB-4-backup-folder-hold` | `preparsek-backup-folder` | The pre-Parsek backup folder: Parsek stays off with one message per fresh load, the save is written back unchanged. |

## Commands (Windows PC, from the umbrella folder)

Run from the umbrella root (the folder that holds `Parsek\`, `Kerbal Space Program\`,
`automation\` and `logs\`), in a shell where `git`, `dotnet` and `python` work. The
lanes fly on a leased copy, so they do not need the machine turn; another session's lease
or machine lock just makes `claim` refuse (then wait and retry, never delete a lock file).

```bat
cd Parsek
git fetch origin claude/project-thread-qxd6dp
git worktree add ..\Parsek-claude-project-thread-qxd6dp origin/claude/project-thread-qxd6dp
cd ..\Parsek-claude-project-thread-qxd6dp

rem Build this branch's DLL (the deploy into the dev install is harmless; the lease copy is what flies).
cd Source\Parsek
dotnet build
cd ..\..

python harness\missions\bootstrap_venv.py
python harness\tools\ksp_lease.py claim --owner mid-career-install --profile stock-minimal

cd harness
python provision\provision.py --profile stock-minimal --lease
```

Check the provision output names this worktree's `Source\Parsek\bin\Debug\Parsek.dll` as
the deployed source, then fly each lane, console captured under the umbrella `logs\`:

```bat
mkdir ..\..\logs\console\2026-12-18
python run.py --lease --id MCI-1-midcareer-install > ..\..\logs\console\2026-12-18\MCI-1-run1.log 2>&1
python run.py --lease --id MCI-2-preinstall-save-fresh-start > ..\..\logs\console\2026-12-18\MCI-2-run1.log 2>&1
python run.py --lease --id MCI-3-reinstall-gap-takeover > ..\..\logs\console\2026-12-18\MCI-3-run1.log 2>&1
python run.py --lease --id MCI-4-parsek-career-upgrade > ..\..\logs\console\2026-12-18\MCI-4-run1.log 2>&1
python run.py --lease --id PPB-4-backup-folder-hold > ..\..\logs\console\2026-12-18\PPB-4-run1.log 2>&1

python tools\ksp_lease.py release
```

Use the flight date in the console folder name if it is not 2026-12-18. Flying all five
in one call works too: put the five ids in a text file (one per line) and pass
`--ids-file <file>` instead of `--id`.

## Before reading a red verdict

- Confirm the KSP.log of the run came from this branch's DLL: it must contain
  `Cold load starts Parsek fresh` (MCI-1, MCI-2) or `[UninstallGap]` (MCI-3, MCI-4) or
  `Backup-folder hold` (PPB-4). A log with none of these ran another build. For the MCI-3
  re-flight, the deployed DLL must also carry the fix: grep it for the UTF-16 literal
  `still open after` (or the UTF-8 name `ResolveLedgerLevels`). For the MCI-1 re-flight, grep
  it for the UTF-16 literal ` from the save's facility node, ` (or the UTF-8 name `CaptureInstallBaseline`).
- A PARSEK-FAIL already survived the lane's one retry: report it, do not re-run it away.

## What to report back

For each lane:

1. The verdict line (`Classify` / the run's final verdict: PASS, PARSEK-FAIL(<kind>),
   INVALID(<subkind>), KILLED) and the run id (`results\<runId>.json`).
2. On anything but PASS: the red rows of `results\<runId>.json` (the verifier name, its
   verdict and its detail text), and for `expectations` the required patterns reported
   missing and the forbidden patterns reported matched, copied as text.
3. The path of the collected KSP.log (under `harness\results\` or
   `automation\results-archive\<runId>\KSP.log.gz`) and the console log path above.

Paste the text; do not upload the logs anywhere.
