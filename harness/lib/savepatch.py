"""Pure FLIGHTSTATE patching for the per-spec `[[fixture.liveState]]` stage step.

WHAT THIS EXISTS FOR. A supply route REPLAYS a recorded run against the CURRENT
LIVE ENDPOINTS, so what a dispatch lane measures is decided almost entirely by
two numbers that live in FLIGHTSTATE and nowhere else: how much the source holds
at the moment of the crossing, and how much headroom the destination has. Every
interesting edge of the dispatch gate - origin empty, origin partial, cargo
missing, destination full, destination partial, destination empty - is the SAME
committed recording payload against a DIFFERENT live endpoint state.

Before this module the only way to author those lanes was one committed fixture
per variant: a full save tree (persistent.sfs plus ~39 sidecars, megabytes) whose
Parsek payload is byte-identical to its siblings and whose ONLY difference is a
single `amount =` line. That is a maintenance liability rather than a fixture -
every re-harvest has to be repeated N times, and `RECORDED_FIXTURES` grows N
shapes that can drift apart silently. `[[fixture.liveState]]` inverts it: ONE
committed fixture, and each spec declares the live endpoint state IT wants, in
the spec, next to the tokens that depend on it.

`[[fixture.liveState]]` is FLIGHTSTATE-only (per-vessel resources, inventory, or
whole-node REMOVAL); the FLIGHTSTATE boundary below is its safety argument.

WHAT IS AND IS NOT TOUCHED, and the boundary is the whole safety argument:
  * FLIGHTSTATE ONLY, and only the vessels a spec names by `persistentId`.
  * THE PARSEK PAYLOAD IS NEVER TOUCHED. No recording, no route window, no
    branch point, no origin proof, no ledger row. The route windows are this
    module's INPUT (the `restore-dock-endpoint` mode reads them), so editing one
    would make the patch unfalsifiable in exactly the way the builder's own
    start-of-cycle repair refuses to be.
  * The staged copy is patched, never the committed fixture: `run.py` copies the
    template into the automation instance FIRST and patches the copy.

THE PRECEDENT, and why the implementation is SHARED rather than parallel.
`harness/tools/build_rover_relay_c_recorded.py` step 3 already does exactly this
edit once, at BUILD time, to stage `rover-relay-c-recorded` at start-of-cycle: it
restores rover B and rover A to the state THEIR OWN route window recorded at ITS
dock. That code - lifting a `STOREDPART` block out of a window snapshot,
re-indenting it to FLIGHTSTATE depth, splicing it into a `ModuleInventoryPart`'s
`STOREDPARTS` body and rewriting the slot-ascending `inventory` CSV (absent, not
blank, when the container ends up empty) - is fiddly, was got wrong twice during
authoring, and is now the SAME functions on both sides: the builder imports them
from here. A second copy would be a second thing to drift, and the drift would be
invisible (both sides would produce a save that LOADS).

DETERMINISM. Text in, text out, stdlib only, no clock, no filesystem, no
randomness. Line endings are preserved: the file's own separator is detected and
restored, because `rover-relay-c-recorded` is LF (the harvest wrote it that way)
while every builder-authored fixture is CRLF, and a whole-file re-ending would
turn a one-line patch into a multi-megabyte diff.

FAIL CLOSED, ALWAYS. Every fault raises `LiveStatePatchError` naming the vessel,
the resource or the window, and `run.py` turns that into a pre-boot
`INVALID(staging)` with nothing launched. The failure mode this rules out is the
expensive one: a patch that silently did nothing, a lane that then measures the
UNPATCHED fixture, and a green run that proves the opposite of what its header
says. There is no fail-open path here and there must never be one.

ASCII only; no em dashes.
"""

from __future__ import annotations

import os as _os
import re as _re
import sys as _sys
from typing import Any, Dict, List, Optional, Sequence, Tuple

# ONE copy of the ConfigNode-text node helpers. `tools/build_career_pad_craft.py`
# is where every fixture builder already imports them from, and this module is
# the FIRST lib-side consumer, so it imports the same four functions rather than
# growing a second implementation on the other side of the lib/tools line.
# `test_savepatch.py` asserts the imported objects are IDENTICAL to the builder's
# (`is`, not equality), which is a drift guard no comment can provide. The
# helpers are pure and stdlib-only, so the direction of this import creates no
# cycle: `build_career_pad_craft` imports nothing from `lib/`.
#
# APPENDED, not inserted at 0, and the difference matters: `hlib` imports this
# module, so this path edit happens inside every harness process, and putting a
# directory of 30-odd scripts AHEAD of the stdlib would make any future
# `tools/<stdlib-name>.py` shadow the real module everywhere. Appending makes the
# import work without granting `tools/` precedence over anything.
# `test_savepatch.py` also asserts `tools/` shares no module name with `lib/`,
# `harness/` or the stdlib, so the collision cannot arise unnoticed either way.
_LIB_DIR = _os.path.dirname(_os.path.abspath(__file__))
_TOOLS_DIR = _os.path.join(_os.path.dirname(_LIB_DIR), "tools")
if _TOOLS_DIR not in _sys.path:
    _sys.path.append(_TOOLS_DIR)

import build_career_pad_craft as _nodes  # noqa: E402

find_node = _nodes.find_node
child_nodes = _nodes.child_nodes
get_value = _nodes.get_value
set_value = _nodes.set_value


class LiveStatePatchError(Exception):
    """A declared liveState entry cannot be applied to these bytes.

    Always fatal to the run, pre-boot. The message names the vessel / resource /
    window at fault so the harness log says WHICH declaration is wrong rather
    than that staging failed."""


# ---------------------------------------------------------------------------
# The spec grammar.
# ---------------------------------------------------------------------------

# `[[fixture.liveState]]` - an ARRAY of tables, one per vessel, so the ordinary
# author-facing shape reads as a list of endpoints:
#
#     [[fixture.liveState]]
#     pid       = 90564594                 # rover B, the pickup source
#     resources = { LiquidFuel = 0 }       # drain the tank
#     inventory = "clear"                  # and empty both containers
#
# Key names follow the surrounding `[fixture]` block's camelCase (`saveTemplate`,
# `injectedRecordings`), and `pid` is spelled the way every route spec and every
# log token in this family spells a KSP `persistentId`.
LIVE_STATE_KEY = "liveState"

ENTRY_KEYS = ("pid", "resources", "partResources", "addTanks", "inventory", "remove",
              "fill", "situation", "vesselType")

# `partResources` - the PER-PART form of `resources`, for a vessel that carries a
# resource in more than one tank (where `resources` refuses, see `_set_resource`):
#
#     [[fixture.liveState]]
#     pid = 4277041026
#     partResources = [
#       { part = "Rockomax16.BW", resources = { LiquidFuel = 300, Oxidizer = 366 } },
#       { part = "Rockomax8BW",   resources = { LiquidFuel = 0,   Oxidizer = 0 } },
#     ]
#
# `part` is the PART node's `name =` value exactly as the save writes it (the
# runtime dot form), and it must match EXACTLY ONE PART on the vessel: a name two
# PARTs share is the same "which one did you mean" ambiguity the per-vessel form
# refuses, one level down. Inside that part each resource must match exactly one
# RESOURCE node, with the same maxAmount / negative refusals. The distribution is
# therefore the SPEC's, stated per tank, never the applier's. Refused as
# ambiguous: the same part named twice in one entry, and a resource name that
# appears both in the entry's `resources` and in any of its `partResources`
# items. Exclusive with `remove = true`, like the other patch keys. Each write
# adds a `<part>/<Resource> <before>-><after>` item to the note's `resources=[]`
# list, after the per-vessel items, so the harness log names the part that moved.
PART_RESOURCES_KEY = "partResources"
PART_RESOURCES_ITEM_KEYS = ("part", "resources")

# `resources = { Ore = "full" }` / `{ Ore = "empty" }`: the two amounts that mean the same
# thing however many tanks the vessel carries, so they (and only they) write EVERY
# `<Resource>` node of the vessel, "full" to its own maxAmount and "empty" to 0. A number
# still needs exactly one node. The per-vessel form only: a `partResources` item names one
# tank and states its number.
TANKS_FULL = "full"
TANKS_EMPTY = "empty"
TANK_WORDS = (TANKS_FULL, TANKS_EMPTY)

# `addTanks` - gives one PART a RESOURCE node it does not have, for a lane whose vessel
# must hold something its recorded craft has no tank for:
#
#     addTanks = [
#       { part = "probeCoreOcto.v2", resource = "MonoPropellant", amount = 50, maxAmount = 100 },
#     ]
#
# KSP adds a saved resource the part's own config does not name when it loads the part, and
# an unloaded vessel's amounts are read off the node itself, so the new tank works either
# way. `part` matches exactly one PART, as in `partResources`. Refused: a part that already
# has the resource (that is `partResources`), an amount above `maxAmount`, the same part and
# resource twice. The note gains `<part>/<Resource> none-><amount>`.
ADD_TANKS_KEY = "addTanks"
ADD_TANKS_ITEM_KEYS = ("part", "resource", "amount", "maxAmount")

# `remove = true` DELETES the vessel's whole FLIGHTSTATE `VESSEL` node, which is
# the only way to author "the endpoint this route names is no longer in the save"
# without a second harvest. It is exclusive with every patch key (`resources`,
# `partResources`, `inventory`, `fill`: each would patch a node about to be
# deleted). `activeVessel` is an INDEX into the FLIGHTSTATE vessel list in file
# order, so the removal keeps the focus on the SAME craft: removing a LATER
# vessel leaves the index alone, removing an EARLIER one decrements it (the
# note says `activeVessel=<old>-><new>`), and removing the FOCUSED vessel itself
# is REFUSED, since no index names "the craft that is gone".
#
# WHY AN EARLIER REMOVAL IS ALLOWED (2026-09-28, the EVA-9 / EVA-10 ground-science
# cluster lanes). Removing the index-0 asteroid of a recorded fixture is how a lane
# makes its landed craft vessel 0, and vessel 0 is what a Space Center save
# focuses (`activeVessel = 0`, measured in EX-1): a Rewind-to-Launch lands at the
# Space Center, and a SaveGame + LoadGame straight after it then boots FLIGHT on
# that craft instead of on an asteroid a million kilometres away, so the replayed
# ghosts end - and spawn, against the collision checks - inside the physics
# bubble. The earlier refusal protected the focus by refusing; re-pointing
# protects it without refusing, and the note names both indices.
#
# WHAT IT DOES NOT DO, and the distinction matters when reading a lane header: it
# does not by itself produce an `EndpointLost` hold.
# `RouteEndpointResolver.TryResolveEndpoint` walks root-part -> pid -> SURFACE
# PROXIMITY, so on a surface endpoint the removal only opens the proximity step,
# and whether that step misses is a property of what else is parked near the
# recorded coordinates. On `rover-route-recorded` ONE removal does NOT miss: the
# fallback finds `A` 1.03 m from the recorded dock point and (since the
# 2026-09-04 operator ruling) TRANSFERS the route's persisted stop onto it -
# RVR-18.
#
# MORE THAN ONE ENTRY MAY REMOVE, and that is how the miss is authored. RVR-19
# declares TWO `remove = true` entries to delete every surface vessel except the
# route's own TRANSPORT, which the ruling forbids transferring onto, so the
# proximity step finally refuses and the cycle holds `EndpointLost`. Nothing
# special is needed for the second entry: entries apply in file order and each
# re-resolves its own span from the already-shortened text, and the
# `activeVessel` refusal below is re-checked per entry against the index the save
# still carries (removals strictly AFTER it never move it, in any order).
REMOVE_KEY = "remove"

# `situation = "LANDED"` rewrites a PRELAUNCH vessel's `sit` to LANDED, and does
# nothing else. It was made for ONE measured refusal: until 2026-12-24 the `DriveVessel`
# seam verb drove only a LANDED or SPLASHED vessel (it takes PRELAUNCH now,
# `TestCommandDriveVessel.IsOnSurface`), and a rover rolled out onto the
# runway is saved PRELAUNCH (`pad-runway-pair`'s `rover fuel 0`, TSS-1's first flight
# 2026-11-17: `drivevessel rejected reason=drivevessel-not-on-surface ...
# situation=PRELAUNCH`). The one accepted value is "LANDED" and the one accepted
# source is PRELAUNCH with `landed = True` already set (a PRELAUNCH vessel on the
# ground carries it), so the patch cannot move a vessel off the surface or invent a
# landing: any other source situation is a REFUSAL naming the vessel and what it
# carries. Composable with the resource / inventory keys; exclusive with
# `remove = true`. The note gains `situation=PRELAUNCH->LANDED`.
SITUATION_KEY = "situation"
SITUATION_VALUES = ("LANDED",)
SITUATION_SOURCE = "PRELAUNCH"

# `vesselType = "Debris"` rewrites the VESSEL node's own `type` to Debris, and does
# nothing else. It exists for ONE stock gate: EVA construction's `PickupPart`
# (decompiled KSP 1.12.5 `EVAConstructionModeEditor`) picks a part up only off a
# `Debris` or `DroppedPart` vessel, and then calls `Die()` on that WHOLE vessel. A
# multi-part loose vessel is what a player gets by setting a wreck's or a rover's
# type to Debris in stock's own vessel-type dialog (lane EVA-20, todo
# EVA-CONSTRUCTION-PICKUP-MULTIPART-LANE, over `eva-construct-pad`'s 16-part rover).
# The one accepted value is "Debris", and a vessel that already is Debris is a
# REFUSAL (the declaration would patch nothing). The patch touches no part, crew or
# orbit line. Composable with the resource / inventory / situation keys; exclusive
# with `remove = true`. The note gains `vesselType=<old>->Debris`.
VESSEL_TYPE_KEY = "vesselType"
VESSEL_TYPE_VALUES = ("Debris",)

# The inventory modes. `keep` is the DEFAULT (an absent key changes nothing), so
# a spec that only wants a tank number writes only `resources`.
INVENTORY_KEEP = "keep"
INVENTORY_CLEAR = "clear"
# `restore-dock-endpoint:<windowIndex>` restores the vessel's containers from
# window N's own `DOCK_ENDPOINT_INVENTORY` snapshot - the fixture's OWN recorded
# bytes, which is what makes the restored state auditable rather than invented.
# This is the mode the BUILDER uses (through the same functions below).
INVENTORY_RESTORE_DOCK_PREFIX = "restore-dock-endpoint:"

# WHY THERE IS STILL NO `restore-undock-endpoint:<N>`, and it is a property of
# the bytes rather than a scope call: `UNDOCK_ENDPOINT_INVENTORY` IS NOT A CENSUS
# OF THE RESULTING INVENTORY. Measured on `rover-relay-c-recorded`, window 1's
# holder carries FOUR items - `DeployedCentralStation` slot 1,
# `DeployedCentralStation` slot 1, `evaChute` slot 0, `evaScienceKit` slot 2 -
# against a rover A that held SIX stored parts live at harvest. Two of those
# items are the SAME part name at the SAME `slotIndex`, and the snapshot records
# no container index at all, so there is no rule inside these bytes that assigns
# them to containers. The builder needed rover A's LIVE `persistentId`s to tell
# the original station from the delivered one; a restore mode has, by
# construction, no live vessel to read.


