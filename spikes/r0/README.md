# R0 spikes S0 (what was left) and S6 (branch `mp/spike-s6`, never merged)

Run sheet: [`S6-RUN.md`](S6-RUN.md). This branch carries the S0 host and the S6 code on top of
R1-10 (`142beeee2`), whose create code S6 calls.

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

All in `Source/Parsek/InGameTests/Spikes/S6/`.

| File | What it is |
|---|---|
| `SpikeS6.cs` | arming, and the host that takes `MainMenu.newGameBtn.onTap` and keeps stock's callback |
| `SpikeS6Window.cs`, `SpikeS6Flow.cs` (pure) | the prototype: Start New, Multiplayer, Create (two pages), Join, Continue |
| `SpikeS6Difficulty.cs` | stock's difficulty panel opened from the page; the 43 values before and after |
| `SpikeS6Ui.cs`, `SpikeS6Keys.cs` | clicks by raycast, arrow keys, Enter, Escape and paste without a hand on the PC |
| `SpikeS6Skin.cs` | step (g): stock's skin copied into an IMGUI skin, beside a stock window |
| `SpikeS6Content.cs`, `SpikeS6Cfg.cs`, `SpikeS6ContentDump.cs` | step (f): the content table dump |
| `SpikeS6Tests.cs` | the questions: categories `SpikeS6Window`, `SpikeS6Create`, `SpikeS6Content`, `SpikeS6RnD`, `SpikeS6SkinFlight` |

Lanes: `SPIKE-S0-UNARMED`, `SPIKE-S6-WINDOW`, `SPIKE-S6-WINDOW-1080`, `SPIKE-S6-CREATE`,
`SPIKE-S6-CONTENT`. Tools: `S6/run_s6.py` flies them, `S6/summarize_s6.py` writes the answer
table, `S6/content_diff.py` compares content dumps. xUnit: `Parsek.Tests.Spikes.*`.

## Rules that still hold on this branch

- Build the spike DLL with `-p:SkipKspDeploy=true` from the worktree root
  (`dotnet build Source\Parsek\Parsek.csproj -c Debug -p:SkipKspDeploy=true`); a build
  started in `Source\Parsek` deploys to the dev install.
- Never write into the repo tree or the umbrella root: raw output goes to
  `<umbrella>/logs/spikes/<Sx>/<YYYY-MM-DD>/`.
- Never delete recursively through a junction.
