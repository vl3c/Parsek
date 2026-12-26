"""The patterns of the paired lanes RACE-30, RACE-31 and RACE-32 against lines in the game's own
formats, before the lanes fly and whenever a pattern changes.

Every required pattern reads its half's sample and is red once the line it is about is
wrong; every forbidden one is silent there and reads the line it is meant for. The samples:

- RACE-32: what the game's own exchange, import and board wrote on 2026-12-26 when the lane's steps
  were played over two folders with ``foldersync`` between them (no KSP; the flights were short
  hops made by hand), thinned out to the lines a pattern reads or stands between;
- RACE-31: the lines of the same formatters with the dates RCA-1 and RCB-1 flew;
- RACE-30: the seam's own formats (``TestCommandUiSetup.FormatLine``,
  ``TestCommandRivalsReadback``, ``TestCommandPartAction.FormatAppliedLine``).

    cd harness && python -m unittest discover -s lib -p test_race_pair_lanes.py -q
"""

import os
import re
import sys
import tomllib
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
if HERE not in sys.path:
    sys.path.insert(0, HERE)

import hlib  # noqa: E402

ANA, BOB = "p_9d4d5a2ff8cb42d798071719990ce247", "p_c939a6160c384e68971ba625de433bab"
GAME = "race_caf5cf79c96743e6a1a70c7f326277e4"
SEAT_A, SEAT_B = "p_" + "1" * 32, "p_" + "2" * 32

PLAYED_32A = """
[Race] Create: raceId={GAME} playerId={ANA} save=fresh-career-a slot=0 testGame=true mods=none
[RaceSync] own mirror: standings=0 latest=0 chain=ok gaps=0 ignored=0 refused=0
[RaceSync] exported seq=1 flights=0 trees=0 bytes=329 digest=57e6 stamp=2026-12-26T20:06:14Z
[RaceSync] copied out seq=1 files=0 of=0
[RaceSync] shared folder: state=UpToDate left=0
[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:14Z ownSeq=1 ownFlights=0 rivals=0
[RaceSync] shared folder: state=UpToDate left=0
[RaceSync] rival's standing applied: player={BOB} seq=1 flights=0 stamp=2026-12-26T20:06:16Z
[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:17Z ownSeq=1 ownFlights=0 rivals=1 rival1={BOB},1,0,0/0
[TestCommands] listhandles kind=board count=0 truncated=false ladder=standard-1 testGame=true players=2 held=0
[TestCommands] MISSIONMARK label=race32-in ut=12.5
[TestCommands] MISSIONMARK label=race32-a1-pad ut=12.5
[TestCommands] MISSIONMARK label=race32-a1-orbit ut=12.5
[RaceSync] exported seq=2 flights=1 trees=1 bytes=1531 digest=57e6 stamp=2026-12-26T20:06:18Z
[RaceSync] copied out seq=2 files=3 of=3
[RaceSync] shared folder: state=UpToDate left=0
[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:19Z ownSeq=2 ownFlights=1 rivals=1 rival1={BOB},1,0,0/0
[TestCommands] MISSIONMARK label=race32-a1-out ut=12.5
[RaceSync] shared folder: state=UpToDate left=0
[RaceSync] rival's standing applied: player={BOB} seq=2 flights=1 stamp=2026-12-26T20:06:22Z
[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:25Z ownSeq=2 ownFlights=1 rivals=1 rival1={BOB},2,1,3/3
[TestCommands] listhandles kind=board count=2 truncated=false ladder=standard-1 testGame=true players=2 held=0
[TestCommands] listhandles board row index=1 id=Kerbin/Orbit holders=none names='' ut=none points=0.00 marks='{ANA}@41.25:tool:CheatTeleport {BOB}@41.25:tool:CheatTeleport'
[TestCommands] MISSIONMARK label=race32-b1-here ut=12.5
[TestCommands] MISSIONMARK label=race32-a2-pad ut=12.5
[TestCommands] MISSIONMARK label=race32-a2-orbit ut=12.5
[RaceSync] exported seq=3 flights=2 trees=2 bytes=2231 digest=57e6 stamp=2026-12-26T20:06:26Z
[RaceSync] copied out seq=3 files=3 of=6
[RaceSync] shared folder: state=UpToDate left=0
[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:27Z ownSeq=3 ownFlights=2 rivals=1 rival1={BOB},2,1,3/3
[TestCommands] MISSIONMARK label=race32-a2-out ut=12.5
[RaceSync] shared folder: state=UpToDate left=0
[RaceSync] rival's standing applied: player={BOB} seq=3 flights=2 stamp=2026-12-26T20:06:30Z
[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:33Z ownSeq=3 ownFlights=2 rivals=1 rival1={BOB},3,2,6/6
[TestCommands] listhandles kind=board count=2 truncated=false ladder=standard-1 testGame=true players=2 held=0
[TestCommands] listhandles board row index=1 id=Kerbin/Orbit holders=none names='' ut=none points=0.00 marks='{ANA}@41.25:tool:CheatTeleport {BOB}@41.25:tool:CheatTeleport'
[TestCommands] MISSIONMARK label=race32-b2-here ut=12.5
[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:33Z ownSeq=3 ownFlights=2 rivals=1 rival1={BOB},3,2,6/6
[TestCommands] listhandles kind=board count=2 truncated=false ladder=standard-1 testGame=true players=2 held=0
[TestCommands] listhandles board row index=1 id=Kerbin/Orbit holders=none names='' ut=none points=0.00 marks='{ANA}@41.25:tool:CheatTeleport {BOB}@41.25:tool:CheatTeleport'
[TestCommands] MISSIONMARK label=race32-end ut=12.5
"""