# ---------------------------------------------------------------------------
# The `fill` key: author a FULL destination inventory from recorded bytes.
# ---------------------------------------------------------------------------

# `fill` - a SEPARATE key from `inventory`, composable with it:
#
#     [[fixture.liveState]]
#     pid  = 4280917262
#     fill = { part = "evaChute", slots = 3 }
#
# WHAT IT DOES, and the placement rule is the whole of it: CLONE a `STOREDPART`
# node ALREADY PRESENT IN THIS SAVE for that part name into EVERY FREE SLOT of
# EVERY `ModuleInventoryPart` on the vessel - containers in FILE order, slots
# ASCENDING inside each container. Nothing about the cloned node is authored
# except its ADDRESS: `slotIndex` becomes the target slot and the nested `PART`'s
# `persistentId` is re-stamped to a value no line in the save already carries.
# Every other byte - `quantity`, `stackCapacity`, `variantName`, `cid`, the whole
# nested PART with its MODULE / ACTIONS bodies - is the recorded one.
#
# WHY THIS SHAPE AND NOT THE TWO ALTERNATIVES, because the module used to say a
# fill mode could not exist and that claim has to be answered rather than
# deleted:
#
#   * `fill-from-dock-endpoint:<N>` (restore window N's items into the first free
#     slots) WOULD BE A SILENT NO-OP HERE, which is the worst outcome this module
#     has. The dock-endpoint restore already places by the craft-authored layout
#     table, and that table names EXACTLY the slots the endpoint already occupies
#     (`rover-relay-c-recorded`: chute c0s0, kit c1s0, station c1s1). Placing the
#     same three items "in the first free slots" instead would be the very
#     container-assignment guess the paragraph above refuses, and it still could
#     not fill: three recorded items cannot fill three free slots AND stay at the
#     addresses the layout derives them at.
#   * A BARE `fill = "<partName>"` STRING CANNOT EXPRESS "EVERY FREE SLOT",
#     because the per-container slot COUNT is not in the save. Measured: the
#     string `InventorySlots` appears ZERO times in `persistent.sfs`; it is a
#     PART-CONFIG property of `ConformalStorageUnit` and the fixture ships no
#     readable craft file either (its `.craft` sidecars are compressed `PSN0`
#     blobs). Inferring the capacity from the highest observed `slotIndex` would
#     read a FULL container as capacity-1 and fill nothing at all - a declaration
#     that reads as "fill it" and patches nothing, the exact failure mode the
#     fail-closed rule above exists for. So the capacity is DECLARED, in the
#     spec, beside the tokens that depend on it, and the applier CROSS-CHECKS it
#     against the bytes: any existing `slotIndex >= slots` is refused as a wrong
#     declaration rather than worked around.
#
# THE BYTES ARE RECORDED; ONLY THE PLACEMENT IS AUTHORED. That is the whole
# difference from the "a fill mode would be invented bytes" position this comment
# replaces. A clone is a byte-for-byte copy of a `STOREDPART` this save already
# carries, found in a stated order (see `find_stored_part_template`): the
# vessel's OWN containers first, then any other FLIGHTSTATE vessel's, then any
# route window's `DOCK_ENDPOINT_INVENTORY` snapshot. No template anywhere in the
# save is a REFUSAL, pre-boot, naming the part and the three places searched.
#
# WHY `persistentId` IS THE ONE FIELD RE-STAMPED, measured rather than assumed:
# inside FLIGHTSTATE all 72 `persistentId` values are DISTINCT (63 vessel parts +
# 9 stored parts), so a verbatim duplicate would break the one uniqueness the key
# exists for. `cid` is deliberately NOT re-stamped - it is shared BY CONSTRUCTION
# across every instance of a part kind (`evaChute` reads `cid = 4294400076` in
# all three rovers), so renumbering it would author a difference the save does
# not have. `uid`, `mid` and `launchID` are `0` on every stored part and are
# likewise left alone. As a guard against a stored part shape this reasoning does
# not cover, the applier REFUSES a template carrying more than one
# `persistentId` line at any depth rather than re-stamping the outermost and
# leaving a nested one to collide.
#
# WHAT IT IS FOR. The DESTINATION-SLOTS-FULL edge on `rover-relay-c-recorded`:
# rover A has two `ConformalStorageUnit` containers of three slots and ships
# three stored parts, so three slots are free and one delivery cycle consumes at
# most two - the shortfall is unreachable by PLAYING this fixture. (It IS
# reachable by playing `rover-route-recorded`, where the destination starts with
# 3 of 6 free and ONE cycle consumes ALL THREE; RVR-16 is that lane, and it is
# why this mode was not built earlier.) RVR-20 is the lane this key exists for;
# RVR-13 adds it to a full tank, because a run is held only when nothing fits.
#
# SEVERAL PARTS. `part` may be a comma-separated list, dealt over the same free slots in the
# same order, starting again at the first name (`part = "evaChute,DeployedCentralStation"`
# over three free slots places chute, station, chute). Each name resolves its own template.
# RVR-22 stocks a pickup source for a second run with it.
FILL_KEY = "fill"
FILL_KEYS = ("part", "slots")

# The first candidate `persistentId` for a clone. Allocation walks UP from here
# skipping every value the save already carries and every value this pass has
# already handed out, so it is deterministic (same save + same declaration =
# same ids) without being random. The base is deliberately outside the range
# KSP's own generator produces in practice and inside `uint32`, so a clone's id
# is recognisable as authored when reading a staged save by hand.
FILL_CLONE_PERSISTENT_ID_BASE = 900000001


def _is_number(value: Any) -> bool:
    """A TOML number, excluding bool (which is an int subclass in Python)."""
    return isinstance(value, (int, float)) and not isinstance(value, bool)


def parse_inventory_mode(mode: str) -> Tuple[str, Optional[int]]:
    """(kind, windowIndex) for a declared inventory mode string.

    Returns ``("restore-dock-endpoint", N)`` for the parametrised form and
    ``(mode, None)`` for `keep` / `clear`. Raises ValueError on anything else -
    callers that must not raise (the validator) catch it."""
    if mode in (INVENTORY_KEEP, INVENTORY_CLEAR):
        return mode, None
    if mode.startswith(INVENTORY_RESTORE_DOCK_PREFIX):
        tail = mode[len(INVENTORY_RESTORE_DOCK_PREFIX):]
        # Digits only, on purpose: `int()` would accept "+1", " 1" and "1_0".
        if tail.isdigit():
            return INVENTORY_RESTORE_DOCK_PREFIX[:-1], int(tail)
    raise ValueError(
        "inventory: %r is not one of %r / %r / %r<windowIndex>"
        % (mode, INVENTORY_KEEP, INVENTORY_CLEAR, INVENTORY_RESTORE_DOCK_PREFIX))


def validate_live_state(fixture: Any) -> List[str]:
    """Validate the `[[fixture.liveState]]` spec surface. Pure; pre-launch.

    Called from `hlib.validate_spec`, which is where every other fixture key is
    checked, so a malformed declaration is an INVALID-SPEC with KSP never
    launched rather than a staging abort after the instance was prepared.

    WHAT IS CHECKABLE HERE and what deliberately is not: this runs with no save
    in hand, so it checks SHAPE (pid is a positive int, resources are
    name -> non-negative number, inventory is one of the enumerated modes, no
    unknown keys, no duplicate pid). Whether the pid EXISTS in the fixture,
    whether the resource exists on that vessel, and whether the amount exceeds
    `maxAmount` are checked by the applier against the bytes - a spec-time check
    would have to parse the fixture and would then be a different, weaker copy
    of the applier's own assertions."""
    errs: List[str] = []
    if not isinstance(fixture, dict):
        return errs
    if LIVE_STATE_KEY not in fixture:
        return errs
    entries = fixture[LIVE_STATE_KEY]
    if not isinstance(entries, list):
        return ["fixture.%s: must be an array of tables ([[fixture.%s]])"
                % (LIVE_STATE_KEY, LIVE_STATE_KEY)]
    if not entries:
        # An empty array is inert and therefore misleading: it reads as "this
        # lane declares live state" while patching nothing.
        return ["fixture.%s: declared but empty; omit the key instead"
                % LIVE_STATE_KEY]
    seen_pids: Dict[int, int] = {}
    for i, entry in enumerate(entries):
        where = "fixture.%s[%d]" % (LIVE_STATE_KEY, i)
        if not isinstance(entry, dict):
            errs.append("%s: must be a table" % where)
            continue
        unknown = sorted(k for k in entry if k not in ENTRY_KEYS)
        if unknown:
            errs.append("%s: unknown key(s) %s (accepted: %s)"
                        % (where, unknown, list(ENTRY_KEYS)))
        pid = entry.get("pid")
        if not isinstance(pid, int) or isinstance(pid, bool) or pid <= 0:
            errs.append("%s.pid: %r must be a positive integer persistentId"
                        % (where, pid))
        else:
            if pid in seen_pids:
                errs.append(
                    "%s.pid: %d is already declared by %s[%d]; one entry per "
                    "vessel (two entries would apply in file order and the "
                    "second would silently win)"
                    % (where, pid, "fixture." + LIVE_STATE_KEY, seen_pids[pid]))
            seen_pids[pid] = i
        if "resources" in entry:
            errs.extend(_validate_resource_table(entry["resources"],
                                                 "%s.resources" % where,
                                                 words=TANK_WORDS))
        if PART_RESOURCES_KEY in entry:
            errs.extend(_validate_part_resources(entry, where))
        if ADD_TANKS_KEY in entry:
            errs.extend(_validate_add_tanks(entry[ADD_TANKS_KEY], where))
        if "inventory" in entry:
            mode = entry["inventory"]
            if not isinstance(mode, str):
                errs.append("%s.inventory: %r must be a string" % (where, mode))
            else:
                try:
                    parse_inventory_mode(mode)
                except ValueError as ex:
                    errs.append("%s.%s" % (where, ex))
        if FILL_KEY in entry:
            errs.extend(_validate_fill(entry[FILL_KEY], where))
        if SITUATION_KEY in entry:
            sit = entry[SITUATION_KEY]
            if sit not in SITUATION_VALUES:
                errs.append("%s.%s: %r is not an accepted value (accepted: %s, "
                            "from %s only)"
                            % (where, SITUATION_KEY, sit, list(SITUATION_VALUES),
                               SITUATION_SOURCE))
        if VESSEL_TYPE_KEY in entry:
            vtype = entry[VESSEL_TYPE_KEY]
            if vtype not in VESSEL_TYPE_VALUES:
                errs.append("%s.%s: %r is not an accepted value (accepted: %s)"
                            % (where, VESSEL_TYPE_KEY, vtype,
                               list(VESSEL_TYPE_VALUES)))
        if REMOVE_KEY in entry:
            remove = entry[REMOVE_KEY]
            if not isinstance(remove, bool):
                errs.append("%s.%s: %r must be the boolean true"
                            % (where, REMOVE_KEY, remove))
            elif not remove:
                # Inert and therefore misleading, the same call the empty-array
                # and empty-table cases make: it reads as "this lane removes a
                # vessel" while removing none.
                errs.append("%s.%s: false patches nothing; omit the key instead"
                            % (where, REMOVE_KEY))
            elif (("resources" in entry) or (PART_RESOURCES_KEY in entry)
                    or (ADD_TANKS_KEY in entry)
                    or ("inventory" in entry) or (FILL_KEY in entry)
                    or (SITUATION_KEY in entry) or (VESSEL_TYPE_KEY in entry)):
                errs.append(
                    "%s: `%s = true` cannot be combined with `resources` / `%s` / "
                    "`%s` / `inventory` / `%s` / `%s` / `%s` - those would patch a VESSEL "
                    "node this entry then deletes, so the declaration reads as two "
                    "different intentions"
                    % (where, REMOVE_KEY, PART_RESOURCES_KEY, ADD_TANKS_KEY, FILL_KEY,
                       SITUATION_KEY, VESSEL_TYPE_KEY))
        if (("resources" not in entry) and (PART_RESOURCES_KEY not in entry)
                and (ADD_TANKS_KEY not in entry) and ("inventory" not in entry) and (FILL_KEY not in entry)
                and (REMOVE_KEY not in entry) and (SITUATION_KEY not in entry)
                and (VESSEL_TYPE_KEY not in entry)):
            errs.append(
                "%s: declares none of `resources`, `%s`, `%s`, `inventory`, `%s`, "
                "`%s`, `%s` or `%s`, so it patches nothing"
                % (where, PART_RESOURCES_KEY, ADD_TANKS_KEY, FILL_KEY, SITUATION_KEY,
                   VESSEL_TYPE_KEY, REMOVE_KEY))
    return errs


def _validate_resource_table(res: Any, prefix: str,
                             words: Sequence[str] = ()) -> List[str]:
    """Shape checks for one `{ <ResourceName> = <amount> }` table, shared by the
    per-vessel `resources` key and each `partResources` item so both forms
    accept and refuse exactly the same numbers. ``words`` are the strings the
    caller's form also takes (the per-vessel form's TANK_WORDS)."""
    errs: List[str] = []
    if not isinstance(res, dict):
        return ["%s: must be a table of { <ResourceName> = <amount> }" % prefix]
    if not res:
        return ["%s: declared but empty; omit the key instead" % prefix]
    for name, amount in res.items():
        if not isinstance(name, str) or not name:
            errs.append("%s: %r is not a resource name" % (prefix, name))
            continue
        if isinstance(amount, str) and amount in words:
            continue
        if not _is_number(amount):
            errs.append("%s.%s: %r must be a number%s"
                        % (prefix, name, amount,
                           " or one of %s" % list(words) if words else ""))
        elif amount < 0:
            errs.append("%s.%s: %r must be >= 0" % (prefix, name, amount))
    return errs


