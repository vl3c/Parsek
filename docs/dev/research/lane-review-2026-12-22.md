# Lane review: overlap, weak gates, tiers and health (2026-12-22)

A review of all 878 harness scenario specs on main 43cb1a1ac (branch `ts-lane-review`). It asks
three things: which flights repeat another lane's flight, which checks could not fail, and which
lanes cost more than they return. It does not repeat groups B1 to B7 of
`harness-dwell-and-shared-flight-audit-2026-10-14.md`, and it leaves `WarpToUT` values, mission
idle time and boot overhead to the threads that own them.

No KSP flew for this review. Every claim about a merged or tightened gate was evaluated offline
against the lane's latest archived PASS (`automation/results-archive`), with the harness's own
evaluators (`hlib`, `saveparse`), and every tightened gate was shown to go red on a planted
wrong value. The confirm flights are listed at the end.

## Summary

| Item | Result |
|---|---|
| Lanes merged into a host | 12 (878 -> 866), 1,317 s of flight per full run; 186 s of it daily or nightly |
| Recording-count windows re-pinned | 135 lanes; 257 out-of-window counts tried, all red |
| Report-only save blocks armed | 230 blocks on 169 lanes; 1,311 inverted bounds, all red |
| Wrong expectations corrected | 7 (EVA-15, KSS-2, SPW-7, SPW-9, SPW-10, TSS-2, RVR-23) |
| A floor that would red a sound flight | 1 (B48: floor 7, its fixture now reads 6) |
| Required tokens a boot alone satisfies | 7 of 11,008, each on a lane whose subject is the boot |

## 1. Overlap

Method: group the specs by install, whole `[fixture]`, mission and runtime (348 groups; 135 hold
more than one lane, 665 lanes together), reduce each to its acting steps (observation settings,
marks and read-backs removed), find equal, prefix and subsequence pairs, then evaluate EVERY
expectation of the smaller lane against the host's latest archived run.

### 1.1 Merged (class SAFE, applied)

Every gate and claim of the absorbed lane is on the host. All hosts read 0 mismatches on the run
named here, and each absorbed required token goes red when its line is removed from that log.

| Absorbed | Host | Seconds saved | Tier | Proof run | Why nothing is lost |
|---|---|---:|---|---|---|
| RB-2 | RB-3 | 407 | operator | `2026-11-24_0344` | RB-3 is RB-2's flight, then an F5 / F9; the read-back guard control is read before them |
| RF-1 | RB-4 | 160 | operator -> nightly | `2026-12-13_0521` | RB-4 flies RF-1 to the unsealed merge, then rewinds; D4 `surface-graze-suppression` is now flown nightly |
| EVA-7 | EVA-6 | 123 | nightly | `2026-12-20_0024` | the same steps; only the mark labels differed |
| RF-18 | RF-20 | 123 | operator | `2026-11-24_0558` | refused in October because RF-20 merged a Re-Fly; since its 2026-10-20 reshape the re-fly is refused, so the save is RF-18's |
| LSD-0 | LSD-2 | 81 | operator | `2026-12-12_1208` | it stopped where LSD-2 starts its loop |
| S4.3 | AJ-1 | 66 | operator | `2026-11-24_0653` | the same Re-Fly and Discard without the refused Jump |
| V33M | V33T | 66 | operator | `2026-12-02_1622` | the gate lists were identical, token for token |
| S0.8 | S0.16 | 63 | daily | `2026-11-26_1814` | its one click is S0.16's first |
| RH-1 | CI-2 | 61 | operator | `2026-12-20_1947` | the same handle read and invoke |
| V32M | V32T | 60 | operator | `2026-12-02_1621` | as V33M |
| V31M | V31T | 55 | operator | `2026-12-01_1959` | as V33M |
| V9 | V10 | 52 | operator | `2026-12-20_1431` | it stopped after `StartLoopPlayback` |

### 1.2 No mismatch on the host's run, still refused (class NO)