PLAYED_32B = """
[Race] Join: raceId={GAME} playerId={BOB} save=fresh-career-b slot=1 look=1 mode=CAREER
[RaceSync] own mirror: standings=0 latest=0 chain=ok gaps=0 ignored=0 refused=0
[RaceSync] rival's standing applied: player={ANA} seq=1 flights=0 stamp=2026-12-26T20:06:14Z
[RaceSync] exported seq=1 flights=0 trees=0 bytes=492 digest=57e6 stamp=2026-12-26T20:06:16Z
[RaceSync] copied out seq=1 files=0 of=0
[RaceSync] shared folder: state=UpToDate left=0
[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:16Z ownSeq=1 ownFlights=0 rivals=1 rival1={ANA},1,0,0/0
[TestCommands] MISSIONMARK label=race32-in ut=12.5
[RaceSync] shared folder: state=UpToDate left=0
[RaceSync] rival's standing is still arriving: player={ANA} seq=2 reason=file-not-there:tree_00000000000000000000000000000001.6b613749b704d2a7.cfg
[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:21Z ownSeq=1 ownFlights=0 rivals=1 rival1={ANA},1,0,0/0
[TestCommands] listhandles kind=board count=0 truncated=false ladder=standard-1 testGame=true players=2 held=0
[TestCommands] MISSIONMARK label=race32-names ut=12.5
[RaceSync] rival's standing applied: player={ANA} seq=2 flights=1 stamp=2026-12-26T20:06:18Z
![RaceSync] rival's file is wrong: player={ANA} file=tree_00000000000000000000000000000001.6b613749b704d2a7.cfg reason=other-bytes
[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:21Z ownSeq=1 ownFlights=0 rivals=1 rival1={ANA},2,1,0/3
[TestCommands] MISSIONMARK label=race32-half ut=12.5
[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:21Z ownSeq=1 ownFlights=0 rivals=1 rival1={ANA},2,1,3/3
[TestCommands] listhandles kind=board count=2 truncated=false ladder=standard-1 testGame=true players=2 held=0
[TestCommands] listhandles board row index=1 id=Kerbin/Orbit holders=none names='' ut=none points=0.00 marks='{ANA}@41.25:tool:CheatTeleport'
[TestCommands] MISSIONMARK label=race32-whole ut=12.5
[TestCommands] MISSIONMARK label=race32-b1-pad ut=12.5
[TestCommands] MISSIONMARK label=race32-b1-orbit ut=12.5
[RaceSync] exported seq=2 flights=1 trees=1 bytes=1531 digest=57e6 stamp=2026-12-26T20:06:22Z
[RaceSync] copied out seq=2 files=3 of=3
[RaceSync] shared folder: state=UpToDate left=0
[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:23Z ownSeq=2 ownFlights=1 rivals=1 rival1={ANA},2,1,3/3
[TestCommands] MISSIONMARK label=race32-b1-out ut=12.5
[TestCommands] exittomainmenu driving scene-exit dest=MAINMENU from=SPACECENTER persisted=true x
[RaceSync] shared folder: state=UpToDate left=0
[RaceSync] rival's standing applied: player={ANA} seq=3 flights=2 stamp=2026-12-26T20:06:26Z
[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:29Z ownSeq=2 ownFlights=1 rivals=1 rival1={ANA},3,2,6/6
[TestCommands] listhandles kind=board count=2 truncated=false ladder=standard-1 testGame=true players=2 held=0
[TestCommands] listhandles board row index=1 id=Kerbin/Orbit holders=none names='' ut=none points=0.00 marks='{ANA}@41.25:tool:CheatTeleport {BOB}@41.25:tool:CheatTeleport'
[TestCommands] MISSIONMARK label=race32-a2-here ut=12.5
[TestCommands] MISSIONMARK label=race32-b2-pad ut=12.5
[TestCommands] MISSIONMARK label=race32-b2-orbit ut=12.5
[RaceSync] exported seq=3 flights=2 trees=2 bytes=2231 digest=57e6 stamp=2026-12-26T20:06:30Z
[RaceSync] copied out seq=3 files=3 of=6
[RaceSync] shared folder: state=UpToDate left=0
[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:32Z ownSeq=3 ownFlights=2 rivals=1 rival1={ANA},3,2,6/6
[TestCommands] MISSIONMARK label=race32-b2-out ut=12.5
[RaceSync] shared folder: state=UpToDate left=0
[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:34Z ownSeq=3 ownFlights=2 rivals=1 rival1={ANA},3,2,6/6
[TestCommands] listhandles kind=board count=2 truncated=false ladder=standard-1 testGame=true players=2 held=0
[TestCommands] listhandles board row index=1 id=Kerbin/Orbit holders=none names='' ut=none points=0.00 marks='{ANA}@41.25:tool:CheatTeleport {BOB}@41.25:tool:CheatTeleport'
[TestCommands] MISSIONMARK label=race32-end ut=12.5
"""