def _validate_part_resources(entry: Dict, where: str) -> List[str]:
    """Shape checks for one entry's `partResources` array, plus the two
    ambiguity refusals that need the whole entry (a part named twice, a resource
    named both per-vessel and per-part). Whether the part and its resources exist
    on the vessel is the applier's assertion against the bytes."""
    prefix = "%s.%s" % (where, PART_RESOURCES_KEY)
    items = entry[PART_RESOURCES_KEY]
    if not isinstance(items, list):
        return ["%s: must be an array of { part = \"<partName>\", resources = "
                "{ <ResourceName> = <amount> } } tables" % prefix]
    if not items:
        return ["%s: declared but empty; omit the key instead" % prefix]
    errs: List[str] = []
    vessel_level = entry.get("resources")
    vessel_names = set(vessel_level) if isinstance(vessel_level, dict) else set()
    seen_parts: Dict[str, int] = {}
    for j, item in enumerate(items):
        item_where = "%s[%d]" % (prefix, j)
        if not isinstance(item, dict):
            errs.append("%s: must be a table" % item_where)
            continue
        unknown = sorted(k for k in item if k not in PART_RESOURCES_ITEM_KEYS)
        if unknown:
            errs.append("%s: unknown key(s) %s (accepted: %s)"
                        % (item_where, unknown, list(PART_RESOURCES_ITEM_KEYS)))
        part = item.get("part")
        if not isinstance(part, str) or not part.strip():
            errs.append("%s.part: %r must be a non-empty PART name"
                        % (item_where, part))
        elif part in seen_parts:
            errs.append("%s.part: %r is already declared by %s[%d]; one item per "
                        "part" % (item_where, part, prefix, seen_parts[part]))
        else:
            seen_parts[part] = j
        if "resources" not in item:
            errs.append("%s.resources: missing; each item names the part's "
                        "resources" % item_where)
            continue
        res = item["resources"]
        errs.extend(_validate_resource_table(res, "%s.resources" % item_where))
        if isinstance(res, dict):
            for name in sorted(n for n in res if n in vessel_names):
                errs.append(
                    "%s.resources.%s: also declared in %s.resources - the "
                    "per-vessel and per-part forms would both write it, so the "
                    "declaration is ambiguous" % (item_where, name, where))
    return errs


def _add_tanks_problem(item: Dict) -> str:
    """What is wrong with one `addTanks` item's own numbers, or "". Shared by the
    validator and the applier, which is reachable without `validate_spec` in front."""
    for key in ("amount", "maxAmount"):
        if not _is_number(item.get(key)):
            return "%s: %r must be a number" % (key, item.get(key))
    if item["amount"] < 0:
        return "amount: %r must be >= 0" % item["amount"]
    if item["maxAmount"] <= 0:
        return "maxAmount: %r must be > 0" % item["maxAmount"]
    if item["amount"] > item["maxAmount"]:
        return "amount: %r is above maxAmount %r" % (item["amount"], item["maxAmount"])
    return ""


def _validate_add_tanks(items: Any, where: str) -> List[str]:
    """Shape checks for one entry's `addTanks` array. Whether the part exists and has no
    such tank yet is the applier's assertion against the bytes."""
    prefix = "%s.%s" % (where, ADD_TANKS_KEY)
    if not isinstance(items, list) or not items:
        return ["%s: must be a non-empty array of { part, resource, amount, maxAmount } "
                "tables" % prefix]
    errs: List[str] = []
    seen = set()
    for j, item in enumerate(items):
        item_where = "%s[%d]" % (prefix, j)
        if not isinstance(item, dict):
            errs.append("%s: must be a table" % item_where)
            continue
        if sorted(item) != sorted(ADD_TANKS_ITEM_KEYS):
            errs.append("%s: has the keys %s, expected exactly %s"
                        % (item_where, sorted(item), list(ADD_TANKS_ITEM_KEYS)))
            continue
        named = [item[k] for k in ("part", "resource")]
        if any(not isinstance(v, str) or not v.strip() for v in named):
            errs.append("%s: part and resource must be non-empty names" % item_where)
            continue
        if tuple(named) in seen:
            errs.append("%s: %s on %s is already declared" % (item_where, named[1], named[0]))
        seen.add(tuple(named))
        problem = _add_tanks_problem(item)
        if problem:
            errs.append("%s.%s" % (item_where, problem))
    return errs


def _validate_fill(fill: Any, where: str) -> List[str]:
    """Shape checks for one `fill = { part = ..., slots = N }` table.

    BOTH keys are required and neither has a default. `part` has none because a
    fill with no part name is not a partial declaration but a meaningless one;
    `slots` has none because the per-container capacity is NOT readable from the
    save (see the `fill` comment above), so any default would be this module
    guessing the one number it cannot check cheaply. Whether the part exists,
    whether the vessel has containers and whether the declared capacity agrees
    with the bytes are the APPLIER's assertions - the same split every other
    mode here uses, and both halves run pre-boot."""
    errs: List[str] = []
    if not isinstance(fill, dict):
        return ["%s.%s: %r must be a table ({ part = \"<partName>\", slots = N })"
                % (where, FILL_KEY, fill)]
    unknown = sorted(k for k in fill if k not in FILL_KEYS)
    if unknown:
        errs.append("%s.%s: unknown key(s) %s (accepted: %s)"
                    % (where, FILL_KEY, unknown, list(FILL_KEYS)))
    part = fill.get("part")
    if not isinstance(part, str) or not all(n and n == n.strip()
                                            for n in part.split(",")):
        errs.append("%s.%s.part: %r must be a non-empty STOREDPART partName, or "
                    "several separated by bare commas" % (where, FILL_KEY, part))
    slots = fill.get("slots")
    if not isinstance(slots, int) or isinstance(slots, bool) or slots <= 0:
        errs.append(
            "%s.%s.slots: %r must be a positive integer - the per-container slot "
            "capacity of the vessel's ModuleInventoryPart(s), which the save does "
            "not carry (`InventorySlots` is a part-config property)"
            % (where, FILL_KEY, slots))
    return errs


def declared_live_state(fixture: Any) -> List[Dict]:
    """The declared entries, or [] when the key is absent. Shape-tolerant: this
    is called AFTER validation, so it never re-reports."""
    if not isinstance(fixture, dict):
        return []
    entries = fixture.get(LIVE_STATE_KEY)
    if not isinstance(entries, list):
        return []
    return [e for e in entries if isinstance(e, dict)]


# ---------------------------------------------------------------------------
# The crew-inventory spec surface: `[[fixture.crewInventory]]`.
# ---------------------------------------------------------------------------

# `[[fixture.crewInventory]]` - one table per KERBAL whose personal inventory the
# lane needs to start from something other than the fixture's:
#
#     [[fixture.crewInventory]]
#     kerbal    = "Jebediah Kerman"
#     inventory = "evaChute,DeployedSeismicSensor"
#
# WHY A THIRD SURFACE. A kerbal's personal inventory is not a vessel's: it lives in
# `GAME / ROSTER / KERBAL / INVENTORY`, a sibling of FLIGHTSTATE, and KSP loads it
# into the EVA kerbal's `ModuleInventoryPart` when the kerbal leaves the vessel. So
# it is not `liveState` (FLIGHTSTATE-only by contract), and it gets its own key,
# validator and applier.
#
# THE WRITTEN FORM IS STOCK'S OWN COMPACT FORM, which is what makes it
# production-shaped rather than hand-authored: the patch sets the node's
# `inventory = <csv>` and DROPS its `STOREDPARTS` child. Decompiled
# `ModuleInventoryPart.OnLoad` (KSP 1.12.5) builds stored parts from `STOREDPARTS`
# when that node carries any `STOREDPART`, and otherwise - with nothing stored -
# walks the `inventory` CSV and calls `StoreCargoPartAtSlot(prefab, FirstEmptySlot())`
# for each name, so KSP itself builds every part snapshot from the part prefab. The
# stock-shipped Serenity craft (`Butterfly Rover.craft`) carries its deployables in
# exactly this form. Nothing here authors a PART snapshot by hand.
#
# WHAT STOCK SILENTLY DROPS, and why the lane must witness the result: a CSV name
# that is not an available cargo part is skipped with no error, and names beyond
# the kerbal's slot count never land. The patch cannot see either (it has no part
# database), so a lane using this surface asserts the inventory its seam step
# reads back (the EvaGroundScience `start ... inventory=` line) rather than
# trusting the declaration.
CREW_INVENTORY_KEY = "crewInventory"
CREW_INVENTORY_ENTRY_KEYS = ("kerbal", "inventory")


def validate_crew_inventory(fixture: Any) -> List[str]:
    """Validate the `[[fixture.crewInventory]]` spec surface. Pure; pre-launch.
    Shape only: whether the kerbal exists and carries an INVENTORY node is the
    applier's assertion against the bytes."""
    errs: List[str] = []
    if not isinstance(fixture, dict) or CREW_INVENTORY_KEY not in fixture:
        return errs
    entries = fixture[CREW_INVENTORY_KEY]
    where0 = "fixture.%s" % CREW_INVENTORY_KEY
    if not isinstance(entries, list):
        return ["%s: must be an array of tables ([[%s]])" % (where0, where0)]
    if not entries:
        return ["%s: declared but empty; omit the key instead" % where0]
    seen: Dict[str, int] = {}
    for i, entry in enumerate(entries):
        where = "%s[%d]" % (where0, i)
        if not isinstance(entry, dict):
            errs.append("%s: must be a table" % where)
            continue
        unknown = sorted(k for k in entry if k not in CREW_INVENTORY_ENTRY_KEYS)
        if unknown:
            errs.append("%s: unknown key(s) %s (accepted: %s)"
                        % (where, unknown, list(CREW_INVENTORY_ENTRY_KEYS)))
        kerbal = entry.get("kerbal")
        if not isinstance(kerbal, str) or not kerbal.strip():
            errs.append("%s.kerbal: %r must be a non-empty roster name" % (where, kerbal))
        elif kerbal in seen:
            errs.append("%s.kerbal: %r is already declared by entry %d"
                        % (where, kerbal, seen[kerbal]))
        else:
            seen[kerbal] = i
        inventory = entry.get("inventory")
        if not isinstance(inventory, str) or not inventory:
            errs.append("%s.inventory: %r must be a non-empty comma-separated part list"
                        % (where, inventory))
        else:
            names = inventory.split(",")
            if any(not n or n != n.strip() or " " in n for n in names):
                errs.append("%s.inventory: %r must be part names separated by bare commas "
                            "(no blanks, no spaces) - stock splits on ',' alone"
                            % (where, inventory))
    return errs


def declared_crew_inventory(fixture: Any) -> List[Dict]:
    """The declared entries, or [] when the key is absent. Called after validation."""
    if not isinstance(fixture, dict):
        return []
    entries = fixture.get(CREW_INVENTORY_KEY)
    if not isinstance(entries, list):
        return []
    return [e for e in entries if isinstance(e, dict)]


def apply_crew_inventory(text: str, entries: Sequence[Dict]) -> Tuple[str, List[str]]:
    """Apply the declared `[[fixture.crewInventory]]` entries to a save's text. Pure.

    Returns (patchedText, notes). No entries returns the text UNCHANGED. Fails closed
    on a save without exactly one ROSTER, a kerbal named zero or several times, or a
    kerbal with no (or several) INVENTORY nodes. A kerbal with empty pockets has an
    INVENTORY without an `inventory` key; it is added, in the place stock reads it."""
    if not entries:
        return text, []
    crlf = "\r\n" in text
    lines = text.replace("\r\n", "\n").split("\n")
    notes: List[str] = []
    for entry in entries:
        kerbal = entry["kerbal"]
        csv = entry["inventory"]
        roster = find_node(lines, "ROSTER")
        if roster is None or find_node(lines, "ROSTER", roster[1]) is not None:
            raise LiveStatePatchError(
                "crewInventory: the save must carry exactly one ROSTER node")
        matches = [k for k in child_nodes(lines, roster, "KERBAL")
                   if get_value(lines, k, "name") == kerbal]
        if len(matches) != 1:
            raise LiveStatePatchError(
                "crewInventory: ROSTER names kerbal %r %d time(s), expected exactly 1"
                % (kerbal, len(matches)))
        inv_nodes = child_nodes(lines, matches[0], "INVENTORY")
        if len(inv_nodes) != 1:
            raise LiveStatePatchError(
                "crewInventory: kerbal %r carries %d INVENTORY node(s), expected exactly 1"
                % (kerbal, len(inv_nodes)))
        inv = inv_nodes[0]
        before = get_value(lines, inv, "inventory")
        stored = child_nodes(lines, inv, "STOREDPARTS")
        # Bottom-up so an earlier splice cannot shift a later span.
        for span in reversed(stored):
            del lines[span[0]:span[1]]
        inv = child_nodes(lines, _roster_kerbal_node(lines, kerbal), "INVENTORY")[0]
        if before is None:
            brace = lines[inv[0] + 1]
            lines.insert(inv[0] + 2, "%s\tinventory = %s"
                         % (brace[:len(brace) - len(brace.lstrip())], csv))
        elif not set_value(lines, inv, "inventory", csv):
            raise LiveStatePatchError(
                "crewInventory: kerbal %r's `inventory` key could not be rewritten" % kerbal)
        notes.append("kerbal=%r inventory %s->%s storedPartsDropped=%d"
                     % (kerbal, before if before is not None else "-", csv, len(stored)))
    return ("\r\n" if crlf else "\n").join(lines), notes


# ---------------------------------------------------------------------------
# The part-inventory spec surface: `[[fixture.partInventory]]`.
# ---------------------------------------------------------------------------

# `[[fixture.partInventory]]` - one table per inventory CONTAINER PART on a
# FLIGHTSTATE vessel whose stored parts the lane needs to start from:
#
#     [[fixture.partInventory]]
#     pid       = 2708531065                  # the vessel's persistentId
#     part      = "mk1-3pod"                  # the container part, by its save name
#     inventory = "DeployedRTG,DeployedSeismicSensor,DeployedGoExOb"
#
# WHY IT EXISTS. A stock kerbal carries 2 slots, 40 L and 0.065 t, and every
# Breaking Ground deployable is 25-35 L, so a kerbal can carry ONE at a time. A
# multi-part cluster is built the way a player builds it: the parts ride in a
# container, and the kerbal takes them out one by one (the `EvaGroundScience
# action=take` seam step) and places each. This surface seeds that container.
#
# THE WRITTEN FORM IS THE crewInventory ONE, for the same decompiled reason:
# `ModuleInventoryPart.OnLoad` reads the module node's lowercase `inventory` key
# and, when no `STOREDPARTS` built any stored part, stores each CSV name from the
# part prefab into `FirstEmptySlot()`. The patch therefore sets (or inserts) the
# module's `inventory = <csv>` and DROPS its `STOREDPARTS` child; nothing
# authors a PART snapshot by hand. The same silent drops apply (an unavailable
# name, a name past the container's slot count), so a lane witnesses the result
# through the take step's `sourceInventory=` read-back rather than trusting the
# declaration. The container's slot count and volume are PART-CONFIG properties
# the save does not carry (`mk1-3pod`: 3 slots, 200 L), which is why the patch
# does not try to check them.
#
# FLIGHTSTATE-only, like liveState, and addressed the same way (the vessel's
# `persistentId`); the part name must match exactly ONE `PART` of that vessel
# and that part must carry exactly ONE `ModuleInventoryPart` MODULE.
PART_INVENTORY_KEY = "partInventory"
PART_INVENTORY_ENTRY_KEYS = ("pid", "part", "inventory")


