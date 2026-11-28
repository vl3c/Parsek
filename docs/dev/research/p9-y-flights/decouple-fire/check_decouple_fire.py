"""Offline checker for PR #2882 (P9 Y4 decoupler fire state, todo GHOST-DECOUPLER-TORN-OFF-BURSTS).

Usage:
  python check_decouple_fire.py <results-dir>/<runId>            (finds <runId>_save and <runId>_shots/KSP.log)
  python check_decouple_fire.py <save-dir | Recordings-dir | file.prec.txt ...> [--ksp-log KSP.log|KSP.log.gz]

Reads the readable sidecar mirrors (<id>.prec.txt; the harness pins writeReadableSidecarMirrors on)
and lists every Decoupled part event (PART_EVENT type = 0) with recording, UT, pid, part and value:
0 = unrecorded, 1 = fired, 2 = not fired (torn off / no decoupler fired).

Verdict rules:
  - at least one value-1 event (a real decoupler fire was recorded);
  - no value-0 event (a fresh recording stamps every joint-break event 1 or 2);
  - no value-2 event whose part is a decoupler (name in DECOUPLER_NAME_RE): a staged decoupler that
    is the joint child must read fired. Value-2 events on other parts are listed as INFO, not failed:
    launch clamps (LaunchClamp.Release calls part.decouple() and raises no onStageSeparation,
    decompiled KSP 1.12.5) and parts torn off a falling booster legitimately read 2.
  - KSP.log (when found): >= 1 'Decouple fire recorded:' line, >= 1 'Decoupler fired:' line with
    'fire=fired' and 'burst=played', and zero 'reason=decoupler-torn-off'.
Exit 0 on PASS, 1 on FAIL. ASCII only, stdlib only.
"""
import glob
import gzip
import os
import re
import sys

DECOUPLED_TYPE = 0
VALUE_WORD = {0: "unrecorded", 1: "fired", 2: "not-fired"}
DECOUPLER_NAME_RE = re.compile(r"decoupl|separator|seperator", re.IGNORECASE)


def read_text(path):
    opener = gzip.open if path.endswith(".gz") else open
    with opener(path, "rt", encoding="utf-8", errors="replace") as fh:
        return fh.read()


def resolve_inputs(args, ksp_log):
    """A bare <results>/<runId> prefix expands to its _save dir and _shots/KSP.log."""
    paths = []
    for a in args:
        if not os.path.exists(a) and os.path.isdir(a + "_save"):
            paths.append(a + "_save")
            if ksp_log is None:
                for cand in (a + "_shots/KSP.log", a + "_shots/KSP.log.gz"):
                    if os.path.isfile(cand):
                        ksp_log = cand
                        break
        else:
            paths.append(a)
    return paths, ksp_log


def find_mirrors(paths):
    out = []
    for p in paths:
        if os.path.isfile(p):
            out.append(p)
            continue
        for d in (p, os.path.join(p, "Parsek", "Recordings")):
            if os.path.isdir(d):
                out += glob.glob(os.path.join(d, "*.prec.txt"))
                for b in glob.glob(os.path.join(d, "*.prec")):
                    if not os.path.isfile(b + ".txt"):
                        print("WARN no readable mirror for %s (binary PSK0 not decoded here)" % b)
    return sorted(set(out))


def parse_decoupled(text):
    events = []
    for m in re.finditer(r"PART_EVENT\s*\{([^{}]*)\}", text):
        kv = {}
        for line in m.group(1).splitlines():
            if "=" in line:
                k, v = line.split("=", 1)
                kv[k.strip()] = v.strip()
        try:
            t = int(kv.get("type", "-1"))
        except ValueError:
            continue
        if t != DECOUPLED_TYPE:
            continue
        try:
            value = float(kv.get("value", "0") or 0)
        except ValueError:
            value = float("nan")
        events.append((float(kv.get("ut", "nan")), kv.get("pid", "?"), kv.get("part", "?"), value))
    return sorted(events)


