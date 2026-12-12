# Handoff prompt: finish route loop trim

You continue the thread "Trim supply route loops" in vl3c/Parsek. Read STATUS.md beside this file first, then `.claude/CLAUDE.md`, then the plan `docs/dev/plans/plan-route-loop-start-choice.md` (section 1 holds the owner's rulings; they are binding and must not be re-asked), then project memory `route-loop-trim-build-2026-12-12`.

Roles (owner's rule): the session supervises and reviews; Opus 5.5 high agents implement; every PR gets one clean-context Opus review (merge-blocking problems only, mechanical proof) before merge; PRs squash auto-merge when green.

Do, in order:
1. Draft PR 3193 (branch `claude/project-thread-y36qfb`): check CI and fix any red. Launch a clean Opus reviewer on `git diff origin/main...HEAD` with this focus: Default (untrimmed) routes byte-identical; the harvest-start closure (a window straddling an optimizer cut, the 8-round cap, double counting between the harvest term and the D5 seam bridges, mining credited to "the first dock at or after its start" delivering cargo mined before the start, any way to mint cargo); `Route.SpanStartFloorUT` in codec / load reconcile / auto-exclude / render manifest / loop unit clip; the end rule `end-stop-delivers-nothing`; the derived end; `CollectSpanOffshoots` in builder and auto-exclude alike; the rows' dry-build probe. Stock values cited from decompiled stock code. Fix, mark ready, auto-merge.
2. Trim window (branch `claude/route-trim-window-1797112700`): after 3193 merges, restart `claude/project-thread-y36qfb` from main, cherry-pick f3b242f, resolve the two doc conflicts keep-both, re-pin arch pins from a Debug build, full suite, clean Opus review (focus list: the removed confirm dialog's behaviour preserved button by button; the RouteEndpointTransfer.IsRouteTransport change provably identical or reverted; window lifecycle and no per-frame BuildSections; tick rules; the knot canary re-pin justified per docs/dev/arch/README.md; GUI-25 / GUI-26 log contracts dry-checked against the C# literals; CLAUDE.md == AGENTS.md), PR, merge.
2b. Build the start-station hold (STATUS.md next step 2b; V chose "Pause it too, build now"): Opus builder, clean review, own PR.
3. Ask the coordinator for a copy lease and fly the lanes of STATUS.md "Next steps" 3; show V the window in game (a watch lane or screenshots from GUI-26).
4. Step F docs, PDFs on the PC, final review; put the "Open points for V" to V as decision cards in plain player words with a recommendation.

Rules that bite: never edit the main checkout, use sibling worktrees; cloud tests only via `scripts/cloud-test.sh` (KSPDIR=/workspace/ksp-refs); no Co-Authored-By or AI attribution in commits or PR bodies; no logs or private data on GitHub; never cut a release or bump a version.