def validate_part_inventory(fixture: Any) -> List[str]:
    """Validate the `[[fixture.partInventory]]` spec surface. Pure; pre-launch.
    Shape only: whether the vessel, the part and its inventory module exist is the
    applier's assertion against the bytes."""
    errs: List[str] = []
    if not isinstance(fixture, dict) or PART_INVENTORY_KEY not in fixture:
        return errs
    entries = fixture[PART_INVENTORY_KEY]
    where0 = "fixture.%s" % PART_INVENTORY_KEY
    if not isinstance(entries, list):
        return ["%s: must be an array of tables ([[%s]])" % (where0, where0)]
    if not entries:
        return ["%s: declared but empty; omit the key instead" % where0]
    seen: Dict[Tuple[str, str], int] = {}
    for i, entry in enumerate(entries):
        where = "%s[%d]" % (where0, i)
        if not isinstance(entry, dict):
            errs.append("%s: must be a table" % where)
            continue
        unknown = sorted(k for k in entry if k not in PART_INVENTORY_ENTRY_KEYS)
        if unknown:
            errs.append("%s: unknown key(s) %s (accepted: %s)"
                        % (where, unknown, list(PART_INVENTORY_ENTRY_KEYS)))
        pid = entry.get("pid")
        if isinstance(pid, bool) or not isinstance(pid, int) or pid <= 0:
            errs.append("%s.pid: %r must be a positive integer persistentId" % (where, pid))
        part = entry.get("part")
        if not isinstance(part, str) or not part or part != part.strip() or " " in part:
            errs.append("%s.part: %r must be a part name as the save spells it" % (where, part))
        if isinstance(pid, int) and isinstance(part, str):
            key = (str(pid), part)
            if key in seen:
                errs.append("%s: pid %s part %r is already declared by entry %d"
                            % (where, pid, part, seen[key]))
            else:
                seen[key] = i
        inventory = entry.get("inventory")
        if not isinstance(inventory, str) or not inventory:
            errs.append("%s.inventory: %r must be a non-empty comma-separated part list"
                        % (where, inventory))
        else:
            names = inventory.split(",")
            if any(not n or n != n.strip() or " " in n for n in names):
                errs.append("%s.inventory: %r must be part names separated by bare commas "
                            "(no blanks, no spaces) - stock splits on ',' alone"
                            % (where, inventory))
    return errs


def declared_part_inventory(fixture: Any) -> List[Dict]:
    """The declared entries, or [] when the key is absent. Called after validation."""
    if not isinstance(fixture, dict):
        return []
    entries = fixture.get(PART_INVENTORY_KEY)
    if not isinstance(entries, list):
        return []
    return [e for e in entries if isinstance(e, dict)]


def _part_inventory_module(lines: List[str], pid: str,
                           part: str) -> Tuple[Tuple[int, int], str]:
    """(module span, vessel name) for the one inventory module the entry names."""
    vessels = [(name, span) for name, vpid, span in flightstate_vessels(lines)
               if vpid == pid]
    if len(vessels) != 1:
        raise LiveStatePatchError(
            "partInventory: expected exactly one FLIGHTSTATE vessel with persistentId "
            "%s, found %d" % (pid, len(vessels)))
    vessel_name, vspan = vessels[0]
    parts = [pp for pp in child_nodes(lines, vspan, "PART")
             if get_value(lines, pp, "name") == part]
    if len(parts) != 1:
        raise LiveStatePatchError(
            "partInventory: vessel %r carries %d PART(s) named %r, expected exactly 1"
            % (vessel_name, len(parts), part))
    modules = [m for m in child_nodes(lines, parts[0], "MODULE")
               if get_value(lines, m, "name") == "ModuleInventoryPart"]
    if len(modules) != 1:
        raise LiveStatePatchError(
            "partInventory: part %r on %r carries %d ModuleInventoryPart module(s), "
            "expected exactly 1" % (part, vessel_name, len(modules)))
    return modules[0], vessel_name


def apply_part_inventory(text: str, entries: Sequence[Dict]) -> Tuple[str, List[str]]:
    """Apply the declared `[[fixture.partInventory]]` entries to a save's text. Pure.

    Returns (patchedText, notes). No entries returns the text UNCHANGED. Fails
    closed on a vessel pid matching zero or several FLIGHTSTATE vessels, a part
    name matching zero or several of its PARTs, or a part without exactly one
    ModuleInventoryPart. Idempotent."""
    if not entries:
        return text, []
    crlf = "\r\n" in text
    lines = text.replace("\r\n", "\n").split("\n")
    notes: List[str] = []
    for entry in entries:
        pid = str(entry["pid"])
        part = entry["part"]
        csv = entry["inventory"]
        module, vessel_name = _part_inventory_module(lines, pid, part)
        before = get_value(lines, module, "inventory")
        stored = child_nodes(lines, module, "STOREDPARTS")
        dropped = 0
        for span in stored:
            dropped += len(child_nodes(lines, span, "STOREDPART"))
        # Bottom-up so an earlier splice cannot shift a later span.
        for span in reversed(stored):
            del lines[span[0]:span[1]]
        module, _ = _part_inventory_module(lines, pid, part)
        if before is None:
            # Insert beside the module's own `name` line, at its key indent.
            name_at = None
            for i in range(module[0] + 2, module[1] - 1):
                if lines[i].strip() == "name = ModuleInventoryPart":
                    name_at = i
                    break
            if name_at is None:
                raise LiveStatePatchError(
                    "partInventory: part %r on %r has no `name = ModuleInventoryPart` "
                    "line to insert beside" % (part, vessel_name))
            indent = lines[name_at][:len(lines[name_at]) - len(lines[name_at].lstrip())]
            lines.insert(name_at + 1, "%sinventory = %s" % (indent, csv))
        elif not set_value(lines, module, "inventory", csv):
            raise LiveStatePatchError(
                "partInventory: part %r on %r: the `inventory` key could not be rewritten"
                % (part, vessel_name))
        notes.append("pid=%s name=%s part=%s inventory %s->%s storedPartsDropped=%d"
                     % (pid, vessel_name, part, before if before is not None else "-",
                        csv, dropped))
    return ("\r\n" if crlf else "\n").join(lines), notes


# ---------------------------------------------------------------------------
# The part-pose spec surface: `[[fixture.partPose]]`.
# ---------------------------------------------------------------------------

# `[[fixture.partPose]]` - one table per part that stands elsewhere on its vessel than
# the save has it (todo TURNED-PORT-VISITS: the port of a station turned since the
# recording, as a servo, stock's port rotation or Dock Rotate leaves it):
#
#     [[fixture.partPose]]
#     pid = 3421361342                    # the vessel's persistentId
#     part = "dockingPort2"               # the part's save name, once on that vessel
#     position = [1.53, 0.0, 0.0]         # metres, from the root part
#     rotation = [0.0, 0.0, -0.7071068, 0.7071068]
#
# Stock reads both into `Part.orgPos` / `orgRot` (decompiled `ProtoPartSnapshot`, KSP
# 1.12.5), which place the part while the vessel is packed and give its joint the pose it
# keeps once unpacked. The parts that hang on it are NOT moved with it, so the part must
# be a leaf; a part another one calls its parent fails closed.
PART_POSE_KEY = "partPose"
PART_POSE_ENTRY_KEYS = ("pid", "part", "position", "rotation")


def validate_part_pose(fixture: Any) -> List[str]:
    """Validate the `[[fixture.partPose]]` spec surface. Pure; pre-launch."""
    if not isinstance(fixture, dict) or PART_POSE_KEY not in fixture:
        return []
    entries = fixture[PART_POSE_KEY]
    where0 = "fixture.%s" % PART_POSE_KEY
    if not isinstance(entries, list) or not entries:
        return ["%s: must be a non-empty array of tables" % where0]
    errors: List[str] = []
    seen = set()
    for i, entry in enumerate(entries):
        where = "%s[%d]" % (where0, i)
        if not isinstance(entry, dict):
            errors.append("%s: must be a table" % where)
            continue
        if sorted(entry) != sorted(PART_POSE_ENTRY_KEYS):
            errors.append("%s: keys %s, expected exactly %s"
                          % (where, sorted(entry), sorted(PART_POSE_ENTRY_KEYS)))
            continue
        pid, part = entry["pid"], entry["part"]
        if isinstance(pid, bool) or not isinstance(pid, int) or pid <= 0:
            errors.append("%s.pid: %r must be a positive integer" % (where, pid))
        if not isinstance(part, str) or not part or any(c.isspace() for c in part):
            errors.append("%s.part: %r must be a part's save name" % (where, part))
        for key, count in (("position", 3), ("rotation", 4)):
            value = entry[key]
            if not isinstance(value, list) or len(value) != count \
                    or not all(_is_number(v) for v in value):
                errors.append("%s.%s: %r must be %d numbers" % (where, key, value, count))
            elif key == "rotation" and abs(sum(v * v for v in value) - 1.0) > 1e-4:
                errors.append("%s.rotation: %r is no unit quaternion" % (where, value))
        if not errors and (pid, part) in seen:
            errors.append("%s: pid %d part %r declared twice" % (where, pid, part))
        seen.add((pid, part) if isinstance(part, str) and isinstance(pid, int) else i)
    return errors


def declared_part_pose(fixture: Any) -> List[Dict]:
    """The declared entries, or [] when the key is absent. Called after validation."""
    entries = fixture.get(PART_POSE_KEY) if isinstance(fixture, dict) else None
    return [e for e in entries if isinstance(e, dict)] if isinstance(entries, list) else []


def apply_part_pose(text: str, entries: Sequence[Dict]) -> Tuple[str, List[str]]:
    """Apply the declared `[[fixture.partPose]]` entries to a save's text. Pure.

    Returns (patchedText, notes). No entries returns the text UNCHANGED. Fails closed on a
    vessel pid or part name matching zero or several nodes, a part others hang on, or a
    part without a position or rotation. Idempotent."""
    if not entries:
        return text, []
    crlf = "\r\n" in text
    lines = text.replace("\r\n", "\n").split("\n")
    notes: List[str] = []
    for entry in entries:
        pid, part = str(entry["pid"]), entry["part"]
        vessels = [(name, span) for name, vpid, span in flightstate_vessels(lines) if vpid == pid]
        if len(vessels) != 1:
            raise LiveStatePatchError(
                "partPose: expected exactly one FLIGHTSTATE vessel with persistentId %s, found %d"
                % (pid, len(vessels)))
        vessel_name, vspan = vessels[0]
        parts = child_nodes(lines, vspan, "PART")
        found = [i for i, p in enumerate(parts) if get_value(lines, p, "name") == part]
        if len(found) != 1:
            raise LiveStatePatchError(
                "partPose: vessel %r carries %d PART(s) named %r, expected exactly 1"
                % (vessel_name, len(found), part))
        at = found[0]
        if at == 0 or any(i != at and get_value(lines, p, "parent") == str(at)
                          for i, p in enumerate(parts)):
            raise LiveStatePatchError(
                "partPose: part %r on %r is the root or carries other parts" % (part, vessel_name))
        for key in ("position", "rotation"):
            before = get_value(lines, parts[at], key)
            after = ",".join(repr(float(v)) for v in entry[key])
            if before is None or not set_value(lines, parts[at], key, after):
                raise LiveStatePatchError(
                    "partPose: part %r on %r has no `%s` to rewrite" % (part, vessel_name, key))
            notes.append("pid=%s name=%s part=%s %s %s->%s"
                         % (pid, vessel_name, part, key, before, after))
    return ("\r\n" if crlf else "\n").join(lines), notes


# ---------------------------------------------------------------------------
# The dock-window root part surface: `[fixture] windowRootParts = [<pid>, ...]`.
# ---------------------------------------------------------------------------

# WHY IT EXISTS. Every dock window recorded since 1.0 names the root part of the vessel
# it docked with twice: `endpointRootPartUId` on the window, and `rootPartUId` in its
# ENDPOINT_AT_DOCK node, which a route's stop is copied from. The hosts recorded before 1.0 have windows without it, so their stops know a base by its
# persistentId alone. Parsek takes a route's cargo back out of a returning ship only when
# the stop names that ship for certain (`ChainTipRouteCargo.IsPositiveEndpointMatch`: a
# launch id or a root part id, never a bare persistentId), so on such a host the rule
# cannot be flown (FFL-169). For each named pid, every window that docked with it gets the
# root part `uid` of the one FLIGHTSTATE vessel with that persistentId in both places, as
# a recording of today writes. A key that is there already must say the same.
WINDOW_ROOT_KEY = "windowRootParts"


def validate_window_root_parts(fixture: Any) -> List[str]:
    """Validate `[fixture] windowRootParts`. Pure; pre-launch."""
    if not isinstance(fixture, dict) or WINDOW_ROOT_KEY not in fixture:
        return []
    pids = fixture[WINDOW_ROOT_KEY]
    if not isinstance(pids, list) or not pids \
            or any(isinstance(p, bool) or not isinstance(p, int) or p <= 0 for p in pids) \
            or len(set(pids)) != len(pids):
        return ["fixture.%s: %r must be a non-empty list of different positive integers"
                % (WINDOW_ROOT_KEY, pids)]
    return []


def declared_window_root_parts(fixture: Any) -> List[int]:
    """The declared pids, or [] when the key is absent. Called after validation."""
    pids = fixture.get(WINDOW_ROOT_KEY) if isinstance(fixture, dict) else None
    return list(pids) if isinstance(pids, list) else []


def apply_window_root_parts(text: str, pids: Sequence[int]) -> Tuple[str, List[str]]:
    """Write the root part id into the dock windows of the named vessels. Pure.

    Returns (patchedText, notes). No pids returns the text UNCHANGED. Fails closed on a
    pid matching zero or several FLIGHTSTATE vessels, a vessel without a root part uid,
    a pid no window docked with, or a window without its endpoint or with another root. Idempotent."""
    if not pids:
        return text, []
    crlf = "\r\n" in text
    lines = text.replace("\r\n", "\n").split("\n")
    notes: List[str] = []
    for pid in pids:
        vessels = [span for _, vpid, span in flightstate_vessels(lines) if vpid == str(pid)]
        if len(vessels) != 1:
            raise LiveStatePatchError(
                "windowRootParts: expected exactly one FLIGHTSTATE vessel with persistentId "
                "%d, found %d" % (pid, len(vessels)))
        parts = child_nodes(lines, vessels[0], "PART")
        root_index = get_value(lines, vessels[0], "root") or ""
        root = (get_value(lines, parts[int(root_index)], "uid")
                if root_index.isdigit() and int(root_index) < len(parts) else None)
        if not root or root == "0":
            raise LiveStatePatchError(
                "windowRootParts: vessel %d has no root part uid" % pid)
        windows = [w for w in route_windows(lines)
                   if get_value(lines, w, "transferTargetPid") == str(pid)]
        if not windows:
            raise LiveStatePatchError("windowRootParts: no dock window names vessel %d" % pid)
        # Bottom-up so an earlier insert cannot shift a later span.
        for window in reversed(windows):
            docks = child_nodes(lines, window, "ENDPOINT_AT_DOCK")
            if len(docks) != 1 or get_value(lines, docks[0], "vesselPersistentId") != str(pid):
                raise LiveStatePatchError(
                    "windowRootParts: window %s has no ENDPOINT_AT_DOCK of vessel %d"
                    % (get_value(lines, window, "windowId"), pid))
            # The node stands below the window's own keys, so it goes first.
            for node, after, key in (
                    (docks[0], "vesselPersistentId", "rootPartUId"),
                    (window, "transferTargetPid", "endpointRootPartUId")):
                before = get_value(lines, node, key)
                if before is not None and before != root:
                    raise LiveStatePatchError(
                        "windowRootParts: window %s names root part %s, the vessel's is %s"
                        % (get_value(lines, window, "windowId"), before, root))
                if before is None:
                    at = next(i for i in range(node[0], node[1])
                              if lines[i].strip() == "%s = %d" % (after, pid))
                    indent = lines[at][:len(lines[at]) - len(lines[at].lstrip())]
                    lines.insert(at + 1, "%s%s = %s" % (indent, key, root))
        notes.append("pid=%d endpointRootPartUId=%s windows=%d" % (pid, root, len(windows)))
    return ("\r\n" if crlf else "\n").join(lines), notes