def check_log(path):
    lines = read_text(path).splitlines()
    fire_rec = [l for l in lines if "Decouple fire recorded:" in l]
    fire_rec_bg = [l for l in lines if "Decouple fire recorded on background vessel:" in l]
    burst = [l for l in lines if "Decoupler fired:" in l]
    burst_ok = [l for l in burst if "fire=fired" in l and "burst=played" in l]
    burst_unrec = [l for l in burst if "fire=" not in l]
    torn = [l for l in lines if "reason=decoupler-torn-off" in l]
    nothing = [l for l in lines if "Joint break draws nothing:" in l]
    skipped = [l for l in lines if "Decouple burst skipped:" in l]
    no_joint = [l for l in lines if "Stage separation names no waiting joint:" in l]
    print("\nKSP.log %s" % path)
    print("  'Decouple fire recorded:' (active)      = %d" % len(fire_rec))
    print("  'Decouple fire recorded on background'  = %d" % len(fire_rec_bg))
    print("  'Stage separation names no waiting joint' = %d" % len(no_joint))
    print("  'Decoupler fired:' total                = %d (fire=fired+burst=played %d, no fire= token %d)"
          % (len(burst), len(burst_ok), len(burst_unrec)))
    print("  'Joint break draws nothing:'            = %d" % len(nothing))
    print("  'Decouple burst skipped:'               = %d" % len(skipped))
    print("  'reason=decoupler-torn-off'             = %d" % len(torn))
    for l in fire_rec + fire_rec_bg + burst + torn + nothing[:20] + skipped[:10]:
        i = l.find("[Parsek]")
        print("    " + (l[i:] if i >= 0 else l)[:240])
    ok = True
    if not fire_rec and not fire_rec_bg:
        print("FAIL no 'Decouple fire recorded' line")
        ok = False
    if not burst_ok:
        print("FAIL no 'Decoupler fired: ... fire=fired ... burst=played' line")
        ok = False
    if torn:
        print("FAIL decoupler-torn-off appeared %d times" % len(torn))
        ok = False
    return ok


def main(argv):
    args, ksp_log = [], None
    it = iter(argv)
    for a in it:
        if a == "--ksp-log":
            ksp_log = next(it)
        else:
            args.append(a)
    paths, ksp_log = resolve_inputs(args, ksp_log)
    mirrors = find_mirrors(paths)
    if not mirrors:
        print("FAIL no .prec.txt mirrors found under %s" % paths)
        return 1
    ok = True
    counts = {0: 0, 1: 0, 2: 0}
    other = 0
    bad_decoupler_2 = []
    info_2 = []
    for path in mirrors:
        evs = parse_decoupled(read_text(path))
        if not evs:
            continue
        rec = os.path.basename(path).replace(".prec.txt", "")
        print("\n== %s (%d Decoupled events)" % (rec, len(evs)))
        for ut, pid, part, val in evs:
            iv = int(val) if val == val and val in (0.0, 1.0, 2.0) else None
            note = ""
            if iv is None:
                other += 1
                note = "  <-- unexpected value"
                ok = False
            else:
                counts[iv] += 1
                if iv == 0:
                    note = "  <-- unrecorded on a fresh recording"
                    ok = False
                elif iv == 2:
                    if DECOUPLER_NAME_RE.search(part):
                        note = "  <-- BUG: decoupler reads not fired"
                        bad_decoupler_2.append((rec, ut, pid, part))
                        ok = False
                    else:
                        note = "  (not fired: non-decoupler joint child, e.g. clamp / torn part)"
                        info_2.append((rec, ut, pid, part))
            print("    ut=%.3f pid=%s part=%s value=%g (%s)%s"
                  % (ut, pid, part, val, VALUE_WORD.get(iv, "?"), note))
    print("\nTOTAL Decoupled value0=%d value1=%d value2=%d other=%d (value2 on decouplers=%d, on other parts=%d)"
          % (counts[0], counts[1], counts[2], other, len(bad_decoupler_2), len(info_2)))
    if counts[1] == 0:
        print("FAIL no fired (value 1) Decoupled event")
        ok = False
    if ksp_log:
        ok = check_log(ksp_log) and ok
    else:
        print("WARN no KSP.log given or found; log half not checked")
        ok = False
    print("PASS" if ok else "FAIL")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
