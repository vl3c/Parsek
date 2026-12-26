"""The race overlay of a staged save: `[fixture.raceOverlay]` (multiplayer plan, T-48).

    [fixture.raceOverlay]
    from = "fixtures/race-overlay/<name>"
    slot = 0                                  # the seat, 0 to 3
    player = { id = "p_<32 hex digits>", name = "Cora", look = 2 }    # optional, see below

A committed campaign fixture carries no race, and a copy of it per race would be
megabytes that drift apart. The overlay turns the STAGED copy into one player's race
save instead: run.py splices the overlay's race scenario node into `persistent.sfs`
and copies its race files to `Parsek/Race/`. One overlay folder holds one race:

    fixtures/race-overlay/<name>/slot<N>/race-scenario.cfg   the SCENARIO node
    fixtures/race-overlay/<name>/slot<N>/Race/...            the files of Parsek/Race/

A PLAYER WITH NO FOLDER. A race has four seats and an overlay may hold two of them. With
`player` the seat is made from the overlay's first one: the same race, another player, seat
and look (`seat_of_player`); it is refused for a seat that has a folder. run.py also puts the
player's own `player.cfg` into the shared folder, as the join in the game does.

THE BOUNDARY. Only the race node is added and only `Parsek/Race/` is written. Every
other line of the save stays as it was (pinned by a test that removes the node again),
the committed fixture and the overlay are never written, and a template that already
is a race save is refused rather than merged.

THE SHARED FOLDER. No committed file holds a machine path: `Parsek/Race/local.cfg`
carries `sharedFolderPath = ${raceShared}`, in an overlay and in a harvested race
fixture alike, and staging writes the lane's folder there.

FAIL CLOSED. Every fault raises RaceOverlayError and run.py turns it into a pre-boot
INVALID(staging): a lane that silently flew without its race would prove nothing.

Pure: text in, text out, stdlib only. Line endings are kept. ASCII only.
"""

from __future__ import annotations

import os as _os
import re as _re
import sys as _sys
from typing import Any, Dict, List, Optional, Tuple

_TOOLS_DIR = _os.path.join(_os.path.dirname(_os.path.dirname(_os.path.abspath(__file__))), "tools")
if _TOOLS_DIR not in _sys.path:
    _sys.path.append(_TOOLS_DIR)  # appended, never first: savepatch.py says why

from build_career_pad_craft import child_nodes, find_node, get_value  # noqa: E402

RACE_OVERLAY_TABLE = "raceOverlay"
RACE_OVERLAY_KEYS: Tuple[str, ...] = ("from", "slot", "player")
RACE_OVERLAY_PLAYER_KEYS: Tuple[str, ...] = ("id", "name", "look")
RACE_OVERLAY_PREFIX = "fixtures/race-overlay/"
RACE_OVERLAY_MAX_SLOT = 3
RACE_OVERLAY_NODE_FILE = "race-scenario.cfg"
RACE_OVERLAY_FILES_DIR = "Race"
RACE_SCENARIO_NAME = "ParsekRaceScenario"
# Relative to the save folder.
RACE_SAVE_DIR = ("Parsek", "Race")
RACE_FILE = "race.cfg"
RACE_LOCAL_FILE = "local.cfg"
RACE_OWN_PLAYER_FILE = "own/player.cfg"
RACE_SHARED_TOKEN = "${raceShared}"
# `raceLinkFormat` is read before anything else, so nothing more has to be there
# (Race19LaneLogTests reads this node with the Continue page's own code).
NEWER_RACE_NODE: Tuple[str, ...] = (
    "SCENARIO", "{", "\tname = " + RACE_SCENARIO_NAME, "\tscene = 7, 5, 8, 6",
    "\traceLinkFormat = 99", "}")
