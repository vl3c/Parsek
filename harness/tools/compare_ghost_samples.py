"""Holds the ghost samples of a run to the recording and to the calculated flight.

    python tools/compare_ghost_samples.py --samples RUN_shots/parsek-ghost-samples.jsonl \
        --save RUN_save --tree 065b796e --log RUN_shots/KSP.log --out DIR

Two steps. The first runs the operator entry of the C# test project (GhostExpectationsTests), which builds the loop from the
save and writes DIR/<tree>.expect.jsonl; --expect takes a file it wrote before instead. The second is pure Python
(lib/ghostcompare.py) and writes DIR/<tree>.compare.txt and .json. --samples can be given more than once, for a replay and a
loop flown in two runs. The save is only read. Build the test project first (dotnet build Source/Parsek.Tests
-p:SkipKspDeploy=true), or pass --build.

Give the save the run left behind, not the one it was staged from: where the load cuts a recording in two, the second half has a
new id at every load, and only the run's own save has the ids of its samples. A run on a private save keeps only the files it
changed (slim-save.json beside them): put it together with rebuild_local_save.py first. A run that was stopped before it saved
left the staged save, which does not have those ids.

Before a flight, --dry 3 --lane scenarios/X.toml shows what that lane would leave unseen: the calculated flight's own samples, cut
down to the stretches the lane watches.

Exit code: 0 ok or only planned differences, 1 a fault, 2 not measured, 3 it could not compare.
"""

import argparse
import itertools
import json
import os
import subprocess
import sys
import tomllib
import zlib

_HARNESS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(_HARNESS, "lib"))

import ghostcompare  # noqa: E402
import looplanes  # noqa: E402
import slimrun  # noqa: E402

_TESTS = os.path.join(os.path.dirname(_HARNESS), "Source", "Parsek.Tests")
_ENTRY = "FullyQualifiedName~TheSamplesOfARun"
EXIT = {ghostcompare.OK: 0, ghostcompare.PLANNED: 0, ghostcompare.FAULT: 1, ghostcompare.NOT_MEASURED: 2}


def export_command(build):
    return ["dotnet", "test"] + (["-m:2", "-p:SkipKspDeploy=true"] if build else ["--no-build"]) + ["--filter", _ENTRY]


def export_environment(save, tree, samples, out, dry=None, route=False):
    env = dict(os.environ)
    env.update({"PARSEK_GHOST_COMPARE_SAVE": os.path.abspath(save), "PARSEK_GHOST_COMPARE_TREE": tree,
                "PARSEK_GHOST_COMPARE_SAMPLES": os.path.abspath(samples), "PARSEK_GHOST_COMPARE_OUT": os.path.abspath(out)})
    for name, value in (("DRY", dry), ("ROUTE", 1 if route else None)):
        env.pop("PARSEK_GHOST_COMPARE_" + name, None)
        if value:
            env["PARSEK_GHOST_COMPARE_" + name] = str(value)
    return env


def _read(path):
    with open(path, encoding="utf-8") as f:
        return ghostcompare.load_lines(f)


def _as_flown(lane, samples, said):
    with open(lane, "rb") as f:
        spec = tomllib.load(f)
    tree = next(r["id"] for r in samples if r["k"] == "tree")
    start = min(r["recordedFrom"] for r in said if r.get("kind") == "ship")
    launches = [r["launchUT"] for r in said if r.get("kind") == "launch" and r["shipOfFlight"] == 0]
    return looplanes.cut_to(looplanes.watched(spec, tree, start, launches), samples, said)


def main(argv=None, run=subprocess.run):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--samples", action="append", default=[], help="parsek-ghost-samples.jsonl of a run; may be repeated")
    ap.add_argument("--save", help="the save folder the run left behind (results/<runId>_save), or with --dry the one to stage (only read)")
    ap.add_argument("--tree", required=True, help="the start of the recording tree id")
    ap.add_argument("--expect", help="an expectation file written before, instead of --save")
    ap.add_argument("--log", action="append", default=[], help="KSP.log of the run, also where only KSP.log.gz or KSP.log.where.txt is; may be repeated")
    ap.add_argument("--out", required=True, help="a folder for the results, outside the repository")
    ap.add_argument("--build", action="store_true", help="build the test project first")
    ap.add_argument("--dry", type=int, metavar="LAUNCHES", help="no run: compare the samples the calculated flight itself would give")
    ap.add_argument("--route", action="store_true", help="with --dry: the flight as a supply route instead of a loop")
    ap.add_argument("--lane", help="with --dry: only what this lane file would see of it")
    ap.add_argument("--short", action="store_true", help="print the verdicts only")
    a = ap.parse_args(argv)
    if not a.expect and not a.save:
        ap.error("--save or --expect is needed")
    if bool(a.dry) == bool(a.samples):
        ap.error("give --samples, or --dry instead of it")
    if a.route and not a.dry:
        ap.error("--route goes with --dry: the samples of a run say themselves what was flown")
    if a.lane and not a.dry:
        ap.error("--lane goes with --dry")
    if not a.expect and os.path.exists(os.path.join(a.save, slimrun.MANIFEST_NAME)):
        # Read as it is, it looks like a save that lost its recordings.
        ap.error("%s holds only the files the run changed; put it together first: python tools/rebuild_local_save.py %s --out DIR" % (a.save, a.save))
    os.makedirs(a.out, exist_ok=True)
    base = os.path.join(a.out, a.tree)
    try:
        if a.dry:
            samples = base + ".dry.jsonl"
        elif len(a.samples) == 1:
            samples = a.samples[0]
        else:
            samples = base + ".samples.jsonl"
            with open(samples, "w", encoding="utf-8", newline="\n") as f:
                for r in ghostcompare.join([_read(p) for p in a.samples]):
                    f.write(json.dumps(r) + "\n")
        expect = a.expect
        if not expect:
            expect = base + ".expect.jsonl"
            before = os.stat(expect).st_mtime_ns if os.path.exists(expect) else None
            done = run(export_command(a.build), cwd=_TESTS, env=export_environment(a.save, a.tree, samples, expect, a.dry, a.route),
                       stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, errors="replace")
            # An old file must never answer for a run it does not know.
            if done.returncode != 0 or not os.path.exists(expect) or os.stat(expect).st_mtime_ns == before:
                sys.stderr.write("the expectations were not written:\n%s\n" % "\n".join((done.stdout or "").splitlines()[-25:]))
                return 3
        logs = []
        for path in a.log:
            # A run on a private save keeps its log once, compressed, and leaves only a pointer here.
            held = slimrun.resolve_log(path)
            if held is None:
                raise OSError("no log at %s, compressed beside it or where its pointer file says" % path)
            logs.append(slimrun.log_lines(held))
        log = itertools.chain.from_iterable(logs) if logs else [] if a.dry else None
        rows, said = _read(samples), _read(expect)
        if a.lane:
            rows, said = _as_flown(a.lane, rows, said)
        report = ghostcompare.compare(rows, said, log)
    except (OSError, EOFError, ValueError, zlib.error) as e:
        sys.stderr.write("cannot compare: %s\n" % e)
        return 3
    with open(base + ".compare.txt", "w", encoding="utf-8", newline="\n") as f:
        f.write(ghostcompare.table(report))
    with open(base + ".compare.json", "w", encoding="utf-8", newline="\n") as f:
        json.dump(report, f, indent=1)
    sys.stdout.write(ghostcompare.table(report, not a.short))
    sys.stdout.write("written: %s.compare.txt and .json\n" % base)
    return EXIT[report["verdict"]]


if __name__ == "__main__":
    sys.exit(main())
