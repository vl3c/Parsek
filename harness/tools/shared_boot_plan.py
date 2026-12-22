"""Print which lanes may share a KSP boot, why the others may not, and the boots saved.

    python tools/shared_boot_plan.py [--per-boot N] [--tier T] [--list] [--json]

Reads the committed scenario specs only (lib/sharedboot.py decides); flies nothing.
"""

import argparse
import collections
import json
import os
import sys
import tomllib

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(HARNESS_ROOT, "lib"))

import sharedboot  # noqa: E402

# Measured December 2026 on the PC (docs/dev/plans/plan-harness-shared-boot.md section 2).
BOOT_SECONDS = 27.0
LANE_CHANGE_SECONDS = 2.0


def load_specs(scenarios_dir):
    specs = []
    for name in sorted(os.listdir(scenarios_dir)):
        if name.endswith(".toml"):
            with open(os.path.join(scenarios_dir, name), "rb") as fh:
                specs.append(tomllib.load(fh))
    return specs


def build_plan(specs, per_boot):
    reasons = collections.Counter()
    groups = collections.OrderedDict()
    for spec in specs:
        reason = sharedboot.ineligible_reason(spec)
        if reason:
            reasons[reason] += 1
        else:
            groups.setdefault(sharedboot.boot_key(spec), []).append(spec["id"])
    eligible = sum(len(g) for g in groups.values())
    boots = sharedboot.boots_needed((len(g) for g in groups.values()), per_boot)
    saved = eligible - boots
    return {
        "lanes": len(specs), "eligible": eligible, "perBoot": per_boot, "boots": boots,
        "bootsSaved": saved,
        "hoursSaved": round(saved * (BOOT_SECONDS - LANE_CHANGE_SECONDS) / 3600.0, 2),
        "reasons": dict(reasons.most_common()),
        "groups": [{"profile": k[0], "screenResolution": k[2], "kspSettings": dict(k[3]),
                    "lanes": v} for k, v in groups.items()],
    }


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--per-boot", type=int, default=sharedboot.DEFAULT_LANES_PER_BOOT)
    parser.add_argument("--tier")
    parser.add_argument("--list", action="store_true", help="print every eligible lane id")
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args(argv)
    if args.per_boot < 1:
        parser.error("--per-boot must be at least 1")
    specs = load_specs(os.path.join(HARNESS_ROOT, "scenarios"))
    if args.tier:
        specs = [s for s in specs if s.get("tier") == args.tier]
    plan = build_plan(specs, args.per_boot)
    if args.json:
        print(json.dumps(plan, indent=2))
        return 0
    print("lanes %(lanes)d, may share %(eligible)d in %(boots)d boots of at most %(perBoot)d: "
          "%(bootsSaved)d boots saved, about %(hoursSaved).1f h" % plan)
    for group in plan["groups"]:
        print("  %-16s %4d lanes  screen=%s settings=%s"
              % (group["profile"], len(group["lanes"]), group["screenResolution"] or "-",
                 group["kspSettings"] or "-"))
        if args.list:
            for lane in group["lanes"]:
                print("      " + lane)
    print("flies alone:")
    for reason, count in plan["reasons"].items():
        print("  %4d  %s" % (count, reason))
    return 0


if __name__ == "__main__":
    sys.exit(main())