# Seven decimals and a Z, 2026-06-12T22:09:56.1981610Z; group 2 is the last digit.
_TIMESTAMP_RE = _re.compile(r"(?m)^([ \t]*persistentTimestamp[ \t]*=[ \t]*[0-9T:.-]*)([0-9])(?=Z?[ \t]*\r?$)")
_NAME_RE = _re.compile(r"^[A-Za-z0-9][A-Za-z0-9_-]*$")
_PLAYER_ID_RE = _re.compile(r"^p_[0-9a-f]{32}$")
_END_RE = _re.compile(r"(?m)^[ \t]*endRealTime[ \t]*=[ \t]*([^\r\n]*?)[ \t]*\r?\n")


class RaceOverlayError(Exception):
    """A declared overlay the bytes on disk do not satisfy."""


def is_race_overlay_path(value: Any) -> bool:
    """True for `fixtures/race-overlay/<name>` with one plain folder name."""
    return (isinstance(value, str) and value.startswith(RACE_OVERLAY_PREFIX)
            and bool(_NAME_RE.fullmatch(value[len(RACE_OVERLAY_PREFIX):])))


def validate_race_overlay(fixture: Any, race_declared: bool) -> List[str]:
    """Errors for `[fixture.raceOverlay]`; none when the table is absent. Whether the
    folder exists is staging's own refusal."""
    if not isinstance(fixture, dict) or RACE_OVERLAY_TABLE not in fixture:
        return []
    where = "fixture.%s" % RACE_OVERLAY_TABLE
    table = fixture.get(RACE_OVERLAY_TABLE)
    if not isinstance(table, dict):
        return ["%s: must be a table, got %s" % (where, type(table).__name__)]
    errors = ["%s.%s: unknown key (accepted: %s)" % (where, key, ", ".join(RACE_OVERLAY_KEYS))
              for key in sorted(str(k) for k in table if k not in RACE_OVERLAY_KEYS)]
    if not is_race_overlay_path(table.get("from")):
        errors.append("%s.from: %r must be %s<name> (a plain folder name of letters, digits, "
                      "dash, underscore)" % (where, table.get("from"), RACE_OVERLAY_PREFIX))
    slot = table.get("slot")
    if isinstance(slot, bool) or not isinstance(slot, int) or not 0 <= slot <= RACE_OVERLAY_MAX_SLOT:
        errors.append("%s.slot: %r must be a whole number from 0 to %d"
                      % (where, slot, RACE_OVERLAY_MAX_SLOT))
    player = table.get("player")
    if "player" in table and not (
            isinstance(player, dict) and set(player) == set(RACE_OVERLAY_PLAYER_KEYS)
            and isinstance(player["id"], str) and _PLAYER_ID_RE.fullmatch(player["id"])
            and isinstance(player["name"], str) and _NAME_RE.fullmatch(player["name"])
            and type(player["look"]) is int and 0 <= player["look"] <= RACE_OVERLAY_MAX_SLOT):
        errors.append("%s.player: %r must be { id = \"p_<32 hex digits>\", name = \"<letters and "
                      "digits>\", look = <0 to %d> }" % (where, player, RACE_OVERLAY_MAX_SLOT))
    if not race_declared:
        errors.append("%s: needs a [fixture.race] block, which stages the shared folder the "
                      "race save points at" % where)
    return errors


def declared_race_overlay(fixture: Any) -> Optional[Tuple[str, int]]:
    """(folder name, slot) of the declared overlay, or None. Called after validation."""
    table = fixture.get(RACE_OVERLAY_TABLE) if isinstance(fixture, dict) else None
    if not isinstance(table, dict):
        return None
    return table["from"][len(RACE_OVERLAY_PREFIX):], table["slot"]


def declared_race_player(fixture: Any) -> Optional[Dict[str, Any]]:
    """The `player` of the declared overlay, or None. Called after validation."""
    table = fixture.get(RACE_OVERLAY_TABLE) if isinstance(fixture, dict) else None
    return table.get("player") if isinstance(table, dict) else None


def _with_values(where: str, text: str, values: Dict[str, Any]) -> str:
    for key, value in values.items():
        text, found = _re.subn(r"(?m)^([ \t]*%s[ \t]*=[ \t]*)[^\r\n]*" % key,
                               lambda m: m.group(1) + str(value), text)
        if found != 1:
            raise RaceOverlayError("%s has %s %d times, expected once" % (where, key, found))
    return text


