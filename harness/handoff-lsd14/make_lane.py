#!/usr/bin/env python3
"""Fills LSD-14's spec from the numbers its headless cell dumps, and checks every pattern.

  python3 make_lane.py lsd14.txt OUT.toml     from the cell's dump (PARSEK_LANE_LINE_DUMP)
  python3 make_lane.py --predicted OUT.toml   from STY-0's log values and one orbit period

Each required pattern must match, and no forbidden pattern may match, a run log put together
from the dump's own lines and from the in-game lines below, which follow the C# format strings.
Exit code 1 on any miss.
"""
import math
import re
import sys
import tomllib

ACTIVATE = 20760.0
NAME = "LSD14 Ore Run"


def f2(v):
    return "%.2f" % v


def near(v, tol):
    """A pattern for a printed UT within tol seconds of v."""
    lo, hi = int(math.floor(v - tol)), int(math.floor(v + tol))
    return "(?:" + "|".join(str(i) for i in range(lo, hi + 1)) + r")(?:\.[0-9]+)?"


def ore(v):
    """A pattern for an Ore amount printed with R: 15, 14.99999, 15.000001."""
    return r"(?:%d|%d\.9[0-9]*|%d\.0[0-9]*)" % (v, v - 1, v)


def last_digits(text):
    """A dumped log string with the last decimal of each F2 number open."""
    out = re.escape(text).replace(r"\ ", " ")
    return re.sub(r"([0-9]\\\.[0-9])[0-9](?![0-9])", r"\1[0-9]", out)


def predicted():
    lap = 2 * math.pi * math.sqrt(699746.0 ** 3 / 3.5316e12)
    n = dict(DockAUT=465.15, UndockAUT=471.50, DockBUT=647.03, UndockBUT=10445.50,
             ReturnDockUT=12638.23, StayLapS=lap, PeriodA=lap, PeriodB=lap, RecordedLaps=5)
    n["StayStartUT"], n["StayEndUT"] = 653.0, 10440.0
    n["OutLegId"] = n["ReturnLegId"] = None
    n["LaunchUT"] = n["UndockAUT"] + math.ceil((ACTIVATE - n["UndockAUT"]) / lap) * lap
    n["SpanS"] = n["ReturnDockUT"] - n["UndockAUT"]
    n["RunS"] = n["NextRunS"] = n["SpanS"] - 5 * lap
    n["DockBAtUT"] = n["LaunchUT"] + n["DockBUT"] - n["UndockAUT"]
    n["DockedToUT"] = n["DockBAtUT"] + n["UndockBUT"] - n["DockBUT"] - 5 * lap
    n["ReturnDockAtUT"] = n["LaunchUT"] + n["RunS"]
    n["NextLaunchUT"] = n["LaunchUT"] + math.ceil(n["RunS"] / lap) * lap
    n["NextDockBAtUT"] = n["NextLaunchUT"] + n["DockBUT"] - n["UndockAUT"]
    n["NextDockedToUT"] = n["NextDockBAtUT"] + n["DockedToUT"] - n["DockBAtUT"]
    n["FirstWaits"] = n["NextWaitsLine"] = "DockedLaps@%s -5x%ss" % (f2(n["StayStartUT"]), f2(lap))
    n["Stay"] = "%s..%s lap=%ss recorded=5" % (f2(n["StayStartUT"]), f2(n["StayEndUT"]), f2(lap))
    return n, []


def from_dump(path):
    text = open(path, encoding="utf-8").read().splitlines()
    cut = text.index("")
    n = {}
    for line in text[:cut]:
        key, _, value = line.partition(" = ")
        try:
            n[key] = float(value)
        except ValueError:
            n[key] = value
    lines = text[cut + 1:]
    sched = next(x for x in lines if "station ladder schedule: " in x)
    n["Stay"] = re.search(r"stay=\[(.*?) used\]", sched).group(1)
    n["FirstWaits"] = re.search(r"firstWaits=\[(.*?)\]", sched).group(1)
    chain = [x for x in lines if "Route ladder base: " in x and " base cycle=1 " in x]
    n["NextWaitsLine"] = re.search(r"waits base=\[(.*?)\]", chain[0]).group(1)
    return n, lines


