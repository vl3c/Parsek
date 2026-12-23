# Parsek User Guide

Parsek lets you record missions, commit them to the timeline, and rewind to an earlier launch so they play out automatically while you fly new missions.

Parsek runs in Career, Science and Sandbox games only. In Making History missions, the mission builder and stock training or scenario saves it stays off: no toolbar button, no recording, ghosts or rewind, and no changes to stock screens.

## Controls

| Key | Action |
|-----|--------|
| **Y** | Open or close the Parsek windows, as the toolbar button does (Flight, Map and KSC views). Change it, or clear it, in the Parsek row of Settings > Input on KSP's main menu (on the same page as Toggle UI). If you set it to the EVA parachute key (P), it opens the parachute instead while you fly an EVA kerbal. It does nothing while you type in a text field |
| **[** or **]** | Stop watching: the camera returns to your vessel, from any distance. In a Mission Rewatch: step to the previous / next vessel of the mission |
| **W** | While watching, step to the next flying ghost near the camera (does nothing in a Mission Rewatch) |
| **F** | In a Mission Rewatch: open or close the mission's Profile, to warp to a moment of the mission |
| **V** | Toggle watch camera between Free Orbit and Horizon-Locked (watch mode only) |
| **Esc** | Close the Parsek window in front, as its Close button does (the main window last; closing the main window closes every Parsek window). With no Parsek window open, Esc works as in stock |
| **Ctrl+Shift+T** | Open the in-game Test Runner (any scene) |

The Parsek window is available from the toolbar button in Flight, Map, and KSC views. The Tracking Station has no Parsek window and no toolbar button: every recording, mission, loop and watch control lives in the Parsek window in Flight or at the Space Center. Recording is triggered automatically on launch/EVA; there is no start/stop hotkey.

Parsek's windows, popups and tooltips follow the **UI Scale** slider in KSP's settings, like the stock interface. Map markers and ghost name labels keep their size.

## Install and First Load

**Parsek changes a lot of KSP's internal systems** (career funds, science and reputation, contracts, research, buildings, crew, saving and loading, time warp and how vessels appear), so check the README's Supported Mods list for the mods tested with it. Many other mods work too; those that change careers, crew, contracts, saves, time warp or vessel spawning are the most likely to conflict. Other Mods and Rewinds below explains what even a compatible mod cannot get from a rewind.