def seat_of_player(node_text: str, files: Dict[str, bytes], player: Dict[str, Any],
                   slot: int) -> Tuple[str, Dict[str, bytes]]:
    """The race node's text and the race files of `player` at `slot`, made from those of the
    overlay's first seat."""
    who = {"playerId": player["id"], "siteSlot": slot}
    look = {"displayName": player["name"], "look": player["look"]}
    out = dict(files)
    for name, values in ((RACE_LOCAL_FILE, look), (RACE_OWN_PLAYER_FILE, {**who, **look})):
        if name not in files:
            raise RaceOverlayError("the overlay's first seat has no %s" % name)
        out[name] = _with_values(name, files[name].decode("utf-8"), values).encode("utf-8")
    return _with_values(RACE_OVERLAY_NODE_FILE, node_text, who), out


def end_date(race_text: str) -> Optional[str]:
    """What a `race.cfg` says the race's end is, None without one."""
    found = _END_RE.search(race_text)
    return found.group(1) if found else None


def with_end_date(race_text: str, end: str) -> str:
    """`race.cfg` with this end, where the game writes it (RaceManifestCodec.WriteRace)."""
    text, found = _re.subn(r"(?m)^([ \t]*alternateSites[ \t]*=[^\r\n]*(\r?\n))",
                           lambda m: m.group(1) + "endRealTime = " + end + m.group(2),
                           _END_RE.sub("", race_text))
    if found != 1:
        raise RaceOverlayError("%s has alternateSites %d times, expected once" % (RACE_FILE, found))
    return text


def _split(text: str) -> List[str]:
    return text.replace("\r\n", "\n").split("\n")


def _race_nodes(lines: List[str], game: Tuple[int, int]) -> List[Tuple[int, int]]:
    return [n for n in child_nodes(lines, game, "SCENARIO")
            if get_value(lines, n, "name") == RACE_SCENARIO_NAME]


def read_race_node(text: str, slot: int) -> List[str]:
    """The lines of the overlay's one SCENARIO node, without outer indent. Refuses
    anything else in the file and a mark of another seat."""
    lines = _split(text.lstrip("\ufeff"))
    node = find_node(lines, "SCENARIO")
    if node is None:
        raise RaceOverlayError("%s holds no SCENARIO node" % RACE_OVERLAY_NODE_FILE)
    if any(line.strip() for line in lines[:node[0]] + lines[node[1]:]):
        raise RaceOverlayError("%s holds more than its one SCENARIO node" % RACE_OVERLAY_NODE_FILE)
    name = get_value(lines, node, "name")
    if name != RACE_SCENARIO_NAME:
        raise RaceOverlayError("%s: the node is named %r, expected %r"
                               % (RACE_OVERLAY_NODE_FILE, name, RACE_SCENARIO_NAME))
    seat = get_value(lines, node, "siteSlot")
    if seat != str(slot):
        raise RaceOverlayError("%s: siteSlot is %r, the overlay folder is slot%d"
                               % (RACE_OVERLAY_NODE_FILE, seat, slot))
    head = lines[node[0]]
    indent = head[:len(head) - len(head.lstrip())]
    return [line[len(indent):] if line.startswith(indent) else line.lstrip()
            for line in lines[node[0]:node[1]]]


def splice_race_node(save_text: str, node_lines: List[str]) -> str:
    """The save with the race node added after its last scenario (before FLIGHTSTATE in a
    save that has none). Every other line is kept."""
    newline = "\r\n" if "\r\n" in save_text else "\n"
    lines = _split(save_text)
    game = find_node(lines, "GAME")
    if game is None:
        raise RaceOverlayError("persistent.sfs holds no GAME node")
    if _race_nodes(lines, game):
        raise RaceOverlayError("persistent.sfs already is a race save (it holds a %s node)"
                               % RACE_SCENARIO_NAME)
    scenarios = child_nodes(lines, game, "SCENARIO")
    flight = child_nodes(lines, game, "FLIGHTSTATE")
    if scenarios:
        at = scenarios[-1][1]
    elif flight:
        at = flight[0][0]
    else:
        raise RaceOverlayError("persistent.sfs holds neither a SCENARIO nor a FLIGHTSTATE node")
    lines[at:at] = ["\t" + line for line in node_lines]
    return newline.join(lines)