def synthetic_lines(n):
    """The headless lines a --predicted run has no dump for, after their C# format strings."""
    tree, mission = "ab" * 16, "14d0c4ed-backing"
    launch, nxt = n["LaunchUT"], n["NextLaunchUT"]
    sched = ("[Parsek][VERBOSE][MissionPeriodicity] station ladder schedule: mission=%s origin=2710512000 T_S=%ss "
             "biasS=0.02s dest=2710513000 T_D=%ss biasD=-0.10s tolD=5.24s strict=2 coast=[none] stay=[%s used] "
             "later=[DockedLaps x] cap=43200s floor=20760.00 minSpacing=%ss base=[%s] firstCycle=0 firstLaunch=%s "
             "firstRung=1 firstLaps=0 firstWaits=[%s] kept=9 buildUT=20760.00")

    def schedule(base):
        return sched % (mission, f2(n["PeriodA"]), f2(n["PeriodB"]), n["Stay"], f2(n["SpanS"]), base, f2(launch), n["FirstWaits"])

    base_line = "[Parsek][VERBOSE][Route] Route ladder base: route 14d0c4ed base cycle=%d rung=1 laps=0 ut=%r (was none) next cycle=%d rung=1 laps=0 ut=%r waits base=[%s] next=[x] consumed=-1 at ut=%r"
    multi = "[Parsek][INFO][Route] LoopRoute(multi): route 14d0c4ed cycle=cycle-%d cMin=%d "
    out = [
        "[Parsek][INFO][Route] Built route id=14d0c4ed origin=midtree:pid=2710512000 originSurface=0 originLat=0 originLon=0 originAlt=1 tree=%s spanStartUT=%r undockUT=1 dockUT=%r span=1 interval=1 cadenceN=1 members=5 excluded=7 stops=2 stop-resources=1 stop-inventory=0 " % (tree, n["UndockAUT"], n["ReturnDockUT"]),
        "[Parsek][INFO][Route] Built multi-stop route id=14d0c4ed stops=2 [#0:dockUT=%r,seg=3,offset=1,pid=2710513000,body=Kerbin,deliver=1,pickup=0 #1:dockUT=%r,seg=-1,offset=1,pid=2710512000,body=Kerbin,deliver=1,pickup=0]" % (n["DockBUT"], n["ReturnDockUT"]),
        "[Parsek][INFO][Route] Docked stay cuts: id=14d0c4ed run=1 cuts=0 cut=0 shortRun=1 kept=1 [window=dock-%r-target-2710513000 timed-per-launch]" % n["DockBUT"],
        "[Parsek][VERBOSE][Route] BuildMission: id=%s tree=%s excludedKeys=7 originStation=2710512000 destinationStation=2710513000 destinationStop=0 dockUT=%r returnDockUT=%r loopInterval=1 " % (mission, tree, n["DockBUT"], n["ReturnDockUT"]),
        "[Parsek][INFO][Mission] Route destination lock: mission='%s' tree=%s focus pid=2710513000 dockUT=%s ignoredAnchors=2 unresolvedAnchors=0 ignoredDocks=0 lock=Locked source=dock bp=x meetingUT=1" % (NAME, tree, f2(n["DockBUT"])),
        "[Parsek][INFO][Route] TryActivate: route=14d0c4ed now Active nextDispatchUT=20760",
        schedule("none"),
        "[Parsek][INFO][Mission] MissionLoopUnit: mission='%s' tree=%s station ladder: base=[none] pins=session firstCycle=0 firstLaunch=%s spacing=1s cadence=1s kept=9 coast=[none] return=strict stay=[%s] coastBack=[none: UnusableInput]" % (NAME, tree, f2(launch), n["Stay"]),
        "[Parsek][INFO][StationApproach] MissionLoopUnit: mission='%s' tree=%s station approach plan: mode=LiveApproach station=2710513000 guid=ab carrier=#2 carrierId=%s rampStart=1 meeting=2 handOverEnd=3 dock=%s section=2 " % (NAME, tree, n["OutLegId"] or "ab" * 16, f2(n["DockBUT"])),
        "[Parsek][INFO][MissionPeriodicity] Route station ladder: mission=%s cycle=0 due=20760.00 rung=1 extraLaps=0 destErr=-3.47 tol=5.24 returnErr=-1.57 waits=[%s] wait=1236.66 cap=43200 launchUT=%s from=commitment" % (mission, n["FirstWaits"], f2(launch)),
        base_line % (0, launch, 1, nxt, n["FirstWaits"], launch + 1),
        (multi % (0, 0)) + "dispatch fired (carrierStopIndex=0) at ut=1 runUT=%r" % n["DockBAtUT"],
        (multi % (0, 0)) + "partial \u2014 window stop=0 emitted=1 (more windows pending this cycle); lastObserved held at -1 completedCycles=0 runUT=%r" % n["DockBAtUT"],
        "---- loaded ----",
        schedule("cycle=0 rung=1 laps=0 ut=%r" % launch),
        (multi % (0, 0)) + "last dock reached \u2014 window stop=1 emitted=1 snapped lastObserved=0 completedCycles=1 skippedCycles=0 lostUndelivered=0 armedPause=none runUT=%r" % n["ReturnDockAtUT"],
        base_line % (1, nxt, 2, nxt + 1, n["NextWaitsLine"], nxt + 1),
        (multi % (1, 1)) + "dispatch fired (carrierStopIndex=0) at ut=1 runUT=%r" % n["NextDockBAtUT"],
        (multi % (1, 1)) + "partial \u2014 window stop=0 emitted=1 (more windows pending this cycle); lastObserved held at 0 completedCycles=1 runUT=%r" % n["NextDockBAtUT"],
    ]
    return out