def lines(text, **names):
    """``[Tag] words`` as the log has them; ``!`` in front makes it a warning."""
    for name, value in names.items():
        text = text.replace("{%s}" % name, value)
    out = []
    for line in text.strip().split("\n"):
        level = "WARN" if line.startswith("!") else "INFO"
        out.append("[LOG 20:06:14.000] [Parsek][%s]%s" % (level, line.lstrip("!")))
    return "\n".join(out) + "\n"


def mark(label, ut="12.5"):
    return "[TestCommands] MISSIONMARK label=%s ut=%s" % (label, ut)


def sync(own, own_flights, rival=None, seq=0, flights=0, files="0/0"):
    text = "[TestCommands] racecommand sync: lastSync=2026-12-26T20:06:14Z ownSeq=%d ownFlights=%d rivals=%d" % (
        own, own_flights, 1 if rival else 0)
    return text + (" rival1=%s,%d,%d,%s" % (rival, seq, flights, files) if rival else "")


def shared(seq, flights, files):
    return "\n".join([
        "[RaceSync] exported seq=%d flights=%d trees=1 bytes=1531 digest=57e6 stamp=x" % (seq, flights),
        "[RaceSync] copied out seq=%d files=%d of=%d" % (seq, files, files),
        "[RaceSync] shared folder: state=UpToDate left=0"])


# ---- RACE-31: day 3 begins at 43200 s, day 2 at 21600 s

def firsts(player, name, ut):
    return "\n".join(
        ["[TestCommands] listhandles kind=board count=2 truncated=false ladder=standard-1 testGame=true players=2 held=2"]
        + ["[TestCommands] listhandles board row index=%d id=%s holders=%s names='%s' ut=%s points=1.00 marks=''"
           % (i, first, player, name, ut[i]) for i, first in enumerate(("ReachedSpace", "Kerbin/Orbit"))])


def changed(was, now, ut):
    return "\n".join("[RaceBoard] Holder changed: milestone=%s from=%s to=%s ut=%s" % (first, was, now, ut[i])
                     for i, first in enumerate(("ReachedSpace", "Kerbin/Orbit")))


STOCK_PAYS = ("[GameStateRecorder] Game state: MilestoneAchieved 'ReachedSpace' (awaiting reward enrichment)\n"
              "[GameStateRecorder] Game state: MilestoneAchieved 'Kerbin/Orbit' (awaiting reward enrichment)")
DAY_3, DAY_2 = ("43741.0612", "43819.6501"), ("22141.0612", "22219.6501")

