# Design: Automation Stack Setup Script (Module M-A6)

Status: DRAFT (2026-07-11). Module M-A6 of the Automated Testing Plan
(`docs/dev/automated-testing-plan.md`, sections 2, 10, 11b, 12). Ops/tooling
module: the Data Model section describes manifest and profile FILE FORMATS
rather than in-game structs. Follows the house design-doc template
(`docs/dev/design-doc-template.md`) adapted for a provisioning tool.

This doc records verified ground truth (the kRPC tag/flag audit, the
KRPC.MechJeb pairing, the dev-install inventory) inline as the authority for
the setup script. Where a fact could only be confirmed by downloading a
release artifact at install time, it is marked OPEN with the exact command.

## Implementation Status (v1)

v1 shipped the `--dry-run` PLANNER and the pure decision library
(`harness/provision/provlib.py`, fully unit-tested). **M-A6.1 landed the heavy
live provisioning phases** (BUILD-TT, CLONE, INSTALL, VERIFY, and the
SETTINGS/DEPLOY/MM-CACHE/MANIFEST writes) and `--repair`: the old `EC-LIVE`
unimplemented-phase guard is gone, so a non-dry-run genuinely provisions. All
three release pins (`krpc`, `krpc_mechjeb`, `mechjeb2`) are RESOLVED, so a full
live run is no longer blocked at DOWNLOAD's `EC-13`. The M-A6.1 fix round added
instance-side dev-sourced-mod verification (BLOCKER 1), buffered logging before
the EC-16 gate (SF2), a try/except guard over the live sequence (SF3), a
zip-layout abort (SF4), a zip-slip guard (SF5), junction-aware hardening (SF6),
and the `--parsek-dll`-or-abort DEPLOY source rule (SF8). M-A6.2 LANDED the
idempotent re-run hash short-circuit (SF9) and the per-component installed-file
inventory (SF10). The remaining exit criterion is the operator smoke run
(see "Test Plan").

---

## Ground Truth (verified 2026-07-11)

All findings below were gathered by read-only inspection of the local clones
under `C:\Users\vlad3\Documents\Code\Parsek\mods\` and the dev install at
`C:\Users\vlad3\Documents\Code\Parsek\Kerbal Space Program`. They supersede
the capability description in automated-testing-plan.md section 2 where they
conflict, because that section describes the local master snapshot, not the
release tag.

### GT-1: kRPC tags and the v0.5.4 pin

- `git fetch --tags` in `mods/krpc` lists releases through `v0.5.4`, which is
  the newest release tag. `v0.5.4` = commit `11f1f1366fa4301049f6eac6640604127a9d763b`,
  tagged 2024-06-10. This is the correct pin for KSP 1.12.5 (kRPC 0.4.x/0.5.x
  is the KSP 1.8-1.12 line; 0.5.4 is the last 0.5.x release).
- The local clone HEAD is `9a155a1c448f093dec4747769aaddb62a684608a`, a
  `master` snapshot dated 2026-07-11. **The clone proves master, not v0.5.4.**
  Every capability claim MUST be checked at the tag with `git show v0.5.4:<path>`,
  never against the working tree.

### GT-2: TestingTools capability set AT v0.5.4 (the decision-forcing finding)

TestingTools source at `tools/TestingTools/src/` at v0.5.4 contains exactly
five files: `AutoLoadGame.cs`, `AutoSwitchVessel.cs`, `OrbitTools.cs`,
`TestingTools.cs`, `TestingTools.csproj`. There is **no `TestingToolsOptions.cs`**
at v0.5.4.

RPC/property surface in `TestingTools.cs` at v0.5.4 (verified by
`git show v0.5.4:tools/TestingTools/src/TestingTools.cs`):

| Member | Signature | Notes |
|---|---|---|
| `CurrentSave` | property (string, get) | name of current save |
| `LoadSave` | `(string directory, string name)` | loads + focuses active vessel |
| `RemoveOtherVessels` | `()` | `.Die()` on all but active |
| `SetCircularOrbit` | `(string body, double altitude)` | teleport to circular orbit |
| `SetOrbit` | `(string body, double sma, ecc, inc, lan, argPe, meanAnomaly, epoch)` | full-element teleport |
| `ClearRotation` | `(Vessel vessel = null)` | zero rotational velocity |
| `ApplyRotation` | `(float angle, Tuple<float,float,float> axis, Vessel vessel = null)` | apply a rotation |

`AutoLoadGame.cs` at v0.5.4 **hardcodes** `Game => "default"` and
`Save => "persistent"` as read-only properties, auto-loads on `MAINMENU`
after a 15-frame delayed callback, and `AutoSwitchVessel` switches to the
first non-`SpaceObject` proto vessel after a 15-frame delay in `SPACECENTER`.

**NOT present at v0.5.4:**
- No `--krpc-auto-load-*` command-line flags. AutoLoadGame reads nothing from
  the command line; save selection is a compiled-in constant.
- No `Quit()` RPC.
- No `SetLanded()` RPC (and no `SetLanded` extension in `OrbitTools.cs`).

### GT-3: The master-only delta

At the clone HEAD (`9a155a1c`, 2026-07-11) master adds, in
`TestingToolsOptions.cs` (introduced at that commit; `git log --all` shows the
file touched only by `9a155a1c "RPC Deprecation (#926)"`):

- `const string AutoLoadPrefix = "--krpc-auto-load-";` and the seven
  arguments: `game=`, `save=`, `vessel=`, `craft=`, `craft-directory=`,
  `craft-fixture-dir=`, `launch-site=`, parsed from
  `Environment.GetCommandLineArgs()`; `AutoLoadRequested` is true iff any
  auto-load arg is supplied (default stays `default`/`persistent`).
- `Quit()` (bare `Application.Quit()`) in `TestingTools.cs`.
- `SetLanded(string body, double lat, double lon, double alt = 0)` RPC plus
  the `OrbitTools.SetLanded(...)` extension.

**Conclusion:** the automated-testing-plan section 2 capability list (auto-load
boot flags, `Quit()`, `SetLanded()`) describes the master snapshot. It is NOT
available from the v0.5.4 release. This resolves the section 12 risk
("kRPC 0.5.4-at-tag flag set unverified"): the flags are confirmed ABSENT at
v0.5.4. The setup script must choose a pin with eyes open (see Behavior,
step PIN).

### GT-4: TestingTools build coupling at v0.5.4

`git show v0.5.4:tools/TestingTools/src/TestingTools.csproj` shows the project
is bazel-tree-coupled and cannot be built standalone as-is:

- KSP DLL HintPaths point at `..\..\..\lib\ksp\KSP_Data\Managed\*.dll` (a
  bazel-staged `KSP_Data` layout, not the install's `KSP_x64_Data`).
- References `Google.Protobuf.dll` and `KRPC.IO.Ports.dll` from
  `..\..\..\bazel-bin\tools\build\ksp\`.
- `ProjectReference`s `core/src/KRPC.Core.csproj` and
  `service/SpaceCenter/src/KRPC.SpaceCenter.csproj`.
- Compiles a generated `bazel-bin/tools/TestingTools/AssemblyInfo.cs`.

It compiles four sources upstream (`AutoLoadGame.cs`, `AutoSwitchVessel.cs`,
`OrbitTools.cs`, `TestingTools.cs`) and uses `using KRPC.Service;` (attributes
in KRPC.Core) and `KRPC.SpaceCenter.Services.Vessel`. The setup script does
NOT run bazel; it authors a standalone shim project (Behavior step BUILD-TT)
that compiles only TWO of those four (`OrbitTools.cs`, `TestingTools.cs`) and
DROPS `AutoLoadGame.cs` / `AutoSwitchVessel.cs` so the seam's `LoadGame` boot
(M-A2) owns save selection without a racing auto-loader.

### GT-5: kRPC release zip does not ship TestingTools

TestingTools lives under `tools/` with its own project and is a developer
testing utility, not part of the distributable. The mod release
(`GameData/kRPC/` from krpc.github.io) ships the runtime binaries
(`KRPC.dll`, `KRPC.Core.dll`, `KRPC.SpaceCenter.dll`, `Google.Protobuf.dll`,
`KRPC.IO.Ports.dll`) but not `TestingTools.dll`. This matches the plan's
"TestingTools is NOT in release binaries."
OPEN (install-time confirm): after download,
`unzip -l krpc-<ver>.zip | grep -i testingtools` must return empty; and
`unzip -l | grep -iE 'KRPC.Core.dll|KRPC.SpaceCenter.dll|Google.Protobuf.dll'`
must return the three compile references. If TestingTools ever appears in the
zip, skip BUILD-TT and install the shipped DLL instead.

### GT-6: KRPC.MechJeb pairing (resolves the plan's open question)

`mods/KRPC.MechJeb` is the genhis repo (`origin https://github.com/genhis/KRPC.MechJeb`),
HEAD `398bc337` (2024-12-23 "Prepare for next release"), sole tag `v0.7.1`.
`CHANGELOG.md`:

- `[0.7.1] - 2024-12-23` Changed: **"Updated for kRPC 0.5.4"**.
- `[0.7.0] - 2023-03-30` Changed: "Updated for KSP 1.12 and kRPC 0.5.2 ...
  Updated AscentAutopilot and AirplaneAutopilot for MechJeb 2.14.3.0".

`KRPC.MechJeb.csproj` links `KRPC.dll`, `KRPC.Core.dll`, `KRPC.SpaceCenter.dll`,
`Assembly-CSharp.dll`, `UnityEngine*.dll` from `lib/`, targeting `v4.5.2`.

**Decision:** for a kRPC v0.5.4 pin, **genhis KRPC.MechJeb 0.7.1** is the
CHANGELOG-proven pair. The darchambault 0.8.1 fork is NOT present locally and
is only relevant if the script pins a kRPC newer than 0.5.4 (a master commit
for the auto-load flags), where 0.7.1's ABI against release KRPC.dll may not
hold. See Behavior step PAIR for the decision procedure.

### GT-7: MechJeb2 has no release tags

`mods/MechJeb2` HEAD `748ca68a` (2026-07-08), `git tag` empty. MechJeb2 ships
dev builds numbered by CI (e.g. 2.15.x.x), not git tags; `AssemblyInfo.cs`
carries the placeholder `1.0.0.0` (real version injected at build). The pin is
therefore a **downloaded release build number** (the plan's target: MJ 2.15
line), not a git ref. The local clone is source-only and untagged; do not try
to `git checkout` a MechJeb version.

### GT-8: Dev install inventory

Path: `C:\Users\vlad3\Documents\Code\Parsek\Kerbal Space Program`. Managed DLL
dir: `KSP_x64_Data\Managed`. `settings.cfg` present with these keys (verified):

```
AUTOSTRUT_SYMMETRY   = True
SIMULATE_IN_BACKGROUND = True
PHYSICS_FRAME_DT_LIMIT = 0.04
CONIC_PATCH_DRAW_MODE = 3
CONIC_PATCH_LIMIT    = 4
UI_SCALE             = 1.2
FULLSCREEN           = True
QUALITY_PRESET       = 5
TEXTURE_QUALITY      = 0
SHADOWS_QUALITY      = 4
FRAMERATE_LIMIT      = 120
AERO_FX_QUALITY      = 3
TERRAIN_SHADER_QUALITY = 3
```

`GameData/` mods present: `000_ClickThroughBlocker`, `000_Harmony`,
`001_ToolbarControl`, `B9PartSwitch`, `BetterTimeWarp`, `CommunityDeltaVMaps`,
`CommunityTechTree`, `DistantObject`, `HideEmptyTechTreeNodes`,
`KSPCommunityFixes`, `KSPTextureLoader`, `Kopernicus`, `ModularFlightIntegrator`,
`ModuleManager.4.2.3.dll` (+ `ModuleManager.ConfigCache`, `ConfigSHA`,
`Physics`, `TechTree`), `Parsek`, `ProbesBeforeCrew`, `ReStock`, `ReStockPlus`,
`RestockWaterfallExpansion`, `Squad`, `SquadExpansion`, `StockWaterfallEffects`
(SWE), `Waterfall`, `WaterfallRestock`.

Notes that drive the profile design:
- `PersistentRotation` is listed in the plan's modded-compat profile but is
  **NOT present** in the dev GameData. OPEN: either drop it from the profile or
  source it separately (mark in manifest as `absent-source`). Do not silently
  omit.
- SWE = `StockWaterfallEffects` is present; ReStock/ReStockPlus and Waterfall
  are present, so modded-compat can be assembled from the dev install for
  those. `BetterTimeWarp` present.
- ModuleManager cache files (`ConfigCache`/`ConfigSHA`/`Physics`/`TechTree`)
  exist in the dev GameData; the stale-cache edge case (EC-2) is real.

### GT-9: Parsek.Tests.csproj HintPath pattern (reference-resolution template)