def run_log(n, lines):
    """The lane's run log: the headless lines in their order, the game's between them."""
    leg = (n["ReturnLegId"] or "cd" * 16)[:8]

    def mark(label):
        return "[Parsek][INFO][TestCommands] MISSIONMARK label=%s ut=1" % label

    def read(label, pairs):
        return ["[Parsek][INFO][TestCommands] readvesselresources expect resource=Ore expected=%.4f actual=%.4f diff=0.0000 tolerance=0.0100 match=true" % (v, v) for v in pairs]

    def delivery(dest, pid, v):
        return "[Parsek][INFO][Route] Delivery write: route=14d0 dest=%s pid=%s resource=Ore requested=%d written=%d tankBefore=15 tankAfter=30 capacity=225 path=loaded parts=7" % (dest, pid, v, v)

    debit = "[Parsek][INFO][Route] Origin debit: route=14d0 origin=Station A pid=2710512000 resource=Ore requested=20 debited=20 tankBefore=60 tankAfter=40 path=unloaded parts=7"

    def dock(cycle):
        return "[Parsek][INFO][StationApproach] dock reached: member=#2 \"LSD5 Tug\" cycle=%d mode=LiveApproach origin=window-end dockUT=%s positionUT=1 ghostToStation=1.23m recorded=1.20m delta=0.03m maxSeamJump=2.34m maxFinalStepExcess=0.1m " % (cycle, f2(n["DockBUT"]))

    def index(pred, start=0):
        return next(i for i in range(start, len(lines)) if pred(lines[i]))

    act = index(lambda x: "TryActivate: route=" in x)
    load = index(lambda x: x.startswith("---- loaded"))
    first = index(lambda x: "cycle=cycle-0 cMin=0 partial" in x)
    back = index(lambda x: "cycle=cycle-0 cMin=0 last dock reached" in x)
    second = index(lambda x: "cycle=cycle-1 cMin=1 partial" in x)
    log = [
        "[Parsek][INFO][TestCommands] sealslot complete mode=tree tree=%s slots=3" % ("ab" * 16), mark("lsd14-create"),
        "[Parsek][INFO][TestCommands] routecommand complete action=create tree=%s route=14d0 name='%s' status=Paused stops=2" % ("ab" * 16, NAME)]
    log += lines[:act] + [
        "[Parsek][INFO][TestCommands] routecommand complete action=activate route=14d0 name='%s' match=exact statusBefore=Paused status=Active" % NAME,
        mark("lsd14-active")] + lines[act:first] + [
        dock(0), debit, delivery("Station B", 2710513000, 15), lines[first], mark("lsd14-docked")]
    log += read("d", (40, 30))
    log += [mark("lsd14-save"), "[Parsek][INFO][TestCommands] loadgame player-load: firing onGameStatePostLoad save=x name=lsd14-docked scene=FLIGHT",
            "[Parsek][INFO][TestCommands] loadgame focus pid=2710513000 idx=2 name='Station B' "]
    log += [x for x in lines[load + 1:back] if "Route ladder base: " not in x] + [
        mark("lsd14-loaded"),
        "[Parsek][INFO][GhostCensus] name idx=6 rec=%s recId=%s debris=F vessel=LSD5 Tug" % (leg, "x"),
        "[Parsek][INFO][GhostCensus] ut=1.0 warp=1 why=change expected=1 drawn=1 hidden=0 skipped=0 pending=0 missing=0 extra=0 rows=6:%s:drawn:14/14/14" % leg,
        mark("lsd14-left"), delivery("Station A", 2710512000, 5), lines[back], mark("lsd14-back")]
    log += read("b", (45, 30))
    log += lines[back + 1:second] + [dock(1), debit.replace("60", "45"), delivery("Station B", 2710513000, 15), lines[second], mark("lsd14-ran")]
    log += read("r", (25, 45))
    log.append("[Parsek][INFO][TestCommands] listhandles route index=0 id=14d0 name='%s' status=Active completed=1 skipped=0 dormant=false" % NAME)
    return "\n".join(log)