| Lane | Host | Why |
|---|---|---|
| QL-4 (318 s, nightly) | QL-4c | QL-4c saves between the commit and the load, so the F9 resolves other sidecar versions |
| QL-5 (69 s, nightly) | QL-5c | the quickload detaches the tree, so the Discard takes another path |
| GS-2 (107 s) | GS-3 | GS-2 is the no-click control; in GS-3 the click always happens |
| RH-1 | RF-2, RF-3 | also possible; CI-2 is the closer host |
| RF-1 | VN-14 | also possible; RB-4 keeps the rewind subject together |
| S0.7 (56 s, daily) | CHEAT-3 (nightly) | would move a daily gate to nightly |
| MC-3, EVA-4 (nightly) | MC-5, GPOS-2 (operator) | would drop a tier; GPOS-2's last three runs are red |
| SOI-1 | SOI-2 | SOI-1 crosses the SOI with the engine burning, SOI-2 coasting |
| FORGE-* | each other | fixture producers: another craft or parameter each |

### 1.3 One flight from a merge (class NEEDS FLIGHT)

| Lane | Host | Seconds | What a flight must show |
|---|---|---:|---|
| AIR-1 (operator) | AIR-2 | 459 | AIR-2 needs AIR-1's committed mark and the splashed Mallard still in the save |
| RF-L3 (operator) | AJ-1 | 67 | the refused map click and the refused Jump in one Re-Fly session |
| S0.5 (daily) | QL-6 | 60 | tier: QL-6 would have to move to daily |
| B13 (nightly) | KSS-1 | 1,224 | tier and fixture source: B13's save is harvested; KSS-1 has not flown since split rule v4 |
| 94 in-game batch lanes on 15 shared hosts | each other | up to 4,977 | see below |

The last row is the largest saving left. These lanes load the same save, change no state and run
one `RunTests` category, so the only cost of a second lane is the boot, the load and the quit
(about 63 s: 34.9 boot, 19.5 after the quit, 8.5 before the launch). The groups: 30 on `gloops-airshow`
(24 nightly, 5 daily), 17 on `gloops-airshow` with the synthetic corpus, 6 on `fresh-career`,
6 on `career-earned-pad`, 5 on `rover-route-recorded`, 4 each on `career-pad-craft`,
`logi-cargo-pad` and `fresh-sandbox`, 3 each on `bdock-recorded`, `gs1-two-stage-pad`,
`gs2-orbital-stack` and the modded `gloops-airshow`, 2 each on `b2-lko-craft`,
`depot-route-recorded` and `b1-pad-craft`. It is not SAFE: categories run with batch isolation
that assumes a fresh process, `forbidden` and `unityExceptions` cover the whole log, and one red
category would hide the ones after it. LT-1 to LT-5 already batch several categories and are
the shape to follow; start with the lanes whose category is pure (no `LoadGame` inside a test).

## 2. Checks that did not check

### 2.1 Count windows (135 lanes, applied)

`recordings.count` is often the only gate that sees a recording go missing. Rule used: the floor
is the lowest count of the lane's last green runs; a lane that records and was last green before
split rule v4 (2026-12-06) keeps its old ceiling; an autopilot lane gets one above its highest
reading; a lane that cannot vary is exact. Worst cases: S0.6 (daily) 274..275, where the lane's
own recording is the 275th, so losing it still passed; RF-2 2..30 for a fixture of 22.
B48 went the other way (7 -> 6): its fixture was re-harvested without a stray tail.

