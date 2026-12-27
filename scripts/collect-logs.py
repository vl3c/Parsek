"""
collect-logs.py - Gather KSP/Parsek logs, save snapshots (with every Parsek
sidecar directory: Recordings, Saves, GameState, RewindPoints), and test
results for debugging. A race save's Parsek/Race/ folder holds other players'
files: it is never copied, only listed (path, size, modified time) in
race-listing.txt.

Usage:  python scripts/collect-logs.py [label] [--save NAME] [--skip-validation]
                                      [--skip-recordings]
Output: logs/YYYY-MM-DD_HHMM[_label]/

KSP directory resolution (first match wins):
  1. --ksp-dir argument, used as it is (an error when the folder is absent)
  2. KSPDIR environment variable
  3. <repo>/Kerbal Space Program/
  4. <repo>/../Kerbal Space Program/
"""

import argparse
import gzip
import os
import platform
import re
import shutil
import subprocess
import sys
from datetime import datetime, timezone
from pathlib import Path


REPO_ROOT = Path(__file__).resolve().parent.parent
SKIP_SAVES = {"scenarios", "training"}
ACTIVE_SAVE_RE = re.compile(r"Game State Saved to saves/([^/]+)/")
# The race save's local directory under Parsek/ (RaceDirectoryKeep.DirectoryName in C#).
RACE_DIR_NAME = "Race"
RACE_LISTING_NAME = "race-listing.txt"


def find_ksp_dir(explicit=None):
    """Resolve the KSP directory to collect from, or None.

    An explicit folder is never second-guessed: the harness passes a private copy
    of a run's logs and save, which holds no Assembly-CSharp.dll, and falling back
    to another install would collect a different game's files.
    """
    if explicit:
        path = Path(explicit)
        return path if path.is_dir() else None

    candidates = []

    env = os.environ.get("KSPDIR") or os.environ.get("KSPDir")
    if env:
        candidates.append(Path(env))

    candidates.append(REPO_ROOT / "Kerbal Space Program")
    candidates.append(REPO_ROOT.parent / "Kerbal Space Program")

    for c in candidates:
        marker = c / "KSP_x64_Data" / "Managed" / "Assembly-CSharp.dll"
        if marker.is_file():
            return c

    # Fallback to first existing directory
    for c in candidates:
        if c.is_dir():
            return c

    return None


def find_player_log():
    """Find Unity Player.log based on platform."""
    system = platform.system()
    if system == "Windows":
        appdata = os.environ.get("APPDATA", "")
        if appdata:
            return Path(appdata) / ".." / "LocalLow" / "Squad" / "Kerbal Space Program" / "Player.log"
    elif system == "Linux":
        home = Path.home()
        return home / ".config" / "unity3d" / "Squad" / "Kerbal Space Program" / "Player.log"
    elif system == "Darwin":
        home = Path.home()
        return home / "Library" / "Logs" / "Unity" / "Player.log"
    return None


def human_size(nbytes):
    for unit in ("B", "K", "M", "G"):
        if abs(nbytes) < 1024:
            return f"{nbytes:.0f}{unit}" if unit == "B" else f"{nbytes:.1f}{unit}"
        nbytes /= 1024
    return f"{nbytes:.1f}T"


def dir_size(path):
    total = 0
    for f in path.rglob("*"):
        if not f.is_file():
            continue
        try:
            total += f.stat().st_size
        except OSError:
            continue
    return total


def copy_file(src, dst_dir):
    """Copy a single file. Returns True if copied."""
    src = Path(src)
    if not src.is_file():
        return False
    dst_dir = Path(dst_dir)
    dst_dir.mkdir(parents=True, exist_ok=True)
    try:
        shutil.copy2(src, dst_dir / src.name)
        print(f"  {src.name}  ({human_size(src.stat().st_size)})")
        return True
    except (OSError, shutil.Error) as exc:
        print(f"  {src.name}  (copy failed: {exc})")
        return False