Parsek must sit in `GameData/Parsek`. If it is installed wrong, a message on screen once the main menu settles says so and how to fix it: when Parsek loads from the wrong place (inside a second `GameData` folder, inside the zip's own folder, loose in `GameData`, or a leftover copy in another folder), and when some of its game patches fail to load (usually another mod or a different KSP version), naming the features that may not work. Each notice shows once per game start and never on a correct install; details are in `KSP.log`.

The first time Parsek opens one of your existing saves, it first makes a one-time backup of that save, taken before Parsek changes anything, and says so on screen. The copy is a separate save named `<Name> (pre-Parsek <date>_<time>)` in KSP's Load menu, so you can always go back to your career as it was before Parsek. If the backup fails (for example, the disk is full or the save folder cannot be written), Parsek switches itself off for that save and says so on screen: it records nothing, changes nothing in your career and keeps none of its own data in the save, and its toolbar button stays hidden. Fix the problem, then load the save again from the main menu: Parsek tries the backup again and starts normally once it succeeds.

**Installing Parsek into a career you already play** keeps what you have: contracts you have accepted stay active, buildings keep the levels you upgraded them to, researched tech stays researched, and the science each experiment has already given stays in the Science Archive, also after you rewind past the install. Parsek starts its timeline at that moment: the Timeline shows a "When Parsek started" line with the funds, science and reputation you had then, and the contracts you had accepted appear there too. A vessel that was already flying before Parsek recorded it has no launch to go back to: once you fly it, its flights are recorded and replayed as usual, but Rewind to Launch is not offered for its mission, and the mission's Rewatch button is greyed with the reason in its hover.

**Saves from before the install.** If you load a save made before Parsek was installed (a quicksave, a named save, or KSP's own backup of one), Parsek starts fresh in it, as on a first install from that save, instead of mixing in what it recorded later in that career. Parsek's files for your later saves stay on disk, so loading one of those later saves still brings back its full timeline. The `<Name> (pre-Parsek <date>_<time>)` backup itself stays Parsek-free: when you load it, Parsek stays off there and says so once, so it stays exactly as your career was. To play Parsek in a copy of the backup, delete the file `parsek_backup_source.txt` from that save's folder.

Parsek is built to survive a crash or a power loss without losing your timeline. If Parsek cannot finish loading a save, a message says so and Parsek switches itself off for that save the same way: it changes nothing and keeps its saved data exactly as it was, so a later save never writes a half-loaded timeline over your career. Load the save again from the main menu to retry. If one mission's recording files are damaged (for example by a power loss while saving), that mission is set aside unchanged instead of deleted: it does not play as ghosts, its career history (funds, science, milestones) stays, and Parsek tries to read it again the next time you load the save. A Parsek data file that was being written when the game crashed is put back to its last complete version.

Since version 0.10.7, Parsek saves have a stable format: later versions of Parsek will keep loading them. If you open a save in an older Parsek, data it does not understand is kept unchanged rather than deleted, but career changes you make in that older version may not be kept, so play a save on the newest version you have used it with. From version 1.0.5 on, new flights are stored in about a third of the disk space, and new Rewind-to-Launch saves and Re-Fly points in about a tenth; flights and saves you already have keep their old form and keep working. An older Parsek hides the new flights (they come back when you update) and cannot rewind to a launch or Re-Fly a separation saved after the update. Saves made with earlier test versions of Parsek still load, on a best-effort basis: most of their history comes through, but anything that only an old test version could get wrong is no longer repaired.

### Uninstalling

Removing Parsek (by hand, or with CKAN) runs no clean-up step: only the `GameData/Parsek` folder is deleted, and your saves are not touched. After that:

- **Your saves still open in plain KSP.** Ghosts are never written into a save, so no phantom vessels appear. Vessels Parsek spawned at the end of a recording are ordinary vessels and stay where they are. Funds, science, reputation, research and buildings stay as they were in your last save. Stand-in kerbals Parsek hired stay on your roster as ordinary crew, and Parsek's crew reservations no longer apply.
- **What stops:** recordings no longer play, and there are no rewinds, Re-Fly, missions, supply routes or reserved resources.
- **What stays behind:** Parsek's data inside each save, in the `persistent.sfs` file and the `saves/<save>/Parsek/` folder, plus any `<Name> (pre-Parsek ...)` backup saves. KSP ignores this data. Delete the `Parsek` folder inside a save if you want it gone. If you reinstall Parsek, it reads whatever data is still there, but anything you flew in between was not recorded. Progress made while Parsek was removed (contracts, research, building upgrades, milestones, new kerbals, money, science and reputation) is taken over at the moment you reinstall it, and the Timeline shows one `Parsek resumed:` row with what changed. If something you did without Parsek repeats something a recorded flight already does later, nothing is paid or charged twice: research, building upgrades, finished contracts and strategies you have now stay as they are, and the recorded flight's later step costs and changes nothing; for a milestone or science the recorded flight's reward counts instead of yours; and a kerbal who died in between stays dead, so that flight only plays back. You can't go back to before the reinstall: Rewind, Re-Fly and Warp to time to an earlier moment are greyed out and say why (a Mission Rewatch of an older mission still plays). A save written by Parsek before this update cannot tell when Parsek was removed, so check that career after reinstalling.
- **To get your career back exactly as it was before Parsek**, load its `<Name> (pre-Parsek <date>_<time>)` backup from KSP's Load menu (with Parsek still installed, Parsek stays off in it).

## How It Works

### Recording a Mission

1. Launch any vessel (career mode recommended for resource tracking)
2. Recording starts automatically when the vessel leaves the pad/runway
3. Fly your mission normally
4. Recording follows the whole mission: staging, docking, undocking and EVAs become branches of the same mission tree, and switching vessels does not stop it (see Vessel change below)
5. Leave the flight (Esc > Space Center or Tracking Station): the mission is committed to the timeline automatically. A Revert to Launch instead throws the reverted flight away

Going EVA from a vessel on the pad auto-starts recording on the EVA kerbal. Going EVA mid-flight branches the recording: the kerbal gets a linked child recording and the vessel keeps recording as another branch of the same mission. Both are always on: there is no setting to turn automatic recording off.

### EVA During Recording

If a kerbal goes EVA while recording a vessel, Parsek automatically:

1. Ends the vessel's current recording segment at an EVA branch point (nothing is committed yet)
2. Starts a new linked child recording for the EVA kerbal, while the vessel keeps recording as a second child of the same branch
3. Once the mission is committed, both ghosts play back - the vessel ghost and the EVA kerbal ghost
4. When the parent vessel spawns, the EVA'd kerbal is excluded from its crew

A kerbal leaving an external command seat, or let go by a claw, is an EVA too, recorded the same way. Only a split that leaves two vehicles is an undock.

### Merge Dialog

When Parsek needs you to decide what happens to a recorded flight (see below for when), a dialog offers:

| Situation | Options |
|-----------|---------|
| Vessel destroyed or intact | Merge to Timeline, Discard |

- **Merge to Timeline** - Recording is merged; if the vessel is intact, it will appear in the game world when the ghost finishes playing
- **Discard** - Recording is thrown away. Every career effect captured during the discarded flight - contracts accepted or completed, tech researched, crew changes, milestones achieved, funds/science/reputation deltas - is rolled back as if the flight never happened. (Career actions unrelated to a recording, e.g. unlocking a tech node at KSC, stay.)

Auto-merge is always on, so the merge normally happens silently without this dialog:
leaving the flight for the Space Center, the Tracking Station or the main menu commits the
mission (a Quit without saving drops it instead, see Scene Transitions). One exit always asks regardless: concluding a Rewind to Separation attempt (whose
dialog can also offer "Merge & Seal" and "Commit (don't seal)"). A map Switch To onto another vessel never asks (outside a Re-Fly): the
flight you are leaving is merged, or dropped when it changed nothing. A Revert never shows it: the reverted flight is thrown away. (There is no setting for this. The
2026-08-27 settings simplification hardwired auto-merge on; the toggle earlier versions
of this guide described no longer exists.)

### Rewind to Separation (v0.9+)

When a vessel stages, decouples, or undocks into two or more controllable pieces, Parsek automatically captures a **Rewind Point** (a quicksave plus a per-slot vessel map) so you can replay the split. An EVA is not a separation: going EVA never creates a Rewind Point, and an EVA kerbal never appears in Unfinished Flights. To undo an EVA mistake, use F9 (quickload) or Discard the flight. A crew member stepping out of a separated vessel does not end that vessel's flight, though: if the stage you staged puts Jeb out for an EVA report, takes him back in and later crashes, the stage is still an Unfinished Flight, and re-flying it replays the EVA too (Jeb is aboard at the separation). If Jeb instead boarded a different vessel, the stage can no longer be re-flown. This is stage recovery in spirit: launch an AB stack, stage, take B to orbit and commit, then later come back to fly the A stage down to a landing.

- **Unfinished Flights** - a separated controllable vessel whose flight you can still re-fly. It qualifies when it was destroyed (a crashed stage or lander), or when you left it orbiting or on a sub-orbital arc while you flew the other piece (a deployed probe, an upper stage left coasting). Any other separated vessel that ended landed, splashed down, orbiting or sub-orbital can be added by hand with its **Stash** button while its Rewind Point still exists. A flight that ended Recovered, Docked or Boarded, or that earned anything after its separation (science, funds, reputation, a milestone, a contract result, a recovery), cannot be re-flown: a Re-Fly may only replace a flight that has nothing to give back, so merging one never takes away something your career already counted on. A flight whose only losses were crew or reputation stays re-flyable. Older saves are tidied on load: such flights leave Unfinished Flights. An EVA kerbal is never an Unfinished Flight. The list shows as the read-only **STASH** folder under its mission in the Recordings tab (you cannot hide it); the same rows carry their buttons in the Missions window, and the Timeline's Re-Fly view lists them too.
- **Fly** - re-flies the unfinished vessel from the moment of the split. Parsek loads the Rewind Point quicksave, strips the other split siblings to ghosts, and hands you the active vessel. Fly is greyed, with the reason on hover, while it cannot run safely (for example while another re-fly is in progress, or while the split still lies in your future after a Rewind to Launch).
- **During a Re-Fly** - you can fly only the re-flown vessel and its own crew on EVA (EVA, boarding, docking and undocking work as usual); switching to any other vessel, including a piece the re-fly itself separates, does nothing. Rewards are filed under the vessel that earned them. A vessel a later committed flight still uses appears as a ghost until that flight takes it over. When you merge, Parsek first checks that the merge would not lower your funds, science or reputation at any point on the timeline, kill a kerbal a later flight needs or wreck a building a later upgrade uses; if it would, the Merge dialog says why and offers Discard only. If the re-fly loses more reputation than the flight it replaces, the original loss is kept instead. Discard and Retry always work and put your career back exactly as it was before the Re-Fly; after a Rewind to Launch, what your committed flights earn later still arrives when the timeline reaches it.
- **Seal** - closes the slot for good: the flight as recorded becomes final and leaves Unfinished Flights, and once every slot of a Rewind Point is closed its quicksave is deleted.
- **Merging the re-fly** - when your re-fly ends, the normal Merge dialog appears. Merging replaces the old flights with the new one; if the re-fly reached a stable ending (orbit, landed, splashed, recovered, docked, boarded), split again, or earned anything after the split (science, funds, reputation, a milestone, a contract result, a recovery), the slot seals; if it crashed and earned nothing it stays an Unfinished Flight you can re-fly again from the same slot. When the slot could stay open, the dialog offers "Merge & Seal" beside "Commit (don't seal)". When the merge takes the old flight's losses off your career, a short message says which: a kerbal's death, a contract failure, a reputation penalty.
- **What stays after a merge** - Only a flight that earned nothing after its separation can be re-flown, so merging a re-fly undoes only what the replaced flight lost: its crew deaths, the reputation lost for them and for the vessel, and building damage. Nothing your career already counted on is taken back: science, funds, reputation gains, milestones, contract results, tech, facilities and strategies stay, and so do Space Center actions, starting balances and launch costs. What the re-fly itself earns and loses counts in their place.
- **Revert during re-fly** - pressing stock Revert-to-Launch or Revert-to-VAB/SPH while a session is active shows the same three-option dialog: Retry from Rewind Point (re-loads the split moment in FLIGHT either way), Discard Re-fly (throws away the current attempt and returns you to the scene you clicked at the split UT; the tree's other re-fly state is preserved and the Unfinished Flights entry remains), or Continue Flying (Esc does the same). On a game with "Allow Revert" off (the Hard preset) stock hides the revert buttons, so Retry is not offered there; leave the flight (Esc > Space Center) to merge or discard the re-fly.
- **Disk usage** - Settings > Diagnostics shows "Rewind points on disk" (total size + file count; hover it for the live counts). Rewind Points self-reap when the split has been fully resolved.

See `docs/parsek-rewind-to-separation-design.md` for the full feature design.

### Timeline Playback

After merging, wait on the pad (or time warp) until UT reaches the recording's timestamps:

- A ghost vessel appears (opaque replica with original part meshes and textures) and replays the recorded flight
- Engine flames and smoke appear on the ghost during burn phases (both modern EFFECTS engines and legacy stock parts like the Flea SRB). Engine flames, RCS jets and reentry fire stay lit at every time warp the ghost is drawn at, so a long burn watched under warp keeps its plume; one-off effects (staging puffs, part explosions, launch dust, splashes) keep their old warp limits and do not show at high warp
- Ghosts draw stock-style reentry flames even when a mod such as Firefly replaces them on real ships (Firefly's own flames stay on your real vessels)
- Parts that were decoupled or destroyed during the recording disappear from the ghost at the correct time
- Parachute canopies deploy on the ghost at the correct time (real canopy mesh, not a placeholder)
- Engine shrouds are jettisoned on the ghost when staging occurs
- Solar panels, antennas, and radiators extend/retract on the ghost
- Landing gear deploys and retracts on the ghost
- Cargo bay and service bay doors open and close on the ghost
- Lights turn on/off and blink on the ghost
- Procedural fairings are displayed on the ghost and disappear when jettisoned
- RCS thrusters emit particle FX when firing on the ghost
- Funds, science, and reputation changes from the recording are applied at the correct time
- When the ghost finishes, a vessel that survived the flight appears at its final position as a real vessel (unless the flight ended parked on the launch pad or runway; see Vessel Spawning)

### Crew Management

When you choose "Merge to Timeline", the recorded crew (e.g. Jeb) are reserved for the deferred vessel spawn. A replacement kerbal with the same trait is hired automatically so your available crew pool stays the same size. When the recording ends and the vessel appears, the kerbals who flew it are aboard and the replacement is removed, whether you are in a flight, in the Tracking Station or at the Space Center at that moment. A replacement who flew a mission himself comes back in that ship, not the kerbal he stood in for, and is not removed while he is aboard it. The recorded crew stay reserved until you recover the vessel.

### Timeline Window

Click the "Timeline" button in the main Parsek window to open a read-only chronological view of every committed recording, player action, and game event, anchored by a `(now)` divider line between past and future.

Top of the window, two or three rows of buttons:

- **Views** (first row, one at a time) - **Overview** shows the headline entries; **Details** adds lower-significance events (resource changes, individual career-event rows, etc.); **Rewind/FF** and **Re-Fly** show only the flights you can rewind to, fast-forward to, fly again or seal; **Career** shows one career subject at a time (see below). Flights you archived in the recordings list (each row's Archive box) never appear on the Timeline; un-archive them in the recordings list to bring their rows back. Archiving hides only a flight's own rows (launch, separation, spawn and crew loss), never its career rows: contracts, milestones and so on stay in the Career views either way.
- **Second row** - depends on the view. Under Overview and Details: **Recordings**, **Actions**, **Events** (each toggles that kind of row in and out). Under Career: **Contracts**, **Strategies**, **Facilities**, **Milestones** and **Tech**. Rewind/FF and Re-Fly have no second row; the time range sits directly under the views.
- **Last row** - the time range: **Last Day**, **Last 7d**, **Last 30d**, **This Year**, **All** and **Custom**, always shown, with the one in force lit (see Time-Range Filter below).

What the rows show:

- **Overview** has the headline rows: launches, vessels you can control appearing at the end of their flights (deployed surface science, placed or dropped parts and anything else with no command part and no kerbal aboard appear in Details only), crew deaths, Unfinished Flights, milestones, contract completions and failures, facility upgrades and destructions, tech node unlocks, and cheats. Part purchases and a strategy's science exchange stay in Details.
- **Details** adds the rest, including a kerbal stepping out on EVA (`EVA: ...`) and boarding again (`Board: ...`), and each flag a kerbal planted (`Flag: First Steps planted by Jebediah Kerman on Mun`).
- A launch row names the mission and then the ship when the two names differ: `Launch: Mun Landing (Kerbal X) from Launch Pad on Kerbin`. EVA, separation and spawn rows name the ship.
- **Cheats** (the Alt+F12 cheat menu or debug console changing your funds, science or reputation) show as one pink row per run of cheats, with the net change: `Cheat: +100000 funds +100 sci +10 rep`. Other rows a cheat made (a contract the debug menu completed) keep their own wording but are drawn pink too.
- A crew assignment shows once per kerbal per vessel per mission, not once per recorded segment of that flight.
- What the game did on its own is not listed: a tourist leaving after its contract, an applicant who was never hired expiring, a dead kerbal removed from the roster. Dismissing a kerbal yourself is listed.
- Identical rows at the same moment (for example a tourism contract's per-tourist objectives) show once with a count: `... +1950 funds (x2)`.

The **Career** view lists every row of one subject from both Overview and Details, past and future: contracts accepted, completed, failed, expired or cancelled (a contract whose deadline ran out reads `Expired: <name>`, one that failed any other way `Fail: <name>`); strategies activated or deactivated; facility upgrades, destructions and repairs; milestones; and tech unlocks. Career reopens the last subject you picked. The time range still applies, so a Last Day / 7d / 30d range hides the future rows. Science games show only Facilities, Milestones and Tech, and Sandbox games have no Career button.

In Career games, hovering **Contracts** or **Strategies** also counts your slots, free first: `Contract slots: 4 of 7 free now (2 active, 1 reserved for later).` A slot is "reserved for later" when your committed recordings accept a contract (or activate a strategy) later while the ones active now are still running. Parsek takes the most it will hold at once between now and the end of the recorded timeline, so a contract that completes on day 50 frees the slot a flight's day-60 accept then takes, and only overlapping ones count. The reserved part is left out when nothing is reserved, and a fully upgraded Mission Control reads `no slot limit (2 active)`. For contracts this is the same count Mission Control uses when Parsek refuses an accept that would leave a recorded flight's later accept without a slot: a deadline frees its slot on the deadline date, a recorded Mission Control upgrade adds its slots when it happens, and contracts stock accepts automatically hold no slot.

Each entry row shows UT, then in Career games the **Funds** and **Science** you could spend at that moment (Science games show only Science, Sandbox neither), a description, and (for `RecordingStart` entries) the following buttons:

- **Funds** / **Sci** - what is spendable at the row's time: the balance then, less what later rows on the timeline already spend, which Parsek holds back. It is the same number a rewind to that row would leave you, and on the last row above the now divider it matches the stock funds and science hover (Total less Reserved). So a purchase never lowers the number (its cost was held back from the start); earnings raise it. Numbers are short and rounded down, never more than you have: `950`, `9500`, `12.5k`, `250k`, `1.52m`. A number equal to the row above is left blank, so it shows where it changes; the first row in view and the first row after the now divider always show it. Hover a column's header for a one-line reminder.

- **W** - watch button in flight. Enabled when the recording has a flying ghost you can watch: on your vessel's planet within 200 km, or farther away or at another planet while your vessel is safe to leave on rails (see Watch Mode); otherwise shown grayed out, with the reason on hover. A watched row shows **W\***.
- **R** / **FF** - same rewind / fast-forward buttons as the Recordings tab.
- **GoTo** - opens the Missions window on the mission this recording belongs to, revealing the row (the window opens itself if it was closed). There is no loop toggle on a Timeline row: looping is authored per mission in the Missions window, or per recording in the Recordings tab.

Hover a row's description to have the help line at the bottom of the window explain it:

- **Future rows** (below the "now" divider, dimmed) that hold a stock control name it, for example `Holds Research in R&D until Y1, D06, 14:05.` or `Holds Accept and Decline in Mission Control until ...`. The Timeline names only a hold the stock screen actually enforces: tech research, contract accept / decline and cancel, facility rebuilds (a recorded upgrade holds only the Rebuild), hires, the Administration strategy button the strategy shows now (Activate while it is inactive, Deactivate while it is active) and part purchases. A repair row names none, because what it holds (Upgrade and Rebuild of a damaged building) depends on the building being destroyed at the time you click.
- **Contract accepts** name the deadline, the advance, the rewards (once the contract's completion is on timeline) and the agent: `Deadline Y2, D105, 06:00. Advance 12000, reward 39270 funds + 18 rep. Agent: C7 Aerospace.` Completions and failures name the flight that closed the contract and the rep, science or penalty the row text leaves out.
- **Launches** name the crew, how the launched vessel ends and the mission: `Crew: Jebediah, Bill, Bob. Ends landed at Midlands on Mun. Mission: Mun Landing.`
- **Greyed rows** say why they did not count, for example `Not counted: already completed earlier on timeline, so no reward was paid.`
- The **now divider** reads `Rows below happen on their date and hold stock controls until then.`

### Recordings Tab

The Recordings tab is the second tab of the Missions window (click "Missions" in the main Parsek window); it is shown in Advanced mode only. It lists all committed recordings in a sortable table. Recordings that belong to the same mission collapse into its folder, an expandable parent row; the folders are the missions' own and cannot be made or rearranged by hand (an older save's hand-made folders are folded back into their missions on load). Double-click a mission's folder name to rename the mission. Under a mission's row, the launched vessel's own segments are listed directly, while every other vessel that flew in the mission (a probe, a lander) gets an expandable flight row of its own; a mission's `/ Debris` and `/ Crew` subfolders show just `Debris` and `Crew` under it.

The tab looks like the mission Profile window: tight rows one button high, each level of the tree indented a little further (no tree lines), folder names and section headers in bold and the recordings themselves in regular text.

A flight is stored as one or more recordings, one row each. Parsek decides where a flight is divided when the flight is committed, and never changes those rows afterwards: flying the same ship again later adds new rows after its last one, and undoing a loop, hide or ghost-off setting does not regroup old rows. (A Re-Fly is the one exception: it replaces the part of the flight you re-flew.) Flights recorded from version 1.0.5 on are divided at every maneuver that changes the kind of orbit (reaching orbit, leaving for another body, capture, deorbit), so their rows line up with the mission's Profile; older flights keep the rows they were committed with.

Section headers: under a vessel, its rows are grouped under the sections of the mission's Profile, with a bold header row such as `Ascent`, `Minmus orbit` or `Descent` above them. When one row spans several sections (an older flight, or a trip Parsek keeps in one row), the header names them first to last, for example `Kerbin orbit - Transfer to Minmus`. Headers show only when the table is sorted by launch time (either direction), so a header never repeats over its own rows.

Columns:

- **Playback enable** - per-row checkbox; when unchecked, the flight has no ghost anywhere: no ghost in the world, no map icon, no orbit line, no Tracking Station entry and no drawn trajectory. Re-ticking it brings all of them straight back. Visual-only: the recording's career effects (resources, contracts, crew, and the final vessel spawn) still apply regardless. To keep a flight out of the career, Discard it before it is committed; a committed recording cannot be deleted. The header checkbox toggles all rows at once, and so do the folder and flight-block checkboxes for their own members.
- **#** - row index.
- **Name** - vessel name; double-click to rename the ship (the same rename as its Missions-tab row).
- **Phase** - colored label (`atmo`, `exo`, `space`, `approach`, `surface`), with the body path when the flight changed bodies (`Kerbin -> Mun exo`). A row cut at a maneuver or an atmosphere entry shows what it was cut as instead (`Kerbin reentry`, `Mun descent`, `Kerbin transfer`), and keeps that name even when the flight later turned out differently; the section header above it says what really happened. Sorting by Phase still sorts by the plain phase.
- **Site** - launch site name.
- **Launch** - KSP calendar format. Every Parsek date, duration and typed route interval counts in the game's own calendar: Kerbin or Earth days as set in KSP, or the days and years of a calendar mod such as Kronometer.
- **Duration** - compact format (e.g. "56s", "2m 30s", "1h 15m"). On a folder or flight row it is the time the flights inside cover, from the earliest launch to the latest end.
- **Status** - `future` / `active` / countdown `T-Xd Xh Xm Xs` for unspawned recordings, `past` or a terminal state (`Orbiting`, `Landed`, `Splashed`, `Docked`, `Recovered`, `Destroyed`) for finished ones, debris included. Color-coded. Hovering shows where the flight ended (for example `Ends: Shores, Kerbin`), the vessel an EVA started from, the highest altitude and speed it reached, and chain status when flying alongside an active ghost.
- Recordings themselves cannot be deleted; use **Archive** to hide one.
- **Loop Ghost** - per-row loop toggle. Header checkbox toggles all rows. See Loop Playback below.
- **Period** - launch-to-launch loop period with a unit button that cycles `sec -> min -> hr -> auto`. "auto" inherits the default from Settings -> Looping. Blank while the row's Loop is off. If the period would put more than 20 copies of the flight in the air at once, the cell shows the slower period actually flown, in amber; hover it to see the period you typed, which is what clicking the cell edits.
- **Watch** (flight only) - "W" / "W*" button. See Watch Mode below.
- **Rewind / F.Forward** - "R" (rewind) for past/active recordings with a rewind save; "FF" (fast-forward) for future recordings. The button is disabled if the operation is currently not safe; hover for the reason. Each target is offered once: a row under a folder that already offers the same R or FF leaves its own cell blank.
- **Archive** - per-row archive toggle. The header checkbox controls whether archived recordings are filtered out of the table (checked, default) or shown (unchecked). Archived recordings still play as ghosts, still apply their career effects, still spawn vessels; the toggle only hides the row from this table.

Click any sortable column header (#, Name, Phase, Site, Launch, Duration, Status) to sort by that column. Click again to reverse. The window is draggable and resizable.


### Time-Range Filter

A shared filter at the top of the Timeline window narrows both the Timeline and the Recordings table to a slice of the career:

- Quick presets: **Last Day**, **Last 7d**, **Last 30d**, **This Year**, **All** (clears the filter, the default). Exactly one of the six buttons is lit, so the range in force is always shown.
- **Custom** shows **From** / **To** sliders that pick any range over the full data range; dragging a slider lights Custom. Picking a preset turns Custom off and hides the sliders, and turning Custom off goes back to All. Turning Custom on while a preset is lit starts the sliders at that preset's range.
- The range applies in every view, the Career subjects included.

When a filter is active, the Recordings table shows a `Filtered: ...` line with a **Clear** button so the filter stays visible even with the Timeline closed.

### Loop Playback

A recording with **Loop** checked replays on a fixed launch-to-launch period: the ghost relaunches every N seconds/minutes/hours regardless of how long the recording itself is. When the period is shorter than the recording duration, successive cycles overlap and multiple ghosts coexist. Edit the period inline in the Period column, or leave it on `auto` to inherit the default from Settings.

### Missions

Click the "Missions" button in the main Parsek window to open the Missions window. A mission groups a recording tree (a launch and everything that came off it - stages, undocks, EVAs, docks) into a single unit you can loop as a whole, instead of looping each recording on its own.

- Each mission starts with a two-line bar. The first line is the mission itself under the table's column headings: its number, name (double-click to rename) with **Profile** at its right end, start time, how it started, how it ended, end time, and **Watch** (plus Rewind / Forward) in the right-hand Interact column. The second line is a one-line story (where it went, how long, who flew, how it ended and, in Advanced mode when it loops, the next launch in amber) with **Log** under Profile and **Collapse** / **Expand** in the Interact column. Collapse hides a mission's vessel rows; its title bar stays.
- The Interact column holds every button a row has: Watch and Rewind / Forward, Collapse, Fly or Stash with Seal on an unfinished flight, and Go to on a docked partner. At the Space Center a mission's Watch reads **Rewatch** (see Mission Rewatch below).
- Each row under the bar is one continuous vessel through the tree. Branches (a dropped stage, a separated probe, a docked partner) show as child rows with checkboxes; uncheck one to leave it out of the mission's render and loop.
- **Loop** a mission and the whole thing replays together on one shared clock - in flight, the Space Center, and the Tracking Station (the Tracking Station shows the replay; you set the loop, and watch it, from the Parsek window in Flight or at the Space Center) - handing the camera from stage to stage as the shared clock crosses each boundary when you watch it.
- If the loop period is shorter than the mission's length, the mission overlaps itself: it relaunches every period so several staggered replays of the whole mission fly at once.
- A dropped stage's predicted fall plays in the loop without lengthening it: each launch's falling stage plays to its own end, with its explosion if it crashed, even after the next launch has started, in flight and at the Space Center; in the Tracking Station each launch's fall gets its own icon when the loop relaunches at even intervals (a loop with an uneven relaunch schedule shows one fall at a time there). The fall turns with the planet, so it lands where the ground is now under it. A burn flown near a moon or planet the mission never lands on stays with its orbit in the replay; only the ground passing below differs from the original flight.
- Looped missions relaunch at the right time so the replay lines up with the live sky. A launch-and-orbit mission relaunches when the pad has rotated back under the recorded orbit; a Mun, Minmus, or interplanetary mission reschedules each relaunch to a real transfer or rendezvous window and re-times any parking loiter so it still reaches its target. A "Warp to..." button jumps to the next window; until the mission loops it stays greyed, and hovering it says what is missing. Atmospheric-only and surface missions loop continuously.
- A mission that rendezvous with a station relaunches phase-locked to the station's live orbit. When the station belongs to another mission and still flies the orbit where the recorded meeting happened, each relaunch waits until the live station and the launch site line up as they did in the recording (within about 20 seconds of the station's orbit), the way a Mun mission waits for the Mun; this also works for older recordings that only docked with it. Such a loop may launch only every day or two. The looped ship then closes in on the real station, docks with it and disappears into it; after the dock the map, Tracking Station and Space Center no longer draw it beside the station. If the station leaves that orbit, or passes the docking point more than 2 m/s faster or slower (an undocking push does not count), or is gone, the loop stops and a message says why and how to get it back (the loop's next-launch hover says the same); it resumes by itself once the station is back. A mission to a re-aimable destination re-aims its transfer each cycle so the icon flies a real trajectory to the destination's current position, and one that both lands and docks aligns both. A shape that cannot align (for example a non-resonant multi-moon pack) loops at its faithful recorded cadence with an amber reason explaining why.
- Each flight has exactly one mission. Older Parsek versions could clone a mission; a save that still holds such a copy loads without it.
- Looping, "Warp to..." and the include checkboxes are Advanced-mode controls; Advanced shows them in a small grid to the left of Profile and Log ("Warp to..." on the title line, the Loop row on the story line under it, reading `Loop [x] every [10] [sec]`, or, when a supply route repeats the mission, just a **Route** button beside Log). A period set by physics shows just its value, such as `~13d-19d`; hover it to see what sets it (a Mun window, Kerbin's rotation). Basic shows each mission's flights, Watch, Rewind / Forward, Profile, Log and Collapse, and no loop wording (a mission a supply route repeats has the same **Route** button, which opens the Logistics window on that route); a mission you looped in Advanced keeps looping.
- **Profile** opens the mission's profile: what the flight did, as a short tree of named phases (Ascent, Kerbin orbit, Transfer to Mun, Mun orbit, Reentry, ...) holding their events (burns named Circularization, Transfer, Capture, Return, Correction; stage separations, docking, EVA, flag plants, SOI changes, touchdown), one branch per vessel. Columns are Time (the launch date, then `T+` from it), Element, Location, Duration, Spent (the delta-v a burn or phase used, in orange; `~` marks an estimate for a flight recorded before Parsek kept the game's delta-v) and Left (delta-v left after it). The carets fold a phase or a vessel; hover a row to read the full sentence behind it: the orbit it holds or ends on (`83 x 77 km, 0.1 deg`, `Mun encounter, Pe 229 km`), where it landed, and the rule and evidence that named it. It is read-only and follows the mission's include checkboxes like the Log, and it can stand beside an open Log.
  - How phases are cut: the main phases are in bold. A phase you stay in (an orbit, the surface, docked) is joined to the next by a leg (Ascent, Transfer, Descent, Rendezvous). The burn that takes you out of an orbit starts the next leg, and the leg ends where you settle again: at the end of the capture or circularization burn, at touchdown, or at the dock. Everything in between belongs to the leg, so a burn on the way is a Correction. Burns at most two minutes of game time apart count as one maneuver, shown as one group row (`Deorbit burns (4)`). When you raise an orbit in several kicks, the Transfer starts at the last burn, the one that reaches the target; the earlier kicks are Orbit changes. Coming home and braking into an orbit you then keep ends the Return at that braking burn.
  - Descents are read back from the landing: a Deorbit, Descent or Reentry appears only when the flight comes down to the ground, every body has a "Deorbit burn", and a dip you take back up is an Orbit change. A Rendezvous appears only when the flight reaches the target and docks; phasing burns that lead nowhere stay Orbit changes. Other names you may see: "Escape from Kerbin", "Mun free return", "Periapsis lowering" (which opens Aerobraking), "Landing burn".
  - An orbit flown without time warp is worked out from the flight path, so a capture or circularization still gets its name. A stage left falling shows its Reentry or Descent to its predicted end, and the hover says which part is predicted. A probe released on the way to the Mun reads "Transfer to Mun" even when its recording stops before it gets there. Flown time at the end of a flight that no rule can name shows as its own "In space" phase, and another mod's teleport to another body is not shown as an SOI change or a transfer.
  - Times and durations count days and years once a mission is that long, in the calendar set in KSP's settings: `T+2y 371d 1:51:18` is 2 years, 371 days, 1 hour, 51 minutes and 18 seconds after launch.
- **Log** opens a step-by-step run log of the mission, one row per real event: the launch, each stage (`Staged: 2 pieces (TT-38K Radial Decoupler x2)`), a separation naming the piece that left (`Decoupled (Kerbal X Probe)`), docks and undocks naming the other vessel (`Docked (Kerbal X (mission 'Kerbal X'))`), each flag a kerbal planted (`Flag planted: First Steps`), and each vessel's ending (`End: Orbiting`). Columns are Time, Event, Location and Vessel: the first row shows the date and every later row the time since it (`T+0:02:18`, `T+2y 371d 1:51:18` on a long mission). Location says `Kerbin orbit` only where the flight recorded an orbit, otherwise the body and biome where they were recorded, or just the body. A piece list too long for the cell is shortened there; hover it to read it whole in the help line. The Log is the mission's own: a mission that leaves a vessel or a stretch out leaves its rows out too, and an open Log follows the include checkboxes as you change them. Two different vessels of the mission with the same name are told apart by a number, `Kerbal X [2]` for the one that appeared later, here and in the Missions rows (a ship keeps its name through its own undocking); a vessel that belongs to another mission (a docking partner) is named with its mission instead, `Kerbal X (mission 'Kerbal X')`.
- A dock with another mission's vessel shows as a **Docked partner** row naming that vessel and its mission; its **Go to** button scrolls the list to the other mission.

- **Renaming a ship**: double-click one of the mission's ship rows to rename that ship (Enter or a click elsewhere keeps the name, Escape cancels). The new name shows everywhere the ship appears: its rows, its ghosts, the map and Tracking Station, and the real vessel. The mission keeps its own name, and the ship's debris keeps its own name too. An EVA kerbal's row and another mission's ship (a docking partner) cannot be renamed here; rename a partner from its own mission.

Renaming a mission keeps its Recordings-tab folder name in sync, and renaming the folder renames the mission. A mission is a flight, not a ship: renaming it never renames any of its ships, and the Timeline's launch row then shows both names (`Launch: <mission> (<ship>)`). A mission can take any name, even one another mission's folder already has: the mission keeps the exact name, and its folder in the Recordings tab is numbered (`Duna Supply #2`).

### Logistics (Supply Routes)

Click the "Logistics" button in the main Parsek window to open the Logistics window. A Supply Route turns a cargo run you flew once into a recurring automated delivery to the vessels it docked with.

How to make one:

1. Fly a cargo run: launch, travel to a destination, dock (or grab with the Advanced Grabbing Unit), transfer resources or stored inventory parts, and undock. A run can visit several stops, pick up as well as deliver, mine its own cargo, or start docked at a depot. Docking several times at the same vessel in a row (to re-align, or to move more cargo) makes one stop with the net cargo (put 100 in and take 40 back: the stop gets 60), and a dock where nothing moved at another vessel is ignored; only a dock at another vessel, or mining, in between makes a new stop. At a stop before the last one, the route's ghost draws only the transporter, and the stop's own vessel is not drawn again after the transporter leaves.
2. Commit the flight. If it qualifies, Parsek prompts you with an Open Logistics / Dismiss banner.
3. In the Logistics window the run appears as a **Candidate**. Press its **Create route** button: the Create Route window opens with the flight's sections already chosen (see Trimming a route below). A flight that cannot be a route as a whole, but part of which can, is listed too, and the window opens with that part chosen; Parsek does not prompt you for it. Press **Create Paused** (test it with Send first) or **Create and Activate** to turn it into a **Supply Route**.

Once created, a route replays the recorded run as a looped mission segment and delivers the same cargo at each stop every run, all of a stop's cargo when the ship first docks there. Route execution is pure math (deduct cargo at the origin, wait, add it at the destination), so no physical vessel is spawned in transit; the ghost is just the visual replay. Routes run on the game clock: after a load back in time (a rewind, a quickload, a Re-Fly) the runs after that moment are gone, and each is decided again from the restored vessels when the clock reaches it. Nothing is charged either way. Time warp and Parsek's own time jumps skip nothing: every run that came due in the skipped time happens, in order, each one delivering or holding (destination full, origin empty) as it would have at its own moment.

The window has three sections, Active Routes, Paused Routes and Candidates, each with a coloured title bar and a count; click a title bar to fold its section. Each route row shows the route's name over where it runs from and to, what each run delivers, how often it runs, the countdown to its next run (hover for the exact date) and one Status word (Delivering, Scheduled, Held, Paused, New, Sending one run, Broken). The Interact buttons on the right are a 2x2 grid: **Activate** or **Pause** with **Send** beside it (one run, then stay paused; on a paused route the run starts when you press it, and a route timed to a launch window (the pad, a station or a transfer window) waits for its next window; while it counts down, **Cancel** takes it back). **Activate** starts the route's schedule again from the press: it launches at once when its window allows, otherwise at the next window, and the runs it would have made while paused are not delivered, then **Go to** (the mission the route repeats, on the Missions tab) and **Watch** (in flight, follows the route's delivery ghost with the camera while it flies; greyed with the reason otherwise, and **W\*** while you watch it, press again to stop). Click a route's name to open its details, where **Rename** and **Delete** sit side by side, with **Log** (the route's Route History window: every run it sent, picked up and delivered, with its pauses; more than three runs made in one time warp or time jump show as one row per stop with their totals), **Trim...** (see below) and **Add docked modules** under them (press it after docking a new module to the route's origin or a stop, so the route delivers to it too; undock visiting ships first). A press first opens a confirm window that lists what it would change at each endpoint: the parts added or removed and the storage they bring (fuel, ore, inventory slots and volume), with a total when more than one endpoint changes; **Update** applies it and **Cancel** leaves everything as it was (when nothing would change, the window says so and only offers **Close**). After **Update** a screen message says what changed, and a change also shows as a row in the route's Log.

- **Cadence** - Advanced mode sets how often a route runs (the Every stepper and the detail block); Basic shows the interval read-only. Inter-body routes deliver every Nth transfer window.
- **Origins** - routes can start from KSC, from any other launch site (a Kerbal Konstructs pad on the Mun is a free source of cargo like KSC), or from any docked depot, and chaining routes builds hub-and-spoke networks. Routes never charge or credit funds, in any game mode: a KSC-origin route is free, and a depot-origin route takes its cargo from the depot: what all its stops receive, except cargo the ship picked up at a stop on the way (that stop gives it up) or mined itself.
- **Reach** - routes work same-body and between planets; inter-body delivery follows the transfer windows the ghost flies.
- **Legibility** - a route that is not delivering says why in its Status cell (origin out of a named resource, destination full, waiting on a linked partner, or cargo reserved by another route), and its details give the date of the last held run. A route that docked with a station stops while that station is off the orbit it was recorded on (or passes the docking point more than 2 m/s faster or slower), with a message naming the cause, and resumes by itself when the station is back. A route's ship shows on the map and in the Tracking Station the way a looped mission's ghost does: the part of its path it is on and what lies ahead. Candidates you do not intend to run can be **Dismissed** and restored later.
- **Round-trip** - two one-way routes can be linked into a round-trip pair so they alternate, modeling one reused transport flying out and back.
- **Limits** - routes carry no crew; one recorded flight makes at most one route (trim it to change its start or end); ElectricCharge is never route cargo; a deleted route loses the cargo it has taken; a run under way cannot be cancelled (Pause takes effect after it); routes connect only by docking port or the Advanced Grabbing Unit, never by fuel lines or hoses.

#### Trimming a route

A route repeats the part of your recorded flight you choose. The Create Route window (when you create a route) and the Trim Route window (the **Trim...** button under **Log** in a route's details) list the flight as a chain of legs. A leg is one flight of your ship that ends by docking or grappling somewhere to load or deliver cargo, and it is named by what it does there: "Launch from KSC, load by docking at Depot B", "Deliver by docking at Depot A", "Load by mining on Minmus" (mining is a leg that loads by mining). Tick **Use** on a run of legs next to each other: the first is where the route starts, the last where it ends, and the last must deliver:

- Untick sections from the top to start the route later. Start with a leg leaving a depot where your ship loaded cargo: that depot becomes the route's start depot and gives up what the route delivers, and the launch is skipped. The grey line above that leg then reads "Start depot" with what it gives each run. Or start at the mining site: the route starts at the first drilling or refining that filled the tanks it delivers, and every run includes all the mining time after that, pauses and hops included. Untick sections from the bottom to end it at an earlier stop; a route must end at a stop that receives cargo.
- A route that starts later delivers only what your ship took on after its start: what it loaded at the start depot or a later stop, and what it mined or refined itself after the start. Fuel or cargo it already carried (from Kerbin, or from an earlier depot) is not delivered, and the start depot gives up only what is delivered, never the fuel your ship burned on the way. To chain a separate miner and refinery, make two routes: one delivers ore to the refinery, the other starts at the refinery and carries its fuel.
- The route's ghost starts where the route starts: undocking from the start depot, or landed at the mining site with its drills and converters working.
- Time spent docked is waiting time: the grey "Docked at" lines between legs have no box and are never chosen, and neither is the grey line after your last dock. For now a route that keeps the legs on both sides of a dock still waits there as long as you did, and the result line says how much of a run is docked time.
- A new route starts with every leg ticked, which is the whole recorded run. When only part of the flight can be a route, only that part is ticked.
- Under the list the window says what the route does now and what it will do with your choice: where it starts and ends, what it picks up and delivers where, and how long one run takes. If your choice drops a delivery (cargo loaded before the new start, or unloaded after the new end), an amber line says so. A choice that cannot work (a gap between ticked legs, or a route that would not end at a stop) is explained there and the confirm buttons stay greyed.

Trim a route while it is Paused and no run is under way; the **Trim...** button is greyed with the reason otherwise. **Apply** saves the new trim (the route's Log shows it), **Cancel** changes nothing. A trim can always be undone by ticking the legs again.

A route that starts docked at a station in orbit stops while that station is moved off the orbit it was on when you undocked from it, with a message naming the station, and runs again by itself when the station is back, as a route's destination station already does.

A route from one station in orbit to another is timed by both stations. Each run launches when the two stations line up the way they did in your flight, if that happens within the next 2 days. If your flight coasted at least one full lap on its way (time warped, engines off), a run may also stay on that coast for up to 30 more laps, or skip some of the laps you flew, when that lets it leave sooner; it burns no extra fuel for that, but it arrives later, and the Logistics window shows the longer trip. If neither fits within 2 days, the run launches at once, timed to reach the destination station where it is. A route that brings its ship back to the station it left also waits until that station will be there for the return. The countdown and the next-launch date in the Logistics window show the launch it picked. A route made before 1.0.6 switches to this timing by itself, keeping a run that is already on its way.

Drills and refineries work only while their vessel is loaded (near the ship you fly); Parsek does not run them while you are away. When you come back, stock KSP catches up the production of the time you were away, as far as its inputs and tank space allow. So a route that starts at a refinery depot waits ("origin is out of LiquidFuel") until the refinery has made the full amount, then delivers. Visit the refinery now and then, or use a mod that runs converters in the background. A route that starts at the mining site does not wait: each run replays the mining you recorded.

See `docs/parsek-logistics-supply-routes-design.md` for the full feature design.

### Watch Mode

In flight, click **W** on a recording in either the Timeline or the Recordings tab (or on a group header in the Recordings tab), or **Watch** on a mission in the Missions window, to enter watch mode - the KSP camera follows the ghost vessel instead of the active vessel. A watched row shows **W\*** and any group containing the watched recording also shows **W\***. Press `[`, `]`, or click W again to exit. Press **V** while watching to toggle the camera between Free Orbit (stock behavior) and Horizon-Locked (ground stays at the bottom of the screen; picked automatically near planetary surfaces, free in orbit).

Clicking **W** on a group header cycles through the group's watchable vessels: each press advances to the next member with a ghost you can watch. While watching, the **W** key does the same across every mission: it steps to the next flying ghost near the camera.

While watching, the **Watching:** box at the top of the screen shows the ghost's name, its distance from your ship and the camera mode. Drag it with the left mouse button to move it out of the way; it always stays fully on screen, clicks on it do not reach the game, and it keeps its spot across game restarts (stored in `GameData/Parsek/PluginData/settings.cfg`, not in your save). Double-click it to put it back in its default spot, just right of the time warp dial.

When your vessel is safe to leave on rails (landed, on the pad, or in an orbit clear of the atmosphere), the watch does not stop at 200 km. As the ghost passes 190 km from your vessel, the camera keeps following it at any distance and at any planet, with real terrain and no loading screen; your vessel coasts on rails and its recording goes on. When the ghost comes back within 150 km of your vessel, the watch continues from your vessel's side as before. While you watch far away, time warp follows the normal rules for where the ghost is, the box at the top shows the distance from the ghost to your vessel and, when there is one, the time left before Parsek brings you back (your vessel's path reaching air or ground, its maneuver node or an alarm for it coming up). Esc pauses and the watch goes on; Save and the Alarm Clock's Add for a vessel alarm are greyed until you stop watching, while Load, Revert and the scene exits first end the watch (the camera comes back to your vessel) and then do what they always do. Contract goals that check the vessel you are flying do not complete while the camera is that far away, and neither does any goal a mod adds (such as Contract Configurator's); they can complete once your vessel has the camera again. If the watched ghost ends as a real vessel, the watch ends as any watch does: the camera comes back to your vessel and a message names the new vessel and where it is (for example "P1 is now a real vessel in Mun orbit"); only if your vessel can no longer take the camera back does it go to the new vessel. If your vessel is lost meanwhile, the stock flight-ended screen appears.

When your vessel is not safe on rails, watch mode exits as before when the ghost passes 200 km (with a message giving the reason) or leaves your vessel's SOI. Watch mode also exits when the watched ghost despawns at the end of its playback, and when it becomes a real vessel (the camera stays with your vessel and a message names the new one).

Whenever a watch ends and the camera comes back to your vessel, time warp drops to 1x, whatever rate you used while watching. Handing the watch between the near and the far watch, or moving it to the next ghost, keeps your rate.

### Mission Rewatch

At the Space Center, each mission's **Watch** button in the Missions window reads **Rewatch**: it replays the whole mission from its launch while you watch, then brings you back to exactly where you were. It is greyed, with the reason in its hover, when the mission has no launch save. As a safety check it also waits for any Re-Fly, merge or Merge / Discard question still open, which you will almost never meet at the Space Center: leaving a flight already settles them.

- Press **Rewatch** and confirm. Your save is copied, the mission's launch save loads, and the flight opens 10 seconds before liftoff with the camera on the launch vehicle. Every other recording plays and real craft appear as usual; you only watch.
- The **Rewatching:** box at the top shows the mission, the watched vessel and the mission clock (T+). `]` / `[` step to the next / previous flying vessel of the mission (debris is skipped); during a time warp the first press only brings time back to 1x (stopping a Profile warp) and the next press steps. **W** does nothing. **V** changes the camera mode as in any watch. In map view, **Tab** puts the map camera back on the watched vessel.
- **F** opens the mission's Profile window. Each row ahead of the clock has a `>>>` button under **Warp to...**: press it and time warps there, arriving at 1x 10 seconds before the moment (30 seconds before a landing, splashdown or dock) and slowing down one warp step at a time on the way. The camera follows the row's vessel: until that vessel separates it watches the vessel it comes from, and at the separation it moves to the row's vessel without slowing the warp. If you are watching another branch when you press `>>>`, the camera moves to the right vessel first and waits 3 seconds at 1x before the warp starts. The running row's `1x` stops the warp. Rows behind the clock are greyed: there is no going back.
- When the watched vessel's flight ends and another vessel of the mission still flies, "Next: <vessel> in 5" counts down at 1x and the camera moves to that vessel: the closest one on the same planet, else the closest anywhere. Debris does not count, nor a vessel whose own flight ends within the countdown, nor a loop's replay after the original flight; a vessel sitting on the ground or in orbit that flies again later does. A crash first plays its explosion and a 5-second look at the wreck. `[` or `]` during the countdown stops it and watches the vessel you step to.
- With the BetterTimeWarp mod installed, its "Disabling EC Usage" and "Enabling EC Usage" messages are not shown while you rewatch.
- When no other vessel of the mission still flies, "Rewatch ending: back to the Space Center in 5" counts down at 1x (time warp is lowered on the way, and raising it is blocked during the count), then you go back.
- To leave earlier, open the pause menu (Esc), pick Space Center, Tracking Station or Main Menu, and confirm with **Leave**. "Restoring your save..." shows while the copy is put back, then you are at the Space Center (or the main menu) at the moment you pressed Rewatch, with your save exactly as it was. Nothing done during the rewatch is kept. If the game crashes during a rewatch, the next start puts your save back before you can open it. If another program is using one of its files just then, the save does not open yet: a message names the file, and you try again in a moment. If it still cannot be put back after a few tries over a minute, the save opens anyway, and your save from before the rewatch becomes a save of its own next to it, named like `My Career (before rewatch 2026-12-22 0433)`. The same happens when you played the save on without Parsek after the crash, started a new game under its name, or renamed its folder: nothing you played is overwritten, and a message names the new save. After a crash in a rewatch of version 1.0.5 or older, your save from before the rewatch is put back, and what it replaces is kept once as a save too, named like `My Career (after rewatch 2026-12-22 0433)`, because an older version left nothing that tells whether you had played on. Delete such a save like any other when you no longer need it. If the copy cannot become a save, it stays in `GameData/Parsek/PluginData/RewatchKept`.
- While rewatching you cannot switch to any vessel, move the map camera to another planet or vessel, quicksave or quickload, or use the pause menu's Revert, Save and Load. Rewind, Fast-forward, Re-Fly, Warp to and Real Spawn Control are greyed, "Not available while rewatching", and so is every edit in Parsek's windows that would change your save (Loop and its period, include checkboxes, renames, Enable / Loop / Archive and the Archive filter, Seal, Stash, the supply route controls, the auto-launch period in Settings). Real vessels, the mission's own ships once they turn real included, open no part menu and no crew hatch, and the action group and RCS keys do nothing; a click on them simply does nothing. A ghost's map icon menu has no Set As Target. Alarms do not fire.

### Rewind / Fast-Forward

- **R** reloads the quicksave captured at the recording's launch, undoing everything that happened since. All committed recordings (including the one you rewound to) replay as ghosts from that point; you can launch new missions alongside them. Research and building levels go back to that moment. Funds and science show what you can spend now: the balance at that moment minus what your committed future still needs (see Reserved Resources); reputation shows its real value. Each committed purchase, contract and reward then applies once, when the clock reaches it.
  - A rewind only moves the clock. It never undoes a merged Re-Fly and never reopens or closes an Unfinished Flight: a sealed flight stays sealed, an open one stays open.
  - A tech node the game gave you for free (a monolith's tech gift, or the debug menu) is kept like a researched one: it costs no science and unlocks again when the timeline reaches it.
  - After a rewind, a revert (to launch, or to the VAB / SPH), a scene change, a save and its reload all show only what the clock has reached. Money, science and contracts your committed flights earn later arrive when the timeline reaches them, never early.
  - Ships and flags you flew after the rewind's save was made, but at earlier game dates (for example after going back in time once already), come back as recorded: a ship whose flight has ended appears again where it ended (unless that flight recovered or lost it), one still under way replays as a ghost, and their flags are planted again. A replayed ground-science station keeps working, and a kerbal hired later is hired again when the clock gets there. Ships you never recorded are kept too: one that existed by then is there as it was, and one you recovered or lost is not there again. The same happens when a Re-Fly starts or is discarded. F9 and the Load menu do not do this: they put back the save exactly as it was.
  - A vessel a committed flight still uses after the rewind moment (flies, docks with, boards, moves cargo with, picks up or recovers) is held back until that flight reaches it, including a vessel from another mission. In flight it shows as a ghost where it was; the Space Center and the Tracking Station show nothing for it until its flight's own ghost appears. The flight's end brings it back as a real vessel. If that flight recovers it, it stays gone: you cannot recover it yourself, and its recovery is paid once, when the timeline reaches it.
  - If another program (a backup or cloud sync tool) is using the save file, Parsek retries briefly, then the rewind stops with a message and your game stays as it is. If the file was taken only while the rewind was starting, a Re-Fly under way has already ended; the message then says so. Try again in a moment.
- **FF** instantly advances the game clock to a future recording's launch UT. The current scene stays (KSC stays KSC, flight stays on the current vessel). If a ghost is being watched, watch transfers to the fast-forwarded recording.

Both buttons show a confirmation dialog naming the recording before acting. A forward jump says how far the clock moves in calendar words ("Time will advance by 2 years, 363 days, 3 hours and 57 minutes."), and the message after it in short form (`2y 363d 3h 57m`), on your calendar setting. Your other ships fly on during any jump as they would under time warp. One that hits a planet or moon on the way is lost with its crew, and a message names it after the jump. The dialogs of FF, a mission's Warp to and a forward Warp to time list such ships first; Warp to time leaves the flight before it jumps, so from flight it counts the ship you fly too. Nothing is listed beforehand for Real Spawn Control and the Tracking Station's Warp to Spawn, which open no such dialog, nor for a Warp to time that rewinds first. Disabled buttons hover-tip their blocker ("Stop recording before rewinding", "Rewind save file missing", etc.).

### Real Spawn Control

Click the "Real Spawn Control (N)" button in the main Parsek window (Advanced mode) to open the spawn control window. The button shows how many recorded craft are close enough to spawn and is grayed out when there are none.

The window lists ghost craft within 250 m of your vessel whose recording ends in the future - vessels that will become real when their ghost playback finishes. Debris is never listed, only vessels you could control. A ghost farther away cannot be spawned from where you are, so it is not listed. Each row shows:

- **Craft** - vessel name
- **Dist** - distance from your active vessel
- **Speed** - how fast it is moving relative to you
- **Spawns** - countdown to the moment the row's Warp goes to
- **Spawn date** - the exact date of that moment
- **Status** - one word; hover it for the reason:
  - **Ready** - close and slow enough; Warp jumps to when it is due to spawn here. If it still cannot spawn then (something parked on its spot, an orbit too low to hold a vessel, no living crew, a flight that ended on the launch pad), a short message after the Warp says why.
  - **Leaves** - it leaves its orbit (for another body, a new orbit, or to land) before it would spawn; Warp jumps to just before it leaves, and it does not spawn here.
  - **Leaving** - it is leaving its orbit now.
  - **Too fast** - it is passing faster than 2 m/s relative to you; match its speed first.
  - **Passed** - its spawn time is already behind the clock.
- **Actions** - the **Warp** button; its hover says where it goes, or why it is grayed out.

Click a column header (Craft, Dist, Speed, Spawns, Status) to sort; click again to reverse. Default sort is by distance. Sorting by Status puts the rows you can warp to first.

The **Warp to Next Spawn** button at the bottom warps to whichever ready or leaving craft comes first. A screen notification appears when a new ghost craft comes within 250 m at under 2 m/s; for a craft that leaves its orbit first, it says where it goes (for example, "leaves orbit for Mun in 2m 0s").

### Kerbals Window

Click the "Kerbals" button in the main Parsek window to open the Kerbals window. It is available in both Basic and Advanced mode: it is where Parsek explains why a kerbal you committed to a recorded flight is missing from the crew assignment list. The main button stays count-free; the detail lives inside the window itself. The window has two tabs, both read-only column tables:

- **Roster** - one row per kerbal, answering "who can I fly right now, and why not". Rows are grouped by crew slot: a kerbal's stand-ins are listed directly under him, marked with a tree line.
  - **Kerbal** - name and trait.
  - **Status now** - one of `Available`, `Assigned (vessel name)`, `On EVA`, `Reserved: aboard <vessel>` (a committed flight ends with him aboard that vessel), `Reserved: <mission>` (a committed flight holds him), `Reserved for <kerbal>` (a stand-in held while covering someone else's seat), `Stand-in for <kerbal>` (only while he is actually covering the seat; the cell adds `(aboard <vessel>)` when it fits, or names the craft on hover), `Retired`, or `Lost`. Hover a `Reserved` status to see which flight holds the kerbal: a reservation does not end when the flight's date passes; it lasts while that flight stays on timeline. Hover a `Lost` status to see the mission he died on; when an Unfinished Flight whose re-fly would reach his death is open (he died aboard that separated vessel, or on an EVA from it), the hover also says re-flying it can undo the loss. A kerbal the Astronaut Complex lists as lost reads `Lost` here too, also when no recorded flight caused it.
  - **Last flight** - the kerbal's most recent recorded flight and how it ended. Click it to scroll the Timeline window to that flight's start.
  - Kerbals with nothing to report - available, no reservation, no stand-in, no recorded flight - are collected behind one closed row, `Available, no recorded flights (N)`. Click it to list them.
- **Flights** - every mission a kerbal flew, grouped per kerbal.
  - Each group's header reads `Name [Trait] - N missions: n recovered, n lost, n aboard, n unknown`, and clicking it folds the rows away and leaves that summary.
  - **One row per mission**, not one per recorded flight segment: a mission flown across several segments (a launch, a docking, a landing) is one row. Rows carry the mission's launch **Date** (calendar time, the same form the Timeline uses), the **Mission** name (followed by `(flown by <kerbal>)` when a stand-in flew that seat instead of its owner), and its final **Outcome** (`Recovered`, `Lost`, `Still aboard`, or `Outcome unknown` when the mission has no recorded ending). Hovering the Outcome cell lists every segment and how each one ended; hovering the Mission cell names the underlying recording.
  - **Click any row to scroll the Timeline window to that flight's start.** It opens the Timeline if it is closed, and clears a filter or time range that hides the flight.

When Parsek takes a reserved kerbal out of a craft you launched and seats his stand-in, a short on-screen message says so. Trying to dismiss a kerbal Parsek manages (reserved, standing in, or retired) shows an "Action Blocked" dialog explaining why. In the Astronaut Complex and the VAB/SPH crew dialog, a reserved kerbal's row and tooltip use the same words as this window.

The window is draggable and resizable down to 586 x 150. It keeps its tab and its folds when you close and reopen it; the folds reset on a scene change.

### Settings

Click the "Settings" button in the main Parsek window to open the Settings panel. This is the only place Parsek settings are edited: KSP's own Difficulty Options screen (Esc > Settings) deliberately shows no Parsek section.

Which values stick where:

- **Install-wide** (stored in `GameData/Parsek/PluginData/settings.cfg`): the interface mode, ghost audio, recorder sample density, verbose logging, the three tracing toggles and the readable `.txt` copies. Once you change one it keeps your value across every save, F9 quickload, rewind and KSP restart. Until you first change it, each save uses its own stored value (a new save starts from the defaults below).
- **Per save**: the auto-launch period. It lives in the save, so a quickload or rewind restores the value that save had, and a new save starts at 30s.

The sections appear in this order. Basic mode shows Interface and Ghosts; Advanced adds Looping, Recorder Sample Density and Diagnostics.

Interface:

| Setting | Default | Description |
|---------|---------|-------------|
| Basic / Advanced | Basic on a new install, Advanced where Parsek was already in use | Basic shows the core windows only: Timeline, Missions, Logistics, Kerbals and Settings. Advanced adds Real Spawn Control, the raw Recordings tab, the Missions loop controls and the three Advanced-only Settings sections. The mode is visibility only: hidden windows keep working in the background |

Ghosts:

| Setting | Default | Description |
|---------|---------|-------------|
| Ghost audio | 70% | Volume multiplier for ghost engines, RCS, decouplers, and explosions. Set to 0% to mute |

There is no "Show ghosts in Tracking Station" setting, and never has been. Ghosts always get their Tracking Station presence.

Looping (Advanced only):

| Setting | Default | Description |
|---------|---------|-------------|
| Auto-launch every | 30s | Loop period of missions whose period is set to `auto`; shorter than the flight means overlapping ghosts. Cycle the unit button to switch between sec / min / hr |

Recorder Sample Density (Advanced only): three preset buttons plus a live summary line showing the resulting sampling thresholds.

| Preset | Description |
|--------|-------------|
| Low | Fewer samples, smaller files; trajectories may look angular during sharp maneuvers |
| Medium (default) | Balanced sampling for most flights |
| High | Dense sampling for cinematic recordings; larger files |

Diagnostics (Advanced only):

| Setting | Default | Description |
|---------|---------|-------------|
| Verbose logging | On | Detailed Parsek lines in `KSP.log`. Keep it on if you report bugs |
| Ghost render tracing (Warning: huge logs) | Off | Write detailed per-ghost render placement diagnostics to `KSP.log` |
| Map/TS render tracing (Warning: huge logs) | Off | Write map and Tracking Station ghost rendering to `KSP.log` |
| Ledger apply tracing (Warning: huge logs) | Off | Write ledger reconstruction and apply detail to `KSP.log` |
| Render probe | Off | In flight, write the camera, floating origin, time warp, Scatterer and EVE render state to `KSP.log` when it changes, for reports of render artifacts. Ctrl+Shift+Y writes a MARK line and a fresh snapshot at the moment you see the problem |
| Write readable .txt recording copies | Off | Also write human-readable `.txt` copies next to the binary recording files, useful for bug reports. Costs extra disk. An install that already stored this setting keeps its value |
| In-Game Test Runner | - | Opens a runtime-test window. Ctrl+Shift+T opens a separate one of its own, in any scene |
| Run Diagnostics Report | - | Writes a full report to `KSP.log`, for a bug report |
| Rewind points on disk | - | Size and file count of this save's Rewind Point quicksaves. Hover it for the live Rewind Point count and how many are crashed, stable or concluded |

There is no way to delete recordings, one at a time or all at once: a committed recording is part of the timeline and the career ledger, and removing it would break both. To stop seeing a recording, tick its **Archive** checkbox in the Recordings tab.

The "Defaults" button resets every Parsek setting, including the Advanced-only ones Basic does not show, except the Basic / Advanced interface mode, which stays where you put it.

### Reserved Resources

Funds and science already promised to recorded flights that have not run yet are held
back for you: the stock currency widgets show what is actually **available** to spend,
not the raw pool. Hover a widget at the Space Center, in the VAB / SPH or in flight to see
the breakdown as **Total** and **Reserved**, plus **Short by** when the committed future needs
more than you have and **Debt** while one is outstanding.

Only costs your committed future actually pays are held back; the fail penalties of open
contracts are not, and a contract that fails pays its penalty when it fails. A career that never rewinds plays exactly like stock. A loss you cannot plan for
(a crew death, a failed contract) never pushes a pool below what later committed costs need:
the part below that is kept as a **Debt** and paid from your next gains. Flights and launches
are never blocked for the risk they carry, only for their own cost.

### Action Blocking

Anything your committed timeline does later is reserved on KSP's own screens, so you cannot do it twice or take what a recorded flight needs. Parsek uses the stock controls themselves, never badges or extra windows: the control is greyed out and its stock tooltip or description gives a short, dated reason, for example `Rebuilt to level 1 on Y2, D114, 14:05, blocked by timeline until then.`. This covers:

- **R&D** - researching a tech node, or buying a part or part upgrade, that an older Parsek version recorded the timeline getting later (also in the VAB/SPH part list); "purchase all parts" skips every part the timeline buys later and names it; buy such a part on its own.
- **Mission Control** - accepting a contract when a later committed accept needs the slot, declining a contract the timeline accepts later, and cancelling a contract the timeline completes, fails or cancels later. The contract's row also carries a dated note.
- **Administration** - activating or deactivating a strategy against a committed change.
- **Astronaut Complex** - hiring an applicant the timeline hires later (its row reads `Hired on <date>`), and dismissing a kerbal Parsek manages.
- **VAB/SPH crew dialog** - kerbals a committed flight holds are listed greyed with the reason and cannot be seated.
- **Space Center facility menus** - rebuilding a building to a lower level (Left Ctrl, "Rebuild lvl N") while a later level change of it is recorded; upgrading it while a later rebuild of it is recorded; and upgrading or rebuilding a damaged building while a later repair of it is recorded (upgrading and rebuilding repair it for free; repair it first, then upgrade).
- **In flight** - the EVA and Transfer buttons for a kerbal a committed flight still needs.
- **Tracking Station and Space Center vessel markers** - Fly, Recover and Delete for a real vessel a committed flight still flies, docks with, boards, recovers or takes a kerbal from later (the alarm clock's Jump to it, and recovering it to clear the launch site, are refused the same way): flying or recovering it early would let the timeline bring back its recorded copy as well.
- **Contracts in flight** - a new flight cannot fail a contract the timeline already completes, fails or cancels later: the fail is refused and the contract stays active until its recorded outcome.
- **Money held for later** - a purchase (building upgrade or repair, hire, part, tech, strategy setup) or a launch whose cost would dig into what later committed costs need is refused, and so is a Mission Control Decline whose reputation cost would. A refused purchase reads `Reserved for later costs, blocked by timeline.` with the numbers; a refused Decline reads `Decline penalty would spend reputation reserved for later costs, blocked by timeline.` Open contracts hold nothing back: Accept and Cancel are never refused for money, and a contract that fails pays its penalty when it fails (if that takes money a later committed cost needs, the rest is carried as a debt that later earnings pay).

**Buying earlier than the timeline.** After a rewind you may research a tech, buy a part or part upgrade, upgrade a building or repair one earlier than the timeline does, if free money (or science) pays for it now; money held for the later purchase cannot. The button stays clickable and its tooltip says so, for example `Upgraded to level 2 on Y2, D114, 14:05 on timeline. You can upgrade earlier: the later upgrade is then not charged.` After you buy, the later recorded purchase reads "Not counted" on the Timeline and is not charged again, and only the purchase that counts is named from then on. This holds even when the timeline gets it for free later (a tech gift, a free part, a repair that came with an upgrade): it is your choice to pay now and have it sooner, and the tooltip says so, for example `Researched on Y2, D114, 14:05 on timeline at no cost. You can research earlier, but you pay for it now.`

A click that reaches the action some other way (another mod, a different button) is refused with the same text. Where stock already refuses for its own reason (a full strategy slot, for example), its own greyed state and text are left alone.

### Milestones

Parsek captures career actions (tech research, part purchases, facility upgrades, contracts, crew changes) into milestones. These are independent of flight recordings - even if you never record a flight, your R&D and facility work is captured.

Milestones are created:
- When you commit a recording (bundles events since the last milestone)
- On game save (captures any events not yet bundled)

Archiving a recording does not affect its milestone or ghost playback - archived recordings still play as ghosts normally.

## Automatic Behaviors

Parsek handles several edge cases automatically. These are logged to `KSP.log` (search for `[Parsek]` or `[Parsek Scenario]`).

### Recording

Auto-recording is always on. The three auto-record toggles earlier versions of this guide
described are gone from Settings and cannot be turned off.

- **Auto-start on launch** - Recording begins automatically when a vessel leaves the pad or runway (transitions out of PRELAUNCH). A screen message confirms "Recording STARTED (auto)".
- **Auto-start on EVA from pad** - Going EVA from a vessel sitting on the pad/runway also auto-starts recording on the EVA kerbal.
- **Mid-recording EVA** - Going EVA during an active recording branches it: the EVA kerbal gets a linked child recording and the vessel keeps recording as the other branch. Both are committed with the mission.
- **Part events** - 28 event types are recorded with timestamps, including staging, decoupling, engine ignition/shutdown/throttle, parachute deploy/cut, solar panel/antenna/radiator extend/retract, light on/off/blink, landing gear deploy/retract, cargo bay open/close, fairing jettison, RCS fire, docking/undocking, and inventory part placement/removal. During ghost playback, decoupled parts (and their subtrees) disappear from the ghost at the correct time. Engines and RCS thrusters emit particle FX during burn phases. Parachute canopies deploy with the real mesh, engine shrouds are jettisoned, and deployable parts animate between stowed/deployed states. Docking/undocking events are used as chain segment boundaries, not direct ghost mesh transforms.
- **Paused game** - Recording cannot start while the game is paused.
- **Vessel change** - Changing the active vessel does not stop recording. Docking and undocking become branch points in the mission tree. When you switch away, the vessel you leave keeps recording in the background, and switching back to a vessel the mission already tracks resumes its recording. A map Switch To, Tracking Station Fly or Space Center marker Fly onto a vessel starts a new recording segment for it (continuing that vessel's mission when it has one); a vessel sitting on the pad, ground or water starts recording only when it launches, takes off or stages. If you switch away from such a segment without changing anything (no burn, staging, docking or orbit change), it is dropped automatically. A Switch To never asks about the flight you are leaving: a flight that changed something is merged at the switch (quickload with F9 to undo a mistake), and one that changed nothing, or never left the pad, is dropped.
- **Very short recordings** - Recordings with fewer than 2 sample points are silently dropped on revert (nothing to play back).

### Ghost Playback

- **Time warp protection** - Time warp is stopped once when UT is about to enter a recording's time range, but only if the recording has an unspawned vessel. Time warp during active ghost playback is allowed.
- **Rewind / Fast-Forward jumps** - Both R and FF stop any active time warp before jumping so the clock lands cleanly on the target UT.
- **Orbital attitude** - A ghost with a command part (a pod or probe core) coasting on its orbit lies lined up with its path, and the end that leads is the one the recorded ship led with: read from the ship's first recorded moment after the coast, else from how it went into time warp, else engines behind. Its roll comes from the recording too. Before a recorded burn the ghost turns, smoothly, to the attitude it burns in, so it never turns round with its engine running; any change of attitude eases over about 1.5 seconds instead of snapping. Stretches flown at normal speed keep their real recorded attitude. Debris and spent stages keep their recorded attitude. Small pieces (under 3 parts and 0.5 t) are recorded only when you drop them on purpose, by staging, a decoupler or an undock, so a heat shield you let go is seen falling; small fragments of a crash are not recorded. If the PersistentRotation mod is installed, spinning vessels are also reproduced - the ghost spins at the same rate the player saw during time warp.
- **SOI changes** - Recordings that cross SOI boundaries (e.g. Kerbin to Mun) play back correctly. Each trajectory point references its own celestial body.
- **Ghost distance tiers** - As a ghost moves away from the camera it drops to a reduced visual tier around 2.3 km, and its mesh unloads entirely beyond 50 km (still logically playing, just not drawn). Watching a ghost overrides the visual cutoff for it; while you watch far away, these distances are measured from the camera, so the ghosts around the watched one are drawn.
- **Map and Tracking Station icons** - Ghost vessels use the stock icon matching their vessel type (Ship, Plane, Probe, Station, etc.), one icon per ghost, sitting on the line Parsek draws for it, for the ghost's whole flight: on the pad, in the air, in orbit and through a crash, landing or splashdown. A flight split into several pieces is still one icon. Icons fade with the map zoom and follow the vessel-type filters like real vessels, and ghosts count in the filter buttons' numbers. Icon labels are hidden by default, appear on hover, and pin on RIGHT-click; a LEFT-click opens the icon's own menu (Focus, Set As Target, Watch) instead. Set As Target works on a ghost in the air or on the ground like on a real ship; the closest-approach marks are hidden while the ghost is not on an orbit. There is no setting that hides ghosts from the Tracking Station.
- **Map lines** - For a ghost the map and the Tracking Station draw one part of its flight at a time, the same parts its mission Profile shows (the climb to orbit, an orbit and the burn that changes it, a transfer to the next sphere of influence, a descent to the ground), cut further only where it changes planet or moon or where a burn changes its orbit. A path that goes somewhere is drawn from the ghost forward (the part it has passed is hidden), while an orbit the ghost stays in keeps its whole ellipse, as stock draws every ship. A burn that leaves an orbit shows with the transfer or descent it starts; a burn that arrives in an orbit shows with what came before it. Nothing of the next part is drawn ahead of time. Where a path meets an orbit, a short curve joins the two smoothly. An orbit flown without time warp still shows its full ellipse, worked out from the recorded path. Looped replays keep their own line rules. A ghost's orbit line never cuts through a planet.
- **What the Tracking Station shows** - Ghosts are present there like real vessels: a row in the vessel list named `Ghost: <name>`, a map icon, a stock orbit line, and they can be selected and targeted. A looped mission's copy is listed only while it flies (a copy waiting for its next launch leaves the list and the filter counts). Clicking a ghost's row or its icon opens a small popup whose one button warps to the moment its vessel spawns (Warp to Spawn). There are no recording or mission controls in the Tracking Station (no loop, watch, playback toggle or Fly; Fly, Recover and Delete stay greyed for a ghost). Use the Parsek window in Flight or at the Space Center for those.
- **Renaming a ghost** - Double-click a ghost's name in the stock Vessel Info panel, with the ghost selected in the Tracking Station or focused in the flight map view, and stock's own rename dialog opens on the ship's name and type. Accepting renames the ship the ghost replays everywhere (its rows, ghosts, map and Tracking Station entries, the vessel a later spawn makes and the real ship), the same as a rename from the Missions window, and it survives a revert. Picking another type there (probe, relay, lander, ...) changes the ship's type the same way, so its icons follow. EVA kerbals and flags cannot be renamed this way.

### Vessel Spawning

- **Collision check** - Before a vessel spawns, Parsek checks the space it takes up, lying the way it was recorded, against every vessel already there. If they would overlap, the spawn is blocked and retried, or placed at an earlier clear point along the recorded path. This can happen when multiple recordings end near the same location.
- **Launch pads and runways** - A flight that ends parked on a launch pad or at the start of a runway does not spawn a vessel at all: the flight is retired and its crew is freed, so the site stays free. This holds for every launch site the game offers, including sites added by Kerbal Konstructs on any world, and for a space center moved with KSC Switcher.
- **Duplicate prevention** - Each spawned vessel is tracked by its persistent ID. If the vessel already exists (e.g. after a scene change), it won't be spawned again.
- **Dead crew removal** - If a crew member died during the recording but the vessel survived, they are not aboard when the vessel appears.
- **Messages** - A vessel appearing at the end of its flight says so on screen ("Vessel '...' has appeared!"). Debris appears quietly: no message, no "Nearby craft" notice, and the merge messages count vessels without their debris.

### Resources

- **Balances follow stock** - With no committed cost ahead, funds and science stop at zero and reputation can go negative, as in stock. With a committed cost ahead, a loss stops at what that cost needs and the rest is a debt paid from later gains (see Reserved Resources).
- **Science after a rewind** - Science is counted per subject (an experiment in one situation), as in stock: the first reading in timeline order earns the most and later readings earn what is left. If you rewind and take a reading earlier than a committed flight did, the new reading earns the full value and the committed flight's share shrinks to the remainder. Your total science for that subject never goes down and is never paid twice.
- **Quicksave safety** - Resource application progress is saved, so quickloading doesn't double-apply deltas.
- **Resource deduction on revert** - When you revert, committed resource costs are deducted from game state so KSP's funds/science/reputation displays and purchase checks reflect what's actually available. After a rewind the revert also leaves out what committed flights earn later, until the clock reaches it.
- **Every recovery is booked** - A vessel recovery is written down at its exact payout, however small (cheap debris, a kerbal on EVA, a small probe), so a Re-Fly or a rewind never loses it. A strategy's share of a recovery (Patents Licensing, for example) is its own entry, never counted as the recovery itself. With the StageRecovery mod installed, a dropped stage the mod recovers counts as recovered, paid once with the mod's own payout: its ghost ends where the mod took it (high in the atmosphere, with no fall to the ground), its crew come home, and it is not offered as an Unfinished Flight.
- **Action blocking** - Stock actions the committed timeline performs later (tech, part purchases, contracts, strategies, hires, facility upgrades) are greyed out on the stock screens with a dated reason; see Action Blocking above.

### Game State Recording

- **Career events captured** - Tech research, part purchases, facility upgrades/downgrades, building destruction/repair, contract lifecycle, crew changes, and resource changes are recorded automatically in career mode.
- **Events the clock causes belong to no flight** - A contract whose deadline passes, a contract stock ends because its requirements no longer hold, and a strategy that reaches its time limit are career events of their own, together with any penalty they charge. Discarding or reverting the flight you were flying, or merging a Re-Fly, never removes them.
- **Strategies switch on when their date comes** - A strategy your committed timeline activates later becomes active at exactly that moment, with no second setup cost. A one-time strategy such as the Bail-Out Grant pays out only once, however often you rewind.
- **Strategy discounts follow what they discount** - With a strategy such as Aggressive Negotiations or Leadership Initiative active, a part purchase, a building repair or a contract penalty is booked at its discounted price, so a rewind and a second purchase never pay the discount twice.
- **World firsts are per body** - Orbit, suborbit, flight, landing and the other body milestones are counted for each body separately: orbiting Kerbin first still lets a later Mun orbit pay its own milestone. Each world first pays once per career, to the earliest flight on the timeline that reaches it.
- **Milestone creation** - Events are bundled into milestones at recording commit time and on game save.
- **Reverted flights stay out** - After a revert, career events captured during the reverted flight are hidden from milestones, the Timeline and the career ledger, because they belong to a recording that was never committed. Loading a save that brings that flight back makes them visible again.
- **Loading a save restores that save** - Loading a save, with F9 or the Load menu, puts Parsek back exactly as that save was: its committed flights and their recordings, the career ledger and events, the Re-Fly merges, the Unfinished Flights and Rewind Points (a slot you sealed after the save is open again), vessel names, recording groups and missions are the ones the save holds. A flight committed after the save is gone, as at the save, and a flight that was in progress when you saved resumes with its recording as of that moment, even if you discarded it afterwards. Space Center actions you took after the save (tech, upgrades, hires, contracts) are undone. Recordings that other saves still need stay on disk, so loading an older save never damages a newer one. Parsek no longer rewrites your quicksave when you merge or discard a flight, so F9 always returns to the moment you pressed F5.
- **Reverting and changing scene keep your Re-Fly history** - Reverting or changing scene never brings back a flight you replaced with a Re-Fly, a crew death or penalty the Re-Fly undid, or an Unfinished Flight you already closed. A flight you reverted keeps the Unfinished Flights it had. Discarding a Re-Fly never removes an earlier, merged Re-Fly of another vessel from the same separation.

### Scene Transitions

- **Leaving Flight** - If you leave Flight without reverting (Esc > Space Center, Tracking Station or Quit to Main Menu), the mission is committed to the timeline automatically, with the same result as Merge to Timeline: a vessel that survived still appears as a real vessel when its ghost finishes. A flight that never left the pad is discarded instead. Ending a Re-Fly asks with the Merge dialog.
- **Quit without saving** - When KSP can't save (in the atmosphere, under thrust, moving on the ground, on a ladder) the Esc menu offers to quit without saving, and the game goes back to the last save. The recording follows it: the flight since that save is dropped from the timeline as it is from the world, with no Merge dialog. This makes it a deliberate way to throw away a flight you don't want to keep. Ending a Re-Fly this way still asks with the Merge dialog.
- **Revert to Launch / VAB / SPH** - KSP's stock flight-results dialog (with its Revert buttons) shows first on a crash; Parsek no longer pre-empts it. Picking Revert takes the flight's recording off the timeline without deleting it: the recording and the career events captured during the flight stay on disk, so a quicksave you took during the flight can still be loaded. The reverted flight's career events are hidden from the current career's ledger because its recording was never committed. A flight you did commit during the reverted flight (for example one merged when you switched to another vessel) stays on the timeline, so a vessel it flies, docks with, boards or recovers later is held back after the revert as after a rewind (see Rewind / Fast-Forward); the vessel you launched and reverted stays yours. To keep the flight instead, pick **Space Center** (or any non-revert exit).
- **A recording that ends while you are away** - If a recording ends while you're in the Space Center or Tracking Station, reserved crew are automatically freed so they don't stay stuck as Assigned forever.

## The Cheat Menu (Alt+F12)

KSP's cheat menu and debug console work in a Parsek game, with a few rules so they cannot break your timeline:

- **A cheat belongs to the moment you used it.** Funds, science or reputation added or taken away by the cheat menu or the console are booked at that moment (the Timeline shows them as one pink `Cheat:` row). A rewind (Rewind to Launch, Warp back) or a Re-Fly to before that moment keeps them on your timeline: they happen again when the clock reaches that moment. A cheat that took money or science away stops at 0 then, and nothing is held back for it before. Loading a save made before you used the cheat (a quickload or the Load Game menu), or reverting the flight you used it in, undoes them; a save made after it keeps them, even one dated before that moment.
- **Contracts.** A contract completed from the debug menu is a cheat too: after a rewind to before it, the contract stays active until the clock reaches that moment and then completes. A contract your timeline already completes, fails or cancels later cannot be completed from the debug menu, and Regenerate contracts does nothing while an active contract has a result on your timeline (the same blocked message as Mission Control's Cancel says why).
- **Create kerbal** is a free hire at that moment. After a rewind or a Re-Fly to before it he comes back exactly as made when the clock reaches that moment. Loading a save made before you created him, or reverting the flight you created him in, removes him, unless a committed flight carried him.
- **Hack Gravity is not available.** Its toggle and slider do nothing and a message says so.
- **Teleports leave the timeline.** Set Orbit, Set Position and Rendezvous (and the console's `/rendezvous`) first ask "Teleport and leave the Parsek timeline?". Teleport saves your game as `Parsek - before teleport`, reloads it with Parsek switched off, then teleports you. From then on Parsek records and changes nothing (no flights, ghosts, funds, milestones or contracts), and every save you make there stays off the timeline; loading one says so. Load `Parsek - before teleport`, or any save from before the teleport, to return to your timeline exactly as it was; nothing from the test session comes along. A teleport is refused, with the reason, during a Re-Fly, a rewatch or far watch, an open Merge / Discard question, and wherever stock would refuse a quicksave.
- **Ghosts stay ghosts.** `/switch` never opens a ghost or a vessel a committed flight still uses, Rendezvous never parks you beside a ghost, and Kill all comets leaves alone a comet a committed flight grabs later.
- **Supply routes.** Ore turned into fuel while Infinite propellant or Infinite electricity is on is not counted as cargo a supply route can deliver.

Everything else in the menu works as in stock.

## Other Mods and Rewinds

Parsek rewinds and replays what stock KSP keeps: vessels, crew, funds, science, reputation, research, buildings, contracts and strategies. It cannot rewind another mod's own data (ResearchBodies finds below are an exception), so with some mods installed a rewind is not a clean trip back in time:

- **A mod's own saved data goes back to the rewind point.** Anything a mod stores in the save for itself (its own progress, timers, queues or records) comes back as it was at the rewind point, while your committed flights stay on the timeline. The mod does not see those flights happen again as they replay, so its data can disagree with your committed future. SCANsat is the exception, see the next point.
- **SCANsat maps come back on their dates.** After a rewind the maps show what they showed at the rewind point. Each part you scanned later returns when the clock reaches the date you scanned it, also if the satellite's flight is only replaying. You can scan it earlier with a new satellite. A scanner that finished its flight on the timeline goes on mapping once its real vessel is back.
- **What a mod already heard stays heard.** A mod that reacted to a launch, a crash or a contract when it happened is not told the event was taken back by a rewind or a Re-Fly.
- **Load your saves through KSP.** F9 and the Load menu restore a save exactly (see Loading a save restores that save). A mod that loads a save on its own, without going through KSP's usual load, can leave Parsek keeping its current timeline instead of the save's.
- **Mission and mod rewards are kept and counted once.** Money, science or reputation a Making History mission or another mod pays outside stock's contracts and milestones stays on your timeline after a rewind or a Re-Fly to before it, like a cheat. If the mod pays the same reward again after the rewind, you keep the larger of the two payments, never both. Loading a save made before it, or reverting the flight it came in, removes it.
- **Planets found with ResearchBodies come back at their date.** After a rewind a planet you had found is hidden again until the date you found it, and its research returns step by step the same way. You can find it earlier with another telescope or ship; the science it pays is counted once. A replay never finds a planet for you.
- **Opening a Kerbal Konstructs launch site can cost twice.** In a career, the price of opening a site stays on your timeline after a rewind to before you paid it, but the site is closed again there, so opening it again is paid again.
- **Contract packs that count vessels can count ghosts.** A replaying ghost looks like the vessel it replays, so a contract from a contract pack (Contract Configurator) that asks for a number of vessels somewhere, such as stations in orbit, may count a ghost as one of them. A ghost is only a replay: its flight's real vessel appears when that flight ends.

None of this happens with stock KSP alone. If a mod's state matters to your game, a regular save before a rewind lets you go back with F9.
