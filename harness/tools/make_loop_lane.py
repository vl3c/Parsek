"""Writes the lane that follows a mission of a save in the game: its rewatch, then launches of its loop.

    python tools/make_loop_lane.py --events part-3-of-8.jsonl --mission 11 --save-dir <the save> \
        --template fixtures/local-saves/career-loops --profile steam-mirror --focus-pid <a ship far from the path>
    python tools/make_loop_lane.py --events part-*-of-8.jsonl --estimate [--boot-minutes 45] [--pilots 11 21 44 47]
    python tools/make_loop_lane.py --events part-*-of-8.jsonl --boot-minutes 45 --save-dir ... --template ...   every mission

--plan says what the passes stop for: short (the default: a rewatch without its burns, one launch with every event, a second one
with its liftoffs, landings, docks and edges of space only), pilot (a rewatch and three launches with every event, the first one
warped all the way), warp (the same with no jump) or ends (no rewatch, two launches, each jumped to the last seconds before its
end). Every pass is followed over its end, whatever the plan. Several --mission numbers make one lane that flies them in one boot.

--events are the rows of the calculated check (stage A of docs/dev/plans/plan-career-loop-check.md). The lane goes to
scenarios/local/, which git ignores: a lane of a private save is not committed. The save is only read, to find the tree the
rows belong to. The tool checks the lane before it writes it: every event in a 1x stretch, every end
watched at 1x from before to after it, waits in order, a valid spec.
"""

import argparse
import functools
import glob
import os
import sys
import tomllib

_HARNESS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(_HARNESS, "lib"))

import ghostcompare  # noqa: E402
import hlib  # noqa: E402
import looplanes  # noqa: E402
import saveparse  # noqa: E402


@functools.lru_cache(maxsize=1)
def _parsed(sfs_text):
    return saveparse.parse_sfs(sfs_text)


def tree_of(sfs_text, recordings):
    """The tree that holds these recordings: names repeat in a career, recording ids do not. One that the load of the save cuts in
    two has a second half with an id that no file holds."""
    res = _parsed(sfs_text)
    if not res.ok:
        raise ValueError(res.error)
    found = [t.value("id") for sc in res.root.first("GAME").nodes_named("SCENARIO") for t in sc.nodes_named("RECORDING_TREE")
             if set(recordings) & {r.value("recordingId") for r in t.nodes_named("RECORDING")}]
    if len(found) != 1:
        raise ValueError("%s tree of the save holds the recordings of the mission" % ("more than one" if found else "no"))
    return found[0]


def unnamed(sfs_text, spec):
    """The recordings a lane starts a watch on that the save does not hold: every load of the save cuts them anew, under another id."""
    asked = [st["args"]["rec"] for st in tomllib.loads(spec)["driver"]["steps"] if st["cmd"] == "FarWatch" and st.get("args", {}).get("rec")]
    held = {r.value("recordingId") for sc in _parsed(sfs_text).root.first("GAME").nodes_named("SCENARIO")
            for t in sc.nodes_named("RECORDING_TREE") for r in t.nodes_named("RECORDING")}
    return sorted(set(asked) - held)


def rewatch_refused(save_dir, sfs_text, tree):
    """Why the game would not rewatch this mission, or None: a rewatch starts from the save of its launch, which the fixtures cut
    from a flight do not hold."""
    saves = os.path.join(save_dir, "Parsek", "Saves")
    held = {f.split(".")[0] for f in os.listdir(saves)} if os.path.isdir(saves) else set()
    for sc in _parsed(sfs_text).root.first("GAME").nodes_named("SCENARIO"):
        for t in sc.nodes_named("RECORDING_TREE"):
            if t.value("id") == tree:
                named = [r.value("rewindSave") for r in t.nodes_named("RECORDING") if r.value("rewindSave")]
                return None if any(n in held for n in named) else "no save of its launch (%s) in Parsek/Saves: give --no-rewatch" % (", ".join(named) or "none named")
    return "no such tree in the save"