def compress_file(src, dst_dir):
    """Copy a single file gzipped, as <name>.gz. Returns True if copied."""
    src = Path(src)
    if not src.is_file():
        return False
    dst = Path(dst_dir) / (src.name + ".gz")
    try:
        with src.open("rb") as fin, gzip.open(dst, "wb", compresslevel=6) as fout:
            shutil.copyfileobj(fin, fout, 1024 * 1024)
        print(f"  {dst.name}  ({human_size(dst.stat().st_size)} of {human_size(src.stat().st_size)})")
        return True
    except (OSError, shutil.Error) as exc:
        print(f"  {dst.name}  (copy failed: {exc})")
        dst.unlink(missing_ok=True)
        return False


def render_manifest_save_name(text):
    """The `saveName` a render manifest declares in its header, or None.

    The manifest is a ConfigNode written by the M-A7 recorder; its header carries the
    save it was exported from. Pure over the file's text so the decision below is
    testable without a KSP install.
    """
    if not text:
        return None
    for line in text.splitlines():
        stripped = line.strip()
        if not stripped.startswith("saveName"):
            continue
        head, sep, value = stripped.partition("=")
        if not sep or head.strip() != "saveName":
            continue
        return value.strip()
    return None


def should_copy_render_manifest(manifest_save_name, collected_save_name):
    """Decide whether a render manifest belongs to the session being collected.

    Returns (copy, reason). The manifest lives at the KSP root like the test-results
    file, but unlike that file NOTHING clears it between runs: a bundle collected with
    PARSEK_RENDER_MANIFEST unset happily carried a 14-day-old manifest from a different
    save (2026-09-08 bundle, `saveName = s15 (SANDBOX)`), which reads as the session's
    own artifact and is not. Gate on the manifest's own declared save.
    """
    if manifest_save_name is None:
        return False, "no saveName header (unreadable or pre-header manifest)"
    if not collected_save_name:
        return False, "no collected save name to compare against"
    # The recorder writes HighLogic.CurrentGame.Title, which is the save FOLDER plus a
    # bracketed game mode ("s15 (SANDBOX)"), while the collector works in folder names.
    # Accept either spelling; anything else is a manifest from a different save.
    if manifest_save_name == collected_save_name:
        return True, f"saveName '{manifest_save_name}' matches the collected save"
    if manifest_save_name.startswith(collected_save_name + " ("):
        return True, (f"saveName '{manifest_save_name}' is the collected save "
                      f"'{collected_save_name}' with its game mode")
    return False, (f"saveName '{manifest_save_name}' is not the collected save "
                   f"'{collected_save_name}'")


def copy_render_manifest_if_current(ksp_dir, save_name, out_dir):
    """Copy parsek-render-manifest.txt only when it belongs to this session."""
    manifest = Path(ksp_dir) / "parsek-render-manifest.txt"
    if not manifest.is_file():
        return False
    try:
        text = manifest.read_text(encoding="utf-8", errors="replace")
    except OSError as exc:
        print(f"  parsek-render-manifest.txt  (skipped: unreadable: {exc})")
        return False
    declared = render_manifest_save_name(text)
    copy, reason = should_copy_render_manifest(declared, save_name)
    if not copy:
        mtime = datetime.fromtimestamp(manifest.stat().st_mtime).strftime("%Y-%m-%d %H:%M")
        print(f"  parsek-render-manifest.txt  (skipped: {reason}; mtime {mtime})")
        return False
    return copy_file(manifest, out_dir)


def resolve_race_dir(parsek_dir):
    """The race folder under parsek_dir, or None: the one directory spelled exactly
    RACE_DIR_NAME (RaceDirectoryKeep.ResolveRaceDirectory in C#). A case-insensitive
    file system also answers is_dir() for "race", so the real child names decide.
    The copy selection and the listing both key on this, so what one leaves out the
    other lists; a "race" folder or a file named Race is copied like any other."""
    race_dir = Path(parsek_dir) / RACE_DIR_NAME
    if not race_dir.is_dir():
        return None
    if any(p.name == RACE_DIR_NAME and p.is_dir() for p in Path(parsek_dir).iterdir()):
        return race_dir
    return None


