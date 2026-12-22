# R0 spikes S4a, S4b, S5 (branch `mp/spike-s4-s5`, never merged)

Run sheet: [`S4-S5-RUN.md`](S4-S5-RUN.md). This branch carries the S0 host and the S4a, S4b and S5
code on today's base; the other spikes stay on `spike/mp-r0`, where the rest of this file comes from.

Throwaway experiments that answer the R0 design questions of the multiplayer plan
(`docs/dev/plans/multiplayer/r0-spikes.md`). The branch is
never merged and never opened as a pull request. Each spike's product is a report
in `docs/dev/research/mp-spike-<Sx>-<YYYY-MM-DD>/README.md`, landed on `multiplayer`
through a docs-only pull request from a fresh worktree (template: plan section 6.4).

## The host (S0)

- `Source/Parsek/InGameTests/Spikes/SpikeArming.cs`
  - `SpikeHost`: a `[KSPAddon(Startup.Instantly, true)]` addon that reads `PARSEK_SPIKE`
    once (a comma list, `S4a,S9`; ids match case-insensitively, a prefix never matches).
    Unset or empty: no log line, no Harmony instance, no patch; the DLL behaves as
    `multiplayer`. Armed: logs `[Parsek][INFO][Spike] armed: <list> build=PARSEK-SPIKE-R0`,
    warns once per armed id that no registration names, applies each armed spike's
    patches through the Harmony id `com.parsek.spike`, and ends with one
    `patch summary:` line. `SpikeHost.IsArmed("S4a")` tells a spike's in-game test
    whether its id is armed in this process.
  - `SpikeRegistry.All`: the one list. A spike adds ONE line,
    `new SpikeRegistration("<id>", <Type>.Apply),` where `Apply(Harmony h)` calls
    `h.Patch(...)` by hand. A spike patch class never carries `[HarmonyPatch]`
    (`ParsekHarmony` would apply it in every session); the xUnit cell
    `SpikeArmingTests.NoSpikeType_CarriesHarmonyPatchAttribute` reds when one does.
  - `SpikeArming.SpikeTag("S4a")` is the log tag `Spike.S4a`; every measurement is one
    `ParsekLog` line on that tag plus one CSV row.
- `Source/Parsek/InGameTests/Spikes/SpikeCsv.cs`: rows to
  `<KSP root>/parsek-spike/<Sx>/<name>.csv`, invariant culture (`1.5`, never `1,5`),
  RFC 4180 quoting, header written only into a new or empty file.
  `SpikeCsv.AppendRow(id, name, header, fields...)` for one-shot rows,
  `using (var w = SpikeCsv.Open(id, name, header...)) w.WriteRow(...)` for per-frame rows.
  After a session the owner copies `<instance>/parsek-spike/<Sx>/` to
  `<umbrella>/logs/spikes/<Sx>/<YYYY-MM-DD>/`.
- xUnit: `Source/Parsek.Tests/Spikes/SpikeArmingTests.cs` (classes `SpikeArmingTests`,
  `SpikeCsvTests`). Cloud: `scripts/cloud-test.sh -class Parsek.Tests.Spikes.SpikeArmingTests -class Parsek.Tests.Spikes.SpikeCsvTests`.
- `spikes/r0/s0_check.py`: read-only checks (deployed DLL markers
  and hash, link listing that never walks a junction, tree sizes, the proof-session log
  checks). `python spikes/r0/s0_check.py --selftest`.

## Entry points on this branch

| Spike | Code (`Source/Parsek/InGameTests/Spikes/`) | Categories | Lanes (`harness/scenarios/`) |
|-------|------|------------|-------|
| S4a | `S4/SpikeS4Probe.cs`, `S4/SpikeS4EventOrder.cs`, `S4/SpikeS4ProbeTests.cs`, `S4/SpikeS4Format.cs` (pure) | `SpikeS4`, `SpikeS4aFlight`, `SpikeS4aTurnBack`, `SpikeS4aResume` | `SPIKE-S4A-WAYS` |
| S4b | `S4/SpikeS4Move.cs`, `S4/SpikeS4MoveChecks.cs`, `S4/SpikeS4MoveTests.cs`, `S4/SpikeS4Math.cs` (pure) | `SpikeS4b*` | `SPIKE-S4B-SITE1`, `-SITES23`, `-LIVE` |
| S5 | `S5/SpikeS5Scenery.cs`, `S5/SpikeS5Tests.cs`, `S5/SpikeS5Policy.cs` (pure) | `SpikeS5*` | `SPIKE-S5-COPIES`, `-HEIGHTS`, `-HEIGHTS-MINIMAL` |

`SpikeCheck.cs` writes every answer; `S4/run_s4_s5.py` flies the lanes and `S4/summarize_checks.py`
prints the answer table. xUnit: `Parsek.Tests.Spikes.*`. The lanes use a leased `stock-tree` or
`stock-minimal` copy, not the `spike-r0` instances of the old branch.

## Rules that still hold on this branch

- Build the spike DLL with `-p:SkipKspDeploy=true` from the worktree root
  (`dotnet build Source\Parsek\Parsek.csproj -c Debug -p:SkipKspDeploy=true`); a build
  started in `Source\Parsek` deploys to the dev install.
- Never write into the repo tree or the umbrella root: raw output goes to
  `<umbrella>/logs/spikes/<Sx>/<YYYY-MM-DD>/`.
- Never delete recursively through a junction.