def loop_refused(sfs_text, tree):
    """Why the player could not loop this mission by hand, or None: a supply route owns the flight it was made from."""
    for sc in _parsed(sfs_text).root.first("GAME").nodes_named("SCENARIO"):
        for routes in sc.nodes_named("ROUTES"):
            if any(r.value("backingMissionTreeId") == tree for r in routes.nodes_named("ROUTE")):
                return "a supply route owns it: stage the save with --drop-routes and give that copy as --save-dir"
    return None


def focus_in_the_way(sfs_text, lane):
    """Why the ship in focus would disturb the watches, or None: a ship on the ground is put down anew after every one of them."""
    state = _parsed(sfs_text).root.first("GAME").first("FLIGHTSTATE")
    ships = state.nodes_named("VESSEL") if state else []
    active = int(state.value("activeVessel") or 0) if state else 0
    ship = next((v for v in ships if v.value("persistentId") == str(lane.focus)), None) if lane.focus else ships[active] if active < len(ships) else None
    if ship is None:
        return "no ship %s in the save" % lane.focus if lane.focus else None
    if not lane.away and ship.value("sit") in ("LANDED", "SPLASHED", "PRELAUNCH"):
        return "the ship in focus (%s) stands on the ground: give another --focus-pid, or --focus-away" % ship.value("name")
    return None