def parsek_sidecar_dirs_to_copy(parsek_dir, skip_recordings):
    """Names of the save's Parsek/<dir> subdirectories to copy, sorted.

    Every subdirectory rides along except Race (other players' files; listed by
    write_race_listing instead), Backups (the lost switch link repair's whole-save
    copies, large and never needed to debug) and Recordings when the caller asked to
    skip it. Pure over the directory listing so the selection is testable.
    """
    parsek_dir = Path(parsek_dir)
    if not parsek_dir.is_dir():
        return []
    race_dir = resolve_race_dir(parsek_dir)
    names = sorted(p.name for p in parsek_dir.iterdir()
                   if p.is_dir() and p.name != "Backups"
                   and not (race_dir is not None and p.name == race_dir.name))
    if skip_recordings:
        names = [n for n in names if n != "Recordings"]
    return names


def copy_parsek_sidecar_dirs(parsek_dir, dst_root, skip_recordings):
    """Copy each Parsek/<dir> into dst_root/<dir>, printing one line per directory."""
    parsek_dir, dst_root = Path(parsek_dir), Path(dst_root)
    if skip_recordings:
        print("  Parsek/Recordings/  (skipped)")
    names = parsek_sidecar_dirs_to_copy(parsek_dir, skip_recordings)
    if not names:
        print("  Parsek/  (no sidecar directories)")
        return
    for name in names:
        if not copy_tree(parsek_dir / name, dst_root / name):
            print(f"  {name}/  (empty)")


