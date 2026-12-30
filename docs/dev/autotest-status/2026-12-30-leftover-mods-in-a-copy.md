# A copy that still holds a mod its profile no longer names is refused

No new lane, nothing flown: unit tests over a temp umbrella only.

- **What happened.** `provision.py` places what a profile names and touched nothing else, so a mod taken
  out of a profile stayed in every copy made before. `modded-scrapyard` still loaded ProbesBeforeCrew and
  CommunityTechTree from its first set-up, and PP-170 was INVALID twice (`2026-12-29_2341`, `_2349_a2`).
- **Now** a provision refuses such a copy (`EC-17`) before it writes to the game, and names each mod. It
  deletes nothing. Rules: `../design-autotest-stack-setup.md`, "EC-17".
- **To look over every copy:** `cd harness && python provision/provision.py --check-leftovers`. It reads
  only and may run beside flights. Copies whose profile is on another branch are named as not checked.
- **Not caught:** a copy that is flown without being provisioned again.