def check(text, lane):
    with open(os.path.join(_HARNESS, "coverage", "registry.toml"), "rb") as f:
        registry = tomllib.load(f)
    return [str(e) for e in hlib.validate_spec(tomllib.loads(text), registry).errors] + looplanes.uncovered(lane)


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--events", nargs="+", required=True)
    ap.add_argument("--mission", type=int, nargs="+")
    ap.add_argument("--short", help="the start of the labels of its pictures and marks; clg<mission> by default")
    ap.add_argument("--resumes", action="store_true", help="the ship in focus goes on being recorded after a load: throw that recording away")
    ap.add_argument("--plan", choices=sorted(looplanes.PLANS), default="short")
    ap.add_argument("--pilots", type=int, nargs="*", default=[], help="missions that keep the plan pilot in --estimate and --boot-minutes")
    ap.add_argument("--boot-minutes", type=float, help="without --mission: share all missions out to boots of about this length and write a lane for each")
    ap.add_argument("--save-dir")
    ap.add_argument("--tree")
    ap.add_argument("--template")
    ap.add_argument("--profile", default="stock-minimal")
    ap.add_argument("--focus-pid", type=int, help="a ship far from the path, for the loop; the save's own active one otherwise")
    ap.add_argument("--focus-away", action="store_true", help="put the ship in focus on an orbit round the Sun first, where the save has none that is out of the way")
    ap.add_argument("--launches", type=int, help="3 by default, 2 with --plan short or ends")
    ap.add_argument("--no-rewatch", action="store_true")
    ap.add_argument("--route", metavar="NAME", help="make a supply route of the flight and follow its runs instead of a loop; needs --now")
    ap.add_argument("--now", type=float, default=0.0, help="the time of the save, for the wait to the first run of a route")
    ap.add_argument("--live", default="", help="a file with more lines for [fixture] (fixture.liveState)")
    ap.add_argument("--head", default="", help="a file with the comment lines of a lane that is committed")
    ap.add_argument("--id")
    ap.add_argument("--out")
    ap.add_argument("--estimate", action="store_true", help="only print the time of every mission in the rows")
    a = ap.parse_args(argv)
    rows = []
    for path in [p for e in a.events for p in sorted(glob.glob(e)) or [e]]:
        with open(path, encoding="utf-8") as f:
            rows += ghostcompare.load_lines(f)

    def lines(path):
        if not path:
            return ""
        with open(path, encoding="utf-8") as f:
            return f.read()

    numbers = a.mission or sorted({r["mission"] for r in rows if r.get("kind") == "mission"} - set(a.pilots)) + a.pilots
    text = None
    save_dir = a.save_dir or (os.path.join(_HARNESS, a.template) if a.template else "")
    if save_dir and os.path.isfile(os.path.join(save_dir, "persistent.sfs")):
        with open(os.path.join(save_dir, "persistent.sfs"), encoding="utf-8-sig", errors="replace") as f:
            text = f.read()

    def lane_of(number, name=""):
        mission = looplanes.Mission(rows, number)
        plan = "pilot" if number in a.pilots else a.plan
        few, no_rewatch = plan in ("short", "ends", "bodies"), a.no_rewatch or plan in ("ends", "bodies")
        return looplanes.Lane(name, a.short or "clg%d" % number, mission, a.tree or (tree_of(text, mission.parts) if text else ""), a.template or "", a.profile, a.focus_pid,
                              a.launches or (2 if few else 3), not no_rewatch, a.route, lines(a.live).rstrip(), a.now, lines(a.head).splitlines(), plan, (), a.resumes, a.focus_away)

    if a.estimate:
        lanes, total = [lane_of(n) for n in numbers], 0.0
        for lane in lanes:
            steps, slow, cost = looplanes.lane_steps(lane)
            total += cost
            print("%3d %-28s %-6s launches %d  steps %4d  1x %6.0f s  all %6.0f s" % (
                lane.mission.number, lane.mission.name[:28], lane.plan, len(lane.mission.launches[:lane.launches]), len(steps), slow, cost))
        print("together %.1f hours after the main menu" % (total / 3600.0))
        if a.boot_minutes:
            flights = looplanes.boots([one for one in lanes if one.plan != "pilot"], a.boot_minutes * 60.0)
            for cost, own in flights:
                print("boot of %3.0f min: missions %s" % (cost / 60.0, " ".join(str(one.mission.number) for one in own)))
            many = len(flights) + sum(1 for one in lanes if one.plan == "pilot")
            print("%d boots, %.1f hours with them" % (many, (total + many * looplanes.BOOT) / 3600.0))
        return 0
    if a.route and (not a.now or len(numbers) > 1):
        ap.error("--route needs --now and one --mission")
    if not (a.mission or a.boot_minutes) or not a.template or not (a.tree or a.save_dir):
        ap.error("--mission (or --boot-minutes), --template and one of --tree / --save-dir are needed")
    if a.tree and len(numbers) > 1:
        ap.error("--tree names one mission")
    if a.mission:
        groups = [[lane_of(n) for n in numbers]]
    else:
        lanes = [lane_of(n) for n in numbers]
        groups = [own for _, own in looplanes.boots([one for one in lanes if one.plan != "pilot"], a.boot_minutes * 60.0)] + [[one] for one in lanes if one.plan == "pilot"]
    for own in groups:
        name = a.id if a.id and len(groups) == 1 else "CLG-LOCAL-%s-%s" % ("-".join("%02d" % one.mission.number for one in own), own[0].plan)
        lane = own[0]._replace(id=name, others=tuple(own[1:]))
        spec = looplanes.build(lane)
        wrong = check(spec, lane)
        for one in own if text else ():
            why = rewatch_refused(save_dir, text, one.tree) if one.rewatch else None
            wrong += ["mission %d cannot be rewatched: %s" % (one.mission.number, why)] if why else []
            why = loop_refused(text, one.tree) if not one.route else None
            wrong += ["mission %d cannot be looped: %s" % (one.mission.number, why)] if why else []
        if text:
            wrong += ["it watches recording %s, which is not in the save: the game cuts that recording as it loads the save, under a new id "
                      "every time. Load the save in the game once, save it there and stage that one" % rec for rec in unnamed(text, spec)]
            why = focus_in_the_way(text, lane)
            wrong += [why] if why else []
        for w in wrong:
            sys.stderr.write("%s: %s\n" % (name, w))
        if wrong:
            return 1
        out = a.out if a.out and len(groups) == 1 else os.path.join(_HARNESS, "scenarios", "local", name + ".toml")
        os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
        with open(out, "w", encoding="utf-8", newline="\n") as f:
            f.write(spec)
        print(next(ln for ln in spec.splitlines() if "Estimated" in ln)[2:])
        print("written: " + out)
    return 0


if __name__ == "__main__":
    sys.exit(main())