PLAYED_31A = "\n".join([
    "[Race] Gate: race save raceId=%s playerId=%s slot=0 scene=SPACECENTER mark=True active=True reason=race" % (GAME, SEAT_A),
    sync(1, 6, SEAT_B, 1, 6, "0/0"),
    "[TestCommands] listhandles kind=board count=0 truncated=false ladder=standard-1 testGame=true players=2 held=0",
    mark("race31-in"), STOCK_PAYS, shared(2, 7, 3), changed("none", SEAT_A, DAY_3),
    sync(2, 7, SEAT_B, 1, 6, "0/0"), firsts(SEAT_A, "Ana", DAY_3), mark("race31-first"),
    "[RaceSync] rival's standing applied: player=%s seq=2 flights=7 stamp=2026-12-26T20:30:00Z" % SEAT_B,
    "[RaceSync] rival's standing applied: player=%s seq=3 flights=8 stamp=2026-12-26T20:40:00Z" % SEAT_B,
    changed(SEAT_A, SEAT_B, DAY_2),
    "[RaceSync] Message posted: Bob took First to Space: day 2 beats your day 3",
    "[RaceSync] Message posted: Bob took Kerbin Orbit: day 2 beats your day 3",
    mark("race31-waits", "44100.2"), firsts(SEAT_B, "Bob", DAY_2), mark("race31-told", "44175.4")])

PLAYED_31B = "\n".join([
    "[Race] Gate: race save raceId=%s playerId=%s slot=2 scene=SPACECENTER mark=True active=True reason=race" % (GAME, SEAT_B),
    mark("race31-in"), sync(2, 7, SEAT_A, 2, 7, "3/3"), firsts(SEAT_A, "Ana", DAY_3), mark("race31-late", "44401.0"),
    "[Rewind] Rewind-to-Launch initiated to UT 21961 x",
    "[LoadPolicy] Load classified: early=PlainRewind refined=PlainRewind scene=SPACECENTER",
    mark("race31-rewound", "21946.2"), STOCK_PAYS, shared(3, 8, 3), changed(SEAT_A, SEAT_B, DAY_2),
    sync(3, 8, SEAT_A, 2, 7, "3/3"), firsts(SEAT_B, "Bob", DAY_2), mark("race31-mine")])


# ---- RACE-30: the pages, two flights with an engine, and the other's ship over the pad

def page(label, then, now, says=""):
    return ("[TestCommands] uiaction setup ok act=press on=[%s] then=%s page=%s lock=%s stockLock=false live=[Back] greyed=[] "
            "picked=[] offered=[] fields=[Shared folder:(path)] says=[%s] frames=5"
            % (label, then, now, "false" if then == "Game" else "true", says))


def rival_ship(player, alt):
    return "\n".join([
        "[TestCommands] listhandles kind=rivals count=1 truncated=false lane=on ghosts=1",
        "[TestCommands] listhandles rivalGhost index=0 rec=4167aa player=%s body=Kerbin alt=%d verdict=play mesh=true "
        "vessel=false colliders=0 commNet=false iconBody=Kerbin iconAlt=%d" % (player[:8], alt, alt)])


def flew(ut, own, rival, rival_seq, rival_flights, files):
    return "\n".join([
        mark("race30-lights", ut), "[Recorder] Recording started: vessel=\"Jumping Flea\", parts=4, points=0, treeRec=x",
        "[TestCommands] partaction applied button=activate pid=7 part='solidBooster.sm.v2' partId=9 event=Activate newPid=0 "
        "newName='' vessels=1->1 activePid=7 activeName='Jumping Flea' converter='' state='' count=1",
        shared(own, 1, 3), sync(own, 1, rival, rival_seq, rival_flights, files), mark("race30-flew", ut)])


def saw(player, own_flights, seq, ut):
    return "\n".join([
        sync(2, own_flights, player, seq, 1, "3/3"),
        "[TestCommands] launchfromeditor complete scene=FLIGHT vessel=Jumping_Flea pid=7 site=LaunchPad situation=PRELAUNCH elapsed=9.1s",
        "[RivalStore] built rivals=1 flights=1 unplayable=0 ms=1.5 leftovers=0 flags=0",
        rival_ship(player, 412), rival_ship(player, 3127), mark("race30-saw", ut)])