# ---------------------------------------------------------------------------
# The Tracking Station intro surface: `[fixture] trackingStationIntroDone = true`.
# ---------------------------------------------------------------------------

# WHY IT EXISTS. Stock's new-game intro (`SCENARIO name = ScenarioNewGameIntro`)
# carries `tsComplete = False` on most committed fixtures. Decompiled KSP 1.12.5:
# `TutorialScenario.Start` -> `ScenarioNewGameIntro.OnTutorialSetup` ->
# `TSTutorialSetup`, which (only while `tsComplete` is false) sets the control lock
# `intro_TS` on entering the Tracking Station. That lock holds TIMEWARP, so the
# M-A2 `WarpToUT` verb refuses any rate above 1x there (`warptout refused
# reason=warp-locked holders=intro_TS`). A lane whose subject is a high-rate warp IN
# the Tracking Station declares this key, and the stage step sets `tsComplete = True`
# in the staged copy: the state of a save whose player pressed the intro page's
# button (which sets exactly that field), with nothing else touched.
#
# WHEN THE OTHER TWO INTROS ARE ALREADY DONE the node is REMOVED instead: with
# kscComplete, editorComplete and tsComplete all true, `OnTutorialSetup` removes
# the scenario from the game and saves `persistent` from `Start` on the next Space
# Center / editor / Tracking Station entry. Leaving the node at three Trues would
# make that stock save fire in the middle of a lane (after a rewind, say); removing
# it stages stock's own end state directly. The module is created only for NEW
# games (KSPScenario options 2 | 8 | 32), so it does not come back.
#
# A save with NO ScenarioNewGameIntro node has no intro to run (stock adds it only
# to new games), so the patch is a recorded no-op there; a node with no
# `tsComplete` key, or several intro nodes, fails closed.
TS_INTRO_DONE_KEY = "trackingStationIntroDone"
_INTRO_SCENARIO_NAME = "ScenarioNewGameIntro"


def validate_ts_intro_done(fixture: Any) -> List[str]:
    """Validate `[fixture] trackingStationIntroDone`. Pure; pre-launch. The only
    accepted value is boolean `true`: `false` would be a declaration that does
    nothing, which a spec must omit instead."""
    if not isinstance(fixture, dict) or TS_INTRO_DONE_KEY not in fixture:
        return []
    value = fixture[TS_INTRO_DONE_KEY]
    if value is not True:
        return ["fixture.%s: %r must be `true` (omit the key otherwise)"
                % (TS_INTRO_DONE_KEY, value)]
    return []


def declared_ts_intro_done(fixture: Any) -> bool:
    """True when the spec declares the key `true`. Called after validation."""
    return isinstance(fixture, dict) and fixture.get(TS_INTRO_DONE_KEY) is True


def _intro_scenario_nodes(lines: List[str]) -> List[Tuple[int, int]]:
    out: List[Tuple[int, int]] = []
    game = find_node(lines, "GAME")
    if game is None:
        return out
    for node in child_nodes(lines, game, "SCENARIO"):
        if get_value(lines, node, "name") == _INTRO_SCENARIO_NAME:
            out.append(node)
    return out


def apply_ts_intro_done(text: str, declared: bool) -> Tuple[str, List[str]]:
    """Set `tsComplete = True` on the save's one ScenarioNewGameIntro node, or remove
    the node when kscComplete and editorComplete are already True (stock's own end
    state once all three intros are done). Pure.

    Returns (patchedText, notes). Not declared returns the text UNCHANGED. Fails
    closed on several intro nodes or an intro node without a `tsComplete` key."""
    if not declared:
        return text, []
    crlf = "\r\n" in text
    lines = text.replace("\r\n", "\n").split("\n")
    nodes = _intro_scenario_nodes(lines)
    if not nodes:
        return text, ["tsComplete absent (no %s node: stock adds it only to new games, "
                      "so no intro_TS lock); unchanged" % _INTRO_SCENARIO_NAME]
    if len(nodes) != 1:
        raise LiveStatePatchError(
            "trackingStationIntroDone: the save carries %d %s nodes, expected at most 1"
            % (len(nodes), _INTRO_SCENARIO_NAME))
    before = get_value(lines, nodes[0], "tsComplete")
    if before is None:
        raise LiveStatePatchError(
            "trackingStationIntroDone: the %s node carries no `tsComplete` key to rewrite"
            % _INTRO_SCENARIO_NAME)
    if (get_value(lines, nodes[0], "kscComplete") == "True"
            and get_value(lines, nodes[0], "editorComplete") == "True"):
        del lines[nodes[0][0]:nodes[0][1]]
        return (("\r\n" if crlf else "\n").join(lines),
                ["tsComplete %s->True; %s removed (all three intros complete: stock's "
                 "own end state)" % (before, _INTRO_SCENARIO_NAME)])
    if not set_value(lines, nodes[0], "tsComplete", "True"):
        raise LiveStatePatchError(
            "trackingStationIntroDone: `tsComplete` could not be rewritten")
    return (("\r\n" if crlf else "\n").join(lines),
            ["tsComplete %s->True" % before])


# ---------------------------------------------------------------------------
# The rewind point clock surface: `[fixture.rewindPointClock]`.
# ---------------------------------------------------------------------------

# WHY IT EXISTS. A Re-Fly loads its rewind point's own quicksave
# (`Parsek/RewindPoints/<rpId>.sfs`), whose FLIGHTSTATE `UT` is the clock the session
# starts at. How much later than the rewind point the session's marker is written
# depends on how long that load took, a few tenths of a second that no step controls.
# This surface moves the quicksave's clock later by a stated amount in the STAGED
# copy, so a lane can stand for a slower load every time:
#
#     [fixture.rewindPointClock]
#     rp           = "rp_404ea488f5ce40b6bd0bef9405f8c1d9"
#     laterSeconds = 1.25
#
# Only that one `UT` line moves: the vessels keep their orbits and epochs, so KSP
# puts them where they are at the later time, and the point's own `ut` in
# persistent.sfs is untouched. A plain `.sfs` only: a compressed point carries a
# checksum. Anything the bytes do not satisfy fails closed.
RP_CLOCK_KEY = "rewindPointClock"
RP_CLOCK_KEYS = ("rp", "laterSeconds")
RP_CLOCK_MAX_SECONDS = 5.0
_RP_ID_RE = _re.compile(r"rp_[0-9A-Za-z_]+")


def validate_rewind_point_clock(fixture: Any) -> List[str]:
    """Validate `[fixture.rewindPointClock]`. Pure; pre-launch."""
    if not isinstance(fixture, dict) or RP_CLOCK_KEY not in fixture:
        return []
    where = "fixture.%s" % RP_CLOCK_KEY
    entry = fixture[RP_CLOCK_KEY]
    if not isinstance(entry, dict):
        return ["%s: must be a table { rp = \"rp_...\", laterSeconds = <s> }" % where]
    errs: List[str] = []
    unknown = sorted(k for k in entry if k not in RP_CLOCK_KEYS)
    if unknown:
        errs.append("%s: unknown key(s) %s (accepted: %s)"
                    % (where, unknown, list(RP_CLOCK_KEYS)))
    rp = entry.get("rp")
    # The id becomes a file name, so it is matched whole.
    if not isinstance(rp, str) or _RP_ID_RE.fullmatch(rp) is None:
        errs.append("%s.rp: %r is not a rewind point id" % (where, rp))
    later = entry.get("laterSeconds")
    if not _is_number(later) or not 0 < later <= RP_CLOCK_MAX_SECONDS:
        errs.append("%s.laterSeconds: %r must be a number above 0 and at most %g"
                    % (where, later, RP_CLOCK_MAX_SECONDS))
    return errs


def declared_rewind_point_clock(fixture: Any) -> Optional[Tuple[str, float]]:
    """(rewind point id, seconds) or None. Called after validation."""
    if not isinstance(fixture, dict) or RP_CLOCK_KEY not in fixture:
        return None
    entry = fixture[RP_CLOCK_KEY]
    return entry["rp"], float(entry["laterSeconds"])


def apply_rewind_point_clock(text: str, later_seconds: float) -> Tuple[str, str]:
    """Move the FLIGHTSTATE `UT` of a rewind point quicksave later. Pure.

    Returns (patchedText, note)."""
    crlf = "\r\n" in text
    lines = text.replace("\r\n", "\n").split("\n")
    game = find_node(lines, "GAME")
    states = [] if game is None else child_nodes(lines, game, "FLIGHTSTATE")
    if len(states) != 1:
        raise LiveStatePatchError("%s: expected one GAME / FLIGHTSTATE node, found %d"
                                  % (RP_CLOCK_KEY, len(states)))
    before = get_value(lines, states[0], "UT")
    try:
        after = repr(float(before) + later_seconds)
    except (TypeError, ValueError):
        raise LiveStatePatchError("%s: FLIGHTSTATE carries no readable UT (%r)"
                                  % (RP_CLOCK_KEY, before))
    if not set_value(lines, states[0], "UT", after):
        raise LiveStatePatchError("%s: UT could not be rewritten" % RP_CLOCK_KEY)
    return ("\r\n" if crlf else "\n").join(lines), "UT %s->%s" % (before, after)


# ---------------------------------------------------------------------------
# The old damaged-point surface: `[[fixture.rewindPointDamage]]`.
# ---------------------------------------------------------------------------

# Two states of a rewind point that no step of this build can make, written into the
# STAGED copy (todo MISSING-MOD-DISABLES-REWIND-POINT):
#
#     [[fixture.rewindPointDamage]]
#     rp          = "rp_f4edbb9721bc43649a6c1727dca67b1e"
#     corrupted   = true                  # the lasting mark versions before 1.0.6 saved
#     missingPart = "mediumDishAntenna"   # rename that part, as if its mod were gone
#
# `corrupted` adds the mark to the point's POINT node in persistent.sfs. `missingPart`
# renames every ship part of that name in the point's own plain quicksave to
# `<name>.modgone`, a name no install has. Anything the bytes do not satisfy fails closed.
RP_DAMAGE_KEY = "rewindPointDamage"
RP_DAMAGE_KEYS = ("rp", "corrupted", "missingPart")
RP_MISSING_PART_SUFFIX = ".modgone"
_PART_NAME_RE = _re.compile(r"[0-9A-Za-z.\-]+")


def validate_rewind_point_damage(fixture: Any) -> List[str]:
    """Validate `[[fixture.rewindPointDamage]]`. Pure; pre-launch."""
    if not isinstance(fixture, dict) or RP_DAMAGE_KEY not in fixture:
        return []
    where = "fixture.%s" % RP_DAMAGE_KEY
    entries = fixture[RP_DAMAGE_KEY]
    if not isinstance(entries, list) or not entries:
        return ["%s: must be a list of tables { rp = \"rp_...\", corrupted = true, "
                "missingPart = \"<part>\" }" % where]
    errs: List[str] = []
    seen = set()
    for index, entry in enumerate(entries):
        at = "%s[%d]" % (where, index)
        if not isinstance(entry, dict):
            errs.append("%s: must be a table" % at)
            continue
        unknown = sorted(k for k in entry if k not in RP_DAMAGE_KEYS)
        if unknown:
            errs.append("%s: unknown key(s) %s (accepted: %s)"
                        % (at, unknown, list(RP_DAMAGE_KEYS)))
        rp = entry.get("rp")
        # The id becomes a file name, so it is matched whole.
        if not isinstance(rp, str) or _RP_ID_RE.fullmatch(rp) is None:
            errs.append("%s.rp: %r is not a rewind point id" % (at, rp))
        elif rp in seen:
            errs.append("%s.rp: %r is named twice" % (at, rp))
        else:
            seen.add(rp)
        if "corrupted" in entry and entry["corrupted"] is not True:
            errs.append("%s.corrupted: only `true` is accepted" % at)
        part = entry.get("missingPart")
        if "missingPart" in entry and (
                not isinstance(part, str) or _PART_NAME_RE.fullmatch(part) is None):
            errs.append("%s.missingPart: %r is not a part name" % (at, part))
        if "corrupted" not in entry and "missingPart" not in entry:
            errs.append("%s: names no damage (corrupted / missingPart)" % at)
    return errs


def declared_rewind_point_damage(fixture: Any) -> List[Dict]:
    """The declared entries, [] when absent. Called after validation."""
    if not isinstance(fixture, dict):
        return []
    return list(fixture.get(RP_DAMAGE_KEY) or [])


def apply_rewind_point_corrupted(text: str, rp_id: str) -> Tuple[str, str]:
    """Add `corrupted = True` to one POINT of ParsekScenario / REWIND_POINTS. Pure.

    Returns (patchedText, note)."""
    crlf = "\r\n" in text
    lines = text.replace("\r\n", "\n").split("\n")
    scenario = parsek_scenario_node(lines)
    lists = [] if scenario is None else child_nodes(lines, scenario, "REWIND_POINTS")
    points = [node for holder in lists for node in child_nodes(lines, holder, "POINT")
              if get_value(lines, node, "rewindPointId") == rp_id]
    if len(points) != 1:
        raise LiveStatePatchError("%s: expected one POINT %s in the save, found %d"
                                  % (RP_DAMAGE_KEY, rp_id, len(points)))
    node = points[0]
    if get_value(lines, node, "corrupted") is not None:
        raise LiveStatePatchError("%s: %s already carries a corrupted value"
                                  % (RP_DAMAGE_KEY, rp_id))
    at = next(i for i in range(node[0] + 2, node[1])
              if lines[i].strip().startswith("rewindPointId ="))
    indent = lines[at][:len(lines[at]) - len(lines[at].lstrip())]
    lines.insert(at + 1, "%scorrupted = True" % indent)
    return ("\r\n" if crlf else "\n").join(lines), "corrupted = True"