def with_other_timestamp(save_text: str) -> str:
    """The save with the last digit of `persistentTimestamp` changed. KSPCommunityFixes
    loads the last save the game wrote from memory while the file still has that save's
    line, so an edit under a running game needs another one to be read at all."""
    return _TIMESTAMP_RE.sub(lambda m: m.group(1) + str((int(m.group(2)) + 1) % 10), save_text, count=1)


def add_newer_race(save_text: str) -> str:
    """The save, edited under a running game, with a race mark of a format no Parsek has
    yet (NEWER_RACE_NODE)."""
    return with_other_timestamp(splice_race_node(save_text, list(NEWER_RACE_NODE)))


def without_race(save_text: str) -> str:
    """The save, edited under a running game, without its race mark: a single-player save."""
    newline = "\r\n" if "\r\n" in save_text else "\n"
    lines = _split(save_text.lstrip("\ufeff"))
    game = find_node(lines, "GAME")
    nodes = _race_nodes(lines, game) if game is not None else []
    if len(nodes) != 1:
        raise RaceOverlayError("the save holds %d %s nodes, expected one"
                               % (len(nodes), RACE_SCENARIO_NAME))
    start, end = nodes[0]
    return with_other_timestamp(newline.join(lines[:start] + lines[end:]))


def check_handover(save_text: str, slot: int) -> None:
    """A chained stage starts from the save the previous stage wrote, which already is
    the race save: it must be the declared seat's."""
    lines = _split(save_text)
    game = find_node(lines, "GAME")
    nodes = _race_nodes(lines, game) if game is not None else []
    if len(nodes) != 1:
        raise RaceOverlayError("the save handed over holds %d %s nodes, expected one"
                               % (len(nodes), RACE_SCENARIO_NAME))
    seat = get_value(lines, nodes[0], "siteSlot")
    if seat != str(slot):
        raise RaceOverlayError("the save handed over is seat %r, the spec declares %d"
                               % (seat, slot))


def differences(save_text: str, parsek_files: Dict[str, bytes], node_lines: List[str],
                race_files: Dict[str, bytes]) -> List[str]:
    """What the game changed of a staged race save it refused to load; [] for nothing. The
    rest of `persistent.sfs` is not looked at: stock's own Load button writes that file
    before Parsek is asked. `parsek_files` is all of the save's `Parsek/` folder,
    `race_files` what staging put there, both by path under it."""
    lines = _split(save_text.lstrip("\ufeff"))
    game = find_node(lines, "GAME")
    nodes = _race_nodes(lines, game) if game is not None else []
    if [[line.strip() for line in lines[a:b]] for a, b in nodes] != [[line.strip() for line in node_lines]]:
        return ["persistent.sfs: the %s node" % RACE_SCENARIO_NAME]
    return ["Parsek/" + rel for rel in sorted(set(parsek_files) | set(race_files))
            if parsek_files.get(rel) != race_files.get(rel)]


def names_a_folder(local_text: str) -> bool:
    """True when `local.cfg` gives sharedFolderPath any value."""
    return bool(_re.search(r"(?m)^[ \t]*sharedFolderPath[ \t]*=[ \t]*\S", local_text.lstrip("\ufeff")))


def resolve_shared_folder(local_text: str, shared: str) -> Tuple[str, int]:
    """`local.cfg` with the token replaced by the lane's shared folder, and how many
    were replaced. A folder the game's own reader would cut or refuse (a brace, a `//`,
    a line break) is refused here, where the cause can be named."""
    count = local_text.count(RACE_SHARED_TOKEN)
    if count and (not shared or _re.search(r"[{}\r\n]|//", shared)):
        raise RaceOverlayError("the shared folder path %r cannot stand in %s"
                               % (shared, RACE_LOCAL_FILE))
    return local_text.replace(RACE_SHARED_TOKEN, shared), count