AIR-1 1..40 -> 2..40, AIR-2 1..40 -> 2..40, AJ-1 1.. -> 4.., ASR-1 8..14 -> 10..11, ASR-2 2..8 ->
2..3, ASR-5 8..14 -> 10..11, ASR-7 2..8 -> 2..3, AT-1 12..22 -> 14..14, B36 2..6 -> 3..6, B37 8..12
-> 9..12, B38 5..9 -> 6..9, B39 5..9 -> 6..9, B40 5..9 -> 6..9, B41 5..9 -> 6..9, B42 5..9 -> 6..9,
B43 1..4 -> 3..4, B47 5..12 -> 6..12, B48 5..12 -> 6..10, BDOCK-1 19..22 -> 21..22, CHEATDB-1 1..12
-> 9..10, CL-4 1.. -> 4.., CX-1 30..39 -> 31..33, FW-10 1..12 -> 9..10, FW-12 1..12 -> 9..9, FW-2
1..12 -> 9..9, FW-25 1..12 -> 9..10, FW-3 1..12 -> 9..9, FW-32 1..12 -> 9..10, FW-33 1..12 -> 9..9,
FW-34 1..12 -> 9..10, FW-4 1..12 -> 9..9, FW-6 1..12 -> 12..12, FXC-1 0..60 -> 3..60, GS-10 7.. ->
8.., GS-11 7.. -> 8.., GS-3 3..5 -> 3..4, GS-6 8.. -> 8..9, GUI-25 1.. -> 45..45, GUI-27 1.. ->
21..21, IR-5 43..60 -> 45..45, L13 3..8 -> 4..8, LSD-0 1.. -> 22..22, LSD-1 1.. -> 22..22, LSD-2 1..
-> 22..22, MC-7 1.. -> 4.., MF-1 1.. -> 45..45, MS-1 1.. -> 21..22, QL-10 1.. -> 45..45, QL-12 1..
-> 3..3, QL-2 1..3 -> 2..3, QL-2b 2..8 -> 3..4, QL-2c 2..8 -> 3..4, QL-3 1.. -> 3..4, QL-4 2..8 ->
3..4, QL-4b 2..8 -> 3..4, QL-4c 2..8 -> 3..4, QL-5 1.. -> 3..3, QL-5c 1.. -> 3.., QL-5d 1.. -> 4..4,
QL-7 2..8 -> 3..4, QL-8 0..3 -> 1..2, QL-9 1..3 -> 1..2, R1 1.. -> 12.., RB-4 2..12 -> 3..5, RB-5
3..16 -> 4..6, RC-1 22..40 -> 23..40, RF-1 2..8 -> 3..8, RF-11 11..30 -> 13..30, RF-12 11..25 ->
12..25, RF-12L 11.. -> 24.., RF-12S 11..30 -> 12..30, RF-12W 11..30 -> 14..30, RF-13 2..40 ->
10..40, RF-13H 2..30 -> 8..30, RF-16 1.. -> 4..4, RF-17 1.. -> 4..4, RF-19 2..40 -> 13..40, RF-2
2..30 -> 23..30, RF-3 2..30 -> 23..30, RF-4 2..12 -> 3..12, RF-5 2..30 -> 21..21, RF-6 2..30 ->
22..30, RF-8 2..30 -> 22..23, RF-C1 3..8 -> 4..8, RF-L2 3..8 -> 4..8, RF-L3 1.. -> 4.., RFK-1 36..
-> 38.., RFN-1 36.. -> 39.., RFQ-1 1.. -> 4..4, RFQ-2 1.. -> 4..4, RH-1 2..30 -> 22..30, S0.6
274..275 -> 275..275, S1.5 1.. -> 4..4, S4.1 1.. -> 4..4, S4.2 1.. -> 4..4, S4.3 1.. -> 4.., S4.4
1.. -> 4.., SUB-3 1..20 -> 5..20, SWL-3 3..5 -> 4..4, TCO-1 1..12 -> 10..10, TP-4 12..22 -> 14..14,
TP-5 1..3 -> 1..1, TP-6 1..12 -> 11..11, TP-7 20..30 -> 22..22, TP-8 43..60 -> 45..45, TP-9 12..22
-> 14..14, V1 9.. -> 15..18, V17M 1..3 -> 1..1, V17T 1..3 -> 1..1, V18T 20..30 -> 22..22, V21M 1..4
-> 1..1, V21T 1..4 -> 1..1, V22K 1..12 -> 9..9, V22M 1..12 -> 9..9, V22T 1..12 -> 9..9, V23M 1..12
-> 11..11, V23T 1..12 -> 11..11, V24W 10..24 -> 13..14, V25M 12..22 -> 14..14, V26T 43..60 ->
45..45, VN-1 2..14 -> 2..4, VN-10 4..12 -> 6..7, VN-11 2..6 -> 2..3, VN-12 1..6 -> 2..2, VN-15 1..
-> 45..45, VN-2 2..14 -> 2..3, VN-3 2..5 -> 2..2, VN-4 4..12 -> 6..7, VN-5 1..3 -> 1..1, VN-7 11..13
-> 11..11, VN-8 2..6 -> 2..4, VN-9 2..14 -> 2..3, W1 1..12 -> 9..9, WF-1 6..10 -> 8..8, WR-1 2..4 ->
2..3

### 2.2 Report-only save blocks (230 blocks, armed)

Owner ruling V (2026-11-21): arm a report-only block once a second green flight reads the facets
of the first. Each lane had two or more green readings. st = `recordings.structure`,
rw = `rewind`, rt = `routes`.