BOARD_30 = "\n".join([
    "[TestCommands] listhandles kind=board count=0 truncated=false ladder=standard-1 testGame=false players=2 held=0",
    "[TestCommands] listhandles board player index=0 id=%s name='Ana' seq=2 points=0.00 held=0" % ANA,
    "[TestCommands] listhandles board player index=1 id=%s name='Bob' seq=2 points=0.00 held=0" % BOB, mark("race30-end")])

PLAYED_30A = "\n".join([
    page("Check", "CreateGame", "CreateGame", "This folder is ready."),
    "[Race] Create: raceId=%s playerId=%s save=fresh-career - Ana slot=0 look=0 mode=CAREER testGame=false mods=none" % (GAME, ANA),
    page("Create", "Game", "Closed"), "[RaceSync] copied out seq=1 files=0 of=0", sync(1, 0),
    flew("600.02", 2, BOB, 1, 0, "0/0"), saw(BOB, 1, 2, "1218.02"), BOARD_30])
PLAYED_30B = "\n".join([
    page("Check", "JoinFolder", "JoinFolder", "This folder is ready.|1 player found."),
    "[Race] Join: raceId=%s playerId=%s save=fresh-career - Bob slot=1 look=1 mode=CAREER" % (GAME, BOB),
    page("Join", "Game", "Closed"), "[RaceSync] not shared: reason=first-import ",
    "[RaceSync] rival's standing applied: player=%s seq=1 flights=0 stamp=x" % ANA,
    "[RaceSync] copied out seq=1 files=0 of=0",
    saw(ANA, 0, 2, "618.02"), flew("1200.02", 2, ANA, 2, 1, "3/3"), BOARD_30])

LANES = {
    "RACE-30a-first-evening": (PLAYED_30A, {}), "RACE-30b-first-evening": (PLAYED_30B, {}),
    "RACE-31a-same-first-retaken": (PLAYED_31A, {}), "RACE-31b-same-first-retaken": (PLAYED_31B, {}),
    "RACE-32a-two-synced-folders": (PLAYED_32A, {"ANA": ANA, "BOB": BOB, "GAME": GAME}),
    "RACE-32b-two-synced-folders": (PLAYED_32B, {"ANA": ANA, "BOB": BOB, "GAME": GAME}),
}