def apply_rewind_point_missing_part(text: str, part: str) -> Tuple[str, str]:
    """Rename every ship part called `part` in a rewind point quicksave. Pure.

    Returns (patchedText, note)."""
    crlf = "\r\n" in text
    lines = text.replace("\r\n", "\n").split("\n")
    state = flightstate_node(lines)
    renamed = 0
    if state is not None:
        for vessel in child_nodes(lines, state, "VESSEL"):
            for node in child_nodes(lines, vessel, "PART"):
                if get_value(lines, node, "name") == part:
                    set_value(lines, node, "name", part + RP_MISSING_PART_SUFFIX)
                    renamed += 1
    if renamed == 0:
        raise LiveStatePatchError("%s: no ship part '%s' in the rewind point quicksave"
                                  % (RP_DAMAGE_KEY, part))
    return (("\r\n" if crlf else "\n").join(lines),
            "part %s->%s%s x%d" % (part, part, RP_MISSING_PART_SUFFIX, renamed))


def _roster_kerbal_node(lines: List[str], kerbal: str) -> Tuple[int, int]:
    """The (single) ROSTER KERBAL span named ``kerbal``, re-read after a splice."""
    roster = find_node(lines, "ROSTER")
    for k in child_nodes(lines, roster, "KERBAL"):
        if get_value(lines, k, "name") == kerbal:
            return k
    raise LiveStatePatchError("crewInventory: kerbal %r vanished during the patch" % kerbal)


# ---------------------------------------------------------------------------
# The per-fixture inventory layout.
# ---------------------------------------------------------------------------

# THE CRAFT-AUTHORED INVENTORY LAYOUT, per fixture save name:
# (container index in FILE order, slotIndex, partName).
#
# It exists because a `DOCK_ENDPOINT_INVENTORY` snapshot records a `slotIndex`
# but NOT which `ModuleInventoryPart` the slot belongs to, so restoring one needs
# an external statement of where each part kind lives on that craft. The
# `rover-relay-c-recorded` row was DERIVED FROM THE BYTES OF TWO VESSELS
# INDEPENDENTLY (and corroborated on a third) rather than guessed - the full
# derivation, including why the obvious slot-index-only rule picks the WRONG
# station, is in `harness/tools/build_rover_relay_c_recorded.py`'s
# `CRAFT_AUTHORED_INVENTORY_LAYOUT` comment. THE BUILDER READS THIS TABLE; the
# constant there is an alias, so the derivation comment and the values it
# describes cannot drift apart.
#
# Keyed on the fixture's SAVE NAME (the `saveTemplate` leaf, which `run.py`
# already resolves as `runSaveName`), because that is the only identity both the
# build step and the stage step have in common.
INVENTORY_LAYOUTS: Dict[str, Tuple[Tuple[int, str, str], ...]] = {
    "rover-relay-c-recorded": (
        (0, "0", "evaChute"),
        (1, "0", "evaScienceKit"),
        (1, "1", "DeployedCentralStation"),
    ),
}

# The window snapshot nests STOREDPART three levels deeper than FLIGHTSTATE does
# (WINDOW / DOCK_ENDPOINT_INVENTORY / ITEM / STOREDPART_SNAPSHOT vs
# PART / MODULE / STOREDPARTS), so the lift strips exactly three tabs.
SNAPSHOT_INDENT_STRIP = "\t\t\t"
# The FLIGHTSTATE depth a `ModuleInventoryPart`'s own keys sit at.
MODULE_KEY_INDENT = "\t\t\t\t\t"


# ---------------------------------------------------------------------------
# Save-structure readers (shared with the builder).
# ---------------------------------------------------------------------------


def flightstate_node(lines: List[str]) -> Optional[Tuple[int, int]]:
    return find_node(lines, "FLIGHTSTATE")


def parsek_scenario_node(lines: List[str]) -> Optional[Tuple[int, int]]:
    i = 0
    while True:
        node = find_node(lines, "SCENARIO", i)
        if node is None:
            return None
        if get_value(lines, node, "name") == "ParsekScenario":
            return node
        i = node[1]


def flightstate_vessels(lines: List[str]) -> List[Tuple[str, str, Tuple[int, int]]]:
    """(name, persistentId, span) per FLIGHTSTATE DIRECT-child VESSEL, in file
    order - which is `activeVessel` index order."""
    fs = flightstate_node(lines)
    if fs is None:
        return []
    out = []
    for node in child_nodes(lines, fs, "VESSEL"):
        out.append((get_value(lines, node, "name"),
                    get_value(lines, node, "persistentId"),
                    node))
    return out


def route_windows(lines: List[str]) -> List[Tuple[int, int]]:
    """Every route-connection WINDOW node in the save, in file order.

    The walk is ParsekScenario -> RECORDING_TREE -> RECORDING ->
    ROUTE_CONNECTION_WINDOWS -> WINDOW, i.e. exactly the traversal
    `build_rover_relay_c_recorded._window_records` performs, so `windowIndex` in
    a spec means the same thing it means in the builder's `REPAIR_TARGETS`.
    `test_savepatch.py` asserts the two agree span-for-span on the committed
    fixture rather than trusting this comment."""
    scn = parsek_scenario_node(lines)
    if scn is None:
        return []
    out: List[Tuple[int, int]] = []
    for tree in child_nodes(lines, scn, "RECORDING_TREE"):
        for rec in child_nodes(lines, tree, "RECORDING"):
            for holder in child_nodes(lines, rec, "ROUTE_CONNECTION_WINDOWS"):
                out.extend(child_nodes(lines, holder, "WINDOW"))
    return out


def inventory_modules(lines: List[str],
                      vessel: Tuple[int, int]) -> List[Tuple[int, int]]:
    """Every `MODULE { name = ModuleInventoryPart }` inside ``vessel``, in FILE
    order. The order IS the container index the layout table keys on."""
    out = []
    for part in child_nodes(lines, vessel, "PART"):
        for module in child_nodes(lines, part, "MODULE"):
            if get_value(lines, module, "name") == "ModuleInventoryPart":
                out.append(module)
    return out


def dock_endpoint_stored_parts(
        lines: List[str], window: Tuple[int, int]) -> List[Tuple[str, str, List[str]]]:
    """(partName, slotIndex, STOREDPART lines) per `DOCK_ENDPOINT_INVENTORY` item.

    The lines are lifted VERBATIM out of the window's own
    `ITEM/STOREDPART_SNAPSHOT/STOREDPART` node and re-indented from the
    snapshot's depth to the FLIGHTSTATE depth (three tabs shallower). Nothing
    else is rewritten: the restored bytes are the RECORDED ones, inner
    `persistentId` included, which is what makes a restore auditable against the
    window it came from."""
    out: List[Tuple[str, str, List[str]]] = []
    for holder in child_nodes(lines, window, "DOCK_ENDPOINT_INVENTORY"):
        for item in child_nodes(lines, holder, "ITEM"):
            for snapshot in child_nodes(lines, item, "STOREDPART_SNAPSHOT"):
                for stored in child_nodes(lines, snapshot, "STOREDPART"):
                    block = []
                    for line in lines[stored[0]:stored[1]]:
                        if line.startswith(SNAPSHOT_INDENT_STRIP):
                            block.append(line[len(SNAPSHOT_INDENT_STRIP):])
                        elif line.strip() == "":
                            block.append(line)
                        else:
                            raise LiveStatePatchError(
                                "a STOREDPART_SNAPSHOT line is shallower than the "
                                "expected %d tabs and cannot be re-indented: %r"
                                % (len(SNAPSHOT_INDENT_STRIP), line))
                    out.append((get_value(lines, stored, "partName"),
                                get_value(lines, stored, "slotIndex"),
                                block))
    return out


def plan_container_entries(
        stored: Sequence[Tuple[str, str, List[str]]],
        layout: Sequence[Tuple[int, str, str]],
        where: str) -> Dict[int, List[Tuple[int, str, List[str]]]]:
    """containerIndex -> [(slotIndex, partName, STOREDPART lines)], slot-ascending.

    ``where`` names the source in every error (a window index for a restore).
    Both all-or-nothing checks below are deliberate: a snapshot the layout cannot
    address unambiguously must FAIL rather than be placed somewhere plausible."""
    by_part: Dict[str, Tuple[str, List[str]]] = {}
    for part_name, slot, block in stored:
        if part_name in by_part:
            raise LiveStatePatchError(
                "%s carries two %s items; the authored-layout table addresses "
                "one slot per part name, so this snapshot cannot be placed"
                % (where, part_name))
        by_part[part_name] = (slot, block)

    placement: Dict[int, List[Tuple[int, str, List[str]]]] = {}
    for container_index, slot, part_name in layout:
        if part_name not in by_part:
            raise LiveStatePatchError(
                "%s has no %s, which the authored layout places at container %d "
                "slot %s" % (where, part_name, container_index, slot))
        want_slot, block = by_part[part_name]
        if want_slot != slot:
            raise LiveStatePatchError(
                "%s's recorded %s sits at slotIndex %s, but the authored layout "
                "places it at %s - re-derive the layout"
                % (where, part_name, want_slot, slot))
        placement.setdefault(container_index, []).append(
            (int(slot), part_name, block))
    for entries in placement.values():
        entries.sort()
    return placement


def rewrite_container(lines: List[str], module: Tuple[int, int],
                      entries: Sequence[Tuple[int, str, List[str]]]) -> List[str]:
    """Replace one `ModuleInventoryPart`'s STOREDPARTS body and `inventory` CSV.

    ``entries`` is (slotIndex, partName, STOREDPART lines) in slot order. An
    EMPTY list produces the shape KSP itself writes for an empty container: an
    `inventory` key that is ABSENT rather than blank, and `STOREDPARTS { }`."""
    out = list(lines)

    holders = child_nodes(out, module, "STOREDPARTS")
    if len(holders) != 1:
        raise LiveStatePatchError(
            "a ModuleInventoryPart carries %d STOREDPARTS node(s), expected 1"
            % len(holders))
    body: List[str] = []
    for _slot, _part, block in entries:
        body.extend(block)
    start, end = holders[0]
    out[start + 2:end - 1] = body

    # The CSV is slot-ascending part names; KSP omits the key entirely when the
    # container is empty (measured on `rover-relay-c-recorded`'s own empty
    # container).
    csv_line = None
    if entries:
        csv_line = "%sinventory = %s" % (
            MODULE_KEY_INDENT, ",".join(part for _slot, part, _b in entries))

    # Re-resolve the module span after the body splice, then rewrite the key.
    module_start = module[0]
    module_end = module[1] + (len(body) - ((end - 1) - (start + 2)))

    # DEPTH-EXACT, and the `not ... + "\t"` half is load-bearing: a lifted
    # STOREDPART carries a whole nested PART whose own MODULEs each write
    # `stagingEnabled = True` at a DEEPER indent, and every one of those lines
    # also startswith the five-tab module indent. A prefix-only test therefore
    # anchors on the LAST of those and splices the `inventory` CSV into the
    # middle of a stored part. Measured: it did exactly that on rover B's empty
    # first container, the one case that takes the insert branch.
    def _at_module_depth(index: int) -> bool:
        return (out[index].startswith(MODULE_KEY_INDENT)
                and not out[index].startswith(MODULE_KEY_INDENT + "\t"))

    existing = None
    anchor = None
    for i in range(module_start, module_end):
        text = out[i].strip()
        if text.startswith("inventory = ") and _at_module_depth(i):
            existing = i
        if text.startswith("stagingEnabled = ") and _at_module_depth(i):
            anchor = i
    if anchor is None:
        raise LiveStatePatchError(
            "a ModuleInventoryPart has no stagingEnabled key to anchor the "
            "inventory CSV against")
    if existing is not None:
        if csv_line is None:
            del out[existing]
        else:
            out[existing] = csv_line
    elif csv_line is not None:
        out.insert(anchor + 1, csv_line)
    return out


# ---------------------------------------------------------------------------
# The `fill` applier's readers and the clone stamp.
# ---------------------------------------------------------------------------

# A `persistentId = <digits>` line at any depth. Used BOTH to census the values
# a save already carries and to count the ids inside a candidate template.
_PERSISTENT_ID_LINE = _re.compile(r"^\t*persistentId = ([0-9]+)\s*$")


def container_entries(lines: List[str],
                      module: Tuple[int, int]) -> List[Tuple[int, str, List[str]]]:
    """(slotIndex, partName, STOREDPART lines) per stored part in one container.

    IN FILE ORDER, which on a harvested save is NOT slot order - `C`'s first
    container in `rover-relay-c-recorded` is written slot 2 before slot 0 while
    its `inventory` CSV is slot-ascending. Callers that hand the result back to
    `rewrite_container` sort it themselves; the read does not reorder, so a
    caller can tell the two apart."""
    holders = child_nodes(lines, module, "STOREDPARTS")
    if len(holders) != 1:
        raise LiveStatePatchError(
            "a ModuleInventoryPart carries %d STOREDPARTS node(s), expected 1"
            % len(holders))
    out: List[Tuple[int, str, List[str]]] = []
    for stored in child_nodes(lines, holders[0], "STOREDPART"):
        raw = get_value(lines, stored, "slotIndex")
        try:
            slot = int(str(raw).strip())
        except (TypeError, ValueError):
            raise LiveStatePatchError(
                "a STOREDPART carries slotIndex %r, which is not an index" % (raw,))
        out.append((slot, get_value(lines, stored, "partName"),
                    list(lines[stored[0]:stored[1]])))
    return out


def find_stored_part_template(
        lines: List[str], vessel: Tuple[int, int],
        part_name: str) -> Optional[Tuple[str, List[str]]]:
    """(sourceDescription, STOREDPART lines) for the first template found, or None.

    THE ORDER IS THE CONTRACT and it goes from most to least local, so a fill
    clones the vessel's OWN copy of a part whenever it has one:

      1. this vessel's `ModuleInventoryPart` containers, in file order;
      2. any other FLIGHTSTATE vessel's, in file order;
      3. any route window's `DOCK_ENDPOINT_INVENTORY` snapshot, in window order
         (re-indented to FLIGHTSTATE depth by the same lift a restore uses).

    Tier 1 exists because a same-vessel clone is the one whose bytes are already
    known to load on THAT craft; tier 3 exists because a lane may want to fill
    with a part no live vessel still holds, and the recorded snapshots are the
    only other place in the save real `STOREDPART` bytes live."""
    for module in inventory_modules(lines, vessel):
        for slot, name, block in container_entries(lines, module):
            if name == part_name:
                return ("this vessel's own container (slot %d)" % slot, block)
    for vname, _vpid, span in flightstate_vessels(lines):
        if span == vessel:
            continue
        for module in inventory_modules(lines, span):
            for slot, name, block in container_entries(lines, module):
                if name == part_name:
                    return ("FLIGHTSTATE vessel %r (slot %d)" % (vname, slot),
                            block)
    for index, window in enumerate(route_windows(lines)):
        for name, slot, block in dock_endpoint_stored_parts(lines, window):
            if name == part_name:
                return ("window %d's DOCK_ENDPOINT_INVENTORY (slotIndex %s)"
                        % (index, slot), block)
    return None


