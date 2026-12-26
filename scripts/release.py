"""Parsek release packaging script.

Builds Release, runs the tests in Debug and Release (both passes at the same time), and packages
the mod zip for distribution.

Usage: python scripts/release.py
"""

import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import threading
import zipfile
from pathlib import Path


ROOT = Path(__file__).resolve().parent.parent


# Version checkers (KSP-AVC, CKAN's remote-avc) read the URL field. It names the .version file
# uploaded to the LATEST GitHub release, not the one on main: main is bumped before a release
# exists, and a checker reading main would announce a version nobody can download yet.
EXPECTED_VERSION_URL = "https://github.com/vl3c/Parsek/releases/latest/download/Parsek.version"
VERSION_FILE = ROOT / "GameData" / "Parsek" / "Parsek.version"


def read_version():
    version_file = VERSION_FILE
    if not version_file.exists():
        sys.exit(f"ERROR: {version_file} not found")
    data = json.loads(version_file.read_text())
    if data.get("URL") != EXPECTED_VERSION_URL:
        sys.exit(f"ERROR: {version_file} URL is {data.get('URL')!r}, expected {EXPECTED_VERSION_URL!r}")
    v = data["VERSION"]
    return f"{v['MAJOR']}.{v['MINOR']}.{v['PATCH']}"


def check_assembly_version(version):
    asm_info = ROOT / "Source" / "Parsek" / "Properties" / "AssemblyInfo.cs"
    text = asm_info.read_text()
    match = re.search(r'AssemblyVersion\("([^"]+)"\)', text)
    if not match:
        sys.exit("ERROR: AssemblyVersion not found in AssemblyInfo.cs")
    asm_version = match.group(1)
    expected = f"{version}.0"
    if asm_version != expected:
        sys.exit(
            f"ERROR: Version mismatch\n"
            f"  Parsek.version:  {version}\n"
            f"  AssemblyInfo:    {asm_version} (expected {expected})\n"
            f"\nUpdate AssemblyInfo.cs first."
        )


def run(args, label):
    print(f"--- {label} ---")
    result = subprocess.run(args, cwd=ROOT)
    if result.returncode != 0:
        sys.exit(f"ERROR: {label} failed (exit code {result.returncode})")
    print()


TEST_PROJECT = "Source/Parsek.Tests/Parsek.Tests.csproj"

# The one test class that writes a path outside the temp folder: its injectors write the shared
# dev save (skipped where that save is absent). Two processes must never run it at once, so the
# Release pass runs it alone after both concurrent passes (see test_passes).
DEV_SAVE_WRITERS = "Parsek.Tests.SyntheticRecordingTests"


def test_passes():
    """The test runs, as (label, configuration, extra dotnet test args), split into the passes
    that run at the same time and the ones that run after them. Together the Release runs cover
    exactly the Release suite: the second filter is the first one's complement."""
    concurrent = [
        ("Debug", "Debug", []),
        ("Release", "Release", ["--filter", f"FullyQualifiedName!~{DEV_SAVE_WRITERS}"]),
    ]
    after = [
        ("Release dev-save writers", "Release", ["--filter", f"FullyQualifiedName~{DEV_SAVE_WRITERS}"]),
    ]
    return concurrent, after


def test_command(configuration, extra):
    return ["dotnet", "test", TEST_PROJECT, "-c", configuration, "--no-build", *extra]


def make_output_safe(*streams):
    """Test output holds characters that a redirected Windows console code page cannot write."""
    for stream in streams:
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8", errors="replace")


