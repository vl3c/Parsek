# A multiplayer save in a KSP without Parsek

Owner's request of 2026-12-28: "Open a multiplayer save in a KSP without Parsek. Stock should refuse it; the automatic flights cannot check
this." Done the same day, 23:22 to 23:24, in the leased `stock-tree` copy: refused in the main menu, at the Space Center and in flight, and no save
file changed; the same kind of save without the lock opened. The table is in `docs/dev/research/race-save-lock-2026-12-27.md`.

It is a tool and not a lane, because every lane is driven through Parsek:

- `provision.py --profile stock-tree --lease --without-parsek` provisions the copy and takes Parsek's DLL out of it; the next plain
  `provision.py --lease` puts it back. A copy without it is marked incomplete, so no lane flies there meanwhile.
- `tools/save_without_parsek.py --save <folder> --out <folder>` starts that copy with a small test plugin (`provision/probes/SaveLockProbe`),
  which clicks stock's own windows, photographs them and quits, and compares every file of the save before and after. Exit 0 is refused and
  unchanged, with stock's own refusal seen at every way in; a window that never came is no answer.
- `provision/test_without_parsek.py` holds the rules of both without a game.

The unit side is lane `RACE-42-saves-need-parsek`, which runs stock's code with Parsek's readers off.
