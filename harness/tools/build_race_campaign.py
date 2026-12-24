"""Write the race campaign's specs and ladder from its schedule (multiplayer T-50).

    cd harness && python tools/build_race_campaign.py            # write what changed
    cd harness && python tools/build_race_campaign.py --check    # exit 1 when a file is old

Reads every ``campaigns/schedules/*.toml`` and the CS specs they name. The rules are
``lib/racecampaign.py``'s; ``lib/test_race_campaign.py`` holds the committed files to them.
Contract: harness/README.md, "The race campaign".
"""

from __future__ import annotations

import argparse
import os
import sys
import tomllib
from typing import Dict, List, Optional

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
sys.path.insert(0, os.path.join(HARNESS_ROOT, "lib"))

import campaign  # noqa: E402
import racecampaign  # noqa: E402


def _load(*parts: str) -> Dict:
    with open(os.path.join(HARNESS_ROOT, *parts), "rb") as fh:
        return tomllib.load(fh)


def schedule_names() -> List[str]:
    folder = os.path.join(HARNESS_ROOT, campaign.LADDERS_DIRNAME, racecampaign.SCHEDULES_DIRNAME)
    return sorted(n[:-5] for n in os.listdir(folder) if n.endswith(".toml"))


def generated(name: str) -> Dict[str, str]:
    """The files of one schedule as they should be, by path under ``harness/``."""
    table = _load(campaign.LADDERS_DIRNAME, racecampaign.SCHEDULES_DIRNAME, name + ".toml")
    ids = {s for lane in table.get("lane", []) for s in lane.get("from", [])}
    specs = {i: _load("scenarios", i + ".toml") for i in sorted(ids)
             if os.path.isfile(os.path.join(HARNESS_ROOT, "scenarios", i + ".toml"))}
    schedule = racecampaign.parse_schedule(table, specs)
    if schedule.name != name:
        raise racecampaign.ScheduleError("%s.toml names itself %r" % (name, schedule.name))
    return racecampaign.generate(schedule, specs, _load("fixtures", "shared-ships.toml")["ships"])


def committed(path: str) -> Optional[str]:
    try:
        with open(os.path.join(HARNESS_ROOT, *path.split("/")), encoding="utf-8", newline="") as fh:
            return fh.read().replace("\r\n", "\n")
    except FileNotFoundError:
        return None


def main(argv: Optional[List[str]] = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    parser.add_argument("--check", action="store_true", help="write nothing, exit 1 on a difference")
    args = parser.parse_args(argv)
    old = 0
    for name in schedule_names():
        try:
            files = generated(name)
        except racecampaign.ScheduleError as exc:
            print("schedule %s refused: %s" % (name, exc))
            return 2
        for path, text in files.items():
            if committed(path) == text:
                continue
            old += 1
            print("%s %s" % ("old:" if args.check else "written:", path))
            if not args.check:
                with open(os.path.join(HARNESS_ROOT, *path.split("/")), "w", encoding="utf-8",
                          newline="\n") as fh:
                    fh.write(text)
    print("%d file(s) %s" % (old, "differ" if args.check else "written"))
    return 1 if args.check and old else 0


if __name__ == "__main__":
    sys.exit(main())