- st (61 lanes): AIR-1, AST-1, COM-1, CX-4, CX-5, DUP-1, EVA-15, FAR-1, FAR-2, FAR-3, FW-22, GA-1,
  GC-3, LS-1, LS-2, MAPBR-1, MRW-1, MRW-10, MRW-11, MRW-12, MRW-2, MRW-3, MRW-4, MRW-5, MRW-7,
  MRW-8, MRW-9, QL-8, QL-9, RLH-1, RLH-2, RLH-4, RLH-6, RLH-8, RLH-9, RVC-1, S0.14, SPW-1, SPW-10,
  SPW-2, SPW-3, SPW-4, SPW-5, SPW-6, SPW-7, SPW-8, SPW-9, VN-1, VN-10, VN-11, VN-12, VN-13, VN-16,
  VN-2, VN-3, VN-4, VN-5, VN-6, VN-7, VN-8, VN-9
- rw+st (55 lanes): ASR-1, ASR-2, ASR-5, ASR-6, ASR-7, ASR-9, AST-2, AST-4, B36, B37, B38, B39, B40,
  B41, B42, B43, B44, B45, B46, B47, B48, GS-13, LF-3, LF-4, LF-5, MFL-1, QL-2, QL-2b, QL-2c, QL-3,
  QL-4, QL-4b, QL-4c, QL-7, RF-21, SOI-3, TSS-2, TSS-3, V31M, V31T, V32M, V32T, V33M, V33T, V34M,
  V35M, V36M, V37M, V38M, V39M, V43M, V44M, V45M, V46M, WRC-1
- rw (37 lanes): ASR-3, ASR-4, ASR-8, BOAT-1, KSS-2, LAB-10, LAB-10b, LAB-13, LAB-13b, LAY-1, QL-12,
  QL-5, QL-5c, QL-5d, RB-4, RB-5, RF-20, RF-9, RF-C1, RF-L1, RF-L2, RF-L4, RFQ-1, RFQ-2, RW-5, RW-6,
  RW-7, SOI-1, SOI-2, STR-2, SUB-1, SUB-2, SUB-3, SWL-1, SWL-3, TL-1, TSS-1
- rt (11 lanes): H79, IR-5, LSD-10, LSD-7, LSD-8, RCN-1, RS-1, RSF-1, RVR-22, RVR-24, RVR-25
- st+rt (4 lanes): H74, H75, MINE-4, MINE-5b
- rw+st+rt (1 lanes): AST-3

Second pass, 2026-12-24 (23 blocks of 17 lanes, armed off two matching runs each, named in
the spec; all green but SPL-1's `2026-12-22_2117`, red on its recording count alone): ASR-8b (rw, st), LSD-5 (rw, st, rt), RDK-2 (three blocks), SPL-1 (two blocks), and one
block each in AIR-3, BDOCK-1, EVA-19, KSS-2, LSD-6, MINE-16, RDK-0, RDK-1, RS-2, RSQ-5, RVR-23,
SWL-2 and TSS-1.

Still report-only:

| Lanes | Why |
|---|---|
| DBR-1, LFH-1, PHC-0 | one green reading |
| ASR-3, ASR-4, ASR-8 (structure only) | the block pins the number of recordings and the last green is older than split rule v4 |
| 35 `renderComposition`, 9 `partParity`, 1 `ghostLifecycle` (RVC-1), 19 `analyzer gating = false` | not reviewed block by block here |

### 2.3 Wrong expectations no run ever met (corrected)

Report-only blocks hid seven wrong windows. Five end-spawn lanes expected the four (or six) pad
debris of the host save after a Rewind-to-Launch. Stock deletes them at the Space Center load
("it was debris cluttering up KSC"), so the reload does not focus a landed pad debris either.

| Spec | Was | Now |
|---|---|---|
| `EVA-15-orbiting-eva-deferred-spawn.toml:228` | Kerbal X Debris 4 | gone; the focus is the co-orbiting probe, so the header's reason for no in-bubble collision never held |
| `KSS-2-orbit-deferred-ksc-then-ts.toml:148` | Kerbal X Debris 4 | gone |
| `SPW-7-end-spawn-while-recording.toml:121` | Landed 1, 1 spawned, Debris 4 | Orbiting 2, 2 spawned: the player records the orbiting probe, not a debris |
| `SPW-9-cold-load-past-unspawned-end.toml:118` | Debris 4 | gone |
| `SPW-10-mun-orbit-end-spawn-placement.toml:127` | Debris 6 | Kerbal X 1, Debris 1 |
| `TSS-2-mun-orbit-end-ts.toml:147` | `#autoLOC_501232` 1 | Kerbal X 1 |
| `RVR-23-route-proof-survives-cold-load.toml:156` | Paused 1 | Active 1 (the save is written after the send-once) |

SPW-7 therefore repeats SPW-5's focus: a landed recorder during an orbital end spawn is
covered by no lane.

### 2.4 Tokens that pass without the feature

All 11,008 required tokens were searched in the log before the first command and again before the
first acting step. Seven match during boot, and each is its lane's subject (CLK-1, KB-1, MC-3,
MMV-1, SN-1). 644 match by the time the fixture is loaded; the lanes where ALL do are the
ones whose subject is the load (CI-5, DUP-1, MCI-2, RF-13R, S0.9, SD-1, SWL-2) or a mission, which
sends no command. No lane was found that would stay green without its subject.

