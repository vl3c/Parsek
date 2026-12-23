# R0 spike S9 (branch `mp/spike-s9`, never merged)

Run sheet: [`S9-RUN.md`](S9-RUN.md). Report draft: [`S9/REPORT-DRAFT.md`](S9/REPORT-DRAFT.md).
The branch is never merged and never opened as a pull request. Its product is the report, landed
on `multiplayer` as `docs/dev/research/mp-spike-S9-<YYYY-MM-DD>/README.md` by a docs-only pull
request from a fresh worktree.

| what | where |
|---|---|
| the host: reads `PARSEK_SPIKE` once, inert when it is unset | `Source/Parsek/InGameTests/Spikes/SpikeArming.cs` |
| the hooks and the poll (log only) | `.../Spikes/S9/SpikeS9Hooks.cs`, `SpikeS9Cheats.cs` |
| the press table with the expected counts (pure) | `.../Spikes/S9/SpikeS9Table.cs` |
| the counting (pure) | `.../Spikes/S9/SpikeS9Tally.cs` |
| the presses through stock's window | `.../Spikes/S9/SpikeS9Driver.cs`, `SpikeS9Tests.cs` |
| unit tests, with the lanes' log contracts | `Source/Parsek.Tests/Spikes/` |
| lanes | `harness/scenarios/SPIKE-S9-*.toml` |
| flying and reading | `spikes/r0/S9/run_s9.py`, `summarize_s9.py` |

Rules: a spike patch class never carries `[HarmonyPatch]`; build with `-p:SkipKspDeploy=true`; raw
output goes to `<umbrella>/logs/spikes/S9/<date>/`, never into the repo, which is public.