`Source/Parsek.Tests/Parsek.Tests.csproj` resolves KSP DLLs via `$(KSPDir)`
(overridable by the `KSPDIR` env var, else an ancestor-walk probe of up to five
parents for `Kerbal Space Program/`) and `HintPath`s into
`$(KSPDir)\KSP_x64_Data\Managed\` (`UnityEngine.CoreModule`,
`UnityEngine.IMGUIModule`, `Assembly-CSharp`) plus `0Harmony` from
`$(KSPDir)\GameData\000_Harmony\0Harmony.dll`, each with `<Private>true</Private>`.
The TestingTools shim reuses this exact HintPath approach.

---

## Problem

The mission harness (M-A5) needs a byte-for-byte reproducible KSP automation
environment: a pinned kRPC + TestingTools + MechJeb2 + KRPC.MechJeb stack, a
dedicated cloned KSP instance per profile, the Parsek DLL under test deployed
safely, and a manifest that lets the harness REFUSE to run against a drifted or
mismatched instance. Today none of that is provisioned; the plan (section 2)
even mis-describes the kRPC capability set because it was written from the
master clone. Without a deterministic, idempotent, self-verifying setup step,
every automated run is a bet that the environment matches what the scenarios
assume, and the sibling-worktree DLL race (`.claude/CLAUDE.md`) can silently
deploy the wrong Parsek build into an automation instance. M-A6 is the script
that provisions the stack, records exactly what it installed, and fails loud
on drift or partial failure.

## Terminology

- **Dev install**: the developer's working KSP at
  `Code\Parsek\Kerbal Space Program`. Never modified by this script (read-only
  source for cloning and for mod payloads).
- **Automation instance**: a cloned KSP directory the harness launches.
  One of these profiles: `stock-minimal`, `modded-compat`, `stock-tree`, `modded-restock`,
  `c1-career`, `steam-mirror` (cloned from the owner's Steam install instead of
  the dev install, below), `modded-realchute`, `modded-parts`, `modded-planets`,
  `modded-sites`, `modded-planes`, `modded-rockets`, `modded-bluedog`, `modded-discovery`,
  `modded-procedural`, `modded-nertea`, `modded-b9aero`, `modded-stations`, `modded-usi`, `stock-nofixes`,
  `modded-minor-planets`, `modded-sterling`, `modded-raidernick`, `modded-realplume`, `modded-terrain`, `modded-strategia`, `modded-starship`, `modded-range`, `modded-ferram`, `modded-lights`, `modded-background`, `modded-wildblue`, `modded-rescale`, `modded-cryo`, `modded-avalanche`, `modded-seamless`, `modded-krash`, `modded-kiu`, `modded-funding`, `modded-paint`, `modded-buffalo`, `modded-pbr`, `modded-scrapyard`, `modded-jnsq`, `modded-wheels` and `modded-sunkworks`.
- **Profile**: a declarative spec (a file) naming the mod set, settings deltas,
  and component pins that define one automation instance.
- **Component**: a pinned installable (kRPC, TestingTools, MechJeb2,
  KRPC.MechJeb, Parsek.dll, or a dev-sourced mod folder).
- **Manifest**: the JSON record the script emits per instance, enumerating every
  installed component with exact version/tag/commit/hash. The harness's
  admission gate.
- **Staging**: an intermediate directory the Parsek build is copied into and
  hashed BEFORE it is installed, so a concurrent sibling build cannot race the
  bytes mid-copy (`.claude/CLAUDE.md` DLL race).
- **Pin**: an exact, reproducible identifier for a component: a git tag+commit,
  a release build number + download URL + sha256, or a source folder + content
  hash.
- **Drift**: any difference between an instance's current on-disk state and its
  manifest / profile expectation.

## Mental Model

```
  DEV INSTALL (read-only)                 mods/ clones (read-only, pin refs)
  Kerbal Space Program/                   krpc@v0.5.4  KRPC.MechJeb@v0.7.1
    KSP_x64_Data/Managed/*.dll  --+         MechJeb2 (source; pin = download)
    GameData/{Squad,ReStock,...}  |
    settings.cfg  ----------------+
                                  v
                        +----------------------+
                        |   provision.py        |   <-- M-A6, this doc
                        |  (idempotent, logged) |
                        +----------+-----------+
       PIN -> DOWNLOAD -> BUILD-TT -> PAIR -> CLONE -> SETTINGS -> DEPLOY -> MANIFEST -> VERIFY
                                  |
             +--------------------+---------------------+
             v                                            v
   automation/stock-minimal/                  automation/modded-compat/
     GameData/{Squad, Parsek, kRPC,             GameData/{...stock-minimal...,
       TestingTools.dll, MechJeb2,                Waterfall, SWE, ReStock/+,
       KRPC.MechJeb}                              BetterTimeWarp, PersistentRotation?}
     settings.cfg (delta-applied)               settings.cfg (delta-applied)
     Parsek/provision-manifest.json  <-- harness admission gate
```

The script is a converging function: given the pins and profiles, repeated runs
drive each instance to the same state, report drift, and (optionally) repair it.
It never touches the dev install's `GameData`. Parsek.dll flows dev-build ->
staging (hash) -> instance (verify), never dev-`GameData` -> instance.

Order rationale: PIN before anything (a wrong pin invalidates all downstream
work); DOWNLOAD + BUILD-TT before CLONE (fail fast on a broken build before
copying 5-8 GB); PAIR (resolve KRPC.MechJeb) alongside DOWNLOAD; CLONE creates
the instance; SETTINGS + DEPLOY + payload-install populate it; MANIFEST records
truth last; VERIFY re-reads the instance and cross-checks the manifest.

## Data Model (file formats)

Three persisted formats. All are "new data that persists" per the plan's
section 11b, so they get round-trip tests.

### Component pin file: `harness/provision/pins.toml`

Single source of truth for what versions the stack targets. Hand-edited,
reviewed, committed. TOML for human diff-ability.

```toml
schema = 1
kspVersion = "1.12.5"

[krpc]
# GT-1/GT-2: v0.5.4 is the release pin; it LACKS the auto-load flags/Quit/SetLanded.
mode = "tag"                       # "tag" | "commit"
tag = "v0.5.4"
commit = "11f1f1366fa4301049f6eac6640604127a9d763b"
releaseZipUrl = "https://github.com/krpc/krpc/releases/download/v0.5.4/krpc-0.5.4.zip"
releaseZipSha256 = "OPEN-fill-at-first-download"
localClone = "mods/krpc"

[testingtools]
# Built from source at the same krpc ref via the standalone shim (BUILD-TT).
buildFromSource = true
# 2-FILE shim: only OrbitTools.cs + TestingTools.cs. AutoLoadGame.cs and
# AutoSwitchVessel.cs are DROPPED: at v0.5.4 AutoLoadGame unconditionally fires
# 15 frames after MAINMENU trying to load saves/default/persistent.sfs, which
# would RACE the seam's boot (M-A2 LoadGame). BUILD-TT asserts the AutoLoadGame
# type is ABSENT from the built assembly.
sourceFiles = ["OrbitTools.cs", "TestingTools.cs"]
# Recorded so the harness knows which control capabilities exist:
capabilities = ["LoadSave", "RemoveOtherVessels", "SetCircularOrbit", "SetOrbit", "ClearRotation", "ApplyRotation"]
# Boot is driven by the Parsek seam, NOT by TestingTools auto-load (which is dropped):
bootChannel = "parsek-seam-LoadGame"
missingVsMaster = ["autoLoadFlags", "Quit", "SetLanded"]   # GT-2/GT-3

[mechjeb2]
# GT-7: no git tags; pin is a downloaded build.
mode = "release"
buildNumber = "2.15.x.x-OPEN"      # fill with the exact MJ 2.15 dev build chosen
downloadUrl = "OPEN"
sha256 = "OPEN"

[krpc_mechjeb]
# GT-6: genhis 0.7.1 pairs with kRPC 0.5.4 (CHANGELOG-proven).
fork = "genhis"                    # "genhis" | "darchambault"
tag = "v0.7.1"
commit = "398bc337492c5f725c83ab1aac85c32a1c0349ea"
localClone = "mods/KRPC.MechJeb"
pairedKrpcTag = "v0.5.4"           # asserted against [krpc].tag at PAIR
pairedMechjebLine = "2.14.3+"      # from CHANGELOG 0.7.0/0.7.1
```

### Profile file: `harness/provision/profiles/<name>.toml`

```toml
schema = 1
name = "stock-minimal"
baseInstall = "Kerbal Space Program"       # dev install, relative to repo umbrella root
instanceDir = "automation/stock-minimal"   # created by CLONE

# Mods copied verbatim from the dev install's GameData (content-hashed into manifest).
# stock-minimal keeps only what the stack needs plus stock.
# NOTE: Squad + SquadExpansion are NOT listed here - they are stock asset payloads,
# JUNCTIONED (not copied) by the CLONE step and recorded as junction targets in the
# manifest (stock, negligible drift risk). Only non-stock mod folders are dev-sourced
# copies so a dev-GameData change cannot silently drift an instance.
devSourcedMods = [
  "000_Harmony", "ModuleManager.4.2.3.dll",
  "000_ClickThroughBlocker", "001_ToolbarControl",
  "CommunityDeltaVMaps", "CommunityTechTree", "ProbesBeforeCrew",
]
# Stack components installed by the script (not from dev GameData): kRPC,
# TestingTools.dll, MechJeb2, KRPC.MechJeb, Parsek.
stackComponents = ["krpc", "testingtools", "mechjeb2", "krpc_mechjeb", "parsek"]

# GT-8 verified keys. Delta = key -> pinned value; everything else copied from
# the dev settings.cfg then overwritten here.
[settings]
PHYSICS_FRAME_DT_LIMIT = "0.03"    # tighter physics cap for determinism
FRAMERATE_LIMIT = "60"             # cap CPU; automation window is small/low-detail
QUALITY_PRESET = "0"
TEXTURE_QUALITY = "3"              # lowest
SHADOWS_QUALITY = "0"
AERO_FX_QUALITY = "0"
TERRAIN_SHADER_QUALITY = "0"
UI_SCALE = "1.0"
FULLSCREEN = "False"
SCREEN_RESOLUTION_WIDTH = "1280"
SCREEN_RESOLUTION_HEIGHT = "720"
SIMULATE_IN_BACKGROUND = "True"    # MUST stay True: unattended runs lose focus
AUTOSTRUT_SYMMETRY = "False"       # pin autostrut policy (plan section 2/10)
CONIC_PATCH_DRAW_MODE = "3"
# ... (volume and update-check keys elided; see the profile file)
MAX_VESSELS_BUDGET = "250"         # player default (S6, 2026-09-26); dev cfg has 10000
DECLUTTER_KSC = "True"             # player default (S6, 2026-09-26); dev cfg has False
```

`modded-compat.toml` differs only by adding to `devSourcedMods`:
`Waterfall`, `WaterfallRestock`, `RestockWaterfallExpansion`,
`StockWaterfallEffects`, `ReStock`, `ReStockPlus`, `BetterTimeWarp`,
`Kopernicus`, `ModularFlightIntegrator`, `B9PartSwitch`, `KSPCommunityFixes`,
`DistantObject`, `KSPTextureLoader`, `HideEmptyTechTreeNodes`; and
`PersistentRotation` + `SpaceTuxLibrary` as PINNED optional mods (GT-8 closed
2026-09-26, below).

`stock-tree.toml` (2026-10-25) is `stock-minimal` with `CommunityTechTree` and
`ProbesBeforeCrew` removed from `devSourcedMods` and its own `instanceDir`
(`automation/stock-tree`); every other key is identical, which
`test_provlib.StockTreeProfileTests` asserts key for key. It hosts the scripted campaign
program (`docs/dev/autotest-roadmap.md`, "The scripted campaign program"), whose owner
decision is a stock tech tree; the per-node part listing it is checked against is
`docs/dev/research/stock-tech-tree-part-unlocks.md`. Provision it with
`provision.py --profile stock-tree`; a spec selects it with
`instanceProfile = "stock-tree"`. Like `modded-compat` it is a secondary instance, so
`run.py` admits it only while its deployed `Parsek.dll` is byte-identical to
`stock-minimal`'s (`hlib.decide_reference_dll_drift`): provision BOTH profiles from the same
worktree before a campaign flight, since two worktrees' builds never hash the same.

`stock-nofixes.toml` (2026-12-24, todo NEXT-TESTS-TO-BUILD-2026-11-11) is `stock-minimal` with only the
four libraries Parsek needs in `devSourcedMods` (Harmony, ModuleManager, ClickThroughBlocker,
ToolbarControl): no `KSPCommunityFixes`, which every other profile carries and which replaces stock code
Parsek reads, and none of the config-only mods. Every other key is stock-minimal's, which
`test_provlib.StockNoFixesProfileTests` asserts. kRPC port base 50420. Lanes NCF-1 to NCF-4 (the first three green
2026-12-25). Provision it with `provision.py --profile stock-nofixes` from the same worktree as
`stock-minimal`, as `stock-tree` above.

`modded-restock.toml` (2026-11-22, owner ruling R6) is `modded-compat` with the four
Waterfall folders (`Waterfall`, `WaterfallRestock`, `RestockWaterfallExpansion`,
`StockWaterfallEffects`) removed from `devSourcedMods` and its own `instanceDir`
(`automation/modded-restock`); every other key is identical (ReStock, ReStockPlus,
B9PartSwitch, Kopernicus and the rest, the same stack, the same pinned optional mods, the
same `[settings]`), which `test_provlib.ModdedRestockProfileTests` asserts key for key. It
exists so ReStock's own particle plumes can be judged by the part ghost parity sweep:
without Waterfall a ReStock engine keeps ReStock's EFFECTS on the real vessel, and
`WaterfallCompat`'s pristine fallback stays closed, so ghosts take the same EFFECTS path a
stock install takes (`docs/dev/design-part-ghost-parity.md`, Appendix E, E.6). Provision
it with `provision.py --profile modded-restock`; a spec selects it with
`instanceProfile = "modded-restock"`. It is a secondary instance under the same
byte-identical `Parsek.dll` admission rule. The D17 registry dimension stays
`modded-compat`'s.

`modded-realchute.toml` (2026-12-20, todo REALCHUTE-SUPPORT; since 2026-12-28 with Losket 1.2.4 for lane PP-151) is `modded-restock` plus one
pinned optional mod, `RealChute` (pin `realchute`: RealChute 1.4.10.1, the whole
`GameData/RealChute` folder with its `Patches`, so the install plays CKAN's RealChute and
RealChuteForStock packages together), appended after modded-restock's own optional mods,
and its own `instanceDir` (`automation/modded-realchute`); every other key is
modded-restock's, which `test_provlib.ModdedRealchuteProfileTests` asserts key for key. On
it `RC_ReStockPatches.cfg` turns the five ReStock chutes into RealChuteModule parts beside
RealChute's own four, the parts the part ghost parity lane PP-16 photographs. It is a
profile of its own because the patch removes stock `ModuleParachute` from those chutes,
which would change what the modded-restock lanes photograph. kRPC port base 50120. The D17
registry dimension stays `modded-compat`'s.

`modded-parts.toml` (2026-12-21, todo PART-MOD-SUPPORT-PRIORITY) is `modded-restock` plus
pinned optional mods: TweakScale Rescaled, Station Parts Expansion Redux, SystemHeat, the eight
Near Future packs, DMagic Orbital Science and Kerbal Planetary Base Systems (both 2026-12-22), SCANsat with
KSPTextureLoader, KAS, Station Science and Infernal Robotics Next with its two plugins (2026-12-23), HullcamVDS, Trajectories, Camera Tools, Kerbal Engineer, Impact!, Dock Rotate, Feline Utility Rovers and Orbital Material Science (2026-12-24 to 2026-12-29), G3 Magnet Boots, and CommNet Antennas Extension with RemoteTech Redev Antennas (2027-01-01), appended after modded-restock's own, and its own `instanceDir`
(`automation/modded-parts`); every other key is modded-restock's, which
`test_provlib.ModdedPartsProfileTests` asserts key for key. The base is modded-restock rather than
modded-compat because both carry B9PartSwitch and KSPCommunityFixes and the only difference is
Waterfall: with it a real engine draws Waterfall plumes that a ghost never does, so an engine
picture is reference and never judged (part ghost parity Appendix E, E.6). The two TweakScale
versions install the same folder and module, so the profile plays one, Rescaled. The packs bundle
each other's shared folders; one pin owns each (Near Future Electrical: `CommunityResourcePack` and
`DynamicBatteryStorage`; Near Future Launch Vehicles: `DeployableEngines`; Near Future Spacecraft:
`NearFutureProps`; Near Future Aeronautics: `WildBlueIndustries`; the 0.9.1 pin: `SystemHeat`), and
the bundled B9PartSwitch and ModuleManager copies stay in the zips. First provisioned 2026-12-22. It is a
profile of its own because SystemHeat patches the stock radiators and TweakScale adds a module to
most parts, which would change what the modded-restock lanes photograph. DMagic's soil moisture
sensor is reported to crash the VAB with KSPCommunityFixes 1.41.x, and the dev install supplies
1.41.1; no lane here opens the VAB. The pinned zips are about
0.9 GB in the artifact cache. kRPC port base 50140. The D17 registry dimension stays
`modded-compat`'s.

`modded-planets.toml` (2026-12-21, todo PLANET-MOD-SUPPORT-PRIORITY) is `modded-compat` plus
two pinned optional mods, Outer Planets Mod 2.2.12 (pin `outerplanetsmod`, whose zip installs two
GameData folders: `OPM` and the terrain texture pack `CTTP`; its `Nereid` folder is an optional extra
and stays in the zip) and Kronometer 1.12.0.2 (pin `kronometer`, folder `Kronometer`; its default
settings keep stock's lengths), and its own `instanceDir`
(`automation/modded-planets`); every other key is modded-compat's, which
`test_provlib.ModdedPlanetsProfileTests` asserts key for key. First provisioned 2026-12-22. It is a
profile of its own because the pack moves Eeloo and adds bodies to every save flown on it. kRPC port base
50160. The D17 registry dimension stays `modded-compat`'s.

`modded-sites.toml` (2026-12-22, todo LAUNCH-SITE-MOD-SUPPORT-PRIORITY) is `stock-minimal` plus three
pinned optional mods, Kerbal Konstructs 1.12.3.0, the CustomPreLaunchChecks library it needs and KSC
Switcher 2.2.0.0, and one folder of this repository, `ParsekTestLaunchSites`: three Kerbal Konstructs
pads (near the KSC, on the Mun and on Duna) and a second space center site for KSC Switcher, all small
configs with no models of their own. KSC Switcher moves nothing until a save names another site, so
one install serves both lanes. Since 2026-12-28 it also carries KSC Enhanced 2.0.0 and the three model packs
it needs (lanes KSCE-1 and KSCE-2). Their pins are `seedOnly = true`: DOWNLOAD takes the zip from the shared
cache and aborts EC-6 on a miss instead of fetching the URL, because the owner wants no session to download
from that site; seed the cache once per machine from his CKAN folder with `--seed-cache-from`. `test_provlib.ModdedSitesProfileTests` asserts every other key equal to
stock-minimal's. kRPC port base 50180.

`modded-planes.toml`, `modded-rockets.toml` and `modded-bluedog.toml` (2026-12-22, todo
PART-PACK-SUPPORT) are each `modded-restock` plus one group of pinned part packs and what those need,
appended after modded-restock's own optional mods, with their own `instanceDir` (`automation/<name>`);
`test_provlib.PartPackProfileTests` asserts every other key equal to modded-restock's. Three installs
and not one, so that no install carries 6 GB of packs and a fix re-flies one group.

- `modded-planes` (kRPC port base 50200): Mk2 Expansion (its pin also owns `CommunityResourcePack`,
  whose resources the Mk2, Mk3, Mark IV and OPT tanks name), Mk3 Expansion, Mark IV (with
  `NearFutureProps`), OPT Reconfig / Continued / Legacy, Airplane Plus /L (needs Firespitter),
  Firespitter and Interstellar Fuel Switch (its plugin references the assembly in
  `999_Scale_Redist.dll`, so that file comes with it; the bundled TweakScale does not). Zips 0.47 GB,
  1.4 GB unpacked. Lanes PP-30 and PP-31. Since 2026-12-28 (todo KERBAL-AIRCRAFT-EXPANSION) also
  Kerbal Aircraft Expansion 2.8.1.2, zip 31 MB, which needs Firespitter too: lane PP-127. The older
  lanes name their packs, so they hold the same cases as before. Since 2026-12-30 (todo
  CONTRAILS-ON-REPLAYS) also Contrails 1.5, lane PP-164: a `seedOnly` pin of our own build of its public
  source, so seed the cache with `Contrails-1.5-fe279f1-from-source.zip` first. It has no parts; it adds
  a module to every engine.
- `modded-rockets` (50220): Tantares, TantaresLV, TantaresSP, TantaresSAF (needs
  SimpleAdjustableFairings), SpaceY Heavy Lifters and Expanded (one `GameData/SpaceY` folder, one
  subfolder entry per pin; needs Firespitter), Tundra Exploration with Tundra Technologies (needs
  Kerbal Reusability Expansion and KSPCommunityPartModules). SmokeScreen is left out: every use is
  behind `NEEDS`. Zips 0.45 GB, 1.2 GB unpacked. Lanes PP-32 and PP-33.
- `modded-bluedog` (50240): Bluedog Design Bureau with the plugins its zip bundles, Waterfall among
  them, so an engine plume picture on it is reference and never judged. The bundled B9PartSwitch
  2.20.0 stays in the zip because the dev install's 2.21.0.4 is newer, and so does `BD_Extras`. Zip
  1.0 GB, 2.6 GB unpacked; its boot is the slowest of all the profiles, so the boot-stall watchdog
  gives it 600 s to the main menu. Lanes PP-34 and PP-35. Since 2026-12-24 (todo FIREFLY-ON-GHOSTS)
  also Firefly 1.0.6 with FireflyAPI 1.0.0.0, zip 1.4 MB, about 2 MB unpacked: the one install with
  Firefly, chosen because Bluedog's Apollo carries flame shapes made for it. Lanes PP-73 to PP-76.
  Firefly turns the stock aero FX quality down to 0 there, so a stock reentry fire is not to be
  photographed on it. PP-34 and PP-35 keep their readings: Firefly patches two of Bluedog's 1410 parts
  (`bluedog_Apollo_CrewPod` and `bluedog_Apollo_Heatshield`, one hidden flame shape each, hidden on the
  real part and on the ghost), adds no part, so each shard holds the same cases, and draws nothing
  above the atmosphere, where both lanes sweep.

All three provisioned and flown 2026-12-23. The D17 registry dimension stays `modded-compat`'s.

`modded-discovery.toml` (2026-12-23, todo RESEARCHBODIES-SUPPORT) is `stock-minimal` plus two pinned
optional mods, ResearchBodies 1.13.0 (its `REPOSoftTech` folder, with the map library and agencies it
ships) and the Contract Configurator 2.14.0.0 it needs. It is a profile of its own because the mod
hides planets in every save flown on it. `test_provlib.ModdedDiscoveryProfileTests` asserts every other
key equal to stock-minimal's. kRPC port base 50300.

`modded-procedural.toml` (2026-12-23, todo PROCEDURAL-PART-SUPPORT) is `modded-restock` plus the three
mods whose parts take the shape the player gives them, each pinned: Procedural Parts 2.8.0.0, Procedural
Fairings 6.8.1.0 and B9 Procedural Wings 0.46.1 (the B9-PWings-Modified fork; its example craft stay in
the zip), with the libraries they need, ROUtils 1.2.0.0 and KSP Serialization Fix 1.0.1. Zips 22 MB.
`test_provlib.PartPackProfileTests` asserts every other key equal to modded-restock's. kRPC port base
50320. Lanes PP-49 and PP-50. Since 2026-12-28 it also carries Decoupler Shroud 0.9.2 (todo
DECOUPLER-SHROUD-SUPPORT, zip 1 MB; its library SpaceTuxLibrary comes with modded-restock), lanes PP-93
and PP-94. Since 2026-12-28 (todo TILED-HEAT-SHIELDS) also Procedural Tiled
Heatshield 2.0.0, zip 20 MB: one part, which the source filters of the parity lanes leave out. Lane PP-139.

`modded-nertea.toml` (2026-12-24, todo NERTEA-PARTS-2) is `modded-compat` plus Nertea's engine and tank
packs, each pinned: Kerbal Atomics 1.3.4, Cryogenic Engines 2.0.8, Cryo Tanks 1.6.7 and Far Future
Technologies 1.4.2, with SpaceDust 0.5.5 and SystemHeat 0.9.1, which Far Future Technologies needs. Its
pin also owns the CommunityResourcePack, DeployableEngines and DynamicBatteryStorage folders every one of
these zips bundles. Its plumes need Waterfall 0.10.3 or newer, which comes from the dev install. Zips 490
MB. `test_provlib.ModdedNerteaProfileTests` asserts every other key equal to modded-compat's. kRPC port
base 50340. Lanes PP-53 to PP-56. Since 2027-01-01 (todo SPACEDUST-SCOOPS-NO-ROUTE) also SpaceDustNext at
commit `17050f0`, 159 KB of configs that give SpaceDust's scoops more gases. Lane MINE-25.

`modded-b9aero.toml` (2026-12-24, todo B9-SXT-VEN-PARTS) is `modded-restock` without ReStock and
ReStockPlus (Ven's Stock Revamp conflicts with ReStock) plus ten pinned mods: B9 Aerospace 6.6.0 with
its HX and Legacy packs, B9AnimationModules 1.7.0, SmokeScreen 2.9.1.0 and RasterPropMonitor 1.1.0.1
for it, SXT Continued 0.3.31.1 with Firespitter 7.17 and RetractableLiftingSurface 0.2.1.2, and Ven's
Stock Revamp 1.16.1. B9 Legacy's landing gear needs KSPWheel and is absent here. Zips 317 MB, 0.7 GB
unpacked. `test_provlib.ModdedB9AeroProfileTests` asserts every other key equal to modded-restock's.
kRPC port base 50360. Lanes PP-58 to PP-61.
`modded-stations.toml` (2026-12-24, todo STATION-PACKS) is `modded-restock` plus HabTech2 1.1.0 (whose
pin also owns the bundled htRobotics, HabTechProps, Benjee10_sharedAssets and CommunityResourcePack),
Planetside Exploration Technologies 1.0.2, Shuttle Orbiter Construction Kit 1.1.8 and Universal
Storage 2 4.0.4, plus the dev install's own Waterfall, which the thrusters and spotlights of the first
and third draw with. Zips 0.46 GB, about 0.96 GB unpacked. `test_provlib.PartPackProfileTests` asserts every other key equal to modded-restock's. kRPC
port base 50380. Lanes PP-62 to PP-65.

`modded-usi.toml` (2026-12-24, todo USI-FOUNDRIES-PARTS) is `modded-restock` plus four part mods with
their own moving pieces, each pinned: USI Exploration Pack, Freight Transport Technologies and Karbonite
(all 112.0.1) and Kerbal Foundries Continued 2.4.8.18. The USI zips bundle the same shared folders, so
each folder has one pin: `usiexploration` owns `CommunityResourcePack` and `CommunityCategoryKit`,
`freighttransport` the USI core parts, `usitools` the plugin; Firespitter is `modded-planes`' pin.
Kerbal Foundries needs KSPWheel 0.16.14.33 and Textures Unlimited 1.6.4.30, pinned apart from the
older copies its zip bundles, so any other profile whose mods run on KSPWheel can take the `kspwheel`
pin alone. Zips 0.28 GB, 0.37 GB unpacked with Firespitter. `test_provlib.PartPackProfileTests` asserts every other
key equal to modded-restock's. kRPC port base 50400. Lanes PP-66 to PP-69 and PP-77.
Since 2026-12-28 (todo STERLING-AND-SMALL-PACKS) it also takes Asteroid Recycling Technologies, Malemute
Rover, USI Nuclear Rockets and USI Sounding Rockets (all 112.0.1) and Animated Decouplers 1.5.0, 0.14 GB
of zips more. Since the same day also Procedural Tiled Heatshield 2.0.0 (todo TILED-HEAT-SHIELDS), which
draws with Textures Unlimited when it is there, lane PP-140. Since 2027-01-01 also Kaboom! 1.4.2.0 (todo
KABOOM-GLUE-HIDES-HALF-THE-SHIP), lane PP-195. Its zip is our own build from the public source, so the
artifact cache is seeded with it (`seedOnly`), as with Extraplanetary Launchpads.

`modded-sterling.toml` (2026-12-28, todo STERLING-AND-SMALL-PACKS) is `modded-compat` plus Sterling
Systems 0.7 with the Community Resource Pack 112.0.1 and SystemHeat it needs, Modular Launch Pads 2.9.1,
Fuel Tanks Plus 2.2.1.1, Munar Industries 0.9.7.1, the part folder of Rational Resources 3.9 and Knes
1.9.9, each pinned. Sterling Systems comes as nine zips that share one GameData folder, so each pin owns
its own subfolders of it. The `modularlaunchpads` pin also owns StagedAnimation and CommunityCategoryKit,
which its zip bundles. It has ReStock, whose converters its lanes check too, and Waterfall, which Knes
needs. Zips 0.48 GB. `test_provlib.ModdedSterlingProfileTests` asserts every other key equal to
modded-compat's. kRPC port base 50460. Lanes PP-78 to PP-81. Since the same day also four packs of
JadeOfMaar (todo JADEOFMAAR-PACKS): Mk2 Lobes 0.9.6, Moldavite Machines 1.5.1, Tea Kettle RCS 1.4 and
Impulse Party 0.6.1, one pin and one folder each, zips 0.04 GB more, lanes PP-109 to PP-111.
The next pull request of the same day (todo HEAT-CONTROL-AND-FOUR-PACKS) adds Heat Control 0.6.2, KARE 2.1.1, NRAP
1.6.1.1, Kerbonov 2.0.4 and Lithobrake Exploration Technologies 0.6.2, 31 MB of zips, with B9 Animation
Modules (KARE's intake cones) and Retractable Lifting Surface (Kerbonov's grid fins). They came here and
not into an install of their own because KARE's plumes need the Waterfall mods this one has. CKAN's record
of Lithobrake names another host; the pin takes GitHub's file, which has the recorded digest. Lanes
PP-95 to PP-97.

`modded-raidernick.toml` (2026-12-28, same todo) is `modded-restock` plus the seven Raidernick packs
(Soviet Rockets 3.11, US Rockets 1.5.0, Soviet Spacecraft 1.8.9, Salyut Stations 3.8, Skylab 1.8.7,
Soviet Probes 3.5, US Probes 0.88) with BDAnimationModules 0.6.7.1 and Textures Unlimited, which CKAN
asks for with six of them, and FASA 7.2.7, each pinned. Zips 0.69 GB. `test_provlib.PartPackProfileTests`
asserts every other key equal to modded-restock's. kRPC port base 50480. Lanes PP-82 to PP-85.

`modded-realplume.toml` (2026-12-28, todo REALPLUME-SUPPORT) is `stock-minimal` plus SmokeScreen 2.9.1.0,
RealPlume 13.3.2 and RealPlume Stock Configs 4.0.8, each pinned. The Stock Configs zip bundles older
copies of the other two and of ModuleManager; its pin takes only its own folder. No Waterfall and no
ReStock: RealPlume's configs for the stock engines stand down beside StockWaterfallEffects and give
ReStock engines other settings. Zips 40 MB. `test_provlib.ModdedRealPlumeProfileTests` asserts every
other key equal to stock-minimal's. kRPC port base 50640. Lanes PP-86 and PP-87.

`modded-terrain.toml` (2026-12-28, todo BURSTPQS-SUPPORT) is `stock-minimal` plus BurstPQS 1.0.36 and what
it needs: KSPBurst 1.7.4.15, the Burst compiler 1.7.4, Kopernicus 257 and KSPTextureLoader 1.0.47, each
pinned, and the dev install's ModularFlightIntegrator. KSPBurst's plugins and its compiler are two zips
that write into the one folder `000_KSPBurst`, so their pins own single entries of it, files too
(`000_KSPBurst/com.unity.burst@1.7.4.zip`). Zips 0.41 GB, nearly all of it the compiler, which KSPBurst
unpacks into the instance's `PluginData` on the first boot after a provision.
`test_provlib.ModdedTerrainProfileTests` asserts every other key equal to stock-minimal's. kRPC port base
50500. Lanes BPQ-1 and BPQ-2. It also carries Space Weather and Atmospheric Orbital Decay 3.1.0, a guest for lane
PP-134 (todo ORBIT-DECAY-MODS-MOVE-REPLAYS).

`modded-range.toml` (2026-12-28, todo PHYSICS-RANGE-EXTENDER-SUPPORT) is `stock-minimal` plus one pinned mod,
Physics Range Extender 1.22.0 (23 KB, no dependencies) with its own default settings, 100 km. It is an
install of its own because the mod changes the load ranges of every ship of every save flown on it.
`test_provlib.ModdedRangeProfileTests` asserts every other key equal to stock-minimal's. kRPC port base
50560. Lanes PP-98 and PP-99.

`modded-ferram.toml` (2026-12-28, todo FERRAM-CHUTES-AND-FLAPS) is `modded-restock` plus Ferram Aerospace
Research 0.17.0.13 and what it needs: KSPBurst without its compiler (Ferram's jobs run uncompiled) and
`999_Scale_Redist.dll` off the TweakScale Rescaled zip, all pinned; ModularFlightIntegrator and
KSPCommunityFixes are the dev install's. Ferram changes the flight model of every ship, so no other install
carries it, and RealChute stays off this one. `test_provlib.ModdedFerramProfileTests` asserts every other key
equal to modded-restock's. kRPC port base 50580; kRPC does not see Ferram's parachutes. Lanes FERR-1, FERR-2,
PP-88 and PP-90.

`modded-avalanche.toml` (2026-12-28, todo PASIPHAE-AVALANCHE) is `stock-minimal` plus the dev install's
B9PartSwitch and Waterfall, and SmokeScreen 2.9.1.0, Shabby 0.4.2, Community Resource Pack 112.0.1,
Avalanche 1.0.7 and Pasiphae Launch Systems 0.6.1, each pinned. An install of its own because Avalanche
gives KSP's solid boosters Waterfall flames, and those boosters are control subjects of the FX sweeps
on the other installs. No ReStock (Avalanche's configs for KSP's own boosters stand down beside it) and
no StockWaterfallEffects (the LV-T45 stays the air controls' subject). Zips 50 MB.
`test_provlib.ModdedAvalancheProfileTests` asserts every other key equal to stock-minimal's. kRPC port
base 50720. Lane PP-141.

`modded-minor-planets.toml` (2026-12-24, todo PLANET-MOD-SUPPORT-PRIORITY) is `modded-planets` plus
one pinned mod, Minor Planets Expansion 1.1.1 (pin `minorplanetsexpansion`, folder `MPE`, zip
0.33 GB; configs and textures, no plugin), and its own `instanceDir`
(`automation/modded-minor-planets`); every other key is modded-planets', which
`test_provlib.ModdedMinorPlanetsProfileTests` asserts key for key. It is a profile of its own because
the mod adds 15 bodies to every save flown on it, five of them on other orbits when Outer Planets Mod
is there, and replaces the ground of Eeloo. kRPC port base 50440. Lanes OPM-10 to OPM-13. It also takes the
repository folder `ParsekTestMinorPlanetsTextures` (2026-12-25), three wrong texture names of release 1.1.1 put
right: without it Kopernicus' "Missing Textures" window stays open in flight and locks the controls under the
pointer, which refused OPM-13's warp (`2026-12-25_0138`, INVALID driver-gate). Take it out with a newer pin.

`modded-strategia.toml` (2026-12-28, todo STRATEGIA-SUPPORT) is `stock-minimal` plus three pinned mods:
ReStrategia 2.0.0 and the CustomBarnKit 1.1.23.1 and Contract Configurator 2.14.0.0 it needs. It is a
profile of its own because the mod removes stock's strategies, which the strategy lanes on
`stock-minimal` use. `test_provlib.ModdedStrategiaProfileTests` asserts every other key equal to
stock-minimal's. kRPC port base 50520. Lanes SGA-1 and SGA-2.

`modded-funding.toml` (2026-12-28, todo CALENDAR-MODS-MONEY) is `stock-minimal` plus seven pinned
mods: State Funding Continued 0.6.19.1, Bureaucracy 1.8.14 and Mission Controller 3.4.1, and the
KerbalChangelog 1.4.2, FlightTracker 3.0.0.3, CustomBarnKit 1.1.23.1 and SpaceTuxLibrary 0.0.9 they
need. It is a profile of its own because the mods pay and charge in every career.
`test_provlib.ModdedFundingProfileTests` asserts every other key equal to stock-minimal's. kRPC port
base 50660. Lane FMP-1.

`modded-scrapyard.toml` (2026-12-29, todo SCRAPYARD-PARTS-LOST-AFTER-A-REWIND) is `stock-tree`
plus one pinned mod, ScrapYard 2.2.1.0-prerelease from GitHub, which needs only ModuleManager. The stock
tech tree is there because the lane launches the Jumping Flea in a career. It is a profile of its own because the mod puts a module on every part and keeps the parts of every
recovered ship. `test_provlib.ModdedScrapYardProfileTests` asserts every other key equal to
stock-tree's. kRPC port base 50880. Lane PP-170.

`modded-starship.toml` (2026-12-28, todo STARSHIP-EXPANSION-REPLAY) is `modded-restock` plus Starship
Expansion Project 3.4.0 (about 1.8 GB unpacked) and Starship Launch Expansion 0.5, the launch tower. The
tower mod has no release zip on GitHub, so its pin takes the repository's own archive at one commit
(16 MB); `gamedataRoot` names the folder inside it. The ship mod needs Shabby 0.4.2,
KSPCommunityPartModules (`modded-rockets`' pin), CommunityResourcePack (`modded-sterling`'s pin) and the
dev install's Waterfall.
`test_provlib.PartPackProfileTests` asserts every other key equal to modded-restock's. kRPC port base
50540. Lanes PP-121, PP-122 and PP-163.

`modded-lights.toml` (2026-12-28, todo MOD-LIGHTS-ON-REPLAYS) is `stock-minimal` plus three pinned light
mods: Aviation Lights 4.2.1.2, Surface Mounted Lights 1.19 and Engine Lighting Relit 1.6.4.1. It is a
profile of its own because Surface Mounted Lights replaces the module of every stock lamp and Engine
Lighting Relit lights every engine. Mk-33 1.3.2 is on it too, because no Wild Blue plugin is there and
its landing light is then a stock animation. `test_provlib.ModdedLightsProfileTests` asserts every other
key equal to stock-minimal's. kRPC port base 50600. Lanes PP-123 and PP-154.

`modded-background.toml` (2026-12-28, todo BACKGROUND-RESOURCE-PROCESSING) is `stock-minimal` plus
Background Resource Processing 0.3.4 and the KSPBurst 1.7.4.15 and Burst compiler 1.7.4 of
`modded-terrain`, and BonVoyage 1.5.1.4, each pinned: the install for mods that change ships while the
player is away.
`test_provlib.ModdedBackgroundProfileTests` asserts every other key equal to stock-minimal's. kRPC port
base 50620. Lanes PP-130 and PP-131.

`modded-rescale.toml` (2026-12-28, todo RESCALED-SYSTEMS-SUPPORT) is `stock-minimal` with the stock planets
and their orbits 2.5 times larger: Sigma Dimensions 0.11.7 (pin `sigmadimensions`), Kopernicus 257 and
KSPTextureLoader 1.0.47 (the pins `modded-terrain` has), the dev install's ModularFlightIntegrator and the
repository folder `ParsekTestRescale`, which holds the numbers of the add-on Rescale! for 2.5 times. The
Sigma Dimensions pin takes three entries of its zip, up to two folders deep, so that the helper DLL for
BurstPQS stays out. It is a profile of its own because every save flown on it has other planets; the made-up
flights of the `forged-x25-` presets are computed with the same numbers (`RescaledTable.TwoAndAHalf`,
compared by `test_provlib.ModdedRescaleProfileTests`, which also asserts every other key equal to
stock-minimal's). The first boot after a provision is slower: Kopernicus works out the far-away look of each
resized body and keeps it in GameData. Zips 2 MB. kRPC port base 50680. Lanes PP-135 to PP-138.

`modded-jnsq.toml` (2026-12-29, todo RESCALED-SYSTEMS-SUPPORT) is `stock-minimal` with the planets of JNSQ
0.10.2 (pin `jnsq`), which replace stock's: 32 bodies, 17 of them under stock names, a Kerbin of 1,600 km, a day
of 12 hours, the space center at another place. With it Kopernicus 257 and KSPTextureLoader 1.0.47 (the pins
`modded-rescale` has), Kronometer 1.12.0.2 for its calendar and the dev install's ModularFlightIntegrator.
The pin takes the folders the planets are made of, up to three deep, and leaves out the clouds, the sky,
the loading screens and the two helper DLLs (parachutes, loading screens); the ground is the mod's own. The made-up
flights of the `forged-jnsq-` presets are computed with the same numbers (`JnsqTable`), which PP-166 reads in
the game. `test_provlib.ModdedJnsqProfileTests` asserts every other key equal to stock-minimal's. Zip
2,046 MB, unpacked 3,551 MB; a provision holds the zip in memory. kRPC port base 50860. Lanes PP-165 to PP-168.

`modded-cryo.toml` (2026-12-28, todo DEEPFREEZE-FROZEN-KERBAL-READS-AS-DEAD) is `stock-minimal` plus three
pinned mods: DeepFreeze Updated 1.33.0.3, the Background Resources 0.18.0.0 it needs (out of the TAC Life
Support zip) and USI Life Support 112.0.1, whose pin brings USITools and the Community Resource Pack. It is
a profile of its own because USI Life Support makes every crew need supplies and changes stock parts.
`test_provlib.ModdedCryoProfileTests` asserts every other key equal to stock-minimal's. kRPC port base
50700. Lane FRZ-1.

`modded-seamless.toml` (2026-12-29, todo SEAMLESS-HELD-SCENE-LOADS) is `stock-minimal` plus the pinned
Seamless 1.4.0.0 and, since 2026-12-30, Loading Screen Manager 1.2.8.3. It is a profile of its own because the mod holds back and repeats nearly every scene
load. `test_provlib.ModdedSeamlessProfileTests` asserts every other key equal to stock-minimal's. kRPC
port base 50840. Lanes SML-1 to SML-6 and LSM-1.

`modded-kiu.toml` (2026-12-28, todo KIU-PACK-SUPPORT) is `modded-restock` plus the KIU Pack, RealChute
1.4.10.1 (its parachutes are RealChute modules) and the dev install's own Waterfall. The pack has no
release with the longer tanks, the CZ-10B and the booster net, so its pin is GitHub's archive of the
commit 7466cc9; should GitHub ever pack that archive anew, the digest no longer matches and the
provision stops, and the copy in the shared artifact cache still serves. Zip 1.18 GB, 2.0 GB unpacked.
`test_provlib.PartPackProfileTests` asserts every other key equal to modded-restock's. kRPC port base
50780. Lanes PP-144 to PP-146 and PP-156.

`modded-wheels.toml` (2026-12-31, todo KSPWHEEL-PACKS) is `modded-restock` plus five part packs whose wheels run
on KSPWheel (REKT, Recycled Parts, Retro Future, PLANA, Critter Crawler), the plugins they need and the dev
install's own Waterfall. Critter Crawler and BDAnimationModules both install into `BahaSP`, so their pins name
the files. `test_provlib.PartPackProfileTests` asserts every other key equal to modded-restock's. kRPC port base
50940. Lanes PP-181 to PP-184. Since 2027-01-01 it also holds Stockalike Mining Extension 2.0.0.2 (todo
STOCKALIKE-MINING-EXTENSION; parts alone, needs only Module Manager): lanes PP-188 and MINE-24.

`modded-wildblue.toml` (2026-12-28, todos WILD-BLUE-LAB-SCIENCE-TWICE and WILD-BLUE-LOOKS-ON-REPLAYS) is
`stock-minimal` plus MOLE 1.31.2, Pathfinder 1.45.1, Mk-33 1.3.2 and (since 2026-12-31) Decals 0.5.3 of Wild Blue
Industries, each pinned: the install for the Wild Blue lanes. The first two zips carry the same shared `0WBI*` folders, so the `mole` pin owns those.
`test_provlib.ModdedWildBlueProfileTests` asserts every other key equal to stock-minimal's. kRPC port
base 50800. Lanes WBI-1, PP-152, PP-153, PP-155, PP-185 and PP-186.

`modded-paint.toml` (2026-12-28, todo TEXTURES-UNLIMITED-SUPPORT) is `modded-restock` plus Textures
Unlimited 1.6.4.30 (the pin of `modded-usi`) and ReStock Recolour 1.00.005, configs and pictures that make
most ReStock parts paintable: a profile of its own because the pack gives every such part new materials.
The committed folder `gamedata/ParsekTestPaint` defines the Making History panel sets the pack names but
leaves to the TURD pack, and puts a gold set on two stock fairings. For lane PP-157 it also carries
`modded-procedural`'s shaping mods and Decoupler Shroud, whose own paintable sets only show beside Textures
Unlimited.
`test_provlib.PartPackProfileTests` asserts every other key equal to modded-restock's. kRPC port base 50740.
Lanes PP-142, PP-143, PP-157 and PP-158.

`modded-pbr.toml` (2026-12-29, todo TECHNICOLOR-PAINT-ON-REPLAYS) is `modded-restock` plus ReStockPBR 0.0.6
(an alpha, not on CKAN) and what draws it: Deferred 1.3.5.0, Shabby 0.4.2 and Resurfaced 1.3 with Technicolor.
ReStockPBR's zip also holds test builds of Shabby and Technicolor and a second `0Harmony.dll`, as Resurfaced's
does; the pins name the folders and files that go in, so none of those is installed. A profile of its own:
the renderer changes every picture, and ReStock Recolour on `modded-paint` paints the same parts.
`test_provlib.PartPackProfileTests` asserts every other key equal to modded-restock's. kRPC port base 50900.
Lanes PP-113 and PP-114.

`modded-krash.toml` (2026-12-28, todo KRASH-PRACTICE-JOINS-THE-TIMELINE) is `stock-minimal` plus
KRASH 0.5.34.2, pinned; the ToolbarControl and ClickThroughBlocker it needs are in every profile.
`test_provlib.ModdedKrashProfileTests` asserts every other key equal to stock-minimal's. kRPC port
base 50760. Lane KRASH-1.

`modded-buffalo.toml` (2026-12-28, todo WILD-BLUE-MOTIONS) is `stock-minimal` plus Buffalo 2 1.12.1, DSEV
3.35.2 and Airships 2.22.0 of Wild Blue Industries, each pinned. The three zips carry shared folders in
different versions: the `dsev` pin owns the `0WBI*` ones and the `buffalo2` pin the newest KerbalActuators.
`test_provlib.ModdedBuffaloProfileTests` asserts every other key equal to stock-minimal's. kRPC port
base 50820. Lanes PP-159 to PP-161.

`modded-sunkworks.toml` (2027-01-01, todo SUNK-WORKS-MARITIME) is `stock-minimal` plus Sunk Works Maritime 1.4.4 of
Wild Blue Industries with its own WildBlueCore 1.7.1, pinned.
`test_provlib.ModdedSunkWorksProfileTests` asserts every other key equal to stock-minimal's. kRPC port
base 50920. Lanes PP-190 to PP-193.

**An optional mod from this repository (`repoFolder`).** An `optionalMods` entry may name
`repoFolder = "gamedata/<Folder>"`, a path under `harness/provision/`, in place of a `pin`. The folder
is copied fresh into the instance's GameData on every provision, after the pinned mods, and its content
hash is recorded beside theirs in the manifest, so an edited config reads as drift. Any path outside
`gamedata/` is refused (`provlib.validate_repo_mod`). It exists for configs the lanes themselves need
and that no download holds; a real mod always comes from a pin.

`c1-career.toml` (2026-11-30) is `modded-compat` with `ProbesBeforeCrew` removed from
`devSourcedMods` and its own `instanceDir` (`automation/c1-career`); every other key is
identical, which `test_provlib.C1CareerProfileTests` asserts key for key. It mirrors the
owner's own play install (CommunityTechTree, ReStock, ReStockPlus, B9PartSwitch,
Kopernicus, Waterfall and the four pinned optional mods, no ProbesBeforeCrew) as far as
the dev install and the pins allow, for the lanes that replay his career from the
operator-local fixture `parsek-c1` (RFF-1 / RFF-2, operator tier, in no cadence tier).
On stock-minimal that career read install differences as Parsek ones: ships built from
ReStock+ parts failed to load, and ProbesBeforeCrew moved parts between tech nodes so
bought parts read as not researched. The profile header lists the owner's mods it still
lacks. Provision it with `provision.py --profile c1-career` (or claim a lease with
`ksp_lease.py claim --profile c1-career` and provision under it with `--lease`); a
spec selects it with `instanceProfile = "c1-career"`. It is a secondary instance under
the same byte-identical `Parsek.dll` admission rule outside a lease.

`steam-mirror.toml` (2026-12-03) is the one profile whose clone source is NOT the dev
install: it copies the owner's Steam play install
(`C:/Program Files (x86)/Steam/steamapps/common/Kerbal Space Program`) with every mod in
it (Scatterer, EVE volumetric clouds, Parallax, TUFX, Firefly, ReStock, Waterfall and the
rest), so the render lanes of todo RENDER-PROBE-WHITE-MASK can fly where the owner sees
the white mask; no other profile carries Scatterer or EVE. The provisioned copy is
PERMANENT (owner, 2026-12-03): it is kept for later mod-compatibility testing, and
nothing tears it down or removes it automatically (`--remove` refuses copy 1 and
`--remove-finished-profile` refuses this profile, both by design,
no tool deletes a copy on its own, a full run provisions only the profiles its plan
flies). Five profile keys, all optional and absent from every other profile
(`test_base_install.SteamMirrorProfileTests` pins that), make it work; a profile without
them behaves exactly as before:

- `baseInstall` may be ABSOLUTE (`provlib.resolve_base_install`: a Windows or POSIX
  absolute path is taken as given, a relative one joins the umbrella root as always).
  Every phase reads the base where it read the dev install (mutable surface,
  settings.cfg, buildID64, the BUILD-TT Managed references, the Parsek aux fallback),
  except the Squad / SquadExpansion junction targets of a read-only base (below).
- `baseInstallReadOnly = true`: the base is never written and shares no file with the
  copy: a hard link makes the two names ONE file, and .NET `File.WriteAll*`,
  `StreamWriter` and `ConfigNode.Save` rewrite a file in place. The KSP data dir's
  shared Unity asset files are copied and the SF9 relink pass is skipped (`provlib.profile_links_shared_assets`). The provision run also
  never clears an attribute of a file that has more than one name
  (`provision._unlink_existing_file`: the read-only attribute belongs to the FILE, so
  clearing it through an instance name would change the base's file); such a refusal
  surfaces instead. Squad / SquadExpansion are junctioned to the umbrella's DEV
  install (`provlib.stock_payload_install`), never to the base: a junction carries every
  write to its target, and KSP does write there (each start rewrites
  `Squad/squadcorefx.ksp` and `Squad/KSPedia/squadcorefx.ksp`, the editor saves part
  pictures under `Parts/@thumbs`; todo STEAM-MIRROR-WROTE-INTO-STEAM). CLONE refuses a
  dev install of another KSP build than the base (EC-3). For the owner's install on
  2026-12-24 the copy is about 11.5 GB.
- `baseGameDataCopy = "all"` replaces `devSourcedMods` (both at once is refused by
  `provlib.validate_base_install_profile`, checked in `main`). At the start of `run`
  (`provision._expand_base_gamedata`) the base GameData is listed and
  `provlib.expand_base_gamedata_profile` sets `devSourcedMods` to every entry, folders
  and loose files alike (`ModuleManager.4.3.0.dll`, `Blackrack_TUFX.cfg`), minus
  `provlib.base_gamedata_exclusion_reason`'s set: Squad / SquadExpansion
  (`stock-junction`), the stack folders kRPC / KRPC.MechJeb / MechJeb2 / Parsek /
  TestingTools, case-insensitive (`stack-install`; the stack installs its own pins), the
  four ModuleManager cache files (`mm-cache`, regenerated on first boot) and
  `baseGameDataExclude` (`profile-exclude`). From there every entry is an ordinary
  dev-sourced mod: copied, content-hashed, re-hashed by VERIFY, re-copied by `--repair`.
- The enumeration is recorded under the manifest's `baseGameData` (base path, copied
  names, excluded names with their reason, the profile's own exclude list; not an
  admission key), and VERIFY re-lists the base GameData: an entry added to or removed
  from it since is drift `baseGameData.folders`, which no targeted repair converges (a
  full re-provision re-enumerates).
- `cloneSkipTopLevel` adds top-level names the mutable-surface copy skips
  (case-insensitive) on top of `CLONE_SKIP_TOPLEVEL`: steam-mirror skips the owner's
  `CKAN` registry, `ckan.exe` and KSP's `PartDatabase.cfg` cache.

Its `[settings]` applies only the unattended, window and determinism keys over the
owner's settings.cfg and keeps his graphics (quality preset, texture, shadow and
terrain shader quality, anti-aliasing): render lanes must draw what he sees, and
Parallax needs the high terrain shader. Nothing in it is pinned, so a Steam-side mod
update changes the copy at the next provision. kRPC port block 50100. A dry run
(`provision.py --profile steam-mirror --dry-run`) lists the enumeration and logs, per
entry and in total, the bytes the clone would copy. In no cadence tier.

**No copy leads out of the umbrella.** A junction shares a whole folder and a hard link a
file, so a copy that shares either with a game outside the umbrella changes that game when
it flies. `lib/outsidelinks.py` lists every such path of a copy, also inside the folders
its junctions lead to (a copy is only as safe as the dev install's Squad), about 1 s per
copy. It holds for EVERY profile, at four places:

- PREFLIGHT, before the provision log opens inside the copy, refuses a copy whose own
  folder, a folder above it, its GameData or its GameData/Parsek is a link out (EC-16).
- CLONE, before it writes, refuses a junction target that lies outside the umbrella
  or leads out of it (EC-16, `provision._check_clone_sources`).
- CLONE places every entry that leads out again although its content hash matches, and
  removes one the profile no longer has; VERIFY then drifts `outsideLink.<path>` for
  whatever is left, which no targeted repair converges. SETTINGS unlinks `settings.cfg`
  before it writes it, since CLONE leaves that file to it.
- `run.py` ADMIT refuses the copy as drift (`INVALID`, no launch), so a link made after the
  provision does not fly either.

Links between the copies and the dev install stay (Squad, SquadExpansion, the shared Unity
asset files). A mod manager can link the dev install's own mods to another install's; the
copies take those as real copies, and CLONE catches one below Squad.

**Pinned optional mods.** An `[[optionalMods]]` entry carrying `pin = "<pins.toml
table>"` is never looked up in the dev GameData. Its pins table is `kind =
"gamedata-mod"` with `downloadUrl`, `sha256`, `version` and `gamedataFolders` (the
GameData entries the zip installs: folders, and a bare `.dll` that sits directly in GameData, such as
`999_Scale_Redist.dll`; everything else in the zip, a bundled copy of another mod included, stays out).
An entry may be one level deeper (`SpaceY/SpaceYExpanded`), for two releases that share a GameData folder:
each pin owns, clears and hashes its own subfolder, and a pin on the parent folder clashes with it. The
optional `gamedataRoot` names the zip's GameData folder when it is nested or spelled another way
(`Mk2Expansion-1.9.1.4/GameData`, `Gamedata`); only entries under it are then read.
Every GameData entry has one owner: `provlib.pinned_mod_conflicts` aborts EC-13 before any download when
two of a profile's pins declare the same name, or a pin declares one that the profile copies from the
dev install or that the stack or the stock payload owns (case-insensitive). DOWNLOAD fetches it through the shared artifact
cache exactly like the stack zips (`provlib.pinned_mod_artifacts`, only for a
profile that names it). INSTALL (`provision._install_pinned_mods`) reads the cache entry
once and re-hashes it in memory, aborts EC-3 when the zip carries nothing for a declared name,
scoped-deletes each declared folder and extracts it
(`provlib.plan_pinned_mod_install`: an entry with a `..`, `.` or empty segment, or one that leaves its declared folder, is dropped by `pinned_mod_entry_stays_in_folder`, and `gamedata_dest_escapes` still guards every destination). The result is recorded under the
manifest's top-level `pinnedMods` (folder -> pin, version, zip sha256, tree-hash; not an
admission key), which VERIFY re-hashes. A drift there has no targeted `--repair`; a plain
re-provision re-extracts it. The cache seeder (`plan_cache_seed`) accepts pinned-mod zips
too. A pinned mod's zip is kept in the shared cache only, never in the worktree's own `.cache`, and the
EC-6 free-space check counts the bytes the pinned mods unpack to (read from the cached zips); a dry run
logs the same number per mod.

### Version manifest: `<instanceDir>/GameData/Parsek/provision-manifest.json`

Emitted per instance. The harness reads it at startup and refuses to run on
mismatch (plan section 9/10).

**Path decision (unified).** All three provisioning artifacts -- the manifest
(`provision-manifest.json`), the log (`provision-log.txt`), and the lock /
incomplete markers (`.provision.lock`, `.provision-incomplete`) -- live together
under `<instanceDir>/GameData/Parsek/` so they travel with the mod folder and are
trivially found by the harness. This is safe because KSP's `GameDatabase` only
loads `.cfg` (and asset) files and IGNORES `.json` / `.txt` / dotfiles, so the
manifest, log, and lock never become phantom config nodes or get parsed by KSP.

```json
{
  "schema": 1,
  "profile": "stock-minimal",
  "generatedUtc": "2026-07-11T14:32:07Z",
  "provisionScriptCommit": "<git HEAD of the worktree that ran provision.py>",
  "kspVersion": "1.12.5",
  "instanceDir": "automation/stock-minimal",
  "slot": "stock-minimal",
  "copy": 1,
  "krpcRpcPort": 50000,
  "krpcStreamPort": 50001,
  "components": {
    "krpc":        { "kind": "release-zip", "tag": "v0.5.4", "commit": "11f1f13...", "sha256": "...", "installedDlls": {"KRPC.dll": "sha256...", "KRPC.Core.dll": "sha256...", "KRPC.SpaceCenter.dll": "sha256..."} },
    "testingtools":{ "kind": "built-shim", "krpcRef": "v0.5.4", "dllSha256": "...", "sourceFiles": ["OrbitTools.cs","TestingTools.cs"], "capabilities": ["LoadSave","RemoveOtherVessels","SetCircularOrbit","SetOrbit","ClearRotation","ApplyRotation"], "bootChannel": "parsek-seam-LoadGame", "autoLoaderAbsent": true, "missing": ["autoLoadFlags","Quit","SetLanded"] },
    "mechjeb2":    { "kind": "release", "buildNumber": "2.15.x.x", "sha256": "..." },
    "krpc_mechjeb":{ "kind": "git", "fork": "genhis", "tag": "v0.7.1", "commit": "398bc33...", "dllSha256": "...", "pairedKrpc": "v0.5.4" },
    "parsek":      { "kind": "staged-build", "assemblyVersion": "0.10.x", "dllSha256": "...", "stagedFrom": "Source/Parsek/bin/Debug/Parsek.dll", "sourceCommit": "<git HEAD>", "signatureStrings": {"<distinctive-utf16>": 1} }
  },
  "devSourcedMods": { "000_Harmony": "treehash...", "ModuleManager.4.2.3.dll": "sha256...", "PersistentRotation": "absent-source" },
  "junctionTargets": { "GameData/Squad": "<devInstall>/GameData/Squad", "GameData/SquadExpansion": "<devInstall>/GameData/SquadExpansion", "KSP_x64_Data/StreamingAssets": "<devInstall>/KSP_x64_Data/StreamingAssets" },
  "settingsDeltasApplied": { "FRAMERATE_LIMIT": "60", "QUALITY_PRESET": "0", "...": "..." },
  "settingsBaseSha256": "<hash of dev settings.cfg the deltas were applied over>",
  "settingsFinalSha256": "<sha256 of the instance settings.cfg as written; VERIFY re-hashes it>",
  "krpcSettingsSha256": "<sha256 of the stamped GameData/kRPC/PluginData/settings.cfg (F3 hands-free stamp); VERIFY re-hashes it>",
  "buildId64Sha256": "<sha256 of the instance KSP_x64_Data/../buildID64.txt; asserts actual KSP version vs pins.kspVersion>",
  "mutableSurfaceManagedStat": { "fileCount": 123, "bytes": 45678901 },
  "verify": { "utf16GrepPassed": true, "dllHashMatchesStaging": true, "settingsFinalHashMatches": true, "buildId64Matches": true, "kspRunningAtProvision": false }
}
```

The harness admission check compares (profile name, kspVersion, every component
pin+hash, Parsek `dllSha256` and `signatureStrings`, `settingsDeltasApplied`)
against its expected pins. Any mismatch => refuse to run with the diff printed.

### Provisioning log: `<instanceDir>/GameData/Parsek/provision-log.txt`

Append-only, one decision per line, harness-archivable (plan section 10 triage).
Format mirrors ParsekLog: `[Provision][LEVEL][Step] message`. Every component
decision (found / installed / skipped / drift / repaired), every hash, every
abort reason. See Diagnostic Logging.

## Behavior

Location decision: the script and its data live under a new `harness/provision/`
package (`harness/provision/provision.py`, `pins.toml`, `profiles/`), keeping
automation tooling under the same `harness/` root the plan establishes for
`harness/scenarios/` and `harness/run.py`, and separate from `scripts/` (which
holds dev-facing build/release/log tools). Entry point:
`python harness/provision/provision.py --profile stock-minimal [--repair] [--dry-run]`.

Steps run in this order; each is idempotent and logged.

- **PREFLIGHT.** Resolve the umbrella root (`Code\Parsek`). Assert the dev
  install, the `mods/` clones, and `pins.toml` exist. Assert KSP is not running
  against any target instance (EC-1). Load the profile. On `--dry-run`, compute
  and print the plan and drift, write nothing.

- **PIN.** Read `pins.toml`. For git-pinned components (`krpc`, `krpc_mechjeb`),
  in the LOCAL clone run read-only `git rev-parse <tag>` and assert it equals the
  recorded `commit` (guards a moved/retagged ref). Do NOT check out the clone;
  read via `git show <ref>:<path>` / `git archive <ref>`. Record the resolved
  commits. Emit the GT-2 capability warning to the log: kRPC v0.5.4 TestingTools
  has no auto-load flags / `Quit` / `SetLanded`; the harness must drive the
  instance BOOT via the M-A2 `LoadGame` verb (the boot channel; kRPC RPCs are
  not available at the main menu, so the boot cannot go through a kRPC RPC),
  quit via the M-A2 `FlushAndQuit` verb, and land fixtures via `SetOrbit`, not
  `SetLanded`. The TestingTools `LoadSave` RPC remains an OPTIONAL in-game-only
  convenience (a mid-flight re-load once a scene is up), never the boot path.
  This step depends on M-A2 shipping the `LoadGame` verb; without it there is no
  main-menu boot channel and the automation instance cannot leave the menu.
  - Tag choice: default pin is v0.5.4 (stable, GT-1). If a profile explicitly
    sets `krpc.mode = "commit"` to a master commit for the auto-load flags, PIN
    logs a loud AMBER: the flags come with an unreleased kRPC ABI and force the
    PAIR re-decision (darchambault 0.8.1). v0.5.4 remains the recommended pin
    because the M-A2 seam already covers boot (the `LoadGame` verb) and
    commit-safe quit (`FlushAndQuit`), so the master auto-load flags buy little
    for real ABI risk.

- **DOWNLOAD.** For `krpc`, `krpc_mechjeb` and `mechjeb2`, fetch the pinned release
  zip, verify sha256 against `pins.toml` (EC-6 disk, EC-3 drift), and write it to the
  per-worktree cache (`harness/provision/.cache/<url basename>`, which INSTALL reads).
  **Shared artifact cache (2026-09-22).** Before any download DOWNLOAD consults the
  umbrella-level cache `<umbrella>/automation/.artifact-cache/<sha256>`, keyed by the
  COMMITTED sha256 (lowercase hex, the entry name is the hash, so an entry can only be
  used for the artifact whose pin names it). The entry is re-hashed on every use and
  never trusted blindly: a hit (re-hash equals the pin) skips the download; a present
  entry that hashes to anything else is CORRUPT, is ignored, and is atomically replaced
  (tmp + `os.replace`) by the verified download (the entry is read once and those same
  bytes are hashed and used, so nothing can swap it between check and use); a miss downloads and populates the
  same way. Only verified bytes that also passed the GT-5 layout check are written, and
  a cache write failure is a Warn, never an abort. The decision is pure
  (`provlib.decide_artifact_fetch`, `artifact_cache_key`, `pinned_release_artifacts`);
  the hashing and file I/O are `provision._fetch_artifact` / `_write_cache_entry`.
  Dry-run reports `artifact-cache=cache-hit|cache-miss|cache-corrupt` per artifact and
  reads nothing from the network. It exists because every fresh worktree used to
  re-download every zip, and a rotted upstream (the MechJeb2 jenkins artifact URL now
  answers 404) failed provisioning until a zip was copied over by hand and the pin
  re-pointed at a `file:///` URL. SEEDING: `python harness/provision/provision.py
  --seed-cache-from <dir>` (repeatable; no `--profile`, no network, no instance touched,
  no machine lock needed because entries are content-addressed and atomically placed)
  hashes every regular file directly in `<dir>` (an unreadable file is a Warn and is
  skipped), copies the ones whose hash equals a pinned sha256 (the file name is
  irrelevant), re-hashes each copy, and exits 0 only when every pinned artifact with a
  recorded sha256 is cached and verified (an OPEN pin has no cache key and is left out
  of that count); `--dry-run` lists the copies. Seeding writes by sha256 ALONE and runs
  no GT-5 layout check: the kRPC zip's layout is checked when DOWNLOAD takes the entry
  on a cache hit, before INSTALL, exactly as for a download. A live seed also removes
  writer temp files (`<sha256>.tmp-<pid>`) older than an hour
  (`provlib.is_stale_cache_tmp`); a younger one may be another worktree mid-copy. The
  usual source is another worktree's `harness/provision/.cache`
  (`provlib.plan_cache_seed`). If `releaseZipSha256`/`sha256` is `OPEN`, download,
  compute, print the hash, and ABORT asking the maintainer to record it (never
  silently trust an unverified artifact). Confirm GT-5: assert the kRPC zip
  contains `KRPC.Core.dll` + `KRPC.SpaceCenter.dll` + `Google.Protobuf.dll` and
  does NOT contain `TestingTools.dll`.

- **BUILD-TT.** Build TestingTools from source at the pinned kRPC ref via a
  standalone shim (GT-4): the script extracts the TWO source files with
  `git archive v0.5.4 tools/TestingTools/src/{OrbitTools,TestingTools}.cs`
  into a temp build dir -- `AutoLoadGame.cs` and `AutoSwitchVessel.cs` are
  DELIBERATELY DROPPED (at v0.5.4 `AutoLoadGame` unconditionally auto-loads
  `saves/default/persistent.sfs` 15 frames after `MAINMENU`, which would race the
  seam's `LoadGame` boot; save selection is the seam's job, M-A2). The script
  writes a generated `TestingTools.shim.csproj`
  (`TargetFramework net472`, `NoStdLib` off) that references (GT-9 pattern):
  - KSP DLLs from `<devInstall>\KSP_x64_Data\Managed\` via `HintPath`
    (`Assembly-CSharp`, `UnityEngine.CoreModule`, plus the modules TestingTools
    uses);
  - `KRPC.Core.dll` and `KRPC.SpaceCenter.dll` (KRPC.Service attributes +
    `Services.Vessel`) and `Google.Protobuf.dll` from the extracted kRPC release
    zip's `GameData/kRPC/`;
  - a script-authored minimal `AssemblyInfo.cs` (replacing the bazel-generated
    one).

  Invocation: `dotnet build TestingTools.shim.csproj -c Release`
  (fallback `msbuild /t:Rebuild /p:Configuration=Release` if `dotnet` cannot
  resolve the net472 reference assemblies). Output `TestingTools.dll` is hashed
  and cached. On build failure, ABORT with the compiler output and the exact
  missing-reference (EC-4). Never install a stale/previous TestingTools.dll.

- **PAIR.** Resolve KRPC.MechJeb (GT-6). If `krpc.tag == "v0.5.4"`, assert
  `krpc_mechjeb.fork == "genhis"` and `tag == "v0.7.1"` (CHANGELOG-proven pair)
  and build/stage its DLL from `mods/KRPC.MechJeb` at v0.7.1 against the release
  KRPC.dll/KRPC.Core.dll/KRPC.SpaceCenter.dll. If a non-v0.5.4 kRPC is pinned,
  the pairing is UNVERIFIED locally: log AMBER with the exact decision procedure
  (web-verify at install time) -- `check the darchambault 0.8.1 release notes /
  the genhis release matrix at https://github.com/Genhis/KRPC.MechJeb/releases
  and https://github.com/darchambault/KRPC.MechJeb/releases for the fork+tag
  whose "Updated for kRPC <ver>" line matches the pinned kRPC and whose MechJeb
  line matches the pinned MJ build` -- and ABORT rather than guess.

- **CLONE.** Create `<instanceDir>` by copying the dev install. Disk strategy
  (GT-8, ~5-8 GB): copy the small mutable surface fully (`KSP_x64.exe`,
  `KSP_x64_Data` EXCEPT the large read-only asset bundles, `settings.cfg`,
  `Internals`, top-level files) and **junction the bulk read-only trees** on
  Windows via `mklink /J`: `KSP_x64_Data\StreamingAssets` and the stock
  `GameData\Squad` / `GameData\SquadExpansion` asset payloads point back at the
  dev install (read-only). `Squad` / `SquadExpansion` are stock payloads (they
  ship with KSP and never change between builds of the same KSP version), so the
  drift risk of junctioning them is negligible; they are therefore NOT listed in
  `devSourcedMods` and are junctioned like the other stock asset trees. Junction
  chosen over hardlinking because KSP asset dirs are large trees where a single
  directory junction is O(1) and trivially re-pointable, and over full copy
  because two profiles would otherwise cost 10-16 GB. Non-stock GameData mod
  folders that the profile lists as `devSourcedMods` and are content-hashed are
  COPIED (not junctioned) so a dev GameData change cannot silently drift an
  instance mid-campaign. Record each junction target in the manifest
  (`junctionTargets`; EC-8: junction-target-moved is a verify failure).

  **Shared asset files (2026-12-02).** KSP 1.12.5 has no `StreamingAssets`
  (`provlib.STOCK_JUNCTION_TREES` is empty), so its ~3.7 GB of read-only Unity
  asset files sit directly in `KSP_x64_Data` (`sharedassets*`, `resources.*`,
  `level*`, `globalgamemanagers*`; `provlib.ksp_data_file_is_shared_asset`) and
  were copied into every install copy. CLONE now HARD-LINKS those files from the
  dev install (`_link_or_copy`, a copy when no link can be made), and when SF9
  skips the bulk copy the relink pass (`_relink_shared_assets`) turns a copy
  cloned before this change into links, one file at a time and only when it is
  byte-identical (sha256) to the dev file, through a temporary name so a
  failure (KSP holding the file) leaves the copy. Every CLONE copy or link into
  an install copy unlinks the old name first (`_unlink_existing_file`, which
  clears a read-only attribute when the unlink is refused), so no copy ever
  writes through a link into the dev install or another copy, and removing a
  copy drops only its names. The other writers (DEPLOY, zip extraction,
  settings) only write under GameData and the settings files, never a linked
  name. Managed DLLs, `boot.config`, `app.info`,
  `Plugins` and `Resources` stay real copies (the SF9 Managed stat gate reads
  them). KSP never writes these asset files; a KSP version change on the dev
  install moves `buildID64`, which re-runs the full CLONE.

- **SETTINGS.** Read the dev `settings.cfg`, record its sha256
  (`settingsBaseSha256`), apply the profile's `[settings]` deltas as pure
  key-replacements (line-oriented, preserve unknown keys/order), write to the
  instance `settings.cfg`. Suppress popups where the game exposes a setting
  (e.g. disable the update/launcher nag, `CHECK_FOR_UPDATES = False` if present).
  Record `settingsDeltasApplied` and the sha256 of the final written instance
  `settings.cfg` (`settingsFinalSha256`) so VERIFY (and the harness) can detect a
  manual edit made OUTSIDE the delta keys, which the per-key delta comparison
  alone would miss.

- **DEPLOY (Parsek).** Never touch the dev instance's GameData. Copy the Parsek
  build from the STAGING location (guard the sibling-worktree bin/Debug race,
  `.claude/CLAUDE.md`):
  1. Determine the source build. Default `Source/Parsek/bin/Debug/Parsek.dll` in
     the current worktree; require `--parsek-dll <path>` if ambiguous.
  2. Copy source -> `harness/provision/.stage/Parsek.dll`; compute sha256.
  3. Copy stage -> `<instanceDir>/GameData/Parsek/Plugins/Parsek.dll`; re-hash
     the installed file; assert it equals the stage hash (EC-9 lock/partial).
  4. UTF-16 grep verification (`.claude/CLAUDE.md` recipe): confirm one or more
     distinctive UTF-16-LE signature strings appear in the installed DLL with
     the expected counts. The signature set is read from a small pinned list so
     the check survives builds; counts recorded in the manifest.
  Also copy the rest of the Parsek GameData folder (version file, toolbar
  textures) from the dev-sourced `Parsek/` EXCEPT `Plugins/Parsek.dll` (which
  comes from staging) and EXCEPT any existing `provision-manifest.json`.

- **INSTALL (stack payloads).** Extract the kRPC release into
  `<instanceDir>/GameData/kRPC/`; drop the built `TestingTools.dll` alongside;
  extract MechJeb2 into `GameData/MechJeb2/`; drop `KRPC.MechJeb.dll` into
  `GameData/kRPC/` (per its README). Hash every installed DLL into the manifest.
  Then STAMP `GameData/kRPC/PluginData/settings.cfg` for unattended operation
  (F3): kRPC ships it with `autoStartServers=False` / `autoAcceptConnections=False`
  / `confirmRemoveClient=True`, which force a manual in-game click every launch;
  the stamp flips those three flat keys to `True` / `True` / `False` (editing the
  shipped file in place, or synthesizing a minimal `KRPCConfiguration { ... }` node
  when the zip carried no settings.cfg), leaves every other key untouched, and
  records `krpcSettingsSha256` over the written bytes so a later manual kRPC
  settings edit is caught as VERIFY drift. The stamped file is NOT a DLL, so it is
  outside the `installedDlls` hash set (no double-count).

- **MM CACHE.** Delete the copied `ModuleManager.ConfigCache`, `ConfigSHA`,
  `ModuleManager.Physics`, `ModuleManager.TechTree` from the instance GameData so
  ModuleManager regenerates them against the instance's actual mod set on first
  boot (EC-2). Rationale: the dev cache reflects the dev mod set; a stock-minimal
  instance with a stale modded cache would load phantom patches. Regenerate, do
  not copy.

- **MANIFEST.** Write `provision-manifest.json` atomically (tmp + rename) with
  every component pin, hash, settings delta, junction target, timestamp, the
  provisioning script's git HEAD, the final instance `settings.cfg` sha256
  (`settingsFinalSha256`, N-4), and the instance `buildID64.txt` sha256
  (`buildId64Sha256`, N-5, cross-checked against `pins.kspVersion`).

- **VERIFY.** Re-read the instance from scratch and cross-check against the
  just-written manifest: every recorded DLL hash matches the on-disk file; the
  UTF-16 grep still passes; junction targets resolve; `settings.cfg` contains the
  deltas AND its full-file sha256 matches `settingsFinalSha256` (catches a manual
  edit outside the delta keys, N-4); the stamped kRPC `PluginData/settings.cfg`
  sha256 matches `krpcSettingsSha256` (F3, catches a manual kRPC settings change);
  and the instance `buildID64.txt` sha256
  matches `buildId64Sha256`, which pins the ACTUAL instance KSP version against
  `pins.kspVersion` (catches an instance built from a different KSP build than the
  pin claims, N-5). This catches a mid-run clobber (EC-10). On `--repair`, a
  detected drift triggers a targeted re-install of only the drifted component,
  then re-VERIFY. Without `--repair`, drift is reported and the run exits
  non-zero.

Idempotency: re-running with the same pins recomputes hashes, finds every
component already at its pinned hash, logs `skip (up-to-date)` per component, and
converges without rewriting bytes. Only drift or a pin change triggers work.

### Provisioning slot copies (`--copy K`, `--copy K --remove`; 2026-11-14)

Parallel harness runs (todo PARALLEL-HARNESS-RUNS; `harness/README.md`,
"Install slots") fly lanes on several install copies of one profile. A copy is
a SLOT; the contract (names, ports, lock paths) is `harness/lib/slots.py`.

- **Layout.** `--copy 1` (the default) is the profile's own `instanceDir`,
  exactly as before slots existed. `--copy K` for K >= 2 provisions
  `automation/<profile>-<K>` through the same phases (CLONE with the same
  junctions, the same pinned stack, the same DEPLOY of this worktree's
  `Parsek.dll`), so every copy of a profile admits on the same projection.
  The slot name is the instance dir's basename. Measured on the owner's PC: a
  copy is about 4.4 GB on disk (Squad and SquadExpansion are junctions), and
  each running copy takes about one CPU core, 4 GB of RAM working set (9.4 GB
  commit) and 5 GB of VRAM, so 2 copies fit beside the owner's own work and 3
  when the owner is away.
- **kRPC ports.** The SETTINGS phase stamps the golden kRPC settings with the
  slot's ports: profile base (stock-minimal 50000, stock-tree 50020,
  modded-compat 50040, modded-restock 50060, c1-career 50080, steam-mirror 50100,
  modded-realchute 50120, modded-parts 50140, modded-planets 50160,
  modded-sites 50180, modded-planes 50200, modded-rockets 50220,
  modded-bluedog 50240, modded-discovery 50300, modded-procedural 50320,
  modded-nertea 50340, modded-b9aero 50360, modded-stations 50380, modded-usi 50400, stock-nofixes 50420, modded-minor-planets 50440, modded-sterling 50460, modded-raidernick 50480, modded-terrain 50500, modded-strategia 50520, modded-starship 50540, modded-range 50560, modded-ferram 50580, modded-lights 50600, modded-background 50620, modded-wildblue 50800, modded-realplume 50640, modded-funding 50660, modded-rescale 50680, modded-cryo 50700, modded-avalanche 50720, modded-krash 50760, modded-kiu 50780, modded-seamless 50840, modded-buffalo 50820, modded-paint 50740, modded-pbr 50900, modded-scrapyard 50880, modded-jnsq 50860, modded-wheels 50940, modded-sunkworks 50920) + `2*(K-1)` for RPC and the next port for the stream.
  Copy 1 of stock-minimal keeps 50000/50001. run.py stamps the same bytes
  before every launch, so copy 1 of stock-tree and modded-compat moves to
  50020 / 50040 on its next provision or its next run, with no re-provision
  required.
- **Manifest keys.** `slot` (the slot name), `copy` (K), `krpcRpcPort`,
  `krpcStreamPort`; `instanceDir` is the copy's own relative dir. None is an
  admission key.
- **VERIFY rule.** The kRPC settings re-hash expects the SLOT's stamp
  (`provlib.krpc_settings_verify_reason`): `ok`, `not-recorded` (no kRPC in the
  stack) and `absent-on-disk` pass; `manifest-mismatch` (the file changed after
  the stamp) and `not-slot-stamp` (file and manifest agree but carry another
  slot's ports, e.g. a manifest written before slots existed) are drift.
  `--repair` re-stamps; a plain provision re-stamps on every pass.
- **EC-10 for slots.** After taking the machine lock, PREFLIGHT reads every
  `automation/.ksp-slot-*.lock` and aborts `EC-10` while any is LIVE (holder
  pid alive and lease not expired): a parallel runner that lost its machine
  lock may still have a KSP flying in some copy. Dry-run decides the same and
  writes nothing.
- **Free-space margin.** Copy 1 must leave 512 MiB free after the clone (as
  before); a copy K >= 2 must leave 8 GiB (`provlib.free_space_margin_bytes`),
  because an extra copy is optional capacity and must not eat the owner's
  working space on the same volume.
- **Removal safety (`--copy K --remove`).** Deletes copy K >= 2 only. It
  refuses copy 1 (`EC-PRE`), a dir that aliases the dev install or is itself a
  link (`EC-16`), takes the machine lock like a provision (`EC-10` when held),
  refuses while that slot's own lock is live (`EC-10`) or while a KSP runs from
  the dir (`EC-1`, path-scoped: exe paths via `QueryFullProcessImageNameW`, an
  unreadable path counts as running). It then UNLINKS every junction / link in
  the tree first (the link itself, never its target) and only then deletes the
  tree, so the delete can never follow a junction into the dev install. It logs
  to stdout only, since the instance's `provision-log.txt` is being deleted.
  `--remove` with `--repair` is refused.
- **A finished profile's own copy (`--remove-finished-profile`; owner, 2026-12-28:
  "yes, if they're disposable").** The one option that deletes copy 1, for the owner's
  cleanup command; a test session never passes it. Same guards as above, no other
  option beside it but `--dry-run`, and `EC-PRE` for `provlib.ALWAYS_KEPT_PROFILES`
  (stock-minimal, steam-mirror, modded-parts). Whether a profile is finished is the
  cleanup command's list, not decided here. The gain is small: 3.44 GB of
  each copy are hard links to the dev install, so a copy frees 0.3 to 3 GB.

## Edge Cases

Each: trigger -> expected behavior -> v1 or deferred.

- **EC-1 KSP running during provisioning.** Trigger: a KSP process holds an
  instance's files (or the dev install) open. Expected: PREFLIGHT detects the
  running process (by window/exe path against target instance dirs) and ABORTS
  before any write, with a clear "close KSP for instance X" message. Never
  half-provision. v1.
- **EC-2 Stale ModuleManager cache.** Trigger: dev GameData's MM cache reflects
  a different mod set than the target profile. Expected: MM CACHE step deletes
  the copied cache so it regenerates on first boot; never copy the cache. v1.
- **EC-3 GameData mod version drift between profiles / vs manifest.** Trigger: a
  dev-sourced mod folder changed since the instance was built. Expected: VERIFY
  compares the content tree-hash to the manifest; mismatch => drift report (or
  `--repair` re-copies that folder). v1. Two live-run revisions: (a) the tree-hash
  prunes runtime-writable dirs (the `PluginData` convention,
  `provlib.is_runtime_writable_dir`) because the game writes caches there on
  every launch (KSPCommunityFixes/PluginData/TextureCache) and hashing them
  would re-drift the instance per run; (b) both the CLONE-path copy and repair
  scoped-delete a pre-existing instance mod DIRECTORY before re-copying, since
  a merge-copy cannot remove injected extra files (single-file mods are exactly
  replaced by the copy and skip the pre-clear). (c) M-A6.2 SF10 adds a
  per-component installed-file inventory so an ADDED file inside a STACK
  component's folder (`GameData/kRPC` beside the hashed DLLs) also drifts, which
  the whole-tree content-hash never covered; the inventory records PluginData
  files for visibility but tolerates add/change/remove there (same runtime-writable
  rationale as (a)). See the "M-A6.2" section below.
- **EC-4 TestingTools build failure vs KSP DLL version.** Trigger: BUILD-TT
  cannot resolve a reference or the source does not compile against the pinned
  KSP DLLs. Expected: ABORT with compiler output and the missing reference;
  never fall back to a stale TestingTools.dll. v1.
- **EC-5 Manifest mismatch at harness start.** Trigger: the harness finds a
  manifest whose pins/hashes differ from its expectations. Expected (harness
  side, specced here): refuse to run, print the field-level diff, exit
  non-zero. The setup script guarantees the manifest is written last and
  atomically so a present manifest always describes a completed provision. v1.
- **EC-6 Disk exhaustion.** Trigger: CLONE or DOWNLOAD runs out of space
  (two 5-8 GB instances + caches). Expected: pre-check free space against an
  estimate before CLONE; on write failure mid-copy, ABORT and leave a
  `.provision-incomplete` marker under `<instanceDir>/GameData/Parsek/` so
  VERIFY/next-run treats it as not-provisioned (never a silent partial). v1.
- **EC-7 Windows path length.** Trigger: deep KSP asset paths under a long
  umbrella root exceed 260 chars during copy. Expected: use extended-length
  paths (`\\?\` prefix) for all file ops; if still exceeded, ABORT naming the
  offending path. v1.
- **EC-8 Junction target moved/deleted.** Trigger: a junctioned read-only tree's
  target (dev install) was moved or removed. Expected: VERIFY resolves each
  recorded junction target; a dangling junction is a verify FAILURE with a
  repair hint (re-run CLONE). v1.
- **EC-9 Parsek.dll locked / partial copy.** Trigger: the instance's Parsek.dll
  is held open, or the copy is truncated. Expected: DEPLOY hashes the installed
  file and asserts it equals the stage hash; a lock (EC-1 should have caught it)
  or partial copy fails the hash and ABORTS. Never trust an mtime-only copy. v1.
- **EC-10 Two provisioning runs racing.** Trigger: two `provision.py` invocations
  target the same instance concurrently. Expected: a lockfile
  (`<instanceDir>/GameData/Parsek/.provision.lock` with pid + timestamp) is acquired at
  PREFLIGHT; a second run sees the lock and ABORTS. Stale locks (dead pid) are
  reclaimed. v1. AMENDED: the per-instance `.provision.lock` was replaced on
  2026-08-02 by the machine lock `<umbrella>/automation/.ksp-machine.lock`,
  shared with `run.py` and the parallel runner, and since 2026-11-14 EC-10 also
  fires while any live slot lock exists (see "Provisioning slot copies").
- **EC-11 Sibling-worktree bin/Debug race clobbers the staged DLL.** Trigger: a
  concurrent `cd Source/Parsek && dotnet build` in another worktree overwrites
  `bin/Debug/Parsek.dll` between source-select and stage-copy. Expected: DEPLOY
  copies to staging FIRST, hashes the STAGE (not the source), and installs from
  the stage; the stage is immutable for the rest of the run. If the source hash
  differs from the stage hash on a later re-read, log AMBER (informational: the
  dev build changed) but the installed instance is defined by the stage. v1.
- **EC-12 optional mod absent from dev GameData (GT-8).** Trigger: a profile lists
  an UNPINNED optional mod the dev install lacks. Expected: record `absent-source` in
  the manifest; fail only if the profile marks it `required = true`; otherwise proceed
  and log a WARN. v1. PersistentRotation left this path on 2026-09-26: it is a pinned
  optional mod, and a missing or corrupt cache entry aborts INSTALL (EC-4 / EC-3).
- **EC-13 kRPC release sha256 unrecorded (OPEN pin).** Trigger: `pins.toml` has
  `sha256 = "OPEN"`. Expected: DOWNLOAD computes and prints the hash, then
  ABORTS asking the maintainer to commit it. Never install an unverified
  artifact. v1.
- **EC-14 Wrong kRPC/KRPC.MechJeb pairing under a non-v0.5.4 pin.** Trigger: a
  master kRPC commit is pinned; genhis 0.7.1 ABI may not match. Expected: PAIR
  detects the non-v0.5.4 pin, refuses to guess, prints the web-verification
  decision procedure, and ABORTS. Deferred: automated fork/tag selection.
- **EC-15 Dev settings.cfg missing a key a delta targets.** Trigger: a profile
  delta names a key absent from the dev settings.cfg. Expected: settings-delta
  application APPENDS the key (KSP tolerates it) and logs it; a delta key that is
  a known typo (not in a validated key set) is a WARN. v1.
- **EC-16 Instance dir aliases the dev install.** Trigger: a profile's
  `instanceDir` resolves to the read-only dev install, or a parent/child of it,
  or a path not under `automation/` (a hand-edited or mis-merged profile).
  Expected: PREFLIGHT rejects it with the pure `check_instance_dir_alias`
  predicate and ABORTS before any write. The live primitives overwrite
  settings.cfg, copy the DLL, and DELETE the MM cache; aimed at the dev tree they
  would corrupt the clone source. v1 (guard is live; the destructive primitives
  it protects are the deferred live phases).
- **EC-17 A mod left behind by an earlier provision.** Trigger: a mod was taken out
  of a profile (or its folder or DLL changed name), and a copy made before that still
  holds it. CLONE and INSTALL place what the profile names and touch nothing else, so
  KSP loads the old mod and the lane flies another mod set than its profile says
  (2026-12-29: `modded-scrapyard` kept ProbesBeforeCrew and CommunityTechTree, PP-170
  INVALID twice). Expected: right after PREFLIGHT, before any write to the game, a
  provision (`--dry-run` and `--repair` too) refuses and names each one. It moves and
  deletes nothing: the folder may belong to another branch's profile. Move it out of
  GameData, for example to `logs/provision-leftovers/<copy>/`, and provision again.
  What counts (`provlib.leftover_gamedata_entries`): an entry of GameData the profile
  does not name that is or holds a `.dll` or `.cfg` outside PluginData, so what KSP and
  mods write themselves (the ModuleManager cache, `ScattererAtmosphereCache`) does not;
  and in a folder several pins share (`SpaceY`), only a path another pin declares.
  `provision.py --check-leftovers` lists them for every copy at once; it only reads and
  takes no lock.

## What Doesn't Change

- The dev install (`Kerbal Space Program/`) is never written: not its GameData,
  not its settings.cfg, not its saves. It is a read-only clone/payload source.
- The Parsek build system, the `-p:ForceKspDeploy` gate, and the intentional-only
  deploy behavior (`.claude/CLAUDE.md`) are untouched. This script does its own
  DEPLOY into automation instances and never invokes the csproj post-build copy.
- The umbrella `mods/` clones are NO LONGER read by default. BUILD-TT (git-show
  the shim sources) and PIN (peel-verify the pinned commit) now read from a
  module-owned clone under `harness/provision/.cache/<comp>-src` (see "Module
  boundary and submodule readiness" below); an existing `mods/krpc` can still be
  used via the optional `--krpc-src <path>` override. Either way the source is
  only ever read (`git show` / `git rev-parse`), never checked out to a new ref.
- The harness's scenario/coverage machinery (M-A5) is out of scope; this module
  only produces the instances and manifests it consumes.
- No changes to Parsek source, tests, or in-game hooks.

## Deferred to live execution

Reviewer findings deliberately deferred until the live provisioning phases land
(the guards and pure decisions above already fence them; each is one bounded
follow-up):

- **R5 -- deploy default source hardcodes the worktree name. RESOLVED (SF8).**
  `select_parsek_dll_source` no longer carries a hardcoded sibling-worktree
  default: the override wins, else this worktree's own `bin/Debug` build, else a
  live DEPLOY aborts EC-9 demanding `--parsek-dll` (a dry-run only warns).
- **R8 -- `_ksp_running_against` coarseness.** The EC-1 check matches ANY
  `KSP_x64.exe` process, not one bound to the target instance. Refine to the
  instance's own exe path (or a per-instance mutex/lockfile heartbeat) so an
  unrelated dev-install KSP does not block provisioning a different instance. PARTLY
  DONE 2026-11-14: `--copy K --remove` and the run.py slot children use the
  path-scoped check (`slots.exe_belongs_to_instance`); the provisioning EC-1
  check and the serial run.py zombie preflight stay coarse on purpose (see
  `harness/README.md`, "The machine lock").
- **R12 -- pre-EC-1 instance-local writes.** PREFLIGHT writes the `.provision.lock`
  before the KSP-running check. The lockfile is now removed on completion (owned
  locks only), but the ordering means one instance-local write precedes the EC-1
  gate; move the KSP-running check ahead of the lock write for a strictly
  no-write-before-gate PREFLIGHT.
- **R13 -- long-path `\\?\` prefix for live CLONE.** `is_path_too_long` flags an
  over-260-char instance path, but the live CLONE copy/junction primitives must
  actually USE the extended-length `\\?\` prefix on Windows to copy deep KSP
  asset trees; wire it when CLONE is implemented (EC-7).
- **R15 -- `apply_settings` nested-key scope.** Delta application matches
  top-level `KEY = value` lines only; a key that appears only inside a braced
  node is treated as absent and APPENDED at top level. Acceptable for the flat
  GT-8 keys pinned today; when a scoped/nested setting is ever targeted, extend
  the matcher with node-path scope (EC-15).
- **R11 (noted, kept).** The near-vacuous `test_capability_table_matches_design`
  (it restates the hand-authored capability + missing-vs-master tuples) is KEPT:
  it is a cheap guard against an accidental edit to the harness admission INPUT
  table. The authoritative capability proof remains the BUILD-TT reflection smoke
  over the real built assembly (already specced in the Test Plan); this unit
  test does not pretend to replace it.

### M-A6.2 (LANDED): idempotency + installed-file inventory

Both surfaced in the M-A6.1 fix-round review; each was a bounded follow-up and
neither was a correctness hole (the guards above fence the live run). Both are
now implemented (branch `autotest-ma62-followups`).

- **SF9 -- idempotency / hash short-circuit.** Re-running `provision.py` against
  an already-provisioned, non-drifted instance used to redo every copy / build /
  extract. Each heavy phase now hash-short-circuits: it skips the work when a
  prior COMPLETE provision (a manifest present AND no `.provision-incomplete`
  marker) left an instance whose on-disk hash already equals what would be
  installed. The pure per-component decision is `provlib.decide_idempotent_skip`
  (compare two hashes under the `prior_complete` gate; every other case
  re-installs so a drifted or absent component is always re-provisioned). The
  caller picks each hash's meaning: the manifest-recorded pinned hash for the
  fixed-by-pin release components (kRPC / MechJeb2 zips, with a pin-identity gate
  in `_install_pin_stable` so a moved release pin re-extracts, never skips on a
  stale on-disk-equals-old-manifest match; the KRPC.MechJeb gate compares BOTH the
  tag AND the peeled commit, since the tag is mutable), and the fresh SOURCE hash
  for the components whose input changes between runs (the rebuilt Parsek.dll, the
  freshly built TestingTools.dll) so a changed source still re-installs.
  **Every skip gate is a FRESH-SOURCE (or fresh-instance-integrity) check, never a
  proxy:** on any skip the manifest carries the prior-recorded hashes forward, so
  VERIFY (which re-hashes the instance against that same manifest) structurally
  cannot catch a false skip -- the skip decision itself is the only line of
  defense, so each gate re-derives the current truth from the actual input rather
  than trusting a cheaper stand-in. Skips are wired into:
  - CLONE bulk mutable-surface copy + junction (re)creation -- skipped only when
    the DEV install's CURRENT `buildID64` still equals the recorded hash (the
    FRESH-SOURCE gate, item 10) AND the instance `buildID64` matches AND every
    junction resolves AND the instance `KSP_x64_Data/Managed` stat (file count +
    total bytes, `mutableSurfaceManagedStat`) still matches the recorded stat. The
    mutable surface is COPIED FROM the dev install, so like the dev-mod copy below it
    must gate on the fresh SOURCE: a dev-side KSP version bump changes the source
    `buildID64` while the instance still matches the OLD recorded hash, so an
    instance-vs-recorded-only gate would skip and the new KSP would never re-propagate
    (require dev-source == recorded == instance). buildID64 is a SINGLE-FILE version
    fingerprint; on its own it cannot see a partially-deleted instance or a swapped
    stock Managed DLL, and VERIFY never re-hashes the stock Managed tree, so the
    Managed-stat re-scan (`provlib.mutable_surface_stat_matches`) is the cheap fresh
    instance-integrity check that closes that gap. **Residual risk (accepted):** (a) an
    in-place edit of a stock Managed DLL that preserves BOTH the file count and the
    exact byte size is not caught by the count+size stat; (b) the buildID64 fingerprint
    tracks the KSP VERSION, not the copied `KSP_x64.exe` / top-level files, so a
    SAME-version dev-side change to the exe or a top-level file is not caught here
    either (VERIFY does not re-hash them). Catching either would need a per-file content
    or size+mtime digest of the whole mutable surface (deferred as the
    sounder-but-costlier option). A manifest without the recorded stat (a pre-S2
    manifest) re-copies once to arm the check.
  - CLONE per-dev-mod copy -- skipped only when the FRESH dev-SOURCE tree-hash
    equals BOTH the recorded manifest hash AND the instance tree-hash
    (dev-source == recorded == instance). Comparing instance-vs-manifest alone was
    a proxy that never noticed a dev-side mod UPDATE (the instance still matched
    the old recorded hash, so the skip fired and the update never propagated);
    gating on the fresh source (mirror of the DEPLOY Parsek.dll pattern) re-copies
    the instant the dev source changes.
  - BUILD-TT dotnet build -- skipped only when ALL of the shim's fresh inputs are
    stable: the peeled kRPC source commit, the kRPC release-zip pin
    (`_install_pin_stable("krpc")`, so a moved `releaseZipSha256` rebuilds even at
    the same commit), AND the dev KSP `buildID64` (a version bump changes the
    Managed reference DLLs the shim HintPaths against). Gating on the cached-dll
    hash + source commit alone would reuse a TestingTools.dll linked against stale
    reference DLLs.
  - DEPLOY the Parsek.dll stage+install copy and each aux file (source-vs-installed).
  - INSTALL each stack component's extraction.

  VERIFY always runs FULLY (it is the proof); SF9 only elides redundant writes,
  never the check. Every skip decision is logged (batch-summary convention).
- **SF10 -- per-component installed-file inventory.** The manifest now records a
  per-stack-component installed-file INVENTORY (instance-relative path + sha256
  for every file each component wrote) at the top-level `componentInventories`
  key -- deliberately OUTSIDE the admission projection (`ADMISSION_KEYS`), so the
  M-A5 harness admit path (`compare_manifest`) is unchanged and the added-file
  check lives in VERIFY, which re-scans the filesystem. VERIFY groups the
  inventories by shared install folder (kRPC / TestingTools / KRPC.MechJeb all
  land in `GameData/kRPC`, so their recorded files union), re-scans each folder,
  and diffs it (`provlib.diff_inventory`): a recorded file gone/changed drifts,
  and a file the inventory never recorded is an ADDED drift -- the gap this closes
  (a DLL dropped into `GameData/kRPC` beside the hashed ones was previously
  invisible; only dev-sourced mod trees got whole-tree coverage). Two blind spots
  are handled: (1) PluginData subtrees (the LG4 runtime-writable convention,
  `is_runtime_writable_dir`) are RECORDED in the inventory for visibility but
  tolerated on ALL axes in the diff -- an added/changed/removed PluginData file is
  never red, because the game rewrites it on every launch and flagging it would
  re-drift the instance per boot (this also makes a dev-sourced mod's PluginData
  content at least recorded rather than hash-pruned-and-invisible); (2) the
  general added-file detection above. `--repair` converges inventory drift by
  scoped-deleting the drifted component's install folder behind the EC-16 fence
  (so an INJECTED file is REMOVED, not merely overwritten) and re-installing every
  folder-sibling. Backward-tolerant: an old manifest carrying no
  `componentInventories` verifies exactly as before, logging an amber
  "inventory absent - re-provision to arm" rather than a spurious drift.
  Case-insensitive path compare (item 10): `diff_inventory` folds paths to lower
  case (mirroring the PluginData `.lower()` convention) so a case-only folder
  difference between the recorded path and the on-disk scan on Windows's
  case-insensitive filesystem is not a false missing+added pair.
  Pre-inventory carry-forward (item 2): an SF9 SKIP over a manifest that PREDATES
  `componentInventories` (so `_prior_inventory` returns []) must not stamp the
  inventory present-but-EMPTY -- that leaves `componentInventories` non-None, so the
  amber path never fires and the next VERIFY reds EVERY on-disk file as ADDED (a drift
  storm). The krpc / krpc_mechjeb / mechjeb2 skip paths therefore fall back to
  `_inventory_of_folder` (scan the install folder from disk) exactly like the
  testingtools path already did, ARMING a real inventory on the first post-M-A6.2 run.
  A shared-folder scan records the folder SUPERSET, which is harmless under the
  folder-UNION diff.

## Backward Compatibility

Greenfield module; no existing instances or manifests to migrate. Forward policy:
the manifest and pin/profile files carry `schema = 1`; a schema bump makes the
harness refuse an old manifest (EC-5 path) rather than silently mis-admit,
consistent with the project's no-migration stance for versioned data. A pin
change is a normal reviewed edit to `pins.toml`; the next provision run detects
the resulting drift and (with `--repair`) converges the instances.

## Module boundary and submodule readiness

The automated-testing system is a self-contained module: everything it fetches
or generates lives under its own folders, so `harness/` could later be split
into its own repository and consumed by Parsek as a git submodule without any
loose ends reaching into a sibling checkout. This section is the authoritative
enumeration of that boundary. (The M-A5 harness half -- `run.py` / `hlib.py` --
is covered by the same boundary; its design doc,
`design-autotest-harness-core.md`, cross-references this section.)

### (a) What `harness/` OWNS (all in-repo, moves with a submodule split)

- All Python: `harness/run.py`, `harness/lib/hlib.py`, `harness/provision/*.py`
  (`provision.py`, `provlib.py`), the `_fake_ksp.py` test double, and every
  `test_*.py`. `hlib` is pure; `provlib` is pure; `run.py` / `provision.py` are
  the thin I/O shells. The only cross-module import is `hlib` -> `provlib` (both
  under `harness/`) for the shared admission projection.
- Declarative inputs: `harness/scenarios/*.toml`, `harness/coverage/registry.toml`,
  `harness/provision/pins.toml`, `harness/provision/profiles/*.toml`.
- Caches + build scratch (all gitignored): `harness/provision/.cache/`
  (downloaded release zips, the module-owned git source clones
  `krpc-src` / `krpc_mechjeb-src`, the extracted kRPC compile refs, the built
  `TestingTools.dll`) and `harness/provision/.stage/`.
- The shared artifact cache, outside git at the umbrella root:
  `automation/.artifact-cache/<sha256>` (the release zips only, content-addressed;
  see DOWNLOAD).
- Generated outputs (gitignored): `harness/results/<runId>.json` + `summary.txt`,
  `harness/coverage/coverage.{json,txt}`, `harness/flake.json`.

  Self-contained git source (the boundary fix): BUILD-TT builds the TestingTools
  shim from the pinned kRPC ref, and PIN peel-verifies both git-pinned components
  (`krpc`, `krpc_mechjeb`). Both used to read the umbrella `mods/krpc` /
  `mods/KRPC.MechJeb` clones -- a research-era convenience OUTSIDE the module. They
  now read a module-owned blobless clone under `.cache/<comp>-src`
  (`provlib.resolve_git_source` picks the source; `provision._ensure_git_source`
  materializes it). Idempotent: reuse the cache clone when it already contains
  the pinned commit, refetch when stale, clone when absent. The pinned upstream
  is `pins.toml`'s `sourceRepo` field per component. `--krpc-src <path>` overrides
  the kRPC source with a dev-supplied clone (e.g. an existing `mods/krpc`).

### (b) What lives at the umbrella root, deliberately OUTSIDE git

- `automation/<profile>/instance` -- the provisioned KSP instances (5-8 GB each;
  the `automation/` dir is gitignored). Provisioning writes here; a run launches
  KSP here; nothing under `harness/` is mutated by a run except the generated
  caches/results above.
- The dev KSP install (`Kerbal Space Program/`) -- a documented READ-ONLY
  clone/payload source (junction targets + copy sources + the Managed reference
  DLLs BUILD-TT HintPaths against). Never written (see "What Doesn't Change").
- Run logs collected by `collect-logs.py` land in `../logs/` (sibling of the
  repo root), per the existing debug convention.

### (c) The Parsek-repo contract surface the harness consumes

These stay in the Parsek repo under a submodule split (the harness would call
them across the submodule boundary, exactly as it calls them across the
`harness/` -> `scripts/` boundary today). They are the ONLY reach-out from
`harness/` into non-harness code:

- `scripts/analyze-recordings.ps1` (`-FreshSaveGate` / baseline modes) -- the
  offline recording analyzer verifier.
- `scripts/validate-ksp-log.ps1` (`-KilledRun` / `-NoRecordingRun` / `-RecordingEndsInBackground`,
  `PARSEK_LIVE_SUPPRESS_RULES`) -- the log-pipeline verifier.
- `scripts/inject-recordings.ps1` -- the synthetic-recording stage seam.
- `scripts/collect-logs.py` -- the on-non-PASS snapshot collector.
- The dotnet-test-hosted analyzer core (`Parsek.Analyzer` inside `Parsek.dll`,
  driven through the analyzer script) -- the same rules the in-game
  `RecordingInvariants` category runs.
- The in-game seam / autorun-hooks ENV contracts the harness sets at launch:
  `PARSEK_TEST_COMMANDS`, `PARSEK_AUTORUN_TESTS`, `PARSEK_AUTORUN_EXIT`,
  `PARSEK_LIVE_SUPPRESS_RULES`, `PARSEK_ANALYZER_BASELINE_MODE` (M-A2 / M-A3).
- The Parsek DLL under test: DEPLOY copies this worktree's own
  `Source/Parsek/bin/Debug/Parsek.dll` (or `--parsek-dll`) into the instance and
  stamps `_git_head(WORKTREE_ROOT)` into the manifest. This is the Parsek->harness
  artifact hand-off, not a harness-internal file.

### (d) Split recipe sketch

To lift `harness/` into its own repo consumed as a submodule at `harness/`:

1. Move `harness/` to a new repo; add it back as a submodule at the same path.
   The `.cache/` / `.stage/` / `automation/` / `results` / `coverage` gitignores
   travel with it; no generated state is committed.
2. The contract surface in (c) is pinned by ALREADY-VERSIONED env/flag/token
   contracts, so the submodule and the Parsek repo can version independently as
   long as those tokens hold: the seam response grammar (`v=1`), the batch marker
   (`BATCH_COMPLETE` v1), the analyzer gate token (`RED=<0|1>` in the
   `.analysis.txt` header), and the log-suppression rule codes. A change to any
   of these is a coordinated cross-repo edit (bump the token, update both sides).
3. The harness reaches the Parsek repo through relative paths from its own root
   (`WORKTREE_ROOT/scripts`, `WORKTREE_ROOT/Source/Parsek/bin/Debug`), which a
   submodule-at-`harness/` layout preserves unchanged. No umbrella `mods/`
   dependency remains after the self-contained-source fix, so the only remaining
   Parsek coupling is the (c) contract surface.

## Diagnostic Logging

Log to `<instanceDir>/GameData/Parsek/provision-log.txt`, append-only, one decision per
line, format `[Provision][LEVEL][Step] message` (Info/Warn/Amber/Error mirroring
ParsekLog), harness-archivable. Every branch logs.

- **PREFLIGHT**: dev-install/mods/pins resolution (paths); KSP-running check
  result; profile loaded (name, mod count); dry-run vs live.
- **PIN**: per component, resolved `tag -> commit`, and `match`/`MISMATCH`
  against `pins.toml`; the GT-2 capability warning (auto-load/Quit/SetLanded
  absent at v0.5.4); the master-commit AMBER when a non-tag pin is used.
- **DOWNLOAD**: url, bytes, `sha256 expected=... actual=... OK|FAIL`; the GT-5
  zip-contents assertion result; OPEN-hash abort.
- **BUILD-TT**: source ref, the two extracted files, csproj references resolved,
  build command, `build OK dll-sha256=...` or `build FAIL <compiler tail>`, and
  the `AutoLoadGame-absent OK|FAIL` reflection assertion (S-4).
- **PAIR**: fork+tag chosen, the `pairedKrpcTag` assertion, and the
  web-verify AMBER + abort on a non-v0.5.4 pin.
- **CLONE**: bytes copied, dirs junctioned with targets (incl. Squad /
  SquadExpansion, B-3), free-space pre-check, instance `buildID64.txt` sha256
  vs `pins.kspVersion` `OK|MISMATCH` (N-5).
- **SETTINGS**: `settingsBaseSha256`, each delta `key old=... new=...`, popup
  suppressions, appended-key warnings (EC-15), `settingsFinalSha256` (N-4).
- **DEPLOY**: source path, `stage-sha256`, `installed-sha256`,
  `hashMatch OK|FAIL`, UTF-16 grep `string=<s> count=<n> expected=<n>`, the
  EC-11 stage-vs-source AMBER.
- **INSTALL**: each stack DLL installed with its hash.
- **MM CACHE**: which cache files deleted and why (regenerate-not-copy).
- **MANIFEST**: atomic write path + final component/hash summary line.
- **VERIFY**: per component `on-disk sha256 == manifest OK|DRIFT`, junction
  resolution, settings presence, `settingsFinalSha256` re-hash `OK|DRIFT` (N-4),
  `buildId64Sha256` re-hash `OK|DRIFT` (N-5); on `--repair`,
  `repairing <component>` + re-verify result. Final
  `[Provision][Info][Verify] instance=<name> result=OK` or a `DRIFT`/`ABORT`
  summary with the non-zero exit reason.
- **ABORT/EC**: every edge case logs `[Provision][Error|Warn][<Step>] <ec-id>
  <detail>` before exit; the `.provision-incomplete` / lock markers are logged
  on write.

Goal (per the plan): the harness, reading only `provision-log.txt` and
`provision-manifest.json`, can reconstruct exactly what was installed, from
which pins, with which hashes, and why any run aborted.

## Test Plan

Every test states the regression it guards. Split into pure-unit (the logic that
does not touch KSP or the network) and a provisioning smoke run.

### Unit-testable (pure functions, no KSP, no downloads)

- **Manifest diff logic** (`compare_manifest(expected_pins, manifest) -> diff`).
  Input: an expected pin set + a manifest dict; output: field-level diff.
  Fails if: a changed component hash, a changed tag/commit, a missing component,
  or a changed settings delta is NOT reported (guards EC-3/EC-5 silent admission
  of a drifted instance). Cover: identical (empty diff), one hash drift, a pin
  bump, an added/removed component, a settings-delta change.
- **Settings-delta application** (`apply_settings(base_lines, deltas) -> lines`,
  pure). Fails if: an existing key is not replaced, key/line order is not
  preserved, an absent key is not appended, or an unrelated key is mutated
  (guards EC-15 and non-determinism). Cover: replace existing, append missing,
  no-op when equal, comment/blank-line preservation.
- **Pin resolution / mismatch** (`resolve_pin(clone_ref_output, pin) -> ok|err`).
  Fails if: a moved tag (tag resolves to a commit != recorded) is accepted
  (guards GT-1 retag/move). Cover: match, mismatch, missing tag.
- (DROPPED) A pure `testingtools_capabilities(krpc_ref) -> caps` pytest was
  considered and dropped as near-vacuous: it would only restate the hand-authored
  capability table back to itself. The real guard is the BUILD-TT reflection
  smoke over the ACTUAL built assembly (see the provisioning smoke run), which
  proves the six RPCs are exported and `AutoLoadGame`/`Quit`/`SetLanded` are
  absent from the bytes that ship. The capability table in `pins.toml` / the
  manifest stays as the harness's admission INPUT, not something a unit test
  re-derives.
- **Junction-target recording/resolution** (`verify_junctions(manifest, fs) ->
  ok|dangling`). Fails if: a dangling junction is reported OK (guards EC-8).
- **UTF-16 signature grep** (`count_utf16(dll_bytes, s) -> n`). Fails if: a
  present signature counts 0 or an absent one counts >0 (guards the
  `.claude/CLAUDE.md` DLL-identity check and EC-9/EC-11). Cover: synthetic byte
  buffers with known UTF-16-LE substrings.
- **Free-space / disk-budget estimator and path-length guard**
  (`estimate_instance_bytes(profile)`, `is_path_too_long(path)`). Fail if an
  over-budget profile or an over-260-char path is not flagged (guards
  EC-6/EC-7).
- **Lock acquire/reclaim** (`acquire_lock(dir, pid, now)`, pure over an injected
  clock/pid). Fails if: a live lock is stolen or a stale (dead-pid) lock is not
  reclaimed (guards EC-10).

These follow the project convention: pure logic is `internal`/module-level and
directly testable; put them in `harness/provision/` with a `test_provision.py`
(pytest) so they run in the per-PR cadence without KSP.

### Verified by a provisioning smoke run (needs the dev install + network)

- **End-to-end stock-minimal provision** on a scratch umbrella copy: run
  `provision.py --profile stock-minimal`, then assert the manifest exists, every
  recorded DLL hash matches on disk, the UTF-16 grep passes, `settings.cfg`
  carries the deltas, MM caches are absent, and junctions resolve. Fails if any
  step half-provisions or the manifest disagrees with disk (the whole point of
  M-A6). This is the harness's first real dependency and doubles as the Phase 2
  smoke gate (plan section 11).
- **Idempotency re-run**: run again immediately; assert every component logs
  `skip (up-to-date)` and no bytes are rewritten (guards convergence).
- **Drift + repair**: mutate one installed DLL, run `--repair`; assert only that
  component is re-installed and VERIFY passes (guards EC-3 repair path).
- **KSP-running abort**: hold a file in the instance open, run; assert clean
  ABORT with no writes (guards EC-1/EC-9).
- **BUILD-TT smoke**: assert TestingTools.dll builds from the v0.5.4 2-file shim
  against the dev KSP DLLs + release kRPC binaries and exports the six RPCs
  (reflect over the built assembly), that the flags/Quit/SetLanded are absent
  (guards GT-2/GT-4), and that the `AutoLoadGame` type is ABSENT from the built
  assembly (guards S-4: the dropped auto-loader must not race the seam's
  `LoadGame` boot). This reflection smoke over the REAL built assembly is the
  authoritative capability guard.

The smoke runs are operator-driven (they need the GPU-less-but-interactive dev
PC and network); the setup script emits its own pass/fail summary line so an
unattended scheduled run can gate on it.

---

## Open Items (require web verification at install time)

O-1, O-2, and O-3 are RESOLVED in HEAD (all three release pins filled + committed
in `pins.toml`; see the M-A6.1 todo entry). Kept here for the resolution record:

- **O-1 (EC-13) RESOLVED**: `krpc-0.5.4.zip` sha256 `b09dddf5...` and MechJeb2
  2.15.1.0 sha256 `3bd39e02...` recorded in `pins.toml`. (Was: download from the
  pinned URLs, `sha256sum <file>`, record; until recorded DOWNLOAD aborts EC-13.)
- **O-2 (GT-5) RESOLVED**: kRPC 0.5.4 zip layout confirmed -- ships the three
  compile refs under `GameData/kRPC/`, no `TestingTools.dll`.
  `unzip -l krpc-0.5.4.zip | grep -iE 'testingtools|KRPC.Core.dll|KRPC.SpaceCenter.dll|Google.Protobuf.dll'`
- **O-3 (GT-7) RESOLVED**: MechJeb2 2.15.1.0 pinned via the CKAN-meta record to
  the persistent `ksp.sarbian.com` MechJeb2-Release Jenkins artifact (#45),
  content-pinned by sha256; archive.org CKAN mirror is the fallback if it rots.
- ~~**O-4 (GT-8/EC-12)**: decide PersistentRotation for modded-compat~~ RESOLVED
  2026-09-26: PersistentRotationUpgraded 1.9.2.1 (+ SpaceTuxLibrary 0.0.9) pinned in
  `pins.toml` via their CKAN-meta records; modded-compat requires both.
- **O-5 (GT-6/EC-14)**: only if a non-v0.5.4 kRPC is ever pinned -- confirm the
  genhis-vs-darchambault fork+tag against the pinned kRPC and MJ build via the
  two releases pages named in the PAIR step.