Eleven lanes declare no required token: 9 `FORGE-*` and LABX-1 (fixture producers, the mission
asserts) and V24W (gated by `renderComposition`).

### 2.5 Specs changed since their last green flight

The current text of these lanes fails on its own last PASS. Each is a prediction nobody has
flown, so a red on the next run is as likely to be the spec as the product.

| Lanes | Change |
|---|---|
| CS-5, CS-6, KSS-1 | counts predicted for split rule v4 |
| GPOS-2 | count 4 expected, 3 read; its last three runs are red |
| GS-12 | 14 tokens of the loop-cycle rewrite |
| MRW-6, FW-22 | far watch tokens; FW-22 red 12-19 twice |
| ST-1 | batch total 3 -> 4 |
| 20 GUI census lanes (GUI-1, 2, 3, 5 to 10, 12 to 15, 17 to 22, 24) | `windows=13`, last flown at 12 |

EVA-5's forbid `InventoryPartRemoved[^\r\n]*[\s\S]*Part event captured: InventoryPartRemoved`
takes 12.4 s on a 7 MB log; without the redundant `[^\r\n]*` it means the same. Not changed.

## 3. Tier and health

Source: `automation/results-archive/index.jsonl`, runs since 2026-10-22 of the lanes that
still exist (7,296 attempts).

- 926 attempts did not pass: 84.5 h of flight. Only 115 of them (7.6 h, 75 lanes) have a PASS of
  the same lane on the same DLL and commit. The rest found something or were the spec being written.

| Flaky lane (mixed verdicts on one build) | Bad / runs | Lost | Subkind |
|---|---:|---:|---|
| B7-duna-flyby (nightly) | 4 of 19 | 2,496 s | mission, boot hang |
| CS-7-career-mun-landing | 2 of 40 | 2,285 s | autopilot-flake |
| B17-duna-direct-orbit (nightly) | 2 of 12 | 1,691 s | mission |
| B48 | 1 | 1,372 s | mission |
| RLH-1 (nightly) | 7 of 9 | - | driver-verdict-mismatch |
| TSS-1, RW-9, AST-3, AST-4 | 6/10, 4/13, 2/18, 2/9 | - | mixed |

CS-7 is the most expensive lane of all: 35 of 40 attempts failed, 10.4 h, 24 of them
`autopilot-flake`.

Most non-PASS time since 2026-10-22: CS-7 37,360 s; B46 10,694; B7 8,183; AST-3 7,937; B13 7,912;
FRM-3 7,326; B43 6,333; PP-4 5,683; LSD-5 5,412; RW-7 4,953; B14 4,337.

Last verdict not PASS: FW-10 (12-15), FW-22 (12-19), GPOS-2 (12-17), MRW-12 (12-20), GGH-2 (INVALID,
disk floor, 12-13), PP-12 (INVALID, never green).

Not flown in December: 286 lanes (257 operator, 24 daily, 5 longhaul). No lane was last flown
before November. The daily tier itself has not flown whole since 2026-11-24.

### Proposals for the owner

Tier by cost (longhaul starts at a median of 1,800 s):

| Lane | Median | Tier now | Proposal |
|---|---:|---|---|
| B47-jool-moon-tour | 2,880 s | operator | longhaul (waits for a flight after the December wait cuts to show its time) |
| CS-7-career-mun-landing | 2,495 s | longhaul | DONE on `ts-lanes3`: moved from operator, about 2,065 s expected after the wait cuts |
| CS-6c-career-mun-science | 2,359 s | operator | longhaul (waits as B47 does) |
| B16-eve-orbit | 1,197 s | longhaul | ANSWERED on `ts-lanes3`: no change, it claims no registry value a daily or nightly lane does not |