# What a defect would write instead: (what goes wrong, a pattern in the sample, its replacement).
FLIGHT_30 = [
    ("the game is a test game", r"testGame=false", "testGame=true"),
    ("the engine is never lit", r"button=activate", "button=decouple"),
    ("a file of the flight stays behind", r"copied out seq=2 files=3 of=3", "copied out seq=2 files=2 of=3"),
    ("the flight is not shared", r"exported seq=2 flights=1", "exported seq=2 flights=0"),
    ("the other's flight lacks a file", r",3/3", ",2/3"),
    ("the other's flight cannot be played", r"unplayable=0", "unplayable=1"),
    ("the other's ship is not there", r"lane=on ghosts=1", "lane=on ghosts=0"),
    ("the other's ship stands still", r"iconAlt=3127", "iconAlt=412"),
    ("the other's ship is a vessel", r"vessel=false", "vessel=true"),
    ("the other's ship can be hit", r"colliders=0", "colliders=2"),
    ("Bob is not on the board", r"name='Bob'", "name='Cora'"),
]
STATES_32 = [
    ("a flight stays behind", r"exported seq=3 flights=2", "exported seq=3 flights=1"),
    ("a file is not copied out", r"copied out seq=3 files=3", "copied out seq=3 files=0"),
    ("the shared folder is never up to date", r"state=UpToDate", "state=Sending"),
    ("the other's last flight lacks a file", r",3,2,6/6", ",3,2,5/6"),
    ("the board lacks a date", r"(marks='\S+) \S+'", r"\1'"),
    ("a teleport takes the first", r"holders=none", "holders=x"),
]
DEFECTS = {
    "RACE-30a-first-evening": FLIGHT_30 + [("the check is not answered", "This folder is ready", "x")],
    "RACE-30b-first-evening": FLIGHT_30[1:] + [
        ("nobody is found in the folder", "1 player found", "0 players found"),
        ("he shares before he has looked", "not shared: reason=first-import", "x")],
    "RACE-31a-same-first-retaken": [
        ("another seat", r" slot=0 ", " slot=1 "),
        ("space is not hers first", r"milestone=ReachedSpace from=none", "milestone=ReachedSpace from=x"),
        ("the board never names her", r"names='Ana'", "names='Bob'"),
        ("stock does not pay the orbit", r"MilestoneAchieved 'Kerbin/Orbit'", "x"),
        ("her orbit is not hers first", r"milestone=Kerbin/Orbit from=none", "milestone=Kerbin/Orbit from=x"),
        ("the orbit does not go over", r"milestone=Kerbin/Orbit from=p_1", "milestone=Kerbin/Orbit from=x_1"),
        ("space does not go over", r"milestone=ReachedSpace from=p_1", "milestone=ReachedSpace from=x_1"),
        ("nobody tells her of the orbit", r"Message posted: Bob took Kerbin Orbit", "x"),
        ("nobody tells her of space", r"Message posted: Bob took First to Space", "x"),
        ("the board keeps her name", r"names='Bob'", "names='Ana'"),
        ("a file stays behind", r"copied out seq=2 files=3", "copied out seq=2 files=0"),
        ("a first comes back to her", r"\Z",
         "[RaceBoard] Holder changed: milestone=Kerbin/Orbit from=%s to=%s ut=1\n" % (SEAT_B, SEAT_A))],
    "RACE-31b-same-first-retaken": [
        ("another seat", r" slot=2 ", " slot=1 "),
        ("space does not go over", r"milestone=ReachedSpace from=p_1", "milestone=ReachedSpace from=x_1"),
        ("her flight lacks a file", r",7,3/3", ",7,2/3"),
        ("the board does not name her", r"names='Ana'", "names='Bob'"),
        ("the rewind is another load", r"early=PlainRewind", "early=InSessionOther"),
        ("he lands on another day", r"race31-rewound ut=21946", "race31-rewound ut=44401"),
        ("the orbit does not go over", r"milestone=Kerbin/Orbit from=p_1", "milestone=Kerbin/Orbit from=x_1"),
        ("the board does not name him", r"(race31-rewound[\s\S]*)names='Bob'", r"\1names='Ana'"),
        ("the flight is not shared", r"exported seq=3", "exported seq=4")],
    "RACE-32a-two-synced-folders": STATES_32 + [
        ("his seat does not come over", r"rivals=1 rival1=[^,]+,1,0,0/0", "rivals=0"),
        ("the last look has lost a file", r"(b2-here[\s\S]*,3,2,)6/6", r"\g<1>5/6"),
        ("his first flight lacks a file", r",2,1,3/3", ",2,1,2/3"),
        ("she shares again with nothing new", r"(MISSIONMARK label=race32-b2-here[^\n]*\n)",
         r"\1[Parsek][INFO][RaceSync] exported seq=4 flights=2" + "\n")],
    "RACE-32b-two-synced-folders": STATES_32 + [
        ("he does not take her seat in", r"standing applied: [^\n]*seq=1 flights=0", "x"),
        ("a standing without its files is taken", r"rival's standing is still arriving", "x"),
        ("half a file passes for whole", r",2,1,0/3", ",2,1,3/3"),
        ("half a file is not seen", r"rival's file is wrong", "x"),
        ("whole, it is not taken", r"(race32-half[\s\S]*?),2,1,3/3", r"\1,2,1,0/3"),
        ("the main menu is not visited", r"exittomainmenu driving", "x")],
}

