# Route loop trim: status at handoff (2026-12-12 22:05Z)

Thread "Trim supply route loops" (cmsg_01NPam7EaSmzs45FvR6S3NvS2g6dTgpctzuNCfsra2YPVd). Stopped for the weekly usage limit.
Plan: docs/dev/plans/plan-route-loop-start-choice.md (rev 3, on main). Mock the owner corrected: https://claude.ai/artifact/H4TrG7iqKeBVy1dT1a1GKj
Project memory: route-loop-trim-analysis-2026-12-12 (rulings), route-loop-trim-build-2026-12-12 (build state).

## Done (merged)
- PR 3179: harvest windows survive optimizer cuts (Step A).
- PR 3184: trim core, no UI (Step B): RouteTrimChoice, Stop start, end trim, provenance clamp, RouteTrimService (rows, ticks, preview, apply), create with a choice, RouteTrimmed = 101 history row, seam RouteCommand action=trim|sections. Clean review: no blockers.

## In flight (pushed, not merged)
1. Draft PR 3193, branch `claude/project-thread-y36qfb` (tip 28c3d2b, on main 379e7ac): mining-site start (Step C, ebca8f1) + the review fixes from 3184's review (f89567e end at a delivering stop / derived end / dropped stops' offshoots; b1b82fe route watch floor; 0865014 CopyDefinition pins; 28c3d2b docs).
   - NOT proven: the full xUnit suite was interrupted on this tip (arch DLL-free suite was OK before the rebase onto main; IL arch suite, harness/lib not run after the fixes). CI on the draft PR is the first full proof. UPDATE 22:17Z: CI is green on 28c3d2b (xUnit, IL graph, arch map, harness 1-3 all success), so only the clean review is owed before marking the PR ready.
   - NOT reviewed: a clean Opus review of the Step C commit ran, but its report was lost in a session restart. Re-run it (brief below in PROMPT.md) and review the four fix commits with it.
2. Branch `claude/route-trim-window-1797112700` (tip f3b242f, based on d925efe = 3184's head merged with an older main): the Trim window and button (Step D), 78 files. Validated on that base: full suite 48975 total 0 failed, arch 671 OK, IL arch 671 OK, harness/lib 6207 OK. A clean Opus review ran; its report was also lost. Nothing checked in game.
   - To land: rebase onto the tip of PR 3193 (after it merges, onto main). Known conflicts: docs/dev/todo-and-known-bugs.md and docs/parsek-logistics-supply-routes-design.md section 6.8 (keep both sides). Then re-run arch pins (it re-pins test_archview knot 471 -> 479 and uncalled-methods 393 -> 389; Step C may shift them) and the full suite.
   - It removes the "Create Supply Route?" confirm dialog (the create form of the Trim window replaces it) and rewrites lanes GUI-25 / GUI-26 plus `windows=12 -> 13` on 25 census specs; none re-flown.
   - It touches live delivery code only to offset an architecture number: RouteEndpointTransfer.IsRouteTransport now reads identity link rows via VesselLaunchIdentity.GuidContinuesThroughLinkRows (claimed behaviour-identical). The reviewer must prove or reject that.

## Next steps
1. PR 3193: watch CI, re-run the clean review, fix, mark ready, auto-merge (squash).
2. Trim window: rebase, clean review, PR, CI, merge. Then open in game on the PC (layout, column widths, hover strip, greyed docked rows).
2b. Start-station hold (V ruled "build now"): a route that STARTS at a depot station must pause, with the same message as the stop-station hold, when that station is moved off its recorded orbit, and resume by itself when it is back. Today `RouteStationOrbitGate.FindStationStop` searches only `route.Stops`, and `MissionPeriodicity.ClassifyVesselOrbitalConstraint` rejects two or more foreign anchors, so an orbital start depot plus an orbital destination is never held. Own PR with a clean review; applies to Stop-start routes and to the older mid-tree docked-origin (P2b) routes. Hold token pattern: `stop-<i>-endpoint-station-off-orbit:<Class>` (PR 3166); pick an origin spelling and mirror it in the Logistics hold text and screen messages (PR 3172).
3. Lanes on the PC (Step E, copy lease from the coordinator; dry-check log patterns first): a depot-start lane on `rover-relay-c-recorded` (create, RouteCommand action=trim start=stop:1, dispatch, depot B debited, depot A credited by the clamped amounts; id RVR-22 is taken by PR 3177, use the next free id), a runway-launched miner rover lane for the mining start, re-fly GUI-25 / GUI-26 and one census lane for the windows=13 pin.
4. Step F: design doc sections (logistics 0.3, 0.8, 5, 19.2 to 19.4; missions design for the span floor), regenerate the design PDFs on the PC (never in the cloud), final Fable review of all PRs (owner asked), update the user guide if the window changed after in-game review.

## Decisions asked of V (cards posted 2026-12-12 22:15Z in the thread; answers arrive there)
Until V answers, work on the recommended option. Record each answer here and in project memory route-loop-trim-build-2026-12-12.
1. Create flow (card cmsg_01NPam7EaSmzs45FvR6S3NvS2XwGJGSpLkBLyikLiZeXN3): "Trim window only" (recommended, as built: the old "Create Supply Route?" box is removed) or "Window, then old box". ANSWER (V, card tap 22:16Z): "Trim window only". The old box stays removed.
2. Refinery ran dry while away (card cmsg_01NPam7EaSmzs45FvR6S3NvS3xCx1fE92dMdqgMhUzjoSZ): "Keep the stock rule" (recommended: the fuel route waits on its source until the refinery has fuel; stock converters only work while loaded and catch up at most 6 hours), "Refine while away" (large new system), or "Decide later". ANSWER (V, card tap 22:17Z): "Keep the stock rule". No new system; say it in the user guide and the design doc (a fuel route waits on its source until the refinery has fuel).
3. Start station moved (card cmsg_01NPam7EaSmzs45FvR6S3NvSAL156s1ZAo7MkJD1yR66pD): "Pause it too, build now", "Pause it too, build later" (recommended: file a todo, ship trimming first), or "Leave it as is". ANSWER (V, card tap 22:18Z): "Pause it too, build now". This is now part of the work (next step 2b).

Not a decision, just owed work: a stop the trim leaves with nothing to load or deliver is dropped from the route, and during that docked stretch the ghost still shows the depot's parts on the transport. Hide them the way PR 3177 does for middle stops.

## Known owed items (in todo ROUTE-LOOP-TRIM)
- ApplyCapturedLogisticsMetadataToRecording replaces a row's harvest window list when a recorder resumes that recording; kept windows can be lost.
- T2 (origin station orbit gate) and T3 (PadAlignLaunch snaps to the launch body's day with no ascent in the span) from the timing pass.
- RouteCreationFormatters.BuildSummaryBlock / FormatRejectMessage lost their production caller with the confirm dialog (pinned as uncalled, not deleted).

## Mechanics learned
- This thread could not use remote-isolated agents; local Opus agents block the turn. Wrap every `scripts/cloud-test.sh` in `flock /tmp/parsek-cloud-test.lock` when agents share the machine; build with UseSharedCompilation=false or a leftover VBCSCompiler holds the lock.
- A PR that is already green and clean answers 422 to ccr/auto_merge; merge it with PUT pulls/N/merge (squash).