def save_persistent_ids(lines: Sequence[str]) -> set:
    """Every `persistentId` value the save carries, as strings.

    WHOLE-FILE, not FLIGHTSTATE-only, and deliberately over-broad: the window
    snapshots repeat live ids by design, so a clone that dodged only the live
    ones could still be confused with a snapshot copy by a reader. Dodging every
    value in the file costs nothing and makes a clone's id unambiguous."""
    out = set()
    for line in lines:
        match = _PERSISTENT_ID_LINE.match(line)
        if match:
            out.add(match.group(1))
    return out


def stamp_clone(block: Sequence[str], slot: int,
                persistent_id: Optional[str]) -> List[str]:
    """A copy of ``block`` re-addressed to ``slot``, with a fresh nested pid.

    THE ONLY TWO AUTHORED BYTES. `slotIndex` is the placement; the nested PART's
    `persistentId` is the uniqueness the key exists for. `cid` is left alone on
    purpose - it is shared across every instance of a part kind in this save, so
    renumbering it would author a difference the bytes do not have."""
    out = list(block)
    node = find_node(out, "STOREDPART")
    if node is None or node != (0, len(out)):
        raise LiveStatePatchError(
            "a STOREDPART template does not span its own block, so it cannot be "
            "cloned (found %r for %d line(s))" % (node, len(out)))
    if not set_value(out, node, "slotIndex", str(slot)):
        raise LiveStatePatchError(
            "a STOREDPART template carries no slotIndex to re-address")
    if persistent_id is None:
        return out
    parts = child_nodes(out, node, "PART")
    if len(parts) != 1:
        raise LiveStatePatchError(
            "a STOREDPART template carries %d nested PART node(s), expected 1"
            % len(parts))
    if not set_value(out, parts[0], "persistentId", persistent_id):
        raise LiveStatePatchError(
            "a STOREDPART template's nested PART carries no persistentId to "
            "re-stamp")
    return out


def _template_persistent_id_count(block: Sequence[str]) -> int:
    return sum(1 for line in block if _PERSISTENT_ID_LINE.match(line))


def _next_persistent_id(taken: set, cursor: int) -> Tuple[str, int]:
    while str(cursor) in taken:
        cursor += 1
    return str(cursor), cursor + 1


def require_fill_template(lines: List[str], vessel: Tuple[int, int],
                          vessel_name: str,
                          part_name: str) -> Tuple[str, List[str]]:
    """`find_stored_part_template`, but a miss is a REFUSAL naming where it looked.

    RESOLVED BEFORE THE ENTRY'S `inventory` MODE RUNS, and that ordering is a
    decision rather than an accident: `inventory = "clear"` followed by
    `fill = { part = "evaChute" }` is a coherent declaration - empty the
    containers, then fill them with the part this fixture holds - and the clear
    has just deleted the only `evaChute` in the vessel. So the TEMPLATE is
    resolved against the state the entry INHERITED, while the FREE SLOTS are
    computed against the state the inventory mode LEFT, because that is what a
    fill is a statement about."""
    found = find_stored_part_template(lines, vessel, part_name)
    if found is None:
        raise LiveStatePatchError(
            "liveState: fill part=%r has no template in this save - no STOREDPART "
            "with that partName exists on vessel %r, on any other FLIGHTSTATE "
            "vessel, or in any route window's DOCK_ENDPOINT_INVENTORY. A fill "
            "clones RECORDED bytes and never authors a node."
            % (part_name, vessel_name))
    source, template = found
    ids_in_template = _template_persistent_id_count(template)
    if ids_in_template > 1:
        raise LiveStatePatchError(
            "liveState: fill part=%r's template (%s) carries %d persistentId "
            "lines; only the nested PART's is re-stamped, so a deeper one would "
            "be cloned verbatim and collide" % (part_name, source, ids_in_template))
    return source, template


def plan_fill(lines: List[str], vessel: Tuple[int, int], vessel_name: str,
              slots: int,
              templates: Sequence[Tuple[str, Sequence[str]]]) -> Tuple[List[List[Tuple[int, str, List[str]]]],
                                                List[str]]:
    """(perContainerEntries, addresses) for a fill. Pure.

    Raises rather than returning an empty plan: a `fill` that would place NOTHING
    is a spec error, never a quiet pass. Containers are walked in FILE order and
    free slots ascending inside each, which is the placement rule stated in one
    sentence. ``templates`` are the (partName, STOREDPART lines) dealt over them
    in turn."""
    part_name = ",".join(name for name, _block in templates)
    modules = inventory_modules(lines, vessel)
    if not modules:
        raise LiveStatePatchError(
            "liveState: vessel %r carries no ModuleInventoryPart, so fill "
            "part=%r cannot be applied" % (vessel_name, part_name))

    taken = save_persistent_ids(lines)
    cursor = FILL_CLONE_PERSISTENT_ID_BASE
    per_container: List[List[Tuple[int, str, List[str]]]] = []
    addresses: List[str] = []
    for container_index, module in enumerate(modules):
        entries = container_entries(lines, module)
        occupied = set()
        for slot, name, _block in entries:
            if slot < 0 or slot >= slots:
                raise LiveStatePatchError(
                    "liveState: vessel %r container %d holds %s at slotIndex %d, "
                    "but the declaration says slots=%d - the declared capacity is "
                    "wrong, and filling against it would leave real slots free"
                    % (vessel_name, container_index, name, slot, slots))
            if slot in occupied:
                raise LiveStatePatchError(
                    "liveState: vessel %r container %d holds two stored parts at "
                    "slotIndex %d; this save cannot be filled against"
                    % (vessel_name, container_index, slot))
            if not name:
                # A fill is the only mode that re-emits the container's EXISTING
                # entries through `rewrite_container`, so it is the only one whose
                # `inventory` CSV depends on their part names. A nameless stored
                # part would silently render as the string `None` in that CSV.
                raise LiveStatePatchError(
                    "liveState: vessel %r container %d holds a stored part at "
                    "slotIndex %d with no partName, so the rewritten inventory "
                    "CSV cannot name it" % (vessel_name, container_index, slot))
            occupied.add(slot)
        merged = list(entries)
        for slot in range(slots):
            if slot in occupied:
                continue
            name, template = templates[len(addresses) % len(templates)]
            new_id = None
            if _template_persistent_id_count(template):
                new_id, cursor = _next_persistent_id(taken, cursor)
                taken.add(new_id)
            merged.append((slot, name, stamp_clone(template, slot, new_id)))
            addresses.append("c%ds%d" % (container_index, slot))
        per_container.append(sorted(merged, key=lambda e: e[0]))

    if not addresses:
        raise LiveStatePatchError(
            "liveState: vessel %r has no free slot across %d container(s) of "
            "slots=%d, so fill part=%r would place nothing - a no-op declaration "
            "is a spec error, not a pass"
            % (vessel_name, len(modules), slots, part_name))
    return per_container, addresses


# ---------------------------------------------------------------------------
# The applier.
# ---------------------------------------------------------------------------


def format_amount(value: float) -> str:
    """Render a declared TOML amount the way the save writes one.

    An integral value prints WITHOUT a decimal point (`400`, not `400.0`),
    because that is the form KSP writes and the form every `amount =` line in
    the committed fixtures already carries; a fractional one prints with
    `repr`, which is Python's shortest round-tripping form and the closest
    analogue of the C# `"R"` the writer uses."""
    if isinstance(value, int) and not isinstance(value, bool):
        return str(value)
    if float(value).is_integer():
        return str(int(value))
    return repr(float(value))


def _resource_nodes(lines: List[str], vessel: Tuple[int, int],
                    resource: str) -> List[Tuple[int, int]]:
    out = []
    for part in child_nodes(lines, vessel, "PART"):
        for res in child_nodes(lines, part, "RESOURCE"):
            if get_value(lines, res, "name") == resource:
                out.append(res)
    return out


def _set_resource(lines: List[str], vessel: Tuple[int, int], vessel_name: str,
                  resource: str, amount: Any) -> Tuple[List[str], str]:
    """Set ``resource`` on ``vessel`` to ``amount``. Returns (lines, note).

    EXACTLY ONE matching RESOURCE node is required, and that is a decision
    rather than a limitation. On a multi-tank vessel "LiquidFuel = 100" has two
    defensible readings - 100 per tank, or 100 across the vessel - and a gate
    that reads the SUMMED stored amount would behave differently under each. A
    lane whose declared number can be read two ways is a lane whose tokens are
    not derivable, so the applier refuses and names the count; a fixture that
    needs the multi-tank form declares it per tank through `partResources`
    (`_set_part_resources`). The words "full" and "empty" read one way however
    many tanks there are, so they write every node (at least one is required)."""
    nodes = _resource_nodes(lines, vessel, resource)
    if amount in TANK_WORDS:
        if not nodes:
            raise LiveStatePatchError(
                "liveState: vessel %r carries no %s RESOURCE node to set %s"
                % (vessel_name, resource, amount))
        return lines, " ".join(
            _set_resource_node(lines, node, "vessel %r" % vessel_name, resource,
                               0.0 if amount == TANKS_EMPTY
                               else get_value(lines, node, "maxAmount"))
            for node in nodes)
    if len(nodes) != 1:
        raise LiveStatePatchError(
            "liveState: vessel %r carries %d %s RESOURCE node(s), expected "
            "exactly 1 - the patch would have to decide how to split %s across "
            "them" % (vessel_name, len(nodes), resource, format_amount(amount)))
    note = _set_resource_node(lines, nodes[0], "vessel %r" % vessel_name,
                              resource, amount)
    return lines, note


def _set_resource_node(lines: List[str], node: Tuple[int, int], owner: str,
                       resource: str, amount: float) -> str:
    """Rewrite one resolved RESOURCE node's `amount`. Returns the
    `<Resource> <before>-><after>` note. ``owner`` is the error-message subject
    (`vessel 'X'` or `vessel 'X' part 'Y'`), so both forms refuse in one voice."""
    raw_max = get_value(lines, node, "maxAmount")
    if raw_max is None:
        raise LiveStatePatchError(
            "liveState: %s's %s RESOURCE has no maxAmount to clamp "
            "against" % (owner, resource))
    try:
        max_amount = float(raw_max)
    except (TypeError, ValueError):
        raise LiveStatePatchError(
            "liveState: %s's %s RESOURCE has an unparseable maxAmount %r"
            % (owner, resource, raw_max))
    # Mirror of the validator's `>= 0` shape check, kept HERE as well because
    # the applier is also reachable without `validate_spec` in front of it (the
    # builder, a direct caller) and a negative `amount =` is a save KSP never
    # writes; both ends of the range are refused by the same function.
    if float(amount) < 0:
        raise LiveStatePatchError(
            "liveState: %s's %s = %s is negative - a spec error, not a "
            "clamp" % (owner, resource, format_amount(amount)))
    if float(amount) > max_amount:
        raise LiveStatePatchError(
            "liveState: %s's %s = %s exceeds maxAmount %s - a spec error, "
            "not a clamp: silently capping it would make every token the lane "
            "derives from that number wrong while the run stayed green"
            % (owner, resource, format_amount(amount), raw_max))
    before = get_value(lines, node, "amount")
    text = format_amount(amount)
    if not set_value(lines, node, "amount", text):
        raise LiveStatePatchError(
            "liveState: %s's %s RESOURCE has no amount to rewrite"
            % (owner, resource))
    return "%s %s->%s" % (resource, before, text)


def _check_part_resources_entry(entry: Dict, pid: str) -> None:
    """The applier-side copy of the validator's `partResources` ambiguity
    refusals, because the applier is reachable without `validate_spec` in front
    of it and each of these would otherwise resolve silently (one write winning,
    or a write discarded by the removal)."""
    items = entry.get(PART_RESOURCES_KEY)
    if not items:
        return
    if entry.get(REMOVE_KEY):
        raise LiveStatePatchError(
            "liveState: pid %s declares `%s` together with `%s = true` - the "
            "parts would be patched on a VESSEL node the entry deletes"
            % (pid, PART_RESOURCES_KEY, REMOVE_KEY))
    vessel_names = set(entry.get("resources") or {})
    seen_parts = set()
    for item in items:
        part = str(item.get("part"))
        if part in seen_parts:
            raise LiveStatePatchError(
                "liveState: pid %s names part %r twice in `%s`; one item per part"
                % (pid, part, PART_RESOURCES_KEY))
        seen_parts.add(part)
        both = sorted(n for n in (item.get("resources") or {}) if n in vessel_names)
        if both:
            raise LiveStatePatchError(
                "liveState: pid %s declares %s in both `resources` and `%s` "
                "(part %r) - ambiguous, the two forms would both write it"
                % (pid, ",".join(both), PART_RESOURCES_KEY, part))


def _set_part_resources(lines: List[str], vessel: Tuple[int, int],
                        vessel_name: str, part_name: str,
                        resources: Dict) -> Tuple[List[str], List[str]]:
    """Apply one `partResources` item. Returns (lines, notes), one
    `<part>/<Resource> <before>-><after>` note per resource, sorted by resource
    name so the harness log is deterministic regardless of TOML table order."""
    parts = [p for p in child_nodes(lines, vessel, "PART")
             if get_value(lines, p, "name") == part_name]
    if len(parts) != 1:
        raise LiveStatePatchError(
            "liveState: vessel %r carries %d PART node(s) named %r, expected "
            "exactly 1 - partResources addresses one part by its `name =`"
            % (vessel_name, len(parts), part_name))
    part = parts[0]
    owner = "vessel %r part %r" % (vessel_name, part_name)
    notes: List[str] = []
    for resource in sorted(resources):
        amount = resources[resource]
        nodes = [r for r in child_nodes(lines, part, "RESOURCE")
                 if get_value(lines, r, "name") == resource]
        if len(nodes) != 1:
            raise LiveStatePatchError(
                "liveState: %s carries %d %s RESOURCE node(s), expected exactly "
                "1 - the patch would have to decide where %s goes"
                % (owner, len(nodes), resource, format_amount(amount)))
        note = _set_resource_node(lines, nodes[0], owner, resource, amount)
        notes.append("%s/%s" % (part_name, note))
    return lines, notes


def _active_vessel_index(lines: List[str]) -> int:
    """The save's `activeVessel` index, or a raise when it cannot be read.

    Not optional: it is the ONLY thing that makes a removal safe to reason
    about, so a save that does not carry it is a save this module refuses to
    remove from rather than one it removes from hopefully."""
    fs = flightstate_node(lines)
    if fs is None:
        raise LiveStatePatchError(
            "liveState: the save carries no FLIGHTSTATE node, so no vessel can "
            "be removed from it")
    raw = get_value(lines, fs, "activeVessel")
    if raw is None:
        raise LiveStatePatchError(
            "liveState: FLIGHTSTATE carries no activeVessel index, so a removal "
            "cannot be proven not to re-point the focus")
    try:
        return int(raw.strip())
    except (AttributeError, ValueError):
        raise LiveStatePatchError(
            "liveState: FLIGHTSTATE's activeVessel is %r, which is not an index"
            % (raw,))