def fill(template, n):
    laps = int(n["RecordedLaps"])
    leg = n["ReturnLegId"][:8] if n["ReturnLegId"] else "[0-9a-f]{8}"
    out_leg = n["OutLegId"] or "[0-9a-f]{32}"
    dock_wait = n["DockedToUT"] - n["DockBAtUT"]
    save = min(n["DockBAtUT"] + 3.0, n["DockBAtUT"] + 0.3 * dock_wait)
    # Four recorded whole laps instead of five leave one lap docked: warp through it.
    leave = '  { cmd = "WarpToUT",            args = { ut = "%.0f", maxRate = "50" },                 expect = "OK", budget = 240 },\n' % (n["DockedToUT"] - 5)
    values = {
        "STEP_LEAVE": leave if dock_wait > 60 else "",
        # Steps: plain numbers.
        "UT_DOCKNEAR": "%.0f" % (n["DockBAtUT"] - 5), "UT_SAVE": "%.0f" % save,
        "UT_LEFT": "%.0f" % (n["DockedToUT"] + 30),
        "UT_BACKNEAR": "%.0f" % (n["ReturnDockAtUT"] - 5), "UT_BACK": "%.0f" % (n["ReturnDockAtUT"] + 4),
        "UT_NEXTNEAR": "%.0f" % (n["NextDockBAtUT"] - 5), "UT_RAN": "%.0f" % (n["NextDockBAtUT"] + 4),
        # Comments.
        "C_UNDOCKA": f2(n["UndockAUT"]), "C_DOCKB": f2(n["DockBUT"]), "C_UNDOCKB": f2(n["UndockBUT"]),
        "C_RETURN": f2(n["ReturnDockUT"]), "C_LAP": f2(n["StayLapS"]), "C_TA": f2(n["PeriodA"]), "C_TB": f2(n["PeriodB"]),
        "C_LAPS": str(laps), "C_LAUNCH": f2(n["LaunchUT"]), "C_DOCKBAT": f2(n["DockBAtUT"]), "C_DOCKEDTO": f2(n["DockedToUT"]),
        "C_WAIT": "%.1f" % dock_wait, "C_RETURNAT": f2(n["ReturnDockAtUT"]), "C_RUN": f2(n["RunS"]), "C_SPAN": f2(n["SpanS"]),
        "C_NEXT": f2(n["NextLaunchUT"]), "C_NEXTDOCK": f2(n["NextDockBAtUT"]), "C_WARP": "%.0f" % (n["NextDockBAtUT"] - ACTIVATE),
        "C_WARPWALL": "%.0f" % ((n["NextDockBAtUT"] - ACTIVATE) / 50),
        # Patterns.
        "R_DOCKB": re.escape("%.3f" % n["DockBUT"])[:-1] + "[0-9]*", "R_DOCKB2": re.escape(f2(n["DockBUT"])),
        "R_RETURN": re.escape("%.3f" % n["ReturnDockUT"])[:-1] + "[0-9]*",
        "R_TA": near(n["PeriodA"], 0.3), "R_TB": near(n["PeriodB"], 0.3),
        "R_STAY": last_digits(n["Stay"]), "R_WAITS": last_digits(n["FirstWaits"]), "R_NEXTWAITS": last_digits(n["NextWaitsLine"]),
        "R_LAUNCH": near(n["LaunchUT"], 2), "R_NEXT": near(n["NextLaunchUT"], 3),
        "R_DOCKBAT": near(n["DockBAtUT"], 2), "R_RETURNAT": near(n["ReturnDockAtUT"], 2), "R_NEXTDOCK": near(n["NextDockBAtUT"], 3),
        "R_LEG": leg, "R_OUTLEG": out_leg,
        "R_ORE20": ore(20), "R_ORE15": ore(15), "R_ORE5": ore(5),
    }

    def put(m):
        value = values[m.group(2)]
        return value.replace("\\", "\\\\") if m.group(2).startswith("R_") else value
    return re.sub(r"(@)([A-Z][A-Z0-9_]*)@", put, template)


def main():
    source, target = sys.argv[1], sys.argv[2]
    n, lines = predicted() if source == "--predicted" else from_dump(source)
    if not lines:
        lines = synthetic_lines(n)
    text = fill(open(__file__.rsplit("/", 1)[0] + "/lane.toml.in", encoding="ascii").read(), n)
    spec = tomllib.loads(text)
    assert not re.search(r"@[A-Z]", text)
    text.encode("ascii")
    log = run_log(n, lines)
    bad = 0
    contracts = spec["expectations"]["logContracts"]
    for pattern in contracts["required"]:
        if not re.search(pattern, log):
            bad += 1
            print("MISSING  " + pattern)
    for pattern in contracts["forbidden"]:
        hit = re.search(pattern, log)
        if hit:
            bad += 1
            print("FORBIDDEN HIT  " + pattern + "\n   " + hit.group(0)[-300:])
    open(target, "w", encoding="ascii").write(text)
    print("%d required, %d forbidden, %d bad -> %s" % (len(contracts["required"]), len(contracts["forbidden"]), bad, target))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