Coverage: 252 registry values are claimed; 37 were claimed by no daily or nightly
lane, 36 since RB-4 took over RF-1's. These cheap green operator lanes would bring 30 of them into
nightly for about 1,750 s (`ts-promote` moves the first 19, 28 values for about 1,500 s; DBR-1 and
LFH-1 wait for a second green flight):

| Lane | Median | Values gained |
|---|---:|---|
| CL-4 | 82 s | D12 dead-crew-strip, stand-ins, tombstone-rep-penalty |
| V38M | 59 s | D14 laythe, tylo, vall |
| MCI-4 | 55 s | D16 mid-career-install, uninstall-gap |
| CI-3 | 68 s | D18 chain-state-rederived, ghost-conversion-quicksave |
| V15T | 52 s | D11 default-mission, D14 gilly |
| V27M | 79 s | D10 route-endpoint-rebind-render, D3 absolute |
| RF-9 | 217 s | D4 env-body-split, seed-event-split |
| PPB-1, V39M, V30M, V8, V6M, V8F, CI-4, V22T | 53 to 68 s each | D16 pre-parsek-backup, D14 bop, D14 pol, D11 loiter-compression, D6 loop-period-modes, D11 self-overlap, D18 cross-tree-chain-linking, D16 sidecar-pann |
| H59, MC-5, W1, BAY-1 | 114 to 144 s each | D10 route-map-lines-surface, D17 persistent-rotation, D6 watch-entry-distance-cutoff, D7 bays |
| DBR-1, LFH-1 | 71, 87 s | D5 staging-debris-ttl, D16 load-fault-hold (one green run each: fly again first) |

Left without a cheap lane: D14 dres / eeloo / moho, D17 making-history, D5 staging-debris-promotion,
D6 watch-mode-retarget-explosion-hold.

### Stale "never flown" wording (listed, not changed)

These lanes have a PASS in the index, yet the spec still says otherwise. No code reads the tag.

Tag (56): AJ-1, B36, B37, B38, B39, B40, B41, B42, CI-12, CS-0, CS-0, CS-3, CS-7, FORGE-b17, FORGE,
FORGE-eva2, FORGE-eva3, FORGE-gs2, FW-30, FW-31, GS-13, LAB-10, LAB-10b, LAB-11, LAB-12, LAB-13,
LAB-14, LAB-4, LAB-5, LAB-6, LAB-7, LAB-9a, LAB-9b, LF-3, LF-4, LF-5, LSD-10, LSD-5, LSD-6, LSD-7,
LSD-8, LSD-9, MFL-1, RB-1, RC-7, RF-20, RF-22, RF-L1, RF-L2, RF-L3, RF-L4, RVR-2, RVR-3, S1.9, V31T,
V32T.

Description (33): B29, B36, B37, B38, B39, B40, B41, B42, B47, FW-32, GA-1, GPOS-1, H56, H60, L6,
LH-1, LS-2, MINE-16, PP-16, PP-17, QR-1, RCN-1, RS-1, RS-2, RVR-22, RVR-24, RVR-25, SOI-1, SRV-1,
SRV-3, TL-1, V31T, V32T.

## 4. Confirm flights

1. The nine hosts with new gates: EVA-6, RB-3, RB-4, RF-20, S0.16, AJ-1, CI-2, LSD-2, V10. (V31T, V32T and
   V33T gained no gate.)
2. B48 (its old floor would have failed a sound flight) and S0.6.
3. The corrected windows: EVA-15, SPW-7, SPW-9, SPW-10, TSS-2.
4. Armed or re-pinned recorders last green before split rule v4: a sample is in the flight list.
5. The specs of section 2.5.

## 5. Not checked

- No flight was made. Archived evidence says a gate holds on past runs, not on the next build.
- `partParity`, `renderComposition`, `soak`, `world` and `careerCompare` windows were not tightened.
- `recordings.endings` blocks were only parsed, not re-evaluated.
- `forbidden` lists were checked for false matches on green runs, not for patterns whose log line
  no longer exists in the source.
- Archived runs keep only the latest PASS of most lanes on this machine; older readings were
  read on the owner's PC as facets, by run id.