# The line each forbidden pattern is for, by a piece of the pattern. A lane may not have them all.
FORBIDDEN_LINES = {
    r"\[ERROR\\\]": "[Parsek][ERROR][RaceSync] x",
    r"undone: ": "[Race] Create undone: reason=x",
    r"testGame=true": "[Race] Create: raceId=x testGame=true mods=none",
    r"setup rejected ": "uiaction setup rejected reason=setup-greyed act=press",
    r"left the game": "[RaceSync] Message posted: 1 shared flight left the game\n",
    r"own mirror": "[RaceSync] own mirror: standings=2 latest=2 chain=ok gaps=1 ignored=0 refused=0",
    r"NewerFormat": "[RaceSync] rival: player=p_1 outcome=Refused seq=2 flights=1",
    r"standing withdrawn\|file is wrong": "[RaceSync] rival's file is wrong: player=p_1 file=x reason=other-bytes",
    r"standing \(\?:withdrawn": "[RaceSync] rival's standing withdrawn: player=p_1 seq=2 file=x reason=changed",
    r"standing withdrawn: ": "[RaceSync] rival's standing withdrawn: player=p_1 seq=2 file=x reason=changed",
    r"receipt disagrees": "[RaceSync] receipt disagrees: player=p_1 seq=2",
    r"not copied out": "[RaceSync] not copied out: file=x reason=io:IOException",
    r"put back into": "[RaceSync] put back into the shared folder: files=1 first=x",
    r"lane=\(\?:no-race": "listhandles kind=rivals count=0 truncated=false lane=stopped ghosts=0",
    r"vessel=true": "listhandles rivalGhost index=0 rec=x vessel=false colliders=1 commNet=false",
    r"GUARDED": "GUARDED DRAWDOWN clamped",
    r"invokerewindtolaunch refused": "invokerewindtolaunch refused reason=x",
    r"milestone=ReachedSpace from=p_1": changed(SEAT_A, SEAT_B, DAY_2) + "\n" + changed(SEAT_A, SEAT_B, DAY_2),
    r"milestone=Kerbin/Orbit from=p_1": changed(SEAT_A, SEAT_B, DAY_2) + "\n" + changed(SEAT_A, SEAT_B, DAY_2),
    r"from=p_2\{32\} to=p_1": changed(SEAT_B, SEAT_A, DAY_3),
    r"Sync now requested": "[RaceSync] Sync now requested",
    r"b2-here ut=\[\\s\\S\]\*": mark("race32-b2-here") + "\n[RaceSync] exported seq=4 flights=2",
}


def spec_of(lane):
    with open(os.path.join(HARNESS_ROOT, "scenarios", lane + ".toml"), "rb") as fh:
        return tomllib.load(fh)


class RacePairLaneTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.specs = {lane: spec_of(lane) for lane in LANES}
        cls.logs = {lane: lines(text, **names) for lane, (text, names) in LANES.items()}

    def patterns(self, lane, key):
        return self.specs[lane]["expectations"]["logContracts"][key]

    def reds(self, lane, text):
        return ([p for p in self.patterns(lane, "required") if not re.search(p, text)]
                + [p for p in self.patterns(lane, "forbidden") if re.search(p, text)])

    def test_every_pattern_reads_its_sample(self):
        for lane, text in self.logs.items():
            with self.subTest(lane=lane):
                self.assertEqual([], self.reds(lane, text))

    def test_every_defect_turns_its_half_red(self):
        for lane, defects in DEFECTS.items():
            for what, was, now in defects:
                with self.subTest(lane=lane, defect=what):
                    text = re.sub(was, now, self.logs[lane])
                    self.assertNotEqual(self.logs[lane], text, "nothing to change")
                    self.assertNotEqual([], self.reds(lane, text))

    def test_every_required_pattern_can_go_red(self):
        for lane, defects in DEFECTS.items():
            for pattern in self.patterns(lane, "required"):
                with self.subTest(lane=lane, pattern=pattern[:120]):
                    self.assertTrue(any(not re.search(pattern, re.sub(was, now, self.logs[lane]))
                                        for _what, was, now in defects), "no defect of the list reds it")

    def test_every_forbidden_pattern_reads_the_line_it_is_for(self):
        for lane in LANES:
            for pattern in self.patterns(lane, "forbidden"):
                with self.subTest(lane=lane, pattern=pattern[:120]):
                    bad = [line for piece, line in FORBIDDEN_LINES.items() if re.search(piece, pattern)]
                    self.assertTrue(bad, "no line is named for it")
                    self.assertTrue(any(re.search(pattern, self.logs[lane] + line + "\n") for line in bad))

    def test_both_halves_play_the_labels_their_patterns_name(self):
        for lane, spec in self.specs.items():
            labels = {s["args"]["label"] for s in spec["driver"]["steps"] if s.get("cmd") == "MissionMark"}
            named = set(re.findall(r"label=(race3[0-9a-z-]*[0-9a-z])", " ".join(
                self.patterns(lane, "required") + self.patterns(lane, "forbidden"))))
            with self.subTest(lane=lane):
                self.assertLessEqual(named, labels)

    def test_nobody_looks_before_the_partner_has_written(self):
        # A folderSync `wait` or a `pull` after the boot stands behind a barrier.
        for lane, spec in self.specs.items():
            met = False
            for step in spec["driver"]["steps"]:
                kind = hlib.harness_step_kind(step)
                met = met or kind == hlib.BARRIER_STEP
                if kind == hlib.FOLDER_SYNC_STEP and step["args"]["op"] != "start":
                    self.assertTrue(met, lane)


if __name__ == "__main__":
    unittest.main()
