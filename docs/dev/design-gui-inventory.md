# Parsek GUI inventory - the shipped surface, and what the backend exposes through it

Measured 2026-09-11 against commit `4eb427e9e`. All `file:line` references are relative to
`Source/Parsek/` unless they start with `harness/`, `docs/` or `scripts/`.

SURFACE CHANGE 2027-01-01, how often a route runs (owner rulings, 3.6, todo ROUTE-EVERY-COLUMN-REMOVED). The `Every`
column is gone from the route tables in both modes; the Route column takes its width. The details say it in one line, now in
Basic too: `Runs every: - [6h] + (fastest: 2h)`, where the time can be typed, or on transfer windows `Runs every: - 2nd window +
(about 4y 84d)`. No multiple (`2x`) is shown any more. `Priority:` shows in Basic too. No new window or message.

SURFACE CHANGE 2027-01-01, a flight saved as several missions is one row (3.2, todo
REWATCH-STOPS-BEFORE-THE-LATER-MISSIONS). Fewer rows, no new control: the Missions tab lists such a flight once, on the
launch's row, with the vessels, docks, end and Log of the whole flight (missions design 7.7). Go to, the Kerbals
window and the Timeline lead to that row. While one of its missions has a loop or a selection of its own, each keeps its
row as before. The start event of a ship that was already flying is blank instead of `Launch`, and its Log begins with
`Start`. `Rewatch` on the launch's row plays the whole flight; on a later mission's own row it is greyed, and its hover,
like the Rewind hovers of the Recordings tab and the Timeline, says `A later part of mission "X": the launch is there`.

SURFACE CHANGE 2027-01-01, no more `Link round-trip...` (owner ruling, 3.6, todo ROUTE-LINK-REMOVED). The button
is gone from a route's details, and with it its window `Link round-trip partner` (window 7; the number stays unused), so the
window count is one lower. A route that an older save linked keeps `Unlink` on the last line in Advanced, with a hover that
says the two cannot be linked again, and its note `Round-trip linked to 'X'` in both modes. `LogisticsLinkPicker` left the Basic
close set, `link-picker` the Esc table, and the seam lost `op=picker`. The shared picker look went with its last user.

SURFACE CHANGE 2027-01-01, a flag that is part of a ship (owner, 2027-01-01 21:58 Romania: "block that action in parsek if you
can"; 3.14, todo G3-MAGNET-BOOTS-ON-HULLS): one screen message producer joins (3.14, **109** producers, was 108), no window,
dialog, overlay or control. The stock `Take Down` and `Pick Up` buttons of such a flag do nothing but post `Flag not taken
down: it is part of <ship>, and KSP would delete the whole ship with it` (`FlagPickUp.RefuseAsPartOfShip`), one per press.

SURFACE CHANGE 2027-01-01, spacing in a route's details (owner, 3.6): a gap of two spaces between each cargo tick box
and its text, and the line above `Runs every:` (then `Every:`) as far from it as that is from `Priority:`. No new control.

SURFACE CHANGE 2027-01-01, `Warp to next...` in a route's details (owner request, 3.6, todo ROUTE-WARP-TO-NEXT-RUN).
One new button in the details' Interact column, on line 2 under `Rename` / `Delete` (owner), in Basic and Advanced; `Log`, `Trim...`
and `Add docked modules` each move down a line. While its warp runs it reads `Stop warp`.
Greyed with its reason in the hover when there is no next run to warp
to or the player's own ship is in the way. One screen message when the warp starts, one when it stops early; no window or dialog.

SURFACE CHANGE 2027-01-01, the main window while a Supply Route candidate is offered (owner, 3.1). The
`Logistics` launcher is not drawn while the candidate banner is: both opened the same window. `Open Logistics`
takes its hover and its red tint; `Open Logistics` and `Dismiss` each bring the launcher back. The cyan tint of
the launcher, which pointed at the banner, is gone. No new control, text or window.

SURFACE CHANGE 2027-01-01, the orbit a waiting route expects its station on (owner, the Logistics window and 3.14, todo
ROUTE-HOLD-SAYS-THE-EXPECTED-ORBIT): wording only, no new control or window. The Status cell keeps its short reason. Its
hover reads `Held: station moved off its orbit (20.0 km off, the ship can follow it up to 6.5 km). Expected orbit: Ap 152.1 km,
Pe 148.9 km, inclination 0.1 deg. Now: Ap 172.1 km, Pe 150.9 km, inclination 0.1 deg.`, without the `Now` part where the strip has no room
for it. The route's details have two more yellow lines under the hold, `Expected orbit of <station>: ...` and `Its
orbit now: ...`. The paused screen message has the expected orbit inside its bracket. `LAN` and `argument of Pe` join
where they count, and `round <body>` after the Pe for a station that may be at another body. The orbit now is read at each
refresh of the row. The game prints the degree sign.

SURFACE CHANGE 2026-12-31, a ship that a later flight moves to another orbit (3.9, todo
WARP-TO-REAL-CARRIES-THE-PLAYER-TO-A-NEW-ORBIT): wording and state only. Its row reads `Leaves` (it read `Ready` for
some hours that day), and a grey line under a live `Leaves` row says that `Warp` goes to the departure and that the
player has to follow. `Leaving` starts 15 s before the departure. A player on the ground has the same row
beside a parked ship that goes away before it becomes real, so the words no longer say "orbit". No new control or window.

SURFACE CHANGE 2027-01-01, Real Spawn Control beside a ship that is hit later (3.9, todo WARP-TO-REAL-LEFTOVERS).
Wording only, no new control: a ship that another ship's flight still hits, or takes a kerbal out of, now
reads `Ready` with the date of that moment and a live `Warp`. `Later` stays for one whose date is not known.

SURFACE CHANGE 2026-12-31, Real Spawn Control beside any ghost (owner, 3.1, 3.9, todo
WARP-TO-REAL-MISSING-AT-A-CHAIN-STATION). The main window draws the `Real Spawn Control (N)` button only while a
ghost is within 200 m at up to 20 m/s, in Basic mode too, and never greyed; with no ghost near there
is no button. The window lists every such ghost, a ship that later flights still use included, and one
that never becomes real with the new word `Never`; a new word `Too far` covers 100 to 200 m, and `Later` a ship that comes back only
after another ship's flight reaches it. A line
above the table says what a Warp needs (100 m, 1 m/s; before 250 m and 2 m/s), and every row with a
greyed `Warp` has its reason in a grey line under it. `Settings > Advanced` no longer names the window. No new
window.

SURFACE CHANGE 2026-12-30, ships a Warp to Spawn will lose (3.12, the Tracking Station's `Ghost` popup, todo
DESIGN-REVIEW-2026-12-23): wording only. When the press will jump and lose another ship, the text
above the button gets one more line, `Lost on the way: Probe 3 (hits Mun)`: two ships by name, a crew
first, then `and 2 more`. The popup keeps its 180 px and wraps the line; stock sizes it to its
text at every UI Scale (lane H90 measures it at 2). With no loss the text is as before.

SURFACE CHANGE 2026-12-30, ships a Real Spawn Control jump will lose (3.9, todo
DESIGN-REVIEW-2026-12-23): wording only. When the jump of a live `Warp`, or of `Warp to Next Spawn`,
loses another ship, its hover is `Warps to <date>. Lost on the way: Probe 3 (hits Mun).` (for a craft
that leaves first `Warps to just before <date>. ...`; for `Warp to Next Spawn` `Warps to <craft>'s spawn,
in 56s. ...` or `Warps to just before <craft> leaves, in 2m 0s. ...`). Two ships by name, a crew first, then
`and 2 more`. One ship with a 20-character name fits the 102 characters of the strip at the window's
first-open width; more scroll in it. The strip and its text scale together, so UI Scale 1.5 and 2
change nothing. With no loss every hover is as before. No new control, window or question.

SURFACE CHANGE 2026-12-30, the Tracking Station's `Ghost` popup (owner, 3.12, todo
TS-LIST-CLICK-OPENS-GHOST-POPUP): a click on a ghost's row in the vessel list no longer opens it; the row
selects and focuses the ghost. A left click on the ghost's map icon or Parsek marker opens it as before,
and a row click while it is open closes it. No new control, text or window.

SURFACE CHANGE 2026-12-30, the route rows of the Logistics window (owner, 3.6): a click anywhere on a
route's or a candidate's row opens or closes its details, not only one on the name
(`UI/RowClickArea.cs`). The Interact cell, and in Advanced the Every cell with its controls, are left
out; a press that moves over 5 px drags the window as before. In the details the next run's line
leads, above `Delivers each run: ...`, which heads the cargo rows, and the block's buttons keep their
lines.
No new control, text or window.

SURFACE CHANGE 2026-12-30, no cargo under the rows of the Route Trim window (owner, 3.7c): wording
only. The summary line, create and trim form, no longer lists what the route picks up and delivers,
which the Cargo column shows: `Route: KSC -> Depot A. One run takes 50m 1s. Runs about every 2h 5m.`
The amber line of a mining start also names a delivery that start drops, which only the list told
before. No new control, window or column.

SURFACE CHANGE 2026-12-30, the windows of the Log's frame (Mission Log / Route History, Mission
Profile, Route Trim) first open with their whole width on the screen: on a screen too narrow for
their place beside the main window they open further left (`WideWindowLayout.CapFirstOpenX`). Seen on
the 1280 x 720 picture of RVR-30, where Cancel and the Cargo column of the Trim window were cut off.
A window the player moved is left alone.

SURFACE CHANGE 2026-12-30, the small leftovers of the design review (todo DESIGN-REVIEW-2026-12-23): no
new window, dialog, control or text. `Recording discarded - idle on pad` waits for the next settled
scene on the way out of a flight (S12-G5; `SettledSceneNotices`, 6 s), and shows with auto-merge on too,
where the next scene's load throws the flight away. A ship put back while the player is at the Space Center
gets its stock marker (`KscMarkerRefresh`). `"X" stays away until its missing
parts are installed: ...` also shows for a rescued kerbal's pod (S14-G1). A supply route whose own ship is
back takes it over without `"X" not found, now delivering to "X"` (X1-G1). The crew shown in the Missions
window and the Mission Profile is the kerbal who flew (S4-G5), and a rover's jump of up to 10 s with
nothing firing has no Flight row (S11-G2).

SURFACE CHANGE 2026-12-29, a flight closes for Re-Fly once its crew flies again (owner ruling, rewind
design 1.8 rule 10, todo DESIGN-REVIEW-2026-12-23 X2-G1 and S5-G5): wording only. In the VAB / SPH crew
dialog a kerbal whose next flight closes a Re-Fly reads `Pilot, closes a Re-Fly` on his trait line, and
his stock tooltip gains `Closes a Re-Fly` and `<name> was aboard <ship>, which can still be flown again
from its separation on <date>. Once a new flight with <name> is saved, that Re-Fly is closed.` The row
stays live, with no tint, in the available list and in a seat alike (stock-control annotation, text only,
owner ruling 2026-12-06). The Recordings tab's Re-Fly header hover ends `A flight that earned something
after that, or whose crew has flown again, stays as flown.` The refusal of such a flight reads `<name> has
flown again since - this flight is sealed`. No new window, dialog, message or control.

SURFACE CHANGE 2026-12-29, Unfinished Flights lists only crashed or falling ships (owner ruling, todo
DESIGN-REVIEW-2026-12-23, `docs/parsek-rewind-to-separation-design.md` 1.9). No new control. A ship left in orbit
or on an escape path is not in the folder; its own row keeps `Fly` + `Seal` with the hover of a safely ended ship,
may be archived and keeps `Rewind`. On the Timeline it is `Separation: X`, not `Unfinished Flight: X`, with the same
two buttons. The folder's hover begins `Crashed or falling flights`. The Re-Fly dialog can say
`it was on an escape path`.

SURFACE CHANGE 2026-12-29, a time jump stops at an alarm (owner ruling 2026-12-29, flight recorder
design 14.6.1): one screen message producer joins (3.14, **108**, was 107), `Stopped at the alarm "<title>" (<span>)` (`Stopped at an
alarm (<span>)` when it has no title), 5 s, in place of the jump's own message when it ended at an
alarm (`JumpAlarmStop.AnnounceStop`). In the three dialogs that ask before a jump
(`ParsekWarpToTimeConfirm` for a forward warp, `ParsekFastForwardConfirm`,
`ParsekMissionWarpToWindowConfirm`) the sentence `Time will advance by <span>.` becomes `Time will
advance by <span>, to the alarm "<title>" on the way.`, and the span is the one the jump will make. No new
window, dialog, overlay or control.

SURFACE CHANGE 2026-12-29, the text corrections of the design review (owner, 2026-12-29, one yes to the
whole table; todo DESIGN-REVIEW-2026-12-23, items 33 and 36): wording, no new window, dialog, overlay or
control; one screen message producer leaves (3.14, **108**, was 109). What reads differently:
- The rewind question says the date it is now, the date you go back to, that you arrive 15 seconds before it,
  how many flights replay after it, and that what you bought since then stays on the timeline and arrives on
  its date; the two Warp to time questions that go back end with that last sentence too, and none of them
  warns that "uncommitted progress will be lost". The Re-Fly question starts with today's date, and names a
  ship without a name `an unnamed ship`, never a slot number. The refusal reads
  `Leave the flight first, then rewind`, since 2027-01-01 only during a Re-Fly.
- The Seal question gives the ending in words and on its date (`Seal "Lander" (landed on Y1, D06, 14:05)?`),
  never a raw UT; it, the merge dialog and the hovers and messages around them say `flight`, never `slot`.
- A flight saved while you fly on reads `Flight saved to the timeline.`, with ` Revert will no longer remove
  it.` while stock's pause menu offers a revert. It was `Tree merged to timeline! N vessel(s) spawned.`
- The one-shot load notice also counts missions whose files could not be read (`1 recorded mission could not
  be read. ...`). The teleport question says when the game's difficulty options do not allow quickloading, and
  a Revert to Launch in that test mode posts the marked-save notice once.
- Missions tab: the include, Loop and loop-moved texts say what the box does for the loop, the Log and the
  Profile. Profile: a dock or undock row no longer claims who was absorbed or resumes, and an inferred orbit
  says `no delta-v` only when the hover shows none.
- Main window: the Settings, Logistics (its red state has its own hover) and Dismiss hovers; Settings: the
  Advanced hover; Recordings: the Re-Fly header hover; the flight status row of a ghosted ship gives a date.
- A greyed far watch names its cause (12.2 of design-far-watch.md). A held route names the closed tank and how
  far off its station or base is (3.6).
- Deleted with its code: the in-world ghost label, which was never drawn.

SURFACE CHANGE 2026-12-29, a flight that only took cargo is no supply route (owner ruling, design review
S8-G4, `docs/parsek-logistics-supply-routes-design.md` 5.3): wording only. The Logistics window's missions
that cannot become routes (3.6) gain the short reason `Last stop received no cargo` and its sentence `At its
last stop this flight only took cargo aboard. A route must end at a stop that receives cargo.` A flight that
delivers before that stands among the Candidates, its Create Route window (3.7c) opening with the legs up to
the last delivery ticked. A route that exists reads as before. No new window, control or message.

SURFACE CHANGE 2026-12-29, a kerbal who has flown can be dismissed (owner rulings, todo
DESIGN-REVIEW-2026-12-23 S4-G3 and S4-G6): wording only. The Kerbals window's Roster (3.4) gains the
status `Dismissed on <date>`, hover `Dismissed on <date>, blocked by timeline until then.` In the
Astronaut Complex the refusal `Flown in 'X' until <date>, blocked by timeline.` is gone: a kerbal who
is home has a live dismiss button. One who is aboard a ship reads `Aboard a ship, blocked by
timeline.` No new window, dialog, message or control.

SURFACE CHANGE 2026-12-29, the period of a looped mission (owner, todo DESIGN-REVIEW-2026-12-23,
`docs/parsek-missions-design.md` 9): no new control, no new width. The period slot of the loop row shows
the time between two launches, off the same launches as the countdown. A locked one reads `~10d` where it
read one turn of the planet (`~6h`). The value field reads the flown time with its unit where that is not
the player's own number (`10m`; the field's side padding is 1 px and 0 for it), in amber only when he set
another one, and `-` on `auto` with the loop off. The hover on the unit button: `Auto: one ship flies after
the other, a launch about every 10m 12s.`, `No period set: ...` for the 10 seconds a mission starts with,
`A launch every 44s, not the shorter period you set: at most 20 ships of a loop fly at once.` and `A launch
about every 2d 3h, not the period you set: each waits until the flight lines up again.` (they replace `Auto
period - inherited from Settings > Looping.` and `Period raised to fit the overlap cap - ...`). `Auto-launch
every` in Settings hovers `Loop period of single recordings set to auto. Shorter = overlap.` (it said
`missions`).

SURFACE CHANGE 2026-12-29, an unknown span in the Mission Profile (owner, todo DESIGN-REVIEW-2026-12-23,
`docs/dev/design-mission-profile.md` 2.4): wording only. The hover of an `In space` row gives its reason
once: `In space: 8m 20s, orbit unknown.`, without the sentence `No rule named this span: orbit unknown.`

SURFACE CHANGE 2026-12-29, no message when a loop docks (owner, todo DESIGN-REVIEW-2026-12-23 S10-G3,
`docs/dev/design-dock-event-graph.md` 7.3): one screen message producer leaves (3.14, **107** producers,
was 108). A looped mission's ship that docks with a ship of another mission no longer posts
`<ship>: joined by <partner> - see mission '<mission>'` or `<ship>: docked to <partner> - continues in
mission '<mission>'` at every run. The log line stays.

SURFACE CHANGE 2026-12-29, switching ships during a Re-Fly (owner, todo DESIGN-REVIEW-2026-12-23
S5-G7, `docs/parsek-rewind-to-separation-design.md` 6.11): no new control. A ship the live Re-Fly
refuses to switch to gets the stock map menu's Switch To greyed through stock's own enabled state,
with "Not available during a Re-Fly" on the entry's stock tooltip (D1), and so do the Tracking
Station's Fly and the Space Center marker's Fly. The clicks were refused already.

SURFACE CHANGE 2026-12-28, a kerbal's own eyes in a watch (owner request, todo KERBAL-EYES-OUTSIDE,
`docs/dev/design-far-watch.md` 7.11): wording only. The mode label and V message of the cabin view also
name a kerbal on EVA or in an outside seat, `[EVA, Jebediah Kerman]` and `Camera: EVA, Jebediah Kerman`.
V stops at every kerbal in a cabin, no longer once per cabin, and the label goes with him when he moves
(7.12): `[IVA, Bob Kerman]` becomes `[EVA, Bob Kerman]` as he climbs out. No message at such a move.
No new window, dialog, overlay or control.

SURFACE CHANGE 2026-12-27, the cargo of a supply route (owner rulings, `supply-routes-index.md` 5.4,
todo SUPPLY-ROUTE-PARTS-FILL-THE-STATION; seen in the pictures of GUI-20 to GUI-22, which cut a long
part name off, so the name column went from 250 to 330 wide). In a route's details (3.6),
Basic and Advanced, one row per delivered item under the `Delivers each run:` line: a tick with the
item and its recorded amount, and for a stored part `Slots: - 1 +` (first `Spaces:`; the owner asked the same day for "Slots", for a
hover that says they are inventory slots, and for the number centred between `-` and `+`; the Every
and Priority numbers are centred too). An item left out also leaves
the `Delivers` line and cell. Four hold texts join: a part at its number of slots and all cargo left
out, full and compact. No window, dialog, message or column.

SURFACE CHANGE 2026-12-27, a supply flight is offered without Seal (owner ruling, todo ROUTE-NOT-OFFERED-OPEN-REFLY): in the
Logistics window's list of flights that cannot be a route, `Not finished yet` (`N flights can still be re-flown`) is gone; a flight
whose Re-Fly is running reads `Still being flown`, hover `This flight is still being flown. Merge or discard it first.` The Fly
buttons of the part after the route's last undock stay live. No control is new.

SURFACE CHANGE 2026-12-27, a fly-by's ending (owner report, todo FLYBY-ENDS-SUBORBITAL): wording
only, no new control. A flight whose last orbit ahead leaves its body reads `Escaping` where it read
`Suborbital`: the Missions rows and summary line, the Log (`End: Escaping`), the Profile (`End:
Escaping Sun`, `ends Escaping Sun`), the Recordings Status cell, its hover and its folder
(`Escaping`, `Escaping Sun`), the Timeline (`Spawn: X (Escaping Sun)`, `Ends escaping Sun.`). A
fly-by phase of the Profile reads `closest 10 km`, not `reached <height>` (owner decision 2026-12-27, replacing 2026-11-22); the Missions summary line's
bodies go on to the one the last orbit is around.

SURFACE CHANGE 2026-12-27, Fly and Seal on a ship that let another one undock (todo
MISSIONS-ROW-OF-A-MAIN-SHIP-HAS-NO-FLY). No new control: the Missions row of such a ship shows the
two buttons its own row in the Recordings tab already had.

SURFACE CHANGE 2026-12-27, a failed Re-Fly puts the game back (todo REFLY-FAILED-KEEPS-THE-OLD-WORLD):
one screen message producer joins (3.14, **109** producers, was 108), no window, dialog, overlay or
control. `Rewind failed: the game is back as it was before the Re-Fly` (`RewindInvoker.ReturnToGameBeforeReFly`), shown at the
Space Center through `SettledSceneNotices`, once per Re-Fly that failed after its load, and since 2026-12-31 after a failed Restart too (same text). The message of the next
note is left for a game that could not be put back.

SURFACE CHANGE 2026-12-27, a failed Re-Fly with no ship (todo REFLY-FAILED-LEAVES-A-SHIPLESS-FLIGHT):
one screen message producer joins (3.14, **108** producers, was 107), no window, dialog, overlay or
control. `Rewind failed: the ship did not load, so the flight was closed` (`RewindInvoker.LeaveFlightWithoutShip`), shown at
the Space Center through `SettledSceneNotices`, once per Re-Fly whose flight had no ship.

SURFACE CHANGE 2026-12-26, Fly instead of Stash (owner ruling, todo STASH-BUTTON-BECOMES-FLY,
`docs/parsek-rewind-to-separation-design.md` 6.25.3). The `Stash` button, its hover and its refusal
message (3.14, **118** producers with multiplayer's) are gone. The row of a ship that ended safely shows `Fly` + `Seal`, in both tabs, on one row
per ship. Its `Fly` hover: `Fly this ship again from the separation moment. A merge replaces how it
ended here.` The Re-Fly dialog opens with what a merge replaces. The `STASH` folder is
now called `Unfinished Flights` (the label alone: it is not saved), and the Discard line of the
Re-Fly exit dialog ends `You can fly it again later.` The Timeline is unchanged.

SURFACE CHANGE 2026-12-26, Stash and Seal on a ship that ended safely (todo
SEAL-ON-A-LANDED-SHIP-DOES-NOTHING). No new control. `Seal` on a row that offers `Stash` + `Seal`
now takes both buttons off that row for good. After `Stash`, a launch recorded in several pieces
shows `Fly` + `Seal` on its row, as every other row did, and the mission's own line keeps
`Rewind`.

SURFACE CHANGE 2027-01-01, a filter button for each rival (owner request 2027-01-01, multiplayer R7-18, todo MP-RIVAL-FILTERS): in map view and
in the Tracking Station of a running multiplayer game, stock's filter bar has one more button per rival behind the CommNet button, a square in the
rival's color with the name as its hover and, since the owner's word of the same evening, no number of ships. Section 8 has the ruling.

SURFACE CHANGE 2026-12-26, the cheats are off in a multiplayer game (owner rulings 2026-12-26, multiplayer R7-03,
todo MP-CHEATS-OFF): two screen message producers join (3.14, **119** producers, was 117), in a multiplayer save only: a
refused control of the Alt+F12 menu, and a cheat that was on at a load. The page `New Multiplayer Game (3/3)` has one more
switch, `Allow teleport test mode`, on at first, with a line on what it means, and is 617 high (was 545); the second Join page
says `Teleport test mode is allowed.` or `Teleport test mode is off.` The teleport refusal has two more texts. No window or dialog joins.

SURFACE CHANGE 2026-12-24, Camera Tools Continued in a watch (owner decision, todo
CAMERA-TOOLS-IN-WATCH, `docs/dev/design-far-watch.md` 7.10): no new text. V while the mod films posts
the existing `Camera: Free` / `Camera: Horizon Locked` of the view it gives back. The mod's own window
is untouched.

SURFACE CHANGE 2026-12-26, how to connect (owner ruling 2026-12-26, multiplayer R7-01 and R7-02, todo
MP-CREATE-JOIN-PAGES): wording only. `New Multiplayer Game (1/3)` and `Join a Multiplayer Game (1/2)` begin with two texts:
every player needs the same folder and how to share it, and, with the first landing on the Mun as the example, that the earliest game date wins. A pasted
shared folder path is corrected in its field on Create, Join and the `Shared Folder` page of Settings.

SURFACE CHANGE 2026-12-30, the parts that score (owner ruling of that day, todo MP-ALL-PARTS-SCORE): the three ticks under `Parts that
score:` on `New Multiplayer Game (2/3)` are gone (38 lower); its text says that all parts do. The rules on Join read `Parts that score: all of
them.` A game made before keeps its line of sets and its two notes. No window or dialog joins.

SURFACE CHANGE 2026-12-30, quick buttons for an end date (owner ruling of that day, todo MP-END-DATE-BUTTONS): under `Ends on (your
time):` on `New Multiplayer Game (1/3)` stand `Never`, `1 week`, `1 month` and `3 months`, which fill in the field (34 higher), and the
same without `Never` on the page of a new stage. No window or dialog joins.

SURFACE CHANGE 2026-12-29, the same page (owner rulings of that day): `Parts that score:` with its three ticks moved here from `(3/3)`, to the top; the rows of mods are plain text without checkboxes, `Next` is
never held there, `Only players with exactly these mods can play` stands first and is picked at first, and the texts say that everyone needs
the same planets. A game with other planets is refused on Create, on Join and at the load. The Join pages no longer say to type
where the folder is, nor which space center the player will get.

SURFACE CHANGE 2026-12-29, no teleports in a multiplayer game (owner ruling of that day, todo MP-CHEATS-OFF): the switch
`Allow teleport test mode` and its line are gone from `New Multiplayer Game (3/3)` (72 lower), and the Join page no longer names it. A
teleport is refused with `Teleporting is off in multiplayer games. Try it in a single-player sandbox game.` The funds and
science cheats work and post one message (3.14, one producer more). Texts say `synced`, no longer `shared`, wherever the program
that syncs the folder is meant. No window or dialog joins.

SURFACE CHANGE 2026-12-29, Join and Settings (owner rulings of that day): `Lost your save? Start over as:` and its confirmation dialog
are gone from Join, so the dialog population is one lower. The Multiplayer section of Settings is laid out anew (3.8): the player with
the picture, the color and `Change player` on one line, the folder with `Change folder`, and one line of status, `Synced just now.` when all is
well. `Check` is gone, `Sync now` is there only when sharing has stopped and waits for it, and the suit's name and `Not checked yet.` are no
longer shown. The Space Race window (3.7d) looks like every other Parsek window, and its launcher stands above Timeline (3.1). No hover
strip of any window reads rich text now, so a typed name shows as typed. No new window or dialog.

SURFACE CHANGE 2026-12-24, the gameplay mods of a multiplayer game (owner rulings 2026-12-24, multiplayer R1-28,
todo MP-GAMEPLAY-MODS): the race setup dialog has one more page, `New Multiplayer Game (2/3)`, between the two of
Create, which are `(1/3)` and `(3/3)` now: a scrolling list of checkboxes, one per gameplay mod (`<title> <version> (<n>
parts)`), all ticked at first. `Next` stays and names the unticked ones when others
are ticked, and in a game only for players with exactly these mods. Without a gameplay mod one line stands
in the list's place. The second Join page names the game's mods and the ones that are here in another version, and the
part sets' line on `(3/3)` says that the parts of the game's mods count too. Two refusals join the pages and the message of a
refused load (3.14): mods that are missing, mods that are not in this game. No other window, dialog or message.

SURFACE CHANGE 2026-12-24, the cabin view in a watch (owner request, todo IVA-VIEW-IN-WATCH,
`docs/dev/design-far-watch.md` 7.9): wording only. The same mode label and V message as for the
hull cameras below also name a crewed cabin's view, `[IVA, Jebediah Kerman]` and
`Camera: IVA, Jebediah Kerman (2 of 2)`, with or without a mod. No new window, dialog, overlay or
control; the cabin's own instruments are stock's 3D props.

SURFACE CHANGE 2026-12-24, Trajectories in a watch (owner request, todo TRAJECTORIES-OFF-IN-WATCH,
`docs/dev/mod-compatibility-notes.md` "Trajectories"): only with that mod. While a watch or a rewatch
runs, the mod's own toolbar button takes no click (same icon) and its lines, window and navball marks
are hidden. Nothing drawn by Parsek, no text.

SURFACE CHANGE 2026-12-24, hull cameras in a watch (owner request, todo HULLCAM-CAMERAS-IN-WATCH,
`docs/dev/design-far-watch.md` 7.8): wording only, and only with the HullcamVDS Continued mod. The Watching
box's mode label reads the name of the ship's camera on screen (`[NavCam]`) in place of `[Free]` /
`[Horizon]`, and a V press that picks one posts `Camera: NavCam (2 of 4)` where the two modes post
theirs. No new window, dialog, overlay or control.

SURFACE CHANGE 2026-12-24, a paused route's Every cell (todo ROUTE-PAUSED-ROW-SHOWS-RUN-LENGTH): on
launch windows it reads as an active one does: `window` / `2nd window` in Basic, the greyed interval
field with the window's name in Advanced, and the same hovers. No new control or text.

SURFACE CHANGE 2026-12-24, the time between two runs (owner, design rule 4 of
`docs/dev/route-and-loop-rules.md`, todo ROUTE-TIME-BETWEEN-RUNS): wording only, in texts that were
there. The summary line of the Route Trim window (3.7c), create and trim form, ends with
`Runs about every 2y 57d.`, or `Runs about every 1d 20h, at times only after 9d 23h.` when the longest
gap is over 1.5 times the usual one, or `No launch that meets its station was found yet.` The Every
hover of a running route on launch windows (both modes) says the same after the window's name. No new
control, window or column.
SURFACE CHANGE 2027-01-02, Statistics and Records (owner rulings 2027-01-02, multiplayer R9-05, todo MP-STATISTICS-AND-RECORDS): the Space
Race window (3.7d) has two more tabs, `Statistics` (how many times each player did what) and `Records` (the best single one and who holds it), whose
headings a click opens. On all five tabs: dark gray columns with light gray between, one sentence under the tabs, the first's whole cell in the
player's color, `you` and `not scoring` beside a name. Milestones has the milestones without points and `12 more worlds`, and its heads are the names
alone. The buttons after the end are `Final score` and `Current score` in place of `Final board` and `Now`, on Ranking only, which also has each space
center with its height. No other window, dialog or message; one message reads `A late share changed the final score`.

SURFACE CHANGE 2026-12-27, words in place of the one-letter marks (owner ruling 2026-12-26, multiplayer R7-09): in all three tabs of the
Space Race window (3.7d) a date reads `0 points` or `after the end` where it needs it, and a player `other settings` or `files changed` where `not scoring`
stood already. The letters and signs `?` `!` `o` `p` `m` `s` `#` `>` `<` `~` `*`, the `!` before a name and the `+2` behind a date are gone; hovers say
`and 5 more` for `+5`. Several hovers are said in plainer words. No control, window, dialog or message joins.
SURFACE CHANGE 2026-12-29, the stages of a game (owner rulings 2026-12-28, multiplayer R7-16, todo MP-STAGES): the setup dialog has
three more pages, `Space Race`, `Another Stage` and `Stop Here` (section 8), of which the first opens by itself at the end of a stage. The Space Race
window (3.7d) has a third button in the winner's line, `What next...` (greyed in a flight: `You can choose this at the Space Center.`), and at the top
of the Ranking tab the leader of the whole game and one line for each finished stage, whose click shows the board at that end. In a later stage the
columns go by the points gained in it. New messages at the race's one site: `Ana wants to play another stage, until 28 Feb 2027, 20:00. To join in:
What next... in the Space Race window`, `The next stage has started and ends on 28 Feb 2027, 20:00`, `Ana won stage 1`, `Everybody has synced: Ana wins`
and `A late share changed stage 1: Carol wins it now`; the result itself moved from there to the dialog, except in a flight. The winner's line and the
dialog read `So far Ana leads` until everybody has synced or the next stage starts.

SURFACE CHANGE 2026-12-27, three tabs (owner rulings 2026-12-26, multiplayer R7-06 to R7-08): the Space Race window (3.7d) has
the tabs `Ranking` (it opens on it), `Timeline` and `Milestones` (the table of before). `By milestone` / `By date` and the list by date are gone.
New controls: the three tabs, the `Launches` switch, a world or a hundred days that folds, and a click on a date still ahead, which
opens the existing Warp to Time confirm. First opens 1100 x 640, floor 640 x 300. Points stand whole, with decimals only where a place is
shared. No other window, dialog or message.
SURFACE CHANGE 2026-12-26, the points follow stock (owner ruling, multiplayer R7-04): the Space Race window (3.7d) has four
more rows near Kerbin (spacewalk, rendezvous, docking in orbit, return from orbit) and other points, and marks a docking that was
not in orbit with `o`. No new control, window or message.
SURFACE CHANGE 2026-12-23, what does not score (owner rulings 2026-11-15, multiplayer R6-12, todo
MP-NOT-SCORING-IN-WINDOW): the Space Race window (3.7d) marks a date with `p` (parts that do not count) and `m` (after
something done to the whole save), says `not scoring` under a player whose KSP is not the game's, and counts the
installed parts that do not count. No window, dialog, overlay or message.

SURFACE CHANGE 2026-12-23, looped replays (owner, todo LOOP-REPLAY-OFFERS-WARP-TO-SPAWN): the
Tracking Station ghost popup's `Warp to Spawn` is greyed on a looped mission's, supply route's or
looped recording's replay, and its line reads `Recording: looped replay`; Real Spawn Control does not
list one (since 2026-12-31 it does, as `Never` with the reason). No window, dialog, overlay, message or control joins.

SURFACE CHANGE 2026-12-23, level rows on the multiplayer setup pages (owner, todo MP-CREATE-JOIN-PAGES): the
label of a row is as tall as its control, with its text level with the box or the first choice, on Start New,
Create, Join and the two pages Settings opens. No text, window or control joins.

SURFACE CHANGE 2026-12-23, notes on the Continue page (multiplayer R1-26, todo MP-START-NEW-WINDOW): no
producer, window, dialog or control joins, and nothing changes in single player. A row says
`Shared folder not found. Syncing pauses until it is back.` or `Same game and player as <save>. Play only
one.` in place of the player and game type, and the page opens with the last played save without a note
picked, or none. Every player text about a multiplayer game itself says `game`, no longer `race`:
the messages of 3.14 below, the tooltips on stock's progression and launch site controls, the label in
stock's suit window and the length of a day in the Space Race window's hover.

SURFACE CHANGE 2026-12-23, how sharing stands (multiplayer R4-09, R6-04 and R6-06, todo MP-SETTINGS-SECTION and
MP-RACE-NOTES): the Multiplayer section of Settings (3.8) gains a line and the button `Sync now`; the hover of a
player's name in the Space Race window (3.7d) says what is wrong with their shared files, and dates get the mark `<`.
All of it in a running multiplayer game only. No window, dialog, overlay or message.

SURFACE CHANGE 2026-12-23, a rival's flag can be read (owner ruling 2026-11-15, multiplayer plan R3W-24 and
R3W-25, todo MP-RIVAL-FLAGS): in a running multiplayer game, a click within 50 m on a rival's flag opens STOCK's own
plaque dialog (`KSP.UI.Screens.Flight.Dialogs.FlagPlaqueDialog`) with the rival's site name, plaque text and
the lines `Planted by <kerbal>`, `Player: <player>` and `Day 31, 2:14:05`, the date it was planted (owner 2026-12-23). The flag is an object in the world, not an overlay. No Parsek window, dialog,
message or control.

SURFACE CHANGE 2026-12-24, a save that may not be loaded (owner ruling 2026-12-24, multiplayer R1-29, todo
MP-LOAD-RULE): one screen message producer joins (3.14, **119** producers, was 118), in a multiplayer save
only: F9 and stock's Load windows refuse a save that is not of the current unmerged flight. No window, dialog,
overlay or control.

SURFACE CHANGE 2026-12-26, a player's first date (owner ruling 2026-12-26, multiplayer R7-10, todo MP-RACE-MESSAGES): the race's one
message site (3.14) also says what another player reached for the first time, and a message about what one player did is in that
player's color. No new producer, window, dialog, overlay or control.

SURFACE CHANGE 2026-12-23, a first changed hands (owner ruling 2026-11-15, multiplayer plan R4-07, todo
MP-RACE-MESSAGES): one screen message producer joins (3.14, **118** producers, was 117), in a running
multiplayer game only. No window, dialog, overlay or control.

SURFACE CHANGE 2026-12-23, a rival's ghost on the map (multiplayer R3W-19, todo MP-RIVALS-IN-FLIGHT): two
screen messages join (3.14, **117** producers, was 115): `<rival> - <vessel> is a rival's ghost and cannot be
flown.` on a switch to one in flight, and the same with `renamed` when stock's rename dialog is accepted on
one; the Tracking Station's Fly, Delete and Recover refusals use this text for a rival's ghost in place of
theirs. The map ghost menu has no Watch entry on it. Nothing changes in single player.

SURFACE CHANGE 2026-12-23, the end of a race (owner rulings 2026-11-15, multiplayer R6-02, R6-03, R6-07
and R6-08, todo MP-NO-RETAKES and MP-RACE-END): the Space Race window (3.7d) gains the time left beside the
game's name, after the end a line with the winner and the buttons `Final board` and `Now`, and three marks.
The race's one message site says the result once, and no more changes of hands after it.

STRUCTURAL CHANGE 2026-12-23, the Space Race window (owner rulings 2026-11-14 and 2026-12-22,
multiplayer plan R4-09 and R4-10, todo MP-SPACE-RACE-WINDOW): one new window (3.7d) with a launcher in
the main window (3.1), both only in a running multiplayer game, in both modes and both scenes. So
the window population is **15** (was 14; 3.0). It was the first window that wore the look of stock's
own dialogs (until 2026-12-29). A single-player save shows none of it.

SURFACE CHANGE 2026-12-23, race suits are locked (multiplayer R5-14, todo MP-SUIT-CHOICE-BLOCKED): no
producer, window, dialog or control joins, and nothing changes in single player. In a race save stock's
suit window greys its suit, color and arrow buttons and adds `Your suit in this game`
under stock's own suit name; the helmet, neck ring and suit light stay live.

SURFACE CHANGE 2026-12-23, Settings scrolls on a screen it does not fit (todo MP-SETTINGS-HEIGHT): with
the Multiplayer section the window needs 807 px in Advanced, more than a 1280x720 screen has. When it is
taller than the screen, at any UI scale and in single player too, its sections stand in a scroll view
(3.8); when it fits, it is drawn as before, with no scroll bar. The section's line for a missing folder
now also says that the name and color cannot be changed, and a message on a setup page goes when its
text fields are typed in. No new window, dialog or screen message.

SURFACE CHANGE 2026-12-23, a player's name has at most 8 characters (owner ruling 2026-12-23, todo
MP-PLAYER-NAME-LENGTH): the name field of Create, Join and Settings takes no more. An empty one shows
`8 characters at most`, the Settings page says it under the suits, and a longer name of before is cut
everywhere it shows. The game's name keeps 64. No new surface.

SURFACE CHANGE 2026-12-23, the Multiplayer section in Settings (owner rulings 2026-11-14 and 2026-12-22,
multiplayer plan R1-18, todo MP-SETTINGS-SECTION): in a running multiplayer game the Settings window
draws a sixth section (3.8), in both modes; its two `Change` buttons open two more pages of the race
setup dialog, and moving the game to an empty folder asks in a stock confirmation dialog. So the
dialog population is **26** (was 25; 3.12), from 23 production spawn sites for 25 production dialogs. A
single-player save shows none of it.

STRUCTURAL CHANGE 2026-12-22, the Start New window and the race setup dialog (owner rulings
2026-11-14 and 2026-12-22, multiplayer plan R1-14, todo MP-START-NEW-WINDOW): Start New in the main
menu opens a stock popup that asks Singleplayer or Multiplayer, in front of stock's own new game
window; Multiplayer opens the race setup dialog, one stock popup per page (Multiplayer, New Multiplayer
Game and Join a Multiplayer Game in two pages each with the four suits as pictures (R1-15, R1-17),
Continue a Multiplayer Game), and starting over in a seat asks in a dialog of its own. So the dialog
population is **25** (was 22; 3.12), from 22 production spawn sites for 24 production dialogs. They
are the owner's explicit exceptions to the no-new-UI-surfaces rule (section 8), not a precedent.

SURFACE CHANGE 2026-12-23, the countdown of a loop with no launch window (todo
DESIGN-REVIEW-2026-12-23, S9-G6): the mission row's `Next launch T-` countdown now also shows for a
free loop and for one that does not line up (with the existing `(!)`); before, the row said nothing
although `Warp to...` knew the time. No new control or text.

SURFACE CHANGE 2026-12-23, a saved ship whose parts are not installed (todo
DESIGN-REVIEW-2026-12-23, S14-G1): one screen message producer joins (3.14, **110** producers), no
window, dialog or control. `"X" stays away until its missing parts are installed: ...` shows once per
ship and game start (`VesselSpawner.TryHoldEndSpawnForMissingParts`, through
`SettledSceneNotices`), in place of stock's loading error window.

SURFACE CHANGE 2026-12-23, messages raised while a scene loads (todo DESIGN-REVIEW-2026-12-23,
S12-G5): one screen message producer leaves (3.14, **109** producers, was 110), the revert's
`Recording unstashed (revert)`; one joins with S14-G1 below, so the count is 110 again; no window, dialog, overlay or control. Stock drops a screen message
from the load request until the scene has loaded, so the end of a flight said nothing. Four existing
producers now wait and post once the next scene has been current for 3 s, for 6 s
(`LogIO/SettledSceneNotices.cs`, on the startup notices' poster): the supply route offer
(`RouteRunPrompt`), the Re-Fly losses line, `Re-Fly slot sealed` with its failure line, and the
ledger guard's line. With no load running or following they show at once, as before. The merge lines
(`Merged to timeline ...`) stay unseen after an ordinary scene exit on purpose: the owner wants no
message there.

SURFACE CHANGE 2026-12-22, a Discard Re-Fly while its save is in use (owner ruling 2026-12-22, todo
REWIND-FAILURE-LEFTOVERS): no new producer, window or control. `Cannot discard the Re-Fly: a save file
is in use by another program. Try again in a moment.` goes through the existing
`RevertInterceptor.PostScreenMessage`, one per click that found the rewind point's save held to the end
of the short wait; the Re-Fly goes on.

SURFACE CHANGE 2026-12-23, a route that lost an end (todo DESIGN-REVIEW-2026-12-23 S7-G3): wording
and colour only (3.6). A running route whose origin or destination is gone reads `Broken: origin
lost` / `Broken: destination lost` in red in its Status cell (was `Held: destination vessel lost` in
yellow), and the main window's Logistics button tints red for it, as for a stopped route. The hover
and the detail line say what happens next (`... could not be found - each run looks again within
100 m of its place; delete this route if it is gone for good`, in orbit `... - create the route again
from a new flight`) and name Re-scan only for a stopped route, the one whose detail block draws the
button; a stopped route with no stop on the ground is told to create the route again. No new window,
dialog, overlay, message or control.

SURFACE CHANGE 2026-12-23, a route end held back for a saved flight (todo
DESIGN-REVIEW-2026-12-23 X1-G1 and GAP4-1): wording only, in the route row's existing Status cell,
hover and detail line (3.6) and the Route History held row (3.7). After a rewind or a Re-Fly start
a route whose origin or destination a saved flight still uses reads `Held: destination back on
<date>` (`origin back on <date>`; `destination used by a later flight` when the return is already
due), and the hover and detail read `destination is used by a later flight until <date> -
deliveries resume when it is back`, in place of `destination vessel lost` with its `delete this
route` advice and of the older `destination is a ghost`. The row says it at once, before the next
run comes due, and the station-off-its-orbit reason now shows at once too. No new window, dialog,
overlay, message or control.

SURFACE CHANGE 2026-12-22, both saves are kept (todo REWATCH-PUT-BACK-KEEP-BOTH,
`docs/dev/design-mission-rewatch.md` 6.4): no producer, window, dialog or control joins; the main
menu's rewatch messages (3.14) name a save where they named a folder. `'<save>' was played on after an
interrupted rewatch and stays as it is. Your save from before the rewatch is now '<new>'.`;
`'<save>' could not be put back as it was before the rewatch. It loads as it is now. Your save from
before is now '<new>'.`; `The save folder '<save>' is gone. Your save from before its rewatch is now
'<new>'.`; `'<save>' was put back as it was before the rewatch, but for <file>. A full copy is now the
save '<new>'.`; `Your old '<save>' from before its rewatch is now '<new>'.` (a new game over the name,
shown in its first scene); `'<save>' is being rewatched in another running KSP. Leave the rewatch
there first, or end that KSP in Task Manager if it hangs.` (a refused Load). `<new>` is `<save> (before rewatch <date time>)`, which KSP's own Load
list shows. The texts with a folder below stay for a copy that cannot be a save.
A copy with files gone adds `, but for <file> and <n> more files` after its name. The put-back of a
marker of 1.0.5 or older shows, instead of `Your save was put back ...`, `'<save>' was put back as it was
before the rewatch. What it held until now is kept as the save '<save> (after rewatch <date time>)', in
case you had played on.`

SURFACE CHANGE 2027-01-01, leaving a flight for another time (owner ruling 2027-01-01, todo
LIVE-FLIGHT-AT-A-REWIND): no window, dialog, overlay or control. Three existing questions
(`ParsekRewindInvoke`, `ParsekRewindConfirm`, `ParsekWarpToTimeConfirm`) end in flight with `The flight
you are flying now is saved first, as flown so far. If it never left the pad, it is not kept.`, or, on a
course into the ground, `... It is on course to crash on <body>, so its saved flight ends there.`
One screen message per refused click, in place of the question or after it: stock's own `Cannot
re-fly / rewind / warp while flying in atmosphere.` and its four sisters
(`FlightGlobals.GetNotClearToSaveStatusReason`), `Your flight is busy for a moment. Try again.`, `Your
flight could not be saved, so nothing was started.`, `The game could not be saved, so nothing was started.`

SURFACE CHANGE 2026-12-22, a rewind while the save file is in use (owner ruling 2026-12-22, todo
REWIND-FAILURE-LEFTOVERS): one screen message producer joins (3.14, **110** producers, was 109), no
window, dialog, overlay or control. `Cannot rewind: the save file is in use by another program. Try
again in a moment.` (`RewindLauncher.AnnounceSaveFileInUse`), one per refused click (R, a rewatch's
start, Warp to time backwards); the game stays as it is. When the file was taken after the first
check and a live Re-Fly had already ended, the same producer posts `... by another program. The
Re-Fly has ended.` instead. A Re-Fly whose flight never finished
loading now posts `Rewind failed: the flight did not finish loading` through the existing
`RewindInvoker.ShowUserError`.

SURFACE CHANGE 2026-12-22, a save that waits for its put-back after a crashed rewatch (todo
REWATCH-RESTORE-LOCKED-FILE-WAITS-A-START, `docs/dev/design-mission-rewatch.md` 6.4): one screen
message producer joins (3.14, **109** producers, was 108), no window, dialog, overlay or control.
Load on such a save at the main menu is refused and says `'<save>' is still being put back after a
rewatch: <file> is in use by another program. Try again in a moment.` (`... could not be read or
written (is the disk full?). ...` unless another program really holds the file). A click that finishes it posts the recovery's own text, or, on the last try,
`'<save>' was put back as it was before the rewatch, but for <file>. A full copy is in <folder>.` or
`'<save>' could not be put back as it was before the rewatch. It loads as it is now. Your save from
before is in <folder>.`; the main menu's recovery now also shows that last text for a save it gives up, or, when the
save folder itself is gone, `The save folder '<save>' is gone. Your save from before its rewatch is in
<folder>.` (the same producer, no new one).

SURFACE CHANGE 2026-12-22, ships lost in a clock jump (owner ruling 2026-12-22, todo
CLOCK-JUMP-SKIPS-OTHER-SHIPS-SOI): one screen message joins (3.14, **108** producers, was 107):
`Lost on the way: <ship> (hit <body>), <ship> with its crew (hit <body>)`, at most five names, then
`and N more`, one per jump that lost a ship (`TimeJumpManager.CarryUnloadedShipsAcrossJump`). The
bodies of three existing confirm dialogs (3.12: `ParsekWarpToTimeConfirm` for a forward warp,
`ParsekFastForwardConfirm`, `ParsekMissionWarpToWindowConfirm`) start with `Will be lost on the way:
<ship> (hits <body>).` when the jump would lose one (`TimeJumpManager.LossWarningBeforeJump`).
Warp to Time saves and leaves the flight first, so from flight it counts the ship you fly too and names it first:
`<ship> with its crew (your ship, hits <body> on its present course)`. When that save fails it stays in flight and says
`Warp to Time cancelled: the flight could not be saved` (todo WARP-TO-TIME-LEAVES-FLIGHT-UNSAVED). No new
window, dialog, overlay or control.

SURFACE CHANGE 2026-12-22, player words (todo PLAYER-TEXTS-DEVELOPER-WORDS): wording only. No
button label changes: `Stash`, `Seal`, `Fly`, `FF`, `Forward`, `Rewind` and the `STASH` row keep
their names, and the act of putting a row away is called archive everywhere.
- Refused archive: `Cannot archive '<name>': it is an Unfinished Flight. Fly it again or press Seal
  first.`; a folder's refusal says `Fly or Seal them first, ...`.
- Every `Seal` hover is one text (`RecordingsTableUI.SealFlightTooltip`): `Close this flight for
  good: it can no longer be flown again. The recording stays.` The `Stash` hover: `Keep this flight
  in STASH so you can fly it again later.`
- A greyed `Fly`: `This separation can no longer be flown again.` (point or slot gone), `This craft
  was not found when the separation was saved.`, `Another Re-Fly is starting.`, `Another Re-Fly is
  running. Merge or discard it first.`, `The save for this separation is damaged.`, `There is no save
  for this separation.`, `This flight earned something after the separation, so it stays as
  flown.` (also the message when the ledger changed under an open confirm), else `This flight
  cannot be flown again right now.` The recorded slot token and the `recordingAction:` token stay
  in the log (`CanInvokeSlot: ... disabledReason=`).
- Watch: `This recording has no ghost flying right now.`, `Debris cannot be watched`, `Too far to
  watch right now.`; a folder's `W`: `Watch <vessel>`, `Watch <vessel> instead`, `Exit watch mode`,
  `Nothing in this folder can be watched right now`.
- `The craft stood still in this part, so there is nothing to watch.` for both `still` rows,
  `Sub-orbital` for the end position, and plain words for the Watch header, the name hover, the
  Kerbals Mission hover, `Run Diagnostics Report`, the rewind confirm's replay count and the two
  `Next launch` words (`not aligned`, `continuous`).

SURFACE CHANGE 2026-12-22, window fixes of the project review (todo EDIT-FIELD-CLICK-AWAY,
TIMELINE-ROWS-NOT-FOUND, TS-MARKER-CLICK-DOES-NOT-FOCUS): behaviour and two hover texts, no new
window, dialog, overlay, message or control.
- Every inline edit field commits on a press of any mouse button outside its own rect, and on
  Enter; a press inside only moves the caret (`UI/EditFieldClickAway.cs`: rect taken on Repaint,
  compared in screen space; the renames commit on the Layout pass after the press). Escape cancels the edit, except in the three loop period boxes
  (Recordings, Missions, Settings), where it only takes the keyboard off the field. The Missions and
  Settings period boxes open with the exact stored value and an unchanged text writes nothing.
- Timeline: a preset keeps its real range, only the `Custom` sliders are held inside the span
  of the flights and the rows (2026-12-22: Space Center rows before the first flight included). A jump from Kerbals lands on the flight's start row (`TimelineRecordingJump.Resolve`) and
  opens the view, the `Recordings` filter or the range only when they hide that row.
- First-open heights are cut to the room under the window's top edge
  (`WideWindowLayout.CapFirstOpenHeight`): Recordings, Timeline, Kerbals, Structure, Mission
  Profile, Route Trim and Route History.
- Kerbals: a kerbal stock lists as Dead or Missing reads `Lost`. A greyed `Warp to Next Spawn`
  carries its reason as its hover. A folder sorts by `Launch Site` and `#` as its rows do; its
  Phase cell is blank, so a Phase sort still leaves folders by name. A Diagnostics report drops the
  cached storage sizes first.
- Tracking Station: a click on a plain Parsek marker moves the camera to the place it is drawn at.

SURFACE CHANGE 2026-12-30, the time warp keys over a Parsek window (owner request 2026-12-30, todo
WARP-KEYS-OVER-PARSEK-WINDOWS): no window, column or control joins or goes. A window under the
pointer still locks every control but the cameras; stock's warp keys now go through it. The rules
are on `ParsekWindowWarpKeys`: the lock opens for one `TimeWarp.Update` call only, so the stock warp
gauge stays blocked behind a window; a focused text field keeps the key; any other holder of the warp
lock keeps the keys blocked.

SURFACE CHANGE 2026-12-21, the mission elapsed time (owner report 2026-12-21, todo
MISSION-CLOCK-YEARS-DAYS; owner ruling 2026-12-22 (card)): no window, column or
control joins or goes. The Time cells of the Mission Log and the Mission Profile count years and
days above the clock (`T+2y 371d 1:51:18`, was `T+7339:51:18`) and are 130 wide (were 110 and 100);
the Mission Rewatch box and the `Warping to ...` message count years above days (was
`T+1223d 1:51:18`); the Profile's durations read `2y 371d` from a year on. The rewatch box takes a
third title line (box 94 tall) when the vessel and the clock do not fit one line together.

SURFACE CHANGE 2026-12-18, the pre-Parsek backup folder (owner ruling V 2026-12-18, "Parsek stays
off in backups"): one message text joins, no producer: `This is the pre-Parsek backup of <save>.
Parsek stays off in it so it stays as it was.` (`This is a pre-Parsek backup save. ...` when the
source save is unknown; `PreParsekBackup.FormatBackupFolderScreenMessage`), queued once by the load
that holds a folder carrying the backup sentinel `parsek_backup_source.txt` with a save holding no Parsek data
(`ParsekScenario.TryEnterBackupFolderHold`: the first load, a load from the main menu or a load of
another save folder; scene changes and quickloads inside the held save post nothing) and posted by
the existing settled-scene notice site in `ParsekHarmony`, like the backup hold's and the
load-fault hold's notices, so 3.14 stays at **107** producers. No new window, dialog, overlay or
control.

SURFACE CHANGE 2026-12-14, the Parsek menus key (owner request 2026-12-14, todo PARSEK-MENUS-KEY):
a keyboard key, Y by default (owner 2026-12-14: not P, stock's EVA parachute key), opens and closes the Parsek windows in FLIGHT, MAPVIEW and
SPACECENTER as the toolbar button does (`ParsekToggleKeyInput.Decide`: ignored with no toolbar
button, while a text field has keyboard focus, with the pause menu open, with the UI hidden by F2,
and while an EVA kerbal flies when the player set it to stock's EVA parachute key, P by
default). It is set in the stock main-menu Settings, Input page that holds Toggle UI: one group
"Parsek" with one stock key row "Show/Hide Parsek" (`Patches/StockInputSettingsPatches.cs` adds it
to stock's own `SettingsInput.inputSettings` before the page builds, and points the row's accessor
at `ParsekKeyBindings.TOGGLE_MENUS`), so stock draws, captures, applies and resets it. The key is
stored install-wide in `PluginData/settings.cfg`. No Parsek-drawn window, overlay, dialog or
screen message: the window, dialog and message populations do not change. The stock Settings row
is the owner's explicit exception to the no-new-UI-surfaces rule, not a precedent.

BEHAVIOUR CHANGE 2026-12-28, the Parsek menus key beside two mods (todo KSP-TETHERS-NOT-ON-REPLAYS): a press is
also ignored while an EVA kerbal flies outside map view and KSP Tethers clips with the same key, and in the cabin
view when FreeIva leaves the seat with it (`ModSharedKeys`, log reason `SkipModKey`). Nothing changes without them.

SURFACE CHANGE 2026-12-21, the Mission Profile's last column (owner report 2026-12-21, todo
PROFILE-RESULT-COLUMN; owner ruling 2026-12-22 (card)): the `Orbit / result`
column (190 wide) leaves the Profile window; the `Element` column takes its width and the window
stays 1160 x 640. Its text is in the row's hover: the burn hovers gained the encounter's periapsis,
the burn group hovers the orbit after, the transfer hovers the orbit they arrive in, the dock
hovers which ship was absorbed and the placed part hovers its outcome.

BEHAVIOUR CHANGE 2026-12-14, the window layout memory (owner request 2026-12-14 18:33Z, todo
PARSEK-WINDOW-LAYOUT-ON-HIDE; 1.0.5). The player rule: hiding the Parsek windows with the toolbar
button or the Parsek menus key remembers which windows were open, where they stood and what they
showed, and showing them again the same way reopens exactly those windows at those places, with
the main window where it was. The Space Center and flight (map view included) each keep their own
layout, for the whole game session, across scene changes; a show uses it up. The main window's
Close button and Esc still close everything and remember nothing, so the next show opens the main
window alone. A Mission Log, Route History or Profile reopens on its mission or route, and stays
closed when that mission or route is gone; the Trim / Create Route form and the round-trip link
picker are cancelled by a hide and never reopened. Pressing Rewatch (the confirm dialog's button
or the seam's `Rewatch op=start`) hides the windows the same way on the frame that puts up
`Preparing the rewatch...`, so nothing stands frozen on screen through the entry save and the
load; a start refused before the game left the Space Center shows them again. Code:
`UI/ParsekWindowLayout.cs` (pure capture, restore and reopen decision), `ParsekWindowSet`'s layout
table, the hosts' `HideParsekWindows` / `ShowParsekWindowsFromToolbar`, `Controllers/ParsekWindowsHost.cs`.
No window, dialog, overlay or screen message is added: the populations do not change.

STRUCTURAL CHANGE 2026-12-12, the supply route Trim window (owner rulings 2026-12-12, plan
`docs/dev/done/plans/plan-route-loop-start-choice.md` 2.7; owner ruling 2026-12-12 23:05Z: it ships in
1.0.5): a route's `Trim...` button (3.6, directly under Log) opens `Parsek - Trim Route: <route>`,
and a candidate's `Create route` opens the same window as `Parsek - Create Route: <name>` (3.7c,
row 8d), which replaced the `Create Supply Route?` confirm (owner card 2026-12-12 "Trim window
only"). So the window population is **14** (was 13; section 2) and the dialog population is
**22** (was 23; 3.12), from 20 production spawn sites for 21 production dialogs. It is the owner's explicit exception to
the no-new-UI-surfaces rule, not a precedent.

STRUCTURAL CHANGE 2026-12-12, the depot configuration confirm (owner request V 2026-12-12 13:52Z:
"list ... what a press would add ... in the confirmation window ... after pressing the update
button"): a route's `Add docked modules` no longer applies on the click. It opens
`Confirm: Update depot configuration` (`ParsekLogisticsUpdatePartsConfirm`,
`LogisticsWindowUI.SpawnUpdatePartsConfirmation`), whose body lists what the press would change
per endpoint and in total (parts added and removed, each resource's capacity, inventory slots
and volume), the endpoints not found or skipped, and `Smaller docked ships are added too:
undock visiting ships first.`, from a dry run that stores nothing
(`RouteEndpointPartAdoption.PreviewCurrentParts`). `Update` runs the press again at that moment
(so it applies the world as it is then, not the preview replayed) and posts the notice below;
`Cancel` changes nothing. A press that moves no part but would store a different adoption (an
endpoint with no recorded set already used the whole vessel) still offers `Update`, over `No
storage changes now; Update records the modules docked now as the depot configuration, so ships
docked later stay out.` When nothing would change or be stored the body reads `Nothing would
change: no new modules are docked.` and the one button is `Close`. So the dialog population is **23** (was
22; 3.12), from 21 production spawn sites for 22 production dialogs. It is the owner's explicit
exception to the no-new-UI-surfaces rule, not a precedent.

SURFACE CHANGE 2026-12-13, the watch warp cap message (owner request 2026-12-13 19:08Z, "with a
notification like stock does about why warping faster is not allowed"; `docs/dev/design-far-watch.md`
8.6): one screen message joins (3.14, **107** producers, was 106): while a ghost is watched, a warp
request the watch warp cap lowers, or a warp it lowers when a capped stretch starts, posts `Cannot
warp faster than 100x while <vessel> is flying in the atmosphere` (or the stretch's other reason,
or `...: <vessel> enters the atmosphere soon` before one) in stock's own warp-message place and
form, replacing its previous copy (`WatchWarpCapController.PostMessage`, text from
`WatchWarpCap.FormatMessage`), one per refused request or lowering, never for a Parsek warp step
the player did not ask for. No new window, overlay or control. It is the owner's explicit
exception to the no-new-UI-surfaces rule, not a precedent.

SURFACE CHANGE 2026-12-12, the Add docked modules notice (owner request V 2026-12-12): one
screen message joins (3.14, **106** producers, was 105): every press of a route's `Add docked
modules` posts `Depot configuration updated for '<route>': +2 parts (Oxidizer +440, LiquidFuel
+360, inventory +2 slots)` (at most three resources, largest change first, then `+N more`), or
`Depot configuration recorded for '<route>' (no storage change)` when it stored a different
adoption but moved no part, or `Depot configuration for '<route>' is unchanged` when the press
changed nothing (`RouteEndpointPartAdoption.AnnounceDepotChange`, one per press). The owner asked for a
notification on the press itself, so this one button posts on a no-op too (an owner override of
the no-op message rule, not a precedent). A press that changed something also writes a Route
History row (3.7, `RouteDepotConfigurationUpdated`). No new window, overlay or control (the
confirm the press now opens is the structural change above).

SURFACE CHANGE 2026-12-24, a loop never stops for its station (owner ruling, todo
LOOPED-DOCK-LIVE-STATION, `docs/dev/design-mission-phasing-alignment.md` 5.8): the two screen
messages `Loop stopped: ...` and `Loop resumed: ...` left (3.14), and the Missions tab's summary
hover no longer has a standing reason for a moved station. The two supply route messages stay.

SURFACE CHANGE 2026-12-28, a route's ground base that was driven away (todo
ROUTE-SERVES-A-BASE-DRIVEN-AWAY): no new surface and no new producer. The station hold's texts have
one more cause: Status cell `base moved from its place` / `origin moved from its place`, hover
`destination base was moved away from its place on this route - deliveries resume when it is back
within 100 m of it` (`origin base ...` for the start), and the two messages `Supply route <route>
paused: <base> was moved away from its place on this route. Put it back within 100 m of it to resume
deliveries.` / `resumed: <base> is back in its place.`

SURFACE CHANGE 2026-12-12, the supply route station hold and the loop stop wording (todo
LOOPED-DOCK-LIVE-STATION review follow-up E1, owner request V 2026-12-12,
`docs/dev/design-mission-phasing-alignment.md` 5.8 / 5.9): two screen messages join (3.14,
**105** producers, was 103): `Supply route <route> paused: <station> ...` when a loop route is
held because its station left the recorded orbit, and `Supply route <route> resumed: <station>
is back on its recorded orbit` when the hold ends (`StationLoopCancel.ObserveRouteHold`, one per
transition, at most one per route every 10 s, never on the first tick after a load or a pause).
The loop stop message now names the cause and the fix (`Loop stopped: <station> was moved off
the orbit <mission> docked with. Put it back on that orbit to resume.`, the owner's wording, and the speed, other
body, unstable and gone variants). The Logistics hold text (existing row and hover) names the
station's cause. No new window, dialog, overlay or control.

SURFACE CHANGE 2026-12-11, the looped station dock stops and resumes (todo
LOOPED-DOCK-LIVE-STATION step 6, `docs/dev/design-mission-phasing-alignment.md` 5.8): two screen
messages join (3.14, **103** producers, was 101): `Loop stopped: <station> is no longer on the
orbit <mission> was recorded to` when a looped mission's station leaves the recorded orbit (its
loop builds no unit), and `Loop resumed: <station> is back on the orbit <mission> was recorded
to` when it matches again (`Missions/StationLoopCancel.cs`, one per transition, at most one per
mission every 10 s, never on the first reading after a load). The Missions tab's summary hover
(an existing tooltip) carries the standing reason while the loop is stopped, in place of the
generic "Not aligned" explanation. No new window, dialog, overlay or control.

SURFACE CHANGE 2026-12-10, the end of the whole mission (owner interview 2026-12-10, todo
REWATCH-WHOLE-MISSION-END, `docs/dev/design-mission-rewatch.md` 14): one screen message joins
(**101** producers, was 100): the next-ship countdown `Next: <vessel> in N` (N = 5..1, one
message replaced each second through the visit's one message, `RewatchSession.TickNextShipCountdown`),
when the watched vessel's flight ends and another mission vessel still flies; the jump after it
posts nothing. The end-approach hint reads `warp held: next vessel in N s  |  Esc leave` when a
next vessel may take the camera. No new window, dialog, overlay or control.

SURFACE CHANGE 2026-12-10, Mission Rewatch edit lock (todo MISSION-REWATCH step 2 follow-up
(a), `docs/dev/design-mission-rewatch.md` 12 item 11): disabled states and wording only. While a
rewatch runs every per-save edit control of the Missions, Recordings, Timeline (Seal), Logistics
and Settings (auto-launch period, its unit, Defaults) windows is greyed with `Not available while
rewatching` (`UI/RewatchEditLock.cs`), the rewatch reason first where the control has its own; a
double-click rename stays live and refuses, its hover saying renaming is off. No new window,
dialog, overlay or control.

SURFACE CHANGE 2026-12-09, Mission Rewatch keys (owner ruling 22:50Z, todo
REWATCH-KEYS-STEP-ESC-LEAVES, `docs/dev/design-mission-rewatch.md` 11.17): wording only. In a
rewatch `]` / `[` step to the next / previous vessel of the mission and W does nothing; only the
pause menu's exits leave (their existing `Confirm: Leave Rewatch`), and the stock Alarm Clock's
greyed Add reads `Not available while rewatching` instead of `Stop watching first ([ or ])`. The
Watching box's hint line
reads `[ ] vessel  |  V camera  |  F forward  |  Esc leave`, and the end-approach hint
`warp held: mission ends in N s  |  Esc leave`. No new window, dialog, overlay or control.

STRUCTURAL CHANGE 2026-12-09 (owner ruling 2026-12-09, todo MANUAL-FOLDERS-REMOVED;
`docs/parsek-missions-design.md` section 8): the manual folder feature of the Recordings tab is
REMOVED. Gone: the bottom bar's `New Group` button, every row's, chain block's and folder's `G`
(and a mission folder's `S`), the folder header's `X` and its `Confirm: Disband Group` dialog
(`ParsekDisbandGroupConfirm`), the group picker window (row 14 of 3.0, `UI/GroupPickerUI.cs`
with `Set Parent Group` / `Manage Groups`, and `GroupPickerPresentation`), and the Recordings
tab's `Group` column. So the window count is **13** (was 14; row 14 stays an unused number), the
dialog population is **22** (was 23), and the screen message producers are **100** (was 101:
the picker's `Cannot move STASH entries to manual groups` toast). A folder header's double-click
renames only a mission's root folder (`RecordingsTableUI.CanRenameFolder`); any other header only
expands or collapses, and its hover says so. A cold load folds an older save's
hand-made folders back into the missions' own folders (one Info log line, no message). The
sections below keep their historical text where it describes the removed controls.

SURFACE CHANGE 2026-12-09, Re-Fly points (todo RECORDER-FORMAT-STEP, owner ruling R9,
`docs/dev/design-recorder-format-step.md` 8.6.7; held for 1.0.5): one more screen message producer
joins (3.14, **101**, was 100): `Cannot Re-Fly: the saved game for this separation is damaged`,
posted once per Re-Fly confirm click whose compressed point fails its check after the cached gate
check passed (`RewindInvoker.StartInvoke`, at the staging copy). The Fly button, its tooltip and
the confirm dialog are unchanged (the gate's own refusal of a damaged point is its existing
tooltip reason). No new window, dialog, overlay or control.

SURFACE CHANGE 2026-12-09 (todo RECORDER-FORMAT-STEP, owner ruling R9,
`docs/dev/design-recorder-format-step.md` 8.5; held for 1.0.5): one screen message producer joins
(3.14, **100**, was 99): `Cannot rewind: the saved game for this launch is damaged`, posted once
per Rewind-to-Launch click whose compressed launch save fails its check
(`RewindLauncher.ExecuteRewindSaveLoad`). The Rewind button itself is unchanged. No new window,
dialog, overlay or control.

STRUCTURAL CHANGE 2026-12-08 (owner request 2026-12-08, `docs/dev/design-teleport-test-mode.md`,
todo CHEAT-TELEPORT-TEST-MODE): the teleport test mode confirm (`ParsekCheatTeleportConfirm`,
"Teleport and leave the Parsek timeline?", `Teleport` / `Cancel`) is ADDED, opened by a player's
Set Orbit, Set Position or Rendezvous in the stock Alt+F12 cheat menu, or the console's
`/rendezvous`, in a Parsek game (`CheatTeleportTestMode.ShowConfirmDialog`). So the dialog
population is **23** (was 22), from 21 production spawn sites for 22 production dialogs. It is
the owner's explicit exception to the no-new-UI-surfaces rule, not a precedent. Two screen
message producers join (3.14, **99**, was 97): the teleport refusal (one line per refused
teleport, also the return save's write or load failing) and the teleport outcome after the
entry reload (it ran, or why not), both in `CheatTeleportTestMode`. The note a load of a save
made off the timeline posts goes through the existing settled-scene notice site, no producer.

SURFACE CHANGE 2026-12-08 (todo VN-GHOST-RENAME-TS, vessel names ruling 11): none. A ghost
selected in the Tracking Station can be renamed through stock's own control (the Vessel Info
panel's name double-click and stock's rename dialog), as in the flight map since 2026-12-07; the
ghost's Fly / Recover / Delete stay locked. No new window, dialog, overlay, message or control.

SURFACE CHANGE 2026-12-05 (todo COLD-LOAD-FAULT-SAVES-EMPTY-CAREER): one message text joins, no
producer: `Parsek could not finish loading this save, so Parsek is switched off for it and keeps
its saved data unchanged. Load the save again from the main menu to retry.`, queued once when a
Cold load throws before its last store loaded (`ParsekScenario.EnterLoadFaultHold`) and posted
by the existing settled-scene notice site in `ParsekHarmony`, like the pre-Parsek backup hold's
notice, so 3.14 stays at **96** producers. No new window, dialog, overlay or control.

SURFACE CHANGE 2026-12-02 (todo REWATCH-END-WARP-SETTLE, `docs/dev/design-mission-rewatch.md`
11.21): wording only. In a Mission Rewatch the Watching box's existing hint line reads `warp held:
mission ends in N s  |  [ ] leave` during the 3 s settle at 1x before the end countdown and for a
second after the end approach changes the warp, then the usual hint. The approach's warp changes
no longer post stock's warp-rate screen message. No new window, dialog, overlay or message producer.

SURFACE CHANGE 2026-12-02 (todo CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY, the recommended option): one screen message joins (3.14, **96** producers, was 95): `<vessel> is
held for a committed later flight and can be flown from <date>. Returned to the Space Center.`,
posted at the Space Center once after a flight load outside Re-Fly onto a vessel a committed later
flight claims ghosted it and left FLIGHT (`ClaimedPlayerVesselLeave`). No new window, dialog or control.

SURFACE CHANGE 2026-12-02 (Mission Rewatch jump, owner rulings 2026-12-01 18:44Z to 19:57Z,
`docs/dev/design-mission-rewatch.md` 13, todo MISSION-REWATCH-JUMP): one Mission Rewatch screen
message joins (3.14, **95** producers, was 94): `Warping to <row> (<body>), T+<time>` when a jump
to a mission moment starts. In a rewatch the F key toggles the rewatched mission's Profile window
(the window also draws with the main window closed then; stock F, SAS hold, is input-locked on the
drone), and the Profile window of the rewatched mission gains a first column `Warp to...` of row buttons (`>>>` warp
there, `x` stop, a greyed `>>>` with `Already passed. Time only moves forward in a rewatch`,
`The mission is at this moment now` or `Not available now`; 3.7b). The rewatch hint line reads
`[ ] leave  |  V camera  |  W next vessel  |  F forward`. No new window, dialog or overlay.

SURFACE CHANGE 2026-12-01 (owner request 18:06Z, todo WATCH-END-COUNTDOWN): the watch-end
countdown `Watch ending: back to <ship> in N` joins (3.14, **94** producers, was 93). It never runs
in a Mission Rewatch, whose own end countdown takes the end. No new window, dialog or control.
Since 2026-12-31 it also counts at the end of a watched loop or supply run, when no launch of the mission takes the camera next.

SURFACE CHANGE 2026-12-31 (todo FLOWN-PAST-CRASH-SHOWN-AS-THE-ENDING): the Tracking Station popup of a replay has no `End state`
line for a recording whose crash was flown past; its Recordings row names none either. No new window, dialog or control.

SURFACE CHANGE 2026-12-01 (owner's Steam playtest, `docs/dev/design-mission-rewatch.md` 11.19):
one Mission Rewatch screen message joins (3.14, **93** producers, was 92): `Preparing the
rewatch...`, put up on the first Update after the Rewatch press, a frame before the entry save and
the copy hold the game. No new window, dialog or control.

SURFACE CHANGE 2026-12-01 (Mission Rewatch step 3, `docs/dev/design-mission-rewatch.md` 2 and
11.17): no new window, dialog, overlay or message producer. The Watch Mode overlay's title reads
`Rewatching: <mission>, <vessel>, T+<time>` with the hint `[ ] leave the rewatch  |  V camera  |
W next vessel` during a rewatch (3.15 row; W steps through the mission's vessels, step 2; an
owner-ruled exception in CLAUDE.md, beside the entry curtain). The flight pause menu's Space Center, Tracking Station and Main Menu stay enabled in
a rewatch with a stock-tooltip annotation (`Leaves the rewatch: your save is put back, then the
Space Center` / `..., then the main menu`) and leave it through the end countdown, whose message
reads `back to the main menu in N` after Main Menu; Revert, Save and Load are greyed with
`Not available while rewatching`.

SURFACE CHANGE 2026-12-01 (Mission Rewatch step 2, owner rulings 15:34Z / 15:53Z / 18:14Z,
`docs/dev/design-mission-rewatch.md` 12): no new window, dialog, overlay or screen message. In a
rewatch's flight existing controls grey with one new hover, "Not available while rewatching": the
Watch buttons (Recordings W column and group W, Timeline Watch, Missions Watch, the map ghost menu's
Watch and Focus, the flight map marker menu's Watch) for another mission's ghost; the mission's
`Warp to...`; the test runner's `Run All + Isolated`, `Run+` and `Reset`; and, through stock's own
enabled state and tooltip (D1), the stock map menu's Focus entry (Switch To / Tracking Station /
Focus View) and the Alarm Clock app's Switch To. Rewind, Fast-forward, Re-Fly and Real Spawn Control
keep their drone greying with that text in place of the far watch's. The rewatched mission's
Missions button is a plain `Watch` (no `W*`, never a leave), and the map ghost menu reads `Refresh
Watch` on the watched ghost.

SURFACE CHANGE 2026-12-01 (owner requests 17:06Z / 17:11Z, `docs/dev/design-mission-rewatch.md`
11.16): two Mission Rewatch screen messages join (3.14, **92** producers, was 90): the end
countdown `Rewatch ending: back to the Space Center in N` (one message replaced each second)
and `Restoring your save...` before every leave's restore. `[` `]` now start that countdown
instead of leaving at once (step 2 took the W* button's leave away). No new window, dialog or control.

STRUCTURAL CHANGE 2026-12-03 (owner request: "buttons that change scene should exit Rewatch and
require confirmation", `docs/dev/design-mission-rewatch.md` 11.17): the leave-rewatch confirm
(`ParsekRewatchLeaveConfirm`, "Confirm: Leave Rewatch", `Leave` / `Cancel`) is ADDED, opened by
the flight pause menu's Space Center, Tracking Station, Main Menu or scenario Quit during a
Mission Rewatch visit (`FarWatchPauseMenuPatch.ShowLeaveRewatchConfirmation`, one spawn site
`RewatchLeaveConfirmDialog.Show`; since owner ruling 2026-12-09 22:50Z the only way a player
leaves, `[` `]` stepping through the mission's vessels instead). So the dialog
population is **22** (was 21), from 20 production spawn sites for 21 production dialogs. It is
the owner's explicit exception to the no-new-UI-surfaces rule, not a precedent. The tallies
below keep the historical 21.

STRUCTURAL CHANGE 2026-12-01 (owner ruling 16:48Z, `docs/dev/design-mission-rewatch.md` 9 and
11.15): the Mission Rewatch confirm dialog (`ParsekMissionRewatchConfirm`, "Confirm: Rewatch
Mission", `Rewatch` / `Cancel`) is ADDED, opened by the Missions window's Space Center
`Rewatch` button. So the dialog population is **21** (was 20; 3.12), from 19 production spawn
sites for 20 production dialogs. It is the owner's explicit exception to the no-new-UI-surfaces
rule, not a precedent for other dialogs.

STRUCTURAL CHANGE 2026-10-05 (owner decision): the Gloops Flight Recorder is DELETED - its
window (`UI/GloopsRecorderUI.cs`), the main window's launcher block, its `UiSurface` key
(`MainButtonGloops`, the only retired key, so the retirement gate `IsRetired` went with it),
the Settings Interface guard that greyed `Basic` while a take recorded, the `Gloops - Ghosts
Only` permanent group, the ghost-only recording flag, its six screen messages, its entry in
the mode-change close set, its seam verbs and its seam window token `gloops`. So the window
population is **13** (was 14), the gate has **13** keys (was 14, 3.16), the close set has
**4** targets (was 5), and the screen-message producers are **87** (was 92; 3.14). Section
3.10 is kept as a one-paragraph tombstone and window row 11 of 3.0 as an unused number, so
the numbers other sections cite do not move. Findings D1, D15, H2, P13 and the 5.2 question
"Is Gloops retired" are resolved by the deletion and marked so in place. The tallies of
section 2 and the coverage history elsewhere are the record of the flights that took them and
are not rewritten.

STRUCTURAL CHANGE 2026-09-27 (owner decision): the Career State window is REMOVED - its class,
its launcher, its `UiSurface` key (`MainButtonCareer`), its seam token `career` and its gallery
states. So the window population is **13** (was 14), the main window's launchers are one fewer
(3.1), and the gate has **13** keys (3.16). Its one unique fact, how many contract / strategy
slots the committed future reserves, is the last sentence of the Timeline's `Contracts` and
`Strategies` button hovers (3.3). Section 3.5 is kept as a one-paragraph tombstone; the tallies
of section 2 and the coverage history elsewhere are the record of the flights that took them
and are not rewritten.

STRUCTURAL CHANGE 2026-09-26 (operator ruling: recordings are never player-deletable, because a
deletion breaks the timeline and the ledger). The Settings window's Data Management section is
GONE with both its buttons (`Wipe All Recordings (N)`, `Wipe All Milestones (N)`), their two
confirm dialogs (`Confirm: Wipe Recordings`, `Confirm: Wipe Milestones`) and their two
`All ... wiped` screen messages, so the dialog population is **19** (was 21) and the Settings
window draws five sections (3.8, 3.12). The Recordings table's `X` on ghost-only rows is gone
too (3.2, Recordings tab), and with it `ParsekFlight.DeleteRecording` and its `Recording '...'
deleted` screen message; a ghost-only row now draws only its `G`. The per-row Archive (Hidden)
checkbox is the only way a player stops seeing a recording. The coverage tallies below are the historical record of the
flights that took them and are not rewritten; where they count a wipe dialog, that row no
longer exists.

COVERAGE UPDATED 2026-09-11 (evening) off the wave-2 reading runs `2026-09-11_1548` / `_1551` /
`_1553` / `_1556` / `_1559` / `_1601`, all six PASS on attempt 1, 79 further captures. What
moved: section 2's tally (windows 10 -> 13 of 14, overlays 0 -> 2 of 7, nine empty-vs-populated
pairs where there were none, and the denominator corrected from a hand-sum), 3.0's window index,
3.13's overlay table, and section 6's per-row lane column - including four rows the runs
REFUTED. WHAT THIS UPDATE DOES NOT DO: re-measure the structural analysis. Sections 3 to 5 and 7 still
carry the 2026-09-11 reading against `4eb427e9e`, and wave 2 flew a LATER DLL (this branch, with
`gui-census-ops`' six ops, `gui-fixes-1`' four seam fixes and the `origin/main` merges between),
so a `file:line` below is the line at `4eb427e9e` and a re-measure is its own task. Where a
wave-2 capture contradicted a structural claim, the contradiction is recorded at the claim (3.13
and the section-3 preamble) rather than smoothed over.

COVERAGE UPDATED AGAIN 2026-09-15 off two flights of that day, both PASS on attempt 1 and both on
one pinned automation DLL (sha256
`ffa524672a4c4bde607556c226e20fa9a65f4cdb42abf717f556bdb6d5443ec9`, re-pinned before, between and
after the two flights and never moved). `GUI-10-census-dialogs` (`2026-09-15_1538`) took THE
FIRST PICTURES OF ANY PARSEK MODAL - section 2's dialog row moves 0 -> 6 of 21 and 3.12 gains a
measured correction to its own table, found while authoring the lane against the source.
`GUI-7-census-flight-recording` (`2026-09-15_1539`) is a MEASURED REFUTATION rather than a fix:
the hover row STAYS at 0 of 2, and what changed is that its cause is now positively stated
instead of open (the `pointer` row of 6.2). Sections 3 to 5 and 7 are still the 2026-09-11
reading against `4eb427e9e`; 3.12 alone carries re-derived line numbers, because that is where
the authoring pass hit them.

COVERAGE UPDATED AGAIN 2026-09-15 (late) off `GUI-12-census-testrunners` (run
`2026-09-15_2057`, PASS on attempt 1, 89 s wall, every verifier PASS or SKIPPED,
`expectations mismatches=0`, analyzer RED=0, deployed automation DLL sha256
`74d03cb94e233636534dd695f28d6f31e70feaf327ef38d88b851c8abb559369`, host the committed
`career-earned-ksc` fixture at SPACECENTER, 7 PNGs + 7 `.gui.json` dumps, every dump
`patched=17/17`). THIS IS THE LANE THAT CLOSES THE WINDOW CLASS: the global Ctrl+Shift+T
runner was the last Parsek window with no picture and no seam route, and it now has both, so
section 2's window row reads 14 of 14 and window 13 of 3.0 carries a token instead of an
exclusion. What moved: section 2's tally, its denominator and its exclusion sentence (three
deliberate exclusions -> two), rows 12 and 13 of 3.0 with the asymmetry bullet under them, the
whole of 3.11 - which alone carries re-derived line numbers for BOTH runner files, because
that is where this authoring pass hit them - and the two Test Runner rows of section 7's size
table. Sections 3 to 5 and the rest of 7 are still the 2026-09-11 reading against `4eb427e9e`.

COVERAGE NOT YET RE-MEASURED FOR WAVE 5, AND THIS PARAGRAPH SAYS SO ON PURPOSE. Eleven
new census lanes were AUTHORED AND FLOWN GREEN 2026-09-21 (GUI-13..GUI-23; GUI-23 retired
2026-10-21 with the route funds gate it photographed, todo LOGISTICS-WITHOUT-MONEY; twenty
flights on one pinned automation DLL - 18 PASS and 2 PARSEK-FAIL, both of them one lane's
own log-contract regex casing rather than a product failure, and every lane's final
verdict PASS on attempt 1) plus two
amendments to GUI-1 and GUI-6, off a read-only STATE-COVERAGE AUDIT that is a different
measurement from this file's: where this document enumerates SURFACES (windows, tabs, dialogs, overlays, gate keys)
and asks which are reachable, the audit enumerated visibly distinct STATES of those surfaces
and asked which were photographed. Its headline reading was that all 14 windows were
MODELLED - each had at least one capture, which is what section 2's 14 of 14 records - and
that none was COVERED, because what had been photographed was the product's RESTING state:
every in-progress, blocked, held, refused, superseded and authoring state was absent, and
roughly 60 hover / disabled-reason strings remain unreachable for the cause the `pointer` row
of 6.2 already states. Section 2's tally is therefore CORRECT AS WRITTEN and is not the number
the audit moves; a per-window state tally is a different axis and belongs with the audit, not
here. What DOES belong here and is recorded now, because it corrects claims this file makes:

- **Four census captures were STALE against HEAD** and are re-shot by the act of re-flying
  their lane. `ksc-settings-advanced` / `ksc-settings-basic` photographed a button reading
  `Wipe All Game Actions (N)` where HEAD draws `Wipe All Milestones (N)`;
  `ksc-career-milestones-advanced` photographed the Rewards column at 180 px with cells
  wrapping, where HEAD sets `ColW_Rewards = 320f` - widened BECAUSE of that dump, so
  `cek-career-milestones-advanced` already carries the 320; and the two GUI-1 Kerbals labels
  (`ksc-kerbals-roster-advanced`, `ksc-kerbals-outcomes-advanced`) photographed the
  PRE-REDESIGN single-line shape that the 2026-09-15 rebuild replaced with four-column
  tables. Nothing in any spec names the old labels, so re-flying is the whole fix. The
  Kerbals pair is KEPT rather than dropped: the lane photographs whatever HEAD draws, and
  those two are the census's only DENSE Kerbals pictures.
- **Two draw branches this file lists as surfaces are DEAD.** `SpawnControlUI`'s
  `No nearby craft to spawn.` branch can never execute - `DrawIfOpen` reads the same
  candidate list into `ResolveAutoCloseReason` a few lines earlier and closes the window on
  `zero-candidates` - and the un-indexed capture `flight-spawncontrol-advanced` is exactly
  that outcome: no Spawn Control window in the dump at all. And `MainButtonGloops` is RETIRED
  in BOTH complexity modes (`UI/UiComplexityMode.cs`, `IsRetired`), so no player can open the
  Gloops Recorder; its three states are photographed through the seam's own `IsOpen` write
  and are DIAGNOSTIC in practice. Both are filed with their source gates as todo
  `GUI-STATE-COVERAGE-RESIDUE-2026-09-21`. (The second left with the Gloops Recorder itself,
  deleted 2026-10-05.)
- **The Timeline's grey `!IsEffective` row is neither a supersede's trace nor a
  tombstone's, and it is not a strike.** `TimelineEntry.IsEffective` is written only from
  `action.Effective` and from the milestone-compaction merge
  (`Timeline/TimelineBuilder.cs`) - never from a recording supersede, which produces no
  Timeline pixel at all. And the Timeline's grey `!IsEffective` row is neither a supersede's trace nor a tombstone's: the window is fed `EffectiveState.ComputeELS()` (`UI/TimelineWindowUI.cs:477-483`), so a tombstoned action is filtered out before the builder, and the only writers of `Effective = false` are `GameActions/ContractsModule.cs:399/408/417/428` (a duplicate / already-resolved contract completion) and `GameActions/MilestonesModule.cs:108` (a duplicate milestone), reset at `RecalculationEngine.cs:519`. It also is not a STRIKE - `timelineStrikethroughStyle` differs from the label style only by `normal.textColor = Color.gray` (`UI/TimelineWindowUI.cs:395-396`), so the state is a colour and therefore a PNG verdict. So it needs a duplicate-contract or
  duplicate-milestone host. Measured on GUI-19's first flight over the one committed
  fixture carrying a `RECORDING_SUPERSEDES` entry: it loaded, the Details tab drew one
  launch row, nothing was grey. Filed as
  GUI-CENSUS-TIMELINE-STRIKETHROUGH-IS-DUPLICATE-CREDIT-NOT-SUPERSEDE-OR-TOMBSTONE.
- (HISTORICAL: the Facilities tab was removed 2026-09-24; facility history is the Timeline's Career > Facilities view.) **The Career State window's Facilities tab CAN see upgrades**, which this file could not
  say before. Every capture across three fixtures read nine rows of `L1`, consistent both
  with "nothing was upgraded" and with "the window is blind". GUI-14 drove one
  `KscAction upgrade-facility` and the tab then read one row at `L2` (Tracking Station)
  beside eight at `L1`. A `FacilityUpgrade` is NOT a Milestones row, though: that tab
  still read `(no milestones credited)` on the same ledger in the same frame.
- **Three surfaces this file treats as reachable are not, from any committed host.** The
  Structure window's Route-mode `Origin: depot` step (all three committed routes read
  `isKscOrigin = True`); the Logistics capacity line `<dest> tanks full: ...` (gated on
  `RouteStatus == DestinationFull`, a status the loop dispatch path never assigns - it records
  a hold and transitions only to `Paused`); and the Career State window's populated Strategies
  rows (that tab reads Parsek's effective LEDGER, and `strategy-career` carries no Parsek
  footprint at all, so it draws `(no active strategies)` like every other host). The last
  of the three is reachable since 2026-09-24: `GUI-5-census-career-ksc` activates a strategy
  through `KscAction action=activate-strategy` and photographs the populated tab.

Sections 3 to 5 and 7 still carry the 2026-09-11 reading against `4eb427e9e`. A full
re-measure against the wave-5 captures is its own task; the per-lane reading lives in each
new spec's header and in `docs/dev/autotest-status.md`, the single status authority.

## 1. Purpose and scope

This document is the structural map of Parsek's player-facing surface as it exists today:
which windows there are, what each one draws, which control reaches which backend, what the
Basic/Advanced gate actually hides, and which of the backend's 580 catalogued capabilities a
player can reach at all.

It is a MEASUREMENT, not a proposal. Nothing here recommends a redesign, a new surface or a
reworked flow; the analysis phase comes after, and it starts from this file. The one forward
looking section is section 6 (coverage plan), which is tooling work: how to photograph the
surfaces the census could not reach.

Load this before touching any file under `UI/`, `ParsekUI.cs`, the dialog producers, or the
overlay layer. The two raw inventories it condenses are committed beside it and hold the full
per-surface detail:

| Research note | Holds |
|---|---|
| `docs/dev/done/research/gui-inventory-2026-09-11.md` | 5725 lines: every surface with its (a) kind, (b) class + draw method, (c) scenes + gate, (d) structure, (e) controls and backends, (f) state variants and pictures, (g) sizing. Appendix 1 the gate keys, appendix 2 all 95 screen messages, appendix 3 the tooltip-only information, appendix 4 the unphotographed variants with the cheapest route to a picture, appendix 5 a gate cross-check |
| `docs/dev/done/research/gui-feature-exposure-2026-09-11.md` | 1155 lines: 580 capability rows across 9 subsystems, each classed EXPOSED / AUTOMATIC / HIDDEN / PROMISED-NOT-DELIVERED / DEAD, plus consolidated lists A (hidden), B (promised-not-delivered, P1-P22), C (dead, D1-D18) and D (UI information with no backend truth) |

Adjacent design authorities, which own their own slices and are not restated here:
`design-ui-basic-advanced.md` (the complexity-mode decision), `design-gui-tree-dump.md` (the
recorder), `design-autotest-command-seam.md` (the verbs), `design-map-ts-render-architecture.md`
(the map/TS render layer), `docs/user-guide.md` (the shipped player documentation).

Every count below is the size of a program-wide grep, not a hand tally. The six that carry the
structure:

| grep over `Source/Parsek` | result |
|---|---|
| `ClickThruBlocker.GUILayoutWindow(` / `GUILayout.Window(` / `GUI.Window(` | 14 sites since the Gloops removal (2026-10-05): 13 player-facing hosts drawing **14 distinct windows** since the Route Trim window (2026-12-12; the main window has two hosts, and `LogTableWindowFrame`'s one site draws the Log and the Route History (both through `UI/TableWindowChrome.cs`, which adds the footer), the Profile and the Route Trim window), 1 test-only probe at `InGameTests/GuiTreeDumpImguiTest.cs:484`. 16 sites and 14 windows at `4eb427e9e` |
| `PopupDialog.SpawnPopupDialog(` excluding `InGameTests/` + `TestCommands/` | **21** modal dialogs (21 at `4eb427e9e`; the two Settings wipe confirmations were removed 2026-09-26; the flight map ghost marker menu was added 2026-11-29 and shares the Tracking Station ghost popup's one spawn site in `Controllers/GhostMarkerPopup.cs`, so the grep read 18 production sites for 19 production dialogs; the Mission Rewatch confirm was added 2026-12-01 with its own site, 19 sites for 20; the Create Supply Route confirm's site left 2026-12-12 when the Route Trim window's create form replaced it) |
| `void OnGUI()` in production | **5** hosts: `ParsekFlight.cs:2087`, `ParsekKSC.cs:227`, `ParsekTrackingStation.cs:350`, `CurrencyReservationOverlay.cs:87`, `InGameTests/TestRunnerShortcut.cs:177` (`OverlayBadge.cs` was the sixth until 2026-09-25, when the stock-UI badges moved to stock mechanisms and the file was deleted) |
| IMGUI draw calls outside `UI/` | 6 files: `CurrencyReservationOverlay.cs`, `MapMarkerRenderer.cs`, `ParsekFlight.cs`, `ParsekKSC.cs`, `ParsekUI.cs`, `WatchModeController.cs` (`OverlayBadge.cs` deleted 2026-09-25) |
| `UiSurfaceVisibility.IsVisible(` | **12** call sites in 5 files at `4eb427e9e`, where 4 of the 14 enum keys had none; the enum has **13** keys since the Gloops removal (3.16) |
| `ParsekLog.ScreenMessage` / `ScreenMessages.PostScreenMessage` | 107 raw, **95** real producers at `4eb427e9e`; **92** since the two `All ... wiped` toasts left with the Settings wipes and `ParsekFlight.DeleteRecording`'s toast with it (2026-09-26); **87** measured 2026-10-05 after the six Gloops toasts left with the Gloops recorder (the 92 reading was one low: `DeleteGhostOnlyRecording`'s toast was still in the tree, 93) |

## 2. How the picture was taken

**The tooling.** Two operator-tier harness lanes drove one career save through the M-A2
command seam: `GUI-1-census-ksc` (SPACECENTER, 29 labels since the 2026-09-22 fold re-fly,
23 when this inventory was taken) and `GUI-2-census-flight` (FLIGHT,
4 labels), whose results are `harness/results/2026-09-11_0548_GUI-1-census-ksc_shots/`,
`harness/results/2026-09-22_1631_GUI-1-census-ksc_shots/` and
`harness/results/2026-09-11_0551_GUI-2-census-flight_shots/` (PNG plus `.gui.json` per label,
plus `gui-tree-index.html`). Three verbs did the work, and their vocabulary is the ceiling on
what a census can reach: `UiAction` with `op=complexity|open|close|rect|tab|describe`
(`TestCommands/TestCommandUiAction.cs:330-430`), `CaptureScreenshot label=` (framebuffer PNG,
`TestCommands/ParsekTestCommandAddon.CaptureScreenshot.cs:50`), and `DumpGuiTree label=`
(`parsek-gui-tree/1` control tree). The tree dump is one Repaint pass seen through 17 patched
IMGUI funnels (`GuiTreeFunnels.cs:10-32`), all of them reached from the single `GUI.DoWindow`
patch that catches every `GUI.Window` overload, `GUILayout.Window` and
`ClickThruBlocker.GUILayoutWindow` (`Patches/GuiTreeRecorderPatches.cs:224-227`, binding at
`GuiTreeFunnels.cs:112-118`); both runs report `patched=17/17`, `recordFaults=0`,
`droppedOverCap=0`. The mechanism, its counters and its limits are owned by
`design-gui-tree-dump.md`; the verb contracts by `design-autotest-command-seam.md`. There is
NO verb that clicks a control, expands a row, selects a row, or moves the pointer - which is
why the window table names TWO deliberate exclusions (`TestCommands/TestCommandUiAction.cs:484-504`):
`GroupPickerUI` and the Logistics link picker (both since removed from the game), popups over a SELECTION
nothing in the seam can arm, so raising either flag would photograph an empty picker. `TestRunnerShortcut` WAS the
third and is now the `testrunnerglobal` row: a separate MonoBehaviour needs an accessor, not a
driveable context, and one shipped with GUI-12 (3.11). Adding either survivor still costs a way
to drive its context first, which is why the source names them rather than leaving them absent.

**The host.** Both lanes ran the operator-local fixture `fixtures/local-saves/c1-gui`
(`harness/scenarios/GUI-1-census-ksc.toml:34-44`), chosen for density: a 42 MB long-lived
career with 704 recording sidecars and 12 vessels. Screen 1280x720.

**What each capture layer can and cannot see.** The blind spots are structural, not accidental.

| layer | example | in the `.gui.json`? | in the PNG? |
|---|---|---|---|
| IMGUI inside a `GUI.Window` callback | every window and tab in section 3 | YES | yes |
| IMGUI outside any window | watch overlay, ghost map markers, currency tooltip | NO | yes, if drawn |
| uGUI (`PopupDialog`, stock controls Parsek annotates, the stock toolbar button) | all 21 dialogs, the R&D / Astronaut / Mission Control stock-control annotations, the ApplicationLauncher button | NO | yes, if raised |
| hover-dependent IMGUI inside a window | the `TooltipEchoBox` strip's TEXT, `DisabledHoverEcho` reasons | node captured, always EMPTY | only with a parked pointer |

Colour is a third blind spot: the tree carries no colour field, so a tint (the red/cyan
Logistics launcher, the amber pending rows, the phase colours) is PNG-only evidence.

**Coverage.** Wave 1 produced 27 labels; one (`parsek-guitree-probe`) is the recorder's own
self-test window, leaving **26 player-facing captures**. WAVE 2 FLEW ON 2026-09-11 and added
**79** more (14 + 16 + 17 + 12 + 8 + 12, every one a PNG plus a `<label>.gui.json` dump, all 79
dumps reporting `patched=17/17`), so the corpus is **105 player-facing captures** across eight
lanes. WAVE 3 FLEW ON 2026-09-15 and added **8** more - `GUI-10-census-dialogs`, run
`2026-09-15_1538`, PASS on ATTEMPT 1, 67 s wall, every verifier PASS or SKIPPED,
`expectations mismatches=0`, analyzer RED=0, 17 harvested files (8 PNG + 8 `<label>.gui.json`
dumps + `KSP.log`) - so the corpus is **113 player-facing captures** across nine lanes. SIX of
the eight are the first pictures of any Parsek modal; the other two
(`dlg-baseline-no-modal`, `dlg-teardown-no-modal`) bracket them and are the lane's own proof
that nothing stood over the frames before or after. WAVE 4 FLEW LATER THAT DAY and added **7**
more - `GUI-12-census-testrunners`, run `2026-09-15_2057`, PASS on ATTEMPT 1, 89 s wall, every
verifier PASS or SKIPPED, `expectations mismatches=0`, analyzer RED=0, 7 PNGs + 7
`<label>.gui.json` dumps, every dump `patched=17/17` - so the corpus is **120 player-facing
captures** across ten lanes. FOUR of the seven are the Settings-launched runner in four states
and THREE are the global Ctrl+Shift+T runner, which had no picture and no seam route before
this lane. The tally below is recomputed from the files, per class, and the earlier wave
columns are kept beside it so the movement is visible rather than asserted.

| kind | wave 1 | after wave 2 | after wave 3 | after wave 4 | still not photographed |
|---|---|---|---|---|---|
| windows | **10 of 14** | **13 of 14** | **13 of 14** | **14 of 14** | none - THE CLASS IS CLOSED. Wave 2 pays all three hosts the seam's window table excluded by name: `Link round-trip partner` (GUI-3), `Manage Groups` + `Set Parent Group` (GUI-3 and GUI-4, both titles each), and `Parsek - Real Spawn Control` (GUI-6, one candidate row). Wave 3 adds no window: its subject is uGUI. Wave 4 pays the last one, the global Ctrl+Shift+T Test Runner, whose open flag was a private field on a separate MonoBehaviour until GUI-12 gave it an accessor and the `testrunnerglobal` seam row (3.11); the same lane re-shoots the SETTINGS-launched runner in three further states, which is a state gain rather than a window gain |
| tabs | **12 of 12** | **12 of 12** | **12 of 12** | **12 of 12** | none. Wave 2 re-shoots them on hosts whose rows can be read off committed bytes, adds the FLIGHT form of eight (GUI-6 / GUI-7) and the EMPTY form of six (GUI-8). Neither runner window has tabs |
| modal dialogs | **0 of 21** | **0 of 21** | **6 of 21** | **6 of 21** | SINCE 2026-09-26 THE POPULATION IS 19: the two wipe confirmations below no longer exist, so four of the six photographed rows remain and `GUI-10-census-dialogs` raises four. SINCE 2026-11-29 IT IS 20: the flight map ghost marker menu (`ParsekFlightGhostMarkerMenu`) is unphotographed; it opens only from a live left click on a drawn marker and no `UiAction op=raise` row reaches it. SINCE 2026-12-01 IT IS 21: the Mission Rewatch confirm (`ParsekMissionRewatchConfirm`) is unphotographed; no `UiAction op=raise` row reaches it yet (its spawn site needs only a mission whose root has a launch save, so a raise row is cheap to add). The historical reading follows. 15 of the 21. SIX HAVE A PICTURE as of wave 3, each raised through its own production spawn site, reported standing by `op=dialog`, photographed, dumped and dismissed: `actionblocked` (`ParsekResourceBlock` / "Action Blocked" / `OK`), `savefailed` (`ParsekSceneExitSaveFailed` / "Save failed" / `OK`), `wiperecordings` (`ParsekWipeRecordingsConfirm` / "Confirm: Wipe Recordings" / `Wipe All`, `Cancel`), `wipemilestones` (`ParsekWipeMilestonesConfirm` / "Confirm: Wipe Milestones" / `Wipe All`, `Cancel`), `fastforward` (`ParsekFastForwardConfirm` / "Confirm: Fast-Forward" / `Fast-Forward`, `Cancel`) and `seal` (`ParsekUFSealDialog` / "Confirm: Seal Unfinished Flight" / `Seal Permanently`, `Cancel`). Each of the six `op=dialog` steps beside them read `open=true count=1` with that name, title and button list. THE SEVENTH RAISABLE ROW, `Confirm: Rewind`, answered the typed refusal `REJECTED dialog-target-unavailable popup=rewind detail=no-rewind-owner-among=21` on this host - its spawn site silently returns when `RecordingStore.GetRewindRecording` is null, and no recording in `bdock-recorded` carries a `rewindSaveFileName` - so a host with a rewind point is what would photograph it. THE REMAINING 14 STAY FILED WITH THEIR REASON, each needing state a pure in-process call cannot supply: the tree merge dialog (`ParsekMerge`; its spawn takes a `RecordingTree` and BOTH its buttons act on it, so a synthetic one's commit would write invented history), the pre-switch decision dialog (`ParsekPreSwitch`; needs a live `Vessel`, so FLIGHT only, and RE-SPAWNS ITSELF on any non-button teardown), the ghost icon context menu (`ParsekGhostIconMenu`; spawned inside a Harmony Prefix over a live ghost ProtoVessel in map view, so there is no method to call), the Tracking Station ghost popup (its host exists only in TRACKSTATION, which runs no ParsekUI, so every `UiAction` there answers `REJECTED ui-host-unavailable`), Re-Fly invoke (`ParsekRewindInvoke`; a RewindPoint with a child slot), Re-Fly revert (`ParsekReFlyRevert`; a live `ReFlySessionMarker`), `Confirm: Disband Group`, the three Logistics confirms (delete route, delete dormant route, create route - a live `Route` or `RouteCandidate`), and the remainder. See 6.2 |
| overlays / markers / badges | **0 of 7** | **2 of 7** | **2 of 7** | **2 of 7** | the Watch Mode overlay (GUI-6 `play-main-watchmode-advanced`) and the flight-map ghost markers (GUI-6 `play-mapview-ghostmarkers-advanced`, 243 `[GhostMap] Marker DRAWN` lines behind it) ARE photographed. The five still dark: the currency reservation tooltip, the stock-UI badges, the Tracking Station markers, the in-world ghost labels and the Logistics launcher TINT (zero `broken-state tint applied` lines in any lane, so only the untinted button has a picture) |
| tooltip surfaces in a USEFUL state | **0 of 2** | **0 of 2** | **0 of 2** | **0 of 2** | both, and THE CAUSE IS NO LONGER OPEN - it was MEASURED on 2026-09-15 (GUI-7 run `2026-09-15_1539`, PASS on attempt 1, 63 s, 17 harvested files), and the reading RETIRES both candidates the finding had pre-registered. A one-shot Verbose probe inside a Parsek `OnGUI` Repaint (`TooltipEchoStripLatch.SampleMousePositionProbe`, armed by every `op=pointer`) reports `Event.current.mousePosition` beside `Input.mousePosition` in the SAME pass: the EVENT position reads `eventLocal=-8.0,-8.0` -> `eventScreen=0.0,0.0` on every probe of the flight, while the POLLED position tracks the commanded point exactly (`input=133.0,558.0` -> `inputGuiY=162.0` against a commanded `133,161`; `input=133.0,523.0` -> `inputGuiY=197.0` against `133,196`). So Unity's polled position follows a warped cursor and the position IMGUI computes its hit test from never moves at all - it stays pinned at the screen origin, which is outside every control. Neither foreground nor a synthetic mouse event is the cause: both reach-further flags were CONFIRMED APPLIED on the same run and changed nothing (`fgOutcome=attached` on the first hover move, `fgOutcome=already` on the second, `fg=true` after both, the relative `SendInput` pair accepted on both), and both answers still read `tooltip=-`. See GUI-CENSUS-POINTER-LANDS-BUT-HOVER-DOES-NOT-PAINT and the `pointer` row of 6.2 |
| screen messages | **0 of 95** | **0 of 95** | **0 of 95** | **0 of 95** | all 95; zero `ScreenMessage` lines in any of the six wave-2 logs, and neither wave 3 nor wave 4 re-measures the class - one drives modals and the other windows, and neither is a screen message |
| empty-vs-populated PAIRS | **0** | **9** | **9** | **9** | Missions tab, Recordings tab, Timeline Overview, Timeline Re-Fly, Kerbals Roster, Kerbals Outcomes, Logistics, Career Milestones and the Structure window each now hold BOTH forms. Wave 1 could hold none: it flew one host. Wave 3 adds no surface pair: its `dlg-baseline-no-modal` / `dlg-teardown-no-modal` pair is a no-modal bracket around the six dialog captures, not the empty and populated forms of one surface. Wave 4 adds none either: its four Settings-launched states are one surface in four states, and the closest thing to a pair - the same rows before and after a real run - is a RESULTS pair rather than an empty-vs-populated one |

THE DENOMINATOR, re-derived rather than carried forward. The named classes sum to **57**
countable surfaces (14 windows + 12 tabs + 21 dialogs + 7 overlays/markers/badges + 2 tooltip
surfaces + 1 toolbar button), so wave 1's coverage was **22 of 57**, after wave 2 it was
**27 of 57** (13 + 12 + 0 + 2 + 0 + 0), after wave 3 it was **33 of 57**
(13 + 12 + 6 + 2 + 0 + 0) - the whole of that movement the dialog class - and after wave 4 it
is **34 of 57** (14 + 12 + 6 + 2 + 0 + 0), the one further surface being the global runner and
the window class now CLOSED. The two classes still at zero are the ones nothing has yet found a
path to.
THE "22 OF 105" THIS PARAGRAPH USED TO CARRY WAS A
HAND-SUM ERROR and is corrected here rather than repeated: 105 does not reconcile with the
class list it names under any reading (the classes give 57; adding appendix 5's ~38 in-window
sections gives 95), and the same figure is in the research note's appendix 5, which is left as
the historical record. The numerator was always right - it is 10 windows + 12 tabs. Screen
messages and in-window sections stay outside the denominator, covered only by whatever happened
to be on screen.

Of wave 1's 26 captures, **8 photograph an essentially empty surface** by node count:
`ksc-kerbals-roster-advanced` (9), `ksc-structure-advanced` (3), `ksc-timeline-refly-advanced`
(39), `ksc-timeline-basic` (39), `ksc-career-contracts-advanced` (17),
`ksc-career-strategies-advanced` (17), `ksc-logistics-advanced` (58) and `ksc-logistics-basic`
(58); and the Recordings tab's 415 nodes are 16 collapsed group headers with zero leaf rows.
Wave 2 answers SIX of those eight with a populated counterpart on a committed host
(`ksc-logistics-advanced` / `-basic` -> `ib-logistics-expanded-advanced` 190 nodes and
`ib-logistics-basic` 188; `ksc-structure-advanced` -> `ib-structure-route-advanced` 78 and
`ib-structure-mission-advanced` 316; `ksc-timeline-refly-advanced` ->
`bd-timeline-refly-advanced` 93; `ksc-timeline-basic` -> `bd-timeline-overview-basic` 156;
`ksc-kerbals-roster-advanced` -> `cek-kerbals-roster-advanced` 45). The two it does NOT answer
are `ksc-career-contracts-advanced` and `ksc-career-strategies-advanced`: no committed fixture
carries an ACCEPTED contract or a live `STRATEGY` node, so `cek-career-contracts-advanced` (53
nodes) and `cek-career-strategies-empty-advanced` (53) are second pictures of the same empty
form - a corrected reading rather than a new picture, see 6.1. The biggest bodies the wave
produced, for scale: `play-missions-missions-flight-advanced` at 11248 nodes over 243 injected
recordings, `play-timeline-overview-flight-advanced` at 2028, `ib-missions-recordings-expanded-
advanced` at 877.

Three causes account for every gap, and only the first is a fixture problem: the fixture had no
data of that shape (Career contracts, Kerbals roster, Logistics routes, STASH); the state needs
a CLICK and no verb clicks (every expanded row, every detail panel, the Group picker, the link
picker, populated Structure); or the surface is outside the recorder's reach by construction
(all 21 dialogs, all 7 overlays, every populated tooltip). Section 6 is organised by those
three, with the cheapest route per target. Wave 2 closed the whole of the first cause it had
fixtures for and most of the second; what it did NOT close is the third, and the hover finding
is why - see 6.3.

ONE BLIND-SPOT ROW OF THE TABLE ABOVE IS NARROWER THAN IT SAYS, measured on
`play-main-watchmode-advanced`. "IMGUI outside any window -> in the `.gui.json`? NO" holds for
the map markers and the in-world labels, but NOT for the Watch Mode overlay: its two labels are
ROOT-LEVEL nodes in that dump (`Watching: Part Showcase - Lights v1  (295 m) [Horizon]` at
`rect=[170,15,300,22]` and `[ ] return  |  V camera  |  W cycle` at `[170,37,300,18]`). The
recorder patches `GUI.DoLabel` and not only `GUI.DoWindow`, so IMGUI drawn outside a window is
captured when it goes through a patched funnel; what is absent is uGUI and anything drawn
through `GUI.DrawTextureWithTexCoords` (the markers' icons).

### 2.1 Known inconsistencies between the two source notes

The two research notes were written by different passes and disagree in seven places. This
document carries the values named below with that caveat; none has been reconciled against
the code yet, and each is a one-grep check for whoever next touches the area.

- Screen-message totals: the inventory counts 95 producers (107 raw minus 12 excluded); the
  exposure note counts 77 `ParsekLog.ScreenMessage` sites across 23 files. The difference is
  consistent with the remaining 18 being `ScreenMessages.PostScreenMessage` calls, but neither
  note states that split. This document uses 95 and attributes it to the combined grep.
- EXPOSED row count: a mechanical re-tally of the exposure note's Class column gives 272, its own
  header says 265 + 7 "EXPOSED-in-Advanced-only". Section 4 folds the two together. The Class
  column also carries three non-class values (`NOT PRESENT` x4, `n/a` x2, `(see next rows)` x1)
  that the note's tally absorbs silently.
- Per-area screen-message citations in the inventory's section 0b (`ParsekFlight.cs:8313`,
  `:8371`, `:10764`, `:13388`, `:13393`, `:12851`, `:4287`, `:12642`, `:3498`, `:2912`, and the
  Gloops sites `:17388` / `:17499`) do not appear in its own appendix 2, so one of the two lists
  is partial.
- Item P14 cites `docs/user-guide.md:336` for two different claims ("Show ghosts in Tracking
  Station" and "pin on click"); at most one is that line.
- The Missions warp-to-launch dialog is cited at `UI/MissionsWindowUI.cs:2993` in the body and
  `:3006` in the dialog tally; both may be real (method vs the `SpawnPopupDialog` call). The
  dialogs table uses `:3006`, the line the 21-site grep counted.
- Appendix 2 of the inventory prints `PParsekLog.ScreenMessage` (double P) in about 15 rows; a
  transcription artefact, not a code symbol.
- The census host is named `fixtures/local-saves/c1-gui` in the inventory header and in the
  spec (`GUI-1-census-ksc.toml:34-44`), but appendix 4 also spells sibling hosts as
  `harness/fixtures/saves/...`; only the local-saves form is the staged fixture.

## 3. The structure

Each window section below says what the window draws at HEAD: sections, columns, buttons and
their states, hovers, Basic vs Advanced, and empty states. Code is cited by type and method
rather than by line. A `Pictures:` line names census captures that show the surface; what the
census has and has not photographed is section 2's tally and section 6's per-row lane column,
not these lines.

**Shared style.** Every window draws the same few things the same way:

- One countdown, `ParsekTimeFormat.FormatCountdown`: `T- ` then the two largest units
  (`T- 2d 4h`, `T- 5m 30s`), `T+ ` once the moment is behind, ` (!)` appended when warned, in
  `ParsekUI.CountdownTextColor` (#ffcc66). The Missions summary, the Logistics `Next` cell, the
  Real Spawn Control `Spawns` column, the Timeline's first row after
  now and the Recordings Status of a flight still ahead all read it. The Log's and the
  Profile's elapsed clock is a different thing (time since the mission's first event): `T+h:mm:ss`
  under a day, then `T+40d h:mm:ss`, then `T+2y 371d h:mm:ss`, seconds always kept
  (`StructureTimeFormatter.FormatElapsed`). The Mission Rewatch clock splits years and days the
  same way and drops the hours under an hour (`RewatchDecisions.FormatMissionClock`, `T+3:00`).
- One cross-link spelling, `Go to` (the Missions partner rows, the Logistics route, the
  Timeline rows). The one exception is the Missions bar's `Route` (owner request 2026-12-12),
  named for what it opens beside `Profile` and `Log`.
- One palette: status colours come from `ParsekUI.StatusColor` (green good / active, yellow
  caution, red broken / dead, grey inert, cyan informational or player-made, violet the
  Logistics Paused accent); muted text (second lines, detail lines, empty-list sentences) is
  `ParsekUI.MutedTextColor` (0.78 grey); dimmed rows are `ParsekUI.DimTextColor` (white at
  45%). Colours with a meaning of their own stay local: the Recordings phase legend, its ended
  grey (0.5) and static orange, the Real Spawn Control `Leaving` orange, the Timeline's grey
  `!IsEffective` rows and `now` label, and the 0.9 column-header grey.
- One empty-list voice: a single sentence in `ParsekUI.GetEmptyStateStyle` (muted grey, plain
  label), never `(none)`. A table that has headers keeps them and shows the sentence as its
  one body row (the Log and the Route History).
- Row actions sit in an Interact column at the Missions widths
  (`MissionsWindowUI.InteractButtonWidth` 100 single, `InteractPairButtonWidth` 48 pair,
  `InteractCellInset` 8): the Missions and Logistics Interact cells, the Logistics near-miss,
  dormant and hidden-mission rows, and every Timeline row action. Stock-style dialog buttons
  and window footers keep their own widths.

### 3.0 Window index

The 15 IMGUI windows Parsek draws (14 until the Space Race window of 2026-12-23, 13 from the 2026-12-09 removal of the group picker until the Route Trim window of 2026-12-12), in the main window's own button order (the order
`TestCommands/TestCommandUiAction.cs` pins for the same reason). Rows 5 and 11 are unused
numbers kept so the rows other sections cite keep their numbers, and so is row 14 since the
group picker's removal (2026-12-09); the Route History is row 8b,
the second instance of row 8's class, the Mission Profile row 8c (owner ruling 2026-11-22,
`docs/dev/design-mission-profile.md` section 0) and the Route Trim window row 8d (owner rulings
2026-12-12, `docs/dev/done/plans/plan-route-loop-start-choice.md` 2.7).

| # | title | class + host line | scenes | seam token | census labels |
|---|---|---|---|---|---|
| 1 | `Parsek` (main) | `ParsekUI.DrawWindow`; hosts `ParsekFlight.OnGUI`, `ParsekKSC.OnGUI` | FLIGHT, SPACECENTER | `main` | `ksc-main-basic/advanced`, `flight-main-basic/advanced` |
| 2 | `Parsek - Missions` | `UI/RecordingsTableUI.cs` (chrome and the Recordings tab), `UI/MissionsWindowUI.cs` (the Missions tab) | FLIGHT, SPACECENTER | `missions` (tabs `missions`, `recordings`) | 3.2 |
| 3 | `Parsek - Timeline` | `UI/TimelineWindowUI.cs` | FLIGHT, SPACECENTER | `timeline` (tabs `overview`, `details`, `rewindff`, `refly`, `contracts`, `strategies`, `facilities`, `milestones`, `tech`) | 3.3 |
| 4 | `Parsek - Kerbals` | `UI/KerbalsWindowUI.cs:205` | FLIGHT, SPACECENTER | `kerbals` (tabs `roster`, `outcomes`) | 2 labels |
| 5 | (unused number) | - | - | - | - |
| 6 | `Parsek - Logistics` | `UI/LogisticsWindowUI.cs:444` | FLIGHT, SPACECENTER | `logistics` | `ksc-logistics-advanced/basic` |
| 7 | (unused number, the Logistics link picker until 2027-01-01) | - | - | - | - |
| 8 | `Parsek - Log: <mission>` (bare `Parsek - Log` untargeted) | `UI/StructureListWindowUI.cs` (`BuildWindowTitle`) | FLIGHT, SPACECENTER | `structure` (`op=target mission=`) | `ib-structure-route-log-advanced`, `ib-structure-mission-advanced` (GUI-3), `ksc-structure-advanced` (GUI-1) |
| 8b | `Parsek - Route History: <route>` | `UI/StructureListWindowUI.cs` (second instance, `RouteHistoryWindowIdKey`) | FLIGHT, SPACECENTER | `routehistory` (`op=target route=`) | `ib-routehistory-advanced` (GUI-3) |
| 8c | `Parsek - Profile: <mission>` (bare `Parsek - Profile` untargeted) | `UI/MissionProfileWindowUI.cs` (frame `UI/LogTableWindowFrame.cs`) | FLIGHT, SPACECENTER | `profile` (`op=target mission=`; `op=mock` states `profile.mission.mun-return`, `profile.mission.empty`) | `ksc-profile-mission-advanced/basic` (GUI-1), `bd-profile-mission-advanced/basic`, `mock-profile-mission-mun-return-advanced`, `mock-profile-mission-empty-advanced` (GUI-4); flown 2026-11-23 (GUI-4) and 2026-11-24 (GUI-1) |
| 8d | `Parsek - Trim Route: <route>` (a route's `Trim...`) / `Parsek - Create Route: <name>` (a candidate's `Create Route`) | `UI/RouteTrimWindowUI.cs` (frame `UI/LogTableWindowFrame.cs`, pure `UI/RouteTrimPresentation.cs`) | FLIGHT, SPACECENTER | `routetrim` (`op=target route=` or `mission=`; driven by `op=trim`) | `rr-routetrim-create` (GUI-26); not flown yet |
| 8e | `Parsek - Space Race` | `UI/SpaceRaceWindowUI.cs` (frame `UI/LogTableWindowFrame.cs` through `UI/TableWindowChrome.cs`) | FLIGHT, SPACECENTER, in a running multiplayer game | `spacerace` (tabs `ranking`, `timeline`, `milestones`, `statistics`, `records`) | none yet |
| 9 | `Parsek - Settings` | `UI/SettingsWindowUI.cs:128` | FLIGHT, SPACECENTER | `settings` | `ksc-settings-advanced/basic` |
| 10 | `Parsek - Real Spawn Control` | `UI/SpawnControlUI.cs` | FLIGHT only | `spawncontrol` | `rsc-spawncontrol-before-warp` (RSC-1, one candidate row) |
| 11 | (unused number) | - | - | - | - |
| 12 | `Parsek - Test Runner` (Settings-launched) | `UI/TestRunnerUI.cs` | FLIGHT, SPACECENTER | `testrunner` | `ksc-testrunner-advanced`, and four GUI-12 states on `career-earned-ksc`: `cek-testrunner-idle-advanced`, `-collapsed-advanced`, `-category-advanced`, `-results-advanced` (3.11) |
| 13 | `Parsek - Test Runner` (global Ctrl+Shift+T) | `InGameTests/TestRunnerShortcut.cs` | ANY scene but LOADING | `testrunnerglobal` | three GUI-12 states: `cek-testrunnerglobal-idle-advanced`, `-collapsed-advanced`, `-category-advanced` (3.11) |
| 14 | (unused number: the group picker `Set Parent Group` / `Manage Groups`, `UI/GroupPickerUI.cs`, removed 2026-12-09 with the manual folders) | - | - | - | - |

Two asymmetries in that table are mechanical facts, not presentation choices:

- Window 13 is the ONLY one that calls raw `GUILayout.Window` instead of
  `ClickThruBlocker.GUILayoutWindow`, so it is the only Parsek window with no click-through
  protection; it compensates with its own `windowRect.Contains(Event.current.mousePosition)`
  input lock. It is also the only row drawn OUTSIDE both scene hosts' `showUI` gate - its draw
  is in its own `OnGUI` - which is why the seam exempts it, and only it besides `main`, from
  the hidden-host settle refusal (`TestCommandUiAction.WindowDrawsOutsideHostShowUi`).
- The TRACKING STATION hosts no Parsek window at all. `ParsekTrackingStation.OnGUI` is the
  pause gate plus `DrawAtmosphericMarkers()`, and `UiAction` answers
  `REJECTED ui-host-unavailable` there.

House layout rules that hold across every window: the footer order is tooltip echo strip, then
`Close` as the last content row, then the resize handle and `GUI.DragWindow()`; and window
BODIES are never complexity-gated - only launchers, content draw sites and the mode-change
close handler are (`UiSurfaceVisibility`, 3.16).

### 3.1 Parsek (main window)

Purpose: the mod's single entry point. Its body IS the launcher column; there is no row model.

Hosts and gates: FLIGHT + MAPVIEW (`ParsekFlight.OnGUI`: `!PauseMenuGate.IsPauseMenuOpen()`,
then `showUI`, then a non-null `ParsekUI.GetMainWindowStyle()`) and SPACECENTER
(`ParsekKSC.OnGUI`: the same three gates, `showUI` first). `showUI` is written only by the
stock toolbar button handlers and the window's `Close`. Both hosts draw the window at
`GUILayout.Width(250)` and reset its height to 0 each frame, so it is always exactly as tall as
its content; it has no resize handle. The title `Parsek` uses `GetMainWindowStyle()`, the
shared opaque window style, bold and 2 px larger than every sub-window title. No `UiSurface`
key gates the window itself. After it, the flight host draws twelve sub-windows (Missions,
Timeline, Kerbals, Logistics, Log, Route History, Mission Profile, Route Trim, Space Race, Settings,
Real Spawn Control, Test Runner) and the KSC host eleven (the same minus Real Spawn Control).
The flight host also draws the ghost map markers outside the `showUI` gate (3.13).

Contents, top-down (`ParsekUI.DrawWindow`): a 10 px gap, the launcher column, the Supply
Route candidate banner in the place of `Logistics` while one is pending, the two-line
tooltip echo strip, then a footer row with the version label on the left and `Close` filling
the rest.

| launcher | hover | gate | action |
|---|---|---|---|
| `Real Spawn Control ({N})` | `Warp to when a craft near you becomes a real vessel.` | `InFlight && IsVisible(MainButtonSpawnControl) && NearbySpawnCandidates.Count > 0` | toggles the Real Spawn Control window; never greyed, not drawn while no ghost is near; followed by its own gap |
| `Space Race` | `Who holds each first, and the points.` | a running multiplayer game (`ISpaceRaceWindow.CanOpen`), no `UiSurface` key | `ToggleSpaceRaceWindow()`; above Timeline and followed by its own gap since 2026-12-29 |
| `Timeline` | `Every recorded flight and career event on one clock.` | `IsVisible(MainButtonTimeline)` | toggles the Timeline |
| `Missions` | `Your missions, and the recordings they are built from.` | `IsVisible(MainButtonRecordings)` | `ToggleRecordingsWindow()` |
| `Logistics` | `Supply routes that repeat a delivery you already flew.`; while the button is red `A supply route cannot deliver. Open to see which one.` (`LogisticsButtonState.Tooltip`, the same value as the tint) | `IsVisible(MainButtonLogistics)`, and no Supply Route candidate banner drawn | toggles the Logistics window; tinted red when `LogisticsButtonState.AnyRouteHardBroken` or `RouteLostEnd.Any` |
| `Kerbals` | `Who is reserved, flying or retired on timeline.` | `IsVisible(MainButtonKerbals)` | toggles the Kerbals window; a gap opens the group only when the button draws |
| `Settings` | `Interface and ghosts - plus more in Advanced.` | `IsVisible(MainButtonSettings)` | `ToggleSettingsWindow()` |

The Supply Route candidate banner (`RouteRunPrompt.HasPendingPrompt`): a boxed label
`Supply Route candidate:` over the candidate's name, then `Open Logistics` (opens the
Logistics window and clears the prompt; the launcher's hover and red tint) and `Dismiss` (hover `Hides it; undo in
Logistics > Hidden missions.`; dismisses the candidate). It stands in for the `Logistics` launcher,
which comes back when the prompt is cleared: by either button, or by a route made from the
candidate in the Logistics window (owner, 2027-01-01). A prompt dismissed elsewhere is cleared on
a Layout pass only, so Layout and Repaint draw the same controls.

Basic vs Advanced: every launcher reads the frame-latched mode through its `UiSurface` key.
Both modes draw the same buttons: five (`Timeline`, `Missions`, `Logistics`, `Kerbals`,
`Settings`; the banner in place of `Logistics` while one is pending), and in flight near a ghost `Real Spawn Control` above them; a running
multiplayer game adds `Space Race` everywhere. Each separator lives inside the block it separates, so a hidden button never
leaves a double gap.

Pictures: `ksc-main-basic` / `ksc-main-advanced` (GUI-1, `2026-10-01_1221`),
`bd-main-basic` / `bd-main-advanced` (GUI-4), the Supply Route candidate banner `rdk8-offered`
(RDK-8, `2027-01-01_1722`). No picture: the red Logistics tint, a populated tooltip strip.

### 3.2 Parsek - Missions (chrome, Missions tab, Recordings tab)

Purpose: two views of the same recorded data - missions as whole units, and the raw
per-recording table. The chrome and the Recordings tab live in `UI/RecordingsTableUI.cs`; the
Missions tab body in `UI/MissionsWindowUI.cs`, drawn inside this window.

Chrome: title `Parsek - Missions`; a two-entry `GUILayout.Toolbar` (`Missions` hover `Your
flights grouped as whole missions - the higher-level view.`, `Recordings` hover `The raw table
of every recorded vessel, one row each.`) drawn only when `VisibleTabCount(complexity) > 0`;
the tab content; then the tab's bottom bar. The default tab is `Missions` (`TabMissions = 0`),
transient, never persisted. Input lock `Parsek_RecordingsWindow` on CAMERACONTROLS while the
mouse is inside. Minimum and first-open width 1355 (`DefaultWindowWidth`); on a narrower screen
the window is capped to the screen and the pinned header scrolls sideways with the rows
(`WideWindowScroll`, section 7). Bottom bar: the single-line tooltip echo strip, then
`Close`, the resize handle and drag (the Recordings tab's `New Group` was removed 2026-12-09).

Basic/Advanced: the only `IsVisible` call in `RecordingsTableUI.cs` is inside
`VisibleTabCount`, which returns 2 in Advanced and **0** in Basic - zero, not one, because a
one-entry toolbar is noise and the title already carries the identity. Its consumers are
`ClampTabIndexForMode`, the tab-bar draw guard and the content dispatch, which is PINNED to
the Missions tab when no toolbar draws. So Basic hides the tab bar and the whole Recordings
table. The Missions tab reads `MissionsLoopControls` (below).

**Missions tab.** Row model: one row per physical vessel or EVA kerbal, built by
`MissionVesselRowBuilder.Build` (`MissionVesselRows.cs`); depth is SEPARATION LINEAGE only,
never time; roster atoms are not rows. Vessel names come from `MissionVesselNaming`, shared
with the Log: another mission's vessel reads `X (mission 'Y')`, and two genuinely different
own vessels with one name are numbered `Kerbal X [2]` in the row, in every phrase piece that
names it and in the expanded `after undock: X left` line (a ship KSP re-pidded at an undock is
the same vessel and keeps its name). Empty state: `No missions recorded yet.`, one sentence in the
house muted grey (`ParsekUI.GetEmptyStateStyle`, the empty-list voice of every window).

The first time the list is drawn in a scene it stands at its end, on the newest mission, whose
title bar is at the top of the view when its rows do not all fit (owner request 2026-12-31,
`OpenAtLastBlock`, todo MISSIONS-OPENS-AT-NEWEST). After that the scroll is the player's, also
over a close and a reopen; a Go to that opens the window wins. The Recordings tab opens at its top.

Only the rows in view are drawn, with an empty space of the exact height for the rest
(`VisibleRowWindow`, 2026-12-26); a GUI tree dump still lists every row. When the list opens, the
rows below the view are measured 16 a frame, so for about a second the scroll bar can grow a
little; the rows in view do not move (2026-12-31). A new row method asks
`BeginRow` first and ends with `EndRow` (gate `VisibleRowWindowTests`). The Recordings tab, the
Timeline's list and the Kerbals window's Flights tab do the same (`VisibleRowList`).

The header row sits outside the scroll view and every header cell is 32 px tall
(`ColHeaderHeight`). Each mission is a two-line BAR whose lines lay out the same columns as
every row under them (`DrawMissionValueRow` / `DrawMissionActionLine`), so each heading
describes the first row under it:

| # | header | width const | mission bar line 1 | mission bar line 2 | vessel / interval / partner / chapter rows |
|---|---|---|---|---|---|
| 1 | (blank enable slot) | `ColW_Enable` 20 | blank | blank | blank |
| 2 | `#` (sortable) | `ColW_Index` 30 | per-TREE index | the collapse caret (down / right) | include checkbox (Advanced) or blank |
| 3 | `Missions and vessels` (sortable) | expand | bold title (double-click renames), then right-aligned (Advanced) `Warp to...`, then `Profile` (`DrawMissionNameCell`) | the summary, then (Advanced) the loop row, or (Basic) the route label, then `Log`, right-aligned (`DrawMissionSummaryNameCell`) | connector + caret + name + `EventPhrase` |
| 4 | `Start time` (sortable) | `ColW_StartTime` 120 | the mission span's start date | blank | `PrintDateCompact` |
| 5 | `Start event` | `ColW_StartEvent` 110 | the first vessel row's start event (`MissionPresentation.MissionStartEventText`) | blank | event word |
| 6 | `End event` | `ColW_EndEvent` 85 | the primary vessel's outcome | blank | terminal word |
| 7 | `End time` | `ColW_EndTime` 120 | the mission span's end date | blank | date |
| 8 | `Interact` (centred plain label) | `ColW_Interact` 116 | `Watch` / `W*` | `Rewind` or `Forward` when one applies, else a reserved button-sized slot | `Fly` + `Seal` (vessel rows), `Go to` (Docked partner rows), blank (chapter and partner-journey rows, and an interval detail row whose recording is its vessel row's own target: owner decision 2026-11-22, it repeated that button; `IntervalRowDrawsReFly`) |

`MissionsTabColumnSequenceTests` pins the column sequence of the header against both bar
lines, the vessel row, the interval row, the chapter header row and both Docked partner row
kinds, in both modes: no column is mode-gated.

The `#` header sits over the index column's contents: its merged [enable + index] cell
(`indexHeaderCellStyle`) has no left inset, so its index slot starts at the rows' index-cell x,
and `#` is left-aligned in a label-skin style (`indexHeaderLabelStyle`) like the index number
and the collapse caret below it, with the sort arrow trailing it. The inset moves to the cell's
right padding (`IndexHeaderRightPadding`), so the cell keeps its width and no other header moves
(`TheIndexHeaderSitsOverTheIndexColumnContents`).

The Interact column carries every per-row action, on one width system:
`InteractButtonWidth` 100 for a single button (`Watch` on line 1 and `Rewind` / `Forward` on
line 2 at the same x, `Go to`), `InteractPairButtonWidth` 48 for
each half of a pair (`Fly` + `Seal`), `InteractButtonGap` 4, so
`2 * pair + gap == single`;
the column is the single plus an 8 px inset each side (`InteractCellInset`). The Re-Fly pair
is the Recordings tab's own cell drawn at that geometry
(`RecordingsTableUI.DrawReFlyColumnCell`).

The mission bar's buttons form a fixed two-column grid in the name cell, right-aligned
(owner layout A, 2026-11-22; no Clone / Delete column since 2026-11-22): column C
(`LoopGridColumnCWidth` 72, BOTH modes) holds `Profile` on line 1 and `Log` under it on line 2,
so the two modes put them in the same place; column B (`LoopGridColumnBWidth` 150, Advanced
only), 4 px (`LoopGridGap`) to its left, holds `Warp to...` on line 1 and on line 2 the whole
loop row (`LoopCellWidth` 150): `Loop` (28) + the checkbox slot (20) + `every` (34) + the period
slot (`LoopPeriodSlotWidth` 68: value field 26 + 4 + unit button 38), so the period ends at
Warp's right edge. The line reads
`Loop [x] every [10] [sec]`. A locked period (phase-locked or re-aim) is one value-only label
of the period slot (`Loop [x] every ~13d-19d`); its qualifier (`Mun window, varies`,
`Kerbin rot`) and the locked-state sentence ride its hover
(`MissionPresentation.BuildLockedPeriodTooltip`). Both show the real time between two launches while
the mission loops (`MissionPresentation.LoopPeriodState`). Every control is fixed-width, has zero
horizontal margin and is centred on its 22 px line (the checkbox, field and unit button each in
a 22 px centring slot), so nothing moves between looping off and on, Auto and manual, or
locked. `Warp to...` draws in every Advanced state and is greyed with its reason when it
cannot act. A route-bound tree draws no toggle or period (the route owns the repeats): column
B holds only the `Route` button at its right edge, beside `Log` (owner request 2026-12-12,
replacing the `Looped by route` label), hover `Looped by route: <name>. Shows it in the
Logistics window.`
`MissionsTabColumnSequenceTests.TheLoopGridColumnsAreFixedAndLineUpAcrossBothLines` pins those
edges, the zero margins and that Profile and Log draw outside the Advanced branch. Basic draws
no column B: the summary takes the rest of the name cell, `Profile` sits right-aligned on line 1
and `Log` under it, and a route-bound tree's `Route` button sits before `Log` on line 2, in the
same place as Advanced, with Basic's hover `Run on the schedule of route '<name>'. Shows it in
the Logistics window.` (Basic reads no loop word; the hover follows the frame-latched mode,
`MissionsWindowUI.RouteBoundTooltip`). A press opens the Logistics window on the route
(`LogisticsWindowUI.RevealRoute`): its section and its row expand on the window's next Layout
pass and the list scrolls to the row, the Missions-tab Go to handshake.

The summary line (line 2) is the title's font size in a muted colour
(`MissionSummaryTextColor`) and wraps rather than clipping: body, duration, crew and outcome,
joined by middle dots (`MissionPresentation.SummarySeparator`). In Advanced a looping mission's summary also
carries the amber `Next launch T- <countdown>` (the house countdown,
`ParsekTimeFormat.FormatCountdown`: `T- `, then the two largest units, in
`ParsekUI.CountdownTextColor` #ffcc66), whenever the loop has a next launch, lined up or not; a
WARNED countdown (station drift, an arrival refusal, a launch outside its alignment tolerance, or a
loop that does not line up) ends in `(!)` inside the same amber segment
(`MissionPresentation.SummaryCountdownWarningMarker`), and the warning's explanation rides the
summary's hover with the two state words' explanations. The marker's appearance and clearing
are logged once per transition (`next-launch countdown warned=`).

**Event cells never clip silently.** Every Start event / End event cell, and the mission bar's
value cells, draws through `DrawEventCell`: the cell shows the event word, and its hover
(`MissionPresentation.BuildEventCellTooltip`) is the fuller phrase when one exists - the
same-tree dock partner (`Docked with Depot Station Duna I`) or the dock-graph partner with its
mission - else the word itself when it measures wider than the cell, else nothing. The event
words are single short words (`Launch`, `Decoupled`, `Undocked`, `Docked`, `Boarded`, `EVA`,
`Broke off`, `Broke up`, `Placed`, `Switch`, and the terminal words up to `Disassembled`).

**Collapse caret.** `Mission.Collapsed` (saved as `collapsed`; a save's older per-mission
`archived` key loads into it) hides a mission's vessel, interval, chapter and partner rows;
the two-line bar stays. The toggle is a clickable caret glyph in the `#` column on line 2,
under the index number (`DrawMissionCollapseCaret`): a down caret (U+25BC) while the rows
show and a right caret (U+25B6) while they are hidden
(`MissionPresentation.MissionCollapseCaretGlyph`), hover `Collapse this mission` /
`Expand this mission`. It is a frameless Button in a label style (the click style of the
Recordings group carets and the Logistics section carets), and its hit area is the whole
`ColW_Index` cell (30 px) at least one row (22 px) tall. The draw loop reads the flag once
before the bar draws, so a click lands next frame. The Timeline GoTo cross-link QUEUES
expanding a collapsed target and applies
it on a Layout pass. Seam: `op=expand window=missions key=mission:<id>` drives it (expanded =
not collapsed); it is a NAMED-KEYS-ONLY set, so `key=all` / `key=none` skip it and its counts.
The Recordings tab's per-recording Archive (`rec.Hidden`) is a different mechanism.

Mission bar controls, with their gates:

| control | where | backend | disabled / hidden |
|---|---|---|---|
| title double-click | line 1 name cell | `CommitMissionRename` -> `MissionGroupLink.RenameMissionGroup` (`MissionStore.RenameMission` alone when the tree is not committed) | a group-name collision refuses the whole rename, Warn-only |
| `Profile` | line 1 name cell, right-aligned, column C (right of the Advanced `Warp to...`); hover `The mission's phases: orbits, burns, transfers, landings, docking and EVA, with the numbers.` (`MissionPresentation.ProfileButtonTooltip`) | `ParsekUI.OpenProfileWindowForMission` (3.7b) | never. Both modes |
| `Log` | line 2 name cell, right-aligned, column C under `Profile` (right of the Advanced loop row) | `ParsekUI.OpenStructureWindowForMission` | never. Both modes |
| `Watch` / `W*` (at the Space Center: `Rewatch`) | line 1 Interact, single width | in flight `flight.EnterWatchMode` / `ExitWatchMode`; at the Space Center the same button reads `Rewatch` and opens `Confirm: Rewatch Mission` (3.12; owner 2026-12-01 16:48Z), whose `Rewatch` asks `RewatchSession` to start (design-mission-rewatch.md 5.1, owner 2026-12-01 10:42Z: the same button renamed, no new control); in a rewatch's flight the rewatched mission's button is a plain `Watch` for its vessels, never `W*` and never a leave (owner 2026-12-01 15:34Z; design-mission-rewatch.md 12), and every other mission's is greyed `Not available while rewatching` | in flight greyed with one of two reasons (`MissionWatchDisabledReason`: `Watching only works while you are flying`, `Nothing from this mission is flying right now`); at the Space Center greyed with the rewatch entry gate's first failing reason (`RewatchDecisions.EvaluateEntry`, Rewind-to-Launch's own reason when there is no launch save); in the Tracking Station today's greyed `Watch`. Both modes |
| `Rewind` / `Forward` | line 2 Interact, single width, under Watch | `RecordingsTableUI.DrawMissionRewindForwardButton` over the mission root recording | greyed on `CanRewind` / `CanFastForward` with the store's reason; not drawn when neither applies (a button-sized rect is reserved instead, so line 2 keeps its height), and not drawn at all when the mission's root recording owns no launch save (`RecordingStore.GetRewindRecording` null), the same rule as the Recordings tab's blank Rewind cell. Both modes |
| collapse caret (down / right) | line 2 `#` cell, under the index | writes `Mission.Collapsed` | never. Both modes |
| `Warp to...` | loop grid column B, line 1 | confirm dialog, then an in-place forward jump to 15 s before the next relaunch | HIDDEN in Basic; in Advanced always drawn, greyed with the first failing reason in order (`MissionWarpToDisabledReason`): `Warping works in flight or at the Space Center`; `Turn Loop on to warp to the next launch` (on a route-bound tree `A supply route repeats this mission, not Loop`); `This mission does not repeat on a schedule yet`; `The next launch is not ahead of you` |
| `Loop` + toggle + `every` | loop row column B, line 2 | `CommitMissionLoopToggle` -> `MissionStore.SetLoopEnabled` | HIDDEN in Basic; not drawn on a route-bound tree |
| `Route` | line 2, column C width, left of `Log`: the right edge of the loop row (Advanced) or right-aligned after the summary (Basic) | `LogisticsWindowUI.RevealRoute`: opens Logistics with the route's section and row expanded and the list scrolled to it; hover `Looped by route: <name>. Shows it in the Logistics window.` (Advanced) / `Run on the schedule of route '<name>'. Shows it in the Logistics window.` (Basic) | only on a route-bound tree. Both modes |
| loop-period cell | loop row, period slot, line 2 | `CommitMissionLoopPeriod`, four states (locked / auto / manual / editing) | HIDDEN in Basic; not drawn on a route-bound tree; an open edit is DROPPED uncommitted on a Basic switch |

The rows under the bar: one row per vessel with a caret (Advanced) that opens its per-vessel
interval rows (`Kerbal X (pod x1, probe x1, crew x3)`, `after decouple: Kerbal X Probe left -
...`; Advanced only), chapter group header rows (their tri-state toggle, the `[~]` marker and
the dimming are Advanced-only), and `Docked partner:` rows naming the partner vessel and its
mission (`Docked partner: Kerbal X (mission 'Kerbal X #2') (loiter, 2h 25m - not recorded)`),
plus the foreign partner-journey rows an include pulls in (Advanced only). Every Docked
partner row carries `Go to` in the Interact column, which opens the partner's mission
(`DrawInteractGoTo` -> `ShowMissionForRecording`); a dock THIS mission recorded with another
mission's vessel draws a Docked partner row of its own (`DrawRecordedDockPartnerRow`, no
include toggle). `MissionEventDigest` is the source of the partner naming and the `Go to`
target. A vessel the player switched to mid-flight and recorded into this flight joins the
tree at a `Launch` branch point (`MissionCompositionNode.IsJoinedVessel`). When the naming pass
names it as another mission's ship (a partner flown to a dock), its row sits BESIDE the vessel
it joined at, not under it (`MissionVesselRow.IsPartner`): `Depot Station Duna I (mission
'Kerbal X #5')   Docked (Duna Supply 1)`, a blank Start event cell, its own include checkbox
over its own intervals (Advanced), and it is not counted as one of the mission's vessels. Any
other joined vessel is an ordinary child row with a blank Start event cell. Either way the
vessel it joined splits its interval rows at the switch with blank Start / End event cells
there (the interval keys are unchanged). At an undock the rows follow the physical vessel
(`MissionVesselRowBuilder.ResolveUndockSides`, the Log's own-side rule
`MissionStructureListBuilder.ResolveUndockOwnChild`): when the docked pair carried the other
mission's identity, the ship's row continues into its own post-undock leg
(`Duna Supply 1   ... Undocked (Depot Station Duna I (mission 'Kerbal X #5')) -> Orbiting`,
expanded `after undock: Depot Station Duna I (mission 'Kerbal X #5') left - (pod x1, crew x1)`)
and the partner's half is a partner row beside it
(`Depot Station Duna I (mission 'Kerbal X #5')   Undocked (Duna Supply 1) -> Orbiting`); when
the ship kept the identity, the partner's half is likewise a partner row beside it. A vessel
row's Interact `Fly` + `Seal` resolves off the recording the ship was in as it came out of its
last separation (`MissionVesselRow.InteractHeadId`), the one the rewind point lists as its slot:
after an undock the half's own new recording, on either side of it; after a decouple or a
break-up the recording that ran through it. A split partner half carries its own leg's. A double-click on one of the mission's own ship rows (both
modes; owner ruling 2026-12-04) turns its name cell into a text field that renames that SHIP:
Enter or a click elsewhere commits through the Recordings tab's own vessel name decision
(`MissionVesselNaming.ApplyRecordingRename` on the row's head recording), Escape cancels, the
mission keeps its name, and a refused rename is logged only. EVA kerbal rows and partner rows
are not renamable (a double-click there is logged Verbose and toggles as before); the row's
hover ends `Double-click to rename this ship.` on the rows that are
(`MissionPresentation.VesselRowRenameHover`). The mission summary counts the ship's vessel rows (so the ship
once) and reads its outcome off the ship's row. Rows only regroup the
composition's intervals, so every interval key names the same stretch as before; only the row
it is drawn in differs. Vessel and interval rows' single-line data cells use
`compositionCellLabel.clipping = Overflow`, so descenders are not clipped in a 22 px row.

What `MissionsLoopControls` hides in Basic: the include checkboxes, the loop grid
(`Warp to...`, `Loop`, the period cell), the summary's `Next launch T- ...` piece, the
per-vessel interval rows, the vessel caret, the foreign partner-journey rows and the
loop-selection styling (dimmed excluded vessels, the `(partial)` suffix, the chapter header's
toggle, dimming and `[~]` marker). Basic keeps the title and rename, the summary, `Profile`, `Log`,
`Watch`, `Rewind` / `Forward`, the collapse caret, `Fly` / `Seal`, `Go to`, the
chapter headers, the Docked partner rows and the `Route` button.

Pictures: `ksc-missions-missions-advanced`, `ksc-missions-basic`,
`ksc-missions-missions-collapsed-advanced` and `ksc-missions-missions-expanded-advanced`
(GUI-1, `2026-10-01_1221`, the `c1-gui` career); `bd-missions-missions-collapsed-advanced`,
`bd-missions-missions-expanded-advanced` and `bd-missions-basic` (GUI-4, `2026-10-01_2044`,
`bdock-recorded`: two missions, Docked partner rows, `Fly` / `Stash` / `Seal`, greyed `Watch`
and `Warp to...`). No picture: loop ON with a locked period, `Route`, `Forward`,
`W*`, an inline rename, `(partial)` / dimmed rows, a warned countdown.

**Recordings tab.** A pinned header row outside the scroll view (`DrawRecordingsTableHeader`),
then a body of four row kinds. Columns, left to right, with the shared header / body width
constants: merged [toggle + `#`] 58 (`ColW_Enable` 20 + `ColW_Index` 30 + 8), `Name` expand,
`Phase` 120, `Site` 80, `Launch` 110, `Duration` 85, `Status` 120, `Loop` 80,
`Period` 90, `Watch` 50 (flight only), `Rewind` 60, `Re-Fly` 90, `Archive` 95. The table uses
the house table styles: the pinned header opens with `GetTableHeaderRowStyle()` (the scrollbar
gutter is its right padding), the four row kinds with `GetTableRowStyle()`, the list area with
`GetTableBodyBoxStyle()`, and the body labels are built on `GetTableCellStyle()`
(`TableRowInsetAlignmentTests`, including a four-row-kind column-sequence gate). Every header
cell is 32 px tall. Seven headers sort (`#`, `Name`, `Phase`, `Site`, `Launch`, `Duration`,
`Status`); `SortColumn.LaunchTime` ascending is the default. The Status cell's hover leads with
where the flight ended (`Ends: ...`), an EVA's `EVA from <vessel>` (`BuildStatusPlaceTooltip`)
and `Max altitude <a>, max speed <v>` (`BuildStatusStatsTooltip`); a leaf's Status shows its
terminal word for debris too, while a folder's (`GetGroupStatus`) ignores debris.

Above the table, while the shared time-range filter is active (`DrawTimeRangeFilterIndicator`):
`Filtered: <preset>` or `Filtered: <from> - <to>`, and `Clear` (hover: it also resets the
Timeline's range sliders). Empty state: `No recordings yet.` (muted grey). A row's Status is
the house countdown while the flight is ahead (`T- 2d 4h`, amber), `T+ 5m 3s` in the palette
green while it flies, then its ending word.

Row kinds and what each blanks: GROUP HEADER (`DrawGroupTree`; Period and Re-Fly always blank),
CHAIN BLOCK and GROUPED BLOCK (`DrawRecordingBlock`; Phase, Period, Watch, Re-Fly, Archive
blank), the virtual `Unfinished Flights` group (`UI/UnfinishedFlightsGroup.cs`;
Loop, Period, Watch, Rewind, Re-Fly blank), and the RECORDING leaf (all columns). There
is no separate detail row: expansion is a caret that renders CHILD rows of the same kinds,
with box-drawing connectors and per-level indents.

Section headers (2026-12-03, `UI/RecordingsTableUI.SectionHeaders.cs`, design-mission-profile.md
4.9): inside an expanded chain or grouped block, and among a mission folder's flattened rows of
the launched vessel, the rows are grouped under the Mission Profile's sections. A header is a
text line between rows, not a row kind: the table row style, blank toggle and `#` cells, then
the header in the Name column in the bold header weight at the level its rows had, nothing in
the other columns, no tooltip, no control (`Ascent`, `Kerbin orbit - Transfer to Minmus`). The
rows of a headed group draw one tree level deeper, under their header; every other row keeps its
place, so a later sibling never reads as part of the last header. Rows, their order, their columns
and their actions do not change; a row no plan covers (debris, a recording of no mission line)
gets no header; any sort that would put one header's
rows apart (name, duration) shows none. Derived at draw time, stored nowhere.

Aggregate cells: a folder's `Duration` is the SPAN its descendants cover
(`GetGroupSpanDuration`: latest EndUT - earliest StartUT, dataless members skipped), the same
figure a chain block shows, and the folder / chain Duration sort keys use it; the Unfinished Flights row's
Duration is blank. A subfolder's LABEL drops its parent's `parent + " / "` prefix when drawn
under that parent (`FolderLabels.DisplayLabelUnderParent`), so a mission's auto subfolders read `Debris` / `Crew`. A leaf's `Period` cell
is BLANK while its Loop is off, with the loop-off reason as the blank cell's hover
(`LoopPeriodBlankCellTooltip`). A MISSION folder (a tree's auto-generated root group) draws no
block row for its tree-root vessel: that vessel's segments are its own direct child rows
(`FindRootVesselBlockIndex` / `FlattenAbsorbedBlock`), while every other vessel keeps its
block. The mission row then writes Loop to those absorbed segments WITH the auto loop range
and to its other loopable descendants WITHOUT (`SplitAbsorbedLoopWrite`). The table has no
`Group` column since 2026-12-09.

Notable control semantics in the body:

| control | backend | gate |
|---|---|---|
| per-row Enable toggle | `rec.PlaybackEnabled` | never disabled. See finding P1 |
| header select-all Enable | writes every committed recording | never; ignores the filters, and the hover says so |
| Loop toggle (row) | `rec.LoopPlayback` + `ApplyAutoLoopRange` | blank when `ShouldSuppressRowLoopUi`; greyed and write-blocked when route-bound |
| Loop toggle (header / folder) | `BulkSetLoopPlayback(..., applyAutoRange: false)`; a mission folder that absorbed its launched vessel's block writes those segments with `applyAutoRange: true` (`SplitAbsorbedLoopWrite`) | same route gate (over descendants plus absorbed segments); deliberately does NOT re-narrow the window for the rest |
| Loop toggle (chain / block) | `BulkSetLoopPlayback(..., applyAutoRange: true)` | same glyph, different semantics, by design |
| `Archive` header toggle | `GroupHierarchyStore.HideActive` | the one header toggle that writes NOTHING to a recording; it is a view filter |
| per-row Archive toggle | `rec.Hidden` + `NotifyTimelineOfArchiveChange` | a hide is REFUSED with a Warn + ScreenMessage when the row is a listed Unfinished Flight (`IsArchiveRefusedForUnfinishedFlight`); an un-hide never is |
| folder / block Archive toggle | writes every descendant `Hidden` | the same refusal when any member is a listed Unfinished Flight |
| folder header double-click | inline rename through `MissionGroupLink.RenameMissionGroup` | only a mission's root folder (`CanRenameFolder`); any other header only expands or collapses. No `G`, `S` or `X` since 2026-12-09, and recordings are never player-deletable |
| `W` / `W*` | `flight.EnterWatchMode(ri)` | `IsWatchButtonEnabled`; the column draws only in flight |
| `FF` / `R` | `ShowFastForwardConfirmation` / `ShowRewindConfirmation` | `RewindLauncher.CanFastForward` / `CanRewind`, refusal as the hover; `R` is suppressed entirely on an unfinished-flight row. SHOWN ONCE: a row under a folder / block that DREW the same target (same committed index) draws a blank cell (`IsTimeTargetShownByEnclosingRow`, `ResolveChildEnclosingTimeTargets`); Unfinished Flights resets the inherited targets, so its rows keep theirs |
| `Fly` + `Seal` | `RewindInvoker.ShowDialog` / `UnfinishedFlightSealHandler.ShowConfirmation` | `ResolveReFlyColumnAction` |

Pictures: `ksc-missions-recordings-advanced`, `ksc-missions-recordings-collapsed-advanced`,
`ksc-missions-recordings-chain-advanced` (one group folder open with one chain block expanded)
and `ksc-missions-recordings-expanded-advanced` (every folder, chain block and leaf row at
once), GUI-1 `2026-10-01_1221`; `bd-missions-recordings-collapsed-advanced` /
`-expanded-advanced`, GUI-4. No picture: Unfinished Flights, the Watch column, route-bound greyed Loop
toggles, an inline rename, the time-range filter strip.

**Group picker** (window 14): removed 2026-12-09 with the manual folders (todo
MANUAL-FOLDERS-REMOVED). The Logistics link picker, the last picker, and the shared picker look
(`UI/PickerWindowLayout.cs`) went 2027-01-01 (todo ROUTE-LINK-REMOVED). Every window opens with a
5 px gap under its title bar (`ParsekUI.WindowContentTopGapPx`, pinned by `WindowTitleGapTests`).

### 3.3 Parsek - Timeline

Purpose: every recorded flight and career event on one clock, and the only access to rewind,
fast-forward and warp-to-time - which is why its launcher is kept in Basic.

Hosts: `ParsekFlight` and `ParsekKSC`; not the Tracking Station. Input lock
`Parsek_TimelineWindow` on CAMERACONTROLS while the mouse is inside. First opened to the left of
the main window at 940 x max(600, main window height) (820 before the Funds / Science columns,
2026-12-12).

Structure, top-down (`DrawTimelineWindow`): the filter area (two or three rows, below), the From / To
sliders while `Custom` is lit, the entry scroll view with a "now" divider, the warp row, the
single-line echo strip, `Close`, the resize handle and drag. Minimum size 730 x 150
(`MinWindowWidth`): every filter row sits on one six-cell grid (`FilterRowCellWidth` over
`ComputeFilterCellWidth`, the same width for every row), the widest labels (`Recordings`,
`Strategies`, `Milestones`) fit the 93 px cell floor, and six floor cells plus margins and
chrome are 608 px; the Funds / Science columns add about 120 px to every row, so the floor is
730 and the description keeps the room it had at 610.

Filter area (`DrawFilterBar` + `DrawTimeRangeFilterBar`). Every filter button has the grid
cell's width and every row is left-aligned, so a row of fewer than six buttons leaves its
unused cells empty on the right.

- Row 1: the one-at-a-time view group `Overview` / `Details` / `Rewind/FF` / `Re-Fly` /
  `Career` (four in Sandbox).
- Row 2: the selected view's context row (`ResolveContextRow`), drawn only when the view has
  one (`ShouldDrawContextRow`). The source toggles `Recordings` / `Actions` / `Events` under
  Overview and Details; NO row under Rewind/FF and Re-Fly (the sources are forced or inert
  there, so they are hidden rather than greyed), where the time-range row moves up directly
  under row 1 and never leaves an empty line; the category buttons `Contracts` / `Strategies` / `Facilities` /
  `Milestones` / `Tech` under Career (single-select; `Career` reopens the last one used). The
  Career cell and the category set read the GAME mode, never the UI complexity mode: Career
  mode draws all five, Science draws Facilities / Milestones / Tech, Sandbox draws no Career
  cell, and a category view the loaded mode does not show falls back to one it does. In Career
  mode the `Contracts` and `Strategies` hovers end with the slot counts
  (`CareerSlotSummary.FormatSlotSentence`, free first: `Only contract rows, past and future.
  Contract slots: 4 of 7 free now (2 active, 1 reserved for later).`, `no slot limit (2
  active)` at an unlimited building, the reserved clause dropped when nothing is reserved);
  contracts read the shared `ContractSlotReservation` forecast, strategies the peak walk; the
  counts rebuild on a ledger change, a rewind or a new game minute, and only while that row
  draws. Which row draws is latched on the Layout pass (`LatchContextRow`), so a view click
  changes the row from the next frame and the Layout and Repaint passes of one frame always
  emit the same controls.
- Last row, always drawn: `Last Day` / `Last 7d` / `Last 30d` / `This Year` / `All` / `Custom`,
  exactly one lit (`ResolveLitTimeRangeButton`; `All` by default), so the range in force is
  always visible. `Custom` shows the sliders (`SetCustomRangeSelected`; switched on over a
  preset it keeps that range without the preset's name, switched off it clears to `All`); a
  slider drag lights `Custom` (`ApplyCustomSliderRange`); a preset turns `Custom` off
  (`ApplyTimeRangePreset`) and keeps its real range, also past the last recording, so Space Center
  rows stay in it. `Custom` is disabled while the data spans no range. Each slider
  prints its own value. The range is the shared time-range filter the Recordings tab also
  applies (3.2).

Row model: one row per `TimelineEntry` surviving `IsEntryVisible`; the list is built by
`TimelineBuilder.Build` from `EffectiveState.ComputeERS()` + `ComputeELS()` +
`MilestoneStore.Milestones` and sorted by UT only. **There are no sort controls** -
chronological is the only order. The one header row, above the scroll view so it stays in
sight, names the Funds / Science columns (`DrawResourceColumnHeader`, grey, right-aligned,
hovers `TimelineResourceColumns.FundsHeaderTooltip` / `ScienceHeaderTooltip`), drawn only in a
game mode that has a column. Cells: a time label as wide as the widest label the list draws (`timeColumnWidth`: the widest entry date, measured at each cell refresh, or the countdown row's `T- ...` label, measured when its text changes; owner request 2026-12-12, the window keeps its width and the event text gains the room; the now divider's label keeps its own width),
then in Career the Funds and Science cells (headers `Funds` / `Sci`; Science mode: Science only; Sandbox: neither), each
6 px after the previous cell and as wide as the widest cell the list holds or its header (`fundsColumnWidth` / `scienceColumnWidth`, measured at each cell refresh, never per frame), with 8 px before the description (14 px with no column),
right-aligned in the row's colour: what is spendable at the row's UT
(`SpendableCurve.SpendableAt`, the ledger's curve installed by every walk), in the short floored
format of `TimelineResourceColumns.FormatCompact` (`950`, `12.5k`, `1.52m`), blank while it
repeats the drawn row above except on the first row that can be read and the first row after the now
divider (`TimelineResourceColumns.ShouldPrint`; always one Label either way, so Layout and
Repaint emit the same controls; texts recomputed only when the cached timeline or a curve
object changes, `RefreshResourceCellsIfStale`), a
14 px gutter, an expanding description label, then zero or more right-aligned action buttons.
Identical visible rows at the same time (same source, type, text, colour and style, under 1 s
apart, same side of now, same recording for a recording row) draw as one row whose text ends
` (xN)` (`TimelineWindowUI.CollapseRepeatedRows` / `FormatRepeatedRowText`, draw-time only).
Row colour is one of the cached styles: grey when `!IsEffective`, dim when future, pink when
`IsCheat`, blue when `IsPlayerAction`, else green / red / white (green, red and the player-action blue are the
palette's `Green` / `Red` / `Cyan`; dim is `ParsekUI.DimTextColor`). The "now" divider is a grey `-- <date> (now)`
label (drawn with box-drawing characters) followed by a rule; its hover is
`NowDividerTooltip` (`Rows below happen on their date and hold stock controls until then.`).
Opening the window scrolls the list once so the divider shows with two rows above it
(`ResolveOpenScrollY`, measured from the drawn rows on the first Repaint after the open; the
Kerbals cross-link's own target, the start row of the clicked flight, wins over it, and later
scrolling is the player's).
Empty state: `No timeline entries.`

Row hover (`TimelineRowHoverTracker`): the description label carries a tooltip that the
single-line echo strip shows, and only the row hovered on the last Repaint gets one: the row
index whose rect held the mouse is published at the end of the Repaint pass, the text is
memoized per `TimelineEntry` and rebuilt when the row crosses now, the memo clears on every
cache rebuild, and the label stays ONE control either way. The text is
`TimelineRowHover.Compose` of three parts: the walk's not-counted reason on a grey row
(`GameAction.NotCountedReason`, runtime only, stamped at the `ContractsModule` /
`MilestonesModule` / `FundsModule` repair and purchase / `ScienceModule` tech sites that clear
`Effective` and reset with it in
`RecalculationEngine.ResetDerivedFields`); on a future row, the stock control it holds
(`ReservationExplanation.ForTimelineRow`: the click-block predicates over
`CommittedFutureIndexCache.Current`, `Holds <control> until <row date>.`; a repair row never
claims one, a part purchase reads `StockUiPartPurchase.DecideLive`, a strategy names only the
button stock shows now - Activate while inactive, Deactivate while active - from
`StrategyReservationGate.ActiveStrategyIds`); then the row kind's details (contract accept:
deadline, advance, the rewards of the first counted completion
`TimelineBuilder.FindPairedContractComplete` stamps on `TimelineEntry.PairedContractComplete`,
the snapshot agent; contract end: flight, rep / science or penalty; launch: crew from the
snapshot, `ResolveLaunchEnd` over the same launch's chain and tree, the original mission's
name). Budget: `TooltipEchoBudgetTests.TimelineRowHovers_FitTheTimelineStrip` pins each
builder's worst case; a future accept (hold plus terms) is the one composition that runs into
the marquee.

Row text for career rows: a contract row (Accept / Complete / Fail / Cancel) names the
contract - its own `ContractTitle`, else the title of the same contract's accept in the ELS
(`GameActionDisplay.BuildContractAcceptIndex`), else the humanized contract type, else
`Contract <first id block>` (an accept outside the ledger: pre-Parsek or tombstoned). A
contract fail row reads `Expired: <name>` when it lands at or after the deadline of the accept
it closes (the latest accept of that id at or before it,
`GameActionDisplay.BuildContractAcceptHistory` / `FindAcceptForOutcome`), else `Fail: <name>`:
stock reports a deadline expiry with the same `onFailed` event, and this is the ledger's own
deadline test. A facility row names the facility through
`FacilityDisplayNames.ResolveBuildingDisplayName`, so a building-level destructible id reads as
its facility (`Launchpad destroyed`). The ledger keys a destruction or repair by ONE building,
so one facility event is several rows (a Runway repair is up to ten, one per destroyed
building, at one UT); `TimelineBuilder.CompactFacilityBuildingActions` folds rows of the same
type, facility, owner and effectiveness within 1 s into one, summing the repair cost.
Destruction and repair rows come from the moment stock fires `OnKSCStructureCollapsing` /
`OnKSCStructureRepairing` (a flight-tagged collapse at its commit, a KSC repair at once), so a
repair made at the Space Center is on the Timeline. The three source toggles route rows by
`TimelineWindowUI.ResolveSourceToggle`: every recording-sourced row (crew deaths included) is
Recordings; a ledger or legacy row is Actions when `TimelineEntryDisplay.IsPlayerAction`, else
Events (milestones, contract completions and failures, earnings, recoveries, destructions).
The toggle hovers are consts pinned to that routing by `TimelineCareerNamesTests`.

Nine mutually exclusive views (`TimelineTierFilterMode`, default `Overview`; the five category
members are appended after `ReFly` so the index stays 1:1 with the seam's tab tokens). The row
predicate is the pure `IsEntryVisibleInView`, and the time range applies in every view:

| mode | row predicate | effect on the three source toggles |
|---|---|---|
| Overview | drops every `SignificanceTier.T2` row | live |
| Details | no tier drop | live |
| Rewind/FF | keeps only rows where `HasActionableRewindOrFastForwardButton` | forces Recordings on; all three HIDDEN |
| Re-Fly | keeps only rows where `HasActionableFlyOrSealButton` | same |
| Contracts ... Tech | keeps only rows whose `TimelineEntry.CareerCategory` is that category, both tiers | ignored (hidden, values kept) |

Both action views hide rows whose button would be GREYED, not merely absent. The category and
the row's subject id (`CareerSubjectId`: contract, strategy, facility, milestone or tech node
id) are stamped by `TimelineBuilder` from the LEDGER ACTION TYPE through
`TimelineCareerCategories.Classify`, never from the display type: Contracts = accept /
complete / fail / cancel, Strategies = activate / deactivate, Facilities = upgrade /
destruction / repair, Milestones = milestone credits, Tech = a `ScienceSpending` that names a
node. The strategy currency-exchange science legs share the `ScienceSpending` display bucket
and are in no category. Recording, legacy and other ledger rows (earnings, hires, builds,
recoveries, seeds) are in none either. Nothing scrolls the window to a career subject: the
career twin of `ScrollToRecording` had no production caller and was deleted with the other dead
methods (2026-11).

Row actions, each one Missions Interact pair button wide (`MissionsWindowUI.InteractPairButtonWidth`,
48 px): `W` / `W*` (flight only), `FF` (future rows), `R` (past rows), `Fly` + `Seal` on
`UnfinishedFlightSeparation` rows (`Seal` stays live when `Fly` is greyed), and `Go to` (hover
`Show this recording's mission`, greyed `This recording is not part of a mission`), which opens
the Missions tab on the recording's original mission
(`RecordingsTableUI.ShowMissionForRecording`). `Go to` is gated by
`IsVisible(UiSurface.TabMissions, ...)`, the only `IsVisible` call in the file, which hides
nothing today. FF and R are mutually exclusive on one row, so a `RecordingStart` row carries at
most W + one of FF / R + Go to. The first row after now shows its time as the house countdown
(`T- 5m 30s`) in the countdown amber; the empty state `No timeline entries.` is muted grey.

The rewind gate is five preconditions evaluated in this order, and the failing one's string
becomes both the hover and the disabled-hover echo: `Rewind already in progress`,
`No rewind save available`, `Leave the flight first, then rewind` (only while a Re-Fly records),
`Merge or discard your last flight first` (only with auto-merge off or during a Re-Fly),
`Rewind save file missing` (`RewindLauncher.CanRewind`). Precondition 2 also removes
the button, so only 1, 3, 4 and 5 are reachable as greyed states. The FF gate
(`RewindLauncher.CanFastForward`) asks neither 3 nor 4: the clock moves on in place and the flight goes on,
as at a mission's `Warp to...`. It refuses a flight that is not ahead and a kerbal on a ladder.

Warp row: a 186 px `Warp to time` button (twice the filter-cell floor) plus four 36 px
Year / Day / Hour / Minute fields; the plan comes from `WarpToTimeMath.DecideWarpPlan`, the
button is greyed while no plan is actionable or a warp is pending (`WarpToTimeDisabledReason`),
and the confirmation is a stock dialog (`WarpToTimeController`). In flight the warp NEVER
executes in place - it is deferred to the next Space Center arrival so the scene-exit merge
dialog handles the live recording first.

No archive control: recordings the Recordings tab archived (`Recording.Hidden`) never
contribute rows (`TimelineBuilder.CollectRecordingEntries` skips them), whatever that tab's
Archive header filter says. Archive and un-archive live in the Recordings tab only
(`design-ui-basic-advanced.md` section 4.4).

Pictures: `ksc-timeline-overview-advanced`, `ksc-timeline-details-advanced`,
`ksc-timeline-rewindff-advanced`, `ksc-timeline-refly-advanced` and `ksc-timeline-basic`
(GUI-1, `2026-10-01_1221`); `bd-timeline-overview-advanced`, `-overview-basic`,
`-details-advanced`, `-rewindff-advanced`, `-refly-advanced` and `-refly-minsize-advanced`
(GUI-4); the Career views `ksc-timeline-contracts-advanced`, `-milestones-advanced`,
`-tech-advanced`, `-milestones-thisyear-advanced`, `-customlastday-advanced` and
`-minwidth-advanced` (GUI-24). The Contracts view shows the grey `!IsEffective` row (the host's
duplicate contract completions). No picture: any flight-scene state (so the Watch button), `FF`,
every disabled hover.

### 3.4 Parsek - Kerbals

The row model, the status vocabulary, the sizing and the `op=expand window=kerbals` seam row
live in their own authority: **`docs/dev/design-gui-kerbals-window.md`**. In short:

Purpose: read-only. What each kerbal is doing now, and how every recorded mission a kerbal
flew ended. No reserve / unreserve / swap / clear control; its only mutations are transient
fold states. Hosts: FLIGHT and SPACECENTER; drawn in both complexity modes and not in the
Basic close set.

Two tabs, each a COLUMN TABLE sharing one inset (`ParsekUI.GetTableRowStyle` /
`GetTableBodyBoxStyle`, header text and body text aligned through `GetTableCellStyle`):

- `Roster` (seam token `roster`): `Kerbal` 210 / `Status now` 220 / `Last flight` (expands),
  grouped by slot (each stand-in a row under the kerbal whose seat he covers), plain available
  kerbals with no recorded flight behind one fold row `Available, no recorded flights (N)`.
  Statuses `Lost` / `Lost until <date>`, `Dismissed on <date>`, `Retired`, `Reserved ...`, `Stand-in for <owner>`,
  `Assigned (<vessel>)` / `On EVA`, `Available`, with the hold, the release rule or the
  re-fly remedy in the status cell's hover. Every `Last flight` cell is a Timeline cross-link.
  Empty state `No kerbals in the roster.`
- `Flights` (seam token `outcomes`): per-kerbal fold groups headed `Name [Trait] - N
  missions: ...`, one row per MISSION: `Date` 130 (the launch) / `Mission` (expands, plus
  `(flown by <stand-in>)`) / `Outcome` 110 (`Recovered` / `Lost` / `Still aboard` /
  `Outcome unknown`). A click anywhere on a row scrolls the Timeline to the mission's last
  segment. Empty state `No recorded flights with crew yet.`

Size: first opened at 760 x 400, minimum 586 x 150, two-line tooltip strip.

Pictures: `ksc-kerbals-roster-advanced` / `ksc-kerbals-outcomes-advanced` (GUI-1,
`2026-10-01_1221`); the GUI-5, GUI-6, GUI-8 and GUI-11 labels listed in the Kerbals document's
section 8.

### 3.5 Contracts and strategies (no Parsek window)

Parsek has no window of its own for contracts and strategies. Stock Mission Control and
Administration carry Parsek's reservation annotations (3.13: active counts, deadlines, accept
dates, completion labels, greyed Accept / Activate with the reason), and the Timeline's Career
view (3.3) lists every dated contract and strategy event, past and future. The slots the
committed future reserves are the last sentence of the Timeline's `Contracts` /
`Strategies` button hovers in Career mode.

### 3.6 Parsek - Logistics

Purpose: supply routes derived from flights already flown. Hosts `ParsekFlight` and
`ParsekKSC`; not the Tracking Station.

Complexity: one gate key, `UiSurface.LogisticsRouteTuning` (design-ui-basic-advanced.md 4.6),
read once per pass into `drawTuning` at the top of `DrawWindow` through
`LogisticsRoutePresentation.ShowsRouteTuning`. The header, every row and every detail block read
that one bool, so a frame's Layout and Repaint passes draw the same columns.

**Sections.** One scroll view holds, top to bottom: Active Routes, Paused Routes, the Dormant
Routes disclosure (only when a route is dormant), Candidates. Each of the three main sections
has a title bar: ONE button across the width with the caret (U+25BC expanded / U+25B6 collapsed, the
route rows' glyphs), the centred title and its count (`Active Routes (2)`, `Paused Routes (1)`,
`Candidates (3)`), in a font 2 pt over the shared section header, and a 2 px accent bar along the
bottom of the header box in the section's `ParsekUI.StatusColor` slot
(`LogisticsRoutePresentation.SectionAccent`: green Active, soft violet `#b39ddb` Paused
(`StatusColorKind.Violet`), cyan Candidates; a bar rather than a coloured title, so a section's
start stays marked when its title has scrolled away). A click folds or unfolds the section on the next frame (the queued
toggle is applied after the draw); a folded section draws only its bar; the state is per
section, session-only, all expanded by default. Folding a section drops an open interval or
rename edit on a route inside it (discarded like Escape). Between Active and Paused, and before
Candidates, a 2 px grey rule (`ParsekUI.CreateRuleLineStyle`, the Timeline's "now" rule) sits
in the middle of a doubled gap. An empty route table reads one grey sentence (`No active
routes.` / `No paused routes.`).

**Table membership.** The Paused table holds Paused routes; the Active table holds everything
else: running, held, broken, Pause-armed, and a route armed by Send while it sends (through the
countdown to its window and while its run is in flight). When that run completes, the backend's
PauseAfterCurrentCycle returns the route to Paused and the row moves with it.

**Route table** (Active and Paused share `DrawRouteSortableHeader` and `DrawRouteRow`, one sort
state). Every row is two lines tall:

| # | column | width | Basic | Advanced | value |
|---|---|---|---|---|---|
| 1 | `#` | 30 | yes | yes | display position; not sortable |
| 2 | Route | expand | yes | yes | line 1 caret + `route.Name`; line 2 grey (`MissionsWindowUI.MissionSummaryTextColor`, same font) `KSC [U+2192] Depot Station Duna I` (the U+2192 arrow, `LogisticsRoutePresentation.FromToArrow`; a multi-stop route `Depot (+2 stops)`; an unresolved endpoint names the place, never coordinates). Hover: origin and destination with coordinates. Sorts by name |
| 3 | Delivers | 200 | yes | yes | per-run manifest, amount first like every Logistics cargo text (`257.8 LiquidFuel, 315.1 Oxidizer`; wraps), then what the route loads: `200.0 LiquidFuel; picks up 154.4 LiquidFuel at B`, or alone on a pure pickup route `picks up 154.4 LiquidFuel at B` (`LogisticsDeliveryPresentation.FormatRouteCargoCell`); hover the detail block's cargo line |
| 4 | Runs | 80 | no | yes | `3` or `3, 1 held` |
| 5 | Next | 135 | yes | yes | the house countdown: amber `ParsekTimeFormat.FormatCountdown` (`T- 2d 4h`), ` (!)` when the last run was held; grey `-` when no run is scheduled (a Paused route). A Send-armed route counts down to its window, then to the arrival. Hover: the exact date |
| 6 | Status | 260 | yes | yes | ONE colour-coded word + short reason (`LogisticsRoutePresentation.ClassifyStatus`): `Delivering` green, `Scheduled` white, `Held: ...` yellow (in either table), `Paused` grey, `New` cyan, `Sending one run` / `Pausing after this run` cyan, `Broken: destination lost` / `origin lost` (a stopped route, or a running one whose last run found the end gone) / `flight missing` / `flight changed` red. Hover: one dated sentence, never the raw enum |
| 7 | Interact | measured | yes | yes | a 2x2 grid, below |

**Interact grid.** Every cell is the same width: the widest grid label (`Activate`, `Pause`,
`Cancel`, `Delivering...`, `Pausing...`, `Send`, `Go to`, `Watch`, `Watching`) measured in the skin's
pair-button style at style build, plus 2 px, never below the Missions pair half
(`LogisticsRoutePresentation.InteractPairWidth`). The column is two cells, the 4 px gap and the
two 8 px insets (`InteractColumnWidth`); its header cell is a centred `Interact` in the same
width. Each cell is exactly one button in every state.

| line | cell 1 | cell 2 |
|---|---|---|
| 1 | `Activate` (Paused table) / `Pause` (Active table) / live `Cancel` (Send-armed, before launch: `RouteOrchestrator.TryCancelSendOnce` clears the arm and returns the route to Paused with NO ledger row, so its Route History is unchanged; hover `Cancels the run before launch; nothing is spent.`) / greyed `Delivering...` (Send-armed, in flight, a run between two of its stops included since 2026-12-22; hover `Launched on <date>; arrives on <date>, then pauses again. A launched run cannot be called back.`, without the dates between two stops) / greyed `Pausing...` (Pause-armed in flight) | `Send`: live only on an unarmed Paused route; greyed with its reason otherwise (`Already running on its schedule; pause it first to send a single run`, `Already sending one run`, `Already armed: ...`, or `Stopped: <reason>. Fix or delete the route first` on a broken route) |
| 2 | `Go to`: opens the Missions tab on the mission the route repeats, through `RecordingsTableUI.ShowMissionForRecording` / `MissionsWindowUI.RevealMissionForRecording` (the spelling every window uses); greyed `The mission this route was built from no longer exists` when no recording of its source tree is effective | `Watch` (owner request 2026-12-12): follows the route's ghost with the camera, the mission Watch's behaviour over the route's backing mission (`MissionsWindowUI.ResolveRouteWatchTarget`: the first member ghost of the route's loop at a watchable body and range, near or far watch); `Watching` while the camera follows it (a press stops; SURFACE CHANGE 2027-01-01, owner, before `W*`; the other windows keep `W*`). Always drawn; greyed with its reason (`LogisticsRoutePresentation.DecideRouteWatch`): `Watching only works while you are flying` outside flight, `This route's ghost is not flying right now`, or the watch's own refusal (range, body, rewatch). Read at most every 0.25 s per route |

**Detail block** (`DrawRouteDetail`, the route's basic information). Basic: the next run
(`Next launch window on <date>; arrives <duration> later.`, the first line since 2026-12-30), then
`Delivers each run: <manifest> to <destination>.` (a route that picks cargo up names every
stop's cargo in visit order instead, a stop's pickup before its delivery: `Picks up each run:
154.4 LiquidFuel at B.`, `Picks up each run: 154.4 LiquidFuel at B, then delivers 200.0
LiquidFuel to A.`; `FormatRouteCargoLine`), the cargo rows (since 2026-12-27, `DrawCargoRows` over
`UI/RouteCargoPresentation.cs`, cached with the legibility: per delivering stop the resources by name,
then the part types, `[x] LiquidFuel 200.0` and `[x] 2x EVA Science Kit   Slots: - 1 +`; with more than
one delivering stop a line `At <stop>:` leads each stop's rows. Tick hover `Ticked: each run delivers
this. Untick to leave it out.`; Slots hover, on the label and on the number, `Inventory slots this part may fill at the
destination. Runs stop adding it when it fills this many.`; `-` greys at one slot, `+` at 99, both while the
item is left out, each with its reason; everything greys in a Mission Rewatch), the dated hold (`Last run held on <date>: <clause>.`,
yellow; the date is `Route.LastHoldUT`, the LAST check, so it names the last held run, never
when the hold began; a short of a resource, or of room for it, that sits in a closed tank names the tank
while it is closed, `origin's LiquidFuel is in a closed tank ('FL-T400 Fuel Tank') - delivers when you open
it`, `RouteOrchestrator.ClosedTanks.cs`; a moved station or base says how far off it is; both 2026-12-29; under a moved station's hold two lines name its expected orbit and the one now, 2027-01-01) and partial-delivery lines, the capacity line (room in closed tanks is given apart since 2026-12-29) and `Re-scan for endpoint`
of a broken route, `Last delivered on <date>: ... Delivered so far: ...` (from the route's
RouteCargoDelivered rows in the route event log; routes write no ledger rows since 0.10.6, and
the cost/run line went with route money), `Built from mission 'X'.` and the round-trip note
when linked, and since 2027-01-01 in both modes (before, Advanced only) the `Runs every:` and `Priority:`
steppers. `Runs every:` on a fixed time holds a text field with the time between two runs (game time, every
non-zero y d h m s part, centred; type `30m`, `2h` or `1d 6h`: Enter or a click elsewhere takes it, rounded up to whole runs,
Escape drops it; it holds only digits, those units, spaces and a dot, a text that is not a time, such as `90`, leaves the
old one, and the field has the line's hover, which says the form) and after `+` the note `(fastest: 2h)`, the length of one run, by which a press moves the time. On
transfer windows the value is `window`, `2nd window`, `3rd window`, and the note the usual time between runs,
`(about 4y 84d)`, `, at times only after ...` when some gaps are much longer. On a list of launch windows the value stays
`window` and a raised setting reads as the least time between runs, `(about 1d, at least 4h 0m apart)`. The hover says what
a press does. While a Send makes its one run the line is greyed with its reason. Both steppers are one fixed
grid: the same 90 px label column, 24 px `-` / `+` buttons in the same button style, and one value cell measured once
with the block's label style from the widest value (`99th window`, `99y 425d 5h 59m 59s`;
`LogisticsRoutePresentation.StepperValueCellWidth`),
so both `-` buttons share a column and both `+` buttons another whatever the values; both rows
take one height, a slot-button line's (`StepperRowHeight`), whether or not the block's slot
column reaches them, and the line above them keeps the same distance (`GapAboveSteppers`); a `-` at its
floor (the fastest time / -99) is greyed with its reason on hover. Priority reads `+1` / `0` / `-1`,
the higher number the more important route, and its label's hover says what the number does at a shared depot. Advanced adds `Flights used:` (the vessels, named as
the Missions tab names them: one number per vessel, `Name`, `Name [2]`, two legs of one vessel
listed once) and the manual-looping clause after
`Built from mission 'X'.`. The route's runs are the Route History's, not the block's.

The block has its own Interact column under the row's: every detail line ends in one slot cell
of the column's width (`DrawDetailSlotCell`), and the first lines carry full-width singles
(two grid cells and the gap), owner layout 2026-12-12: `Rename` and `Delete` side by side at
the grid's pair width (line 1; Delete's confirm dialog `Confirm: Delete Route`), `Warp to next...` (line 2,
both modes, owner request and place 2027-01-01), `Log` (line 3,
the route's Route History window, 3.7; it moved here from the row's grid, where Watch took its
cell), `Trim...` (line 4, both modes, owner ruling 2026-12-12: directly under Log; opens the
Route Trim window's trim form, 3.7c; hover `Choose which part of the recorded flight this route
repeats.`, greyed with its reason unless the route is Paused with no run under way, not dormant
and its mission still there), `Add docked modules` (line 5, both modes; `Update parts` until
2026-12-12), and in Advanced
`Unlink` (line 6) on a route an older save linked; every later line keeps a same-width space. A block
short of lines for its buttons gets one information line (`Delivered so far: ...` or `Not run
yet.`); a block still short after it draws bare button lines. While a route is renamed, its
name field leads the block without taking a slot and Rename greys with its reason.

`Warp to next...` (`DrawRouteWarpToNextButton`, state `LogisticsRoutePresentation.DecideRouteWarp`)
warps the game to 5 s before the route's next run starts and is back at 1x there
(`RouteRunWarp`; rules in `parsek-logistics-supply-routes-design.md` section 8). Hover `Warps to 5
seconds before this route's next run starts, then back to 1x. Press again to stop.`, plus ` The last
run was held back, see Status.` on a route whose last run was. While it warps: `Stop warp`, hover `Stops
the warp to this route's next run`. Greyed, in this order: a Mission Rewatch; `The route cannot run
now, see Status` (broken); `The route is paused: Activate it or Send one run first`; `The route
pauses after this run, so no next run is planned`; `The start of the next run is not known yet`; stock's own
refusal (`No time warp while your ship is in the atmosphere`, accelerates, moves over the ground, is about to
crash, a kerbal on a ladder); `An alarm is about to ring`, `Your ship's next maneuver is too close`, `Your
ship is too close to air or ground to warp`, `Your ship's path is not known far enough ahead to warp`;
`The next run starts in a few seconds`. Screen messages: `Warping to the next run of <route>, in
<span>`; `Warp stopped: your ship's maneuver is in <span>`, `... your ship meets air or ground in <span>`,
`... your ship's path is not known further ahead`, `... the route has no next run any more`, `... KSP allows no time
warp right now` (or stock's own message); at an alarm the message every Parsek jump has.

`Add docked modules` (owner ruling 2026-10-07, renamed from `Update parts` 2026-12-12) re-captures every endpoint's current parts
(`RouteEndpointPartAdoption.AdoptCurrentParts`): from then on, what is docked to the origin
and to each stop at the press counts as that endpoint's own, so a module docked to a station
after the route was made gets cargo (the endpoint part scope otherwise admits only the parts the
route recorded; `parsek-logistics-supply-routes-design.md` section 7.1). Each endpoint takes
only the docked craft with fewer parts than its own (everything behind one docking port is one
craft): a lander stop parked at a station leaves the larger station out and keeps its own
parts, and a module as big as the station, or bigger, is left out too. Another stop of the
route is never taken, nor the route's transport while it is the craft that flew the recorded
run. Hover (owner wording 2026-12-12): `Updates the depot configuration: modules now docked to
the origin or a stop get cargo too. Undock visiting ships first!` (the size rule stays in this
section, not in the hover: the owner asked for a short hover), plus `Last updated on <date>.` once the route has been updated (from the ~1 Hz
legibility cache). It greys, with `A run is under way; add modules after it has delivered` on
hover, while a run's cargo is still to be written (`LogisticsRoutePresentation.IsRunInFlight`:
a self-timer run in transit or pending delivery, or a multi-stop loop cycle that has fired some
stops but not all, Paused included, since Send finishes that cycle and Activate resets it);
every status is otherwise live. A press opens `Confirm: Update depot configuration` (owner
request 2026-12-12, 3.12), which lists what the press would change from a dry run that stores
nothing (`RouteEndpointPartAdoption.PreviewCurrentParts`, the same resolution, decision and
before / after scope reads), per endpoint that changes and, when more than one does, in total:

```
Update the depot configuration of 'Fuel run'?

Fuel Rover 1: +2 parts
  LiquidFuel +360, Oxidizer +440, inventory +2 slots +600 L

Stop 2: not found

Smaller docked ships are added too: undock visiting ships first.
```

(`RouteEndpointPartAdoption.FormatConfirmBody`; a change with no storage reads `no storage`, an
endpoint not read reads `not found` or `skipped, ...`.) Its buttons are `Update` (refused in a
rewatch; re-reads the route and its in-flight gate, then presses again, so the world at that
moment is applied) and `Cancel`. A press that moves no part but would store a different
adoption (`AdoptionResult.AdoptionsChanged`: an entry added, replaced or pruned, the adoption
time ignored; e.g. an endpoint with no recorded set, whose scope already used the whole vessel)
keeps `Update` / `Cancel`, its body the question, `No storage changes now; Update records the
modules docked now as the depot configuration, so ships docked later stay out.`, the endpoints
not updated and the hint. When nothing would change or be stored the body opens `Nothing would
change: no new modules are docked.` (`... no endpoint could be updated.` when none could) and
the one button is `Close`. `Update` posts one screen message (3.14) and draws no outcome line. The message compares the parts the endpoint part scope used before the
press (each endpoint's earlier adoption, else its recorded set, over the vessel as it is now)
with the parts it uses after, summed over the origin and every stop: `Depot configuration updated
for '<route>': +2 parts (Oxidizer +440, LiquidFuel +360, inventory +2 slots +600 L)` (parts
added and removed, the resource capacity those parts carry, largest change first, at most three
then `+N more`, and the inventory slots and volume limit in litres), `Depot configuration
recorded for '<route>' (no storage change)` when it stored a different adoption but moved no
part, or `Depot configuration for '<route>' is unchanged` (`: no endpoint vessel could be read`
when none resolved). The owner asked
for the notice on every press, so the unchanged message is an owner override of the no-op rule
for this button. A press that changed the parts the endpoints use also writes a Route History
row (3.7); a press that only recorded the adoption writes none. The log
carries the `Endpoint part adoption:` Info line with the per-endpoint part counts and left-out
craft sizes, and the `Depot configuration change:` Info line with the totals and each endpoint's
`+added/-removed`; the hover keeps its date. It shows in Basic because it changes which parts
take cargo, not when a route runs (4.6 of `design-ui-basic-advanced.md`).

**Candidates table** (on the route grid): `#` 30; Route, expanding, two lines in the route
rows' styles (the caret + the name Create would give: the source mission's name, numbered
`Name [2]`, `[3]` against every stored route's name, first free number, or `Route: KSC
[U+2192] Duna` when the mission has no name; `RouteCreationService.ResolveDefaultName`,
cached with the row's other text on the ~1 Hz candidate refresh; over the grey `KSC [U+2192] Depot` line through
the same `FormatFromTo` arrow: the origin in the route rows' short form, the dock endpoint's
live vessel name or its place, never coordinates; hover `From KSC to Depot Mun
(surface) 1.00,2.00.`, cut with `...` to the strip); `Would deliver` 260 (wraps; the manifest, then `; picks up ... at
<place>` for a run that loads cargo, or that alone for a pure pickup run; no cost, since
supply routes carry no money); `Transit` 150 (read-only, the run without the docked time the route leaves out; hover `How long
one run takes, from launch to undock.`); since 2026-12-22 a candidate only a part of which can be a
route hovers `Only part of this flight can be a route. Create route opens with that part ticked.` on
`Would deliver` and `How long one run of that part of the flight takes.` on `Transit`; Interact, the route tables' measured column under the
shared centred `Interact` header cell (`DrawInteractHeaderCell`): line 1 `Create route`, line 2
`Dismiss`, each a single as wide as two grid cells and the gap (the detail block's 100 px
singles), exactly two buttons on every row. The from/to text and the Would deliver text are
cached per candidate on the ~1 Hz refresh, and the candidate list, the near-miss list and its
groups refresh on a Layout pass only, so a frame's Layout and Repaint draw the same controls.
Empty state: `No supply runs to offer yet. Fly a cargo run that docks, transfers cargo and
undocks, then finish the mission.`, or, when the near-miss list below has rows, `No supply runs
to offer yet. The list below shows why your finished missions cannot become routes; open a reason
to see them.` (`CandidatesEmptyStateText`). The expanded candidate is the cost line and `Built from
mission 'X'.`. `Create route` opens the Route Trim window's create form (3.7c; it replaced the
`Create Supply Route?` confirm on 2026-12-12), which names the stops as the candidate row does
(a depot by its live vessel name, else its place, never coordinates), lists resources amount
first (`97.6 LiquidFuel`) and stored parts by their title (`EVA Parachute x2`, the internal name
when PartLoader knows no title).

Below the table, `Missions that cannot become routes yet (N)` (collapsed by default) draws ONE
line per reason (`LogisticsNearMissPresentation.Group`): a caret, the short reason, the count
and a preview of names up to 60 characters, `Did not end with an undocking (18): Kerbal X,
Kerbal X [2], Duna Supply 1 ...`, largest group first; the hover is `Missions: ` and every name, cut
with `, +N more` to the strip. A name is the mission's current name (else the launch name), and
a repeated one is numbered `Name`, `Name [2]` across the whole list. A group opens (key `nearmiss:group:<status>`, collapsed by default) to one row per
mission with its own `Dismiss` in the Interact column. Above the rows the full reason sentence
shows once only when every mission shares it AND it says more than the short reason
(`LogisticsNearMissPresentation.ReasonAddsToShort`: advice or a count; `The route is not valid
because the flight did not end with an undocking.` (a flight that never docked, or that was
still docked when it ended) and the unidentified-vessel clause only restate
theirs and are left out). A group whose missions carry different details (amounts) shows each
row as `Name - <sentence>`, its hover the sentence cut with `...` to the strip. Dismiss acts on the one mission on its row; there is no dismiss-all. `Hidden
missions (N)` lists each dismissed mission (numbered the same way) with `Restore` in the
Interact column (one Interact single wide, like `Dismiss`); the Dormant Routes rows' `Delete`
sits the same way.

Hold clauses in the Status cell, its hover and the detail block name a stored part by its
title, through the resolver the Route History's held rows use
(`StructureListWindowUI.ResolvePartTitle`).

`MinWindowWidth` is 1410 in both modes, so a mode switch never resizes the window.

Pictures: GUI-3 (`ib-logistics-collapsed-advanced`, `ib-logistics-expanded-advanced`,
`ib-logistics-basic`), GUI-1 (`ksc-logistics-advanced`,
`ksc-logistics-basic`, `ksc-logistics-nearmiss-advanced`), GUI-13 (populated candidates),
GUI-20..23 (the hold states), GUI-26 (the create dialog).

### 3.7 Parsek - Log and Parsek - Route History (the log-table window)

One class, `UI/StructureListWindowUI.cs`, in two instances owned by `ParsekUI`, each with its
own window id (`WindowIdKey` / `RouteHistoryWindowIdKey`), rect, input lock and open state, so
the two can be open at once. Neither persists its rect across scenes; the Route History first
opens 40 px right of and below where the Mission Log first opens (`DefaultWindowRect`), so the
two never open stacked. Both are read-only, have
no complexity gate, are drawn by `ParsekUI.DrawStructureWindowIfOpen` and release their locks in
`ParsekUI.Cleanup`. The frame both instances draw in is `UI/TableWindowChrome.cs`, one per
instance: first-open placement, the resize clamp, the opaque UI-scaled window keyed by the window
id key, the position log, the camera input lock while the pointer is over the window, and the
footer (hover strip, full-width `Close`, resize handle, drag). The window keeps its open state,
its body (the table) and its strip height (it builds the `TooltipEchoBox` it hands the chrome).

| instance | title | opened by | rows | Time cell | empty state | seam token |
|---|---|---|---|---|---|---|
| Mission Log | `Parsek - Log: <mission>` (bare `Parsek - Log` untargeted) | the Missions tab `Log` (`OpenForMission`) | one per mission event (`MissionStructureListBuilder`) | first row the date, later rows `T+h:mm:ss` since it (`T+2y 371d h:mm:ss` past a day or a year) | `This mission has no recorded flight.` | `structure` (`op=target mission=`) |
| Route History | `Parsek - Route History: <route>` | a route's Interact `Log` (`ParsekUI.OpenRouteHistoryWindow` -> `OpenForRoute`) | one per row of the route's event log (`RouteEventLog`, `RouteHistoryBuilder`; a run a rewind retired is absent) | every row its own date | `No runs yet.` | `routehistory` (`op=target route=`) |

Columns: `Time` 130, `Event` expand, `Location` 185, `Vessel` 160, plus a reserved scrollbar
gutter; first-open width 900. ONE dark body box holds the pinned header row and the
forced-vertical-bar scroll view of rows; the row labels are the shared table cell style with the
vertical padding dropped. A long Event cell is shortened and carried whole as its tooltip, read
in the single-line hover strip above `Close`. Empty state, the same in both instances: the
table keeps its column headers over one muted-grey body row (`This mission has no recorded
flight.` / `No runs yet.`), then the hover strip and `Close` at the bottom.

Mission Log rows: `Launch`, one `Staged: N pieces (<part title> xK, ...)` per recorded
separation, `Decoupled (<piece>)` / `Docked (<partner>)` / `Undocked (<piece>)` naming the other
vessel (another mission's vessel as `X (mission 'Y')`), and `End: <terminal word>`. Vessel names
follow the Missions rows (`MissionVesselNaming`, `Kerbal X [2]`). A Dock / Undock row's Vessel
column is this mission's own ship and its label the other side, also when KSP kept the docked
pair under the other mission's identity (`Undocked (Depot (mission 'Kerbal X #3'))` on
`Deliverer Mun 1`). Between them, one row per player part action
(`MissionStructureList.PartActions.cs`): `Deployed` / `Retracted` / `Broken`, `Gear deployed`,
`Bay opened`, `Lights on`, `Parachute deployed` / `cut`, `Engine running <time>` (one row per burn, close
burns of one engine grouped under a caret, `design-mission-profile.md` 2.6), `Started` /
`Stopped` (converters, drills), `Jetpack out`, `Wheel broken` / `repaired`, each `(<part title>
xK)` for the parts that changed in the same moment; `Experiment: <title> (<situation>)` for each
experiment run (recorded from 1.0.4 on, part event `ScienceExperimentRun`); and `Science
recovered|transmitted (<titles>) +N` from the effective ledger's science rows of the mission's
recordings. Science data rows (`MissionStructureList.ScienceData.cs`, recorded from 1.0.4 on,
`Recording.ScienceDataMoves`; only changes to what a vessel or kerbal holds, never a move between
parts of one vessel): `Data taken by <kerbal>`, `Data stored in <part>`, `Data moved to <part>`
(from another vessel), `Data sent by <transmitter>`, `Data processed in <lab>`, `Data lost with
<part>`, `Duplicate data thrown away`, `Data discarded`, `Data returned to <part>`, `Experiment:
<title> (<situation>), data in <part>` (a mod's runs straight into a container, one row per moment and
holder), `Data went with
<part>` (a split carried it onto another recorded vessel, named in the hover) and `Data added to
<part>`, each `(<titles>, <situation>)` for the subjects of one moment with the source in the
hover (the situation names its body when the Location column does not: `in space high over the
Mun`); and `Data aboard: <titles> (<holder>)` at the end of a vessel that was not recovered,
destroyed, docked or boarded, read from its end snapshot (every flight). Flag rows
(`MissionStructureList.Flags.cs`, `Recording.FlagEvents`): `Flag planted: <flag name>` (`Flag
planted` for a flag with no name) for each flag a kerbal of the mission planted, the kerbal in
the Vessel column and the flag's body as its Location (no biome is recorded with a flag); a plant
seen on two recordings of the tree is one row. Not shown: throttle, RCS, jetpack thrust, heat glow, robotic motion (the recorder
cannot tell a moved hinge from a turning rover wheel), parts destroyed, and the recorder's own
start seeds, restatements, end close-outs and engine flicker (an off-on gap up to 5 s, an on-off
blip up to 0.5 s). Location: `<body> orbit` for an
orbital ending, else body and biome where recorded, else the body, else `-`; an action or
payout row reads the body its recording's trajectory was at then. It rebuilds while
open when the mission's include set, its name, the committed recordings or the ledger move (a
Layout-only change signature).

Route History rows (N is the run's position in dispatch order):

| route event (`RouteEventLog`; ledger rows until 0.10.6) | Event | Location / Vessel |
|---|---|---|
| RouteDispatched | `Run N: Sent`, or `Run N: Sent once` for a run armed by Send, plus the cargo the launch took from an origin vessel: `, cost 257.8 LiquidFuel, 315.1 Oxidizer` (`RouteHistoryBuilder.SentCostSuffix`); a Space Center launch is free and shows no cost | the origin (`KSC` / `-`) |
| RouteCargoPickedUp | `Run N: Picked up <amounts>` (`(the source was short)` when it was) | the pickup stop's place and vessel |
| RouteCargoDelivered | `Run N: Delivered <amounts>` (`40.0 of 150.0 LiquidFuel (110.0 did not fit)` when short); the row that finishes a run | the stop's place and vessel |
| RouteHeld | `Held: <reason>`, the Logistics window's hold sentence without its live-route advice (`- delivers when ...`, `- use Re-scan ...`, `- each run looks again ...`, `- create the route again ...`, `- it may have moved ...`): `Held: origin is short 108.8 LiquidFuel`, `Held: destination has no room for LiquidFuel`, `Held: ships on the way will fill the destination's room for LiquidFuel` (since 2026-12-24; Status cell `LiquidFuel on the way`), `Held: Depot B is short 20.0 Ore`, `Held: destination has no free inventory slot for stored part 'EVA Science Kit'` (stored parts by title, `StructureListWindowUI.ResolvePartTitle`; a linked-route wait names the partner's current name from the stored partner id, `RouteHistoryBuilder.HeldDetailForDisplay`); no run number; plain `Held` when the row's kind did not read back (`LogisticsHoldPresentation.DescribeHoldForHistory` / `FormatHistoryHeldRow`) | the origin for an origin-cargo hold (an old save's funds hold reads `-`); a pickup source hold names that source's vessel (live name first); `-` otherwise |
| RoutePaused | `Paused` (a player Pause), `Paused after the run` (delivered, partly delivered, or delivered on a replayed crossing), `Paused after a held run`, `Stopped: flight missing` / `flight changed` | `-` |
| RouteResumed | `Activated` (player), `Resumed` (automatic) | `-` |
| RouteEndpointLost | `Stopped: destination lost` / `origin lost` | `-` |
| RouteDepotConfigurationUpdated | `Depot configuration updated: +2 parts, -0 parts; LiquidFuel +360, Oxidizer +440; inventory +2 slots +600 L` (`RouteDepotConfigurationChange.FormatHistoryRow`): an `Add docked modules` press that changed the parts the route's endpoints use (3.6), with both part counts always, every resource capacity change in ordinal order, and the inventory clause only when slots or volume moved; an unchanged press (or one that only recorded the adoption, storage unchanged) writes no row. It is a player-setting row, not a timeline event: no in-session load retires it (rewind, Re-Fly start, F9, revert, Discard Re-fly), as the adoption it describes stays on the in-memory route, and it is no evidence of route activity for the load reconcile; a cold load reads both from the save (`RouteEventRetire.IsPlayerSettingRow`) | `-` |
| RouteTrimmed | `Trimmed: now runs from <from> to <to>` (`RouteHistoryBuilder.TrimmedLabel`), the start and end named at the trim (6.8 of the logistics design) | `-` |

Amounts read amount first in every row (`150.0 LiquidFuel, 40.0 Oxidizer`, resources in ordinal
order, then `N stored part(s)`), as the Sent cost, a short delivery and the Logistics window's
cargo text do. A Held row is written once per hold
episode and reason (logistics design section 6.7): a route held for a year on one reason shows
one row, a reason change (origin short, then destination full) a second, and the next `Sent`,
`Paused`, `Activated` or `Stopped` row ends the episode; nothing marks the release.

Debit rows (origin cargo) are not shown as rows; each is folded into the Sent row of its own
run (same `RouteCycleId`, so interleaved runs never borrow each other's cost), and a debit with
no Sent row adds nothing. Cargo shows only for a debit taken from an origin vessel (the row
carries its pid). A Space Center launch writes no debit row and shows no cost: supply routes
carry no money (todo LOGISTICS-WITHOUT-MONEY). The debit comes from the same route event log as
the rows, so a run a rewind retired leaves with its cost. The event log carries a UT on every
row, so each pickup and each delivery has its own time; no extra field is stored. It rebuilds
while open when the route event log's version or the route's name move (`RouteHistorySignature`,
read on Layout passes only). When its route no
longer exists (deleted, or removed by a rewind) it closes and logs `Route History window closed: route=...
no longer exists`. A Send taken back with Cancel before launch writes no route event, so it adds
no row here.

Pictures: Mission Log `ib-structure-route-log-advanced` (the Mun route's source mission) and
`ib-structure-mission-advanced` (GUI-3); Route History `ib-routehistory-advanced` (GUI-3, the
Mun route; this fixture's routes carry no runs of their own, so it shows the empty state).

### 3.7b Parsek - Profile (the Mission Profile window)

`UI/MissionProfileWindowUI.cs`, one instance owned by `ParsekUI` (`IMissionProfileWindow`),
opened by a mission's `Profile` button (`ParsekUI.OpenProfileWindowForMission` ->
`OpenForMission`); reopening it from another mission retargets it. Its frame is the Log's
(`LogTableWindowFrame`: rect seed, resize, scaled draw, position log `MissionProfile`, input lock
`Parsek_MissionProfileWindow`); it first opens 80 px right of and below where the Mission Log
first opens, 1160 x 640, floor 480 x 160. Read-only, no complexity gate (both modes), drawn by
`ParsekUI.DrawStructureWindowIfOpen` after the two Log instances, released in `ParsekUI.Cleanup`,
not in the Basic close set. Design: `docs/dev/design-mission-profile.md` sections 2 and 10.2.

Columns: `Time` 130 (the launch date on the first line row, `T+2y 371d h:mm:ss` after, years and
days only once reached), `Element` expand
(depth indent, then a caret on phases and vessel lines, then the label; the Summary block,
the line headers and each line's main phases bold), `Location` 150, `Duration` 80, `Spent` 80 (in the house orange
`StatusColorKind.Orange` #ff9940 when it holds a figure, the `~` estimate included), `Left` 80
(an `Orbit / result` column stood last until 2026-12-21; its text is in the hover). Rows are `MissionProfileBuilder.BuildProfile`'s: the Summary block, then
one vessel line per vessel with its phases and events. Every cell carries the row's hover
sentence, read in the single-line strip above `Close`. Carets: `Collapse this element.` /
`Expand this element.`; collapse state lives in the window per mission, cleared on open. Empty
state: one muted row `This mission has no recorded flight.` under the headers. It rebuilds on a
Layout pass when the committed recordings, the supersede rows, the mission's name or include set
or the display names move, and closes when its tree is gone (`Profile window closed: tree=...
no longer exists`).

Rewatch extension (2026-12-02, design-mission-profile.md 6.1, design-mission-rewatch.md 13): in a
Mission Rewatch of this window's mission only, a first column headed `Warp to...` (wide enough for the header and the
`>>>` / `1x` buttons, at least `ColW_JumpMin` 64) carries one button per moment row: `>>>` ahead of the clock (`Warp to this moment (arrives 5 s before it)` / `... 30 s
before it`), `1x` on the running jump's row (`Warping here now. Press to stop the warp`; label centred, `x` until 2026-12-10), a greyed
`>>>` behind the clock (`Already passed. Time only moves forward in a rewatch`) or on the current
row, the deepest greyed moment of the watched line (`The mission is at this moment now`, its element bold and green), all greyed `Not available now` while
the rewatch enters or ends. The rewatch's F key toggles the window on the rewatched mission, and in
the visit it draws even with the main window closed (`ParsekUI.DrawMissionProfileWindowIfOpen`).

### 3.7c Parsek - Trim Route / Create Route (the Route Trim window)

`UI/RouteTrimWindowUI.cs`, one instance owned by `ParsekUI` (`IRouteTrimWindow`), in the Log's
frame (`LogTableWindowFrame`: position log `RouteTrim`, input lock `Parsek_RouteTrimWindow`;
first opens 120 px right of and below the Mission Log, 980 x 400, floor 684 x 240), drawn by
`ParsekUI.DrawStructureWindowIfOpen` after the Profile, released in `ParsekUI.Cleanup`, not in
the Basic close set (both modes), closed by Esc (row `route-trim`). Owner rulings 2026-12-12,
plan `docs/dev/done/plans/plan-route-loop-start-choice.md` 2.7. Two forms:

| form | title | opened by | buttons |
|---|---|---|---|
| trim | `Parsek - Trim Route: <route>` | a route's `Trim...` (3.6) | `Apply` (`RouteTrimService.Apply`; closes, no screen message; a refusal shows in the window), `Cancel` |
| create | `Parsek - Create Route: <default name>` | a candidate's `Create Route` (replaced the `Create Supply Route?` confirm) | `Create Paused`, `Create and Activate`, `Cancel` |

Buttons: the create form's three are 160 wide (`RouteTrimWindowUI.ButtonWidth`); the trim form's
`Apply` and `Cancel` are each as wide as `Create Paused` and `Create and Activate` together with
the gap between them (`TrimFormButtonWidth`: 2 x 160 plus the button skin's facing margin). The width floor is that
row: 14 px window inset per side + two 324 px buttons + the two 4 px margins the flexible space
keeps between them = 684 (`RouteTrimWindowUI.MinWindowWidth`), so a narrow drag never clips Cancel.

Columns: `Use` 44 (a tick box), `Section` expand, `Starts` 150 (the section's date), `Takes` 90,
`Cargo` 320. One row per section of the recorded flight, the legs named by what they do where
they arrive (owner ruling R15, 2026-12-13): the launch leg (`Launch from KSC, load by docking at
<stop>`), each leg between stops (`Deliver by docking at <stop>`, `Deliver and load by docking at
<stop>`, `... by grappling <vessel>` for a claw), a mining stretch (`Load by mining on <body>`),
each with a tick box; and grey lines with no box (an empty Use cell): the docked time at a stop a
leg leaves again (`Docked at <stop>`, Cargo `waiting time`, or `waiting time, kept` when the route plays the recorded wait in full; `Start depot: <stop>` / `gives <cargo>
each run` above the first ticked leg of a stop start that can start a route) and the time from the last dock on (`Docked at
<stop>, then undocked`, Cargo `a run ends when it has delivered and undocked`; SURFACE CHANGE 2027-01-01, before `After docking at <stop>` /
`always left out: a route ends at its last dock`). A create form starts with every leg ticked (a flight that
qualifies only in part: with that part ticked); a trim form with the route's
current trim. Under the rows: `Now: ...`
(trim form), then `After trim: ...` / `Route: ...` (origin -> destination, one run's time without the docked time it leaves out, the docked time it keeps inside its real span, and the time between two runs, `Runs about every 2y 57d.`) or the selection's refusal, then at most one amber warning (a
delivery the trim drops, said by the cut that drops it, after the ghost note of a mining start; else `The route keeps the recorded wait at <stop> (<time>).`), then a muted hint, the hover strip
(the other windows' `TooltipEchoBox`, one line, always drawn, empty while nothing is hovered) and
the buttons. An invalid selection, or (trim form) one equal to the current trim, greys the
confirm buttons with the reason as their hover. The window closes itself when a trim form's
route is deleted, goes dormant, leaves Paused or starts a run, when a create form's tree is
gone, and on a scene change. Rewatch: every tick and confirm refuses through the edit lock.

### 3.7d Parsek - Space Race (the board of a multiplayer game)

`UI/SpaceRaceWindowUI.cs`, one instance owned by `ParsekUI` (`ISpaceRaceWindow`), on
`TableWindowChrome` (position log `SpaceRace`, input lock `Parsek_SpaceRaceWindow`; first opens 40 px
right of and below the main window's edge, 1100 x 640, floor 640 x 300), drawn by both scene hosts after the
log-table windows, closed by Esc (row `space-race`), remembered by the window layout like the others.
It is there while `RaceGate.IsRaceActive` holds and a race session is open, and closes itself when
not. Owner rulings 2026-11-14 (the window) and 2026-12-29 (the look), design
`docs/dev/design-competitive-multiplayer.md` 7.13.

**The look.** Since 2026-12-29 it is that of every other Parsek window (owner: "Space Race window should use the same UI style as all
other Parsek windows"): the same background, buttons, switches and font; until then it wore a copy of stock's dialog skin.
Headers and rows stand on a darker panel (60 percent black): on the window's own grey the green and blue players cannot be read
(second look in the game, 2026-12-23).

Top to bottom:

| part | what it shows |
|---|---|
| top line, the tabs | `Ranking`, `Timeline`, `Milestones`, `Statistics`, `Records`, 88 px each; each tab opens at its own top, `Timeline` on the own day |
| under it | one sentence of what the tab shows, its last sentences left out without room: `The day each player first did it. The filled cell was the earliest.` Hover: the whole of it, on Milestones with `41 milestones still open.` |
| every tab, the columns | dark gray, the window's light gray between them: four players' in the order of the Ranking, a free one `Free place` in a paler gray. Beside a name `you`, `not scoring`, `files changed`, `other settings`; in a second line when a column has no room |
| top line, the game | the game's name, `<name> - Test game` for a test game; like the players' names it stands as typed, `<` and `>` included, for this window reads no rich text. At the right the real time left, `12d 4h left`, for a game with an end date; then `Ended`, and `Final` once the final score is worked out. Its hover gives the end in this PC's time: `Ends 10 Jan 2027, 22:00, your time.` |
| Ranking, the result (only with a final score) | `Ana wins with 14 points.`, `Joint winners: Ana and Carol, 9.50 points each.` or `Nobody has points.`, with `So far Ana leads with 14 points.` in its place while somebody has not synced since the end, and three buttons: `What next...` (the dialog at the end of a stage, section 8), `Final score` (the window opens on it) and `Current score`, which show the one or the other below. After a later stage `Bob wins this stage with 115 points. Whole game: Ana leads with 191 points.` |
| Ranking, the stages (from the first finished one on) | `Whole game: Ana leads, 191 points`, then `To 31 Jan 2027: Ana won, 122 points` for each; the hover names the others' points, a click shows the board as it was then |
| Ranking | the line `The earliest date is 1st and gets all points. 2nd gets 75%, 3rd 50%, 4th 25%.`, then four columns, the players by points and `Free place`. Head: `1. Bob`, `you`, the points, a bar of the leader's points; `KSC B, 135 m`; `flown to day 64` (`you are on day 61`, `nothing flown yet`; behind it `, not scoring`, `, files changed` or `, other settings`); `synced today`, `synced 9 days ago`, `nothing synced yet`, own `in your folder`. Then each world with its points (a click folds it for all) and its milestones: name, day (columns of 210 px on), place, points in a box, full for a 1st place. A date without points has `0 points` in the place of both, one after the end `after the end` in the place of the day and the `1st`. A date after the own day is tinted |
| Ranking, the strip | from 330 px of height on, not after the end: `Fly on and get these` and `Rewind and be 1st in these`, three lines each and `4 more in Milestones` |
| Timeline | the names, then one row per game day with anything in it, in two shades by turns: `Flea 2 launch`, `Hopper 13 +2 3 launches`, milestones with place and points; `flown to day 64` where a column ends; the line `You are on day 61. The others have already flown what is below.`, and below it another tint. Over 60 lines: headings `101-200` with launches and points, only the own one open |
| `Launches` (Timeline) | a switch at the right of the sentence that hides the launches and the ships' names |
| Milestones, first column of the header | where there are any, `12 parts do not count`: the installed parts of the editor's tabs with other values than in the game (in a game made before 2026-12-30 also those outside its part sets). Its hover gives the titles of the first ten: `Installed here, and a flight with one gets 0 points: LV-X2 Engine, Mk5 Pod and 10 more.` |
| Milestones, a rival's name | the label of a switch that shows or hides that rival's flights (from the next scene on; greyed with a reason while race writes are held) |
| Milestones, the table | every first of the ladder under its world's name, then the ones without points, one cell per player, and what the first is worth. A world nobody has been to is under `12 more worlds`, folded |
| Statistics, the table | `Flights`, `Explored`, `Fleet`, `Supply`, open: a number per player, `5 of 16` where there is a most, a gray `0`, and no cell marked |
| Records, the table | `Records held`, then folded headings with how many of their records each player holds (gray, empty for none): `Speed`, `Distance`, `Ships`, `Explored`, `Supply: most in one flight`, `Landings`, `Instruments`, `Hall of shame`; below a thin line the worlds. A record: the holder's cell filled, `Mountaineer, day 60` at the left, the value at the right in bold. One that does not count `does not count, 4,030 m`, one by an older rule in gray |
| hover strip | two lines (`TooltipEchoBox`), then `Close` |

A narrow column leaves out what the hover says too: the first places, the time of day, then the day, never the words.

In the two tables of numbers every row says on the strip who did what: `Kerbin, highest peak: Bob, 4,030 m, with Mountaineer on day 60. Ana 2,210 m,
Cora 1,160 m. The highest ground that ...`, over the row's name what it is first, and `Nobody yet.` for an empty one. A cell with a hover of its own:
`Bob has another version of Parsek, which does not count this.`, `Your flights are still being counted.`, and the reason a record does not count.

In flight the window shows the board as the last visit to the Space Center (or the Tracking Station or an
editor) worked it out, with this player's own flight once it is committed: nothing of a rival comes in
during a flight. Before the first one it says `Nothing
to show yet. The points are worked out when you are at the Space Center.`, and when the race's own file does
not read, `The rules of this game could not be read, so there is nothing to show.`

A cell reads `day 31`, with the time of day (`day 31, 2:14:05`) when another player's date in the row
is on the same day; the player's other dates there are in the hover. The date that holds the first
stands in black on the player's color, and in white on a pale one when the first is shared. A date that does not
count is grey and reads `0 points, day 31`. One first synced after the end reads `after the end, day 31`. All else is in the hover:
nothing synced proves it, flown with a cheat, debug or test tool or while the player's KSP was not the game's (`0 points: flown with
changed gravity.`), parts that do not count (`0 points: flown with parts outside this game's list: mod.engine.`, `0 points: flown with
parts with changed values: fuelTank.`), after a mark on the whole save (`0 points: after research under another tech tree on day 15.`, or
`after a debug action outside a flight`), a docking not in orbit; in a game with "No retakes" flown after the player's game had seen a
rival's, or not to be checked for that; and without a loss of points: from a newer Parsek, at a planet this game lacks, synced
before the end but here more than an hour after it. The parts are named as far as the strip holds them, the rest is a count; a flight's
list holds the four earliest parts, so a full one ends with `or more`.

The hover of a player's name says when they shared last and names what differs (SURFACE CHANGE
2026-12-23, multiplayer R6-05): `Other difficulty settings: reentry heat, CommNet. Other mods: MechJeb2 added, FAR
missing, Parsek other version.`, and a count for what does not fit. Before them `Parsek's test tools ran in this
game.` where they did (multiplayer R3E-15). First of all, because they decide points (multiplayer R6-12), `Nothing scores
from day 15 on: research under another tech tree.` and `Has another tech tree, changed part values.` After these it says what is known of their
shared files (multiplayer R6-06): `Files in Ana's folder were changed: one is not what it was. What was synced before that
still counts.` (or `there are two versions of one sync, as from two PCs`, `the newest ones are gone`, `they do not fit
together`), `Got another version of Bogdan's files than you did.` and `Plays with a newer Parsek: update yours to see
everything.`; and last `Parts you do not have: ...`, up to ten names. A player whose shares are all refused reads
`Nothing usable synced yet.`

The hover of a date says all of it in words, with the time of day to the second and why a date counts or not. For
a rival's date it adds the ship (`Ship: Mun Bird.`) and how to see that flight: `It flies on day 30.`, `Flying now: look for it on the
map.` (`Flying now: in a flight, look for it on the map.` at the Space Center), or `Rewind, or rewatch
one of your flights from day 30, to see it.`; nothing while that rival's flights are hidden. In the first two tabs the hover names the milestone, the
same milestone is lit in every column, and on a date still ahead it ends with `Click to warp your own game to that
day.`; a cell of the Milestones tab is not a button. What does not fit the strip's 277 characters is left out, the least useful first.

A name too long for its column ends in dots. (SURFACE CHANGE 2026-12-23, after the first pictures: 900
instead of 760 wide, the table's columns under their headers, black on the holder's color, a solid
background, a title in stock's own color.) `RACE-9` checks on the 37 sample boards that no text is cut
and no column is off its header.

The words are `UI/SpaceRaceText.cs`, the numbers `RaceCore/RaceBoardPresentation.cs`, the show or hide
choice `RaceCore/RaceShow.cs` (kept in this PC's `local.cfg`). Only rows in view are drawn: a rival's
file can hold thousands of dates. The columns, the days, the gathering and the folding are plain rules without Unity,
`RaceCore/RaceRanking.cs`, `RaceCore/RaceTimeline.cs` and, for the three tables, `UI/SpaceRaceTable.cs`; they are worked out again when the board or the own day changes.
Pictures: GUI-4 takes `mock-spacerace-*-advanced`, 37 sample boards from the state gallery (`UI/Gallery/GuiMockSpaceRaceStates.cs`), at its next flight.

### 3.8 Parsek - Settings

Purpose: the nine settings that still have a control and the complexity toggle itself. Five
sections drawn top to bottom in one pass, a sixth in a running multiplayer game; no tabs. A scroll view
only while the whole window would be taller than the screen (below).

Hosts: `ParsekFlight`, `ParsekKSC`. `UiSurface.MainButtonSettings` is visible in both modes by
design - it hosts the mode toggle. First opened to the right of the main window at 280 px wide;
it has no resize handle, and its height is fitted to its content on first open and on every
mode change (`SettingsWindowUI.RequestHeightRemeasure`, `design-ui-basic-advanced.md` 7.2).
Without an active game it draws `Settings unavailable (no active game).` and `Close`.

When the measured height is more than `ParsekUiScale.ScaledScreenHeight`, the sections move into a
vertical scroll view and the window stands 10 px from the top and bottom of the screen; the help strip,
`Defaults` and `Close` stay below it, always in view. The scroll bar widens the window, so the sections
keep their width and nothing wraps differently (`SettingsWindowPresentation.AdvanceScroll`, decided on
Layout passes only). A mode switch draws one frame without it, to measure the other mode.

| # | section | gate | controls |
|---|---|---|---|
| 1 | Interface | always | `Basic` / `Advanced` pressed toggles of one fixed equal width (`SettingsWindowPresentation.OptionCellWidth`; `Advanced` hover `Adds loops and the Recordings tab (ghosts on/off).`) plus the hint `Basic hides power-user windows. Advanced is the full UI.`; neither option is ever greyed |
| 2 | Ghosts | always | `Ghost audio` label (85 px), a 0..1 slider and a 35 px percent label |
| 3 | Multiplayer (since 2026-12-23) | `RaceGate.IsRaceActive`, no `UiSurface` key; both modes (`UI/SettingsRaceSection.cs`) | The player on one line, 42 high (since 2026-12-29): a photograph of a kerbal in his suit (`RaceSuitPictures`; left out where none could be taken), the player color as a bar of the same height, the name in bold, and `Change player` (greyed without a folder), which opens `Your Name, Color and Suit`. `Shared folder:` with `Change folder` below the first button, both as wide as Basic / Advanced; the end of its path, up to 71 characters of it in the hover, or `No shared folder is set.` With a folder, one line on the sharing (`Synced 3 minutes ago.`, `Receiving: 120 of 900 files are here.`, `The folder is not there now. Everything goes out when it is back.`, `Sharing begins in the next scene.` after another folder was named, or what else it waits for: `RaceSettingsText.Sync`). `Sync now` stands under it only while that line asks for the press: two computers write the player's files, or the save is a copy. Above it a second line only for a folder with a problem that a page of the setup dialog found, or without a folder what the player misses, the greyed `Change player` included (`RaceSettingsText.Status`). While a rewatch runs the buttons are greyed with `Not available while rewatching`. The folder is never read while drawing |
| 4 | Looping | `SettingsSectionLooping` | `Auto-launch every` label, a 45 px value field, a 40 px unit button |
| 5 | Recorder Sample Density | `SettingsSectionSampleDensity` | `Low` / `Medium` / `High` pressed toggles of one fixed equal width, plus a summary label |
| 6 | Diagnostics | `SettingsSectionDiagnostics` | six toggles (` Verbose logging`, ` Ghost render tracing (Warning: huge logs)`, ` Map/TS render tracing (Warning: huge logs)`, ` Ledger apply tracing (Warning: huge logs)`, ` Render probe` (since 2026-12-03, `docs/dev/design-render-probe.md`), ` Write readable .txt recording copies`), `In-Game Test Runner`, `Run Diagnostics Report`, and the `Rewind points on disk: <size> (<n> files)` readout whose hover carries the live / crashed / stable / concluded counts |

Footer: the two-line tooltip echo strip, then `Defaults` (resets the values in
`SettingsWindowPresentation.BuildDefaults`, the Advanced-only ones included, never the
interface mode) and `Close`. Each hidden section's trailing gap lives INSIDE its gate, so
Basic shows no double gap. In Basic the window's click-away commit for the auto-launch field is
replaced by dropping an open edit, since the Looping section is not drawn.

Persistence: the interface mode, ghost audio, sample density, verbose logging, the
three tracers and the readable copies are install-wide (`ParsekSettingsPersistence`,
`GameData/Parsek/PluginData/settings.cfg`; the audio slider is written once per finished drag);
only the auto-launch period is per save. The readable copies default OFF for players, and the
harness settings baseline stamps them ON for every automation run.

Settings with no control: `autoRecordOnLaunch` / `autoRecordOnEva` /
`autoRecordOnFirstModificationAfterSwitch` and `autoMerge` are hidden fields clamped `true` on
load and `forceFaithfulLoopPlayback` is clamped `false`, unless an automation env hook is armed
(`ParsekScenario.OnLoad`); landing-body alignment is the compile-time
`ParsekSettings.LandingBodyAlignmentMode` (Loose).

Pictures: `ksc-settings-advanced` and `ksc-settings-basic` (GUI-1, `2026-10-01_1221`); the
difference between them is exactly the three Basic-hidden sections. No picture: the
null-settings fallback, a greyed `Basic`, a mid-edit auto-launch field.

### 3.9 Real Spawn Control

Purpose: warp to the moment a craft near the player becomes real, and still be beside it ("Warp to
Real"; rules: flight recorder design 14.6). FLIGHT only, both modes. Title `Parsek - Real Spawn Control`; first opened 750 wide and as
tall as its rows need (`SpawnControlPresentation.FirstOpenHeight`: 184 px of chrome plus 57 px
a row, so 241 for one row, capped at 400), minimum 350 x 150.

Above the table one line says what a Warp needs (`SpawnControlPresentation.ConditionsText`): `To warp to a
craft's spawn, come within 100 m of it and slow to under 1 m/s relative to it.`

Columns (`UI/SpawnControlUI.cs`, header `DrawSpawnColumnHeader`): `Craft` expand, `Dist` 60
(`129 m`), `Speed` 70 (`0.1 m/s`, `-` before a second sample), `Spawns` 90 (the house
countdown in the countdown amber), `Spawn date` 110 (the exact date, `KSPUtil.PrintDateCompact`
with the time, e.g. `Y1, D06, 14:05`), `Status` 70 (one word, its reason on hover) and
`Actions` 100 (one `Warp` button). Five headers sort, each on its own key: `Craft`, `Dist`,
`Speed`, `Spawns` and `Status`; `Spawn date` shows the same moment as `Spawns` and is a plain
header, and so is `Actions`. The default sort is `Dist` ascending; `Status` sorts the warpable
rows first (Ready, Leaves, Too fast, Leaving, Passed, Too far, Never) and soonest first within one word. ONE
dark body box holds the pinned header row and the scroll view of rows
(`DrawSpawnCandidateTable`), and the row labels use the shared table cell style
(`ParsekUI.GetTableCellStyle`). The row model is one `NearbySpawnCandidate` wrapped by the pure
`SpawnCandidateRowPresentation` (`UI/SpawnControlPresentation.cs`, `BuildRowPresentation`).

Both time cells show the moment the row's `Warp` acts on (`SelectiveSpawnUI.EffectiveWarpUT`):
the moment it becomes real for a craft that stays (for a station that later flights use, the end of
the last of them), the departure for a craft that leaves its orbit first, `-` for one that never becomes
real. The
`Spawns` sort and `Warp to Next Spawn` read the same value, so a row sorts where its button goes.

Status words (`SpawnCandidateStatus`), in priority order, with the hover each carries:

| word | colour | Warp | hover |
|---|---|---|---|
| `Never` | plain | greyed | why it never becomes real (`NeverRealReasonText`), e.g. `It is recovered later, so it never becomes real` or `A replay of a looped mission or supply route never becomes real` |
| `Too far` | plain | greyed | `Warp needs you within 100 m; it is 140 m away` |
| `Too fast` | plain | greyed | `Warp needs less than 1 m/s relative speed; it is passing at 8.1 m/s` |
| `Leaves` | countdown amber | live | `Leaves on <date> for Mun; it does not spawn here`; the Warp hover is `Warps to just before <craft> leaves on <date>; it does not spawn here.` The line under the row, which other live rows do not have: `Warp goes to its departure for a new orbit; follow it there to warp to its spawn` |
| `Leaving` | orange | greyed | `Leaving now for Mun; it does not spawn here` |
| `Ready` | green | live | `Close and slow enough to warp; it becomes real on <date>`; the Warp hover is `Warps to <date>, when <craft> becomes real.` |
| `Passed` | plain | greyed | `Its spawn time, <date>, has passed` |

A greyed `Warp` carries its row's reason (the Status reason, or the refused move of a `Ready` or
`Leaves` row) through `DisabledHoverEcho`, and the same words stand in a grey line under the row. A
`Ready` Warp can still end without a vessel: a refusal seen ahead of time makes the row `Never`
(`GhostPlaybackLogic.IsNearbySpawnCandidateEligible`, which includes a latched terminal-orbit
refusal and an exhausted load), and a refusal found only at spawn time is told once, after the
Warp, by `SpawnWarpOutcomeWatch` (`<craft> did not spawn: <reason>.` or `<craft> has not
spawned yet: <reason>.`; a spawn that works keeps the spawner's `has appeared!` and adds
nothing). The departure
destination is words, never a raw value (`SelectiveSpawnUI.FormatDepartureDestination` over
`DepartureKind`): `for Mun` (another body), `for a new orbit` (same body), `for orbit` and `for another place` (from the ground), `to land on Kerbin`
(Landed or Splashed terminal), whose body is the one the flight ended on
(`ShipDepartureFinder.TerminalSurfaceBody`: terminal position, endpoint body, last point).

Which craft are listed: every ship's ghost drawn within `ParsekFlight.NearbySpawnRadius` (200 m) and at
most `MaxListRelativeSpeed` (20 m/s) from the player (`SelectiveSpawnUI.IsListedCandidate`), stand-ins of
waiting ships and further copies of a loop included, debris left out. A `Warp` needs `SpawnWarpRadius` (100 m)
and `MaxRelativeSpeed` (1 m/s). The proximity scan samples speed out to `NearbySpawnTrackRadius` (1000 m), so a
ghost that closes in is listed with its speed already known. Each row's outcome is one verbose line when it
changes (`Nearby ghost: ...`: the drawn recording, the one that spawns, or the reason). The main window's
`Real Spawn Control (N)` counts the same list.

Footer: the single-line tooltip echo strip, then `Warp to Next Spawn` (expands; greyed when no
listed craft can be warped to, with the hover `No craft here can be warped to right now; its row says
why.`, or the camera drone's reason; else its hover, `Warps to when <craft> becomes real, in 56s.` or
`Warps to just before <craft> leaves in 2m 0s; it does not spawn here.`, is handed to
the strip explicitly, because the button draws below it; a jump that loses other ships names them in
this hover and in a row's Warp hover, SURFACE CHANGE 2026-12-30) and `Close` (132 px), the resize
handle and drag.

Self-close: `ResolveAutoCloseReason(inFlight, hasFlight, candidateCount)` shuts the window on
its FIRST draw when any of `not-in-flight` / `flight-null` / `zero-candidates` fires. The empty
table shape (headers over one grey `No nearby craft to spawn.` row) is therefore unreachable
(todo `GUI-STATE-COVERAGE-RESIDUE-2026-09-21`).

Pictures: `rsc-spawncontrol-before-warp` (RSC-1, one `Ready` row at the first-open size). GUI-6's
host lists no row (it runs under a watch), and that lane asserts the window's self-close.

### 3.10 Gloops Flight Recorder

Deleted 2026-10-05 (owner decision), with its launcher, its `UiSurface` key, its seam verbs and
window token, its screen messages and the ghost-only recording flag. Parsek has no manual
ghost-only recorder (Gloops is planned as a separate mod,
`docs/dev/gloops-recorder-design.md`). The section number is kept so the
references elsewhere in this file keep their meaning.

### 3.11 The two Test Runner windows

They share a row model, status icons, colours, category labels and `Run` / `Run+` / play
semantics (both call into `InGameTests/TestRunnerPresentation.cs` and the same
`InGameTestRunner` API). Top row: `Run All`, `Run All + Isolated` (hover: runs batch-safe plus
`[isolated]` FLIGHT tests, quickloading a baseline after each destructive test), `Reset` (hover:
clears the table AND the per-scene history the results file uses) - all three greyed while a
run is going - and `Cancel` (live only while running). Then a summary label
(`idle | 1 passed  0 failed  0 skipped  (624 total)`). Two row kinds, no columns, no sort keys
(categories are ordinal-sorted): a category header `"{arrow} {category} ({passed}/{total})"`
plus `Run` 40 and `Run+` 44, and a test row with a 20 px status icon, an expanding name label
with `[isolated]` / `[single]` / `(NNNms)` suffixes, and a 24 px play button - followed by an
ALWAYS-rendered error row that collapses to `Height(0)` when empty, because a conditional
begin / end would desync the Layout / Repaint control count. Both windows are first opened at
440 x 600 with a 320 x 600 minimum and a two-line tooltip strip.

| difference | global (Ctrl+Shift+T) | Settings-launched |
|---|---|---|
| search / filter bar | absent | present: `Search:` (48 px), a text field and a 24 px `x` clear button; an empty filter result reads `No categories or tests match "<query>".` |
| footer labels | two: `Results file auto-updates after each run. Multi-scene runs accumulate.` and `Ctrl+Shift+T to toggle from any scene` | two: the same `Results file auto-updates ...` line, then `Ctrl+Shift+T opens a separate runner window, in any scene` |
| window host | raw `GUILayout.Window` at a FIXED screen position (20, 60) | `ClickThruBlocker`, anchored beside the main window |
| input lock | CAMERACONTROLS + six editor types + `KSC_ALL`, taken while the mouse is inside | CAMERACONTROLS only |
| open-flag accessor | `IsOpenForTesting` + `WindowRectForTesting`, reached through this MonoBehaviour's OWN singleton `Instance` rather than through `ParsekUI` | `IsOpen` + `WindowRectForTesting` |
| complexity | never gated; draws in every scene but LOADING | launcher lives inside the Basic-hidden Diagnostics section, and the Basic close set shuts an open instance |
| extra responsibility | hosts the M-A3 autorun hooks (`UpdateAutorun`, `FireAutorun`, the multi-category driver) | none |

IDLE MEANS EVERY CATEGORY EXPANDED for both, because each seeds its fold set from its own
discovery at lazy init; a full idle runner is the largest dump in the census. The measured
difference between the two windows is exactly 3 nodes at every comparable state - the
`Search:` label, the text field and the `x` button the global window does not draw.

Seam routes, all automation-only, all writing state a click already writes:

- `testrunnerglobal` is its own window-table row. It is the only row besides `main` exempt from
  the hidden-host settle refusal (`TestCommandUiAction.WindowDrawsOutsideHostShowUi`), because
  its draw is in its own `OnGUI` outside both scene hosts' `showUI` gate.
- `op=expand key=category:<name>` drives either window's fold set through ONE key prefix
  (`TestCommandUiState`), one set per window, with `window=` saying which.
- `op=run window=<runner> category=<name>` runs one in-game test category through THAT WINDOW'S
  OWN `InGameTestRunner` - the category header `Run` button's body, `ResetCategory` then
  `RunCategory` (`ParsekTestCommandAddon.UiRun`). It is NOT the `RunTests` verb: each runner
  window constructs its own runner with its own reflection discovery, so a `RunTests` batch
  drives a THIRD runner and leaves both windows' tables reading "not run". That runner is also
  read by the addon's safe-point gate (`IsBatchRunning` /
  `CommandRunnerIsRunningForGating`).

Pictures: `ksc-testrunner-advanced` (GUI-1); `cek-testrunner-idle-advanced`,
`-collapsed-advanced`, `-category-advanced`, `-results-advanced` and
`cek-testrunnerglobal-idle-advanced`, `-collapsed-advanced`, `-category-advanced` (GUI-12,
`career-earned-ksc`). No picture: a FAILED row (the red error row that expands out of its
`Height(0)` collapse), the `Run+` isolated path, and either window MID-RUN.

### 3.12 Dialogs (25)

All are stock `PopupDialog` / `MultiOptionDialog` on `HighLogic.UISkin`, so all are invisible
to `DumpGuiTree` (PNG only). The population is the 24 production dialogs below, raised from 23
spawn sites (`PopupDialog.SpawnPopupDialog(` outside `InGameTests/` and `TestCommands/`; the
Tracking Station ghost popup and the flight map ghost marker menu share the one in
`Controllers/GhostMarkerPopup.cs`, each passing its own `MultiOptionDialog`), plus the in-game
test runner's `Parsek Test Isolation` dialog (`ParsekTestRestoreDegraded`, one `OK`, spawned in
`InGameTests/InGameTestRunner.cs`). `Confirm: Re-Fly` pins an explicit 420 px width
(`RewindInvoker.AdvisoryDialogWidth`); the no-width constructor inherits KSP's 300 px default;
the three cursor-anchored ghost menus size themselves.

Draw order (2026-12-01, todo PARSEK-DIALOG-BEHIND-WINDOWS): IMGUI always paints over uGUI, so
a Parsek window overlapping one of these dialogs used to hide it. While a Parsek-named dialog
stands, the Parsek windows and the Watching box are not drawn (`Controllers/ParsekDialogGate.cs`,
read by `ParsekFlight.OnGUI` and `ParsekKSC.OnGUI`); they stay open and return when it closes.
The three cursor ghost menus are exempt and leave the windows drawn.

| dialog title | popup name | spawn site | trigger | buttons |
|---|---|---|---|---|
| `Confirm: Merge to Timeline` / `Confirm: Commit to Timeline` (post-transition) | `MergeDialog.DialogName` | `MergeDialog` (post-transition show) | a pending tree surviving into FLIGHT (`ParsekFlight` finalization; the deferred non-FLIGHT coroutine was retired 2026-11-06, GUI-D5) | 2 or 3: the merge label, `Merge & Seal` for a not-yet-sealable Re-Fly attempt, `Discard` |
| `Confirm: Merge to Timeline` / `Re-Fly attempt - leaving flight` (pre-transition) | `MergeDialog.DialogName` | `MergeDialog` (pre-transition show) | the `HighLogic.LoadScene` prefix blocking a flight exit (`SceneExitInterceptor`); never a rewind's own Space Center load, which resolves as auto-merge, and under auto-merge never a main-menu exit or a switch-segment session with no live tree, and never a stock Quit without saving outside a Re-Fly (2026-11-01) | 1 (journal active), 2 or 3 |
| `Pending switch-segment recording` | - | `MergeDialog.ShowPreSwitchDecisionDialog` | `MapContextMenuOptions.FocusObject.OnSelect` prefix, cases A, B and C (`Patches/MapFocusObjectOnSelectPatch.cs`), only with auto-merge off (an automation hook) or while a Re-Fly session or merge journal is live; otherwise `TryAutoResolvePreSwitch` presses the button itself (2026-10-24) | 2: `Merge`, `Discard`. No Cancel by design; Esc is defeated by a re-spawn |
| `Revert during Re-Fly` | - | `ReFlyRevertDialog` | `RevertInterceptor.Prefix` on stock Revert while a Re-Fly marker lives | 2 (journal active) or 3: `Retry from Rewind Point`, `Discard Re-Fly`, `Continue Flying` |
| `Action Blocked` | `ParsekResourceBlock` | `CommittedActionDialog` | the stock-control click-blocks (3.13) | 1: `OK` |
| `Confirm: Re-Fly` | `ParsekRewindInvoke` | `RewindInvoker` | the Recordings-table, Missions-tab and Timeline `Fly` buttons | 2: `Fly`, `Cancel` |
| `Save failed` | `ParsekSceneExitSaveFailed` | `SceneExitInterceptor` | a throwing `SaveGame` on a flight -> main-menu exit | 1: `OK` |
| ghost icon context menu (title = vessel name) | `ParsekGhostIconMenu` | `Patches/GhostVesselLoadPatch.cs` | left-click on a ghost orbit node in map view | 3: `Focus`, `Set As Target`, one dynamic third (2 while the camera drone is the active vessel, in a far watch or a Mission Rewatch flight: no `Set As Target`; 2 on a rival's ghost: no `Watch`). SURFACE CHANGE 2026-12-31: when the same click also opens stock's Add Maneuver menu (the icon lies on the player's orbit line), both take presses and this menu stands below the stock one (`Patches/MapMenuPairPatch.cs`, for the marker menu too) |
| `Ghost` (Tracking Station popup) | `ParsekTrackingStationGhostMenu` | `ParsekTrackingStation` (spawned through `GhostMarkerPopup.Show`) | left-click on a ghost's map icon or Parsek marker (`UpdateSelectedGhostPopup`); a list row click only selects and focuses | 1: `Warp to Spawn` or a duration-suffixed label, greyed when nothing can spawn (a looped replay always). The text above it ends with `Lost on the way: ...` when the jump loses other ships |
| flight map ghost marker menu (title = ghost name; owner ruling 2026-11-29) | `ParsekFlightGhostMarkerMenu` | `ParsekFlightMapMarkers.GhostMenu.cs` (spawned through `GhostMarkerPopup.Show`) | left-click on a Parsek-drawn ghost marker (no map ProtoVessel) in map view; closes on an outside press, Escape, the pause menu, the map closing, a scene change, the marker going away or its committed slot shifting | 1: the map Watch entry (`Watch`, `Stop Watching`, `Watch (Inactive)`, `Refresh Watch`), greyed with the far-watch reason as its hover |
| `Confirm: Seal Unfinished Flight` | - | `UnfinishedFlightSealHandler` | any `Seal` button | 2: `Seal Permanently`, `Cancel` |
| `Confirm: Warp to Time` | `ParsekWarpToTimeConfirm` | `WarpToTimeController` | the Timeline `Warp to time` button | 2: `Warp`, `Cancel` |
| `Confirm: Rewind` | `ParsekRewindConfirm` | `RecordingsTableUI.ShowRewindConfirmation` | `R` / `Rewind` on a row, folder, block or mission | 2: `Rewind`, `Cancel` |
| `Confirm: Fast-Forward` | `ParsekFastForwardConfirm` | `RecordingsTableUI.ShowFastForwardConfirmation` | `FF` / `Forward` on a row, folder, block or mission | 2: `Fast-Forward`, `Cancel` |
| `Confirm: Warp to Launch` | `ParsekMissionWarpToWindowConfirm` | `MissionsWindowUI.ShowMissionWarpToWindowConfirmation` | an enabled mission `Warp to...` | 2: `Warp`, `Cancel` |
| `Confirm: Rewatch Mission` (owner ruling 2026-12-01) | `ParsekMissionRewatchConfirm` | `MissionsWindowUI.ShowMissionRewatchConfirmation` | an enabled mission `Rewatch` at the Space Center (never the seam's `Rewatch op=start`, which presses past it) | 2: `Rewatch` (reads the entry gate again, then queues the start), `Cancel` |
| `Confirm: Leave Rewatch` (owner request 2026-12-03; the only way out since owner ruling 2026-12-09) | `ParsekRewatchLeaveConfirm` | `RewatchLeaveConfirmDialog.Show` (from `FarWatchPauseMenuPatch.ShowLeaveRewatchConfirmation`) | the pause menu's Space Center, Tracking Station, Main Menu or scenario Quit in a rewatch visit | 2: `Leave` (reads the visit again, then starts the leave the button used to start at once), `Cancel` |
| `Teleport and leave the Parsek timeline?` (owner request 2026-12-08) | `ParsekCheatTeleportConfirm` | `CheatTeleportTestMode.ShowConfirmDialog` | a player's Set Orbit, Set Position or Rendezvous in the Alt+F12 cheat menu, or the console `/rendezvous`, in a Parsek game on the timeline (`docs/dev/design-teleport-test-mode.md`) | 2: `Teleport` (reads the refusal gates again, writes the return save, reloads it off the timeline, replays the teleport), `Cancel` |
| `Confirm: Delete Route` | `ParsekLogisticsDeleteRouteConfirm` | `LogisticsWindowUI` | Delete on an Active or Paused route | 2: `Delete`, `Cancel` |
| `Confirm: Delete Dormant Route` | `ParsekLogisticsDeleteDormantRouteConfirm` | `LogisticsWindowUI` | Delete in the Dormant disclosure | 2: `Delete`, `Cancel` |
| `Confirm: Update depot configuration` (owner request 2026-12-12) | `ParsekLogisticsUpdatePartsConfirm` | `LogisticsWindowUI.SpawnUpdatePartsConfirmation` | `Add docked modules` on a route (3.6); the body lists what the press would change from a dry run that stores nothing | 2: `Update` (refused in a rewatch; re-reads the route and its in-flight gate, then presses again), `Cancel`; 1: `Close` when nothing would change or be stored |
| `Start New Game` (stock's own title; owner ruling 2026-12-22) | `ParsekRaceSetupStartNew` | `RaceSetupDialog.Show` (host `Controllers/ParsekRaceMenu.cs`) | Start New in the main menu | the choice Singleplayer / Multiplayer (no label beside it, owner 2026-12-29) with a picture box, then `Cancel`, `Next`; Escape cancels |
| the race setup dialog: `Multiplayer`, `New Multiplayer Game (1/3)`, `(2/3)` and `(3/3)`, `Join a Multiplayer Game (1/2)` and `(2/2)`, `Continue a Multiplayer Game` (owner rulings 2026-11-14, 2026-12-22) | `ParsekRaceSetupMultiplayer`, `ParsekRaceSetupCreateGame`, `ParsekRaceSetupCreateMods`, `ParsekRaceSetupCreateRules`, `ParsekRaceSetupJoinFolder`, `ParsekRaceSetupJoinSeat`, `ParsekRaceSetupContinue` | the same `RaceSetupDialog.Show` | `Next` with Multiplayer picked; `Create a game`, `Join a game` and the `Next` of each; `Continue a game` | `Create a game`, `Join a game`, `Continue a game`, `Back`, `Cancel`; new game 1/3: how to connect and how a first is won (since 2026-12-26), names, type of game with stock's icons and texts, end date, shared folder with `Check`, stock's difficulty panel in the page's place (its `Allow other Launchsites` is the only switch for them since 2026-12-29; ours stood on 3/3), `Back`, `Cancel`, `Next`; 2/3 (since 2026-12-24): `Parts that score:` with what the ticks do and a tick per part set (on 3/3 until 2026-12-29), `Gameplay mods:`, a plain row per gameplay mod of this KSP in a scrolling list (checkboxes until 2026-12-29), how to play without one, which mods are never listed, `Players who differ:` with the choice `Only players with exactly these mods can play` (picked at first since 2026-12-29) or `Others can play too, but do not score`, `Back`, `Cancel`, `Next`; 3/3: `Your color:` (four tiles: a bar in the color and its name) and `Your suit:` (four tiles: a photograph of a kerbal in the suit, taken in the main menu from stock's suit window models, and the suit's name; one row for both until 2026-12-29; a color block where no photograph could be taken), `No retakes`, `Back`, `Cancel`, `Create`; join 1/2: the same two texts, shared folder with `Check` and how many players it found, `Back`, `Cancel`, `Next`; 2/2: the game's rules, your name, the same two rows (a taken color is greyed and says `<name> has it`), `Check again`, `Join anyway` while files are still arriving, notes on whether this KSP will score with its gameplay mods, on part sets, retakes and mods, `Back`, `Cancel`, `Join`; the list of multiplayer saves (name, player and game type or one note, last played and last shared; a save that cannot be opened is greyed with its reason; opens with the last played one that has no note picked), `Back`, `Cancel`, `Load` |
| `Play without scoring?` (design 7.2, since 2026-12-23; stock's confirmation dialog, 500 wide) | `ParsekRaceSetupUnscored` in the page's place, `ParsekRaceContentWarning` at the main menu | `RaceSetupDialog.AskUnscored`; `ParsekRaceContentGate.ShowDialog` | `Create` or `Join` in, or the load from the main menu of, a multiplayer game that allows play without scoring, while this KSP's tech tree, counted parts, physics settings or planets are not the game's; also the load of any multiplayer save that could not be compared because something could not be read | `This KSP is not the one this game was made for:` (`Parsek could not compare this KSP with the one this game was made for:` when nothing was found but something could not be read), the first three differences and how many more, what will not score; 2: `Continue` (makes, joins or loads it; not asked again until the next load from the main menu), `Cancel`; Escape and `Cancel` come back to the page or stay at the main menu, with nothing written |
| the race setup dialog in a running multiplayer game: `Shared Folder`, `Your Name, Color and Suit` (since 2026-12-23; two more pages of the dialog above, not one more dialog) | `ParsekRaceSetupChangeFolder`, `ParsekRaceSetupChangePlayer` | the same `RaceSetupDialog.Show`, in the skin stock's save list wears there | `Change` and `Change player` in the Multiplayer section of Settings (3.8) | the shared folder with `Check`, `Cancel`, `Save`; your name, `Your color:` and `Your suit:`, the two rows of Join (a taken color is greyed and says `<name> has it`; two rows since 2026-12-29), a note when files are still arriving, `Cancel`, `Save`. Everything else in the game is locked meanwhile |
| `Move the game to this folder?` (design 7.2; stock's confirmation dialog, in the page's place) | `ParsekRaceSetupMove` | `RaceSetupDialog.AskToMove` | `Save` on the `Shared Folder` page over a folder with no game | 2: `Move it` (writes the game and this player there), `Cancel`; Escape and `Cancel` come back to the page |

Two seam facts that shape any dialog lane: `AnswerMergeDialog` finds the live popup by
`MergeDialog.DialogName` and picks buttons by ORDER, and it is HARD-GATED on
`ActiveReFlySessionMarker != null`, so it can answer the merge dialog only in its Re-Fly
variant. Three dialogs bypass themselves under test through hooks (`CommittedActionDialog`,
`ReFlyRevertDialog`, `SceneExitInterceptor.ShowDialogForTesting`), so an in-game test never
renders them. `GUI-10-census-dialogs` raises and photographs `Action Blocked`, `Save failed`,
`Confirm: Fast-Forward` and `Confirm: Seal Unfinished Flight` through their production spawn
sites (`op=dialog`); the rest need state section 6.2 lists.

### 3.13 Overlays, markers and badges (8)

None is inside a `GUI.Window` and the stock-screen annotations are uGUI, so most are in no
`.gui.json`. The exception is the Watch Mode overlay: its labels are ROOT-LEVEL nodes in the
dump (`Watching: Part Showcase - Lights v1  (295 m) [Horizon]`, `[ ] return  |  V camera  |  W
cycle` in `play-main-watchmode-advanced.gui.json`), because the recorder patches `GUI.DoLabel`
and not only `GUI.DoWindow`. IMGUI drawn outside a window is captured when it goes through one
of the 17 patched funnels; uGUI and anything drawn through `GUI.DrawTextureWithTexCoords` /
`GUI.DrawTexture` (the markers' icons) are not. Marker LABELS are separate from marker ICONS:
`MapMarkerRenderer.ShouldDrawLabel(sticky, hover) => sticky || hover`, so a capture with the
pointer parked off the map carries icons and no label text.
A marker, and a trajectory line Parsek draws, can take a style (a color and a label prefix:
`Ana: Kerbal X`). The rival lane passes one per rival (`RivalStyleSource`); the player's own ghosts have none and keep the stock
grey icon and line and the yellow label.

| surface | draw site | scene | interaction | what only it carries |
|---|---|---|---|---|
| Watch Mode overlay | `WatchModeController`, called from `ParsekFlight.OnGUI`; position, drag and click block in `Controllers/WatchOverlayBox.cs` | FLIGHT | LEFT drag moves the box (right drag stays the camera's), a double-click puts it back at the default spot; while the pointer is over it the box holds its own `ALLBUTCAMERAS` lock `ParsekWatchOverlay` (the `ParsekUiScale.DecideLock` rule), freed on watch exit, under the pause menu, whenever the box is not drawn and on scene change | the ghost-to-vessel distance and the `[Horizon]` / `[Free]` camera mode; during a Mission Rewatch (design-mission-rewatch.md 11.17) the title reads `Rewatching: <mission>, <vessel>, T+<time>` (no distance: there is no ship) and the hint `[ ] vessel  |  V camera  |  F forward  |  Esc leave` (`warp held: mission ends in N s  |  Esc leave` in the end approach), and the box is not drawn under the entry curtain, during the end countdown and the leave, or while F2 hides the UI; a 300 wide box (50 tall, 72 with a two-line title, 94 with a rewatch's three-line one: mission, vessel, clock; +18 with the far-watch clause) whose default spot is centred in the LEFT half of the screen but never left of stock's time-warp widget (x >= 250 x `UI_SCALE_TIME` + 20, scaled-root units); the dragged spot is kept in `settings.cfg` (`watchOverlayX` / `watchOverlayY`, scaled-root units, written on drag end) and the whole box is clamped onto the screen at every draw |
| Currency reservation tooltip | `CurrencyReservationOverlay.OnGUI` | SPACECENTER + FLIGHT + EDITOR (EDITOR added 2026-10-24, owner ruling) | hover only | the Total / Reserved split, the `Short by` overdraw and the `Debt` line on the stock funds / science widgets, on Parsek's opaque window background (2026-12-09); the stock bar shows only Available. Reputation is deliberately undecorated. Unconditional |
| Stock-control annotations (the D1 exception) | Harmony patches: `Patches/RnDStockDecorationPatches.cs`, `PartPurchaseBlockPatches.cs`, `AstronautComplexDecorationPatches.cs`, `CrewDialogReservationPatches.cs`, `FlightCrewReservationPatches.cs`, `MissionControlStockUiPatches.cs`, `StrategyReservationPatch.cs`, `RaceSuitPickerPatches.cs` (a race save's locked suits, `RaceGate.HasRaceMark`; the reason is on stock's suit label), `FacilityMenuDecorationPatch.cs` / `FacilityRepairBlock.cs` / `FacilityRebuildBlock.cs`, `ClaimedVesselDisposalPatches.cs` / `ClaimedVesselLaunchSitePatches.cs` (a vessel a committed future flight holds, `ClaimedVesselDisposalGate`), and in a race created without the other launch sites `Controllers/ParsekRaceLaunchHold.cs` (multiplayer R2-08: the difficulty window's "Allow Other Launch Sites" switch, grey, with the reason as its stock tooltip; the value is held off when the window closes), and in every race `Controllers/ParsekRaceDifficultyHold.cs` (multiplayer R1-21: that window's controls of the progression settings, grey, with `Locked for this race: it stays as the race was created.` after their stock tooltip: the science, funds and reputation reward sliders with their line of text, part upgrades, immediate level-up; at most five in one window; the values are set back when it closes); refresh host `StockUiOverlayController`; marks from `StockUiDecorationQuery`, text from `ReservationExplanation` | R&D, Mission Control, Administration, the facility menus (SPACECENTER); the Astronaut Complex and the VAB / SPH crew dialog in any scene that opens them; the flight crew portraits and hatch dialog | the tint, row labels and greyed buttons are always visible; the explanation is in the stock hover tooltip, description or reason field | a tinted R&D node icon; greyed Research / part Purchase / hire / dismiss / Accept / Cancel / Activate / facility Upgrade, Repair and Rebuild buttons, the Tracking Station's and the Space Center vessel marker's Fly / Recover (and Delete), the launch-site dialog's go-to / proceed and the Alarm Clock app's Switch To for a held vessel, and a held kerbal's EVA / Transfer in flight; the stock row label of a kerbal (`Reserved ...`, `Lost ...`, `Stand-in for <owner>`, retired stand-in) or of a contract (a committed completion on an Active contract); the reservation explanation appended to the stock tooltip, description or reason. Every click-blocked control carries a mark read from the same predicate, and a refused click raises `Action Blocked` with the same text. No Parsek-drawn box, badge or panel. Text and colour are one convention: every block reason is one participle-first sentence with the exact date (`Researched on Y1, D06, 14:05, blocked by timeline until then.`; a kerbal reads `Reserved by timeline for 'Mun Lander' until ...`) in stock's own reason orange `#f97306`, including the Mission Control detail panel; the Mission Control row status (`- Accepted on Y1, D03`, the detail panel's date form without the time) is the one blue `#8fd3ff` mark, an informational fact. A crew hover's bold title carries no date (`Reserved`, `Hired later`; the caption under it does). The VAB / SPH crew dialog's greyed row shows its status (`Reserved until Y1, D07`) in place of the trait line; the trait stays in stock's hover title. A dismissal refusal names the flight and its date (`Flown in 'Kerbal X' until ...`, `Retired after standing in for <owner> in 'X' until ...`, `Kept as a stand-in for <owner>, reserved by timeline for 'X' until ...`). A Research button the live science pool covers but later research on the timeline holds back is greyed over the click gate's own predicate (stock never greys it for science) with `Reserved for later research, blocked by timeline. Needs N science, M free.`; a plain shortage stays stock's. No stock text names the mod (the unmarked dismiss lock reads `Kept on the roster`) |
| Ghost map markers (flight map) | `MapMarkerRenderer` via `ParsekFlightMapMarkers.DrawMapMarkers` | FLIGHT map | LEFT click opens the ghost marker menu (one Watch entry, 3.12); RIGHT click toggles a sticky label | a marker for a ghost with no ProtoVessel; `ParsekFlightMapMarkers.DrawMapMarkers` decides absence through its skip conditions |
| Ghost map markers (Tracking Station) | `ParsekTrackingStation.DrawAtmosphericMarkers` | TRACKSTATION | LEFT click opens the `Ghost` popup; RIGHT click pins | the same, plus a click-block while the popup is open |
| Rivals' names in flight (owner answer 2026-11-15, plan R3W-16) | `ParsekFlightRivalLane.DrawLabels`, called from `ParsekFlight.OnGUI` | FLIGHT, a race with a rival's ghost in view | none | whose ghost it is: `Ana: Kerbal X` over each ghost, in the color of the rival's look (`RivalStyleSource`); not for debris. Stock's rules for a ship's own label hold: hidden on the map, by F2, by the vessel label key (F4) and past stock's ship label distance |
| Logistics launcher tint | `ParsekUI.DrawWindow` | wherever the main window draws | none | the ONLY at-a-glance broken-route signal (red), on `Open Logistics` while the candidate banner is drawn |
| Mission Rewatch entry curtain (owner approval 2026-12-01 17:14Z) | `FarWatchController.DrawRewatchCurtain`, called first in `ParsekFlight.OnGUI` (`GUI.DrawTexture`, so in no `.gui.json`) | FLIGHT, the rewatch visit's flight only | none | nothing: a black screen over the view from the visit's first frame until the pad framing is on screen (at most 20 s), so the drone's parking orbit is never seen (design-mission-rewatch.md 11 item 16) |

**The purchase button on stock's missing-parts launch window** (owner ruling 2026-12-30) is not
counted above: it draws no Parsek surface. Stock's "Unavailable Experimental Parts" window (the
`TestWarning` dialog of `PreFlightCheck`, from the VAB, the SPH and the Space Center's launch pad
and runway lists) has one button, "Unable to Launch". `Patches/MissingPartsPurchasePatches.cs` gives
that check stock's own proceed option, which stock lays above it: `Buy all parts for <x> funds`, or
`Buy <n> unlocked parts for <x> funds` while some listed parts are still locked in the tech tree
(the owner's words, 2026-12-30); no part to buy, no button. A price the player cannot pay greys the
button through stock's `OptionInteractableCondition`, and the reason, or the note about later
purchases, is one line under stock's list (`UI/StockUiMissingParts.cs`, `ReservationExplanation`).
The rule is `docs/parsek-game-actions-and-resources-recorder-design.md` 3.13. Lane LS-4.

**The main menu version line** (owner request 2026-12-14) is not counted above: it draws no
Parsek surface. `UI/MainMenuVersionAddon.cs` appends `<version> Parsek ` (the DLC entry's shape,
pure half `UI/MainMenuVersionLine.cs`) as the last line of stock's own main-menu version readout
(`VersionReadout`, the KSP build line and one line per installed DLC), so it takes stock's font,
size, colour and alignment, sits under the last DLC line with none, one or both DLCs and above
the separate copyright line; a missing readout is one `[MainMenuVersion]` Warn and no line.
Photographed by lane MMV-1.

Photographed: the Watch Mode overlay (`play-main-watchmode-advanced`) and the flight-map ghost
markers (`play-mapview-ghostmarkers-advanced`, PNG only). Not photographed: the currency
tooltip and the annotations' tooltip text (hover-only, and hover does not paint, 6.2), the
Tracking Station markers, the Logistics tint.

**The hover strip.** `TooltipEchoBox` (`UI/TooltipEchoBox.cs`) is the permanently visible one-
or two-line help strip in 13 windows: single-line in Missions, Timeline, Logistics, Log, Route
History, Mission Profile, Route Trim and Real Spawn Control; two-line in the main window,
Kerbals, Settings and both Test Runners.
It draws exactly one `Space` plus one
`Label` per pass at a probe-measured fixed height (23 px single-line, 38 px two-line), so the
control count and the window height never move on hover, and it marquee-scrolls overflowing
text at 60 px/s rather than clipping (`UI/TooltipMarquee.cs`). It sits directly above the
window's `Close` row. `DisabledHoverEcho` (`UI/DisabledHoverEcho.cs`) paints an invisible
zero-layout `GUI.Label` over a DISABLED control's rect on Repaint so its reason reaches that
strip: in KSP 1.12.5's Unity build only `GUI.DoLabel` and `GUI.DoButtonGrid` publish a tooltip
from managed code and neither reads `GUI.enabled`, and `GUI.Label(Rect, ...)` reserves no layout
slot. At most one carrier paints per frame.

**The tooltip budget.** `TooltipEchoBudgetTests` holds every literal hover to what its own
window's strip shows without scrolling: `budget = floor(lines * (firstOpenWidth - 30) / 7)`
characters (`TooltipEchoBox.BudgetChars`; 30 px of chrome and padding, a pessimistic 7 px
average advance). The `StripWindows` rows are the main window 250 px (two lines), Settings 280
(two), Kerbals 760 (two), Timeline 940 (one), Missions / Recordings 1355
(one), Logistics 1556 (one), Real Spawn Control 750 (one), Log 900 (one), Mission Profile 1160
(one), Route Trim 980 (one) and both Test Runners 440 (two). The scan covers every `new GUIContent(label, tooltip)` whose tooltip is a literal or
a same-file `const string`; each row pins a minimum literal count so a parser regression cannot
make the gate vacuous; hard newlines are rejected; and each row's line count must match the
window's own `new TooltipEchoBox(...)`. Runtime-built hovers are pinned by cells on their pure
builders (the Timeline row hovers, the Career-mode slot sentences, the Logistics hold and cost
texts).

### 3.14 Screen messages (121 producers)

The whole non-window notification budget, grouped by trigger class: 118 producing call sites of
`ParsekLog.ScreenMessage` / `ScreenMessages.PostScreenMessage` outside `InGameTests/` and
`TestCommands/` (the sink itself and one forwarding wrapper excluded). Full per-site table with
exact text: research note appendix 2 (its 2026-09-11 reading, 95 producers). Eight have left
since (87 measured 2026-10-05): the two `All ... wiped` toasts (2026-09-26), and the six
Gloops toasts (`Gloops Recording STARTED`, `... auto-saved (vessel switched)`, `... too
short - discarded`, `... discarded`, `Gloops Preview STARTED`, and `DeleteGhostOnlyRecording`'s
`Ghost recording ... deleted`) with the Gloops recorder (2026-10-05), which also retires the
table's Gloops class. One has joined (88, 2026-10-24): the Real Spawn Control Warp outcome
(P4). Two have joined (90, 2026-12-01, owner ruling 11:29Z): the watched ghost's end-spawn
notice `<vessel> is now a real vessel in <body> orbit` (and its other situations), one site per
watch kind (`ParsekFlight.AnnounceSpawnedVesselAfterNearWatch`, `FarWatchController.TryEndForGhostSpawned`);
one event posts one message. Two have joined (92, 2026-12-01, owner requests 17:06Z / 17:11Z,
design-mission-rewatch.md 11.16): the Mission Rewatch end countdown `Rewatch ending: back to the
Space Center in N` (N = 5..1, one message replaced each second through
`ParsekLog.ReplaceScreenMessage`, so the countdown is one event) and `Restoring your save...`
before every leave's restore, both from `RewatchSession`. One has joined (93, 2026-12-01,
design-mission-rewatch.md 11.19): `Preparing the rewatch...` on the Rewatch press, a frame before
the entry's copy, from `RewatchSession`. One has joined (94, 2026-12-01, owner request 18:06Z, todo
WATCH-END-COUNTDOWN): the watch-end countdown `Watch ending: back to <ship> in N`
(`WatchModeController.TickEndCountdown`), one message a second for N = 5..1, each lasting a
second, while a watch ends at the end of its recording. One has joined (95, 2026-12-02,
design-mission-rewatch.md 13): `Warping to <row> (<body>), T+<time>` when a rewatch's jump to a
mission moment starts (`RewatchSession.StartJump`), one per jump. One has joined (96, 2026-12-02, todo
CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY): the claimed-vessel leave's message, queued in FLIGHT and
posted by the Space Center (`ClaimedPlayerVesselLeave.TickPendingNotice`), one per leave. One has joined (97,
2026-12-07, owner ruling, `docs/dev/design-cheat-menu-compatibility.md`): `Hack Gravity is not
available in a Parsek game: gravity stays normal` (`Patches/HackGravityPatch.cs`), one per refused
toggle or slider move of the stock cheat. Two have joined (99, 2026-12-08, owner request,
`docs/dev/design-teleport-test-mode.md`): the teleport refusal (`Teleport is not available ...`,
or the return save failing) and the teleport outcome after the entry reload (`Teleported. Parsek
is off ...` or why it did not run), both in `CheatTeleportTestMode`, one per event. One has
joined (100, 2026-12-09, owner ruling R9, `docs/dev/design-recorder-format-step.md` 8.5):
`Cannot rewind: the saved game for this launch is damaged` (`RewindLauncher.ExecuteRewindSaveLoad`),
one per Rewind-to-Launch click whose compressed launch save fails its check. One more has
joined (101, 2026-12-09, owner ruling R9, design 8.6.7): `Cannot Re-Fly: the saved game for this
separation is damaged` (`RewindInvoker.StartInvoke`), one per Re-Fly confirm click whose
compressed point fails its check. One has left (100, 2026-12-09, todo MANUAL-FOLDERS-REMOVED):
the group picker's `Cannot move STASH entries to manual groups`, with the picker. One has joined
(101, 2026-12-10, todo REWATCH-WHOLE-MISSION-END, design-mission-rewatch.md 14): the next-ship
countdown `Next: <vessel> in N` (`RewatchSession.TickNextShipCountdown`, one message replaced each
second, so one countdown is one event). Two have joined (103, 2026-12-11, todo
LOOPED-DOCK-LIVE-STATION step 6): `Loop stopped: <station> is no longer on the orbit <mission>
was recorded to` and `Loop resumed: <station> is back on the orbit <mission> was recorded to`
(`Missions/StationLoopCancel.Observe`), one per transition of a looped station mission.
Two have joined (105, 2026-12-12, todo LOOPED-DOCK-LIVE-STATION review follow-up E1):
`Supply route <route> paused: <station> ...` and `Supply route <route> resumed: <station> is back
on its recorded orbit` (`Missions/StationLoopCancel.ObserveRouteHold`), one per transition of a
loop route held for its station; the loop pair's wording now names the cause and the fix.
One has joined (106, 2026-12-12, owner request): the `Add docked modules` press notice
`Depot configuration updated for '<route>': ...` / `Depot configuration for '<route>' is
unchanged` (`RouteEndpointPartAdoption.AnnounceDepotChange`), one per press (since the same day,
one per confirmed `Update` in its confirm dialog, 3.12); it posts on a press that changed nothing
because the owner asked for a notification on the press itself (with the confirm that is only a
world that changed while the dialog stood: a preview that changes nothing offers only `Close`).
One has joined (107, 2026-12-13, owner request, `docs/dev/design-far-watch.md` 8.6): the watch
warp cap message `Cannot warp faster than 100x while <vessel> is ...`
(`WatchWarpCapController.PostMessage`), one per warp request the cap refuses or per lowering when
a capped stretch starts, replacing its previous copy. One has joined (108, 2026-12-22, owner
ruling): `Lost on the way: ...` (`TimeJumpManager`), one per clock jump that lost a ship. One has
joined (109, 2026-12-22, design-mission-rewatch.md 6.4): the main menu's Load of a save a crashed
rewatch left (`RewatchPutBackGate.TryAgain`), one per click, for a refused load or a finished put-back.
One has joined (110, 2026-12-22, owner ruling): a rewind refused because another program holds the
save file (`RewindLauncher.AnnounceSaveFileInUse`), one per click. One has left (109, 2026-12-23,
todo DESIGN-REVIEW-2026-12-23): the revert's `Recording unstashed (revert)`. One has joined (110,
2026-12-23, S14-G1): a saved ship waits for parts that are not installed, once per ship and game start. One has joined (111, 2026-12-23,
multiplayer R2-02): `This multiplayer save was not loaded, and nothing in it was changed. <why>`
(`ParsekRaceBoot.AllowsStart`), one per refused load, for a race save only. `<why>` is one of: `It was
made with a newer version of Parsek.`, `A mod changes Kerbin in this KSP. A multiplayer game
needs KSP's own Kerbin.`, `Its space centers could not be set up.`, `Its multiplayer data cannot be read.`, and since multiplayer R1-20
`This KSP is not the one this game was made for: <the first three differences>` and, for a load from
inside another game, `This KSP is not the one this game was made for, so your flights would not score. Open it from the main menu to choose.`; since multiplayer R1-28 (2026-12-24) `This game needs mods you do not have: <names>. Install them and restart KSP.`, `This KSP has gameplay mods that are not in this game: <names>. Remove them from GameData and restart KSP.` and `Its list of mods and parts is gone, and the shared folder does not have it.` One has joined (112,
2026-12-23, multiplayer R2-08): `Not launched: this game does not use that launch site`
(`Patches/RaceLaunchGuardPatch.cs`), one per refused launch, in a race save only. Three have joined (115,
2026-12-23): multiplayer R1-21's `Progression settings stay as this game was created`
(`ParsekRaceDifficultyHold.SetBack`), one per close of stock's difficulty window that had changed one, in
a race save only; R1-22's `This ship earns no points: <up to three part titles> and <n> more`, or `earns no more points` after a dock or attach (since 2026-12-29)
(`RaceWorld/UncountedPartsWarning.cs`), once per part in a flight scene, as the vessel leaves the launch site
or takes the part on, or as the player's engineer attaches it to any ship, in a running race with a parts table only; and R1-20's own warning as a message
(`ParsekRaceContentGate.Say`), only where its dialog cannot be shown. One has joined (118, 2026-12-23,
multiplayer R4-07): the one place a running multiplayer game speaks from (`RaceSyncDriver.Post`), one per
message; its texts are in the table. One has joined (119, 2026-12-24, multiplayer R1-29): a save that F9
or a Load window may not open (`Patches/RaceSaveLoadGuardPatch.cs`), one per refused load, in a race save only.
Two have left (117, 2026-12-24, todo LOOPED-DOCK-LIVE-STATION): the loop pair `Loop stopped: ...` /
`Loop resumed: ...`; a loop no longer stops for its station. Two have joined (119, 2026-12-26, multiplayer R7-03):
the two messages of `ParsekRaceCheatHold`, in a race save only.
One has left (118, 2026-12-26, todo STASH-BUTTON-BECOMES-FLY): `Cannot stash ...`, with its button.
One has joined (119, 2026-12-27): a failed Re-Fly that closed a flight with no ship (`RewindInvoker.LeaveFlightWithoutShip`).
One has joined (120, 2026-12-27): a failed Re-Fly that put the game back (`RewindInvoker.ReturnToGameBeforeReFly`).
One has left (118, 2026-12-29): `Tree merged to timeline!` had two wordings; `Flight saved to the timeline.` is one.
One has left (117, 2026-12-29): the dock line of a looped mission (`ParsekPlaybackPolicy`), with its class.
One has joined (118, 2027-01-01, owner): the refused take-down of a flag that is part of a ship (`FlagPickUp.RefuseAsPartOfShip`).

| trigger class | producers | notes |
|---|---|---|
| Recorder lifecycle | 6 (`FlightRecorder` 4, `ParsekFlight` 1, `ParsekScenario` 1) | `Recording STARTED`, `Recording STOPPED: N points`, `Recording stopped - vessel changed`, `Cannot record while paused`, `Recording discarded - idle on pad` |
| Commit / merge | 10 (`ParsekFlight` 2, `ParsekScenario` 1, `MergeDialog.Commit` 7) | auto-commit is announced in flight; an ordinary scene exit commits during the load, when stock drops screen messages, and stays silent on purpose (2026-12-23). `Flight sealed` and its failure line wait for the next settled scene. A flight saved while you fly on: `Flight saved to the timeline.`, plus ` Revert will no longer remove it.` while a revert is on offer (2026-12-29) |
| Re-Fly / rewind | 14 (`MergeDialog.ReFlyDiscard` 5, `RecordingStore` 2, `ParsekFlight` 1, `RewindInvoker` 3, `RevertInterceptor` 1, `RewindLauncher` 2) | the `RewindLauncher` ones are the damaged compressed launch save and the save file in use (2026-12-22), and the second `RewindInvoker` one the damaged compressed Re-Fly point (one per click each, 2026-12-09) |
| Stock switch-to interception | 6 (`Patches/MapFocusObjectOnSelectPatch.cs`) | |
| Ghost click refusals (map + TS) | 12 (`Patches/GhostVesselLoadPatch.cs` 7, `Patches/GhostTrackingStationPatch.cs` 4, `Patches/VesselRenameCapturePatch.cs` 1: a rival's ghost) | the main REFUSAL surface that is not log-only |
| Mission Rewatch | 5 (`RewatchSession`, four through `ParsekLog.ReplaceScreenMessage`) | `Preparing the rewatch...` on the press (11.19), the end countdown at 1x (the mission's end or a pause-menu exit, 11.17), `Restoring your save...` on every leave, `Warping to <row> (<body>), T+<time>` when a jump starts (13), and `Next: <vessel> in N` before the camera moves to the next mission vessel (14); the rewatch's failure notices (copy failed, save not put back) and the main menu's recovery message predate this count and are not in it |
| Mission Rewatch, the main menu after a crash | 1 (`RewatchPutBackGate`) | the refused Load (`'<save>' is still being put back after a rewatch: ...`) and the put-back that a later click finishes, with the name of the save the copy became |
| Warp / fast-forward | 13 (`WarpToTimeController` 7, `ParsekFlight` 3, `ParsekTrackingStation` 2, `TimeJumpManager` 1) | the `TimeJumpManager` one names the ships a clock jump lost (2026-12-22) |
| Watch mode | 7 (`WatchModeController` 4, `ParsekFlight` 1, `FarWatchController` 1, `WatchWarpCapController` 1) | the 50 km entry refusal (SURFACE CHANGE 2027-01-01: 200 km before; the watch-end line reads `Watch ended at 50 km: <reason>`), `Your vessel continues unattended`, `Camera: Horizon Locked`; the end-spawn notice `<vessel> is now a real vessel ...`, near and far (2026-12-01); the watch-end countdown `Watch ending: back to <ship> in N` (2026-12-01); the watch warp cap message `Cannot warp faster than 100x while ...` (2026-12-13) |
| Logistics | 10 (`RouteOrchestrator` 4, `RouteStore`, `RouteRunPrompt`, `RouteEndpointTransfer`, `RouteEndpointPartAdoption`, `UI/LogisticsWindowUI.cs` 2) | `RouteEndpointPartAdoption`: the `Add docked modules` press notice, one per confirmed `Update`, changed or not (owner request 2026-12-12) |
| Missions tab | 3 (`UI/MissionsWindowUI.cs`) | the loop-moved notice, the double-clock advisory, the `Warp to...` landing |
| Route station hold | 2 (`Missions/StationLoopCancel.cs`: `ObserveRouteHold` 2) | `Supply route <route> paused: ...` / `resumed: ...` for a loop route held because its station left the recorded orbit, naming the cause, how far off the station or base is (`57 km off, the ship can follow it up to 13 km; expected orbit Ap 152.1 km, Pe 148.9 km, inclination 0.1 deg`, `2.6 m/s off`, `340 m away`; 2026-12-29, how far the ship can follow it 2026-12-30, the orbit as Ap, Pe and inclination 2027-01-01) and the fix; one per transition, at most one per route every 10 s (a transition inside it is not posted, then or later), none on the first tick after a load or a pause (2026-12-12). A looped mission posts none (2026-12-24) |
| Recordings table | 4 (`UI/RecordingsTableUI*.cs`) | the group picker's one left with it (2026-12-09), the refused Stash's with its button (2026-12-26) |
| Spawning / proximity | 5 (`VesselSpawner` 3, `ParsekFlight` 2) | the missing-parts line waits for a settled scene (2026-12-23); the spawner's `has appeared!` does not fire for a debris recording, and Real Spawn Control (so its proximity toast) never lists one (DEBRIS-APPEAR-NO-TOAST); the proximity toast says the same in both modes since 2026-12-31, when Basic got the window; the Warp outcome (`ParsekFlight.TickSpawnWarpWatch`) posts only when a Warp-to-spawn ends without a vessel, naming why |
| Multiplayer, the race is over | the same 1 | once, at the first look after the end date that could see the rivals: `The game has ended: so far Bogdan leads`, `so far you lead`, or, with everybody synced since the end, `Bogdan wins`, `you win`, `you and Bogdan are joint winners`, `nobody has points`; then once `Everybody has synced: Bogdan wins`, or `Bogdan won stage 1` when the next stage started first; later only when a share from before the end that came late changes who holds what: `A late share changed the final score: Carol wins now` (owner, 2026-11-15), or, with a later stage, `A late share changed stage 1: Carol wins it now` (owner, 2026-12-28). No change of hands is told after the end. Never in flight |
| Multiplayer, the end date (2026-12-28) | the same 1 | in every scene, by the real clock, once for each end date: `This game ends in 1 hour, at 21:00. Only what you have finished by then counts` an hour before (inside the last hour the minutes that are left), and in a flight `Time is up: the end date of this game has passed. The next sync shows the result`; elsewhere the row above comes instead, unless it has not come after 90 s (owner, 2026-12-28) |
| Multiplayer, the player's own files | the same 1 | `Files you shared were missing or changed in the shared folder. This game has put them back.`, once for each time it did; `Another computer shared results in your name. The results of this game count from now on.`; and `Two computers are writing your files in the shared folder, so this game has stopped sharing. Close the game on the other computer, then press Sync now in Settings.`, once for each stop (owner, 2026-11-15). A copy of the save that shares nothing says nothing: that is a standing condition. Never in flight (R3E-20, 2026-12-23) |
| Multiplayer, a first changed hands | 1 (`RaceWorld/RaceSyncDriver.cs`) | only for a first that is or was the player's and a rival's (owner, 2026-11-15): `Bogdan took Mun landing: day 30 beats your day 42`, `Mun landing is yours: day 31 beats Bogdan's day 40`, `Mun landing is yours now: day 42`, `Bogdan now holds Mun landing: day 50`, `Bogdan matched your day 42 on Mun landing: you share its points`, `You share Mun landing with Bogdan: day 42`, `Bogdan no longer shares Mun landing with you`; more than two things at once (these and the first dates of the next row) become one line for each player: `Bogdan: 5 milestones, 2 taken from you` (`Bogdan: 5 milestones while you were away, ...` after a load), and for what the player did `Space Race: 5 firsts changed hands - see the Space Race window` (`While you were away 5 firsts ...`). In the color of the one player who did it (R7-10). The time of day joins when both dates are on one day. Never in flight |
| Multiplayer, a first date | the same 1 | when a sync brings another player's first date with points for a milestone, in that player's color: `Bogdan: Mun landing, day 31 (2nd)` (owner, 2026-12-26); not beside a change of hands that names the same date, not at a newcomer's first sync, once for each, none after the end. Never in flight |
| Stock cheat refusal | 1 (`Patches/HackGravityPatch.cs`) | the Alt+F12 Hack Gravity toggle or slider refused in a Parsek game; one message per refused attempt |
| Multiplayer, who joined and with what | 0 (the same site) | `<name> joined the game` (none after the end date, Q-16), `This game already has four players.`, `<name> already has your look. Yours changes at the next load.`; of two who joined at the same moment on one space center the later one reads `<name> joined at the same moment and has KSC C. Yours is now KSC B, from the next scene on.` (R1-27), and once he has launched each reads `<name> has the same space center as you. You both keep it.`, once. All race messages wait for the next settled scene when one ends as they come. Never in flight |
| Refused race load | 2 (`ParsekRaceBoot.AllowsStart`, `ParsekRaceContentGate.Show`) | a race save that cannot have its space centers here, or whose game this tech tree and these parts keep out; the player stays at, or goes to, the main menu; the second says that flights will not score, when the dialog for it cannot be built |
| Race load rule | 1 (`Patches/RaceSaveLoadGuardPatch.cs`) | multiplayer design 7.16: `Not loaded: that save is from before the flight of <ship> was merged, and other players may have seen it. To fly earlier, use Rewind.`, `Not loaded: a multiplayer game loads only a save made during a flight that is not merged yet.`, or `Not loaded: that save is not of this multiplayer game.`; the game goes on as it was |
| Race cheats | 3 (`ParsekRaceCheatHold`) | `This cheat is off in multiplayer games. Try it in a single-player sandbox game.`, one per refused control, the same one again only after 2 s; `KSP's cheats were on. They are off in this multiplayer game.`, one per scene that found one on; `You changed your funds with a cheat. From now on you do not score in this game.` (or `science`), at the cheat that ends the scoring |
| Race launch rules | 1 (`Patches/RaceLaunchGuardPatch.cs`) | a launch from a site the race does not use; no stock window offers one, so it takes another mod |
| Race progression settings | 1 (`ParsekRaceDifficultyHold`) | set back when the difficulty window closes with one changed; its controls are grey, so it takes another mod or a control that was not found |
| Ship that earns no points, or no more | 1 (`RaceWorld/UncountedPartsWarning.cs`) | multiplayer design 7.12: parts outside the game's counted sets, or with other values, on the vessel the player flies; what was aboard when a flight goes on from a save is not named |
| Teleport test mode | 2 (`CheatTeleportTestMode`) | a refused player teleport (one line naming why; in a multiplayer game always `Teleporting is off in multiplayer games. Try it in a single-player sandbox game.`) and the outcome of the teleport replayed after the entry reload |
| Stock flag refusal | 1 (`Ghost/FlagPickUp.cs`) | Take Down or Pick Up of a flag that is part of a ship, which stock would delete with it (2027-01-01); one message per press |
| Claimed vessel leave | 1 (`ClaimedPlayerVesselLeave`) | posted at the Space Center after a flight load outside Re-Fly onto a claimed vessel left FLIGHT; names the vessel and the date it becomes flyable |
| Crew | 1 (`CrewReservationManager`) | posted only when a reserved kerbal is actually swapped out of a seat |
| Save lifecycle / pre-Parsek backup | 2 (`PreParsekBackup`) | the backup hold's, the load-fault hold's and the backup folder's notices are texts queued through the `ParsekHarmony` settled-scene site, one per load that arms the hold |
| Ledger | **1** (`GameActions/KspStatePatcher.cs`, latched once per session) | the only player-visible signal that the reconstructed ledger disagreed with the live pool; raised in a load it waits for the next settled scene |
| Startup problems | 2 (`ParsekHarmony`, text from `StartupNotices`): failed Harmony patches (count + affected features), misplaced install | queued at `Startup.Instantly`, posted once per process after a playable scene has been current 3 s, re-queued while stock drops posts during a scene load; silent on a correct install |

Separately, the `InfoRateLimited` / `WarnRateLimited` sites report STANDING conditions (route
refusals, playback skips, anchor failures) that by construction reach `KSP.log` and nowhere
else.

### 3.15 Tooltip-only information

Information that exists ONLY in a hover - no label, no column, no message. Research note
appendix 3 lists it with per-site citations at its 2026-09-11 reading; the load-bearing groups:

| group | example | why it matters |
|---|---|---|
| every disabled-control reason | `No recorded craft is passing nearby` (main window), `A supply route already drives one of these flights` (Recordings tab), the five rewind refusals, the three spawn refusals, the four `Warp to...` refusals, `A warp is already running` (Timeline) | the control itself is only greyed; the reason has no other surface |
| the meaning of one- and two-letter buttons | `W`, `FF`, `R` | every glyph's meaning is hover-only |
| scope statements on bulk controls | the two Recordings-tab header select-alls IGNORE the active filters | the visible position implies otherwise |
| filter-vs-write distinctions | the Recordings tab's `Archive` header toggle is a FILTER and archives nothing | it sits where a select-all would |
| numeric constants | the 50 km watch range, the launch-to-launch period definition and its overlap consequence (Recordings `Period` header), the interval grammar `30m / 2h / 1d` (`Logistics/LogisticsIntervalPresentation.cs`) | no label carries any of them |
| status-word definitions | `static` and `stationary` (Recordings tab), the Unfinished Flights group's entire meaning (`UI/UnfinishedFlightsGroup.cs`), a locked loop period's qualifier (`Mun window, varies`) | the word alone is not self-describing |
| cross-window side effects | the Recordings tab's `Clear` of the time filter also resets the Timeline sliders | the click changes something off-screen |
| full values a cell shortens | an event cell's dock partner (`Docked with <partner>`), the full crew roster and span dates of a mission, endpoint coordinates in Logistics, the untruncated hold clause | the cell shows a capped form |

`GUIContent` tooltips do not exist on `PopupDialog` surfaces, and a `GUILayout.TextField` takes
no `GUIContent`, which is why the Missions period cell's state is carried by the unit button
beside it.

### 3.16 The UiSurface gate

One pure decision point, `UiSurfaceVisibility.IsVisible(UiSurface, UiComplexityMode)`
(`UI/UiComplexityMode.cs`), with an exhaustive switch that THROWS on an undecided value
in either mode; there is no retired key (the one retired key, `MainButtonGloops`, left with
the Gloops recorder on 2026-10-05, and `IsRetired` with it). The mode is
frame-latched: `SetUiComplexityMode` sets a PENDING value and
`ApplyPendingUiComplexityModeIfAny` latches it from `Update()`, so Layout and Repaint of one
frame can never disagree about the control count. Every draw site reads
`ParsekUI.AppliedUiComplexityMode`, never the settings field.

| key | declared | Basic | enforcement | what Basic actually hides |
|---|---|---|---|---|
| `MainButtonSpawnControl` | `UiComplexityMode.cs` | KEEP (HIDE until 2026-12-31) | `ParsekUI.DrawWindow` | nothing |
| `MainButtonTimeline` | `UiComplexityMode.cs` | KEEP | `ParsekUI.DrawWindow` | nothing |
| `MainButtonRecordings` | `UiComplexityMode.cs` | KEEP | `ParsekUI.DrawWindow` | nothing (the `Missions` launcher) |
| `MainButtonLogistics` | `UiComplexityMode.cs` | KEEP | `LogisticsWindowUI.DrawMainWindowSection` (drawn in `ParsekUI.DrawWindow`) | nothing |
| `MainButtonKerbals` | `UiComplexityMode.cs` | KEEP | `ParsekUI.DrawWindow` | nothing |
| `MainButtonSettings` | `UiComplexityMode.cs` | KEEP | `ParsekUI.DrawWindow` | nothing |
| `TabRecordings` | `UiComplexityMode.cs` | HIDE | `RecordingsTableUI.VisibleTabCount` | the tab bar, the Recordings tab and its whole body |
| `TabMissions` | `UiComplexityMode.cs` | KEEP | `TimelineWindowUI` (the `Go to` button) | nothing; `Go to` is gated by its TARGET's key, so re-pointing it at a hidden surface would hide it |
| `MissionsLoopControls` | `UiComplexityMode.cs` | HIDE | `MissionsWindowUI.ShowsLoopAuthoringControls` (read at each draw site) | the loop grid (`Warp to...`, `Loop`, the period cell), the summary's `Next launch` piece, the include checkboxes, the per-vessel interval rows, the foreign partner-journey rows and the loop-selection styling. NOT the `Route` button, `Watch`, `Rewind` / `Forward`, `Log`, the collapse caret, `Fly` / `Seal` or `Go to` |
| `SettingsSectionLooping` | `:110` | HIDE (`:185`) | `UI/SettingsWindowUI.cs:345`, `:378` | the Looping section |
| `LogisticsRouteTuning` | `UI/UiComplexityMode.cs` | HIDE | `UI/LogisticsRoutePresentation.cs` (`ShowsRouteTuning`, latched once per pass in `LogisticsWindowUI.DrawWindow`) | the Runs column, a linked route's Unlink, Flights used, the manual-looping clause |
| `SettingsSectionDiagnostics` | `:113` | HIDE (`:186`) | `UI/SettingsWindowUI.cs:393` | the Diagnostics section, and with it the only reopen path to `TestRunnerUI` |
| `SettingsSectionSampleDensity` | `UiComplexityMode.cs` | HIDE | `SettingsWindowUI.DrawSettingsWindow` | the sample-density section |

Every key has at least one enforcement site (`UiComplexityModeTests.EverySurfaceKeyHasAtLeastOneEnforcementSite`),
and the `SettingsSectionLooping` gate is read twice in `SettingsWindowUI.DrawSettingsWindow`
(the section and its click-away commit). `UiSurfaceVisibility.HiddenSurfaces` feeds only the
mode-change log line (`ParsekUI.FormatHiddenSurfaces`) and is the subject of a doc comment at
`ParsekUI.cs:471` explaining why the real close set is the hand-written
`BuildGatedWindowCloseSet`. That set has one target (GroupPicker left with the group
picker, 2026-12-09, SpawnControl when Basic got it, 2026-12-31, LogisticsLinkPicker with its
window, 2027-01-01) -
TestRunner (maps to no `UiSurface`; its launcher lives in the hidden Diagnostics section) - and deliberately omits the Missions, Mission Log, Route
History, Timeline, Logistics and Settings windows.

## 4. Backend exposure per subsystem

580 capability rows, tallied mechanically from the Class column of the research note:
**EXPOSED 265** (plus 7 EXPOSED-in-Advanced-only), **AUTOMATIC 156**, **HIDDEN 117**, **DEAD
21**, **PROMISED-NOT-DELIVERED 7** as its own row class (most such findings live in the
per-section bullet lists instead; list B is the complete set of 22), **NOT PRESENT 4**. Counts
below fold the Advanced-only rows into EXPOSED. The named items in each table are the
subsystem's entries from consolidated lists A-D; the research note carries the full rows.

| # | subsystem | rows | EXP | AUTO | HID | DEAD | P-N-D |
|---|---|---|---|---|---|---|---|
| 0 | UI shell: toolbar, main window, shortcuts, stock-UI overlays | 28 | 23 | 3 | 1 | 1 | - |
| 0b | the notification budget | (prose) | - | - | - | - | - |
| 1 | Recording lifecycle and store | 83 | 28 | 41 | 5 | 4 | - |
| 2 | Rewind, Re-Fly and supersede | 65 | 33 | 11 | 17 | 4 | - |
| 3 | Missions | 57 | 40 | 9 | 7 | 1 | - |
| 4 | Logistics and supply routes | 67 | 41 | 11 | 13 | 1 | 1 |
| 5 | Career ledger, game actions, kerbals, crew reservation | 90 | 28 | 41 | 17 | 3 | 1 |
| 6 | Ghost playback, watch mode, map/TS presence, spawn control, Gloops | 91 | 27 | 17 | 39 | 4 | 4 |
| 7 | Settings, diagnostics, test runner, automation seams | 99 | 52 | 23 | 18 | 3 | 1 |

The named items below are the complete HIDDEN / PROMISED-NOT-DELIVERED / DEAD set from the
research note's consolidated lists A-D, one line each, grouped by subsystem. The note carries
the full rows; the per-subsystem row counts are in the table above.

**0. UI shell** (1 HIDDEN, 1 DEAD, 2 promised)

| id | item | file:line |
|---|---|---|
| H1 | No Parsek window or toolbar button in the TRACKING STATION, while the guide advertised that missions and routes loop there (`docs/user-guide.md:160`). RULED 2026-10-01 (operator): option (a), no TS control surface; the user guide now says the TS shows ghost presence, orbit lines, targeting and the Warp to Spawn popup, and that every control lives in the Parsek window in Flight / KSC | `ParsekTrackingStation.cs:26`, `:350`; the only `AddToAllToolbars` calls are `ParsekFlight.cs:1351`, `ParsekKSC.cs:153` |
| D1 | ~~The main-window Gloops launcher block never draws in either mode~~ RESOLVED 2026-10-05: the block and the Gloops recorder are deleted (5.2) | `ParsekUI.cs:941-951`, gate `UI/UiComplexityMode.cs:140-143` |
| P7 | ~~The stock Difficulty screen draws 5 Parsek settings whose edits the sidecar silently reverts~~ FIXED 2026-09-14: `ParsekSettings.GameMode` returns `GameParameters.GameMode.NONE`, so the stock screen builds no Parsek section at all (see 5.2) | `ParsekSettings.cs:22-56` |
| P18 | The Settings launcher tooltip advertises four topics, three of which can be absent | `ParsekUI.cs:957` |
| - | The `W` cycle key is real and undocumented (the Controls table omits it) | `ParsekFlight.cs:13410` vs `docs/user-guide.md:6-12` |

**1. Recording lifecycle and store** (5 HIDDEN, 4 DEAD, 2 promised)

| id | item | file:line |
|---|---|---|
| H26 | `LoopStartUT` / `LoopEndUT` / `LoopAnchorVesselId` are written only by `ApplyAutoLoopRange`, so the same Loop checkbox produces a different loop WINDOW depending on where it was clicked | `Recording.cs:63-66`, `UI/RecordingsTableUI.cs:5735`, `:1338`, `:2643` |
| H27 | Deleting a single non-ghost-only recording has no player path; the only one is the all-or-nothing wipe | `RecordingStore.cs:4287`, `ParsekFlight.cs:19787`. BY DESIGN since 2026-09-26: no player deletion path exists at all (the wipe and the ghost-only `X` were removed, and `ParsekFlight.DeleteRecording` with them) |
| D9 | Four store operations with no production caller, three destructive | `RecordingStore.cs:3813`, `:3782`, `:5079`, `:4522` |
| P9 | Rename refusals (group, re-parent) discard the typed name with a Warn; FIXED 2026-10-24 for the rename half: the folder hover and the mission header hover state the rule (a name with `= { }` is refused; since PR #3068 a name in use is taken and the folder numbered, MISSION-RENAME-HOVER-SAYS-USED-NAME-REFUSED); re-parent is pre-empted, the picker never offers a parent that would make a cycle, so its Warn is only a backstop | `UI/RecordingsTableUI.cs:4346`, `:4353`, `:4364`, `GroupHierarchyStore.cs:150` |
| P17 | Group hide-all writes `Hidden` over every descendant with no Unfinished-Flight check | `UI/RecordingsTableUI.cs:2859` vs the per-row guard `:2164-2172` |

**2. Rewind, Re-Fly and supersede** (17 HIDDEN, 4 DEAD, 2 promised)

| id | item | file:line |
|---|---|---|
| H17 | Rewind read-back divergence is named in code as "possible silent career corruption", logs a Warn and proceeds; the abort switch is hardcoded false | `KspStatePatcher.cs:3732`, `RewindReadbackGuard.cs:116` |
| H18 | Ledger tombstones retired by a Re-Fly merge reach no UI at all; the merge dialog names no career consequence | `SupersedeCommit.cs:2302`, counts `:2553`, `:2619` |
| H21 | Load-time sweeps delete provisionals and RP quicksaves and force-seal slots, with a Verbose log as the only record | `LoadTimeSweep.cs:53`, `:234`, `:298`, `:359`; `RewindPointReaper.cs:79` |
| H28 | A player inside a Re-Fly session has no indicator anywhere; same for `SwitchSegmentSession` and `StockActionIntentMarker` | `ReFlySessionMarker.cs:32`, `SwitchSegmentSession.cs:85`, `StockActionIntentMarker.cs:136` |
| H29 | `MergeState`, supersede rows and the 11-phase journal are named to the player exactly twice, both as refusals | `MergeJournal.cs:66-84`, `SupersedeCommit.cs:176`, `:839` |
| D8 | Legacy `SupersedeCommit` public surfaces kept alive only by their in-game tests | `SupersedeCommit.cs:123`, `:773`, `:699` |
| P11 | `Merged, but could not seal - seal it from the Timeline window` names a control that cannot exist in that state; FIXED 2026-10-24: reads `Merged, but the Re-Fly slot could not be sealed` (since 2026-12-29 `Merged, but the flight could not be sealed`) | `MergeDialog.Commit.cs:371`, `:389` vs `UI/TimelineWindowUI.cs:1481`, `:1597` |
| P12 | Timeline `R` on a non-launch row rewinds the PARENT launch; the Recordings table suppresses this deliberately | `UI/TimelineWindowUI.cs:1385`, gate `:1555` vs `UI/RecordingsTableUI.cs:3741` |

**3. Missions** (7 HIDDEN, 1 DEAD, 2 promised, 3 no-backend-truth)

| id | item | file:line |
|---|---|---|
| H22 | Selection reconcile and one-loop-per-tree normalisation rewrite player choices on load with only a log line | `MissionStore.ReconcileSelections:133`, `NormalizeOneLoopPerTree:751`, route force-clear `Logistics/RouteTreeGuard.cs:162` |
| D6 | `MissionSelection` (whole file) and `Mission.ExcludedThroughLineHeadIds`: persisted, cloned, stale-dropped, folded into the change signature, never written | `MissionSelection.cs:23`, `:41`; `Mission.cs:18` |
| D14 | `DrawCompositionNode` as a mission-row renderer, reachable only inside an included foreign partner journey (off by default) | `UI/MissionsWindowUI.cs:1578`, `:1682`; `Mission.cs:40` |
| D16 | `BuildPeriodStateTooltip(locked: true)` cannot fire | `MissionPresentation.cs:651-652`, sole call `UI/MissionsWindowUI.cs:4156` |
| P10 | ~~The mission `Log` is titled with the mission but built from the TREE, so two clones with different include sets render byte-identical logs~~ FIXED 2026-10-01 (MISSION-LOG-REWORK): the Log opens on a Mission and drops the rows of its excluded intervals through `MissionIntervalSelection.IsIntervalIncluded`, the vessel rows' predicate, and rebuilds on a change signature | title `UI/MissionsWindowUI.cs:2492`, build `UI/StructureListWindowUI.cs:110-117` |
| P21 | The chapter tri-state toggle carries no tooltip and escapes the Basic gate | `UI/MissionsWindowUI.cs:1885`, marker `:1920` |
| - | `MissionDeleteDisabledReason()` takes no arguments and returns a constant | `UI/MissionsWindowUI.cs:2908` |
| - | Header summary, `Events (N)`, chapter titles, Start/End cells and the `#` index are all keyed by TREE id, so every clone shows identical values | `UI/MissionsWindowUI.cs:1255`, `:2272`, `:1770`, `:1515-1520`, `:2467` |

**4. Logistics and supply routes** (13 HIDDEN, 1 DEAD, 4 promised, 1 no-backend-truth)

| id | item | file:line |
|---|---|---|
| H23 | Cargo escrow and route contention reservations (the `RouteModule` walk state it once listed was deleted in 0.10.6 with the module; route events live in `RouteEventLog`); escrow is cleared wholesale on every scene switch | `Logistics/RouteStore.cs:819-1049`, `ParsekScenario.cs:8354` |
| H24 | `Route.CostManifest` / `InventoryCostManifest` - what a route DEBITS per cycle - appear only retroactively in the flow lines | `Logistics/Route.cs:89`, `:92` |
| H25 | Eleven of the 46 mod-wide rate-limited refusal sites are here, so a Pause / Activate / Send Once / Create click that does nothing looks like one that worked | `Logistics/RouteOrchestrator.cs:115`, `:129`, `:181`, `:186`, `:306`, `:311`, `:1746`; `RouteAnalysisEngine.cs:842`; `RouteEndpointResolver.cs:293`; `RouteStore.cs:640`; `UI/LogisticsWindowUI.cs:1301`, `:2876` |
| D4 | The whole post-commit `RouteCreationDialog`; its live `DismissIfOpen` can only no-op | `UI/RouteCreationDialog.cs:81`, `:136`, `:147`, `:241`, `:448` |
| P3 | The Interval field accepts `30m` / `2h` / `1d`, then ceil-snaps to `N x transit` and overwrites the typed value; on a windowed-basis route it is dead input; FIXED: the flat `Nx` hover says a typed interval snaps up to a whole run-multiple, and since 2026-10-24 the field is greyed on a windowed route with the reason in its hover | `UI/LogisticsWindowUI.cs:1197`, `Logistics/RouteCadence.cs:100`, `:199` |
| P19 | The Candidates empty sentence draws over a full near-miss list; FIXED 2026-10-24: with near-misses it points at that list | `UI/LogisticsWindowUI.cs:743` |
| P20 | ~~Four cells read `route.Stops[0]` only while `RouteBuilder` builds multi-stop routes~~ FIXED 2026-10-01: on a route with more than one stop, Delivers per cycle sums every stop's delivery, Destination names the first receiving stop plus `(+N stops)` with the stop list in its tooltip, the DestinationFull capacity line names the stop the capacity gate refuses, and the one Re-scan button re-scans every stop; single-stop text is unchanged (pure helpers in `UI/LogisticsDeliveryPresentation.cs`) | `UI/LogisticsWindowUI.cs`; `Logistics/RouteBuilder.cs:353` |
| - | The `Next` countdown cell renders identically for three different branches; only the expanded detail line disambiguates | `UI/LogisticsCountdownPresentation.cs:163` |

**5. Career ledger, game actions, kerbals, crew reservation** (17 HIDDEN, 3 DEAD, 3 promised, 1 no-backend-truth)

| id | item | file:line |
|---|---|---|
| H16 | The recalc-and-patch pipeline rewrites funds, science, reputation, the tech tree, facility levels, progress nodes and the live `ContractSystem` with exactly ONE player-facing message in the subsystem | `GameActions/LedgerOrchestrator.cs:1837`+ (14 sites), `GameActions/KspStatePatcher.cs:61`, message `:3514` |
| H19 | Crew-reservation swap refusals and VAB seat clears are Info/Verbose only, so the player ends up with the wrong kerbal seated and no cause given | `CrewReservationManager.cs:273-296`, `:946`; `Patches/CrewAutoAssignPatch.cs:246`, `:258` |
| H20 | ~~Stock kerbal dismissal is refused silently, while its four sibling committed-action blocks all raise a dialog~~ FIXED: it raises the same dialog | `Patches/KerbalDismissalPatch.cs:27`, `:37` |
| D7 | `CanAffordFundsSpending` has no production caller (the route dispatch gate of PR #2159 called it until logistics-without-money phase 1 removed that gate); `Patches/FacilityUpgradePatch.cs:36` states funds affordability is deliberately unchecked while science IS enforced | `GameActions/LedgerOrchestrator.cs:6500`, `Patches/TechResearchPatch.cs:78` |
| D13 | `GameActionDisplay.GetCategory` (zero references anywhere) and `KerbalsModule.IsKerbalAvailable` are orphaned | `GameActions/GameActionDisplay.cs:17`, `KerbalsModule.cs:1033` |
| P5 | `Wipe All Game Actions (N)` and its dialog name the ledger; `MilestoneStore.ClearAll` clears milestones only and leaves `Ledger.Actions` untouched | `UI/SettingsWindowUI.cs:758`, `ParsekUI.cs:1543`, `MilestoneStore.ClearAll:509` |
| P6 | The Kerbals Outcomes GoTo tooltip promises a Timeline scroll that only happens if the Timeline is already open | `UI/KerbalsWindowUI.cs:642`, `:693`, `UI/TimelineWindowUI.cs:322`, consumed `:1091` |
| P15 | Funds `Reserved` / `Short by` is advisory while science is enforced, behind identical-looking tooltips | `CurrencyReservationOverlay.cs:184`, `:213` |
| - | The rewind-point disk readout renders `0 B, 0 files` on a FAILED scan, with no error indication | `RewindPointDiskUsage.cs:190` -> `UI/SettingsWindowUI.cs:684` |

**6. Ghost playback, watch mode, map/TS presence, spawn control, Gloops** (39 HIDDEN, 4 DEAD, 4 promised) - the most hidden subsystem by a wide margin, 39 HIDDEN against 27 EXPOSED

| id | item | file:line |
|---|---|---|
| H2 | ~~The whole Gloops recorder, its 7 screen messages and its recordings group are reachable only through the seam~~ RESOLVED 2026-10-05: the recorder, its seam verbs, its screen messages and its group are deleted (5.2) | `UI/GloopsRecorderUI.cs`, verbs `ParsekFlight.cs:16978`+, retirement `UI/UiComplexityMode.cs:140-143` |
| H10 | The 20-clone overlap cap silently RAISES the typed loop period while the Period cell keeps showing the typed value. STALE + FIXED 2026-10-01: the manual-mode cell has shown the flown (cap-raised) period in amber since April; its hover now names the typed value and the 20-copy reason in the row's unit (`RecordingsTableUI.BuildLoopPeriodCellView`). An `auto` row still shows the shared Settings launch gap | `ParsekConfig.cs:150`, `:168`; `GhostPlaybackLogic.WarpLoopPolicy.cs:469`; verdict `GhostPlaybackEngine.cs:976` |
| H11 | Render zones, warp-hide and loop-spawn thresholds: ghosts stop drawing at 120 km, stop spawning past 50 km, lose part-event visuals past 10 km, lose FX past 10x warp and vanish past 50x. Every one reads as a bug | `ParsekConfig.cs:41`, `:71`, `:73-74`, `:327`, `:333`; `RenderingZoneManager.cs:31`, `:62`, `:76` |
| H12 | 20 playback skip reasons; one has a control | `GhostPlaybackEvents.cs:5-56`, counters `:110-133`, log `GhostPlaybackEngine.cs:893-914` |
| H13 | `historical-not-replayed`: a recording the player only moved forward past is completely inert - no ghost, no map icon, no terminal spawn | `PlaybackScopeTracker.cs:34` |
| H14 | 15 + 6 spawn refusals, and `TerminalOrbitSpawnSafety` can latch a recording permanently unspawnable | `GhostPlaybackLogic.cs:8031-8215`; `VesselSpawner.cs:1921`+; `TerminalOrbitSpawnSafety.cs:273`, `:296` |
| H15 | Every watch-mode auto-exit and 4 of 5 entry refusals are silent; only the watch range case (50 km) posts | `WatchModeController.cs:2672`, `:2695`, `:2773`, `:3652`, `:3730`, `:1788`, `:1800`, `:1816`, message `:1839` |
| D2 | `SpawnWarningUI.ShouldShowWarning` / `FormatWarningText` and `SpawnCollisionDetector.CheckWarningProximity` are dead, so the pre-spawn collision warning does not exist in game | `SpawnWarningUI.cs:23`, `:40`; `SpawnCollisionDetector.cs:973` |
| D3 | `GhostCommNetRelay` is dead while a live Harmony patch cites it as the justification for destroying each ghost's `CommNetVessel` | `GhostCommNetRelay.cs:35`, `:207`, `:239`, `:389`; `Patches/GhostVesselLoadPatch.cs:446`, `:459` |
| D10 | `IsOverlapPerInstanceGateOn()` returns a constant; the documented OFF branch cannot execute | `GhostMapPresence.cs:76`, branch `:11416-11433` |
| D11 | `UIMode.TrackingStation` is never constructed, so `CanOfferGhostOnlyDelete`'s TS branch is dead | `UI/RecordingsTableUI.cs:4613`, `ParsekUI.cs:11` |
| P1 | The per-recording playback checkbox: the map icon, orbit line, TS row and the KSC terminal-vessel spawn all ignore `PlaybackEnabled` (bug #433). RULED + FIXED 2026-09-14 on the RENDER surfaces (see 5.2); the KSC terminal-vessel spawn stays, by the same ruling | tooltip `UI/RecordingsTableUI.cs:1849`; `GhostMapPresence*.cs` / `ParsekTrackingStation.cs` never read it; `ParsekKSC.cs:373-396` |
| P2 | The Period cell shows the typed value, not the cadence being flown. FIXED 2026-10-01 (see H10): the read-out is the flown cadence, the hover says `Period raised from 5s to 6s to fit the overlap cap - at most 20 copies of this flight can play at once.` | header tooltip `UI/RecordingsTableUI.cs:1341`, engine `GhostPlaybackLogic.WarpLoopPolicy.cs:469` |
| P4 | ~~Real Spawn Control's row `Warp` (on a `Ready` row) performs a time jump only; whether a vessel appears is then decided by 15 silent refusals, and an invalid jump is itself silent~~ FIXED 2026-10-24: the button reads `Warp`, the hovers say `is due to spawn`, rows the spawner always refuses are not listed, and a spawn-time refusal is told once after the Warp (`SpawnWarpOutcomeWatch`); the invalid jump stays log-only (a `Ready` row's spawn time is ahead of the clock, and a refused jump changes nothing) | `UI/SpawnControlPresentation.cs`, `ParsekFlight.WarpToRecordingEnd`, `SpawnWarpOutcome.cs` |
| P13 | ~~The Gloops idle label says `Ghost-only - loops by default` while the code sets `LoopPlayback = false`; the class doc says the opposite of the label~~ RESOLVED 2026-10-05: the window is deleted (5.2) | `UI/GloopsRecorderUI.cs:333`, `ParsekFlight.cs:17090`, doc `:8-10` |

**7. Settings, diagnostics, test runner, automation seams** (18 HIDDEN, 3 DEAD, 3 promised)

| id | item | file:line |
|---|---|---|
| H3 | The whole `Diagnostics/` subsystem's output (1,680 lines - storage breakdown, playback budget, ghost tier counts, memory/LOD) reaches the player only as `KSP.log` text, and in Basic even the button is gone | `Diagnostics/DiagnosticsComputation.cs:544`, button `UI/SettingsWindowUI.cs:671`, roadmap claim `docs/roadmap.md:188-199` |
| H4 | 36 command-seam verbs and 5 `PARSEK_*` env hooks, three with no player twin (`CaptureScreenshot`, `DumpGuiTree`, `ExportRenderManifest`) | `TestCommands/TestCommandVerbs.cs:56-233`, `InGameTests/TestRunnerShortcut.cs:69`-`:80` |
| H5 | `autoRecordOnLaunch` / `autoRecordOnEva` / `autoRecordOnFirstModificationAfterSwitch`: drawn nowhere, clamped `true` on every load, still documented as Settings toggles | `ParsekSettings.cs:38`, `:40`, `:42`, clamp `:293-295`; `docs/user-guide.md:320`, `:324` |
| H6 | `autoMerge`: clamped `true`, and the guide tells the player to turn it off | `ParsekSettings.cs:71`, clamp `:296`; `docs/user-guide.md:57` |
| H7 | `forceFaithfulLoopPlayback`: decides whether a looped interplanetary mission replays verbatim or re-aims, with no player control | `ParsekSettings.cs:251`, clamp `:297` |
| H8 | `LandingBodyAlignmentMode` pinned Loose as an `internal const`; `Drop` / `Tight` reachable only from tests | `ParsekSettings.cs:237` |
| H9 | In Basic - the DEFAULT for a new install - the loop period, recorder fidelity and verbose logging have no in-game control, and there is no Career window either (Kerbals is visible in Basic since 2026-09-22) | `UI/UiComplexityMode.cs:185-187`, `:256`, `:181-182` |
| D12 | Five reserved seam verbs answering `not-implemented-v1`; three documented as never to be implemented | `TestCommands/TestCommandVerbs.cs:248-255` |
| D15 | ~~The Basic-disabled-while-Gloops-recording guard and its hint string, which no player can produce~~ RESOLVED 2026-10-05: the guard and the hint are deleted with the Gloops recorder (5.2) | `UI/SettingsWindowUI.cs:505`, `:514` |
| D17 | The legacy sampling-threshold migration, which only fires for pre-preset config keys nothing has written since | `ParsekSettings.cs:395`, `:425-445` |
| P8 | `Defaults` resets 9 values and skips `ghostAudioVolume` and `uiComplexityMode`, both drawn in the same window | `UI/SettingsWindowUI.cs:416`, defaults `UI/SettingsWindowPresentation.cs:55-66`, skipped `:591`, `:488` |
| P14 | Five shipped user-guide claims with no code behind them: the Timeline `L` toggle, the Timeline footer counts, the Ghosts settings table, `Show ghosts in Tracking Station`, and pin-on-click | `docs/user-guide.md:111`, `:115`, `:336`; pinning is RIGHT-click (`MapMarkerRenderer.cs:349`) |
| P16 | The Settings-launched Test Runner claims Ctrl+Shift+T toggles it; the shortcut opens a SECOND identically titled window | `UI/TestRunnerUI.cs:498` vs `InGameTests/TestRunnerShortcut.cs:162-171` |

## 5. Findings register

Item ids are the research note's list B (`P*`) and list C (`D*`); `I` marks a finding recorded
in the inventory's own "surprising things" and "honourable mentions" sections. The triage is the
supervisor's 2026-09-11 ruling.

### 5.1 Fixed on branch `gui-fixes-1`

Each lands with a CHANGELOG entry under the current version; the entry names are given so the
reviewer can match doc to diff. No fix approach is restated here.

| id | item | CHANGELOG entry it carries |
|---|---|---|
| P5 | `Wipe All Game Actions (N)` and its confirm text name the ledger; the handler clears milestones only | Fixed: the milestone wipe button and dialog say what they delete |
| P8 | Settings `Defaults` skips `ghostAudioVolume` and `uiComplexityMode` | Fixed: Defaults resets ghost audio; the button tooltip scopes the claim |
| P16 | The Settings-launched Test Runner claims Ctrl+Shift+T toggles it | Fixed: Test Runner footer text names the window the shortcut opens |
| P17 | Group hide-all bypasses the per-row Unfinished-Flight refusal (and its mirror, the unhide path) | Fixed: folder Archive honours the Unfinished-Flight guard |
| P18 | The Settings launcher tooltip advertises the retired Recording section | Fixed: Settings launcher tooltip names the sections that draw |
| P21 | The chapter tri-state toggle has no tooltip and escapes the Basic gate | Fixed: chapter include toggle is gated and described like its siblings |
| P22 | `CommitTreeFlight` and `RouteCreationDialog` docstrings name removed entry points | Fixed: corrected stale entry-point docstrings |
| P14 | `docs/user-guide.md` claims with no code behind them (Timeline `L`, footer counts, the Ghosts settings table, "Show ghosts in Tracking Station", the auto-record / autoMerge toggles) | Docs: user guide matches the shipped settings and Timeline controls |
| P6 | Kerbals Outcomes GoTo does nothing unless the Timeline is already open | Fixed: Kerbals outcome cross-link opens the Timeline like its sibling |
| P12 | Timeline `R` on a non-launch row rewinds the PARENT launch | Fixed: Timeline suppresses Rewind on non-launch rows |
| I | Milestones `Rewards` overflows its 180 px pin (two three-part cells render at height 36 in a 21 px grid, `ksc-career-milestones-advanced.gui.json`) | Fixed: Milestones Rewards column fits its content |
| I | Four `UiSurface` keys have zero `IsVisible` call sites; `HiddenSurfaces` has no consumer | Fixed: the four main-window launchers are wired through the gate |
| I | `basicUiMode` is a dead field with a false comment (`UI/MissionsWindowUI.cs:281`) | Fixed: removed the dead basicUiMode field |
| D2 | `SpawnWarningUI.ShouldShowWarning` / `FormatWarningText` + `SpawnCollisionDetector.CheckWarningProximity` are dead | Fixed: pre-spawn collision warning wired into Spawn Control, or removed |
| D4 | `RouteCreationDialog` (whole modal, test-only callers) | Removed: the unreachable post-commit route dialog |
| D9 | Four `RecordingStore` operations with no production caller, three destructive | Removed: unused RecordingStore mutators |
| D10 | `IsOverlapPerInstanceGateOn()` returns a constant; the documented OFF branch is unreachable | Removed: the overlap per-instance rollback switch |
| D11 | `UIMode.TrackingStation` is never constructed | Removed: the unreachable Tracking Station UI mode |
| D13 | Four orphaned helpers (`GameActionDisplay.GetCategory`, `KerbalsModule.IsKerbalAvailable`, `MissionIntervalSelection.IsVesselIncluded`, `WatchModeController.FinalizeAutomaticExitForTesting`) | Removed: orphaned UI and module helpers |
| D16 | `BuildPeriodStateTooltip(locked: true)` cannot fire | Removed: the unreachable locked-period tooltip branch |
| D17 | The legacy sampling-threshold migration | Removed: the pre-preset sampling migration |
| D-list | `MissionDeleteDisabledReason()` returns a constant; the rewind-point disk readout shows `0 B, 0 files` on a FAILED scan | Fixed: mission delete reason and rewind-point disk readout tell the truth |

Not touched here by ruling: the pre-switch dialog sharing the `ParsekMerge` dialog name
(`MergeDialog.cs:730` vs the matcher at `TestCommands/ParsekTestCommandAddon.cs:2536`) is being
fixed on the sibling branch `gui-census-ops`; and `DrawRecordingTooltip` is held for a decision
(5.2).

### 5.2 Filed for decision

These change no behavior on `gui-fixes-1`. Each needs an operator answer before it can be
scoped; the five below carry the weight.

**Should the Tracking Station have a Parsek control surface at all? ANSWERED 2026-10-01 (operator): (a) - no TS control surface, add no controls; the user guide was corrected to describe what the TS shows (presence, orbit lines, targeting, the Warp to Spawn popup) and where the controls live (the Parsek window in Flight / KSC).** The question as filed: Ghosts get full TS
presence - list rows, orbit lines, markers, a selection popup, targeting - and the scene hosts
no Parsek window, no toolbar button and no launcher; `ParsekTrackingStation.cs:390-391` states
the consequence in place, and `UIMode.TrackingStation` exists as an enum member nothing
constructs. Missions and routes are advertised as looping "in flight, the Space Center, and the
Tracking Station" (`docs/user-guide.md:160`), so the TS is the one scene where a player sees the
most ghosts and can do the least with them. The no-new-UI-surfaces rule applies with full force,
which makes this a question rather than a task: is the answer (a) nothing, and the user guide's
sentence is the thing that changes; (b) wording inside the existing TS ghost popup
(`ParsekTrackingStation.cs:1276`), which is the only Parsek surface the scene already has; or
(c) a real window, which would be the first new surface in the mod's history and needs an
explicit exception?

**What should the per-recording playback checkbox mean? ANSWERED 2026-09-14: no ghost
anywhere, career effect untouched.** The question as filed: its tooltip said "Unticked, the
flight stays recorded but no ghost appears", and `PlaybackEnabled` was read by `ParsekKSC.cs`,
`ParsekFlight.cs`, `GhostPlaybackLogic*.cs` and `RecordingOptimizer.cs` only. `GhostMapPresence*.cs`
and `ParsekTrackingStation.cs` never read it, so the map icon, the orbit line and the TS list row
survived an unticked box, and `ParsekKSC.cs`'s past-end branch still spawned the terminal vessel
(bug #433). THE OPERATOR RULING took the first option and drew the line exactly where the filed
"Decision" paragraph asked: the checkbox now means no ghost on any RENDER surface - the world
ghost, the map icon, the stock orbit line, the Tracking Station row, the non-proto atmospheric
marker and the trajectory polyline - while the recording's CAREER effect is deliberately
unchanged, because ticking a box off is a view decision and rewriting what the career ends up
holding is a bigger promise than the tooltip makes. So the terminal-vessel spawn still fires for a
hidden recording, and bug #433's visibility-only reject stays exactly as it was. The tooltip now
names where the ghost disappears from ("no ghost appears anywhere - world, map or Tracking
Station"). Implementation and the four gated draw authorities:
`docs/dev/design-map-ts-render-architecture.md` Appendix A, "The playback tick box is a
whole-presence gate". Live proof: `harness/scenarios/GUI-9-playback-toggle-map-scope.toml`, which
exists because map and TS presence is the one surface a unit test cannot see.

**Should a silent ledger rewrite stay silent?** The recalc-and-patch pipeline rewrites funds,
science, reputation, the tech tree, facility levels, progress nodes and the live
`ContractSystem` (14 call sites from `LedgerOrchestrator.cs:1837`, applied by
`KspStatePatcher.cs:61`), and the entire subsystem has exactly one player-facing message - the
drawdown clamp toast at `KspStatePatcher.cs:3514`, latched once per session, after which every
further divergence is Warn-log only. Alongside it sat two unarmed safety gates. The
rewind read-back one is **decided (operator 2026-09-14): the guard stays warn-and-proceed and
the abort option is retired**, because the abort was not fail-closed (the guard clears in
`RewindInvoker.cs`'s `finally` while the ReFly marker keeps `authoritativeReduction=true`, so
the next unguarded recalc writes the same target), it would break a DESIGNED rewind (a Step-3b
resurrected-recovery retirement legitimately puts the target below both witnesses), it would
skip the whole economy/tech/contracts patch after the crew roster was already applied, and it
never fired in 57 armed rewinds across 665 collected logs; the field is deleted and the WARN
now states the measured meaning instead of "possible silent career corruption" (rationale:
`docs/dev/done/ledger-state-reconstruction-audit.md` §8 rec #1). Still open:
`LedgerOrchestrator.CanAffordFundsSpending:6500` has no production caller (the route dispatch
gate of PR #2159 called it until logistics-without-money phase 1 removed that gate) while
`Patches/FacilityUpgradePatch.cs:36` states that funds affordability is deliberately unchecked
(science IS enforced at `Patches/TechResearchPatch.cs:78`). Two decisions left: arm the funds
gate or delete it and accept the asymmetry with science; and decide whether a career-altering
rewrite deserves more than one latched toast - remembering that the answer
"nothing" is the house default and that the only sanctioned channels are an existing tooltip or
a one-shot message for an event that actually changed something.

**What happens to the five hidden clamped settings, and to the user guide that still documents
them?** `autoRecordOnLaunch` / `autoRecordOnEva` / `autoRecordOnFirstModificationAfterSwitch`
and `autoMerge` are clamped `true` and `forceFaithfulLoopPlayback` clamped `false` on every load
(`ParsekSettings.cs:290-297`), by the 2026-08-27 simplification, and the shipped guide still
tells the player to change three of them (`docs/user-guide.md:320`, `:324`, `:57`). The guide
half is being fixed under P14. The remaining question is the fields: do they stay as
harness-pinned hidden fields (the status quo, with `TestCommands/SettingWhitelist.cs` as the
only writer), or does the clamp become the value and the field disappear? Attached to the same
answer: ~~the stock Difficulty-Settings screen draws five other Parsek settings whose edits are
silently reverted by the sidecar (P7, `ParsekSettingsPersistence.cs:229-272`) - hide them from
the stock screen, or honour them?~~ ANSWERED 2026-09-14: hidden, and not just those five. The
ruling is that every Parsek setting is a runtime debugging or preference option belonging only
to Parsek's own Settings window, so `ParsekSettings.GameMode` now returns
`GameParameters.GameMode.NONE` (`ParsekSettings.cs:56`) and KSP's Difficulty Options screen
builds NO Parsek section - the six `CustomParameterUI` toggles and the two numeric controls
(`samplingDensity`, `ghostAudioVolume`) alike. Decompiled KSP 1.12.5 `DifficultyOptionsMenu`
skips a node when `(customParamNode.GameMode & currentGameModeFilter) == 0`, before it reads any
member or attribute, and the `listDictionary.Add(node.Section, ...)` that creates the section and
its tab sits inside that loop; dropping the attributes instead would have left an empty "Parsek"
tab, since a node that produced no controls gets a blank label. Storage is untouched
(`ParameterNode.Save` writes every public field regardless of `GameMode`), so existing saves keep
every key and the sidecar, Settings window and harness `SetSetting` seam all behave as before.
Pinned by `ParsekSettingsTests.StockDifficultyScreen_DrawsNoParsekSection`. This leaves the
hidden-clamped-fields half of the question open. And `D5`: the deferred post-transition Merge/Discard dialog was
unreachable in shipping play because `autoMerge` is clamped. DECIDED + DONE 2026-11-06: retired (OnLoad
always commits a pending tree it finds outside FLIGHT; the pre-transition dialog stays).

**Is Gloops retired, or is it coming back? ANSWERED 2026-10-05 (owner): delete the subsystem. The Gloops recorder, its window, launcher, `UiSurface` key, Basic-mode guard, group, seam verbs and lanes are gone from Parsek, which resolves D1, D15, H2 and P13; Gloops is planned as a separate mod (`docs/dev/gloops-recorder-design.md`).** The question as filed: it was in the worst of both states: the
launcher was retired in BOTH modes (`UI/UiComplexityMode.cs:140-143`), so the window, its 377
lines, its three controls, its seven screen messages, its recordings group and every downstream
Gloops branch are exercised by nothing but the harness seam - while the code, the seam verb, the
tests and a census label (`flight-gloops-advanced`) all still carry it. Three dead findings hang
off that state: D1 (the launcher block), D15 (a Basic-disabled guard and a player-facing hint
string no player can produce), and P13 (the idle label says "loops by default" while
`ParsekFlight.cs:17090` sets `LoopPlayback = false`, and the class doc says the opposite of the
label). Re-offering it is not a one-line change - `MainButtonGloops` has no `case` in the Basic
switch, so flipping `IsRetired` throws until a Basic decision is added. Delete the subsystem, or
un-retire it with a Basic decision?

One line each for the rest:

| id | the decision needed |
|---|---|
| P2 | The 20-clone cap silently raises the loop period while the Period cell shows the typed value: show the effective period with a tooltip, or leave the cap invisible? DECIDED + FIXED 2026-10-01: show it, typed value and reason on the hover |
| P3 | The route Interval field snaps to `N x transit` and overwrites the typed value: show the snapped value and why in the existing tooltip, or accept the silent rewrite? DECIDED + FIXED (flat hover already explained the snap; windowed field greyed with the reason 2026-10-24) |
| P4 | Real Spawn Control's row `Warp` has 15 silent refusals behind it: put the refusal reason in the existing disabled-hover echo, or rename the button to the action it performs? DECIDED + FIXED 2026-10-24 (owner: one message after the Warp): renamed `Warp` earlier; the refusals found only at spawn time cannot use the hover (the row leaves the list once the spawn time passes), so one message after the Warp names them |
| P9 | Rename refusals (mission, group, re-parent) discard the typed name with a Warn: keep the field content and show the reason in the row tooltip, or leave it? DECIDED + FIXED 2026-10-24 (owner: go with the recommendation): the rule in the existing folder hover and a mission header hover; the field still closes; re-parent needs nothing (the picker offers no cycle-making parent) |
| P10 | The mission `Log` is built from the tree and ignores the mission's include set, so clones render identical logs under different titles: is that the intended contract? DECIDED + FIXED 2026-10-01: no; the Log follows the mission's include set (MISSION-LOG-REWORK) |
| P11 | `Merged, but could not seal - seal it from the Timeline window` names a control that cannot exist in exactly that state: reword, or make the control exist? DECIDED + FIXED 2026-10-24: reworded to `Merged, but the Re-Fly slot could not be sealed`; since 2026-12-29 `Merged, but the flight could not be sealed` |
| P19 | The Candidates empty-state sentence tells the player to do what the near-miss list below shows they already did: reword, or suppress it when near-misses exist? DECIDED + FIXED 2026-10-24: reworded to point at the near-miss list when it has rows |
| P20 | Four route cells read `Stops[0]` only while `RouteBuilder` builds multi-stop routes: is multi-stop display in scope, or should the labels be scoped to the first stop? CLOSED 2026-10-01: every stop is shown (section 4, P20) |
| D3 | `GhostCommNetRelay` is dead while `GhostCommNetVesselPatch` cites it as the justification for destroying each ghost's `CommNetVessel`: do ghost relays contribute to CommNet or not? RULED A 2026-09-26: yes; rebuilt as `GhostCommNet` / `GhostCommNetManager` (design 15.6, todo GUI-D3) |
| D6 | `MissionSelection` and `Mission.ExcludedThroughLineHeadIds` are persisted but never written: removal touches the mission save schema, so does it go now or wait for a generation bump? DECIDED + DONE 2026-11-06: deleted now, no bump (retired-key rule); the key is consumed and dropped on save |
| D8 | The legacy `SupersedeCommit` public surfaces are kept alive only by their in-game tests, which therefore prove something the product does not run: delete both, or re-point the tests? DECIDED + DONE 2026-11-06: test-only seams allowed, named `*ForTesting`; seven key Re-Fly commit cells re-pointed at `MergeJournalOrchestrator.RunMerge` |
| D18 | The virtual Unfinished Flights hide-all branch is unreachable; P17's fix should make the ordinary path carry the same guard: verify after, then decide whether the branch stays |
| I | `DrawRecordingTooltip` (`UI/RecordingsTableUI.cs:5451`) is a fully unit-tested 78-line hover panel with no caller, and the SOLE production caller of `FormatResourceManifest` / `FormatInventoryManifest` / `FormatCrewManifest`: wire it back, or delete it and three green formatter test suites with it? DECIDED + DONE 2026-11-06: wired back as one line in the Status hover (`FormatManifestChangeSummary`); the panel and the multi-line formatters deleted |
| exposure | 46 `InfoRateLimited` / `WarnRateLimited` sites mean a Logistics Pause / Activate / Send Once / Create click can no-op invisibly: is a log-only refusal acceptable for a click the player made? CLOSED 2026-11-06: already fixed, every refusable Logistics button is drawn only where it is accepted or greyed with its reason |
| tooling | the `StockUiOverlay` stock-control annotations (R&D, Astronaut Complex, Mission Control; badges until 2026-09-25) are invisible to the GuiTree recorder (uGUI) and their explanation text is hover-only: is a uGUI capture path worth building? |

The eight empty-surface captures, the 21 unphotographed dialogs and the 7 unphotographed
overlays are covered by section 6 and carry no todo entry of their own.

## 6. Coverage plan

### 6.0 What the wave-6 seam ops unlock (2026-09-21)

The read-only state audit of 2026-09-21 enumerated about 380 visibly distinct window states
against about 150 captured. Five automation-only seam additions landed for the reachable
part of the gap. This table is what a spec author aims a lane at; the exact steps are in the
wave-6 lane plan, the grammar and refusals in
`docs/dev/design-autotest-command-seam.md` -> `#### UiAction`.

| seam addition | states it unlocks | window |
| --- | --- | --- |
| `op=state key=srcRecordings\|srcActions\|srcEvents` | the three source-OFF row-population branches, all reading `true` in every existing dump | Timeline |
| `op=state key=archived` | the Recordings tab's Archive header filter ON (archived rows listed there; zero hosts carry one today) | Missions |
| `op=state key=customRange` + `key=preset` | the Custom range (the window's only two sliders; between 2026-09-24 PR #1792 and the preset-row revert the key opened a Time fold), the `From:` / `To:` labels (zero hits), the four ranged presets and the active-range readout (that readout was removed 2026-09-25) | Timeline |
| `op=state key=scrollY` | the window's first scrolled PNG. Note the dump already carried below-fold content with full rects, so this buys the PICTURE, not the data | Timeline, Missions (Missions tab, 2026-12-26) |
| `op=state key=expandedStats` | (REMOVED 2026-09-26 with the Recordings tab's Info toggle; the key no longer exists) | - |
| ~~`op=state key=archivedMissions`~~ (removed 2026-09-30; the archive filter became per-mission Collapse, `op=expand key=mission:<id>`) | whole missions dropping out; the only way to exercise `DisplayBlockRendersAnything` and the corner-connector precedence table | Missions (Missions tab) |
| `op=sort` | 20 Missions sort states, 16 Logistics, 10 Spawn Control - all zero captured, and each is materially different (the arrow moves AND the row order does, including group-vs-recording interleaving) | Missions, Logistics, Spawn Control |
| `op=select key=vessel:` | the greyed include-OFF row and the `" (partial)"` suffix, which test the non-cascading `ExcludedIntervalKeys` contract | Missions |
| `op=select key=link:` | the foreign partner-journey subtree - an entire recursive renderer with zero coverage | Missions |
| `op=edit field=recordingname\|groupname\|missiontitle\|vesselname` | four label-becomes-a-text-field layout changes (`vesselname`: the Missions tab's ship-row rename, 2026-12-04) | Missions |
| `op=raise popup=deleteroute\|deletedormantroute` | the two Logistics delete modals, PNG-only (a `PopupDialog` is uGUI and contributes zero nodes to any dump). `popup=createroute` left 2026-12-12 with the `Create Supply Route?` confirm; its successor, the Route Trim window's create form, opens through `op=target window=routetrim mission=` and is driven by `op=trim` | Logistics |
| `op=run await=false` | the Test Runner's RUNNING control bar - Run All / Run+ / Reset disabled, Cancel enabled, a yellow Running row. The awaiting form can never photograph it, returning only once the batch has ended | Test Runner x2 |
| `RouteCommand action=link\|unlink\|set-cadence` | the `Unlink` button, the `Round-trip linked to 'X'` note, `WaitingForPartner`, and the `-` stepper enabled at a cadence of 2 or more | Logistics |
| `selectedIndex` in the dump | not a state: it makes every tab verdict READABLE from a dump instead of derived from the tab body, which is how every tab row in the audit had to be established | all tabbed windows |

TWO LANE RULES THE OPS CANNOT ENFORCE. `op=select` and `op=state key=archived` write state
that PERSISTS with the save (`Mission.ExcludedIntervalKeys` /
`IncludedForeignDockLinkIds` through the Mission codec; `GroupHierarchyStore.HideActive`
with the save), so a lane using either runs on a THROWAWAY staged copy of its fixture. And
every op in this family answers OK over a surface the current complexity mode is not
drawing, so a lane selects its tab and sets Advanced before it captures.

WHAT STAYS UNREACHABLE, so no lane should be aimed at it: about 60 hover / disabled-reason
strings (measured, not assumed - `focus=true nudge=true` delivered a real `WM_MOUSEMOVE`
and `GUI.tooltip` was still empty), the map marker label and its
sticky icon alpha, and `popup=rewind` on the whole committed fixture set. Full reasoning:
`docs/dev/todo-and-known-bugs.md` -> `GUI-SEAM-WAVE6-RESIDUE-2026-09-21`.

### 6.0.1 The lanes flown against those ops (2026-09-22), and seven predictions the sources and the flights corrected

FOUR LANES CLAIM THE TABLE ABOVE, all FLOWN PASS 2026-09-22 on one pinned automation DLL
(`d3a4dbbfc23d9d1e9c6cd166075c53e769e3e89d8629b6cfcfb3b89fd0f5518e`), nine flights, every
lane's final verdict PASS on attempt 1 at 55-88 s: `GUI-24-census-timeline-filters`
(`fixtures/local-saves/c1-gui`, SPACECENTER - every Timeline row of the table above, and
NOT the Career `pending:` row, whose two steps that lane dropped - see below),
`GUI-25-census-missions-state-sort-edit` (`interbody-route-recorded`,
SPACECENTER - both archive keys, four `op=sort` states (the `expandedStats` step became the
Phase sort when the Info toggle was removed 2026-09-26), all three
`op=edit` editors, the Logistics sort, `popup=deleteroute` and the link + cadence pair),
`GUI-26-census-createroute-and-running-batch` (`rover-route-recorded`, SPACECENTER -
`popup=createroute`, since 2026-12-12 the Route Trim window's create form, and
`op=run await=false`) and `GUI-27-census-missions-include`
(`bdock-recorded`, SPACECENTER - `op=select` in all three forms). Their status rows are in
`autotest-status.md` under "The GUI census, wave 6".

FOUR ROWS OF THE 6.0 TABLE PREDICTED MORE THAN THE SOURCES DELIVER, corrected in place
rather than left to mislead the next author. Each was re-derived from the committed bytes
or from the applier, not from the op's name:

  * the **`key=archived`** row's archived ROWS, and the **`key=archivedMissions`**
    row's "whole missions dropping out", need a host with an archived recording or an
    archived mission. NO FIXTURE AND NOT THE OPERATOR'S OWN CAREER HAS EITHER: the `hidden`
    key is written only when true and appears ZERO times across all 59 fixture directories
    and in `c1/persistent.sfs`, and `archived` reads `False` in all 9 of its occurrences.
    Both keys therefore buy the FILTER CONTROL moving (readable in the dump, which records
    a toggle's own `value`) and nothing else, so `DisplayBlockRendersAnything` and the
    corner-connector precedence table stay uncovered.
  * the **`op=sort`** row's "10 Spawn Control" states are UNREACHABLE THROUGH THE SEAM.
    `op=sort` refuses a closed window, and `SpawnControlUI.DrawIfOpen` force-closes itself
    on its first draw with no nearby spawn candidate - which GUI-2 already measured and
    pins. The Missions and Logistics halves are unaffected and are what GUI-25 claims.
  * the **`op=select key=vessel:`** row's `" (partial)"` SUFFIX is not expressible by that
    op. It resolves a ROW (by `OwnerHeadId`, else by any one of that row's interval keys)
    and then applies `ApplyVesselInclusion` over ALL of that row's own keys, so
    `ClassifyInclusion` answers `All` or `None` and never `Partial`. The greyed include-OFF
    row IS bought, and GUI-27 additionally takes the mixed tab (one vessel excluded among
    included siblings), which is the shape a player produces.
  * the **`op=raise popup=deletedormantroute`** third of the Logistics-modal row has NO
    HOST: `RouteStore.DormantRoutes` is disjoint from `CommittedRoutes` and no committed
    fixture carries a dormant entry, so GUI-25 declares that raise as a REJECTED naming the
    reason. The other two modals are photographed, on two different hosts - a host with
    routes has no live candidate and a host with candidates has no routes.

AND THREE MORE THE FLIGHTS CORRECTED, each measured rather than reasoned, and each a run
that PASSED every pinned line over a picture showing the wrong thing:

  * the **`op=raise popup=...`** row's PNG-only note is right about the dump and silent
    about the thing that actually breaks the picture: a `PopupDialog` is uGUI and KSP's
    legacy IMGUI pass paints OVER it, so a full-width Parsek window over the screen centre
    HIDES the modal in the capture while `op=dialog` reports `open=true count=1`. Both
    Logistics modals were invisible in their first captures; both lanes now `op=close` the
    covering window before the raise.
  * the **`op=run await=false`** row promises the RUNNING control bar and delivers a RACE:
    `running=` is read at DISPATCH, and an eight-cell `TrajectoryMath` batch completed in
    149 ms before the screenshot landed, so the PNG read `idle | 8 passed` with `Cancel`
    greyed. A category whose batch outlives the seam's command poll is required;
    `Periodicity` (nine batch-eligible Lambert-solving cells) is the one this wave uses,
    and the re-flight reads `RUNNING | 2 passed 0 failed 4 skipped` with `Cancel` enabled.
  * the **`op=edit field=recordingname`** row needs a row the seam can DRAW, and
    `op=expand key=all` cannot open every block that hides one: the Recordings tab draws
    two collapsible block kinds and only `DrawChainBlock`'s `ChainId` is enumerated, while
    `DrawGroupedRecordingBlock` keys its block `"<groupName>::<identity>"`. `key=all`
    answered `changed=29 expanded=52 total=52` and a multi-member grouped block still drew
    collapsed, so the editor answered `edit-not-drawn`. Key such an edit to a single-member
    block, or add a `block:` expand prefix.

All seven are filed as `GUI-CENSUS-WAVE6-RESIDUE-2026-09-22` in
`docs/dev/todo-and-known-bugs.md`.

The spec for the next census lanes. Grouped by the three causes from section 2; within each
group the cheapest route is named, with the fixture and the verb steps. No TOML here - the lane
authoring is the implementing task's job.

WAVE 2 IS AUTHORED AND FLOWN (authored 2026-09-11 on branch `gui-census-lanes`, read the same
day), so the tables below carry a LANE column naming the spec and the capture label that pays
each row, or the reason nothing does. Six lanes, all on COMMITTED fixtures:
`GUI-3-census-logistics-routes`, `GUI-4-census-missions-docked`, `GUI-5-census-career-ksc`,
`GUI-6-census-flight-playback`, `GUI-7-census-flight-recording`, `GUI-8-census-empty-states`.
Their status rows are in `autotest-status.md` under "The GUI census, wave 2"; each spec's own
header names the rows below that it claims and the ones it cannot reach.

THE READING RUNS: `2026-09-11_1548` / `_1551` / `_1553` / `_1556` / `_1559` / `_1601`, in lane
order, ALL SIX PASS ON ATTEMPT 1 (80 / 67 / 66 / 74 / 59 / 61 s wall), 79 captures with 79
dumps, every dump `patched=17/17`, `recordFaults=0`, every step met, `expectations mismatches=0`
on all six. WHAT THE RUNS REFUTED, recorded here because a row that claims a picture the run
did not take is worse than a row that claims nothing:

  * the **Career Contracts** row's "nine live contracts" - `career-earned-ksc`'s nine
    `CONTRACT` nodes are all `state = Offered`, and the tab lists ACTIVE (accepted) contracts
    only, so `cek-career-contracts-advanced` reads `Active (0)` / `(no active contracts)`. THIS
    IS THE THIRD ROW OF THIS SECTION READ OFF A NODE COUNT RATHER THAN OFF THE `state =` VALUES
    (the facilities and strategies rows were the first two, corrected below), so the lesson is
    now mechanical: grep the VALUES, never the node names.
  * the **in-world ghost labels** third of the flight row - zero `SpawnWarningUI` producers
    fired on GUI-6 (no `spawn abandoned` / `spawn blocked` / `chain terminated` line anywhere in
    its log), so that surface still has no picture. `Active Ghosts > 0` and the two non-`Idle`
    status values DID land.
  * **both hover echoes** - the cursor lands and the hover does not paint, on all four
    captures. See the `pointer` row of 6.2 and
    GUI-CENSUS-POINTER-LANDS-BUT-HOVER-DOES-NOT-PAINT.
  * the **`Rewind/FF` filter mode** GUI-4 was chosen for - `bdock-recorded`'s three
    `REWIND_POINTS/POINT` entries are SEPARATION RewindPoints and they populate the `Re-Fly`
    view (`bd-timeline-refly-advanced`, two `Unfinished Flight:` rows with `Fly` / `Seal` /
    `GoTo`), not `Rewind/FF`, which needs `TimelineWindowUI.ShouldShowRewindButton` -> a
    recording owning a LAUNCH rewind save. That fixture has zero `rewindSaveFileName` keys, so
    `bd-timeline-rewindff-advanced` is the EMPTY form and no committed fixture populates that
    view.

WHAT THE RUNS CONFIRMED, beyond the rows: Real Spawn Control opens and holds on a candidate
host, all three excluded window hosts are reachable, `op=expand key=all` buys the largest
un-photographed cluster in one step, and the `op=dialog` negative holds six times over.

TWO ROWS OF THIS TABLE WERE WRONG and are corrected in place rather than left to mislead the
next author. Both were read off the fixture names rather than off the fixtures' bytes:
`career-earned-ksc` does NOT carry upgraded facilities (all ten
`ScenarioUpgradeableFacilities` entries read `lvl = 0`), and `strategy-career` does NOT carry
an active strategy (its `STRATEGIES` node is EMPTY by construction - it seeds `rep = 25` so
`L3`'s in-game cell can ACTIVATE `LeadershipInitiative` at run time, and that cell's `finally`
restores the pool). Both surfaces need a fixture that does not exist; they have moved to the
new-fixture list at the bottom of this section.

### 6.1 The fixture lacked data of that shape (no new machinery)

These need only a different `saveTemplate` and the existing `open` / `rect` / `tab` /
`complexity` ops. They are the cheapest pictures in the whole plan.

| target | fixture | steps beyond the existing sequence | lane / label |
|---|---|---|---|
| Missions / Recordings tab in FLIGHT (the Watch column) | the existing GUI-2 host | insert `op=tab window=missions tab=recordings` before the capture | GUI-6 `play-missions-recordings-flight-advanced` (243 injected rows, not GUI-2's host). PAID: the dump carries the `Watch` column between `Period` and `Rewind`, with the `G` / `W` buttons on the group header row over `Part Showcases (242)` + `Synthetic (1)` |
| Basic-mode Timeline ROWS | the existing GUI-1 host | insert `op=tab window=timeline tab=overview` before the Basic capture; today the Basic label inherits the Advanced pass's Re-Fly filter | GUI-4 `bd-timeline-overview-basic` and GUI-5 `cek-timeline-overview-basic`, both with the explicit `op=tab` this row asks for |
| Timeline in FLIGHT (any view) | the existing GUI-2 host | `op=open window=timeline` + `op=rect` + `op=tab tab=overview` + capture | GUI-6 `play-timeline-overview-flight-advanced`; GUI-7 `b1-timeline-overview-live-advanced` adds the same view over a tree the run itself recorded |
| Kerbals and Career in FLIGHT (all six tabs) | the existing GUI-2 host | both windows are already in the window table with driveable tabs | GUI-6 `play-kerbals-roster-flight-advanced` / `play-kerbals-outcomes-flight-advanced` / `play-career-contracts-sandbox-flight-advanced` (3 of the 6; the three remaining Career tabs in flight are unclaimed - they are the same classes GUI-5 shoots at KSC) |
| Timeline minimum-size rendering | the existing GUI-1 host | a second `op=rect` at 520x150 plus one capture | GUI-4 `bd-timeline-refly-minsize-advanced`, at the 520x150 floor (historical: the floor is 720 since the 2026-09-24 filter redesign; not re-flown) |
| Logistics populated: Active, Paused, `New (not yet run)`, the Send-Once-armed row | `interbody-route-recorded` (Active + Paused, `completedCycles = 0`) or `depot-route-recorded` (Active, `pauseAfterCurrentCycle = True`) | `op=rect` to at least 1410x500 FIRST, or the Name column collapses as it did in the shipped capture | GUI-3 `ib-logistics-collapsed-advanced` (both rows) and `ib-logistics-expanded-advanced` |
| Logistics `Dismissed (N)` header | `interbody-route-recorded` (carries `DISMISSED_ROUTE_CANDIDATES` with two ids) | none | GUI-3 `ib-logistics-collapsed-advanced` / `ib-logistics-expanded-advanced` |
| Logistics Candidates populated | `rover-route-recorded` | none | UNCLAIMED. `interbody-route-recorded` carries a DISMISSED list rather than live candidates, so GUI-3's expanded capture shows the candidate SECTION and not a populated one. Wants a `rover-route-recorded` lane of its own |
| Mission header `Route` button (no Loop) | `depot-route-recorded` / `interbody-route-recorded` / `rover-route-recorded` | none needed to draw it; a click opens Logistics on the route | GUI-3 `ib-missions-missions-collapsed-advanced` / `ib-missions-missions-expanded-advanced` |
| Recordings route-bound greyed Loop toggles (header level) | same three | none; `AnyRecordingRouteBound` scans all committed | GUI-3 `ib-missions-recordings-expanded-advanced` |
| `Docked with <partner>` in the Start event cell's hover; chapter header rows; `Docked partner:` rows | `bdock-recorded` (or `bdock-station-craft` + `bdock-station-pad`, or `bdock-forge-base`) | none; all three draw with no click | GUI-4 `bd-missions-missions-expanded-advanced` / `bd-missions-recordings-expanded-advanced` |
| Vessel-row Fly / Seal | `refly-a-recorded` | none | UNCLAIMED. `refly-a-recorded` is a fourth `saveTemplate` and therefore a seventh lane; GUI-4's `bdock-recorded` corpus has RewindPoints but its rows are not the Unfinished-Flights shape this needs |
| Kerbals reserved / active owner statuses | `eva2-lko-crewed` | none | UNCLAIMED. `eva2-lko-crewed` is a fifth `saveTemplate`. GUI-5 shoots both Kerbals tabs on a career with a real roster, which is the row below this one rather than this one |
| Kerbals and Career empty states | `fresh-career` | none | GUI-8 `fs-kerbals-outcomes-empty-advanced`; the Career empty state (`No active contracts.` / `No active strategies.`) is GUI-5's `cek-career-*` pair since 2026-09-24, and GUI-8 no longer opens Career (see the science row below) |
| Missions empty state, Recordings `No recordings yet.` | `fresh-sandbox` or `fresh-career` | none | GUI-8 `fs-missions-missions-empty-advanced` / `fs-missions-recordings-empty-advanced` |
| Career Contracts SPLIT layout, `Pending in timeline`, the banner divergence suffix | `career-contract-pad` | none; the pending group defaults EXPANDED | UNCLAIMED, AND THE ROW'S OWN PREMISE WAS WRONG - corrected 2026-09-11 off the reading run. `career-earned-ksc`'s nine `CONTRACT` nodes are all `state = Offered`; the tab's `CurrentRows` come from the ACTIVE (accepted) snapshot (`UI/CareerStateWindowUI.cs:690-723`), so `cek-career-contracts-advanced` reads `Active (0)` / `(no active contracts)` under a `Mission Control L1 - slots 0/2 now, 0/2 at timeline end` header. NO committed fixture carries an ACCEPTED contract, so BOTH the populated list and the SPLIT layout now want `career-contract-pad` or a new fixture |
| Career Strategies populated (the `Flow` cell) | ~~`strategy-career`~~ - WRONG, corrected 2026-09-11 off the save's bytes: its `STRATEGIES` node is EMPTY by construction (the fixture seeds `rep = 25` so `L3`'s in-game cell can ACTIVATE a strategy at run time, and that cell's `finally` restores the pool). NO committed fixture carries a live `STRATEGY` node | a NEW fixture | IMPOSSIBLE AS WRITTEN - see the corrected fixture cell. GUI-5 `cek-career-strategies-empty-advanced` and GUI-8 `fs-career-strategies-science-advanced` shoot the two EMPTY forms instead, both labelled as such |
| Career Facilities upgraded rows | ~~`career-earned-ksc`~~ - WRONG, corrected 2026-09-11 off the save's bytes: all ten of its `ScenarioUpgradeableFacilities` entries read `lvl = 0`. That fixture is EARNED in its POOLS (funds 536558, sci 111.6, rep 2.0) and in its milestones, not in its buildings or its contracts | a NEW fixture | IMPOSSIBLE AS WRITTEN - see the corrected fixture cell. GUI-5 `cek-career-facilities-level0-advanced` shoots the all-level-0 form, labelled as such. WHAT THE PICTURE SHOWS, so the label is not misread: nine facility rows all reading `L1`, because the save's `lvl = 0` is the FIRST level and the window prints it one-based. The label names the save value, the picture names the display value, and they agree |
| Career Science-mode and Sandbox-mode banners and empty states | `fresh-science`, `fresh-sandbox` | none; the science lane alone buys four otherwise-dark code paths | Since 2026-09-24 the Career launcher is Career-only, so the Science form is unreachable and GUI-8 dropped its `fs-career-milestones-science-advanced` capture; its `fs-main-advanced` is the Science main window WITHOUT the launcher. GUI-6 `play-career-contracts-sandbox-flight-advanced` still photographs the seam-opened Sandbox banner in flight. A sandbox banner at the KSC is unclaimed |
| Timeline `R` greyed | any recorded fixture | capture with a pending tree, or delete one `RewindPoints/<id>.sfs` from the staged save | UNCLAIMED. Wants a STAGED save edit (delete one `RewindPoints/<id>.sfs`), which no lane does today - the harness stages a fixture verbatim |
| Timeline `FF` and the countdown time label | an `injectedRecordings` preset whose recording `StartUT` is ahead of the save UT | one capture buys both | UNCLAIMED. Wants a preset whose recording `StartUT` is ahead of the save clock; `part-showcase` starts at UT 50 and GUI-6 jumps PAST it to 55, so its Timeline is behind rather than ahead |
| Real Spawn Control (a GUI-3 flight lane) | `bdock-recorded` / `bdock-station-craft` / `bdock-station-pad` - anything with a recorded craft inside 200 m at under 20 m/s | `op=open window=spawncontrol` now returns OK; then `op=rect` + capture + dump. Closes `GUI-CENSUS-SPAWN-CONTROL-NEEDS-A-CANDIDATE-HOST` | PAID by RSC-1 `rsc-spawncontrol-before-warp` (the `spawn-control-target` preset: one probe about 90 m from the pad, a `Ready` row at the first-open size). GUI-6 `play-spawncontrol-advanced` paid it first on LT-5's showcase host, whose only nearby ghost is a rover about 450 m out; since the Model 1 redesign hides craft beyond the 250 m spawn radius, GUI-6 asserts the window's self-close there instead |
| In-world ghost labels, flight status non-`Idle`, `Active Ghosts > 0` | `mun-landing-recorded` / `b2-lko-craft` / `b1-pad-craft` | PNG only for the labels; the status block needs `StartRecording` before the dump | TWO OF THREE PAID, the third refuted. GUI-6 `play-main-ghosts-advanced` shows `Active Ghosts: 156` (and 243 in the later captures of the same run), and GUI-7 `b1-main-recording-advanced` / `b1-main-ready-advanced` show `State: RECORDING` + `Recorded Points: 1` + `Duration: 0.0s` and `State: Ready (has recording)` (`PREVIEWING` needs the still-RESERVED `StopPlayback`). The status block itself was removed on 2026-09-22 (section 3.1), so these are historical captures. THE IN-WORLD LABELS DID NOT DRAW: no `SpawnWarningUI` producer fired on either flight lane (zero `spawn abandoned` / `spawn blocked` / `chain terminated` lines), and no root-level label other than the watch overlay's two appears in any of the 20 flight dumps. That surface is never drawn (3.13), so it can have no picture |
| Tracking Station scene (markers, the ghost popup) | any `*-recorded` fixture | `LoadGame` with `scene=TRACKSTATION` then capture; no `UiAction` is possible there, so the driver needs a branch that skips the `op=rect` it currently sequences before every label | UNCLAIMED AND BLOCKED. `ParsekTrackingStation.OnGUI` draws MARKERS ONLY and hosts no Parsek window, so every `UiAction` there answers `REJECTED ui-host-unavailable` - a TS lane could take a full-screen PNG and could not even open `main` to make the surface visible. The driver branch this row asks for is necessary and not sufficient |

Fixtures named by the research note but not present in the tree, so a NEW FIXTURE is required:
a career with an orphaned retired stand-in (Kerbals `Unlinked Retired`), a career with a
destroyed facility, a career whose uncommitted timeline credits a milestone after the live UT
(Milestones `(pending)`), a save with a dormant route, and a save with a hard-broken or held
route. TWO MORE JOINED THAT LIST ON 2026-09-11, both moved here off the corrected rows above
rather than newly discovered: a career with an ACTIVE strategy (a live `STRATEGY` node), and a
career with an UPGRADED facility (any `ScenarioUpgradeableFacilities` entry above `lvl = 0`).

A THIRD CLASS is neither a missing fixture nor a missing verb but a missing STAGED EDIT: the
`Timeline R greyed` and `Timeline FF countdown` rows each want a save that differs from a
committed one by a single deletion or clock change. The harness stages a `saveTemplate`
VERBATIM, so today those need a committed fixture of their own; a per-lane staged-edit hook
would buy both at once and is the cheaper answer if a third ever appears.

### 6.2 The state needs a click (the `gui-census-ops` ops)

The sibling branch `gui-census-ops` is adding the pointer-and-click op family. Each op below is
named with the surfaces it unlocks, so the branch can be scoped against real targets rather than
guesses.

SHIPPED 2026-09-11, and wave 2 is the first consumer of every one of them. What each op
actually bought, against what this table predicted:

| op | first consumer | reading |
|---|---|---|
| `pointer` | GUI-7 `b1-main-disabledecho-spawncontrol-advanced` (no hover painted; removed 2026-12-31 with the greyed button) and `b1-main-tooltip-timeline-advanced` (no hover painted); GUI-3 and GUI-5 take one main-window tooltip each (no hover painted) | MEASURED 2026-09-11: THE CURSOR LANDS AND THE HOVER DOES NOT PAINT. The addressing half is proven on all four captures - `op=find` resolved each control by text and `op=pointer` read its own move back within 1 px (`centre=133,109` -> `at=133,110`; `133,169` -> `133,170`; `133,161` -> `133,162`; `133,196` -> `133,197`) - and the painting half produced nothing: every hover dump's `roots` tree hashes IDENTICAL to its non-hover sibling, the `TooltipEchoBox` strip node is the same EMPTY label, and the PNG region covering the whole main window is pixel-identical. So NEITHER echo has a useful picture, and `DisabledHoverEcho`'s reason is unpainted for the same one cause rather than a second. THE CAUSE IS OPEN and the obvious guess is already in tension with the bytes: an unfocused game would not update `Input.mousePosition` at all by the op's own contract (`TestCommandUiPointer.cs:52-56`), and every move read back. What the evidence supports is POSITION vs EVENT - `SetCursorPos` warps the cursor without injecting input, Unity's frame sample follows a warp and the window's mouse EVENT stream does not, and IMGUI hover is computed while the event pump runs. The candidate fixes (an opt-in `focus=true` calling `SetForegroundWindow`, or a `SendInput` relative move that produces a real `WM_MOUSEMOVE`) both need a flight and both reach further outside the process; the second is the one the reasoning favours. Filed as GUI-CENSUS-POINTER-LANDS-BUT-HOVER-DOES-NOT-PAINT. **BOTH CANDIDATES FLEW ON 2026-09-15 AND BOTH ARE REFUTED - the finding now has a positive cause instead of two guesses.** `op=pointer` gained exactly those two opt-in flags (`focus=true`, a foreground ladder of already / plain `SetForegroundWindow` / documented `AttachThreadInput` retry; `nudge=true`, one relative `SendInput` (+1,0)/(-1,0) pair) plus five reported keys after `via=` (`focus= nudge= fgOutcome= fg= tooltip=`), both defaulting false, and GUI-7 flies both on both hover moves (run `2026-09-15_1539`, PASS on attempt 1, 63 s, 17 harvested files, same pinned DLL hash). EVERY MECHANISM CONFIRMED APPLIED AND THE HOVER STILL DID NOT PAINT: `fgOutcome=attached` on the first move (plain `SetForegroundWindow` refused, the `AttachThreadInput` retry took it) and `fgOutcome=already` on the second, `fg=true` after both, the relative pair accepted on both (`nudge=true sent a relative (+1,0)/(-1,0) SendInput pair`), and both answers read `tooltip=-`. THE DISCRIMINATOR the finding asked for is a new one-shot Verbose probe inside a Parsek `OnGUI` Repaint (`TooltipEchoStripLatch.SampleMousePositionProbe`, armed by every `op=pointer` and re-armed after the read-back lands): `Event.current.mousePosition` reads `eventLocal=-8.0,-8.0` -> `eventScreen=0.0,0.0` on EVERY probe of the flight, while `Input.mousePosition` in the SAME pass tracks the commanded point exactly (`input=133.0,558.0` -> `inputGuiY=162.0` against `133,161`; `input=133.0,523.0` -> `inputGuiY=197.0` against `133,196`). So the POLLED position follows a warped cursor and the position IMGUI computes its hit test from never moves - it stays pinned at the screen origin, outside every control. Mechanically confirmed twice on that run's own artefacts: the `roots` tree of `b1-main-tooltip-timeline-advanced.gui.json` and of `b1-main-disabledecho-spawncontrol-advanced.gui.json` both hash IDENTICAL to `b1-main-idle-advanced.gui.json` (sha256 of the canonicalised subtree, first 16 hex `dbf76cbc604a04a1` for all three), and a per-pixel comparison of the main-window region (8,8)-(258,708) against the idle capture differs ONLY at y >= 445 (2443 and 1703 pixels of 175000), which is the live flight status block BELOW both hovered rects - the hovered buttons themselves (`rect=18,150,230,21` for `Real Spawn Control (0)`, `rect=18,185,230,21` for `Timeline`) and the tooltip strip are pixel-identical, so there is no button highlight and no strip text. An earlier run `2026-09-15_1520` was PARSEK-FAIL on exactly the two `required` contracts that pinned a NON-EMPTY strip; those were removed as unsatisfiable and replaced by contracts pinning what the flags DID plus the probe measurement, which is what the amended lane passes on. THE FLAGS STAY IN as measured: the answer reports what they did, so the next candidate is compared against this reading rather than against a guess. A SECOND, NOT-AUTOMATION-ONLY piece of observability came with them: `TooltipEchoStripLatch` logs one `[Parsek][INFO][UI] tooltip echo strip text=<text> len= frame= distinct=` line per DISTINCT strip text, capped at 200 distinct texts per session with one line saying so - and ZERO such lines appeared in this flight, which is itself the reading. WHAT IT DID BUY: a HARNESS FIX - `validate_ui_action_step` parsed `x=` / `y=` as literals, so the documented `${stepN.cx}` chain (the whole reason `op=find` reports a centre) failed pre-launch validation and no census could hover anything. Fixed with `hlib.is_handle_ref`, pinned by `test_a_runtime_handle_is_a_legal_pointer_or_rect_coordinate` |
| `find` | every `pointer` step above | CONFIRMED, and it is the half of the pair that worked. The match LADDER is what makes a spec readable: `text=Real Spawn Control` missed the exact rung and PREFIX-matched the live `Real Spawn Control (0)` (`match=prefix matches=1 searched=13`), so a spec never has to guess the count a label carries; the three exact matches read `matches=1 searched=8` / `8` / `13`. GUI-7 pins `match=prefix` so that stays true |
| `expand` | GUI-3 `ib-logistics-expanded-advanced` and `ib-missions-missions-expanded-advanced`; GUI-4 adds the `key=none` mirror | CONFIRMED with numbers. `key=all` is the affordance that buys the pictures, exactly as predicted: one step over the Logistics window answered `changed=5 expanded=5 total=5` and one over the Missions window `changed=29 expanded=52 total=52` on GUI-3 (`changed=13 expanded=22 total=22` on GUI-4, mirrored by `key=none` -> `changed=22 expanded=0 total=22`). The dumps behind them are 190 and 767 nodes against 121 and 371 collapsed (GUI-4's Missions pair is 402 against 212, and its Recordings pair 513 against 111). The payload's `changed=` is what separates "already open" from "opened by this step" when the two look alike |
| `target` | GUI-3 `ib-structure-route-advanced` / `ib-structure-mission-advanced`; GUI-4 `bd-structure-mission-advanced` | CONFIRMED and closes GUI-CENSUS-STRUCTURE-WINDOW-HAS-NO-DRIVEABLE-TARGET for the KSC half: the echoes read `steps=4` / `steps=38` / `steps=31` and each window is titled after its subject (`Parsek - Route: KSC -> Mun`, `Parsek - Duna Supply 1`, `Parsek - Kerbal X #2`) instead of "Nothing to show.". NARROWER THAN THIS ROW PROPOSED: it shipped with the two Structure openers only, so `ShowWipeRecordingsConfirmation` and the setter family (`showExpandedStats`, `TimeRangeFilterState`, `showCustomRange`, `sortColumn`, `foldedKerbals`) are still unreachable and every surface this row attributed to them is still dark |
| `picker` (removed 2027-01-01 with the last picker) | GUI-3 and GUI-4, both titles each, plus GUI-3's link picker | CONFIRMED: all three excluded window hosts are reachable through their own production openers, and each picker capture's dump carries `windows=4` with the popup's own title - `Manage Groups` (four group rows on GUI-4: `Kerbal X`, `Kerbal X / Debris`, `Kerbal X #2`, `Kerbal X #2 / Debris`), `Set Parent Group` (the `(None / Root level)` toggle plus the non-self rows), and `Link round-trip partner` (`Link 'Route: KSC -> Duna' with:` over a one-route choice). GUI-3's `setparent` also answered its OWN question: `group=Kerbal X #3` resolved, so `GroupPickerPresentation.BuildTreeModel` does publish the auto-generated root group under the name the recording carries. `recording=first` is what lets a committed spec name a row without naming a save-specific id |
| `dialog` | wave 2: every lane, as a NEGATIVE assertion. Wave 3: `GUI-10-census-dialogs`, beside each of the six raises | THE OP IS THE READ-ONLY HALF AND STILL IS - it reports a live popup and holds nothing - so the wave-2 reading stands as written: neither prerequisite this row named shipped with `gui-census-ops`, `ExitToSpaceCenter` REFUSES `dialog-required` rather than driving an exit into a modal, `AnswerMergeDialog` drives the re-fly conclusion AND invokes the button inside one call (`DriveReFlyConclusion` -> `TryInvokeMergeButton`) with no frame between, `SimulateStockSwitchClick` turns all three pre-switch cases into typed REJECTEDs, and all six wave-2 lanes' steps answered `open=false count=0 nbuttons=0 name=- title=- buttons=-` so nothing stood over any of the 79 captures. WHAT CHANGED ON 2026-09-15 IS THAT A DIFFERENT DOOR SHIPPED, not that those prerequisites were met: `UiAction op=raise popup=<name>` calls ONE dialog's own production spawn site and STOPS, leaving the modal standing for this op to report and `CaptureScreenshot` to photograph, and `op=dismiss popup=<name> [press=<button>]` takes it down afterwards. So "ALL 21 DIALOGS REMAIN UNPHOTOGRAPHED" is retired: `GUI-10-census-dialogs` (tier operator, host `fixtures/saves/bdock-recorded` at SPACECENTER, run `2026-09-15_1538`, PASS on ATTEMPT 1) photographed SIX, each one read back by this op as `open=true count=1` with its name, title and ordered button list - `actionblocked`, `savefailed`, `wiperecordings`, `wipemilestones`, `fastforward`, `seal`. The seventh raisable row is refused BY NAME on this host (`REJECTED dialog-target-unavailable popup=rewind detail=no-rewind-owner-among=21`) and 14 stay filed with a reason (section 2's dialog row names both sets). THE ONE-MODAL-AT-A-TIME GUARD FIRED LIVE: a second raise while one stood answered `REJECTED dialog-already-open popup=wiperecordings open=ParsekSceneExitSaveFailed count=1`, which is the `count > 1` state this op flags as a finding, prevented. NOTHING MUTATING WAS PRESSED: one harmless `OK` on `actionblocked` (`dismiss popup=actionblocked press=OK via=button`), the other five dismissed unpressed through `DismissPopup`, and the seam REFUSES `press=` on every mutating confirm (`press-not-allowed`) - proven by `recordings.count 21` holding and by all three of `All recordings wiped` / `All milestones wiped` / `Sealed slot=` being `forbidden` and absent. The `seal` row's `ControlTypes.All` input lock, which only its own button callbacks release, was released by the dismiss path (`uiaction dismiss popup=seal released the dialog's own ControlTypes.All input lock`, plus `Seal dialog input lock cleared`). AND THE DUMP IS NOT THE EVIDENCE HERE, STRUCTURALLY: a `PopupDialog` is uGUI while `GuiTreeRecorder` patches the IMGUI funnel, so a dialog CANNOT appear in a `.gui.json` at all - the PNG plus this op's own payload is the whole record |
| `rect` clamping | every wave-2 lane commands `missions` at 1355 and `logistics` at 1410 | shipped, and GUI-1's own reading run confirmed the width half (`rect=270,8,400,718`). Wave 2 names each floor outright so the spec says what the picture is, and its own echoes report the clamp explicitly - `op=rect window=spawncontrol` came back `rect=270,8,750,300 clamped=false minW=350 minH=150`, and the Timeline floor capture `bd-timeline-refly-minsize-advanced` produced a reading the row did not predict: the seam APPLIED the commanded 520x150 unclamped (`want=270,8,520,150 applied=270,8,520,150 clamped=false min=520,150`) and the window DREW at `270,8,606,245`. So `TimelineWindowUI`'s declared 520x150 is the resize-DRAG floor, not a size the window can occupy - GUILayout expands it to its content, and 606x245 is the smallest the Re-Fly view actually renders at. A "column set pinned wider than its own window" defect therefore cannot be produced at the declared floor for this window, and section 7's floor should be read as a minimum REQUEST rather than a minimum picture |

| op | unlocks |
|---|---|
| `pointer` (park the IMGUI mouse over a named control's rect for one Repaint) | PREDICTED: EVERY populated `TooltipEchoBox` strip (11 windows), every `DisabledHoverEcho` reason (the five rewind refusals, the three spawn refusals, the two warp refusals, the four `Warp to...` reasons, the two Watch reasons, the route stepper floors, `Pick a route above...`, `This route was not built from a recorded mission`), marquee mode, and every hover-only marker label. DELIVERED: NONE OF IT, and that is measured rather than pending - the op parks the OS CURSOR, not the IMGUI mouse, and IMGUI's hover did not follow it on any of wave 2's four hover captures. Everything in this cell stays unphotographed until GUI-CENSUS-POINTER-LANDS-BUT-HOVER-DOES-NOT-PAINT is closed; the hover-only marker label is the same miss one surface over (`MapMarkerRenderer.ShouldDrawLabel(sticky, hover)` had neither on `play-mapview-ghostmarkers-advanced`). STILL DELIVERED: NONE OF IT after the 2026-09-15 flight either, and the finding is no longer OPEN but REFUTED-WITH-A-CAUSE: the two opt-in flags `focus=true` / `nudge=true` were both applied and measured (`fgOutcome=attached` / `already`, `fg=true`, the `SendInput` pair accepted) and the strip still read `tooltip=-`, because `Event.current.mousePosition` inside Parsek's own Repaint stays at the screen origin (`eventScreen=0.0,0.0`) while `Input.mousePosition` follows the commanded point. Whatever closes this cell has to move the position IMGUI hit-tests against, which neither foreground nor a synthetic move does - see the `pointer` row above for the numbers |
| `find` (resolve a control by label or `ref` from a prior `.gui.json`) | the addressing layer every other op needs; without it a click op can only take indices |
| `expand` (toggle a disclosure or caret by key) | all 21 Recordings-tab leaf-row cells with their phase colours and status words (tree connectors removed 2026-12-04); chain and grouped blocks; Unfinished Flights member rows; expanded per-vessel interval rows; the `Events (N)` digest and its `Go to` (the digest is removed since Missions Model 1; the `Go to` is on the Docked partner rows); the Logistics route and candidate detail panels (the largest un-photographed control cluster in the mod); the near-miss, dismissed and dormant disclosures; expanded Kerbals owner chains and folded outcome headers; the Career `Pending in timeline` fold |
| `target` (invoke a typed entry point rather than synthesising a click: `OpenStructureWindowForMission`, `OpenStructureWindowForRoute` (retired 2026-10-01 with the route Log), `ShowWipeRecordingsConfirmation`, `SetUiComplexityMode`-style setters for `showExpandedStats`, `TimeRangeFilterState`, `showCustomRange`, `sortColumn`, `foldedKerbals`) | the populated Structure window in both modes, the Info-expanded stats columns, the time-range filter indicator and every non-default Timeline preset, the custom sliders, every non-default sort direction, the folded Kerbals summary |
| `picker` (arm a popup over a row selection; removed 2027-01-01 with the last picker) | the Group picker in both its titles, and the Logistics link picker - the two windows the seam excludes today by name (`TestCommandUiAction.cs:369-377`) |
| `dialog` (raise a `PopupDialog` and HOLD it open for a capture, then answer it) | PREDICTED: all 21 dialogs, behind two prerequisites - `AnswerMergeDialog` needing a surface-only mode (it finds and immediately invokes today, `ParsekTestCommandAddon.cs:2260`) and a path not requiring a live Re-Fly marker (`:2258-2260`), plus the three test hooks that short-circuit a spawn being left null. DELIVERED 2026-09-15, THROUGH A DIFFERENT DOOR and with neither prerequisite met: `op=dialog` stays read-only and the raising is a separate pair, `op=raise popup=<name>` / `op=dismiss popup=<name> [press=<button>]`, each calling ONE dialog's own production spawn site and leaving the modal standing. SIX of the 21 have a picture (`GUI-10-census-dialogs`), the seventh raisable one is refused by name on that host (`dialog-target-unavailable popup=rewind`), and 14 stay filed with the state each would need - section 2's dialog row names all three sets. The two prerequisites above therefore remain the route to the MERGE dialog specifically, not to the family |
| `rect` clamping (refuse or warn when a commanded rect is below the window's own minimum) | prevents a repeat of the shipped Logistics capture, which was forced to 1280 against a 1410 minimum and photographed a layout no player can produce |

Two targets stay out of reach even with the full family, and should be recorded as such rather
than chased: the paused-host variant (no verb raises the pause menu, and the expected picture is
"the window is absent") and the Settings null-game fallback (the seam waits for a loaded game
before running any `UiAction`, which is exactly the state the branch needs).

THREE MORE JOINED THAT LIST ON 2026-09-11, measured while authoring wave 2 rather than guessed:

  * ALL 21 DIALOGS, for the reason in the `dialog` row above. RETIRED 2026-09-15 AS A
    WHOLE-FAMILY CLAIM, and by a route this bullet did not name: not a surface-only
    `AnswerMergeDialog` mode (which still does not exist), but a new pair of ops that call a
    dialog's OWN production spawn site and stop - `op=raise` / `op=dismiss`. SIX of the 21 are
    photographed (`GUI-10-census-dialogs`, run `2026-09-15_1538`, PASS on attempt 1), the
    seventh raisable one is refused by name on that host, and 14 are still unreachable - but
    unreachable ONE AT A TIME, each for a stated missing piece of live state, rather than as a
    family. The two prerequisites above are now the route to the MERGE dialog specifically.
  * THE STICKY GHOST MARKER POPUP. `op=pointer` MOVES the cursor and there is no click op in
    the family, so the right-click section 6.3 names has no driver.
  * THE TRACKING STATION SCENE, which is worse than section 6.1's row suggests.
    `ParsekTrackingStation.OnGUI` draws MARKERS ONLY and hosts no Parsek window, so `UiAction`
    answers `REJECTED ui-host-unavailable` there by design - a TS lane could take a full-screen
    PNG and could not even open `main` to make the surface visible. The driver branch that row
    asks for is necessary and not sufficient.

### 6.3 Outside the recorder by construction

These need a capture path, not a verb. All of them are PNG-only by nature. Wave 2 PAYS the
ghost-map-marker row (`GUI-6-census-flight-playback`, label `play-mapview-ghostmarkers-advanced`:
`EnterMapView` then a framebuffer capture, exactly the pair this table names - 243
`[GhostMap] Marker DRAWN` lines stand behind that frame, 242 of them `PID-less marker rides its
own polyline`) and pays one row this table did not list, the WATCH MODE overlay
(`play-main-watchmode-advanced`, which turned out to be in the control tree as well as the PNG).

IT DOES NOT PAY THE TOOLTIP ROW. The `pointer`-plus-capture pair RAN on three lanes and four
captures (GUI-3, GUI-5, GUI-7) and the hover did not paint: the cursor landed within 1 px of
each resolved centre and every hover capture is byte-for-byte the un-hovered window, tree and
pixels both. So the tooltip third of the first row is MEASURED-AND-STILL-OPEN
(GUI-CENSUS-POINTER-LANDS-BUT-HOVER-DOES-NOT-PAINT), the dialog third is BLOCKED rather than
pending (see 6.2), and the currency-tooltip and badge rows - both hover-only - inherit the same
blocker before their own missing verb even matters. The remaining rows are untouched.

WAVE 3 (2026-09-15) PAYS THE DIALOG THIRD OF THAT FIRST ROW, six of 21, exactly as this table
describes the need: "raise it and hold it" is now two ops (`op=raise` / `op=dismiss`) and the
capture half was already there. The tooltip third is still unpaid, and no longer for an open
reason: the two candidate fixes flew, both applied, and the hover still did not paint because
the position IMGUI hit-tests against never moves (see the `pointer` row of 6.2). The currency
tooltip and the badges inherit THAT, which is a stronger blocker than a missing verb.

| target | what is needed |
|---|---|
| all 21 dialogs, all 7 overlays, every populated tooltip | full-screen `CaptureScreenshot` paired with `pointer`, not a window-tree dump. `CaptureScreenshot` already grabs the framebuffer, so the missing half is only "raise it and hold it" |
| the stock-UI annotations (R&D, Astronaut Complex, Mission Control) and their tooltip text | a verb that opens a stock facility screen plus `pointer`; the `c2` career fixture with a committed tech, contract and hire is the subject |
| the currency reservation tooltip (four text forms x two widgets) | `pointer` over a stock uGUI widget rect - the first pointer target that is not a Parsek control |
| ghost map markers in either scene | the existing `EnterMapView` verb (M-A7) plus a full-screen capture; the sticky variant additionally needs a synthesised right-click on a marker |
| any tint (Logistics red, phase colours, amber pending rows, the `(partial)` dim) | the tree carries no colour field, so every tint claim must be paired with a PNG |

## 7. Sizing facts

Minimums, defaults and the fixed `GUILayout.Width` pins, measured against the 1280x720 census
instance and a 1920x1080 player screen. "First-open" rects are seeded only when
`windowRect.width < 1`, so a seam-commanded `op=rect` is never overwritten.

| window | min W x H | first-open W x H | resize? | fits 1280x720 | fits 1920x1080 |
|---|---|---|---|---|---|
| main | none | 250 x content (both hosts draw it at `GUILayout.Width(250)` and reset its height each frame) | NO handle | yes | yes |
| Missions | **1355** x 150 (`RecordingsTableUI.MinWindowWidth` / `MinWindowHeight`) | 1355 x 2x main height (400 before the main window has drawn), cut to the screen | yes | capped to 1280, both tabs scroll sideways (header with the rows) | yes, unchanged |
| Timeline | 730 x 150 (`TimelineWindowUI.MinWindowWidth` / `MinWindowHeight`) | 940 x max(600, main height), cut to the screen | yes | yes | yes |
| Kerbals | 586 x 150 (`KerbalsWindowUI.MinWindowWidth` / `MinWindowHeight`) | 760 x 400, cut to the screen | yes | yes | yes |
| Logistics | **1410** x 500 (`UI/LogisticsWindowUI.cs:390-391`) | 1556 x 500 | yes | capped to 1280, its section stack keeps its 1410 layout and scrolls sideways in its own scroll view | yes, unchanged |
| Structure | 420 x 160 (`StructureListWindowUI.MinWindowWidth` / `MinWindowHeight`) | 900 x 320, cut to the screen | yes | yes | yes |
| Route History | as Structure (same class) | 900 x 320, cut to the screen | yes | yes | yes |
| Mission Profile | 480 x 160 (`MissionProfileWindowUI.MinWindowWidth` / `MinWindowHeight`) | 1160 x 640, cut to the screen | yes | yes | yes |
| Route Trim | 684 x 240 (`RouteTrimWindowUI.MinWindowWidth` / `MinWindowHeight`) | 980 x 400, cut to the screen | yes | yes | yes |
| Settings | none | 280 x 600 (the 600 is replaced by a height fit on first open and on every mode change) | NO handle; height is fixed between fits | yes | yes |
| Real Spawn Control | 350 x 150 (`SpawnControlUI.MinWindowWidth` / `MinWindowHeight`) | 750 x rows (`SpawnControlPresentation.FirstOpenHeight`, 241 for one row) | yes | yes | yes |
| Test Runner (Settings) | 320 x 600 (`TestRunnerUI.MinWindowWidth` / `MinWindowHeight`) | 440 x 600 | yes | yes, 600 of 720 | yes |
| Test Runner (global) | 320 x 600 (`TestRunnerShortcut.MinWindowWidth` / `MinWindowHeight`) | 440 x 600 at a FIXED screen position (20, 60), not anchored to the main window | yes | yes | yes. GUI-12 commands it to 620x700 through `op=rect window=testrunnerglobal`, the same rect as its twin, so the two are comparable at a glance |

Two windows are laid out wider than a 1280 px screen: Logistics (1410) and Missions (1355).
Every other window's minimum and first-open default fit 1024 px, except the Mission Profile's
1160 first-open width. A window with a resize handle
that cannot fit the screen at its own width is fitted before each draw (`UI/WideWindowLayout.cs`) (`ParsekUI.HandleResizeDrag` -> `FitWindowToScreen`):
its width is capped to `Screen.width` (and raised back to `min(MinWindowWidth, Screen.width)`
once a wider screen allows), it is moved fully on-screen horizontally and top-on-screen
vertically, and its height is never touched. A window that fits is never moved, wherever the
player put it. A resize drag is never wider than the screen, and its floor becomes
`min(MinWindowWidth, Screen.width)`. A window capped below its natural width
(`MinWindowWidth`) scrolls its content sideways through `WideWindowScroll`: the Missions
window wraps its pinned header and its body scroll view in one horizontal scroll view laid
out at 1355 (the body's vertical bar then sits at the content's right end), and Logistics
gets a minimum content width inside its existing scroll view. On a screen the window fits,
neither draws anything. The windows with no resize handle (main, Settings) are not
fitted. `op=rect` applies the same fit, so on a narrow screen a rect commanded at the
minimum reads back at the screen width with `clamped=true`; `op=state window=missions
key=scrollX` drives the Missions window's horizontal offset. Census lane:
`GUI-29-census-wide-windows-1280`.

Fixed content pins, for the same reason - a column constant that exceeds its own content is the
class of defect the Milestones `Rewards` overflow belongs to:

| window | pins |
|---|---|
| Recordings tab | `ColW_*` 20 / 30 / expand / 120 / 80 / 110 / 85 / 120 / 80 / 90 / 50 / 60 / 90 / 95 (header order; `UI/RecordingsTableUI.cs`); `ColHeaderHeight` 32; body row height 29 measured |
| Missions tab | 20 / 30 / expand / 120 / 110 / 85 / 120 / 116 (`ColW_*`; Interact = `InteractButtonWidth` 100 + 2 x `InteractCellInset` 8); Interact pair halves 48 + gap 4; loop grid column B 150 (`LoopGridColumnBWidth`, also `LoopCellWidth`), column C 72 (`LoopGridColumnCWidth`); `ColHeaderHeight` 32; `CompositionRowMinHeight` 22 |
| Timeline | `timeColumnWidth` fits the widest date in the list or the countdown label (since 2026-12-12, dates printed without commas; was measured from `Y999, D999, 00:00`, before that a fixed 160), every row action (`W`, `FF`, `R`, `Fly`, `Seal`, `Go to`) 48 (`MissionsWindowUI.InteractPairButtonWidth`), warp button 186, warp fields 36; the six filter / preset cells are responsive at `Max(93, (width - 50) / 6)` (`ComputeFilterCellWidth`) |
| Kerbals | Roster 210 / 220 / expand; Flights 130 / expand / 110 (`KerbalsWindowUI.ColW_*`) |
| Logistics | routes 30 / expand / 200 / 80 (Advanced only) / 135 / 260 / Interact (measured, at least 116) = 741 fixed in Basic, 821 in Advanced; candidates 30 / expand / 260 / 150 / Interact = 556 fixed (`UI/LogisticsWindowUI.cs`, `ColW_*`) |
| Structure | 130 / expand / 185 / 160 (`StructureListWindowUI.ColW_*`; Log and Route History) |
| Settings | 45 auto-loop field, 40 unit button, 85 audio label, 35 percent label |
| Real Spawn Control | expand / 60 / 70 / 90 / 110 / 70 / 100 (`SpawnControlUI.SpawnColW_*`); `Close` 132 |
| Test Runner | status icon 20, `Run` 40, `Run+` 44, play 24, search label 48, clear 24; `ErrorIndent` 40, `ErrorMaxWidth` 380 |
| overlays | watch box 300x50 pinned; currency tooltip 147 wide; stock-control annotations draw no Parsek box; map icon 20 with 6 px click and 24 px toggle pads |

The tooltip echo strip is 23 px in single-line windows (Timeline, Logistics, Log, Route
History, Mission Profile, Route Trim, Missions, Real Spawn Control) and 38 px in two-line
windows (main, Kerbals, Settings, both Test Runners); its height is pinned to a probe measurement so the window never changes
height on hover (`TooltipEchoBox`'s probe lines).

**Table row inset.** A column-header row and its body rows share a left origin only when
both open with an EXPLICIT container style whose horizontal margin and padding are
`ParsekUI.TableRowHorizontalInsetPx` (0) and the body's list-area box carries no horizontal
margin or padding either (`ParsekUI.GetTableRowStyle` / `GetTableHeaderRowStyle` /
`GetTableBodyBoxStyle`): KSP's skin reports box / label / button / toggle / textField margin
L4/R4 and box padding L4/R4 (logged once per draw by `RecordingsTableUI` as
`Rec table skin margins`), Unity places a child at
`parentRect.x + max(parentStyle.padding.left, childStyle.margin.left)`, and a group opened
with NO style inherits its margin from its first child - so a plain `BeginHorizontal()`
header drawn outside a scroll view and plain body rows drawn inside one sit 4 px apart, 8 px
with a `GUI.skin.box` wrapper in between. A header pinned OUTSIDE the body scroll view
reserves the scrollbar gutter as its own right padding (`GetTableHeaderRowStyle`, paired with
`alwaysShowVertical: true` on the body) rather than as a trailing `GUILayout.Space` at each
call site, so the width a pinned header reserves is the width the scroll view actually claims
and the expanding column comes out equal on both halves.

**Cell TEXT inset, not just the cell rect.** Equal cell rects are not equal text: the column
header style is a box (padding L4/R4), so its text starts 4 px inside its rect, while a bare
`GUI.skin.label` starts at its rect's edge. A body cell under a boxed header therefore uses
`ParsekUI.GetTableCellStyle()` - a label whose horizontal padding is copied from the header
style by the pure `ComposeTableCellPadding` (vertical padding stays the label's) - so the
header-to-cell text delta is 0. Built once per skin with a
`Table cell style built: colHdr.padding=... cell.padding=...` Verbose line, which is the
number a dump measurement adds to each rect's x. The Recordings tab, Kerbals, Real Spawn
Control and the Log window use it (pinned by `TableRowInsetAlignmentTests`).

**The gutter itself is TWO skin terms, not the scrollbar width.** Both are read off the live
skin by `ParsekUI.VerticalScrollbarFootprintWidth()` + `TableCellHorizontalMarginPx()`,
combined by `VerticalScrollbarGutterWidth()` and printed in the same
`Rec table skin margins` line as `vScroll.fixedWidth` / `vScroll.margin` /
`vScroll.footprint` / `tableHeaderGutter`:

1. **The scroll view's real footprint, 16.** Decompiled `GUIScrollGroup.SetHorizontal`
   (`UnityEngine.IMGUIModule`, KSP 1.12.5) lays its content group out at
   `width - verticalScrollbar.fixedWidth - verticalScrollbar.margin.left`, so the bar costs
   `fixedWidth + margin.left` = 15 + 1 = 16 - one px more than the 15 the bar's own rect
   measures. Visible in every dump as the outer-vs-inner width step: Real Spawn Control
   730 -> 714, Structure 980 -> 964, Missions 1335 -> 1319.
2. **One cell margin, 4.** Decompiled `GUILayoutGroup.SetHorizontal` reduces a styled group's
   content width by `max(style.padding.right, lastChild.margin.right)` - a MAX, not a sum. A
   body row carries no right padding, so its content already ends one 4 px cell margin inside
   its group; the header's reserved padding REPLACES that margin rather than adding to it, so
   it has to cover both terms.

Gutter = 20. Reserving `fixedWidth` alone leaves every pinned header exactly 5 px wider than
its body (1 px of scrollbar margin plus the 4 px the MAX replaces).

A header that reserves the gutter as a trailing `GUILayout.Space` instead owes the same 20
when its body's list-area box spends a `padding.right` of its own - the Recordings tab, whose
rows measure x=14 width 1311 inside a 1319-wide box. The Missions tab's box spends none (rows
x=10 width 1319), so that header owes the bare 16 footprint; it keeps its own reservation
under GUI-MISSIONS-WINDOW-MERGED-FIRST-HEADER-CELL, whose remaining offset is structural.

## 8. Owner-ruled UI exceptions (full text)

The rule is `.claude/CLAUDE.md` "No new player-facing UI surfaces"; its list names each exception in
one line and this section holds the whole ruling (moved from there on 2026-12-21). The stock-control
annotation exception (D1) stays in CLAUDE.md in full. A new exception is added to both.

- **Exception: the currency reservation tooltip** (owner ruling 2026-10-24). `CurrencyReservationOverlay`'s Parsek-drawn hover over the stock funds / science widgets (Total / Reserved / Short by / Debt) stays, in SPACECENTER, FLIGHT and EDITOR. It is the one Parsek-drawn hover on a stock screen, not a precedent for others.
- **Exception: the Route History window** (owner ruling 2026-10-03). A supply route's Log button opens "Parsek - Route History: <route>", a second instance of the Mission Log's log-table window (`StructureListWindowUI`, same columns, styles, hover strip and Close) whose rows are the route's ledger actions. It reuses that template; it is not a precedent for other new windows.
- **Exception: the Mission Profile window** (owner ruling 2026-11-22, `docs/dev/design-mission-profile.md` section 0). A mission's Profile button (above Log, both modes) opens "Parsek - Profile: <mission>" (`UI/MissionProfileWindowUI.cs`): the mission's phases, burns and events as a read-only tree over the pure `MissionProfileBuilder.BuildProfile`, drawn in the Mission Log's log-table chrome (`LogTableWindowFrame`, the same header row, body box, hover strip and Close). In a Mission Rewatch of its mission only (owner rulings 2026-12-01, `docs/dev/design-mission-rewatch.md` 13, design-mission-profile.md 6.1) the F key toggles it and a first column `Warp to...` carries each row's jump button (`>>>` warps there, `1x` stops); everywhere else it is unchanged. It is not a precedent for other new windows.
- **Exception: the supply route Trim window** (owner ruling 2026-12-12, 23:05Z for 1.0.5, `docs/parsek-logistics-supply-routes-design.md` 6.8 "The UI", plan `docs/dev/done/plans/plan-route-loop-start-choice.md` 2.7). In the Logistics window (FLIGHT and SPACECENTER), a supply route's `Trim...` button, directly under Log in the route's detail block (both modes; greyed with its reason from `RouteTrimService.LiveApplyGate` unless the route is Paused with no Send or Pause armed, no run under way, not dormant and its mission present), opens "Parsek - Trim Route: <route>" (Apply / Cancel; Apply runs `RouteTrimService.Apply`, closes the window and posts no screen message, a refusal shows in the window), and a supply route candidate's `Create route` button opens the same window as "Parsek - Create Route: <name>" (Create Paused / Create and Activate / Cancel), which replaced the removed `Create Supply Route?` confirm dialog (owner card 2026-12-12 "Trim window only"; a new route starts with every leg ticked, which builds the untrimmed route; a flight that qualifies only in part starts with that part ticked). `UI/RouteTrimWindowUI.cs` over the pure `UI/RouteTrimPresentation.cs`, in the Mission Log's log-table chrome (`LogTableWindowFrame`, the same header row, body box and hover strip): the route's recorded flight as rows (owner ruling R15, 2026-12-13: a leg per flight that ends at a cargo stop, named by what it does there, a mining row, a grey docked row at each stop a leg leaves again and the grey tail from the last dock) in the columns Use (a tick box on the legs and the mining row only; a docked row and the tail have none and are never chosen), Section, Starts, Takes and Cargo; under them the current route (`Now:`, trim form), the result of the ticks (`After trim:` / `Route:` or the refusal) and at most one amber warning, and an invalid selection or a trim equal to the current one greys the confirm buttons with the reason. It closes when its route is deleted, goes dormant, leaves Paused or starts a run, when a create form's tree is gone, and on a scene change. It is not a precedent for other new windows.
- **Exception: the flight map ghost marker menu** (owner ruling 2026-11-29, todo MAP-MARKER-GHOST-MENU). A left click on a Parsek-drawn ghost marker in the flight map (a ghost with no map ProtoVessel) opens `ParsekFlightGhostMarkerMenu` (`Controllers/ParsekFlightMapMarkers.GhostMenu.cs`): the ghost's name and one Watch entry, the ProtoVessel ghost menu's own (`GhostMapWatchHelper`: same label, greyed reason and `HandleWatchRequest` press), in the Tracking Station ghost popup's chrome (`Controllers/GhostMarkerPopup.cs`). It is not a precedent for other new popups or menus.
- **Exception: the Mission Rewatch confirm dialog** (owner ruling 2026-12-01 16:48Z, `docs/dev/design-mission-rewatch.md` 9 and 11.15). The Space Center Missions window's Rewatch button opens `ParsekMissionRewatchConfirm` ("Confirm: Rewatch Mission", Rewatch / Cancel; `MissionsWindowUI.ShowMissionRewatchConfirmation`), because a rewatch takes time to load and set up and a misclick should not start one; the seam's `Rewatch op=start` presses past it. It is not a precedent for other new dialogs.
- **Exception: the leave-rewatch confirm dialog** (owner request 2026-12-03, `docs/dev/design-mission-rewatch.md` 11.17). In a Mission Rewatch visit the flight pause menu's Space Center, Tracking Station, Main Menu and scenario Quit, the only player controls that leave one (owner ruling 2026-12-09: `[` `]` step through the mission's vessels), open `ParsekRewatchLeaveConfirm` ("Confirm: Leave Rewatch", Leave / Cancel; `RewatchLeaveConfirmDialog.Show`, from `FarWatchPauseMenuPatch.ShowLeaveRewatchConfirmation`) before the leave starts. It is not a precedent for other new dialogs.
- **Exception: the teleport test mode confirm dialog** (owner request 2026-12-08, `docs/dev/design-teleport-test-mode.md`). In a Parsek game on the timeline, a player's Set Orbit, Set Position or Rendezvous in the stock Alt+F12 cheat menu, or the console's `/rendezvous`, opens `ParsekCheatTeleportConfirm` ("Teleport and leave the Parsek timeline?", Teleport / Cancel; `CheatTeleportTestMode.ShowConfirmDialog`), which says nothing after it is recorded by Parsek and names the return save (and, in a game that does not allow quickloading, that this must be switched on first; 2026-12-29); Teleport writes the return save, reloads it off the timeline (Parsek inert there, `OffTimelineMode`) and replays the teleport. The same owner request covers its one-line screen messages, which the plan he approved named: the refusal messages (a teleport refused with a reason while a Re-Fly, a rewatch or far watch, a time-jump placement, a Merge / Discard question, a merge or restore in progress or a test batch runs, with no vessel in flight, or where stock would refuse a quicksave; `CheatTeleportTestMode.RefusalMessage`), the entry-failure messages (the return save not written or not loaded) and the marked-save load notice naming the return save (`OffTimelineMode.FormatOffSaveNotice`, at most once per load event that puts a save off the timeline, a Revert to Launch there included since 2026-12-29, never per frame or scene change); the replay outcome after the entry reload is an event message under the ordinary rule. It is not a precedent for other new dialogs.
- **Exception: the depot configuration confirm dialog** (owner request 2026-12-12, `docs/parsek-logistics-supply-routes-design.md` "Adopted endpoint parts"). A supply route's `Add docked modules` button opens `ParsekLogisticsUpdatePartsConfirm` ("Confirm: Update depot configuration", Update / Cancel, or one Close when nothing would change; `LogisticsWindowUI.SpawnUpdatePartsConfirmation`), listing what the press would change per endpoint and in total (parts, resource capacity, inventory slots and volume) from a dry run that stores nothing (`RouteEndpointPartAdoption.PreviewCurrentParts`); Update runs the adoption again at that moment. The same owner request covers the press's one-line screen message, posted after every Update (`RouteEndpointPartAdoption.AnnounceDepotChange`): `Depot configuration updated for '<route>': ...`, `Depot configuration recorded for '<route>' (no storage change)` when only the stored adoption changed, and `Depot configuration for '<route>' is unchanged` (an owner override of the no-op message rule for this one button). It is not a precedent for other new dialogs.
- **Exception: the watch warp cap message** (owner request 2026-12-13, 19:08Z: "with a notification like stock does about why warping faster is not allowed"; `docs/dev/design-far-watch.md` 8.6). While a ghost is watched, a warp request the cap lowers, or a warp the cap lowers when a capped stretch starts, posts one line in stock's own warp-message place and form (`Cannot warp faster than 100x while <vessel> is flying in the atmosphere`, `WatchWarpCap.FormatMessage`), replacing its previous copy, never for a Parsek warp step the player did not ask for. It is not a precedent for other refusal messages.
- **Exception: the Mission Rewatch overlay** (`docs/dev/design-mission-rewatch.md` 2 and 11.17, step 3 of the owner's design of 2026-12-01). During a rewatch the far watch's existing Watching box (`WatchModeController.DrawWatchModeOverlay`) reads "Rewatching: <mission>, <vessel>, T+<time>" with its hint line; no new box, and it hides under the entry curtain, during the end countdown and the leave, and on F2. It is not a precedent for other overlays.
- **Exception: the Mission Rewatch entry curtain** (owner approval 2026-12-01 17:14Z, `docs/dev/design-mission-rewatch.md` 11 item 18). A black screen over the rewatch visit's flight from its first frame until the pad framing is on screen (at most 20 s; `FarWatchController.DrawRewatchCurtain`), so the camera drone's parking orbit is never seen. It carries no information and is not a precedent for other overlays.
- **Exception: the main menu version line** (owner request 2026-12-14, `docs/dev/design-gui-inventory.md` 3.13). On the main menu, `<version> Parsek ` is appended as the last line of stock's own version readout (`VersionReadout`, the KSP build line and one line per installed DLC; `UI/MainMenuVersionAddon.cs` over the pure `UI/MainMenuVersionLine.cs`), in stock's font, size, colour and alignment, under the last DLC line and above the copyright line; the version is the assembly's. It is not a precedent for other main menu text.
- **Exception: the Parsek menus key row** (owner request 2026-12-14, todo PARSEK-MENUS-KEY, `docs/dev/design-gui-inventory.md` "SURFACE CHANGE 2026-12-14"). The stock main-menu Settings Input page that holds Toggle UI carries one group "Parsek" with one stock key row "Show/Hide Parsek" (`Patches/StockInputSettingsPatches.cs`: added to stock's own `SettingsInput.inputSettings`, accessor pointed at `ParsekKeyBindings.TOGGLE_MENUS`), drawn, captured, applied and reset by stock; the key (Y by default) opens and closes the Parsek windows like the toolbar button (`ParsekToggleKeyInput`). It is not a precedent for other rows on stock screens.
- **Exception: the Start New window** (owner, 2026-12-22: "we will need a new window to pick between multiplayer and singleplayer, before career type selection"; `docs/dev/design-competitive-multiplayer.md` 7.1). Start New in the main menu opens a stock popup in the skin, width and parts of stock's own new game window (`UI/RaceSetupDialog.cs`, page `StartNew`; `Controllers/ParsekRaceMenu.cs` replaces what the button calls and keeps what it called): the choice Singleplayer or Multiplayer, a picture box with one white explanation per choice, `Cancel` and `Next`, with stock's keyboard navigation. Singleplayer calls the kept callback, so stock's window opens unchanged; Multiplayer opens the race setup dialog. It holds the menu's input lock while it is open and gives it back on every way out. If it cannot be built, stock's window opens in its place. It is the one multiplayer surface a single-player player meets, and nothing hides it. It is not a precedent for other main menu windows.
- **Exception: the race setup dialog** (owner rulings 2026-11-14 and 2026-12-22; `docs/dev/design-competitive-multiplayer.md` 7.2). The pages behind Multiplayer in the Start New window, one stock popup each, in the same look ("the multiplayer UI will have to be visually similar to stock ksp UI"): `Multiplayer` (create, join or continue a game), `New Multiplayer Game` in three pages (the creator's choices; the second is a checkbox per gameplay mod of this KSP, owner 2026-12-24: "a new page with the list of all gameplay-altering mods with a checkbox for each"; the color is picked from four bars under `Your color:` and the suit from four pictures under `Your suit:`, owner 2026-12-29) and `Continue a Multiplayer Game` (this PC's multiplayer saves by name and date, last played first; `Load` runs the code behind stock's Resume Saved, which lists them too). `Join a Multiplayer Game`, two pages as well, reads the shared folder first, then shows the game, the same two rows with the taken colors greyed under their player's name. In a running game the Multiplayer section of Settings opens two pages of it (`Shared Folder`; `Your Name, Color and Suit`, with the same two rows), and moving the game to an empty folder asks in a stock confirmation dialog. So does a game whose flights would not score in this KSP (`Play without scoring?`), before it is created, joined or loaded. It is not a precedent for other new dialogs.
- **Exception: the dialog at the end of a multiplayer stage** (owner, 2026-12-28: "maybe there can be 3 options in the dialog at the end of the stage"; `docs/dev/design-competitive-multiplayer.md` 7.10). At the Space Center, once for each end date of a game, two seconds after the scene is up and only when nothing else is open there (`Controllers/ParsekRaceStageEnd.cs`), and again from `What next...` in the Space Race window: one page of the setup dialog's popup (`UI/RaceSetupDialog.Stages.cs`), titled `Space Race`, in its look. White text says who won, or who leads while somebody has not synced since the end and who that is, with how many points, the others' points, from the second stage on the leader of the whole game, and that a rival or the player chose another stage; below it three buttons, each with one line about it: `Play another stage` (greyed with `What you flew has to be synced first.` until the own last share is out), which accepts the date a rival proposed or opens the page `Another Stage` with a date to propose (its button is `Choose`), `Play on without points` and `Stop here`, whose page `Stop Here` stands while the last share goes out. The page is made anew when a share changes what it says and closes when somebody else starts the stage. It takes the place of the message `The game has ended`. It is not a precedent for other dialogs that open by themselves.
- **Exception: the Space Race window** (owner ruling 2026-11-14; `docs/dev/design-competitive-multiplayer.md` 7.13). In FLIGHT and SPACECENTER of a running multiplayer game, "Parsek - Space Race" (3.7d, `UI/SpaceRaceWindowUI.cs`), opened by a `Space Race` button in the main Parsek window, in Basic and Advanced: the players by points, everyone's launches and milestones by day, who holds each first, how many times each player did what, the best single one of each (both owner, 2027-01-02), and per rival a switch that shows or hides that rival's flights. It looks like every other Parsek window (owner, 2026-12-29; until then like stock's dialogs). It is not a precedent for other new windows.
- **Exception: the rivals' filter buttons** (owner request 2027-01-01: "for multiplayer we need 3 extra filter buttons in TS and map view - to easily toggle showing the vessels and trajectories of other players; buttons should show a square with the color and the player name on hover"; "put them at the end, after all the other buttons; after the commnet one"; `docs/dev/design-competitive-multiplayer.md` 7.7). In map view and in the Tracking Station of a running multiplayer game, stock's filter bar (`MapViewFiltering`) ends with one button per rival, at most three, in the order of the space centers (`UI/RivalFilterButtons.cs`). Each is a copy of a stock filter button: a filled square in the player's color when on, its dim frame when off, no number (owner, 2027-01-01: "can we hide the 1 2 3 numbers for the color filters?"), and stock's tooltip with the name as it was typed. A left click turns it over, a right click leaves that rival alone among the rivals or brings all back, as stock's do; the type buttons and CommNet are not touched. A rival switched off in the Space Race window has a greyed button whose hover ends with ": hidden in the Space Race window". The bar's backing is widened to the right by what they take. It covers these buttons only, and is no precedent for other controls on stock screens.