def run_concurrently(jobs):
    """Runs every (label, args) job at once, each with a temp folder of its own (TEMP / TMP /
    TMPDIR: the tests' temp files and the runner's shadow copies must not meet the other pass's),
    printing each output line with its label. Returns the failed labels. A pass whose output could
    not be printed is a failed one, and its output is still read to the end: a full pipe would stop
    the tests for good."""
    lock = threading.Lock()
    failed = []
    procs = []
    unprinted = {}

    def pump(label, proc):
        for line in proc.stdout:
            if label in unprinted:
                continue
            try:
                with lock:
                    sys.stdout.write(f"[{label}] {line}")
                    sys.stdout.flush()
            except (OSError, ValueError) as ex:
                unprinted[label] = f"{type(ex).__name__}: {ex}"

    temp_dirs = []
    try:
        for label, args in jobs:
            temp_dir = tempfile.mkdtemp(prefix="parsek-tests-" + label.lower().replace(" ", "-") + "-")
            temp_dirs.append(temp_dir)
            env = dict(os.environ, TEMP=temp_dir, TMP=temp_dir, TMPDIR=temp_dir)
            print(f"--- Running Tests ({label}): {' '.join(args)} ---")
            proc = subprocess.Popen(args, cwd=ROOT, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                    text=True, encoding="utf-8", errors="replace", bufsize=1)
            thread = threading.Thread(target=pump, args=(label, proc), daemon=True)
            thread.start()
            procs.append((label, proc, thread))
        for label, proc, thread in procs:
            code = proc.wait()
            thread.join()
            if code != 0:
                failed.append(f"{label} (exit code {code})")
            elif label in unprinted:
                failed.append(f"{label} (its output could not be printed: {unprinted[label]})")
    finally:
        for _label, proc, _thread in procs:
            if proc.poll() is None:
                proc.kill()
        for temp_dir in temp_dirs:
            shutil.rmtree(temp_dir, ignore_errors=True)
    print()
    return failed


def run_tests():
    # Build both configurations first, one after the other: the two `dotnet test --no-build` runs
    # below would otherwise each restore and build the same projects at once.
    run(["dotnet", "build", TEST_PROJECT, "-c", "Debug"], "Building Tests (Debug)")
    run(["dotnet", "build", TEST_PROJECT, "-c", "Release"], "Building Tests (Release)")
    concurrent, after = test_passes()
    failed = run_concurrently([(label, test_command(cfg, extra)) for label, cfg, extra in concurrent])
    for label, cfg, extra in after:
        failed += run_concurrently([(label, test_command(cfg, extra))])
    if failed:
        sys.exit("ERROR: tests failed: " + ", ".join(failed))


def find_dll():
    candidates = [
        ROOT / "Source" / "Parsek" / "bin" / "Release" / "net472" / "Parsek.dll",
        ROOT / "Source" / "Parsek" / "bin" / "Release" / "Parsek.dll",
    ]
    for p in candidates:
        if p.exists():
            return p
    sys.exit("ERROR: Parsek.dll not found in Release output")


def package(version):
    dll = find_dll()
    zip_name = f"Parsek-v{version}.zip"
    out = ROOT / zip_name

    print(f"--- Packaging {zip_name} ---")

    files = {
        "GameData/Parsek/Plugins/Parsek.dll": dll,
        "GameData/Parsek/Parsek.version": ROOT / "GameData" / "Parsek" / "Parsek.version",
        "GameData/Parsek/LICENSE.txt": ROOT / "LICENSE",
        "GameData/Parsek/Textures/parsek_32.png": ROOT / "img" / "parsek logo - 32.png",
        "GameData/Parsek/Textures/parsek_64.png": ROOT / "img" / "parsek logo - 64.png",
    }

    for label, src in files.items():
        if not src.exists():
            sys.exit(f"ERROR: Missing {src}")

    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as zf:
        for arc_name, src in files.items():
            zf.write(src, arc_name)

    print(f"\nOutput: {out}")
    print(f"\nContents:")
    with zipfile.ZipFile(out, "r") as zf:
        for info in zf.infolist():
            print(f"  {info.file_size:>8}  {info.filename}")

    print(f"\nSize: {out.stat().st_size:,} bytes")


def main():
    make_output_safe(sys.stdout, sys.stderr)
    version = read_version()
    print(f"=== Parsek Release v{version} ===\n")

    check_assembly_version(version)
    run(["dotnet", "build", "Source/Parsek/Parsek.csproj", "-c", "Release"], "Building Release")
    # Debug and Release, at the same time. Release because it is the configuration the zip
    # ships, and its JIT inlining is what pulls a Unity ECall back into a tested method when an
    # isolating helper lacks NoInlining.
    run_tests()
    package(version)

    # The release carries TWO assets: the zip, and the version file on its own, which the URL
    # field above resolves to. Upload both, e.g.:
    #   gh release create v<version> Parsek-v<version>.zip GameData/Parsek/Parsek.version ...
    print(f"\nRelease assets to upload (both):")
    print(f"  Parsek-v{version}.zip")
    print(f"  {VERSION_FILE.relative_to(ROOT).as_posix()}")
    print(f"\n=== Done ===")


if __name__ == "__main__":
    main()