def _remove_vessel(lines: List[str], pid: str) -> Tuple[List[str], str]:
    """Delete the whole `VESSEL` node carrying ``pid``. Returns (lines, note).

    `activeVessel` is a positional index into the FLIGHTSTATE vessel list, and every
    token a lane derives is a statement about the scene that boots, so the focus must
    stay on the same craft: removing a vessel BEFORE the focused one decrements the
    index, removing one after it leaves the index alone, and removing the focused
    vessel itself is the one refusal (no index can name a craft that is gone)."""
    vessels = flightstate_vessels(lines)
    matches = [(i, name, span) for i, (name, vpid, span) in enumerate(vessels)
               if vpid == pid]
    if len(matches) != 1:
        raise LiveStatePatchError(
            "liveState: expected exactly one FLIGHTSTATE vessel with persistentId "
            "%s to remove, found %d" % (pid, len(matches)))
    index, vessel_name, span = matches[0]
    active = _active_vessel_index(lines)
    if index == active:
        raise LiveStatePatchError(
            "liveState: refusing to remove vessel %r at FLIGHTSTATE index %d - it "
            "is the focused vessel (activeVessel = %d), and no index names a craft "
            "that is gone" % (vessel_name, index, active))
    out = list(lines)
    del out[span[0]:span[1]]
    if index < active:
        # Keep the focus on the same craft: every vessel after the removed one
        # moved up by one, including the focused one.
        fs = flightstate_node(out)
        if fs is None or not set_value(out, fs, "activeVessel", str(active - 1)):
            raise LiveStatePatchError(
                "liveState: removed vessel %r before the focused one but could not "
                "re-point FLIGHTSTATE's activeVessel" % (vessel_name,))
        return out, "%s activeVessel=%d->%d" % (vessel_name, active, active - 1)
    return out, vessel_name


def _apply_inventory(lines: List[str], vessel: Tuple[int, int], vessel_name: str,
                     mode: str, layout: Optional[Sequence[Tuple[int, str, str]]],
                     save_name: str) -> Tuple[List[str], str]:
    kind, window_index = parse_inventory_mode(mode)
    if kind == INVENTORY_KEEP:
        return lines, INVENTORY_KEEP

    modules = inventory_modules(lines, vessel)
    if not modules:
        raise LiveStatePatchError(
            "liveState: vessel %r carries no ModuleInventoryPart, so "
            "inventory=%r cannot be applied" % (vessel_name, mode))

    if kind == INVENTORY_CLEAR:
        # Bottom-up so an earlier container's splice cannot invalidate a later
        # container's span.
        for module in reversed(modules):
            lines = rewrite_container(lines, module, [])
        return lines, "clear (%d container(s))" % len(modules)

    # restore-dock-endpoint:<N>
    if layout is None:
        raise LiveStatePatchError(
            "liveState: inventory=%r needs a craft-authored inventory layout and "
            "save %r has no row in savepatch.INVENTORY_LAYOUTS (known: %s)"
            % (mode, save_name, sorted(INVENTORY_LAYOUTS)))
    windows = route_windows(lines)
    if window_index >= len(windows):
        raise LiveStatePatchError(
            "liveState: inventory=%r names window %d but the save carries %d "
            "route-connection window(s)" % (mode, window_index, len(windows)))
    stored = dock_endpoint_stored_parts(lines, windows[window_index])
    placement = plan_container_entries(
        stored, layout, "window %d's DOCK_ENDPOINT_INVENTORY" % window_index)
    if len(placement) > len(modules):
        raise LiveStatePatchError(
            "liveState: vessel %r has %d inventory container(s) but the layout "
            "addresses %d" % (vessel_name, len(modules), len(placement)))
    for container_index, module in reversed(list(enumerate(modules))):
        lines = rewrite_container(lines, module, placement.get(container_index, []))
    return lines, "restore-dock-endpoint:%d (%d stored part(s))" % (
        window_index, len(stored))


def _apply_fill(lines: List[str], vessel: Tuple[int, int], vessel_name: str,
                fill: Dict, templates: Sequence[Tuple[str, Sequence[str]]],
                source: str) -> Tuple[List[str], str]:
    """Clone the named recorded STOREDPART(s) into every free slot. Returns
    (lines, note).

    RUNS AFTER the entry's `inventory` mode by construction (see
    `apply_live_state`), so `inventory = "clear"` + `fill` fills EVERY slot and
    `fill` alone fills only what the fixture left free. The order is fixed rather
    than arbitrary: `clear` and `restore-dock-endpoint` decide what is occupied,
    and a fill is a statement about what is left. The TEMPLATE, by contrast, was
    resolved BEFORE that mode ran - see `require_fill_template`."""
    part_name = str(fill.get("part"))
    slots = int(fill.get("slots"))
    per_container, addresses = plan_fill(
        lines, vessel, vessel_name, slots, templates)
    modules = inventory_modules(lines, vessel)
    # Bottom-up so an earlier container's splice cannot invalidate a later
    # container's span, exactly as `clear` and `restore-dock-endpoint` do.
    for container_index, module in reversed(list(enumerate(modules))):
        lines = rewrite_container(lines, module, per_container[container_index])
    return lines, "%s x%d slots=%d [%s] from %s" % (
        part_name, len(addresses), slots, ",".join(addresses), source)


def _set_situation(lines: List[str], vessel: Tuple[int, int], vessel_name: str,
                   target: str) -> Tuple[List[str], str]:
    """Rewrite the VESSEL node's own `sit` from PRELAUNCH to ``target``.

    Refuses (LiveStatePatchError) unless the vessel carries `sit = PRELAUNCH` and
    `landed = True` at its own depth: the patch only ends a rollout's PRELAUNCH,
    it never moves a vessel off the surface or lands a flying one."""
    current = get_value(lines, vessel, "sit")
    landed = get_value(lines, vessel, "landed")
    if current != SITUATION_SOURCE or (landed or "").strip() != "True":
        raise LiveStatePatchError(
            "liveState: situation=%s on vessel %r needs sit = %s and landed = True, "
            "found sit = %s landed = %s"
            % (target, vessel_name, SITUATION_SOURCE, current, landed))
    out = list(lines)
    if not set_value(out, vessel, "sit", target):
        raise LiveStatePatchError(
            "liveState: could not rewrite sit on vessel %r" % (vessel_name,))
    return out, "%s->%s" % (current, target)


def _set_vessel_type(lines: List[str], vessel: Tuple[int, int], vessel_name: str,
                     target: str) -> Tuple[List[str], str]:
    """Rewrite the VESSEL node's own `type` to ``target``.

    Refuses (LiveStatePatchError) when the vessel carries no `type` line at its own
    depth or already carries ``target``: the declaration would patch nothing."""
    current = get_value(lines, vessel, "type")
    if current is None:
        raise LiveStatePatchError(
            "liveState: vesselType=%s on vessel %r found no type line"
            % (target, vessel_name))
    if current.strip() == target:
        raise LiveStatePatchError(
            "liveState: vesselType=%s on vessel %r patches nothing, it already "
            "carries type = %s" % (target, vessel_name, current.strip()))
    out = list(lines)
    if not set_value(out, vessel, "type", target):
        raise LiveStatePatchError(
            "liveState: could not rewrite type on vessel %r" % (vessel_name,))
    return out, "%s->%s" % (current.strip(), target)


def _add_tank(lines: List[str], vessel: Tuple[int, int], vessel_name: str,
              item: Dict) -> Tuple[List[str], str]:
    """Apply one `addTanks` item: a RESOURCE node, in the form KSP writes, before the end
    of the part. Returns (lines, note)."""
    part_name, resource = str(item.get("part")), str(item.get("resource"))
    owner = "vessel %r part %r" % (vessel_name, part_name)
    problem = _add_tanks_problem(item)
    if problem:
        raise LiveStatePatchError("liveState: %s's new %s tank: %s"
                                  % (owner, resource, problem))
    parts = [p for p in child_nodes(lines, vessel, "PART")
             if get_value(lines, p, "name") == part_name]
    if len(parts) != 1:
        raise LiveStatePatchError(
            "liveState: vessel %r carries %d PART node(s) named %r, expected exactly 1 - "
            "%s addresses one part by its `name =`"
            % (vessel_name, len(parts), part_name, ADD_TANKS_KEY))
    part = parts[0]
    if any(get_value(lines, r, "name") == resource
           for r in child_nodes(lines, part, "RESOURCE")):
        raise LiveStatePatchError(
            "liveState: %s already has %s; set it with `%s`"
            % (owner, resource, PART_RESOURCES_KEY))
    # The part's closing brace, one tab short of its values.
    close = part[1] - 1
    while lines[close].strip() != "}":
        close -= 1
    tab = lines[close][:lines[close].index("}")] + "\t"
    body = ["name = " + resource, "amount = " + format_amount(item["amount"]),
            "maxAmount = " + format_amount(item["maxAmount"]), "flowState = True",
            "isTweakable = True", "hideFlow = False", "isVisible = True", "flowMode = Both"]
    node = [tab + "RESOURCE", tab + "{"] + [tab + "\t" + b for b in body] + [tab + "}"]
    return (lines[:close] + node + lines[close:],
            "%s/%s none->%s" % (part_name, resource, format_amount(item["amount"])))


def apply_live_state(text: str, entries: Sequence[Dict],
                     save_name: str = "") -> Tuple[str, List[str]]:
    """Apply every declared liveState entry to a save's text. Pure.

    Returns (patchedText, notes) where each note is the one-line
    `pid=... resources=... inventory=...` summary `run.py` logs. An empty
    ``entries`` returns the text UNCHANGED and no notes, so a spec that declares
    nothing is byte-identical to one authored before this mechanism existed.

    Entries are applied one at a time and each RE-RESOLVES the FLIGHTSTATE span
    from scratch, so a container splice under one vessel cannot corrupt the next
    vessel's addressing regardless of file order."""
    if not entries:
        return text, []

    crlf = "\r\n" in text
    lines = text.replace("\r\n", "\n").split("\n")
    layout = INVENTORY_LAYOUTS.get(save_name)
    notes: List[str] = []

    for entry in entries:
        pid = str(entry.get("pid"))
        matches = [(name, span) for name, vpid, span in flightstate_vessels(lines)
                   if vpid == pid]
        if len(matches) != 1:
            raise LiveStatePatchError(
                "liveState: expected exactly one FLIGHTSTATE vessel with "
                "persistentId %s, found %d" % (pid, len(matches)))
        vessel_name, span = matches[0]
        _check_part_resources_entry(entry, pid)

        if entry.get(REMOVE_KEY):
            # Whole-node deletion, so nothing below applies: the validator
            # already refuses `remove` alongside every patch key, and
            # the next entry re-resolves its own span from the shortened text.
            lines, removed_name = _remove_vessel(lines, pid)
            notes.append("pid=%s name=%s removed=1" % (pid, removed_name))
            continue

        resource_notes: List[str] = []
        # Sorted so the note (and therefore the harness log) is deterministic
        # regardless of TOML table order.
        for resource in sorted(entry.get("resources") or {}):
            amount = entry["resources"][resource]
            # Re-resolve the vessel span before each write: a resource rewrite
            # is in-place (no line count change), but re-resolving costs nothing
            # and removes the invariant from the reader's head.
            span = [s for n, vpid, s in flightstate_vessels(lines) if vpid == pid][0]
            lines, note = _set_resource(lines, span, vessel_name, resource, amount)
            resource_notes.append(note)
        # Per-part writes after the per-vessel ones, in declaration order; the
        # two never name the same resource (`_check_part_resources_entry`).
        for item in entry.get(PART_RESOURCES_KEY) or []:
            span = [s for n, vpid, s in flightstate_vessels(lines) if vpid == pid][0]
            lines, part_notes = _set_part_resources(
                lines, span, vessel_name, str(item.get("part")),
                item.get("resources") or {})
            resource_notes.extend(part_notes)
        for item in entry.get(ADD_TANKS_KEY) or []:
            span = [s for n, vpid, s in flightstate_vessels(lines) if vpid == pid][0]
            lines, note = _add_tank(lines, span, vessel_name, item)
            resource_notes.append(note)

        # The fill's TEMPLATE is resolved HERE, before the inventory mode - a
        # `clear` would otherwise delete the very stored part the fill names.
        # See `require_fill_template`.
        fill = entry.get(FILL_KEY)
        fill_templates: List[Tuple[str, Sequence[str]]] = []
        fill_source = ""
        if fill:
            span = [s for n, vpid, s in flightstate_vessels(lines)
                    if vpid == pid][0]
            for part_name in str(fill.get("part")).split(","):
                source, block = require_fill_template(
                    lines, span, vessel_name, part_name)
                fill_source += (", " if fill_source else "") + source
                fill_templates.append((part_name, block))

        mode = entry.get("inventory", INVENTORY_KEEP)
        span = [s for n, vpid, s in flightstate_vessels(lines) if vpid == pid][0]
        lines, inv_note = _apply_inventory(lines, span, vessel_name, mode,
                                           layout, save_name)

        note = ("pid=%s name=%s resources=[%s] inventory=%s"
                % (pid, vessel_name,
                   ",".join(resource_notes) if resource_notes else "-",
                   inv_note))

        # `situation` is APPENDED only when declared, like `fill`, so a note
        # authored before the key existed reads exactly as it did.
        if entry.get(SITUATION_KEY):
            span = [s for n, vpid, s in flightstate_vessels(lines)
                    if vpid == pid][0]
            lines, sit_note = _set_situation(lines, span, vessel_name,
                                             entry[SITUATION_KEY])
            note = "%s situation=%s" % (note, sit_note)

        # `vesselType` likewise appended only when declared.
        if entry.get(VESSEL_TYPE_KEY):
            span = [s for n, vpid, s in flightstate_vessels(lines)
                    if vpid == pid][0]
            lines, type_note = _set_vessel_type(lines, span, vessel_name,
                                                entry[VESSEL_TYPE_KEY])
            note = "%s vesselType=%s" % (note, type_note)

        # `fill` LAST, and the segment is APPENDED only when the key is declared:
        # every note a spec authored before this key existed must read exactly as
        # it did, so an absent `fill` adds no field rather than a `fill=-` one.
        if fill:
            span = [s for n, vpid, s in flightstate_vessels(lines)
                    if vpid == pid][0]
            lines, fill_note = _apply_fill(lines, span, vessel_name, fill,
                                           fill_templates, fill_source)
            note = "%s fill=%s" % (note, fill_note)

        notes.append(note)

    return ("\r\n" if crlf else "\n").join(lines), notes