def race_listing_lines(race_dir):
    """One line per file under race_dir: relative path, size in bytes, modified
    time (UTC), tab-separated, sorted by path. Reads metadata only, never contents."""
    race_dir = Path(race_dir)
    rows = []
    for root, _dirs, files in os.walk(race_dir):
        for name in files:
            path = Path(root) / name
            try:
                st = path.stat()
            except OSError as exc:
                rows.append((path.relative_to(race_dir).as_posix(), f"unreadable: {exc}", ""))
                continue
            mtime = datetime.fromtimestamp(st.st_mtime, timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
            rows.append((path.relative_to(race_dir).as_posix(), str(st.st_size), mtime))
    rows.sort()
    return ["\t".join(r) for r in rows]


def write_race_listing(parsek_dir, out_dir):
    """Write race-listing.txt for Parsek/Race/ into out_dir. A save with no race
    folder (every single-player save) writes nothing and prints nothing."""
    race_dir = resolve_race_dir(parsek_dir)
    if race_dir is None:
        return False
    lines = race_listing_lines(race_dir)
    header = ["# Parsek/Race/ of the collected save: path, size (bytes), modified (UTC).",
              "# The files themselves are not copied."]
    (Path(out_dir) / RACE_LISTING_NAME).write_text("\n".join(header + lines) + "\n", encoding="utf-8")
    print(f"  Parsek/Race/  (not copied: {len(lines)} files listed in {RACE_LISTING_NAME})")
    return True


def copy_tree(src, dst):
    """Copy directory contents. Returns True if anything was copied."""
    src, dst = Path(src), Path(dst)
    if not src.is_dir():
        return False

    copied_any = False
    copied_files = 0
    copied_bytes = 0

    for root, _dirs, files in os.walk(src):
        root_path = Path(root)
        rel_root = root_path.relative_to(src)

        for name in files:
            src_file = root_path / name
            dst_file = dst / rel_root / name
            dst_file.parent.mkdir(parents=True, exist_ok=True)
            try:
                shutil.copy2(src_file, dst_file)
                copied_any = True
                copied_files += 1
                copied_bytes += src_file.stat().st_size
            except (OSError, shutil.Error) as exc:
                rel_path = src_file.relative_to(src)
                print(f"  {src.name}/  (copy failed: {rel_path} - {exc})")

    if not copied_any:
        return False

    print(f"  {src.name}/  ({human_size(copied_bytes)}, {copied_files} files)")
    return True


def copy_save(save_dir, save_name, out_dir, skip_recordings):
    """Copy the save's own files and its Parsek data, save-relative and flat."""
    print(f"Save snapshot ({save_name}):")
    save_out = out_dir / "saves" / save_name
    copy_file(save_dir / "persistent.sfs", save_out)
    copy_file(save_dir / "quicksave.sfs", save_out)
    loadmetas = list(save_dir.glob("*.loadmeta"))
    if loadmetas:
        copied_loadmetas = 0
        for lm in loadmetas:
            if copy_file(lm, save_out):
                copied_loadmetas += 1
        print(f"  {copied_loadmetas}/{len(loadmetas)} .loadmeta files")
    # Every Parsek sidecar directory rides along (Recordings, Saves, GameState,
    # RewindPoints, and whatever is added next): the analyzer and a fixture harvest
    # run over THIS copy, and a save missing Parsek/Saves or Parsek/RewindPoints
    # reads as INV9 rewind-save loss that the live save does not have.
    copy_parsek_sidecar_dirs(save_dir / "Parsek", save_out / "Parsek", skip_recordings)
    write_race_listing(save_dir / "Parsek", out_dir)
    print()

    # Parsek data (flat, for readers that do not want the save-relative layout)
    print("Parsek data:")
    parsek_out = out_dir / "parsek"
    copy_parsek_sidecar_dirs(save_dir / "Parsek", parsek_out, skip_recordings)
    print()


def _detect_save_from_ksp_log(ksp_dir):
    """Return the last save folder KSP wrote to according to KSP.log, or None.

    Parses lines of the form `Game State Saved to saves/<name>/persistent` (also
    matches quicksaves under the same folder). This tracks the *active* save —
    what KSP was actually loaded against — rather than whichever persistent.sfs
    on disk was touched most recently (e.g. by `dotnet test` writing into a
    different save after the playtest ended).
    """
    log_path = ksp_dir / "KSP.log"
    if not log_path.is_file():
        return None
    saves_dir = ksp_dir / "saves"
    try:
        with log_path.open("r", encoding="utf-8", errors="replace") as f:
            data = f.read()
    except OSError:
        return None

    last = None
    for match in ACTIVE_SAVE_RE.finditer(data):
        name = match.group(1)
        if name in SKIP_SAVES:
            continue
        if not (saves_dir / name / "persistent.sfs").is_file():
            continue
        last = name
    return last


def _detect_save_from_mtime(ksp_dir):
    """Fallback: pick the save with the most recently modified persistent.sfs."""
    saves_dir = ksp_dir / "saves"
    if not saves_dir.is_dir():
        return None

    best_name, best_mtime = None, 0
    for entry in saves_dir.iterdir():
        if not entry.is_dir() or entry.name in SKIP_SAVES:
            continue
        sfs = entry / "persistent.sfs"
        if sfs.is_file():
            mtime = sfs.stat().st_mtime
            if mtime > best_mtime:
                best_mtime = mtime
                best_name = entry.name
    return best_name


def detect_save(ksp_dir):
    """Detect the active save. Returns (name, source) or (None, None)."""
    name = _detect_save_from_ksp_log(ksp_dir)
    if name:
        return name, "KSP.log"
    name = _detect_save_from_mtime(ksp_dir)
    if name:
        return name, "mtime (KSP.log unavailable or had no save markers)"
    return None, None


def git_state():
    """Capture git branch, commit, status, and diff --stat."""
    lines = []
    try:
        branch = subprocess.run(
            ["git", "branch", "--show-current"],
            capture_output=True, text=True, cwd=REPO_ROOT,
        )
        commit = subprocess.run(
            ["git", "log", "--oneline", "-1"],
            capture_output=True, text=True, cwd=REPO_ROOT,
        )
        status = subprocess.run(
            ["git", "status", "--short"],
            capture_output=True, text=True, cwd=REPO_ROOT,
        )
        diff = subprocess.run(
            ["git", "diff", "--stat"],
            capture_output=True, text=True, cwd=REPO_ROOT,
        )
        lines.append(f"Branch: {branch.stdout.strip() or 'detached'}")
        lines.append(f"Commit: {commit.stdout.strip()}")
        lines.append("")
        lines.append("--- status ---")
        lines.append(status.stdout.strip())
        lines.append("")
        lines.append("--- diff --stat ---")
        lines.append(diff.stdout.strip())
    except FileNotFoundError:
        lines.append("(git not found)")
    return "\n".join(lines)


def run_log_validation(ksp_log_path, out_dir):
    """Run the KSP.log contract validator and save results."""
    test_csproj = REPO_ROOT / "Source" / "Parsek.Tests" / "Parsek.Tests.csproj"
    if not test_csproj.is_file():
        write_log_validation_failure(
            out_dir,
            ksp_log_path,
            "test project not found",
            f"Expected test project at {test_csproj}")
        print("  log-validation.txt  (FAILED)")
        return

    env = os.environ.copy()
    env["PARSEK_LIVE_VALIDATE_REQUIRED"] = "1"
    env["PARSEK_LIVE_KSP_LOG_PATH"] = str(ksp_log_path)

    result = subprocess.run(
        [
            "dotnet", "test", str(test_csproj),
            "--filter", "FullyQualifiedName~LiveKspLogValidationTests.ValidateLatestSession",
            "--no-build", "-v", "minimal",
        ],
        capture_output=True, text=True, env=env, cwd=str(test_csproj.parent),
        timeout=60,
    )

    output_lines = []
    output_lines.append(f"KSP.log validation: {'PASSED' if result.returncode == 0 else 'FAILED'}")
    output_lines.append(f"Log path: {ksp_log_path}")
    output_lines.append("")
    if result.stdout.strip():
        output_lines.append(result.stdout.strip())
    if result.stderr.strip():
        output_lines.append(result.stderr.strip())

    validation_file = out_dir / "log-validation.txt"
    validation_file.write_text("\n".join(output_lines), encoding="utf-8")

    status = "PASSED" if result.returncode == 0 else "FAILED"
    print(f"  log-validation.txt  ({status})")


def write_log_validation_failure(out_dir, ksp_log_path, reason, detail=""):
    """Write a failed validation artifact when validation could not complete."""
    output_lines = [
        "KSP.log validation: FAILED",
        f"Log path: {ksp_log_path}",
        "",
        f"Validation did not complete: {reason}",
    ]
    if detail:
        output_lines.append(str(detail))

    validation_file = out_dir / "log-validation.txt"
    validation_file.write_text("\n".join(output_lines), encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description="Collect KSP/Parsek debug logs.")
    parser.add_argument("label", nargs="?", default="", help="Short label for the folder name")
    parser.add_argument("--save", default=None, help="Save game name (auto-detects most recent if omitted)")
    parser.add_argument("--ksp-dir", default=None, help="Path to KSP installation (default: auto-detect)")
    parser.add_argument("--output-dir", default=None, help="Output base directory (default: <repo>/logs/)")
    parser.add_argument("--skip-validation", action="store_true", help="Skip KSP.log contract validation")
    parser.add_argument("--skip-recordings", action="store_true", help="Skip copying Parsek/Recordings sidecars")
    parser.add_argument("--player-log", default=None,
                        help="Player.log to copy instead of the machine-wide one (the harness passes "
                             "a private copy taken before the next KSP boot rewrites it)")
    # The harness passes the next three for a lane on an operator-local fixture
    # (harness/lib/slimrun.py): it keeps the save and KSP.log itself, once.
    parser.add_argument("--compress-logs", action="store_true", help="Store KSP.log and Player.log gzipped")
    parser.add_argument("--skip-ksp-log", action="store_true", help="Do not copy KSP.log (it is still validated)")
    parser.add_argument("--skip-save", action="store_true", help="Do not copy the save or its Parsek data")
    args = parser.parse_args()

    # Resolve KSP directory
    ksp_dir = find_ksp_dir(args.ksp_dir)
    if ksp_dir is None and args.ksp_dir:
        print(f"ERROR: --ksp-dir is not a directory: {args.ksp_dir}", file=sys.stderr)
        sys.exit(1)
    if ksp_dir is None or not ksp_dir.is_dir():
        print("ERROR: KSP directory not found.", file=sys.stderr)
        print("Set KSPDIR env var or pass --ksp-dir.", file=sys.stderr)
        sys.exit(1)

    # Resolve output directory (default: ../logs/ relative to repo, i.e. sibling of repo)
    logs_dir = Path(args.output_dir) if args.output_dir else REPO_ROOT.parent / "logs"

    # Resolve save
    if args.save:
        save_name = args.save
        save_source = "--save argument"
    else:
        save_name, save_source = detect_save(ksp_dir)
    if not save_name:
        print("ERROR: No save games found.", file=sys.stderr)
        sys.exit(1)
    save_dir = ksp_dir / "saves" / save_name
    if not save_dir.is_dir():
        print(f"ERROR: Save directory not found: {save_dir}", file=sys.stderr)
        sys.exit(1)

    # Create output directory
    timestamp = datetime.now().strftime("%Y-%m-%d_%H%M")
    folder = f"{timestamp}_{args.label}" if args.label else timestamp
    out_dir = logs_dir / folder
    if out_dir.exists():
        print(f"ERROR: Output directory already exists: {out_dir}", file=sys.stderr)
        sys.exit(1)
    out_dir.mkdir(parents=True)

    print(f"Collecting logs into: {folder}/")
    print(f"KSP: {ksp_dir}")
    print(f"Save game: {save_name}  (source: {save_source})")
    print()

    # KSP logs
    print("KSP logs:")
    copy_log = compress_file if args.compress_logs else copy_file
    if args.skip_ksp_log:
        print("  KSP.log  (skipped)")
    else:
        copy_log(ksp_dir / "KSP.log", out_dir)
    player_log = Path(args.player_log) if args.player_log else find_player_log()
    if player_log:
        copy_log(player_log, out_dir)
    copy_file(ksp_dir / "parsek-test-results.txt", out_dir)
    # M-A7: the render-composition manifest is a KSP-root artifact like the test
    # results file; absent unless PARSEK_RENDER_MANIFEST armed the recorder. Nothing
    # clears it between runs, so it is copied only when its own saveName header names
    # the save being collected - otherwise a stale manifest from another save reads as
    # this session's evidence (it did, on the 2026-09-08 bundle).
    copy_render_manifest_if_current(ksp_dir, save_name, out_dir)
    copy_file(ksp_dir / "Logs" / "ModuleManager" / "ModuleManager.log", out_dir)
    copy_file(ksp_dir / "Logs" / "ModuleManager" / "MMPatch.log", out_dir)
    print()

    if args.skip_save:
        print(f"Save snapshot ({save_name}): skipped")
        print()
    else:
        copy_save(save_dir, save_name, out_dir, args.skip_recordings)

    # Log validation
    ksp_log = ksp_dir / "KSP.log"
    if not args.skip_validation and ksp_log.is_file():
        print("Log validation:")
        try:
            run_log_validation(ksp_log, out_dir)
        except subprocess.TimeoutExpired as exc:
            write_log_validation_failure(
                out_dir,
                ksp_log,
                "timed out after 60s",
                str(exc))
            print("  (timed out after 60s)")
        except Exception as e:
            write_log_validation_failure(
                out_dir,
                ksp_log,
                "unexpected validation error",
                str(e))
            print(f"  (error: {e})")
        print()

    # Git state
    print("Git state:")
    git_file = out_dir / "git-state.txt"
    git_file.write_text(git_state(), encoding="utf-8")
    print("  git-state.txt")
    print()

    # Same files, less disk: Windows compresses the text files in place.
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    import compress_text
    compress_text.compress([str(out_dir)])

    # Summary
    total = human_size(dir_size(out_dir))
    print(f"Done. Total size: {total}")
    print(f"  {out_dir}")


if __name__ == "__main__":
    main()
