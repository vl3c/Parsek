# Changelog

All notable changes to Parsek are documented here.

---

## 1.0.6

Not released yet.

### Ghosts

- **The Trajectories mod is off in a Watch and in a Mission Rewatch,** its button and keys too,
  and comes back afterwards as you had it. (TRAJECTORIES-OFF-IN-WATCH)
- **With HullcamVDS Continued, V also steps through the cameras on the ship you watch,** in a
  Watch and in a Mission Rewatch. (HULLCAM-CAMERAS-IN-WATCH)
- **V also puts you in the cockpit of a crewed ship you watch, in the first kerbal's seat,** with
  the flight outside the windows and on the navball. (IVA-VIEW-IN-WATCH)
- **Camera Tools Continued films the ship you watch** in a Mission Rewatch and when you watch a
  far ship: chase, fly-by and path cameras. (CAMERA-TOOLS-IN-WATCH)
- **A looped or route ship that flies more or fewer laps than recorded now lands on its place,**
  after a wait in orbit; a stage that cannot is not drawn. (LOOP-EXTRA-LAPS-MOVE-A-LATER-LANDING)
- **Looping one piece of a flight no longer shows a second ghost of the ship** beside the real one
  while that ship still flies on. (SCENE-GHOST-RULE-ONE-PLACE)
- **One broken recording no longer stops the other ghosts and their ships from appearing,** and
  a flight whose part mod you removed no longer stutters the Space Center. (PAT-4)
- **A looped flight to another planet no longer jumps where it leaves home.** From the pad it lifts
  off up to a day earlier and waits at that planet's edge. (REAIM-SOI-EDGE-DEPARTURE-JUMP)
- **Looped flights from the ground of Eeloo, Moho or Plock straight to another planet now meet it,**
  and leave Moho without a jump at the hour that suits them best. (LOOP-CUT-TRANSFER-NEVER-AIMED)
- **Looped flights to and from a moon of a moon, such as Tal of the Outer Planets Mod,** now meet
  what they fly to and do not jump on the way. (OPM-MOON-OF-A-MOON-NOT-TIMED)
- **A looped ship that only passes low over an airless moon no longer waits for its ground** nor
  jumps at a low braking burn. (REAIM-LOW-BURN-DRAWN-OVER-THE-GROUND)
- **A looped ship that brakes in another planet's air, or very low over one without air, and stays
  in orbit no longer jumps** as it reaches that planet. (REAIM-AEROCAPTURE-ARRIVAL-JUMP)
- **A looped landing on Moho flies at every window and no longer waits far from the planet.** Its
  way in is turned to its landing place, with a bend or a jump far out. (REAIM-LANDING-ARRIVAL-TURN)
- **Looped landings on Duna, Eve and other planets no longer wait far out,** also with a lander or
  probe along: the ship arrives when its landing place has come round. (REAIM-LANDING-ARRIVES-LATER)
- **A looped lander no longer skips its landing while its mother ship waits in orbit,** and docks
  with it again on every launch. (LOOP-CUTS-A-LANDING-BESIDE-ITS-MOTHER-SHIP)
- **Loops and routes to moons of other planets arrive when the moon is in place,** also down to the
  ground of Gilly or Minmus; a few launches still wait far out. (REAIM-LANDING-ARRIVAL-TURN)
- **The few looped flights that still jump there now wait beside their planet** and jump once, when
  they leave, not hours before it. (REAIM-UNTURNED-WAIT-LEAVES-PLANET)
- **Loops and routes between planets launch at the true transfer windows,** from their next launch
  on. A ship already on its way finishes as it started. (REAIM-PAD-ALIGNED-WINDOWS-DRIFT)
- **Loops and routes from a moon to another planet leave with that moon,** Ike, Gilly, Bop and Pol
  included, and meet the station, base or moon at the end. (REAIM-MOON-LAUNCH)
- **The map icon of a looped ship no longer jumps away for a moment** as it leaves a planet for
  another one, or a moon on the way home. (LOOP-FROM-A-MOON-NOT-TIMED)
- **Loops and routes to a moon, or home from it, launch about once a day,** when it stands over the
  launch site or their station there fits; to Minmus with one small burn on the way. (MOON-TURN)
- **A looped flight to another planet starts with a fresh launch when you switch it on,** never
  with a first ship that is already on its way. (REAIM-LAUNCH-BEFORE-LOOP-ANCHOR)
- **Looped flights with gravity assists, there and back, or ending round the Sun now meet every
  planet they pass.** Launches can be years apart. (FLYBY-SEAM-CENSUS-MISSES-JUMPS)
- **A looped flight that burns hard on its way round the Sun now meets its target planet,** in orbit
  or landing there, also when it burns far out on the way to Jool. (FLYBY-SEAM-CENSUS-MISSES-JUMPS)
- **A looped ship on its way to another planet now coasts the way round it was flown,** so it is
  already turned when its next burn starts. (GHOST-ATTITUDE-FOLLOW-RECORDING)
- **A looped landing that first waits in orbit around the Sun keeps its ship in view** all the way
  down on the missions where it vanished before landing. (REAIM-PARKING-APPROACH-GAPS)
- **A looped landing no longer waits in open space and jumps to its planet** on the few missions
  where it did: it waits at the edge of that planet's space. (REAIM-ARRIVAL-WAIT-READS-AS-JUMP)
- **A probe or lander that left its carrier no longer vanishes on its way to another planet** when
  the flight is looped. (LOOP-PROBE-OFF-A-CARRIER-VANISHES)
- **A looped flight to another planet now keeps its ship in view above the air and in the burns**
  that follow, on every run. (REAIM-LOOP-CLIMB-NOT-IN-WINDOW)
- **A probe left at Kerbin no longer vanishes while its looped lander goes down on another planet;**
  its ghost and its map icon stay. (LOOP-LANDING-HIDES-THE-OTHER-SHIPS)
- **A looped flight to another planet burns on its parking orbit,** not hundreds of km off it, when
  the loop skips part of a long wait there. (REAIM-CUT-PARKING-BURN-OFF-ORBIT)
- **A looped landing on a planet with no air no longer jumps on its way down** when the ship
  braked into orbit low over the ground. (REAIM-AIRLESS-CAPTURE-SETS-LANDING-CLOCK)
- **A ship coming in to a planet on a path aimed at the ground no longer vanishes from the map**
  between the edge of that planet's space and its next burn. (MAP-APPROACH-AIMED-UNDERGROUND-HIDDEN)
- **Watching a ship around the Sun from the launch pad now keeps the camera with it.**
  (FAR-WATCH-FROM-THE-PAD-STOPS-FOLLOWING)
- **Opening the Tracking Station while replays fly now puts their map icons in the right place,**
  with one icon per ship. (TS-GHOST-MISSING-FROM-ID-TABLE)
- **The Tracking Station no longer shows ghosts of ships that docked, undocked or flew on later,**
  or that you terminated or recovered. (TS-GHOSTS-OF-DOCKED-AND-EVA-LEGS)
- **A rewatch or rewind no longer shows a ship's map icon before that ship has separated.**
  (CHAIN-MAP-GHOST-BEFORE-VESSEL-BORN)
- **A looped ship's map line no longer goes out for a moment** where two parts of its path meet.
  (LOOP-MAP-LINE-DARK-AT-JOIN)
- **A ghost ship no longer blinks out for a moment** near a ship whose own recording has ended,
  in flight, on the map and at the Space Center. (GHOST-TAIL-LEFTOVERS)
- **A ghost ship no longer shows two map icons** while its own recording is playing.
  (CHAIN-STAND-IN-BESIDE-RECORDING-GHOST)
- **Removed ghosts no longer pile up in memory** over a long session, and the smoke a ghost
  leaves behind keeps its look until it fades. (GHOST-REMOVAL-LEAKS)
- **A ghost no longer bobs up and down beside a real ship,** coasting or with its engines on: it
  follows the curve between its recorded positions. (GHOST-COAST-CHORD-BOB)
- **A part with two folding solar panels or antennas now shows both open on its ghost,** such as
  the double solar wing of Bluedog's Skylab. (SECOND-DEPLOYABLE-NOT-RECORDED)
- **A flap that is open when its ship splits off now stays open to the right side** on the ghost.
  (SPLIT-OFF-OPEN-FLAP-WRONG-SIDE)
- **When a ship's next recorded part starts, its old ghost now goes in the same frame** in most
  cases, also under time warp, instead of staying beside the new one. (SEAM-DOUBLE-GHOST)
- **A looped replay no longer offers to become a real ship:** Warp to Spawn is greyed for it and
  Real Spawn Control leaves it out. (LOOP-REPLAY-OFFERS-WARP-TO-SPAWN)
- **Ships of a looped mission that overlap no longer all follow one ship's orbit** in map view
  and the Tracking Station. (OVERLAP-COPIES-FOLLOW-ONE-ORBIT-ON-MAP)
- **Watching a recorded flight no longer stutters where one part of it ends and the next starts:**
  the ship's ghost goes on instead of being built again. (SEAM-GHOST-HANDOVER)
- **The far camera stays on the copy of a looped mission you watch** when a newer copy launches
  beside your ship. (FAR-WATCH-DROPS-COPY-AT-A-LAUNCH)
- **A rocket on its launch clamps can no longer be pulled out of place** when you stop watching a
  far ghost right after you started. (FAR-WATCH-PULLS-A-CLAMPED-SHIP)
- **A watched loop that ends in orbit keeps flying at its end,** and a watch left with no ghost of
  the mission to follow ends by itself after 45 s. (LOOP-WATCH-HOLD-HAS-NO-LIMIT)
- **A looped ship that flies extra laps to meet its launch window now stays on its map line,**
  at the Space Center too, and beside the ship it docks with. (LOOP-MAP-POLYLINE-PHASING-KNOB)
- **A looped stage that passes Ike on its way down to Duna no longer jumps** as it enters and leaves
  Ike's space. (ABANDONED-STAGE-ASTEROID-AND-MULTI-SOI-LOOP)
- **A looped stage falling to its crash is shown or hidden by where it really is,** not by a spot
  elsewhere round the planet. (LOOP-FALL-DISTANCE-READ-UNTURNED)
- **A looped ship that docks with your station now also meets it on the map** and in the Tracking
  Station, instead of a few km off. (LOOPED-DOCK-LIVE-STATION)
- **A ship that undocks from a station is now recorded beside that station,** also when you stay
  with the ship. New recordings only. (LEAVING-SHIP-RECORDED-ON-ITS-OWN-PATH)
- **Reentry flames stay on ghosts up to about 2.3 km away,** and up to 3 nearby ghosts stay
  visible at up to 100x warp. (REENTRY-FIRE-300M-REACH)
- **A ship left on a path out of the Sun's system no longer gets a predicted path 50 years long,**
  ending as if in orbit. (SUN-ESCAPE-RUNS-TO-THE-HORIZON)
- **Parts you drop on purpose are now recorded whatever their size:** a heat shield or the small
  parts a lander sheds are seen falling away when the flight replays. (DEBRIS-ON-PURPOSE)
- **A lander base left behind when its cabin undocks no longer explodes in the replay;** it stays
  where it landed and comes back after a rewind. (REMNANT-AFTER-UNDOCK-SEALED-DESTROYED)
- **Ghost orbits in the map view and the Tracking Station no longer show Ap, Pe, AN and DN
  markers,** the same as a real vessel you have not selected. (GHOST-ORBIT-NODE-MARKERS)
- **A ghost landing on the Space Center grounds no longer sinks a few metres** just before it
  stops. (END-HEIGHT-COUNTS-THE-SPACE-CENTER-GROUNDS)
- **The map line ahead of a landing ghost now meets the end of its incoming orbit,** with no bend
  or break between them. (MAP-FORWARD-ONESIDED-LEG-ROTATED)
- **The map line ahead of a ghost no longer disappears while a kerbal is outside,** and no longer
  stops at an EVA, a staging or an undock ahead. (MAP-LINE-ENDS-AT-EVA)
- **A ghost ship no longer vanishes from the Tracking Station while its kerbal is outside,** icon
  and line both. (TS-EVA-HIDES-SHIP)
- **Map view no longer draws ghost lines or markers beside your own flying ships** after a
  merge, or for a past flight that is not replaying. (MAP-FORWARD-LINE-OF-LIVE-VESSEL)
- **Fewer hitches when time warp starts with far-away ghosts in orbit:** their models are no
  longer rebuilt on every warp. (FAR-GHOST-REBUILT-ON-EACH-WARP)
- **A ghost kerbal's jetpack now shows a clear puff for every burst of 0.2 s or more,** also
  under time warp up to 10x; shorter taps are not recorded. (GHOST-EVA-JETPACK-PUFFS-INVISIBLE)
- **Large careers run smoother in flight, in map view and in the Tracking Station:** Parsek does
  less work per frame for flights that are not replaying. (PER-FRAME-COSTS-2026-12-22)
- **Ghosts coasting on rails no longer jump to the end of their coast,** which also moved the
  watch camera and made planets look out of place. (COAST-CHECKPOINT-SINGLE-FRAME-HOLD)
- **Long orbits you record now keep their true place around a spinning planet** when replayed,
  instead of being turned around it. (COAST-CHECKPOINT-FRAME-ROTATION-RECORDER)
- **A ghost's map icon now starts its orbit from the right place at the end of a recorded
  stretch** that a gap follows. (STATE-VECTOR-SECTION-END-NO-SECTION)
- **A far ghost's map icon and line no longer jump or flicker under time warp,** and a looped
  landing's 3D ghost keeps moving after it arrives. (MAP-ICON-STALE-FLIGHT-MESH-POSE)
- **RealChute chutes open on replays,** each canopy when you deployed, cut or repacked it, with
  the case size, textures and canopy models you picked in the VAB. (REALCHUTE-SUPPORT)
- **With Waterfall, replayed engines and thrusters now show their Waterfall plume,** the same
  one the real engine shows, instead of the original flame. (GHOST-WATERFALL-PLUMES)
- **Parts you resize with TweakScale now keep their size on replays,** with either version of the
  mod; their engine plumes grow or shrink the way that version does it. (TWEAKSCALE-SUPPORT)
- **Station Parts, Near Future and SystemHeat parts move and glow on replays:** habitats inflate,
  centrifuges turn, panels unfold, radiators glow, each door moves. (MOD-PART-MODULE-REPLAY)
- **Engine shrouds of Near Future and other B9PartSwitch parts stay on in replays** until the stage
  below leaves, instead of missing from the start. (B9-SHROUD-RECORDED-AS-THROWN)
- **DMagic Orbital Science parts unfold, turn and glow on replays;** drills, lasers and sample bays
  play, and Universal Storage bays open and close with their instrument. (DMAGIC-SCIENCE-REPLAY)
- **Infernal Robotics Next hinges, rotators and pistons move on replays,** and so does everything
  attached to them. (INFERNAL-ROBOTICS-REPLAY)
- **Kerbal Planetary Base Systems bases replay as you built them:** modules fold out and light up,
  garages keep their shape and move every door, corridors join. (KPBS-BASE-MODULES)
- **Bluedog, Tantares, SpaceY, Tundra, OPT, Airplane Plus and similar packs replay as built:**
  the look you picked, fairings, propellers, wheels, nozzles and dishes. (PART-PACK-SUPPORT)
- **Procedural Parts, Procedural Fairings and B9 Procedural Wings replay in the shape you built,**
  with their size, colours, bells and edges, not as the default part. (PROCEDURAL-PART-SUPPORT)
- **A part whose opening you limited in the VAB opens only that far on replays,** and one saved
  open starts open. (PROCEDURAL-PART-SUPPORT)
- **Airbrakes and flaps already open when a recording starts open the right way in replays,**
  and a part with two flaps moves both. (PART-PACK-SUPPORT)
- **SCANsat scanners unfold on replays, and maps follow your timeline:** after a rewind each part of
  a map comes back on the date you scanned it. (SCANSAT-SCANNERS-AND-MAPS)
- **The ship you leave by switching to a nearby one is now recorded at once,** also when Parsek
  resumes an earlier flight for the switch. (BG-LOADED-VESSEL-UNRECORDED-AFTER-RESTORE)
- **A ship you undocked next to yours no longer jumps about near sea level in the replay** after
  both enter the atmosphere, or its engine stops. (BG-RELATIVE-FRAME-LOST-AT-ENV-CHANGE)
- **Tiny crash fragments of a nearby ship you are not flying are no longer recorded,** the same
  limit as for your own ship. (REC2-5)
- **A nearby ship you undocked something from no longer replays as a plain sphere.** (REC2-6)
- **Your recording no longer ends when two other ships dock near you:** it goes on as the ship
  or kerbal you fly. (TWO-OTHER-SHIPS-DOCK-ENDS-RECORDING)
- **Two ships of your flight that dock with nobody flying them are now recorded as docked,** so a
  rewind brings back one joined ship. (BACKGROUND-SHIP-ABSORBED-KEEPS-NO-ENDING)
- **Grabbing a bigger ship with the claw is now recorded as a docking,** like any other grab.
  (CLAW-GRAB-OF-HEAVIER-SHIP-NOT-RECORDED)
- **A probe dropped from a fast ship no longer starts its ghost a few hundred metres away,** and far
  coasts around the Sun or a planet replay along smooth curves. (STEAM-JOOL2-LOW-SUSPECTS)

- **Committing a flight no longer makes a nearby ship of the same mission vanish,** such as a probe
  you dropped earlier and switch to next. (TREE-LEAF-SPAWN-RECOVERS-OWN-SHIP)
- **A big ship's ghost no longer vanishes as a load or staging finishes,** and its undocks show as
  undocks in the replay, not decouples. (ROOT-PART-FALSE-DECOUPLE)
- **The map stays usable when a ship of a looped mission you focused ends its flight** while newer
  ones fly on. (MAP-COPY-BOOKKEEPING)
- **A recording looped on its own shows its ghost on every run,** also after a run that ended in
  a crash or with a wait. (LOOPED-RECORDING-GHOST-INVISIBLE-AFTER-A-HIDDEN-END)
- **A looping ghost starts each run with the lights it was recorded with and a clean heat shield.**
  (LOOP-RESET-KEEPS-OLD-COLOURS)
- **Watching a looped flight's dropped stage from its own W button now follows it down,** instead of
  standing at the end of its path. (FAR-WATCH-LOOPED-DEBRIS-HELD-AT-END)
- **A distant ghost ship drops its stages when they separate,** not only when you come close.
  (FAR-GHOST-KEEPS-DROPPED-STAGES)
- **Watching a looping mission goes on to its next launch** when that comes within seconds of the
  old one's end; the camera no longer stays behind. (WATCH-HOLD-END-MISSES-RELAUNCHED-COPY)
- **A looping ghost's old crash no longer explodes when you leave time warp,** in flight and at the
  Space Center.
- **Watching an older copy of a loop, the camera stays on it when your ship changes,** and the
  Watching box shows its distance. (WATCH-CAMERA-ON-NEWEST-COPY)
- **A ghost that just reached a new moon or planet can be watched from 50 to 120 km away:** it was
  taken to be still at its old one. (WATCH-REFUSED-ON-STALE-BODY-50-120-KM)
- **The watch camera and the map keep time with a ghost on the Auto loop** while a mission loops
  beside it.
- **A looped ship no longer stands still in its capture burn at another planet,** or jumps into it
  before landing, and its burns are on their orbits on the map. (REAIM-MAP-LEG-TURN-LEFTOVERS)
- **Esc now closes the ghost popup in the Tracking Station,** which came straight back.
- **Picking docking mode on the map while watching a ghost no longer unlocks your ship's controls.**
- **A part a kerbal held before an F5 still shows in the replay after an F9.** (FLT-2)
- **A part a kerbal took off the ship no longer comes back on its ghost** later in the same flight.
  (CUT-BRINGS-BACK-REMOVED-PARTS)
- **A ghost's map icon no longer sweeps round the planet** when its path crosses longitude 180.
  (DATE-LINE-LONGITUDE-AVERAGED)
- **A booster you dropped lands on the ground in the replay,** instead of hanging in the air above
  it, by about 60 m near the launch pad. (TERRAIN-HEIGHT-AT-END-HOLDS-HEIGHT-ABOVE-GROUND)
- **When your ship and another ship of the flight break up in the same moment,** each piece is
  recorded once, so none shows two ghosts. (REC2-3)
- **W, A and D no longer drive your parked rover** while you watch a nearby ghost. (S10-G1)
- **A kerbal on a spacewalk wears their backpack, jetpack and parachute pack in the replay,** in
  flights you already recorded too. (GHOST-EVA-KERBAL-HAS-NO-PACKS)
- **The watch camera glides to the rest of the ship when a stage drops,** instead of jumping.
  (WATCH-PIVOT-JUMPS-AT-STAGING)
- **In Horizon view the picture turns smoothly when a watched ghost reaches another planet,** or a
  moon, instead of in one step. (WATCH-MODE-EASE-SNAPS-ROLL)
- **The map menu of a ghost no longer offers Set As Target while you watch a far ghost:** the target
  was gone when the watch ended. (REWATCH-GHOST-MENU-NO-TARGET)
- **The map line ahead of a ghost climbing or burning into an orbit now runs smoothly into it,**
  instead of ending beside it. (MAP-HEAD-LEG-END-BEFORE-ORBIT)
- **A ghost of a ship you flew on from an earlier flight no longer counts as two comms relays.**
- **A replay with a kerbal in an expansion's suit plays again after that expansion is removed,**
  without the kerbal. (GHOST-KERBAL-OF-A-REMOVED-EXPANSION)

### Mission Rewatch

- **A rewatch no longer ends when you warp over an undock** while another ship of the mission
  still flies: the camera goes on with that ship. (REWATCH-ENDS-AT-A-WARPED-UNDOCK)
- **Switching to another ship while you watch shows it the right way up at once,** with no camera
  turn after the switch. (REWATCH-SHIP-SWITCH-CAMERA-TURNS)
- **After a crash in a rewatch, your save opens only once it is really put back;** a message says
  which file another program is using. (REWATCH-RESTORE-LOCKED-FILE-WAITS-A-START)
- **What you played on after a crash in a rewatch is kept, and so is your save from before it:**
  you then have two saves. (REWATCH-PUT-BACK-KEEP-BOTH)
- **No more short beep in a rewatch each time a kerbal leaves or boards a ship.**
  (REWATCH-EVA-BLEEP)
- **A rewatch's `>>>` warp starts at full speed, slows faster and stops 5 s before the moment**
  (30 s before a touchdown or dock); only your own warp keys or clicks stop it. (REWATCH-JUMP-WARP)
- **A rewatch no longer shows the BetterTimeWarp mod's "Disabling / Enabling EC Usage" messages**
  each time it warps up or down. (REWATCH-MOD-EC-NOTICES)
- **A rewatch no longer shows KSP's messages about science sent, contracts or world firsts,** also
  not in the mailbox; that progress is undone when you leave. (REWATCH-SCIENCE-NOTICES)
- **No more grey marker in the middle of the view after a kerbal has placed science parts,** with
  the KSP Community Fixes mod installed. (REWATCH-MARKER-OVER-KERBAL)
- **With Parallax, no more freeze near the ground when a watched ship returns to a planet,** as at
  Kerbin's parachutes after a trip to Duna. (REWATCH-RETURN-TERRAIN-REBUILD)
- **No short hitch in flight when the clock passes the deadline of a contract done long ago,**
  as at a rewatch's reentry; a rewatch's career updates cost less. (REWATCH-ATMO-ENTRY-RECALC)
- **The map keeps your zoom while you watch a flight:** it no longer jumps far out when a ship
  leaves for another planet or moon, or when you press Tab. (WATCH-MAP-ZOOMS-OUT-AT-SOI)
- **A rewatch no longer stutters each time it passes a science result or a reward** of your
  career. (LEDGER-CLOCK-CROSSING-STALL)
- **Science parts a kerbal placed now stand on the ground when they turn real** in a rewatch,
  instead of floating up to half a metre above it. (PLACED-PART-SPAWN-HOVERS)
- **Ghost kerbals and landed ghost ships on hills and slopes stand where they stood,** instead of
  floating up to two metres above the ground. (REWATCH-EVA-GHOST-HOVER)
- **Real ships can no longer be targeted or lit up under the mouse in a rewatch,** like their part
  menus, which were already locked. (REWATCH-REAL-VESSEL-TARGETABLE)
- **The watch camera keeps your view when it switches between Free and Horizon by itself;** V still
  goes to the view you last had in the other mode. (WATCH-AUTO-MODE-SWITCH-TURNS-VIEW)
- **The watch camera no longer turns away when a kerbal leaves the ship you are watching,** also in
  a rewatch under time warp. (WATCH-LOST-IN-ROW-END-HOLE)
- **The watch camera now stays with the ship when it undocks a piece without controls,** even
  when KSP keeps that piece as the original vessel.
- **A rewatch now also starts when the game's folder and the save have long names.**
  (REWATCH-REFUSED-LONG-PATH)
- **Rewatch shows the mission also when its ghosts are switched off,** and is greyed for a flight
  that never left the launch site. (S6-G1)

### Missions and Re-Fly

- **After a Re-Fly a looped mission, the Missions tab and the Mission Log use the new flight only,**
  not the lost one: no long wait, no second launch. (LOOP-TIMED-FROM-REPLACED-ATTEMPT)
- **The Mission Profile counts a burn that runs across two recorded parts of a flight** as one burn.
  (GAP3-1)
- **Long missions now count years and days** (`T+2y 371d 1:51:18`) in the Mission Log, the
  Mission Profile and the rewatch box, not thousands of hours or days. (MISSION-CLOCK-YEARS-DAYS)
- **Switching away from a probe of your mission no longer swaps it for a copy on another path,**
  so its correction burns stay done. (TREE-CLAIMS-OWN-PROBE-RESPAWN-WRONG-ORBIT)
- **A looped mission to another planet no longer jumps millions of km at each planet after its
  first loop:** every loop draws its own transfer. (REAIM-STALE-ORBIT-CACHE-SEAM-JUMP)
- **A looped mission or supply route no longer stops for good after its 8192nd launch,** and
  looped moon missions no longer cause a hitch late in a career. (LOOP-SCHEDULE-STOPS-AT-8192)
- **Fewer hitches with the Missions window open:** a mission is worked out again only when
  something in it changes. (MISSIONS-WINDOW-REBUILDS-EVERY-FRAME)
- **The Recordings window no longer slows a large career to a crawl** once a flight has left a
  Re-Fly point. (RECORDINGS-WINDOW-SLOW-REFLY)
- **No more hitch every minute with the Recordings or Timeline window open** in a save that has
  Re-Fly points. (REWIND-SAVES-REREAD-EACH-MINUTE)
- **A ship flown on from a saved mission** shows its whole flight in Missions again, and a probe
  you land that way leaves the Re-Fly list. (SWITCH-LINK-LOST-AT-COMMIT)
- **Games saved by 1.0.5** get back a ship's link to the flight that flew it on where no kerbal
  is aboard. The save is backed up first, off the Load list. (SWITCH-LINK-LOST-AT-COMMIT-OLD-SAVES)
- **Flying an Unfinished Flight again with Switch-To or Fly keeps it and its Re-Fly point** until
  it is recovered or lands (a stashed one stays). (UNFINISHED-SLOT-CLOSED-BY-LATER-SWITCH-COMMIT)
- **A quickload no longer drops a staging step from the Mission Log** when the staged parts were too
  small to be recorded. (QUICKLOAD-TRIM-DROPS-CHILDLESS-BRANCH-POINT)
- **A kerbal's line in the Mission Profile now ends where he boards a ship,** instead of running
  on to that ship's landing. (PROFILE-PERSON-LINE-TAKES-BOARDED-VESSEL)
- **The Mission Profile no longer has the Orbit / result column:** hover a row to read its orbit
  or landing, and long names get more room. (PROFILE-RESULT-COLUMN)
- **The Mission Profile shows each EVA and each placed ground part as one row,** instead of
  repeating the kerbal's name or the part two or three times. (PROFILE-EVA-ONE-ROW)
- **The Mission Profile reads orbits flown by hand better:** long RCS firings count as burns, and a
  small burn inside a coast has its own orbit before and after. (MEASURED-COAST-HOLDS-A-FIRING)
- **A looped trip to Moho or Eeloo now draws its transfer ending on the planet** in every window,
  instead of some windows ending far from it. (REAIM-ECCENTRIC-FIXED-VINF-SEARCH)
- **A looped trip that ends in orbit at another planet no longer jumps where it arrives:** its
  transfer meets the recorded arrival at the planet's edge. (REAIM-SOI-EDGE-ARRIVAL-JUMP)
- **A looped trip to a tilted planet like Eve or Moho now leaves and arrives smoothly,** its path
  bending slightly on the way as you flew it. (REAIM-TRANSFER-PLANE-KINK)
- **A looped landing on another planet no longer starts down before its ship arrives,** also after
  a park around the Sun; a docking after one orbit waits too. (REAIM-DIRECT-DESCENT-TRIGGER-EARLY)
- **More looped landings on another planet wait at its edge and land on their spot,** also after a
  park around the Sun; a docking after a long orbit waits too. (REAIM-LANDING-HOLD-EVERY-LANDING)
- **A looped landing with no time to wait for its spot in every window now flies every second one**
  and lands on the spot each time; its supply routes deliver then. (REAIM-LANDING-HOLD-NO-ROOM)
- **A looped ship or route ship that leaves a station no longer jumps** a few km, a minute and a
  half after the undock. (LOOP-LEAVING-A-STATION-ENDS-IN-A-STEP)
- **A route that flies back to its first station now comes in beside it,** not 6 km off until just
  before the dock. (ROUTE-RETURN-TO-START-STATION-OLD-PHASE)
- **The map icon of a looped ship beside a station now stays with the ship,** no longer up to
  1,400 km away. (LOOP-MAP-MARKER-OFF-BESIDE-A-STATION)
- **The map icon of a loop or route ship on its way to a moon or planet now stays on the ship,**
  not on the path it was recorded on. (MAP-MARKER-OFF-THE-AIMED-COAST)
- **A ghost's map icon and line no longer vanish for a moment where a burn ends** and its orbit
  begins. (GHOST-ICON-OUT-ONE-FRAME-AT-BURN-END)
- **A ghost that leaves a tiny moon at high speed no longer jumps far away** until it is out of that
  moon's space. (GHOST-FAST-ESCAPE-FROM-A-TINY-MOON)
- **Watching a looped ship from afar now follows it through its waits,** at a planet's edge and
  while it circles toward a station. (FAR-WATCH-READS-ANOTHER-PLACE-IN-A-WAIT)
- **A loop that docks with a station from its own flight now docks at the real one,** not 5 to 32 km
  beside it. (LOOP-DOCK-WITH-OWN-STATION-NOT-LINED-UP)
- **A looped mission that starts in orbit and docks with one station now launches on a schedule of
  that station's passes,** meeting the station where it is on every run.
- **Some looped landings flown straight to another planet no longer jump where they arrive,**
  nor do stages they drop; a moon pass or Sun park keeps the old look. (REAIM-LANDING-ARRIVAL-TURN)
- **A looped landing that coasts or parks at another planet before it comes down no longer jumps**
  where the descent starts: it lands on its recorded spot. (REAIM-LATER-PIECE-TURN)
- **Watching a looped landing on another planet from far away now follows the ship down,** instead
  of staying behind where it parked. (FARWATCH-REAIMED-LANDING-NEVER-FOLLOWS)
- **A looped trip from the Mun or Minmus into orbit at another planet now meets it,** from orbit or
  from the ground, and no longer jumps where it leaves Kerbin. (REAIM-MOON-LAUNCH)
- **Watch on a looped mission far away now follows the ship that is flying,** not a part of the
  flight that is already over. (WATCH-PICKS-ENDED-LOOP-ROW)
- **The Mission Log's science hover names a renamed ship by its new name** where data went with
  a part or moved to another ship. (MISSION-LOG-SCIENCE-HOVER-OLD-NAME)
- **The Timeline no longer shows a Separation row each time you switch to a ship;** a staging
  or undock still shows one. (TIMELINE-SEPARATION-ROW-AT-SWITCH)
- **A rename made just before a discarded switch no longer leaves the name pointing at the
  discarded flight.** (VESSEL-NAME-STALE-COVERED-IDS)
- **Switching to a ship flown on from a saved mission no longer adds an empty, zero-length piece**
  to its recording list. (CHAIN-PIECE-ONE-POINT-REMNANT)
- **After Merge or Discard on a map switch, the new vessel starts with neutral controls.**
- **Fly on a ship in orbit now records also when the flight takes over 10 seconds to load.**
  (FLY-INTENT-EXPIRES-ON-SLOW-LOAD)
- **Flying an Unfinished Flight a second time no longer shows your first attempt's ghost** beside
  your ship. (SECOND-REFLY-SHOWS-FIRST-ATTEMPT)
- **A Re-Fly that cannot start after loading now says so** and puts your career right; slow PCs
  get at least 10 s to load the flight. (REWIND-FAILURE-LEFTOVERS)
- **Esc on a Re-Fly's revert question, or on the Seal question, no longer locks every control,**
  and Continue Flying no longer leaves the game paused. (REFLY-DIALOG-ESC-LOCKS-CONTROLS)
- **Esc on the question you get when leaving a Re-Fly no longer hides ghost icons on the map**
  for the rest of that flight. (MERGE-DIALOG-ESC-EMPTIES-VESSEL-IDS)
- **Switching away from a ship that did nothing no longer loses a separation another ship of the
  flight had meanwhile:** it keeps its pieces and can still be flown again. (GAP3-2)
- **Leaving a flight right as a stage separates, by any exit, keeps the separated ship's recording**
  and its Re-Fly point. (LEAVING-RIGHT-AT-A-DECOUPLE)
- **The Re-Fly question now says what really happens:** the date you go back to, the ship you fly,
  and that ships recovered later show as ghosts and keep their rewards. (S5-G3)
- **The Mission Profile shows a rover's drives as Drive,** and a bump or an undock is no longer a
  Flight. (S11-G2)
- **The Mission Profile shows `-` for a vessel or phase with a burn that was not measured,** not a
  total that is too low. (S11-G3)
- **A looped mission plays again right after a rewind or an earlier save,** instead of staying
  silent until the date you ticked Loop. (S9-G4)
- **A looped mission without a launch window now shows the countdown to its next launch.** (S9-G6)
- **Driving off in a parked ship you opened from the Tracking Station or the Space Center is now
  recorded** right away. (S1-G1)
- **The Timeline's Custom range reaches Space Center events before the first flight,** and dragging
  one end no longer moves the other. (TIMELINE-ROWS-NOT-FOUND)

### Saving and loading

- **A file another program holds for a moment no longer drops your flight from a save:** the save
  waits briefly, then writes the rest of the flight anyway. (SAVE-LOCKED-FILE-DROPS-FLIGHT)
- **A flight whose file cannot be read during a load is kept, not lost:** it comes back later, the
  flight in progress as its own mission. (LOAD-UNREADABLE-FILE-DROPS-RECORDING)
- **Mission, folder, route and ship names you type with "//" in them are refused,** because the
  save file would cut them short. (FOLDER-NAME-DOUBLE-SLASH)
- **A saved ship with parts you no longer have installed now waits until they are back;** its crew
  is safe, and the game's loading error is gone. (S14-G1)
- **With a planet pack, saving a flight no longer drops recorded points near a small moon.**

### Installing Parsek into a running career

- **Installing Parsek mid-career keeps what you had:** accepted contracts, building levels,
  researched tech and the science from each experiment, also after a rewind. (MID-CAREER-INSTALL)
- **The Timeline shows when Parsek started** in a career it joined later, with the funds, science
  and reputation you had then.
- **Loading a save from before Parsek was installed starts Parsek fresh in it,** instead of mixing
  in the career history recorded after it.
- **The pre-Parsek backup save stays as it was:** Parsek stays off in it and says so when you
  load it.
- **A ship that was already flying before Parsek recorded it** now says so when you try to rewind
  it or its mission to a launch it never had.
- **Reinstalling Parsek takes over what you did without it** as one Timeline row, paying no reward
  twice; you can't rewind or Re-Fly to before the reinstall. (MID-CAREER-REINSTALL-GAP)
- **A building you repaired while Parsek was uninstalled is no longer destroyed again** when you
  reinstall it. (GAP-TAKEOVER-REMAINING)

### Space Center and career

- **Kerbals still out on a mission when you rewind keep the experience they had earned on it** once
  their ship is back and you recover it. (REWIND-LOSES-OPEN-CREW-XP)
- **A ship that comes back at its flight's end now has the kerbals who flew it aboard,** also when
  a stand-in flew it. (STAND-IN-FLOWN-SHIP-SEATS-THE-ORIGINAL)
- **The crew of a ship that just came back are no longer offered for your next launch,** and a
  stand-in aboard a ship is no longer deleted when the kerbal he stands in for returns.
- **A stand-in who flew a mission stays when the original kerbal returns:** he can't fly again,
  takes no crew place, and you can dismiss him for good. (STAND-IN-WHO-FLEW-IS-DELETED)
- **After a rewind, a stand-in is booked for a mission he flew, like the kerbal he covers;**
  another stand-in is offered meanwhile. (STAND-IN-NOT-HELD-FOR-HIS-OWN-FLIGHT)
- **A kerbal who is back home is free again,** also while his stand-in is still out on a flight.
  (S4-G1)
- **No free stand-in for a kerbal you have not hired yet:** after a rewind to before the hire, he
  gets one from the hire date on. (S4-G4)
- **The Timeline and the Kerbals window name the kerbal who really flew:** a stand-in's flight or
  death is no longer shown as the original kerbal's. (S4-G5)
- **A kerbal is free again when his stand-in died in a part that broke off the ship;** before, he
  stayed reserved with no end.
- **Experience a kerbal banked in a lab is no longer lost by a later rewind** once he is recovered.
  (GAP4-3)
- **Fewer and shorter pauses in long careers** when a rewatch or time warp passes career events;
  a reserved kerbal is also freed on time while you are in flight.
- **No more "Kept your earned reputation" message for a tiny rounding difference** when a
  flight is merged. (REP-CURVE-ROUNDING-LEAK-TOAST)
- **A kerbal who stood still before boarding no longer stays reserved after the ship is recovered,**
  and no stand-in comes back for him. (BOARD-POINT-AT-STALE-SAMPLE)
- **Science a landed ship transmits while standing still is always booked to its experiment,** also
  when debris the ship dropped is still in orbit. (SCIENCE-AFTER-TAIL-TRIM-LOST)
- **Career events stay in the save's history after a flight leaves a probe coasting away,**
  instead of being dropped at every later merge. (MILESTONE-WATERMARK-AT-PREDICTED-TAIL-END)
- **An award earned in the flight you are flying is no longer lost** when another flight is merged
  first, for example after a rewind. (WATERMARK-PAST-CLOCK-PRUNES-ACTIVE-TREE)
- **A flight that Parsek splits into pieces is no longer charged a second launch cost** when it
  lost funds on the way, for example to a contract penalty. (SPLIT-FILES-FALSE-VESSEL-BUILD)
- **When several kerbals die at different moments of a flight, each loss of reputation is kept,**
  and a Re-Fly that saves them all gives all of it back. (ONE-DEATH-PENALTY-PER-FLIGHT)
- **Reputation lost when a kerbal dies on another ship of your flight now belongs to that ship,**
  so a Re-Fly that saves him gives it back. (BACKGROUND-DEATH-NO-PENALTY-ROW)
- **An experiment you had already cashed in before installing Parsek no longer pays a little extra**
  when you repeat it after a rewind. (PRE-PARSEK-SCIENCE-FORGOTTEN)
- **A part lent to you for a test contract is taken back when a rewound timeline ends that
  contract,** as in stock, instead of staying free to use. (CONTRACT-CLOSE-SKIPS-CLEANUP)
- **Two contracts that run out in the same moment of a fast time warp now both charge their
  penalty,** as in stock. Before, only the first did. (WARP-LOSES-DEADLINE-PENALTY)
- **A contract that comes back after a rewind or Re-Fly no longer gets the progress of a flight
  you discarded.** (CONTRACT-SNAPSHOTS-LEFT-BEHIND)
- **A one-time strategy, such as Bail-Out Grant, no longer blocks an Administration slot** after
  a rewind.
- **Parsek's dates, durations, route intervals and Warp to time now follow a modded calendar,**
  such as Kronometer's, instead of stock's days and years. (PLANET-MOD-SUPPORT-PRIORITY)
- **A kerbal left outside on EVA keeps his seat from a stand-in,** and no longer dies on an escape
  path while his flight waits to replay. (RESERVED-EVA-REMOVAL-DELETES-LIVE-EVA)
- **After a rewind, a contract for a new station, base or satellite counts the ship you launch for
  it,** and not an old ship that comes back at the end of its flight. (X2-G2)
- **Sending science from a lab counts as a real visit,** so a rewind no longer pays it twice.
  (S3-G1)
- **After two rewinds a reward is counted once and never taken back by mistake,** also when the
  second one goes to a launch from before the first.

### Rewind

- **The fee a contract pack charges for accepting a contract is held back once after a rewind,**
  not twice, and the Timeline names it. (MOD-CONTRACT-ACCEPT-FEE-NOT-HELD-BACK)
- **DMagic's own figure for asteroid science goes with the flight that earned it** after a rewind
  or a Re-Fly. (DMAGIC-ASTEROID-CORRECTION-UNTAGGED)
- **A building level you bought later comes back after a rewind** also with a mod that changes how
  many levels buildings have, such as CustomBarnKit.
- **A ship lost under time warp at the Space Center stays lost** after a later rewind.
  (SHIP-LOST-IN-WARP-OUTSIDE-FLIGHT-NOT-NOTED)
- **A mod you installed after a launch now works after you rewind to that launch,** or re-fly it,
  without loading the save again from the main menu. (MOD-ADDED-LATER-MISSING-AFTER-REWIND)
- **Rewinding to a career's first launch no longer keeps the reputation that flight earned.**
  (REPUTATION-START-OF-ZERO-NOT-STORED)
- **Debris left in orbit comes back after a rewind years later,** where its path has taken it,
  even past many close passes of the Mun or Moho. (SPAWN-CARRY-LONG-GAP)
- **A ship you switched back to and flew on now ends its old recording where you took over,**
  keeps its crew alive and comes back after a rewind. (PREDICTED-DROP-LOST-AT-COMMIT-SELF-SUPERSEDE)
- **A ship you leave falling toward the Mun or another airless body now crashes when it hits the
  ground,** not an orbit later or as a ship around Kerbin. (LEFT-SHIP-CRASH-PREDICTED-LATE)
- **A lander left in a deep basin of the Mun, Vall or Eeloo comes back on the ground,** not in the
  air above it. (SPAWN-BELOW-ZERO-ALTITUDE)
- **A plane no longer comes back inside a craft parked behind it;** it appears a little back along
  its own path instead. (SPAWN-BOX-IGNORES-ROTATION)
- **A ship moved back from a blocked landing spot no longer comes back partly in the ground.**
  (WALKBACK-SNAPS-TALL-SHIP-DOWN)
- **A kerbal left on EVA comes back even if his stand-in is flying another ship by then,** and an
  EVA with nobody in it is never put in the world. (CREWLESS-EVA-SPAWN)
- **A missing part mod no longer closes a Re-Fly point for good:** install the mod again and it
  works, also for points that were already closed. (MISSING-MOD-DISABLES-REWIND-POINT)
- **A ship you docked with in a flight you then reverted comes back after a later rewind,** also in
  saves where it was already missing. (DOCK-MARK-SURVIVES-UNDONE-DOCK)
- **A nearby ship you only switched to for a look goes on being recorded** after a quickload or a
  scene change, so its later landing is in the replay. (LOOK-AT-SHIP-STOPS-ITS-RECORDING)
- **A rewind or a Discard Re-Fly waits a moment when another program is using your save file,**
  and stops with a message if it is still in use. (REWIND-FAILURE-LEFTOVERS)
- **A station held back by a rewind no longer shows its ghost in the shape of an earlier rewind**
  when you then start a Re-Fly.
- **Flying a ship from the Tracking Station or Space Center now keeps the timeline's rules:** a
  ship a later mission needs no longer turns real too early. (TS-FLY-SKIPS-SCENE-SETUP)
- **A station, base or satellite contract no longer fails after a rewind** because its ship was
  brought back. (CONTRACT-TARGET-SHIP-LOST-AFTER-REWIND)
- **After a rewind, a kerbal already rescued by then is no longer still in their pod.**
  (REWIND-STALE-WORLD-RESCUE-BEFORE-LANDING)
- **A plane left where it was rolled out on the runway is retired at the end of its flight,** at
  every runway level, like a rocket on the pad. (KSC-RUNWAY-CIRCLE-MISSES-SPAWN-POINT)
- **Long ships that come back near each other at the Space Center no longer overlap,** and one moved
  aside stands on the ground of its new spot. (SPAWN-AT-SPACE-CENTER-FIXED-GAP)
- **After a crash or forced close in mid-flight, a rewind brings that flight's ship back** at its
  end. (FLIGHT-CUT-SHORT-HAS-NO-SHIP-AT-ITS-END)
- **With a mod that changes how many levels buildings have, such as CustomBarnKit,** a rewind no
  longer undoes a paid building upgrade.
- **After going back, an experiment that returns beside its science station keeps its science**
  instead of starting again. (GROUND-SCIENCE-EXPERIMENT-AFTER-STATION-LOSES-PROGRESS)
- **A base another ship destroyed stays destroyed.** After a rewind it stands there as a ghost
  until the moment it was lost. (S2-G1)
- **A ship comes back after a rewind also when you launched the same craft again meanwhile.**
  (S12-G1)

### Fast-forward

- **Fast-forwarding in orbit no longer turns your orbit with the planet or drops nearby ships:**
  ships carry on along their orbits. (FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS)
- **A time jump treats your other ships like time warp:** they no longer miss a planet or moon, and
  one that hits it is lost, with a warning and a message. (CLOCK-JUMP-SKIPS-OTHER-SHIPS-SOI)
- **Warp to Time pressed in flight keeps your flight as it is** instead of going back to the last
  autosave. (WARP-TO-TIME-LEAVES-FLIGHT-UNSAVED)
- **A forward jump is refused while a kerbal is on a ladder,** as the game refuses time warp.
  (FORWARD-JUMP-EVA-LADDER-DRIFT)

### Supply routes

- **A supply run now fills a station until it is full, even when only part of the cargo fits,** and
  its depot pays at each stop only for what that stop takes. (S7-G1)
- **Pausing a supply route between two stops now lets the run finish first.** (S7-G1)
- **A supply route to or from a station very low over an airless moon now docks with it,** and no
  longer leaves months later to stop beside it. (ROUTE-LOW-STATION-READS-AS-GROUND)
- **A supply route's ship no longer vanishes up to a minute before it reaches its station.**
  (ROUTE-ENDS-BEFORE-ITS-DOCK)
- **Supply routes and looped missions wait about 10s at a ground stop, however often you docked,**
  not as long as you did. A loop period must fit the shorter run. (ROUTE-DOCKED-TIME-IN-RUN)
- **Time warp and Parsek's time jumps now run every supply route trip that came due,** in order,
  each delivering or held at its own time; a long warp is one Route History row per stop.
- **A depot route with several stops now takes from the depot what every stop gets from it.** A
  route made before 1.0.6 keeps its old charge: create it again. (ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY)
- **Docking several times at one station in a flight now makes one route stop** with the net cargo;
  a dock that moved nothing no longer blocks the route. (ROUTES-FINISH-1-0-6)
- **Flying the station itself back onto your ship now counts as the same route stop,** not a stop
  at your own ship. (ROUTES-FINISH-1-0-6)
- **A supply route no longer waits forever because it misread the station's speed** right after a
  recorded dock and took it as moved. (ROUTE-STATION-FLOWN-IN-THE-RECORDING-READS-MOVED)
- **A supply ship between two stations circles on the way until the other station is in place,** for
  at most a little extra fuel, which the first station pays. (ROUTES-FINISH-1-0-6)
- **A supply ship from the ground now leaves whenever its station passes over the launch site,**
  often within the hour, not once every few days. (ROUTE-GROUND-LAUNCH-WAITS-DAYS)
- **A route that flies from one station to another and back picks its wait there for each trip,** so
  both docks line up when they can, not repeating yours. (ROUTE-DOCKED-TIME-IN-RUN)
- **A supply route on to another station waits docked at the one before it** until that lines up,
  from the ground too. Its first two docks are at the real stations. (ROUTES-FINISH-1-0-6)
- **A route's ship is drawn again after it leaves a station on the way,** not hidden for the rest of
  its trip. (ROUTE-SHIP-HIDDEN-AFTER-MIDDLE-STATION)
- **Changing how often a supply route flies no longer delivers its last cargo again:** the ship on
  its way flies on, the next one keeps the new distance. (ROUTE-INTERVAL-CHANGE-PAYS-A-RUN-AGAIN)
- **After a rewind, a supply route waits for a station a saved flight still uses,** and says until
  when. (X1-G1)
- **A supply route whose base or station is gone reads Broken in red,** and says what you can do.
  (S7-G3)
- **A linked supply route no longer waits for a partner whose base or station is lost.** (S8-G2)
- **A route ship flying from one station to another now docks at the destination's port,** not
  a few hundred metres away. (ROUTE-APPROACH-ANCHORED-TO-START-STATION)
- **A looped ship on its way to dock at a real station no longer jumps far away for 20 seconds**
  minutes before the dock. (LOOPED-DOCK-APPROACH-BODY-FIXED-JUMP)
- **A route from the pad to a station that waits for its station to line up now shows when it looks
  again** in its Next column, instead of "No run scheduled".
- **The Logistics window shows that a station has moved before a delivery is held up.**
- **A looped landing route to another planet delivers when its ship lands,** no longer up to a
  day early or late when the ship was not on screen. (REAIM-S4-DELIVERY-OFFSET-COLD-CACHE)
- **Mining earlier in a ship's recording now still counts when you fly that ship on,** so a supply
  route from it is no longer refused for cargo with no recorded source.
- **The Trim window can start a route at a stop when the flight's last stop only loads cargo:**
  tick the legs up to a stop that receives cargo and the route ends there.
- **Flights where only part of the run works as a supply route can now become one:** Create route
  opens with that part chosen. (ROUTES-FINISH-1-0-6)
- **The Trim window no longer offers a cut whose ghost would stop just short of a stop's dock,** so
  a trimmed route can no longer run without ever delivering. (ROUTES-FINISH-1-0-6)
- **A route's ghost no longer draws the depot at a dock where nothing was moved** before the
  route's first stop. (ROUTE-SECOND-VISIT-DESTINATION-STATION-GHOST)
- **A route that docks twice at a station no longer draws a second station there in between,** and
  such a flight from a depot can now become a route. (ROUTE-REDOCK-STATION-LEG-DRAWN)
- **Supply route windows name every depot and stop by its vessel** when Parsek knows it, not by a
  number or by the planet it stands on. (ROUTES-FINISH-1-0-6)
- **Trimming a route clears its old hold,** so it no longer names a depot the route stopped visiting.
- **A route whose ship refines cargo on the way now takes the ore it used from its depot.** Only
  flights recorded from 1.0.6 on are charged, and a fuel cell powering a drill never is.
- **After a revert or a rewind a supply route is on or off as it was in that save,** and serves the
  same depots, not a craft that had stood in for a lost one. (ROUTE-STATE-KEPT-WHEN-GOING-BACK)
- **A sent supply run can no longer be cancelled once it has left with its cargo,** so the cargo is
  not lost between two stops. (ROUTE-SEND-CANCELLED-MID-RUN)
- **A route with several stops no longer skips its last stop after a long stay docked there.**
  Delete an affected route and create it again. (ROUTE-LONG-LAST-STAY-CUTS-HOP)
- **An EVA while docked at a stop, or another ship leaving it, no longer drops that stop:** cargo
  taken there was free. An older such flight is refused. (ROUTE-SPLIT-STAY-WINDOW-NEVER-CLOSED)
- **A flight that drops cargo at two bases in turn is no longer refused as over-delivered.**
  (ROUTE-TWO-DROPS-REFUSED)
- **The countdown of a supply route to another planet now ends when its ship really lifts off,**
  up to about 6 hours before the launch window. (ROUTE-REAIM-COUNTDOWN-LATE)
- **Create Route and Trim now show how often the route will run,** for example "Runs about every
  2y 57d", and say when it sometimes waits much longer. (ROUTE-TIME-BETWEEN-RUNS)
- **The arrival date of a supply run now counts the laps it adds or leaves out on the way** to meet
  its launch window. (ROUTE-ARRIVAL-LEFT-OUT-LAPS)
- **When a route is changed while its ship is drawn docked at a middle stop,** station parts hidden
  for the old route show again if the new one draws them. (ROUTES-FINISH-1-0-6)
- **The camera no longer stays locked after you rewind with the mouse over the Logistics window.**
  (LOGISTICS-LOCKS-CAMERA)
- **The supply route offer, and the losses a Re-Fly took back, are now shown after a flight ends,**
  in the next scene, instead of being lost while it loads. (S12-G5)

### Launch sites from other mods

- **Launch sites added by Kerbal Konstructs, on any world, now work like the stock ones:**
  parked ships are put away and routes load there for free. (LAUNCH-SITE-MOD-SUPPORT-PRIORITY)
- **A space center moved with KSC Switcher is now found where it stands,** so ships left on its
  pad are put away there. (LAUNCH-SITE-MOD-SUPPORT-PRIORITY)

### ResearchBodies

- **Planets hidden by ResearchBodies are only found by you, never by a replay.**
- **What ResearchBodies pays and charges for a planet is counted once after a rewind.**
- **After a rewind, planets you found or researched come back at the date you found them.**

### Performance

- **Fewer short freezes in flight in a big career:** Parsek no longer makes garbage each frame for
  every recording, nor for log lines it does not write. (PLAYBACK-FLAGS-GARBAGE-PER-FRAME)
- **Flight runs faster in a big career with flights stored in many pieces.**
  (PLAYBACK-FLAGS-CHAIN-QUERIES-QUADRATIC)
- **Recovering a ship full of science no longer freezes the game for seconds,** and a deployed
  experiment's result costs half the hitch. (LEDGER-RECOVERY-RECALC-PER-SUBJECT)
- **No more freezes of 10 seconds or more when time warp ends** after you researched several
  techs in one sitting. (TECH-TREE-REFRESH-CONTRACT-FREEZE)
- **Max Progression in the Alt+F12 cheat menu no longer freezes a career for over an hour,** and
  several world-firsts at once cost one short pause. (MAX-PROGRESSION-RECALC-STORM)

---

## 1.0.5

### Main menu

- **The main menu shows Parsek's version under the game and DLC versions,** for example
  "1.0.5 Parsek", in the same lettering.

### Space Center and career

- **After a rewind you can research, buy parts, upgrade or repair earlier than the timeline,**
  with free money; the button says so. (FACILITY-UPGRADE-EARLIER-THAN-COMMITTED)
- **Open contracts no longer hold back funds:** only committed future costs are reserved; a
  failed contract's penalty is paid when it happens. (CONTRACT-PENALTY-HOLD-REMOVED)
- **The funds and science hover is easier to read:** it has Parsek's solid window background,
  and Total minus Reserved is the number on the bar. (FUNDS-TOOLTIP-DOES-NOT-ADD-UP)
- **Mission and mod rewards are kept after a rewind too;** if paid again you keep the larger of
  the two, never both. (MOD-INCOME-KEEP-COUNT-ONCE)
- **A reward is never taken back twice:** not after a rewind, a fast-forward and a load, nor in a
  save from an older Parsek. (TAKE-BACK-AFTER-A-SAVE-OF-A-CROSSED-REPEAT)
- **A contract a recorded flight already finished closes when a later flight's clock passes it,**
  so stock cannot pay it again. (CONTRACT-REPAID-IN-FLIGHT-BEFORE-TAKEBACK)
- **A first-time reward stock pays again at the Space Center after a rewind is no longer lost**
  from the career's funds, science and reputation. (KSC-KIND-ROW-COUNTS-REPEAT-BEFORE-ENRICHMENT)
- **Loading from the main menu or merging a Re-Fly no longer briefly gives the career reputation**
  and firsts from flights still ahead of its clock. (REPUTATION-UNCUT-WALK-WRITES-FUTURE)

### Timeline, Missions and Recordings

- **Y opens and closes the Parsek windows** like the toolbar button; change the key in KSP's
  main menu Settings > Input. (PARSEK-MENUS-KEY)
- **Hiding the Parsek windows with Y or the toolbar button remembers them:** showing them again
  reopens the same windows where they stood. (PARSEK-WINDOW-LAYOUT-ON-HIDE)
- **The Timeline shows the funds and science you could spend at each row's time,** in two
  tight columns after the date (repeats left blank); its dates drop their commas.
- **The Timeline is shorter:** identical rows show once with a count, such as "(x2)", and EVA,
  Board and spawns you cannot control moved to Details. (TIMELINE-REPEATED-ROWS)
- **Cheats show on the Timeline's Overview as one pink row per run,** and tech unlocks as blue
  rows such as "Tech: Heavy Rocketry -90 sci". (TIMELINE-CHEAT-AND-EVA-ROWS)
- **The Timeline's Launch row names the mission too,** it skips stock's automatic crew removals
  and repeated crew assignments, and its time column is narrower.
- **Flag plants show in the Timeline's Details, the Mission Log and as Mission Profile events**
  you can warp to in a rewatch. (FLAG-PLANT-EVENTS)
- **A mission can take any name:** if a folder already has it, the folder becomes "Name #2" and the
  mission keeps the typed name. Parsek 1.0.4 shows such a save with no folders. (FOLDERS-BY-ID)
- **The Recordings tab has no hand-made folders any more:** each mission keeps its own, and an
  older save's are folded back into them. (MANUAL-FOLDERS-REMOVED)
- **Recordings tab rows are tighter, like the Profile window:** folder names are bold, and the
  tree lines are gone. Renaming a mission no longer collapses its folder.
- **Double-click a ship row in the Missions tab to rename that ship;** the mission keeps its name.
- **A ghost can be renamed in map view and the Tracking Station, renaming its ship,** and a ship's
  type can be chosen with its name, as in stock's rename dialog. (SHIP-TYPE-FOLLOWS-NAME)
- **Renaming a vessel no longer edits its recordings or renames its debris:** each keeps the name
  it was flown under, and Parsek shows the new name over it. (RECORDINGS-IMMUTABLE-NAMES)
- **A renamed ship keeps its new name** in the career log's vessel recovered / terminated lines and
  as a supply route's depot origin. (STORED-NAME-LABELS)
- **Reverting a flight also undoes its stock rename on a ship that undocked from the renamed one.**
  (VN-REVERT-UNDO-ROW-ON-SPLIT-OFF-GUID)
- **Mission Profile says "Mun free return" only for a trip that comes back to Kerbin,** and a
  probe's first section starts at its separation. (PROFILE-STEP2-REVIEW-LEFTOVERS)
- **Mission Profile shows flown time it cannot read at a flight's end as its own "In space" phase,**
  and rows with nothing under them have no fold triangle. (PROFILE-LAST-PHASE-SWALLOWS-POINTS-TAIL)
- **Clicking inside a name or number you are editing no longer closes the field,** and opening a
  loop period no longer changes its value. (EDIT-FIELD-CLICK-AWAY)
- **The Timeline's Last Day, 7d, 30d and This Year keep Space Center actions** made after your last
  flight, and a flight clicked in Kerbals is found and shown. (TIMELINE-ROWS-NOT-FOUND)
- **A kerbal who died outside a recorded flight shows as Lost in the Kerbals window,** no longer
  as Available.
- **Recordings tab folders now sort by # and Launch Site too,** and windows open no taller than the
  screen at a large UI Scale.
- **Refusals and help texts use plain words:** why a flight cannot be watched, archived, rewound or
  flown again, and that Seal is for good. (PLAYER-TEXTS-DEVELOPER-WORDS)
- **The greyed "Warp to Next Spawn" button now says why,** and a second Diagnostics Report shows
  the storage sizes of that moment.
- **Hovering a long help text no longer widens a Parsek window,** and a window closed under the
  mouse no longer keeps time warp locked. (CTB-LOCK-LEFT-BY-A-CLOSED-WINDOW)

### Flying and recording

- **Flights recorded from now on take about a third of the disk space.** An older Parsek hides
  them, and loses the new part of a flight saved mid-flight. (RECORDER-FORMAT-STEP)
- **Rewind-to-Launch saves and Re-Fly points made from now on take about a tenth of the space;**
  an older Parsek cannot rewind or Re-Fly from them.
- **New flights also split at every maneuver that changes the orbit; older flights keep theirs.**
  Their Recordings rows line up with the Profile's sections. (PROFILE-SECTION-EDGE-UNKNOWN-ORBIT)
- **An older flight's rows no longer change:** flying the ship again gets its own row, and undoing
  a loop, hide or ghost-off setting no longer regroups it. (COMMITTED-ROW-IMMUTABILITY-GAPS)
- **A save keeps the recorded path and orbit of every ship a flight records,** also a save made
  during time warp, so a reload loses none of it. (BG-SECTIONS-NOT-SAVED-AT-ONSAVE)
- **Leaving time warp no longer cuts the orbits of ships you are not flying into hundreds of tiny
  pieces**, which bloated recordings. (BG-CHECKPOINT-PER-FRAME-WARP-EVENT)
- **A ship you only watch coast no longer starts recording by itself** on a round or level orbit, or
  round the Sun. (SUN-ORBIT-COAST-STARTS-A-RECORDING)
- **Switching between two nearby ships no longer leaves a backwards time jump in a recording.**
  (POST-SWITCH-BASELINE-SEED-BACKDATED)
- **A flight that ends in orbit after a last burn no longer keeps the orbit from before that burn**
  as its end. (TERMINAL-ORBIT-OLDER-THAN-LAST-BURN)
- **Rejoining two pieces of a split flight keeps the vessel it ends with.**
  (CHAIN-HEAD-MERGE-LOSES-END-SNAPSHOT)
- **A flight saved just before leaving the scene is no longer stored twice on disk,** unless it
  was left still falling; new flights only. (MERGE-ZERO-DURATION-FINAL-SAMPLE-DROPPED)
- **An EVA hop off the ground no longer shows "Recording STARTED (auto)";** the kerbal's own
  recording just carries on. (STEAM-1207-LOG-FIXES)
- **A kerbal left floating on EVA when you leave the flight is no longer deleted at the next**
  launch and then declared dead. (RESERVED-EVA-REMOVAL-DELETES-LIVE-EVA)

### Rewind and Re-Fly

- **Going back to a launch or a Re-Fly separation keeps what you flew later:** ships and flags
  come back as recorded; one you later recovered is gone. (REWIND-LOSES-HISTORY-FLOWN-AFTER-SAVE)
- **Going back also keeps ships you never recorded as they were,** a ground-science station keeps
  its progress, and a kerbal hired later is hired again. (REWIND-RESTORED-WORLD-PHASE-3)
- **Going back to a launch no longer leaves two copies of a landed ship** whose flight was replayed
  and spawned again after that launch. (RESPAWN-DUP-SAVE-STAMP)
- **A Rewind to Launch no longer brings back a finished Switch-To flight's merge question**
  from the save on disk. (REWIND-RESURRECTS-CLEARED-SWITCH-SESSION)
- **A ship or debris an older flight docked to, boarded or took a part from is a ghost after a
  rewind** to before it, even if it ended recovered or lost. (SEALED-FATE-RULINGS-2026-11-30)
- **Fast-forward and warp messages give the jump in years, days, hours and minutes,** not a
  long count of seconds, on the game's calendar.
- **A rewind or Re-Fly no longer fails to start when another program is briefly reading its**
  save file, such as a virus scanner. (REWIND-SAVE-LOCKED-BY-OTHER-PROGRAM)

### Ghosts and ships that appear

- **A ghost kerbal now shows the part being placed:** the ground experiment or construction part
  held in front of the kerbal while it is positioned. (EVA-HELD-PART-INVISIBLE-ON-GHOST)
- **A ghost shows its ship's flag** on flag decals and flag parts, instead of a black patch.
  (GHOST-FLAG-DECAL-BLACK)
- **Kerbal and ground-part ghosts stand on the ground** instead of floating a little above it.
  (GHOST-GROUNDED-LIFTED-BY-TERRAIN-FLOOR)
- **A part placed on the ground no longer shows up late in a replay** when the game was saved and
  loaded soon after, also in flights recorded before. (MERGE-DROPS-FLAT-HEAD-BEFORE-FIRST-SECTION)
- **A coasting ghost faces and rolls the way the recorded ship did,** so it turns before a burn,
  not during it. (GHOST-ATTITUDE-FOLLOW-RECORDING)
- **Smoother frame rate and fewer stutters in flight with many recordings,** as ghost playback
  costs less each frame. (PLAYBACK-ZERO-GHOST-SPIKES-1207)
- **A ghost's parachute no longer stays open when watching jumps back before the deploy;**
  it folds away like the real chute. (PARTPARITY-STOWED-CANOPY-RENDERED)
- **With a Waterfall light pack, a lit lamp's ghost shows its flare and beam,** and a legacy
  Illuminator Mk2's ghost shows none, like the real lamp. (GHOST-WATERFALL-LIGHT-FX-MISSING)
- **An open-top fairing's ghost panels no longer show a light line along one panel edge.**
  (GHOST-FAIRING-OPEN-TOP-SEAM)
- **A replayed kerbal leaving a command seat no longer blinks out for a moment** between the seat
  and his EVA ghost. (SEAT-DISMOUNT-KERBAL-BLINK-2026-11-24)
- **A dropped stage's ghost no longer blinks out for a moment** where its recording hands over
  from one stretch to the next. (DEBRIS-GHOST-BLINKS-AT-SECTION-SEAM)
- **A stage a later flight docks with or boards no longer vanishes early in its replay** when that
  flight is saved and loaded before its commit. (ABANDONED-STAGE-MERGE-PARTNER-COAST-RELOAD)
- **A ghost's path is no longer drawn in straight lines where a recording repeats one point;**
  it stays smooth. (SPLINE-FIT-DUPLICATE-SAMPLE)
- **A ghost is never loaded as a real vessel,** and no longer earns contract progress or a
  milestone reward. (GHOST-MAP-VESSEL-NEVER-LOADED)
- **Debris appears without an on-screen message,** and merge messages and Real Spawn Control
  list only controllable vessels. (DEBRIS-APPEAR-NO-TOAST)
- **A ship whose orbit reaches a moon no longer spawns in the moon's pull and crashes** after a long
  warp: it follows its path, or does not spawn if it hits it. (TERMINAL-ORBIT-SPAWN-IGNORES-MOON)
- **A science part or ground part a kerbal placed now spawns on the ground** instead of hanging
  about two metres in the air. (PLACED-PART-SPAWN-FLOATS)
- **Quickloading past a split flight no longer spawns a second copy of its vessel;** a copy an
  older build left is removed on the next Space Center load. (CHAIN-HEAD-DUPLICATE-SPAWN-AFTER-F9)
- **A ghost no longer flies straight through a moon where its recording has a gap;** it follows
  its orbit, in flight and on the map, also in old saves. (REWATCH-COAST-THROUGH-BODY)

### Map view and Tracking Station

- **Clicking a looping ghost's own Parsek marker in the Tracking Station now moves the camera**
  to where that ghost is drawn. (TS-MARKER-CLICK-DOES-NOT-FOCUS)
- **A ghost shows one stock map icon from the pad to its orbit, landing or crash,** on the line it
  follows; a target on it moves to the ship it becomes. (MAP-ICON-WHOLE-LIFE-GHOST-VESSELS)
- **A looped mission shows one map icon per replayed vessel,** the same one across its cuts and
  cycles; a copy waiting for its next run has no Tracking Station row. (MAP-ICON-LOOP-GROUPS)
- **A ghost's map lines start at the ghost and end where its flight section ends;** an orbit it
  stays in shows its full ellipse, in map view and Tracking Station. (MAP-LINES-BY-PROFILE-SECTION)
- **A ghost's orbit line no longer cuts through a planet or flashes its old orbit,** and one that
  dips into the air still shows its line ahead. (MAP-ICON-STOCK-LINE-UNDERGROUND)
- **The short map curves joining a ghost's burn line to its orbits are smooth,** and show on a
  later piece of a mission too, as in a rewatch. (MAP-SEAM-BRIDGE-SMOOTH-CURVES)
- **The map view runs faster with many ghosts.** (MAP-ICON-FRAME-COST)
- **Clicking a ghost's row in the Tracking Station list opens its popup,** like its icon; a ghost
  not in orbit no longer claims to show an orbit. (TS-GHOST-ROW-CLICK-POPUP)

### Watching and Mission Rewatch

- **Pressing Rewatch hides the Parsek windows first,** so they no longer stand frozen on screen
  while it loads; Y brings them back after it.
- **While you watch a ghost, warp stops at 100x as it takes off, lands, drives or docks,** with a
  message why; orbits, transfers and resting ghosts warp at any rate. (WATCH-WARP-CAP)
- **The watch camera holds steady:** it no longer spins with the ship, Horizon stays level, Free
  stays on the stars, and it turns to a new SOI's body. (REWATCH-CAMERA-FRAME-SWINGS)
- **The watch camera no longer turns by itself;** like stock's, it eases, tilt included, to the
  stars once the orbit clears the air and back when it drops in. (WATCH-CAMERA-MOVES-BY-ITSELF)
- **Opening and closing the map around a watch keeps the zoom and angle,** the ghost's and your
  ship's, also when the watch began in the map. (WATCH-MAP-EXIT-LOSES-VIEW)
- **The watch camera no longer turns when a looped ghost starts again,** and a [ or ] step eases
  to the view you last had in the new mode. (WATCH-RETARGET-TURNS-VIEW)
- **Ending a watch gives your ship's camera back at the angle you left it.**
  (WATCH-EXIT-LEAVES-HELD-FRAME)
- **The map stays where you focused it while you watch a ghost,** when the watch moves on to the
  ghost's next flight segment or to the next vessel. (WATCH-MAP-FOCUS-PULLED-BACK)
- **If the ghost you switch to cannot be watched, time warp drops to 1x,** as at every other end of
  a watch. (WATCH-FAILED-SWITCH-KEEPS-WARP)
- **A rewatch moves on to the next mission vessel still flying** after a countdown, and ends only
  when none is left; a crash plays its explosion first. (REWATCH-WHOLE-MISSION-END)
- **In a rewatch [ and ] step to the next / previous mission vessel,** dropping warp to 1x first;
  W does nothing, and the Esc menu leaves after asking. (REWATCH-KEYS-STEP-ESC-LEAVES)
- **When a watched kerbal boards a vessel, or a ship docks, the camera moves to that vessel at
  once,** with no wait and no countdown. (WATCH-BOARD-FOLLOWS-AT-ONCE)
- **In a rewatch the Profile's green row follows the event or burn the mission is at,** its warps
  follow the row's vessel, and its stop button reads 1x. (REWATCH-PROFILE-CURRENT-ROW)
- **A rewatch jump stays on the vessel you watch until it docks with, or its kerbal boards,** the
  row's vessel, and moves there at the dock. (REWATCH-JUMP-RIDES-TO-DOCK)
- **In a rewatch, real ships cannot be touched** (part menus, hatches, action groups), and Parsek
  edits are greyed instead of lost at the end. (REWATCH-REAL-SHIPS-UNTOUCHABLE)
- **In a rewatch's map, Tab puts the camera back on the watched vessel,** and a ghost's menu no
  longer offers Set As Target. (REWATCH-MAP-TAB-RECENTER)
- **A watched ship in orbit no longer freezes over the ground or loses its map icon** between two
  recordings, at a dock or between loop copies, and a watch at high warp no longer ends early.
- **A rewatch no longer ends when a watched kerbal places a ground experiment;** it goes on until
  the mission ends. (REWATCH-ENDS-AT-PLACED-GROUND-PART)
- **Warping a rewatch past a dock and undock no longer leaves the camera behind,** and a Profile
  jump then no longer ends the rewatch early. (REWATCH-STUCK-ON-SKIPPED-PIECE)
- **Stepping a rewatch with [ or ] to a part placed on the ground** no longer shows it upside down
  with the camera in the ground. (REWATCH-STEP-LANDED-GHOST-CAMERA)
- **If the game crashes in a rewatch, the next start puts your save back** even if old files
  moved in it, and Rewatch no longer stays greyed. (REWATCH-RECOVERY-OLD-FILE-SKIPS)
- **A rewatch no longer gives up on installs whose Space Center takes over two minutes to load.**
  (REWATCH-ENTRY-TIMEOUT-COUNTS-LOADING)
- **Zooming in close in a rewatch no longer turns the screen grey** with the Deferred and
  Scatterer visual mods. (REWATCH-CLOSE-ZOOM-SCREEN-BREAKS)
- **Leaving a rewatch no longer leaves the Space Center ground black** with Parallax Continued
  installed. (REWATCH-RETURN-KSC-GROUND-BLACK)
- **Watching a ghost parked near a pole of a slow-turning world, such as Moho or the Mun,** no
  longer ends the watch or the rewatch. (FAR-WATCH-POLE-GHOST-ENDS-WATCH)
- **A far watch on a looped mission no longer flicks the camera away for a moment** near a
  moon's surface stretch. (FW5-FOLLOW-TARGET-SKIPS-LOOP-TURN-BACK)
- **A far watch from debris parked at KSC now ends when stock clears that debris away,**
  with the flight-ended screen. (FAR-WATCH-SHIP-REMOVED-AS-KSC-DEBRIS)
- **A modded contract goal can no longer complete on the far-watch camera while you watch;**
  it can complete once your ship has focus again. (FAR-WATCH-MOD-CONTRACT-GOALS-ON-THE-DRONE)

### Supply routes

- **Supply routes can be trimmed:** pick the legs a route repeats, at creation or later; time
  spent docked is a grey line that is never chosen. (ROUTE-LOOP-TRIM)
- **A miner's recorded mining is kept when Parsek cuts the flight at orbit or landing,** so a
  route can start at the mine. Existing routes are unchanged.
- **A route's Update parts button is now Add docked modules:** it asks first, listing what it
  would add, and the change shows on screen and in the route's Log.
- **A supply route's row has a Watch button** that follows its delivery ghost in flight; Log moved
  into the route's details, under Rename and Delete.
- **A mission run by a supply route has a Route button** (was the words "Run by route") that opens
  Logistics on that route.
- **Route intervals and transit times read in game time** ("4m 42s", "1y 3d 2h"), not decimal
  minutes or days; the Every column drops its repeated "every".
- **Supply routes keep their own depots after a rewind;** a missing depot is replaced only by a
  craft within 100 m, never one craft for both ends. (ROUTE-ENDPOINT-DEPOT-LEG-COUNTED-AS-TRANSPORT)
- **A supply route no longer shows Broken after a reload** when nothing about its flight changed.
  (ROUTE-PROOF-HASH-EMPTY-VS-NULL)
- **A route's ghost draws only the transporter at a middle stop,** and leaves no stop ghost behind.
  (ROUTE-MIDDLE-STOP-STATION-GHOST)
- **Send on a paused supply route starts its run at the press,** so the delivery ghost is seen
  leaving. (ROUTE-SEND-PAUSED-GHOST-MID-DRIVE)
- **A supply route starting at a station you docked to and left can be created;** Create no longer
  refused it. (ROUTE-ORIGIN-PEELED-TRANSPORT-REFUSED)

### Looped missions and stations

- **A looped flight to a station meets the real one:** it launches when the station lines up,
  follows it in from its recorded approach and docks into it. (LOOPED-DOCK-LIVE-STATION)
- **A station loop or supply route pauses while its station is off its recorded orbit or speed,**
  says why and how to get it back, and resumes when it is back.
- **Fast-forward keeps nearby ships on their orbits,** and a looped flight meets its station on
  time, also after docking and undocking or waiting extra orbits.
- **A looped mission's falling stage falls to its real crash site once per launch,** at the Space
  Center, on the map and in the Tracking Station. (LOOP-FALL-KSC-TS-SINGLE-COPY)
- **In a looped replay a burn near a moon or planet the mission never lands on stays on its orbit;**
  only the ground below differs. (LOOP-BODY-FIXED-PHASE-MISMATCH)
- **A re-aimed loop ghost cut at the end of a burn starts with its engine bell still hot.**
  (GHOST-NOZZLE-GLOW-REAIM-HISTORY)

### Cheats and other mods

- **Cheat teleports now ask first and take the game off the Parsek timeline;** load the return
  save to come back. (CHEAT-TELEPORT-TEST-MODE)
- **Every cheat to funds, science, reputation or a contract is booked on the timeline;** a rewind
  to before it applies it again when the clock gets there. (CHEAT-REAPPLY-ON-TIMELINE-TRAVEL)
- **A kerbal made with the debug menu's Create kerbal is a free hire** who comes back after a
  rewind, with his stats, even if an applicant took his name. (CHEAT-CREATED-KERBAL-NAME-CLASH)
- **Hack Gravity does nothing in a Parsek game,** and a message says so. (CHEAT-MENU-COMPATIBILITY)
- **An alarm's Jump or /switch in flight asks Merge / Discard first and never opens a ghost;**
  Rendezvous never parks you beside a ghost. (CHEAT-CONSOLE-SWITCH-EDGES)
- **Mining done with Infinite propellant or electricity on cannot feed a supply route:** stock
  converters then skip their inputs. (CHEAT-INFINITE-PROPELLANT-SUPPLY-ROUTE)
- **Regenerate contracts and Kill all comets spare what a committed later flight completes or
  grabs,** and Max tech no longer makes you buy parts again. (CHEAT-MAX-TECH-PRELEDGER-PARTS)
- **A cheat or mod teleport to another planet makes no transfer row, SOI change or cut** in the
  Mission Profile or a new recording. (CHEAT-TELEPORT-CROSSBODY-PROFILE-SOI-EVENT)
- **With StageRecovery installed, a stage it recovers now ends recovered in Parsek,** not crashed:
  no Re-Fly offer, no second payout. (ABANDONED-STAGE-STAGERECOVERY-DOUBLE-PAY)

### Saves and files

- **A save Parsek could not finish loading is never saved over:** Parsek switches off for it and
  keeps its data unchanged until it is loaded again. (COLD-LOAD-FAULT-SAVES-EMPTY-CAREER)
- **A career ledger Parsek cannot read is kept as written,** never saved back empty.
  (LEDGER-UNREADABLE-WIPED)
- **A mission whose recording file cannot be read on load is kept, not erased,** and loads again
  once the file reads. (UNREADABLE-SIDECAR-DROPS-MISSION-FOR-GOOD)
- **A power cut or crash while saving no longer leaves a Parsek file empty or missing;** a missing
  one is put back on the next load. (SAFE-WRITE-NO-FLUSH-BEFORE-SWAP)
- **An error while applying the career to the game no longer stops the rest from applying.**
  (PATCH-STEP-EXCEPTION-HALF-PATCHES-STOCK)
- **A newly committed flight's mission is saved with it at once,** so it keeps the same identity
  from one load to the next. (MISSION-NOT-SEEDED-AT-COMMIT)
- **Temporary rewind saves a crash left in the save folder are deleted on the next load,** so they
  no longer show in the Load menu. (PARSEK-TEMP-SAVES-NEVER-SWEPT)
- **A compressed launch save or Re-Fly point packed again by a gzip tool now loads** instead of
  reading as damaged. (EVE2-LAUNCH-SAVE-GZIP-FNAME)

## 1.0.4

### Mission Rewatch

- **Rewatch a mission from the Space Center.** Its Missions-window button asks first, then replays
  it from stock's pad view; at its end, or on [ or ], a 5 s countdown returns you to your save.
- **A rewatch stays on its mission.** W and Watch reach only its vessels, the map stays with it,
  nothing switches vessel, and Rewind, Warp to and spawn controls are greyed. (MISSION-REWATCH)
- **A rewatch says what you watch:** "Rewatching: mission, vessel, T+time" in the top box, and
  "Preparing the rewatch..." while your save is copied, without pausing the game.
- **The pause menu leaves a rewatch:** Space Center or Main Menu asks, counts down, restores your
  save, then goes there; Save, Load, Revert stay greyed. Closing the game restores your save first.
- **In a rewatch, F opens the mission's Profile;** a row's >>> under "Warp to..." warps there,
  stopping 10 s before it (30 s before a landing or dock). (MISSION-REWATCH-JUMP)
- **Rewatch warp slows down one step at a time,** easing and holding each rate a second, before
  the end and at a jump's target, so the scenery keeps up. (REWATCH-WARP-STEPPED-SLOWDOWN)
- **A rewatch's end countdown starts 5 s before the end,** after 3 quiet seconds at 1x, and the
  camera stays put to the end. (REWATCH-END-WARP-SETTLE)
- **Warp can't be raised during a rewatch's 5 s end countdown;** the warp keys and buttons are
  locked until it ends. (REWATCH-WARP-STEPPED-SLOWDOWN)

### Ghost Watch

- **Watch a ghost far from your ship.** Watch follows a ghost at any body or distance, map and time
  warp too, while your ship is safe; [ or ] brings you back. (FAR-WATCH-CAMERA-DRONE)
- **A far watch follows the whole flight.** It keeps your warp rate, camera angle and zoom across
  recordings, moon crossings and near-watch handovers; the watched ghost stays visible at any warp.
- **A far-watched ghost that ends stays in view:** in orbit it stays in orbit, landed it holds,
  then the watch moves on or hands back; a crash no longer takes the camera with it.
- **A far watch hands your ship back as you left it,** with your camera view; a landed ship stays
  at rest, a pad ship ready to launch, and a ship at sea no longer keeps you waiting 30 s.
- **In a far watch the navball shows the ghost's attitude** and W reaches the newer copy of a loop.
  The camera can't start a rescue, track an asteroid or take an Alarm Clock alarm.
- **Click a ghost's map marker to watch it.** A small menu with a Watch button opens on ghosts
  without a stock map icon. (MAP-MARKER-GHOST-MENU)
- **Drag the Watching box where you like.** It stays on screen and remembers its spot; double-click
  puts it back. Its default spot no longer covers the time warp dial.
- **The watch camera's horizon turns ease over a second;** a ghost standing still faces north.
- **The near watch reaches 200 km instead of 300 km;** past it the far watch takes over.
- **When a watch ends, warp goes to 1x and the camera returns to your ship.** Reaching the
  recording's end first counts down 5 s, which [ or ] skips. (WATCH-END-COUNTDOWN)
- **A watched ghost that turns real does so at once, even under warp, and no longer switches you to
  it;** a message names the new vessel and where it is. (WATCH-END-SPAWN-RETURNS)
- **No "vessel is close" notice during a watch or rewatch:** Real Spawn Control's nearby check
  waits until the watch ends. (WATCH-PROXIMITY-TOAST)
- **Watching a far ghost: Scatterer's atmosphere and EVE's clouds no longer lag and flash.**
  (RENDER-PROBE-WHITE-MASK)
- **Map view stays on a watched ghost during its ascent** instead of jumping to empty space.
  (WATCH-MAP-FOCUS-HIDDEN-ICON)
- **Map view no longer breaks when a watched ghost hands over to its next recording.**
  (GHOST-MAP-SINGLE-REMOVAL-CAMERA-NRE)
- **Pause menu works while watching a far ghost:** exits, Load and Revert end the watch first;
  only Save is greyed. (FAR-WATCH-PAUSE-MENU-EXITS)
- **A far watch on a looped mission waiting for its next launch returns to your ship at once,**
  not first trying to follow the copy that just ended. (FAR-WATCH-MISSION-COPY-WATCH-EXITS)
- **A watch follows a flight to its end.** At high warp it moves on at each recording seam; a ship
  flying on later coasts on its orbit, never sinking into the ground. (WATCH-END-CONTINUATION-COAST)
- **A Timeline launch row's W watches the whole flight,** not only its first piece, so it stays
  on while the ghost flies a later part of it. (TIMELINE-WATCH-OPTIMIZER-PIECES)
- **Watching a recording you looped with its own Loop toggle no longer ends the moment it starts.**
  (PLAIN-LOOP-WATCH-ENDS-AT-ONCE)
- **Watching a looped mission follows a docking.** The camera goes with your ship into the docked
  vessel and back out when it undocks. (LOOP-WATCH-STAYS-ON-THE-DOCKED-SHIP)
- **Opening the map while watching a ghost centres the map on that ghost** again.
  (WATCH-MAP-FOCUS-GHOST-LOOKUP)
- **A watched ship no longer snaps its orientation when its replay switches to orbit or to its
  next recording;** in orbit it points along its path and turns smoothly. (GHOST-ATTITUDE-SEAMS)
- **A watched ghost no longer shows a stray pressure sensor beside it;** Parsek's hidden map
  marker for the ghost stays hidden up close. (GHOST-MARKER-PART-DRAWN)
- **A ghost's map menu Watch button is as wide as Focus and Set As Target** above it.

### Added

- **A vessel's Log lists what you did to its parts**: deploys, gear, bays, lights, chutes, engine
  burns, experiments run (new flights) and the science each flight sent home.
- **The Log says when science data changes hands**: taken by a kerbal, stored, sent, lost or thrown
  away (new flights), and what is still aboard at the end of a flight. (SCIENCE-DATA-MOVES)
- **The Recordings table groups a vessel's rows under its Mission Profile sections:** headers
  like `Ascent` or `Kerbin orbit - Transfer to Minmus`. (RECORDINGS-TABLE-SECTION-HEADERS)
- **New Diagnostics toggle Render probe** logs camera, warp, Scatterer and EVE cloud changes for
  bug reports; Ctrl+Shift+Y marks the log at the moment you see a problem. (RENDER-PROBE-WHITE-MASK)
- **Dev: Utility Weight and PicoPort on the modded test installs.** Lane PP-11 checks their ghosts.

### Changed

- **Ghost engine flames, smoke, RCS jets and reentry fire now show at any time warp** while
  the ghost is drawn; staging puffs and explosions still stop above 10x. (GHOST-FX-UNDER-WARP)
- **A ghost's map line shows only the orbit it is on and the climb, burn or descent right after,**
  not orbits it already left or will reach later. (MAP-PASSED-SEGMENTS-DRAWN)
- **Fly and Switch To are greyed for a ship a later mission still uses** until that mission
  reaches it, like Recover; the button's tooltip says why. (FLY-GATE-CLAIMED-VESSEL)
- **Flying next to a ghost no longer pays the Rendezvous world-first.** Only a real vessel counts.
  (GHOST-MAP-RENDEZVOUS-PAYS)
- **Mission Log and Profile show one row per engine burn,** with its length; close burns fold
  under one row you can open. Hovering a row shows its game date and time. (LOG-ENGINE-BURN-ROWS)
- **The Mission Profile shows every main section in bold;** in a rewatch the current section is
  bold and green.
- **The Mission Profile's delta-v columns read "Spent Δv" and "Left Δv"**; the window opens wider.
- **Mission Profile: burns a minute or two apart count as one maneuver,** so a transfer with a
  trim or a deorbit in four firings starts its section at once. (PROFILE-SECTION-EDGE-UNKNOWN-ORBIT)
- **Mission Profile legs run from orbit to orbit:** a burn on the way is a Correction, and an
  escape reads "Escape from Kerbin", a trip around the Mun "Mun free return".
- **Mission Profile descents are read back from the landing:** a dip taken back is an Orbit
  change, every body has a "Deorbit burn", and "Periapsis lowering" opens Aerobraking.
- **Mission Profile Rendezvous starts at the burn up to the partner:** a wait in a lower orbit or
  a burn before the partner arrived stays an Orbit change.
- **Mission Profile reads a stage left falling to its predicted end:** the Reentry or Descent shows,
  and the hover says which part is predicted. (PROFILE-PREDICTED-TAIL-BLIND)
- **Mission Profile: a probe released on the way to the Mun reads "Transfer to Mun",** even when
  its recording stops before it gets there.
- **Mission Profile reads an orbit from the flight path** when no orbit was saved, so a capture
  or circularization flown without time warp gets its name and section.
- **A Mission Profile orbit row after leaving a moon's SOI shows that planet's orbit,** not the
  moon's flyby numbers. (PROFILE-SOI-EXIT-ORBIT-READS-PREVIOUS-BODY)
- **Ghost RCS puffs only from the nozzles that fire, and only while they fire** (new flights).
  Older recordings no longer puff nonstop. (RCS-PER-NOZZLE-RECORDING)
- **Recordings keep the settled throttle value.** A replayed engine ends on the throttle you left it
  at, not up to 5% off; new flights only. (ENGINE-THROTTLE-EVENT-STEP)
- **Parsek confirm dialogs are no longer hidden behind Parsek windows:** the windows step aside
  while one is open and come back when it closes. (PARSEK-DIALOG-BEHIND-WINDOWS)
- **Esc closes the Parsek window in front**, the main window last; closing the main window closes
  every Parsek window. (ESC-CLOSES-WINDOWS)
- **The Timeline opens scrolled to now,** the current-time line in view with two rows above it.
  (TIMELINE-OPEN-SCROLLS-TO-NOW)
- **The Missions window opens twice as tall as the main Parsek window,** kept on screen.
- **The Recordings table's Loop, Archive and Duration headers fit on one line** at any UI Scale.
- **The main window's Close button sits level with the version text** in its bottom row.
- **Replaced readable .txt recording copies are deleted at once,** not kept 14 days like the real
  recording files; only saves with that debug setting on have them. (DEBUG-MIRRORS-HELD)
- **Dev: the part motion lanes PP-14 / PP-15 now gate:** a ghost deploy that turns late, slow
  or fast against its baseline fails them.

### Fixed

- **Saving is faster in a career with many recordings:** a save no longer re-reads every unchanged
  recording file, so scene changes and quicksaves stop stalling. (SAVE-CLEAN-RECORDINGS-RECHECKED)
- **F9 loads onto the vessel you saved on.** With a ghost replaying in orbit, a quickload or far
  Switch-To could focus a later vessel, such as your flag. (SAVE-ACTIVE-INDEX-AFTER-GHOST-STRIP)
- **Saves no longer grow a little with every rewind.** Stock's contract-offer kerbals are no longer
  logged as career events. (GAMESTATE-STORE-GROWS-PER-REWIND-CYCLE)
- **After a rewind and fast-forward, milestones keep their dates, crew, vessel, crewed status and
  the bodies you reached,** so stock no longer offers them again. (REPLAY-MILESTONE-DETAILS-LOST)
- **After a rewind and fast-forward, kerbals' flight counts and pad-only flights are restored**;
  XP is unchanged. (REPLAY-CAREER-LOG-FLIGHT-COUNTER-RESET)
- **A world record you set without pay, such as a short dive, survives a rewind and fast-forward**
  with its value and date. (REPLAY-RECORD-UNPAID-REACH-LOST)
- **Debris you left in orbit or on the ground comes back after a rewind and fast-forward;**
  clearing it is up to you. (REPLAY-ORBITING-DEBRIS-NOT-RESTORED)
- **After a rewind, a committed rescue plays out on time:** the pod is a ghost until the pickup,
  then empty, and the kerbal joins your crew when that flight ends. (REWOUND-RESCUE-POD-STAYS-LIVE)
- **A rescue pod comes back at its pickup after a second rewind** to a launch made while it was a
  ghost; it was lost for good. (REWOUND-RESCUE-POD-LOST-AT-REWIND-TO-A-LAUNCH-MADE-WHILE-HELD)
- **Ground science picked up by a later flight is a ghost after a rewind** to before the pickup,
  so it can't be picked up twice or keep working. (SEALED-FATE-RULINGS-2026-11-30)
- **A part placed by one flight and picked up in a later one** is no longer spawned again after
  a rewind, a second copy beside the one the kerbal carries. (SPAWN-CLAIM-RESET-BY-FOREIGN-PICKUP)
- **A Klaw-grabbed asteroid is a ghost after a rewind** to before the grab, also for grabs recorded
  by 1.0.3 and earlier.
- **After a revert, a vessel a mission committed in that flight uses is a ghost until the use;**
  Fly, Recover and Delete grey out for a vessel later flights use. (SEALED-FATE-RULINGS-2026-11-30)
- **Ghost replays can no longer complete stock milestones or contract goals,** such as a first
  orbit, by entering a new situation. (GHOST-MAP-VESSEL-SITUATION-EVENTS)
- **No more "Cannot dismiss" message after a tourism contract.** Stock's own tourist cleanup is no
  longer read as you dismissing them. (TOURIST-DEPARTURE-READ-AS-DISMISSAL)
- **A launch whose recording starts just after it leaves prelaunch keeps its rollout cost in its
  mission,** such as a Flea pad test. (LAUNCH-SITE-LANDED-START-ROLLOUT-UNCLAIMED)
- **Science on a vessel Parsek spawned survives an aborted send.** It used to vanish instead of
  going back to its part. (SCIENCE-DATA-MOVES)
- **A ship a later mission docked to, boarded or supplies can't be re-flown,** so it is no longer
  taken away mid Re-Fly; the other half still can be. (REFLY-ACTIVE-VESSEL-DESPAWNED-BY-GHOSTER)
- **That ship's Re-Fly slot is now closed for good in the save,** and a Re-Fly running on it when
  a route seals it can only be discarded. (REFLY-INTERACTION-SEAL-PERSIST)
- **Launching a ship again after a rewind no longer leaves an empty view** when a later mission
  uses the first copy; the new launch stays yours. (CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY)
- **Loading a quicksave flying a ship a later mission uses now takes you to the Space Center,**
  with a message saying when that ship can be flown again.
- **A stage you recover during a Re-Fly now ends Recovered** once the Re-Fly is merged, not crashed
  with its crew dead. (ABANDONED-STAGE-CRASH-PASS-SKIPPED-RECOVERY)
- **A chuted stage you recover during a Re-Fly frees its crew at the recovery** once the Re-Fly is
  merged, not at its predicted landing. (ABANDONED-STAGE-REFLY-RECOVERY-TOUCHDOWN)
- **Leaving for the Space Center or Tracking Station right after a separation keeps its Re-Fly
  point;** its rewind save was lost. (RP-QUICKSAVE-LOST-ON-IMMEDIATE-SCENE-EXIT)
- **A quickload taken mid-burst no longer leaves the ghost's jetpack or RCS plume running;**
  the burst ends where the save was made. (QUICKLOAD-LEAVES-A-BURST-OPEN)
- **Flying a vessel again after it coasted unrecorded continues it in a new piece,** so its ghost
  no longer cuts straight across the coast. (COMMITTED-RESTORE-RESUMES-ACROSS-GAP)
- **Flying a ship again from the Tracking Station or the map keeps it one flight in its mission,**
  not a second ship with its own launch and end. (SWITCH-SEGMENT-CHAIN-PIECES-AMBIGUOUS)
- **Flying a vessel on from the Tracking Station no longer rewrites how its earlier flight ended**
  (its orbit and saved craft). (TERMINAL-ORBIT-RESTAMPED-BY-LATER-RECORDING)
- **Part states survive a takeover mid-flight.** Panels, chutes, wheels and lights that changed
  while nothing recorded now show on the replay. (PART-STATES-LOST-AT-PROMOTION)
- **A ghost that kept flying after its last time warp ends where the vessel ended,** not back at
  the end of the warp. (FLIGHT-END-SEGMENT-BEFORE-POINTS)
- **A map ghost no longer stops partway along its orbit** when the flight was saved during time
  warp. (ORBIT-SEGMENT-DUPLICATE-RAILS-SPAN)
- **A ghost's map line no longer drops out** on a crashing ghost's predicted coast or while it
  coasts until a later recording takes over. (FAR-WATCH-PREDICTED-COAST-MAP-LINE)
- **A ghost waiting at warp to turn real keeps its map orbit line and icon;** the vessel it
  becomes shows its map icon at once, no map toggle. (SPAWNED-VESSEL-NO-MAP-ICON-AFTER-SWITCH)
- **The map no longer draws part of a flight before that flight starts,** such as a stray line
  in front of a ghost's path near the Mun. (MAP-FUTURE-RECORDING-PATH-DRAWN-EARLY)
- **After a rewind and fast-forward, the Tracking Station no longer shows ghosts of finished flight
  legs.** (TS-GHOSTS-OF-FINISHED-CHAIN-LEGS)
- **Ghost CommNet no longer relays from a vessel left on an escape path** until a later flight of
  it starts; nothing else showed it there. (ESCAPE-END-COMMNET-ONLY)
- **A looped interplanetary mission's first launch shows on the pad** at the time its "Warp to"
  names; nothing was there. (WATCH-LANE-REAIM-LAUNCH-NO-GHOST-AT-RELAUNCH)
- **Looped missions show their dropped boosters.** A looping launch's debris now shows on every
  loop, not only after a rewind. (MISSION-LOOP-DEBRIS-DORMANT-AS-HISTORICAL)
- **In an overlapping loop each ghost ends when its own recording ends.** It no longer stands frozen
  until the next launch, or explodes a launch late. (OVERLAP-PRIMARY-HELD-PAST-ITS-RECORDED-END)
- **Ghosts show reentry flames with Firefly installed.** Firefly turns stock's flames off and can't
  draw on ghosts, so ghosts now draw stock's flames. (GHOST-REENTRY-FIRE-OFF-WITH-FIREFLY)
- **Ghost reentry fire and white condensation look like stock's;** the 4 nearest burning ghosts
  wear full fire, the rest a faint glow. (GHOST-REENTRY-FIRE-NOT-STOCK)
- **A heat shield's ghost drops its fairing at staging**, as the real one does, instead of keeping
  it and wearing fire on it.
- **At staging the upper stage's ghost loses its engine shroud; the dropped stage's ghost keeps the
  shroud or heat shield fairing it carried,** as stock shows; older recordings too.
- **A crashing ghost explodes like the real craft:** one stock blast per part, merged as KSP does,
  and bigger at 2 km/s or faster. (GHOST-CRASH-ONE-LENGTH-SIZED-BLAST)
- **Ghost blasts at the Space Center or with the game paused look like KSP's,** close ones merged,
  not a tiny puff; before your first flight of a session, grey smoke, fire only for big crashes.
- **Ghost explosions, puffs, launch dust and reentry fire stay in the air they were made in.**
  They no longer ride along with your own vessel while it flies.
- **Ghost launch dust looks like stock's:** a faint haze spread flat across the ground that thins
  as the engine climbs, spray over water, and the pad's own smoke. (GHOST-LAUNCH-DUST-NOT-STOCK)
- **Solid booster ghosts draw their exhaust sparks.** The Flea, Hammer, Thumper and the other
  boosters with sparks showed only their flame and smoke.
- **A ghost decoupler plays its own white gas burst when it fires,** like the real one; a part that
  breaks off, or a decoupler torn off by force (new flights), draws nothing.
- **Ghosts now splash when they hit water, like the real craft;** a part lost in the sea splashes
  instead of exploding. (GHOST-NO-WATER-SPLASH)
- **Ghost jet plumes and smoke match the real engine** instead of running a little strong in
  the air; the Juno's smoke trail was about twice too long. (GHOST-JET-AIR-TEMPERATURE)
- **A ghost RAPIER's air-mode flames at low throttle no longer pulse in step;** each nozzle
  keeps its own beat, like the real engine. (GHOST-RAPIER-AIR-LOW-PARTICLE-PHASE)
- **Replayed RCS puffs, jet nozzles and fans look like the real ones.** RCS puffs keep their
  speed, Whiplash and Panther nozzles open and close, the Goliath fan spins, Caravel bells glow.
- **Ghost parts move like the real ones:** bays, panels, dishes, ladders, legs, drills and chutes
  start when the real part did and ease, pause and fold as it does.
- **Ghost hinges, rotation servos and pistons move smoothly** instead of in small jumps four times
  a second, and telescoping pistons slide out every segment.
- **Replayed control surfaces deploy at the real speed and turn the same way;** prop and rotor
  blades pitch at once, and the AV-R8 and delta winglets move. (GHOST-SURFACE-DEPLOY-MOTION)
- **Ghost lamps fade on and off as the real lamp does,** and ReStock's surface scanner screen
  lights up with the real one, not a clip later.
- **ReStock claws and rover wheels keep their rods and shocks joined on ghosts** instead of the
  rods floating apart from their cylinders. (GHOST-RESTOCK-CONSTRAINTS)
- **Ghosts of resizable B9PartSwitch parts keep the size you picked.** A Utility Weight set to
  2.5 m or 5 m used to replay at its default 1.25 m. (GHOST-B9-SUBTYPE-TRANSFORMS)
- **Tree rows line up with or without a triangle:** in the Profile, Log, Recordings, Missions and
  group picker; the Log's triangle sits on its row again, not under it.
- **Dev: lane FW-28's orbit check waits for the camera drone to settle on its orbit.**
  (FAR-WATCH-DRONE-SITUATION-STALE)
- **Dev: fewer false log warnings** for sub-point reputation rewards, the early-career orbit
  predictor, rollouts after a revert to the VAB, and stages already marked destroyed.
- **Dev: clearer logs.** A failed ghost map teardown names its error, and drill and ISRU animations
  are logged for every ghost, not just the first.

## 1.0.3

### Added

- **Missions: a Profile window for each mission.** Its new Profile button shows the flight's
  phases, burns, orbits, docking and EVA, with the delta-v spent and left.
- **Recordings keep the game's delta-v.** Each flight now saves the stock delta-v readout at
  launch, burns, staging and docking, which the mission Profile window shows.
- **Dev: five automated lanes for asteroids and comets.** AST-1 to AST-4 and COM-1 fly Klaw grabs, a
  release, rock mining on a route, a Re-Fly across a grab and a comet grab.
- **Dev: chained supply routes and many routes at once are tested.** A hub-and-depot chain and 10 to
  30 routes run through warps, saves and Re-Fly loads.
- **Dev: the leaf placement check also reads height.** For a vessel that ended landed or at sea it
  reports whether it sits buried, in the air or off its depth, without changing the result yet.

### Changed

- **Missions: Clone and Delete are gone.** Each flight keeps one mission (an old copy is dropped
  on load), and interval rows no longer repeat their vessel's Fly / Seal.
- **Abandoned stages fall to the ground in replays.** A stage you drop and stop watching keeps
  falling and explodes where it hits ground or sea, not in mid-air. (ABANDONED-STAGE-D1)
- **Stages left under open parachutes come down and land.** The replay shows the stage under its
  chutes and it appears where it lands; a landing too fast crashes. (ABANDONED-STAGE-CHUTES)
- **A crewed stage skimming Mun or Minmus peaks appears in orbit.** It ends where the crash
  check stopped, crew aboard, not tied up for good. (ABANDONED-STAGE-CREWED-SUBORBITAL-RESERVED)
- **A stage still under its chutes when you leave the flight is lost.** Leaving while it is still
  coming down ends it lost with its crew, as the game does. (ABANDONED-STAGE-Q14)
- **A stage the game deleted is never brought back.** Its replay ends lost with its crew; if the
  game keeps it flying, Parsek follows the real stage. (ABANDONED-STAGE-STOCK-FATE)
- **A stage the game holds elsewhere appears where the game has it.** The replay follows the real
  stage instead of the predicted orbit. (ABANDONED-STAGE-HELD-FINAL-ORBIT-NOT-COMPARED)
- **The crew of a crashed stage are lost, as the game would have it.** A crewed stage whose replay
  ends in a crash loses its crew; flying it again keeps them alive. (ABANDONED-STAGE-C1)
- **Recovering a stage Parsek said would crash brings it home.** Recover it before or after the
  predicted crash and it ends Recovered with its crew. (ABANDONED-STAGE-RECOVERY)
- **A stage on its way to the Sun settles into its final orbit.** It appears there as a real vessel
  when the replay gets there, instead of never. (ABANDONED-STAGE-L9)
- **Flying an abandoned stage again takes it back.** Switching to, docking with or boarding it drops
  the crash prediction and records it for real. (ABANDONED-STAGE-P1)
- **High time warp stays smooth with many supply routes in a long career.** Each route now reads
  only its own events, so warp no longer slows as the career grows.
- **New flights split the way a mission reads.** Reentry and aerobraking get their own rows, rows
  are named by mission part, and older flights keep theirs. (OPTIMIZER-SPLIT-RULES-V2)
- **New flights also split where a burn changes the orbit.** Reaching orbit, a transfer, a capture
  or a deorbit starts a new row; older flights keep theirs. (OPTIMIZER-SPLIT-RULES-V3)
- **No Re-Fly on a flight a supply route uses.** The Fly button is greyed out and its tooltip says
  to delete the route first. (REFLY-ROUTE-SOURCE-REFUSED)
- **Deleting a supply route mid-trip now warns that its cargo will be lost.** The delete
  confirmation says so when cargo is already aboard. (ROUTE-DELETED-MID-CYCLE-LOSES-CARGO)
- **A rock you let go of never becomes a Re-Fly slot.** A released asteroid or comet gets no rewind
  point and never shows in Unfinished Flights. (ROCK-RELEASE-REFLY-SLOT)
- **A probe on an escape path becomes real at its recording's end.** It used to vanish; it now
  appears on its recorded path. (SPAWN-ESCAPE-TRAJECTORY-NEVER-SPAWNS)
- **Mining an asteroid on a supply route works like mining the ground.** A route that mines a rock
  never drains the real rock.
- **A vessel you are not flying keeps one recording when it stages.** It carries on past the
  separation, so the Recordings list shows one row. (BG-SEPARATION-CLOSES-PARENT-RECORDING)

### Fixed

- **Ghost smoke stays behind in the air, not around the rocket.** A ghost beside your vessel, in
  the air or in orbit, hid in a ball of its own smoke. (GHOST-SMOKE-RIDES-ACTIVE-VESSEL)
- **A planted flag always comes back after a rewind.** It was lost when time warp or the Tracking
  Station passed its moment. (FLAG-LOST-WHEN-REPLAY-HAD-NO-GHOST-2026-11-24)
- **A looped ghost's map icon no longer flashes far from its orbit.** It is placed on the orbit
  before it shows, also while paused. (MAP-ICON-SHOWN-BEFORE-DRIVEN-2026-11-24)
- **A dropped stage's fall no longer slows a looped mission.** The loop keeps its period and the
  fall plays to its impact beside the next launches. (LOOP-TIMING-READ-THE-PREDICTED-FALL)
- **Some orbital flights no longer count as changed on every load.** They were rewritten each time,
  and a supply route flown from one could stop. (CHECKPOINT-BRIDGE-COVERED-IS-NOT-A-CHANGE)
- **A kerbal's jetpack plume shows on the replay.** A pack deployed before the recording picked the
  kerbal up is now recorded. (EVA-JETPACK-DEPLOY-LOST-AT-PROMOTION)
- **Dropped boosters fall smoothly in replays.** Their ghosts no longer hang in the air for half a
  minute and then jump kilometres down. (DEBRIS-GHOST-HANGS-PAST-THE-SAMPLING-RANGE)
- **A craft the game unloads far away keeps its parts.** A stage left flying, or a pod landed over
  2.5 km away, is no longer counted as destroyed or stored empty. (UNLOAD-READ-AS-DESTRUCTION)
- **A kerbal on EVA stays beside the ship on replay.** Before its first move the ghost stayed
  behind while the ship flew on. (SWITCHED-TO-KERBAL-UNRECORDED-UNTIL-TRIGGER)
- **Ghost lights and heat glow match stock.** Ghost lamps shine as bright as real ones, engine
  nozzles heat up, and nose cones that never glow stay dark. (GHOST-LAMP-LIGHT-INTENSITY)
- **Ghost RCS puffs show mid-burn.** A ghost that comes into view while its RCS fires shows the
  puffs at once, not at its next RCS change. (GHOST-RCS-DARK-AFTER-FX-SUPPRESSION)
- **Ghost engines leave no smoke trail in space.** Their smoke thins out high up and is gone in
  vacuum, as on the real engine. (GHOST-SMOKE-IN-VACUUM)
- **Ghost RAPIER engines show the RAPIER's own trail.** They drew a thick grey smoke trail the
  real engine does not have. (GHOST-RAPIER-AIR-SMOKE-SUBSTITUTE)
- **Ghost jet smoke and plume sizes match stock.** A ghost's flame and smoke follow its throttle,
  altitude and speed as the real engine's do; jets no longer draw a thick trail.
- **Ghost engines draw only stock's plumes.** Nine engines (the Twin-Boar, Mammoth and Rhino among
  them) had an extra or replaced flame on their ghosts. (GHOST-ENGINE-ADDED-PLUMES)
- **Ghost effects sit and scale like the real ones.** Flames on rescaled parts are no longer too
  large, the Mainsail's side flames are in place, ReStock claw lamps show their pattern.
- **Ghost nozzles heat up as the real ones do.** ReStock engine bells and RCS ports glow; jets and
  boosters that stay dark or heat slowly do too. (GHOST-NOZZLE-GLOW-WRONG-SOURCE)
- **The launch escape tower's ghost burns with its plume.** It drew no flame at all on stock.
  (GHOST-LES-NO-PLUME)
- **A dropped stage's ReStock engine bell stays warm on its ghost.** It starts as hot as its burn
  left it and cools, instead of starting cold. (GHOST-NOZZLE-GLOW-SPLIT-RAMP)
- **A heated nose cone's ghost glows in the part's own colours.** Parts with a heat glow no longer
  all turn the same orange. (PARTPARITY-FX-FIRST-READINGS-2026-11-23)
- **Deployed scanners work on their ghosts.** The M4435 scanner's ghost spins once deployed, and
  ReStock's surface scanner shows its screen on. (GHOST-SCANNER-STATE-NO-INFO)
- **ReStock's Communotron 88-88 ghost opens into the right shape.** Its dish and feed rise above
  the body as on the real antenna. (GHOST-RESTOCK-COMMDISH-DEPLOY-POSE)
- **Jet engine thrust reversers show on ghosts.** A Wheesley or Goliath reverser you deploy is
  recorded and its ghost shows it deployed. (THRUST-REVERSER-NOT-RECORDED)
- **Airbrakes already out stay out on the replay.** A replay that starts with airbrakes deployed
  shows them out from the first frame. (GHOST-AIRBRAKE-START-NOT-DEPLOYED)
- **Ghost parachutes open the way the real ones do.** An open canopy points into the airflow
  above the part, instead of turned or hanging upside down. (GHOST-CHUTE-CANOPY-AIM)
- **RealChute stages are seen under their chutes.** With RealChute, a stage left under open chutes
  comes down under them instead of crashing. (ABANDONED-STAGE-REALCHUTE-LOADED)
- **Predicted paths show on the map and at the Space Center.** A ghost past its last point moves
  along its predicted path with a line, instead of freezing. (ABANDONED-STAGE-R1)
- **Predicted paths follow the real coast more closely.** Paths no longer start sideways or land off
  target, and a left EVA kerbal keeps its path. (ABANDONED-STAGE-B2)
- **Quickload keeps the predicted paths of stages you left.** After an F9 or a load in flight,
  stages keep their predicted endings. (ABANDONED-STAGE-L8)
- **Commit Flight no longer leaves stages hanging.** A stage still falling when you commit, switch
  far away or merge gets its predicted fall. (ABANDONED-STAGE-B4)
- **Ghosts no longer knock nearby craft.** Building some ghosts, such as the Clydesdale's, could
  shove or break a real vessel close by. (GHOST-HEAT-CLONE-PUSHES-NEARBY-VESSEL)
- **Reverting a flight no longer leaves its rewind save behind.** It is deleted with the revert
  unless a quicksave still needs it. (REVERT-LEAVES-REWIND-POINT-FILE)
- **Hinges and rotation servos are recorded moving again.** They used to record only while their
  part menu was open. (RECORDER-SERVO-ANGLE-PAW-ONLY)
- **Rotors keep spinning on the replay.** A rotor's spin is recorded however you run it and replays
  until the real rotor stops. (RECORDER-ROTOR-RPM-PAW-ONLY)
- **Slow servo moves no longer bloat the recording.** Each move is recorded as one start, a few
  positions and one stop. (RECORDER-ROBOTIC-MOTION-DEBOUNCE)
- **The Alligator hinges and the G-32W Hinge replay at the right angle.** They were bent 90 degrees
  away from the real hinge. (GHOST-HINGE-POSE-MODEL-INITIAL-ANGLE)
- **Mirrored hinges and rotation servos start their replay at the right angle.** A mirrored or
  Inverted servo no longer starts turned the opposite way. (GHOST-HINGE-POSE-MODEL-INITIAL-ANGLE)
- **A stowed ladder no longer shows extended on its ghost.** A ladder's replay starts folded or
  extended, as recorded. (GHOST-LADDER-SPAWNS-DEPLOYED)
- **The ReStock Mk2 lander can keeps both hatches on its ghost.** Both hatches sit and move where
  the real part has them. (GHOST-POSE-DUPLICATE-PATHS)
- **Spot light heads face the right way on their ghosts.** With ReStock, adjustable lights show
  their head at the real angle. (GHOST-LIGHT-MOVEMENT-TRANSFORM)
- **ReStock struts and fuel lines reach their target on their ghosts.** They stretch to the part
  they connect to, as on the real part. (GHOST-RESTOCK-LINKED-MESH)
- **Engine gimbal and service bay door pistons sit right on their ghosts.** They are no longer
  twisted and follow the gimbal and doors. (GHOST-LOOKAT-CONSTRAINT)
- **Ion engine rings and scanner screens are dark on ghosts when off.** A running ion engine still
  lights up. (GHOST-ANIMATION-REST-STATE)
- **ReStock engines no longer glow on their ghosts at rest.** A stopped engine's ghost starts dark
  like the real one. (GHOST-COLORCHANGER-GAPS)
- **A strut or fuel line attached to nothing shows no line on its ghost.** It shows only the base,
  as the real part does. (GHOST-LINKED-MESH-NO-TARGET)
- **ReStock Skiff engines with the orange shroud lose it like the real engine.** The ghost shows and
  drops the shroud the variant shows. (GHOST-JETTISON-STALE-ACTIVE-NAME)
- **A switched-off light's lens no longer glows on its ghost.** A light's lens and flare follow the
  light: dark when off, lit when on. (GHOST-LIGHT-LENS-GLOWS-OFF)
- **The MEM lander's adapter only shows when something is attached below it.** Its ghost follows the
  real part's rule. (GHOST-STRUCTURAL-NODE-FAIRINGS-ONLY)
- **Inflatable parts start deflated on their ghosts.** Heat shields and ReStock airlocks start
  packed and inflate when the real part did. (GHOST-INFLATABLE-SPAWNS-INFLATED)
- **Hinge ghosts no longer show the piston arm.** The ghost shows the hinge as the real part does.
  (GHOST-HINGE-PISTON-ARM)
- **A flag part's ghost shows one flag, not all of them.** It shows only the flag the real part
  shows. (GHOST-FLAG-ALL-MESHES)
- **A part's flag keeps its look on the ghost when a paint variant is chosen.** The flag stays a
  flag, as on the real part. (GHOST-VARIANT-RESKINS-FLAG)
- **Painted tank and nose cone variants look right on their ghosts.** Ghosts match the real part,
  and the real part's texture is no longer spoiled. (GHOST-VARIANT-BUMPMAP-CONVERTED)
- **Heat shield ghosts are no longer black.** A shield starts the colour the real one shows and
  still darkens during reentry. (GHOST-HEATSHIELD-BLACK)
- **A ghost engine with nothing below it no longer shows a shroud.** An engine with a tank or
  decoupler under it keeps its shroud. (GHOST-SHROUD-EMPTY-BOTTOM-NODE)
- **Ghosts of ReStock parts look like the real parts again.** LV-T45 boosters lose the extra skirt
  and shroud, and the Mk16-XL chute opens fully. (RESTOCK-GHOST-SKIRT-AND-CHUTE)
- **A flight's rows settle when it is merged, not over the next loads.** Rows no longer change again
  after loading the save. (OPTIMIZER-PASS-NOT-A-FIXED-POINT)
- **Every row of a new flight is named by its part of the mission.** No row keeps a raw phase name
  or a stale "reentry" name. (ROW-ROLE-STALE-OR-MISSING)
- **A flight with a missing middle row still plays and follows as one flight.** Watching and parent
  links no longer stop at the gap. (CHAIN-NEXT-PIECE-EXACT-INDEX)
- **A loop set on one row still loops just that part when you fly it again.** It no longer spreads
  over the whole flight. (FOLDED-PIECE-ROW-SETTINGS-SPREAD)
- **A flight you fly again keeps everything it earned after Parsek splits it.** Its science and
  milestones reach the career at once, and its vessel appears. (UNION-COMMIT-STALE-INCOMING-TREE)
- **A rescue or tourism contract still works after you go back in time.** The stranded kerbal or
  part comes back when the clock reaches the accept again, and passengers become tourists again.
- **A stranded rescue vessel still appears after a rewind or a discarded Re-Fly.** It appears at
  your next Space Center visit, so the contract can still be finished.
- **Construction, repair and part test contracts still work after you go back in time.** The craft
  to build on or repair comes back at the accept, and the test part is usable again.
- **One missing recording file no longer stops a mission from saving.** Later changes to that
  mission used to be silently dropped. (SAVE-FREEZE-ON-MISSING-SIDECAR)
- **Parts on robotic hinges, rotors and pistons move on the replay.** Everything on the moving side
  of a servo now moves with it. (GHOST-SERVO-CHILDREN-STATIC)
- **In flight, committed events now happen at their time.** Pad crashes, purchases and contract
  outcomes take effect when the flight clock reaches them.
- **The last row of a split flight keeps its ending details.** Its situation text, docking partner
  and dock windows no longer stay on the first row. (SPLIT-LEAVES-END-FIELDS-ON-HEAD)
- **Looping debris follows its own rocket.** It no longer follows the loop of another stage or an
  unrelated recording. (LOOP-SYNC-PARENT-LINK-WRONG)
- **A launch's first row is labelled by its ascent, not "surface".** The pad time stays with the
  ascent row. (LAUNCH-HEAD-LABELLED-SURFACE)
- **A flight you hid, disabled or looped keeps that setting when Parsek splits it.** A flight with a
  loop range is never split. (SPLIT-DROPS-PLAYER-ROW-SETTINGS)
- **A vessel that ends in orbit next to another no longer appears inside it.** It appears a few
  metres away on its own orbit, or is held back. (SPAWN-ORBITAL-WALKBACK-NOT-WHERE-IT-SPAWNS)
- **A lander resting on an asteroid or comet no longer appears inside the rock.** It appears just
  clear of the surface and moves with it. (SPAWN-RESTING-ON-ROCK)
- **Changes you make during a Re-Fly are kept when it merges.** Seal, stash, hide, loop, group and
  ghost settings on the mission's other flights survive. (MERGE-REVERTS-PLAYER-SETTINGS)
- **Flying a finished vessel again keeps the new flight.** A reload during the flight no longer
  makes the merge drop it as a duplicate. (LIVE-FLOWN-TREE-RECUT-DROPS-NEW-LEG)
- **A probe that survives a crash keeps its ending.** A probe piece that flew on is no longer saved
  as destroyed. (SURVIVOR-DESTROYED-AT-SCENE-EXIT)
- **A merge that adds nothing no longer says "Merged".** Clicking Merge says there is nothing new to
  merge; an automatic merge says nothing. (MERGE-DUPLICATE-SKIP-TOASTS-MERGED)
- **An interrupted Re-Fly merge no longer also says "Merged".** Only the "Merge interrupted" message
  is shown. (REFLY-INTERRUPTED-MERGE-TOASTS-MERGED)
- **A Re-Fly merge that keeps failing no longer blocks the save.** Parsek retries once, then falls
  back, and you can discard the new attempt. (REFLY-MERGE-FINISHER-NEVER-CONVERGES)
- **Timeline cuts never fall inside a time jump or a cheat teleport.** No replay slides across one.
  (CUT-INSIDE-TIME-JUMP-OR-TELEPORT)
- **Vessels recorded close to a re-flown ship keep replaying.** A ghost recorded relative to the old
  flight follows its cut-off part instead of vanishing. (REFLY-CUT-ORPHANS-RELATIVE-ANCHORS)
- **A Re-Fly merge splits the new flight into its timeline rows at once.** It no longer stays one
  long row until the next load. (REFLY-MERGE-OPTIMIZER-PASS-AFTER-MERGE)
- **A Re-Fly that ends still in flight stays open to fly again.** A flight ending on a sub-orbital
  arc is no longer sealed. (REFLY-FALLBACK-SEALS-SUBORBITAL)
- **A crash in the middle of a Re-Fly merge no longer brings the old flight back.** The old flight
  no longer plays beside the new one. (REFLY-HEAD-TIP-REGLUED-BEFORE-MERGE-ROWS)
- **Tidying the timeline no longer deletes a recording it could not join.** Both pieces are left
  alone. (OPTIMIZER-MERGE-INTO-DESTROYED-DELETES-RECORDING)
- **Switching to a falling booster no longer records it forever.** It stays a dropped stage and its
  recording ends 60 seconds after separation. (DEBRIS-LIFETIME-LOST-ON-PROMOTION)
- **A crewed or probe-controlled vessel you are not flying records every breakup.** Its later
  separations are no longer ignored. (BG-BREAKUP-GENERATION-CAP)
- **Time warp no longer cuts off a falling booster's replay.** A dropped stage keeps recording
  through warp for its usual 60 seconds. (DEBRIS-ENDS-WHEN-PARENT-GOES-ON-RAILS)
- **Leaving the scene during a burn no longer leaves the replay's engines lit.** The plume shuts off
  at the moment you left. (FORCESTOP-LEAVES-ENGINES-LIT)
- **A kerbal or probe ending beside a vessel no longer ends inside the planet.** Its end position is
  now read correctly. (ENDPOINT-READS-RELATIVE-OFFSET-AS-LATLON)
- **Destroyed flights all end the same way.** A craft destroyed far from you no longer keeps its
  orbit or landing spot. (TERMINAL-DESTROYED-PAYLOAD-DIVERGES)
- **A wreck is a wreck however close you were.** A crash remnant with no command part is recorded as
  destroyed, not landed. (BREAKUP-REMNANT-ENDING-DEPENDS-ON-DISTANCE)
- **A crash stays a crash when the game hands you a surviving piece.** The crashed craft no longer
  comes back intact at its replay's end. (CRASH-HANDOFF-LOSES-DESTROYED)
- **A save from a newer Parsek keeps its flights' endings.** An ending this version does not know is
  kept as it was, and the trajectory stays whole. (NEWER-ENDING-ERASED-BY-OLDER-BUILD)
- **A docked or boarded flight keeps its ending.** Recovering the ship it joined no longer rewrites
  it as recovered or pays twice. (DOCKED-ENDING-OVERWRITTEN-BY-RECOVERY)
- **Dropped boosters that were still burning stop their flame when their replay ends.** The flame no
  longer stays lit. (DEBRIS-END-LEAVES-ENGINES-LIT)
- **A recording now ends where the vessel was when it stopped.** The final position is sampled at
  the stop, so replays no longer end short. (STOP-TAKES-NO-FINAL-SAMPLE)
- **A separated vessel is never lost when two separations come close together.** Every separated
  vessel gets its own recording. (SPLIT-WINDOW-DROPPED-ON-RECORDER-START)
- **Undocking a vessel you just switched to records both halves.** The piece that came off now gets
  its own replay. (POST-SWITCH-WATCH-SPLIT-NOT-RECORDED)
- **A crewed ship undocking from an uncrewed depot is recorded under the right vessel.** Each gets
  its own recording. (UNDOCK-FOCUS-MOVE-RECORDS-UNDER-WRONG-VESSEL)
- **The `[` and `]` keys switch missions like Switch-To does.** The flight you leave is merged
  first, and the vessel you switch to continues its own mission. (CYCLE-SWITCH-PRESWITCH-BYPASS)
- **Switching to a vessel and only watching it no longer starts a recording for it.** Tumbling or
  drifting is not a change. (POST-SWITCH-PASSIVE-MOTION-TRIGGERS)
- **Watching a ship that docks and later undocks keeps the camera on that ship.** It no longer stays
  with the station after the undock. (WATCH-DOCK-UNDOCK-FOLLOWS-THE-STATION)
- **Planet packs with another home world get Space Center ghosts and routes.** Flights and routes
  launched from a home world other than Kerbin count as home. (PLANET-PACK-HOME-WORLD-LITERAL)
- **Sealing a flight that was split in two now lets you make a supply route from it.** Sealed trips
  count as finished. (SEAL-LEAVES-SPLIT-CHAIN-HEAD-PROVISIONAL)
- **A ship keeps its own mission after you load a save.** Flying a ship from a finished mission
  again no longer starts a new mission. (COLD-LOAD-UNSTAMPED-LEAF-RESTORE-SILENT-NO-MATCH)
- **A vessel whose landing spot is taken is placed back along its own path.** It is no longer put
  down far away in a random direction. (TIP-SPAWN-PLACEMENT)
- **A vessel that ends under water appears at its depth.** It no longer jumps to the surface and is
  never put inside the sea floor. (TIP-SPAWN-PLACEMENT)
- **A vessel or kerbal that ends at sea is created in the water.** It is no longer written as landed
  on the water. (TIP-SPAWN-PLACEMENT)
- **A vessel whose whole crew died is never created as an empty capsule.** This now holds for every
  chain end and fallback path. (TIP-SPAWN-PLACEMENT)
- **A vessel you terminate or delete stays gone.** It no longer comes back in the next flight or
  after a load, and its crew are freed. (SPAWNED-VESSEL-TERMINATED-RESPAWNS)
- **An end vessel whose spawn fails with no ghost on screen is tried again.** It is retried for a
  short while and spawns once. (SPAWN-FAILED-NO-GHOST-NEVER-RETRIED)
- **An end vessel Parsek gave up on starts clean after a scene change.** After a quickload or a
  Re-Fly start, it starts fresh. (SPAWN-ABANDON-SURVIVES-LOAD)
- **Loading a save into flight no longer skips a vessel that is still due.** The vessel appears and
  its crew stay reserved. (COLD-LOAD-DROPS-OWED-SPAWN)
- **A Re-Fly no longer spawns end vessels of unrelated flights.** Only the flight being flown again
  is treated as replayed. (REFLY-LIFTS-HISTORICAL-GATE-FOR-ALL)
- **Two vessels that end on one spot are no longer created inside each other.** The later one is set
  down 15 m clear. (SPAWN-TS-STACK-NO-DE-OVERLAP)
- **A Re-Fly you kept open no longer closes by itself after a load.** Records from a ship picked up
  again belong to the new flight only. (RESTORE-ATTEMPT-CUTOFF-AHEAD-OF-CLOCK)
- **A vessel that ends away from Kerbin appears when you wait at the Space Center.** Warping past
  its end there now spawns it. (KSC-END-SPAWN-SKIPS-OFF-KERBIN)
- **A kerbal's walk back to a hatch replays correctly after a save.** The last stretch replays on
  the kerbal's real path. (EVA-SWITCH-STOP-DROPS-OPEN-SECTION)
- **Flying a supply route's ship again no longer breaks the route.** The route no longer pauses as
  "source changed" and keeps running. (ROUTE-SOURCE-EPOCH-ON-METADATA-REWRITE)
- **Supply routes no longer make cargo out of nothing.** A route waits for unreserved cargo at the
  depot and delivers only what it picked up. (ROUTE-DOCKED-ORIGIN-IGNORES-ESCROW)
- **Recordings of planes and rovers no longer fill up with landing-gear wobble.** Suspension is no
  longer recorded. (RECORDER-GEAR-SUSPENSION-AS-ROBOTICS)
- **Rock-mining trips carry no more ore than the drills produce.** A route credits at most what the
  drill could mine in the recorded time. (ROCK-DRILL-HARVEST-UNCAPPED)
- **Ore drilled from a held rock now counts for a supply route.** Such a route is no longer refused
  as delivering more than harvested. (ROUTE-HELD-ROCK-HARVEST-UNCOUNTED)
- **A grabbed rock's ghost has the rock's own shape and size.** It is no longer a small default
  lump; comets get their rock but no tail. (ROCK-GHOST-PREFAB-MESH)
- **A ship holding a rock checks for room at the rock's real size.** It can no longer appear inside
  a nearby vessel. (ROCK-SPAWN-BOUNDS-TOO-SMALL)
- **A looped mission that starts in orbit keeps its own launch moon.** Its loops are spaced
  around it, time warp or not. (MISSION-LOOP-LAUNCH-BODY-PREFERS-LATER-APPROACH)
- **A flight resumed after a load saves its real end time.** The save records the real end instead
  of the moment it resumed. (REFLY-ATTEMPT-STALE-END-UT)
- **A replaced flight that survived is no longer at risk of being marked destroyed.** Not seen in
  play. (REPLACE-COPIES-DESTROYED-FLAG-ONTO-LIVE-REPLACEMENT)
- **An empty recording no longer makes a later flight look like it started at time zero.** Not seen
  in play. (TREE-START-UT-EMPTY-RECORDING-READS-ZERO)
- **Discarding a switched-to vessel's flight segment leaves the rest of the flight tidy.** Not seen
  in play. (SWITCH-SEGMENT-DISCARD-TOPOLOGY-RESIDUE)
- **Docking to a ship Parsek placed and you flew again no longer doubles it after a rewind.** Its
  replay waits for the docked stack. (DOCK-CHAIN-ABSORBED-PARTNER-PID-ONLY)
- **A Fly from the Tracking Station records after an unfinished flight is committed.** It no longer
  starts without a recording. (AUTOMERGE-ON-BY-DEFAULT)
- **Ended contracts no longer go missing from the Mission Control Archive.** They are listed once
  their outcome is reached. (CONTRACT-CROSSED-OUTCOME-MISSING-FROM-STOCK-ARCHIVE)

## 1.0.2

### Changed

- **Large internal rebuild, same game.** Most of Parsek's code was reorganised into smaller,
  separately tested parts: recording, ghost playback, saving and loading, Rewind and Re-Fly,
  vessel spawning and the career ledger. Nothing should look or play differently; the work makes
  future fixes safer. Your 1.0 saves load as before.
- **Looped ghosts cost a little less every frame.** Ghosts that replay as part of a looped
  mission no longer create throwaway objects each frame, which trims garbage collection pauses
  when many loops play at once.
- **A looped trip from one moon to another waits until both moons line up.** Looping a Laythe ->
  Vall or Mun -> Minmus flight (or a moon -> planet return) now repeats only when both moons are
  back where they were, so the ghost no longer jumps as it leaves one moon or reaches the other.
  The trip replays exactly as recorded; only the wait between loops changes.
  (MOON-TO-MOON-LOOP-NOT-RETIMED)
- **Supply routes no longer draw a separate overview line on the map.** A route's ship now shows
  the same way a looped mission's ghost does: its path is drawn with the ship's icon and ahead of
  it, never as loose segments away from the ship. The "Show supply route paths on map" setting
  is gone. (ROUTE-LINE-DETACHED-SEGMENTS)
- **Dev: a page that draws the map's trajectory lines from the numbers.** Map geometry dumps
  from an automated run become one page of to-scale views beside the screenshot, with the
  gaps between line pieces and the line altitudes measured (`harness/tools/map_mirror.py`).
- **Dev: the mod's source files sit in one folder per module.** Every source file now lives in
  `Source/Parsek/<Module>/`, the folder named after the part of the code it belongs to, so the
  folder tells you the module. The game plays the same; a few of Parsek's start-up log lines now
  print in a different order. (ARCH-MODULE-FOLDERS)
- **Dev: fewer parts of the code call back into the career ledger's entry point.** A recording
  lookup moved to the recording store and the timeline-changed signal to a small type of its
  own, the discard paths are handed the ledger step they run, and two groups of reconcile
  checks moved next to the code that uses them. Nothing in the game changes.
- **Dev: 117 methods the game never ran are deleted, with the tests that only tested them.**
  Nothing calls them in play, so the game is unchanged. (DEAD-CODE-TEST-ONLY-METHODS-PARKED)
- **Dev: the ghost positioner's one 5,500-line source file is cut into twelve files.** The same
  class, the same code, grouped by what it places (points, orbits, checkpoints, relative
  sections, loops, traces and more); the built mod is identical. (ARCH-GHOST-POSITIONING-FILE)

### Fixed

- **A world record set while flying an earlier recorded ship again is kept when you discard.**
  Breaking a distance, altitude, speed or depth record on a resumed recorded ship could be filed
  with that ship's old flight, so discarding the new flight lost it and the game awarded the
  record again as extra career log rows. It now stays with the new flight.
  (RESTORE-ATTEMPT-RECORD-FOLDS-INTO-HISTORY)
- **A flight that ends parked on the launch pad or runway is always recognized.** Some recorded
  positions store the longitude wound past the date line (-434.5 instead of -74.5); such a flight
  spawned a vessel on the pad instead of ending there. It now ends there like any other.
  (LAUNCH-SITE-WOUND-LONGITUDE)
- **Making History launch sites use the game's own positions.** If Parsek read the launch sites
  before the game had built them, it kept approximate positions for those sites until KSP was
  restarted. It now reads them again until every site is there. (LAUNCH-SITE-PARTIAL-READ-CACHED)
- **Switching back to a ship your kerbal just stepped out of keeps your recording going.** When
  the ship was also the end of an earlier recorded flight, the map's Switch To quietly merged the
  recording you were making and loaded that earlier flight instead. The switch now just continues
  the current recording. (PRESWITCH-CASE-C-LIVE-TREE-MEMBER)
- **Switching to a far-away vessel no longer starts a recording by itself.** After a map Switch To
  (or an alarm's Jump) to a vessel outside the loaded area, the game reloads the flight, and on a
  fast load Parsek could start recording the new vessel at once, depending on load speed. It now
  never does. (FAR-SWITCH-INTENT-TTL-RACE)
- **Supply routes no longer break after a save is loaded.** Parsek's clean-up of saved recordings
  could merge, split or trim the recordings a route was built from, and the route then stopped
  with "source changed", often right after you created it. Those recordings are now left as they
  are. (ROUTE-SOURCE-OPTIMIZER-REWRITE)
- **Ghosts stay on their path during a Re-Fly.** Near where a recorded flight went on or off rails,
  crossed into or out of a moon's influence, or left a close approach to a ship coasting on rails,
  a ghost replayed during a Re-Fly could be drawn tens to thousands of km from where it flew, more
  the later you re-flew. It now stays within a few metres. (REFLY-ANCHOR-EPSILON-1300KM)
- **A Warp to time whose rewind did not start no longer jumps the clock later.** The next return
  to the Space Center, or another save loaded in the same session, used to jump forward to the
  date you had picked. Loading a save or quitting to the main menu now also cancels a Warp to
  time still waiting to finish. (WARP-REQUEST-SURVIVES-A-FAILED-REWIND)
- **Loading another save forgets a revert that never finished.** If a Revert to Launch or to the
  editor was cut short before the game reloaded, the next save you loaded could treat its first
  scene change as that revert and remove vessels Parsek had placed. Loading another save, or any
  save from the main menu, now drops the unfinished revert. (COLD-RESET-LEFTOVERS)
- **A looped ship that landed on another planet no longer shows in orbit there afterwards.**
  After a looped trip to another planet ends in a landing, the ship's ghost, map icon and orbit
  line stay gone until the next loop. They used to come back in the parking orbit about a month
  later when a time jump had skipped the landing. (REAIM-PARKING-ICON-AFTER-LANDING)
- **A looped trip to another planet no longer draws stray path pieces away from the ship.**
  Short course-correction stretches of the original trip were drawn on the old, unshifted path,
  far from the ship's icon. The looped trip now shows only its own transfer path.
  (LOOP-SUN-LEG-DRAWN-OFF-PATH)
- **Resuming an old flight no longer adds a stray piece to its launch recording.** Flying a
  spawned vessel on from a finished mission, or loading a save with it in flight, now records onto
  the latest part of its flight, not back onto the launch or into a new recording.
  (COMMITTED-RESTORE-APPENDS-TO-ROOT)

## 1.0.1

### Changed

- **Ghosts show broken wheels.** A wheel that breaks during a flight now shows its broken mesh on
  the replay from that moment, and swaps back when an engineer repairs it. A vessel that started
  its flight with a broken wheel replays with it broken. (WHEEL-DAMAGE-NOT-RECORDED)
- **A recording's hover says what the flight used and carried.** Hovering a recording's Status
  in the Recordings window now also lists the fuel and other resources it used or gained, the
  cargo parts it unloaded or loaded, and crew changes. (GUI-I)
- **A Re-Fly merge says what it undid.** When merging a Re-Fly takes the old flight's losses off
  your career, a short message names them: a kerbal's death, contract failures, reputation
  penalties. (GUI-EXPOSURE-4)
- **Ghost fairings look like the real ones.** In flight a ghost's fairing is now built by KSP's own
  fairing builder from the shape you drew, with the same panels, nose, paint and colour variant
  (the base ring too), and an interstage fairing shows KSP's lattice truss, which stays on after
  the upper stage leaves, as it does on the real craft. (T25)
- **Ghost engine plates and engine shrouds look like the real ones.** A ghost engine plate shows
  only the engine mount pattern you picked, and a plate or engine shows only the shroud length
  of its chosen variant, instead of every option stacked on top of each other. (T25)

### Fixed

- **A looped trip that goes on to a moon of another planet meets the moon.** A looped mission
  that flies to Duna and on to Ike (or to Laythe, Gilly or any one moon) now waits at the edge of
  the planet's area until the moon is back where it was in your flight, so the ghost reaches the
  moon instead of jumping to it. (LOOP-LONE-MOON-ARRIVAL-NOT-ALIGNED)
- **The Kerbals window says when a stand-in flew a kerbal's last flight.** A flight a stand-in
  flew is listed under the kerbal it stood in for; the Roster's Last flight cell now adds
  "(flown by <stand-in>)" as the Flights tab already did, instead of reading as the kerbal's own
  flight. (KERBALS-WINDOW-RESIDUE-2026-09-15)
- **A coast that starts right after a burn no longer counts as part of the burn.** Time warp
  taken just after cutting the engines left the recorder thinking the engines still ran, so an
  idle coast at the end of a flight was kept and a loop kept it too. New recordings mark it as a
  coast. (RECORDER-UNPACK-STUB-KEEPS-COAST-PROPULSIVE)
- **A crashed flight's ghost looks the same on the map whether it was stored whole or in pieces.**
  The climb part of a crash flight no longer shows as a KSP vessel on an orbit it never flew; in
  the Tracking Station a crash flight's ghost now keeps Parsek's marker along its coast instead of
  showing no icon at all. (PREDICTED-TAIL-CHAIN-HEAD-HOLDS-MAP-PRESENCE)
- **Recovering a re-flown vessel no longer rewrites the flight it replaced.** After a Re-Fly, a
  recovery only ends the new flight; the replaced one keeps its own end and is never paid a second
  time. (RECOVERY-STAMPS-EARLIER-SEGMENTS-OF-THE-SAME-VESSEL)
- **A vessel no longer relays signal twice in the Tracking Station.** When a real vessel is still
  in the world, only it relays, not also the ghost of a future flight that carries it.
  (GHOSTCOMMNET-CHAIN-GHOST-NODE-GAP)
- **The Missions tab's column headings sit exactly over their columns.** The headings right of
  the name column were drawn 1 px to the right of the values under them.
- **After a rewind, a supply route no longer delivers into its own transport.** When the
  rewound flight's vessels came back, the route could pick the respawned transport, parked next
  to the destination, and deliver the cargo there instead. (ROUTE-TRANSPORT-RESPAWN-NOT-EXCLUDED)
- **A supply route made right after a flight is merged no longer pauses itself.** The next save
  marked it "source changed", a state it never leaves, so the route had to be deleted and made
  again. (ROUTE-SOURCE-EPOCH-PENDING-AT-CREATE)
- **A supply route can now start at a depot the transport docked to.** A flight that docked to
  a depot, loaded cargo, undocked and delivered it was refused when the route was created, because
  the depot's recording started one physics frame after the undock.
  (ROUTE-MIDTREE-ORIGIN-EDGE-ONE-FRAME-LATE)
- **A contract you accept twice on the timeline keeps its offer after a rewind.** If two of
  your flights accept the same goal (say a flag on the Mun that failed, then a second try), a
  rewind to before the first no longer removes that first offer early from Mission Control.
  (CONTRACT-TWIN-GUID-SEEDED-TYPES)
- **A mining flight can now be turned into a supply route.** A rover that mined Ore and docked
  to deliver it was refused as "cargo of unknown origin", because the drills' first moment of
  production was not counted. The route now accepts it and still delivers only the Ore it saw
  being mined. (HARVEST-WINDOW-EDGE-FRAME)

---

## 1.0.0

### Changed

- **Parsek is now on CKAN.** You can install and update it with the CKAN mod manager, which also
  installs its dependencies. Saves from 0.10.7 load unchanged. (T3)
- **Small packaging updates for CKAN.** Module Manager is no longer listed as a requirement (Parsek
  never used it), and the release zip now includes the license file.
- **Parsek never changes a save it could not back up.** If the first-time backup of an existing
  save fails, Parsek stays switched off for that save and tries again the next time you load it
  from the main menu. Before, the backup was never retried. (PRE-PARSEK-BACKUP-HOLD)

---

## 0.10.7

### Highlights

- **Saves have a stable format, and Parsek windows follow KSP's UI Scale.** From this version on,
  later versions of Parsek keep loading your saves. Every Parsek window grows and shrinks with the
  UI Scale slider. Real Spawn Control's Warp keeps you beside the ghost in orbit.
- **A rewind can no longer cost you career value or double your rewards.** Rewards, purchases and
  contracts count once across rewinds, a lower reward earned earlier is topped up, a fired kerbal
  stays fired, and career settings changed later no longer rewrite your past. Replayed flags plant
  once, and leaving a flight for the main menu no longer asks.

### Changed

- **Saves now have a stable format.** From this version on, later versions of Parsek keep loading
  your saves, and an older Parsek keeps what it cannot read instead of deleting it. Saves from
  earlier test versions still load, best effort; the old repair code that only fixed problems in
  those test saves is gone. (SAVE-FORMAT-1-0-FREEZE)
- **Parsek windows follow KSP's UI Scale.** Every Parsek window, popup and tooltip now grows or
  shrinks with the UI Scale slider in KSP's settings, like the stock interface, and a window left
  near the screen edge is pulled back on screen when the scale changes. Map markers and ghost name
  labels keep their size. (KSP-SETTINGS-AUDIT-2026-09-26 S10)
- **The user guide says what a rewind cannot undo in other mods.** A new section, Other Mods and
  Rewinds, explains that a mod's own saved data goes back to the rewind point while your committed
  flights stay, that a load another mod starts may keep Parsek's timeline, and that contract packs
  counting vessels can count a replaying ghost. Stock KSP alone is not affected.
- **A Leaves Warp in orbit keeps you beside the ghost.** Pressing Warp on a Real Spawn Control row
  that leaves its orbit now moves your vessel, and the vessels flying with you, to the same spot
  beside the ghost at the new time, so you watch it burn away instead of finding it gone. When
  that move is not safe the Warp is greyed and its hover says why. (REALSPAWN-TIME-JUMP-MOVE-PLAYER)
- **A Ready Warp in orbit keeps you beside the ghost too.** Pressing Warp on a row that is due to
  spawn now moves your vessel, and the vessels flying with you, to where you stood beside the
  ghost, and the vessel spawns on its own recorded spot. If that spot is where you are, your group
  moves back along the orbit to make room; an unsafe move greys the Warp.
  (REALSPAWN-TIME-JUMP-MOVE-PLAYER)
- **The VAB and SPH explain the funds number too.** Hovering the funds number in the editor now
  shows the same Total / Reserved breakdown as at the Space Center and in flight, so money held
  back for committed flights is no longer a mystery where you spend it. (RESERVATION-OVERLAY-GAPS)
- **Quitting to the main menu no longer asks.** Leaving a flight for the main menu now commits the
  mission to the timeline on its own, the same as leaving for the Space Center, instead of opening
  the Merge dialog. Ending a Re-Fly still asks. (EXIT-TO-MAIN-MENU-ASKS)
- **Quit without saving drops the flight.** When KSP can't save and you pick Quit without saving
  (to the Space Center, the Tracking Station or the main menu), the recording now goes back to the
  last save along with the world, so the flight since that save is gone from the timeline too. It
  is a quick way to throw a flight away on purpose, and the files that flight wrote are deleted
  when the save reloads. (EXIT-TO-MAIN-MENU-ASKS)

### Fixed

- **A flag picked up just before boarding stays picked up after a rewind.** When a kerbal took a
  flag down in the last moment before climbing back in, the replay of that flight could miss the
  pick-up, so the flag stood again after a rewind. A replay now applies every flag plant and
  pick-up its flight recorded when it finishes. (FLAG-EVENT-PAST-RECORDING-END)
- **A Real Spawn vessel picks up its recording again when you fly it.** A vessel that Real Spawn
  placed at the end of its flight was taken for one sitting behind its own recording, so flying it
  started a separate flight instead of continuing the recorded one, and a rename of it reached the
  wrong flight. (SPAWN-RESUME-REFUSED-FRAMELESS-SECTION-END)
- **A vessel flying beside yours through an SOI edge is recorded per body too.** When a second
  vessel in physics range crosses a sphere-of-influence boundary with you, its recording now
  starts a new section on the new body, so its replay no longer blends the two bodies and the
  recording can split there. (RECORDER-PHYSICS-SOI-NO-SECTION-SPLIT)
- **A burn through a moon's boundary is recorded as two legs.** Crossing into or out of a moon's
  sphere of influence at normal speed (a burn, or a coast without warp) now splits the recording
  at the crossing like a warped crossing does, so each body gets its own leg and the ghost does
  not blend positions across the two bodies. (RECORDER-PHYSICS-SOI-NO-SECTION-SPLIT)
- **A ghost no longer dives into the planet in a recording gap next to a close-formation leg.**
  Playback that fills a gap from the raw sample list now reads a formation-flying stretch through
  its own planet-relative copy, or hides the ghost for that moment. (FLAT-POINTS-READ-RELATIVE-OFFSETS)
- **A stand-in's crash no longer kills the kerbal he stood in for.** After a rewind, a stand-in who
  dies in a reserved kerbal's seat is now the one marked lost, so the reserved kerbal keeps his
  committed flights, and a Re-Fly whose stand-in crashes can be merged instead of being refused.
  (STAND-IN-DEATH-FILED-UNDER-THE-SLOT-OWNER)
- **A loose part another flight left is no longer duplicated by a rewind.** Picking it up in EVA
  construction is now recorded, so after a rewind to before the pick-up the old part shows until
  that moment and then goes, instead of standing beside the copy the kerbal took.
  (CONSTRUCTION-PICKUP-OF-FOREIGN-LOOSE-PART-UNCLAIMED)
- **Looping map icons no longer flicker at very high warp.** Above 50x, when one frame skips past
  a whole launch interval of a loop that overlaps itself, the map and Tracking Station keep one
  icon per looped recording and move it to the newest launch. Below that nothing changes.
  (OVERLAP-MAP-GHOSTS-CHURN-AT-HIGH-WARP)
- **A rescue no longer blocks a later flight's stand-in.** A flight recorded after a rescue with
  the rescued kerbal aboard now gets its stand-in as usual, and rescues whose vessel is gone are
  dropped from the save. (RESCUE-PLACED-MARKER-NEVER-RETIRES)
- **A replayed flag is planted once, and a flag you remove stays removed.** Loops no longer plant
  a recorded flag again after you pick it up, recover it or terminate it. A kerbal's flag pick-up
  is now recorded, so after a rewind the replay takes the flag down at that moment and a flag you
  moved ends up in one place. (LOOP-REPLAY-REPLANTS-REMOVED-FLAG)
- **A rewind never lowers a once-only reward.** If a science result, world-first or record step
  was paid at a higher reward setting on the committed timeline and you earn it again earlier at
  a lower one, the committed flight now still pays the difference, so your total stays at the
  higher amount. Such a flight counts as a gain and is no longer offered for Re-Fly. (REPLAY-AUDIT-T2-TOP-UP)
- **Changing career settings no longer rewrites your past.** "Allow negative funds / science"
  is now fixed when the career starts and greyed out afterwards. Rewinds and Re-Fly keep your
  current difficulty settings instead of the ones saved back then. A kerbal whose death was
  recorded with respawn on still comes back if you turn respawn off later. (REPLAY-AUDIT-T2-TOP-UP)
- **A failed save step can no longer write ghost vessels into the save.** Ghost map vessels are
  now removed from every save even when an earlier part of Parsek's save fails, so a later load
  can never turn a ghost into a real ship. (SAVE-GHOST-STRIP-SKIPPED-ON-FAULT)
- **A quicksave at the moment of staging keeps the flight's last seconds.** An F5 in the same
  frame as an EVA, undock or decouple used to save the recording without its newest points; the
  save now keeps them. (SAVE-DURING-DEFERRED-SPLIT-DROPS-TAIL)
- **A mission with recordings from another Parsek version is kept whole.** When only some of a
  mission's recordings come from a different Parsek version, the whole mission is set aside
  untouched instead of losing those recordings on the next save. (SCHEMA-PARTIAL-TREE-DROPS-MEMBERS)
- **Save data Parsek cannot read is no longer guessed at.** A ledger entry it cannot read is kept
  as written instead of being saved back as a science entry, a recording with an unreadable state
  is rejected instead of loading as final, and a recording file a crash left half-moved is still
  found on the next load. (REPLAY-AUDIT-CODEC-HYGIENE)
- **A Re-Fly merge cut off by a crash now finishes.** If the game crashed or a merge failed just
  as it started, the next load used to drop only the re-flown vessel and keep its EVA kerbals and
  dropped payloads (and what they earned) beside the old flight. The next load now completes the
  merge you clicked, so the timeline holds one consistent flight. (MERGE-BEGIN-ROLLBACK-LEAKS-ATTEMPT)
- **Revert to Launch no longer records over a committed flight.** After reverting, a vessel that
  already has a committed recording later on the timeline stays unrecorded instead of resuming
  that recording from the past, which left it with a doubled track. (REVERT-RESUMES-COMMITTED-RECORDING-BEHIND-ITS-END)
- **No broken map orbit for a parked looping ghost.** A looped ghost sitting still beside a landed
  vessel no longer gets a map orbit stock rejects as invalid. (MAP-ORBIT-FROM-PARKED-RELATIVE-GHOST)
- **Ghost orbit lines stay lit across a time jump.** After a jump at normal speed the map updates
  every ghost orbit at once instead of hiding a line for a moment. (MAP-LINE-BLINKS-ACROSS-A-1X-TIME-JUMP)
- **A strategy you cancel right after starting it stays cancelled.** Deactivating a strategy at
  the same moment it was activated was undone by the next recalculation, which turned it back on.
  The two now keep the order you made them in. (STRATEGY-SAME-UT-DEACTIVATE-UNDONE)
- **A recording saved between two samples no longer gets a piece that runs backwards.** A save
  that fell between two position samples could leave a committed recording with a section ending
  before it began after the commit trimmed its idle tail. That leftover piece is now dropped.
  (TRIMMED-CHECKPOINT-SECTION-ENDS-BEFORE-IT-STARTS)
- **A parked rover no longer counts as changed.** Revisiting a vessel and leaving it untouched
  now drops the extra recording even when the rover's wheels wiggled on their suspension, it
  settled a few centimetres after loading, or a drill stopped by itself. Before, such a wiggle
  could keep the recording, and under a manual merge a rewind then waited on a merge dialog.
  (NOOP-CHECK-COUNTS-PHYSICS-MOTION)
- **A rewind never stops on a merge dialog.** Rewinding from flight while a recording is still
  live now settles it on its own: it is dropped if nothing changed and merged otherwise. Before,
  in some cases a merge dialog appeared halfway through the rewind and held it there.
  (REWIND-WAITS-ON-MERGE-DIALOG)
- **Ghosts keep playing after you load a save made mid-replay.** After a rewind, a save made while
  a committed flight was replaying as a ghost lost that ghost when loaded: no map icon, no relay
  for CommNet, no vessel at its end. The save now remembers which flights are replaying, so every
  current ghost is drawn and relays again after any load. (REPLAY-SCOPE-LOST-ON-SAVE-LOAD)
- **A part dropped in EVA construction comes back after a rewind.** A part an engineer sets down
  on the ground in construction mode, whether taken from an inventory or off another vessel, is now
  recorded as its own vessel, so a rewind replays it and it reappears where it was dropped instead
  of vanishing. (EVA-CONSTRUCTION-ON-FOREIGN-VESSEL-UNCLAIMED)
- **A supply route and a looping mission no longer replay the same docking twice.** A mission
  that includes a partner's docking into a route's flight now repeats on the route's schedule only:
  its own loop turns off with the usual message, and its Loop toggle shows it is looped by the route.
  (ROUTE-INTERACTION-SEAMS-TO-VERIFY)
- **A rescued kerbal no longer gets a spare stand-in after a reload.** Parsek remembered that a
  rescue had already put the kerbal back on a vessel only until the next scene change or load;
  after that the next update could hire their stand-in again. The rescue is now saved.
  (RESCUE-PLACED-MARKER-SESSION-ONLY)
- **A recording's end situation is kept across a reload.** The Timeline's spawn line for a
  recording (for example "Landed Mun") lost that wording after a save and load and fell back to
  the terminal state alone; the situation is now saved with the recording.
  (RECORDING-VESSEL-SITUATION-NOT-SAVED)
- **A looped flight now replays on the map and in the Tracking Station too.** A flight looped from
  the Recordings tab replayed in flight and at the Space Center, but after its first run the map
  and Tracking Station showed no icon, or only its final orbit. The icon, orbit line and marker now
  follow the replayed ghost. (RECORDINGS-TAB-LOOP-NEVER-REPLAYS-ON-MAP)
- **Route cargo now arrives when the ghost lands or docks.** On a looped route to another planet
  whose last leg lands or docks, cargo was delivered on the plain loop clock while the ghost waited
  in orbit for the right spot, so it could arrive days after the ghost touched down.
  (ROUTE-DELIVERY-IGNORES-DESCENT-TRIGGER)
- **Revert to VAB / SPH reverts again after a Switch-To.** Reverting to the editor after switching
  to another vessel and changing nothing could bring the flight back instead, with the launched
  vessel still flying and the rollout not refunded. (REVERT-EDITOR-SAVE-SWITCH-GAPS)
- **A vessel spawned at the Space Center survives the next launch after a Revert to VAB / SPH.**
  The next launch could recover a vessel Parsek had just spawned on its recorded spot.
  (REVERT-EDITOR-SAVE-SWITCH-GAPS)
- **A part bought under a strategy discount is no longer discounted twice after a load.** Loading
  a save rewrote the purchase to its discounted price while the discount stayed booked on its own,
  leaving a stray correction row in the books. (LEGACY-PART-PURCHASE-REPAIR-NETS-A-DISCOUNTED-PURCHASE)
- **A kerbal on the ground when a recording ends now ends Landed.** A kerbal standing, lying or
  hopping on the surface (on the Mun especially) could read as falling, so his recording could
  end Destroyed or Sub-orbital instead of putting him back where he stood.
  (LANDED-EVA-KERBAL-READ-AS-SUBSURFACE-BY-THE-FINALIZER)
- **After a rewind, the crew of a flight that ended on the pad or runway stays held until you
  recovered it.** Such a kerbal or tourist was freed a few minutes early, at the flight's
  trimmed end, while the timeline still had him aboard.
  (KSC-RETIRED-FLIGHT-FREES-CREW-BEFORE-ITS-RECOVERY)
- **Science sent after a flight's recording has gone idle is dated when you sent it,** so after
  a rewind an earlier new capture of the same experiment gets the full value.
  (SCIENCE-AFTER-TRIMMED-ENDUT-DATED-EARLY)
- **Money from a removed ledger row is no longer counted twice when a rewind point loads twice.**
  Loading the same rewind point a second time (a Re-Fly and then Discard Re-fly, or two rewinds
  to one save) carried that money again. It is now carried once.
  (STOCK-POOL-REFERENCE-CARRIED-ROWS-COUNTED-TWICE)
- **A merged flight keeps the earlier segment's milestones and science as its own.** When two
  segments of one flight were merged, their captured events stayed under the removed segment.
  (OPTIMIZER-MERGE-RETAGS-LEDGER-ROWS-ONLY)
- **A rollout or a Bail-Out Grant worth under 100 funds is now on the books,** so a rewind or a
  Re-Fly no longer erases it. (SUB-100-ROLLOUT-AND-BAILOUT-NOT-LEDGERED)
- **A rewind to a launch made in a career's first seconds keeps those seconds in the past.**
  Rewinding to a launch made less than 15 seconds after the career began treated everything the
  career had done before it as future, and deleted the career's starting record. It now cuts at
  the launch's own time, like any other rewind. (REWIND-PRUNE-AND-WALK-AT-UT-ZERO)
- **Supply route texts read cleanly.** A route name's arrow no longer shows as a box in the
  delete and create confirm dialogs or in screen messages, a hold whose reserving route has no name
  says "another route" without quoting it as a name, and two holds no longer end with an internal
  code. The Settings test runner now says its results file updates after each run.
  (GUI-STATE-COVERAGE-RESIDUE-2026-09-21)
- **A contract that ran out after a rewind stays in the Mission Control Archive.** When time
  passed the moment a committed contract failed, completed or was cancelled, Parsek took it off
  the active list but left it out of the Archive. It now lands in the Archive with that outcome,
  paying nothing a second time. (CONTRACT-CROSSED-OUTCOME-MISSING-FROM-STOCK-ARCHIVE)
- **A payment taken back after a rewind is taken back only once.** When stock paid a world-first
  again after a rewind, Parsek rightly took that money back, but then took it back again after
  every later scene change, so the career kept losing funds, science and reputation. It now
  remembers what it took back across saves and loads. (TAKE-BACK-REFIRES-AFTER-EVERY-LOAD)
- **A kerbal you fire stays fired after a rewind.** Rewinding to before a dismissal brings the
  kerbal back on the roster marked "Dismissed on <date>": he cannot be seated in a crew or fired
  again until then, and he leaves the roster on that date, once, with no funds moving.
  (KERBAL-DISMISSAL-ON-THE-TIMELINE)
- **The Space Center's refund for clearing away debris is now on the books.** When debris that
  landed in the Space Center grounds is cleared away, stock refunds part of its cost; that money
  now goes into Parsek's ledger like any other recovery instead of being kept as an unexplained
  adjustment. (KSC-DEBRIS-CLEANUP-REFUND-UNLEDGERED)
- **Space Center actions just before a launch survive a Rewind-to-Launch.** A strategy, purchase,
  demolition or repair made in the 15 s before a launch is in the world the rewind loads and now
  counts as done: paid once, not applied again by a warp, a repair already made stays refused. An
  action taken in those 15 s after the rewind counts after them, so repairing a building demolished
  there keeps it standing. (REWIND-LEAD-WINDOW-KSC-ACTIONS-LAND-IN-THE-FUTURE)
- **A kerbal killed in a Re-Fly comes back with stock crew respawn on.** Re-flying a crewed
  stage that first ended with its kerbal aboard and losing him in the re-fly marked him lost for
  good, as if the replaced flight still held him. The replaced flight now lets him go: he respawns
  on stock's timer, and a re-fly that recovers him frees him.
  (REFLY-MERGED-DEATH-PERMANENT-VIA-SUPERSEDED-CO-ROW)
- **Recovering cheap debris during a Re-Fly keeps its funds.** A recovery worth under 100 funds
  (cheap debris, a kerbal on EVA, a small probe) was never written down, so in a Re-Fly or after
  a rewind its money vanished. Every recovery is now booked at its exact payout, and with Patents
  Licensing active the science-to-funds share is no longer mistaken for the recovery payout.
  (SMALL-RECOVERY-FUNDS-ERASED-IN-REFLY)
- **Discarding a Re-Fly after a rewind keeps the money still to come.** After a Rewind-to-Launch,
  starting a Re-Fly and then choosing Discard Re-fly took away the funds, science or reputation
  your committed future flights earn later, for good. Discard now returns the career to just before
  the Re-Fly, and those earnings arrive when the timeline reaches them.
  (REFLY-DISCARD-AFTER-REWIND-LOSES-COMMITTED-FUTURE)
- **A strategy discount on a part, a repair or a penalty is counted once.** With Aggressive
  Negotiations or Leadership Initiative active, buying a part, repairing a building or failing a
  contract was booked at full price and the discount filed later as a correction, so a rewind and
  a second purchase paid the discount twice. It now follows its purchase, repair or penalty.
  (STRATEGY-DISCOUNT-ON-GROSS-ROWS-UNLEDGERED)
- **A tech node an anomaly gives you stays yours after a rewind.** A node the game unlocks for
  free (a monolith's tech gift, or the debug menu) was never written down, so after a
  Rewind-to-Launch it was locked again for good, parts and all. It is now kept like a researched
  node, costs no science, and unlocks again when the timeline reaches it.
  (FREE-TECH-NODE-LOST-AFTER-REWIND)
- **A revert after a rewind no longer pays the future early.** Reverting a flight to launch (or
  to the VAB / SPH) after a Rewind-to-Launch briefly added money and contracts your timeline only
  earns later, which you could spend before the next scene change. A revert now shows only what
  the clock has reached, like every other load. (REVERT-AFTER-REWIND-WALKS-PAST-THE-CLOCK)
- **Orbiting the Mun pays its milestone again.** Orbit, suborbit and flight milestones were filed
  without their body, so the first Kerbin orbit marked every other body's orbit done and the game
  never paid them. Each body's milestone is now its own. (MILESTONE-ORBIT-BODY-UNQUALIFIED)
- **A repeat earned nothing, so it no longer blocks a Re-Fly.** A crashed flight whose only gains
  after its separation were rewards the timeline had already given out (a first already reached,
  a contract already done, a part already bought, science already at its cap), and that the game
  kept no payment of, is now offered in Unfinished Flights again. Any real gain still seals the
  flight, and so does a reward paid late or twice that was not taken back. (LEDGER-EVENT-IDENTITY)
- **No twin exploration, flag or comet contracts.** After a rewind, Mission Control no longer
  offers a copy of an "Explore" contract, a first flag on a body or a comet sample that your
  timeline accepts later, so one goal is never paid twice. Repeatable contracts such as tourism,
  rescues or stations are offered as before. (CONTRACT-TWIN-GUID-SEEDED-TYPES)
- **No twin part tests, and a survey bonus pays once.** After a rewind, a part test or science
  contract your timeline accepts later is no longer offered again as a copy before then. An orbital
  survey's bonus counts once per body, and a producer is not paid twice for the same time.
  (LEDGER-EVENT-IDENTITY)
- **A strategy's cut follows its reward.** After a rewind, when a reward is not counted because
  the timeline already earned it, the share a strategy converted from it is not counted either, and
  a conversion stock paid anyway is taken back. Money from the cheat menu or a mission now counts
  from the moment it was earned, and a rewind to before then removes it. (LEDGER-EVENT-IDENTITY)
- **A purchase is paid once, and a tech is never free.** After a rewind, a tech, part, building
  level or kerbal the timeline already bought earlier is not charged again, and the Timeline says
  so. A committed tech the career can no longer afford stays researched and its cost becomes a
  science debt that later science repays, like funds. (LEDGER-EVENT-IDENTITY)
- **A reward the timeline already earned is not paid again after a rewind.** Once the clock
  passes a committed world-first, record step, contract parameter or science result, stock no
  longer pays it a second time, and if it slips through anyway the next update takes that payment
  back so it counts once. A career that never rewinds is unchanged. (LEDGER-EVENT-IDENTITY)
- **A world record pays each step once.** After a rewind, passing an altitude, speed, depth or
  distance step the career was already paid for earns nothing again; the earliest flight keeps
  the reward and a later one is paid only for new steps. Without a rewind every record reward
  stays as stock paid it. The Timeline hover says when a record was not or only partly counted.
  (RECORD-BAND-REEARNED-AFTER-REWIND-PAID-AGAIN)
- **Science counts from the moment you earned it.** A transmission or recovery now sits in the
  career history at the time stock paid it, not at the end of its flight, so after a rewind the
  earlier earning of a subject is credited first. Purchases made at one moment in the Space Center
  now replay, and show in the Timeline, in the order you clicked them.
  (LEDGER-EVENT-IDENTITY)

- **Two rewards at the same moment are both kept.** When two flights cross the same record, or
  finish the same goal, within a fraction of a second, the career history now keeps both and
  decides which one counts, instead of dropping the second as a copy. The same payment seen
  twice is still recorded once. (LEDGER-EVENT-IDENTITY)

- **A contract objective finished after its contract is complete pays nothing.** After a rewind,
  an objective another flight finishes after the contract was already completed earlier on the
  timeline could still add its reward. It now shows in the Timeline as not counted. Objectives
  paid in the same moment as the contract still count. (LEDGER-EVENT-IDENTITY)

- **Relaunching a craft soon after an unrecorded launch keeps its launch cost.** Launching the same
  craft again within a minute of an earlier launch that was never recorded (launch, recover,
  launch again) was taken for a duplicate of the first, so the career funds missed the second
  launch's cost. Each launch now pays its own cost. (RELAUNCH-ROLLOUT-DEDUPED-AS-REVERT)
- **A contract's objective rewards are kept.** Many contracts pay part of their reward when an
  objective inside them is done, before the contract itself completes. Parsek missed that part,
  so a rewind, Re-Fly or replay of the career came out short by it. Each paid objective is now
  its own Timeline entry, kept and undone with its flight like the contract's own reward.
  (CONTRACT-PARAMETER-REWARDS-NOT-LEDGERED)
- **Recovering a vessel that completes a contract keeps its science with its flight.** Science
  recovered in the same moment a contract paid out could be filed as a transmission with no flight,
  so a Re-Fly of that flight kept it. It is now filed as recovered science of that flight, and the
  career no longer books a brief correction that is undone a moment later.
  (RECOVERY-BURST-CONTRACT-SCIENCE-RECONCILE)
- **A world first is paid once across a rewind.** After rewinding to before a committed flight
  that earned a world first (a flag, a first EVA), doing it again in a new flight paid the reward
  a second time. Once the clock passes the committed flight's moment the world first counts as
  done, so a repeat pays nothing. (WORLD-FIRST-REEARNED-AFTER-REWIND-PAID-AGAIN)
- **A contract pays its reward once.** Accepting a contract and then changing scenes (to the VAB,
  then the launch) left extra copies of it behind, so completing it paid the funds, science and
  reputation two or three times. Each contract now pays out once.
  (CONTRACT-RESTORED-AT-SCENE-LOAD-PAYS-TWICE)
- **Merging a flight after a rewind no longer pays out the future early.** When committed flights
  still lay ahead of the clock, merging (or the automatic merge on a save) briefly set your funds,
  science and reputation to their end-of-timeline values. A merge now leaves the career as it
  stands at the current time; the later awards still arrive when the clock reaches them.
  (TREE-COMMIT-WALKS-PAST-THE-CLOCK)
- **The orbital survey's science bonus belongs to the flight that ran it.** Completing an M700
  survey paid science that Parsek only noticed later and kept as an unexplained adjustment. It is
  now its own entry at the survey's time, "Orbital survey of <body>", filed under that flight, so
  rewinds and discards treat it like any other science you earned. (ORBITAL-SURVEY-SCIENCE-NEVER-LEDGERED)
- **A rocket that never leaves the pad no longer shows a ghost.** When a kerbal steps out of a
  rocket on the pad and it never launches, its ghost used to sit on the pad after a rewind for as
  long as you had waited there. It now never appears; the kerbal's own ghost still plays.
  (PAD-VESSEL-GHOST-HOLDS-THE-PAD)
- **A supply run that lost its stop no longer counts as completed.** When a vessel a multi-stop
  route delivered to was gone and the run delivered nothing, the Logistics window and Route History
  counted that run as completed; it now counts as skipped, as a one-stop route already did.
  (LOOP-ROUTE-LOST-DELIVERY-COUNTED-COMPLETED)
- **Boarding, docking or moving cargo with another vessel is never an idle flight.** A kerbal who
  stepped out of a rocket on the pad and took a seat on, boarded, docked with or moved cargo to a
  nearby vessel had the whole flight thrown away at scene exit if nothing moved 30 m. The flight
  is now kept, with the rocket as where he came from. (IDLE-DISCARD-DROPS-FOREIGN-VESSEL-INTERACTION)
- **A kerbal stepping out is never thrown away as an idle flight.** Visiting a landed vessel that
  another mission left a kerbal aboard, stepping him out and recovering him without moving 30 m
  used to be discarded as "idle on the pad", leaving him reserved by the old mission forever. The
  flight is now kept, so he is free again. (CX4-IDLE-DISCARDED-FLIGHT-LEAVES-THE-HOLD-OPEN)
- **Loading a save made just after a rewind undoes the route changes made after it.** In the few
  seconds after a rewind, a quickload of a save made then no longer keeps a route pause, resume or
  Send made after that save, and a route created after it waits until its creation time again
  instead of delivering twice. (ROUTE-WINDOW-SAVE-LOAD-KEEPS-WINDOW-ACTIONS)
- **A supply route with several stops no longer sends a run twice after a load.** Loading a save
  made between two stops of a run used to start the run over at the next stop, taking the cargo
  from the origin a second time. The run now carries on where the save left it.
  (ROUTE-LOAD-MID-CYCLE-MULTISTOP-REDISPATCH)
- **A vessel a kerbal boarded from another mission stays visible after a rewind.** If a recorded
  kerbal boarded a hatch or took a seat on a vessel that was not part of his flight, a
  Rewind-to-Launch removed that vessel until the boarding; it now waits where it was, drawn as a
  ghost, until the kerbal's replay reaches it. (FOREIGN-BOARD-TARGET-STRIPPED-AT-REWIND)
- **A Rewind-to-Launch no longer undoes a merged Re-Fly.** A re-flown stage you merged but left
  open (for example a booster that crashed again) used to vanish at a rewind to before its
  separation, with the original flight back in its place. The rewind now only moves the clock: the
  re-fly stays, and its slot stays open to re-fly. (REWIND-TO-LAUNCH-UNDOES-AN-OPEN-REFLY)
- **A Rewind-to-Launch keeps a Re-Fly whose recording failed to load.** The rewind used to bring
  the replaced flight back in its place, and could unseal a sealed re-fly of a later stage with it.
  Now it keeps every Re-Fly as it is, matching what the career already counts.
  (REWIND-KEEPS-EVERY-SUPERSEDE-ROW)
- **A flight that docks or boards before it ever separates keeps its Rewind button.** A launch
  that docks before staging, or a kerbal on EVA who climbs into a seat or a hatch, used to commit
  with no rewind save, so its mission could not be rewound to launch.
  (MERGE-FIRST-ROOT-LOSES-REWIND-SAVE)
- **A drill or converter already running when a vessel splits off keeps its later mining.** The
  new branch's recording now notes the running converter, so the end of that recording is no longer
  trimmed away and its mined resources no longer arrive early on a spawn.
  (TAIL-TRIM-UNWITNESSED-RESOURCE-CHANGES)
- **Dropping a part with its drill or converter still on no longer keeps a dull recording ending.**
  When such a part left by decoupling or undocking, the vessel's recording still read the
  converter as running, so its quiet ending was never trimmed and its spawn waited for no reason.
  The recording now notes that the converter stopped when the part left.
  (TAIL-TRIM-UNWITNESSED-RESOURCE-CHANGES)
- **A kerbal whose walk ends on a launch pad or runway end comes back as a real kerbal.** A kerbal
  recorded after he was already out on EVA, or one picked up as a cargo partner, was treated like a
  vessel parked on the pad and never reappeared. Only vessels are cleared off the pad now.
  (EVA-CONSTRUCTION-ON-FOREIGN-VESSEL-UNCLAIMED)
- **A Re-Fly no longer shows a contract you accepted later as active.** A contract accepted at the
  Space Center after the Re-Fly's rewind point stays unaccepted during the Re-Fly, so the re-flown
  stage can no longer complete or fail it before you accepted it. (REFLY-SESSION-SHOWS-CONTRACT-ACCEPTED-LATER)
- **A contract a ground station or a Sentinel telescope completes is no longer tied to your flight.**
  Discarding or reverting the flight in progress no longer takes back its reward, and a Re-Fly no
  longer counts it as the attempt's gain. A strategy's cut of ground-station science stays with that
  science the same way. (CONTRACT-COMPLETED-BY-DEPLOYED-SCIENCE-TAGGED-TO-THE-FLIGHT)
- **With mods, awards your flight did not earn are no longer tied to it.** A contract the game
  accepts on its own, science sent by another vessel in the background, and a resource scan made by
  a mod such as SCANsat now stay when you discard the flight, and a Re-Fly no longer counts them as
  its gain. (LEDGER-EVENTS-OF-MOD-BACKGROUND-SOURCES-TAGGED-TO-THE-FLIGHT)
- **A contract deadline that runs out during a flight is no longer tied to that flight.** The
  expiry is the clock's, so a Re-Fly that outlives the deadline can be merged, and discarding the
  flight no longer takes the penalty away. A contract the game ends because its requirements no
  longer hold is filed the same way. (REFLY-DEADLINE-EXPIRY-REFUSES-THE-MERGE)
- **Strategies follow the committed timeline exactly after a rewind.** A strategy your committed
  career switches on later now turns on at that moment, even mid-flight, and one that runs out
  during a flight stays ended if you discard it. A one-time grant such as Bail-Out Grant is never
  paid twice. (STRATEGY-ACTIVATION-CROSSED-IN-FLIGHT-NOT-APPLIED)
- **The VAB and SPH no longer let you spend money you earn later.** After a rewind or a Re-Fly,
  entering the editor added committed future earnings (a contract advance accepted later) to your
  funds until the next launch took them back. The editor now shows the funds at the current time,
  like the Space Center. (EDITOR-LOAD-WALKS-PAST-THE-CLOCK)

### Dev

- **Harness: one command runs every automated test lane.** `tier_runner.py --tier full` flies all
  four tiers in order, the cheap ones first, on every test install. It checks each install before
  anything flies, can provision them on request, and a long run can be paused at the next lane
  with `--stop` and picked up again with `--resume`. (HARNESS-FULL-RUN-MODE)
- **The ledger ground-truth check works after a rewind or a Re-Fly.** It compares the career at the
  current time instead of the end of the committed timeline, and so do the other checks in its
  batch. (LEDGER-GROUND-TRUTH-WALKS-PAST-THE-CLOCK)
- **A test batch's save backup no longer fails on a deep install.** The backup folder name is
  shorter, so its deepest copy stays under Windows' path limit. (BATCH-ISOLATION-CAPTURE-FAILS-IN-THE-EDITOR)
- **Harness: a lane that runs one test batch twice is judged on both.** A failure in the second
  batch, or a second batch that never finished, now turns the run red; before, only the first
  batch counted. (HARNESS-GATES-ON-THE-FIRST-OF-TWO-SAME-CATEGORY-BATCHES)
- **Harness: a lane with a test step that timed out can no longer pass.** A step after the flight
  that timed out or got no answer now marks the run invalid and retries it, and one that failed
  outright turns it red. (DRIVER-VALIDITY-PASSES-WITH-UNMET-STEPS)
- **Automated tests can read the Timeline.** A new read-back lists the Timeline's rows by kind and
  checks that a milestone a Re-Fly removed draws no leftover row, with a lane on a built save that
  holds that case. (TIMELINE-PHANTOM-MILESTONE-AFTER-REFLY-OF-LATER-SEGMENT)
- **Harness: a game that freezes at the main menu is retried instead of waited out.** A test run
  whose KSP stopped at the main menu before taking its first command sat out an 11-minute wait
  and was not retried; it now ends after 90 s of silence and runs again. (VB-1-KSP-HANG-AT-MAIN-MENU)
- **Harness: the modded test install no longer flies an old Parsek build.** A test lane on the
  second, modded install now refuses to start when that install carries a different Parsek.dll
  than the main test install, and names the provisioning command to fix it.
  (HARNESS-MODDED-COMPAT-NEVER-PROVISIONED)
- **Harness: the Re-Fly world-preservation lane accepts either clean ending.** Its merge can end
  before or after the re-flown stage records its first sample, depending on timing the lane cannot
  control; both endings are correct, so the lane now checks for either one, whole.
  (REFLY-UNFLOWN-PROVISIONAL-LANES-RACE-THE-RECORDER-START)
- **Harness: a ledger check can name an award a flight may or may not earn.** The crash-landing
  ledger lane no longer fails when its pod happens to land before breaking up and earns the
  Kerbin landing milestone; that award now counts only when both the game's award and the saved
  career show it. (CL-2-POD-LANDING-AWARD-VARIANCE)
- **Harness: the Duna companion lane aims its arrival clear of Ike.** Its probe now aims to pass
  Duna 10,000 km up instead of 300 km, above the band where Ike orbits, so the capture no longer
  drifts through Ike's pull and fails the run. (V3C-CAPTURE-AIMS-INTO-IKE)

---

## 0.10.6

### Highlights

- **Vessel renames stick, and logistics carries no money.** A stock or Parsek rename renames the
  real vessel, its recordings and its ghost, through rewinds, docking and spawns. Supply routes only
  move cargo now: no run costs or pays funds, and route runs are no longer career history.
- **Mining and labs work with the timeline, loads restore the save, rewinds protect your career.**
  Miners and labs keep their recordings and earn no free production; lab science counts. F9 and Load
  put Parsek back exactly as saved. Money later flights need is held back, and vessels they use wait
  as ghosts.

### Changed

- **Switching vessels in flight no longer asks Merge or Discard.** The flight you leave is
  merged at the switch, or dropped when you changed nothing on that vessel (or it never left the
  pad), the same way leaving for the Space Center works. Quickload to undo a change you did not
  mean. (SWITCH-ASKS-MERGE-FOR-AN-UNCHANGED-VESSEL)
- **Real Spawn Control's Warp says when the vessel did not spawn.** If the craft still cannot
  appear after the Warp (something parked on its spot, an orbit too low to hold it, no living crew,
  a flight that ended on the pad), one short message says why. Crafts that can never spawn are no
  longer listed, and the hover says "is due to spawn". (GUI-P4)
- **Clearer wording where Parsek refused something without saying why.** Folder and mission
  hovers name the rename rule, a failed Merge & Seal no longer points at a Seal button that is not
  there, the empty supply-run list points at the missions below it, and a launch-window route's
  interval field is greyed with how to change its cadence. (GUI P-items)
- **A kerbal left aboard a station is freed when a later flight takes the station over.** If you
  switch to the station from another flight (for example with the `]` key) and fly it, that
  flight now decides his fate: brought home, he is free; killed with lost-crew respawn on, he
  comes back when stock respawns him instead of staying reserved forever.
  (GC6-FOREIGN-TREE-RECORDING-KEEPS-OPEN-HOLD)
- **Recordings no save uses any more are cleaned up after 14 days.** Flights recorded after a save
  you loaded, and never saved since, wait 14 days in a quarantine folder and are then deleted, and so
  do older copies of a changed flight. If a save that uses one comes back into the folder first
  (copied in or restored from a backup), it is put back and the save loads whole. (GC-15)
- **Your funds are no longer held back or taken back by mistake.** Reserved money returns when no
  longer needed, open contract penalties are not held out, a gain after a failure stock stopped at
  0 is kept, a missed deadline never charges twice, a Re-Fly never brings back a penalty a merge
  removed, and money another mod gave you stays. Older saves keep their balances.
  (LEDGER-RETIREMENT-PATHS-OUTSIDE-REFLY)
- **Money later flights need cannot be spent first.** While a committed flight still has a
  purchase or strategy ahead, a launch, building upgrade or repair, hire, part, strategy or
  Mission Control Accept, Decline or Cancel that would take money it or an open contract's penalty
  needs is greyed with the reason, and the funds tooltip counts it as Reserved. A career with no
  committed purchase ahead plays as stock. (LEDGER-RETIREMENT-PATHS-OUTSIDE-REFLY)
- **After a rewind, a loss stops at what committed purchases need.** A contract fail or a crew
  death in a new flight takes funds, science or reputation only down to what later committed
  purchases and strategies still need; the rest is a debt, repaid from later gains before the pool
  rises again. The funds and science tooltips show it. A career that never rewinds plays as stock.
  (LEDGER-RETIREMENT-PATHS-OUTSIDE-REFLY)
- **A flight can no longer fail a contract the timeline already settles.** After a rewind, a new
  flight cannot fail or expire a contract a committed flight completes, fails or cancels, before or
  after that moment; it stays active until the career applies that outcome. A contract the timeline
  already took and finished leaves the offer list, so its advance is never paid twice. Completing it
  earlier still works. (CONTRACT-FAIL-AFTER-REACHED-COMMITTED-OUTCOME)
- **Loading a save puts Parsek back exactly as that save was.** F9 and the Load menu now restore
  the save's committed flights, career ledger, Re-Fly merges, Unfinished Flights, names, groups and
  missions. Flights committed after the save are gone, and a flight in progress at the save resumes
  with its recording. Parsek no longer rewrites your quicksave when you merge or discard.
  (QUICKLOAD-RESTORES-THE-SAVE-EXACTLY)
- **A Re-Fly can no longer lower your career.** Re-Fly is offered only for a flight that earned
  nothing after its separation, so a merge never takes back funds, science, reputation or a
  milestone. During a Re-Fly you fly only that vessel and its own EVA crew; a merge that would still
  lower a balance or kill a kerbal a later flight needs is refused, and Discard restores the career
  exactly. (REFLY-MERGE-RETIRES-VALUE-LATER-SPENDING-USED)
- **A quickload undoes Space Center actions taken after the quicksave.** Tech bought, buildings
  upgraded, crew hired and contracts taken after the quicksave are gone after the quickload, as in
  stock. Committed future the quicksave already knew about stays.
  (REFLY-RESUMED-MERGED-DISCARD-RESTORES-LOSSES)
- **Renaming a vessel in the Recordings tab renames the whole vessel.** Every recording of that
  vessel, its ghost on the map and in the Tracking Station, and every Parsek window now show the
  new name. EVA rows and very old recordings keep their names. (GC-7)
- **Stock and Parsek vessel renames now stay in step.** Renaming a vessel with the stock rename
  button renames it in Parsek too, and a Parsek rename renames the real vessel. Names survive
  rewinds and quickloads; a stock rename made in a flight you then revert is cancelled. (GC-7)
- **Spawned, resumed and undocked vessels keep the names you gave them.** A vessel Parsek spawns
  at the end of a recording, a spawned vessel you fly again, and a ship that undocks after being
  docked are still the same vessel: they carry your chosen name, and renaming them renames every
  recording of that vessel. (GC-7)
- **Merge dialogs and Logistics show a mission's current name.** After you rename a mission, the
  merge dialog, the Supply Route prompt and the Logistics labels use the new name, not the launch
  name. Logistics now numbers vessels like the Missions tab: one vessel is numbered once ("X",
  "X [2]"), so two pieces of one flight no longer read "X [1], X [2]". (GC-7)
- **Mining routes deliver only what their drills could really produce.** A supply route made from
  a mining flight no longer repeats a burst of ore the game added at once after time passed off
  screen. Each run's harvest is capped at the drills' rate times the recorded drilling time, and
  the route's from/to hover says when the cap applies. (HARVEST-ROUTE-PLAUSIBILITY-CAP)
- **Supply routes no longer cost or pay funds.** A route from the Space Center is free in every
  game mode, Career included, and never waits for funds. No route charges for a run or pays back
  a recovery credit; a depot route still takes its cargo from the depot. The Logistics window no
  longer shows a run cost. (LOGISTICS-WITHOUT-MONEY)
- **Supply route runs are kept with the routes, not in the career history.** A route's runs,
  pauses and holds are saved beside the route, so the career ledger holds only your committed
  flights and purchases. Loading an older save shows that save's route runs. Route runs from an
  older dev save are dropped once at load. (LOGISTICS-WITHOUT-MONEY)
- **Resource scans are part of your committed career.** An orbital survey or a surface scan is now
  recorded with the flight that made it. After a rewind to before the scan, the scanned body or
  biome unlocks again when the clock reaches the moment it was scanned, like other committed
  progress. (RESOURCE-SCAN-UNLOCKS-NOT-LEDGERED)

### Fixed

- **An unfocused vessel flying near another craft no longer has its ending guessed from a wrong
  altitude.** Before its track was first saved, the background check that predicts how its flight
  ends read its position relative to the nearby craft as a ground position (300 m up could read as
  sea level). It now reads the real position. (FINALIZER-READS-UNFLUSHED-RELATIVE-POINTS)
- **A vessel that appears at the end of its flight no longer appears inside the vessel you fly.**
  A plane that ended its flight mid-runway used to appear inside a rover you had parked on its stop
  point. The vessel you fly now blocks the spot like any other, and the plane appears just behind it
  on its own track. (GC9-SPAWN-IGNORES-ACTIVE-VESSEL)
- **Discard Re-fly no longer brings back a vessel your committed future still flies.** The
  discard returns you to the moment of the separation, and every vessel a committed flight flies,
  docks with, boards or recovers after that moment is now held back as a plain rewind does, so it
  cannot be bumped or recovered before its flight replays. (DISCARD-REFLY-LANDS-WITHOUT-REWIND-HOLDS)
- **Leaving an external command seat is recorded as an EVA.** A kerbal stepping off a rover seat
  (or let go by a claw) now gets the same kerbal branch as a hatch EVA, the rover keeps its own
  recording, and no Rewind Point appears at the dismount. Undock stays for two vehicles parting.
  (GC11-SEAT-DISMOUNT-RECORDED-AS-UNDOCK)
- **A committed hire is always made once it is paid for.** When the clock reaches a committed hire
  after a rewind and the funds update cannot run at that moment, the kerbal now joins your crew in
  the later update that takes the hire cost, instead of the cost being taken while he stays an
  applicant. (CROSSED-HIRE-NEVER-MADE-AFTER-A-SKIPPED-FUNDS-PATCH)
- **A vessel another mission adopted by cargo transfer stays visible after a rewind.** If one
  mission spawned a vessel and a later one moved cargo into or out of it, rewinding the later
  mission used to make that vessel vanish until the transfer's replay began. It is now held back
  like any other vessel the future uses, drawn as a ghost until its replay starts.
  (REWIND-HOLD-MISSES-CROSS-TREE-ADOPTED-VESSEL)
- **A committed part or upgrade purchase unlocks only once it is paid for.** When the clock reaches
  a committed purchase after a rewind, the part or upgrade is now unlocked in the same update that
  takes its cost. If the funds update could not run, the unlock waits for the next one instead of
  handing the part over first. (PURCHASE-STATE-PATCH-RUNS-WHEN-THE-FUNDS-PATCH-IS-CLAMPED)
- **A booster just dropped is no longer predicted to orbit forever.** Right after a separation,
  Parsek could read the booster's first sample as a spot at sea level and predict an endless orbit
  from it, an ending that could be kept if the flight ended before the next update. That sample is
  no longer read as a position. (SCENE-EXIT-RECOVERY-READS-A-ZERO-ALTITUDE-SEED-AS-ORBITING)
- **The alarm's Jump button follows the same rules as every other switch.** Jumping from a fired
  stock alarm never flies a ghost, is refused during a Re-Fly for any vessel but the re-flown one,
  asks to merge or discard an open recording first like Switch-To, and from the Tracking Station
  no longer lands you in the wrong vessel. The button is hidden when the jump is refused. (GC-13)
- **Tourists stay tourists.** A tourist whose contract had ended, or who did not exist yet after a
  rewind, came back with the vessel as a free hired pilot, engineer or scientist who stayed in the
  Astronaut Complex. Tourists now return as tourists and go home when the vessel is recovered. A
  tourist a future flight still carries stays greyed out until it ends, and gets no stand-in. (GC-12)
- **Re-scan restarts a supply route whose destination came back.** When a route stopped because its
  destination vessel was gone, Re-scan found it again but the route stayed stopped until you paused
  and activated it. It now restarts at once, and its next run delivers instead of being skipped.
  (LOOP-ROUTE-RESCAN-DOES-NOTHING)
- **Taking a seat on a rover from another mission claims it like a dock does.** A kerbal sitting in
  another mission's external command seat now marks that rover as used by his flight, so after a
  rewind to before he sat down the rover is held back for that flight instead of staying live and
  being spawned a second time. (FOREIGN-SEAT-BOARD-LEAVES-NO-GHOST-CLAIM)
- **A spawned rover keeps the kerbal sitting in its seat.** When a recording ends with a kerbal in
  an external command seat, the spawned vessel now loads with him seated, instead of the seat
  reading as empty (offering Board again and no longer steering the rover).
  (SEAT-OCCUPANT-LINK-LOST-ON-SPAWN)
- **A contract or science won while resuming a committed flight is kept when you discard.** If you
  took over a committed vessel, finished a contract, reached a milestone or banked science, and then
  discarded that flight, stock kept the reward but Parsek dropped it. Parsek now keeps it too.
  (RESTORE-CLONE-DISCARD-DROPS-IRREVERSIBLE-CAREER-ACTIONS)
- **A recording stopped right after a launch is no longer thrown away.** A recording started and
  stopped in the split second before the flight scene finished loading was silently dropped; it is now
  kept. (FLIGHT-READY-RESET-DROPS-STOPPED-UNCOMMITTED-TREE)
- **No leftover milestone line on the Timeline after a Re-Fly.** A milestone a Re-Fly removed could
  still show as a plain "Milestone" text row; it no longer does.
  (TIMELINE-PHANTOM-MILESTONE-AFTER-REFLY-OF-LATER-SEGMENT)
- **Cargo you take from another kerbal on EVA is remembered.** Taking a part from (or giving one
  to) a kerbal standing outside during a recorded EVA now makes him part of your flight: after a
  rewind he is kept for it, replayed, and comes back without the part, so it is never lost or
  doubled. (EVA-CONSTRUCTION-ON-FOREIGN-VESSEL-UNCLAIMED)
- **Reputation from a flight in progress is no longer counted twice.** When Parsek first read your
  starting reputation while a flight was still recording (after a quickload, or a warp mid-flight
  on a new career), that flight's reputation awards were later added on top again. Your stock
  reputation was never changed; Parsek's own count now matches it. (QUICKLOAD-REPUTATION-WALK-TWICE-LIVE)
- **Part upgrades are part of the timeline.** Buying a part upgrade in R&D or the editor is now
  booked as a cost. After a rewind, an upgrade a later committed flight buys is greyed with its
  date and comes back unlocked when the clock reaches it, and one whose price would take money
  later costs need is greyed with the reason. (PART-UPGRADE-PURCHASE-UNRESERVED)
- **Contract cancels and stock-ended contracts are booked as stock books them.** A cancel costs the
  time-scaled share stock charges, not the full fail penalty, and files one row instead of two. A
  contract stock ends because its requirements no longer hold now ends in Parsek too, with no
  penalty, frees its slot, and reads `Ended:` in the Timeline.
  (CONTRACT-CANCEL-PENALTY-IGNORES-STOCK-TIME-LERP)
- **A kerbal who leaves in a crew cabin is no longer lost.** A Hitchhiker or other cabin with no
  command module that separates with someone inside is recorded as its own vessel, not debris, and
  the kerbal goes with it instead of reading as dead. It is not a Re-Fly choice (it cannot fly).
  (SPLIT-OF-A-CREWED-COMMANDLESS-PART-READS-AS-DEBRIS)
- **A Rewind-to-Launch holds back every vessel a later flight uses, in every scene.** A vessel a
  committed later flight flies, docks with, boards or recovers leaves the world at the rewind (crew
  safe) and returns as that flight's ghost and end result; in flight a ghost marks where it waits.
  Nothing can bump, dock with or recover it first. (REWIND-LEAVES-VESSELS-WITH-A-COMMITTED-FUTURE-LIVE)
- **A Rewind-to-Launch lands in the world as it was at launch.** Every vessel the rewind keeps is
  back in its launch-time form (parts, place, fuel, crew) instead of its latest one.
  (REWIND-TO-LAUNCH-LANDS-IN-THE-LATEST-PERSISTENT-WORLD)
- **Boarding a vessel from another mission claims it like a dock does.** After a rewind to before
  the boarding, that vessel is held back for the boarding flight instead of staying live and being
  spawned a second time. (FOREIGN-BOARD-LEAVES-NO-GHOST-CLAIM)
- **A booster still under its parachute when you leave the flight is no longer saved as crashed.**
  It stays a flight still in the air, so it keeps its Unfinished Flight and can be re-flown to a
  landing. A vessel falling with no open parachute is still read as the crash it is heading for.
  (SCENE-EXIT-FINALIZER-CRASHES-A-CHUTE-DESCENT)
- **Re-flying the second half of a split after the first no longer closes it as crashed.** After a
  load, the Re-Fly of the other half now keeps every flight recorded after the separation, so its
  merge finds its slot and the rewind point stays open until both halves are done.
  (REFLY-SECOND-SLOT-MERGE-LOSES-ITS-SLOT)
- **A Re-Fly holds back every vessel a later flight uses, and keeps holding it after a reload.**
  A station or rover a recorded later flight docks with or boards is now held back too, so the
  re-fly can't change it, and an F9 or a scene reload during the Re-Fly redraws the held vessels
  instead of leaving them out of the world. (REFLY-HOLD-FEED-MISSES-DOCK-AND-BOARD)
- **A Re-Fly no longer drops a contract's deadline penalty.** A contract whose deadline a later
  recorded flight passes now shows its failure penalty during the Re-Fly too, instead of ending
  with no penalty until the next update. (REFLY-WALK-DEADLINE-EXPIRES-CONTRACT-WITHOUT-PENALTY)
- **Loading a save made during an abandoned Re-Fly gives back nothing it earned.** When a load
  drops a Re-Fly attempt that was never merged, the funds, science and reputation it earned leave
  the career too. (REFLY-COLD-LOAD-ZOMBIE-KEEPS-ATTEMPT-POOLS)
- **Reverting a flight after a rewind no longer deletes your later committed career.** Revert to
  Launch or to the editor removed every Space Center purchase and kept credit dated after the
  launch, even ones your committed future had already made. A revert now removes only what the
  reverted flight did. (LEDGER-RETIREMENT-PATHS-OUTSIDE-REFLY O2)
- **A flight whose files fail to load keeps what it earned.** When a committed recording could not
  load (missing or broken files), its ghost was gone and so were its funds, science and
  reputation. It still loses its ghost, but its earnings stay in the career.
  (LEDGER-RETIREMENT-PATHS-OUTSIDE-REFLY O3)
- **F5 and F9 during a flight that continues a committed vessel keep the path you flew.** Flying a
  committed vessel again extends its recording; a quicksave now holds that new flying beside the
  committed copy, so a quickload resumes it with no gap, and Discard still leaves the committed
  flight as it was. (ATTEMPT-EVENTS-DROPPED-WHEN-RESUMED-IN-PLACE)
- **Loading a save no longer stretches a vessel's recording that ended before the save.** A vessel
  destroyed, or one that split, before the save kept playing as if it lasted until the load moment.
  Its recording now ends where it really ended. (QUICKLOAD-TRIM-STAMPS-CUTOFF-AS-EARLIER-END)
- **A station a later flight docks with can't be recovered early.** After a rewind, the Tracking
  Station greys Recover and Delete, and the Space Center greys Recover, on a vessel a recorded later
  flight still docks with, so it can't come back as a duplicate and be paid for twice. (GC-2)
- **Clearing the runway or pad no longer recovers a vessel a later flight uses.** When a vessel a
  recorded later flight boards or docks with stands on the launch site, the launch-site warning
  says why it stays and offers no Recover (the Space Center greys it), so it can't come back as a
  duplicate and be paid for twice. (GC9-LAUNCH-SITE-CLEAR-RECOVERS-CLAIMED-VESSEL)
- **The vessel-cycle keys skip ghosts.** Pressing `[` or `]` near a replaying ghost no longer makes
  its map marker the active vessel. (GC-4)
- **Loading another save starts clean after a rewind that never finished.** If a rewind or a
  Re-Fly reload was interrupted, loading a different save no longer carries the first career's crew,
  groups or funds into it, and the Supply Route prompt of the first save no longer shows. (GC-1)
- **Recordings made by a different Parsek version are kept, not lost.** Parsek cannot play them,
  but it now keeps them unchanged in the save with their rewind points and the funds, science and
  reputation they earned, and tells you how many it set aside when the save loads. (GC-3)
- **Low or fast ghosts on the map, and their end spawns, keep the right orbit.** A map ghost
  replaying an ascent or descent, a kerbal or stage spawned at the end of its recording in orbit,
  and the predicted crash point of an unfinished flight could be off by the planet's spin (about
  175 m/s at Kerbin), or point the wrong way after a reload. (REMAINING-RECORDED-VELOCITY-SEEDS)
- **A quicksave made while flying an already-recorded vessel again keeps what you earned.**
  Loading such a quicksave now picks the resumed flight up exactly as it was saved, including the
  rewards earned since you took the vessel over, which reach your career when you merge the
  flight. Before, the load dropped them. (QUICKLOAD-RESTORES-THE-SAVE-EXACTLY)
- **Loading an older save no longer moves away the recordings of a newer save.** Parsek keeps
  every recording version and rewind file that any save in the folder still names, and removes
  them only once no save uses them, so switching between saves of one career never loses a
  flight's data. (QUICKLOAD-RESTORES-THE-SAVE-EXACTLY)
- **Loading an older save restores that save's career data.** Loading a save from the main menu
  now brings back the funds, science, contracts and milestones Parsek kept for that save, instead
  of the newest data from another save in the same folder. Each save carries its own copy; saves
  from older versions load as before. (COLD-LOAD-INTO-OLDER-FLIGHT-SAVE-KEEPS-ABANDONED-FUTURE)
- **A contract accepted right after hiring a kerbal stays accepted.** Hiring a kerbal and then
  accepting a contract in quick succession at the Space Center could undo the accept: the
  contract disappeared from the active list while its advance stayed paid.
  (KSC-DEFERRED-RECALC-STALE-CUTOFF)
- **Parked ghost rovers no longer spin their wheels, and ghost ground speed reads true.** A ghost
  replaying on or near the ground read about 175 m/s of extra speed at Kerbin, so a parked rover
  spun its wheels as if driving, reentry glow misjudged its speed and the watch camera pointed the
  wrong way at liftoff. (GHOST-PLAYBACK-SURFACE-VELOCITY-DOUBLE-ROTATION)
- **A recording keeps the orbit its vessel really ended on.** When a recording finished, the
  vessel's live final orbit was swapped for an older one from the recording's last on-rails stretch
  just because the two were timestamped differently. That older orbit could let a bad estimate
  through, such as a low-orbit lab drawn on the map plunging into Kerbin. The live orbit now stays.
  (TERMINAL-ORBIT-HEAL-DISCARDS-LIVE-CAPTURE)
- **Dropping a restored tree no longer leaves a stale restore marker behind.** When a reset or
  a discard dropped the tree a restore marker pointed at, the marker stayed armed afterwards
  and could hold back recorded events on later saves until another restore replaced it. It is
  now cleared with the tree, and the events recorded during the dropped flight are thrown away
  with it. (RESET-FLIGHT-READY-STATE-LEAVES-RESTORE-ATTEMPT-ARMED)
- **A recording started in orbit is no longer thrown away as "idle on pad".** Leaving a flight,
  or losing the ship, within seconds of starting its recording could discard it as if the ship
  never left the pad. Parsek now needs proof of a pad (a launch site, a landed or prelaunch
  start, or a landing) before it calls a flight idle or a launchpad failure.
  (IDLE-ON-PAD-READS-ONE-SAMPLE-ORBITING-RECORDING-AS-IDLE)
- **A vessel claimed by a later mission no longer appears on an orbit that dips into the air.**
  When time reached the end of such a chain, its final vessel spawned on its recorded orbit
  without the periapsis check every other spawn gets, so it could appear on an orbit that would
  drag it down. It now waits for a safe point, or ends as a ghost without spawning, like any
  other vessel. (CHAIN-TIP-SPAWN-SKIPS-ORBIT-SAFETY-GATE)
- **A vessel in a low orbit now reappears at the end of its recording.** A ship orbiting Kerbin
  below about 100 km, whose recording ended there, was judged to be falling into the atmosphere
  when time reached the recording's end (worse after a reload), so its ghost vanished and the real
  vessel never came back. Its final orbit is now worked out from its last recorded positions, so
  it spawns in its real orbit. (TERMINAL-SPAWN-TAIL-ORBIT-SURFACE-VELOCITY)
- **A ghost on the map now follows the orbit its vessel really flew.** A ghost whose recording
  ended in orbit could be drawn on the map on a wrong orbit, backwards or stretched, most often
  for a low orbit under about 100 km. The same fault could pull a looped ghost off its orbit line
  while it replayed an orbit raise. Both now use the vessel's real orbit.
  (MAP-TAIL-SEED-RECORDED-VELOCITY-FRAME)
- **Milestones no longer add science stock never paid in Science and Sandbox games.** Outside
  Career, stock awards nothing for a milestone, but Parsek booked its nominal reward and wrote the
  science into R&D. A Rendezvous in a Science game added 1 science. Milestones are now recorded
  with no reward outside Career. (MILESTONE-REWARDS-BOOKED-OUTSIDE-CAREER)
- **Merging a Re-Fly no longer logs a false science error for the replaced flight.** A science
  credit of the flight being replaced was checked against the live event list after its event
  had already been tidied away, and reported missing just before the merge retired it.
  (REFLY-MERGE-RECONCILES-PRUNED-CAPTURE-OF-SUPERSEDED-ROW)
- **Discard Re-fly from the Esc menu deletes the discarded attempt's files.** The attempt's
  recording files stayed in the save folder after the discard (they were set aside on the next
  load). They are now deleted with the attempt. (ESC-DISCARD-REFLY-LEAVES-ATTEMPT-SIDECARS)
- **A ghost now replays what you did after flying a spawned vessel again.** When you took over a
  vessel Parsek had spawned and drove or mined with it, that flight was added to the old
  recording, whose ghost did not know the vessel's new parts, so the ghost never moved its wheels
  or drills. The new flight is now its own recording, continuing the old one.
  (RESUMED-PARSEK-SPAWN-RECORDS-REGENERATED-PART-PIDS-INTO-COMMITTED-RECORDING)
- **A spawned mining vessel keeps its drills running.** When Parsek spawned a vessel at the end
  of its recording with its drills on, the game switched them off while the vessel settled onto
  the ground, so it never mined again. Parsek now turns those drills back on once the vessel has
  settled, and a save made before that (leaving the scene at once) keeps them on.
  (SPAWNED-DRILLS-SWITCH-OFF)
- **A stationary vessel that mined or ran its ISRU keeps its recording.** Leaving the flight
  threw away the recording of any vessel that never moved 30 m as "idle on the pad", so a rover
  that drilled for half an hour lost its recording. Starting or stopping a drill or converter now
  counts as real work, like planting a flag. (IDLE-ON-PAD-DISCARDS-A-STATIONARY-MINER)
- **A stationary flight whose science lab paid out keeps its recording.** A flight that never
  moved 30 m was thrown away on leaving as "idle on the pad" even when its Mobile Processing Lab
  had transmitted science, or when you recovered it with science stored in the lab. Both now
  count as real work, like running a drill. (IDLE-ON-PAD-DISCARDS-LAB-PAYOUT-FLIGHT)
- **Recovering a vessel with lab science no longer logs a false science warning.** When one
  recovery paid both the vessel's science and its lab's stored science, Parsek compared only the
  first against the game's total and logged a warning and an error, though your science was
  right. Lab science sent beside an experiment had the same problem.
  (LAB-RECOVERY-RECONCILE-COALESCED-FALSE-MISMATCH)
- **A career loaded from the Space Center keeps its science and reputation in Parsek's ledger.**
  Loading a career straight into the Space Center could start Parsek's ledger at 0 science and 0
  reputation instead of the save's totals, so the ledger stayed short by that amount and a
  strategy paid in science looked unaffordable. The ledger now starts from the real totals.
  (CAREER-COLD-SC-LOAD-SEEDS-SCIENCE-REP-ZERO)
- **Science paid under Patents Licensing no longer logs a false warning.** While a strategy that
  converts science was active, every lab or experiment payout logged a science warning and an
  error, because the game reports the payout after the strategy's share is taken. Your science
  was right; the check now counts the strategy's share.
  (POSTWALK-SCIENCE-RECONCILE-IGNORES-CONVERTER-TAKE)
- **A vessel that appears after a time jump no longer mines through the jump.** When a jump
  passed the end of a recording, the vessel spawned at the end and stock caught up its drills and
  ISRU for the whole jumped span, so a rover arrived with ore it never mined. It now arrives
  exactly as recorded and mines only from then on. (SPAWN-AFTER-JUMP-CATCHES-UP-THE-JUMP)
- **Real Spawn Control lists a vessel again after a Rewind-to-Launch you did not re-fly.** The
  vessel came back at its recording end, but its Real Spawn Control row never appeared, so you
  could not warp to it early from a nearby vessel. The row now shows whenever the end spawn would
  happen. (RSC-REWIND-TARGET-NEVER-LISTED)
- **Watching a ghost to its end under time warp now hands the camera to the spawned vessel.**
  The camera used to jump back to your vessel mid-warp, could end up inside the ground, and never
  moved to the vessel that appeared. It now stays on the ghost until warp ends, then switches to
  the spawned vessel, as it already did without warp. (WATCH-END-SPAWN-UNDER-WARP-LOSES-CAMERA)
- **Hiring a kerbal after a rewind no longer charges the hire twice.** When later actions were
  already planned on the timeline, a Space Center hire took its cost out of your funds twice,
  and the missing money stayed missing until the next rewind. The hire is now charged once,
  and hires no longer log a funds warning. (HIRE-RECALC-BEFORE-STOCK-DEBIT)
- **A vessel that undocks in orbit comes back on its real orbit after a rewind.** Parsek rebuilt
  the orbit from the recording's last point, which after a reload could tilt the vessel's path into
  a 14 km periapsis. It now uses the orbit the game reported when the recording ended, so the
  vessel is no longer refused as unsafe or spawned on a falling orbit. (REFLY-TAIL-SEED-FRAME)
- **A station claimed by a later docking comes back after a second rewind.** When a Re-Fly kept
  the station in the world and the docking flight then took it over, the station's recording still
  read "already spawned" and it never reappeared at the end. It now spawns at its recorded end time
  again. (REFLY-KEPT-TIP-STAMP-GHOSTED-BY-CHAIN)
- **Science from the Mobile Processing Lab now counts in your career.** Lab science you transmit
  or recover is kept by Parsek, so it is no longer lost after a rewind or held back with a "Kept
  your earned science" notice. (LAB-SCIENCE-NEVER-LEDGERED)
- **Skipping time no longer gives drills, ISRUs, fuel cells or labs free production.** A
  Real Spawn Control warp now pauses them like fast-forward always did, and a vessel far away is
  paused too: it no longer makes hours of ore or lab data the next time you visit it. (TA-6)
- **A vessel another mission will use no longer vanishes after a rewind.** A rover or station that
  a later flight builds on or docks to used to disappear from the rewind until that flight reached
  it. It now stays visible as a ghost in the shape and place it had, until the flight takes it
  over. (CLAIMED-VESSEL-VANISHES-BEFORE-ITS-CLAIM)
- **Parts you attach or remove on another vessel during EVA now show in its replay.** The ghost of
  a vessel a kerbal built on kept one shape for the whole replay. It now gains each attached part
  and loses each removed part at the moment you did it. (CONSTRUCTION-GHOST-NEVER-CHANGES-SHAPE)
- **A kerbal rescued by a docking from another mission is freed when the rescue lands.** A kerbal
  left aboard a station and taken off it by a later mission stayed booked to the station forever.
  The docking, or a kerbal from the rescue boarding the station on EVA, now hands them to the
  rescue mission, also when the station is the copy Parsek placed after a rewind, so they can fly
  again once it is recovered. (CROSS-TREE-CREW-TRANSFER-STRANDS-RESERVATION)
- **A vessel you fly again replays in the shape it started in.** A flight that picked up a vessel
  from the Tracking Station, the map or a Space Center marker replayed it in the shape it ended
  in, docked parts included, and counted only the crew it ended with. It now replays the vessel
  as it was when you took control. (SWITCH-SEGMENT-STARTS-WITHOUT-A-START-SNAPSHOT)
- **A strategy's share of a reward now goes back with the reward.** With Leadership Initiative,
  Appreciation Campaign, Patents Licensing or another converting strategy active, an F9 or a
  Re-Fly merge took a flight's reward back but kept the part the strategy had converted, so funds,
  science or reputation drifted later. (STRATEGY-CONVERSION-ROWS-OUTLIVE-THEIR-AWARD)
- **Loading an earlier quicksave at the Space Center keeps later KSC purchases on schedule.** A
  research, upgrade, hire or contract accepted after the quicksave now applies once when the clock
  reaches it: it is charged then, the kerbal joins the crew, and the contract is listed once, so
  none can be bought twice. (QL1-KSC-CLOCK-CROSSING)

- **A quickload into a flight you discarded mid-flight records it again.** Discarding from the
  dialog that comes up when you switch vessels (or the scene-exit discards) did not mark the flight
  as discarded, so a quickload made earlier in it resumed into the deleted recording. It now starts
  a new recording, as the merge dialog's Discard already did. (QL-6)

- **A station your replaced flight docked with stays put after a Re-Fly.** When a Re-Fly replaces a
  flight that docked with or undocked from a station, the station is no longer held for the old
  flight: before, it could vanish in flight and not come back, and its own recordings could be
  kept from spawning. (CHAIN-CLAIM-FROM-SUPERSEDED-RECORDING)
- **Parts you build onto or take off another vessel on EVA are remembered.** Attaching a part to a
  parked rover or base in EVA construction, or detaching one from it, now becomes part of your
  flight: after a rewind that vessel is kept, replayed and comes back with or without the part,
  instead of the part being lost or doubled. (EVA-CONSTRUCTION-ON-FOREIGN-VESSEL-UNCLAIMED)
- **The Tracking Station keeps funds and contracts at today's date, like the Space Center.** After
  a rewind, loading into the Tracking Station no longer applies spending and rewards the timeline
  has not reached yet, or throws them away for good on a fresh load; they now arrive when the
  clock reaches them, also while warping there. (TRACKING-STATION-LEDGER-CUTOFF-ALIGN)
- **Quickloading before a later Re-Fly no longer shows both versions of the flight.** Loading a
  save made before you re-flew and merged part of that flight could keep the re-flown piece
  next to the original. The quickload now drops the re-flown piece, as the save had it.
  (QUICKLOAD-KEEPS-POST-SAVE-REFLY-FORKS-WHOSE-ROWS-FOLLOW-THE-SAVE)
- **Retry after a quickload inside a Re-Fly keeps the whole flight.** Choosing Retry after an F9
  during a Re-Fly could drop everything the flight recorded after the separation, and after a
  merged attempt could leave the original hidden and its crew loss uncounted.
  (RETRY-OF-A-RESUMED-MERGED-REFLY-LEAVES-A-ONE-SIDED-ROW)
- **Quickloads keep finished history and undo later endings.** A quickload could cut short a
  committed recording that was still playing at the save's moment, and kept a vessel's later
  recovery (and its payout) although the quickload put that vessel back in the world.
  (QUICKLOAD-ENDED-MEMBER-RESTAMPED-AFTER-THE-SAVE-KEEPS-ITS-FUTURE)
- **Rewards earned right after a Re-Fly starts now belong to that attempt.** A reward earned in
  the first moments of a Re-Fly, before Parsek starts recording it, is kept when you merge the
  attempt and removed when you discard it, like the rest of the attempt's rewards. Before, it
  could survive a discard or be lost at the merge.
  (REFLY-UNBOUND-PROVISIONAL-TAGS-AWARDS-TO-ORIGIN)
- **Discard Re-fly takes you back to the rewind point.** After a quicksave or quickload during a
  Re-Fly, Discard Re-fly could land you at the Space Center later than the separation, with the
  discarded attempt's vessel still flying. It now always returns to the moment you rewound to.
- **Discard Re-fly after a quickload keeps the original flight.** Discarding a Re-Fly from the Esc
  menu after an F9 inside it could drop the whole flight it belonged to from the timeline. The
  original flight now stays, as it does when you discard from the merge dialog.
- **Rewinding past a delivery no longer loses the delivered vessel.** When a tug docks to a depot
  and carries it to a station, a rewind to before the docks now holds back both the depot and the
  station, and the recorded station with the depot attached appears once when the flight ends.
  Before, the old station stayed as it was and the depot was lost.
  (CHAIN-TIP-ENDS-SEVERAL-CLAIMED-VESSELS)
- **Cargo a kerbal moves to or from another vessel survives a rewind.** Taking a stored part out
  of a parked rover's container, or putting one in, now makes that rover part of the flight: after
  a rewind it waits as a ghost and comes back with its new contents, so the part is no longer
  duplicated or lost. (EVA-INVENTORY-MOVE-TO-FOREIGN-VESSEL-UNCLAIMED)
- **Supply routes keep their cargo hold across scene changes and loads.** A multi-stop route that
  already loaded at one depot keeps the rest of its cargo reserved after a scene change, so another
  route can no longer take it before the next stop. (ROUTE-ESCROW-LOST-ON-SCENE-SWITCH)
- **Docking a fleet of identical ships no longer mixes up their histories.** When your ship docks
  to another and takes it over, Parsek now remembers which launch of that ship it was. A later
  launch of the same design no longer has its vessel hidden or spawned at the wrong time because
  of the earlier dock. (DOCK-CHAIN-ABSORBED-PARTNER-PID-ONLY)
- **Recovering a vessel in flight no longer pays you twice.** When the recording of a vessel you
  recovered from flight got split in two at commit, a reward earned late in the flight (such as a
  science milestone) could be counted again as recovery money. Recovery now pays only the real
  recovery value.
- **Staging that moves the controls to the dropped stage records both vessels correctly.** When
  the part you control from leaves on the separating stage, the game switches you to that stage;
  your launch recording now keeps following the vessel it started on, the stage gets its own
  recording, and the two stay separate vessels for names and spawns. (VN8 todo)
- **Recovery and rewind no longer depend on a vessel's name.** A vessel renamed after it was
  recorded is still marked Recovered with its funds; rewinds, spawns and the watch camera find it
  by its launch, and another launch with the same name is no longer mistaken for it. A recording
  that splits off or carries on in the background now takes the name of its own vessel, never the
  name of the vessel you are flying (GC-7).
- **Saving during a Re-Fly no longer spawns a copy of the vessel you are flying.** A quicksave
  mid Re-Fly could make Parsek treat the flight as finished and place a real duplicate of the
  vessel next to you, and pieces breaking off that duplicate were counted as part of your Re-Fly
  recording. Neither happens now. (REFLY-FORK-SELF-SPAWN-AFTER-QUICKSAVE)
- **A relaunch of the same craft is no longer mistaken for an older flight of it.** Flying a new
  launch of a craft from the Tracking Station no longer resumes an earlier launch's recording on
  it, and an older launch's vessel no longer counts as alive because the relaunch shares its
  craft. Vessels Parsek spawned and you flew again are still recognised, in older saves too.
  (ADOPTION-STAMP-READ-AS-UNIQUE-SPAWN-PID)
- **A kerbal left floating in orbit now appears beside his ship after a time warp.** When a flight
  ended with a kerbal on EVA in orbit and you warped past its end, the ship appeared on its orbit
  but the kerbal appeared far away on a different orbit. He now appears on his own recorded orbit,
  next to the ship. (GC5-ORBITING-EVA-SPAWN-USES-STALE-SURFACE-POINT)

### Dev

- **Harness: MINE-6 expects the new segment its spawned rover records.** The lane now counts two
  recordings, the mined flight plus the segment the respawned rover opens, and accepts an ISRU
  switch logged a few milliseconds after its own step.
  (MINE-6-PINS-PREDATE-THE-RESUMED-SPAWN-SEGMENT)
- **Automated tests can read a supply route's live state between steps.** A new test command
  lists each route's status, cycle count, loop position and route events, so two new lanes can
  check that a quickload or a stock revert back across a delivery runs the next cycle exactly
  once. (HARNESS-ROUTE-STATE-READBACK-SEAM)
- **Harness: the test command that processes an experiment in a science lab stores real data.**
  It used to put zero data into the lab whenever the results window had not been shown since a
  load, while still using up that experiment's one lab slot. It now opens the results window
  first and refuses before sending when the lab would get nothing; a lab can also be checked
  against a recording's end state. (PARTACTION-LABPROCESS-STORES-ZERO-DATA)
- **Harness: ledger checks can now run on lanes that rewind.** A test can check the career's
  funds, science and reputation after a rewind, the way Parsek shows them: money that later
  flights will spend is held back. Before, lanes that rewind had no ledger check at all. The
  test rewind command also works from the Space Center now. (HARNESS-LEDGER-ORACLE-ROUTES-AND-REWIND)
- **Automated tests can read what is really in a vessel's tanks.** A new test command reads the
  fuel in named vessels and checks that it adds up, so a test can prove fuel moved between docked
  vessels is neither lost nor duplicated. A new test flight uses it to check both vessels' tanks
  after a docked fuel transfer, an undock and two rewinds. (HARNESS-VERBS-FOR-TIMELINE-OPS)
- **Harness: a launch from the editor finishes only once stock has charged for it.** The test
  step waited only for the vessel to appear, so a test that followed at once could reload the
  flight before the rollout cost was taken, and a Hard career lane saw no charge. It is not a
  Parsek money bug. (HC-2-ROLLOUT-CHARGE-NOT-RECORDED)
- **Harness warps end sooner.** The test harness's time warp now stays at its lowest warp rate
  until a few seconds before its target instead of spending the last ~12 s at 1x, and slows
  down without stock's gradual ramp. Two lanes now warp at 50x instead of 10x.
- **CHANGELOG entries are kept to 5 lines.** Every over-long entry, in all versions, was condensed
  to its essentials, and a test now fails on any entry that runs longer.
- **Harness run history survives worktree removal.** Every automated test run now also keeps a
  small copy of its results and logs in one shared folder outside the worktrees, and the flight
  efficiency report reads it, so deleting a worktree no longer loses its run history.
- **Automated tests can rename a vessel the way a player does.** A new test command accepts the
  stock rename dialog for a vessel, and three new test flights check vessel renames end to end:
  staging, quickload, re-fly with Discard, a spawned vessel and a rewind. (GC-7)
- **Automated tests can undock, decouple, pick a control point and revert to launch.** Two new
  test commands press a part's stock menu buttons and stock's Revert to Launch, and vessel renames
  also work from the Tracking Station. Five new test flights check renames across a dock and
  undock, a revert, a Tracking Station rename, an older save and a staging split. (GC-7)
- **Automated tests can name a vessel through a part.** The rename test command can now accept
  the stock part naming dialog, and five new test flights check a re-fly Retry, one rename across
  a docked ship's recordings, part naming, a spawned vessel flown again and a renamed ghost on the
  map. (GC-7)
- **The flight efficiency report counts less false waste.** KSP's own warp slowdown before a
  warp target, MechJeb's settle before a burn and MechJeb's docking approach no longer count as
  time a better warp could save. Real waste such as a capped coast warp still counts.
- **Harness test lanes are checked while the next lane starts.** After a lane's KSP closes, its
  checks run on a private copy of its logs and save while the next lane boots, so a tier spends
  less time between lanes. A lane that needs a retry flies one lane later.
  `PARSEK_HARNESS_SERIAL_VERIFY=1` or `--serial-verify` keeps the old order.
- **A test run whose KSP hangs while starting up is stopped and retried.** If the game stops
  logging before reaching the main menu, the harness ends that attempt within minutes instead of
  waiting 11 minutes, and tries once more.
- **Docking test flights stop as soon as the ship falls out of orbit.** When a rendezvous burn
  drops the ship into the atmosphere, the flight ends at once, naming the burn that caused it,
  instead of falling for several more minutes.
- **Docking test flights never fly a rendezvous burn that would end in the atmosphere.** Such
  a burn now ends the flight before it fires. The second-dock flight also waits to launch until
  the station is where the first docking flight met it.

---

## 0.10.5

### Highlights

- **UI redesign.** Every main Parsek window was redesigned around one shared style (the same
  countdowns, colours, buttons, empty-list wording and column alignment). Logistics gains a Route
  History window; the Career window is gone (its counts live in the Timeline), and so is every way
  to delete a recording or wipe data. On KSP's own screens, anything your timeline has reserved is
  greyed out with a short, dated reason on hover, using KSP's own controls.

### Added

- **A supply route can take in modules you docked to its station after making it.** Routes only
  delivered into the parts a station or depot had when you recorded the supply run, so a module
  docked later got no cargo. Expand the route in Logistics and press `Update parts`: smaller craft
  docked to the origin and each stop then count as its own (other stops, the route's transport and
  anything as big as the station stay out). Undock visiting ships first; greyed while delivering.

- **Parsek now tells you on screen when it starts up broken.** If any of Parsek's game patches
  fails to load (usually another mod or a different KSP version), a message at the main menu says
  how many failed and which features may not work. If Parsek is installed in the wrong place, a
  message says where it was found and how to fix it. Each shows once per game start and never on a
  correct install.
- **Dev: a test command recovers a vessel from its Space Center marker, and a lane uses it.**
  `KscMarkerRecover pid=<pid>` presses Recover on the vessel's Space Center marker;
  `CI-10-chain-tip-ksc-marker-recover-no-respawn` checks a recovered chain-tip lander does not
  come back on the next launch.
- **Dev: the recovery event's flag is named `quick` in code and logs.** The second value of
  stock's vessel-recovered event is stock's "quick" flag (true only for a silent cleanup), not
  "from the Tracking Station"; the parameter and the `quick=` log keys now say so.
- **Dev: a lane for recovering a spawned vessel through kRPC while another vessel is active.**
  A new mission action, `recover_named_vessel`, recovers a named non-active vessel through kRPC;
  `CI-11-chain-tip-krpc-recover-no-respawn` checks a chain's final vessel, spawned by Real Spawn
  Control and recovered this way, is not spawned again.
- **Dev: KSP.log now records when the crash screen and the recovery summary open and close.**
  Parsek writes one `[PostFlightDialog]` line when stock's flight results dialog or its recovery
  summary opens and one when it closes, with how long it stayed on screen. Logging only.
- **Dev: a lane for spawning a ghost chain's final vessel through Real Spawn Control.**
  `CI-8-chain-tip-original-pid` (flown green 2026-10-03, nightly) reads a ghost chain's
  vessel id, presses the chain's Real Spawn Control button, and requires the vessel that
  appears to carry that same id, with exactly one copy of it in the saved game. It reuses
  the `chain-tip-recovery` test save of the recovery lane.
- **Dev: a test command recovers a vessel from the Tracking Station.**
  `TrackingStationRecover pid=<pid>` enters the Tracking Station, selects the vessel, presses
  stock's Recover and confirms it, closes the recovery summary and returns to the Space Center.
- **Dev: lanes for a Hard career that earns and spends, and for a zero-funds career.**
  `HC-2-hard-career-earn-spend` flies a science hop on a Hard-preset copy of L3's save and checks
  rewards scale by 0.6, the ledger matches the game with no correction, and a rewind restores it.
  `ZF-1-zero-funds-career` starts at 0 funds and checks a recovery, a launch and a refused hire.
  Both launch `Settings Probe`, a new one-part shared craft.
- **Dev: a lane for recovering a ghost chain's final vessel, and the duplicate it found.**
  `CI-6-chain-tip-recover-no-respawn` brings a chain's last vessel in through Real Spawn Control,
  switches to it, recovers it and launches again: the recovered vessel came back. Filed as
  CHAIN-TIP-RECOVER-AFTER-SWITCH-RESPAWNS-DUPLICATE; the lane is an expected failure until fixed.
- **Dev: CA-1's "upper chute never armed" check now reads the real chute.** It used to trust the
  mission's own record; it now watches the upper stage's parachute through the descent and fails
  if it arms or opens, or if there is no reading at all. A CA-1 re-read flight is owed.
- **Dev: the mutation checker now proves the mission checks and forbidden log tokens red.**
  `mutation_check.py --mission-only` replays archived mission results with telemetry removed and
  outcome steps failed; `--forbidden-only` plants a line each forbidden log token matches. The
  first sweep found one vacuous mission check (on CA-1) and a `kx_rewind_watch` defect.
  Report-only.
- **Dev: the mutation checker now proves the ledger checks red when the career numbers drift.**
  `mutation_check.py --ledger-only` replays the ledger oracle over archived runs with each checked
  value pushed past its tolerance and reports any check that stays green. The first sweep found
  none vacuous. Report-only.
- **Dev: the mutation checker now edits archived saves to prove the save-structure checks read
  what they claim.** `mutation_check.py --save-only` removes, clones and rewrites save content
  until every armed save-structure window should fail and reports any that still passes. The
  first sweep found none vacuous. Report-only.
- **Dev: a flight-efficiency analyzer for harness runs.** `harness/tools/flight_efficiency.py`
  reads finished runs and reports where the wall time went (1x idle by cause, under-used rails
  warp, burns, harness overhead), with an estimated recoverable figure and the setting behind it.
  It knows the mission warp policy and reports intended 1x time as by design. Measuring only:
  about 39% of the 2026-10-01 nightly mission wall time was idle at 1x.
- **Dev: the b5 coast can warp natively closer to an SOI boundary and a correction trigger.**
  Two new `missionParams` keys, `soiNativeLeadSeconds` and `triggerNativeLeadSeconds`, both off by
  default. B26 and B22 opt in and were re-flown with unchanged outcomes and shorter coasts (B26
  mission 707 s -> 596 s).
- **Dev: the b5 park round-out can skip MechJeb's 1x node wait.** A new `missionParams` key,
  `circularizeNodeWaitWarp` (off by default), rails-warps to just before the circularize node
  before handing it to MechJeb. B22 opts in; its mission went from 2,767 s to 2,156 s.
- **Timeline rows explain themselves on hover.** Hovering a row's description now explains it in
  the window's bottom help line: a future row names the stock control it holds and until when
  (`Holds Research in R&D until Y1, D06, 14:05.`), contract and launch rows name their details,
  crew and outcome, and a greyed row says why it did not count.
- **Dev: harness missions detect a stage separation by the active vessel part count too.**
  A split that coincided with stock removing launch-clamp debris lowered the vessel count, so
  `BDOCK-1-station-interceptor` saw no separation. Missions now also accept the active vessel
  losing parts. Not yet re-flown.
- **Dev: a game-settings test axis.** A spec may declare `[runtime] kspSettings` to patch stock
  settings into the instance's `settings.cfg` for its own run and restore them afterwards. New
  lanes: `VB-1-ghost-vessel-budget` (ghosts never cause a real vessel to be dropped under the
  stock vessel budget) and `HC-1-hard-career-ledger` on the first Hard-preset career fixture.
- **Dev: the automated tests can press Stash, and a lane re-flies a stashed slot whose flight went
  EVA.** A new test command, `StashSlot`, presses the Recordings table's Stash button.
  `RF-20-stashed-eva-slot-refly` stashes a crewed stage whose kerbal went EVA, re-flies and merges
  it, and checks the merge replaces the old flight including the EVA.
- **Dev: a lane for the refused recovery XP row.** `L7-career-idless-same-name-xp-refusal`
  recovers a craft over two older same-name recordings with no launch identity and checks the
  kerbal XP row is refused as ambiguous while funds and science still credit the later one.
- **Dev: a lane for rewinding a relaunch of a craft.** `RR-1-relaunch-rewind-keeps-earlier-launch` (flown green 2026-10-03) relaunches the stock Kerbal X on `kerbin-splashdown-recorded`, whose earlier Kerbal X capsule is still landed, commits, rewinds that flight and checks the rewind keeps the earlier capsule while removing the relaunched vessel.

- **Dev: two lanes for the crew inventory restore at spawn.** `H72-kerbal-inventory-spawn` runs
  the `KerbalInventorySpawn` category on the pad craft's Jeb, and
  `EVA-7-crew-inventory-spawn-after-rewind` checks that after a rewind Jeb spawns with his
  recorded inventory, restored exactly once.
- **Dev: two lanes for the Re-Fly exit on the Hard preset.** `RF-16-hard-preset-refly-exit-merge`
  and `RF-17-hard-preset-refly-exit-discard` run a re-fly on a Hard-preset save with no revert and
  no quickload, and leave through the scene-exit merge dialog, committing or discarding.
- **Dev: H22 no longer fails on a save landing inside the mission-reveal test.** The in-game `MissionRevealInGameTests` built trajectory points with no body name; a stock save that landed while the test held its synthetic trees made the binary sidecar writer throw and log four errors. The points now carry a body name and the test removes any sidecars that save wrote. Test-only; no player-visible change.
- **Dev: a lane for auto-hire after a rewound hire.** `AH-1-auto-hire-reserved-applicant` turns on
  Auto-Hire Crews with the first applicant reserved by a committed future hire and checks stock's
  crew fill passes over that applicant, then restores everything.
- **Dev: lanes for the per-recording loop cap and the rewind read-back check.**
  `OC-1-overlap-cap-per-recording` checks a fast loop is held to 20 copies. `RB-1` and `RB-2` fly
  a recovery and then a Re-Fly that brings the vessel back; RB-1 found the recovery money was not
  taken back (REFLY-RESURRECTED-RECOVERY-STAYS-BANKED, since fixed).
- **Dev: the automated tests now gate on 38 more save-structure checks.** Report-only checks on
  the saved game now fail a run when they drift, wherever a recent run read them correctly. RVR-8
  found lost supply-route cargo (see Fixed).
- **Dev: every declared save-structure check now gates the automated tests.** The last 19
  report-only checks were read correctly and shown to fail when moved; all 200 now gate. V3C and
  B17 expect one more recording, because a flight committed in flight is now optimized at once.
- **Dev: four more ascent missions expect the extra recording from the atmosphere-exit split.**
  B7, B11, B12 and B15 now expect 9 recordings instead of 8; GS-8, B4, B13 and B14 were re-pinned
  for more than one extra.
- **Dev: 15 more save-structure checks now gate the automated tests.** GS-1, GS-2, GS-3, GS-7,
  GS-9, V3F, V3R, RF-1, RF-4, RF-9 and CL-3 each had a report-only check read correctly and shown
  to fail when moved. RF-1, RF-4, RF-9, CL-3 and CL-4 got lane fixes first.
- **Dev: lanes for every remaining stock-screen block, and the EVA block for a held kerbal.**
  `KB-4-ksc-click-blocks-remaining` presses every remaining blocked stock control and checks each
  is refused with the same text its greyed control shows and nothing changes.
  `KB-5-flight-eva-block-held-kerbal` checks a kerbal held by a committed flight cannot EVA.
- **Dev: a lane for the tech, upgrade, hire and contract-accept blocks after a rewind.**
  `KB-3-ksc-click-blocks-after-rewind` checks each of the four stock controls is greyed with the
  timeline explanation, that pressing it is refused with the same text, and nothing changes.
- **Dev: a lane for the facility repair block after a rewind.**
  `KB-2-ksc-repair-block-after-rewind` (never flown) checks the Tracking Station menu greys Repair
  with its explanation and that a repair through the menu's own call is refused.
- **Automated testing: the coverage-wave rulings are confirmed, and the RemoteTech cell is
  retired.** Ghost relays under RemoteTech are not planned, so D17 `remotetech-commnet` is
  retired. The non-Kerbin atmosphere cell moves to a new lane replaying a descent through Duna's
  atmosphere. Coverage 244 of 246.
- **Ghost relays and control points now count for CommNet during the ghost window.** A ghost
  replaying a committed recording now acts in CommNet as the vessel it replays, until that vessel
  spawns: its relays carry signal, and a crewed probe control point gives probes control. Antenna
  power, deployment and planet blocking follow the recording; loop replays carry no signal. Works
  in flight, map view and the Tracking Station; nothing changes with CommNet off or replaced.

- **Automated testing: two new ghost CommNet lanes, both passing.**
  `CN-2-ghost-commnet-live-probe` checks ghost relays and control from a real probe behind Duna,
  and `CN-3-ghost-commnet-timeline-warp` warps across a recorded antenna deploy, a destruction and
  a recording end, checking each relay starts and stops on time.

- **Automated testing: a lane checks that losing the vessel you fly does not end a mission while
  another vessel of it survives.** `CA-1-commit-abort-booster-live` crashes the upper stage while
  the booster still descends under its own parachutes, and checks Parsek skips the wrap-up and
  commits only later. Coverage 242 -> 243 of 247.

- **Automated testing: a lane checks that an interrupted file save never loses the previous
  file.** `ST-4-safe-write-crash-after-temp` stops a trajectory save right after its temporary
  copy is written and checks the file on disk is unchanged and the recording reloads in full.
  Coverage 238 -> 239 of 247.
- **Automated testing: a lane checks that a background-recorded vessel is claimed for a ghost
  chain by its own part event.** `CI-5-background-event-claim` uses a new `background-claim`
  preset. Coverage 237 -> 238 of 247.
- **Automated testing: a lane checks that a replayed ghost keeps its recorded attitude.** With
  ghost render tracing on, each ghost frame logs how far its drawn orientation is from the
  recorded one. `AP-1-minmus-attitude-residual` requires under 0.05 degrees on every frame.
  Coverage 236 -> 237 of 247.
- **Automated testing: replayed ghosts are now checked for engine flames defined in a part's
  EFFECTS node, and for cargo-bay doors that open and close.** A ghost engine logs where its flame
  effects came from when it ignites; GS-6 requires it for its Ant. `BAY-1-runway-cargo-bays`
  requires the replayed Mallard's bay doors to open and close.
- **Automated testing: three new lanes for Real Spawn Control, drilled-cargo routes and Making
  History launch sites.** `RSC-1` presses "Warp to Spawn" (via a new `UiAction op=warp`), `HV-1`
  runs the Logistics tests with a synthetic drill mission, and `MC-4` launches from the Making
  History Desert pad. Coverage 231 -> 234 of 247.
- **Automated testing: ghosts are checked under physics warp, and snapshot files for their
  compressed format.** The test warp command can hold physics warp for a whole span;
  `V7W-minmus-physics-warp` replays the Minmus loop under it. `ST-3-snapshot-sidecars-bdock`
  checks every snapshot file is compressed and reads back, and a shared ghost snapshot writes no
  file.
- **Automated testing: a lane walks into the Spaceplane Hangar and launches, with committed
  ghosts replaying.** New seam verbs `GoToEditor` and `LaunchFromEditor` reach the editor the way
  a player does. `SE-1-editor-round-trip` checks committed recordings survive the scene changes
  and the new flight commits as its own tree.
- **Automated testing: Breaking Ground clusters built the way a player builds them, in three
  lanes.** New seam actions take parts from the capsule's inventory and walk the kerbal to each
  spot. `EVA-8` places and re-places a four-part cluster, `EVA-9` rewinds one in flight and
  `EVA-10` does the same on the Mun, checking every part comes back.
- **Automated testing: a ground part left behind on EVA comes back after a rewind, in a lane.**
  Jebediah places a seismometer far from the Space Center and leaves it; after a rewind the lane
  checks the Space Center brings the seismometer back as a real vessel, and Jebediah with it. It
  found the kerbal half of that broken (fixed below).
- **Automated testing: an EVA kerbal places and picks up a Breaking Ground seismometer in a
  lane.** `EVA-5-ground-science-place-pickup` places, picks up, boards, commits and replays. It
  found that the placed part never shows on replay, and is marked expected-to-fail on it.

- **Dev: the GUI mirror shows stock KSP screens as photographs, with Parsek's decorations beside
  them.** Stock-screen captures are listed under `Stock screens` and shown as taken, with a panel
  of what Parsek decorated on that screen, read from the run's log; a mark without its block is
  highlighted (`harness/tools/gui_mirror.py`).
- **Automated testing: the Missions tab's leg trim and Clone button are driven by a lane.**
  `MS-1-mission-leg-trim-clone` unticks one interval of a vessel and clones the mission, using new
  `leg:` and `clone` seam ops. Coverage 225 -> 227 of 247.
- **Automated testing: two lanes check the Timeline against the ledger and three storage formats
  on live saves.** `ST-1-storage-timeline-ingame` checks every ledger action is exactly one
  Timeline row and checks the storage formats; `ST-2-rewind-point-quicksave` checks a
  rewind-point quicksave is written, loads, and leaves no temporary file.
- **Automated testing: a GUI census lane photographs Parsek's annotations on the stock KSP
  screens.** `GUI-28-census-stock-screens` photographs each greyed control and tooltip on R&D, the
  Astronaut Complex, Mission Control, Administration and others, on a new `stock-screen-census`
  fixture, using a new `StockScreen` test command.
- **Automated testing: nine more behaviours are gated by lanes that already show them, and three
  registry cells that named nothing are retired.** Existing lanes now require the log lines that
  prove behaviours such as the in-flight crew swap. Retired: the proximity offset, crew auto-hire
  and the bare "situation" axis. Coverage 219 of 247.
- **Automated testing: five more coverage cells claimed off logs existing lanes already print.**
  B4, GS-12, V15T, V18T and V25M now require lines they already printed. Coverage 205 -> 210 of
  250.
- **Dev: the GUI mirror says when a shown capture is not current.** A superseded, retired, old-layout or no-hover capture opened from a link or as a Compare BEFORE now carries a banner naming the run that is current, with a button to show it (`harness/tools/gui_mirror.py`).
- **Automated testing: a lane loops a recorded mission and watches its copies relaunch, overlap
  and expire.** `GS-12-kerbalx-loop-cycles` loops the whole mission one copy at a time, on the
  Auto period and at a period the 20-copy cap stretches, and finds exactly one real vessel left.
- **Automated testing: the GUI census photographs at 1920x1080.** A scenario can now ask
  for a larger game window (`screenResolution` under `[runtime]`), and every GUI census
  lane does, so the Missions, Logistics and taller Settings windows are no longer cut off
  at the old 1280x720 edge. The size is set for that run only and put back afterwards;
  every other lane keeps 1280x720.
- **Dev: the GUI mirror draws a label-styled button as plain text.** The Career row names (links to the Timeline) are label-styled buttons that KSP draws with no outline or bevel; the mirror drew them boxed (`harness/tools/gui_mirror.py`).
- **Automated testing: the test seam can activate and cancel a stock strategy, and the GUI
  census photographs a Strategies tab with a row in it.** `KscAction` gains `activate-strategy`
  and `deactivate-strategy`, which make the Administration building's own calls.
  `GUI-5-census-career-ksc` now photographs an active strategy.
- **Automated testing: a report-only mutation checker asks whether each lane's checks would
  catch a real break.** `harness/tools/mutation_check.py` replays archived runs with their logs
  and saves altered and lists each change the checks still pass. No game is launched.
- **Automated testing: loop playback now logs when an overlapping ghost copy disappears and
  when a ghost starts a new loop cycle.** With ghost render tracing on, these write `overlap
  expired` and `LoopCycle` lines, which the ghost-lifecycle check can now count.
- **Automated testing: two loop-playback cells are claimed from existing lanes, and two cells
  are redefined to match the ghost engine.** `V8F-eve-loop-faithful` and `V6M-mun-player-loop`
  now require the lines that prove them.
- **Dev: the GUI mirror's rail no longer lists states drawn with a window's old layout.** A
  per-window layout-epoch table marks captures taken before a re-layout as old layout; they stay
  available for Compare (`LAYOUT_EPOCHS`, `harness/tools/gui_mirror.py`).
- **Dev: the GUI mirror's rail lists current states only.** A capture drawn while its window still had a tab it no longer has is marked `outdated` (old layout) and treated like a superseded or retired capture; the rail no longer lists any of those, nor never-captured states, and the "show N hidden" link is gone. Old captures stay available as Compare's BEFORE pictures (`harness/tools/gui_mirror.py`).
- **Dev: the GUI mirror stops drawing removed tabs on new captures.** A tab whose every capture
  is superseded or retired is dropped from the tab bars of later captures.
- **Automated testing: a lane undocks a recorded pair and docks it back together.**
  `SD-1-same-tree-redock` re-docks the halves with MechJeb and checks the dock's two parents are
  both recordings of the one flight. It found the one-parent dock defect listed under Fixed.
- **Automated testing: a lane takes a Rewind-to-Launch in the middle of a Re-Fly.**
  `RF-15-rtl-cancels-live-refly` checks the rewind ends the Re-Fly at once with no dialog, the
  rewind point survives, and the next load has nothing left to clean up.
- **Automated testing: a lane re-flies a stage after a Rewind-to-Launch and quickloads in the
  middle of it.** `RF-14-rtl-refly-load-sweep` checks the load keeps the re-fly session alive and
  nothing is left behind after the merge. No problems found.
- **Timeline: a Career view with contract, strategy, facility, milestone and tech filters, and a
  three-row filter area.** The rows hold the views, the view's own filters (one button per career
  category under Career) and the time range, where exactly one preset is lit so the range in
  force is always on screen. Career remembers the last category; Science games show only
  Facilities, Milestones and Tech, and Sandbox has no Career button.
- **Automated testing: recordings now replay around Tylo, Bop and Pol.** Three new flights
  capture into orbit at each moon, and three replay lanes (`V28M`, `V29M`, `V30M`) check the
  ghost's map orbit is drawn around the right moon. Every Jool moon is now covered. Test-side only.
- **Automated testing: a lane checks two spawn-safety guards on a real spawn.**
  `SS-1-spawn-safety-corrections` checks a landed recording saved as "flying" spawns as landed,
  and an orbit dipping into the atmosphere margin is held and then refused. Test-side only.
- **Automated testing: a lane watches a ghost wait past its end for a blocked spawn.**
  `EX-2-single-point-held-ghost` checks a one-point recording blocked at its end keeps its ghost
  for the 5 second retry window and then removes it without a vessel.
- **Automated testing: a lane replays a loop anchored to a live vessel.**
  `RL-1-relative-loop-live-anchor` checks the ghost is placed from the live rover's position. It
  found two problems with loops anchored to the flown vessel; nothing sets such an anchor today,
  so both are filed rather than fixed.
- **Automated testing: two lanes cover what happens to dropped boosters.**
  `GS-10-kerbalx-debris-ttl` checks booster recordings end when their 60 second debris timer runs
  out, and `GS-11-kerbalx-debris-promotion` checks switching to a dropped booster makes its
  recording the active one. Two small problems were noted for later.
- **Automated testing: a lane collapses and repairs a Space Center building.**
  `KB-1-ksc-building-repair-ledger` destroys and repairs the Tracking Station dish with reloads
  between, and checks the ledger holds one destruction and one repair costing what stock took.
  The test command channel gains `demolish-building` and `repair-facility`.
- **Automated testing: a second-dock mission for the ghost-chain harvest.** The new mission
  `bdock_second_dock` docks a third Kerbal X to the recorded station. Its save became the test
  save `bdock-second-dock-recorded`; its first flights found a launch-recording defect (fixed).
- **Automated testing: a lane proves one ghost chain can join two separate flights.**
  `CI-4-cross-tree-chain-pooled` rewinds the second-dock save to before the second docking
  and reads the ghost chains back: the station is claimed by one chain whose two links come
  from the two flights that docked to it, and the station turns into a ghost as expected.
- **Automated testing: a lane watches a flight that ends on the launch pad retire.**
  `EX-1-ghost-extension-past-endut` checks a pad flight is retired at its end: no vessel, no ghost
  hold, no retries. It no longer counts for the ghost-extension coverage cell.
- **Automated testing: a lane proves a looped recording leaves exactly one real vessel.**
  `LF-1-loop-first-run-real` rewinds a recorded rover, lets it come back once, then loops the
  mission three times, and checks the spawned vessel keeps its id and the save holds one copy.
- **Automated testing: a lane rewinds a mission while its loop is on.**
  `LF-2-loop-armed-rewind-first-run-real` arms the loop, then rewinds twice and checks the first
  run's ghost is drawn and its vessel comes back exactly once. Before the fix it ended with no
  vessel at all.
- **Automated testing: the command seam can read back the flight scene's ghost chains.**
  `ListHandles kind=chains` lists each derived chain with a stable digest, so a lane can compare
  chains across a save and reload. `CI-3-chain-rederive-readback` proves chains are re-derived
  after a quicksave round trip. No game behavior changed outside the automation seam.
- **Automated testing: two more ghost-chain coverage cells are claimed on an existing lane.**
  `V26T-interbody-route-ts-arrival` now requires the lines for intermediate-link spawn suppression
  and chains terminated by destruction. Harness-only.
- **Automated testing: a re-fly host whose merge splits the original recording, and its lanes.**
  `RF-13H-crewed-crash-refly-host` records the host save. `RF-13-refly-split-crew-survives-reload`
  re-flies the crew to orbit, merges and reloads, and `RF-13R-split-merge-cold-reload` checks in a
  fresh game process that the crew stay alive. The orbit-insert mission gained a two-burn program.
- **Automated testing: RF-12S proves the re-fly crew-recovery fix end to end.** The lane
  re-flies a recorded crewed flight's upper stack to orbit, merges and reloads, and checks the
  crew who died on the original flight come back. Armed on the save's tombstone count.

- **Automated testing: provisioning shares one artifact cache across worktrees.** The
  provisioner now looks each pinned zip up by sha256 in `automation/.artifact-cache/` before
  downloading, so a rotted upstream URL no longer breaks a fresh worktree.
  `provision.py --seed-cache-from <dir>` fills it with no network.

- **Tests: the audit's Low T2 (duplicate) and T6 (organization) registers are closed.** 175
  duplicate test cells are removed after review; cells with unique assertions were kept or merged
  into their twins. Injectors and triage tools now report as skipped when their save is absent.
  No production behavior changed.

- **Tests: recording-metadata round-trips now run through the codec that saved games use.**
  Cells that used a test-only save/load copy now use the production codec, and the copy is
  deleted. It found one codec gap, filed as LOOP-TIME-UNIT-NOT-PERSISTED. No production behavior
  changed.
- **Tests: two Low T1 cells from the unit-test quality audit now observe production decisions.**
  Baseline keys compare separate findings with numeric drift and distinguish different rules,
  rather than comparing a function call with itself. Rewind cleanup tests null and empty RP
  identifiers independently against matching orphans, so removing the early return fails both
  cases. No production behavior changed.
- **Tests: sixteen vacuous cells from the audit's Low T1 register, the last Low T1 slice, now
  either reach the production line their name claims or are gone.** Ten were strengthened, seven
  cells were deleted in favour of twins, and one was a wrong premise. A few steps moved into
  testable methods without a behavior change.
- **Tests: sixteen more cells from the audit's Low T1 (vacuous) register now either let the
  production term they name decide the verdict or are gone.** Twelve were strengthened and four
  deleted in favour of a named twin. No behavior, log text or anything a player sees changes.
- **Automated testing: the raw-Unity-exception scan reads the stack under each exception.**
  Results now count exceptions with a Parsek frame on their stack and those after quit, and a
  spec can arm `maxParsekFrames`. GS-4, W1, V15T, V18T and V26T arm it at 0. Harness-only.
- **Automated testing: the Parsek-frame count is split into throw site and caller.** Results
  now record `parsekThrowSite` and `parsekCaller`, and a spec can arm `maxParsekThrowSite`; V23M
  and RF-11 arm it at 0. Harness-only.

- **Dev: the GUI mirror's rail reads in tab order, names tabs by their newest capture, and
  retires states a lane stopped producing.** Rail rows are grouped by tab in tab-bar order, tab
  names come from the newest capture, and a capture a newer passing run no longer contains is
  retired like a superseded one (`harness/tools/gui_mirror.py`).
- **Dev: the GUI mirror is simplified to explore, choose, note, export.** The top bar, header,
  notes box and rail are pared down, the address bar keeps the selected window and capture, and
  a Notes panel lists, copies and clears saved notes. Storage keys and the export schema are
  unchanged (`harness/tools/gui_mirror.py`).
- **Automated testing: the optimizer's boundary-seam rule now has a deterministic live
  witness.** A new `Optimizer` in-game cell checks a recording is never split at a boundary seam,
  and `LT-2-long-tail-spacecenter` gates the D3 `boundary-seam` cell on it. Every `Optimizer`
  cell now restores the store's log suppression.

- **Dev: the GUI mirror sizes an auto-fitted window by its content, not by the rect the seam
  applied.** The main window was drawn with a stale height, leaving an empty panel under Close in
  Basic mode (`harness/tools/gui_mirror.py`).
- **Automated testing: the GUI census photographs the Missions window's fold states.**
  `GUI-1-census-ksc` gains six captures showing both tabs collapsed and fully expanded, a chain
  block expanded and an `Events (N)` digest open. Spec-only; no product code changed.

- **Automated testing: the GUI state gallery, phase 1 - a window can now be handed MOCKED DATA
  while the real IMGUI draw code computes every rect and every string.** A new automation-only
  op, `UiAction op=mock`, swaps one window's view model for a synthetic one so a capture can show
  states no save reaches. Nothing injected can reach a save, the op is inert in player builds,
  and nothing has flown yet. Design: `docs/dev/design-gui-state-gallery.md`.

- **Automated testing: the harvest cap no longer silently drops most of a capture-heavy run.**
  The screenshot caps go from 64 files to 1024 and from 256 MB to 768 MB; the old count cap kept
  at most 32 states.

- **Automated testing: the GUI mirror can now run the owner's review loop.** Mocked captures are
  badged `MOCKED DATA` and pair only with mocked ones in Compare; each state carries a note and a
  keep / change / unsure verdict that exports and imports as JSON or markdown; `#win=<token>`
  opens one window at a time; and superseded, hover-less and mislabelled captures retire from
  the coverage counts mechanically (`harness/tools/gui_mirror.py`).

- **Automated testing: four census lanes that photograph the window states only a click could
  write.** GUI-24..GUI-27 drive already-shipped seam ops to capture Timeline filters, Missions
  sort and rename states, Logistics modals and a running test batch; all four flew green. They
  found one product issue, filed: a route name's `->` arrow renders as a missing-glyph box in the
  uGUI route confirms.

- **Automated testing: the GUI census can now photograph the product failing, refusing and
  being authored, not only resting.** Eleven new operator-tier lanes (GUI-13..GUI-23) and three
  amended ones capture states such as Logistics holds and candidates, an armed Missions loop and
  greyed Settings controls, using only seam verbs that already shipped. All thirteen flew green.
- **Automated testing: the Timeline's grey `!IsEffective` row is neither a supersede's trace nor a
  tombstone's.** The census lane authored to photograph one found nothing grey on its first
  flight: the grey row only marks a duplicate contract completion or milestone, which no census
  fixture has. The finding is filed; the lane keeps its other Timeline captures in flight.
- **Automated testing: four census captures were stale against HEAD and are re-shot by
  re-flying their lane.** The Settings, Career milestones and Kerbals captures showed labels and
  layouts the current code no longer draws. Re-flying is the whole fix; the Basic Settings
  capture is also resized to the height a player gets.
- **Automated testing: two dead draw branches and eight unreachable window states are now filed
  with the source gate that makes each one so** (todo `GUI-STATE-COVERAGE-RESIDUE-2026-09-21`).
  For example, Real Spawn Control's `No nearby craft to spawn.` can never show, because the
  window closes itself when there are no candidates.
- **Automated testing: five new automation-only seam surfaces for the GUI census, plus the
  selected tab in the GUI-tree dump.** `UiAction` gains `op=state`, `op=sort`, `op=select` and
  `op=edit`, plus more `op=raise` and `op=run` forms and new `RouteCommand` actions, all inert
  unless the seam is armed. Six of them write state a save keeps, so lanes using them run on a
  throwaway copy. A held verb behind an `await=false` batch no longer times out.

- **Tooling: the GUI mirror's rendering is now measured against the game frame instead of
  judged by eye.** `harness/tools/gui_mirror_fidelity.py` opens the mirror page in a headless
  browser and compares it with the census PNG for text position, fill colour and missing ink.
  Outputs stay out of the repository. No player-visible change.

- **Tooling: seven classes of difference between the GUI mirror and the game, found by that
  instrument and fixed by class.** Disabled controls, outlines, box text alignment, button-style
  toggles, slider handles, scroll views and toggle ticks now match the game far more closely
  (`docs/dev/design-gui-mirror.md` section 11). No player-visible change.

- **Tooling: the review of that work found one fix had moved the page away from the game.** The
  slider handle used a typed colour; its colours are now sampled from each capture and sliders
  get their own error metric. Four more review fixes cover a doubled scroll bar, a 320 MB temp
  folder leak, a halted batch exiting 0 and typed UI text. No player-visible change.

- **Tests: the last fourteen priority-2 coverage rows from the unit-test quality audit are
  closed, and the priority-2 register with them.** Thirteen new cells landed, four of them
  behind small production seams that leave the live path unchanged. One untested edge in the
  safe-write path is filed. No player-visible change.


- **Automated testing: both in-game test runner windows are now photographed in their real
  states.** New automation-only seam ops reach the Ctrl+Shift+T runner window, fold its
  categories and run a category through a window's own runner, so results captures are honest.
  The new lane passed on its first run. Player-facing behaviour is unchanged.

- **Developer tooling: the GUI census now produces a page that BEHAVES like Parsek's GUI.**
  `harness/tools/gui_mirror.py` turns census artifacts into one HTML file laid out from the
  captured control rects, with colours measured from the PNGs and clickable tabs and folds. No
  window text is written into the generator, so the page cannot drift from the game; a Compare
  view pairs earlier and later captures. The page is not committed.

- **Automated testing: the GUI census can finally photograph a modal, and six of the 21 Parsek
  dialogs now have a picture.** New seam ops `UiAction op=raise` and `op=dismiss` open one
  dialog through its own spawn site and take it down without pressing anything that changes the
  save. `GUI-10-census-dialogs` photographs six modals. Player-facing behaviour is unchanged.

- **Automated testing: `UiAction op=pointer` can now take the game window's foreground and send
  a real mouse-move event.** Both new options were flown and neither made IMGUI paint a hover;
  the measurement is filed under `GUI-CENSUS-POINTER-LANDS-BUT-HOVER-DOES-NOT-PAINT`.

- **Automated testing: the manual Gloops recorder can be driven without a mouse.** New seam verbs
  `GloopsStart` and `GloopsStop` called the window's own button methods, and two scenarios flew.
  Removed again in this release with the recorder itself (see Changed).

- **Developer tooling: the source tree now has a module dependency map with four ways to look
  at it, and a boundary check that reports without failing anything.** `scripts/arch/archview.py`
  groups files into modules and generates a graph, a matrix, an explorer, a type ladder and an
  atlas, with cycle, placement and change-history reports. The checker always exits 0; the views
  are gitignored and regenerated on demand. No player-visible behavior changes.

### Changed

- **Launches no longer get a separate few-second pad recording.** A flight that sat on a launch
  pad or runway for 5 seconds or more before lifting off had that pad time cut off as its own
  short "surface" recording, so two identical launches could split differently. The time on the
  launch site now always stays with the flight; landings and every other phase split as before,
  and recordings already split keep their pad segment.
- **Dev: harness runs spend less time outside the mission.** The seam is polled faster right
  after each command, the test assembly the verifiers run is built once per selection instead of
  twice per run (a failed build refuses the selection as `INVALID(tooling-build)`), and log
  validation runs beside the recording analyzer. Verdicts are unchanged.
- **Dev: the harness no longer retries a run that failed on a definite seam error.** A step that
  answered `ERROR` or `REJECTED` with a reason from a closed set is not flown again, since the
  retry would repeat it; the result JSON carries `retrySkipped`. Timeouts and other faults still
  retry once.
- **Dev: two test-command step budgets are shorter, so a failing harness step gives up
  sooner.** `EvaGroundScience` and `AnswerMergeDialog` now time out after 60 s instead of 120 s;
  no successful step on record took more than 7.2 s.
- **The Gloops recorder is gone from Parsek.** Its button was already removed in 0.10.4; now the
  recorder, its window and its "Gloops - Ghosts Only" group handling are deleted too, to be built
  anew later. No Gloops take ever survived a game restart, so nothing is lost (the 0.10.4 note
  that they "still load" was wrong), and a group named `Gloops - Ghosts Only` is now an ordinary
  group. Its test commands and lanes are retired.
- **A new supply route is named after the mission it repeats.** Creating a route from a
  Candidates row names it after its mission (`Duna Supply 1`) instead of `Route: KSC -> Duna`; a
  taken name gets the first free number, `Duna Supply 1 [2]`. The Candidates row shows the name
  Create will give. Existing routes keep their names.
- **The notes Parsek adds to KSP's own screens read the same way everywhere.** Dates use one
  form (`- Accepted on Y1, D03`), every block reason is in KSP's own orange, a greyed kerbal in
  the VAB / SPH crew dialog shows why in place of his trait, and a refused dismissal names the
  flight and the date. No KSP screen text names the mod any more.
- **Timeline: no Archived button, and no empty filter row.** The `Archived` button is gone:
  archiving happens only in the recordings list, and the Timeline never lists an archived
  flight's rows. Under Rewind/FF and Re-Fly the empty line above the time-range row is gone.
- **Real Spawn Control is redesigned: a Status word per craft, one Warp button, the exact spawn
  date, and only craft close enough to spawn.** Each row shows a countdown, the spawn date and one
  Status word (`Ready`, `Leaves`, `Leaving`, `Passed`, `Too fast`) with its reason on hover, and
  one `Warp` button whose hover says where it goes. Craft beyond the 250 m spawn radius are no
  longer listed, and most columns sort.
- **Parsek's windows now share one style for countdowns, "Go to", colours and empty lists.**
  Every countdown reads the Missions way (`T- 2d 4h`, in amber), every `Go to` button and row
  button matches the Missions windows, near-duplicate colours come from one shared palette, and
  empty lists read one grey sentence in every window (`No recordings yet.`). In Basic, a mission
  a supply route drives reads `Run by route`.

- **The group pickers and the round-trip link picker now look like the main windows.** Manage
  Groups, Set Parent Group and Link round-trip partner use the Recordings tab's table style
  under a heading that says what the choice is for, and open fully on screen next to the button
  that opened them (they used to open shrunk into the top-left corner). Behaviour is unchanged.

- **Logistics window redesign (Model 1).** Active Routes, Paused Routes and Candidates get
  foldable title bars with counts. Each route row reads its from/to line, what each run
  delivers, how often, an amber next-run countdown and one Status word with a short reason, with
  Activate / Pause, Send, Go to and Log buttons. Log opens a new Route History window that
  replaces the old route logs. Player text says "run" and "flight"; Basic hides advanced controls.
- **The Route History shows held runs, and reads cargo amount first.** A held run gets one dated
  row with its reason (`Held: origin is short 108.8 LiquidFuel`), written when a hold starts or
  its reason changes and removed by a rewind like any route row. Every cargo row reads amount
  first (`Delivered 150.0 LiquidFuel`). Holds from before this build are not in the history.
- **Logistics: a violet Paused Routes bar and aligned steppers.** The Paused Routes section's
  accent bar is soft violet instead of grey, so it no longer reads as a divider. In a route's
  Advanced details the Every and Priority steppers line up: both labels, both value cells and
  both pairs of - / + buttons share one column each, whatever the values read, and the two
  rows are the same height.
- **Logistics: candidates on the route grid, near misses grouped by reason, part titles,
  pickups, and cargo amount first.** Candidates read like the route tables, missions that cannot
  become routes are grouped one line per reason, stored parts are named by their title, a
  pickup route says what it picks up instead of "(nothing)", and every cargo amount reads amount
  first. The create dialog names its ends instead of raw coordinates.

- **Dev: the BDOCK rendezvous waits are rails-warped.** MechJeb idled about 600 s at 1x before
  each rendezvous burn; the BDOCK mission now rails-warps to 120 s before the burn itself, never
  with the target inside 5 km. The rendezvous gate now uses MechJeb's own completion test instead
  of a stricter 100 m.
- **Dev: harness missions warp through their idle 1x waits.** Burns stay at 1x, but capture node
  waits, airless landing coasts and physics dwells are now warped (operator ruling 2026-10-01,
  `harness/README.md` "The mission warp policy"). Wall time per run dropped sharply (B13
  2815 -> 1254 s) with no mission outcome changed; GS-8, B4, B13, B14 and B22 are re-pinned.
- **The mission Log lists one row per real event.** A docked test mission's Log read 31 rows,
  mostly noise; it now reads 11. Recorder seeds and debris breakups are no longer listed, a stage
  is one row per separation naming its pieces, rows name the other vessel, and the columns are
  Time, Event, Location and Vessel. An empty Log reads "This mission has no recorded flight."
  Presentation only.

- **The mission Log follows its mission, not the recording tree.** A clone that leaves a vessel
  out now drops the rows of the stretches it leaves out, by the same include check the Missions
  tab uses, and an open Log rebuilds when you tick a vessel, rename the mission or commit.
  Presentation only.
- **Same-named vessels are numbered in the Log and the Missions rows.** Two different vessels of
  one mission that share a name read `Kerbal X` and `Kerbal X [2]`; one vessel keeps one name
  across its segments and undocks, and a vessel of another mission reads `Kerbal X (mission
  'Kerbal X')`. Presentation only.
- **The Log draws a vessel's ending once, from its last segment.** A launch whose recording
  the optimizer split at the atmosphere exit carried the state it had at the cut on the first
  segment, so the Log showed a mid-flight `End: Suborbital` row. Only a vessel's last segment
  draws an End row now.
- **Missions window redesign, first slice.** Each mission is a two-row bar: start and end time
  and events with Log and Watch, then a one-line story (where it went, how long, who flew, how
  it ended) with Rewind / Forward, and a caret that folds its vessel rows (replacing the Archive
  box). All row buttons sit in one Interact column; loop-only controls (Clone, Delete, Warp
  to..., Loop and period) are Advanced-only, and long names move into hovers instead of cutting.
- **Parsek's own windows say "timeline", not "your timeline", "the timeline" or "committed".**
  Kerbals hovers, the reserved-crew swap message, the Re-Fly, rewind and route dialogs and the
  merge messages (`Tree merged to timeline!`) now use the same word as the stock screens.
- **The reservation explanations on the stock screens are one short sentence.** Every hover,
  tooltip, refused-click dialog and row label now reads like "Researched on Y1, D06, 14:05,
  blocked by timeline until then." or "Reserved by timeline for 'Mun Lander' until Y1, D09,
  18:40."; no text says "your timeline" or "committed".
- **Every button Parsek greys on a stock screen now says why on hover.** Research and
  Purchase-all in R&D, Accept / Decline / Cancel in Mission Control, Accept / Cancel in
  Administration carry the reason in a stock tooltip, and the KSC facility menu shows the
  facility's reason in its description as well as on Upgrade / Repair.
- **The Career window is gone; its slot counts are in the Timeline's Contracts and Strategies
  button hovers.** Mission Control, Administration and the Timeline's Career view already show
  everything it did; the one thing only it said, how many slots your recorded flights still
  need, now ends those hovers ("Contract slots: 4 of 7 free now (2 active, 1 reserved for
  later)."). The main window no longer has a Career button.

- **Re-Fly is for vessel separations only: EVA kerbals no longer appear in Unfinished Flights
  and cannot be re-flown.** Going EVA no longer makes a Rewind Point; if something goes wrong on
  an EVA, use F9 or Discard the flight. Rewind Points an earlier version made at an EVA are
  removed when the save loads (one in use by a running Re-Fly after it ends). EVAs are still
  recorded and replayed as before.
- **A separated vessel stays re-flyable after a crew member's EVA.** A stage or lander whose
  kerbal stepped out and climbed back in is now offered in Unfinished Flights as it would be
  without the EVA; before, the EVA ended its flight and the Re-Fly was refused. Re-flying it
  replays the EVA too, undoing anything placed and a death on it. Science earned on the EVA, or
  boarding a different vessel, still closes the Re-Fly.
- **Recordings tab: a presentation round.** Folder durations show the time the flights cover,
  subfolders drop the repeated mission name, blank cells replace repeated Rewind / FF buttons and
  an off Loop's period, the Info columns move into the Status hover, debris rows show how they
  ended, and a mission folder no longer repeats its launched vessel as its own row (its Loop box
  now also loops that vessel's segments). Cells now line up under their headings.
- **Removed a dead debris-persistence override.** At recording start Parsek looked for a
  `GameSettings` debris-count field to raise to 10. KSP 1.12 has no such field, so the code
  only ever logged `No debris persistence field found`; it and its tests are gone.
- **Automated testing: the harness instances run the player-default vessel budget.** The
  provision profiles now set `MAX_VESSELS_BUDGET = 250` and `DECLUTTER_KSC = True`, so lanes see
  the debris prune and Space Center clean-up a player sees. A new in-game `VesselBudget` category
  is not yet driven by a lane.
- **A kerbal lost on a committed flight now respawns when your difficulty says so.** With
  "Missing crews respawn" on, the kerbal is lost until the death plus the respawn timer and then
  free to fly, instead of lost forever; the setting is taken from when the death was recorded.
  The Kerbals window reads "Lost until <date>" and the crew screens and Timeline name the
  respawn date. Deaths settled before this change, or in looping missions, stay permanent.

- **Recordings can no longer be deleted.** A committed recording is part of the timeline and the
  career ledger, and deleting one broke both. The Settings wipe buttons and the "X" delete button
  on ghost-only rows are gone; to stop seeing a recording, tick its Archive checkbox. Saves that
  already used a wipe or a delete stay as they are.
- **Dev: the `DeleteRecording` test-command verb and its lane `S0.11-ksc-table-delete` are
  removed** with the table delete they reproduced (43 implemented seam verbs). The dialog census
  lane `GUI-10` raises four dialogs instead of six and `GUI-14` photographs the default Settings
  density where the greyed wipe buttons were; both need a re-read flight.
- **Settings: a round of fixes to the Settings window.** The sections are reordered (Basic shows
  Interface and Ghosts), selected options draw as pressed buttons of fixed width, ghost audio,
  sample density and verbose logging now stick across saves, F9 and rewinds, and the readable
  `.txt` recording copies are off by default in new saves. Hovers and the rewind-point line are
  clearer, and the user guide's Settings section is updated.

- **Timeline: the Custom range no longer repeats itself above the sliders.** The dim
  `from - to` line drawn over the From / To sliders is gone; each slider still shows its
  value on its right.

- **R&D and the Astronaut Complex show Parsek's reservations with KSP's own controls instead of
  Parsek's badge icons.** A tech node researched later on your timeline has a gold-tinted icon,
  a dated hover and a greyed Research button; a kerbal's row states what the timeline does with
  him, and blocked hire and dismiss buttons are locked the stock way, now also from the VAB/SPH
  crew dialog. No Space Center screen shows a Parsek badge any more.
- **VAB/SPH crew dialog: kerbals your committed timeline reserves are shown greyed out with the
  reason, instead of being hidden.** They are listed like an inactive kerbal, with a hover saying
  why and when they are free, and cannot reach a seat by dragging, clicking or Fill. A saved
  craft naming one still gets that seat swapped or emptied, now even when no stand-in exists.
- **Automated testing: 26 lane checks the mutation checker found weak are tightened.** Fourteen
  lanes now require the recording stop their own step causes rather than any `Recording
  stopped`, and others now fail on any Parsek exception or require the zero counters every
  passing run read. Each change was proven against archived logs.
- **A Rewind-to-Launch taken in the middle of a Re-Fly now ends that Re-Fly on the spot.** After
  the re-flown vessel was destroyed and focus moved on, Rewind became available with the Re-Fly
  still open, and could stop on the merge dialog or leave the attempt behind. It now cancels the
  Re-Fly like leaving without merging; the stage stays in Unfinished Flights. No new dialog.
- **A flight that ends parked on the launch pad or the runway start is over: it never becomes a
  real vessel.** If a recording's last stop is within 50 m of Kerbin's launch pad or runway west
  end, no vessel appears for it, the ghost simply ends, and its kerbals are free as if recovered
  (no funds). A vessel that later moved elsewhere, or that still exists in your save, is
  unaffected.
- **The Timeline tells an expired contract from a failed one.** A contract whose deadline
  runs out reads `Expired: <name>` in the Timeline's Contracts view instead of `Fail:
  <name>` (stock charges the same penalties). Stock reports an expiry with the same failure
  event, so Parsek tells them apart by the accepted deadline, exactly as its ledger already
  does; older recordings read correctly with no new data.
- **The Kerbals window names what holds a reserved kerbal, groups stand-ins under the kerbal
  they cover, and is now available in Basic mode.** Statuses read `Reserved: aboard <vessel>` or
  `Reserved until <date>`, stand-ins sit under the kerbal they cover, and Lost hovers name the
  mission. A screen message now says when a reserved kerbal is swapped out of a launch, and a
  refused dismissal raises the "Action Blocked" dialog.

- **The main window drops its flight status block and gets a bold title.** The `State:`,
  `Recorded Points:`, `Duration:` and `Active Ghosts:` lines are gone, since Parsek records
  everything; the flight window opens straight onto the launcher column, and the `Parsek` title
  is bold and slightly larger.
- **Dev: the GUI tree dump records fonts, and the GUI mirror draws them.** Dump nodes carry
  additive `fontSize` / `fontStyle` keys, so the mirror draws titles and small labels at their
  recorded size; same-minute re-flights now keep their dataset in Compare.

- **The Logistics refusal vocabulary is now a named, enumerable catalogue instead of
  seventy-six literals spread over four files.** Every hold and reject sentence is a named
  constant in one catalogue, so the GUI state gallery can prove each one reachable. Nothing the
  player reads changed.

- **Tests: every Logistics hold and reject clause the player can read is now pinned, character
  for character, before anything touches it.** A new suite checks each clause under the host
  culture and `de-DE`. Nothing in the product changed.

- **Tests: sixteen cells from the audit's Low T1 (vacuous) register, slice 2, now fail for the
  reason their names give, or are gone.** Eleven were strengthened, three deleted in favour of
  named twins and two kept as premise-wrong; two small behaviour-identical extractions let the
  cells drive production code.
- **Tests: fourteen Low T1 (vacuous) cells from the unit-test quality audit now fail for the
  reason their names give, or are gone.** Eleven were strengthened and three deleted in favour of
  a named twin; two behaviour-identical helpers were extracted so tests reach the decision. No
  behaviour, log text or anything a player sees changes.

- **Tests: twenty ghost-playback, analyzer and flight-seam cells from the audit's T3
  (weak or misleading) register now let the production term they name decide the
  verdict.** Nineteen strengthened (nine renamed), one duplicate deleted and nine siblings
  added; three behaviour-identical helpers were extracted so tests reach them headless. No
  behaviour, log text or player-visible change.

- **Tests: the revert-path spawn-cleanup cell now arms through the production step
  instead of assigning the fields itself.** It now calls the same wiring `OnLoad` uses and
  checks that cleanup names only the vessels Parsek actually spawned.

- **The Kerbals window was rebuilt as two column tables, and its Roster tab now lists
  every kerbal instead of only the ones Parsek created a slot for.** It used to draw one row
  on a 110-recording career. **Roster** shows each kerbal's status, since when and last
  flight outcome; **Flights** shows one row per mission with a calendar date and outcome.

- **The Kerbals window now notices crew moving.** Its Roster tab was only refreshed by
  Parsek ledger changes, so a crew transfer, EVA, boarding, hiring or dismissal left it
  showing stale seats or missing rows. It now also rebuilds on those stock events.

- **Developer tooling: a test fixture resolver no longer looks for a sibling worktree by
  name.** The fixture lives in the repository now, so the dead hard-coded sibling path is
  gone; a missing fixture still skips with the path it tried.

- **The hover-echo strip now says what it is showing, once per distinct text.** The
  bottom hover help strip logs one line when its text changes (capped at 200 distinct texts
  per session), so a census capture of a hover has a machine-readable half. Nothing is
  drawn differently.

- **Tests: seventeen render, mission-group, spawn, orbit and timeline cells from the
  audit's Medium T3 (weak or misleading) register now let the production term they name
  decide the verdict.** No production change. Sixteen strengthened (seven also renamed) and
  one deleted as a duplicate.

- **Tests: twelve Supply Route cells from the audit's T3 (weak or misleading) register
  now let the production term they name decide the verdict.** No production change; all
  twelve strengthened, six of those also renamed to what they prove.

- **Tests: eight recorder, playback and crew cells from the audit's T3 (weak or
  misleading) register now let the term they name decide the verdict.** No production
  change; all eight strengthened, five of them also renamed to what they actually prove.

- **Tests: twenty rendering, harness-seam and legacy-bugfix cells from the audit's Medium
  T3 register (weak or misleading) now turn on the production term their name names.**
  Nineteen strengthened (six also renamed), one duplicate deleted. Two behaviour-identical
  production edits make the KSC loop schedule resolver and OnLoad's revert-branch
  pending-tree decision reachable from tests.

- **Tests: the audit's one Medium T2 row (duplicate) is closed by deleting the duplicate
  cell.** The deleted cell reused its twin's fixture and asserted strictly less, and the
  cycle its name claimed never ran; a cell from the previous wave covers the real cycle. No
  production change.

- **Tests: twenty recording-tree cells from the audit's Medium T3 register (weak or
  misleading) now turn on the production line their name names.** Ten were decided by
  something other than the guard under test and now face fixtures where only that guard
  decides; others gained missing arms, value assertions, a bounded source gate or honest
  names. No production code or log text changed.
- **Tests: twelve more priority-2 recording-risk coverage gaps from the unit-test quality
  audit are closed.** Six rows were new coverage and six were already guarded, so seven new
  cells landed (scene-exit finalization, the splitter, the supersede closure, the load-time
  sweep). No production change.

- **Tests: twenty career-ledger cells from the audit's T3 (weak or misleading)
  register now let the production term they name decide the verdict.** Each already ran
  the right code but could not see the branch its name claimed. The ledger fuzzer now
  generates `KerbalExperience` and `StrategyScienceCredit` rows, which had fuzzed as all-zero.
  The only production change is a read-only strategy accessor.
- **Tests: twelve more priority-2 recording-tree and rewind coverage gaps from the
  unit-test quality audit are closed.** Eleven rows were new coverage and one was already
  guarded, so eleven new cells landed (quickload resume, sidecar magic, split checkpoints,
  switch continuations, pre-rewind carve-out). No production change.

- **Tests: twelve rewind / Re-Fly cells from the audit's T3 (weak or misleading)
  register now let the production term they name decide the verdict.** Their fixtures are
  now armed so the named term is the sole discriminator, with three new mirror-direction
  sibling cells. No production code or log text changed.

- **Tests: the other eight T3 rows, all recording-tree, now fail when the thing their
  name promises breaks.** Optimizer, loop-sync, tail-trim, rate-limit, merge and sidecar
  cells gained controls or exact values so the guard decides the answer; misnamed cells were
  renamed. No production code or log text changed.
- **Tests: the final slice of the audit's Medium T1 register - fourteen catch-all and
  legacy-bugfix cells - now reaches the production line each name claims, closing that
  register.** Cells that recomputed production logic now drive real entry points, three
  hide-policy cells were deleted, and three behaviour-identical helpers were extracted so
  the guards run headless. Nothing a player sees changes.
- **Tests: twelve more priority-2 recording coverage gaps from the unit-test quality
  audit are closed.** Ten rows were new coverage and two were already guarded, so ten new
  cells landed (servo inferred motion, joint-break one-shot, EVA merge boundary, split
  floors, the terrain-height gate). No production change.

- **Tests: the seven worst tests in the suite now test what their names say.** The test
  quality audit found seven tests that could not fail because they re-did the production
  work in the test body. All seven now call the real code, five through small
  behaviour-identical extractions and two by reading the compiled call list.
- **Tests: a fifth slice of twenty trajectory, map-render, harness-seam, mission-group,
  wiring-gate, analyzer and logging cells from the audit's T1 (vacuous) register now
  reaches the production line their names claim.** Five behaviour-identical production
  changes (four extractions, one visibility widening) let cells drive the real code; one row
  is deferred because its resolver needs a live game. Nothing a player sees changes.
- **Tests: a fourth slice of twenty recorder-event, ghost-playback, spawn, logistics and
  map-render cells from the audit's T1 (vacuous) register now reaches the production line
  their names claim.** Cells that replayed production inline now call behaviour-identical
  extracted helpers, self-answering fixtures were reworked, three duplicates were deleted
  and one row is deferred. No log text or player-visible change.
- **Tests: a third slice of twenty ledger / career and recorder-event cells from the
  audit's T1 (vacuous) register now reaches the production line their names claim.**
  Sixteen fixtures over-determined their own answer and now vary only the subject under
  test; two cells re-checking composition pinned elsewhere were deleted. No production
  code, log text or player-visible change.

- **Tests: a second slice of twenty recording-tree cells from the audit's T1
  (vacuous) register now reaches the production line their names claim.** Cells that
  checked field defaults, unreachable guards or inline copies of production logic now drive
  the real decisions (five behaviour-identical extractions); two cells were removed.

- **Tests: twenty rewind / Re-Fly and recording-tree cells from the audit's T1
  (vacuous) register now exercise the production line their names claim.** Each passed for
  a reason unrelated to its subject; fixtures now isolate the named term and five small
  production extractions let the game make the replayed decisions. One log line's em dash
  became a plain hyphen; nothing a player sees changes.

- **Tests: a third twelve priority-2 career and recording coverage gaps from the
  unit-test quality audit are closed.** Nine rows were new coverage, two were already
  guarded and one is obsolete, so nine new cells landed (career-start funds seed, strategy
  science credit, malformed route manifests, contract re-accept). No production change.

- **Tests: a second twelve priority-2 career-risk coverage gaps from the unit-test
  quality audit are closed.** Ten rows were new coverage and two were already guarded, so
  ten new cells landed, mostly on the career ledger. No production change.

- **Tests: twelve priority-2 data-loss and career coverage gaps from the unit-test quality
  audit are closed.** Eleven rows were new coverage and one was already guarded, so eleven
  new cells landed, mostly on the career ledger. No production change.

- **Tests: the eleven priority-1 recording-risk coverage gaps from the unit-test quality
  audit now have cells.** Ten new pure or headless cells, nine on paths where the suite
  stayed green with the guard removed; the eleventh row was already covered by an existing
  gate. No production change.

- **Tests: the five priority-1 data-loss coverage gaps from the unit-test quality audit now
  have cells.** Each guards a path where a wrong answer destroys recorded flights and the
  suite stayed green with the guard removed (orphan sweep, sidecar saver, rewind-point
  reaper, future-vessel strip). No production change.

- **Tests: the remaining nineteen T4 (brittle / flaky) rows from the unit-test quality
  audit.** Source-text wiring gates now read comment-stripped source, three gates that
  measured the wrong thing were fixed, five pins are now driven for real, and two
  GC-baseline assertions no longer fail spuriously. No player-visible change.

- **Tests: six repairs from the unit-test quality audit's T4 (brittle / flaky) register.**
  Four source-text wiring gates now scan comment-stripped source, and two test classes that
  leaked a static test hook into later tests now restore it. No player-visible change.

- **Unticking a recording's playback box now hides that flight everywhere, not just in
  the world.** It used to hide only the in-world ghost; the map icon, orbit line, Tracking
  Station entry and trajectory stayed. Now all of them go, re-ticking restores them, and
  group tick boxes behave the same. Career effects are unchanged: the flight still
  delivers its craft and rewards.

- **The rewind career self-check is now warn-and-proceed with no abort switch, and says
  what it actually measured.** The unused abort option is gone, since a low reading can be
  correct (a rewind can take a recovery payout back). The warning no longer says "possible
  silent career corruption"; it says the rebuilt value is below the earlier balances and
  names the two known innocent causes.
- **Internal: the logging helper no longer depends on anything else in the mod.** The
  settings now hand the verbose switch to the logger, and the recorder diagnostic line
  moved to its own file, shrinking a 391-type dependency tangle to 336. Log lines and the
  verbose setting behave exactly as before.
- **Internal: the recording data type no longer calls back into its own store or the crew
  ledger.** The schema numbers now live in their own small holder, and the crew bookkeeping
  registers itself with the recording type at startup. With the logger change this takes
  110 types out of the dependency tangle. Nothing a player sees changes.
- **Housekeeping: the snapshot readers moved out of the spawner.** The code that reads
  fuel, cargo and cargo identity from a saved craft now has its own file, the first of five
  steps splitting up the oversized spawner. Nothing visible changes.

- **Automated testing: five fixes to the new hover / point / open-everything support,
  found by reviewing it.** Point-then-move steps are no longer refused pre-flight, mouse
  moves wait for the game to agree, runs can now see the map ghost menu and side-by-side
  pop-up buttons, and "open everything" opens supply-route candidate rows.

- **Automated testing: six more picture-taking runs, this time of windows with something
  in them.** Six runs photograph the windows over saves chosen for their contents, adding
  79 pictures; every Parsek window but the test runner now has one. Hover pictures still
  show an un-hovered window, and the 21 pop-up dialogs remain unphotographed.

- **Automated testing: pointing the mouse at a control a run looked up now passes the
  pre-flight check.** The check read the earlier-step placeholder as a malformed number and
  refused every hover test before KSP launched; it now passes.

- **Automated testing: a test run can now hover, point at a control by its label, and
  open the parts of a window that only appear after a click.** Runs can move the real
  mouse, look up a control's position by label, set click-only switches ("open
  everything"), and read and answer pop-ups. Test resizes now respect each window's minimum.

- **The pop-up asking what to do with a flight before switching vessels no longer shares
  an internal name with the merge pop-up.** Automation that answers the merge pop-up by
  button position could have pressed the switch question's Merge button instead. The two
  pop-ups now have separate names; nothing a player does is affected.

- **Automated testing: a test run can now take screenshots of Parsek's own windows.**
  Runs can open, close, resize and tab through the windows like a player, switch interface
  modes and take a picture at each step, waiting for each frame and picture. A requested
  size is a minimum. Two tours (Space Center and flight) walk the whole set and ran green.

- **Automated testing: the flight window tour no longer tries to photograph a window
  that shuts itself.** Real Spawn Control closes when nothing is in range, as on this save;
  the tour now expects that and checks the reason, and the steps that photographed empty
  scenery are gone.

- **Automated testing: a run definition can now ask for one particular check to be
  reported rather than acted on.** Meant for the recording-health check on runs started
  from a long-played career, it leaves every other check working. Off by default, limited
  to a written list, and a check that could not run at all still fails the run.

- **Development tooling, NOW PROVEN IN THE GAME: the mod can write down exactly what its
  windows look like, for a helper that cannot see the screen.** A run can capture one frame
  as a description of every panel, row and control (with an offline viewer), and both
  window tours now save one beside every picture. Nothing is listened to unless a capture
  is asked for, and the drawing code is untouched.

- **Automated testing: a test run can now let time really pass, instead of only moving
  the clock.** A run can fast-forward the way a player does, so the craft actually flies
  the skipped time. Bad requests are refused, warp always returns to normal, and where the
  game refuses to speed up the run waits at normal speed and says so.

- **Automated testing: an abandoned flight re-flown by a test run can now reach an
  ending while the run is still watching it.** With time really passing, checks about a
  finished re-fly attempt can run for the first time. A crash ends an attempt at once,
  while peaceful endings need the flight closed off some other way, such as docking.

- **Automated testing: a reload that goes ahead while a flight is being recorded now
  says so in the log.** The refusal always explained itself; the one case that is
  allowed through did not, so a reader of the log could not tell a load that skipped
  the safeguard from one taken when there was nothing to safeguard. Every load now
  reports whether it was asked to go ahead and whether a recording was running.

- **Automated testing: a reload taken while a re-fly is in progress can now be driven,
  and the first one settled a question that had been open for a month.** The reload
  refusal has one deliberate exception, only during a genuine re-fly. The first run showed
  the re-fly survives a quick-save / quick-load intact and finishes normally.

- **Automated testing: both halves of one abandoned separation can now be re-flown in
  one sitting, and the point that lets you do it survives until the last of them is
  finished with.** A run re-flies and merges both halves, checking the rewind point stays
  for the first and goes only with the last.

- **Automated testing: the checks that follow a re-fly with a start-over now run on a
  flight that actually has something to start over from.** They now run on a real flight
  and pin that a kept second attempt is not thrown away when the flight is taken back to
  the pad.

- **Automated testing: the check on what you can watch during a re-fly was looking at
  the wrong moment.** It jumped the clock to a point where the other half's recording
  had already ended, so there was nothing to follow and the run read as a refusal. It
  now watches while both halves still have footage, and the camera takes the sibling as
  intended.

- **Automated testing: the recorded test saves referred to a start-over point that was
  deliberately not kept with them.** Every such reference is now cleared across the whole
  set, and both save checks look for any pointer of that kind.

- **Automated testing: the harvested save of the closed-slot session is now read
  through the real loader, not only compared byte for byte.** Six checks load it the way
  the game does and pin what it decodes to. The save is not in this branch yet, so until
  it lands they stand down and assert nothing.

- **Automated testing: the recording analyzer now reports a re-fly slot that reads
  closed while the flight it belongs to is still open.** Saves written before the
  optimizer fix carry an open earlier half followed by a closed later half. The analyzer
  reports that pair, report-only since a normal sealed slot looks the same; of the 57
  shipped saves, only the harvested one does.

- **Automated testing: the optimizer-split regression that silently closed a re-fly
  slot now has an in-game cell that drives the real optimizer pass.** The new `Rewind`
  cell runs the in-game optimization over a synthetic tree and rewind point and checks the
  slot stays open and nothing is reaped. It stands down during a re-fly or on a save with
  committed recordings.

- **`collect-logs.py` no longer copies a render manifest that belongs to a different
  session.** It is now copied only when its `saveName` header names the save being
  collected; otherwise the skip prints the manifest's save and modification time.

- **Automated testing: one in-game cell now watches a predicted continuation tail reach
  a draw decision against a live body.** The new `MapRender` cell builds a tail against
  the scene's body and checks the drawn legs cover the whole tail with no point inside the
  body. `S1.7-maprender-parity` now pins `total=23`, flown green twice.

- **A flight the recording optimizer split in two no longer shows a map orbit it never
  flew.** Map presence read only the earlier half, which has no orbit, and seeded the
  ghost from a single position, drawing a wrong ellipse or nothing. The lookup now follows
  the chain to its tip, so the ghost shows the orbit the flight actually had.
- **The map marker no longer risks placing a ghost inside a planet during a docking or
  rendezvous section.** In docking-relative sections the fallback marker read metre offsets
  as latitude / longitude / altitude. It now uses the section's body-fixed data, or draws
  no marker. No case of it firing was observed.

- **A flight that left the scene mid-air now draws its predicted continuation on the
  map instead of ending in empty space.** The predicted coast and descent appended at
  scene exit were drawn by nothing (one re-fly line just stopped at 540 km). The coast is
  now an orbit arc and the descent a trajectory line, with no gap and no double line.

- **Automated testing: two ghost-replay lanes now gate what a watcher actually sees
  when a replayed flight crashes and when it flies out of visual range.** `GS-7` flies a
  new opt-in crash profile and gates the crash explosion and watch hold; `GS-8` gates the
  round trip out of visual range and back. No product change.
- **Automated testing: the in-game reentry-FX density check now writes one summary
  line after it has passed, so the unattended run that executes it can prove WHAT it
  proved rather than only that it ran.** `H52-reentry-fx` pins that line and claims the
  D6 `reentry-fx` coverage cell off it. No product change.
- **Automated testing: a driven run can now act on an object it discovered at runtime,
  instead of only on ids someone typed into a test file first.** A step can capture reply
  fields for later steps as `${step.field}`, and the new `ListHandles` seam command lists
  live rewind points and recordings. `RH-1-live-rp-handle-rewind` used it to rewind through
  a live id. Test-tooling only (PR #1653).

- **Automated testing: the looped re-aim arrival seam is now observable by the companion
  lane, with no product change.** The real hide was the high-warp flight-view ghost hide,
  which map view lifts, so `V3C-flight-arrival-companion` now opens the map view. It saw
  the handoff jump (the 2026-06-15 defect) and is armed to red when the defect is fixed.

### Fixed

- **A milestone earned by recovering a vessel now goes back with the recovery when you
  quickload.** It was booked as a Space Center reward, so a quickload took the recovery
  funds back but kept the milestone. It now belongs to the recovered flight and a
  quickload drops both. Checked in a test flight (lane QL-2).

- **A flight the recording optimizer splits when you commit it now books each result on the
  part where it happened.** Milestones, contracts, transmitted science and reputation
  changes all named the first part, so re-flies kept later results and crew-loss penalties
  went missing. Results now move to the later part, and the career recomputes once.
  Covered by xUnit; not yet checked in a test flight.

- **Rebuilding a facility at a lower level is now kept and charged.** KSP's "Rebuild lvl
  N" on a destroyed facility was treated as information only, so the level could pop back
  and funds ran high. It is now booked like an upgrade at the lower level and shows as
  "Downgrade" in the Timeline. Covered by xUnit; not yet checked in a test flight.

- **A facility can no longer be upgraded or rebuilt ahead of a level change or repair recorded
  for later.** Upgrade and Rebuild are greyed with the dated reason while a later upgrade,
  rebuild or covering repair is recorded. Covered by xUnit; not yet checked in a test flight.

- **A quickload no longer brings back a re-flown flight or a retired crew death.** Loads in
  a session now keep the Re-Fly bookkeeping from the session, so re-flown flights stay
  replaced, undone deaths stay undone and Unfinished Flights stay correct; Discard Re-fly
  keeps its Unfinished Flight. Checked in a test flight. Known issue: todo
  QUICKLOAD-KEEPS-POST-SAVE-REFLY-FORKS-WHOSE-ROWS-FOLLOW-THE-SAVE.

- **A station hidden after a rewind comes back when its recorded future ends, also when that
  future crossed into the atmosphere or another world.** Parsek read only the first part of
  a split recording, so the vessel came back too early, as a different vessel, or alive
  after its loss. It now follows the last part. Covered by xUnit; not yet checked in a
  test flight.
- **A vessel hidden after a rewind comes back as you re-flew it.** Parsek followed the
  replaced flight, not the re-fly; it now reappears when and as the re-flown flight ends,
  or stays gone if that ended in its loss. Covered by xUnit; not yet checked in a test flight.
- **A flight whose environment changed after its last recorded moment is no longer cut into an
  empty part.** That empty part was ordered first, so the ending was read from the wrong
  part (a destroyed vessel read as still flying). Such a cut is now skipped. Covered by
  xUnit; not yet checked in a test flight.

- **A base hidden as a ghost after a rewind keeps its supply route.** Its route used to
  switch for good to any craft parked within 500 m. The route now holds until the base
  reappears, then serves it again; a base really destroyed or recovered still hands its
  route to a nearby craft. Covered by xUnit; not yet checked in a test flight.
- **Supply-route cargo no longer goes into, or comes out of, a craft docked to the station.**
  Routes filled or drained docked visitors. They now use only the station's own parts as
  recorded; a module docked later joins via the new `Update parts` button. Covered by
  xUnit; not yet checked in a test flight.

- **Quickloading back into a flight you discarded records it again.** It used to resume
  recording into the deleted recording, losing data. It now starts a new recording from
  the quicksave's moment, within the same game session. Covered by xUnit; not yet checked
  in a test flight.

- **Supply routes now go back in time with a quickload, a revert or a discarded Re-fly.**
  Routes stayed in the abandoned future, so funds stayed spent, deliveries were skipped and
  stale recovery credits paid. Each route now resumes from the loaded save, so every
  delivery happens and is charged exactly once. Covered by xUnit; not yet test-flown.

- **A supply route no longer delivers and charges its last run twice after a rewind or a
  Re-fly.** Each route now picks up from where it stood in the loaded save, as a quickload
  already does, so no run is repeated and linked pairs keep their turn order. Covered by
  xUnit; not yet checked in a test flight.

- **A supply route run made just before a rewind to launch is paid for once and keeps its
  recovery credit.** A run in the 15 seconds before launch was refunded but still counted
  as done. Routes now go back to exactly the save's moment. Covered by xUnit; not yet
  checked in a test flight.

- **Supply routes keep running at the Space Center right after a rewind to launch.** After the
  rewind, routes made no runs until the game clock caught up with the moment you rewound from,
  or until you left the Space Center. They now pick up as soon as the rewound clock moves on.
  Covered by xUnit; not yet checked in a test flight.

- **A crewed station hidden after a rewind no longer has its crew killed.** Hiding a
  station far from your vessel marked everyone aboard dead and cost reputation. The crew
  now wait at the Space Center while it is hidden, and its recorded end state brings back
  its crew.

- **After a rewind, a fuel transfer recorded by a docking mission is no longer lost when the time
  passes at the Space Center or in the Tracking Station.** Only the flight scene applied
  the hold, so the station kept its old tanks there. When the mission ends, the station is
  now replaced by its recorded end state with the same identity (crew moved to the Space
  Center first), and no longer appears twice after a heavier visitor.

- **After a rewind, a station that a later mission docks to no longer comes back holding
  supply-route cargo the rewind refunded.** It now reappears without the refunded
  deliveries' cargo, with any cargo the route took from it given back. The recorded
  mission is not changed. Covered by xUnit; not yet checked in a test flight.

- **After a rewind, any vessel a supply route delivered into while it was being recorded comes
  back without the refunded cargo, and a delivery is no longer made twice when the recording's
  quiet end was shortened.** The fix above now covers every vessel reappearing from its own
  recorded end state, shortened idle ending included, each delivery paid once. Covered by
  xUnit; not yet checked in a test flight.

- **After a quickload, a booster that survives the replayed flight is recorded again.**
  Other vessels of the flight kept endings reached after the quicksave (a crashed booster
  stayed destroyed). Those endings are now cleared, so each vessel records again and ends
  as it actually does. Checked in test flights (lanes QL-4, QL-4b, QL-4c).
- **After a quickload, a booster that lands in the replayed flight no longer stays an Unfinished
  Flight.** The quickload now restores each vessel's status from the quicksave, and the
  next commit decides it again from how the vessel actually ends. Covered by xUnit; not
  yet checked in a test flight.
- **Quickloading into a flight you committed after the quicksave works after the game has saved
  again.** The flight used to be dropped unrecorded or its abandoned committed copy kept.
  It now resumes like any quickload in flight: the committed copy is taken out, vessels
  record again and later events are dropped. Checked in test flights (lanes QL-4b, QL-4c).
- **Career rewards from a future you quickloaded away are no longer paid.** Quickloading
  back into a flight now drops that flight's career events and ledger entries from after
  the quicksave, so the replay books only what it does. Space Center actions and other
  committed flights are kept. A reward earned after the quicksave is not yet test-flown.

- **Quitting the game while the map camera is focused on a ghost no longer logs an error.**
  Parsek now moves the camera off a ghost before removing it, and on quit does so before
  KSP closes its windows.

- **Discarding a Re-fly from the Esc menu now throws away its science and payouts the same way
  the end-of-flight Discard does.** Uncommitted science could be credited to the next
  flight and payouts stayed linked to the deleted recording. It now drops the science and
  unlinks the payouts (they stay paid).

- **A drill or converter running at the end of a recording no longer delivers its resources
  early.** Shortening the idle ending made the vessel appear early holding all its output.
  A recording with converters still on is now kept to the end, or shortened only to just
  after the last one stopped. Not fixed yet: route cargo or tank-to-tank moves meanwhile.

- **Altitude, speed, distance and depth record rewards are no longer paid twice.** Several
  records set at once were booked as one entry, so the next sync rolled the record back and
  stock paid the higher bands again (43,200 funds on one ascent). Each entry now remembers
  its bands; a career with older entries may see higher bands paid once more.

- **A station visited by a heavier ship no longer appears twice after a rewind.** Parsek
  took the heavier visitor's half of an undock for the station. It now follows the station
  through the undock by its own parts, so it comes back once, in its post-undock form.

- **Facility upgrades are now charged in Parsek's career timeline.** Upgrades were
  recorded at cost 0, so timeline funds ran high. An upgrade now records what the game
  charged; older upgrades in a save are re-priced on load (from the funds record, else the
  listed price times the funds multiplier), except in a career Parsek joined midway.

- **Installing Parsek into an existing career no longer resets its milestones and world
  records.** Parsek now records earlier progress once on first load and keeps it, so
  nothing is paid twice and contracts that need those milestones stay. A career an earlier
  version already reset is not repaired.

- **Ending a Re-Fly no longer marks an earlier segment of the same craft destroyed with its crew
  dead.** A segment that continues in a later segment is no longer finalized as an endpoint
  from the live vessel. CI-2 reads 12 Destroyed again.

- **Dev: a harness pad hop whose parachutes cannot be read now stops before arming them.**
  The mission now ends with `chute unobservable (part identity?)` instead of flying on with
  no chutes armed; the deploy action logs how many parachutes it fired.
- **An undock done from EVA now reads "Undocked" in the Missions tab.** When a kerbal on EVA
  undocked a docked vessel it was not flying, the separation was listed as "Decoupled".
  A docking port's "Decouple Node" and an ordinary decoupler still read "Decoupled".
- **A part torn off by force now reads "Broke off", and a VAB-built docking port's Undock reads
  "Undocked", in the Missions tab.** Both used to read "Decoupled"; decouplers and crashes
  read as before. Neither fix has been checked in a test flight yet.
- **A branch point after a recording split now names the segment it happened on.** Branch
  points, EVA links and switch continuations after a split pointed at the first segment.
  They now name the later segment, and old saves are repaired on load. A Log row now reads
  the body a stage dropped at, and a Re-Fly slot that existed only by the stale link may go.
- **R&D's Research button now greys out when science held for later research makes a node
  unaffordable.** The button looked live while Parsek refused the click. It is now greyed
  with the reason on its tooltip, matching the refused-click dialog; a plain shortage is
  left to stock.
- **Checking whether research or a purchase is affordable no longer frees reserved kerbals.**
  The check re-ran the ledger walk up to the current time over the live game state, which
  dropped every crew hold a later committed flight owns: until the next full recalculation
  those kerbals could be dismissed or put in a crew. The check now walks a private copy and
  leaves the live state, and every row's counted / not-counted marks, as they were.
- **A refused tech names the tech, not its internal id.** When a tech's title was empty the
  refusal printed the id (`Cannot research "basicRocketry"`); it now reads the tech tree's
  title for the id, and the id only when no title exists.
- **Real Spawn Control and the nearby-craft message name where a departing craft goes in words.**
  `departs to Kerbin` and `departs to maneuver` now read e.g. `leaves orbit to land on
  Kerbin`, `leaves orbit for a new orbit` or `leaves orbit for Mun`.
- **Real Spawn Control's spawn-time sort follows the Warp button.** On a craft that leaves its
  orbit before it would spawn, the sort used the far-away spawn while the button (and `Warp to
  Next Spawn`) acted on the departure, so the top row was not the next thing Warp would do.
  The sort, both time cells and the button now use the same moment.
- **Real Spawn Control's Warp puts an orbiting vessel where its ghost stood.** The spawned
  vessel used to appear on its orbit at the new time, far along it (120 km after a 54 s
  jump). A ghost in the physics bubble now gets the same time shift, so the vessel appears
  where the ghost was. No new interface.

- **A vessel Parsek brought into the world that you recover from the Tracking Station or
  the KSC no longer comes back.** On sandbox or uncrewed, Parsek missed the recovery and
  respawned it. Every recovery of such a vessel now writes its own ledger entry in every
  game mode, so it is never spawned again, also after a rewind.

- **A vessel you recover right after switching to it no longer comes back.** The resumed
  recording was dropped as unchanged before the recovery was written, so the vessel
  respawned. Such recordings are now kept and committed ending Recovered, and a recovered
  vessel is no longer read as one that died.

- **Dev: a harness mission no longer waits out its wall budget behind KSP's crash screen.**
  The mission now ends as a vessel loss once the game reads paused with the clock stopped
  for 15 s.
- **Dev: a harness hop mission now notices a destroyed craft whose telemetry froze.**
  Airborne hops now treat values within 0.001 as unchanged (`frozenToleranceAbs`), and the
  log names the value that broke a frozen run.
- **Dev: two harness waits behind KSP's post-flight screens now end at once.** EVA waits
  end on the kerbal's death, and `CommitTree` after a stock recovery answers
  `REJECTED not-in-flight` at once.
- **Dev: booster debris no longer logs a sparse-sampling warning on every launch.** Gaps
  while a background vessel is out of proximity range no longer count toward the warning.
- **Dev: the recorder's sparse-sampling warning fires under physics warp again.** Only
  rails warp now downgrades it to verbose; the count token is now `largeGapsOffRails=`.
- **Recording: a sample taken when a frame runs long now sits where the vessel was at that
  moment.** Frames with several physics steps could record a point up to one step behind
  its time. The recorder now samples the position from the end of every physics step.
- **Recording: no more doubled samples at staging and launch.** One section now holds one
  sample per moment: a repeat is dropped, and when the two differ the later one is kept.
  No recording format change.
- **Dev: an in-game test batch in the Tracking Station no longer orphans the ghost map
  vessels.** Orphaned ghosts read as real vessels, cost real debris and were doubled. The
  runner now removes them first and the Tracking Station rebuilds them. Proven live
  2026-10-03 (VB-1).

- **Recording Distance and Range no longer misread a sample sitting on a section boundary.**
  A relative sample just past its section's end could be read as degrees and add hundreds
  of km. They now share playback's boundary rule. (RECORDING-STATS-FRAME-LOOKUP-NO-EPSILON)

- **Dev: the harness `DiscardTree` command now leaves a restored vessel idle.** The flight
  scene could re-adopt a just-discarded recording and refuse the kerbal's own recording;
  `DiscardTree` now suppresses that retry. Player discards are unchanged.
- **The Missions tab no longer lists another mission's vessel as a piece of your ship.** A
  vessel you switched to and docked with showed as separated from your ship, with a false
  "Launch". It now sits beside your ship, reads "Docked (...)" and is not counted as yours.
  Rows ending in docking or boarding name what they joined. Mission selections unaffected.
- **The mission Log's Undocked row names your ship, not the vessel it undocked from.** When
  the other mission's vessel kept the docked pair's identity, the row now puts your ship in
  the Vessel column and the other vessel in the event, like the Docked row.
- **A ship's Missions row follows the ship after it undocks.** When the other vessel kept
  the pair's identity, your row followed its half. Your row now continues into your own
  flight (its Fly / Seal included), the other half sits beside it, and the summary counts
  your ship once. Mission selections are unaffected.
- **Dev: a harness mission that ends early writes its result file again.** A reading still at
  its "not yet measured" NaN default made the result write fail outside the mission's error
  handling, so all 13 `kx_rewind_watch` lanes lost their result and read INVALID(tooling-mission).
  Such readings now write as null, with a reduced fallback result if the write still fails.
- **A vessel whose return is blocked by another vessel stays visible until it can appear.**
  A ghost-chain tip whose spawn spot was blocked by a parked vessel used to freeze for 5 s, vanish
  and never return that scene. Its ghost now keeps flying (or stays landed) while the spot is
  blocked and becomes real once the blocker moves or a clear spot is found just behind it; its
  status reads "Spawn blocked -- spot occupied, appears when it clears".
- **A vessel you recover from flight is saved as Recovered, and its replay ends with no
  vessel.** An in-flight Recover was saved as Landed, so after a rewind the replay put the vessel
  back while the recovery still paid out, allowing a second recovery (and Stash / Re-Fly). It is
  now saved as Recovered and paid once; older Landed flights whose vessel was recovered are
  recognised by their payout or crew return and no longer spawn or offer Stash / Re-Fly.
- **A recovered vessel is credited to its own flight by identity, not by name.** The recovery
  payout, science and crew experience found their flight by vessel name, so a renamed vessel
  credited nothing and a Parsek-spawned vessel was a stranger. Parsek now matches the launch
  identity first, then the spawned-vessel identity, and the name only for old recordings; a
  replaced or rewound recording is never credited.
- **Debris rows in Recordings no longer report impossible speeds and distances.** A destroyed
  vessel's final ballistic arc dips inside the planet, so Max Speed read e.g. 318.4 km/s for a
  1.9 km debris fall; it is now capped at the surface (337.6 m/s). Most debris rows also read
  about 1000 km of Distance from a metres-as-degrees bug and now read 1 to 3 km. Orbits that stay
  above the surface are unchanged.
- **The Recordings Period cell explains a raised period in plain words.** When the 20-copy
  overlap cap raises a loop period, the amber cell's hover now says, in the row's own unit, what
  you typed and why (`Period raised from 5s to 6s to fit the overlap cap ...`). Clicking still
  edits the period you typed.
- **The Logistics window describes a supply route with several stops as a whole.** A multi-stop
  route showed only its first stop (a relay read its pickup rover as Destination, delivering
  "(nothing)"). Delivery now sums every stop ("across N stops"), the destination reads like
  `Mun Base (+2 stops)` with every stop on hover, "tanks full" names the full stop, and Re-scan
  searches every stop. Single-stop routes are unchanged.
- **A second science award for the same experiment at the same moment is no longer lost.**
  Two canisters of one experiment recovered together, or two Breaking Ground stations sending the
  same result at once, counted only once, so your science fell short of stock's. Each payout now
  keeps its own identity; a genuine duplicate is still dropped.
- **Ticking Loop on a recording no longer frees its crew for other flights.** Loop is meant to
  be visual only, but a looped recording's kerbals read as free for the whole flight and could be
  double-booked. Its crew is now held like any committed flight (the replays reserve nobody), also
  in existing careers: a kerbal since put on another vessel now reads as reserved until the
  looped flight's vessel is recovered.

- **Dev: the GUI mirror no longer paints scrolled-out rows in the colours of whatever is
  under them.** A scrolled-out node now reads no pixels and borrows the colours of the nearest
  visible node of the same kind, style and depth; a half-visible row samples only its visible
  part (`harness/tools/gui_mirror.py`).
- **A flight merged without leaving the flight scene is tidied at once.** Merging from the
  Switch-To Merge / Discard dialog now trims idle tails and splits the flight into phases right
  away, as leaving for the Space Center does, so its end vessels appear one by one on a later
  rewind instead of all at the merge moment. Skipped during a Re-Fly.
- **A rewind no longer spawns a second copy of a landed vessel on top of the one it kept.** A
  recording stopped before the flight scene finished loading left its last samples as an unsaved,
  identity-less recording, so a later Rewind-to-Launch replayed it and spawned a colliding copy.
  Those leftovers are now discarded and a recording kept outside a flight carries its vessel's
  identity. Found by the automated tests; ordinary play does not hit it.
- **Setting up ground science next to a landed vessel no longer throws the flight away.** A
  flight where nothing moved 30 m used to count as idle on the pad and was discarded, even when a
  kerbal had placed Breaking Ground parts beside a landed capsule, deleting the flight, the parts'
  recordings and its rewind point. A flight with a placed ground part or a flag is never idle now.

- **The Space Center facility menu no longer shows `#autoLOC_900122` above Parsek's reason.**
  Appending Parsek's line to a stock translation key made the menu show the raw key instead of
  the description. Parsek now translates the stock text first, on every stock text it annotates
  (facility menu, R&D, part tooltip, Mission Control, Administration, Astronaut Complex, crew EVA
  and hatch tooltips).
- **A vessel that dropped a stage and kept flying is no longer treated as if its flight ended at
  the staging.** Several places read any staging branch as the end of the flight. Fixed: a docked
  station's replay visibility, background recording of and switching back to a staged rocket, EVA
  from it, its merge-dialog choices, phase label, Timeline and Missions rows, CommNet relay, scoped
  Discard of a twice-staged flight, and the Missions partner journey.
- **Dropping a spent stage, or switching away, no longer takes away a Re-Fly.** A separated
  vessel stopped being offered as an Unfinished Flight once it dropped a debris-only stage or you
  switched away while not recording. Both now keep it re-flyable; dropping a stage with a probe
  core or crew still ends it.
- **A kerbal held by a committed flight can no longer be taken out on EVA or transferred in
  flight.** Such a kerbal aboard a non-committed live vessel could EVA or transfer, leaving his
  seat empty when the committed flight spawned. The EVA and Transfer buttons are now greyed with
  the reason in their tooltip and stock's entry points refuse him; vessels spawned for committed
  flights and an in-progress Re-Fly are unaffected.
- **Administration now says when a strategy stock refuses is activated later.** With every
  strategy slot in use, the strategy the committed timeline activates later showed only
  stock's "cannot support more than N active strategies"; the committed activation date now
  follows stock's reason on its own line. Stock's refusal still decides.
- **Mission Control says "expired" for a committed contract deadline expiry.** An Active
  contract whose committed outcome is its deadline running out read "fails" / "Fails on" in
  the row label, the detail panel and the Cancel refusal, while the Timeline says "Expired";
  it now reads "Expired on <date>".
- **Ghosts on the ground no longer jump up and down while crew portraits are showing.** A
  replayed EVA kerbal or placed part is lifted just clear of the ground, but on frames where stock
  redrew a crew portrait (about eight times a second) the lift was skipped, so it flickered about
  a metre. Every frame now shows the same height.
- **A cluster of ground parts an EVA kerbal placed now spawns whole after a rewind.** Only the
  first part of a Breaking Ground cluster became real; the rest saw it in their spawn box, gave
  up ("Manual placement required") and vanished. A spawn now ignores same-flight members still
  where they were put, and the Space Center no longer nudges them, or a kerbal and his parts beside
  the capsule he left, 15 m apart; other craft still block and are nudged as before.
- **Watching a replayed flight to its end now holds on that vessel, not on a stage it dropped
  earlier.** The end-of-flight camera jumped to a probe-core stage decoupled minutes earlier. It
  now switches only when the watched flight really ended at the split (an exploding stage or a
  crash breakup still behave as before). GS-8 flies green again.
- **A Re-Fly that brings back a vessel you recovered now takes the recovery money back.** A
  re-fly whose rewind point still had the recovered vessel brought it back and kept the funds, so
  it could be recovered twice. The refund now also recognises a recovery from its payout or the
  crew's return to the roster, not just a flight saved as "Recovered", for the same launch only.
- **Supply routes between nearby vessels now really move the cargo during time warp.** For a
  loaded but on-rails pickup or delivery vessel, Parsek wrote the cargo into its saved copy, which
  the next save rebuilt, so the transfer vanished and could run again. Loaded vessels now always
  have their tanks and inventories changed directly.
- **A Re-Fly in which a crew member goes EVA now replaces the old flight when you merge.** An
  EVA and re-board (or a kerbal left outside) made the merge keep the old flight beside the new
  one. The merge now reads the vessel's ending past its own EVA and re-board, writes the supersede
  rows and closes the slot per the Re-Fly rules; the same fix covers a Switch-To away and back.

- **A Re-Fly in which the re-flown vessel undocks now replaces the old flight when you merge.**
  An undock during a Re-Fly made the merge keep the old flight. The merge now accepts a flight
  that ended at a separation made during this Re-Fly, writes the supersede rows and seals the
  slot; both halves after the undock belong to the new flight.

- **Looping one phase of a split flight is now visual only.** Ticking Loop on one phase of a
  chain stopped its final vessel spawning, reserved its crew forever and made a crew death
  permanent even with respawn on. Now the loop only adds ghost replays: the flight plays once for
  real, its final vessel spawns once at the end, crew are freed as for any flight and a death
  follows stock respawn.
- **Every orbit Parsek calls Orbiting now spawns, and a refused ghost no longer lingers.** A
  vessel up to 5 km above the atmosphere (e.g. a 72 x 100 km Kerbin orbit) was recorded Orbiting
  but refused at spawn, and its ghost stayed on screen. The spawn check now uses the same line,
  the vessel spawns once it climbs out of that band, and a spawn that can never succeed lets its
  ghost finish and disappear. Saved refusals are re-checked on load. Ruling 2026-09-27.
- **Every column of the Missions and Logistics windows can be reached on a 1280 px screen.**
  Both windows are wider than 1280 px, so their right-hand columns were drawn off-screen. A window
  that cannot fit is now made screen-wide and moved onto it, with its table scrolling sideways
  (headers scroll with the rows); it returns to normal width when the screen is large enough.
- **Recovering a vessel no longer pays its recovery funds twice, or rewrites the earlier legs of
  its flight.** A recovery while the flight awaited merge marked every earlier leg of the vessel
  as recovered, so those legs lost their saved vessel and each booked the payout again. Only the
  leg flying at the recovery is marked now, so the payout is booked once.
- **A kerbal who died and respawns reads Lost until his respawn even when he flies again
  later.** A dead kerbal flown again on a later flight read as reserved during his death, with a
  stand-in in his seat. He now reads Lost until the respawn date; from then the later flight holds
  him, and his stand-in appears at the respawn without waiting for a scene change.
- **No false "Held your funds at the spent value" message on Moderate or Hard when your
  funds go negative.** Parsek treated a stock negative balance (e.g. a contract penalty) as a
  missed spend, showing the message and resetting it to zero on rewind. It now keeps an existing
  negative balance as stock shows it.
- **Auto-hire no longer seats a kerbal your committed future hires.** After a rewind, the
  auto-hire difficulty option could seat an applicant a committed flight hires later, without
  hiring him (and in two seats). Auto-hire now passes over such applicants and takes the next one.
- **Recording through the Alt+F12 cheats and from alternate launch sites.** Set Orbit,
  Rendezvous and Set Position teleports are recorded as jumps (a jump to another body splits like
  an SOI change); a recording that did not start with a launch no longer carries a launch site; a
  flight ending parked on any stock launch site, Making History ones included, is retired; and
  recording under Hack Gravity logs one warning.
- **Kerbals keep the inventory they carried when their vessel reappears.** A vessel appearing
  at a recording's end gave each kerbal his current roster inventory, so parts could exist twice
  or vanish. Parsek now records each crew member's inventory with the vessel and restores it, EVA
  kerbals and stand-ins included. Older recordings keep the old behaviour.
- **Career ledger follows non-Normal difficulty settings (science gain, declined contracts,
  zero starting pools).** Science now counts at the rate stock paid (it ignored the science
  multiplier); declining a contract costs the stock reputation instead of being refunded on
  rewind; 0-fund or 0-science starts record their starting balance and load without a 10 s wait.
  Alt+F12 currency is still not recorded, by design, and now logs a line.
- **Deploy-limited cargo bays now open on the replay.** A cargo bay set to open only part of the
  way (the stock Mallard's Mk3 bays ship at 44, 45 and 51 percent) recorded nothing when opened
  or shut, so its ghost's doors never moved. Parsek now counts a bay as open once its doors stop
  at the limit, and the ghost opens its doors to that same limit rather than all the way.

- **A contract penalty or a facility repair is no longer charged twice across a rewind.** A
  contract with a present-day ending plus a later committed fail or cancel was charged both
  penalties; a fail or cancel penalty now applies only while the contract is still open, as in
  stock. A second repair of one collapse now costs nothing. A single fail, cancel or repair costs
  the same as before.

- **Rewinding a later flight no longer deletes a vessel an earlier flight left behind.** A
  rewind removed every Parsek-spawned vessel, including those of recordings ending before the
  rewind point, which never came back (e.g. a landed capsule committed via Switch-To). A rewind
  now keeps a spawned vessel no replaying recording will spawn again, linked to its recording.

- **Rewinding a relaunch of a craft no longer deletes the earlier launch of that craft.** The
  rewind found the flight's own vessel by name, so it also removed an earlier launch of the same
  craft. It now checks launch identity, falling back to the name only when identity is missing;
  a flight renamed after flying now also has its own vessel removed.

- **After a revert or a rewind, debris and recovered vessels keep the ending they recorded.**
  Both paths wiped the "destroyed" or "recovered" ending from handled committed recordings (almost
  every debris recording), which then replayed as if never ended. Committed endings are now left
  alone.

- **Science is no longer over-credited when the same experiment is submitted more than once.**
  Each submission recorded the subject's running total, so a repeat re-credited earlier science
  (Breaking Ground experiments hit full value after three or four sends). Each submission now
  records only the science it added; past credit in existing saves is unchanged.
- **Ghosts on the map no longer push real debris out of your save.** KSP counted Parsek's map
  ghosts against `MAX_VESSELS_BUDGET` when saving, so each ghost cost one real piece of debris.
  KSP now saves as if the ghosts were not there; your budget setting is never changed. Not yet
  flown.
- **Logistics: a day is a day on your calendar.** Intervals displayed and typed (`1d`) mixed
  6-hour and 24-hour days. Both now follow the game's calendar setting, and a displayed value
  types back in unchanged.
- **Recovering or losing one vessel no longer ends a same-named recording of another.** When
  KSP recovered or removed a vessel (for example its automatic clean-up of debris landed at the
  Space Center), Parsek marked every same-named recording in the pending flight as recovered
  and dropped its end snapshot. It now also checks that the recording is of that very vessel
  (same vessel id and launch), and falls back to the name only when either side lacks the id.
- **A debris vessel KSP drops from the save now ends where it was last seen.** A vessel KSP left
  out of the save kept being extended by its recording and could be committed as destroyed and
  replayed as an explosion. After a reload Parsek now closes it at its last recorded moment with
  the situation from its own path, no explosion; a recorded recovery is kept.
- **Parsek stays off in Making History missions, the mission builder and stock training or
  scenario saves.** After a career, Parsek could still play ghosts, draw routes and block stock
  screens in these modes. In MISSION, MISSION_BUILDER, SCENARIO and SCENARIO_NON_RESUMABLE games
  Parsek now shows no button and does nothing, logging one line per scene. Career, Science and
  Sandbox are unaffected.

- **Re-Fly on the Hard preset: Retry is not offered; merge or discard by leaving the flight.**
  Stock hides the Revert Flight button (the way into Retry) when Allow Revert is off, as on Hard,
  so Retry is unavailable during a re-fly there; leaving the flight still opens the merge dialog.
  `KSP.log` notes this when such a re-fly starts.

- **Breaking Ground deployed-experiment science is never attributed to the vessel you are
  flying.** Science from deployed experiments is recorded like science earned at the Space
  Center, so re-flying a flight no longer removes it and it no longer locks a re-fly as if
  you had earned it on that vessel.

- **Repairing a KSC building that your committed timeline already repairs later is now
  refused, so it is no longer charged twice.** After a rewind between a destruction and its
  committed repair, Repair is now greyed with the reason in its tooltip and a click is refused
  before any funds are taken. A building you destroy yourself can still be repaired.

- **A crew death's reputation penalty now stays with the death when a recording is split.**
  An optimizer or Re-Fly split could put a death and its reputation penalty in different parts,
  so a re-fly undid the death but kept the penalty. The penalty now lands with its death, and a
  re-fly that undoes the death undoes the penalty too.

- **Spinning vessels recorded with PersistentRotation now replay spinning.** Parsek never
  recognised the KSP 1.12 build (PersistentRotationUpgraded), so spinning vessels replayed holding
  attitude in warp. It now recognises the mod by any name, stores a spin above 0.05 rad/s going
  on rails, and replays it with the correct spin axis.

- **A ground part a kerbal places on EVA is now recorded as its own vessel and replays as a
  ghost.** The replay used to show the kerbal walking to empty ground. A placed part now has its
  own recording: its ghost stands where placed and disappears when picked up, a part still placed
  at the end returns as a real vessel after a rewind (a picked-up one never spawns), and the
  kerbal left on EVA also comes back after a rewind.

- **Rewind-to-Launch no longer undoes another flight's Re-Fly from a stale save.** A rewind
  read the supersede rows, rewind retirements, death tombstones and merge journal back from
  `persistent.sfs`, undoing changes since its last write (e.g. re-flown flights showing again).
  It now carries all four from memory, like the rewind points; the rewound flight's own Re-Fly
  is still undone as before.

- **Recordings are no longer lost when the game closes right after loading or committing.**
  The immediate write on load or commit advanced each recording file's save counter past the
  save's, so after a close or crash before the next save, the next load dropped those recordings
  (sometimes a whole flight). That write now keeps the save's counter, so the next load accepts
  the file.

- **Missions: cloning a looping mission no longer leaves two loops on one flight.** Clone
  copied the Loop setting, giving a dead second loop and a log warning per rebuild. The copy now
  starts with Loop off but keeps the loop period and unit; the Clone tooltip says so.

- **A save interrupted by a crash no longer leaves a stray `.tmp` file next to Parsek's
  career files.** Only the recordings folder cleaned these up; the ledger, events, milestones,
  baselines (which piled up) and `settings.cfg` now delete their own leftover `<file>.tmp` on
  load. When the real file is missing, the `.tmp` copy is kept and logged with its path for
  manual recovery.

- **A dropped booster you switch to and fly no longer reports a distance of over 1000 km.**
  Part of its track is stored in metres relative to its sibling, which the distance read as map
  coordinates (a 5 km fall read about 1205 km). Distance and the end biome now come from its real
  map positions, and switching to it cancels its 60 s debris time limit.

- **Astronaut Complex: a stand-in and the kerbal it stands in for count as one active kerbal.**
  Stock counted both, so the header could read `Active Kerbals: 6 [Max: 5]`, hiring locked early
  and the next hire cost more. The held kerbal and his active stand-in now count as one seat for
  the header, hire limit and hire cost; the stand-in's dismiss tooltip says so.
- **Ghost replay no longer reports a placed ground-science part as shown.** The part-event
  log line for an EVA inventory placement or pick-up said the ghost applied it even when the
  ghost had no such part (always the case today); it now says `no-info-for-part`.

- **Space Center: the Administration building keeps stock's own reason when stock already
  refuses a strategy, and a strategy Parsek refuses now looks refused.** With all slots full,
  Parsek's reason replaced stock's; it now adds its reason only where stock would allow the
  action. The Accept / Cancel button is now dimmed while a Parsek refusal disables it.
- **Astronaut Complex: an applicant your committed timeline hires later shows "Hired on
  <date>" on its row.** The date went to a status line applicant rows never show; it now
  replaces the trait line under the name (the trait stays in the tooltip).
- **Astronaut Complex: a stand-in's row reads "Stand-in for Bill Kerman".** An active stand-in
  kept stock's "Available for next mission" although his dismiss button was locked; the row
  now says whose seat he is covering, in the Kerbals window's wording.
- **Stock screens: a button Parsek blocks now looks disabled.** The R&D Research / purchase-all
  buttons and Mission Control's Accept, Decline and Cancel looked clickable while blocked. They
  are now greyed while blocked and get their stock look back when the block lifts.
- **KSC facility menu: the Upgrade explanation wraps.** The tooltip on a blocked Upgrade
  button drew as one very long line to the left of the menu; it now wraps to short lines.
- **Mission Control: row labels fit.** A contract the committed timeline accepts or resolves
  reads e.g. "- Accepted on Y1, D03" or "- Completed on Y2, D114" after its title, instead of
  a long status the three-line row cut off; the detail panel still gives the full
  explanation.
- **Mission Control: the slot refusal names the contract's agent.** When offers share a title,
  "Accept is unavailable" now names the agent, e.g. "... from Zaltonic Electronics". It was
  missing when the save had no accept record, because Parsek looked while contracts still loaded.
- **Astronaut Complex: a stand-in's dismiss refusal says whose seat he covers.** It read "This
  kerbal is a stand-in in a reserved kerbal's replacement chain"; it now reads e.g. "Standing
  in for Bill Kerman, reserved by timeline for 'Mun Lander' until Y1, D09, 18:40." A stand-in
  who covers no seat right now reads "Kept as a stand-in for Bill Kerman, ..." (or "Kept as a
  stand-in for a reserved kerbal, blocked by timeline.").
- **Timeline: a kerbal's experience row reads "XP: Jebediah Kerman (Landed Kerbin, ...)"
  instead of the raw word "KerbalExperience".** The row had no Timeline display and logged an
  "Unknown GameActionType" warning on every rebuild; it now shows in the crew bucket.
  Supply-route ledger rows are now skipped instead.
- **A committed tech unlock now reaches the R&D tree when the Space Center clock passes it as
  the last committed event.** Such a node had its science charged but stayed locked, and could
  be bought twice. Those recalculations now also unlock every committed node at or before the
  current time (never re-locking or unlocking early) and apply its committed part purchases.
- **Buying a part no longer charges again for the identical parts the game gives you free.**
  Parsek booked each free same-node variant as a paid purchase. It now records the bought part at
  its entry cost and each variant as free (still re-applied on its date after a rewind). Older
  purchases keep their recorded amount.
- **Kerbals window: column text now starts exactly under its header.**
  Its body cells were plain labels under boxed headers, so the text sat 4px left of the
  header text (Roster: header text at x=289, body at x=285). Every body cell now uses the
  shared table cell style, including the label-styled link cells (the Last flight and
  Flights rows).
- **Real Spawn Control and the Log window: column text now starts exactly under
  its header.** Body cells lacked the header's 4px inset. They now share one table cell style
  with the header's padding (0px offset on every column), and the pinned header row sits in the
  same dark box as the rows.
- **Dev: the GUI mirror's Timeline `Career` view button no longer jumps to the Career window.**
  The page's launcher rule sent any control whose text spelled a window's name to that
  window. Only the main window's controls launch windows now; elsewhere such a control is
  routed as a view or state of its own window, or says there is no capture for it
  (`harness/tools/gui_mirror.py`, `routeClick`).
- **Dev: the GUI mirror names windows, tabs and states by what the game draws.** Windows read
  by their title without `Parsek - `, Timeline views by their button text and states by the
  control their step changed, instead of seam tokens; the token stays in the tooltip and keys.
- **Space Center: a refused research, contract accept, facility upgrade, hire or dismissal now
  says why, and when the item frees up.** The "Action Blocked" dialog and badge hovers printed a
  raw `UT 183420`; they now give a calendar date (`Researched on Y2, D114, 14:05, blocked by
  timeline until then.`), name the holding flight for a kerbal, and match each other.
- **Space Center: facility upgrades no longer stay blocked after the committed upgrade has
  happened.** The block now lifts once the clock passes the facility's last committed upgrade;
  research, contract and hire blocks likewise lift, and a flight still in progress never blocks
  a Space Center action.
- **Mission Control: a contract your committed timeline accepts later is marked on its own
  row and explained in its details, with Accept and Decline greyed out.** The hover-only badge
  is replaced by the row title (`Explore the Mun - Accepted on Y2, D114`), the explanation in the
  details and disabled buttons, re-applied on every list rebuild, Contract Configurator included.
- **Mission Control: declining a contract your committed timeline accepts later is now
  refused.** Declining it did nothing useful: the contract came back as active on the
  committed date anyway, and the decline could still cost reputation. The refusal says when
  the contract becomes active. Contracts the committed timeline leaves alone decline as
  before.
- **Space Center: the Administration building explains and refuses strategy actions that
  conflict with your committed timeline.** Early activation of a committed strategy, taking a
  slot a committed activation needs, a conflicting activation, or cancelling a strategy the
  timeline changes later are refused, with stock's greyed state and reason line (`Activated on
  Y2, D114, 14:05, blocked by timeline until then.`). Stock's own expiry is never blocked.
- **Space Center: committed strategy activations and deactivations now take effect in the
  stock game.** After a rewind, a committed activation was charged but never switched on, and a
  deactivation left it on. The strategy list now follows the timeline at each recalculation,
  including on load, without charging again.
- **After a rewind, a strategy's committed expiry no longer records a second deactivation.**
  With KSPCommunityFixes, the game expired the strategy again, doubling the Timeline row and
  warning on every recalculation. The committed deactivation now switches it off at its date
  before the game's expiry check runs.
- **Mission Control: cancelling an active contract your committed timeline completes,
  fails or cancels later is now refused, and its Active-tab row says so.** Cancelling charged a
  penalty, then wiped the later reward or charged a second penalty. The row now reads e.g.
  `Explore the Mun - Completed on Y2, D114` and Cancel is greyed with the reason. A contract
  whose only future is its deadline stays cancellable.
- **Space Center and VAB/SPH: buying a part your committed timeline buys later is refused,
  and a committed part purchase now actually takes effect after a rewind.** The part stayed
  unpurchased after its committed date, and buying it again charged twice. Its purchase button
  is now greyed with the reason, purchase-all skips it, and on the committed date it is marked
  purchased with no second charge. Nothing changes with the purchase-bypass option on.
- **Space Center: the facility menu greys out Upgrade, with the reason, when your committed
  timeline upgrades that facility later.** Instead of a surprise "Action Blocked" popup, Upgrade
  is greyed and its hover gives the same explanation; it returns once the last committed upgrade
  passes. Both name the building, never its internal id.
- **Mission Control: accepting a contract is now refused, with a reason, when a contract
  your committed timeline accepts later needs that slot.** Accepting pushed the committed
  timeline over the limit. Accept is now greyed with the reason (`Slot needed from Y2, D114,
  14:05 for 'Rescue Bill', blocked by timeline.`), Contract Configurator included; the slot count
  follows the committed timeline to its end. Decline stays available.

- **Automated testing: the reentry lane now checks that the parachute really opened, and
  flies a reentry where it can.** `B4-reentry-splashdown` now reads the chute's own state and
  both recorded stages; the craft was fixed to stage cleanly and reenter pod-only. No Parsek
  change.
- **Timeline strategy rows show the strategy's real name.** A hand-written id table never
  matched stock, so rows read e.g. "Activate: Outsourced Research Cfg". The Timeline now shows
  stock's title ("Outsourced R&D"), else the config name without `Cfg`.

- **A ghost passing through your vessel can no longer damage it.** Each ghost in orbit has a
  small invisible placeholder vessel that puts it on the map. When a ghost's path ran through
  a real vessel within a couple of kilometres of you, that placeholder could collide with it
  as the scene loaded, exploding the placeholder or breaking the real vessel into debris. The
  placeholder is now made fully non-physical as soon as the game loads it.
- **Docking two halves of one recorded flight back together now records both of them.** When
  the flown vessel kept its identity through the dock, the other half kept recording as if still
  in orbit, showed up as an unfinished flight and the commit tried to spawn it. The partner now
  comes straight from the dock event, so both halves end as docked.
- **A Rewind to Launch no longer loses (or brings back) the re-fly points of the flight.**
  Rewind points came back from the last full save, which could predate a split or a cleanup.
  They now survive a Rewind to Launch (and Warp to game start) exactly as they were, like the
  recordings. A rewind point in your future stays listed but its Fly button is disabled until
  the clock reaches that split again; its tooltip says so.

- **A launch Parsek refuses to attach to a resumed committed tree no longer leaves an idle
  copy of that tree parked behind it.** With a mod such as kRPC launching from flight, the
  refused tree stayed as a stash that could resurface as a merge dialog re-committing committed
  recordings. A copy that recorded nothing meaningful since the load is now discarded on the
  spot; one that did is committed instead (next entry).
- **A tree Parsek refuses to attach to a launch from flight is now committed, not left
  waiting to be overwritten.** A refused tree that is not an idle copy (never committed, or a
  resumed one with meaningful new recording) was lost at the next scene change. It is now
  committed at once, replacing a resumed mission's committed version in place, except during a
  Re-Fly or an unfinished merge. Stock KSP cannot reach this.
- **KSC building destructions and repairs are now part of the career history.** Repairs at
  the Space Center and destructions outside a recording were lost; both are now recorded the
  moment stock fires them, and a repair books its share of stock's funds debit. The Timeline
  shows one row per facility event with its total cost, and Parsek changes a building only when
  the history up to now contradicts it.
- **The Timeline names the contract on every contract row, and the facility on every
  facility row.** Completion, failure and cancel rows read `Complete: unknown +4375 funds`; they
  now take the title from the contract's accept (existing saves included) or store it, else read
  `Contract 7a726c83`. Facility rows use the stock name (`Upgrade Launchpad`), not the raw key.
- **The Timeline's Actions and Events tooltips describe the rows they actually toggle.** Each
  tooltip now lists what its toggle governs: Recordings (launches, separations, spawns, crew
  deaths), Actions (builds, hires, tech, upgrades, repairs, strategies, contract accepts and
  cancels), Events (milestones, completed or failed contracts, earnings, recoveries, destroyed
  buildings).
- **A launch started from flight in the first second or two of a flight scene no longer joins
  the tree of the vessel that scene opened on.** Parsek took the opening camera focus for a
  vessel switch, so a mod launch (e.g. kRPC) in that window was recorded inside the resumed tree
  and could rewrite committed recordings. The opening focus is no longer a switch, a switch
  restore refuses a fresh launch, and an F9 right after a scene load is no longer a switch.
- **A looped mission's first run is drawn again.** With a mission loop on, a Rewind to Launch
  showed nothing until the first copy started. Until then a looped mission now plays like one
  that does not loop (ghosts, map, watch camera, real vessel at the end); later loops stay
  ghost-only.
- **A looping recording's first run is real again: its vessel comes back after a rewind even
  while the loop is on.** The loop path never reached the end-of-recording spawn, so a rewind
  left no real vessel. Now the vessel spawns once, the first time the clock passes the end, with
  the usual checks, in flight and at the Space Center; later loops stay ghost-only.
- **A ghost whose vessel cannot spawn yet now stays visible while Parsek retries.** The engine
  removed the ghost in the same frame Parsek decided to hold it for the 5 s retry. The past-end
  cleanup now waits for the spawn policy, so a held ghost stays until the spawn succeeds or the
  hold times out (also while waiting for time warp to end).
- **A recording's loop period unit now survives a save and reload.** The unit (sec, min, hr or
  auto) was never saved, so reloads reset it to seconds and a Gloops recording lost its auto
  launch-queue place. The unit is now saved and restored; existing saves keep seconds until it
  is set again.
- **A kerbal whose committed flight ended with his recovery is free again once game time
  passes that recovery.** The hold never checked the clock, so he stayed hidden from the crew
  dialog forever and got a stand-in. He is now free from the recovery on (an unused stand-in is
  deleted, a used one retired), reserved again after a rewind to before it, and the Kerbals
  window shows `Reserved until <date>`.
- **Recovering a vessel frees the kerbals aboard it, including after the in-flight Recover
  button.** The flight was committed with the crew still aboard just before the recovery, so
  they stayed reserved forever (also for a Tracking Station recovery). A recovery of the vessel
  continuing a committed flight now ends their reservation at that moment; a rewind reserves
  them again, and a re-fly replacing the flight takes the record back.
- **A re-fly that saves crew who boarded before the rewind point now brings them back.** The
  death row was placed by the boarding time, before the rewind point, so the merge kept the crew
  Dead. Kerbal-death rows are now placed by the moment of death, so the merge refunds a death
  after the rewind point, in-session and after a reload. Two rare shapes are accepted limits
  (TOMBSTONE-ENDUT-SCREEN-LOW-LIMITS).

- **The crew a re-fly saved no longer die again on the next load.** The load-time rebuild gave
  crew rows new identities, escaping the merge's retirement, and the split left the Dead crew
  fates on the first half. Rebuilt rows now keep their identity and the fates move to the second
  half. Applies to re-fly merges made with this build; older merges are not repaired.

- **Re-flying the later part of a flight the recording optimizer split now retires its
  deaths at once, and a re-fly's retired flight no longer comes back.** Booked entries now move
  to the segment they belong to when the optimizer splits or joins, so a re-fly reaches the
  deaths and their penalty; the optimizer no longer splits a flight a re-fly replaced, which had
  replayed its tail and killed the crew again.

- **A re-fly's crew assignments are no longer dropped as duplicates of another flight's.** Any
  two crew rows under 0.1 s apart were treated as one, so a second re-fly of a slot lost its
  crew rows. Rows are now matched per flight and kerbal.

- **No more Parsek-attributed NullReferenceException while KSP quits from the Tracking
  Station.** Parsek's orbit-line repair hook rebuilt objects already being destroyed at
  shutdown. The repair now stands down once the game is quitting; nothing changes during play.

- **A supply route's overview line no longer disappears wholesale while a ghost flies one
  part of it.** The route line and ghost trajectory line take turns, but the moment the ghost
  drew any part of a flight the route line dropped that flight's whole path, so on a long
  delivery everything outside the current leg vanished. The hand-off is now leg by leg;
  single-leg flights are unchanged.

- **A reputation award earned during a flight is no longer counted twice on a career
  Parsek first meets mid-game.** The starting reputation read from the live game already held
  the flight's awards, which were then added again (a +1 milestone came out +2). Awards earned
  before that reading are now marked as already counted, and Parsek waits for a milestone's
  delayed reward before reading. Older saves behave as before.

- **Ghost cabin lights work again on replayed flights: a pod's or docking port's lit
  interior now lights up on the ghost the way it did on the flight.** Colour-change lights
  (Mk1-3 pod cabin, Clamp-O-Tron ring) are defined only in the part config, which Parsek never
  read, so every recorded light switch was dropped. The ghost builder now reads the config too.

- **Permanently-fixed solar panels no longer fill recordings with panel-deployed events
  that can never show anything.** Fixed panels such as the OX-STAT got a "deployed" event on
  every recording. Recorder and ghost builder now share one rule for panels with no pose, so
  these events stop; folding panels and a broken fixed panel record as before.

- **A flight you continued by clicking Switch-To now answers as ONE flight everywhere,
  so its Unfinished Flight row cannot be shown and then quietly closed.** The qualify and
  is-open checks read different segments of the flight; both now walk the same path. The seal
  confirmation now names the flight's real ending instead of "Unknown". Real splits still end
  the walk as before.

- **Parsek settings are no longer editable from KSP's own Difficulty Options screen,
  where the edit was quietly thrown away.** Changes there reverted at the next load because
  Parsek restores its own settings file. The stock screen no longer lists Parsek; every setting
  remains in Parsek's Settings window, and stored values are kept.

- **Table cells now sit under their own column headings in Real Spawn Control and the
  Log window.** Headings and rows started from different points, shifting tables by 8 px (Real
  Spawn Control) and 4 px (Log). Both halves now share one row container, the heading row
  reserves the scrollbar strip, and Real Spawn Control always shows its scrollbar. The Missions
  window was tracked separately.

- **The strip reserved for the scrollbar was five pixels too narrow, so the fix above left
  every pinned heading row that much wider than its list.** The strip is now computed from
  KSP's own skin (scrollbar width, its gap and the last cell's gap: 20 px), which also aligns
  the Recordings tab's data columns. The Missions tab keeps its own reservation.

- **The user guide no longer describes controls the mod does not have.** Five passages
  described missing controls (a Timeline loop toggle, a count footer, a Tracking Station ghost
  setting, left-click icon pinning, auto-merge / auto-record toggles). Each now says what ships,
  noting deliberate removals; Diagnostics gained two missing tracing switches. Guide-only.

- **Archiving a folder can no longer bury a flight you could still re-fly.** The folder
  checkbox archived every recording inside, Unfinished Flights included. It now refuses and
  says how many Unfinished Flights the folder holds, and the per-row refusal now blocks only
  hiding, not un-archiving.

- **The Timeline's "R" button no longer offers to rewind a launch from a row that is not
  the launch.** Every branch row (EVA, booster, probe) drew a button that rewound the parent
  launch. The Timeline now follows the Recordings table's rule: one button per launch, on the
  launch (none when the launch is archived).

- **The "Mission Outcomes" rows in the Kerbals window now open the Timeline they promise
  to scroll.** With the Timeline closed the click did nothing visible. It now opens the
  Timeline and scrolls it.

- **Basic mode no longer leaves one loop-authoring click on screen.** The Missions tab
  chapter header's loop tick box is now a blank cell in Basic, and in Advanced it gained a
  hover text explaining its three-state "[~]" marker.

- **The simple/full interface setting now actually governs every button it claims to.** The
  Timeline, Missions, Logistics and Settings buttons were listed as switchable but drawn
  unconditionally; they are now wired (nothing moves, all stay visible in both modes), and the
  mode-change log line names the surfaces a mode hides.

- **Two readouts that could not tell you apart from each other now can.** The Missions
  window's greyed Delete hover now names which of three reasons applies, and says nothing when
  Delete works. The Settings rewind-point disk line now reports a failed folder read instead of
  "0 B, 0 files".

- **Three Settings and main-window labels now say what the buttons behind them do.**
  "Defaults" now also resets the ghost-audio slider and its hover names the setting it leaves
  alone; the Test Runner text explains that Ctrl+Shift+T opens a separate runner; the main
  Settings button names what the window has. The hover-text length gate covers the main window
  and Timeline again.

- **A flight you could still re-fly no longer loses that option the instant it is
  committed.** The commit-time phase split moved the flight's ending onto a new segment
  without its "still re-flyable" mark, so the Unfinished Flights row vanished and the rewind
  point's quicksave was deleted. The mark now travels with the ending through split and merge.

- **Parsek's markings on the Mission Control contract list now appear at all.** On KSP
  1.12.5 they were never drawn: Parsek expected the contract on each row but the game wraps
  it. Parsek now reads the wrapper (and still accepts a bare contract).

- Every one of the 112 groups of in-game tests is now driven by an automated run. The
  crew-reservation tests run on a recorded-flight save carrying Parsek-spawned craft, and the
  hover test moves the pointer itself (Windows only). Test-tooling only.

- Four more groups of in-game tests now run unattended, three for the first time, on new
  career, supply-route and Space Center career saves, covering 110 of the 112 groups; the ghost
  part-effect tests also run. All flew green first time. Test-tooling only.

- The automated test rig now waits for the game's own flight-ready event before the next
  in-game test after a reloaded flight, which used to wipe post-switch tests' armed watch on
  orbiting or landed craft. Test-tooling only.

- The automated test rig's `RunTests` command can now run several in-game test categories in
  one session (`category=A,B,C`), each with its own tally line; malformed lists are refused.
  Test-tooling only.

- **A mission whose flight-path file is missing is no longer deleted from the save.** The
  carry-through for unwritable missions also discarded any recording missing its file, which
  is exactly why a mission is unwritable, so the whole mission could be dropped. A recording
  still in the mission is now kept (loading as an empty flight you can delete). Found by the
  in-game census.
- **Your kerbals' experience from a recovery is never booked against the wrong flight.**
  When two same-named flights cannot be told apart, Parsek now leaves the experience unbooked
  and logs it instead of guessing (funds and science are still paid in full). Every recording
  now notes its launch identity as it is written, so a continued segment is never anonymous.

- **A duplicated stretch of orbit left in older recordings is now cleaned up when the save
  loads.** An older version could write one coasting stretch three times, which the recording
  checker reported forever. Loading now drops copies only when the remaining pieces describe
  exactly the same minutes and orbit, in memory only, so supply routes keep running; ghosts
  and the map are unchanged.

- **A supply route's map line now draws the whole journey, not just the launch.** A route
  remembered each flight by its first segment only, so the line skipped everything between the
  ascent and the destination. It now follows every segment (still omitting a re-aimed
  interplanetary transfer), stands down only over the stretch the ghost's own line shows, and
  agrees with Parsek on which craft owns a docked flight.

- **Loading a save no longer stops your supply routes.** A load-time repair of older
  recordings rewrote their files, which made routes built on them stop as changed. The repair
  now happens in memory only; a genuine change (rewind, re-fly, merge) still stops its routes.

- **A supply route no longer follows the wrong craft home when something is parked at its
  destination.** A dock could merge the base under the visitor's id, so the route moved onto
  the visitor and followed it away. Routes now record the destination's launch identity and
  recognise it inside a merged craft. Routes made before this are unchanged.

- **A supply route can no longer mistake a fresh copy of a craft for the depot it was
  built to use.** Every launch of a craft file shares its id, so a new copy at the depot's
  spot was accepted. Routes now remember the depot's and destination's actual launch and refuse
  a provably different one, falling back to the dock-point search. Older routes are unchanged.

- **Housekeeping: a route whose destination has gone missing no longer re-searches every
  part of every craft in the game, every frame.** For orbital destinations the search repeated
  while the Logistics window was open; it now runs at most every couple of seconds, and again
  on any dock or undock.

- **Test housekeeping: two harmless warnings an unattended supply-route check left in
  every log are gone.** The check now builds its practice craft before recording starts. No
  game change.

- **A supply route whose flight waits somewhere now counts the wait the same way the
  ghost you watch does.** The route's delivery clock ignored holds the ghost pauses for, so a
  delivery could be credited to the wrong repeat. Both now read the same clock. Only inter-body
  routes wait, so no existing route changes.

- **A craft you undock from no longer records itself as having travelled hundreds of
  kilometres while sitting still.** An empty stub at the undock let parent-relative metres be
  saved as latitude and longitude (a still rover read about 735 km). The stub is gone and the
  distance uses real map positions only; old recordings repair their point list on load but
  keep the stored distance figure.

- **A supply run that loaded its cargo before you came back to it can now become a
  route.** Returning to a docked tanker starts a fresh recording that never sees the fuel come
  aboard. Parsek now reads the loading from the craft's previous recording when it shows cargo
  coming from the craft you undock from; merely undocking with cargo still proves nothing.

- **Test coverage: the entry above is checked by a flight that runs unattended, and the
  check has been shown to fail when the game gets it wrong.** A third in-game check flies the
  previous-recording pickup and its refusal; it flew green and a mutated copy failed there.

- **Taking a dropped part's last piece into a kerbal's inventory no longer reads as a
  crash.** Pocketing a vessel's last part during EVA construction sealed it as Destroyed. It
  now ends as **Disassembled**: a settled ending, not a crash or a recovery, and a later
  same-named recovery no longer rewrites it. Real crashes are unchanged.

- **If the craft a supply route delivered to is gone but another craft stands where it
  was, the route now moves to that craft and tells you once.** The stop is rebound to the
  craft found within 500 m, with a one-off message ("... not found, now delivering to Mun Base
  II"); the same applies to a pickup craft. It never transfers onto its own transport.

- **A held supply route now tells you HOW MUCH fuel is missing instead of claiming the
  depot is empty.** The hold now reads e.g. "B is short 108.8 LiquidFuel" in the detail line
  and Status cell, and survives a reload. When a route is held is unchanged.

- **A rover route that never leaves the ground is no longer delayed to line up with an
  orbit.** Parsek used a landed (or flying, or climbing) craft's nominal orbit as a timing
  reference, stretching a 163 s surface run to 549 s. Only a craft whose orbit stays above the
  atmosphere or ground is now a timing reference; the log names any craft passed over.

- **Supply routes: where a delivery's cargo came from is now worked out from what the
  craft actually DID.** No Base or Station label is needed: the origin is the craft the
  transport took cargo aboard from. Parsek now identifies the transport from the witnessed dock
  and cargo flow rather than the camera, so neither the transport nor a destination is ever
  recorded as the source, whichever craft kept its name after the undock.

- **Moving a stored part between two docked craft no longer kills the supply route.** KSP
  rewrites an item when it is handed across, so exact-fingerprint matching saw cargo from
  nowhere. Stored cargo is now counted by kind (part, variant, tank fill). Routes built before
  this over stored cargo stop once with "source changed" and must be re-created.

- **Test coverage: two hand-flown supply relays are now saved test subjects, the lanes
  over them check that the game ACCEPTS both, and all three have been run for real and
  passed.** Three rovers on the KSC shore relay fuel and cargo; the second save keeps its
  deliberately wrong origin notes and is prepared at the start of a round, so one full
  delivery runs. Nothing player-facing changes.

- **Automated testing: three new checks now watch the between-planets supply route
  the map fix restored, and they have been proved able to fail.** Flight map, full map and
  tracking station lanes pass unattended and forbid the old wrong answer; duplicate orbit
  stretches were trimmed from the test copy. The coast gap is not yet proven.


- **Automated testing: the suite now has a saved campaign carrying a supply route
  that runs between two planets.** A hand-played KSC to Duna-orbit depot campaign is now a
  pruned-copy fixture, with a checker that fails if it stops being the right subject.


- **Map view: a supply route that runs between two bodies now draws its line again.**
  KSC-to-Duna-orbit routes drew nothing: the renderer classified routes by a dispatch period
  always stored as zero and declined them as malformed. It now classifies by the route's endpoint
  bodies and draws the launch and arrival paths (the coast stays with the mission ghost).
  Same-body routes and saves are unaffected.

- **Automated testing: a test case that recovers a landed craft now waits a fixed moment
  before doing it, so it always produces the same number of recordings.** Its recovery sat on
  the five-second split threshold; it now waits twelve seconds, a copy keeps the old timing,
  and unit tests cover the threshold. Nothing in the game changed.

- **Automated testing: a flight can now drive part actions on a scripted timeline, and
  the replay of each is checked family by family.** Missions can fire lights, gear, bays,
  panels, antennas, drills, chute cuts and action groups; a new case rewinds and fails if a
  recorded family does not replay on the ghost. It flew green and found three real issues.


- **Test coverage: two supply routes competing for the same depot are now checked
  automatically.** Two in-game checks confirm a reservation holds back exactly what the first
  route will take, and frees it when that route is deleted. Nothing player-facing changes.

- **The log now says, per part family, whether a recorded event actually reached the
  ghost.** Each family writes one summary line per playback interval with the part, applied
  and skipped counts and the skip reason, so a silently dropped event no longer looks like one
  that worked. Playback itself is unchanged.

- **Test coverage: the start-docked supply-route origin now has an automated subject.**
  Two in-game checks fly a transport starting docked to a landed base plus a no-origin
  control; they found the two faults fixed below and now check the origin survives a reload.

- **A supply run that starts already docked to a base now records where it started
  from.** The check looked for a part parented to another vessel, which never happens after KSP
  merges a docked pair. The recorder now reads the docking port's own record and stamps the
  pair's position and body as origin; editor-joined, self-docked and undocked ports and pad
  clamps are excluded.

- **A start-docked supply run now keeps its origin when the recording is saved.** Nothing
  carried the origin onto the kept recording. The first stop with an origin now sets it, and
  no later stop, split or merge can overwrite or blank it.

- **The recorded origin is now the DEPOT the transport docked into, not whichever half
  of the pair KSP happened to keep.** Parsek reads both ports' pre-dock owners and names the
  half typed Base or Station, by a launch-unique part id that dispatch looks up first. An
  untyped base records no origin (set its type in the tracking station); the log says so once.

- **Restructuring the recordings list mid-session now tells every index-keyed
  consumer.** Mid-session merges, splits and Re-Fly tip inserts shifted list positions
  without telling anyone, so ghosts, held ghosts, map icons, watch mode or continuation
  sampling could point one recording off. The store now bumps its state version and raises
  removing / removed / inserted notifications that every consumer shifts from.
- **Every other way a recording leaves the list mid-session now shifts that state
  too.** Re-Fly discard, rewind rollback, quickload tree replacement and Space Center deletes
  now use the same notification, so a Space Center delete no longer leaves ghosts playing a
  neighbour's trajectory, and the recordings table tracks pending row actions by recording
  identity instead of row number.
- **The funds and science tooltips now say when the pool is short instead of
  "Reserved: 0".** An over-committed pool now adds a `Short by` line, and a negative balance
  shows the signed `Balance` instead of `Total: 0 / Reserved: 0`.

- Send on a route that visits SEVERAL destinations now stops after that one round, instead
  of restarting at the next drop-off of the same round. A route that stops mid-tick also no
  longer starts a fresh round (or catch-up lap) in that tick, so nothing is dispatched or
  charged after you pause it.

- A Send whose run turns out to have already been delivered (a crash or a
  reload landed the delivery but not the pause) now says so on screen instead of
  stopping the route in silence - the one resolution where clicking again was most
  tempting, because nothing visibly happened.

- Send on a COLLECTION route - one that only picks cargo up and brings nothing out - now
  stops after that one round, like every other route; before, it kept looping because no
  delivery ever answered the click.

- In career, a route flown by a craft whose recording begins with a stub (e.g. a rover
  driven off the pad) was dispatching for FREE, priced from a craft never captured. Parsek now
  prices it from the run recording that did capture the craft, billing only the transport's
  parts (never the base), and keeps pricing after a reload; an unpriceable route says so in
  the log.

### Dev

- **Automated testing: S4.4 waits for the Re-Fly recorder instead of racing it, QL-2b drops a
  redundant pad, and TA-5 is closed.** `RecordingState` takes `awaitRecorderLive=refly` to
  hold the read until a recorder and a Re-Fly session are live; S4.4 uses it. TA-5 is closed
  as unreachable. No product change.
- **Automated testing: the whole F9 check in one lane (QL-2b new) on a career twin of the GS-1
  pad.** `QL-2b-quickload-booster-career-reward-not-paid` checks that an EVA milestone abandoned
  by an F9 is retired and never paid again, on host `career-gs1-two-stage-pad`. Flown green on
  its first flight. No product change.
- **Automated testing: the F9 checks automated (QL-2 new, QL-3 and QL-4b extended) and the
  rewind fixtures production-shaped.** `QL-2-quickload-career-recovery-not-paid` checks that a
  recovery payout after the F5 is not paid (flown red by a product finding); the rewind test
  corpora now link their split branch point to a persistent rewind point. No product change.
- **Endpoint part adoption behind the Logistics `Update parts` button.** A press stores each
  resolved route endpoint's current parts on the route (`ADOPTED_ENDPOINT_PARTS`), taking on a
  docked composite only foreign clusters smaller than the endpoint itself, and the part scope
  reads that set first. The button is greyed while a run is in flight.
- **Lane fixes from the release verification flights.** CI-3 and CI-4 expect no SubOrbital
  recording since #2015, L5 and L3 accept 2 or 3 recordings, and RR-1 waits for the flight
  scene to load before stopping. No product change.
- **Load reconcile policy table and wiring gate (TA-W).** `LoadReconcilePolicy` names every
  kind of load and holds today's decision per load kind and state category, with filed defects
  as known gaps; each load logs one `[LoadPolicy] Load classified:` line.
  `LoadReconcileWiringGateTests` pins the wiring. No behaviour change.
- **Automated testing: a seam verb presses Esc, Revert and the Re-Fly revert dialog, and a lane
  checks that Discard Re-fly keeps the Unfinished Flight (QL-5).** New verb `ReFlyRevert
  choice=discard|retry|cancel` drives Parsek's revert dialog through stock's Esc menu;
  `QL-5-discard-refly-keeps-unfinished-flight` (never flown) checks that a discard keeps the
  rewind point and the booster listed. No behaviour change.
- **Automated testing: the F9 lanes flown, and specs fixed for faster seam polls.** QL-3,
  QL-4, QL-4b and QL-4c flew green on main; specs whose waits shrank when an inert step became
  one frame (PR #2017) were fixed. No product change.
- **Automated testing: the warp command waits in any scene, and 1x waits are no longer counted in
  idle steps.** `WarpToUT` now works at the Space Center and Tracking Station, waits out the
  post-load physics hold, and `maxRate=1` is a lock-free 1x wait; 43 lanes now use it (42
  re-flown green), and a check refuses long unannotated idle runs (todo
  HARNESS-FAST-POLLS-SHRINK-INERT-STEP-WAITS). No product change.
- **Automated testing: lanes for a booster quickloaded back into the air (QL-4, QL-4b,
  QL-4c).** Nightly, flown green 2026-10-07. QL-4 quicksaves with the GS1 booster under its
  parachutes, commits the flight in flight, then loads the quicksave: the booster must be recorded
  down to the ground and committed Landed. QL-4b (load from the Space Center) and QL-4c (game
  saved between commit and load) cover the committed-after-a-save routes.
- **Automated testing: the player docks with a ghost-chain tip spawned through Real Spawn
  Control (CI-9).** New nightly lane `CI-9-chain-tip-dock`: "Warp to Spawn" spawns an orbital
  ghost-chain tip beside the focused Kerbal X, which docks to it; it gates the Dock branch point
  and the dock superseding the tip's committed spawn. Its flight found the orbital spawn-position
  bug (see Fixed: "Warp to Spawn puts an orbiting vessel where its ghost stood").
- **Automated testing: PWR-3 (recording under physics warp at the High density) is armed;
  every registry coverage cell is now claimed (251 of 251).** Its two quarantining findings
  were fixed in the recorder (see Fixed: "a sample taken when a frame runs long"), the
  quarantined flight passed unexpectedly, and the lane now gates without an expected-fail
  block and claims D2 `physics-warp-high`.
- **Automated testing: recording under physics warp, at every sampling density.** Three new
  nightly lanes, `PWR-1/2/3-physwarp-ascent-{low,medium,high}`, fly the LKO ascent and an orbital
  coast under physics warp at each `samplingDensity` preset and gate recording quality through a
  new `[expectations.recordings.sampling]` saveParse block. Low and Medium fly green; High was
  quarantined on two filed physics-warp findings.
- **Automated testing: the D18 player-action seam pair.** Two new automation-only seam verbs:
  `RealSpawn rec=<id>` presses Real Spawn Control's "Warp to Spawn" for one recording, and
  `Recover pid=<pid>` presses the stock Recover button for the active vessel. Each refuses,
  pressing nothing, when its button is not available. No lane yet.
- **Automated testing: `Recover pid=` literal range check.** The pre-launch spec check now
  rejects a literal pid above the uint maximum or written with non-ASCII digits, which the seam
  would refuse in game. The RealSpawn / Recover lanes stay unflown (todo
  D18-REALSPAWN-RECOVER-SEAM-VERB-PAIR).
- **Automated testing: the wide windows at 1280x720.** New automation-only `UiAction op=state
  window=missions key=scrollX` drives the Missions window's horizontal scroll, and `op=rect` now
  applies the window's screen fit. New operator-tier census lane
  `GUI-29-census-wide-windows-1280` photographs Missions and Logistics on a 1280x720 frame.

- **Removed the unused per-recording and per-milestone resource-cost helpers.**
  `ResourceBudget`'s cost helpers had no caller outside unit tests since the ledger took over
  funds, science and reputation; they are deleted with their tests, and `ResourceBudget.cs` now
  holds only `BudgetSummary`. No gameplay change.

- **Automated testing: PersistentRotation on the modded-compat instance, a `SpinVessel` seam
  verb, and lane MC-5.** Profiles can now name a pinned optional mod, provisioned and re-hashed
  through the shared artifact cache; modded-compat now requires PersistentRotationUpgraded
  1.9.2.1 (GT-8 closed). `MC-5-persistent-rotation` records a spinning Kerbal X through rails
  warp and replays it; it is armed and completes registry coverage (246 of 246).

- **Automated testing: a `WarpToUT` refused because time warp is locked now names who holds
  the lock.** The `warp-locked` refusal log line gains a `holders=` field listing the input locks
  that block time warp (or `none`); the seam response is unchanged.

- **Automated testing: a quarantine for one log-contract defect no longer hides other
  log-contract failures in the same test.** The expected-fail block takes an optional
  `mismatches` list; with it, a run reads EXPECTED-FAIL only when its failing checks are exactly
  that list. Without the list behaviour is unchanged. Test tooling only; no gameplay change.

- **Removed the chain-segment commit path, which always-tree recording never reaches.**
  Since every recording runs in a tree, the old chain-segment commits (at EVA, boarding, docking,
  boundaries and vessel switches) could never fire. They are removed; behavior is unchanged and
  chain metadata on saved recordings is still read and played back.

- **Removed the chain identity and continuation-sampling state the chain-commit removal left
  behind.** Nothing set it any more, so every read saw an empty chain. `ChainSegmentManager` and
  the unsaved continuation rollback fields are removed; the chain data saved on recordings is
  kept and still played back, and the save format is unchanged. No gameplay change.

- **Dev tooling: the fixture harvest clears rewind-save names inside rewind-point
  quicksaves too.** `harness/tools/harvest_bdock_station.py` now clears every `parsek_rw_` save
  name in `persistent.sfs` and in every rewind-point quicksave, so no fixture needs a hand edit,
  and refuses when such a name appears in any other form.

- **Research: a structural study of `GhostMapPresence`.**
  `docs/dev/research/ghostmappresence-extraction-research-2026-09-22.md` inventories the
  14k-line class (clusters, state footprint, callers, pure pool, tests and gates that pin
  the file) and ranks eight extraction candidates beside a do-not-extract list. Read-only
  evidence; no code moved.

- **Dev tooling: the architecture viewer now reports SIZE, and stops mis-attributing a
  partial class to one file.** `scripts/arch/archview.py` gains a size layer (largest files and
  types, long methods, static state, a rule table suggesting where a refactor would start), and a
  partial class now carries all its files, so `ParsekFlight` and `GhostMapPresence` show up as
  hotspots. Report-only tooling; no gameplay or build change.

- **Dev tooling: the architecture findings report is now the atlas.** The hand-written
  findings HTML is retired; its findings and ranked opportunities now live in
  `scripts/arch/atlas.toml` and render in `atlas.html`, with `--check` flagging stale entries.

- **The non-loop live-PID grep gate's two arms agree again, and a test keeps them in step.**
  The pwsh script and the Linux managed fallback forbade different (and nonexistent) names; both
  now forbid the same pattern, a new test fails on any difference, and the managed scan now
  matches case-insensitively like the pwsh arm.

- **Dev tooling: a code and test counting script.** `python scripts/count-code.py` prints
  line counts per repository area and the test totals (xUnit, in-game, Python, scenario specs);
  `--json` gives the same for scripts. Nothing in the build or tests depends on it.

- **Test tooling: ten open decisions about the automated-test coverage registry were ruled
  and applied.** Two new coverage cells were added and claimed, one cell was renamed to what a
  vessel switch really does, four lanes moved to the nightly rotation, and a new check pins each
  lane's game mode to its fixture. No gameplay change.

- **Docs: GUI inventory and feature-exposure design doc.** `docs/dev/design-gui-inventory.md`
  is the condensed structural map of every player-facing surface and of what the backend
  exposes through it, measured 2026-09-11 against `4eb427e9e`; the two raw census passes it
  condenses are committed beside it as `docs/dev/research/gui-inventory-2026-09-11.md` and
  `docs/dev/research/gui-feature-exposure-2026-09-11.md`. Documentation only, no code change.

- **An unreachable "Create Supply Route?" dialog removed.** Nothing could open it since its
  post-commit hook went away. Creating a route from a flown flight works as before, from the
  Logistics window's Candidates list or the prompt on the main window.

- **Seven more unused internals removed, three of them able to delete recordings.** Four
  recording-store operations with no caller outside their tests (two of which deleted whole
  chains of recordings) are gone, as is a pre-spawn collision warning that nothing ever rendered.

- **Five dead code paths removed after the GUI census named them.** A hard-wired rollback
  switch, an unused "Tracking Station" interface mode, two uncalled helpers, a skipped tooltip
  branch and the pre-2025 recorder-fidelity settings migration. One visible effect: a settings
  file that still carries the pre-preset keys now reads as Medium.

- **An in-game test left a merge journal installed on the live scenario when it failed,
  and three later tests failed because of it.** The merge-interruption test now restores the
  journal and session marker in a finally block, and skips with a named reason when the re-fly
  it needs was not concluded. Test-side only; no gameplay change.

- **Roadmap gaps G1 (route-driven rendering) and G3b (the surface endpoint fallback at
  a render surface) are closed on measured runs.** `V18T` now gates the route-owned cadence and
  docked station endpoint, and new lane `V27M` shows a rebound surface route stop while every
  render surface still draws from the recordings. Harness and docs only; no gameplay change.

- **A finished test flight now keeps its own copy of the save it produced, so a second
  session on the same machine can no longer destroy it.** A sibling flight on the same save
  template used to wipe the result seconds after the lock was released. Each flight now copies
  its save into its own results folder while holding the lock (newest three per test kept), and
  fixture tools read from there.
- **Running the test suite can no longer rewrite the committed timing record.** The cells
  guarding the cross-run duration ledger now work on a scratch copy and check that the real file
  is untouched.
- **The rule that stops a mission from timing itself against a craft that is on its way
  back down now has a test that actually watches it happen.** A new in-game test reuses the
  parachute flight and runs the mission-timing checks while the capsule hangs under its canopy.
  Flown: the airborne craft's below-ground orbit was refused, and the landed-craft half stood
  aside as expected. Test tooling and docs only; no gameplay change.

- **A test can now stage a delivery target whose cargo racks are completely full, so
  the last untested way a supply run can be turned away is finally reachable.** A spec can fill
  every free cargo slot by copying a part already in the save. The new lane flew twice: the run
  was refused over the full racks with no fuel delivered, and its save-structure tally is now a
  hard check, proven to fail on a deliberately broken copy.

- **Two test lanes now pin the rule for a supply route whose destination craft is
  gone: it moves to the craft standing on the spot, but never to the craft that was
  carrying the cargo.** The route re-points at the nearby craft and the save names it; a second
  lane removes both other nearby craft and checks the route refuses to deliver to its own
  transport. Both lanes flew green on the first attempt.

- The same per-scenario setup now covers two more situations a supply route can meet: a craft
  dropped from the save entirely, and a career funds balance. Three new lanes over the first
  rover save use them: a destination out of cargo space rather than tank room, a career route
  that cannot afford its first dispatch, and a deleted delivery target (the fall-back hands the
  delivery to the craft parked one metre from the recorded dock). All three pass.

- **A supply run's cargo list was being counted from the wrong place, and two green
  test flights had not noticed.** The rover-save delivery moves three stored items, not two; the
  tests had copied the count from a summary line and a run that ran out of room. The count is
  now derived from the recorded dock on every run. Nothing in the mod changed.

- **A delivery whose destination craft no longer exists is handed to whatever craft
  is parked where it used to be.** Measured, not fixed: the fall-back search does not check
  identity, and the route's record still names the vanished craft, so nothing says where the
  cargo went. Filed as a design question for the next pass.

- The automated-test harness can now set a save's LIVE endpoint state per scenario, so the
  supply-route edge cases are eight lanes over ONE committed save instead of eight near-identical
  saves. A scenario states the craft, resources and cargo-container handling it wants; the
  harness applies it to its throwaway copy and refuses before launch on anything it cannot apply.
  Only live craft state is touched, never Parsek's recordings.

- Added eight harness lanes (`RVR-8` through `RVR-15`) covering the rover-relay dispatch gate's
  edges over that one save (second cycle, landed relay span, source empty / partial / cargo
  missing, destination full / partial / empty) and flew all eight; none of the failures along
  the way was a Parsek defect. `RVR-7`'s route counters are promoted from reported to enforced.

- Two things the round established that are worth carrying forward. **A test that greps the
  built mod for a marker cannot tell that a method has been emptied out**: only the method's
  compiled size or a behaviour test shows it. **A number copied out of a play session's log is
  not the number an automated run prints** for the same quantity: two lanes now pin only the
  digits the two routes share.

- Added a build-time check that Parsek never starts a background thread. The game pins its
  main thread to dot-decimal formatting and a thread started from the mod would not get that
  pin, so a grep gate now fails the test suite on any thread-start construct in the mod source
  (zero hits today; Linux CI runs the managed fallback). Nothing player-facing changes.

- Recorded why a landed flight sometimes leaves one recording and sometimes two. A stop at the
  end of a flight gets its own recording only if it lasted at least five seconds, and three test
  runs recovered the craft at 5.3, 5.9 and 4.8 s. The behaviour is deliberate; the test now
  accepts either count. Nothing player-facing changes.

- Proved on a real flight that a recovery is credited to the right flight. A run over the new
  two-launch career dropped the earlier launch's same-name recordings by launch identity and
  credited the recovery, including the crew's experience entry, to the flight just flown.
  Nothing player-facing changes.

- Built the test save the recovery-credit check needed, and pointed its test lane at it. The
  new career save, assembled by script from two moments of one career, has the earlier flight's
  recordings but not yet the spent science, so the test mission reaches the recovery step.
  Test-only; nothing player-facing changes.

- Corrected the automated-testing record for the rover supply-route test batch. Its notes,
  status tag and the status summary now say it flew twice and passed both times. Nothing
  player-facing changes and no test moved.

- Corrected the automated-testing record for the watch-mode distance probe. Its notes and
  status table now match the flight: refused at 1,064 km, followed at 0.46 km. Nothing
  player-facing changes.

- Wrote down why a supply route between two different planets cannot yet be proven by an
  automated run, and found a real problem in the process. The transfer-window length a route
  uses to tell same-planet from between-planets is always written as zero, so a between-planets
  route reads as inconsistent and its map line is not drawn; scheduling is unaffected.
  Documentation only (`docs/dev/research/g10-interbody-route-feasibility.md`).

- Added an automated-testing lane for the supply-route-across-a-rewind question, plus the
  harness plumbing it needed: the rewind seam verb now accepts "the most recently committed
  flight" as a target. The lane flew green and confirmed the pre-written behaviour: the route
  stayed, its schedule wound back, its armed one-shot dropped, the later charge was retired, and
  it came back paused because a pause was the last thing the surviving timeline recorded.
- The autotest harness's save-structure verifier now reads SUPPLY ROUTES out of a produced
  save. `harness/lib/saveparse.py` parses `ROUTES` and its sibling lists into a new
  `[expectations.routes]` block (counts, stops, statuses, identities), report-only unless a
  scenario opts in; a route the game would drop on load is always a hard mismatch. The
  tracking-station route lane arms it.

- **A supply route to a surface base does show its path on the map, and two
  different renderers both draw it.** A new census lane opened the map over the rover-route
  save: on some frames the route overview draws the path and on the rest the replaying ghost
  does, so the path is never absent. The lane now pins both halves of that handoff.

- The lane is also the first anywhere to drive the map-view seam verb, which made
  the map-gated half of the ghost trajectory renderer observable on a surface
  subject for the first time. It published ownership exactly as the orbital case
  did, so a standing note about that half being unmeasurable is narrowed to the one
  thing still unmeasured - a manifest counter, not the behaviour.

- Noted, not fixed: the render-composition manifest is per-scene by design, and a
  lane that observes in flight and then exports from another scene reads zeroes for
  everything the flight scene measured. The lane above reads its numbers from the
  log instead.

- The lane flew three times and measured the same thing every time. The middle run found a
  test mistake (it pinned a route id generated fresh each run), and a deliberately broken copy
  failed on exactly the broken check.

- The harness's H-series batch-wiring family now decides membership from the
  scenario itself instead of from its id. The check read "an H-numbered scenario
  drives an in-game test batch", which was true of all 43 members and is false for
  the render-census lane above, so a scenario with no batch would have been pulled
  into a family whose every assertion is about a batch's category and tally.

- The agent instructions now scope the invariant-culture formatting rule to what actually
  needs it. KSP pins the game's main thread to the `en` culture and Parsek runs no other
  threads, so in-game log lines are correct as written; only serialization and strings a unit
  test reads need invariant formatting. No behavior changed.

- The automated-testing suite gained its first surface supply-route subject, and with it the
  harvest three existing lanes had been asking for: a hand-flown pair of genuinely distinct KSC
  rovers, so two route-proof checks finally run. Its lanes cover logistics, the first automated
  route creation and delivery, and a career copy that saw a launch charged and a second refused.
  New in-game checks also build their own docking target, so five route sessions need no flight.

---

## 0.10.4

### Highlights

- **Long careers no longer silently lose accepted contracts, and the ones already
  lost come back.** Contracts recorded how long you had to finish instead of when they were due,
  so in a long career every accepted contract read as overdue and vanished. Contracts now record
  the real due date, older careers are repaired once on load, and lost contracts are restored.
- **A tech node you have researched can no longer be quietly re-locked.** If
  Parsek's own science arithmetic came up short at a node's purchase it used to
  strip the node - and the parts you had paid entry costs for - out of the R&D
  tree, leaving a tree that looked perfectly normal. It now keeps the node and says
  so loudly in the log. Re-locking a node for a real reason still works.
- **A quickload can no longer cost you a mission.** A whole mission could disappear from your
  save after a quickload, and a flight interrupted by a quickload committed as ghosts only. Both
  are fixed: the interrupted commit now keeps full fidelity, like "Merge to Timeline".
- **Debris outcomes survive leaving a flight.** Heading for the tracking station or
  the space centre and saving used to wipe the recorded crashed-or-recovered
  outcome of every piece of debris Parsek had put back into the world that session,
  so the recordings table, the mission summaries and your career bookkeeping all
  saw it as unclassified. Reverting still forgets it, as it should.
- **Discarding a flight now cleans up after itself.** If you had quicksaved during
  the flight, throwing it away used to leave its recording files stranded in your
  save folder with nothing able to remove them. A discard now clears exactly the
  files it just threw away and leaves anything belonging to a saved mission
  strictly alone.
- **Watch mode is fixed at both ends.** It no longer keeps running with nothing to
  point the camera at when a repeating mission starts its next lap, and the Watch
  button now actually works within the 300 km its own tooltip promises - standing
  144 km from your own replay used to be refused as "on a different body".
- **Rewinding no longer deletes the rest of your space program.** Going back to
  re-fly a separation used to remove every real vessel from the loaded game except
  the one you were returning to.
- **Your career's books now add up.** Money, science, reputation and crew
  experience earned before or during a re-flight are no longer taken away when you
  merge it; strategy payouts, skims and currency trades are recorded; recovery
  refunds and crew experience are filed against the flight they belong to; and a
  crew member's experience survives a rewind correctly.
- **Harvesting on a landed mining rig is recorded correctly across time warp.** A
  drill switched off during a warp is no longer mislabelled as an ordinary
  mid-flight toggle, and the harvest poll no longer opens or closes a window off
  resource figures nobody witnessed.
- **The Recordings window is now Missions, and the interface has a Basic mode.**
  Every mission carries a plain-language summary of where it went and what happened,
  a readable event history, chapters for its sub-stories, and named dock partners.
  Basic shows only Timeline, Missions, Logistics and Settings; Advanced is the full
  UI unchanged.
- **Settings got a lot smaller and finished missions file themselves.** Nine options
  that no longer earned their place were removed or hardwired, and auto-merge now
  ships ON - leaving a flight simply commits the mission instead of asking. A Re-Fly
  exit and quitting to the main menu still ask.
- **Supply Routes grew up.** Routes now run between planets on real transfer
  windows, draw their recorded path on the map and in the Tracking Station, list
  their recent cargo flow, name their exact blocker when held, wait instead of
  losing cargo when a destination is full, and survive a rewind with their timeline
  intact. Claw grabs and undock-to-undock depot shuttles can be routes too.
- **Greyed-out buttons now say why.** Hover a disabled control and the window's help
  strip tells you what is standing in the way, in a few words.
- **Ghosts look alive.** Engine and RCS plumes follow the throttle, solar panels and
  gear and cargo bays animate over their real durations instead of snapping, a
  broken panel stays broken, a running drill visibly runs, and a kerbal on EVA shows
  his jetpack firing.
- **Your existing save is backed up before Parsek touches it.** The one-time
  pre-Parsek copy is now unconditional (its toggle is gone), recognises more
  careers as already-played, reports itself properly in the log, and verifies its
  own work.

### Added

- Greyed-out buttons now say why. Hover one and the window's help strip names what is in the
  way ("Stop recording before rewinding", "Too far away to spawn"). Reasons the Rewind, Forward,
  Watch and Re-Fly buttons already computed are now shown, and buttons that never had one got one.
  The Timeline's "Warp to time" and a mission's "Warp to..." no longer show a misleading reason.

### Changed

- The Gloops Flight Recorder button and window are gone from the Parsek UI; the manual
  ghost-only recorder is headed for a standalone mod. Existing ghost-only recordings still load,
  stay in the "Gloops - Ghosts Only" group, play back as ghosts and stay invisible to your career.

### Fixed

- "Send Once" on a supply route no longer turns into an endless cycle, and it tells
  you what happened. A blocked run (destination full, origin empty, funds short) now completes
  the Send Once like a delivered one: the route returns to Paused and keeps the block reason. The
  same applies to Pause during a cycle. Waiting on a linked route or the post-load warm-up still
  keeps the Send Once armed; ordinary routes loop through blocked cycles as before.

- Send Once now confirms itself on screen. A one-shot can resolve in the same frame you click
  it, so the click looked like it did nothing. Both outcomes now post a message naming the route
  and what it delivered or why it was blocked; ordinary automatic cycles stay silent.

- A flight interrupted by a quickload no longer loses its vessels when you leave the scene. If
  Parsek did not recognise the craft you landed back on, leaving the scene committed the mission
  as ghosts only. That commit now follows "Merge to Timeline" rules: every surviving craft that
  can come back does. A Re-Fly session and quitting to the main menu keep the old behaviour.

- A tech node you have researched can no longer be quietly re-locked because Parsek's own
  bookkeeping came up short. When its science replay arrived at a purchase short of the cost, it
  stripped the node and its parts from the tree, on any replay, not only rewinds. Parsek now keeps
  the node and logs the shortfall; re-locking for a real reason (rewinding before the research)
  works as before.

- Long careers no longer silently lose accepted contracts. Parsek stored how long you had to
  finish a contract instead of its due date, so in a long career every accepted contract vanished
  from Mission Control without a message. Contracts now record the real due date, older saves are
  repaired once on load, and contracts already lost come back the first time the fixed version
  recalculates your career (a contract from a mod you have since uninstalled cannot be rebuilt).

- Harvesting on a landed mining rig is now recorded correctly across time warp. The harvest poll
  no longer runs on packed warp frames or reads resource figures it never watched, and a drill
  switched off during warp is no longer mislabelled as a mid-flight toggle. Limit: a drill switched
  ON during warp starts its harvest window only when the warp ends; one already running keeps it.

- A whole mission could vanish from your save after a quickload, and once it went it never
  came back. Discarding the working copy on load deleted the kept mission's flight-path files,
  and the save then dropped the mission it could not write. The discard now checks the save's
  kept missions, and an unwritable mission is carried from the previous save instead of dropped.
  Missions already lost can be recovered from a quicksave or an automatic backup.

- Discarding a flight no longer leaves orphan files behind in your save folder. If you had
  quicksaved during the flight, its recording files stayed on disk. Discarding now deletes the
  files of exactly the recordings it threw away; files of saved missions, and any discard during
  a Re-Fly or merge, are left alone.

- Leaving a flight for the tracking station, the space centre, or another flight and then
  saving used to wipe the recorded outcome (crashed or recovered) of debris Parsek had put back
  during that flight. The outcome now survives the scene change, so career bookkeeping keyed on it
  is applied there too, as it already was on a fresh load. Revert still forgets it.

- Every time a recorded flight crossed from one body's sphere of influence into another on
  rails, the recorder built an empty duplicate timeline slice. Nothing on screen was wrong, but
  older recordings carry the duplicates and the offline checker rejects them. The crossing now
  opens the slice in the on-rails format; existing recordings are repaired the next time they save.

- A housekeeping pass that runs whenever a save loads or a flight is committed was quietly
  rearranging recordings in memory and then not saving them. When its tidy-up changes a
  recording, the recording is now queued and saved by the same pass; unchanged recordings stay
  byte for byte.

- Re-ordering those timeline slices could also leave a recording's derived drawing data
  pointing at the wrong slice, so a smoothed path could be applied to the wrong stretch of a
  flight. That data is now dropped whenever a slice moves and rebuilt on the next load or save,
  and a cached file whose slice numbers run off the end is refused on load.

### Dev

- Removed the two resource-budget readouts that had not drawn since 2026-03-31: the Timeline
  window's "Resources" section and the main window's "Reserved:" list, plus the code behind them.
  The stock currency widgets already show the same information, with a Total/Reserved breakdown
  on hover, and the user guide now describes that.

- When Parsek finishes with a mission and files it away outside the flight scene, it now
  writes down what it was looking at before it decides how: the four inputs that pick the
  careful or the light filing path go on one log line, the light path reports how many ships it
  gave up, and the nothing-to-file case logs in the same words. Behaviour is unchanged.

- The six supply-route test runs now go every night along with the rest. They had already been
  run unattended with their results written down; only the scheduling decision was pending.

- Fourteen more of Parsek's in-game self-tests can now be run automatically. Groups that could
  only be run by hand (claw and asteroid parts, ghost ground clearance, stock-screen decorations,
  map markers, save plumbing) each have an automated run on the save and screen they need; all
  fourteen were flown and passed on their first run.

- The automated test rig's own tidy-up could put back the very state it had just cleaned.
  The shutdown command saved the live game after a batch had restored the save file, writing the
  leftovers back. It now skips that save, but only for the exact save the restore wrote and only
  until anything else changes the game. Test-tooling only; no gameplay change.
- Ten more supply-route in-game tests were making silent assumptions about the save they run
  in. Nine assumed an empty destination tank, and Parsek correctly refused to deliver into a full
  one; a shared helper now makes room first. The tenth assumed a young save and now stamps its
  route before the rewind point. All ten were test-side. Test-tooling only; no gameplay change.
- Three of the resource-harvesting in-game tests were reading the wrong copy of the flight
  and could not have passed as written. They read the stored recording before the recorder's data
  was handed over; they now do that hand-over themselves. The warp test now asks for on-rails
  warp explicitly instead of skipping on physics warp. Test-tooling only; no gameplay change.
- The cargo-move route-proof test can now see the cargo it needs. It read containers through a
  lookup that could not see occupied slots, so every container looked empty; it now reads the
  container directly. Test-tooling only; no gameplay change.
- Groundwork for testing the supply-route features automatically. A script now builds a small
  test rocket carrying everything the supply-route, delivery and harvesting tests need, plus the
  runs that put it on the pad and test it. Flown: it found one real fault (landed-rig harvesting
  during warp, fixed above) and two test faults, and now demands 39 pass, 0 fail, 8 skip.
  Test-tooling only; no gameplay change.
- Two more automated runs of that same set of supply-route tests, this time over saved games
  that already contain flight history, one with a recorded docking and one with a live route.
  Flown three times each: they found test faults, then caught the whole-mission-vanishing fault
  fixed above. Both now demand their exact results, including the saved-flight count.
  Test-tooling only; no gameplay change.

- Four long-standing sources of log noise are gone: the per-piece engine model dump is one line,
  a ghost part's copy description is one line, recording saves summarise foreign slices in one
  line, and the space centre's routine "no ship needed" note moved to detailed logging. Nothing
  about what Parsek does changed.

- Quitting the game while watching a ghost no longer leaves an error in the log file. The
  camera restore now treats a game that is already shutting down as having no ship, and the rest
  of Parsek's shutdown cleanup now finishes instead of being cut short. Nothing a player does
  changes.

- Parsek builds a standing exhibition of every part it knows how to draw (243 one-part
  replays on the pad), and a new test now checks that every part family is actually drawn and
  removed with no missing part. Writing it found that the exhibition does not loop and that most
  ghost part actions log nothing (both filed). The check is now enforcing. Test-tooling only.

- The map-render watchdog that reports a ghost's orbit line "blinking" no longer cries wolf
  when the line is switched off for good at the handover to the drawn descent path under fast
  warp. The exemption needs exact evidence of that handover and still reports a blank map. This
  false alarm was the only thing keeping its test lane from green. Diagnostics only.
- The ghost appear/disappear checker from the "watch your old launch" test is now enforcing
  rather than just reporting, after green gated re-flights and a deliberately failing control.
  The test now closes the map before pressing Watch, so the ghosts are watched in flight view.
  Test-tooling only; no gameplay change.
- A new automated test asks the one question about Watch that no test has ever actually asked:
  how far away is too far? It replays one Kerbin flight past a parked vessel and presses Watch
  twice, once with the ghost about a thousand km away (must be refused for distance) and once
  half a kilometre away (must work). Not yet flown green. Test-tooling only; no gameplay change.

- A new automated test flies the whole "watch your old launch" workflow end to end: launch a
  Kerbal X, drop its stages, rewind to launch, press Watch on the ghost, and check that every
  ghost (rocket and each discarded stage) appears and disappears. It adds a test-only "Rewind to
  Launch" command and an appear/disappear checker. Flown green with all eight ghosts correct.
  Test-tooling only; no gameplay change.

- A new automated test mission was written: the first one that flies a spacecraft HOME to
  Kerbin from another planet. It departs Jool (the Duna ship lacked the fuel), leaves in two
  stages and captures into an elliptical Kerbin orbit, a new opt-in harness option. Two new
  replay tests watch the arrival on the flight map and in the Tracking Station; both now enforce
  their checks. Test-tooling only; no gameplay change.
- The looped Mun mission's render test now also requires that Parsek actually
  published which replay owned the map line, so a run where that bookkeeping
  quietly stops happening fails instead of quietly counting as "nothing to
  check". Test-tooling only; no gameplay change.

- The automated test that watches a committed supply route being drawn on the map
  now enforces what it sees, so a run where Parsek quietly stops drawing that
  route's line fails instead of passing on an empty check. Test-tooling only; no
  gameplay change.

- Two more automated render checks were switched from watching to enforcing: a looped Mun
  mission and a Duna mission that parks around the Sun now fail if the map drawing stops matching
  the plan. Enabling the Mun one exposed a lost "leg stopped drawing" record in the checking
  machinery, now closed by a loop-clock fallback. Test-tooling only; no gameplay change.

- Two small test-tooling fixes. The save-harvesting tool now discards leftover recording files
  the harvested save never references, and four fixture settings files were normalized to the
  line endings a rebuild produces, so rebuilds are byte-identical. No gameplay change.
- The automated checks that run on every code change now include the test harness's own Python test suites, not just the mod's C# tests. Until now those ~4,000 checks ran only when someone remembered to run them by hand, so a breakage could sit unnoticed on the main branch - and one did, for two days. Two checks that can only work on specific platforms now say so explicitly instead of failing confusingly elsewhere. Test-tooling only; no gameplay change.
- The harness fixture builder for the career science pad no longer produces platform-dependent
  bytes. Float values are now rounded through float32 as KSP writes them, so a one-ULP cosine
  difference between machines no longer reds the drift check; the three fixtures in the chain
  were regenerated. Test-tooling only; no gameplay change.
- The automated tests can now OPEN THE MAP. Every automated flight ran with the map closed, so
  render checks were reporting draw intentions as drawings. Two new automation commands open and
  close the map view and confirm the result from the game's own state. Re-run with the map open,
  the looped-Mun test showed its three "nothing drew this" flags were the instrument, not a fault.
  Test-tooling only; no gameplay change.

- Two new automated tests were written against the two recorded missions added earlier in this
  release: the first automated test of a SUPPLY ROUTE, watched from the tracking station, and a
  Duna mission that coasts around the Sun before its transfer. Both have flown: the route line
  was drawn and its details matched the save, and Parsek's special handling for the Sun-coast
  departure engaged. Both still only report. Test-tooling only; no gameplay change.

- A render check was blaming the wrong join. When the map fast-forwards past a whole leg, the
  check now examines every join it skipped instead of only the last, so a correct stitch on the
  long-way-round Duna flight is no longer reported as a fault. Test-tooling only.

- Found and filed a tiny map-view flicker: after a big warp jump, a ghost's orbit line can go
  dark for a fraction of a second and then relight on its own. Harmless and rare; recorded as a
  known issue, no fix yet.

- The automated dwell tests can now aim at the right moment in a looped mission whose playback
  SKIPS its parking wait. Recorded times are converted through the loop's cut list, and a window
  inside a cut or past the shortened lap is refused when the loop is armed. A warp-stepping drive
  shape now returns to normal speed afterwards. Test-tooling only; no gameplay change.

- The new map-composition checker was calibrated against its first FREE-PLAY session and
  disagreed with the human in one place, which was the checker's fault. Clock pauses now record
  where on the loop they froze, so each is matched to the mechanism that caused it; long sessions
  now thin their seam measurements instead of dropping them. Test-tooling only; no gameplay change.

- The automated-testing system can now check that a looped mission's map view is COMPOSED
  correctly, not merely that it does not flicker. An opt-in recorder (`PARSEK_RENDER_MANIFEST=1`)
  exports what Parsek drew, and a new harness verifier compares it with the intended composition.
  It is armed on three lanes and reports on the rest of the replay-lane corpus.
  Test-tooling only; no gameplay change.

- The automated-testing suite gained a second moon-to-moon subject, so a result measured once
  can be checked at a different planet. A new mission flies a crewed ship from Mun orbit to Minmus
  orbit, and two test cases replay it. Both confirmed the Jool finding at Kerbin: Parsek does not
  re-plan or re-time a hop between sibling moons. Test-tooling only; no gameplay change.

- The automated-testing suite can now check that a recorded flight still draws correctly when
  it is played back in the RETURN direction. A new mission flies from Laythe to Jool orbit, and
  two test cases show Parsek replays a moon-to-parent return faithfully, as flown; both pass with
  armed checks proven able to fail. Test-tooling only; no gameplay change.

- A check in the automated-testing harness that silently did nothing now does its job. Three
  mission parameter declarations wrote `boolean` where the validator expects `bool`, so they
  accepted any value. They are corrected, unknown type names are now rejected, and new guards
  sweep every declaration for this and similar misspellings. Test-tooling only; no gameplay change.

- GitHub Actions CI: every PR and every push to `main` now builds the mod and runs the xUnit
  suite on `ubuntu-latest` via `scripts/cloud-test.sh` (`.github/workflows/tests.yml`). The
  pwsh grep-audit gates also run there, falling back to an equivalent managed scan when pwsh is
  absent, so no gate silently skips.

- The xUnit suite now runs on Linux (mono) for cloud agent sessions and CI, via
  `scripts/cloud-test.sh` and a cloud-only SessionStart hook. Product code gained mono-specific
  headless guards, and tests that relied on Windows filesystem behaviour got platform guards.
  No in-game behavior change.

- **Interplanetary transfers no longer split at an on-rails SOI handoff, so looped
  replays of them re-aim instead of silently replaying the recorded path.** The recorder labelled
  an on-rails section "propulsive" and the optimizer split there. A real burn across an SOI
  crossing still splits. Missions already split stay split; new recordings get the fix.

- **The pre-Parsek safety copy of your save now logs what it did and checks its own work.** Both
  the copy and the skip decision log one line naming the save and the reason, and the copy is
  re-opened to confirm it holds no Parsek data. What it copies and when is unchanged; its manual
  checks (copy before any Parsek write, listed in the Load menu, no second copy, empty careers
  skipped) are now run by the automated test rig.

### Features

- The hover-help strips of the widest windows are now ONE line tall, and help text that does
  not fit its strip scrolls into view instead of being cut off. Career State, Timeline,
  Logistics, Real Spawn Control and Recordings reclaim the extra line; narrower windows keep two.
  The longest Logistics and Recordings explanations were tightened to fit.

- The Recordings window now explains itself. Its sort headers, checkboxes, buttons, Loop boxes
  and tabs all describe themselves in the help strip. The header Archive box is clearly a FILTER,
  and a playback box controls whether a ghost appears, not whether the flight stays recorded.

- Dock partners are now NAMED, on both sides. The Missions tab's docked intervals say who
  joined ("Docked - with CD (mission 'CD Freighter')") and the Recordings tab's merged stacks say
  who they absorbed, matched by craft and launch identity, including docks with a vessel from an
  earlier session. Docks recorded without a partner identity stay unnamed. Playback is unchanged.

- Every mission now has an EVENT HISTORY you can read. A collapsed "Events" foldout in the
  Missions tab lists launches, docks (with whom), undockings and how each vessel's line ended, with
  a Go-to button for the partner mission. Unrecorded waits read "loiter, 2d - not recorded".

- A long mission's sub-stories now group under CHAPTERS you can drop with one click. Vessel
  switch continuations and pieces that departed after a dock with another mission get a named
  header with one include checkbox (`[~]` when partly included). It writes the same per-segment
  choices the individual checkboxes do, and each checkbox still works on its own.

- A looping mission now EXPLAINS the two moments where a dock makes a ghost change size or
  vanish. Once per loop it posts "joined by CD Freighter - see mission 'CD Freighter'" when the
  stack grows and "docked to Stack AB - continues in mission 'AB'" when a line ends. Partner rows
  now show unrecorded waits as "loiter, 2d - not recorded". The replay itself is unchanged.

- Looping two missions that once docked together now says so. Turning on the second loop posts
  a one-line heads-up naming the mission it shares a docked flight with, since the same vessel
  may appear twice. Nothing is switched off; missions that never met stay silent.

- Every dock now permanently records WHO you docked with, even when Parsek knew nothing about
  the other vessel at the time, so recording that vessel later can connect the two stories.
  Logistics rules and older recordings are unchanged; an EVA kerbal grabbing a ladder does not
  count as a dock partner.

- The Basic interface no longer offers to loop a mission by hand. Basic drops the per-mission
  `Loop` checkbox, its period box, the loop row checkboxes and the Settings `Looping` section.
  Running loops keep their countdown, `Warp to...` and `Watch`, nothing is switched off, and
  Advanced brings every control back. Supply routes are unaffected; a mission looped in Advanced
  can only be un-looped or retimed in Advanced.
- Parsek's bookkeeping of the game's strategy programmes is now checked across every shape a
  strategy can take, not just one. Four new automated checks cover the one-shot currency swap, a
  science payout, a reward multiplier and the reputation payout Parsek deliberately does not record;
  three run and pass, and the fourth stands down on a new career. Test-tooling only.

- The check that verifies Parsek's career bookkeeping against the game's own saved career now
  runs unattended. A nightly automated flight runs it and fails on any disagreement, on a
  comparison that compared nothing, or on funds that moved when nothing should have moved them.
  Test-tooling only; no gameplay change.

- A safety allowance in the replay's transfer solver is now known to actually WORK, not merely
  to compute the right number. Driving awkward Eeloo launch dates, three now resolve on a flight
  time beyond the ordinary search range (up to about 2.5 times it), and the furthest replays as a
  real mission. Two long-held misreadings of the search's logs were corrected along the way.
  Test-tooling only; no gameplay change.

- The test harness's fixture-stamping flights now verify their crew actually boarded. The
  game's automation interface launches with an empty seat when the named kerbal is unavailable,
  which produced one uncrewed fixture and cost a flight. The pad flight now requires every
  requested kerbal aboard and reports the shortfall; the fixture was re-stamped. Test-tooling only.

- A solar panel, antenna or radiator that BREAKS now stays broken on the replay. The ghost loses
  the panel at the moment it broke, a later EVA repair brings it back folded and ready, and a craft
  already missing a panel replays that way from the start. Background craft are covered too.

- A drill or ISRU that is RUNNING now visibly runs on the replay. The running animation plays
  for exactly the stretch the converter was on and parks mid-stroke when it stops, stays correct
  when scrubbing or warping, and covers background craft. Space Center and preview replays show
  the drill parked.

- A kerbal on a spacewalk now shows his jetpack firing. Sustained thrust puts a small puff of
  cold gas behind him for exactly as long as he thrusted; brief taps are filtered out, and a
  tumbling kerbal shows no thrust. The pack's extend animation and the ragdoll sprawl are not
  replayed.

- Investigated and deliberately left alone: the replay still shows nothing for transmitting
  data, a part test or an orbital survey, because none of them has anything to show. The Goo
  canister and Science Jr already open their doors on a replay, now covered by an automated check.

- Ghost engine and RCS plumes now follow the throttle instead of being simply on or off. A
  plume shrinks and grows with the recorded throttle, full throttle looks as before, and the size
  holds across fast warp or leaving effect range. Most noticeable with custom engine-effect packs.

- Solar panels, landing gear, cargo bays, ladders and drills now OPEN and CLOSE on a ghost
  instead of jumping between folded and extended, over each part's real duration. The motion stays
  correct when scrubbing, warping or looping, and a panel caught half open folds before the next
  loop cycle.

- Ghosts now show several kinds of continuous motion that were never recorded and until now
  simply did not happen: engine gimbal, control-surface deflection in atmosphere, rover wheel
  steering, Sun-tracking solar panels and lift-off / landing dust. All are derived from existing
  recordings (rover steering is no longer stored), so old recordings get them too. Flight-scene
  ghosts only; preview and Space Center ghosts do not show them.

- A second automated scenario covers the supply-route machinery, and this one closes a gap the
  first could not reach: it commits a real recorded docking mission as a fixture, so two of the
  five read-only dock-record checks now run and pass. It also established that a successful
  docking mission cannot create a supply route on its own, so route creation stays outside
  automated testing. Test fixture, scenario-spec and docs only; no gameplay change.

- A new automated scenario covers the interplanetary supply-route machinery for the first time.
  It promotes a real recorded Kerbin-to-Duna flight to a route, confirms the live planner gives a
  launch-window plan, and checks that "every 2nd window" delivers, skips and delivers across three
  windows. Flown green three times. Scenario-spec and docs only; no gameplay change.

- The Re-Fly confirmation now tells you what going back actually costs, before you agree to it.
  It says what comes forward (science, tech, funds, reputation, facilities, milestones,
  contracts), what goes back with the clock (kerbal experience, survey unlocks, waypoint progress,
  deployed science), names the other craft from the separation, and notes everything else stays.
  Re-Fly itself is unchanged.

- The Eve looped-replay fix is now proven at scenario grade: the Eve player-loop scenario,
  pinned to the old broken behavior as a tripwire, failed as designed on the fixed build and now
  requires the healthy re-aimed arrival. Scenario-spec and docs only; no gameplay change.
- Fixed a wrong arrival instant in re-planned interplanetary replays, found by the new automated
  Eve checks on their very first run. The trajectory solver sometimes answered with the moment the
  route left the launch planet; the re-plan now checks the answer and falls back to the direct
  arrival search, so the replay arrives at the right time. Duna routes are unaffected.
- Fixed the Eve replay defect diagnosed the same day: a looped mission to a tilted destination
  no longer quietly degrades into a verbatim replay that misses the planet. The re-plan keeps its
  route when the plane tidy-up is impossible. **This changes what you see:** the replayed arc to
  a tilted destination like Eve can look visibly steeper than the route you flew. Duna is
  untouched; a fallback to the recorded transfer is now logged as a warning.
- Settled the diagnosis behind the Eve replay defect measured the same day and pinned its
  arithmetic as headless tests: the safety check refuses every candidate route identically, its
  verdict on the plane is correct, but the code then discards a route that already reaches Eve.
  Test-only; no gameplay change.
- A third Eve scenario completes the side-by-side comparison the replay program has wanted since
  the force-faithful toggle shipped: the same Eve mission replayed with re-aiming off. It measured
  the staggered-copy scheduling of a faithful loop and showed the destination-approach diagnostic
  can never become a hard failure on miss distance alone. Scenario-spec and docs only.
- A second Eve scenario makes the first automated tracking-station observation of a looped
  inward-transfer arrival, and the replay does appear there on its own Eve orbit line. It also
  found that a save written from the tracking station loses the outcome of debris recordings
  (filed). Scenario-spec and docs only; no gameplay change.
- A new automated scenario replays the recorded Eve mission the way a player would, and its
  first flights produced the first genuine detection of the destination-approach diagnostic: the
  replay gave up on re-aiming and replayed the recorded transfer, missing Eve. Filed rather than
  patched here. The flights also measured a parking-wait cut and a long-recording loop cadence.
  Scenario-spec, fixtures and docs only; no gameplay change.
- A new committed test fixture holds a real recorded Eve mission, a complete inward transfer to
  a 5,000 km Eve parking orbit, so looped-replay work can replay it instead of re-flying it. The
  mission is 7% longer than the Kerbin-Eve launch-window cycle, which the follow-up lanes measure.
  Test assets and scenario-spec only; no gameplay change.
- Four new automated scenarios now replay the two committed moon missions the way a player would
  (Mun and Minmus, from flight and the tracking station), checking the faithful replay road. Three
  fly green and are armed; they also produced the first automated entry into watch mode. The
  fourth stays RED on a real finding: a map icon 131 degrees behind its orbit line after a large
  time jump. Scenario-spec and docs only; no gameplay change.
- Two new committed test fixtures hold a real recorded Mun mission and a real recorded Minmus
  mission, so looped-replay work can replay them instead of re-flying. A stale Mun-lane check was
  replaced with its measured opposite. Test assets and scenario-spec only; no gameplay change.
- Two new automated scenarios now fly the whole player-side replay loop unattended, both armed:
  load, arm the loop, warp to the launch window and Watch the replay, plus the first tracking-
  station observation of a looped interplanetary replay (the re-aimed member does appear). A watch
  refusal far inside the quoted 300 km range was measured; its cause is still unknown and filed.
  Scenario-spec and docs only; no gameplay change.
- New Settings > Looping toggle, "Force faithful loop playback (no re-aim)": replays a looped
  interplanetary transfer verbatim instead of re-aiming it. Off by default. (Superseded later in
  this release: the settings simplification removed it from the window; it survives only as a
  harness field.)
- Continued the looped-interplanetary arrival-validation program onto the flight scene: a gated
  seam-teleport detector for looped ghosts, a fix for map diagnostics naming a stale recording,
  and two new flight-scene scenarios replaying the Duna mission faithful and re-aimed side by side.
  A companion scenario was retuned. Test-tooling and read-only observability; no gameplay change.
- New developer diagnostic that notices when a looped mission's replayed transfer arc stops
  short of its destination instead of arriving, checked at each recorded SOI handoff. Off unless
  map render tracing is on; it reports rather than fails, logs why each check was skipped, and
  refuses to measure re-timed arrivals. Two scenarios now require a healthy reading. No gameplay
  change.

- Five automated looped-replay scenarios had been running an armed rendering-fault sweep without
  ever checking that the thing doing the looking had looked at anything. Each now requires the
  probe line emitted once it resolves a replaying craft. A parity-check gap with multi-piece arcs
  was found and filed. Scenario-spec and docs only; no gameplay change.

- Corrected the automated-testing record for one moon scenario and filed the flake it was
  hiding: one of its runs was an invalid run from the scene-reload race, which the earlier fix
  narrows but does not close. Docs only; no gameplay change.

- Recorded a coverage fact rather than leaving it as open backlog: no existing fixture can
  cover compressing a long parking loiter out of a replayed mission, and what would cover it (and
  its cost) is now written down. Docs only; no gameplay change.

- The automated-testing harness can now drive the exact sequence a player performs to watch a
  looped mission replay: one command warps to the next launch window through the "Warp to..."
  button's own path, and one enters watch mode the way "Watch" does and confirms the camera took
  hold. Test-tooling only; no gameplay change.

- Started the looped-interplanetary arrival-validation lane: a synthetic corpus with the real
  Duna-transfer geometry, a scenario checking playback lands inside Duna's SOI, a command to arm a
  mission's loop, and a map-view scenario that watches the loop across both handoffs (flown green,
  now the regression floor). Review hardening tightened the mission and fixture checks.
  Test-tooling plus one read-only helper; no gameplay change.

- Added the automated duna-direct lane, the fixture producer for the long-deferred looped
  interplanetary re-aim fix: a probe craft built from stock parts and a mission that jumps to the
  Duna window on the pad, ejects directly and captures into low Duna orbit, failing on any moon
  encounter. Flown green; the produced save is a committed fixture. Test-tooling only.

- The Recordings window is now called Missions: the main-window button and the window title both read "Missions", and the Missions tab is the first and default tab, with the raw Recordings table as the second tab.
- New Settings > Interface toggle with Basic and Advanced modes: Basic shows only Timeline, Missions, Logistics and Settings and hides the power-user windows and sections, while Advanced is the full UI unchanged. Existing installs stay on Advanced; fresh installs start on Basic, and switching modes only changes what is shown, never what is recorded or played back.
- The Timeline's GoTo buttons now open the mission a flight belongs to instead of the raw recordings table, so they work in both Basic and Advanced. The Missions window opens on the Missions tab and scrolls to that mission, un-hiding it first if the Archive filter was covering it. The button is greyed out on the few rows that belong to no mission, such as manual Gloops recordings.
- In Basic mode, nearby-craft alerts drop the instruction to open Real Spawn Control, whose button that mode hides, and keep the useful part: which craft is nearby and when it departs.
- Supply-route pause and resume actions are now recorded on the career timeline, so rewinding past them restores the route's pause history consistently with everything else; Send Once runs are marked as one-shot cycles in the timeline, and the "Sending one cycle" state now survives save and reload.
- Supply routes now respect the timeline across a rewind: a route created after the rewind
  point goes dormant and stops dispatching, then reappears paused once the re-flown timeline
  passes its creation point. Routes created before the rewind point now resume their schedule
  correctly instead of skipping cycles.
- Dormant routes are no longer invisible: the Logistics window shows a collapsed "Dormant Routes" section listing each one with the date it will reappear and a Delete button, and a route that auto-pauses or recovers because its source recordings vanished or changed during play now records that pause and resume on the career timeline.

- Supply routes no longer lose cargo when the destination is full: a route now waits ("Held: no room for X" / "Held: no slot for 'part'") until the destination has room for the full delivery, instead of charging the origin and silently dropping whatever did not fit. If room disappears mid-cycle, the route's detail panel now reports exactly what was lost.
- A supply route held on a missing stored part now names the part instead of showing an internal code, and says when the part is actually there but its charge, fuel, or contents no longer match the recorded cargo.
- Added a developer-only automated visual-validation scenario, the first of its kind: after
  flying and committing the Mun-orbit mission, it rewinds and watches the ghost replay on the map
  at 1x, through a warp ramp and across the Mun boundary while render-parity instrumentation
  measures every frame. It fails on an empty replay. Test-tooling only; no gameplay change.
- The automated-testing harness can now assert that a flight actually RECORDED something, not
  just that a recording file exists. Scenarios can declare windows on the recorded trajectory-
  point counts read from the produced save, including a limit on empty recordings; every run
  reports the counts. Report-only until armed. Test-tooling only; no gameplay change.
- The developer map-render diagnostics no longer report a false problem when a replaying ghost's
  map trajectory passes between its two drawing surfaces. Under a fast warp ramp the orbit line
  was hidden while the flight path drew, and that read as a flicker; it is now quiet when the path
  was drawn and still reports a blank map. Diagnostics only, off by default.
- The automated-testing harness now fails a run whose KSP.log shows more raw Unity exceptions
  than that scenario has ever produced when healthy. The gate is armed on 14 scenarios with
  ceilings from each one's measured history, proven in both directions; noisy long flights stay
  report-only. Test-tooling only; no gameplay change.
- Seven of the map-render anomaly detectors that previously only reported are now hard checks,
  promoted on measured silence across many tracer-on runs. The two measuring-instrument probes
  stay report-only. Test-tooling only; no gameplay change.
- The automated-testing harness now leaves something a human can look at after every run, green
  runs included: each run's KSP.log and screenshots are kept, with a per-run contact-sheet HTML
  page of the images and key log lines plus an index of all runs. It never changes a verdict, and
  old artifact folders are trimmed. Test-tooling only; no gameplay change.
- The automated-testing harness can now run Parsek's rewind and re-fly self-tests unattended,
  in two passes (no re-fly in progress, and at the Space Centre) because the tests contradict
  each other by design. Running them found test faults; four are fixed here across three tests and
  four more are filed. Test-tooling only; no gameplay change.
- The Space-Centre pass of the rewind self-tests now runs fully green and covers one more test
  than before: a synthetic setup is now shaped like a real rewind, and the test-data generator
  can mark an injected flight as unfinished. Test-tooling only; no gameplay change.
- Two more in-game test areas now run unattended as well: the stock-API assumptions Parsek's math depends on (clock monotonicity, part-lookup identity, floating-origin drift) and the save-format round-trip checks, including the decimal-comma one that only ever misbehaves on machines set to certain languages. Test-tooling only; no gameplay change.
- Added a measuring instrument for a known coordinate-frame discrepancy in the code that
  predicts where a falling vessel ends up after you leave the scene. Two self-tests print the exact
  frame offset on any flight-scene test run; they failed until the correction landed, now pass,
  and stay as regression guards. Test-tooling only; no gameplay change.
- Six more in-game test areas now run unattended (log-format contracts, the diagnostics report,
  ghost map presence and audio, localized vessel names, crew reservation), each on a save where
  its checks really run. The automated installs' per-ship audio is no longer muted, and three crew
  self-tests no longer leave a stray event. Test-tooling only; no gameplay change.
- Parsek's mod-compatibility self-tests finally run somewhere real: the harness gained a fully
  modded installation (Waterfall, ReStock, Kopernicus, B9PartSwitch and more) and two nightly
  scenarios where 15 of the 17 compatibility self-tests now execute and pass. A report-only tool
  compares ghost engine-flame fingerprints between the two installs. Test-tooling only.
- The automated-testing harness gained its first truly gameplay-shaped rewind scenario: a
  machine-built two-stage rocket whose booster has its own probe core and parachutes. It checks
  that staging authors a real rewind point and that a routine two-stage flight leaves nothing in
  Unfinished Flights and reaps the rewind point. Flown green and armed. Test-tooling only.
- The automated-testing harness gained the opposite gameplay-shaped rewind scenario to the
  auto-chute booster above: an orbital staging where the left-behind half must appear in
  Unfinished Flights. A twin scenario with one brief switch to the released vessel showed it
  vanishing from the list; that bug is now fixed (see Fixes) and the twin is its armed regression
  guard. Test-tooling only; no gameplay change.
- The automated test scenarios can now be run by asking for them by type (everyday, full,
  expensive) with one command that keeps the machine awake, steps aside if the game is busy, stops
  on an out-of-date install without reinstalling, never re-runs failures, and prints one line per
  run. The routine is documented. Test-tooling only; no gameplay change.

- The Missions tab's rows now match how you count your ships. Each physical vessel or EVA kerbal
  is ONE row, indented under the vessel it separated from, with its story, span and ending inline
  and its contents on hover. Expanding a row (Advanced) shows its segments with the same include
  checkboxes, and the vessel row has a one-click include. Presentation only.

- Missions window playtest follow-ups: the "#" column shows in the simple interface too,
  wrapped rows no longer clip their text, and "Clone" is now Advanced-only ("Delete" stays in
  both modes).

- The Missions tab now says what each mission IS, at a glance. Each header gains a summary line
  (route, duration, crew, outcome, loop period, next launch), "TTL" is now "Next launch", rows name
  dropped stages and docking partners, and hovers explain the controls. Turning on a loop that
  switches off another mission's loop now says so. Presentation only.

### Settings

- The Settings window got a lot smaller. Nine options were removed or hardwired: the pre-Parsek
  backup, the stock-screen overlays and the click-blocks are always on; auto-record and
  auto-merge are hardwired on for players; landing-body alignment is fixed at Loose; and "Force
  faithful loop playback" left the window. Old saves are clamped to the shipping values on load.

- Finished missions now go onto the timeline on their own. "Auto-merge recordings" ships ON
  (and is now permanent for players), so leaving a flight commits it without the Merge / Discard
  dialog, using the full-fidelity path that keeps surviving vessels spawnable. A Re-Fly exit and
  quitting to the main menu with an uncommitted mission still ask.

### Fixes

- The reputation a kerbal's death costs you is now a real entry on your career timeline, filed
  against the flight that caused it, at the exact amount the game took. Your rebuilt career no
  longer runs ten reputation high, and a re-flight merge that retires the death retires the
  penalty with it.

- Each death penalty entry now remembers whether it was written down before Parsek had taken
  your career's starting reputation figure, so a death already inside that figure is never
  charged twice, even across a rewind. Older flights are left as they were, and a death in the
  very first filed flight cannot be re-flown back.

- Money, science and crew experience you earn DURING a re-flight are no longer taken away when
  you merge it. A recovery during a re-flight is now credited to the re-flight in progress rather
  than the original flight it replaces, so its refund, science and experience survive the merge.

- Money and science you earned BEFORE a rewind are no longer taken away when you merge the
  re-flight. The merge now keeps every career entry stamped before the rewind point, including a
  crew loss and its reputation cost; what happened during the re-flight is retired as before.

- A craft that a rescue or resupply mission docked with no longer risks reappearing as a
  duplicate at the space centre. The absorbed-craft safeguard now reads the partner recorded on the
  dock event itself, so it also covers craft Parsek placed in the world. EVA claw grabs still do
  not count as docks.

- A dropped stage or probe whose flight was recorded only in the "relative to its parent" form
  is no longer deleted as empty. The empty-recording cleanup and the re-flight merge now count its
  drawable form as real data when it has at least two samples.

- Watch mode can no longer keep running with nothing to point the camera at. When a repeating
  mission starts its next lap, the camera now moves to a marker where the old ghost was before it
  is deleted, and watch mode gives up after three frames if it cannot re-aim. Flown: the hundreds
  of per-frame errors are gone and watching continues across the lap.

- The Watch button no longer tells you a ghost is "on a different body" when it is on the same
  one. A ghost too far away to draw now reads as too far away, and getting closer brings the
  button back (see the next entry).

- The Watch button now works within the 300 km its own tooltip promises. Parsek now works out
  where a ghost is from its recorded flight instead of a stale note, so a replay beside you can be
  watched; one at another planet is still refused. Pressing Watch on a nearby repeating mission
  no longer restarts it, and each row's Watch now reads its own schedule.

- The experience your crew earns from a recovered flight is now recorded in your career history,
  so re-flying that mission takes it back with the refund and science. It is matched to a flight
  the same way they are, every crew member aboard is recorded, and an unmatched recovery is left
  uncredited.

- Recovering a craft you have flown more than once now credits the right flight. Parsek now
  also checks the per-launch identity and drops candidates that are provably a different launch,
  falling back to name and time when there is none. A Real Spawn Control copy is now credited to
  no flight.

- Reputation paid out by a strategy is now recorded in your career history. Strategies like Open-Source Tech Program quietly hand you reputation as a side effect of something else you did - transmitting science, recovering a craft - and Parsek watched that happen and then wrote nothing down, so its reconstruction of your career drifted a little further from the game's own figure with every payout. It is recorded now, using the game's own reputation curve, so the two stay in step.

- Reputation a strategy takes from you is now recorded too, which fixes a drift on any career
  running Fundraising Campaign or Unpaid Research Program. The award and the skim are now recorded
  as two entries, as the game applies them.

- Funds a strategy skims from your income are now recorded in your career history too.
  Appreciation Campaign, Outsourced R&D and Leadership Initiative changes to contract rewards,
  advances and milestone awards are now recorded beside the payout, so your funds no longer drift
  from the game's own figure.

- The one-time safety backup Parsek makes of an existing save now recognises more careers as
  "already played". It now reads all three ways the game records a completed milestone, so a
  long-played career is no longer mistaken for a fresh one and left without a backup.

- Reputation awards now reconstruct at their full value instead of landing fractionally short.
  Parsek now sizes the game's top-up after its per-point shrinking the way the game does, so
  rebuilt reputation matches the game's own figure to within rounding.

- Recovering a craft now records the refund in your career history. Parsek asked for the value
  before the game had computed it and recorded zero; it now waits for the actual payment.

- A career whose first contact with Parsek is a flight now records the science and reputation it
  started with, not just the funds. Parsek now waits for all three balances to load before taking
  the starting figure.

- Science credited in the opening moments of a scene is no longer missed. Parsek now reads the
  scene's starting totals as soon as the game provides them, so a recovered experiment is recorded
  as recovered science instead of a missing transmission.

- Two places that quietly edited an existing career row now announce the edit, so nothing
  downstream keeps answering from the version before it: a launch claiming its build cost and the
  one-time starting-funds repair.

- Currency traded by an Administration strategy is no longer forgotten. Parsek now records both
  the science and the funds moved by one-off sales (Research Rights Sell-Out) and standing cuts
  (Patents Licensing). Reputation trades are still not recorded, and exchanges already made in
  older careers keep their incomplete record.

- A career that sold research through an Administration strategy BEFORE the fix above no longer
  produces a warning on every single career recalculation. On load Parsek measures how much of the
  pending trade allowance can never settle and stops waiting for that part, only where it is not
  holding your balance in step. Your science was never actually wrong.

- Science recovered from a returning craft keeps its flight attribution while a Patents Licensing style strategy is running. Those strategies leave a trailing zero-value echo behind each award, and the echo was clearing the note Parsek uses to tell a recovery apart from a transmission - so recovered research was filed as transmitted and lost its link to the flight that collected it. The echo is now ignored.

- Switching the interface from Advanced to Basic now shrinks the Settings window to fit, instead
  of leaving a band of empty space below the buttons. The re-fit could only grow the window; it
  now measures the content height in both directions. Position and width are unchanged.

- A career payout is no longer credited to a flight that has stopped existing. A recovery could
  be filed against an abandoned Re-Fly attempt left in the save, which was then swept away. The
  lookup now tells a live attempt (still credited) from a leftover (passed over); already mis-filed
  rows are reported rather than rewritten.

- Re-fly attempts that end without being merged now hand their career rows back properly,
  instead of leaving them labelled with a deleted flight. Concluding an empty attempt or choosing
  Discard now clears that label and keeps the funds and science, so a later merge cannot wrongly
  cancel a real payout.

- A replay whose flight path is stored in sections rather than as a plain list of points can no
  longer be thrown away as empty. The tidy-up pass now looks at the same place the merge step
  does, so it cannot delete a recording the merge would keep.

- Replays and rewinds no longer mistake a fresh launch of the same design for the craft they
  recorded. Every launch of a design shares one craft number, which led to relative positions
  recorded against the wrong craft, hidden ghosts, early debris endings and blocked spawns. These
  checks now also compare the per-launch identity; recordings without one behave as before.

- Going back to re-fly a separation is now steadier about the world it lands in. Sibling craft
  from the same separation are put away as replays only on a positive per-launch identity match,
  the rewind waits for the chosen craft itself to load, and the log names the craft holding a
  kerbal who cannot be seated.

- Kerbal experience now survives a rewind correctly: a crew member whose flight the rewind
  leaves alone keeps what they earned, and one whose flight the rewind replaces does not. Parsek
  restores the surviving flights' experience entries as soon as a re-fly ends, only ever adding,
  and Parsek's own housekeeping recoveries no longer grant experience.

- A craft that a rewind puts back in flight no longer leaves you holding its recovery payout as
  well. Recovery funds, recovery science and crew "home" status from a recovery after the rewind
  point are retired when you confirm the rewind, matched by per-launch identity; transmitted
  science stays. The rewind confirmation says so.

- A contract that comes back after you go back and re-fly a moment now keeps the progress it had
  at that moment, instead of resetting to the day you accepted it. Active contracts are now copied
  at each rewind point and restored from that copy.

- Science you earned after a rewind point, on a flight the rewind did not touch, no longer
  vanishes from the Science Archive and no longer lets you collect it twice. Parsek now creates
  the missing archive entry with the total you earned, only for results the ledger still credits.
- A booster you have already staged away no longer keeps writing its engine into the recording
  of the craft it left behind. Parsek stops reading parts that left the craft and rebuilds its
  engine list whenever the craft's shape changes, so parts that arrive later are recorded and no
  stale "shut down" keeps a boring tail from being trimmed. Background craft are covered too.

- A craft Parsek is watching in the background no longer freezes mid-burn when you warp away
  from it. Its plumes now shut off when it goes on rails, and when it comes back Parsek records
  every part change that happened while it was away instead of silently absorbing them.

- Four things that were supposed to be recorded, and were listed as recorded, turned out never
  to have been recorded on a real craft at all - they are now: heat-shield re-entry glow, airbrake
  and flap deployment, rover suspension travel and robot piston extension. Older recordings are
  unaffected.
- A Re-Fly you start and then end without actually flying now finishes on the spot, instead of
  leaving the mission in a state that only sorts itself out the next time you load. The empty
  re-flight is handed to the closing step, which decides it replaces nothing and closes the
  session with no warning or leftover marker. The rewind point stays re-flyable.

- Replayed craft now appear the way they actually looked, instead of the way they looked in the
  parts catalogue. The ghost's starting look (panels, gear, bays, lamps, robotics) now comes from
  the saved craft, with the flight's recorded events taking over from there, including resumed
  mid-mission stretches. Older end-of-flight-only recordings keep their old starting look.

- Robotic parts on a replayed flight no longer snap back to their resting pose at the point where
  the flight was cut in two, or at the moment a looped replay starts over. Servo poses and closed
  states now carry across a re-fly cut, hinges and pistons are read correctly from the saved craft
  (rotors left alone), and each loop cycle restarts servos from the first cycle's pose.
- A parachute you repack on EVA no longer replays as an empty can for the rest of the flight.
  Chutes are now tracked in four states, so a repack is recorded as its own event (including on
  background craft) and the packed look survives a re-fly cut. Already-recorded repacks are
  unchanged.

- Rover wheels now turn because the rover is moving, which is not what they were doing before.
  Spin is now derived during playback from ground speed and wheel radius, so coasting turns the
  wheels, reverse turns them backwards, and they stop off the ground. Old recordings benefit and
  new ones are slightly smaller.

- The two recording fixes above now have checks that run inside the game: wheel spin direction,
  a real parachute cut and repack, and a real rover wheel stopping when parked or airborne. Two
  demonstration recordings were added to the test save. Test-tooling only.
- Rewinding to a separation point no longer deletes the rest of your space program. Re-Fly used
  to remove every unrelated vessel, flag, science cluster and tracked asteroid or comet; now only
  the rewind point's own craft are put away. The debris cleanup now touches only craft the game
  classes as debris, replay identity also checks per-launch identity, and a missing target is
  refused cleanly.

- Ten in-game self-tests that reported "passed" while checking nothing - or could not check what
  they claimed to - now say what they actually did: missing context reports SKIPPED with what it
  needs, and two got real checks. Re-flown, two map-presence checks turned out never to have run
  (filed). Test-tooling only; no gameplay change.

- Glancing at a vessel you left behind no longer makes it disappear from Unfinished Flights.
  Switching to it closed its flight without recording its state, and the switch continuation hid
  its real outcome. Both are fixed, so the vessel stays listed and re-flyable until you Seal it.
- An automated crew-loss test flight can no longer call a craft that never left the pad "landed
  with crew alive". The verdict now requires the craft to have been seen leaving the ground, and
  names a flight that never did. Re-flown green. Test-tooling only; no gameplay change.
- The synthetic test flight used to verify crew-death bookkeeping across a rewind no longer
  carries a second copy of its crew member in the root of the flight history. The fixed fixture
  proved the release works, the crew-claims log line now counts permanent versus temporary claims,
  and the test checks that instead. Test-tooling and developer logging only.
- The automated-testing harness no longer benches a healthy test scenario because of a problem
  with the machine it ran on. Failures before the game starts (missing Python environment, busy
  machine) no longer count toward quarantine. Test-tooling only; no gameplay change.
- The developer log no longer reports a bogus internal-cleanup failure on every re-fly that
  continues the same vessel. The merge's leftover walk now passes over the running session's own
  record. Diagnostics only.
- Archiving a flight no longer removes it from the Timeline for good. The Archive checkbox lives in the recordings list, which Basic mode hides, so a flight archived in Advanced vanished from the Timeline with no way back. The Timeline's filter bar now has its own "Archived" button that brings archived flights back, marked "[archived]", in both modes; it is the same Archive filter the recordings list uses, and the Timeline still hides archived flights by default, exactly as before.
- After a merge that could not seal a Re-Fly slot, the message now points at the Timeline, where the Seal button actually is and which is visible in every UI mode.
- A kerbal who dies when their vessel is destroyed is now correctly recorded as dead on the career timeline. Previously the crew-fate step was skipped for destroyed vessels (the only flights that end with no vessel left to snapshot), so a dead crew member was treated like one still away on a mission: their seat got a temporary reservation and a stand-in kerbal was generated, instead of the permanent reservation a death is supposed to leave behind.
- Predicted flight tails and orbit-propagated ghost positions now keep their real orientation.
  Orbit angles were mixed between radians and degrees, so predicted orbits and ghost positions
  could point anywhere. New segments use one convention; older saved ones are left as they are.
- Parsek now predicts the right crash site for a vessel you leave falling. The terrain query used
  swapped axes and asked about a point tens of degrees away, and predicted tails were also
  misplaced at SOI handovers and turned on replay. Both are fixed and confirmed by in-game
  self-tests that now read zero. Already-saved predicted segments keep their old orientation.
- A flight tail predicted from an ALREADY-SAVED orbit now lands in the right place, and a
  predicted orbit Parsek writes down now replays the right way round. The predictor now converts
  between the game's angle reference and the textbook one at its single read/write point, fresh
  each time. Older saved orbits keep their angles; the ghost-position extender still owes this.
- Parsek's orbit predictor now solves very stretched orbits the way the game itself does,
  instead of losing its way on them. It switches to the game's sturdier method at the same point
  the game does, matching the game's positions, which matters for every landed craft. The gentler
  method has an iteration cap that logs if ever reached.
- A ghost replaying an orbit now holds the attitude it was actually recorded with. The replay
  built its frame from mismatched axes, turning every orbiting ghost (79 degrees in one example).
  This is a visible change for every recording; nothing on disk is rewritten. Predicted tails
  written by older versions will still replay turned.
- Added a self-test that measures the fix above against a live craft, starting from the
  recorder's own orientation capture, since the existing attitude self-test cancels a shared
  mistake. Test-tooling only; no gameplay change.
- An EVA in orbit is now recorded. A floating kerbal could make the game's trajectory predictor
  return invalid numbers, which aborted every recording frame, so an orbital EVA kept one point.
  Parsek now keeps the last good prediction, never stores a bad one, and logs it once.
- Concluding a Re-Fly that never flew (rewind, then end the session without launching) no longer leaves the save stuck part-way through the merge and failing on every later load. The merge now completes with nothing superseded, which is the correct outcome when there is no new flight to replace the original with.
- If a Re-Fly attempt ends up with nothing recording into it, Parsek now says so on screen and in the log at the moment it happens, instead of the attempt silently failing to replace the original at merge time.
- Leaving the flight scene during a Re-Fly attempt without moving the craft off the pad now shows the merge-or-discard prompt instead of silently throwing the attempt away. The idle-on-pad cleanup that discards a recording nobody flew was firing on a live Re-Fly attempt too, which left the session with nothing to conclude: no prompt appeared, the attempt never merged and never discarded, and its placeholder stayed in the save indefinitely.
- Launching a second copy of the same craft in one session no longer corrupts the first craft's recording: the reload's recording-resume now refuses to adopt a freshly rolled-out vessel (or any vessel from a different launch), so the new flight gets its own recording instead of writing its events into the previous vessel's.
- The plain go-back rewind (Rewind to Launch / warp back) now reconciles supply routes the same way a Re-Fly rewind does: routes created after the rewind target go dormant instead of continuing to run before their own creation point, and surviving routes correctly re-deliver re-played cycles instead of silently skipping them.
- After a rewind, surviving supply routes now restore their timeline-correct paused or active state, their completed and skipped cycle counters, and drop any armed Send Once or pause-after-cycle one-shot; a Send Once route recovering from a crash mid-delivery also pauses correctly now instead of staying active and sending a second cycle.
- Science gathered after a rewind point is no longer paid out when that timeline is undone by a Re-Fly: experiment results captured between the rewind point and the rewind itself are now discarded with the rest of the abandoned future, instead of being silently credited at the merge for an experiment that never happened on the surviving timeline.
- With Auto-merge recordings turned on (Settings), a vessel you leave surviving at the end of a mission (in orbit, landed, or splashed) now stays a real, controllable vessel on the timeline instead of becoming a visual-only ghost, and landed or splashed missions no longer interrupt with a confirmation prompt. (Closing that gap is what allowed Auto-merge to become the default later in this same release - see Settings, above.)
- New recordings no longer store two overlapping trajectory sections for the same time span around time-warp seams, which made the ghost's playback position ambiguous in those windows. Existing recordings are left untouched.
- A flight that ends in a crash before its recording is committed no longer saves overlapping trajectory sections at each booster-separation boundary; the recorder now closes and reopens sections at the exact same instant, so crashed-flight saves pass the same integrity checks as surviving flights.
- Supply-route inventory delivery now uses every cargo container on the destination vessel: when the first container is full, items are delivered into the next container with a free slot instead of being reported as undelivered. Pickup already worked this way; delivery now matches it.
- Supply-route inventory deliveries now deliver the full stacked quantity of a cargo item to a loaded destination instead of a single unit, and a manifest item is split across as many inventory slots as its stack size requires (one slot per unit for non-stackable items) so the delivered inventory is valid stock state on both the loaded and unloaded paths.
- Supply-route inventory deliveries now respect the containers' packed-volume and mass limits, summed across every cargo container on the destination: an item that would not fit is skipped as not-fitting at planning time on both the loaded and unloaded paths, instead of being written into a container that would refuse it.
- A kerbal who goes EVA and climbs straight back in without moving is now recorded as boarding again: the mission tree gets its board merge point and the EVA leg ends as "boarded" instead of the kerbal's recording being dropped as destroyed. If the mission tree is already left pointing at another recording by an earlier failed start, the board merge is skipped rather than overwriting it, so no recording is lost either way.
- The career-earnings self-check no longer reports a false problem every time a kerbal dies. It was looking for the reputation hit under a stock reason code that does not exist, so the reputation KSP actually deducted for the loss was never matched up and the check logged a warning about a missing earning channel on every crew death.
- Facility upgrades are now recorded on the career timeline the moment they happen, instead of only being noticed on the next scene change. An upgrade done and then followed by a quit or reload without changing scene was previously missed entirely; it is now captured immediately for both the stock upgrade UI and the developer test path.
- A failed write no longer destroys the file it was replacing. Parsek now confirms the new file
  landed before touching the old one and swaps it in atomically (or keeps a named backup copy),
  so recordings, the ledger, settings and other files survive a full disk or a locked file.
- Saving while Parsek is holding a restored mission tree open no longer leaves stray recording
  files behind. Parsek now decides whether the tree can be saved before writing any of its files.
- A kerbal who is re-flown and then brought home is released again instead of staying booked out
  forever. The crew verdict is now re-derived whenever a flight's outcome is written, which also
  fixes later space-centre recoveries and outcomes overridden to destroyed.

- Every Parsek window now carries a help box just above its Close button, showing the help text
  for whatever control you are pointing at, at a fixed height so windows no longer jump. Real
  Spawn Control's per-frame layout error is fixed, help texts were edited to fit, and many more
  controls now explain themselves. (Later superseded in part: the widest windows use one line.)

### Internals & Tests

- A month-old open question about why watch mode refuses at 144 km is closed, without a
  re-flight: the same-body check read a body note frozen at the ghost's first appearance. The
  refusal now logs all three of its checks. (Superseded later the same day: the Watch fix in
  Fixes now resolves the body from the recorded flight.)

- The career bookkeeping fixes above are now proved end to end, by an automated flight rather
  than by argument. A career hop with science and recovery now replays to match the game's saved
  funds, science and reputation, the fixture and test were replaced accordingly, and the flight now
  runs nightly.

- The nine spec comments, across seven test-flight specifications, that had been repeating the
  mis-quoted arrival number now say what was actually measured. Each was re-derived from flown
  arrivals; every conclusion held and no setting changed. Docs and comments only.

- The automated-testing suite gains a flight to Jool - by far the largest destination it has
  ever been pointed at - and sizing it corrected a month-old belief that course corrections arrive
  higher than asked. It captured on the first try; two more lanes replay it as a repeating mission
  (re-aim engaged at exactly three synodic periods) and check the re-planned arrival, and all four
  arrival lanes now also check the route's shape. Test tooling and docs only; no gameplay change.

- Two diagnostic instruments in the map view stopped crying wolf, and one of them stopped going
  quiet at the exact moment it was asked a question. The orbit-line flicker watch no longer flags
  a line going dark past the end of a recording, and the arrival-check counter now keeps separate
  rate limits for measured and empty frames, so three lanes now check their arrival reading.
  Developer tools, off by default.

- When a looped interplanetary mission declines to re-aim because its transfer got cut in two,
  the log now says so instead of appearing to blame a missing transfer, naming the sibling piece
  that holds the coast, but only when the pieces add up to a real transfer. Which missions re-aim
  is unchanged, and the one-piece requirement stays open. Diagnostics only; no gameplay change.

- Follow-ups to the test-asset trim, all three of which needed a machine the previous change did
  not have: the dead old-career loader code is removed, a retired storage format is dropped from
  the coverage ledger, and the agent instructions file now matches the code. Test assets, tooling
  and documentation only; no gameplay change.

- The automated-testing fixtures no longer commit the same spacecraft once per test save. Shared
  craft now live once in a library and are copied into each save at staging, unchanged at run
  time, with checks against duplicate or missing copies. Test assets and tooling only; no gameplay
  change.

- Committed test recordings no longer carry a second, human-readable copy of data the game can
  rebuild on its own. Two of the three readable text copies are left out of fixtures (the
  flight-path one is kept because tests read it), guarded by a check and the harvester. Real
  flights still write all three. Test assets and tooling only; no gameplay change.

- Committed test saves no longer carry three kinds of leftover that arrived with them and that
  nothing ever reads: rewind-to-launch snapshots (with their save references), stray quicksaves
  and empty marker files. A corrupted ignore file was repaired and fixture line endings are pinned.
  The test-asset folder falls from 1,226,000 to 550,000 lines. Test assets and tooling only.

- Removed a 74,000-line test fixture that the code had been refusing to load for three months,
  and closed a hazard hiding underneath it: the loader's fallback to a real career save on the
  developer's machine is gone, so a missing fixture now yields nothing. Test assets only.

- The recording analyzer now reports career rows that are filed against a flight it cannot find,
  so the rows already mis-filed in existing saves stop being invisible. It is a warning, not a
  failure, and also runs in the in-game invariant tests. A misleading "no playback data" log line
  was fixed too. Diagnostics only.

- The way Parsek decides "is this recording's craft the one in front of me" is now settled in
  one place, and the deliberate exceptions say why they are exceptions. The unsafe half of the
  spawn-state reconciler was deleted, and ending a re-fly session now clears its own hand-over
  note. Internal only.

- A new in-game self-test category checks the fix above against the real game rather than only
  in the headless suite: seven cells measure where a built replay's parts actually sit for a
  saved pose, including the loop restore, and a new scenario runs them unattended. Test-tooling
  only; no gameplay change.
- The fix that stopped a Re-Fly deleting the rest of your space program can now be proved inside
  a running game: six in-game self-tests compare the surviving world after a real Re-Fly with the
  saved one, and a new scenario drives them over a purpose-built fleet save. Not flown yet.
  Test-tooling only; no gameplay change.

- The developer-only stack provisioner no longer refetches pinned source code it already has. A
  warm cache now resolves its pinned sources with no network traffic, and the fetch log states
  the real reason a fetch runs. Test-tooling only; no gameplay change.

- The developer-only automated test that dismisses a kerbal now checks the roster it changed:
  the dismissed name must be gone and the other three crew names still listed. Test-tooling only;
  no gameplay change.
- Parsek's independent read of a career save now also sees the kerbal roster, the unlocked tech
  nodes with their parts, and the active strategies, with report-only comparisons for kerbals
  and tech nodes. Internal only.

- The rule that a flight's outcome may only be recorded through one place in the code is now
  enforced by the build instead of by reading, with a line-level allowlist of exceptions and two
  checks that keep that list honest. Internal only.
- The developer-only automated-test harness no longer destroys one run's evidence with the next.
  Two runs started in the same minute used to overwrite each other's results; a run now reserves a
  fresh name instead. Test-tooling only; no gameplay change.
- When Parsek declines to hide a stock Tracking Station error, its log entry now says what it
  checked: whether a ghost teardown was running and how many ghosts existed. The one error seen
  was identified as a stock shutdown problem. No behaviour changed. Internal only.
- One of the checks that decides whether Parsek may hide a stock Tracking Station error could
  never actually run. It now reads the whole error report, treats a missing position as no
  evidence, and logs its reading; with the current game nothing about which errors are hidden
  changes. Internal only.
- Settled an open tuning question about the developer-only automated Mun-orbit test flight
  instead of guessing at it: the two suspected settings are inert on the approach, which is flown
  by the autopilot mod's own node executor. Nothing changed; three checks pin it. Test-tooling only.
- The developer-only automated-test harness now records when an autopilot flight commits its
  mission from inside itself and then fails. Reporting only; no verdict changes. Test-tooling only;
  no gameplay change.
- Re-checked, and marked up in the code itself, four known coordinate-frame mismatches in the
  predictor that extends an unfinished falling trajectory after a craft leaves the scene, with the
  test flight that would settle them. No behaviour changed. Internal only.
- Removed a dead branch from the recordings list's reveal path and gave the path real test coverage. The branch tried to switch off the archive filter to expose a recording it had already un-archived one line earlier, so it could never run; the surrounding code kept working only because un-archiving the recording is what reveals it. Nothing player-visible changes. Internal only.
- The developer-only automated-test harness can now read what a flight actually left in the save
  file, not just count recording files: a new parser checks mission trees, end states, supersede
  rows, tombstones and rewind points against per-scenario expectations. Report-only until armed;
  the nightly rewind scenario is the first armed. Test-tooling only; no gameplay change.
- The developer-only automated-test harness can now reach two places it never could: it can start
  the game in the Tracking Station and leave the flight scene for the Space Center. Test-tooling
  only; no gameplay change.
- The new leave-flight test command refuses, immediately and with a reason naming the exact prompt, in the cases where leaving flight would raise a merge confirmation that no automated driver can answer - instead of appearing to work and then silently hanging until the step runs out of time. The mis-spelled-scene case is refused the same way rather than quietly starting the game somewhere else, which would have let a test pass while checking nothing. Test-tooling only; no gameplay change.
- The developer-only automated-test harness can now switch vessels the way the game does, through
  the map view's real "Switch To" path, refusing clearly when a real click would not switch.
  Test-tooling only; no gameplay change.
- The developer-only automated-test command that ends a re-fly session now waits for the rewound
  mission to finish resuming before it triggers the exit, so the nightly test now exercises the
  in-flight confirmation prompt end to end. Test-tooling only; no gameplay change.
- Fixed a developer-only automated-test command that drove a scene change without saving first,
  which discarded the re-fly marker before its merge dialog appeared; the scenario's untestable
  claims and stale exemption are corrected. Test-tooling only; no gameplay change.
- Added the first developer-only automated test in which a kerbal actually dies: a crewed pod launches, deploys no parachute, and hits the ground, so that what Parsek records about a crew death can be checked by a real flight rather than only by unit tests. It judges the death by reading the kerbal's own roster status from the game instead of assuming a fatal-looking fall, and it has now been flown end to end. Test-tooling only; no gameplay change.
- Found while building that test (developer-facing, reported not fixed): a mission set aside
  after its craft is destroyed could only be committed by leaving the flight scene, which the
  harness could not do. No player-facing effect. (Lifted later in this release: the harness can
  now leave for the Space Center.)
- Added the first career save in the repo that carries a flyable craft, built headlessly from two existing test saves rather than by flying one. Every career-economy test until now had to be run from the space centre with nothing in flight. Test-tooling only; no gameplay change.
- Fixed a developer-only automated test that reported its flight successful while the kerbal it
  was supposed to save died: the harness now fails a run whose post-flight steps report an error.
  Test-tooling only; no gameplay change.
- Diagnosed why the same test's kerbal died: its parachute was cut by a bump while still
  touching the craft. The EVA step now waits until the kerbal is clear; both fixes have been
  flown. Test-tooling only; no gameplay change.
- Five developer-only automated test flights were passing while blind to the thing they produce
  most of: their dropped boosters. They now require the booster-recording log line and start from
  their measured recording counts. Test-tooling only; no gameplay change.
- The automated-test harness now rejects an unparseable log check when the scenario is written,
  and its preview command checks scenarios instead of only printing them. Test-tooling only.
- Most of Parsek's in-game self-tests only ran when a developer triggered them by hand. Added 14 developer-only scenarios so 14 more categories of them run unattended; all 14 have been run end to end, pass, and now check an exact test count measured from a real run. Test-tooling only; no gameplay change.
- The full inventory of in-game test categories is now derived from the source rather than listed by hand, with each category marked as wired, wireable-but-blocked (and by what), or genuinely not runnable unattended (and why). Test-tooling only; no gameplay change.
- 68 of Parsek's in-game self-tests could only ever be run by a developer clicking a button, because the unattended runner never called the one entry point that knows how to reload a clean flight between destructive tests. It can now, so those 68 become automatable, and a first scenario drives two of them (a real recording taken through a real launch and a real exit to the Space Center, both branches of the merge prompt). Test-tooling only; no gameplay change.
- Closed another way an automated test scenario could report success while checking nothing: a test that inspects stored recordings passes trivially when there are none. The scenarios affected now load the full synthetic recording set and verify it arrived. Test-tooling only; no gameplay change.
- Fixed a developer test-harness bug that made any test category with a hyphen in its name impossible to pin a test count for, even though the game reported those counts correctly. Test-tooling only; no gameplay change.
- The automated-test flight autopilot can now issue any developer test-command mid-flight, not
  just "commit the mission tree", and a new flight uses it to fly a full rewind loop (fly,
  commit, rewind, fly again). Test-tooling only; no gameplay change.
- Known issue found and diagnosed by that new test flight (developer-facing, reported not yet
  fixed): a flight re-flown after a rewind is recorded into a new mission tree, so the old branch
  is not marked replaced and both stay live. No recordings are lost. (The stuck-merge half was
  fixed later in this release; the new-tree issue remains open.)
- Two rewind test scenarios that were marked "operator only, cannot run unattended" are now on the nightly rotation: the reason given (no way to enter the flight scene) was never true, and the other blocker they cited has since shipped. Test-tooling only; no gameplay change.
- Added two developer-only automated-test scenarios that check PLAYBACK rather than recording: they drive the in-game map-render parity tests, which compare the orbit geometry Parsek actually draws for a ghost against the geometry it recorded, and fail if that comparison never actually ran instead of passing on an empty measurement. Both have now been run end to end. Test-tooling only; no gameplay change.
- The automated-test harness no longer reports a render anomaly when a test's own diagnostic message merely mentions one by name: it now looks for an actual anomaly report rather than the word appearing anywhere in the log. One scenario was failing on a clean run because of it. Test-tooling only; no gameplay change.
- A developer-only test scenario that switches a diagnostic tracer on no longer leaves it switched on for every later test run on that install: the harness now resets the shared Parsek settings file to a known state before and after each run, so long unattended flights stop paying for a tracer they never asked for. Test-tooling only; no gameplay change.
- Fixed a developer test scenario that reported success while running no tests at all. Batch
  scenarios now state exactly how many tests must run and pass. Test-tooling only.
- Those stated test counts are now checked against the in-game tests themselves, so adding an in-game test fails immediately in the developer test suite, naming the scenario and the new count, instead of silently breaking an automated scenario on the next unattended overnight run. Test-tooling only; no gameplay change.
- Added two developer-only automated-test scenarios that run the existing in-game mission-loop and re-aim/periodicity test categories against the live game's real planet data. These tests existed but had never run unattended because no scenario referenced them. Test-tooling only; no gameplay change. On its first run the mission-loop scenario immediately caught a leak (below).
- Fixed developer in-game tests leaving stray recording files behind: tests that commit a
  synthetic tree now delete the files they created. Test-tooling only; no gameplay change.
- Added two developer-only automated test flights to Eve: a flyby (now flying green) and an orbit
  capture, the first inward transfers. The test autopilot got three fixes for them. Test-tooling
  only; no gameplay change.
- Added two developer-only automated test flights that land on the Mun and on Minmus and close
  the mission tree on the surface, and the landing watchdog no longer fires on one frame.
  Test-tooling only; no gameplay change.
- The commit log line that names where each recording ended now reports the right world for a landed or splashed recording. It used to print the last world the craft ORBITED, so a flight that circled the Mun and then came home and landed read as ending at the Mun. Log wording only; no gameplay change.
- When an automated test flight fails to reach the state it was flying toward, the harness now runs only the teardown that closes the recording and quits the game, instead of carrying on with the rest of the scripted steps (on one failed run that meant sending a kerbal out the hatch while the craft was still falling at terminal velocity). Test-tooling only; no gameplay change.
- An automated test flight that gives up because its time warp is running without actually advancing time now cancels that warp before the harness closes the recording and quits, so the shutdown steps no longer run against a still-warping game. Test-tooling only; no gameplay change.
- Career recalculation is slightly cheaper: the walk now skips a redundant re-sort of the action list when nothing changed it. Recalculated career values are unchanged.
- Added a developer-only way to run in-game test batches unattended, driven entirely by launch-time environment variables, plus a new set of recording-integrity checks that run in-game. It is completely inert in a normal game and never changes anything Parsek saves.
- The developer-only test-command channel's game-load step now detects a failed load (a save that returns to the menu, or one that never finishes loading) and reports it as an error instead of waiting indefinitely. Inert in a normal game; no gameplay change.
- The developer-only test-command channel's time-jump step now reports success correctly instead of always timing out (the clock keeps ticking past the target while the jump settles, which the old check mistook for a miss), and rejects a nonsensical jump target up front. Inert in a normal game; no gameplay change.
- Added three developer-only automated-test scenarios covering the live recording start/stop, commit, and discard cycle plus an in-game recording-integrity sweep over the synthetic corpus. Test-tooling only; no gameplay change.
- Added a developer-only automated-test fixture that injects a rewindable recording tree (a crashed booster with a rewind point) plus the first two rewind-and-merge test scenarios that drive it. Test-tooling only; no gameplay change.
- Added the first developer-only automated-test scenarios that drive a single career action (research a node, upgrade a facility, hire or dismiss a kerbal) and check the career totals moved by exactly the expected amount, across Career, Science, and Sandbox modes. Test-tooling only; no gameplay change.
- Added the three career/science/sandbox save fixtures those career-action scenarios load, with pinned starting funds, science, and reputation and a fixed roster. Test-tooling only; no gameplay change.
- The developer-only test-command discard step now also removes the discarded recording's leftover data files from disk, which the first full automated run caught being stranded permanently. Test-tooling only; no gameplay change.
- The automated-test provisioner now writes a complete kRPC server configuration instead of a partial one; the partial file silently disabled all remote-control command processing, which blocked the first autopilot-flown test flight. Test-tooling only; no gameplay change.
- Added the two stock-craft fixture saves (Jumping Flea pad hop, Kerbal X orbiter) the autopilot-flown test scenarios launch from, and the automated-test game instance now runs fully muted. Test-tooling only; no gameplay change.
- A destroyed test-flight craft now ends its automated mission within seconds instead of holding the game open for the full time budget, and the failure names the real cause. Test-tooling only; no gameplay change.
- The autopilot-flown orbital test scenario now completes end to end: launched, flown to orbit by autopilot, recorded, and verified green - including the dropped boosters being recorded as debris. Required a MechJeb integration re-pin plus mission-logic fixes found across five live flights. Test-tooling only; no gameplay change.
- Fixed the developer-only test-command channel's LoadGame verb, which always failed when booting a flight save straight from the main menu: it now adopts the loaded game before the flight scene change so the stock loader has a current game to read. Inert in a normal game; no gameplay change.
- The automation-stack provisioner now installs the full Parsek payload (version file plus toolbar icons), not just the plugin, so a provisioned instance no longer floods its log with a missing-icon error every frame.
- The in-game test runner's post-batch restore no longer times out on a vessel with no staging (a bare command pod): the stage-manager wait now recognizes that such a vessel legitimately has zero stages. Staged vessels wait exactly as before.
- Added two developer-only automated test flights that fly to the Mun and to Minmus, burn into a stable orbit there, hold it, and finish the mission recording while still parked around that moon, the first automated check of a recording that ends and is saved in another body's sphere of influence. Test-tooling only; no gameplay change.
- The automation-stack provisioner no longer reports a provisioned instance as drifted after every game launch: runtime caches mods write under their PluginData folders are excluded from the drift check, and a re-copy now clears stale leftovers first. Developer-only tooling; no gameplay change.
- The offline recording analyzer can now record a per-save baseline of already-known, accepted findings, so a gated run over a save with permanent already-filed issues fails only on genuinely new findings. The baseline never hides a finding from the report and never applies to a fresh mission save.
- Implemented the developer-only automation-stack provisioner's live phases: it clones a pinned KSP instance, builds the kRPC TestingTools shim from source, installs the pinned kRPC / KRPC.MechJeb / Parsek stack, and verifies (and can self-repair) the instance against a manifest. It never writes to your KSP install and never changes anything Parsek saves.
- Route resource transfers now log a per-resource cargo delta line (LiquidFuel, MonoPropellant, and so on) when a docked route window closes at undock, naming exactly how much each side gained or lost across the docked period. Log-only; no gameplay change.
- Added the developer-only two-vessel dock/transfer/undock automated-test lane and a headless fixture-forge that stamps its pre-placed-station save without an operator flight; each vehicle now separates its spent lifter stage and ignites its orbital engine after circularizing so it docks as its orbital stage only, never a full stack. Test-tooling only; not yet flown; no gameplay change.
- The automation-stack provisioner now stamps the kRPC server settings so a provisioned instance starts and accepts connections without a manual in-game click, and treats a later change to those settings as instance drift. Developer-only tooling; no gameplay change.
- The automation-stack provisioner now skips the copy, build, and extract work for anything already installed identically when re-provisioning a clean instance, and its drift check now catches a stray file added inside a stack component's folder (kRPC caches under PluginData are still ignored, since the game rewrites them). Developer-only tooling; no gameplay change.
- Added the developer-only automated-testing harness that runs in-game test scenarios start to finish with no human in the loop and classifies each run (pass, real failure, environment-invalid, or killed-on-timeout), with a coverage ledger tracking what got tested. It never touches a normal game install and changes nothing Parsek saves.
- The offline recording analyzer now distinguishes a still-rewindable recording whose rewind save is missing (a real defect, flagged as a failure) from a sealed recording's missing rewind save (a benign dangling reference, still only a warning). Developer-only tooling; no gameplay change.
- Added the developer-only mission library: the automated-testing harness can now FLY missions (a pad hop, a MechJeb ascent to orbit) through kRPC while Parsek records them, judging the flight by tolerance windows so autopilot variance never masquerades as a Parsek defect. Live flights pending an operator session; everything else is headless-tested.
- The developer-only test-command channel gained four new verbs: invoke a rewind, answer the post-re-fly merge dialog, jump time forward, and perform KSC career actions (research, facility upgrade, hire, dismiss) through the real stock paths - unlocking automated rewind and career-economy test scenarios. Inert in a normal game; no gameplay change.
- Added the developer-only ledger oracle: the harness now cross-checks career money, science, and reputation against two independent witnesses (what stock KSP granted at event time, and what the save file says afterwards), with Parsek's own arithmetic deliberately excluded from both, so any amount the ledger invents or loses is caught as a drift. Live verification pending an operator session; everything else is headless-tested.
- The automated-testing harness now re-runs only a flaked verifier tool (a wedged analyzer or a transient log check) against the same run instead of re-flying the whole ~10-minute scenario, and correctly reads a multi-category in-game test batch's combined pass/fail summary. Developer-only tooling; no gameplay change.
- The developer-only test-command channel now lets research-node run in Science mode (where R&D is live) in addition to Career, and gained a SaveGame verb that persists the current game in-place so a test can save and reload within one launch. Inert in a normal game; no gameplay change.
- Added an in-game test category and an unattended automated-test scenario covering this release's route-and-rewind behaviors (pause/resume timeline rows, dormant routes across a rewind, restored route status and counters, discarded post-rewind science) so they are verified automatically instead of by manual playtest. Test-tooling only; no gameplay change.
- Fixed the pad-hop automated test flight never actually opening its parachute: it now arms the chute at the apoapsis crossing while the craft is still slow, because stock refuses to open one at terminal velocity in dense air. Test-tooling only; no gameplay change.
- The pad-hop test flight's success terminal now requires the parachute to be observed open rather than merely commanded, so a terminal-velocity impact can no longer pass as a chute landing. It still also requires the craft to have reached the ground, and a missed deployment window now fails fast with a named reason instead of running out the clock. Test-tooling only; no gameplay change.
- Added a new autopilot-flown automated test scenario, proven live: ascend to orbit, deorbit, reenter, and splash down intact, with the full flight (dropped boosters and the deorbited stage included) recorded and verified green. Test-tooling only; no gameplay change.
- Added a Mun flyby / free-return autopilot-flown test scenario: ascend to orbit, plan and execute a transfer to the Mun, fly through its sphere of influence, and return into Kerbin's, covering cross-SOI recording under time warp. Test-tooling only; no gameplay change.
- Added a Minmus flyby test scenario reusing the same flight machinery with Minmus-sized parameters. Test-tooling only; no gameplay change.
- Added a Duna interplanetary flyby test scenario: eject from a high Kerbin park at the next transfer window, coast through the Sun's sphere of influence with time-triggered course corrections, fly past Duna, and exit into solar orbit. Flown and passing unattended (546 km flyby, free return). Test-tooling only; no gameplay change.
- The developer-only test-command channel gained three EVA verbs - send a kerbal out an airlock, plant a flag, and board a craft - driving the same stock paths a player's hatch/plant/board clicks use, plus three automated scenarios covering ground EVA with a flag plant, an orbital EVA re-board, and a sequential multi-kerbal EVA; all three have now flown green and exercise Parsek's crew-EVA branch, flag-event, and board-merge recording. Inert in a normal game; no gameplay change.
- The developer-only test-command channel's hire-kerbal action no longer charges the recruit cost twice: it was manually mirroring a funds debit that stock already applies automatically when a kerbal is hired, so the funds pool dropped by double the hire cost. Test-tooling only; no gameplay change.
- The developer-only test-command channel gained an EVA-parachute verb, plus a scenario where a
  kerbal bails out mid-air and lands under their own chute. Inert in a normal game; no gameplay
  change.
- That mid-air EVA test scenario now opens the test craft's parachute just after the top of its hop instead of on the way down, and waits for the game to report an actual open canopy before sending the kerbal out. Deploying near the ground was ineffective: the craft was already at terminal velocity, where the game refuses to open a parachute at all, so the run could never reach the EVA. Test-tooling only; no gameplay change.
- The mid-air EVA test now requires two consecutive readings to agree that the craft is safely under canopy before it sends the kerbal out, and the EVA-parachute verb no longer reports success on the poll it first reads the kerbal as gone. Test-tooling only; no gameplay change.
- The automated-test harness's check that no unexpected career reward fired during a test run
  had never actually looked at anything. Its patterns are now taken from real logs, declared
  rewards are recognised, and undeclared ones are reported (failing is opt-in per scenario).
  Test-tooling only; no gameplay change.
- The harness's render-anomaly check listed one anomaly name that nothing in Parsek can ever
  report; it is retired, and each checked anomaly can now be given an allowed count. Test-tooling
  only; no gameplay change.
- Nothing in the harness had ever read a log line Parsek did not write, so raw game crashes passed
  every check. Each run now records those counts, with an opt-in ceiling. Test-tooling only.
- The reward-check rewrite above was itself half wrong, and is now corrected: the game only ever
  prints reputation rewards, so the funds pattern is retired. Test-tooling only; no gameplay change.
- Extended the developer tests for what happens when a recording saved by an older, incompatible
  version of Parsek's storage format is found in a save: a full on-disk round trip, quarantine of
  orphaned files and more tree shapes. Test-only; no gameplay change.
- The harness's unexpected-career-reward check can now be armed on a scenario that actually
  flies: a declared reward can name a time window instead of an exact instant. Test-tooling only;
  no gameplay change.
- The harness's pre-launch check on a scenario's declared career rewards now runs the full
  post-flight validator instead of a hand-written subset, so reward typos are caught before the
  game boots, and an oversized timestamp no longer crashes the batch. Test-tooling only.
- The unexpected-reward check is now enforcing for the first time, on the crew-loss scenario,
  after three flights confirmed its declared reward windows. Every other scenario stays advisory.
  Test-tooling only; no gameplay change.
- A harness run that asks for pre-made recordings to be injected into its save now checks, before
  launching the game, that the injection actually wrote them, and stops in seconds with the real
  cause instead of failing minutes later. Test-tooling only; no gameplay change.
- The source-scan that keeps the harness's pinned in-game test counts honest no longer quietly
  assumes a test it cannot read is batch-enabled; a non-literal flag is now counted as not
  batch-runnable and flagged. Test-tooling only; no gameplay change.
- Two developers (or two agents) working in parallel checkouts can no longer corrupt each other's
  automated test runs. The harness and the setup tool now share one machine-wide lock, held for
  the whole run, claimed atomically, expiring on a timer, and naming its holder when it refuses.
  Test-tooling only; no gameplay change.

## 0.10.3

### Features

- The first time Parsek opens an existing save, it now makes a one-time safety backup taken before
  Parsek changes anything, as a separate timestamped "pre-Parsek" entry in the Load menu. It runs
  once per save, includes saved craft, skips brand-new empty careers and can be turned off under
  Settings > Data Management; it only protects saves first opened by this version or later.
- Re-aimed looped landings now connect their arrival to the re-aimed transfer: the recorded approach, capture, and destination parking turn rigidly about the destination so the incoming line meets them, while the descent and touchdown stay exactly at the recorded landing site. Any mission shape outside the supported single-destination landing profile renders exactly as before.
- Supply runs that transfer across the claw (Advanced Grabbing Unit) can now become Supply Routes, with the same proof rigor as docked runs: a claw grab opens the same connection window as a dock, transfers across it deliver or pick up normally, and asteroid grabs count as structural (mining gains stay covered by harvest provenance). Unrecognized modded coupling types are rejected by name instead of being treated as docks, and grappled connections are labeled in the route panels.
- A mission docked by a vessel from another mission can now loop its whole shared journey from its own side: the Missions window offers a "Partner journey" row for each such dock, and including it pulls the docked stretch and the vessel's post-undock flight (recorded in the other mission's tree) into this mission's selection and loop. Cross-tree missions loop at their faithful recorded cadence (no launch-window phase lock yet); existing missions and saves are unchanged.
- A looped multi-moon tour (the "Jool-5" profile) now aligns its moon encounters on replay instead
  of rendering every encounter seam disconnected: the arrival hold aligns the moons' joint
  configuration (for stock Laythe/Vall/Tylo, about one Tylo orbit). Configurations that do not recur
  (Bop/Pol legs, non-tidally-locked moon landings, too little loop slack) and station-bearing shapes
  fail closed to faithful with an amber reason (M-MIS-6).
- A looped interplanetary mission that both lands and docks with a station at the same destination
  now aligns both on replay instead of failing closed with an amber: the arrival hold snaps onto the
  station's phase and extends by whole station orbits until the landing rotation is in tolerance.
  Geometry that cannot align keeps the amber, now naming the miss; with landing-body alignment Off
  it degrades to the plain station hold.
- Supply routes now draw their recorded launch-to-dock path as a line on the flight map and in the
  Tracking Station, toggled by a new "Show supply route paths on map" setting (on by default).
  Inter-body routes draw their recorded paths at both ends; the transfer between them stays with the
  route ghost's own render.
- A supply route's detail panel now lists its recent cycles' cargo flow (newest first, last 5): what each cycle charged or took from where, picked up where, and delivered where, with shortfall cycles highlighted, so a route that is bleeding cargo (for example a crashed run that still debits its depot) is visible at a glance.
- Docked stretches are now selectable mission intervals: a dock (or a kerbal boarding) splits the vessel's timeline in the Missions window, the docked interval shows the combined vessel's real controller and crew counts (no more undercounting the station you docked to), and unchecking the pre-dock interval starts the mission's render at the dock. Existing saves keep their exact selections; old exclusions automatically cover the new docked sub-intervals they always covered.
- Supply routes now deliver at the displayed dispatch interval: the docked loading stretch no longer pads the realized cycle, so a route whose interval was shorter than the old launch-to-undock window delivers more often than before, and the route ghost retires at the dock instead of sitting docked until the undock.
- Supply run candidates can now be dismissed: each candidate and near-miss row in the Logistics window gets a Dismiss button that hides trees you never intend to run as routes, and a collapsed "Dismissed (N)" list at the bottom of the Candidates section lets you restore any of them later.
- Undock-to-undock depot shuttles can now become supply routes: a run that starts at a recorded
  docked-origin window (dock at depot A, load, undock, deliver at depot B) is accepted with depot A
  as origin, and the route loops only the transit leg. Shapes that still cannot be routed keep a
  specific rejection reason naming the docked-origin moment instead of the generic "cargo already
  aboard" message.
- A supply route held because another route reserved a shared depot's cargo for its own in-flight cycle now says so in the Logistics window, naming the reserving route, instead of wrongly claiming the depot is out of that resource.
- A held supply route now names its specific blocker directly in its Status cell (for example "Held: Depot A out of Ore" or "Held: waiting for 'Return Run'") instead of a generic status sentence with the reason hidden in the tooltip. Long reasons are shortened in the cell; the full text stays in the tooltip and the detail panel.
- Committing a flight that qualifies as a Supply Route now prompts you once: a screen message announces it and the Parsek window shows a small banner with Open Logistics / Dismiss buttons (Dismiss also hides the candidate, reversible from the Dismissed list). Each flight prompts at most once, and never during test runs.
- Supply routes now work between planets: delivery follows the transfer windows the ghost flies, and the cadence setting delivers every Nth window.
- A supply route that was dispatched and then rewound past no longer leaves the depot charged with the cargo undelivered: the abandoned-future route ledger entries are now dropped at the rewind so the re-flown route re-delivers exactly once and is charged exactly once.

### Fixes

- A recording's vessel or EVA kerbal no longer materializes overlapping another craft when the primary spawn path is rejected and the degraded fallback runs: the collision-avoidance walkback position is now preserved through the fallback, and a landed endpoint recorded with exactly zero velocity no longer flakily rejects the primary spawn.
- A re-aimed looped landing's arrival approach no longer rotates the wrong way around the destination body: the arrival re-stitch read its rotation angle with an inverted sign on live KSP, doubling the gap at the SOI-entry seam instead of closing it. The touchdown site was never affected; caught by the in-game landing-coincidence canary on the first full test sweep.
- The Settings "Defaults" button now also restores "Show supply route paths on map" to on; previously that single toggle was left unchanged while every other setting reset to its default.
- A recorded vessel or EVA kerbal that re-materializes above the surface without a stored terminal
  orbit (breakup debris, an in-flight EVA, a docked or coasting vessel) no longer appears
  off-position and flips its situation a frame later: its rebuilt orbit now uses the body-relative
  frame KSP's state-vector API expects.
- A campaign save whose committed trees and missions failed to load (leaving the in-memory store empty while the recording sidecars still exist on disk) is no longer hollowed out by the next save: Parsek now detects that load fault and re-writes the trees and missions from the on-disk save instead of overwriting it with an empty set, so a one-time load failure can no longer progressively erase a save's committed recordings.
- Map ghost icons no longer snap visibly along their orbit at extreme time-warp (roughly 344x and up): the map-orbit refresh ran on a fixed half-second real-time timer, which at those rates spans hundreds of game-seconds per tick, letting the icon ride a stale orbit and jump ~1 Mm on each refresh. The refresh cadence now scales with the warp rate so one tick never covers more than 30 game-seconds; behavior at normal speed is unchanged.
- Rotated burn-leg trajectory lines on the map (the "bridge" arcs connecting two orbits, e.g. an
  escape burn after a phasing loiter) no longer slowly change shape at warp: anchored legs are now
  drawn frozen in the non-rotating frame, so the bridge is rigid. Launch ascents, descents and other
  surface-glued legs keep rotating with the planet.
- A looped re-aim arrival now hands off cleanly in flight too: while the descent clip plays, the transfer/loiter member's flight 3D ghost hides (mirroring the tracking-station icon handoff), so only the descending vessel exists at the handoff instead of a second ghost still circling the parking orbit. The map/TS icon handoff and the flight ghost handoff now share one decision, so the two scenes can never disagree on when the handoff fires.
- The route detail panel's recent-cycles lines now surface stored-part inventory shortfalls: a cycle short only on inventory items gets the shortfall highlight and a "(source was short)" note, and a fully blocked inventory pickup reads "picked up 0 of N inventory item(s)" instead of "picked up nothing" with no explanation.

### Internals & Tests

- Fixed two FLIGHT in-game tests failing when the batch ran from an orbiting station rather than a
  landed vessel: the EVA walkback fixture sizes itself from the active vessel (and skips when it
  cannot), and the loop explosion anchor scales its tolerance with the scene's float grid. Test
  fixtures only.
- The in-game test runner (Ctrl+Shift+T) now has a search box that filters the category/test list live as you type, matching category and test names case-insensitively (with an "x" to clear). The filter only changes what is shown, so Run All and the per-category Run buttons still run every test regardless of what is typed.
- Fixed the undock-to-undock shuttle in-game gate (`LogisticsShuttleRuntimeTests`) failing its first live run: the synthetic tree's recordings never carried their tree id, so the built route could not derive its backing mission and the loop-unit resolve returned nothing. Test fixture only; production route behavior is unchanged.
- Added an isolated-tier in-game canary (MapRender category) automating the high-warp map-render
  check: with tracing forced on and a looped station/re-aim ghost live, it steps TimeWarp 50x to
  1000x and back and asserts zero icon-jump anomalies and inertial-basis bridge legs. It skips
  loudly when the save has no suitable mission or high warp is unavailable.
- The in-game harvest capture gates now discard the flight session's ephemeral auto-recording before
  starting their own, instead of skipping on it (all three gates skipped in every session). The
  discard happens only after each gate's craft-capability check, so an unsuitable craft still skips
  without touching the player's recording.
- The in-game test runner no longer runs a restore-after-execution test from the row play button when its flight baseline could not be captured: `RunSingle` now applies the same baseline-availability gate as Run All + Isolated, so such a test skips rather than mutating live flight state with no saved baseline to restore.
- Automated in-game gate for the claw producer: an isolated-tier test spawns a claw vessel and a
  PotatoRoid next to the active vessel (from orbit or the pad), drives the real couple and release,
  and asserts grapple stamping, asteroid ghost geometry, release and structural-grab admission. It
  discards the session's auto-recording in setup; the stock contact capture and a full live route
  cycle stay operator-run.
- Cross-tree partner-journey missions now have an automated in-game merge gate: a synthetic two-tree dock fixture drives the real link discovery, spanned-set loop enforcement, shared-span loop-unit build with fail-closed periodicity, and mission save/load round-trip in one test-runner pass, replacing the manual two-vessel docking playtest.
- The landing+station joint arrival alignment now has an automated in-game merge gate replacing the manual playtest: a synthetic dual-constraint destination is driven through the real mission loop builder with live ephemerides and both alignments are verified per loop, alongside a real-save joint-mission check that runs when such a mission exists in the loaded save.
- Added an automated in-game merge gate for the M-MIS-6 multi-moon configuration hold: it drives the
  real arrival-hold planner against the live stock Jool system, asserting Laythe/Vall/Tylo engage
  the hold with every encounter in SOI tolerance and that adding Bop fails closed with an amber.
  Replaces the manual looped-Jool-tour playtest as the merge gate.
- The flight descent-handoff fix now has an automated in-game merge gate: a new batch-safe Missions test probes the real re-aim landing mission in the loaded save (s15 "Duna One") through the live builder and asserts the transfer/loiter member hides while the descent plays and exactly one ghost renders at the handoff, replacing the manual playtest gate.
- The logistics legibility milestone (M6) is complete. Supply route recovery credits keep their fixed one-interval delay by decision (the evaluated per-run landing clock was ruled out: its timing drift is bounded per cycle and totals zero, so the simpler behavior is permanent).
- M-MIS-10 verification-sweep coverage for claw couples and off-Kerbin launches, with no production
  change. Headless and in-game tests pin that a claw grab records as a dock-equivalent branch point,
  that the PotatoRoid survives ghost building, and that a Mun pad launch schedules on Mun-rotation
  multiples (never Kerbin's). The live claw grab and flown off-Kerbin launch remain operator-run.
- Re-aim render-path canary (M-MIS-2 P5, test-only): a new in-game test asserts that the map orbit
  icon and the body-fixed trajectory polyline read the same loop shift for a real re-aimed loop
  mission in the loaded save, across two frames and two loop cycles. It skips on saves with no
  re-aim mission.
- Loop-unit API hardening on the Missions-to-Logistics seam, with no behavior change: supply routes
  cache their built loop unit instead of rebuilding it every tick, dock-crossing detection is
  centralized in one emitter, and the loop cycle index carries an explicit flat-vs-scheduled type.
  Route firing, replay keys, escrow and ledger rows are unchanged.
- The undock-to-undock shuttle route lift ships with an automated in-game gate: a synthetic shuttle tree runs the real analysis, builder, and loop-unit pipeline and fires two consecutive deliveries through the live orchestrator one dispatch interval apart, so verifying the trimmed transit loop needs no hand-flown shuttle playtest.
- Logistics / time-rewind determinism (Rec-3): a supply route that delivered or debited cargo inside
  a flight you then discard without a rewind keeps its funds row and cargo, so the career economy
  stays consistent. This is intended (a route delivery is a live career event); it is now logged as
  a behavior-neutral diagnostic warning naming the route, cycle and amounts, and nothing is
  reversed.

## 0.10.2

### Fixes

- Fixed a career freeze on the first climb to space (and sometimes during a Kerbin landing): KSP's repeatable world-record achievements (altitude, speed, distance) fire continuously while climbing, and Parsek was recording every single one as a separate entry and recomputing the whole career each time, which ground the game to a halt. World-record rewards are now tracked once per record type, so the climb stays smooth.
- Re-aimed interplanetary transfers no longer render the heliocentric leg tilted out of plane: a re-flown Kerbin to Duna transfer now lies in Duna's orbital plane instead of climbing several degrees "upwards", and an inclined target is never wrongly flattened toward the ecliptic.
- Discarding a flight recording no longer corrupts contracts: a contract you completed live during that flight now stays completed (and its science and world-record milestones stay credited) instead of reappearing in the in-progress tab as a still-open, re-completable duplicate. Discarding a recording drops only the saved ghost, never the career progress you actually earned.
- The tracking station ghost icon now stays on its drawn trajectory during engine-burn segments (for example the escape burn out of Kerbin orbit): it previously drew on the unrotated recorded track, visibly off the line, whenever the burn leg was rotated to connect its surrounding orbits.
- Tracking station ghosts no longer blink out entirely for a moment when a multi-part mission hands off between its recorded segments: the fallback icon keeps drawing until the orbit icon actually takes over.
- Looped landing-mission ghosts now retire cleanly at touchdown on the map and tracking station: the descent ghost stops at the end of its recorded descent instead of gliding on below the planet surface.
- After switching vessels, a far-away ghost's map orbit line no longer takes tens of seconds to appear: the line was waiting on the ghost's 3D model build (time-sliced, slowest for distant ghosts); the map presence is now created as soon as playback registers the ghost.

### Internals & Tests

- Map render cutover cleanup (phase 5a): the old per-frame orbit-line show/hide decision code was removed now that the new render pipeline makes those decisions, so a driven ghost's map line, icon, and visibility come from one source. Below-atmosphere, end-of-recording, and declined re-aim ghosts keep their existing behavior, and a source gate keeps the removed code from growing back.
- Map render cutover cleanup (phase 5b): the cutover flag and the legacy per-ghost draw-signal side-channel were removed, so the new render pipeline decides unconditionally from one signal; the polyline draw host is kept as a documented fallback for the populations the pipeline does not yet model, its descent clock now comes from the phase-6 seam stitcher, a descent seam-kink diagnostic went live at the draw site, and grep gates lock every deletion.
- Map render review wave 4: diagnostics-label fixes (predicted orbit tails no longer mislabeled as
  synthesized transfers, clearer trace-skip labels), a per-frame allocation removed from the sampler
  path, test hardening, and dead-code and stale-comment cleanups. No render behavior change.
- Code-health refactor pass over recently added systems, with no behavior change: several large
  methods (supply-route builder, mission loop-unit builder, map render-session rebuild, mission
  scheduling, route revalidation, relative-anchor resolver, spawn safety, sidecar codecs) were split
  into same-file helpers. No gameplay, save-format or log change.
- De-duplicated repeated blocks across the route and settings code (settings persistence, switch-segment refusal logging, route-codec field loaders, and recovered-credit sums) into single shared helpers. No behavior change.
- Introduced two shared owners to remove copy-pasted code: a route-id log-shortening helper used across the logistics route files, and a shared ConfigNode codec for route endpoints and connection kinds used by both the route and route-proof serializers (the on-disk byte and field order is unchanged). No behavior or save-format change.
- Log hygiene: the ghost map-polyline build and below-surface-exclusion diagnostic lines are now rate-limited per recording, so an active descent no longer repeats them at frame rate in the log.

## 0.10.1

### Features

- Resumed recordings that change nothing are now discarded automatically: if you Fly or Switch-To a vessel and then leave the scene (or switch away again) without altering its orbit or landing position, docking, staging, firing an engine, or taking any other recorded action, the do-nothing segment is dropped instead of being kept and replayed as a boring ghost.
- Waterfall support: with Waterfall plus a config pack such as Stock Waterfall Effects installed, the flown vessel shows Waterfall plumes while ghosts keep their stock-style engine plumes and RCS puffs. Ghost effects are rebuilt from each part's original effect definitions, which the config packs delete.
- ReStock and ReStock+ support: ghosts keep ReStock's engine plumes and RCS puffs in every configuration (ReStock alone, ReStock plus Waterfall config packs, and ReStock+ parts), and the parts showroom gains ReStock+ engine, RCS, antenna, service bay, and fairing showcases when ReStock+ is installed.

- Supply routes can now start from any docked origin, not just KSC: each cycle physically removes the delivered cargo from the origin vessel's tanks (loaded or unloaded), and the route waits when the origin runs dry. Hub and spoke networks now work by chaining routes.
- Routes have a dispatch priority you can set in the route detail panel; when several routes contend in the same tick, lower priority numbers go first.
- A supply run that starts undocked with cargo already aboard is now rejected at analysis with guidance: start docked to the origin, record the mining, or launch it from KSC.
- Pickup supply routes: a route can now load a resource or a stored part (inventory) from a vessel onto the transport, the reverse of a delivery, and a single dock can both deliver and pick up. A run whose cargo does not add up (more left aboard than ever arrived, or a stored part on the transport the destination never gave it) is rejected with the unaccounted amount named.
- Pickup routes dispatch and run: each cycle physically removes the picked-up resource and stored-part inventory from the source vessel (loaded or unloaded) at the dock, matched to the exact item, and the debit is charged exactly once and never re-applied across a save and reload. A pure-pickup route is accepted with the pickup vessel as its source and delivers nothing.
- Docked-origin routes that move stored parts now debit those parts from the origin vessel, so a route that delivers cargo containers works the same as one that delivers fuel.
- Docked-origin routes now record the origin's location at recording start, so a surface depot that changes vessel id can be found again by proximity, like destinations already could.
- Multi-stop delivery routes: a supply run that docks at several bases in one flight (for example KSC to Base A to Base B) now becomes a single route that delivers at each stop, firing every delivery as the ghost reaches that base's recorded dock. The run renders from launch through the last dock and never spawns a real vessel.
- Multi-origin supply routes: a run that loads cargo from several depots, or loads at a refinery then delivers at a station all in one flight, now becomes a single route that debits each source at its own recorded dock; the route waits, naming the short depot, unless every source can cover its load, and a competing route cannot drain a depot a route has reserved for an in-flight cycle.
- Round-trip supply routes: two one-way routes can be linked into a round-trip pair from a route's detail panel so they alternate, each dispatching only after its partner completes a run, modeling a single reused transport flying out and back; a paused partner is bypassed so the other keeps running on its own schedule.
- Looped missions that rendezvous with a single station orbiting the launch body now relaunch phase-locked to the station's live orbit (the period cell reads "(station window)"), with an amber countdown tint when the station's orbit has drifted since the recording. Other rendezvous shapes (multiple stations, vanished anchors) keep the previous behavior with a logged reason.
- Looped missions that rendezvous with a station orbiting another body now align too: a depot around
  the Mun or Minmus joins the launch-window schedule, and a depot around an interplanetary
  destination (such as Duna) gets a short per-loop arrival hold at the station's recorded phase. A
  destination with both a landing and a station now plays the arrival faithful, with an amber
  countdown explaining why.
- Looped interplanetary missions to eccentric destinations (Eeloo, Moho) now re-aim more launch windows: the transfer-time search widens with the target's eccentricity, so a window where the planet's orbital distance has drifted resolves a re-aimed transfer instead of replaying the recorded path; windows that still cannot be solved keep failing closed to the faithful recording.
- Looped interplanetary missions that coast in a solar parking orbit before the transfer burn (a
  two-burn departure) now re-aim instead of replaying at the wrong time: the map draws the parking
  orbit connected to the re-aimed transfer and the Missions tab shows the launch window instead of
  "not aligned". Eccentric, off-orbit or longer-than-one-revolution parks still fail closed to
  faithful.
- Re-aim: looping interplanetary missions that depart from a heliocentric parking orbit now draw a clean transfer from the ghost's actual park position to its destination with the arrival re-timed to match, so the icon traverses continuously from park to transfer to capture, at every launch window (including missions whose recorded flight is longer than their own transfer window).
- Scheduled looped missions with a parking-orbit loiter before the rendezvous or transfer now re-time that loiter automatically each cycle (keeping between 1 and recorded+10 revolutions), so nearly every launch-pad window aligns with the station instead of one in a few hundred, and the recorded dead time stops replaying every loop. A window the re-timer cannot reach launches with the faithful loiter and an amber countdown tint.
- Looped interplanetary missions that landed after parking in destination orbit now align the landing to the live planet: the recorded destination parking loiter is re-timed each cycle (keeping 1 to 10 revolutions) so the deorbit reaches the recorded surface site, instead of leaving such missions unaligned when a destination parking orbit was recorded.
- The station phase tolerance for these aligned windows is now 3 degrees (was 1), sustaining runs of consecutive daily launch windows instead of two or three before a multi-week gap; the Missions window's loop period now reads days instead of weeks for station resupply missions.
- Re-timed launches no longer teleport during rendezvous burns: recorded burn arcs replayed off the planet's rotation grid are now derotated to their true positions in flight, map, and tracking station views (previously the ghost and its map icon jumped up to 46 degrees around the planet when approaching the station).
- Looped interplanetary missions whose loop is longer than their transfer window now launch each
  loop slightly earlier, when the launch site has rotated back under the recorded path, so the
  ascent meets the escape trajectory with no gap (previously offset by up to a couple hundred
  degrees); the ghost briefly coasts at the SOI edge to rejoin the recorded timing. "Warp to..." now
  lands 15 seconds before that launch.
- Looped interplanetary arrivals whose re-aimed transfer reaches the destination earlier than the recording no longer leave the post-parking approach — the deorbit-to-landing, or the rendezvous-and-dock at a station — stuck rendering at the wrong planet rotation with the icon frozen on the parking orbit. The approach now circles the parking orbit until it lines up with the recorded geometry, then plays connected to the recorded surface site or docking target each loop.
- Looped re-aim launches now align on every loop, including tightly-packed ones with no spare time
  to launch early: the next launch appears as a second ghost lifting off while the previous one is
  still arriving, so the ascent and escape line meet on every loop. That ghost's map and
  tracking-station marker now rides its ascent line from liftoff instead of popping in once it
  reached orbit.
- Looping interplanetary missions whose recorded flight is longer than the transfer window between the launch body and its destination now re-aim correctly at every relaunch, not only the first: the loop relaunch cadence is rounded up to a whole transfer-window interval so each replay departs on a real window and reaches the destination's live position, and each loop finishes before the next begins.
- Looped missions whose recording ends docked no longer show their map icon circling a wrong orbit (and jumping at time-warp changes): the map ghost's orbit could be seeded from the recording's docked endpoint instead of the parking orbit the loop is actually replaying.
- A looped mission's map icon no longer flashes at a wrong position for one frame when its map ghost is created (most visible as a blip at high time warp).
- A ghost's map and tracking-station trajectory now draws its full path through the current sphere
  of influence as one continuous line, keeps it on screen as the icon travels (including across
  chained segments), and stops at the first full repeating orbit or SOI change. Planet-rotating
  pieces hide once flown past while upcoming ones stay visible, and curved connectors bridge real
  gaps to the orbits.
- The Logistics window now says why a route is not delivering: a blocked route's detail panel names the exact hold reason (origin out of a named resource, origin vessel missing, not enough funds, destination full, or stored-part cargo not yet supported) with how long ago it was checked.
- Supply routes now work with resources from other mods: any resource KSP knows about can be recorded, analyzed, delivered, and charged at its own unit cost, with unknown resource names excluded and logged instead of priced at zero.
- Mining routes: a supply run that drills or converts cargo during the run (stock and modded drills, including asteroid and comet drills on an already-grappled asteroid) now records the harvest and becomes a valid route, with no depot debit for harvested cargo; a cargo gain with no recorded source is rejected with the exact unaccounted amount named.
- The per-cycle funds charge for KSC routes built from new recordings is now based on what was aboard at launch instead of what remained at docking, so harvested cargo is never billed and burned transit fuel is no longer free; existing routes keep their old cost.
- In the Recordings tab, the Loop checkbox and Period cell now appear only for recordings you can
  watch fly (takeoff or landing, docking, approach to a base or station); coast-only recordings and
  debris no longer offer a loop toggle, and group toggles count only watchable ones. Leftover loop
  flags on non-watchable recordings from older saves are cleared on load; Mission looping is
  unchanged.
- Added a step-by-step run log, opened from a "Log" button on each mission (Missions tab) and each supply route (Logistics window): it lists launch, staging, dock and undock, deliveries, and the run's end, each with its time, status, and location. Identical events that happen at the same instant (like several boosters separating at once) collapse into a single "xN" line.

### UI

- Removed the per-recording loop (`L`) toggle from the Timeline window rows; it cluttered the list without a way to set the required loop interval. Manage looping (and its interval) from the Recordings tab as before.

### Settings

- Removed four developer-only toggles (smoothing splines, anchor correction, anchor taxonomy, and outlier rejection) from the career Parsek settings tab. These were rollout gates that had settled on their on-by-default behavior, so the ghost-trajectory rendering pipeline is now always on with no toggle to flip.

### Fixes

- Better Time Warp compatibility: recording splits on airless bodies keep their correct approach altitude even when Better Time Warp relaxes KSP's warp altitude limits, because Parsek now snapshots the stock limits before the mod overrides them.
- Fixed a looping transfer ghost drawing only the first piece of its incoming sphere-of-influence approach orbit line on the flight map, with the rest of the curve appearing seconds later.
- A looped delivery ghost that docks with a station you are flying now docks against the live station, not a ghost copy parked at the station's recorded position about 20 km away; the station's own duplicate ghost is hidden (in flight and on the map) only while a delivery ghost is actively docking it, so watching the route replay near your parked craft no longer hides the inbound delivery meshes.
- Looped-mission map and tracking-station trajectory lines no longer vanish when the map is zoomed far out. Past the zoom-out threshold they now switch to the same flat 2D drawing mode stock orbit lines use, instead of staying in a 3D mode that drops them at distance.
- At high time warp, a looped ghost's map icon is now placed on its orbit line as soon as it appears. These ghosts are rebuilt every frame and the icon used to start at its spawn point and snap onto the orbit a frame later; the map now positions the freshly-built icon on its recorded orbit at creation.
- At high time warp, a looping ghost's map icon no longer flicks far off its own orbit line (reading as a brief duplicate or displaced icon). The icon is now re-snapped onto its orbit the same frame the orbit updates, instead of trailing it by a physics tick, on both the orbit-raise gap-glide and the steady looping-orbit paths.
- A looped landing ghost's map and tracking-station icon now rides its whole descent, from the
  deorbit arc through reentry to landing, instead of staying on the parking orbit and jumping to the
  surface. The parking orbit stays drawn until the descent line appears, and the atmospheric-entry
  marker no longer flickers or lags at time warp.
- A ghost icon sweeping its descent or atmospheric line at high time warp is now easier to right-click to pin/unpin its label: the right-click target is wider so a fast-moving icon stays catchable (the left-click and hover behaviour are unchanged).
- A stand-in kerbal can no longer end up aboard two vessels at once: launching a new mission (or spawning a recorded vessel) while the stand-in was already flying used to duplicate them onto the new vessel. The seat is now left empty when the stand-in is busy, so another crew member can be picked.
- Docking and undocking no longer record the same trajectory sample up to three times at the event instant, which silently disabled trajectory smoothing for the docked stretch of the recording.
- The re-aim end-to-end in-game test no longer fails intermittently: it now runs a pinned Kerbin-to-Duna geometry instead of seeding from the live clock, and a new manual diagnostic sweep maps which launch windows resolve a re-aimed transfer.
- A looped interplanetary transfer no longer falls back to a faithful replay near a half-orbit (Hohmann) transfer angle, where the re-aim solver could pick the wrong direction and reject an otherwise good window, so more launch windows now re-aim. Steeply-inclined targets (like Moho) are also no longer ruled out up front, and results worse than faithful still fall back cleanly.
- The re-aim test suite now also pins the exact launch-window geometry reconstructed from the one observed in-game failure (a 2026-06-11 run on a pre-fix build); after the near-half-orbit direction fix the recorded departure (the window that previously fell back) now re-aims successfully, and later windows re-aim or fall back cleanly to a faithful replay.
- The orbit-arc-sampler in-game test no longer fails spuriously depending on where the active vessel sits (for example on the launchpad): it measured sampled orbit points from the scene's moving world origin instead of the planet centre.
- Warping to a recording's end (Real Spawn Control) now reliably spawns the real vessel: a time jump could previously mark a recording whose window was still ahead as already-flown history and silently skip its end-of-recording spawn.
- Supply routes: branches added to a route's source tree after creation (a re-fly fork or a switch-fly continuation) no longer silently join the route's rendered loop and delivery span; the backing selection freezes to the creation-time member set.
- Supply routes: a recovered branch added to a route's source tree after creation no longer inflates the route's recurring recovery credit or its displayed run cost; the credit is scoped to the recordings that existed when the route was created.
- Flying a vessel from the Tracking Station no longer drops you into the wrong craft when ghost trajectories are on the map: the ghost vessels were shifting the focused-vessel index, so clicking Fly on one vessel could load a different one.
- The Merge or Discard prompt shown when you switch away from a vessel you just briefly flew now reports that short new flight's length instead of the whole multi-year span of the resumed recording.
- A mission no longer disappears (its Missions entry, recording tree, and saved recordings all gone, while the flown vessels stay in the game) if you quickload while recording it and then save or exit before the flight finishes resuming. The in-progress recording now survives the save, and orphan cleanup moves stray recording files to a quarantine folder instead of deleting them, so this kind of loss stays recoverable.
- Looped missions that dock with a station orbiting another body (such as a Mun depot) no longer relaunch only once every year or two: the per-loop loiter re-timer now engages on the parking orbit around the destination body, collapsing the cadence back to roughly weeks, and the Missions window's loop period now shows the cadence as a range instead of a single mean.
- Looped two-burn-departure missions (such as a Duna run that coasts in a solar parking orbit before
  the transfer burn) now keep the parking-orbit loiter drawn next to the launch planet on every
  loop, not just the first; it used to jump a growing angle (about 142 degrees per loop) away
  because it was re-phased on the transfer-window clock instead of the relaunch clock.
- Looped re-aim launches no longer draw a spurious extra connector beside the trajectory now that the ascent meets the escape: when the aligned launch line already reaches the escape orbit, the short connector that used to bridge the old gap is no longer drawn.
- On a tightly-packed looped re-aim launch (where the next launch lifts off as a second ghost while the previous one is still arriving), that second ghost now draws its forward trajectory too: the takeoff/ascent line and the escape trajectory ahead of its icon appear at launch, instead of only the icon and the orbit it has already reached showing up. The forward path was being dropped because the launch recording was skipped whenever the earlier ghost had moved on to the destination.
- A launch recorded as two back-to-back ascent legs (pad climb then continuation to orbit) no longer draws a stray curved connector from the first leg straight to the escape orbit, shortcutting over the continuation leg; only the ascent leg that actually meets the escape orbit connects to it.
- A looped re-aimed interplanetary transfer (such as a Duna run) now draws its trajectory line all the way to the destination instead of stopping partway across deep space. When the recorded flight contained a mid-course correction, the map's same-orbit arc-window widening could shrink the re-aimed transfer to that recorded split point, cutting the line short of the target.
- Returning to the main menu now reliably resets Parsek's in-memory session state, so loading a different save without restarting KSP no longer risks carrying stale recording and playback state between saves. The reset hook had silently never registered.
- Fixed a bug where a clean cargo-delivery Supply Run could be wrongly rejected as a mixed pickup/delivery run when the transport and the destination shared a fuel type that stock crossfeed equalised during docking. Route eligibility now reads the transport's fuel level from just before docking, so the equalisation no longer looks like the transport picking cargo back up.
- Fixed a critical data-loss bug where reverting a flight (stock Revert to Launch or Prelaunch) could silently delete your real, separately launched landed or orbiting craft from unrelated missions. A revert now only undoes the flight you actually reverted, and it identifies vessels by their unique launch rather than the craft name, so other craft that merely share a vessel design or its baked id are never removed.
- Fixed a critical bug where cold-loading (Resume Saved Game) an established career wiped the stock
  economy: funds collapsed to the starting seed and science dropped to zero, even with no Parsek
  feature in use. The ledger replay cut the whole career off at time zero because the clock was not
  ready yet; it now replays the full committed history and applies the time cutoff only once the
  clock is valid.
- Fixed a critical career-corruption bug where science and world-first funds earned after
  time-warping to another body (e.g. recovering Mun science on a recorded Mun mission) were silently
  wiped on return to the Space Center. Captures tagged to the live recording are now committed even
  when they land past the recording's last trajectory point, so the scene-change recalc keeps those
  earnings.
- Parsek no longer auto-spawns ghost vessels, map icons, or duplicate copies of your recorded missions during a normal playthrough. Recorded flights now stay dormant until you rewind, loop, or preview them, instead of replaying and re-spawning on their own once game time passes their recorded end.
- A terminal-orbit recording whose auto-recreated vessel dies on spawn is now permanently left alone across save and reload. Previously the "will not be retried" decision was forgotten on every scene change, so the same doomed vessel was re-spawned and re-recovered each session (log spam and needless churn).
- Fixed a bug where Parsek could wrongly block a tech-node purchase as "insufficient science" while you actually had plenty, and the science was still spent (twice in the reported case) with no node unlocked. The affordability check now respects your real science total in step with the keep-what-you-earned safety net, and a blocked tech or facility purchase no longer deducts anything before the block.
- Fixed a critical bug where a normal scene change (for example leaving the Space Center for the Editor) could silently refund money you had just spent, such as a facility upgrade, restoring your funds to before the purchase. The keep-what-you-earned safety net now also protects against an unexpected increase: when no rewind or re-fly is active your current funds, science, and reputation are the source of truth, so a bookkeeping gap can no longer hand money back.
- Fixed a bug where a single contract could be recorded as completing several times in a row (a stock re-fire), multiplying its recorded reward in Parsek's ledger. Duplicate completions of the same contract within the same instant are now ignored, so each contract is recorded once.
- Looped Mun and Minmus missions no longer show a false off-target warning on the launch-window countdown when the loop is actually relaunching on schedule.

### Safety

- Added a "keep what you earned" safety net so a bookkeeping error can never again silently wipe your funds, science, or reputation. If an internal recalculation would drop one of these below your current total without an active rewind or re-fly, Parsek keeps your value, shows a brief "Kept your earned ..." notice once, and logs the details. Legitimate reductions from time travel still apply normally, and spending reservations are unaffected.
- Added a rewind self-check that logs a loud warning if a Rewind-to-Separation would rebuild your career economy below your real funds, science, or reputation, so a silent corruption is now a caught, logged event. It is warn-only by default and never changes a successful rewind.

### Log Hygiene

- A long career session no longer floods the log with per-frame re-fly settle and per-recording overlap-gate diagnostics. These two traces alone were about two-thirds of a 2026-06-07 career playtest log (roughly 233,000 lines, none of it from an actual re-fly): the floating-origin shift line is now a throttled heartbeat, and the overlap-gate verdict logs only when it actually changes. The per-frame supply-route summary was given the same change-only treatment.
- The recorder's "sparse sampling" WARN no longer fires during normal coasting or on parked vessels. Its large-gap threshold now scales with the configured sample-density backstop (about 3 seconds at the default Medium) instead of a fixed half-second, so only a genuinely stalled sampler warns; a long career session was logging well over a hundred of these on routine coasts.
- When Parsek rewrites career state, the default log now names which per-subject science totals, tech-node availability flips, and contracts were changed (a bounded sample on the summary line, full list at Verbose), so a corrupted subject, node, or contract is identifiable from a normal log instead of only a count.
- Added a Ledger apply tracing diagnostic (off by default, in Diagnostics settings) that logs each ledger reconstruction and flags any computed-vs-live mismatch in your career funds, science, reputation, facility levels, tech nodes, or contracts. It is for investigating rare corruption only; leave it off for normal play.

### Internals & Tests

- Map/tracking-station render tracing (the off-by-default mapRenderTracing diagnostic) now logs
  every on-screen render event as one greppable line: polyline legs appearing or disappearing, proto
  orbit line and icon visibility changes, icon suppression and ghost mesh spawn/despawn, each with
  ghost id, recording id and surface. Observability only; no render behavior change.
- Render tracing follow-up: the per-frame in-window detail snapshot is now sampled at ~2/s per ghost instead of every frame, so a ghost stuck in a sustained anomaly no longer floods the trace (a real looped-mission capture had ~1900 snapshot lines, 80% of the volume). Transitions are unaffected (the on-change lines still record every change exactly).
- Re-aim Approach-A sub-PR 1 (dark, no behavior change): the mission loop builder can flip a span>synodic heliocentric-parking re-aim unit's overlap cadence to the synodic period, routing it onto the self-overlap path, behind the default-off `GhostPlayback.ReaimSelfOverlapEnabled` compile-time flag. Disabled by default, so builder output is byte-identical; the flag stays off until the per-frame body-following overlap refresh and launch-hold rotation port land.
- Re-aim playback resolver now caches per launch window per mission member instead of one window per member, so two consecutive windows can be held at once for a follow-up that overlaps a looping interplanetary mission with itself. Dark refactor with no caller and no gameplay change; behavior of the existing single-window path is unchanged.
- Added an in-game ledger ground-truth verification harness: it quicksaves the live career, parses that save independently of Parsek's bookkeeping, runs the career-state reconstruction, and reports any disagreement between the two. This is the closed self-check that catches a reconstruction drifting from your actual funds, science, reputation, or recovered vessels. Run it from the in-game test runner (Ctrl+Shift+T) under the `LedgerGroundTruth` category.
- Added headless test coverage for the career-state apply boundary (the step that writes your funds, science, reputation, tech tree, and facility levels when Parsek rebuilds career state), so its value and clamp decisions are now verified directly in unit tests rather than only in the live game. No gameplay change.
- The two scene-exit merge-dialog in-game tests (Space Center exit with Merge to Timeline / Discard) now run automatically under the test runner's `Run All + Isolated`, which captures a flight baseline beforehand and quickloads it after each test. Previously they were manual-only rows you had to run one at a time. No gameplay change.
- The in-game test runner now force-closes any stock Space Center facility (R&D, Astronaut Complex, Mission Control, Administration) left open by a test, after every test, on Cancel, and before each batch. Previously, cancelling a run while a facility-overlay test was mid-flight could leave you stuck inside the building with the game paused; the runner now always returns you to a usable Space Center. No gameplay change.
- The test runner's automatic baseline isolation (quicksave before the batch, quickload after each isolated test) now also works from the Tracking Station, so the last manual-only Tracking Station "Fly" canary can run under `Run All + Isolated` and return you to the Tracking Station afterward. Previously baseline isolation was FLIGHT-only. No gameplay change.
- Hardened the in-game test suite so running tests can no longer alter your campaign saves: the isolated batch now backs up and restores your `persistent.sfs` (some scene-exit tests write it directly or trigger an auto-save), two tests that overwrote your stock `quicksave` slot now use throwaway slots, the ledger ground-truth harness deletes its temporary save, and temporary save deletion now also sweeps the `.loadmeta` sidecar. No gameplay change.
- Running the in-game test suite from the main menu no longer leaves a stray save folder behind. Two save-I/O tests wrote into the last-played save's folder (creating a phantom `<save>/Parsek/Recordings/` that lingered in the load list); they now skip when no game is loaded. No gameplay change.
- The in-game test runner no longer hangs inside a paused Space Center facility (Mission Control / Astronaut Complex). Three facility-row waits used a clock that freezes while the building is paused, so a save with no offered contracts would spin forever and leave you stuck in the building (the runner's own facility close never got to run); they now use a wall-clock timeout. No gameplay change.
- In-game launch tests now handle a vessel held by launch clamps, a zeroed throttle, or low thrust:
  the launch waits release the clamps, hold full throttle and give a slow craft up to 30 seconds to
  clear the pad, and a craft that still cannot leave skips with a clear reason. A logistics test no
  longer leaves a stray .loadmeta sidecar in your save. No gameplay change.
- The in-game recording-metrics contract test no longer fails on a single-point recording of a vessel that never left the surface, such as a stationary EVA kerbal who boarded straight back. No gameplay change.
- The in-game ledger ground-truth check no longer false-fails on a long-lived career whose recordings legitimately reconstruct above the live save. When the keep-what-you-earned guard would clamp an upward funds/science/reputation reconstruction (so your live save is never over-credited), that pool is now reported rather than hard-failed; a reconstruction that runs BELOW your save (the actual corruption case the check exists for) still hard-fails. No gameplay change.
- Test runs now leave your campaign byte-identical automatically in any scene, including on cancel and restore failure. If the game is force-killed mid-run, the next launch detects the interrupted run, restores your save and Parsek bookkeeping (including the career ledger) from the pre-run snapshot, and reloads it. No gameplay change.
- In-game test harness: the manual Tracking Station Fly canary had never run, because it probed for
  a one-argument SpaceTracking.SetVessel that does not exist on KSP 1.12.5, so its guard always
  skipped it. It now resolves SetVessel through the same signature-tolerant helper production uses,
  and the skip message names the failed probe. No gameplay change.

## 0.10.0

### Defaults

- Supply route endpoint surface-proximity fallback radius tightened from 2000 m to 500 m, on
  playtest feedback. The fallback fires when a delivery cannot resolve its destination vessel by id
  (e.g. across a save/reload); a depot deliberately driven away from its dock spot now loses the
  route, while small drift from terrain settling or floating-origin shifts is still tolerated.

### Logistics

- Added the route-proof recording metadata contracts for Supply Routes, including route-facing dock target PID/kind, origin proof, connection windows, exact inventory payload snapshots, and serialization/copy tests.
- Dock merge metadata now refuses to synthesize endpoint proof from the post-dock merged vessel PID, and branch-point target PIDs stay `0` unless explicit endpoint proof exists so logistics prep does not change ghost-chain claiming.
- Always-tree dock/undock now captures route connection windows on the merged recording, including transport/endpoint part PID sets plus scoped resource and exact inventory payload snapshots.
- Added the first read-only route analysis pass over completed active-path connection windows, including explicit rejection for legacy/base-manifest-only recordings, v0 multi-stop runs, mixed pickup/delivery windows, and missing endpoint proof.
- Inventory route payload identity now ignores stock slot location, stack quantity, and nested ProtoPart lifecycle noise while preserving resource/module payload state, so moved, split, or dock-transferred stacks can still match by payload.
- Active-as-target dock route proof now restores endpoint coordinates from the dock event or absorbed background snapshot instead of looking up an already-merged-away vessel.
- Added in-game logistics route-proof tests for dock endpoint PID/coordinate capture and live stock inventory payload identity moves.
- Aligned the logistics transfer contract with stock behavior. Loaded tank edits should use stock `Part.TransferResource()` after explicit flow checks, while exact inventory delivery must preserve canonical `STOREDPART` payloads and avoid part-name-only removal helpers.
- Reserved route action types 23-27 and registered a Route ledger module (skeleton only; no user-visible behavior, the scheduler that emits these actions has not been built yet).
- Committed supply routes now persist across save/load via the new RouteStore. Empty stores write no ROUTES node, so saves without routes load unchanged.
- Supply routes now revalidate their source recordings against the effective recording set on every load. Routes whose source is deleted or filtered out by a Re-Fly supersede transition to MissingSourceRecording, routes whose source has been rewritten (sidecar epoch bump or route-proof drift) transition to SourceChanged; once-missing routes auto-recover to Active when the source comes back with a matching fingerprint, while SourceChanged routes stay disabled until explicitly recreated.
- Supply route revalidation now fires from every ERS-invalidating supersede-state bump (Re-Fly supersede commits, tree-discard purges, revert interceptors, rewind retirements, unfinished-flight seal/stash, merge journal phases, etc.), not only from the explicit re-fly commit path. Routes pointing at a recording that just left the effective recording set flip to MissingSourceRecording immediately instead of staying stale-Active until the next save/load.
- Eligible Supply Runs now surface as derived "Candidates" in the Logistics window instead of a commit-time popup. A candidate is a fully-sealed recording tree with one complete dock-deliver-undock window that is not already promoted; candidates are recomputed from committed trees and never stored until you click Create Route. The old "Create Supply Route?" dialog (and its cross-scene retry) is gone, so route creation no longer interrupts gameplay.
- A dispatch scheduler now evaluates committed supply routes about once per game second and emits `RouteDispatched` + `RouteCargoDebited` intent rows through the ledger.
- Supply routes now apply deliveries at the transit boundary: destination resource tanks are filled (respecting flow-state and NO_FLOW), inventory containers receive the recorded cargo, Career-mode KSC-origin routes debit funds, and the ledger records a `RouteCargoDelivered` row per cycle.
- A tree is now either a supply route or a manually looped mission, not both. Creating a route turns off and greys out the manual Loop toggle (Missions tab and Recordings tab per-recording, group, chain, and select-all controls) for every recording on that route's tree; the loop re-enables when the route is removed.
- Supply routes now render as a looping mission segment from launch to undock. Creating a route plays the recorded run as a repeating ghost over just the outbound launch-to-undock stretch (the post-undock return tail is trimmed), with the destination delivery firing once each time the loop reaches the recorded dock point.
- Supply route dispatch interval is now clamped to at least the run duration. An interval shorter than the launch-to-undock span is raised to the span so each loop is exactly one dispatch cycle (one delivery per crossing).
- Supply routes now have an adjustable dispatch cadence, defaulting to the fastest the run allows. The route detail panel has a stepper to launch every Nth run (1x is the floor); raise it to dispatch less often.
- Supply route creation no longer falsely rejects a clean delivery run as "mixed pickup and delivery" when the transport recharges its batteries from the docked depot or its intake-air reading drifts across the dock/undock snapshots. ElectricCharge and IntakeAir are now ignored as environmental noise (matching resource snapshots), and the rejection log names the resource that actually tripped it.

### UI

- New "Logistics" button (next to Timeline and Recordings) opens a Supply Routes window with Active
  Routes, Paused Routes and Candidates sections, in Flight and the Space Center. Rows expand to show
  manifest, transit, interval, next-dispatch countdown and source recordings; Pause, Send Once,
  Activate and Create Route act on them, and colored status text names any blocking reason.
- After Send Once, the route's action shows a greyed-out "Sending one cycle..." button until the cycle reaches its dispatch window and delivers, so the click reads as registered and the route reads as armed-and-waiting rather than idle. (Send Once does not fire instantly: dispatch waits for the looping run to reach its dock point, which can be up to a full run away.) A route paused mid-cycle instead reads "Pausing after this cycle..." so the two armed states are no longer labeled identically.
- The main-window Logistics button tints red when any route is broken (destination lost, source recording missing, or source changed), so a problem is visible without opening the window.
- The Logistics window's Status column now shows a plain-English reason in the cell (the raw status name moved to the hover tooltip), and the Cycles column adds a "/ N skipped" suffix when cycles flew but delivered nothing.
- Deleting a supply route now asks for confirmation first instead of removing it on the single click.
- Creating a route from a Candidate now uses the same default dispatch interval the Create Route dialog would, so window-created and dialog-created routes match.
- Clicking Create Route on a Candidate now opens a summary confirm (origin, endpoint, resources, inventory, transit) with three choices: "Create Paused", "Create and Activate", and "Cancel". "Create and Activate" builds the route and turns on auto-dispatch in one click so it starts delivering right away.
- The Logistics window now echoes the hovered control's tooltip in a box at the bottom, and its section headers match the house style used by Settings and Recordings.
- The Logistics window now has a "Next" column and a detail line showing a live countdown to the next delivery, driven by the actual ghost loop clock so it lines up with when a cycle really fires. Blocked routes show a "Rechecks in" countdown to their next eligibility check instead.
- The route detail panel now shows the last cycle's realized delivery (for example "delivered 40.0 of 150.0 LiquidFuel (110.0 did not fit)", in yellow on a shortfall) plus a running "Total delivered" line, both read from the delivery ledger so there is no save-format change.
- A new "Delivery" column gives an at-a-glance verdict per route: green "Delivering", yellow "Flying, not delivering" for a route whose ghost is flying but blocked from transferring, grey "Paused", or "New (not yet run)".
- The Logistics window's Destination column now names the target vessel when it can be resolved, falling back to body, situation, and coordinates (kept in the hover tooltip) when the target is unloaded.
- Source recordings in the detail panel now show recording and tree (mission) names (for example "Mun Fuel Run (rec 3 of tree 'Munar Logistics')") instead of raw 8-character id fragments, with the short id kept in the hover tooltip.
- The Logistics window's Interval column now has the cadence control inline: a "-/+" stepper plus an editable field that shows the interval as a readable duration (e.g. "14.0m", "1.6d"). Type a target interval with a unit ("30m", "2h", "1d") or a plain number of seconds and it snaps up to the next whole run-multiple (1x is the floor, the fastest the run allows), so you no longer have to open the detail panel to change how often a route dispatches.
- The route detail panel now lets you rename a route in place: click Rename, type a new name, and commit with Enter or by clicking away. A blank name is ignored.
- The Candidates section now has a collapsible "Recently committed trees not yet eligible" list that explains why a committed run is not a Supply Run yet: not fully sealed (with how many recordings are still re-flyable), or sealed but missing the dock-deliver-undock proof.
- The "mixed pickup and delivery" rejection now explains the common cause (the transport ended the run with more of a resource than it started, e.g. fuel transferred back out to undock from a full depot) and the fix: re-record without taking resources from the destination, or transfer that resource back out before undocking, or disable flow on the affected transport tanks before docking.
- A route blocked because the destination is full now shows how much free capacity the destination actually has (for example "Munar Station tanks full: 0.0 of 150.0 LiquidFuel free"), so a full depot is distinguishable from a misrouted delivery.
- A route whose surface destination vessel was lost now has a "Re-scan for endpoint" button that searches the body for a nearby vessel and retries delivery right away if one is found; an orbital lost endpoint instead shows a note that it can only be recovered by recreating the route.
- The route detail panel now states that the route owns its source tree and that manual looping is disabled while it exists, and a toast confirms when creating a route turns off an existing manual loop.
- In the Paused Routes section, a route that has never run reads "New (not yet run)" in cyan with a "use Send Once to test" hint, so it stands apart from a route you deliberately paused (which reads grey "Paused").
- The Active and Paused Routes tables now have clickable column headers (Name, Origin, Destination, Interval, Cyc, Next, Status, Delivery): click to sort, click again to reverse. The window also dropped its standalone Transit column to read narrower (transit time moved to the Interval cell tooltip and the detail panel).
- The Candidates section now has its own header (Name, Origin, Destination, Would deliver, Transit) instead of borrowing the route table's columns, so a candidate no longer shows blank "-" cells for Interval, Cycles, Next, and Delivery or a placeholder "eligible" Status. The per-cycle delivery manifest is now visible directly in the table.
- The Logistics window's section subtitles (Active Routes, Paused Routes, Candidates) now sit on the same dark background bar as the table column headers below them.
- The Logistics window is 50 px wider so the route Name column has more room.
- The Logistics window now opens at 500 px tall and cannot be shrunk below that (previously it opened at 340 px and could shrink to 220 px), so more route rows stay visible.
- The Logistics window now keeps its size and position across scene changes (for example KSC to flight) instead of resetting to the default each time.
- The route detail panel, the Create Route summary, and the Candidate row now show the per-run funds cost (net launch cost minus recovered credits) in Career for KSC-origin routes. Recovering the transport at the end of the recorded flight lowers the shown cost; an unrecovered transport shows the full launch cost.
- Career KSC-origin supply routes now actually pay back the recovered transport cost. The gross launch cost is still charged at dispatch (you front the full build cost), and the recovered amount is credited back one cycle later, so the net funds effect of a steady-state cycle matches the displayed net. The credit reverses correctly on rewind and re-fly.
- The in-game test runner window is now resizable: drag the bottom-right corner handle like the other Parsek windows. It also opens 100 px taller and will not shrink below that opening height.
- Manual-only tests (the [single] scenarios you run by hand from the row play button) now show in yellow in the test runner, so they are easy to spot.
- Removed the test runner's Export Results button. Results already auto-export to parsek-test-results.txt after every run, so the button was redundant.

### Bug Fixes

- Fixed a duplicate vessel appearing at the runway after a logistics delivery (a transport docking into a previously landed, spawned vessel). The absorbed vessel's recording was treated as if it had vanished and got re-spawned at the Space Center; its terminal spawn is now suppressed once a dock absorbs it, so no copy appears.
- Supply route dock-side endpoint baseline now reflects the partner's pre-dock state instead of the
  merged vessel: it previously included the transport's tank (e.g. LF=400/800 instead of the
  endpoint's LF=200/400). The couple path now snapshots the partner before KSP reparents the parts
  and feeds that snapshot to the route window.
- Supply route part-set drift on undock now logs an informational warning when a vessel half's parts
  at undock differ from the pre-dock set (e.g. EVA construction during the docked window), to spot
  replay or resource-accounting divergence. Route eligibility is unchanged; stock fuel and inventory
  transfers do not trip it.
- Supply route eligibility now finds the dock-merged child recording's route window even when the
  player switched vessels before committing. The switch cleared the tree's active recording, so the
  analyzer found only the root and commit was rejected with MissingRouteProof; it now falls back to
  every recording in the tree.
- The supply route creation dialog now survives a same-frame scene change when the merge dialog's
  Tree-Merge button both commits and changes scene; it was dismissed about 100 ms after spawning,
  before the player could use it (playtest 5). The pending tree is kept across the scene change and
  the dialog re-appears in the destination scene, cleared on a terminal outcome.
- Supply route creation now accepts a docked-into vessel with no prior Parsek recording (e.g. a tank
  loaded from save that was never flown), as long as its pre-couple snapshot was captured. The
  partner gate previously required a recording in the active tree or committed list, so such real
  vessels failed it.
- Supply route delivery replay (crash/reload while a delivery boundary was still pending) now advances the route's cycle counter so the next dispatch uses a fresh cycle id. Previously the replay branch in the delivery applier short-circuited without bumping `CompletedCycles`, letting the next dispatch reuse the just-replayed cycle id and loop forever emitting redundant `RouteDispatched` + `RouteCargoDebited` rows.
- Supply route delivery now captures the destination vessel's loaded/unloaded state once per
  delivery and shares it between the capacity probe and the writers. A packed-state flip mid-tick
  (warp boundaries, focus changes, scene events) could put the planner and writer on different
  branches, under-filling the destination or writing into a snapshot about to be re-initialized.
- Supply route creation now works when the dock partner's recording was committed in a prior tree
  (e.g. an orbiter flown last session, then docked into from a fresh transport). The partner
  resolver only scanned the active tree, so no route window was captured; it now derives the partner
  from the couple event and validates it against committed recordings.
- Supply routes to an orbital destination now deliver at the correct cadence. Previously the delivery clock ignored the launch-pad rotation window the ghost relaunches on, so an orbital tanker route over-delivered fuel far more often than it visibly flew; delivery now phase-locks to the same window as the rendered run.
- Supply route fuel now arrives when the ghost reaches the dock, not the instant it launches.
- The Timeline window loop toggle now respects supply routes: it is greyed and blocked on a recording whose tree is an active route, matching the other loop toggles.
- A paused supply route whose source recording briefly drops out and comes back now stays paused, instead of silently re-activating dispatch.
- Changing a supply route's dispatch cadence no longer stalls or mis-times the next run.
- A supply route ghost no longer flashes at its end-of-run position for one frame when you enter the Tracking Station.
- The supply route candidate list now shows the run's true transit time (the full launch-to-undock span), and route creation is now rejected for a malformed run instead of producing a route that never delivers.
- Creating a supply route from a flight that kept recording past its launch (for example a rover that launched, then later docked) no longer fails with "origin unresolvable". The launch site and body are now stored on the flight's first (root) recording, so the route can identify its KSC origin.
- The "Create Supply Route?" window now shows the correct origin for a KSC-launched route (e.g.
  "Origin: Kerbin (Launch Pad)") and names it "Route: KSC -> ..." instead of a garbled "????" origin
  and a wrong "Route: Kerbin -> ..." name. It read the origin from the mid-flight dock recording
  instead of the launch recording.
- Repeated landed deliveries of the same craft to the same ground base no longer stack on top of each other and explode when you load into the scene. Each newly materialized landed vessel is now nudged a few metres clear of existing same-spot vessels at the Space Center / Tracking Station (where nothing is loaded and the old collision check could not see the on-rails vessels already parked there).
- A supply route's looping ghost now stops at the dock (the moment of delivery) instead of flying on through the docked period: the docked-together combined vessel no longer appears at the end of each loop. The route now loops the launch-to-dock run, so the cadence shortens to that run's duration.
- Fixed a supply-route diagnostic-log flood: while a route existed its backing-mission pipeline was
  rebuilt and logged on every delivery tick and Logistics-window frame, so one delivery playtest
  wrote about 60,000 KSP.log lines, roughly 85% of them route noise. The per-tick builds are now
  silent and the remaining lines rate-limited; delivery timing is unchanged.
- Fixed a second diagnostic-log flood from the same backing-mission pipeline, driven by the open
  Missions window rebuilding and logging the mission structure and loop schedule every frame (about
  5,200 lines in one playtest). The window's per-frame rebuilds are now silent; the data shown is
  unchanged.
- Fixed a flight you Rewind-to-Launch and then do not re-fly never bringing its recorded vessel back: when its replay reached the end the vessel stayed a ghost instead of becoming real. A rewound standalone flight now re-materializes its recorded vessel at the end in every scene (flight, Tracking Station, and Space Center) unless you are re-flying that craft, and the rewind dialog now explains this.
- Fixed a looped interplanetary landing mission's orbit-to-descent join drifting further around the destination planet on each successive replay (its parking orbit and descent path lined up only on the first loop, then separated more every loop). The landing-body alignment now re-aligns the destination's rotation on every loop, not just the first.
- Fixed a looped landing mission's map icon not sitting on its own drawn descent path. Because that final descent leg has no orbit of its own, its icon fell back to a separate position off the line. The icon now rides its descent line directly (in the Tracking Station as well as the flight map).
- Fixed a looped re-aimed interplanetary landing drawing a second, stray trajectory line beside the parking orbit while it loiters at the destination (and beside the descent on the flight map) — the transfer stage's recorded deorbit/approach path, repainted as a static extra arc for the whole loiter. That extra line no longer draws; only the parking orbit shows during the loiter.
- Fixed a looped re-aimed interplanetary landing's destination parking orbit not staying drawn through its loiter — partway through, the orbit line collapsed to a partial arc and then vanished entirely (along with its icon and label), in both the Tracking Station and the flight map, until the descent began. The full parking orbit now stays drawn for the whole loiter and hands off cleanly to the descent.
- Fixed a stray ghost that broke off and descended toward the destination during a looped re-aimed
  landing's loiter, long before the real descent: the parked ghost's marker followed the recorded
  deorbit path on the loop clock. The ghost now keeps circling the parking orbit until the descent
  actually begins.
- Fixed map ghost trajectory surface lines (launch and descent paths) either showing a doubled, warp-dependent duplicate copy or not appearing at all under time warp until you dropped to 1x speed. They now draw once, stay glued to the surface, and stay visible at every warp rate.
- Fixed a brief wrong-position flash of a looped interplanetary mission's map icon at a staging/separation seam. A parking-orbit coast the recorder stored as several fragments is now drawn as one continuous orbit during looped playback, so the icon no longer jumps for a few frames before settling onto the escape trajectory.
- Fixed a brief stale ghost orbit-line and icon flash when a looping recording first appears on the flight map (the loop time-shift was applied one frame late on initial map creation).
- Fixed a brief flash of the previous orbit circle on the map at the moment a looped mission's next orbit was about to appear (the old orbit line was redrawn for a fraction of a second before the new one loaded).
- Fixed a looped mission's map icon vanishing off into deep space on its escape trajectory out of a planet's sphere of influence (the icon was placed at the live time instead of the replayed time, so the open escape path flung it far past where the mission actually was).
- Fixed a looped mission's escape or flyby trajectory line drawing the entire open hyperbola across the map instead of stopping at the planet's edge. The escape line is now clipped to the part actually flown, matching the icon.
- Fixed a looped interplanetary mission's map trajectory line, icon, and label appearing rotated far around the planet and disconnected from the orbit lines during the escape and transfer burns. The non-orbital burn segment was drawn surface-locked while the orbit lines are time-shifted for the loop; it now anchors to its neighboring orbit lines, so the burn connects the loiter to the escape and the icon and label ride it.
- Fixed a looped re-aimed mission's map orbit icon sitting rotated far around the planet from its own orbit line (the icon was drawn at the live time while the line was time-shifted for the loop). A rebuilt map and Tracking-Station ghost render path, now on by default, drives each ghost's orbit line and icon from one source so the icon rides its line; you can turn it off in Settings (Map/TS director render drive) to use the old path.
- Fixed map ghost trajectory lines (ascent, burn, transfer, descent) and their labels jittering or drifting when you pan the camera. The lines now draw against the committed camera view each frame and the labels hold their position on the line, so both stay glued in place during a pan.
- Removed two spurious "Script error: OnLevelWasLoaded" messages printed to the log at startup. Two internal scene-load handlers collided with a deprecated Unity method name; renaming them clears the errors with no behavior change.
- Fixed a continuous error spam in the log when hovering controls in the Logistics window. The bottom tooltip echo box drew a different number of UI controls when a tooltip was showing than when it was empty, which threw an IMGUI layout error every frame and aborted the rest of the window's draw; it now draws a fixed layout either way.
- Fixed a rare, silently-caught map-view error in the rebuilt ghost render path that could drop a looping ghost's map icon back onto the old (off-orbit) drive for a single frame. When a ghost had no current body frame (between loops, or an orbit segment with no recorded body) the new render path hit an unguarded celestial-body lookup and threw; the lookup is now guarded the same way the older map path already was, so the frame's icon stays on the new drive.

### UI

- The Recordings tab no longer shows a Loop checkbox or period field on debris rows, on the auto-generated "<mission> / Debris" subgroup, or on any row/group that only contains debris. Parent-anchored debris already replays in sync with its parent's loop (the booster falls back to Kerbin when the parent ship relaunches), so a separate per-debris loop toggle did nothing meaningful.
- New "Missions" view, a second tab in the Recordings window, groups recordings into whole missions:
  one configurable mission per recording tree, with each row a continuous vessel. Include or exclude
  branches with checkboxes, clone a mission into differently-configured variants, and delete extra
  variants (each tree keeps at least one).
- A mission can be looped as a single unit: turn on Loop and set a period on the mission row, and
  the selected mission replays together on one shared clock in flight, the Space Center and the
  Tracking Station. Turning Loop on restarts it from the beginning; several missions can loop at
  once (one per tree), and Watch hands the camera to the next stage at each boundary.
- A looped mission whose period is shorter than its length now overlaps itself in flight and at the Space Center: it relaunches every period (in game-time, so it goes faster under time warp) so several staggered replays of the whole mission play at once, just like a single recording with a period shorter than its duration. The flight map and the Tracking Station now show one orbit icon or trajectory marker per live replay instead of a single icon, matching what you see in flight.
- A looped mission now relaunches at the correct time so its replay lines up with the live sky: a
  launch-and-orbit mission relaunches when the site rotates back under the recorded orbit, and a Mun
  or Minmus mission waits for a window where the pad lines up and the moon is in reach. Use a longer
  period to launch less often and "Warp to..." to jump to the next window; atmosphere-only or
  surface missions loop continuously.
- A looped interplanetary mission (its transfer crosses the Sun, like a Kerbin-to-Duna supply run) now re-aims each relaunch: it re-plans the heliocentric transfer to the target planet's current position and launches at that target's transfer window, so the replayed transfer reaches the target instead of pointing where the target used to be.
- New "Landing-body alignment" setting (Settings > Looping) for a looped mission that lands on
  another body (e.g. the Mun), trading relaunch-window frequency against a small landing-handoff
  seam: "Loose" (default, roughly monthly windows, tiny seam), "Off" (most frequent, largest seam)
  or "Precise" (about yearly, pixel-perfect). The launch pad is always aligned exactly.
- The Missions tab now shows when each looped mission next relaunches: a new "TTL" column counts
  down to the launch the mission actually makes, on its launch vessel row, and the period cell shows
  the real period with the reason (e.g. "~6h (Kerbin rot)"). Continuous loops read "continuous",
  interplanetary ones their re-aim window, and unalignable rendezvous "not aligned" (amber when the
  best window misses).
- A looped mission's map icon now shows for a ghost that is too far away to draw its model (for example the launch and ascent phase before it reaches orbit). Previously that icon was missing in map view because it was placed at the live time instead of the replayed time; only ghosts with a drawn orbit were appearing.
- The map view (Tracking Station and flight) now draws a solid orbit-style line tracing each ghost's current non-orbital phase (ascent, burns, transfer, descent), shown only while the ghost is flying that phase and handing off to the real orbit line during orbital phases. Always on (no setting).
- Each looped mission now has a "Warp to..." button (in the mission row, after Delete) that fast-forwards the game clock straight to 15 seconds before that mission's next launch window, so you can jump to a rare inter-body launch instead of waiting for it. It uses the same in-place fast-forward as the Forward button (no scene change), after a confirmation. The button is greyed out when the mission is not looping or has no upcoming aligned window.
- A looped mission now only ever replays AFTER its original flight has finished. Its loop relaunches are anchored at or after the end of the recorded flight, so a future-dated recording (for example after resetting a career to the start) never shows a ghost launch before the mission was actually flown.
- The Missions window now numbers each mission (a tree's clones share its number, and renaming never changes it), and the index, "Missions and vessels", and "Start time" column headers sort the list when clicked (click again to flip direction). Cloning a mission now drops the copy directly under its original instead of at the bottom.
- Each mission row has a Watch button (in flight) that follows the whole mission, and you can double-click a mission's name to rename it inline.
- A mission (Missions tab) and its folder (the group in the Recordings tab) are the same thing under one name now: renaming either one renames the other, and renaming the folder also renames its "/ Debris" and "/ Crew" subfolders to match. New missions start out named after their folder, and cloned mission variants keep their own names.
- The Missions window now has an Archive column on the right, matching the Recordings window: check a mission to archive it, then toggle the "Archive" header checkbox to hide all archived missions from the list (handy for long lists). Archiving only hides a mission from the list; it does not change its looping or ghosts. The archive state is saved with your game.
- Missions tab polish: the vessel rows' columns now line up under their headers (with a bit more room in the Start time and End time columns), the Archive column matches the Recordings tab (same width, and its header's dark cell extends around the checkbox), and each mission's Loop checkbox now sits after the word "Loop" with even spacing around it (no extra gap before the period field).
- Each mission's header row in the Missions tab is now one continuous dark bar spanning the full width, sized to match the Recordings tab's row spacing, with the name, Clone, Delete, Loop, period, Watch, Rewind/Forward, and Archive controls all sitting on it (Clone and Delete moved to the left of the Loop control).
- Each mission row now has a Rewind/Forward button (right of Watch) that, like the Recordings tab's R/FF, rewinds the game to the mission's launch, or fast-forwards to it when the launch is still in the future.
- The Missions tab now has a Re-Fly column (left of Archive): a vessel that is an unfinished flight shows the same Fly / Seal buttons as the Recordings tab, so you can re-fly or seal an interrupted flight straight from the mission view. The vessel rows are spaced like the Recordings table rows so the Fly / Seal buttons have room, with the checkbox and name text vertically centered in each row.
- The Missions tab layout now matches the Recordings tab: equal-height headers, aligned row spacing,
  evenly spaced same-width Clone / Delete / Watch / Rewind / Forward header-bar buttons starting
  where the name column ends, and a first column of the same width so the name columns line up
  across tabs. The Rewind/Forward button shows full words instead of "R" / "FF".
- The Recordings window (both tabs) can no longer be resized narrower than the Recordings table's collapsed width, so its columns never clip; expanding Info still widens it as before.
- A looped mission's period cell now shows the real effective launch interval (tinted) when a short period on a long mission is raised by the overlap cap, so the actual cadence is visible; the per-mission overlap cap now matches the single-recording cap.
- Each vessel in the Missions window now shows its composition over time: a row per configuration
  (e.g. "pod x1, probe x1, crew x3") that branches when a stage separates, down to parts and named
  crew. A continuing vessel reads as one row labeled with the crew who stayed aboard, an EVA kerbal
  hangs off that row, and rows expand to finer configurations and each crew member.
- Every configuration row in a mission now has its own include checkbox, so you can loop just part of a mission: uncheck the launch stack to show a stage only after it separates (for example a capsule from the decouple onward, skipping the ascent), or uncheck everything except a separated booster to loop only that piece. Checkboxes are independent (unchecking one segment never drops the rest), and the trimmed selection is saved with your mission.
- New "Warp to time" control in the Timeline window: type a Year / Day / Hour / Minute and the game clock jumps there. Future dates fast-forward; past dates rewind to the nearest launch at or before that date and then fast-forward to the exact time.
- Warping in flight first asks (via the usual Merge / Discard dialog) what to do with the in-progress recording before returning to the Space Center; it is never auto-saved.
- Warping to Year 1 / Day 1 (1/1/0/0) resets a new career to its true starting state (resources, facilities, clock), keeping your recordings as future ghosts. New careers get a one-time start snapshot for this; saves created before this version instead land at your earliest launch.
- Removed the Timeline window stats line ("n Recordings, m Actions, p Events"); it added little once a timeline has many entries.
- The Timeline window's current-time ("now") divider now draws a separator line across the rest of the row that grows with the window width, making the present-time boundary easy to spot.
- Recordings window groups and chains now draw tree-branch connectors on each row under an expanded caret, so it is clearer which entries belong to which group. This matches the style already used in the Kerbals window lists.
- The main window's "Recordings" button no longer shows a count in parentheses; the per-state counts live inside the window.
- Removed the Parsek panel and toolbar button from the Tracking Station. Ghosts still appear there with orbit lines and atmospheric markers.
- Removed the "Show ghosts in Tracking Station" setting. Parsek ghosts now always appear in the Tracking Station vessel list and map view.
- Ghost map markers without a map vessel (the yellow "Ghost:" label) now pin their label on
  right-click instead of left-click, matching the ProtoVessel ghost icons; left-click still opens
  the marker's menu. The marker icon is tinted the same muted grey KSP uses for vessel map icons, so
  a ghost looks the same in atmosphere and in orbit.

### Bug Fixes

- Relaunching a craft you have flown before no longer gets the new flight confused with old
  recordings of it: because the game reuses a craft's internal IDs on every launch, an old mission's
  ghost could vanish, the new flight be filed under the old mission, reserved crew be left aboard,
  or a rewind hide a prior flight. Flights are now told apart by a per-launch identity, existing
  recordings included.
- Launching a fresh flight with hand-picked crew no longer gets extra stand-in kerbals seated on the ship without your say. A reserved kerbal's stand-in could be auto-placed into a new launch whenever its command pod reused an older recording's internal part ID (which happens every time you relaunch the same craft), so a pod you crewed with one kerbal could lift off carrying three.
- When a mission has some segments trimmed out (per-segment include checkboxes), the loop period cell now shows the trimmed mission's true effective cadence, and the Watch button now targets only the segments still in the loop. Previously both ignored the segment trim and used the whole mission.
- In the flight map view and the Tracking Station, a looped mission's orbit lines and map icons now track the replay instead of showing a stale, wrong, or missing orbit. The flight map view ignored the mission loop clock entirely (sampling the orbit at the live time, far past the recording), and orbital icons in both views were drawn at the wrong point along the orbit.
- A looped mission's map icon now glides smoothly along its orbit in lockstep with the orbit line,
  in the flight map and the Tracking Station, instead of freezing on short arcs (most visible at
  warp) and jumping at each segment boundary; it is now driven at the replayed time every frame.
- The map icon no longer freezes on the old orbit across an orbit raise (e.g. low parking orbit to a
  higher circular one): it now glides along the recorded climb in the flight map and the Tracking
  Station. Still open: a looped interplanetary mission timed for the transfer window can still show
  the icon jump onto the higher orbit.
- In the Tracking Station, a looped mission to a moon now renders the right thing through the whole replay: the parking orbit while in orbit, a plain position marker during the transfer burn and coast, then the destination orbit. Previously the orbit either froze on the parking orbit or jumped straight to the final (destination) orbit the moment the replay left the parking orbit, which showed the wrong orbit and pulled the camera to the moon. Now matches the flight map view.
- A looped mission's orbit line and map icon no longer flicker on and off as the ghost moves between recorded orbit changes inside one body (a capture burn between two Mun orbits, for example). The line and icon now stay continuously visible through the whole body frame and only blink at the actual SOI crossing, where the ghost jumps from the end of its transfer arc onto its correct point in the destination-body trajectory.
- A looped mission's orbit line no longer blanks for the first ~2 seconds after entering the Tracking Station (or for the first ~0.5 seconds when its ghost first appears in flight). The orbit and the cached body-frame bounds are now shifted into the live frame at the moment of creation, instead of waiting for the next periodic refresh to apply the loop offset.
- The loop-period box in the Missions tab again accepts your typed value when you press Enter or click away. It now commits on Enter / click-away like the Recordings tab's period field, instead of relying on per-frame keyboard-focus detection (which the header layout broke).
- Watching a looped mission with some segments trimmed out no longer hands the camera to (or keeps it on) a vessel that is currently hidden by the trim; the stage handoff now uses each segment's trimmed window, matching what is actually shown.
- A mission's per-segment include selections are now cleared if the underlying flight's structure changes (for example after a re-fly or a dock/undock edit), so a stale selection can no longer silently re-include or mis-target a different segment.
- Watching a looped mission no longer shows the wrong ghost (just the capsule and parachute). Watch entry now syncs the watched vessel's parts to the mission's shared loop clock, so the full rocket appears instead of replaying every staging and decouple event to the raw game time.
- A separated piece that flew off on its own (for example a probe that decoupled and coasted away) is now visible and watchable in a looped mission. Such a vessel records a plain absolute track after it leaves its parent, and the loop was incorrectly forcing it down the anchored-debris path and hiding it every frame. It now plays its own recorded track.
- Jettisoned debris (a spent booster, a separated stage) now stays visible for its whole recorded flight in a looped mission, all the way to where it crashes, instead of vanishing after one loop period. When the mission relaunches faster than the debris finishes falling, several of the debris pieces are now correctly shown at once, each completing its own arc.
- When a mission includes an undock, the vessel you kept controlling is now always treated as the mission's main line, and the vessel that undocked hangs off it as its own separate (individually loopable) branch. Previously, which of the two became the main line versus the branch was arbitrary, so the Missions window could show the wrong vessel as the through-line.
- Looped and watched missions no longer drop a continuing stage (and its EVA kerbal) that briefly
  flew next to a piece that separated and crashed: when that neighbor's track ended, the stage
  vanished for most of its flight. Playback now falls back to the stage's own recorded path whenever
  a relative anchor runs out, so it stays visible end to end.
- Watching a looped mission now follows the watched vessel to its end instead of jumping onto a
  kerbal who goes EVA at a separation. When the vessel ends, the camera holds on the explosion and
  then restarts the mission from a fresh launch, rather than cutting to a sibling, a later instance
  or an off-screen position, whether or not peeled pieces are included.
- Auto-recording now starts on your first staging action while still on the launch pad, not only when the vessel lifts off, so boosters that separate and fly off before the main stage leaves the pad are recorded and shown as ghosts at the Space Center.
- Every launch now gets its own folder in the recordings window, including single-recording launches; flying the same craft twice shows two separate folders (for example "GDLV3" and "GDLV3 #2") instead of merging both launches into one.
- Staging and other decoupler separations are now recorded and labelled as decouples instead of "Broke up". Only genuine crashes, overheats, and structural failures are recorded as breakups; a separation that mixes a real failure with a decouple still counts as a breakup.
- Ghost engine plumes, smoke, and other effects (and the full mesh) now stay at full fidelity out to 10 km instead of cutting off at about 2.3 km, so a looped launch keeps its exhaust trail well into the ascent. Watched ghosts were already exempt; this brings non-watched ghosts in line.
- A mission's loop period set to "auto" now shows the global auto-loop interval from Settings (with its unit), instead of a fixed placeholder value. The looping behavior already used the Settings value; only the displayed number was wrong.
- Ghost effects no longer cut out when you zoom the flight camera out, and reappear correctly when you zoom back in. The effect range is now measured from the vessel the camera is following rather than the camera position, so every ghost near that vessel keeps its effects at any zoom level.
- Ghost engine plumes now switch back on when a ghost flies back into effect range. Previously a ghost that left the range during a steady burn and returned (a looping aircraft, for example) kept a dead plume until its next throttle change.
- Switching to a vessel sitting on the pad, the ground, or the water (Tracking Station Fly, KSC marker Fly, or map Switch To) no longer starts a recording the instant you switch to it, now including vessels already landed (for example a vessel spawned from a finished recording) and not just ones still on the launch pad. It behaves like a vehicle parked on the runway and begins recording when you launch, take off, or stage.
- Leaving the flight scene with such an idle on-pad recording no longer leaves a stray Merge/Discard dialog that popped up on your next game load instead of on exit.
- The ghost marker menu in the Tracking Station no longer vanishes the instant you click it. It used to stay open only while you held the mouse button down, because releasing the click that opened it was treated as a click somewhere else; it now stays open until you click away or pick an action.
- A looped mission's same-body terminal orbit (e.g. a Kerbin-return leg after a Mun takeoff) now
  draws as an orbit line in the Tracking Station even when the recording captured no orbit segments
  for that leg, instead of falling back to a point marker. The cross-body case stays suppressed.
- A looped mission leg whose original flight left a real vessel parked at its end (for example the Mun-return leg's craft, now a real ship orbiting Kerbin) now draws its replay trajectory in the flight map view and the Tracking Station instead of nothing. The leftover real vessel used to suppress the loop ghost's orbit line, so that leg showed no trajectory following the ghost; the loop ghost now draws alongside the real vessel during the leg's window.
- The ghost trajectory polyline (the line tracing a ghost's ascent, burns, transfer, and descent) now shows in the Tracking Station, not just the flight map view. It was being drawn on the wrong map layer, which the flight map camera rendered but the Tracking Station one did not.
- The ghost trajectory polyline no longer jitters under time warp (it used to oscillate between two positions, worsening as the warp multiplier rose). It now stays locked to the rotating planet instead of resampling the body's orientation every frame.
- In the Tracking Station, a looped mission's orbit line no longer blanks out for about a second each time the replay hands off from one leg to the next. Ghost orbit lines and icons there now refresh several times a second instead of on a fixed two-second timer, so they appear and update promptly.
- Entering the Tracking Station with a looped mission no longer briefly flashes a cross-body member's orbit and icon at the wrong place (off in space) for a fraction of a second before it snaps to the right spot. The startup pass that builds the orbit icons on entry now uses the mission's replayed time, like the per-frame refresh already did, instead of the live time (which placed a Mun-bound leg's icon as if the flight had already finished).
- A recording whose saved trajectory had a small backwards time step (a glitch at a relative-to-absolute tracking handoff) now loads and replays cleanly. The recorder no longer writes such a point, and any recording already saved with one drops it on load.
- The post-flight Merge/Discard dialog could be silently suppressed after you returned to flight from another scene while a recording restore was in progress. The restore guard that caused this is now cleared on the scene change, so the dialog appears as expected.
- A re-aimed interplanetary mission's orbit line no longer blinks on and off (and its map icon no longer teleports far away and back) through the heliocentric transfer, including under time warp. The game's per-frame sphere-of-influence check kept pulling the ghost's orbit from the transfer back into the launch body between playback updates; it is now suppressed for ghost vessels (which the mission playback fully controls), so the orbit stays where the playback puts it.
- A re-aimed interplanetary mission's final descent to the destination planet now draws a map trajectory again. The descent's recorded orbit segments dive below the surface, where the orbit line cannot be drawn, and the trajectory polyline was skipping those samples as orbit-covered, leaving a gap with no line at all; the polyline now picks up the descent that the orbit line abandons.
- Parsek's internal quicksaves (rewind, re-fly, and the career-start snapshot) no longer leave stray ".loadmeta" files cluttering your save folder. Each quicksave is moved into Parsek's own subfolder, but its sidecar metadata file used to be left behind in the save root; that leftover is now cleaned up.
- Re-flying a mission and then relaunching the same craft is less likely to file the new flight under the old mission. Committing a flight after a re-fly could re-stamp the old mission's recordings with a spawned-vessel ID that no longer pointed at any live ship, which a later relaunch of the same craft could then match; that stale ID is now dropped during the commit when its vessel is gone.
- Clearing all recordings (or removing the last one) while sitting in the Space Center no longer leaves a ghost frozen above the launch pad with its engines still running. The Space Center ghost was orphaned the moment its recording disappeared and only got cleaned up at the next scene change; it is now removed immediately.

### Log Hygiene

- Capturing a vessel snapshot no longer writes two INFO lines to the log every time (the surface-orbit normalization and the stand-in-crew remap). A long time-warped recording was adding roughly 2,200 such lines per session; both are now rate-limited diagnostic lines.
- New "Map/TS render tracing" diagnostics setting (Settings > Diagnostics, off by default) that, like the existing ghost render tracing toggle, writes detailed map and tracking-station ghost render diagnostics to the log when investigating map/TS rendering. Leave off for normal playtests (it produces large logs).

### Internals

- The `[Engine] engine-frame-iter` diagnostic trace now reports each ghost's per-frame visibility outcome (`[out:vis=.. retired=.. zone=.. rdist=..]`), not just its pre-render inputs, and auto-enables during a Re-Fly session. This pins down the still-open "ghost vanishes at the Inertial-frame transition" case by showing whether a ghost was actually hidden and why, rather than only that it was iterated.
- Cut KSP.log spam from four per-recording / per-frame diagnostics that scaled with the recording count (spawn suppression, the map "Marker pos" loiter-seam trace, the per-tree save line, and the tech-tree bypass-rehydrate line). Each is now a batched summary or gated behind the map-render tracer instead of one line per recording per frame.

### Known limitations

- A looped interplanetary mission now re-aims its transfer to the target's current position so it
  reaches the target. A steeply-inclined target (like Moho) re-aims whenever the path still crosses
  its sphere of influence, else replays faithfully; highly eccentric targets can still skip some
  windows. Mun and Minmus missions relaunch at the correct window, though a moon mission's orbit may
  still sit slightly off.

---

## 0.9.3

### Breaking Changes

- Recording schema reset and bumped to generation 4, retiring the last pre-reset compatibility seams. Recordings from older versions (generation 3 and earlier) are rejected on load with reason `generation-older`.
- Renamed the internal DebrisParentRecordingId recording field to ParentAnchorRecordingId for clarity.
- Recording format bumped v0 -> v1; pre-1.0 saves are rejected with reason `format-version-mismatch`.
- Tracking Station Fly, KSC marker Fly, and Map view "Switch To" clicks now immediately start a new auto-recording segment for the focused vessel instead of resuming an existing recording id.
- Scene-exit after a stock switch/Fly opens a scoped Merge / Discard dialog. Discard removes the segment subtree and preserves committed history; Merge appends the segment under the committed timeline.
- Sealing a re-fly / Unfinished Flight is now permanent and tracked entirely on the timeline (the separate per-slot seal flag is gone). A few older saves that hold an open Unfinished Flight whose underlying recording was already finalized may have that slot's rewind point reclaimed on first load.

### UI

- Watch mode now cycles to the next watchable ghost on W. Stock pitch input (W and S) is locked out on the unattended active vessel while watching, and the watch overlay hint reads `[ ] return  |  V camera  |  W cycle`.
- Hovering the funds or science widget in the top resource bar now shows a Total / Reserved breakdown, so you can see how much of your balance Parsek has set aside for committed future playback. Reputation is not decorated because it is never reserved.
- Timeline Details tab is far less cluttered: part purchases, tech unlocks, and contract events that already appear as ledger rows are no longer also listed as duplicate legacy rows, and free (zero-funds) part unlocks are hidden entirely. Part-purchase rows now read "Part: {name} -{cost}" instead of "Expense -0".
- The Re-Fly merge dialog now names the seal on the button: it reads "Merge & Seal" when the attempt will auto-seal the rewind slot. When the attempt is still re-flyable, a third button lets you close the slot in place, offering "Commit (don't seal)", "Merge & Seal", and "Discard".

### Bug Fixes

- Fixed a brief stale ghost orbit-line and icon flash when a looping recording first appears on the flight map (the loop time-shift was applied one frame late on initial map creation).
- Fixed a brief flash of the previous orbit circle on the map at the moment a looped mission's next orbit was about to appear (the old orbit line was redrawn for a fraction of a second before the new one loaded).
- Fixed a looped mission's map icon vanishing off into deep space on its escape trajectory out of a planet's sphere of influence (the icon was placed at the live time instead of the replayed time, so the open escape path flung it far past where the mission actually was).
- Sealing one slot of a multi-slot rewind point (for example sealing a booster while its probe was still re-flyable) no longer reaps the whole rewind point and silently closes the still-open sibling slot. The reaper and disk-usage diagnostics now resolve each slot's recording tree-aware, so an open slot whose recording lives in a committed tree is never mistaken for a deleted one.
- Re-flying one slot of a multi-slot rewind point (for example re-flying the booster) no longer seals an untouched sibling slot (for example the capsule). The re-fly restore rebuilds the tree from the rewind point's frozen snapshot, which still held the sibling at its pre-conclusion state; it now keeps the sibling's current open state instead of reverting it.
- A recording that captured a parabolic or near-escape orbit (eccentricity exactly 1) no longer grows without bound and freezes the game on load. Such an orbit stored an undefined semi-major axis that defeated the duplicate-segment check, so the recording's orbit data doubled on every save until the file reached megabytes and the save would no longer open.
- Reverting a flight (to Launch, the VAB, or the SPH, from any launch site) now correctly drops the science, funds, and milestones earned before liftoff. Previously transmitting an experiment on the pad and then reverting left those rewards in your career total. Reverting to the editor also refunds the vessel build cost as stock does.
- A committed vessel left in orbit (or otherwise landed/splashed) now re-materializes as a real vessel when playback reaches the end of its recording, even after you rewound its launch back to the pad. Previously such a payload silently failed to re-spawn and its orbit marker vanished, because its vessel snapshot had been dropped from memory during the session; Parsek now reloads the snapshot from disk at spawn time.
- A flag planted by an EVA kerbal you re-control after switching away and back now records and replays during watch. Previously the plant was silently dropped whenever Parsek was still tracking that kerbal in the background, so the ghost never re-planted the flag.
- Taking control of an EVA kerbal that Parsek was tracking in the background (for example after switching to a nearby vessel and back) now resumes full-fidelity recording of that kerbal on their first movement, instead of leaving them background-tracked. This also stops a stream of repeated "recovering missed vessel switch" log warnings during the stay.
- Bail-Out Grant (the stock Reputation-to-Funds strategy) is no longer silently reverted. Parsek now records the strategy's funds gain and reputation cost into the ledger, so the next career recalculation keeps the granted funds and the spent reputation instead of refunding both.
- Launching the same craft from two different sites in quick succession (for example Launch Pad, then a Making History alternate site like the Desert Launch Site) no longer drops the second launch's cost. Previously the two launches were mistaken for a single revert-and-relaunch, so the second rollout was skipped and the next career recalculation refunded its cost.
- Science total no longer briefly flickers to zero when an experiment recovery or transmission coincides with another reward event (such as the first science milestone): the pool is now held at its credited value until the matching ledger entry catches up.
- Re-Fly: a suborbital arc no longer seals the rewind slot or shows "reached a sub-orbital arc" in the merge dialog. The slot now stays open until the vessel actually lands, splashes, crashes, or reaches a stable orbit.
- Re-Fly: the in-flight re-fly recording now nests under its mission folder in the recordings list during the session, instead of floating at the table root until you merge or discard it.
- Watch mode no longer freezes the camera at a chain seam (e.g. at stage separation). The successor ghost is now built in a single frame at the seam and the camera transfers off the predecessor cleanly, eliminating the ~40 ms freeze-then-teleport and the "duplicate ghost suspended in air" symptom on chain heads carrying orbit projections.
- Watch mode no longer freezes when cycling (W) onto a controlled-decoupled child ghost (such as a probe) whose recorded trajectory has run out. The cycle now skips retired ghosts, and a watch switch that cannot start its target returns the camera to the active vessel instead of locking onto a destroyed ghost.
- Scene-exit finalizer now correctly reclassifies sub-orbital recordings whose vessel solver was torn down (typically upper stages and SRB debris after staging) to Destroyed when their predicted orbit dives below the atmosphere. Previously such a recording kept its instantaneous SubOrbital tag, so the eventual impact never surfaced in STASH.
- Parent-anchored debris and controlled-decoupled children (launch boosters, separated probes) are now finalized off their recorded body-fixed surface instead of an origin-collapsed live-orbit altitude. A crashing booster is now Destroyed at its real terrain impact, and a coasting probe is no longer wrongly destroyed at a fake -599 km altitude.
- Ghost-owned ProtoVessels (map-presence markers and replay flag plants) no longer overheat or shatter under collision. The single-part stock prefab gets promoted by KSP to a full physical body and was subject to aero/thermal sim and crash damage; in practice the Re-Fly map marker exploded when the active vessel drove through dense atmosphere at orbital speed, taking the marker's orbit driver with it.
- A ghost replaying a predicted sub-orbital trajectory no longer flies underground after reaching the ground. The synthetic orbit tail of a vessel whose predicted path re-enters the atmosphere is now clipped at the atmosphere boundary and finished as a ballistic descent that ends at the real terrain impact, instead of running the closed orbit straight through the planet.
- Watch playback now shows a single contiguous ghost per chain across the chain seam. When a HEAD recording and its continuation overlap or leave a small gap in UT, the engine shadows or briefly bridge-holds the head instead of drawing both, eliminating the 39-second double-render and the 100-200 ms per-debris flicker at chain seams.
- Watch-mode shortcuts (`[`, `]`, V, W) no longer fire while a text field has keyboard focus, so typing a vessel name like "Kerbal X Probe" into the recording rename field or any settings text field no longer cycles the watch camera or toggles camera mode on each keystroke.
- Watch camera now transitions onto the canon re-fly fork after the rewind-origin recording ends, instead of freezing on its end-frame. After a Rewind-to-Separation, the chain-next slot is rewritten by a supersede row to point at the tree-attached fork; the chain slot itself is skipped from playback, and the watch-target search now resolves through the supersede graph before checking for an active ghost.
- Undoing a Re-Fly (rewinding it back out of existence) no longer leaves a duplicate ghost of a forked vessel. The rollback now retires the entire forked chain instead of only its first segment, so the restored original is the only ghost that plays back rather than rendering alongside the abandoned fork's later segment (which also carried its own predicted orbit tail).
- Re-Fly provisional recordings now anchor their Relative track sections on the recording they continue instead of whichever in-bubble vessel is nearest. Fixes 178 m ghost teleports and subsurface dives during watch mode when a sibling vessel from the original launch is still loaded.
- The `relative-anchor-unresolved` diagnostic log now distinguishes `focusRecordingId=` (the recording trying to resolve its anchor) from `anchorRecordingId=` (the anchor recording the resolver failed at). Previously both fields could show the same id, making "anchor recording has no data at UT" indistinguishable in logs from "the producer wrote a self-anchor edge".
- Stock UI Fly / Switch-To into a previously committed vessel now correctly opens the segment-scoped Merge dialog, removes in-segment debris on Discard, and recognizes Parsek-spawned vessels as committed-tree members instead of fragmenting them into a standalone tree. The dialog body unifies on `"{TreeName} - {Duration}"` for both short segments and long launches.
- Map Switch-To now opens a Merge/Discard dialog for the prior switch-segment recording before switching, instead of silently superseding it and orphaning the tree.
- Map Switch-To to a far vessel now opens the Merge/Discard dialog for the ongoing recording before the scene reload, matching the Esc-to-Space-Center behavior.
- In-flight Switch-To from a recording vessel to a separate previously-flown vessel that is nearby now prompts to keep or discard the current recording first, then continues that vessel's recorded history correctly instead of starting a fresh standalone recording.
- Merge dialog after a switch/Fly auto-record now shows the segment's elapsed time, not the full tree's mission duration, so the player can distinguish a short post-switch segment from a long pre-switch recording at a glance.
- Switch/Fly pre-switch dialog now shows the actual elapsed segment duration during a live recording (was 0s), and clicking Merge synchronously clears the prior session marker instead of leaning on the defensive supersede fallback.
- Map Switch-To back to a previously flown, fresh-launched vessel (e.g. Kerbal X relaunched from VAB) now attaches the new switch-segment as a continuation under the existing mission tree instead of authoring a brand-new standalone tree. Before the fix, the new segment ended up in its own auto-group separate from the mission group.
- Recordings and trees started by a stock UI Fly / Switch-To click on a stock craft (Jumping Flea, Kerbal X, etc.) now show the readable craft name instead of the raw `#autoLOC_...` localization token in the recordings list and tree title.
- The `_vessel.craft` snapshot persisted with each recording now also stores the readable craft name, so respawned ghosts / restored vessels / tracking-station rows no longer surface the raw `#autoLOC_...` token left over from the PR #887 fix.
- Re-Fly merge dialog no longer says the vessel "landed" when you actually crashed. The destroy event was racing KSP's transient LANDED situation flag on ground impact and stamping Landed instead of Destroyed; the same fix applies to the background-vessel destroy path.
- Re-Fly on a recording spanning the rewind point now keeps the post-rewind continuation visible in the timeline after save. The merge journal migrates the in-place fork into the committed tree at a new `TreeMerge` phase before the splitter runs, so the fork's row and active pointer survive serialization instead of being dropped to disk.
- Re-Fly abandon-and-retry no longer leaves the prior session's provisional in the timeline as a phantom row. The new attempt reaps any abandoned attempt on the same rewind point before its closure walk runs, so the retry's supersede table cannot pick up an invalid row pointing at the orphan.
- Timeline W (Watch) button now works for every launch row after a Re-Fly. The button used to render permanently disabled for any launch sitting after a superseded recording.
- Vessels with `ForceHeaviest`-autostrutted radial parts (canonical case: stock Kerbal X with three landing legs surface-attached to the central tank) no longer cascade-explode at first Unpack on any load path. The fix seeds packed-part rigidbody masses lazily at the autostrut read site so the heaviest-part anchor picks the real heaviest part instead of whichever sibling happens to be closest.
- Re-Fly is no longer silently stripped from a crashed slot whose recording continued through a vessel switch before being destroyed. The rewind-point reaper was reaping the RP on the next scene change even while the timeline still showed the slot as a re-flyable unfinished flight.
- STASH now renders one row per (RewindPoint, slot), regardless of how many recordings map to that slot. This fixes a two-stage launch that crashed both stages showing 4 rows instead of 2, and a Re-Fly that superseded a chain continuation adding a spurious third row. Chain halves and supersede peers still appear as ordinary rows under the mission tree.
- STASH is now a mirror, not a destination. Unfinished Flight recordings stay in their natural mission tree group and also appear in the nested STASH subgroup that surfaces the Fly/Seal-eligible rows. Previously the regular-tree pre-filter stripped them out, leaving the main mission folder empty except for debris when every slot had open STASH affordances.
- Controlled-decoupled child vessels (probes, landers, capsules that come off a parent through a decoupler) now anchor on their tree parent during ghost playback, fixing the mid-flight trajectory snap PR #872 / PR #874 worked around with a CoBubble selector tiebreaker. The lower-stage probe ghost during Kerbal X Re-Fly no longer rides through a sibling debris piece's trajectory and crossfades back when that debris crashes.
- Debris of a re-fly fork that gets rewound out of the timeline no longer renders as a duplicate ghost alongside the restored recording's own debris. Existing saves with these duplicate ghosts are fixed automatically on the next load.
- Switching control to the docking target mid-approach no longer drops the chaser's recording from precise relative tracking to body-fixed absolute for the rest of the close approach. The still-backgrounded chaser now keeps the target as its relative anchor (the target had become the active recording, which the anchor scan previously ignored), so two co-recorded ghosts stay aligned through docking instead of drifting apart at the sub-meter scale.
- Undocking two vessels at a docking port during recording now splits the recording into the two correct vessels at the undock moment, instead of recording the departing pod as destroyed and only picking it up a few seconds later as a separate launch. Crew aboard the undocked vessel are no longer wrongly flagged as lost.
- Fast-Forward and Warp to Departure now land 15 seconds before the event (the same pre-launch lead Rewind uses) instead of exactly at it, so you arrive with a moment to get oriented. Warp to Spawn still lands precisely at the spawn moment.

### Internals

- Diagnostic large-delta detector in `GhostRenderTrace.EmitPostUpdate` now suppresses two known false-positive shapes (zero-velocity playback paths and stock `FloatingOrigin.setOffset` shift frames), cutting trace-log noise during long playtests from ~1300 spurious rows to zero. Genuine teleports with non-zero velocity still flag, pinned by new `GhostRenderTraceTests`.
- Added `TrajectoryMathTests.PureSlerp_NearAntipodalEndpoints_TakesShortPath` regression coverage for quaternion sign-correction at `dot ~ -0.99`. The existing exact-antipodal test (`dot = -1`) hits a fast-path branch; the new test exercises the general Slerp arc and would fail immediately if a future refactor dropped the canonical `if (dot < 0) negate to` step.
- Implement segment-scoped switch/Fly auto-record per `docs/dev/done/plans/segment-scoped-switch-fly-autorecord.md`. Playtest follow-up: scoped Discard walks the segment subtree (catching in-segment debris), the second whole-pending-tree dialog flow was deleted, and Parsek-spawned vessels are recognized as committed-tree members.
- Final review follow-up: deferred consume dispatch when restore is pending to avoid a race against `ResetFlightReadyState`; doc reconciliation across plan, todo, and CHANGELOG; minor logging hygiene.
- Round-5 review follow-up: defensive guards in merge/discard tree-passing, Esc disabled on pre-switch dialog, shared tree resolver between SceneExit and pre-switch dialog, and assorted doc + test polish.
- Pre-switch dialog Round-6 review follow-up: context-aware ScreenMessage and ledger reason on no-session Discard, plus minor diagnostic log hygiene.
- Watch auto-follow no longer logs a three-line WARN cascade while waiting for the chain-continuation ghost to spawn. A normal one- or two-frame wait now emits a single Verbose line per chain transfer instead of three WARN lines.
- Internal refactor: `GhostPlaybackEngine` no longer reads `SessionSuppressionState` directly; the active re-fly marker and per-recording suppression bit flow in via `FrameContext` / `TrajectoryPlaybackFlags`. No behavioral change.
- Re-fly Relative anchor selection now uses a narrowed-gate filter instead of the PR #889 supersede-target bypass: with a re-fly session active, candidates in the same `RecordingTree` as the provisional are dropped, leaving out-of-tree real anchors (stations, live vessels) eligible. This authors Absolute when no real anchor is nearby, and Relative against a real station or live loop anchor when one is.
- Removed the experimental "Force Absolute for re-fly provisional" diagnostics toggle now that the narrowed-gate default is validated.
- Retired the Phase 5 co-bubble peer blending subsystem. Every ghost now renders its own standalone Absolute trajectory, and the controlled-decoupled child parent-anchor contract handles the same close-formation cases through `TrackSection.bodyFixedFrames`. Existing `.pann` sidecars regenerate on next load.
- Behavior-preserving refactor pass of the recording/rendering subsystem (dead-store removal, deduplication, helper extraction across `AnchorPropagator`, `RecordingTreeRecordCodec`, `RelativeAnchorResolver`, `GhostPlaybackEngine`, `SmoothingPipeline`, and `TrajectoryMath`). No user-facing or behavioral change; verified by the full test suite.
- Behavior-preserving decomposition of `GhostPlaybackEngine`'s two per-frame hot-path methods (`UpdatePlayback`, `RenderInRangeGhost`) into six named helpers, with new unit tests for the two pure helpers. No behavioral change and no new per-frame allocation; verified by the full suite.
- Second behavior-preserving extract-method pass across `RecordingStore`, `TrajectoryMath`, `IncompleteBallisticSceneExitFinalizer`, `RecordingTree`, `GhostVisualBuilder`, `FlightRecorder`, `SmoothingPipeline`, and `BackgroundRecorder`, plus new characterization tests for the extracted pure helpers. No user-facing or behavioral change; verified by the full test suite.
- The "TrackSection sparse sampling" warning is now classified per gap: a gap between two normal-1x samples still WARNs (genuine data-loss risk), while a gap touching a time-warp or on-rails sample drops to Verbose. The warning is no longer drowned out by expected warp jumps.

---

## 0.9.2

### Breaking Changes

- Reset the private-development recording/rendering schema baseline to v0. Old pre-reset Parsek recordings, sidecars, and career ledger entries are rejected with explicit reasons rather than migrated.
- Reset pannotations sidecars through new `PNA0`/`PNC0` magic and v0 cache schema stamps.
- Removed the historical recording-format compatibility ladder from the current trajectory codec. Old `PRKB`/`PRKS` sidecars and pre-reset pannotations magic tags are treated as unsupported.
- Save/load now enforces that v0 `.sfs` metadata only pairs with current sidecars. Stale sidecars are rewritten on save, and loads discard recordings whose sidecars fail schema hydration.
- The save-time sidecar gate now validates full trajectory and snapshot sidecar payloads instead of stopping at the header probe. Truncated `.prec` and CRC-failing `.craft` files are caught and rewritten from the in-memory recording before the tree node is persisted.
- Trajectory `.prec` reader now bounds every list-count int32 against the remaining stream size before allocating, closing an OOM hazard from corrupted sidecars.
- Sidecar probes now fail closed on malformed binary headers, and `InjectAllRecordings` excludes the frozen pre-reset `DefaultCareer` corpus until it is rebaked.

### UI

- The "Ghost render tracing" diagnostics toggle (both the Parsek settings window and the stock difficulty-settings entry) now reads "Ghost render tracing (Warning: huge logs)" so the log-volume cost is visible before enabling it.
- The readable sidecar mirrors toggle (both the Parsek settings window and the stock difficulty-settings entry) now carries a "(Warning: extra disk usage)" suffix so the on-disk cost is visible before enabling it.
- Re-Fly merge/discard dialog descriptions are shorter. The no-seal body now asks "Do you want to commit this Re-Fly attempt to the timeline?", and the auto-seal body lists each reason on its own dashed line, followed by the auto-seal explanation without a redundant undo warning.
- Timeline dialog action buttons now distinguish permanent merges from still-re-flyable commits using the production merge-state classifier: regular recordings and auto-sealed Re-Fly attempts say "Merge to Timeline", while unsealed Re-Fly attempts say "Commit to Timeline". Deferred dialog titles follow the same Merge/Commit wording.
- Auto-generated group names for second-and-later launches of a same-named vessel now use a `#N` suffix instead of `(N)` (e.g. "Kerbal X #2"), so the table button label is unambiguous next to the trailing `({memberCount})` count - no more "Kerbal X (2) (3)" guessing.

### Bug Fixes

- Capsules spawned at the end of a recording now hold the kerbals you actually flew with, instead of fresh random-stats strangers who happened to share a stand-in's name.
- Re-Fly now preserves the pre-rewind portion of recordings spanning the rewind UT. The origin is split into a visible HEAD (launch portion, kept) and a superseded TIP (post-rewind portion replaced by the fork), so the launch row stays in the timeline and on-board kerbals stay alive in the roster.
- During Re-Fly, ghosts of controlled child vessels (probes, landers, capsules) no longer snap mid-flight onto a sibling debris piece's track and back. CoBubble primary selection now prefers non-debris peers, so the child ghost plays its own absolute trajectory end-to-end instead of being re-routed through a debris peer whose recording ends abruptly.
- Re-Fly supersede commits no longer hide pre-rewind debris recordings from the recordings table. Boosters that separated before the rewind point are independent flight histories the re-fly does not redo, so their rows stay visible and their ledger actions (kerbal deaths, rep penalties) are not tombstoned.
- Background-tracked vessels that lose their controllable identity to a destructive crash (e.g. probe core destroyed while a decoupler remnant survives) are now correctly classified as `Destroyed` instead of `Landed`. The recording compares surviving live PIDs against the controllable PIDs captured at recording start, instead of trusting KSP's terrain-proximity-only `LANDED` situation flag.
- Ghost map presence now defers Relative-frame state-vector ProtoVessels while waiting between bounded orbit segments, preventing rewind/map time warp from briefly showing stock's unbounded suborbital proto-orbit for a ghost icon before Parsek's next bounded segment becomes active.
- Discarding a merge dialog after switching into a previously spawned committed vessel no longer wipes the whole recording timeline. The discarded restore clone is now dropped without touching committed history; only unmerged event tails recorded after the original commit are purged.
- In-game test harness: `RuntimeTests.TerminalOrbitFromTail_DerivesPostBurnCircularOrbit` now builds a prograde equatorial velocity instead of a retrograde one, so the inclination assertion measures the orbit shape it was written to pin instead of reading 180°.
- In-game test harness: `OnFlightReadyMergeDialogGuardInGameTest.OnFlightReady_ActiveReFlySession_SkipsMergeDialog` now installs an in-place-continuation marker, matching the narrower dispatch gate the dialog skip path actually checks; the placeholder-mode marker the test previously installed fell through to the dialog every run.
- In-game test harness: `RuntimeTests.EvaKerbalGhostHasVesselSnapshot` now skips on PRELAUNCH/LANDED/SPLASHED parent vessels. The test's snapshot-before-first-sample wait depends on a brief live-recorder window that only exists for mid-flight EVAs; pad-launched parents produce an immediately auto-Landed kerbal recording with no live window.
- In-game test harness: R&D overlay tests (`RnDOverlayDecoratesCommittedFutureNode`, `RnDOverlaysClearedOnDespawn`) now skip in Sandbox, matching the sibling Astronaut Complex and Mission Control overlay tests. `RnDBuilding.EnterBuilding()` in Sandbox does not instantiate an `RDController`, which was timing out the 15 s wait.
- In-game test harness: `PartPersistentIdStability`, `WarpZeroedDuringSave`, and `SavePathRootThenMove` are now opted into the FLIGHT-baseline auto-restore lane, so Run All + Isolated picks them up instead of leaving them manual-only.
- Co-bubble overlap ghosts no longer jump ~1 km when their playback window expires. The crossfade now eases the peer from `primary + offset` down to its own standalone position over the crossfade tail, instead of fading the offset to zero and snapping to the recorded position at exit.
- Adjacent same-pair co-bubble trace windows now stay at full co-bubble blend across shared boundaries instead of letting the previous window's crossfade tail, or a short successor's exit fade, pull the peer toward standalone. This removes a smaller entry-side snap where a peer briefly rendered standalone and then jumped back to full `primary + offset`.
- Career ledger replay now keeps resources in sync with the live timeline after rewinds, older save loads, and Space Center time warp instead of crediting future rewards early.
- Fresh EVA branch recordings no longer get poisoned as `Destroyed` before the kerbal has recorded its first samples, so EVA ghosts keep their vessel snapshots for playback. Destroyed debris still follows the old `Destroyed` path when there is no contradictory recorded surface evidence.
- Suppressed scene-exit discards now restore KSP's persistent-debris setting after Parsek temporarily raises it for recording, so cancelled scene-exit commits and isolated runtime tests do not leave the player's debris limit changed.
- Second EVA from a backgrounded parent vessel now records as a proper branch instead of being silently dropped at scene exit. Blocked EVA/tree-head recorder starts now show diagnostics instead of silently orphaning data.
- Rewinding the tree-root recording after a Re-Fly with a Crashed/Destroyed outcome now keeps the original priorTip ghost visible during Watch. Provisional and not-committed forks are treated as rolled-back attempts; canon (Immutable) forks still retire it. See `docs/dev/done/plans/fix-tree-rewind-supersede-old-side.md`.
- Re-Fly anchor propagation now runs on the root re-fly path (previously skipped), walks `Breakup` branch-point edges through to their controlled stage halves, and recordings that are both co-bubble primary and peer blend their own offset instead of being forced standalone.
- Retry-from-Rewind-Point during a Re-Fly now drops you into a fresh recording attempt with no extra dialog. Previously the merge/discard dialog popped on top of the new attempt and the recorder was never bound to the fork, so Retry effectively did nothing.
- Ghosts whose recording finalized as SubOrbital, Destroyed, Docked, Recovered, or Boarded no longer disappear partway through their final coast/predicted tail. Trim-boring-tail now refuses to chop non-spawnable leaves and shares its spawnable-terminal predicate with the spawn policy so the two contracts can no longer drift.
- Planted flags now survive Re-Fly. The post-load strip used to delete flag vessels along with other unmatched siblings, silently erasing the FlagPlant career milestone; the stripper now preserves any `VesselType.Flag` vessel regardless of slot-map membership.
- Re-Fly now re-spawns prior-committed sibling vessels (e.g. a landed capsule from an earlier mission) at their terminal endpoint instead of leaving them permanently un-materialized after the Re-Fly load strip removes them from the save.
- Re-Fly fork ghosts no longer flame their booster engines at full throttle when the recorded engine was shut down. Chain-promotion engine seeds are scoped narrowly, fire only when the active recording lacks engine events, and anchor at the recording's StartUT when real trajectory data exists.
- Ghosts that finalize past their last recorded sample now keep rendering along the predicted orbit tail instead of freezing at the last flat-point pair. The session merger anchors its predicted-tail floor on the resolved payload end so valid reseeded segments are preserved while stale segments are still rejected.
- Re-launching the same `.craft` from VAB/SPH after a prior mission was committed no longer merges the new mission into the prior tree's auto-generated group. Tracking-station loads, F9 quickloads, and revert-to-launch are unaffected.
- Debris ghosts no longer slide ~2 metres forward of the parent ghost in the first second after a staging joint-break. The focused-vessel recorder now derives lat/lon/alt from the vessel transform instead of the stock `Vessel.latitude/longitude/altitude` getters, which lag transform by one PhysX tick.
- Rewind + Watch on a spawnable recording (Landed/Splashed/Orbiting, or a null-terminal recording with a spawnable snapshot situation) now materializes the vessel at the recording's terminal point instead of leaving it permanently suppressed. Background ghosts the player ignores after rewind remain suppressed as before.
- In-place Re-Fly restores no longer let a stale pre-rewind recording remain in the background recorder when the new active fork has the same live vessel PID, so a refly probe is no longer recorded twice (no duplicate exo rows, overlapping ghosts, or double terminal-orbit spawn).
- Probe-stage ghost playback now accepts valid suborbital orbit segments whose semi-major axis is below the body's radius. Playback now rejects only degenerate/non-finite orbital elements instead of falling back to flat point metadata that can misread RELATIVE offsets as lat/lon/alt.
- Re-Fly spawns now materialize highly-eccentric terminal orbits whose recording's only stored OrbitSegment is older than its post-burn coast tail. Probe-stage Re-Fly forks that ended in stable orbit no longer get permanently rejected by the safety gate from a frame-mismatched orbit reseed.
- Ghost map presence now uses an explicit `EndpointTail` source for endpoint-stale segment recordings, so stale committed segment windows no longer clamp the visible orbit line or icon. TerminalOrbit-backed recordings are not promoted to EndpointTail.
- Loaded/unpacked background recorder samples now derive lat/lon/alt from the vessel transform, matching the foreground stale-LLA fix so controlled child vessels no longer bake a one-tick-stale post-separation trajectory. Packed/on-rails samples and parent-anchored debris are unaffected.
- Orbit reseeding now applies the KSP state-vector frame contract consistently across map presence, predicted-tail finalization, Re-Fly orbit canonicalization, and spawn endpoint fallback. The spawn tail path still keeps its 30 s rotation-drift guard.
- Cheap recoveries such as Jumping Flea and EVA kerbals no longer leave stale "unclaimed recovery request" warnings on rewind, and recovery names now match correctly when KSP reports a localization key instead of the display name.
- Confirmed background-destruction finalization no longer emits spurious `RejectedTerminalBeforeLastSample` warnings when a stale `Destroyed` cache predates the last authored structural-event sample. Non-destruction debris exits do not receive this retrograde-terminal repair.
- Re-Fly spawns now materialize circularized upper stages whose only stored OrbitSegment was captured during the pre-burn on-rails coast. The spawn-time orbit picker reseeds from the latest post-burn ExoBallistic coast frame instead of trusting the stale segment.
- In-place Re-Fly forks no longer inherit the source recording's `SegmentPhase`/`SegmentBodyName`, and active unsplit tree leaves now persist their final endpoint phase instead of leaving the saved row at the fork-start tag. The endpoint-phase fallback refuses to read raw lat/lon/alt from RELATIVE track sections.
- Re-Fly + post-merge Rewind no longer un-hides the original recordings the Re-Fly successfully replaced. Rollback now also retires originals whose start UT is strictly after the rewind point, so a `Destroyed` outcome the re-fly was meant to replace stays retired.
- Fix occasional ghost jumps at relative-section seams.
- Coasting ExoBallistic SOI transitions now remain one cohesive recording instead of being split solely because the vessel changed bodies. Cross-body exo rows now display a body path such as `Kerbin -> Mun exo`.
- Multi-debris breakups in watch mode now produce audible, stock-matched explosion sounds for every debris piece. Per-part destruction events delegate to stock `FXMonger.Explode` so concurrent ghost explosions mix the same way concurrent stock-vessel destructions do, and the Esc menu pauses both Parsek and FXMonger explosion audio.
- Finalized pending tree recordings now survive FLIGHT autosaves and quicksaves before the merge/discard choice, including saves that also carry an active in-flight tree, and Discard clears stale pending markers from both `persistent.sfs` and `quicksave.sfs`.
- RELATIVE mode exit diagnostics now print `dist=unresolved` when the previous anchor cannot be resolved at a decouple boundary, instead of formatting the `double.MaxValue` sentinel as a real metres distance.
- The Recordings window now labels visually empty-but-valid recordings instead of making them look broken: landed background placeholders show a `static` status, and terminal all-surface-stationary leaves show `stationary` or a compact terminal suffix such as `Landed still` with explanatory tooltips.
- Decoupled subtrees no longer leave phantom engine/RCS audio playing on the parent ghost. The Decoupled event now stops FX and audio for every part in the decoupled subtree, so a watched capsule no longer keeps emitting the upper-stage rumble after the (now-debris) booster has crashed.
- During an active Re-Fly, committed old companion debris (merge state not `NotCommitted`) owned by the re-flown origin now renders through the flight-scene playback engine, even while the replaced recording and active/provisional fork stay hidden. Upper-stage Re-Fly can therefore show the small side-booster debris and their explosion FX.
- Re-Fly's companion-debris render carve-out now only admits debris recorded before the rewind point. The re-flown vessel's own post-rewind break-up debris stays hidden as part of the replaced timeline, while older side-booster debris still renders.
- Warp-exit and time-jump ledger recalculations now refresh Mission Control and Administration slot limits after the recalculation walk, so a facility upgrade in the same walk takes effect on availability. Facility tiers also migrate to a 1/2/3 ledger contract that translates back to KSP's zero-based level index.
- Background packed/on-rails coasts now persist closed orbit segments as `OrbitalCheckpoint` track sections so merge/split/sidecar paths can no longer drop them or stitch two Absolute Background sections across a packed coast. Checkpoint payloads are clipped when higher-priority physical sections overlap them.
- Loading an earlier save no longer leaves future contract accepts, advances, completions, or penalties active.
- Contracts completed after an accepted deadline, an explicit fail, or a cancel no longer pay out rewards. Same-UT fail/cancel ties that sort after the completion row also keep the completion ineffective.
- Warp exit now runs the same cutoff-preserving ledger recalculation path as explicit time jumps, logs the exact cutoff UT, and treats recalculation failures as logged non-fatal patch failures instead of falling back to the full future timeline.
- Merge boundary discontinuity warnings now report honest distances on Relative-frame recordings instead of phantom megametre jumps. Relative-frame seams are measured but not auto-healed yet.
- Capsule impacts that destroy the vessel during a pending stage-separation pause are now committed as `Destroyed` instead of being misclassified as `Splashed` after the scene exits. The pre-crash vessel snapshot is preserved for ghost geometry.
- Debris ghosts no longer pop into place when playback starts inside a tiny gap between adjacent parent-section samples. New false-alarm resume seams also stay covered so future recordings avoid that gap.
- Parent-anchored debris now disappears when its recorded parent path no longer covers the requested time, preventing stale debris from lingering after the recorded split has ended. A follow-up keeps that retirement decision ahead of all visual, camera, and watch activation paths. Older debris without parent metadata keeps the previous compatibility path.
- Parent-anchored debris now also disappears when its authored render surface no longer covers the requested time, even if the Relative section metadata still spans that UT. This prevents stale endpoint clamping, wrong-position terminal FX, and repeated recorded-anchor resolver warnings on debris tails.
- New parent-anchored debris recordings no longer persist Relative section tails that outlive authored coverage. The background recorder clamps or drops stale Relative sections before sidecar writes, and keeps real Absolute boundary sections or accepted orbit tails as valid terminal payload.
- Parent-anchored debris recording and playback rework: the recorder writes body-fixed world coordinates as the primary surface and anchor-local offsets as a loop-chain-only secondary, gated by parent proximity (full-rate <=250 m, half-rate through <=500 m, exit at 550 m hysteresis). Playback fails closed instead of clamping stale frames.
- Parent-anchored surface debris no longer hops one frame at terrain transitions on its first visible sample. Initial and boundary-seed shadow frames now get the same terrain clearance applied to subsequent shadow frames.
- Relative-anchor resolver failures now expose a structured outcome alongside the existing reason string, so callers distinguish out-of-range samples, missing anchors, scope failures, cycles, sectionless recordings, non-finite poses, and precondition failures without string matching.
- Fresh breakup debris now seeds from the separation part origin when available, improving first-frame alignment for decouples and root-level undocks. Packed-vessel part-origin capture fails closed rather than mixing incompatible velocity frames.
- Parent-anchored debris now converts its structural seed against the parent pose at the seed UT instead of the live parent pose. Correctly anchored radial booster debris appears near the decoupler immediately instead of first appearing at the ordinary sample half a second later.
- Parent-anchored debris ordinary background samples now use root-part surface pose for both position and rotation, matching the structural seed and ghost visual root. Radial booster debris that previously rendered several metres forward of its true position is now correctly anchored.
- Live-anchor pose for relative recordings now uses the parent vessel's `transform.position` instead of `GetWorldPos3D` (CoM), matching the rotation reference. Radial booster ghosts that had been rendered ~10 m forward of their true position are now correctly anchored.
- Rewind-to-Launch now drops `RecordingSupersedeRelation` rows whose forks start at or after the rewind UT and whose source belongs to the rewound owner's tree, so the source recording's launch ghost replays during the new launch instead of staying suppressed by a prior Re-Fly.
- Rewind-to-Launch after a committed Re-Fly now retires the rewound-out fork while restoring the source recording, so Watch no longer renders both the original probe branch and its Re-Fly continuation. Retirement is persisted and one-way for v1: a later similar future creates a new recording id rather than reactivating the old fork.
- Parent-tree Rewind no longer retires canon (Immutable-merge) Re-Fly children: the priorTip-to-canon supersede relation is preserved so the canon recording's spawn-at-end path re-materializes the persistent vessel after replay reaches its terminal state. The vessel may be invisible between rewind-load and the canon's terminal UT.
- In-place Re-Fly forks now refresh their `VesselSnapshot` and `GhostVisualSnapshot` from the live post-Strip vessel instead of inheriting the source's stale recording-start snapshots. Lower-stage Re-Fly now shows only the post-decouple sub-assembly as the upper-stage ghost.
- Active Re-Fly ghosts now render at recorded coordinates only - the display-alignment cache, root-part pin, and render smoothing paths were removed so divergent Re-Fly attempts visibly separate from the recorded ghost path instead of shifting old ghosts toward the live vessel.
- Relative loop playback now keeps the explicit live-anchor contract instead of downgrading stale or missing live anchors back through recorded/body-fixed fallback branches. The obsolete active-Re-Fly live-anchor bypass selector and stale-anchor/no-live-anchor body-fixed fallback gates were removed.
- RELATIVE body-fixed-primary playback no longer appends forward bridge frames from adjacent sections when the primary list ends before the target UT. Sparse RELATIVE sections now stay section-local and rely on the recorded-coordinate resolver path instead of cross-section interpolation.
- Non-loop Relative playback, KSC playback, and map-state-vector playback no longer consult live vessel PIDs for anchor recovery or diagnostics. Recorded-anchor resolution now keys off `TrackSection.anchorRecordingId`.
- The temporary Re-Fly external activation gate was removed. Ghost activation now relies on the generic fresh-spawn playback-sync defer path rather than the old Re-Fly anchor-sampling helpers.
- Finalized pending trees created by post-destruction flight-results exits now use the pre-transition merge/discard dialog before leaving Flight. This closes the gap where PR #750 handled live active-tree exits, but a destroyed vessel had already stashed the tree and cleared `activeTree`, so the dialog appeared after Space Center / Tracking Station loaded.
- Re-Fly pending tree commits with an existing tree ID now update the committed tree topology only when the incoming tree is a validated superset/topology update. Replacement Re-Fly recording IDs are kept in `CommittedTrees` and serialize into `RECORDING_TREE`, not only into supersede relations.
- Re-Fly merge of a landed attempt that crossed an atmospheric/surface (or atmo/exo) boundary no longer fails with a "null TerminalState" supersede error and an orphaned standalone tail recording. Merge-time optimizer splits are deferred while a session marker is live, and failed-merge journal rollback sweeps every recording tagged with the session id.
- Re-Fly merges no longer splinter into separate `Kerbal X (2)` / `Kerbal X (3)` table groups. The CommitTree replace path now preserves the existing tree's auto-generated root/debris/crew group names, so each topology-update commit lands in the original mission's group.
- The first Re-Fly's recording is now visible as a ghost during a second Re-Fly of a sibling slot. Re-Fly provisionals are created with playback disabled to suppress in-flight self-playback, and the merge flip turns playback back on so committed Re-Fly recordings replay normally.
- A second Re-Fly of a slot that did not auto-seal (e.g. crashed terminal -> CommittedProvisional) now actually flies the slot's vessel instead of leaving the player in the original full assembly with the recorder never armed.
- The launch row's Rewind-to-Launch button no longer disappears after a Re-Fly merges: the spawn-state cluster, rewind-reserved funds/science/rep, playback resource cursor, and other launch-rewind fields now survive the topology-update replace path.
- Rewind-to-Launch remains visible after the last Re-Fly slot is manually sealed. The Recordings table now treats the visible effective supersede endpoint of the hidden launch owner as the mission's launch-rewind surface, while sibling branch and debris rows stay duplicate-suppressed.
- Re-Fly rollback no longer deletes a prior session's durable Re-Fly recording when its `ProvisionalForRpId` matches the current rollback's rewind point. Session-provisional removal now matches strictly on `CreatingSessionId` when a session id is provided; the rewind-point fallback fires only for legacy save sweeps with no session id.
- Rollback's tree-dictionary cleanup now resets a stale `RootRecordingId` and prefers the marker's supersede chain tip over `OriginChildRecordingId` when restoring `tree.ActiveRecordingId`, so repeated Re-Fly sessions on the same slot no longer roll the tree back to the original launch after a failed merge.
- Workaround for a suspected stock-KSP bug where loading a vessel from a quicksave captured DURING a decoupling event leaves the StageManager stack unresponsive. Parsek now calls `Vessel.ResumeStaging()` after every Re-Fly load to force the StageManager to re-discover the stack.
- Stable landed/splashed EVA side-branches created during tree commits now auto-seal their rewind slot instead of being promoted to an open Unfinished Flight. This prevents cases where a safe, landed EVA row exposed only Seal while Fly was globally blocked by the active Re-Fly session marker.
- Re-Fly merge tombstones now remove reviewed recording-scoped career consequences from the superseded subtree, so old-branch contracts, science, tech unlocks, facility, funds/rep, and crew rows no longer block retry outcomes or leak into KSP state.
- Rewind and time-jump cutoff recalculations now preserve the committed science recovery cache from the full surviving ledger while keeping the live science module at the cutoff UT, so future science rows are not lost from load recovery after rewinding.
- Normal time-warp exit now recalculates the career ledger at the warp-end UT instead of walking the full future timeline, so resources, contracts, and facilities no longer jump ahead of the player when later committed actions exist.
- Rewind and time-jump cutoff recalculations now rebuild crew reservations from the full committed timeline while keeping funds/science/tech at the cutoff UT, so crew from unrecovered future recordings no longer reappear in the VAB/SPH crew picker after rewinding.
- Timeline now shows Fly/Seal for every STASH-eligible recording, including active-parent breakup slots, so the Re-Fly filter matches the Recordings table.
- Atmospheric Re-Fly recording now waits until the loaded vessel has been unpacked for two consecutive physics frames and the flight scene has been live for at least 0.1 seconds before writing new trajectory points. This prevents first packed/on-rails samples from baking KSP's conic `obt_velocity` frame into a body-fixed atmospheric continuation.
- Re-Fly playback now hides anchor-dependent ghosts during the post-load settle / FloatingOrigin stability window so they no longer teleport against the one-frame origin jump.
- KSC terminal destroyed ghosts spawn an independent KSC audio source at the explosion site that pauses and resumes with the stock Esc menu when the flight-scene `FXMonger` controller isn't available.
- Flight ghost audio now stays paused while the stock Esc menu is open. The pause flag covers per-frame visual/audio updates, explosion one-shots, and zero-power loop sources so engine audio cannot restart on the next ghost update.
- Engine FX/audio recording now treats engines as active only while KSP reports real `finalThrust`, with a throttle/final-thrust power fallback for recorded power. This prevents stale ignited/operational engine modules on zero-throttle or separated debris from recording throttle-up events that make ghost engine loops audible after the engine has stopped.
- Plain Rewind-to-Launch now clears any loaded active Re-Fly marker before replay resumes, preventing stale session suppression from hiding post-rewind ghosts and leaving Watch unavailable for recordings that should become watchable again.
- In-place Re-Fly attempts now record into a separate forked Recording instead of mutating the committed origin in flight (issue #734). Discard removes the fork and leaves the origin untouched; merge takes the normal supersede path.
- Parent-anchored debris ghosts no longer spawn ~19 m downrange of their recorded seed pose, nor slide ~7 m further forward across the first frames after activation. Activation skips the generic relative-start hide window and the activation-settle fallback when body-fixed primary coverage already exists at the activation UT.
- Parent-anchored debris ghosts no longer render with 1-8 s sample gaps when radial debris flies past the parent vessel during a high-velocity breakup. Background sampling now uses the v13 parent-proximity tier table, so close debris gets dense body-fixed primary coverage while non-debris background vessels keep the existing adaptive table.

### Enhancements

- Spawn-action labels are now consistent across the UI: the Tracking Station ghost popup says `Warp to Spawn` (formerly `Materialize`), Real Spawn Control row buttons say `Warp to Spawn` / `Warp to Depart` (formerly `FF-Spawn` / `FF-Depart`), and the bottom-bar button says `Warp to Next Spawn`. Behaviour unchanged.
- Timeline now shows the first visible future entry after the present marker as a live `T-` countdown, matching the Recordings window, while later future rows keep their compact date labels.
- Tracking Station ghost actions now use the same native KSP popup as the flight map-view ghost menu. The popup opens from ghost icon and atmospheric marker clicks, shows compact Name / Recording / End-state status, and the Warp to Spawn button can fast-forward to the endpoint when needed while keeping the stock vessel list in sync.
- The "Merge to Timeline / Discard" tree-recording confirmation dialog now appears while the player is still in flight, before the destination scene loads. Quit-to-Main-Menu shows the dialog too (previously force-auto-merged); stock danger / quit confirmations still run first.
- The Re-Fly merge confirmation dialog now announces auto-seal explicitly when a merge will permanently seal the slot, and lists the player-attributable reason (transmitted science, undocked, docked with another vessel, etc.).

### Internals

- New `[Engine] engine-frame-iter` log line emits a per-second snapshot of every iterated trajectory (id, skip reason, anchor/data/slot flags, end UT) when `ghostRenderTracing` is on. Bypasses the normal phase/detailed-window gates so future ghost-vanish regressions can be pinned to a specific gate.
- Background recorder diagnostics now emit PR0 Re-Fly debris frame telemetry (`frameContract=`, guarded `parentDriftFromRecorded=`, seed source metadata, and active-marker metadata) without changing resolver, playback, or save-format behavior. The seed fallback source is logged as `live-warn-fallback` when recorded/queued parent seed resolution fails.
- New `GhostRenderTrace.EmitActivationDecision` structured phase emit covers the deferred-ghost activation hide/activate split for `RenderInRangeGhost` and `SynchronizeLoadedGhostForWatch`. Gated by `ghostRenderTracing`. See `docs/dev/done/plans/fix-controlled-ghost-init-slide.md` Phase 1.
- New `SceneExitInterceptor` Harmony Prefix on `HighLogic.LoadScene(GameScenes)` (HarmonyPriority.Last). Single chokepoint that catches PauseMenu's `saveAndExit`, PauseMenu's CanRestart no-save, and FlightResultsDialog's KSC/Menu/TS direct LoadScene paths. Decision matrix is pure for unit-testability.
- New `MergeDialog.ShowTreeDialog(tree, labels, preCommitFinalize, postChoice)` overload. Decision-building (`BuildDefaultVesselDecisions`) runs AFTER `preCommitFinalize` so `CanPersistVessel` reads finalized `TerminalStateValue` rather than the live activeTree's null values.
- New `MergeDialog.MergeDiscardRanToCompletion` returns `bool` so the pre-transition wrapper can detect a refused discard (merge-journal-active guard inside `MergeDiscardRanToCompletion`'s deferred branch) and skip the LoadScene re-invoke when the discard did not complete. The 2026-05-17 playtest follow-up deleted the second whole-pending-tree dialog flow, so the original `MergeDiscardOutcome` tri-state collapsed back to a bool.
- `MergeDialog.MergeDiscard` and `MergeDialog.TryDiscardActiveReFlyAttempt` now refuse defensively when `ParsekScenario.ActiveMergeJournal != null`, mirroring `RevertInterceptor.DiscardReFlyHandler`'s long-standing guard. Closes a pre-existing race against the journal finisher.
- New `VesselSpawner.BackfillMaxDistanceAbsoluteOnly` filters to Absolute-frame TrackSection points so the live idle-on-pad fast path doesn't misread RELATIVE-frame `lat/lon/alt` (which are anchor-local Cartesian metres) as body-fixed coordinates.
- `RecordingStore.NextTreeSceneExitCommitSuppressionArmedForTesting` renamed to `IsNextTreeSceneExitCommitSuppressionArmed` - the flag is no longer test-only.
- The deferred post-load merge dialog coroutine (`ParsekScenario.ShowDeferredMergeDialog`) now logs a Warn canary on entry. Triggers indicate the pre-transition prefix missed a flight-exit (mod compat, KSP version drift).
- `Recording.DebrisParentRecordingId` is now part of the current v13 debris schema and continues to propagate through clone, merge, Re-Fly inheritance, split, and background-continuation copy sites. Newly-created debris recordings stamp it to the parent recording id, and auto-merge still rejects mismatched debris/parent contracts.
- The recorder now opens parent-anchored debris Relative sections only while the parent is loaded/unpacked and within the proximity band, records `bodyFixedFrames` as the primary playback surface, and exits Relative through the 550 m hysteresis or when the parent is no longer a valid live anchor.
- `TraceSeparation` instrumentation gained diagnostic fields to distinguish recorder-side, playback-side, and frame-mismatch causes of the post-staging debris forward slide without a code rebuild. Gated by `ghostRenderTracing` plus the 2 s recording/playback windows.
- `TraceSeparation` also logs parent-vs-debris distance both ways at recording and playback time (`FG_ApplyRel` / `BG_ApplyRel` on the recorder, `PositionDebris` via new `TryGetGhostWorldByRecordingId` lookup on playback), so recorder and renderer can be cross-checked on the same window. All callsites gated; production runs pay nothing.
- `TraceSeparation` `PositionDebris` rows gain `interpolatedAnchorLocalDist`, lerping the recorded anchor-local offset vector across the current bracket instead of clamping to the bracketing-before entry. Pure static helper, observability only, gated by `ghostRenderTracing` plus the 2 s playback window.
- Orbit-shape diagnostics added to four log lines so an `Orbiting` classification can be reconciled with the actual orbit geometry: BG on-rails init / atmosphere-skip rows append `ecc periAlt apoAlt inc`; the finalizer's stable-terminal log and per-recording verbose summary carry `orbit[...]` / `termOrbit[...]` blocks. No behavior change.

### Tests

- New `EngineIterTraceTests` pins the engine-iteration trace line format: id truncation, null/empty handling, the compact `[i=N rec=... skip=... aru=... hd=... hs=... endUT=...]` shape, an InvariantCulture guard, and a sink-capture pair that pins the literal `engine-frame-iter` token in the rendered KSP.log message body.
- New `GhostMapEndpointTailTests` coverage for stale endpoint override, in-window checkpoint preservation, TerminalOrbit non-promotion, EndpointTail diagnostics, and visible-bounds precedence. New `OrbitReseedPureTests` cover the body-relative / Z-up transform helpers used by the runtime state-vector wrappers.
- New `GhostRenderTraceTests` cases for the activation-decision phase: hidden-frame field shape, first-visible transition with `hiddenPoseDelta`, detailed-window open at first-visible, `AfterUpdate` raw-UT appends, default-valued `rawPlaybackUT` contract, and the loop-path invariant that all three loop call sites emit `clampFired=false`.
- New `SceneExitInterceptorTests` covering the decision matrix and `SafeWritePersistent` test seam.
- New `RelativeAnchorResolverTests` coverage for structured failure outcomes, same-chain continuation cycle propagation, non-finite relative poses, empty-frame range metadata, and the invariant that small-gap helper failures do not emit a second outer range warning.
- New journal-active-guard tests for `MergeDiscard`, `MergeDiscardRanToCompletion`, and `TryDiscardActiveReFlyAttempt`.
- New `Source/Parsek.Tests/Harness/` resolver-level regression harness (PR 1 of the recording & ghost policies refactor; see `docs/dev/done/plans/recording-and-ghost-policies-refactor-plan.md`). Hashes `RelativeAnchorResolver.TryResolveRecordingPose` outputs as a SHA-256 baseline; ships scenarios 1, 2, 6, 9 which must remain stable across PRs 3a/3b/3c.
- Harness debris baselines (PR 2 of the refactor): scenarios 4, 5, 7 capture today's BROKEN debris composition (anchorRecordingId points at nearest eligible vessel rather than parent recording), plus scenario 10 (non-debris same-chain continuation invariant). 4/5/7 reset in PR 3b once the parent-anchor contract lands; 10 stays stable.
- `RecordingFieldExtensionTests` continue to cover `DebrisParentRecordingId` sparse ConfigNode round-trips and the `IPlaybackTrajectory` bridge under the current v13 schema.
- `FormatVersionTests`, `FormatRoundtripTests`, `TrajectorySidecarBinaryTests`, and `TrajectorySidecarProbeVersionContractTests` now pin v13 as current and verify pre-v13 recordings/sidecars are rejected rather than migrated.
- Debris coverage tests now cover body-fixed primary availability, strict retirement outside authored coverage, Relative seed body-fixed peers, loop-chain fallback gating, Tracking Station body-fixed focus-frame selection, and strict no-clamp guards.
- Background recorder sampling tests now cover the shared `ProximitySamplingCadence` tiers and the 250 m / 500 m / 550 m parent-proximity thresholds for Re-Fly and debris sampling.
- Resolver and sidecar round-trip tests now preserve both `TrackSection.anchorVesselId` and `anchorRecordingId` in v13, which keeps live loop-anchor metadata available while non-loop recorded-anchor resolution still keys on recording id.
- `AnchorDetector.IsRecordingAnchorEligible` now rejects debris recordings as anchor candidates. Debris is parent-owned under the v13 contract, so unrelated recordings can no longer build fragile cross-recording chains through it; debris's own parent selection bypasses this helper.
- Synthetic-injector plumbing for the debris parent-anchor contract (`Source/Parsek.Tests/Generators/RecordingBuilder.cs` + `ScenarioWriter.cs`) now emits v13 recordings/sidecars with `DebrisParentRecordingId` and body-fixed primary frames for the `BoosterDropDebrisPair` showcase.
- New diagnostic helper tests cover invariant vector/quaternion formatting, pending joint-child seed id formatting and exact PID matching, root-pose relative rotation conversion, and the GhostAppearance Relative-section frame-match predicate used to avoid mislabeling flat fallback points.
- Obsolete v11/v12 migration, legacy debris shadow gate, tumbling-parent interpolation gate, and Re-Fly settle suppression tests were deleted with the production paths they covered.
- New `TraceSeparationTests` pins the pure `ComputeLerpAlpha` helper used by the augmented `PositionDebris` playback trace: midpoint / endpoint cases, extrapolation outside the bracket, zero-span / negative-span degeneracy returning `NaN`, and NaN / Infinity input degeneracy returning `NaN`.
- Expanded `TraceSeparationTests` for `InterpolateAnchorLocalOffsetMagnitude`: exact-sample hits, midpoint contract, monotonic growth on outward-moving brackets, degeneracy cases (null / empty / single-frame / NaN), and the malformed-input contract that NaN-UT frames are skipped.
- `BgGrazingPeriapsisInvariantTest` now allows `OrbitalCheckpoint` bridge sections (expected from packed on-rails closes) and only fails on per-frame `Absolute`/`Relative` env-classified sections, so the S16 invariant guard no longer trips on the intended checkpoint-bridge behaviour.
- `FailedActivation_DoesNotEmitEvent` now probes every activatable stock strategy for one whose second `Activate()` returns false and only skips when none can exercise the failed-path event filter, so a re-activatable strategy (e.g. `BailoutGrant`) sorting first no longer silently disables the regression guard.
- The Astronaut Complex, R&D, and Mission Control overlay in-game tests now wait for the building canvas to be destroyed before entering and after closing, so a canvas left mid-teardown by a prior test no longer leaves stacked or empty building windows.
- Follow-up in-game harness fixes keep the test suite aligned with current runtime behaviour: isolated FLIGHT baseline validation unwraps `GAME` save nodes; scene-exit merge/discard canaries expect the pre-transition FLIGHT dialog; Mission Control overlay tests wait for visible contract rows; the circular terminal-orbit canary builds synthetic velocity from the live body transform.

---

## 0.9.1

### Bug Fixes

- Stock committed-future overlay settings now refresh already-open R&D, Astronaut Complex, and Mission Control screens immediately; badges self-destruct when stock destroys or re-parents their row and no longer install their own click handler over stock rows.
- Stock Mission Control and Astronaut Complex committed-action blocks now intercept the stock button handlers before those screens mutate their visible rows/panels, while keeping the lower-level contract/roster guards for modded callers.
- An orphaned chain predecessor (same vessel pid, contiguous boundary, missing `ChainId`) is grafted back as the chain's `[0]` entry on load and re-saved, restoring the seamless ghost handoff so the next stage no longer respawns engine FX/audio at the chain boundary.
- Unowned science subjects from stock transmission and vessel recovery now enter the ledger immediately, so Parsek no longer patches the science pool back down before those rewards are committed.
- Re-Fly temp quicksaves now force the selected real vessel's `CTRLSTATE/mainThrottle`, `CTRLSTATE/wheelThrottle`, and persisted engine-module throttle fields to `0` before KSP loads it, so the player never spawns into a Re-Fly attempt with recorded throttle input already open.
- The Re-Fly merge confirmation dialog's `Discard` button now abandons only the active Re-Fly attempt instead of purging the whole mission tree.
- Discarding an in-place Re-Fly attempt now restores a captured copy of the original recording
  instead of trimming and saving the live attempt over it, since the attempt can mutate the original
  before Discard runs. Discard also prunes the abandoned attempt's branch points and rewind points;
  active Re-Fly saves carry the duplicate until the session ends. Follow-up #734 tracks a
  forked-attempt design.
- The Re-Fly revert dialog's `Discard Re-Fly` button now returns to the origin rewind point without letting the outgoing flight scene or the loaded origin save's active-tree restore path create a pending merge tree. Discarding a Re-Fly resets the state to before the Re-Fly attempt, shows no KSC merge dialog, and leaves the STASH slot available to try later.
- Discarding a Re-Fly attempt no longer loses the mission tree's auto-generated Debris/Crew subgroups when load/save pruning runs during the active session. Group hierarchy pruning now defers while a valid Re-Fly marker is loaded, and the discard restore path repairs preserved mission/debris/crew group metadata before reattaching the sanitized tree without flattening existing custom parentage.
- Re-entering a spawned Re-Fly vessel no longer lets load-time cleanup treat the detached mission
  tree as missing while it waits in the pending merge slot: orphan detection and group pruning now
  include pending-tree recordings, so a deferred merge dialog cannot erase valid supersede rows or
  prune mission/debris groups.
- Fast Forward and Real Spawn Control instant time jumps now recalculate the career ledger immediately after the clock changes, matching normal time-warp exit. Funds, science, reputation, contracts, and facilities no longer stay at pre-jump values until another trigger fires.
- STASH/Re-Fly retry safety now closes slots only when the player credited science on the vessel
  during the recording (crew/EVA report, surface sample, transmit, recover). Automatic career
  consequences (milestones, funds/rep, contracts, kerbal events) and KSC-scene decisions (tech,
  hires, upgrades, build cost) no longer seal a retryable destroyed or non-boarded-EVA slot or block
  manual Stash.
- Re-Flying a vessel and concluding on merge now auto-seals the slot when the player reaches a
  stable terminal (orbiting, landed, recovered, docked, boarded and so on), authors a structural
  branch point, hits a downstream rewind point, or records a retry-blocking action. Destroyed
  vessels and unboarded EVA kerbals stay re-flyable otherwise, and routine part actions do not seal.
- Re-Fly merge defaults no longer destroy the spawn snapshot for materializable parent-chain terminal tips that are outside the suppressed Re-Fly closure. A trimmed Kerbal X upper-stage recording that reaches a stable terminal orbit now keeps its snapshot for later rewind respawn; if the source vessel already exists at merge time it is adopted as already spawned instead of duplicated, while explicitly suppressed or non-spawnable parent-chain tips still default ghost-only.
- Terminal orbit ghosts no longer disappear from the map and enter a spawn-death retry loop when the propagated orbit is unsafe. Map presence stays visible while real-vessel spawn is deferred or refused with a clear log.
- Booster ghosts finalized by a forced Space Center exit no longer freeze mid-air or explode at the
  flight-exit point after Rewind / Re-Fly Watch: their predicted orbit tail past the last
  atmospheric section is now preserved through merge, sidecar sync, optimizer splits and tail
  trimming, and playback switches to orbit propagation past the last sample so the ghost rides its
  predicted impact arc to destruction.
- Watch-protected sibling debris no longer stays full-fidelity once it enters a predicted orbit
  tail. Destroyed predicted tails now bridge the gap from the last sample and ease into the
  propagated orbit instead of freezing, teleporting or popping, without the earlier 35-40 m seam
  drift. Normal distance LOD and warp hiding apply again, and Watch exits instead of following a
  ghost past the 300 km boundary.
- Merge dialog teardown now clears the `ParsekMergeDialog` input lock even when the popup is dismissed outside the Merge/Discard button callbacks. The dialog hooks popup dismissal, exposes a safe cleanup helper, and the Space Center exit canaries use that helper so assertion failures cannot leave KSP input-locked.
- Running the in-game test runner (Ctrl+Shift+T) in a save with committed recordings no longer wipes
  them from memory or mutates them via the optimizer: the optimizer smoke test now snapshots and
  restores around its fixture, refuses to run with live recordings present, and cleans up its
  sidecar files. A new guard hard-fails any test reset that would delete live save data in play
  mode.
- Reverting a flight to launch and re-flying the same craft no longer charges the rollout cost
  twice: the ledger kept the original rollout across the revert and added a near-duplicate. A
  near-duplicate rollout for the same vessel, site and cost within 60 game-seconds is now dropped,
  and a load-time repair collapses existing duplicates so corrupted saves heal automatically.
- Parent and ancestor groups in the Recordings table now surface the legacy `R` rewind button when any descendant recording owns a launch rewind save, instead of checking only the group's earliest non-debris "main" recording. Forward still targets the main future launch row, but rewind scans descendants by launch-rewind ownership so manual folders above a mission group expose the same rewind affordance as the mission itself.
- Mission group rows and nested recording blocks now keep their launch `R` / `FF` temporal affordance even when the rewind-save owner is also an open Unfinished Flight/STASH row. The individual recording row still routes to Re-Fly/Seal, while parent groups and subgroup blocks can still rewind the mission or block to launch.
- Watched ghosts for recordings that were recovered after landing now use the same surface-terminal terrain clearance as landed ghosts at endpoint hold, preventing recovered-on-ground probes from disappearing into shifted procedural terrain. New surface-stationary recording tails now persist `recordedGroundClearance` the same way surface-mobile sections do; older recordings still rely on the endpoint-hold clamp once playback reaches their final point.
- Landing ghosts now lift smoothly onto shifted procedural terrain during the final descent, eliminating the last-second pop when endpoint hold begins.
- Recording sidecar files are no longer wiped from disk when the scenario file lost its
  recording-tree metadata: orphan cleanup now refuses to delete when the scenario knows zero
  recordings but sidecars remain, preserving recovery from quicksave.sfs or a backup. Saving also
  warns when writing zero recording trees over stranded sidecars.
- Sealing an Unfinished Flight slot now persists immediately before destructive cleanup, and skips rewind-point file deletion if that save fails, so Rewind-to-Launch or quickload can no longer un-seal a slot whose quicksave file was already deleted. Load-time recovery also cleans persistent missing-file RPs while leaving active/session-provisional RPs untouched.
- The Recordings table now has separate Rewind and Re-Fly columns with matching default window widths. Rewind/Forward stays in the Rewind column, while Fly/Seal and stable-row Stash/Seal live under Re-Fly, so stable leaves can now be stashed or sealed directly without hiding Rewind-to-Launch.
- STASH no longer allows manual Stash on `Recovered`, `Docked`, or `Boarded` recordings. Those outcomes imply career recovery, vessel merge/absorption, or crew transfer into another world object, so existing stashed slots with those terminals now close on the next membership/reaper pass instead of remaining re-flyable.
- Re-Fly merges from STASH now auto-seal the chosen slot when the player reaches a stable terminal,
  since the merge concludes the attempt; recovered, docked, boarded, downstream structural
  interaction or credited science also close it. Destroyed vessels and unboarded EVA kerbals stay
  re-flyable when their ledger effects are only automatic consequences, KSC-scene decisions or the
  kerbal-death carve-out.
- Auto-included STASH rows now use the same retry-blocking recording-action safety gate as manual Stash and merge finalization. A crashed vessel or stranded EVA that already credited science via Crew Report / EVA Report / Surface Sample / Transmit / Recover no longer remains re-flyable; automatic milestone/funds/rep/contract/kerbal consequence rows, KSC-scene player decisions, and bundled kerbal-death reputation penalties stay retryable.
- Silenced a spurious ERROR log on in-place Re-Fly continuation merges where the v0.9 terminalKind fallback already handles the case.
- Ghost trajectory rendering: Upper-stage ghosts now stay aligned through stage separation and optimizer-created chain boundaries during Re-Fly and Watch mode. Relative anchors can continue through same-chain successor recordings instead of hiding or jumping when the original anchor segment ends.
- Watch playback now bridges adjacent absolute section frames at separation boundaries, so a parent ghost does not freeze on a stale pre-boundary sample and then jump when the next absolute section activates.
- Watch and loop PointInterp playback now stay on the historical linear section-frame path; smoothing-spline and velocity-Hermite render experiments from the Re-Fly stabilization work are no longer applied to normal ghost playback.
- The camera pre-cull ghost reapply pass is now limited to active Re-Fly display-aligned ghosts, so Watch cameras no longer frame a LateUpdate ghost pose and then render a second pre-cull-adjusted Watch pose.
- Watch-mode sibling ghosts no longer strobe between full and reduced renderer fidelity when their distance hovers around the 2.3 km physics-bubble boundary. Flight rendering now uses a narrow Physics/Visual hysteresis band, entering Visual at 2300 m but restoring Physics fidelity only once the ghost is clearly back inside 2200 m.
- The `Ghost render tracing` diagnostics toggle now persists across save and scene reloads, so enabling it in-game keeps `[GhostRenderTrace]` active for the next Watch/Re-Fly run.
- Normal real-vessel recording now treats playback ghosts as visual-only unless an active Re-Fly marker is present. Ghost recording-anchor candidates are not scanned or recorded during ordinary gameplay, while Re-Fly sessions keep the v11 recording-id anchor path.
- Background structural-event snapshots now preserve the active Relative frame contract. Debris recordings that are relative-anchored during booster separation convert structural-event samples to anchor-local offsets and write their body-fixed primary frames, instead of injecting raw lat/lon/alt points into Relative sections and causing Watch-mode debris jumps.
- Flat-fallback sidecars for Relative-section recordings now write a body-fixed-primary `POINT` view while preserving safe flat point tails and top-level predicted `OrbitSegment` tails. Older non-section-authoritative sidecars with mixed Relative local offsets and Absolute lat/lon/alt points are healed on load, and absolute-anchor resolution can fall back to safe flat coverage when a section's declared end extends past its local frame payload.
- Watch/Re-Fly Relative playback now filters isolated one-sample local-offset spikes before resolving the anchor. If one Relative sample jumps far from both neighbours while those neighbours agree, playback interpolates that local offset from its neighbours and logs the correction, preventing a single bad anchor-pose sample from jerking or hiding an otherwise smooth booster ghost.
- Fresh Watch ghosts now keep their visual hidden for at least two rendered frames while already
  positioning, with longer hidden windows for Relative-section starts and short Absolute primer
  runs. This masks the construction / origin-settle pop at post-Re-Fly booster, probe and debris
  separations without changing the recorded path or later Watch frames.
- Re-Fly-created recording samples no longer subtract the frozen display-alignment offset before being written. The display offset is render-only: it shifts old ghosts to line up with the live attempt, while the live vessel samples are already in KSP world/body coordinates. Subtracting it pushed post-merge Watch probe/booster recordings about one display offset behind their old upper-stage sibling at separation.
- Active Re-Fly ghost alignment now initializes from the selected slot's root part, can apply the one-shot part pin before the ghost's first visible activation, feeds that pin into the frozen display offset without directly translating the rendered transform, and smooths display-aligned render frames between physics-tick targets without blending across large world-frame discontinuities.
- Active Re-Fly display alignment keeps the frozen body-fixed offset path only. The recorded-path de-bob and unsafe atmospheric spline experiments were rolled back after playtests showed unstable corrections and sparse ascent loop jumps.
- Active Re-Fly recorded-path trend smoothing now also covers exo absolute sections, rejects high-residual sparse windows, and falls back to a bounded quadratic fit for sparse ballistic arcs where the linear model is too curved.
- Active Re-Fly ghost rendering now suppresses anchor-correction epsilon, co-bubble overlap blending, and smoothing splines whenever frozen display alignment is active, avoiding double translations at separation and optimizer boundaries. Orbit-only OrbitalCheckpoint sections and checkpoint-backed endpoints use their checkpoint orbit instead of stale point fallback.
- Re-Fly ghosts now reapply only the latest flight-view transform in each render frame and interpolate duplicate-UT render frames. During near-root Re-Fly initialization, render interpolation uses the selected-root-relative frame so KSP origin settling does not draw a back-and-forth ghost path.
- Controlled child recordings created during Re-Fly separations now seed their first trajectory point from the live root part when the coalescer seed is stale, so merged continuations start at the separation point instead of behind the stage.
- Recordings now sample at higher fidelity for one max-sample interval after boundary events and
  while split vessels are within 200 m. During active Re-Fly, same-tree recordings also sample
  faster near sibling vessels: the minimum interval within 250 m, half cadence at 250-500 m, normal
  adaptive sampling beyond. Section close logs report trajectory gap sizes.
- Ghost engine audio now batches simultaneous replayed engine events before enforcing the per-ghost loop-source cap, preventing same-frame Play/Stop churn during stage separation from producing audible crackles.
- In-place Re-Fly merges now use the same STASH safety decision as fresh provisional merges: chosen stable continuations auto-seal, terminal-failure continuations remain open unless safety-closed, and session-provisional RP cleanup still runs after marker clear.
- In-place Re-Fly chain merges now accept v11 section-authoritative chain tips whose flat `Points` list is empty but `TrackSections` or checkpoint payloads contain the playable trajectory, so optimizer-split continuations no longer fail the supersede invariant and leave the Re-Fly marker active.
- A vessel that was incorrectly stamped `Destroyed` mid-flight by a transient finalizer fallback (e.g. during stage decouple) no longer remains stuck as Destroyed in STASH after the player rewinds and resumes flying it. Fresh split recordings with a nearby section-aware absolute surface point now reject the bogus sub-surface live-orbit fallback before it can poison merge sealing or Rewind buttons.
- The Esc-menu Revert to Launch button is no longer grayed out during an active Re-Fly. The loaded rewind-point quicksave is mid-flight so KSP correctly disables the button, but Parsek's interceptor (Retry / Discard Re-Fly / Cancel dialog) was unreachable as a result. While a Re-Fly session marker is active the button is force-enabled so clicking it routes into the Parsek dialog; on marker clear the engine's natural state is restored.
- Retrying a Re-Fly no longer lets the quickload-discard heuristic purge the active rewind point quicksave and pending tree before the retry finishes loading, so a follow-up Discard Re-Fly still finds the RP file it needs.
- The Recordings table Rewind column was narrowed to 60 px and its buttons relabelled `R` (rewind) and `FF` (forward), with the freed 15 px handed to the Re-Fly column so Fly/Seal/Stash labels read more comfortably. Total table width is unchanged.
- Stock retractable ladders no longer render extended in the ghost when the recorded vessel had them stowed, and ladders that start extended are now seeded from KSP's `StateName` field so the first-spawn stow baseline does not incorrectly leave them retracted. Solar panels, gear, animation groups, animate-generic, and aero/control-surface deployables get the same first-spawn stow baseline.
- Re-flying an upper stage no longer hides the previous lower stage (or any other side-off vessel from the original separation) while the re-fly is in progress. The session-suppressed subtree closure now only walks same-PID linear continuations of the recording being re-flown; side-off branches keep playing as ghosts and showing on the map view, and only get superseded when the new flight produces its own side-offs at a comparable staging event.
- Re-fly chain extension now appends supersede relations from the slot's prior effective tip instead
  of star-shaped relations from the origin, so a second re-fly becomes the effective slot recording
  instead of being hidden behind the first. Legacy star-shaped data is tolerated, and a restored
  origin that is no longer the tip uses the fresh-provisional path to avoid a supersede cycle.
- Re-fly supersede relations now suppress old recordings across the remaining raw-index playback materialization paths. Flight ghost flags, deferred spawn queues, held ghost retries, spawn-death checks, Tracking Station spawn handoffs, and the Tracking Station action panel share a relation-superseded recording-id set, so a destroyed old booster recording no longer replays or materializes after a successful re-flight supersedes it.
- Re-Fly doubled-vessel suppression now prefers the active marker's tree when both stale committed and pending post-load trees contain the active recording id, preventing the PendingTree load window from choosing old topology and creating a real `Ghost: <name>` vessel beside the active re-flight.
- STASH Stash-button eligibility now caches recording-scoped world-action safety verdicts across unchanged ledger, recording-store, and supersede versions, so the Recordings table no longer rebuilds lineage sets and scans the ledger on every row render.
- Re-Fly chain-root recordings keep their recorded-start ghost mesh after scene-exit finalization. Terminal vessel snapshots still update spawn state, but no longer overwrite an existing `GhostVisualSnapshot`; the recording's `ghostSnapshotMode` is also recomputed immediately, so `_ghost.craft` stays distinct and timeline playback does not fall back to the green sphere for the root vessel after breakup-heavy re-flights.
- Runtime engine polling now applies the same zero-throttle idle-engine guard as recording-start seeding: `EngineIgnited(0)` transitions are skipped instead of being persisted as flame/audio starts. This prevents probe boosters that unpack after an on-rails synthetic tail from replaying a spurious Mainsail ignition in Watch.
- Stale empty auto-group hierarchy entries are pruned from load/save/wipe paths using display-effective recording groups, so old launch groups like `Kerbal X (2) / Debris -> Kerbal X (2)` no longer persist or render as zero-recording groups after their recordings are gone or superseded.
- Fully orphaned supersede rows whose old and new recording ids are both missing are removed during load-time sweep, while one-sided orphan rows are still retained with a warning so they can continue suppressing an old recording when only the new endpoint is missing.
- Watch mode no longer auto-exits during time warp when the cached cutoff distance is stale across a FloatingOrigin/Krakensbane frame seam. A 3-frame debounce now requires the cached distance to stay over the cutoff for several consecutive frames before the camera detaches, suppressing single-frame false positives while keeping real cutoff crossings within ~50 ms.
- Watching ghost A, switching to ghost B, then switching back to A no longer drops the camera at a surprising side angle. Explicit W->W switches now re-apply the captured (pitch, hdg) directly relative to the destination ghost's transform, instead of preserving a world-space camera direction that goes stale while the source ghost continues rotating; chain auto-transfers between segments still preserve the world direction because that handoff happens within a single frame.
- A multi-stage launch where both halves crash after staging now lists both halves in Unfinished Flights instead of only the new sibling. The original recording that kept its PID across a side-off split is now recognised as the effective leaf for its own vessel and gets its terminal state assigned during finalization.
- Parent vessels that survive a tree-branching separation and crash later now keep their Re-Fly button when the split rewind point already captured them as a controllable slot.
- Follow-up for destroyed staged flights: a `Destroyed` finalizer cache can now repair a stale `SubOrbital` terminal stamped on an effective leaf when the cached destruction is not in the future, and a downstream crash/debris BranchPoint with no Rewind Point of its own no longer suppresses an already-destroyed slot from Unfinished Flights.
- Active recorder leaves whose vessel explodes mid-flight now finalize as Destroyed even when KSP
  still returns the lazily-destroying vessel during the same-frame tree finalization; the override
  logs the old and new terminal states. The separate future-UT Orbiting cache anomaly is tracked in
  the todo doc.
- PR #572 follow-up restored recordings now bypass scene-exit cache/finalizer terminal mutation when their live vessel is missing, not just the final Landed/Splashed inference branch, so a committed-tree repair cannot be overwritten by stale scene-exit finalization data. Active leaf recordings are no longer sent through the active non-leaf ensure pass a second time after their restored-record guard has been consumed.
- A splashed booster recording no longer regresses to `SubOrbital` in STASH after a Re-Fly. When an optimizer split nulls the original half's terminal state and a Re-Fly strips the chain successor that held the real terminal data, the next scene-exit no longer fabricates a `SubOrbital` from the single ascending start-point that survives the quickload-resume tree trim - the trajectory inference is now skipped when the surviving payload would only support the SubOrbital fallback default.
- Launch row now keeps its Rewind-to-launch ("R") button even when a sibling chain segment (the destroyed continuation under a staging BranchPoint) qualifies as an Unfinished Flight. Pre-fix the row dropped both R and Rewind-to-Staging, leaving the player no way to rewind the mission to the pad; the suppression check now only applies to the row that is itself the unfinished flight.
- Re-Fly quickload-resume now refreshes the pending trim scope after the session marker is written, so async onFlightReady Re-Fly loads cannot consume the pre-marker `TreeWide` fallback and tree-trim sibling side-off recordings into one-point stubs. This keeps sibling continued recordings restored from the committed tree intact during in-place Re-Fly loads.
- Optimizer-created continuation segments now seed engine/RCS and reversible visual state at split
  boundaries, so running engines, active RCS, deployed ladders, gear, cargo bays, lights, heat
  animations and parachutes survive chain handoffs, without reintroducing the idle-plume artifact.
  Chains split before this fix must be re-recorded or re-split to gain the seed events.
- Watch-mode auto-follow across chain segments now preserves the current camera mode instead of re-deriving Free vs. Horizon-locked from the new segment's altitude, and suppresses per-frame automatic mode re-derivation for that transferred watch session. This prevents hard camera basis flips when a chain handoff happens near an atmosphere boundary.
- Watch-mode auto-follow across chain segments now also preserves the current camera angle (pitch/heading) by re-applying the user's last camPitch/camHdg directly relative to the next ghost's horizon proxy. Pre-fix the captured world-orbit-direction was derived from KSP's body-relative-upright pivot frame instead of the horizon proxy, so chain handoffs jumped the camera to surprising side angles even when the segment boundary was continuous in body / position / velocity.
- RecordingOptimizer split predicate redesigned: passive Atmospheric/Approach to Exo crossings
  (engine-off ascents, coasting reentries) split again so each phase has its own loop toggle, while
  eccentric atmosphere-grazing recordings no longer fragment per pass (sections under 120 s
  bracketed by the same class collapse). Bookkeeping seams carry a flag that never splits; recording
  format v7 -> v8.
- `RecordingOptimizer` now treats brief Atmospheric/Approach runs bracketed by surface sections as landing grazes, so touchdown bounce/parachute/touchdown sequences no longer split into adjacent surface recordings.
- `#597` Duplicate time-warp checkpoint events are now ignored before they repeat background checkpoint work, keeping warp-event handling quieter and cheaper with no player-visible behaviour change.
- Background-recorded peer vessels now receive structural-event snapshot points at the same dock / undock / EVA / joint-break UT as the focused recorder, so independently recorded halves of the same structural event no longer fall back to one-tick interpolated anchor alignment. Parent split closure trims deferred post-branch samples and flushes the active background `TrackSection` before dropping loaded state, keeping flagged boundary frames visible to section-based anchor paths.
- Phase 9 child-seed structural-event flags now mirror parent branch-point snapshots at exact branch UTs, so coalescer-created child recordings use the same anchor fast path as the parent.
- Anchor propagation now avoids kraken-classified raw boundary samples when Phase 8 outlier flags are available, selecting a clean same-section frame instead of computing correction from a rejected spike.
- Outlier rejection no longer treats sparse high-speed ascent/coast samples as bubble-radius teleports merely because the vessel travelled more than 2.5 km between multi-second samples. Cached `.pann` annotations recompute so previously persisted false-positive outlier flags are discarded on load.
- A recording's end-of-playback real-vessel spawn no longer aborts when the snapshot's original kerbals are merely Missing in the roster (e.g. a previously KSC-spawned vessel for the same recording was stripped by a plain Rewind, or a prior session left them Missing). The post-#609 carve-out for Reserved+Missing crew now also covers Unreserved+Missing - both shapes are rescued to Available before `ProtoVessel.Load` and only StrictlyDead permanently blocks the spawn.
- Re-Fly recording anchor: during an active Re-Fly, the re-flown recording anchors every other ghost
  in its tree, each placed at its recorded offset from that recording applied to the live vessel's
  current position, recomputed every frame. The upper stage ghost thus stays at the correct offset
  even as the re-fly diverges, across all ghost positioning paths and distance/LOD/watch decisions.
- Ghosts in the active Re-Fly tree no longer briefly appear at the unanchored recorded position for
  a few frames after the Re-Fly load: activation now waits until the anchor offset has resolved
  once. Tree-foreign ghosts and the no-snapshot continuation path activate immediately, and a
  transient miss after a ghost is visible does not flicker it.
- The captured pre-Re-Fly anchor trajectory snapshot now survives F5 quicksave / F9 quickload during
  an active Re-Fly; it was in-memory only, so a quickload broke the relative position of every other
  ghost in the tree. It is saved with the recording and dropped on session end (merge, retry,
  discard or load-time sweep), so the extra data is bounded to active sessions.
- A chain successor segment already past its effective end at first spawn no longer briefly flashes
  at its recorded start before cleanup destroys it, most visible as a post-destruction booster
  segment rendering for about 6 frames in Watch. The spawn is now skipped with the same predicate
  cleanup uses, and the playback-completed event still fires for its consumers.
- The focused ghost in a brief Relative section anchored on a vessel that no longer exists (e.g. a
  just-decoupled or recovered booster in Watch playback) now uses its body-fixed frames instead of
  the live-anchor path, so it no longer briefly mispositions at separation moments. The fallback
  logs a new no-live-anchor reason.
- Re-Fly anchor on optimizer-split chains: when the re-flown recording is part of a chain, the
  per-frame anchor sampler now continues into the chain successors' recorded path instead of
  clamping at the split time, which placed a ghost spawning in the next segment about 1.5 km off.
  The walk stays inside the active tree and the same chain branch.

### Log Hygiene

- Stock committed-future overlays now use KSP's stock alarm icon, logging once and falling back to a tinted square only if that stock texture lookup fails, and coalesce already-live future-hire suppression diagnostics into a rate-limited count.
- Collapsed `TreeDestruction.AreAllLeavesTerminal` per-leaf verbose diagnostics into one counted summary per call, downgraded the routine `Extrapolator` NullSolver patched-conic fallback from WARN to verbose, and corrected non-NullSolver snapshot-failure WARN text to say the live-orbit fallback is skipped.
- Three more bulk-enumeration verbose lines now emit one aggregated summary instead of one line per
  recording: the optimizer's boring-tail skip reasons during the bulk pass, the KSC per-recording
  eligibility list (now a looping / terminal / ineligible breakdown), and the scenario load
  summary's status walk (now future / in-progress / past counts). Removes ~700 lines per load on
  large saves; direct calls still log per item.
- New `[PlaybackTrace]` per-frame log line for the 5 seconds after each structural separation event
  during ghost playback (on by default, no toggle). It reports the ghost world position, the active
  TrackSection and the distance and speed since the previous frame, and stays silent during cruise.
  Meant for diagnosing visual wobble or jitter at separation from one log file.

### Enhancements

- Added stock committed-future overlays and duplicate-action click-blocks for R&D, Astronaut Complex, and Mission Control, with settings to control the markers and blocking behavior.
- Unfinished Flights now includes post-upgrade stable leaves: controllable non-focus Rewind Point children that end `Orbiting` or `SubOrbital`, plus stranded EVA kerbals with non-boarded terminal states. New rows offer `Fly` and explicit `Seal` actions; legacy orbiting/suborbital rows without a focused-slot signal stay forward-only, while stranded EVA rows remain retroactive.
- Spawnable stable terminal Rewind Point leaves (Landed, Splashed, Orbiting, SubOrbital) still
  backed by an RP can now be Stashed from the Recordings table. Stashed slots appear under
  Unfinished Flights with Fly and Seal actions without changing merge state; recovered, docked,
  boarded, downstream-interacting and retry-blocking outcomes stay closed, and a confirmed stable
  Re-Fly auto-seals the chosen slot.
- Timeline Unfinished Flight rows now show `Fly` and `Seal` directly at the separation point, with shorter `Unfinished Flight: <vessel>` row text. Timeline now has a dedicated `Re-Fly` filter for those `Fly` / `Seal` rows, separate from the existing `Rewind/FF` filter. `Stash` remains a Recordings-table management action only.
- The per-mission virtual group listing Unfinished Flights is now displayed as `STASH` (was
  `Unfinished Flights`) in the recordings table; the all-caps label marks it as a system-controlled
  group and pairs with the Stash / Seal / Fly row actions. Internal names and descriptive prose are
  unchanged, and the system-group rules (no rename, no hide, no manual drag-in) follow the new
  label.
- Re-Fly UI strings tightened. The Seal confirmation body is one short paragraph instead of four
  bullets, Discard Re-fly no longer mentions internal terms and points to `STASH`, and the STASH
  drag-reject toast names STASH. Re-Fly casing is normalised (`Re-Fly` as the noun, `re-fly` as the
  verb) and the `re-flight attempt` noun form is dropped.
- Revert-during-Re-Fly confirmation body now uses one short line per button: Retry restarts from the split moment in FLIGHT, Discard restores the rewind-point save and returns to Space Center or VAB/SPH, and Continue closes the dialog.
- Confirmation dialog titles aligned with the `Confirm <Verb> <Object>` template: `Confirm Re-Fly`,
  `Confirm Seal Unfinished Flight` and `Confirm Merge to Timeline`. The `Parsek - ` prefix is
  dropped from the Action Blocked popup but kept on top-level windows. Warning emphasis is
  normalised to `This cannot be undone.`, and each dialog still flags irreversibility once.
- Test Runner window title bar now uses the same enlarged font + vertical padding as the rest of the Parsek windows (regression: the Test Runner built its own opaque window style and skipped the title-bar enhancement that the main UI applied separately). The enhancement now lives inside the shared `BuildOpaqueWindowStyleFromSource` builder so every caller gets the same title bar automatically.
- Tracking Station ghost-actions popup title is now `Parsek - Ghost Actions` (was `Parsek Ghost`) so it matches the `Parsek - <name>` format used by every other top-level Parsek window.
- Settings Diagnostics now splits rewind-point disk usage into live crashed, stable, and sealed-pending RP counts so stable-leaf cleanup pressure is visible without reading the save file.

### Tests

- Added in-game runtime coverage for the resource top bar and stock committed-future overlays on R&D, Astronaut Complex, and Mission Control, including a 2-cycle open/close despawn-leak test on each of the three screens.
- Fixed the `AtomicMarkerWrite_InPlaceContinuation_ExceptionDoesNotRemoveOrigin` xUnit flake by giving the shared `"Sequential"` test collection a real `CollectionDefinition` with cross-collection parallelization disabled. The failure was a test-harness race against shared `RecordingStore`/scenario static state, not a filesystem rename issue.
- Fixed five flaky in-game tests that failed for harness reasons, not code regressions: four
  ghost-retire tests whose loop interval was clamped to the minimum cycle and so took the wrong
  path, a variant whose harness ghost had no renderers, and a rewind canary that raced the
  post-commit auto-restore of the committed tree.
- Removed two redundant `"WARNING:"` payload prefixes from `TimeJumpManager`'s atmospheric warnings; `ParsekLog.Warn` already emits the `[Parsek][WARN][TimeJump]` prefix, and the live `KSP.log` validation rule `WRN-001` now stays clean across time-jump sessions.
- Added headless and in-game tests guarding the invariant that on-rails background vessels emit no
  env-classified per-frame TrackSections, so an eccentric orbit grazing atmosphere across many
  periapsis passes cannot drive the optimizer into an unbounded chain split; packed/on-rails closes
  may emit orbit-only checkpoint sections. Code comments and `.claude/CLAUDE.md` / `AGENTS.md`
  document the gate.
- Added headless coverage for re-fly invocation linearization: `ReFlySessionMarker.SupersedeTargetId` round-trips and weak validation, pending-tree marker targets survive load-time validation, `AtomicMarkerWrite` prior-tip stamping on fresh-provisional and in-place branches, root-override session-closure caching, linear append relations, and the legacy star plus new linear hybrid supersede graph.
- Added `ReFlyChainRootGhostSnapshotTests.ReFlyBreakupRoot_SceneExitFinalizerPreservesGhostSnapshotAcrossRoundTrip` and the in-game `ReFlyRootFinalization_PreservesRecordedStartGhostMesh` guard to pin the breakup-root ghost sidecar round-trip and live PartLoader-backed mesh build against the no-`PART` ghost fallback.
- Added headless and in-game coverage for stable-leaf Unfinished Flights: slot persistence and
  membership, origin-only slot resolution, stranded EVA inclusion, debris exclusion, Seal
  persistence, reap behavior and popup buttons, RP reap eligibility, original tree commit promotion,
  merge classification, preflight slot-lookup abort without merge mutations, and in-place STASH
  safety.
- Added headless and in-game coverage for the Stash affordance: slot persistence/defaults, stashed stable-leaf membership, route resolution, unsafe recovered/docked/boarded terminal rejection, non-mutating handler behavior, stashed-slot reap blocking, and the synthetic runtime fixture's Stash-to-Seal cleanup path.
- Added headless coverage that STASH world-action safety cache entries invalidate on ledger mutations and supersede-lineage mutations, and that auto-included crashed/stranded rows close only on retry-blocking recording-linked actions while automatic consequence rows and tombstoneable kerbal-death effects remain retryable.
- Added tests for the persistence-based optimizer split predicate (unit, integration through the
  optimization pass, serialization round-trips with a binary-codec positional-desync guard, and an
  in-game smoke test of the ascent + reentry chain and eccentric-grazing suppression). They pin each
  short-circuit, the collapse-walk over environment runs, the strict cumulative boundary, the
  edge-of-recording fall-through and its seam override, and the logging.
- Added headless coverage for outlier-aware anchor boundary selection, structural boundary-frame flushing and deferred-tail trimming on background parent splits, and the synthetic `pipeline-outlier-kraken` inject fixture, including a guard that the fixture rejects the intended bubble-radius samples without tripping the cluster warning.

### Internals

- Began the ghost-anchor recording-chain rearchitecture with v11 schema, recording-id anchor selection, chain-resolved non-loop Relative playback, same-tree DAG-order anchor fencing, frozen pre-Re-Fly anchor replay, and review hardening for split-window anchors, sectionless v6+ fail-closed handling, v11 boundary shadow fallback, and Re-Fly alignment invalidation.
- Added Re-Fly display-alignment diagnostics that log capture-time live/recorded positions, section/frame timing, velocity mismatch, implied time offset, and rate-limited projected offsets.
- Added disabled-by-default GhostRenderTrace diagnostics for ghost render decisions across Update, LateUpdate, camera pre-cull, terrain clamp, Re-Fly alignment, and relative-anchor resolver paths, with a diagnostics toggle for targeted log captures.
- Downgraded a benign in-place Re-Fly marker-rebuild warning from WARN to VERBOSE.
- Hardened `UnfinishedFlightClassifier.HasStashedResolvedSlot` to reject slots that are both stashed and sealed.
- Continued refactor-4 (Pass 4) with a behavior-neutral `LedgerOrchestrator` extraction for vessel recovery-funds pairing and rollout cost/adoption helpers. Existing orchestrator wrappers, constants, log tags/text, dedup formats, KSC sequence allocation, and build-cost residual emission stay in place while the moved logic lives in focused helper classes.
- Continued refactor-4 (Pass 3) with a behavior-neutral `PostWalkActionReconciler` extraction: post-walk reconciliation classification, live-coverage filtering, event matching, coalesced aggregation, comparison, and dump diagnostics now live behind unchanged `LedgerOrchestrator` wrappers while shared commit-window helpers and de-duplication state stay in `LedgerOrchestrator`.
- Continued refactor-4 (Pass 2) with a behavior-neutral `RecordingSidecarStore` save-path extraction: save-side path resolution, sidecar epoch bump/rollback, staged authoritative sidecar writes, readable mirror reconciliation, and `FilesDirty` clearing now live behind `RecordingStore` wrappers while load-path hydration stays in `RecordingStore`.
- Continued refactor-4 (Pass 2) with a behavior-neutral `RecordingSidecarStore` load-path extraction: trajectory probe/id/epoch validation, sidecar load-failure marking, post-hydration loop and endpoint repairs, terminal-orbit backfill, and snapshot fallback policy now live behind `RecordingStore` wrappers while codecs stay in their existing owners.
- Continued refactor-4 (Pass 2) with a behavior-neutral `TrajectoryTextSidecarCodec` extraction: text trajectory ConfigNode serialization, deserialization, section-authoritative helpers, and flat/section fallback repair now live behind unchanged `RecordingStore` wrappers.
- Continued refactor-4 (Pass 2) with a behavior-neutral `RecordingManifestCodec` extraction: crew end states plus resource, inventory, and crew manifests now live behind unchanged `RecordingStore` wrappers.
- Continued refactor-4 (Pass 2) with a behavior-neutral `RecordingTreeRecordCodec` extraction: per-record `.sfs` ConfigNode field serialization now lives behind unchanged `RecordingTree` wrappers while endpoint backfill, whole-tree save/load order, branch-point serialization, and caller migration stay outside this slice.
- **Ghost trajectory rendering Phase 4: inertial frame transformation.** Orbital coasts and long burns no longer drift along-track during ghost playback - `ExoPropulsive` / `ExoBallistic` sections now fit smoothing splines in inertial-longitude space and re-lower at the playback UT.
- **Ghost trajectory rendering Phase 5: co-bubble overlap blend.** Ghosts that shared a physics
  bubble in the recording (formation flights, decoupling debris) stay sub-meter accurate to the
  designated primary, and input on a live re-fly does not move the peer. New `useCoBubbleBlend`
  setting (default on). Also fixes peers drawn on the wrong side of the primary, flicker after
  origin shifts and same-tree traces dropped on load; old `.pann` caches are recomputed.
- **Ghost trajectory rendering Phase 6: anchor taxonomy completion + DAG propagation.** Every anchor
  type (dock/merge/split, RELATIVE boundary, orbital checkpoint, SOI transition, loop) now yields a
  real anchor correction at session entry, propagated through the recording DAG order-independently
  and per section. New `useAnchorTaxonomy` setting (default on); old `.pann` caches are recomputed
  on first load.
- **Ghost trajectory rendering: bubble-entry/exit anchor.** Ghosts crossing in or out of the recording session's physics bubble now snap cleanly at the boundary instead of accumulating drift through the propagation-only side. Older annotation caches are auto-discarded on first load.
- **Ghost trajectory rendering Phase 8: outlier rejection.** Kraken single-frame teleports (velocity
  spikes, position jumps, out-of-SOI altitudes) are rejected before the smoothing spline is fit, so
  ghost curves no longer deflect through glitch samples; sections with over 20% rejected are flagged
  low-fidelity. New `useOutlierRejection` setting (default on). Co-bubble detection on lazy
  recompute now waits for all trees to load; old `.pann` caches are recomputed.
- **Ghost trajectory rendering Phase 7: continuous terrain correction.** Surface-mobile ghosts
  (rovers, surface bases) now keep constant ground clearance across sessions instead of floating or
  clipping when KSP regenerates terrain: recordings capture per-sample clearance (foreground and
  loaded background) and playback applies it over current terrain. `.prec` schema bumped to v9;
  older recordings use the altitude-only path.
- **Ghost trajectory rendering Phase 9: structural-event snapshots.** New recordings capture a
  trajectory point at the exact UT of every dock / undock / EVA / joint-break event, so anchor
  corrections at re-fly merge points land at physics precision instead of a one-tick interpolation.
  `.prec` schema bumped to v10 with a per-point flags byte; older recordings load unchanged. A dock
  event aborting an in-progress split no longer leaves a phantom flagged sample.

---

## 0.9.0

### Features

- **Rewind to Separation** - re-fly unfinished missions after multi-controllable splits. Staging,
  undocking or EVA into 2+ controllable pieces captures a Rewind Point; a sibling that ends badly
  (destroyed booster, dead EVA kerbal, crashed lander) appears in "Unfinished Flights" with a Rewind
  button. Merging the re-fly supersedes the retired sibling and recalculates career consequences
  from the surviving ledger. Revert offers Retry / Discard / Continue; merges are crash-journaled.
- Revert to VAB/SPH during an active re-fly session now triggers the same 3-option dialog as Revert to Launch (was previously unhandled, bypassing the dialog entirely); Discard Re-fly returns the player to the editor as originally clicked.
- Discard Re-fly (was `Full Revert`) during an active re-fly session now preserves the tree's supersede relations, tombstones, and other Rewind Points; only the current re-fly session's artifacts and provisional recording are cleared, and the origin RP's quicksave is reloaded so the timeline winds back to the split UT. Launch click returns to the Space Center; VAB/SPH click returns to the clicked editor.
- New Settings > Diagnostics line shows live rewind-point disk usage (directory size + file count, refreshed every 10 seconds).

### Internals - Rewind to Separation rollout (reference)

- Phase 1 - data model (MergeState tri-state, RewindPoint + ChildSlot + RecordingSupersedeRelation + LedgerTombstone + ReFlySessionMarker + MergeJournal; scenario persistence + one-shot legacy migration).
- Phase 2 - EffectiveState helper (ERS / ELS with tombstone-only filter, SessionSuppressedSubtree forward-only closure, IsVisible / IsUnfinishedFlight / EffectiveRecordingId; StateVersion counters drive cache invalidation).
- Phase 3 - route existing raw-recording/ledger readers through ERS/ELS; `scripts/grep-audit-ers-els.ps1` CI gate with per-file allowlist.
- Phase 4 - rewind points captured at multi-controllable splits (`RewindPointAuthor.Begin`) with scene guard, warp-to-zero, deferred quicksave + safe-move.
- Phase 5 - Unfinished Flights virtual UI group (membership derived from ERS filtered by IsUnfinishedFlight; cannot hide / cannot be drop target).
- Phase 6 - rewind button end-to-end (`RewindInvoker`: 5-precondition gate, reconciliation bundle, quicksave copy to save-root, scene reload, post-load Restore + Strip + Activate + atomic provisional + marker write).
- Phase 7 - session-suppressed subtree hides superseded ancestors during re-fly; kerbal dual-residence carve-out lets live re-fly crew bypass reservation lock.
- Phase 8 - merge-time supersede relations + Immutable vs CommittedProvisional commit decision (`SupersedeCommit.CommitSupersede` + `TerminalKindClassifier`).
- Phase 9 - broad reviewed-career tombstone scope: recording-owned career consequences in a superseded subtree are retired on merge, with explicit exclusions only for initial seed rows and vessel-build rollout costs.
- Phase 10 - journaled staged commit (`MergeJournalOrchestrator` with 5 crash-recovery checkpoints; OnLoad finisher rolls back or drives-to-completion).
- Phase 11 - rewind-point reap after merge (`RewindPointReaper`); tree discard purges related RPs, supersede relations, and tombstones (`TreeDiscardPurge`).
- Phase 12 - Revert-during-re-fly dialog (Retry from Rewind Point / Discard Re-fly / Continue
  Flying) intercepts both Revert to Launch and Revert to Prelaunch while a session is active.
  Discard Re-fly is session-scoped: it removes only the current attempt's provisional recording,
  promotes the origin RP to persistent, reloads its quicksave and returns to the Space Center or
  VAB/SPH; other RPs, supersede relations and tombstones are kept.
- Phase 13 - load-time sweep (`LoadTimeSweep.Run`): validates marker's six durable fields, discards zombie NotCommitted provisionals + session-provisional RPs, warns on orphan supersede/tombstone rows.
- Phase 14 - polish + pre-release prep: disk-usage diagnostics line in Settings; rename persists + hide warns on Unfinished Flight rows; dialog copy polish (Merge + ReFlyRevert).
- Continued refactor-4 (Pass 2) with a behavior-neutral `SidecarFileCommitBatch` extraction: staged sidecar write/delete commit, rollback, and artifact cleanup now live in a focused helper while preserving the `[RecordingStore]` log tag, per-step rollback semantics from `#366`, sidecar epoch ordering, and `FilesDirty` mutation order.

### Documentation

- Added `docs/dev/observability-audit-2026-04-26.md` and `docs/dev/plan-observability-logging-visibility.md`, a full logging-coverage audit plus phased implementation plan covering spam controls, silent skip gates, persistence/rewind context gaps, UI/map diagnostics, and follow-up test-contract work needed to keep Parsek decisions reconstructable from `KSP.log`.

### Enhancements

- `#541` Main-window navigation labels now keep `Kerbals` count-free and shorten `Career State` to `Career`, leaving the detailed roster totals inside the destination windows instead of on the launch surface.
- Real Spawn Control window adds a `Rel Speed` column and tints the distance + relative-speed cells green when the FF button preconditions are met; ghosts within an outer 1 km / 50 m/s "show in list" envelope now stay listed (with a disabled FF button) so the player can see what is blocking the warp ("still too far", "closing too fast"). The FF-enable gate stays at 250 m / 2 m/s.
- `#542` Ghost watch range is now a fixed 300 km config default instead of a user-editable setting. Watch eligibility, watch-mode auto-exit, and watched-ghost full-fidelity checks now all read the shared config constant directly; the Settings window and persistence layer no longer expose or restore a mutable camera-cutoff override.
- `#543` `LoopTimeUnit.Auto` now uses one global launch queue instead of per-recording independent cadence. Flight playback, KSC playback, and watch-mode loop reconstruction all schedule Auto recordings from the shared queue order, so the global Auto interval is the gap between successive launches across the queue and each recording's relaunch cadence scales by queue length instead of clumping at each recording's own start UT.
- `#544` Rewind-to-launch now restores 15 seconds of pre-launch setup time instead of 10 before loading the stripped launch save, and the rewind UT coverage now reads the same shared launch lead-time constant as the production path.
- Added active and background recording-finalization cache refresh producers, including the 5-second dynamic refresh cadence, stable-coast digest skipping, background on-rails orbit summaries, and maneuver-node-safe tail generation.
- `#586` Ghost map `IsVesselRegistered` now reads from `FlightGlobals.PersistentVesselIds` instead of scanning the full `FlightGlobals.Vessels` list, dropping the per-`Set As Target` cost from O(N) to O(1).
- Runtime observability now adds compact recorder, map, Tracking Station, post-switch, game-action, and in-game test summaries without repeating stable no-op decisions.
- Recordings table renames the Unfinished Flights `Re-Fly` button to `Fly` so the rec window and Timeline window use the same glyph for the same action; the confirmation popup that follows the click also relabels its accept button from `Re-Fly` to `Fly` for consistency.
- Recordings table hides every loop control inside the virtual `Unfinished Flights` group - the per-row loop checkbox and period editor on member rows, plus the group-header aggregate loop toggle - and the Timeline window hides the `L` button on Unfinished Flight rows; loop remains editable from the recording's row in its real (mission) group.

### Bug Fixes

- Watching a ghost whose Relative-frame section is anchored to a vessel now somewhere else entirely
  (e.g. a re-flown booster in orbit while the player launches fresh) no longer places the ghost
  hundreds of km away and trips the watch-mode camera cutoff. When the live anchor's pose disagrees
  with the recorded one by more than 250 m, the recorded pose is used.
- Re-Fly merge now supersedes destroyed sibling recordings that share the in-place origin's vessel across chain boundaries, so a destroyed run no longer lingers in the mission list and as a ghost after re-flying.
- Re-Fly ghosts whose relative-frame anchor matches the re-flown vessel - not just direct parents but any sibling chain too - now play back at their recorded ground-relative positions instead of locking onto the player's live pose, eliminating the upper-stage ghost map jumps and below-ground renders.
- Recorder no longer re-enters Relative mode against a stale anchor when an off-rails vessel comes
  back into focus, so post-rail sections capture clean Absolute trajectories. When the stale-anchor
  downgrade fires at a vessel-switch resume, the new Absolute section's first sample uses body-fixed
  coordinates, so there is no mis-framed seam.
- Parent-chain Re-Fly state-vector ProtoVessel suppression now also fires for the v7 body-fixed-primary positioning branch (not just the legacy `relative` branch), keeping the doubled-ProtoVessel guard intact on v7 recordings during active Re-Fly.
- Tracking Station with a ghost selected no longer floods `KSP.log` - the chain-walk diagnostic lines (`HasGhostingTriggerEvents`, `Vessel PID claimed`, `WalkToLeaf`, `ResolveTermination`, `Chain built`, `Found claims`) now coalesce silently when the chain state is unchanged, so per-frame `RefreshGhostActionCache` calls stop multiplying into ~30 verbose lines per frame.
- Ghost vessels in physics range no longer flood `KSP.log` with one `Blocked GoOffRails` line per FixedUpdate - the Harmony prefix that keeps ghost ProtoVessels on rails now emits once per ghost PID and stays silent across the per-physics-tick retry storm.
- Recording finalizer no longer classifies an orbit as `Orbiting` when its periapsis is inside the body's atmosphere. A grazing low-Kerbin orbit (Pe ≈ 36 km) used to be locked in as a stable orbit at scene exit even though the trajectory will deorbit within a couple of orbits via drag; the recording now finalizes as `SubOrbital` so the ballistic-tail extrapolator can carry it to the actual destruction point.

- Recording-with-no-crew bug after re-launch: when a player relaunched a vessel whose original crew was still aboard a previous mission (forcing stand-in substitution in the editor), the FLIGHT-scene roster sweep deleted the just-substituted stand-ins before recording started, leaving the seats empty in the persisted vessel snapshot and the new recording's crew permanently empty. The displaced-unused branch now retains stand-ins that are currently seated on a live vessel.

- Tracking Station ghost-detail panel now matches the rest of the Parsek window family (opaque dark style, consistent title font / padding) and no longer flickers; the always-disabled stock `Fly` / `Delete` / `Recover` buttons are gone, leaving `Warp to Spawn` on its own row with a clear hint of what it does.
- Custom ghost map icons, ghost labels, and Parsek windows now hide while the Esc / pause overlay is open in flight, KSC, and Tracking Station, so they no longer punch through the pause menu.

- KSC ghost playback now honors v6 RELATIVE track sections, keeping rendezvous/docking ghosts attached to their anchor instead of drawing them underground.

- `#613` Re-Fly relative ghosts now reconstruct unsafe or unavailable anchors from the recorded ground-frame anchor trajectory before retiring. This keeps other vessels' paths ground-relative instead of locking to the live Re-Fly target.

- Re-Fly in-place continuations now freeze the active recording's pre-Re-Fly trajectory at invoke time and use that frozen copy for parent-chain relative-anchor playback, so upper-stage ghosts no longer replay at a constant offset from the newly flown booster/probe path.

- Re-Fly parent-chain relative sections now seed and bridge the v7 body-fixed-primary trajectory at the RELATIVE boundary, preventing upper-stage ghosts from clamping forward to the first later body-fixed sample and appearing behind or far off the booster immediately after Fly.

- Re-Fly parent-chain body-fixed-primary playback now forward-bridges under-sampled initial RELATIVE sections from the adjacent section's body-fixed frames, so the first post-separation ghost pose interpolates instead of freezing at the stale boundary point.

- Controlled split-child recordings now replace a stale decouple-callback seed with a live root-part sample only when the seed's velocity-propagated pose misses the loaded child root by more than 50 m, keeping Re-Fly upper-stage/booster playback aligned without treating normal high-speed travel during the coalescer window as drift.

- Re-Fly invocation now loads a slot-scrubbed temp copy of the RP save: before KSP parses the quicksave, every real vessel except the selected Re-Fly vessel is removed and the temp save's active vessel index is repointed to that slot. The original RP save and `persistent.sfs` stay untouched, and post-load strict stripping remains as a safety net.

- Re-Fly temp-save scrub now refreshes each recording's `.sfs` `sidecarEpoch` from the current `.prec` sidecar before load, so post-merge recording-tree mutations are not rejected as stale when an older Rewind Point quicksave is used. If the temp save already carries a newer epoch than the sidecar, the scrub keeps the newer `.sfs` value and reports the sidecar as skipped instead of downgrading.

- Re-Fly temp-save scrub failures now abort before `GamePersistence.LoadGame` instead of loading an unscrubbed quicksave, and the post-load strict-strip safety net now logs one compact summary for unmatched vessels instead of one WARN per vessel.

- Re-Fly in-place supersede now repairs a non-split target's missing terminal state from its captured scene-exit situation before writing supersede rows, covering the size=1 chain case where there is no optimizer-created tip to resolve.

- Re-Fly in-place supersede now falls back to contiguous optimizer split bounds when quickload/merge restore loses transient session tags, so stale destroyed tails are superseded by the new Re-Fly chain tip and the session marker clears instead of leaving broken mission rows.

- Re-Fly parent-chain suppression now reuses the composed committed-plus-pending tree search view across stable frames, avoiding per-frame list allocations in visual ghost playback and GhostMap state-vector updates while still invalidating when the committed tree list mutates.

- Re-Fly watch playback no longer treats unresolved, `NaN`, infinite, or negative ghost distances as in-range full-fidelity watched ghosts, preventing watch camera resets caused by stale relative-section transforms after rewind.

- Re-Fly watch playback no longer spikes the watched ghost hundreds of kilometres away at a RELATIVE-to-ABSOLUTE split boundary. Flight playback, loop playback, and watch cutoff distance checks now use the active ABSOLUTE `TrackSection`'s section-local frames when available instead of interpolating through the flat point list, which can contain adjacent RELATIVE metre-offset samples.

- Re-Fly ghost reentry FX no longer activates during hidden spawn priming at the stale KSC-surface pose; first-frame visual FX are suppressed until after the playback transform and ghost activation order are synchronized.

- Breakup coalescing now drops dead-on-arrival controlled children whenever their live vessel is already gone, even if a pre-captured snapshot exists, preventing single-point `Unknown` 0s rows from being committed after Re-Fly merge.

- Breakup coalescing now rejects unrelated stock asteroid/comet vessels discovered by the deferred joint-break global scan, preventing an AsteroidSpawner race from recording an asteroid as a controllable split child and creating duplicate, non-invokable Unfinished Flight rows.

- Unfinished Flight membership and commit-time crash promotion now require the recording to resolve to a real RewindPoint child slot, so debris siblings under the same branch point no longer surface as disabled `Fly` rows.

- `#613` Fresh loop and overlap-primary spawns that retire during relative-frame priming now suppress the first-spawn `RetargetToNewGhost` camera event, so watch mode never receives a pivot from the hidden origin-positioned ghost.

- `#613` Non-loop past-end holds, hidden/watch priming and single-point playback now resolve the
  active TrackSection before positioning, so final-frame ghosts on RELATIVE sections no longer read
  metre offsets as lat/lon/alt. When a Re-Fly rewind has retired the anchor, completion and
  explosion side effects are suppressed for that frame and retried once the anchor resolves.

- Watch auto-follow now treats missing or partially built target ghosts as a deferred transfer, starts a retry hold, and only logs success after the transfer actually lands; watch range also has 300 km entry / 305 km exit hysteresis so near-cutoff transfers do not immediately pop the camera back out.

- `#615` Re-Fly post-spawn no longer churns crew stand-ins after the rescue path placed the original kerbal back on the spawned vessel; the guard skips the stand-in recreate only when the kerbal is currently on the SAME vessel where the rescue placed them (pid-scoped marker), so fresh reservations on the active player vessel still get their swap stand-in even if the kerbal happened to be rescued onto a different vessel earlier in the same session.

- Re-Fly slot precondition log no longer spams `KSP.log` with thousands of identical `slot-ok` lines per session; the on-change gate now uses a per-call-site decision cache that reliably suppresses repeats from the OnGUI draw loop.

- `#612` Boring-tail trim now actually fires for stable on-rails orbits. The orbital-shape match used exact float equality so rails/pack-unpack jitter blocked every real recording; the comparison now uses tolerances, angular fields (LAN, argument of periapsis, inclination) use a shortest-angle delta so a tail that crosses the 0/360 boundary still matches, and each `TrimBoringTail` skip reports which guard rejected.

- Optimizer splits and boring-tail trims now stamp exact explicit start/end UT bounds after mutating the payload, preserving a stable `.sfs` timing fallback if sidecar hydration is unavailable.

- Terminal-state classification now downgrades KSP `ORBITING` vessels whose captured periapsis is below the body surface or whose eccentricity is unbound to `SubOrbital`, so ballistic upper-stage arcs are no longer presented as stable orbiting final states.

- Re-Fly merge no longer leaves a clickable real upper stage alongside the playback ghost; non-leaf parent recordings inside the session-suppressed subtree now default to ghost-only in the merge dialog.

- Re-Fly in-place continuation merge now records supersede rows for sibling and parent recordings inside the closure, so a previously destroyed sibling like a Kerbal X Probe no longer lingers in the Recordings list after merge - including when the new flight crossed an atmo-exo boundary and the optimizer split it into chained segments.

- Raw-indexed Recordings table, KSC playback, and Tracking Station map-ghost surfaces now also honor explicit supersede relations, so retained old rows such as a probe-booster recording stay hidden outside ERS as well.

- Re-Fly in-place continuation merge now distinguishes new session-owned optimizer split segments from stale same-chain segments left by the original flight, so old booster exo tails are superseded by the new chain tip instead of being skipped as self-links.

- Optimizer atmo/exo splits now keep branch-point parent links on the half whose UT range actually owns the branch point, preventing a staging branch at UT 116 from being repointed to a later upper-stage segment that starts around UT 170.

- Persistence and Re-Fly rewind diagnostics now report save/load, sidecar, path, cleanup, and precondition failures with enough context to debug from `KSP.log`.

- `#611` Re-Fly doubled-vessel suppression now also searches the pending tree, so it fires during
  the load window when the committed copy has just been emptied; previously a doubled `Ghost:
  <name>` map vessel was created. The suppression decision lines now record which tree supplied the
  active PID and the parent-chain walk trace, so a missed suppression can be diagnosed from KSP.log
  alone.

- `#614` Re-Fly doubled-vessel suppression now also walks chain-predecessor links, not just BranchPoint parents, so optimizer-split chain ancestors of the active Re-Fly target (e.g. the root recording two hops up the chain) are correctly suppressed instead of getting a bogus state-vector map ghost.

- `#610` Re-Fly load no longer destroys other vessels' continued timelines. The quickload-resume
  tail trim ran tree-wide on Re-Fly too, clipping preserved forks such as the capsule's exo half the
  moment the new recorder started. It now trims only the in-place continuation target when the
  Re-Fly marker pins the tree, keeps the tree-wide trim for F9 quickloads, and logs the chosen
  scope.

- `#609` Re-Fly-stripped capsule recordings no longer permanently abandon their end-of-recording
  vessel spawn when the original crew is Missing: reserved-but-Missing crew now count as spawnable
  and are set back to Available before the snapshot loads. The abandon warning now breaks the crew
  down by category.

- `#572` follow-up: scene-exit finalization no longer overwrites the just-restored terminal state of
  a Re-Fly-stripped recording with a stale `Landed` inference. A recording repaired from the
  committed tree in that frame skips the surface inference; the normal orbit-then-land inference is
  unchanged.

- `#601` Re-Fly load now preserves recording-tree changes (such as atmo/exo splits) that the merge
  made after the Rewind Point's quicksave was written. Post-RP recordings and branch links are
  spliced from the committed tree into the loaded tree, and same-id recordings the merge changed in
  place are refreshed, including the active one, without disturbing load-time recorder flags.

- `#605` Map-view `HasOrbitData(IPlaybackTrajectory)` no longer floods `KSP.log` with ~1678 identical `body=… sma=… result=True` lines per session. The diagnostic now emits once per state change keyed on `(recording, body, sma)` and surfaces a `| suppressed=N` counter on the next flip.

- `#606` Finalizer cache diagnostics now keep classification context while collapsing stable no-op refreshes.

- Phase 1 observability spam hygiene now keeps finalization, map, diagnostics, KSC playback, ledger, and sandbox patch logs useful without repeating stable no-op decisions.

- `#607` The Re-Fly post-strip `Strip left N pre-existing vessel(s)` warning now counts vessels and
  colliding names separately and re-surveys only the vessels the stripper left alone, excluding the
  re-flown vessel, freshly stripped vessels and map ghosts, so the active vessel, a ghost or a
  same-name vessel from another flight can no longer trip it.

- `#600` Stationary landed or splashed ghosts now stay visible above the 50x high-warp mesh-hide threshold. Moving ghosts and overlap clones still hide for performance, and FX/audio suppression is unchanged.

- `#585` follow-up: Re-Fly load no longer destroys the on-disk `.prec` of sibling recordings whose
  sidecar load was skipped by the stale-epoch mitigation. The save path first repairs such
  recordings from the committed tree so they stay playable; without a donor it refuses to overwrite
  a load-failed recording that holds no data, preserving the file. Both skips are logged.

- `#587` follow-up: the Re-Fly post-supplement strip now also removes pre-existing vessels named
  after any recording in the session-suppressed subtree, not just Destroyed ones, so a non-Destroyed
  phantom (a clickable second "Kerbal X"-shaped object in a playtest) is removed. The re-flown
  vessel's own name and protected vessels are still excluded.

- `#587` third facet: Re-Fly no longer creates a real "Ghost: \<name\>" vessel colocated with the player's active vessel. A parent recording mid-flight in a Relative-frame section anchored to the active Re-Fly target's pid now skips state-vector ProtoVessel creation; the in-physics-zone playback ghost (visuals, audio, parts) is unaffected.

- Map-vessel source-resolve and spawn-suppression diagnostics no longer storm `KSP.log` when the same per-frame decision repeats every tick. Stable `(source, reason)` tuples now emit once per recording and stay quiet until the decision flips, with the suppressed count surfaced as `| suppressed=N` on the next state change.

- In-game `SaveLoadTests.CurrentFormatTrajectorySidecarsProbeAsBinary` no longer flags legacy-migrated recordings whose binary `.prec` sidecar predates the v4 loop-interval semantic bump. The lag exception is exactly v3 sidecar with v4 recording (the documented metadata-only migration); any other lag, including v3-or-older sidecar paired with a v5 / v6 recording, still fails the assertion so genuinely stale binary trajectory data is caught.

- `#571` In-game regression `GhostMapCheckpointSourceLogResolvesWorldPosition` now matches the shipped resolver contract: an OrbitalCheckpoint section that coexists with its seed orbit segment resolves to `Segment` (the densified frames sample along the same Keplerian arc), not `StateVector`.

- `#526` Time-jump auto-record suppression now also reports synthetic-spawn-vessel situation flickers as "suppressing time-jump transient" (instead of as a generic non-active-vessel skip), so the in-game pad canaries reliably observe the protective branch firing during Real Spawn Control and Timeline FF jumps. Auto-record start behaviour for the real pad vessel is unchanged.

- `#525` Destroyed loop-cycle boundaries now emit exactly one `OnLoopCameraAction` event (the `ExplosionHoldStart`) instead of also emitting a redundant `RetargetToNewGhost` from the ghost-reuse step. The watch handler already ignored the second event while in explosion-hold state, so camera behaviour is unchanged; the contract clean-up unblocks the in-game terrain-clearance regression that pins the explosion anchor to the same terrain-clamped position the camera holds at.

- In-game test `Bug289.FinalizeReSnapshot_StableTerminal_LiveVessel_UpdatesSnapshotAndMarksDirty` now passes again: the stable-terminal re-snapshot Info log line emitted by `FinalizeIndividualRecording` carries the `[#289]` tag the test scans for.

- In-game test `CrewReservationTests.ReplacementsAreValid` no longer NREs in MAINMENU when no save is loaded; it now skips cleanly when `HighLogic.CurrentGame` is null, mirroring the sibling `ReservedCrewNotAssigned` guard.

- `#591` Missed-vessel-switch recovery no longer floods `KSP.log` with redundant recorder-state snapshots. Identical recovery frames now collapse into 5-second `suppressed=N` summaries while normal vessel-switch diagnostics are unchanged.

- Re-Fly post-load activation now holds timeline playback while `RewindInvokeContext` is still pending, so the selected re-fly vessel cannot briefly render as both the activated real vessel and its pre-marker timeline ghost.

- Re-Fly session marker / Rewind Point state now survives the stale-sidecar restore path seen in a
  playtest. The marker validator accepts a tree id found in the pending tree, so the marker is no
  longer cleared while the active tree is in Limbo, and the orphaned-RP reaper keeps the RP the live
  marker points at.

- `#571` Long on-rails OrbitalCheckpoint warp sections now get derived trajectory samples every 5 degrees of true anomaly, so ghost icons follow the checkpoint window instead of replaying one sparse Kepler segment. The representative 22 ks Kerbin warp adds 42 points and preserves them through format-v6 `.prec` round trips.

- `#576` The patched-conic `solver unavailable` warning and its paired extrapolator NullSolver
  fallback warning are now rate-limited per vessel and per recording and reason. A playtest emitted
  146 of each, almost all from debris and EVA kerbals that have no solver by design; the fallback
  behavior is unchanged.

- `#581` New "Playback hybrid breakdown" one-shot diagnostic warning covers frame-budget spikes that
  fit neither existing breakdown latch (heavy spawn or slow main loop), such as a playtest's 11.6 ms
  mixed spike. It itemises the frame by bucket with the main-loop and spawn shares of the frame.

- `#582` Format-v6 RELATIVE TrackSection position contract is now documented in `AGENTS.md` and `.claude/CLAUDE.md`, and pinned by regression tests so flat `Recording.Points` readers cannot silently misinterpret anchor-local metres as body-fixed lat/lon/alt.

- MergeTree now heals velocity-consistent Background-to-Active handoff gaps by inserting a shared boundary point, preventing Kerbal X-style ghost trajectory pops from section-authoritative merged recordings.

- `#584` Map-view state-vector ghosts now honour their track section's reference frame, so a ghost
  crossing a Relative-frame docking/rendezvous segment stays attached to its anchor vessel instead
  of snapping to a meaningless surface lat/lon. Ghost-map create / position / update / destroy paths
  now log one structured decision line each.

- `#584` Flight-scene state-vector update path no longer thresholds a Relative-frame point's anchor-local dz as if it were geographic altitude, so a ghost in a docking/rendezvous Relative section is no longer wrongly removed and re-deferred (review follow-up). Source-resolve decision lines now carry the real recording index (`-1` sentinel when unknown) instead of misleadingly logging every entry as `idx=0`.

- `#583` Map-view state-vector ghost creation now also fires when the first map-visible UT lands inside a Relative-frame docking/rendezvous section, so a recording that starts already-relative gets a map vessel attached to its anchor instead of staying invisible until the trajectory leaves the section.

- `#578` Crew orphan-placement misses now distinguish a wrong active vessel from a full matching pod, so stand-ins stay available for a later correct-vessel retry without falling back to an unrelated seat.

- `#585` In-place continuation Re-Fly now resumes recording into the booster's recording instead of
  timing the tree out to Limbo, so the post-Re-Fly merge dialog shows real duration instead of `0s`
  with no snapshot. The async load waits for the rewind context to clear before reading the marker,
  and the newly active recording is no longer tracked as both active and background.

- `#587` Re-Fly strip pass now also kills pre-existing debris vessels carried in the rewind quicksave whose name matches a Destroyed-terminal recording in the actively re-flown tree, so leftover prior-career debris no longer trips KSP-stock patched conics into a phantom Kerbin Encounter prediction and a 50x warp cap. The kill loop now snapshots its targets before iterating, so consecutive matching debris cannot be skipped when `Vessel.Die()` removes entries from `FlightGlobals.Vessels` mid-loop.

- Re-fly merge now supersedes every chain segment of an env-split crashed recording. Previously the
  in-atmo TIP of an exo HEAD + atmo TIP chain was left behind as an orphan "kerbal destroyed in
  atmo" row next to the new "kerbal lived" one. Saves that already completed such a merge are not
  healed retroactively; players can Discard the orphan from the table.

- EVA splits now author a Rewind Point, so a destroyed EVA kerbal becomes an Unfinished Flight with a Re-Fly button. Previously `IsTrackableVessel` only recognised parts with `ModuleCommand`, so the kerbal didn't count as a controllable output, the split classified as single-controllable, and no RP was authored.

- Re-Fly session marker now survives the SPACECENTER round-trip that precedes the merge dialog when the active recording is a previously-promoted Unfinished Flight; previously the load-time validator wiped it and the merge fell through to the regular tree-merge path (no force-Immutable, no RP reap, no UF clear-out). The carve-out covers both `CommittedProvisional` and `Immutable` in-place origins - `IsUnfinishedFlight` accepts both, so the validator must too.

- Re-Fly confirmation dialog renamed to `Parsek - Finish Flight` with a plain-language prompt ("Do you want to fly this again?") and a `Re-Fly` accept button instead of `Rewind`.

- Unfinished Flight rows no longer appear twice (once as a top-level tree row, once inside the nested Unfinished Flights subgroup); they render only inside the Unfinished Flights group.

- Controllable split children whose vessel dies before the breakup window expires no longer produce a 0s "Unknown" recording in the table; the parent's BREAKUP branch point already records the split.

- Re-fly merge dialog body trimmed to a centered `<vessel> - <duration>` headline plus "Commit this re-flight attempt permanently to the timeline. This cannot be undone!".

- Regular merge dialog drops the spawnable=0 advisory; crashed / recovered recordings replaying as ghosts is the obvious outcome.

- Strip-killing the upper stage during re-fly no longer trips spawn-death respawn, so a duplicate upper-stage vessel doesn't materialise next to the booster.

- Patched-conic snapshots now keep the valid prefix of a chain when KSP's stock solver leaves a later patch with a null reference body, instead of discarding everything. Recordings now retain their predicted-tail orbit data through transient ascent solver hiccups, and the previous WARN tier downgrades to a single VERBOSE truncation note.

- Plain Rewind-to-Launch (R-button) now scopes `SpawnSuppressedByRewind` to the active/source recording stripped during rewind instead of marking the whole tree (#589). The #573 duplicate-source protection still blocks that same recording from respawning, while future same-tree terminal recordings (EVA kerbals, flags, landers, etc.) remain spawn-eligible when playback crosses their `endUT`.

- Merging an in-place re-fly now reaps the Rewind Point and seals the recording as Immutable, so it's promoted out of Unfinished Flights even if the re-flight crashed.

- Unfinished Flights rows now show a `Re-Fly` button (the action loads a staging Rewind Point - different from the legacy `R` / `FF` time-rewind on every other row).

- Timeline window now lists controllable staging splits as `Separation of Unfinished Flight: <vessel>` (with a `Fly` button) or `Separation: <vessel>` post-merge. Debris splits stay hidden.

- Re-fly invocation now points the session marker directly at the recording that will receive samples, eliminating the placeholder-and-redirect detour.

- Re-fly merges refuse supersede rows when the re-fly recording has no trajectory or terminal state, catching the placeholder-as-supersede-target class of bug at commit time.

- Rewind to Separation re-checks preconditions on dialog confirm, cancelling with a toast if state changed between show and click.

- Recordings table no longer draws duplicate rewind-to-launch `R` buttons on tree-branch rows; only the recording that owns the launch save renders one.

- Re-fly merges with a Limbo-restored origin recording no longer write a self-supersede row, and load-time sweep purges any such rows left from older saves.

- Rewind to Separation warns after Strip when a left-alone vessel shares a name with a tree recording, so players can tell a pre-existing orbital "Kerbal X" apart from the current flight's ghost.

- `#533` Timeline kerbal-hire rows now live in the Details tier instead of the Overview tier. Sandbox, Mission, and Science saves render hire rows as `Hire: <kerbal>` without a funds suffix because those modes have no funds ledger.

- Nearby-vessel switches now treat deliberate attitude-only alignment as a meaningful post-switch change, so docking-port alignment done with SAS, reaction wheels, or light RCS is no longer lost just because translation/orbit barely moved. New relative-frame recordings now store true anchor-local docking geometry, while older recordings keep replaying through the legacy path for compatibility.

- Contextual auto-record starts now show one notification: pad/runway launches, post-switch first-modification starts, and EVA-from-pad starts suppress the generic `Recording STARTED` toast when they post their own `(auto)` message.

- Deferred spawn queue waits outside the physics bubble now log a rate-limited queue summary instead of repeating the same kept/warp-ended pair every frame while the spawn remains queued.

- Unfinished-flight predicate and missed-vessel-switch fallback now rate-limit their per-frame diagnostic lines, so KSP.log is no longer dominated by hundreds of thousands of identical `[UnfinishedFlights]` decisions or repeated `recovering missed vessel switch` warnings during a normal session.

- `#592` Time-warp rate-change checkpoint logs now rate-limit per warp rate, so KSP's chatty `onTimeWarpRateChanged` GameEvent no longer re-emits ~3300 redundant `Time warp rate changed to 1.0x` / `CheckpointAllVessels` / `Active vessel orbit segments handled` lines during a single session of scene transitions and warp-to-here.

- `#593` Repeatable record milestones (`RecordsSpeed`, `RecordsAltitude`, `RecordsDistance`) and their funds/rep modules now rate-limit the `Milestone funds`, `Repeatable record milestone stays effective`, and `Milestone rep at UT` lines per stable action identity, so a steady recalc loop walking the same committed grant collapses to one line while two distinct grants of the same milestone in the same recording at different UT or reward still each log on their first walk.

- `#594` `KspStatePatcher.PatchMilestones` bare-Id fallback diagnostic now rate-limits per `(nodeId, qualifiedId)` pair so an old-format recording with bare body-specific milestone IDs only logs once per pair per window instead of on every recalc walk.

- `#595` `OrbitalCheckpoint point playback` and `Recorder Sample skipped` rate-limit windows widened from 1.0s and 2.0s to the default 5s, dropping per-section playback churn and stationary-recording skip lines from the hundreds per session into the tens.

- `#596` `KspStatePatcher.PatchFacilities` now gates the INFO summary on real game-state work (`patched + notFound > 0`); skipped-only steady states and the all-zero empty case both route through rate-limited Verbose, so a non-empty `FacilitiesModule` whose facilities are already at their target levels no longer floods INFO every recalc.

- Boring-end trim now clamps the displayed and playable end time to the trimmed trajectory instead of keeping the scene-exit time. Trim diagnostics also report `trimUT` and `lastInterestingUT`.
- Boring-end trim now tolerates normal landed physics jitter in idle tails while still rejecting meaningful movement. Skipped trims log the first divergent field to make future tolerance problems easier to diagnose.
- Resume-on-scene-enter screen toast (`Recording STARTED (resume)`) now appears after the flight UI is ready instead of being swallowed during scene load.
- `#567` Returning to a vessel that already has a committed recording now auto-resumes recording after save/load. The resumed recording can be committed as a real-spawned vessel again instead of falling back to ghost-only.
- `#521` Career State now keeps its cached view model until the next visible timeline boundary instead of rebuilding on every sub-frame `Planetarium` UT tick while the window is open. That removes the main-window flicker during Parsek UI interactions without leaving the banner or pending/current rows stale.
- `#529` Live `BackupVessel()` snapshots now normalize landed/splashed `ORBIT` nodes through the shared backup path instead of only one finalize call site. Stable-terminal persistence, limbo pre-capture, split/chain snapshots, and other live snapshot users all get the canonical surface tuple for the live body, the rewrite logs explicitly, and spawn validation still self-heals older same-body stale surface sidecars from endpoint or snapshot coordinates.
- `#526` Timeline FF and other time jumps no longer let the real pad vessel auto-start a bogus launch recording during the jump transient.
- `#527` Post-rewind FLIGHT-load recalculations now rebuild career state at the current loaded UT
  instead of walking the full ledger, so future funds and contracts are no longer restored right
  after a rewind; they stay filtered until replay reaches their UT. The cutoff-dispatch log carries
  every decision input, and a manual live rewind canary exercises the real load flow.
- `#530` Pending timeline ghost shells now seed their playback body metadata before a split lazy build finishes, so Timeline and Recordings `W` buttons no longer open in a false disabled state just because the snapshot build is still advancing across frames.
- `#532` `PatchScience` now holds back recent unmatched `RnDTechResearch` debits when KSP has already deducted science but the matching KSC `TechResearched` action has not landed in the ledger yet, so same-UT tech unlock bursts no longer momentarily refund science back into the pool.
- `#535` Tracking Station ghost creation now prefers the recording's currently visible orbit segment over any later terminal-orbit tuple, and it only falls back to terminal orbit after that recording has actually reached its own end UT. `KSP.log` now also records each source decision and splits `before-activation` / `before-terminal-orbit` skips out of the startup `noOrbit` bucket, so future-tip suppression is diagnosable instead of looking like generic missing orbit data.
- `#536` Tracking Station now switches chain visibility on the child-start boundary instead of on mere child existence: existing parent ghosts retire and new parent presence stays suppressed only after a child recording with a resolvable start actually becomes current, so the Kerbin-exit handoff no longer drops the active continuation or leaves the parent ghost lingering past the handoff.
- `#533` `ContractAccepted -> ContractAccept` conversion now preserves `contractType` on both the immediate KSC ledger path and the later commit-time conversion path. New captures write `type=` into the accepted-contract event detail, and conversion backfills older events from the stored contract snapshot when that detail field is absent.
- `#531` Destroyed recordings without a preserved vessel snapshot now diagnose as `vessel destroyed` instead of the misleading `no vessel snapshot`, so playback/rewind/KSC spawn suppression logs report the real terminal state.
- `#525` Flight ghost explosions now resolve a clearance-checked anchor before spawning FX or emitting the watch hold position. If a watched ghost root is momentarily below PQS terrain at destruction time, the explosion and the watch camera now use the same terrain-safe anchor instead of burying both effects at the raw root transform.
- `#534` Returning to a spawned chain-tip vessel after a FLIGHT->FLIGHT switch now restores the existing mission tree instead of stranding the continuation in a fresh tree.
- `#537` Tracking Station now runs the real-vessel end-of-recording handoff for eligible recordings instead of stopping at ghost ProtoVessels. Eligible orbital handoffs now materialize directly through `VesselSpawner` in Tracking Station, dedup against already-live real vessels, and remove terminal-orbit ghosts once the recording is already materialized.
- `#538` Atmospheric reentry fire now uses the emission-rate lerp as the primary density dial, doubling the fire particle range from `300-2000` to `600-4000` particles/sec while only lifting the particle cap from `1500` to `2000` so the denser stream has headroom without opening a full 2x peak-particle budget.
- `#545` Timeline milestone rows now squash same-moment duplicates of a milestone (including near-UT
  copies within 0.1 s and rows separated by another entry) into one entry that unions missing
  funds/rep/science rewards; genuinely conflicting values stay split. Milestone labels now also show
  science rewards, reducing the "looks double-counted" presentation.
- `#546` Idle vessel switches now arm auto-record and start on the first meaningful physical modification.
- `#550` Real-vessel materialization now runs a shared source-vessel adoption guard before spawning
  from a recording snapshot: KSC and Flight end-of-recording, tree-leaf and chain-tip spawns adopt a
  surviving source vessel instead of creating a duplicate at the same endpoint. The Tracking Station
  duplicate-spawn check gains the same defense; the replay/revert exception stays opt-in.
- `#568` Landed respawns now preserve their recorded orientation instead of loading with a double-applied surface rotation that could leave them tilted or on their side.
- `#569` Time jumps that cross ghost chain tips now keep the materialized tip recording attached to the spawned vessel PID, so later spawn tracking and watch handoff follow the real vessel instead of rediscovering it.
- `#565` Continued scene-enter resume replays no longer materialize an older endpoint as an intermediate rover before the continued recording reaches its final spawn.
- Spawn-path audit follow-ups now route the remaining KSC end-of-recording and chain-tip normal/blocked/walkback materialization paths through the shared resolved-state spawn flow, including subdivided walkback interpolation for blocked chain tips. Failed respawns and flag spawns also clean up any transient `ProtoVessel` inserted before `ProtoVessel.Load()` aborts, and scene-load tree-leaf spawns now use the same shared materialization helper.
- `#528` Launchpad science gathered before a flight starts no longer gets committed onto that later recording, and mixed tree/chain commits now keep science attached to the correct recording.
- A booster left behind during upper-stage time warp that KSP destroyed on reentry now correctly terminates as `Destroyed` and appears in `Unfinished Flights` with a working `Rewind` button, including when the booster's recording was split across atmo/exo chain segments.
- `Unfinished Flights` virtual group now nests under its owning mission's group instead of floating at the root of the Recordings Manager, and the legacy rewind-to-launch `R` button is suppressed on chain continuations of a rewindable booster chain.
- Clicking `Rewind` on an Unfinished Flight now correctly activates the target vessel after the Space Center→Flight scene load completes, instead of failing silently with "selected vessel not present on reload" and dropping the player onto the wrong vessel.
- `#504` Rewind-to-Separation unfinished-flight rows now preempt the legacy tree-root launch rewind in the normal Recordings Manager list as well as in the virtual "Unfinished Flights" group, so a staged child such as `Kerbal X Probe` invokes its Rewind Point slot and returns to FLIGHT with that vessel live instead of loading the parent launch save in Space Center.
- `#504` Rewind-to-Separation now preserves normal staging Rewind Points across the KSC/TrackingStation load that shows the merge dialog, promotes them to persistent once the tree is accepted, stamps crash-terminal RP children as `CommittedProvisional`, and lets those rows populate "Unfinished Flights"; a staged booster such as `Kerbal X Probe` no longer loses its group entry before merge.
- `#523` Strategy lifecycle Space Center canaries now hydrate the stock Administration singleton
  through a hidden Administration canvas, re-check it after warmup, and keep Activate/Deactivate
  assertions in the same frame as the stock calls. Closes the plain-KSC singleton timeout and a KSC
  batch race where a strategy's active state flipped after a yield.
- Scene-exit tree finalization now consumes recording-finalization caches before trajectory inference, preserving live-finalizer precedence while giving missing active and background vessels their cached synthetic terminal tails; rejected caches still fall through to inference and stale cache consumption now warns in logs.
- Background premature-end finalization now consumes recording-finalization caches for debris TTL, out-of-bubble/missing-vessel endings, and confirmed background destruction, capping destroyed predictions at the actual deletion UT before persisting the sidecar.

### Tests

- Added regressions for pending-tree marker validation, active-marker RP preservation during reap, Re-Fly pending-invocation timeline playback gating, and committed-tree repair of hydration-failed active-tree sidecars.
- Added observability guardrails that summarize retained logs and catch malformed Parsek log lines during validation.

- `#527` In-game `RewindToLaunch_PostRewindFlightLoad_KeepsFutureFundsAndContractsFiltered` now drives `CommitTreeFlight` to land its launch recording in the timeline before staging the rewind, replacing the earlier `StopRecording`-then-wait pattern that timed out because stop alone never commits.
- `#526` Added headless and isolated in-game coverage for the pad-vessel time-jump regression: the shared jump suppression now has explicit boundary tests, and the FLIGHT canary fast-forwards from a real pad vessel, asserts the suppression path fires, and verifies no new auto-recording starts.
- `#525` Added headless coverage for explosion-anchor body resolution and an in-game terrain/watch regression that drives the loop-explosion engine path and verifies the emitted watch hold anchor and loop-restart explosion payload both use the same terrain-clamped anchor.
- `#536` Added headless Tracking Station regressions covering future-child suppression timing, live parent-ghost retirement at child start, indeterminate child-start fail-open behavior, current orbit continuation ghost creation, and the atmospheric-marker continuation handoff.
- `#534` Added spawned chain-tip restore regressions covering committed-tree ownership, restorable-leaf filtering, multi-tree selection, and the throttled Update-time retry guard.
- `#537` Added headless Tracking Station spawn-policy coverage for orbital handoff eligibility, scene-entry-PID duplicate-real-vessel dedup after removing the stale bypass, ghost-chain suppression reasons, preserve-identity chain-tip decisions, and suppression of already-materialized map ghosts.
- `#538` Added deterministic headless coverage pinning the tuned `600-4000` reentry-fire emission range and `2000` cap, plus a live `ReentryFx` runtime regression that waits on elapsed realtime instead of a fixed frame count before asserting the emission rate can exceed the old `2000` particles/sec ceiling. The live runtime check still skips on non-atmospheric saves.
- `#539` Removed the last two permanently-skipped playback-engine xUnit placeholders: the
  fresh-ghost priming case is now an in-game test that seeds its own synthetic recording from the
  active vessel, and the pending loop-cycle boundary case has a dedicated runtime regression, while
  a headless test keeps the pure cycle-advance invariant pinned.
- `#540` `Parsek.Tests` now builds cleanly without the remaining xUnit style warnings: `FormatCoroutineState_ReportsActiveAndIdleSlots` is a real `[Fact]`, and the Kerbals subitem-indent regressions now use xUnit `Assert.StartsWith(...)` while preserving the original `StringComparison.Ordinal` semantics instead of the old `Assert.True(text.StartsWith(..., StringComparison.Ordinal))` form.
- Added manual-only in-game coverage for the deferred FLIGHT `Merge to Timeline` commit path, a synthetic `Keep Vessel` playback-control canary that fast-forwards into playback and asserts the end-of-recording vessel spawn happens exactly once, a stock `Revert to Launch` canary that asserts the shipped soft-unstash / no-merge revert semantics, and two real `Space Center` exit canaries that drive the deferred merge-dialog `Merge to Timeline` and `Discard` branches end-to-end.
- `#535` Expanded headless `GhostMapPresenceTests` coverage for tracking-station future-tip suppression to assert the new source-decision log trail and the startup skip-summary buckets. No runtime test landed because this regression is resolved in the pure source-selection/logging layer.
- `#491` Archived live runtime evidence now covers both `SceneExitMerge` canaries: the stock `Space Center` exit discard branch clears the pending tree without a commit, and the merge branch commits the pending tree into `CommittedTrees` / `CommittedRecordings`.
- Added deterministic in-game `PartEventTiming` canaries that assert light-toggle and deployable-transform ghost playback flips exactly at their authored UT boundaries, and retained live bundles under `C:\Users\vlad3\Documents\Code\Parsek\logs\2026-04-21_2008_finish-line-validation\` and `C:\Users\vlad3\Documents\Code\Parsek\logs\2026-04-21_2042_live-collect-script\` now show both exported `FlightIntegrationTests.PartEventTiming_*` rows passing in `FLIGHT`.
- Added an explicit `Run All + Isolated` / `Run+` in-game test-runner mode that captures a temporary FLIGHT baseline save and quickloads it between selected destructive tests (`AutoRecord`, FLIGHT merge-dialog, watch-cleanup regression, `Keep Vessel`, and the `QuickloadResume` / `RevertFlow` canaries) while still leaving the `SceneExitMerge` stock-transition tests manual-only.
- `#493` The launch-backed `Quickload_MidRecording` isolated canary now records through the live-log observer again, so F5/F9 validation keeps writing the same KSP log evidence instead of swallowing those lines into a sink-only test hook.
- `#493` The launch-backed `Quickload_MidRecording` isolated canary now uses the runner's stronger StageManager gate, waits through transient-null `FlightInputHandler.state` until input stays stable, and waits for the first real trajectory point before asserting already-live recordings, reducing stage-race and first-sample flakes.
- `#486` Added runway quickload follow-up coverage clarifying the shipped `0.8.3` scope: restored trees still trim in place and resume the same recording id, while a quicksave made before liftoff can still finish as the normal short `surface` plus `atmo` phase split within that resumed recording.
- `#493` Retained April 22 live evidence closes the destructive FLIGHT isolated-batch gap on the
  quickload-hardened tree: the batch passed with no failures, including the quickload-resume and
  run-all-during-watch tests, and KSP.log shows watch mode exiting before ghost teardown with no
  NullReferenceException signatures. `SceneExitMerge` stays manual-only due to stock post-run
  contamination.
- `#494` `pwsh -File scripts/test-coverage.ps1` is now validated end-to-end on the current tree: it restored and ran `Parsek.Tests` (`Passed: 7730, Skipped: 2, Total: 7732`) and emitted the first baseline Cobertura packet at `41.50%` line / `39.95%` branch / `56.28%` method coverage across `325` classes.
- `#496` Added headless coverage for the remaining thin IMGUI owners by extracting pure `TestRunnerPresentation`, `SettingsWindowPresentation`, `SpawnControlPresentation`, and `GroupPickerPresentation` helpers for test-runner labels/tooltips, Settings edit/default rules, Real Spawn Control sort/row-state decisions, and Group Picker selection/tree deltas.
- `#497` Added ownership-style builder test suites for `EngineFxBuilder` and `GhostVisualBuilder`,
  covering effect-group filtering, config parsing, fallback rotation modes, snapshot/root selection,
  prefab-name normalization, color-changer grouping, the explosion guard and their guard/fallback
  logs. Live Unity object construction stays covered by in-game tests; visual confirmation remains
  manual.
- `#524` `TimelineWindowUITests` now pins the row-action width helper that all Timeline recording-row buttons use, so `W`, `FF`, `R`, and `L` stay aligned while `GoTo` remains intentionally wider for its label.
- `ParsekUITests` now pin the short main-window labels so `Kerbals` stays count-free and the launch-surface button text stays `Career` rather than drifting back to `Career State`.
- `#542` Added regression coverage pinning the fixed 300 km watch cutoff helper, the removal of the mutable `ParsekSettings` cutoff field, and the persistence-store cleanup that now only tracks the remaining sticky user-intent toggles.
- `#546` Added headless and runtime coverage for post-switch auto-record follow-up.
- `#550` Added headless source-vessel materialization guard coverage for adoption, no-mutation and replay-bypass cases, validated-spawn short-circuiting before snapshot validation, chain-tip adoption before collision/snapshot work, KSC spawn adoption, time-jump chain-tip bypass preservation, and committed-tree restore matching of adopted source vessels.
- `#532` Added headless coverage for the live KSC tech-unlock debit holdback, so the xUnit suite now pins both the unmatched-burst gap calculation and the `PatchScience` target adjustment that prevents temporary science refunds.
- `#504` Added headless coverage for Rewind-to-Separation row routing: RP-backed unfinished flights now resolve their child slot from normal rows, non-crashed children keep the legacy temporal controls, disabled slots block before a scene load, and the row-level RP route is pinned ahead of `RecordingStore.CanRewind`.
- Added headless coverage for the recording-finalization cache applier, including identity mismatches, stale-cache rejection, terminal-UT rollback rejection, predicted-tail trimming, authored-data preservation, surface metadata preservation, and terminal orbit stamping.
- Added headless coverage for recording-finalization cache refresh cadence, live-vessel surface/extrapolated/atmospheric-fallback producers, background on-rails cache production and cleanup, active-to-background cache adoption, and UI maneuver-node fallback behavior.
- Added headless scene-exit fallback coverage for live-finalizer precedence, missing-vessel cache application on leaf and active non-leaf recordings, stable-cache override guards, and background cache lookup by recording id.
- Added headless premature-end coverage for background cache application, deletion-UT trimming, confirmed-destruction cache guards, stable-cache missing-vessel classification, and non-scene active crash fallback.
- Added FLIGHT runtime canaries for recording-finalization cache application, deletion-UT trimming, stable background cache application, and active crash fallback, with log-line assertions on the consumer accept signatures.
- Added headless spawn-path audit coverage for `VesselSpawner` route selection and prepared-snapshot validation, plus subdivided walkback interpolation of UT, velocity, and rotation for blocked chain-tip recovery.

### Documentation

- `#526` Updated the auto-record manual checklist and todo entry for the shared time-jump pad-vessel regression and its visible suppression evidence.
- `#546` Updated the auto-record manual checklist and tracked the remaining `#534` gate in the todo doc.
- `#504` Documented the normal-row Rewind-to-Separation affordance so the design spec no longer implies that only the virtual group can invoke a Rewind Point.
- Added a recording-finalization cache manual checklist covering runtime canaries, atmospheric booster deletion, stable background orbiters, scene-exit mid-burns, maneuver-node ignoring, focused crashes, log sweeps, and cadence calibration.
- Updated the spawn audit design note and todo docs to mark the KSC, chain-tip, tree-leaf, and orphan-`ProtoVessel` follow-ups closed.

## 0.8.3

### Features

- `#563` Tracking Station now has a Parsek toolbar button and compact in-scene control surface. The panel exposes the Tracking Station ghost-visibility toggle, shared Recordings and Settings windows, and a small status readout for committed recordings, map ghosts, suppressed entries, and materialized vessels.
- Timeline window now has a `Rewind/FF` filter button that shows only recordings you can currently rewind to or fast-forward to.
- Timeline recording rows now expose the same `W` / `W*` watch control as the Recordings Manager, including disabled states when a ghost is unavailable and a clickable `W*` to stop watching.

### Enhancements

- Map View and Tracking Station custom ghost icons and unpinned hover labels now draw at 80% opacity by default; pinned labels and their icons return to 100%.
- Ghost vessel explosions in flight now use KSP's stock explosion effects and bundled audio, matching stock vessel destruction; KSC keeps the prior custom renderer since the stock system is flight-scene-only.
- Raised the per-recording concurrent-ghost hard cap from 10 to 20 in the flight and KSC scenes. The
  cap bounds how many live clones of one looping recording (primary + overlap) can coexist, so
  doubling it halves the minimum effective looping interval (a 60-second recording's floor drops
  from 6s to 3s). Distance-based LOD is unchanged.
- Consolidated scattered tunables into `Source/Parsek/ParsekConfig.cs`: distance thresholds, ghost
  playback caps and throttles, loop timing, warp thresholds and watch-mode values now live there
  instead of inside the playback engine, KSC and watch-mode code (including a duplicated KSC copy of
  the concurrent-ghost cap). Behaviour-neutral refactor; every constant keeps its value.
- `#473` The `Gloops - Ghosts Only` group is now treated as a permanent root group in the Recordings window: no disband `X`, stale parent assignments self-heal back to root, and the group stays pinned above every other root item whenever it has recordings.
- `#450 B2` Timeline ghost snapshot construction now advances in staged chunks across multiple playback frames instead of instantiating the entire snapshot in one `UpdatePlayback` tick, eliminating the remaining bimodal single-spawn hitch after the B3 lazy-reentry follow-up.
- Kerbals window Mission Outcomes fold headers now bold only the main kerbal name next to the fold arrow, leaving the arrow and folded mission summary in normal weight.

### Bug Fixes

- Flight playback, watch handoff, and ghost map visibility diagnostics now explain skipped or blocked playback decisions without adding per-frame spam.
- Re-Fly relative-frame playback now falls back to the recorded anchor trajectory when a live anchor is unsafe or unavailable, including the case where another ghost's anchor pid resolves to the active Re-Fly target. This keeps other vessels' trajectories ground-relative during Re-Fly, prevents stale-transform watch cutoffs after rewind, suppresses hidden-prime reentry FX bursts, and drops dead-on-arrival controlled children that would otherwise commit `Unknown` 0s rows.
- `#616/#617/#619` Post-merge Re-Fly now suppresses map ghosts that would later enter a relative
  section anchored to the active Re-Fly target, removes or re-defers one already created when it
  crosses into that relationship, keeps the live-anchor fast path for unrelated relative playback,
  delays lazy reentry FX until the ghost has synced, and logs far-away fallbacks and unresolved
  distances clearly.
- `#623` Relative track sections now record both anchor-local frames and planet-relative body-fixed primary frames in v7 sidecars. During active in-place Re-Fly, parent-chain upper-stage ghosts use the body-fixed primary path instead of reconstructing through the re-flown booster/probe, keeping their observed trajectory fixed to the planet rather than at a constant booster-relative offset.
- `#618` Re-Fly merge defaults now resolve optimizer-created parent-chain terminal tips with
  pending-tree context and mark directly connected stale tips ghost-only, preserving the active
  in-place Re-Fly chain. A v0.9.1 follow-up lets materializable tips outside the suppressed Re-Fly
  closure keep their spawn snapshots, adopt an existing source vessel instead of duplicating, and
  materialize again after rewind.
- `#620` Terminal materialization now rejects corrupt vessel snapshots before `ProtoVessel.Load` when they have no `PART` nodes, non-finite surface/orbit metadata, or unrecoverable body/orbit provenance. Flight, KSC, and chain-tip fallback paths now mark those recordings abandoned/ghost-only instead of repeatedly retrying KSP loads that can die with NaN orbits.
- `#588` Flight Map View now allows checkpoint state-vector map ghosts only for orbit-segment gap
  recovery after an SOI/body transition: a current segment still wins, the fallback body must match
  the post-gap body and the UT must be inside the playback window. Accepted and rejected candidates
  are logged with the reason.
- `#586` Ghost map vessel `Set As Target` now sticks instead of being silently dropped by stock KSP. Failed targeting attempts now log a warning with diagnostic state instead of a false success.

- `#574` Already-Destroyed recordings no longer re-run the sub-surface ballistic finalizer on cache refresh. The first Destroyed classification now logs once with body, altitude, and threshold; later refreshes emit a rate-limited skip diagnostic plus refresh summary instead of a repeated WARN storm.
- `#577` Re-Fly session markers loaded from an earlier game session now survive fresh-load scenes where KSP reports UT 0 during validation. The validator still rejects corrupt `InvokedUT` values and now logs current-UT/RP-UT comparisons for both accepts and rejects.

- MergeTree now heals velocity-consistent Background-to-Active handoff gaps by inserting a shared boundary point, preventing Kerbal X-style ghost trajectory pops from section-authoritative merged recordings.
- Follow-up cleanup to `#431/#432`: retired `MilestoneStore.CurrentEpoch` from production branch filtering. Timeline rows, milestone bundling, reward enrichment, revert bookkeeping, and load-time ledger recovery now exclude abandoned branches through recording-tag visibility plus deterministic discard/unstash behavior instead of epoch stamping/filtering.
- `#579` Debris recoveries without an immediate funds event no longer enter the LedgerOrchestrator pending recovery-funds queue, preventing false overflow and rewind-flush warnings after debris-only recoveries.
- `#552` Vessel recovery funds now tolerate stock firing `onVesselRecovered` before the paired `FundsChanged(VesselRecovery)` event. Parsek defers the recovery request and pairs it when the funds event arrives, preferring vessel-name matches over nearest-UT, warning on ambiguous ties, and evicting unclaimed requests on scene switches, rewind boundaries, and save loads.
- `#553` Untagged lifecycle events (contract accept/complete/fail/cancel, tech, part purchase, crew hire, milestone, strategy activate/deactivate, facility upgrade) now forward directly to the ledger even in FLIGHT, so launch-site events that occur before any Parsek recording owner exists do not get stranded only in `GameStateStore`. Tagged FLIGHT teardown events remain protected by the non-empty recording tag gate.
- `#555` Tracking Station orbit-source diagnostics now report visible-segment, terminal-orbit, state-vector fallback, endpoint-conflict, and already-materialized decisions with endpoint/seed metadata. Startup and lifecycle scans now aggregate repeated skip reasons while preserving the first detailed sample for each source/reason, and map-visible window fallback logs use shared rate-limit keys to avoid per-vessel spam.
- Flight Map View ghost map vessels now fill sparse recorded-orbit gaps with terminal-orbit fallback only when no track section covers the current UT, keep existing map vessels alive through that fallback instead of tearing them down between segments, and suppress map ghosts once the matching real vessel has materialized.
- Warp-deferred final vessel spawns now flush as soon as warp ends even when the survivor endpoint is outside the active vessel's physics bubble, so landed/splashed/orbiting survivors materialize at mission end after a rewind + fast-forward.
- `#551` Tracking Station ghost creation now consumes the same map-presence source decision as Flight Map View, including visible segment priority, state-vector fallback, terminal-orbit endpoint checks, endpoint-conflict skips, and suppression once the real vessel has materialized.
- `#561` Tracking Station ghost clicks now clear KSP's selected vessel before blocking
  Fly/Delete/Recover, so a stale asteroid/comet selection can no longer be flown after focusing a
  materialized Parsek vessel. Terminal-orbit ghosts need an endpoint-aligned orbit seed (or their
  own terminal orbit when nothing conflicts), and creation logs report the real orbit SMA.
- `#557` Initial science and reputation seeds now prefer captured game-state baselines (including legitimate zero values) over live KSP singleton balances. A zero seed is now authoritative instead of being upgraded later from future live state, so rewind/cutoff recalculations no longer turn post-launch science or reputation into UT0 budget.
- `#558` Rewind/cutoff resource patching now shows cashflow-projected spendable funds and science at the top bar instead of the gross current balance or a blunt full-future spend subtraction. Future spendings only reserve current headroom when the projected balance would dip below the current value, future earnings before those spendings can cover them without inflating current spendability, and reputation stays a current-UT running value with no reservation.
- `#559` Rewind/cutoff patching now restores the R&D tech tree to the nodes researched at the selected past UT, gated strictly on the rewind path so live unlocks after the latest baseline are preserved.
- `#556` Tracking Station `buildVesselsList` finalizer now suppresses only the known ghost ProtoVessel missing-orbit-renderer NRE shape, using the first failing missing-renderer vessel plus the stock IL offset when available; unrelated or ambiguous stock exceptions are warned with vessel-context counts and left visible.
- `#562` Tracking Station ghost-selection clearing now also zeroes the previously selected vessel's `orbitRenderer.isFocused`/`drawIcons` and detaches its patched-conics solver before nulling the private `selectedVessel` field, so focusing a Parsek ghost no longer leaves the earlier real-vessel orbit focus and patched-conics state latched without re-entering stock `SpaceTracking.SetVessel`.
- `#564` Tracking Station ghost selections now open a Parsek-owned ghost action panel with safe Focus, Target, Recording details, and a selected-recording-only Warp to Spawn action keyed by stable recording ID; the panel refreshes action eligibility every GUI frame, and when that ghost resolves, Target and map Focus now hand off to the spawned real vessel, while stock Fly/Delete/Recover remain explicitly blocked and the private KSP selected-vessel field is still cleared on every ghost block.
- Timeline initial-resource rows now respect the save mode: Sandbox hides resource seed rows entirely, and Science mode shows only the science baseline instead of zero funds/reputation noise.

### Tests

- Added focused coverage for the new playback visibility diagnostics.
- Added post-merge Re-Fly regressions for GhostMap create-time lookahead/update-time suppression, relative-anchor source selection and recorded fallback, v7 relative body-fixed-primary sidecar round-trips, optimizer trimming of relative body-fixed frames, unresolved zone-distance formatting, hidden-prime lazy reentry suppression, parent-chain terminal tip merge defaults, and corrupt terminal spawn snapshot quarantine.
- `#586` Added log-capture regressions and a live KSP runtime canary for verified ghost-map targeting.
- Added focused regressions proving hidden old-branch events stay out of milestones, timeline legacy rows, reward write-back, and ledger recovery for recording-visibility reasons rather than `CurrentEpoch` checks, and updated the remaining fixtures that previously mutated `MilestoneStore.CurrentEpoch`.
- `#552` Added recovery-pairing regressions for callback-before-funds-event ordering, the no-paired-event deferral path, vessel-name-preferred pairing over nearest-UT, ambiguous-tie warning, lifecycle-boundary staleness eviction, and queue-overflow threshold warning.
- `#553` Added direct-ledger forwarding predicate coverage for tagged teardown suppression, untagged KSC events, and untagged pre-recording FLIGHT events across tech, part-purchase, crew-hire, milestone, strategy activate/deactivate, and facility upgrade handlers, plus an evt.recordingId-vs-resolver drift test.
- `#555` Expanded `GhostMapPresenceTests` log assertions for segment and terminal source decisions, endpoint-conflict skips, already-materialized suppression, endpoint seed diagnostics, and aggregated repeated Tracking Station skip reasons.
- `#551` Added headless parity coverage for Map View versus Tracking Station source decisions, state-vector Tracking Station ghosts, endpoint-conflict skips, and materialized-real-vessel suppression.
- Added headless coverage for Flight Map View terminal-orbit fallback across sparse orbit/coast gaps, existing map-vessel fallback updates, materialized-real suppression, legacy sparse-point coverage, and a warp-deferred survivor-spawn regression.
- `#557` Added a rewind cutoff regression based on the April 23 log package shape: funds stay on the seed-minus-rollout path, while zero baseline science/reputation remain zero even when future science earnings, tech spending, and reputation milestones exist later in the ledger.
- `#558` Added rewind affordability regressions for science and funds covering future spending reservation and the matching future-earning-before-future-spending case that preserves current headroom.
- `#559` Added `PatchTechTree` log-assertion coverage for the skip paths (no target set, missing R&D singleton, reflection failure) plus the existing `BuildTargetTechIdsForPatch` baseline/affordability/rehydration coverage.
- `#561` Added headless coverage for Tracking Station private-selection clearing, terminal-orbit-only ghost seed resolution, and the conflicting-endpoint skip that prevents repeated unseedable terminal-orbit ghost creation attempts.
- `#560` The default solution build now compiles the deployable `Parsek` plugin project only, avoiding SDK 6.0's parallel solution-build false exit `1`; full test validation remains `dotnet test Source\Parsek.Tests\Parsek.Tests.csproj`.
- `#556` Added headless coverage for known ghost NRE suppression plus earlier/later non-ghost missing-renderer mixes, different-stock-offset, unrelated-exception, and prior-stock-null `buildVesselsList` exception handling.
- `#562` Added a headless regression that pins `GhostTrackingStationSelection.TryClearSelectedVessel` to the deselection-only orbit-renderer/patched-conics path and asserts it does not invoke stock `SetVessel` on the cleared selection.
- `#563` Added headless Tracking Station control-surface UI coverage for status counts, compact labels, ghost-visibility setting application, and reuse of the shared Recordings/Settings window wiring.
- `#554` Added deterministic Tracking Station runtime canaries for scene entry, synthetic orbital ghost show/hide/recreate, ghost object count/no exception spam, and a manual materialized-vessel Fly stale-selection check that first proves ghost selection clears stale private stock selection before driving `Fly`. Release bundle validation now has a `release-tracking-station` profile that fails missing required TS rows and documents the optional Fly row when it was not captured.
- `#564` Added headless action-presentation coverage for safe ghost actions, blocked stock actions, chain ghosts without committed recording rows, repeated stale stock asteroid/comet selection clearing before ghost interactions, the single-recording Warp to Spawn path, stable recording-ID lookup after raw index changes, and the Focus/Target handoff eligibility checks used when a Tracking Station ghost resolves.
- `Bug278FinalizeLimboTests` now pins the orbit-only terminal-body heal path: a leaf with a stale `TerminalOrbitBody` but only orbit-segment evidence heals to the segment body and emits the `PopulateTerminalOrbitFromLastSegment: healed stale cached terminal orbit` log line.
- The last xUnit smoke/assertion follow-ups now catch headless `ParsekUI.Cleanup()` teardown in the KSC wiring smoke test and anchor the Bug219 negative log checks to the full production log prefix instead of the overlapping `ShouldPopulate...` diagnostic.
- Headless landed snapshot-repair coverage now survives Unity pseudo-null `CelestialBody` fixtures all the way through the real `REF` rewrite path instead of bailing out before the repaired surface orbit node is written.
- The last SOI attitude xUnit follow-up now compares normalized quaternion rotation equivalence by absolute dot product, so exact `q` / `-q` handoff matches no longer fail just because the same world rotation chose the opposite sign.
- The predicted-tail flat-fallback regression now appends its extra orbit segment at the end of the fixture's real checkpoint payload instead of seeding a pre-track timestamp, so the test again asserts the intended "tail beyond sections" shape instead of a malformed earlier segment.
- Remaining xUnit follow-ups now match the exact `PopulateTerminalOrbitFromLastSegment` log prefix, keep `ParsekUI` opaque-style teardown headless-safe through the whole cleanup path, and resolve body-index seam overrides by reference so the landed spawn-repair fixture rewrites `REF` through the real production seam.
- Terminal-orbit preserve tests now match the exact `PopulateTerminalOrbitFromLastSegment:` log prefix, and the orbital-frame continuity regressions now compare canonicalized normalized rotations instead of raw non-unit quaternion tuples.
- Headless spawn-validation seam tests now install the body-index override in the landed surface-repair fixture and verify the private production body-index resolver directly, so the xUnit coverage actually exercises the same REF rewrite path that spawn repair uses.
- Headless body-index seam coverage now treats synthetic `CelestialBody` fixtures by reference instead of Unity-style null semantics, so the xUnit resolver override again drives landed snapshot repair through the real production `REF` rewrite path.
- Headless `ParsekUI` cleanup now ignores Unity GUI-object teardown calls that are unavailable in plain xUnit, and the title-color regression now exercises the pure normalization helper instead of constructing `GUIStyle` in a non-Unity process.
- Headless scene-exit finalization tests now skip the live incomplete-ballistic extrapolator when Unity `FlightGlobals` is unavailable, and `TryApply()` now treats escaped headless `SecurityException` / `TypeInitializationException` probes as the same guarded decline path so xUnit reaches its real fallback assertions instead of dying in engine startup.
- Headless snapshot-validation tests now resolve both snapshot `ORBIT.REF` and the later endpoint-body repair lookup through test seams, and the production fallback now declines cleanly if Unity's body registry still fails to bootstrap, so xUnit can verify endpoint-body repairs and mismatch rejection without booting `FlightGlobals`.
- Spawn-rotation helper coverage now lives in ten `SpawnRotation` in-game tests, so the suite still checks real Unity quaternion semantics without asking headless xUnit to execute `Quaternion.Euler`.
- Endpoint-body resolution no longer lets a same-UT point lose to a stale terminal orbit on another body, and the rejection now logs the conflicting bodies and UTs instead of silently picking the cached orbit.
- `#520` `FinalizeIndividualRecording` now preserves a correct cached terminal-orbit body when the last point shares a conflicting later segment's start UT on another body, and the finalize regressions now pin both the preserve path and the stale-tuple heal-from-matching-body follow-up without changing the shared load/backfill helper rules.
- Landed-tail trimming now ignores identity terminal rotations when matching a stable surface tail, so recordings with a perfectly upright terminal pose still trim instead of treating identity as a mismatched authored rotation.
- Text trajectory sidecars now preserve predicted orbit segments even for legacy format versions, so old-format round-trips no longer silently drop `isPredicted`.
- Flat-binary fallback detection now checks only the extension suffix beyond track-section payload, so predicted tails past the section-authoritative checkpoint set still serialize through the intended flat fallback path.
- Endpoint-aligned spawn-orbit tests now keep terminal-orbit fallback constrained to the resolved endpoint body, surface terminals no longer reuse stale terminal-orbit tuples, and spawn-validation logs include both the caller context and vessel name.
- `#488` Quickload-resume in-game helpers now drive the stock `FlightDriver.StartAndFocusVessel` resume path instead of a bare `LoadScene(FLIGHT)`, and they now skip early on a missing/empty `quicksave.sfs` before attempting the scene reload.
- Release-closeout evidence bundles now have a dedicated `scripts/validate-release-bundle.py` gate that fails when required artifacts are missing, `log-validation.txt` did not pass, or required runtime rows are absent / not `PASSED`.
- Added direct sidecar-codec coverage for `SnapshotSidecarCodec` and `TrajectorySidecarBinary`, including probe metadata, checksum/error paths, section-authoritative layout checks, and flat-fallback round trips.
- Added direct fluent-builder coverage for `VesselSnapshotBuilder` and `RecordingBuilder`.
- `scripts/test-coverage.ps1` now bootstraps missing Windows `dotnet` path variables and clears stale coverage artifacts before each run, so the coverage job fails on the real restore/build/test problem instead of environmental path drift or leftover files.
- `scripts/test-coverage.ps1` now validates the non-Cobertura report formats structurally, applies stricter metadata/content checks to the emitted Cobertura report, and preserves `dotnet test`'s native exit code when report validation is blocked.
- `#484` Terminal-orbit backfill now keeps an already-correct cached orbit instead of needlessly rewriting it, and the preserve/heal logs stay stable across comma-decimal locales.
- `#482` Added xUnit coverage for recording-path validation log routing, including the dedicated production-`WARN` branch and the explicit test-context `VERBOSE` branch (now including invalid file-name chars).
- Added spawn-rotation regressions for the format-v0 surface-relative ProtoVessel path, including SpawnAtPosition node-prep coverage for Kerbin/Mun fixtures, snapshot-override rotation rewrites, terminal-surface-pose precedence, and the surface-only fallback gate.
- Headless finalization/body-registry fallbacks now walk wrapped `FlightGlobals` bootstrap failures without poisoning later live caches, and the in-game spawn-rotation suite now pins that ProtoVessel rotation writes do not need a resolved body transform.
- Post-walk partial-tracker integration coverage now seeds recording-scoped events consistently, so the test again isolates the intended science mismatch instead of tripping a spurious reputation warning.
- Legacy endpoint backfill now preserves exact-boundary terminal-orbit decisions, and headless surface snapshot repair can resolve body indexes through the same test seam instead of depending on live `FlightGlobals.Bodies`.
- Recording-store writes now keep legacy flat-sidecar predicted segments without leaking `isPredicted` into legacy track-section checkpoints, and flat-tail fallback detection again accepts real appended suffixes instead of rejecting them for unrelated monotonicity.
- Post-walk partial-tracker xUnit coverage now expects the current summary log shape, including the explicit `compared=` and `cutoffUT=` fields that production already emits.
- Legacy recording-store checkpoint serialization now omits `isPredicted` before v5 unless the file is writing the flat trajectory payload itself, which restores the old track-section contract without re-breaking legacy predicted-tail round-trips.
- The partial-tracker post-walk integration fixture now pins the full summary log contract instead of the older pre-`compared=` format, so it only fails when reconciliation behavior changes rather than when the summary text grows new stable fields.
- Ballistic orbital-frame reconstruction now canonicalizes quaternion sign at the encode/decode seam, so SOI handoffs and scene-exit predicted tails preserve the same raw rotation components instead of bouncing between equivalent signs.
- Long-horizon sea-level impact scans now keep one cutoff step past the predicted crossing when they narrow the sampling window, so real impacts still produce a sign-change bracket instead of escaping as `Orbiting`.
- Post-merge xUnit fixture follow-ups now keep internal restore-mode coverage and facility-upgrade event seeding aligned with the current production enums, so `Parsek.Tests` builds cleanly on top of merged `main`.
- `#487` Added an in-game `TestRunner` regression that drives the scene-reset + missing-skin path, clears any preexisting cache before the initial build, and asserts lagging hover/focus/active states fall back to the ready normal window background instead of caching a transparent frame.
- `#487` Followed the same guarded opaque-window rebuild and missing-state fallback into the shared `ParsekUI` window-style cache, so the Settings-hosted Test Runner and other Parsek windows no longer bypass the original Ctrl+Shift+T transparency fix.
- `#487` Hardened both the global shortcut runner and shared Parsek windows against scene-transition IMGUI tint leakage by normalizing `GUI.color` / `GUI.backgroundColor` / `GUI.contentColor` during window draws, and added a focused `TestRunner` regression that verifies the neutralized draw helper restores the prior GUI colors afterward.
- `#461` Added in-game loop-cycle reuse visibility regressions that drive the full `UpdatePlayback -> UpdateLoopingPlayback` boundary path, pinning both the same-frame visible reactivation case and the hidden-by-zone deferred/inactive case.
- `#478` `RuntimeTests.MapMarkerIconsMatchStockAtlas` now skips outside `FLIGHT` and `TRACKSTATION` instead of failing in `EDITOR`, `MAINMENU`, and `SPACECENTER`, so the runtime test only asserts `MapView.fetch` where that API actually exists.
- `#480` Strategy lifecycle in-game regressions now wait for stock strategy hydration to stabilize before probing activation, so the SPACECENTER career tests fail with targeted readiness diagnostics instead of early `NullReferenceException`s.
- `#481` `RuntimeTests.TimeScalePositive` now distinguishes real zero-timescale failures from stock pause windows, so the SPACECENTER flake no longer reports paused frames as broken time progression.
- `#472` Added unit coverage for watch-camera retarget angle resolution so preserved pitch/heading stays pinned to the same world orbit direction across ghost handoffs.
- `#474` Added runtime coverage for fresh ghost watch-pivot centering and ghost audio re-anchoring / stereo-default configuration.
- `#475` Added regressions for exact-boundary endpoint-body persistence, malformed-snapshot spawn refusal, remaining ghost-body alignment paths, and stale surface-site label cleanup during snapshot repairs.
- Added `BallisticExtrapolator` regressions for zero-progress SOI guardrails, long-horizon surface-scan narrowing, explicit surface-coordinate injection, and the new start/fallback/terminal logging paths.
- `#476` Added unit and integration coverage for tracker-unavailable post-walk/commit-time earnings reconciliation, including full sandbox-style skips and partial per-resource gating.
- `#477` Added unit coverage for coalesced same-UT milestone windows on both the matching path and the missing-event warning path.
- `#462` Added a regression for mixed null-tagged/tagged post-walk milestone windows so legacy siblings cannot reclaim ownership of a tagged `Progression` burst purely because they appear earlier in the ledger.
- `#469` Added post-walk reconciliation regressions for pruned milestone history, stale pre-live-event history after an epoch bump, invariant-culture WARN formatting, and the still-live missing-event warning path.
- `#467` Added `GameStateRecorder` regression coverage for near-threshold `ReputationChanged` deltas, including the stock-rounded `+/-0.9999995` shape and a control case that still ignores clearly sub-threshold reputation noise.
- Added focused scene-exit finalization regressions for rejected hook outputs, decline diagnostics, ghost-only surface metadata preservation, and preservation of hook-authored terminal-orbit metadata.
### Documentation

- Added `docs/parsek-recording-finalization-design.md` and `docs/dev/done/plans/recording-finalization-reliability.md`. Specifies the terminal-state/synthetic-tail reliability contract for scene exit, crash, vessel unload/delete, and background recording end paths that Rewind-to-Separation depends on.
- Added the Tracking Station audit action plan (`#551`-`#556`) covering Map View lifecycle parity, a TS control surface, safe ghost actions, TS runtime coverage, orbit-source diagnostics, and the broad `buildVesselsList` finalizer.
- `#558` Updated the game-actions design document to define top-bar funds/science as current-UT cashflow-projected spendable resources and to clarify that rewound R&D state locks future tech nodes while keeping their future costs in the projection.
- Added `docs/dev/test-coverage-matrix.md`, a current-tree subsystem matrix that maps major Parsek areas to their headless xUnit, in-game runtime, `KSP.log` validation, and manual coverage surfaces.
- Release-closeout docs now define three named evidence bundles and require `collect-logs.py`, `validate-ksp-log.ps1`, and `validate-release-bundle.py` to pass on each retained packet.
- Release-closeout docs now require the `.claude/CLAUDE.md` deployed-DLL verification recipe before trusting in-game evidence, so a stale `GameData/Parsek/Plugins/Parsek.dll` does not produce false-pass runtime bundles.
- README now lists KSP Community Fixes in the Supported Mods table. KCF is fully compatible with Parsek; it replaces the body of `VesselPrecalculate.CalculatePhysicsStats` for performance, and Parsek's recording postfix on the same method composes cleanly.

### Bug Fixes

- Simple ghost map/tracking-station marker labels now appear on icon hover again, while left-click still pins or unpins the label and non-left clicks continue to pass through to stock handlers.
- Ballistic orbital-frame storage now normalizes as well as canonicalizes the saved quaternions, so SOI handoffs keep the same represented world attitude instead of drifting when a frozen playback rotation started as a scaled quaternion.
- Hyperbolic predicted segments now reconstruct true anomaly with a quadrant-safe formula, so parent-body SOI handoffs keep the same boundary state and frozen playback attitude instead of folding the new segment onto the wrong outbound branch.
- Hyperbolic predicted segments now keep periapsis orientation even when the parent escape orbit is equatorial, so SOI handoffs no longer serialize the parent segment with `argumentOfPeriapsis = 0` and then reconstruct the wrong start state and frozen attitude.
- Body-index repair now falls back to explicit reference/name scans over the loaded body list when the test seam or Unity equality path cannot resolve a `CelestialBody` directly, so landed snapshot repairs can still rewrite `ORBIT.REF` deterministically in both live KSP and headless seam tests.
- Flat-trajectory extension detection now accepts a real appended orbit-segment suffix immediately after the rebuilt checkpoint payload, so current-format predicted tails beyond track sections still take the intended flat-binary fallback path while malformed suffixes keep failing closed.
- Session-merge flat-copy preservation now requires a safe appended suffix beyond the rebuilt track-section payload, so duplicated or non-monotonic flat tails fall back to track-section rebuild instead of leaking bad copies into merged recordings.
- Incomplete-ballistic scene-exit finalization now only caches permanent `FlightGlobals` probe failures, so a transient `ready=false` teardown frame cannot disable later live finalization in the same KSP session.
- `#489` Incomplete ballistic recordings no longer freeze at scene exit. Ghosts now continue suborbital, descent, and flyby coasts to their natural endpoint instead of stopping mid-air.
- Patched-conic snapshot capture now fails closed when a predicted patch has no reference body or the private solver `patchLimit` hook is unavailable, logs those conditions explicitly, and reports truncation as a boolean tail flag instead of a pseudo-count.
- `#486` Quickload after a runway takeoff no longer leaves stale future samples or fake save/load discontinuity warnings in the merged recording tree.
- `#482` KSP.log no longer accumulates spurious recording-id rejection WARN lines during test runs, while real invalid ids in live save/load/delete paths still log at `WARN`.
- `#487` The Ctrl+Shift+T test runner window now defers opaque-style rebuilds until the destination scene's IMGUI skin exposes a real normal window background, and any lagging hover/focus/active variants fall back to that ready background instead of being cached as transparent states. Scene-reset cleanup also destroys the copied opaque textures before rebuilding to avoid leaking them across repeated transitions.
- `#463` Deferred warp-end spawns now replay already-due `FlagEvents` for the spawned recording, so flags planted mid-recording still materialise even if you time-warp past that recording while watching something else.
- `#466` `RecalculateAndPatch` now defers KSP state patching while a live, active, or pending flight tree is still uncommitted, so mid-flight/load-time recalculations no longer snap funds back down to the committed-ledger target. Discard paths now explicitly recalculate once the pending tree is gone.
- `#470` Funds recalculation no longer logs `FundsSpending: -0, source=Other` for zero-cost replay entries during module walks. The no-op action still participates in affordability/balance tracking; only the useless VERBOSE line is suppressed.
- `#471` Gloops recordings now commit with looping off by default, so fresh ghost-only captures stay idle until you turn looping on and then follow the normal auto loop timing.
- `#472` Watch-mode camera retargets now preserve the current pitch/heading when follow rebinds to a replacement ghost, eliminating the visible camera jerk on loop/overlap handoffs, quiet-expiry primary rebinds, and stock vessel-switch re-targets.
- `#474` Ghost audio now recenters on the fresh watch pivot instead of staying on off-axis part transforms, and ghost sources use a softer 3D blend so Watch mode no longer hard-pans loops or one-shots into a single speaker.
- Ghost audio now uses distance-aware priority tiers when Unity hits the voice cap: explosion one-shots stay at normal game-sound priority, ghost rocket loops outrank other ghost loops, quieter ghost engines outrank jets, and the 4-loop ghost cap is enforced at runtime so late-activating engines are not discarded at build time.
- Ghost activation-start resolution no longer casts `IPlaybackTrajectory` back to `Recording`. `GhostPlaybackEngine` now resolves the first playable payload time through a shared interface-only bounds helper, keeping the standalone ghost boundary concrete-type-free and adding non-`Recording` regression coverage.
- `#475` Endpoint-body decisions now persist across finalize/save/load, malformed spawn snapshots are repaired or refused instead of silently defaulting to Kerbin, remaining ghost builders honor the same endpoint-aligned body/orbit decision as real spawns, and snapshot situation repairs clear stale surface site labels.
- `#476` Post-walk and commit-time earnings reconciliation now skip sandbox / tracker-unavailable resource legs instead of comparing against zeroed stock stores. When funds, science, and reputation tracking are all unavailable, Parsek emits a one-shot VERBOSE skip line instead of flooding `KSP.log` with false `store delta=0.0` and `no matching event` WARNs.
- `#477` Post-walk milestone reconciliation now compares coalesced `Progression` bursts once per window instead of attributing the summed funds/rep delta to each individual `MilestoneAchievement`. Same-UT milestone bursts now log grouped ids/counts, eliminating the misleading 2x / 3x `expected=` warnings while preserving correct aggregate matching.
- `#462` Post-walk milestone reconciliation now prefers tagged recording-scoped actions over null-tagged legacy siblings when picking the owner of a mixed-scope `Progression` window, closing the remaining order-dependent false-positive WARN where a legacy row could re-fold another recording's delta back into `expected=`.
- `#468` Post-walk science reconciliation now matches `ScienceTransmission` across the owning recording span for end-anchored committed `ScienceEarning` rows.
- `#483` Science captured before takeoff now reconciles correctly later in the same flight instead of falling into repeated false science-warning loops in `KSP.log`.
- `#469` Post-walk earnings reconciliation now skips ledger history the live `GameStateStore` can no longer represent after milestone pruning or epoch changes, eliminating false `"no matching FundsChanged keyed 'Progression'"` WARNs against already-processed milestone rewards while preserving live-tail mismatch detection.
- `BallisticExtrapolator` now drops the dead `EventCandidate.BodyName` path, removes the duplicate body-radius assignment, guards zero-progress SOI handoff loops, narrows long-horizon cutoff scans around sea-level/periapsis candidates, and emits explicit start / SOI / fallback / horizon / terminal diagnostics instead of failing silently.
- `#464` Timeline Details no longer renders duplicate gray legacy milestone / strategy lifecycle rows when a matching ledger `GameAction` exists at the same UT and key; the view now keeps the richer action entry and suppresses only the redundant legacy shadow row.
- `#465` KSC ghost engine/RCS audio now pauses with the stock ESC menu and resumes on unpause. KSC now latches the pause state before replaying runtime part events, so ghosts spawned while ESC is open stay silent instead of restarting looped engine/RCS audio or one-shot part-event audio; tracking-station ghosts were checked and remain map-only (no `AudioSource`s there to pause).
- `#467` `ReputationChanged` no longer drops stock `+1`/`-1` reputation deltas that arrive as `0.9999995`/`-0.9999995` due to float rounding, so records-milestone reputation legs now reconcile instead of falsely warning as missing.
- `#479` Stable-terminal finalize re-snapshots now normalize unsafe cached `sit` values on the fresh `BackupVessel()` snapshot before persisting it, so one-frame situation lag no longer leaves `FLYING` / `SUB_ORBITAL` in landed, splashed, or orbiting sidecars.
- Incomplete-ballistic scene-exit finalization now rejects unset/invalid terminal states and retrograde `terminalUT` results, logs real-hook declines, preserves hook-authored terminal-orbit metadata, and explains ghost-only surface metadata preservation instead of silently clearing it.
- `#485` The SPACECENTER strategy-lifecycle readiness probe now waits for stock strategy hydration to settle before deciding whether to fail or skip, and it reports bounded settle/timeout summaries instead of per-strategy exception spam. Unexpected probe failures still log full stack traces.

---

## 0.8.2

### Features

- In-game test results file (`parsek-test-results.txt`) now preserves per-scene history so KSC and Flight runs accumulate instead of overwriting each other.
- New **Gloops Flight Recorder** window for manual ghost-only recordings (Start/Stop, Preview, Discard). Ghost-only recordings auto-commit with looping on, run parallel to auto-recording, and get an X delete button in the recordings table.
- `#385` New **Kerbals** window (reserved crew, active stand-ins, retired stand-ins) opened from the main Parsek window; Retired Stand-ins removed from the Timeline footer.
- `#415` Kerbals window shows a **Per-Recording Fates** section - which recording each kerbal appeared in, color-coded by end-state (Aboard / Dead / Recovered).
- `#415-1` Per-Recording Fates entries are foldable per kerbal with a compact `N missions - X Dead, Y Recovered, Z Aboard` summary.
- `#415-2` New chain topology view in the Kerbals window replaces the flat Reserved / Active / Retired sections with a per-owner collapsible tree.
- `#416` New **Career State** window (Contracts / Strategies / Facilities / Milestones tabs) with "current" vs. "at timeline end" columns. Kerbals mission-outcome rows are now clickable and scroll the Timeline to the matching recording.
- `#388` New **Show ghosts in Tracking Station** toggle (Settings → Ghosts); sticky across rewind, quickload, and KSP session restart.
- `#389` Timeline and Recordings windows now share a time-range filter with quick presets (Last Day, 7d, 30d, This Year, All) and a custom-range dual-slider. A filter indicator with a Clear button stays visible in the Recordings table.
- Added an **L** (loop toggle) button next to R on the timeline for loopable recordings; active loops show green text.

### Enhancements

- Real Spawn Control proximity gate tightened: candidate range cut from 500 m to 250 m and a new <=2 m/s relative-speed requirement (derived frame-agnostically from the change in active-vessel/ghost separation between scans), so fast-forward only offers ghosts you have actually rendezvoused with.
- `#450 B3` Ghost spawn hitch reduced on reentry-capable recordings: the reentry-FX build is now deferred until the ghost actually enters atmosphere above Mach 1.2. Orbital-only and sub-Mach-1.2 trajectories skip the build entirely; a per-session `deferred / buildsAvoided` counter in the diagnostics health line shows how often the deferral saved real build work.
- Map view ghost icon right-click now pins the label (stock behavior) instead of opening the Parsek menu. Left-click still opens the menu.
- `#386` Ghost map and tracking station icons now hide their label by default and toggle it with a left click on the icon; hover no longer reveals the label, and non-left clicks pass through to stock handlers.
- Gloops Flight Recorder window keeps its three buttons (Start/Stop, Preview, Discard) in fixed positions across states, graying out unavailable actions instead of rearranging them.
- `#416` Recordings table header and body columns now line up across recording, group, and chain rows. Row index numbers sit under the `#` character, buttons (G/W/FF/R) and the Period input are 10 px inset from the cell left, and body text indents 5 px to match header text.
- Replaced the four sampling sliders with a single **Recorder Sample Density** setting (Low / Medium / High). Legacy slider-based saves migrate to the nearest preset on load.
- `#375` Demoted chatty per-appearance `GhostAppearance` logs from Info to Verbose.
- `#378` Added a rate-limited warn when on-save monotonicity rebuild exceeds 5 ms on a single recording, so save-time stutter is visible in `KSP.log`.
- `#449` Merger boundary-discontinuity warnings now include inter-section `dt=`, velocity-implied gap, and a `cause=` tag so quickload-resume stitches are distinguishable from real recorder bugs in `KSP.log`.
- `#376` Documented the dual-storage invariant for auto-assigned standalone group names.
- Gloops Flight Recorder window now has a Close button at the bottom, matching other Parsek windows.
- Recordings window opens wider by default (1280 px) so more columns fit without a horizontal scroll; the Info-expanded width scales up to match.
- Group column in the Recordings table widened to match the Loop column so the G and X buttons sit under the header.
- Main Parsek window now has a Close button in the footer, inline to the right of the version text (which moved from the right to the left).

### Tests

- `T68` Added cleanup-order unit coverage for watch-mode exit-before-destroy, plus in-game regressions for watch-cleanup and low-altitude Kerbin ghost spawn exception containment.
- `#458` Added a binary sidecar regression test for duplicated flat-prefix loads and expanded the in-game committed-recording monotonicity failure to report track-section prefix/source diagnostics.
- `#371` Added a `MergeInto` continuous-EVA boundary merge round-trip test plus an assertion that the optimizer rejects orbital-phase pairs.
- `#384` Added the Learstar A1 S16 mission to the `DefaultCareer` fixture so `InjectAllRecordings` covers a far-away / map-view recording.
- `#399` Regression tests for `ScienceModule.ComputeTotalSpendings` at duplicate UTs.
- `#390` 10 unit tests for `GameStateStore.PruneProcessedEvents` and `MilestoneStore.GetLatestCommittedEndUT`.
- `#391` 6 unit tests for `GameStateStore.RebuildCommittedScienceSubjects`.
- `T67` Replaced the skipped Unity-GameObject xUnit priming test with an in-game runtime equivalent.
- `T63` Pinned `KerbalsModule.ApplyToRoster` real-roster Remove path in `KerbalLoadDiagnosticsTests`.
- `T66` In-game runtime regression for fresh watch-entry camera orientation (canonical pitch/heading, no 180° flip).
- `T61` Two hydration-salvage regression tests covering `RestoreHydrationFailedRecordingsFromPendingTree` and mixed subset-restorable trees.
- `#365` Unit coverage for v2/v3 binary sidecar reader bounds and full codec round-trip matrix.
- Added runtime in-game test for strategy lifecycle Harmony patch capture (#439 Phase A follow-up).

### Documentation

- `T61` Refreshed the live storage rebaseline against the April 14-16 playtest bundles.

### Bug Fixes

- Looping recordings whose ghost never built (missing vessel snapshot) no longer spam `ReusePrimaryGhostAcrossCycle ... null ghost` WARNs every frame in `KSP.log`; the skip branch now advances the cycle counter so the condition logs at most once per rate-limit window.
- Demoted the chatty `CameraFollow Camera pivot recalculated` line from Info to VerboseRateLimited; it was firing thousands of times per session on any recording with part visibility changes.
- Fix #439B: strategy activate setup cost reconciliation now covers Funds, Science, and Reputation legs, closing the known limitation that shipped with #439.
- `#438` Commit-time earnings reconciliation now correctly accounts for contract advances and facility upgrade/repair deltas, eliminating spurious WARNs when those actions land inside a recording's commit window.
- `#406 follow-up` Looping ghosts now reuse the same ghost GameObject across loop-cycle boundaries instead of destroying and rebuilding, eliminating the remaining ~21 ms per-cycle hitch on flight recordings with reentry FX. Per-cycle mutable state (engine throttle, RCS power, robotic servo, char intensity, reentry intensity) resets to the fresh-spawn baseline so the new cycle does not inherit stale readings.
- `#459` Between-run timeline ghost cleanup now rebinds stock camera targets off the watched ghost before teardown, then exits watch mode; `Sun.LateUpdate` also defensively short-circuits once on a missing/destroyed stock target instead of flooding `KSP.log` with per-frame `NullReferenceException`s.
- `#458` Binary `.prec` flat-fallback loads now run the malformed-prefix healer against track-section data, logging `healed=true/false` with pre/post counts and marking healed recordings dirty so the corrected sidecar flushes back out on the next save.
- `#456` Reserved crew are now placed in the tightest-fit same-name part when the snapshot's part pid can't be matched (e.g. after launching a new vessel that reuses a showcase ghost's part), preferring a 1-seat cockpit over a larger cabin.
- `#455` `PatchMilestones` no longer spams thousands of `repeatable node '<Body>/<Name>' is missing stock record fields` WARNs on every recalculation; one-shot per-body progress nodes (`Bop/Orbit`, `Dres/Flight`, …) now correctly fall through to the one-shot patch path instead of being short-circuited by the repeatable-record branch.
- `#387` Ghost map icons for `DeployedScienceController` and `DeployedGroundPart` now render the stock icon instead of the generic diamond fallback; their sprites live on separate atlas textures that the single-atlas init path used to silently reject.
- Loop period cells now show the runtime-effective overlap cadence when the 10-ghost cap raises a recording's launch cadence; clamped rows render in amber, explain the clamp in the Recordings window tooltip area, and still preserve the raw stored value when you start editing.
- Overlap cadence clamping now snaps directly to the minimum cap-safe cadence instead of overshooting in powers of two.
- Fix #440: post-walk reconciliation now covers strategy-transformed and curve-applied reward types (contract complete/fail/cancel, milestone, reputation earning/penalty, KSC-path funds/science earning), emitting a warning when post-walk derived values diverge from observed KSP deltas.
- Fix #440B: commit-time earnings reconciliation (`ReconcileEarningsWindow`) now reads post-walk `Transformed*` / `EffectiveRep` / `EffectiveScience` reward fields, matching the rewind-path post-walk hook and closing a latent double-WARN on future non-identity reward transforms. Also silences a false-positive subject-cap WARN that fired on capped science subjects.
- `#462 partial` Earnings reconciliation now scopes `FundsChanged` / `ReputationChanged` / `ScienceChanged` events by `recordingId`, so sibling recordings at the same UT no longer fold each other's `Progression` deltas into a WARN. Null-tagged legacy/recovered actions still match tagged store events.
- Fix #439: capture strategy activate/deactivate lifecycle so StrategiesModule sees input on strategy-using careers and eliminates the spurious PatchFunds suspicious-drawdown warning on revert/rewind after a strategy activates.
- `#448` KSC reconciliation no longer false-positive WARNs on every R&D part purchase under the stock-default `BypassEntryPurchaseAfterResearch=true` difficulty; the harder no-bypass difficulty still WARNs on genuine debit mismatches.
- `#452` Cancelled-rollout build costs now render with a "(cancelled rollout)" suffix in the Actions and Timeline views so they're distinguishable from adopted, recording-tagged build costs.
- `#451` R&D part-purchase ledger now records the actual stock debit in `cost=` (`0` under bypass=on, `entryCost` under bypass=off). Load heals the immediately previous bad save shape so stock-default free auto-unlocks no longer reload as paid purchases or reserved funds.
- `#441` Legacy flights whose net science or reputation was negative now reconcile cleanly on load (previously skipped), including long missions that overlap unrelated KSC activity. Optimizer merges that rewrite a tree's root also retag any ledger synthetics onto the new root so they survive subsequent reconcile passes.
- `#447` Single-point debris leaves that land, splash, or are recovered are now pruned on commit (previously only `Destroyed` leaves were pruned, so the zero-duration stubs tripped recording-integrity checks on reload).
- `#446` Discarding a Gloops Flight Recorder ghost-only recording no longer throws a `NullReferenceException` on the next UI frame.
- `#445` Rollout costs for vessels cancelled before launch are now captured in the ledger; previously the build cost vanished when the player reverted to VAB/SPH without ever starting a recording.
- `#444` Vessel recoveries from the tracking station or post-flight summary now reach the ledger; previously funds recovered outside a live recording window were silently dropped.
- Fix `#436` (Phase F): remove tree-level `DeltaFunds`/`DeltaScience`/`DeltaReputation` and the standalone resource applier. Legacy saves still migrate on first load via Phase A, and `TreeFormatVersion` now warns if a pre-Phase-F save cannot be recovered.
- `#443` Milestone rewards now patch the stored event correctly on saves that have been reverted at least once; previously `Kerbin/Landing` and similar `OnProgressComplete` milestones landed in the ledger with `funds=0` on any save with a non-zero milestone epoch.
- `#442` World-record progress nodes (`RecordsSpeed`/`Altitude`/`Distance`/`Depth`) now credit their funds and reputation rewards to the ledger; previously every world-first dropped its entire reward because the nodes call `AwardProgress` without firing `OnProgressComplete`.
- Every non-revert tree-commit path now disarms the legacy lump-sum replay on the just-committed tree, matching in-flight Commit Flight so the next FLIGHT scene cannot re-credit those resources on top of the ledger.
- Pre-existing committed flights now reconcile their funds/science/reputation against the ledger on load, so saves that persisted a tree's lump-sum delta no longer cause a silent drawdown after revert/rewind cycles.
- KSC-side ledger writes (part purchases, tech unlocks, facility upgrades/repairs, crew hires, contract advances) now key-match against their paired `FundsChanged`/`ScienceChanged` event and WARN on missing or mismatched deltas, surfacing missing earning channels at the point they occur. Transformed reward types (contract, milestone, reputation) stay VERBOSE-skipped on the KSC per-action path and are reconciled by the post-walk hook added in #440.
- Removed the legacy tree lump-sum and per-recording resource replay paths; committed recordings are now the single source of truth for funds, science, and reputation.
- `#434` KSP's stock crash/mission report now shows first on vessel destruction; Parsek's merge dialog no longer pre-empts it. Revert to Launch/VAB/SPH soft-clears the pending recording so a flight quicksave can still be F9'd back in, with the bumped milestone epoch keeping reverted events out of the current ledger.
- `#434` Fixed a NullReferenceException in `RevertDetector.Subscribe` that aborted `ParsekScenario.OnLoad` before the merge-dialog dispatch path could run, so going back to Space Center after a flight silently auto-committed the pending tree instead of showing the merge/discard dialog.
- `#434` Revert to Launch no longer accidentally deletes the in-flight recording's files, so a flight F5 quicksave can still be F9'd back in after reverting. Stale science captured between the launch quicksave and the revert is also now cleared even when no recording was yet stashed.
- `#433` The Recordings Manager enable checkbox is now purely visual: disabling a recording hides its ghost but no longer drops its vessel spawn, crew reservations, or any other career effect.
- `#432` Gloops (ghost-only) recordings no longer leak kerbal assignments or vessel costs into the career ledger - they are purely visual.
- `#431` Discarding a recording now reverses every career effect it captured - contracts, tech, crew changes, milestones, and resource deltas are all purged, including events the flush-on-save path had already bundled into a milestone.
- `#416` New career no longer starts with zero funds.
- `#416` Crashed-vessel recordings now keep their R (rewind) button.
- `#419` Debris recordings from a crash breakup no longer violate monotonic-UT invariants at the parent-breakup boundary.
- `#383` Ghost engine flames now render at roughly stock full-thrust size.
- `#366` Sidecar rollback no longer aborts mid-way when one step fails - each step catches independently and keeps going.
- `#369` Hardened loop-pause hold computation against a NaN warp rate.
- `#377` Removed dead visual-root offset code; auto-generated tree groups from the legacy heuristic log once; stopped per-frame renderer-creation calls while waiting for the ghost in MapView.
- `#394`, `#395`, `#396`, `#397`, `#398`, `#400`, `#401`, `#402`, `#403`, `#404`, `#405` Fixed a cascade of career-mode ledger bugs that drained funds to zero, lost accepted contracts on scene transition, pinned science at the starting seed, and zeroed out milestone funds/rep rewards. Broken sci1/c1 saves are repaired automatically on first load.
- `#391` Deleting a recording no longer leaves stale science entries that could re-synthesize on next load.
- `#390` Events are pruned after each commit to prevent unbounded growth in long careers.
- `#393` Fixed misleading "sandbox/science mode" log message in `PatchScience`.
- `#406` Map-view framerate with many looping showcase ghosts no longer collapses.
- `#362` Terminal crash-end decouple fragments (parachutes, heat shields, late shrapnel) now become proper debris branches instead of being silently dropped.
- `#370` Hardened the group Watch button against a latent `IndexOutOfRangeException`.
- `#373` Landed-ghost clearance fallback now emits a rate-limited warning instead of silently regressing to the legacy 0.5 m floor.
- `#380` `scripts/release.py` runs end-to-end without aborting on a pre-existing test failure.
- `#381` Loop "Period" field is now launch-to-launch period; pre-`#381` saves are version-migrated on load.
- `#382` Group `W` button cycles to the next watchable vessel on each press instead of always toggling the same target.
- `#409` Fixed a watch-mode dispatch mismatch for recordings with a loop subrange.
- `#410` Fixed a one-frame `playing → paused → playing` flicker at exact loop-cycle boundaries.
- `#411` Loop playback now uses the effective loop subrange consistently in flight and KSC.
- `#387` Ghost map icons now match stock ProtoVessel icons for each vessel type (Ship, Plane, Probe, Station, …).
- Fixed a per-frame `ResolveLoopInterval` clamp-warning log storm on saves with legacy loop data - one warn per recording per session now.
- `#412` Fixed looping showcase recordings reaching playback with a 0-second period; synthetic recordings auto-derive period and degenerate saves are auto-repaired once on load.
- `InjectAllRecordings` test fixture now purges stale sidecars before writing fresh ones, so re-injects no longer leave orphan files for KSP to sweep.
- `#420` In-game test `CurrentFormatTrajectorySidecarsProbeAsBinary` no longer fails on tree roots that legitimately have no `.prec` sidecar.
- `#421` Ghost audio "AudioClip not found" warnings are now deduped per (ghost, pid, clip) - once per ghost lifetime instead of per loop rebuild.
- `#417`, `#418` Running the in-game test runner's Run All / Run Category twice in the same session no longer compounds leftover ghosts and orphan ghost-map PIDs.
- `#422` Freshly-loaded test saves no longer emit spurious per-tree WARNs when every failure is a synthetic-fixture marker.
- `#413` Replacement kerbals are now seated in the correct part after revert/merge.
- `#414` Ghost visual builds are now throttled to at most 2 per frame, amortizing the scene-load warm-up burst that produced zero-ghost spikes up to ~175 ms. Watch-mode and loop-cycle-rebuild spawns remain exempt so user-visible responsiveness is unaffected.
- `#424` The `Show ghosts in Tracking Station` toggle now responds to flips made from KSP's stock Game Parameters UI.
- `#425` Map-view ghost markers no longer stay stuck on the fallback diamond for an entire scene when the first draw hits an uninitialized prefab or icon array.
- Rewind now filters the ledger walk to actions at or before the rewind UT, so post-rewind T0 no longer re-credits milestones or other post-rewind events. Contract deadlines that expired between the last pre-cutoff action and the rewind target now correctly fail, and tech-research affordability checks use current UT so post-rewind unlocks cannot read future science.
- `InjectAllRecordings` now refuses live-save injection while KSP is actively holding `KSP.log`, and `scripts/collect-logs.py` snapshots live recording sidecars by default under the save bundle while preserving the legacy `parsek/Recordings` copy; `--skip-recordings` still opts out.

### Maintenance

- `#392` Added clarifying comments to the `HasSeed` early-return guards in `PatchScience`/`PatchFunds`/`PatchReputation`.
- `#372` Removed orphaned synthetic-scenario test helpers.
- `#454` `GameStateRecorder.Emit` and `GameStateStore.AddEvent` now take `ref GameStateEvent` so field stamps (`epoch`, `recordingId`) propagate to the caller's local - eliminates the value-type field-mirror bug class that produced #443.

---

## 0.8.1

### Recording System Optimization

- Binary/lossless recording sidecars are cutting recording payload size by 85.17% across 12 comparable packages (1.34 MB authoritative '.prec' / '_vessel.craft' / '_ghost.craft' files versus 9.03 MB readable text mirrors, 7.69 MB saved); April 13, 2026 log-bundle measurements also showed the latest bundle dropping from 745,079 B to 102,845 B (86.20% smaller).
- Phase 11.5 snapshot-storage follow-up now writes `_vessel.craft` / `_ghost.craft` sidecars as lossless header-dispatched `Deflate` envelopes at the highest built-in .NET compression level, while still loading legacy text snapshot files, preserving the existing alias/separate fallback rules, only falling back to vessel visuals when the ghost sidecar is actually missing, and using staged sidecar writes so caught partial-write failures roll back cleanly.
- Recording storage now has a default-on diagnostics flag that writes readable `.txt` mirrors next to the authoritative `.prec`, `_vessel.craft`, and `_ghost.craft` sidecars for comparison/debugging, deletes stale mirrors when the flag is turned off, and includes mirror bytes in the storage diagnostics breakdown without making mirror failures fatal to real saves.

### Improvements

- Phase 11.5 ghost LOD is now live in Flight: shared distance thresholds, unwatched reduced tier at `2.3-50 km`, hidden-mesh tier at `50-120 km`, and live diagnostics counts for `full / reduced / hidden / watched override`.
- Hidden-tier ghosts now unload built mesh/resources while keeping their logical playback shell alive, prewarm shortly before visible-tier re-entry or imminent structural part events, and rebuild from snapshot state without replaying transient puff/audio effects.
- Ghost performance tuning is now backend-owned. The old ghost soft-cap settings and the soft-cap subsystem were removed instead of leaving user-facing knobs that conflicted with the new distance policy.

### Bug Fixes

- `#360` Fresh ghost watch entry now lands on a canonical behind-the-ghost framing (`pitch 12°, heading 0°, 50 m`) instead of copying the active vessel's camera angles, so pad-side watch entries keep the default KSC-side view and the `V` camera-mode toggle no longer drifts the camera around the ghost on repeated presses (`PR #293`).
- `#361` Flat-fallback committed recording loads now heal malformed sidecars whose top-level point/orbit lists start by duplicating the exact `TrackSection` payload and only later resume with a valid tail, so old committed debris/background recordings no longer fail monotonicity validation just because the stale flat fallback survived on disk.
- `#359` Background `TrackSection` flush/merge paths now dedupe real multi-point overlaps instead of only shaving a single boundary frame, and finalize/revert now prune one-point destroyed debris stubs before they can poison commit metrics, so merged recordings stay structurally monotonic and the related recording-integrity / stop-metrics failures are gone (`PR #285`).
- `#358` Trees committed after an in-flight `F5`/`F9` quickload-resume now keep the root rewind save, reserved resource budget, and pre-launch baseline across quickload save, vessel-switch/background, split/promotion, and finalize paths, so destroyed-end merged recordings keep a working `Rewind` button instead of silently losing `R` (`PR #285`).
- `#357` Deferred orbital end-of-playback spawns now recover missed active-vessel handoffs when KSP switches to the spawned vessel without Parsek seeing the normal vessel-switch path, so the live recorder/tree no longer stays attached to the previous vessel through the post-spawn frame sequence.
- `#356` Optimizer boring-tail trims now require the tail after `lastInterestingUT + buffer` to already be the exact final spawn state, so orbiting/docked/suborbital and landed/splashed recordings are only shortened when nothing changes again before the real spawn.
- `#355` Flight anchor-camera ghost playback now restores deferred engine/RCS runtime FX state on the first visible frame after deferred activation, so launch ghosts no longer appear to have their engines off until `Watch Ghost` or KSC playback reapplies the same runtime state (`PR #281`).
- Fresh first-appearance ghost engine audio now waits until the ghost hierarchy is actually active before calling Unity `AudioSource.Play()`, so the retained engine sources no longer emit `Can not play a disabled audio source` warnings on the same deferred first frame that `#355` restored runtime FX/audio state (`PR #282`).
- `#354` Active breakup-continuous tree recordings that end in a stable spawned state now get a fresh terminal snapshot during tree finalization, so effective-leaf orbital end-of-playback spawns no longer reuse the old post-breakup `_vessel.craft` node after the orbit itself has already been corrected.
- `#353` High-warp orbital end-of-playback spawns now trim boring tails against real activity
  instead of stale zero-throttle engine seeds, propagate the stored terminal orbit to the spawn UT
  and scrub stale atmospheric metadata before load. Stable-orbit recordings resolve with the normal
  10-second buffer, and deferred orbital spawns are no longer killed by KSP's on-rails pressure
  check.
- `#352` Pending-tree merge dialogs now evaluate active non-leaf vessels against the current tree structure instead of only committed trees, so breakup-continuous landings and splashdowns default to persist exactly when runtime playback would spawn them.
- Mission-generated tree groups now keep their disband protection even when reparented under custom groups, the Recordings Manager hides the `X` button for those auto-generated `Mission` / `... / Debris` / `... / Crew` groups, and direct disband requests are blocked as a safety net, so tree-owned groups cannot be deleted accidentally (`PR #269`).
- Breakup child ghosts now always build visuals from the crash coalescer's split-time snapshot instead of a later live vessel snapshot, and debris ghosts no longer apply an extra snapshot center-of-mass offset on top of the recorded trajectory point, so freshly separated boosters and debris no longer appear visually ahead of their actual breakup position (`PR #271`).
- Map-view ghost watch actions now use the same availability rules as the main UI, support stop/refresh when re-clicking the watched ghost, and surface explicit "future ghost" / "different SOI" feedback instead of silently failing, so icon-menu and double-click watch interactions stay predictable (`PR #272`).
- Ghost map orbit lines now stay alive through brief same-body same-SOI gaps in orbit-segment coverage, merging equivalent windows while still breaking at real body changes, so continuous orbital journeys no longer flicker or lose their tracking-station/map-view path between adjacent segments (`PR #273`).
- Entering map view while already in watch mode now restores the map camera focus to the watched ghost once its map object and orbit renderer are ready, so watch-mode map transitions no longer strand the camera on the previous target or empty space (`PR #274`).
- Deferred split detection now falls back to decouple-created vessels when KSP never delivers a matching joint-break callback, but only for splits created from the recorded vessel itself, so delayed booster staging is still recorded without sweeping unrelated live debris into the current split (`PR #275`).
- `#350` Boarded-EVA playback now preserves post-board flat trajectory tails when merged `TrackSections` are only a stale prefix, and single-point boarded leaf recordings now count as renderable playback/spawn data, so the last kerbal can finish the visible re-entry path and the final capsule with the re-boarded kerbal now spawns at recording end.
- `#349` Kerbal retirement tracking now preserves raw snapshot crew names alongside the repaired logical owner names, so historical stand-ins still retire/delete correctly after `KerbalAssignment` repair rewrites their ledger rows back to the slot owner.
- `#348` The displaced-stand-in roster fix now preserves retired stand-ins as a special case, so missing retired roster entries are still recreated while truly unused displaced stand-ins stay deleted.
- `#347` Historical stand-in repair now falls back to persisted `KERBAL_SLOTS` as well as the live `CREW_REPLACEMENTS` bridge, so old ledgers with stale stand-in names still heal after the current replacement map has already been cleared.
- `#346` Ghost-only handoff fallback is now limited to unresolved or truly resolved chain segments instead of every snapshot-less chain recording, so auto-committed stable chain tips with `Orbiting`/`Landed`/`Splashed`/`Docked` terminals no longer get incorrectly collapsed to finite `Recovered` reservations.
- `#345` Save-load kerbal-action migration now rewrites stale per-recording `KerbalAssignment` rows instead of only filling missing ones, so legacy ledgers with old stand-in names or pre-fix `Unknown` end states are repaired in place on the next load.
- Load-time kerbal repair diagnostics now emit one concise summary per actual repair on both cold-start and in-session scene loads, covering slot-source fallback, chain-extension repairs, assignment remaps/end-state rewrites/tourist skips, and roster-side retired-stand-in recreation or unused-stand-in deletion while suppressing false positives from reorder-only rewrites and steady-state retired history.
- `#344` Ghost-only chain segments now resolve fallback kerbal end states as finite handoffs instead of open-ended `Unknown` reservations, so mid-chain vessel/EVA commits still reserve crew but no longer poison the reservation graph with indefinite placeholders.
- `#343` `ApplyToRoster()` no longer recreates displaced, unreserved stand-ins just because their chain metadata is still persisted, so deleted stand-ins stay deleted across later recalculation walks instead of churn-appearing and being deleted again every pass.
- `#342` Tourist passengers are now excluded from new `KerbalAssignment` generation, and the kerbals module ignores any legacy tourist assignment actions that already exist in the ledger, keeping tourist contracts out of the managed reservation/stand-in system.
- `#341` EVA-only recordings now populate crew end states during kerbal-action migration and the save-load safety net even when they only carry `EvaCrewName`, so legacy EVA recordings no longer degrade to `Unknown` reservations just because `VesselSnapshot` is null.
- `#340` Permanent-loss slot state is now recomputed on every kerbals walk, and permanently gone owners no longer keep stale stand-ins as active occupants after a prior temporary chain or after rewinding away the death.
- `#339` Replacement-chain reclaim now stops at the first free occupant after the reserved prefix, so deeper free stand-ins are treated as displaced metadata and retire/delete correctly instead of continuing to masquerade as the active slot occupant.
- `#338` Initial save load now initializes the kerbals module before reading `KERBAL_SLOTS`, so persisted replacement-chain state is restored on a cold start instead of being skipped until a later recalculation rebuilds partial slot data from reservations alone.
- `#337` KerbalAssignment creation now reverse-maps stand-in names through `CrewReplacements` before looking up `CrewEndStates`, so later recordings reserve the original slot owner instead of emitting open-ended reservations for the temporary stand-in.
- Recording timing bounds now combine actual trajectory coverage (points, orbit segments, playable track sections) with explicit outer bounds, so watch handoff and playback activation no longer get stuck when a section-authoritative continuation starts before its first flat point while still preserving live background and terminal end times.
- Optimizer boring-tail trims now cut nested section-authoritative frame/checkpoint payloads as well as the flat mirrors, so trimmed tails no longer grow back after save/load, and relative-section splits now resync their flat playback caches the same way the storage format does.
- Optimizer merges now carry the later segment's branch/end-state metadata and remove absorbed recordings from tree ownership cleanly, so merged chains keep branch continuation, terminal state, and tree/background bookkeeping consistent.
- Splashed terminal spawns now floor any slightly negative endpoint altitude back to sea level before spawn, so EVA and breakup-continuous splashdowns no longer materialize a few centimeters underwater (`#313`).
- Section-authoritative recording merges/splits now resync derived flat trajectory lists when the section payload can rebuild them losslessly, and recordings-window stats now use section altitude metadata plus relative-offset distance handling instead of treating relative frames as absolute surface coordinates (`#318`).
- Active-tree restore now keeps a matching in-memory pending tree when the saved active tree hits stale-sidecar epoch failures, and hydration-failed recordings are no longer pruned as disposable zero-point leaves during finalize (`#314`).
- Historical vessel PID reuse across committed trees no longer fails the in-game TreeIntegrity suite: the ambiguous tree-local PID cache is now explicitly `RecordedVesselPids`, cross-tree uniqueness is no longer asserted for archived history, and chain trajectory lookup still falls back globally when a claiming tree has no pre-claim path for the vessel (`#315`).
- Active-tree restore still keeps the full matching pending tree for stale-sidecar epoch failures, and other matched hydration failures now salvage only the failed recordings from the pending tree into the loaded disk tree, marking them dirty so the next save heals the sidecars without jumping the whole restore to the future timeline.
- Snapshot-only hydration failures now heal from the matching pending tree without replacing the loaded disk trajectory, so a bad `_vessel.craft` / `_ghost.craft` sidecar cannot make quickload restore a future-timeline track just to recover snapshot state.
- Separate ghost snapshot sidecars now rewrite on later saves instead of behaving like write-once files, so `_ghost.craft` stays aligned with `ghostSnapshotMode=Separate` after snapshot changes.
- Snapshot-side staged writes now clean transient `.stage.*` / `.bak.*` / `.tmp` artifacts conservatively, and orphan cleanup recognizes any leftovers from interrupted writes instead of leaving them behind forever.
- Mixed background recordings no longer let incomplete `TrackSections` suppress top-level trajectory on disk. Current-format sidecars now fall back conservatively when loaded background sections have not yet captured their checkpoint payload, preserving secondary-vessel and debris orbit continuation across save/load.
- Background `TrackSection` flushes now append their concrete frames back into the live flat `Points`/`OrbitSegments` lists with boundary dedupe, so background playback/UI paths do not need to wait for a save/load round-trip before secondary-vessel trajectory becomes usable.
- Pad-drop launch failures now use a recording-aware pad-local heuristic instead of raw 3D max distance alone, so topple / fall-over launches that never meaningfully leave the pad auto-discard instead of surfacing merge UI (`#324`).
- `#320` Tree-destruction merge confirmation now finalizes immediately in `FLIGHT` when the only remaining blockers are debris, so the merge dialog appears before the stock crash report again without waiting for a revert/fallback owner. Debris and `SubOrbital` leaves also no longer count as spawnable in the merge UI, keeping the default choices aligned with real playback spawn policy.
- `#335` Tree-destruction merge dialogs now wait for deferred joint-break and crash-coalescer resolution before finalizing the tree, so false-alarm crash branches no longer surface empty / `0s` merge dialogs and real breakup children are still attached before the merge UI is built.
- Watched ghosts now use exact watched-state identity (`recording + overlap cycle`) for full-fidelity protection. Overlap copies of the same looping recording no longer inherit watched-only exemptions or diagnostics counts.
- Watch cutoff / zone state for hidden looped ghosts now follows their logical playback position instead of a stale hidden transform, so watch eligibility and auto-exit stay correct while a loop is off-screen.
- Breakup child recordings now preserve split-time ghost visuals even when the child vessel mutates during the coalescing window, and watch transfers immediately bind/log the new watched cycle/target so debris and secondary-vessel handoff failures are diagnosable from `KSP.log`.
- Breakup/crash watch recovery now only auto-follows same-PID continuation. Different-PID breakup fragments no longer steal watch handoff, so crash-end watch now falls back to the normal hold/exit path instead of transferring the camera to debris or another fragment (`#321`).
- Compound-part ghost playback now tracks linked target persistent IDs through spawn-time build and runtime part-event updates, so one-ended detached struts/fuel lines no longer remain visible after separation, destroy, or inventory-removal paths leave their opposite endpoint logically gone (`#322`).
- Watch-mode observability now logs structured camera-focus summaries and W-button eligibility context, so playback focus and watch-button enable/disable state can be correlated from the same log bundle.
- `#317` Horizon-locked watch mode now follows surface-relative prograde during atmospheric playback instead of raw playback velocity, preserving the previous playback/inertial heading outside atmosphere and on airless bodies while adding explicit horizon-basis diagnostics to `KSP.log`.
- `#319` Group watch buttons now resolve the live continuation target across watch auto-follow handoffs instead of evaluating only the original group-main segment after its ghost despawns, so post-transfer group `W` no longer flips to misleading `disabled (no ghost)` while the watched descendant is still active.
- Watching a ghost now keeps its loop-synced breakup debris visible even beyond the normal distance-hiding tier, so long-range booster/debris playback no longer disappears just because the camera stayed on the parent vessel.
- Watched-debris protection now follows same-tree ancestry through branch points as well as loop-sync parents, so secondary breakup fragments inherit the watched ghost's visibility protection even when they are no longer directly loop-synced.
- Playback-driven automatic watch exits now retain same-lineage debris visibility through the last pending descendant debris playback across hold-expiry, high-warp hide, cutoff, policy, and target-loss exits, and failed replacement watch starts no longer clear that retained protection before a new watch session is actually established.
- Zero-throttle breakup debris now emits `EngineShutdown` sentinels instead of looking like a zero-event orphan-engine recording, so replay no longer auto-starts max-throttle booster FX/audio for staged-off debris.
- `#323` In-session `ParsekScenario.OnLoad` no longer reloads stale `GROUP_HIERARCHY` data over the live session state, so root-level `... / Debris` groups keep their intended parentage (or lack of parentage) after commit/playback instead of being silently re-parented by an older save snapshot.
- The old warp-only orbital exemption no longer punches through the new `50-120 km` hidden-mesh tier. Orbital ghosts still get the legacy exemption only in the true `Beyond` zone.
- Entering watch mode now uses the tracked playback distance first, avoiding false "in range" decisions from a hidden ghost's stale transform.
- Flight ghost LOD in watch mode now measures from the live flight camera in flight view and falls back to the active vessel only when no usable scene camera exists or when map view is active, so nearby EVA/parachute secondaries no longer get reduced or hidden just because the active vessel is far away (`PR #260`).
- Automatic watch auto-follow now primes the destination ghost's horizon basis before applying camera compensation, so continuation handoffs no longer spend their first `HorizonLocked` frame using stale orientation state (`PR #255`).
- `#351` Landed/splashed ghosts now reuse distance-aware terrain clearance even on past-end / loop-hold positioning paths, so long-range watched terminal ghosts no longer clip into terrain on their held final pose (`PR #262`).
- `#325` Branched quickload watch handoff now derives pending continuation timing from the child's real ghost-activation UT when available and extends the watched-parent hold window with warp-aware pending-activation timing plus a short post-activation grace period, so delayed same-vessel continuations no longer drop watch just because resumed payload starts later than the branch boundary.
- `#326` EVA branch recordings no longer seed bogus atmospheric start fragments when a landed or splashed kerbal is backgrounded before KSP finishes the vessel switch. The branch path now carries a one-shot surface override through delayed child initialization, and atmospheric-body EVA classification now keeps ground-adjacent or sea-level bobbing kerbals in surface segments instead of producing stray `atmo` optimizer splits.
- `#328` Continuous same-body kerbal EVA recordings no longer split across optimizer `atmo`/`surface` boundaries. The optimizer now keeps continuous EVA atmosphere/surface sections together, repairs older split-at-load pairs by trimming overlapping section payload before flat-point rebuild, and suppresses misleading mixed phase labels so vehicle-exit-through-touchdown EVA stays a single recording.
- Atmospheric-body EVA touchdown follow-ups are consistent end-to-end: the Recordings table no
  longer colors suppressed mixed-EVA Kerbin rows as exo/orbit, loaded EVA touchdowns that pack
  straight into a landed on-rails state keep the landing as one recording, and trajectory sidecars
  fall back to flat storage whenever track sections cannot exactly rebuild the points (`PR #266`).
- Tree commits now create `Mission / Crew` subgroups for EVA branches and only re-home stale standalone EVA groups when they still carry Parsek's auto-assigned marker, while grouped mission rows in the Recordings table now nest by tree-local vessel lineage instead of only `ChainId`; a `Kerbal X` mission no longer leaves some same-vessel recordings flat at the mission root while later siblings appear in a separate subgroup (`PR #265`).
- `#220` Crew end-state inference now persists a separate resolved-no-crew state, so 0-point intermediate/probe recordings do not rerun `PopulateCrewEndStates` on every recalculation pass while genuinely missing start-snapshot cases still stay unresolved for later recovery.
- Destroyed debris playback now triggers whole-vessel explosion FX from the earliest eligible recorded destroy event instead of waiting for `EndUT`, so debris that visibly hits the ground no longer hangs before the final blast in either Flight or KSC playback (`#329`).
- Mid-flight active-tree saves now checkpoint the recorder's currently-open `TrackSection` before serializing and immediately reopen a continuation section afterward, so quickload no longer drops the live sparse trajectory chunk and post-separation main-stage playback does not freeze or drift across the missing save/load interval (`#327`).
- `#331` Debris-only breakup false alarms now reopen the active recorder's continuation `TrackSection` from the latest closed-or-discarded section context, restore packed `OrbitalCheckpoint` on-rails state, and seed the boundary frame when appropriate so section-authoritative main-stage playback no longer truncates or drift-resume at the first false-alarm separation boundary.
- `#336` Breakup/background child recordings now seed split-time trajectory only from genuinely captured split poses, keep destroyed coalescer-window children from losing that seed, and resolve seeded-orbit spawn/loop/chain endpoints from the true orbit end instead of snapping back to the separation frame.
- `PR #280` Breakup child recordings now capture exact decouple-time split seeds and root-part surface poses instead of stamping the later deferred split-check frame, and fresh ghost first frames clamp back to the activation start if visibility wakes slightly late, so radial boosters and other breakup debris no longer appear slightly ahead of the true separation point on first appearance.
- Manual watch-button retargets now preserve the live watch camera orbit and compensate for target-frame changes (`cameraPivot`/`horizonProxy`) when switching between ghosts, so hopping between vessel/EVA watch targets no longer resets to the default `50 m` under/overhead entry angle (`PR #267`).
- The in-game test runner window now uses a more compact layout without the visible blank rows between tests, marks destructive scene-transition checks as `[single]`, and skips those single-run-only quickload canaries during `Run All` / category batches instead of driving them through a normal FLIGHT test run.
- `#332` Running the in-game FLIGHT suite no longer batches the destructive quickload scene-transition canaries that were leaving KSP in a broken `flightReady=false / activeVessel=null` state after stock quickload blew up, and the synthetic live `ParsekScenario.OnSave`/`OnLoad` round-trip tests were removed from the in-game suite entirely. The settings window still keeps a stable tooltip layout every frame, and the quickload canaries remain available as explicit single-run diagnostics.

### Developer Tools

- Verbose ghost FX/audio/visual diagnostics in hot rebuild paths now use shared rate-limited keys, so repeated engine/RCS ghost rebuilds no longer flood `KSP.log` every cycle and instead roll up into periodic `suppressed=N` summaries.
- Added regression coverage for fresh watch-entry camera-state prep, pinning the atmospheric/orbital initial-mode resolution and the default entry-distance behavior behind `#360` / `PR #288`.
- Added regression coverage for malformed flat-fallback committed sidecars whose duplicated `TrackSection` prefix leaves a later monotonic tail, so load-time healing now preserves the real suffix and rewrites the sidecar cleanly on the next save (`#361`).
- Added regression coverage for quickload-resume rewind metadata propagation and background recording integrity, including root rewind-budget fallback, recorder-backed commit-path wiring, overlap-aware flat-tail preservation, destroyed-stub prune guards, and the refreshed in-game runtime log-contract assertion behind the `#358` / `#359` fallout.
- Added regression coverage for missed vessel-switch recovery after deferred orbital spawns, including the pure guard cases and the `Update()` ordering requirement that recovery run before other tree transition handlers (`#357`).
- Added regression coverage for terminal-state-aware boring-tail trim gating, including exact-match orbit/surface stability checks and the `SubOrbital` orbit-tail path so trims only happen once the spawn state has truly stopped changing (`#356`).
- Added regression coverage for deferred ghost runtime FX restore, including tracked current-power collection/clearing and first-activation restore gating so anchor-camera launch ghosts keep their engine plume/audio state on the first visible frame (`#355`).
- Added regression coverage for high-warp orbital spawn hardening and stable-orbit tail trimming: terminal-orbit spawn-state selection, top-level and per-part orbital metadata normalization, and zero-throttle engine-seed filtering in boring-tail trim so stable orbital coasts resolve on the normal 10-second buffer instead of replaying their full tail (`#353`).
- Expanded ghost-visual frame coverage so breakup child ghosts stay anchored to split-time snapshots without a duplicate debris center-of-mass offset (`PR #271`).
- Added regression coverage for map-view ghost watch actions and watched-ghost focus restore, including start/stop/refresh behavior plus future/different-SOI refusal paths (`PR #272`, `PR #274`).
- Added regression coverage for same-SOI orbit-gap display and decouple-only split detection, including equivalent-window carry rules plus recorded-parent filtering for delayed booster staging (`PR #273`, `PR #275`).
- Added regression coverage for boarded-EVA re-entry playback: board-merge stale-section tail preservation, single-point ghost renderability/state seeding, and direct stale-track fallback serialization for `#350`.
- Added regression coverage for exact split-branch timing and fresh first-frame playback gating, including deferred split branch UT resolution preferring captured decouple seeds plus the narrow activation-start clamp for newly visible breakup ghosts (`PR #280`).
- Added cold-start/load-path regression coverage for kerbal repair convergence: persisted slot restoration, EVA-only end-state repair, mixed tourist/remap/end-state migration, reorder-only assignment rewrites, chain-extension diagnostics, failed retired-stand-in recreation, and both facade-path and minimal real-roster `ApplyToRoster()` checks.
- Documented the kerbals hardening follow-up plans in `docs/dev/plans/` and refreshed `todo-and-known-bugs.md` to close the cold-start slot-migration and load-diagnostics follow-ups while narrowing the remaining real-roster `ApplyToRoster()` coverage gap.
- Added regression coverage for R/FF enablement reasons, including future/past timing, tree-branch rewind save resolution, and a UI guard that pins rewind/fast-forward independence from watch-distance state (`T60`).
- Added regression coverage for compressed snapshot sidecars: legacy/new mixed corpora, alias/separate/ghost-only fallback behavior, corrupt/unsupported/oversized-envelope rejection, snapshot-hydration failure surfacing without misleading fallback logs, snapshot-only quickload salvage that preserves disk trajectory and alias invariants, transient sidecar-artifact cleanup, and staged-write rollback/heal behavior for both first-write and stale-ghost-delete branches.
- Added regression coverage for readable sidecar mirrors: default-on mirror generation, mirror cleanup when the flag is disabled, orphan/transient mirror cleanup, diagnostics byte accounting, scenario fixture generation, and non-fatal mirror reconcile failures that must not roll back authoritative sidecars.
- Added regression coverage for exact watched-cycle protection, hidden-tier warp exemption, watched-override diagnostics counting, and the new frame-context watch-cycle field.
- Added regression coverage for hidden-tier shell-state handling so unloaded ghosts keep their logical loop identity and rebuild paths preserve playback bookkeeping.
- Added regression coverage for historical PID reuse across committed trees, `BackgroundMap` duplicate detection, overlapping rewind continuations in `GhostChainWalker`, and chain trajectory lookup that prefers chain trees without dropping the global pre-claim fallback (`#315`).
- Added regression coverage for effective group watch-target resolution across single-hop and multi-hop handoffs plus parity checks for breakup/non-breakup fallback behavior, so the group `W` button stays aligned with real watch auto-follow semantics (`#319`).
- Added regression coverage for watched-lineage debris visibility, so watch-mode protection now stays pinned to the intended same-tree same-vessel debris path instead of only the exact watched recording row.
- Added archived-topology regression coverage for issue `#316`, including missing loop-sync parents after chain splitting, retained watched-lineage protection through late debris end times, and the current non-retarget-to-debris watch-target rule.
- Added focused regression coverage for compound-part target PID parsing and logical link-visibility decisions, including missing-target, inactive-target, source-removed, and subtree-removal cases behind `#322`.
- Added regression coverage for zero-throttle engine seeding vs. orphan-engine auto-start, so staged-off debris boosters are pinned against replaying as visually full-throttle.
- Added regression coverage for pending watch activation after branched quickloads, including actual-payload-start precedence over stale explicit UT, warp-aware hold sizing, and capped post-activation grace handling (`#325`).
- Added `#323` regression coverage for in-session hierarchy preservation: unit coverage pins the load-policy gate so a root-level debris group survives a stale saved hierarchy without being re-parented.
- Added regression coverage for EVA branch surface seeding and atmospheric/splashed EVA environment classification, covering the queued background override path and the near-ground / sea-level EVA surface heuristics behind `#326`.
- Added regression coverage for continuous EVA `atmo`/`surface` optimizer behavior, including split suppression for live same-body EVA sections, repair of already-split overlapping loaded pairs, and mixed-label UI formatting (`#328`).
- Added regression coverage for mixed-EVA phase styling, no-payload loaded->on-rails touchdown boundary persistence, and text/binary sidecar fallback serialization for recorder loaded->on-rails transitions (`PR #266`).
- Added regression coverage for EVA crew subgroup commits/adoption, auto-assigned standalone-group marker persistence/clearing, and grouped-tree vessel nesting/order in the Recordings table (`PR #265`).
- Added regression coverage for resolved-no-crew end-state bookkeeping, including missing-start-snapshot behavior and save/load persistence of `crewEndStatesResolved` (`#220`).
- Added regression coverage for save-time `TrackSection` checkpointing across active, relative, and orbital-checkpoint sections, and saved a reusable `tools/inspect-recording-sidecar.ps1` inspector for decoding `.prec` sparse trajectory payloads while debugging storage/playback issues like `#327`.
- Destructive live `ParsekScenario.OnSave`/`OnLoad` round-trip tests were removed from the in-game suite, quickload wait helpers fail with explicit scene context, and destructive F5/F9 scene-transition tests are single-run only instead of part of normal FLIGHT batches (`#332`).
- Added regression coverage for false-alarm recorder resume restoring absolute, relative, and orbital-checkpoint `TrackSection` continuity, including discarded-section metadata recovery and on-rails resume state for `#331`.
- Added regression coverage for manual watch-camera transfer mode resolution in the unit suite and for transferred watch-angle compensation in the in-game runtime suite, pinning the manual watch-switch camera fix against both `50 m` reset regressions and target-basis snap regressions (`PR #267`).
- Added regression coverage for post-destruction merge resolution waiting on pending crash cleanup, so debris-only crash ordering does not regress into empty-tree / wrong-duration merge dialogs while deferred split or coalescer work is still finishing (`#335`).
- Added regression coverage for split-time breakup seeding, destroyed coalescer-window child retention, seeded single-point-orbit activation handoff, and seeded-orbit endpoint resolution across spawn/chain/playback paths (`#336`).
- Diagnostics now report live engine/RCS FX counts plus last-frame ghost spawn/destroy timings, giving a measurement-first view of FX cost without changing FX behavior.
- `scripts/inject-recordings.ps1 --run-diagnostics-tests` now runs the focused diagnostics/observability slice before showcase injection, including observability logging and in-game test runner ordering coverage.

---

## 0.8.0

### Breaking Changes

- Recordings from 0.7.x saves are no longer loaded. The standalone RECORDING format has been removed; only tree recordings (RECORDING_TREE) are supported. Start a fresh save or re-record flights.

### Improvements

- Phase 11.5 recording storage groundwork: added representative storage fixtures, golden round-trip coverage, and `v1` `.prec` sidecars that make `TrackSections` authoritative on disk instead of duplicating flat `POINT` / `ORBIT_SEGMENT` trajectory data.
- Recording sidecars now alias identical ghost snapshots to `_vessel.craft` via `ghostSnapshotMode` metadata instead of always writing a duplicate `_ghost.craft` file. Diagnostics and load paths understand alias mode and stale ghost sidecars are cleaned up on save.
- Phase 11.5 storage now writes current-format `.prec` sidecars as compact `v3` binary files with `PRKB` header dispatch, exact scalar payloads, a file-level string table, and conservative sparse defaults for stable per-point body/career fields. Legacy text `v0` / `v1` sidecars and binary `v2` sidecars still load, and the fixture/generator path covers mixed-format corpora.
- Migrated 9 log contract checks from post-hoc KSP.log analysis to in-game tests (Ctrl+Shift+T) -- catches format, resource, and recording metric issues at runtime instead of after session ends.
- Unified standalone and tree recording systems -- all recordings now use tree architecture internally (#271).
- Optimizer now splits tree recordings at environment boundaries, restoring per-phase segment display in the UI.
- Removed standalone RECORDING format entirely (T56) -- deleted pending slot, standalone merge/chain dialogs, standalone serialization, legacy migration shim. All committed recordings now require tree ownership.
- `#286` Merge dialog now explains when no flight branches produced a vessel that can continue flying.

### Bug Fixes

- Recording tree metadata now preserves the last written `ghostSnapshotMode` instead of recomputing it from live snapshots on every save, preventing `.sfs` alias/separate drift from disagreeing with the actual sidecar files on disk.
- `#307` Rewind (R button) now works for recordings committed after an in-flight vessel switch -- the rewind save is now copied to the tree root in both vessel-switch flush paths.
- `#308` Reserved kerbals no longer appear auto-assigned in the VAB/SPH crew dialog -- new Harmony patch replaces reserved crew with their stand-ins before the dialog builds.
- `#309` Rovers and ghosts recorded on the Island Airfield (or launchpad/KSC buildings) no longer spawn 19 m underground -- recording now captures the true surface height from KSP's raycast-derived `vessel.terrainAltitude` instead of PQS-only terrain, and spawn/ghost altitudes trust the recorded value with only an underground safety floor against PQS.
- `#310` Spawn collision detection now uses `Physics.OverlapBox` against real part colliders instead of a 2 m-cube blocker approximation, so large vessels (stations, planes, carriers) block spawns correctly.
- `#311` Walkback spawns on diagonally-descending trajectories are now snapped to the true surface via top-down `Physics.Raycast`, preventing mid-air spawns that fall.
- `#312` Placing multiple showcase ghosts of the same vessel type near each other no longer causes each new spawn to destroy the previous one -- the duplicate-blocker recovery now requires a PID match against the recording's own previous spawn, so siblings correctly fall through to walkback.
- `#241` Ghost parts with the base/default color variant (e.g., BlackAndWhite fuel tanks) no longer show the wrong variant texture (was Orange).
- `#297` Vessel destruction during tree recording no longer orphans continuation data as a standalone recording.
- `#304` Stock vessel recordings now show resolved names instead of raw `#autoLOC` keys in the UI, timeline, and logs.
- `#305` Standalone recordings (rovers, planes) now survive revert-to-launch and show the merge dialog instead of being silently discarded.
- `#306` Ghost engine nozzles no longer glow red permanently -- inherited prefab emissive values are cleared to black at build time. Thermal glow now driven purely by temperature thresholds (cool <40%, warm 40-80%, hot >80%), decoupled from engine/RCS throttle.
- Landed ghost terrain correction now clamps downward when terrain height decreased since recording (was only clamping upward, leaving ghosts floating above ground).
- Test runner window no longer spams IMGUI layout exceptions when opened during flight.
- `T55` FlagEvents and SegmentEvents are now preserved across tree recording splits and flushes.
- `#298b` Dead engine shutdown sentinels now work for active-vessel recordings (were only emitted for background vessel recordings).
- `T59` Rewind (R button) now works after mid-recording EVA -- rewind save filename and budget are copied to the tree root at branch time.
- `#270` Quickloading no longer loads stale sidecar trajectory data from a later save point.
- `T58` Debris ghost engines no longer show running FX at zero throttle after staging -- inherited engine state respects the child vessel's operational assessment.
- `T57` EVA recordings now spawn at end instead of being abandoned -- parent vessel is exempt from collision checks during EVA walkback.
- `#290` Five cascading bugs caused total recording loss on F5/F9 quickload: epoch drift, vessel name matching, idle-on-pad false positives, missing MaxDistanceFromLaunch, and Finalized tree overwrite by stale .sfs.
- `#290` Spawn-at-end no longer places vessels below runway/launchpad structures when the vessel was unloaded at scene exit.
- `#290` Phase column now correctly shows "surface" for landed/splashed vessels instead of "atmo"; LaunchSiteName now populates during OnSave for tree recordings.
- `#290` Debris and EVA branch recordings in the active tree no longer lose trajectory data after two cold starts (quit KSP mid-flight, relaunch, quit again).
- `#242` Ghost PREFAB_PARTICLE FX (smoke, small engine flames) no longer fires sideways -- auto-detects parent transform orientation and applies -90 X correction when needed.
- `#242` RAPIER and Panther ghost FX now shows only the active engine mode (jet or rocket) instead of both simultaneously.
- `#242c` Ghost engine and RCS FX on multi-variant parts (Poodle, Terrier, RV-105, etc.) now only fires from the selected variant's nozzles instead of all variants simultaneously.

### New Features

- Watch camera mode: press V during ghost watch to toggle between free orbit and horizon-locked (ground always at screen bottom). Auto-selects horizon-locked near planetary surfaces, free in orbit.
- Sortable "Site" column in the Recordings Manager - sorts by launch site name with UT tiebreak within the same site.
- Renamed the expanded-stats toggle button from "Stats" to "Info".
- Resource snapshots: recordings capture physical resource manifests (LF, Ox, Ore, etc.) at start and end. Hover tooltip in Recordings Manager shows resource changes per recording. Prerequisite for logistics routes.
- Inventory manifests: recordings capture stored inventory items (count, slots) at start and end. Hover tooltip shows inventory changes per recording.
- Crew manifests: recordings capture crew by trait (Pilot/Scientist/Engineer/Tourist) at start and end. Hover tooltip shows crew changes per recording.
- Dock target vessel PID captured at chain boundaries for future route endpoint identification.

---

## 0.7.2

Dev notes: technical narratives for the fixes below live in `docs/dev/todo-and-known-bugs.md` under the matching bug numbers. Commit messages have the full root-cause detail per PR.

### Bug Fixes - Name resolution & ghost positioning

- Vessel names in split/EVA/background recordings now resolve KSP localization tags (e.g., `#autoLOC_501232` → "Kerbal X") instead of displaying raw tags.
- `#282` Landed ghosts now sit at their natural recorded height above terrain instead of floating 4m up, using `Recording.TerrainHeightAtEnd` when available (NaN fallback preserves old behavior for legacy recordings).
- `#BugC` Switching to a spawned vessel no longer fills empty seats with extra kerbals - crew swap skips Parsek-spawned vessels entirely.

### New Features

- Ghost positional audio: 3D engine sounds, decoupler pops, and explosions with distance fade and atmospheric attenuation. Volume slider in Settings. Compatible with RocketSoundEnhancement.
- Start/End position columns in the expanded recordings table - launch site, EVA source vessel, and situation/biome/body for start; terminal state with location context for end.
- Per-recording storage tooltip in the Recordings Manager (file sizes + storage efficiency on hover).

### Developer Tools

- Recorder state observability: `grep "[RecState]" KSP.log` now shows every recorder lifecycle boundary as a single structured line (mode, active recording id, buffer levels, pending slots, chain state, sequence numbers). Diagnoses F5/F9 / EVA / dock / undock bugs in one grep pass.
- Diagnostics report accessible via Ctrl+Shift+T or Settings > Diagnostics - storage, memory, frame budget, save/load timing, health counters. Dumps to KSP.log.
- Automatic rate-limited `[WARN]` when playback exceeds 8ms/frame or recording exceeds 4ms/frame.
- New `ParsekLog.WarnRateLimited` API.

### Bug Fixes - Quickload-resume hardening

- `#293` F5/F9 during a multi-stage (tree) recording no longer kills the recording - quickload seamlessly resumes where the quicksave was made.
- `#294` F5/F9 during a single-vessel recording now seamlessly resumes recording from the quicksave point instead of silently stopping.
- `#267` Restore coroutine reentrancy guard: `OnVesselSwitchComplete`, `OnVesselWillDestroy`, and `FinalizeTreeOnSceneChange` now skip while the quickload-resume or vessel-switch restore coroutine is mid-yield.
- `#268` Belt-and-braces snapshot capture in `StashActiveTreeAsPendingLimbo` ensures null-snapshot leaves get a fresh vessel snapshot while the vessel is still alive, before the scene reload.

### Developer Tools

- `#269` Test runner now survives scene transitions (`Instantly + DontDestroyOnLoad`), enabling multi-scene coroutine tests. Three QuickloadResume in-game tests added: bridge canary, mid-recording resume identity, reentrancy guard verification.
- `#269` QuickloadResume's mid-recording canary now self-primes through a real launch-triggered auto-record before F5/F9, so it no longer depends on manual pad setup while still covering an in-flight recording.
- `#265` Nine in-game tests added for code paths xUnit can't reach (AudioSource dependency): ghost audio pause/unpause, terminal orbit backfill from orbit segments, and part-state seeder consistency.

### Bug Fixes & Maintenance

- `#302` Tree recordings no longer falsely auto-discarded as "idle on pad" after a scene change - max distance from launch was lost during save/load, making every recording appear to have never left the pad.
- `#303` Ghosts outside the physics bubble no longer clip underground - terrain LOD mismatch at distance caused the 0.5m clearance floor to be insufficient; now lerps from 2m at the bubble edge to 5m at 120km.
- **Fix ghost icon popup appearing at screen center instead of near cursor (#196).** Matched KSP's stock `MapContextMenu` positioning pattern: (0,0) anchors, forced layout rebuild, and `AnchorOffset` so the menu opens below the click point.
- `#283` Fixed ghost position pops at TrackSection boundaries by seeding the new section with the closing section's boundary point; also skips spurious cross-reference-frame discontinuity warnings.
- `#298` Ghost engine/RCS flames now auto-start on debris booster ghosts whose engines were running at separation. Debris recordings also get proper EngineIgnited seed events inherited from the parent vessel at decouple time.
- `#299` Terminal EngineShutdown events no longer survive into committed recordings when a standalone recording promotes to a tree during breakup.

- `#291` EVA spawn walkback now correctly detects the active vessel (parent rocket) as a blocker, so kerbals walk back to a clear position instead of spawning on top of their parent vessel.
- `#285` Background vessel splits no longer create empty parent-continuation recordings when the parent vessel is already destroyed.
- `#288` Ghost map icons now appear immediately after re-entry from orbit instead of requiring W (Watch) to be pressed first.
- `#289` End-of-mission spawn-at-end now correctly materializes splashed-down vessels and EVA kerbals after a rewind+merge.
- `#292` F9 quickload after a Tree Merge no longer silently drops recordings created during the merge.
- `#298` Rewind buttons no longer blocked by "Merge or discard pending recording first" after a tree merge - pending standalone recordings are auto-committed.
- `#299` EVA kerbal crew end states now correctly inferred (previously showed Unknown with infinite reservation because snapshot crew extraction fails for EVA vessels).
- `#300` Phantom terrain crash detection: EVA kerbals destroyed by KSP's pack-time terrain collision within 5s of a safe (Landed/Splashed) state are classified as Landed instead of Destroyed.
- `#301` Vessels alive at scene exit no longer marked Destroyed - terminal state inferred from trajectory when vessel unloaded during KSC transition.
- `#290a` Pending Limbo tree no longer discarded on revert - fixes lost debris recordings and missing proto vessels after merge-then-revert.
- `#290b` Ghost engine skirt/shroud now hidden at build time when the snapshot shows the shroud was already jettisoned.
- `#290c` Ghost map icon no longer flickers during time warp - zone warp exemption threshold lowered from >4x to >1x, and ghost warp suppression is now skipped in map view so icons stay visible at any warp speed.
- `#287` Ghost engine flames on multi-stage rockets (Kerbal X Mainsail + boosters) no longer turn off permanently after booster staging.
- `#278` EVA kerbals walking at the moment of revert/vessel-switch are now correctly classified Landed instead of Destroyed, so the merge dialog can spawn them at end of recording.
- `#277` Stand-in crew is now placed correctly when a launch crew member was on EVA at merge time.
- `#284` Background debris recording capped at primary debris only - cuts the recording count from ~25 to ~4-6 entries per Kerbal X launch.
- `#282` Landed ghost vessels and end-of-recording respawned vessels no longer clip into terrain.
- `#297` Map view now shows custom icons for all active ghost vessels, including atmospheric/landed ghosts beyond visual range.
- `#295` Vessels that sit idle on the launch pad are now auto-discarded instead of triggering a merge dialog.
- `#300` Revert-to-launch on a first flight no longer silently loses the recording - the merge dialog now appears correctly instead of the recording being mistaken for a quickload resume.
- `#280` Background debris recordings now persist their trajectory data across scene reloads.
- `#281` Decouple events on mixed-symmetry stages are no longer lost when a terminal-event collision occurs at the same physics frame.
- `#272` F5/F9 no longer destroys the entire launch tree.
- `#273` Tree recording trajectory is no longer silently lost across scene reloads.
- `#274` F9 after EVA resumes the tree instead of finalizing it.
- `#276` F5 → fly → F9 no longer commits the intermediate flight as an orphan recording.
- `#275` Watch buttons in the Recordings Manager now show explanatory tooltips for every disabled state.
- `#264` EVA kerbals spawn at their exact recorded walked position instead of on top of the parent vessel.
- `#263` Ghost boosters are no longer left visible on the ghost after a symmetry-group decouple.
- `#266` Switching to a distant vessel via the Tracking Station now preserves the in-progress mission tree instead of finalizing it on scene reload.
- Quicksave + quickload during an active recording no longer fragments the mission, produces partial ghost orbits, or scatters crew across orphan recordings.
- `#244` Ghost no longer stays icon-only for the entire Kerbin→Mun transfer.
- `#246` EVA on an airless body no longer generates multiple "approach" segments.
- `#248` EVA boarding is no longer misclassified as vessel destruction.
- `#254` Capsule spawned with wrong crew - now reverse-maps stand-ins through `CrewReplacements` before inferring end states.
- `#245`/`#247` Ghost map markers no longer appear at wrong positions for hidden ghosts.
- `#243` Watch camera now honors the distance cutoff for orbital recordings.
- `#250` End column no longer shows "-" for chain mid-segments.
- `#249` Planted flags are now visible during ghost playback when the ghost is in the Beyond zone.
- `#251` Recording phase label now updates after SOI change.
- `#255` Engine FX no longer killed during ghost playback after a false-alarm booster decouple.
- `#259` Orbital recordings now capture `TerminalOrbitBody` on every terminal-state path.
- `#258` Non-chronological trajectory points from quickload mid-recording are trimmed.
- `#257` Hyperbolic escape orbits no longer fail the `OrbitSegmentBodiesValid` in-game test.
- `#260` Removed dead `.pcrf` ghost geometry scaffolding.
- `#261` Diagnostics playback budget shows `N/A` instead of `0.0 ms` when no data available.
- `#262` Diagnostics storage scan no longer warns about recordings with null snapshots.
- `#264` follow-up: `StripEvaLadderState` no longer writes an invalid literal to the EVA FSM `state` field.
- `#256` Capped slow-motion trajectory sampling; new `Min sample interval` slider in Settings (default 0.2 s).
- `#252` Group hide checkbox now toggles all member recordings.
- Ghost orbit line now suppressed below atmosphere for segment-based ghosts.
- Rover recordings no longer include stale chain-promotion seed events.
- Ghost audio now mutes when the ESC pause menu is open.
- Ghost camera cutoff persists across rewind and KSP restarts.
- Closed `#156` (lifecycle test coverage - decision logic already extracted to pure/static methods with full coverage).
- Closed `#188` (spawned surface vessels in map view are real KSP vessels, expected).
- Deferred `#189b` (ghost escape orbit line) to Phase 11.5.
- Deferred `T43` (mod compatibility testing) to the last phase of the roadmap.
- Bump version to 0.7.2.

### In-Game Tests added

- `SpawnHealth` (3 tests) - regression coverage for `#132`, `#112`, `#149`.
- `ContinuationIntegrity` (2 tests) - regression coverage for `#95`.
- `RewindSaves` (1 test) - regression coverage for `#159`, `#166`.
- `TerminalOrbit` (2 tests) - regression coverage for `#203`, `#219`.
- `CrewReservationLive` (2 tests) - regression coverage for `#233`, `#46`.

---

## 0.7.1

### Bug Fixes

- **Fix crash breakup debris not recorded when recorder tears down before coalescer (#218).** The
  post-destruction merge dialog stopped the recorder before the 0.5s crash coalescer window ended,
  so the breakup event had no recorder to attach to. It now waits for the coalescer (5s real-time
  timeout), and the continuation recorder is marked destroyed so the tree dialog guard no longer
  aborts wrongly.
- **Fix spawn permanently blocked by duplicate vessel after rewind (#112).** A quicksave-loaded
  duplicate of a spawned vessel could survive cleanup and block the spawn position forever. A
  collision blocker carrying the recording's vessel name is now recovered once and the spawn
  re-checked, without recovery loops. Collision-block counts and the spawn-abandoned state are now
  reset on rewind.
- **Fix atmospheric ghost markers not appearing in Tracking Station (#240).** `OnGUI` had a terminal state filter that skipped non-Orbiting/non-Docked recordings, blocking atmospheric trajectory markers for SubOrbital, Destroyed, Recovered, and Landed recordings even during their active flight window. The UT range check already handles temporal visibility correctly. Extracted `ShouldDrawAtmosphericMarker` as testable pure method.
- **Fix delayed proto-vessel ghost creation after merge dialog commit.** When a recording was committed via the merge/approval dialog while in the Tracking Station, proto-vessel ghosts took up to 2 seconds to appear (waiting for the lifecycle tick). Now detects committed recording count changes and forces an immediate lifecycle tick.
- **Fix deferred spawn queue split-brain (#132).** `HandlePlaybackCompleted` in `ParsekPlaybackPolicy` added deferred spawn IDs to the policy's `pendingSpawnRecordingIds`, but `FlushDeferredSpawns` in `ParsekFlight` read from its own never-populated duplicate set. Deferred spawns during warp silently never flushed. Moved `FlushDeferredSpawns` to the policy, eliminated the duplicate fields.
- **Wire up spawn-death detection (#132).** `RunSpawnDeathChecks` now runs before each engine update, detecting spawned vessels that died since last frame. Increments `SpawnDeathCount`, resets for re-spawn, or abandons after 3 cycles. Previously `SpawnDeathCount` was never incremented in the engine path.
- **Fix mid-tree spawn entries at EVA/staging boundaries (#227).** When a kerbal EVA'd or a stage separated, the timeline showed a premature "Spawn: Kerbal X" at the branch time. Two-sided fix: (1) suppress parent spawn when a same-PID continuation child exists via new `HasSamePidTreeContinuation` helper, (2) allow tree-child leaf recordings to produce spawn entries. Breakup-only recordings (no same-PID continuation) correctly still spawn.
- **Fix toolbar icon texture compression warning (#154).** Replaced 38x38 and 24x24 toolbar icons with 64x64 and 32x32 power-of-two versions. KSP can now DXT-compress the textures.
- **Fix ghost creation failing for orbital debris ("no orbit data") (#219).** `CaptureTerminalOrbit` only ran when `FindVesselByPid` returned a live vessel. Orbital debris with 30s TTL was often destroyed by finalization time, leaving terminal orbit fields empty. `PopulateTerminalOrbitFromLastSegment` now recovers orbit data from the last `OrbitSegment`.
- **Fix green sphere ghost for debris destroyed during coalescing window (#157).** Pre-capture vessel snapshots at split detection time and carry them through the CrashCoalescer. When `CreateBreakupChildRecording` runs 0.5s later and the vessel is destroyed, the pre-captured snapshot provides `GhostVisualSnapshot` instead of falling back to a green sphere.
- **Fix Settings window GUILayout exception (#217).** The ghost soft caps toggle caused an IMGUI Layout/Repaint mismatch: the early `return` in `DrawGhostSettings` skipped slider controls when caps were disabled, but a toggle click between passes changed the control count. 72 exceptions per session, window stuck at 10px. Fix: sliders always drawn, grayed out via `GUI.enabled` when caps disabled.
- **Fix W (watch) button staying enabled on debris boosters (#194).** After booster separation, one debris recording could have an active ghost with the W button enabled. Added `IsDebris` guard to watch eligibility check and "Debris is not watchable" tooltip.
- **Fix vessels and EVA kerbals spawning high in the air (#231).** Vessels with `terminal=Landed` spawned at their last trajectory point altitude (still descending), fell, and exploded. Three spawn paths lacked altitude clamping (flight scene, KSC, tree leaves). Now all paths clamp LANDED to terrain+2m clearance, override snapshot position AND rotation from the last trajectory point. Vessels spawn in their near-landing orientation instead of mid-flight descent pose.
- **Fix ghost map markers missing / wrong positions after save/load (#203).** `SaveRecordingMetadata` / `LoadRecordingMetadata` (standalone recordings) never serialized the 8 terminal orbit fields. After save/load, all standalone recordings had `TerminalOrbitBody = null`, so `HasOrbitData` returned false and no ghost map ProtoVessels could be created. Tree recordings were unaffected (separate serialization path). Now serialized in both paths.
- **Fix tree root recording showing T+ countdown instead of terminal state (#186).** Continuation sampling extends a committed recording's `EndUT` past current time, causing the status column to show "T+5m 23s" instead of "Landed". Now checks `TerminalStateValue` in all three status paths (row display, group aggregate, sort key). Group status also shows the best non-debris terminal state instead of generic "past".
- **Fix green sphere fallback for debris ghosts with no snapshot (#232).** Debris from mid-air booster collisions had no vessel snapshot, causing distracting green spheres during watch mode playback. Now skips ghost creation entirely for snapshotless debris. Non-debris keeps sphere fallback as safety net.
- **Fix continuation data persisting through revert (#95, items 3-5).** After EVA or undock,
  continuation appended points and overwrote snapshots on already-committed recordings, so after
  revert/rewind ghosts showed trajectory from an abandoned timeline. The commit-time boundary and
  pre-continuation snapshots are now kept: a normal stop bakes the data, a revert truncates points
  and restores snapshots.
- **Fix R (rewind) button missing on tree branch recordings (#159, #166).** Tree branch recordings (EVA kerbals, decoupled stages) had no `RewindSaveFileName` because rewind saves are only captured at launch. Added tree-aware lookup: `GetRewindRecording` resolves through the tree root so branches can rewind to the original launch point. `InitiateRewind` and `ShowRewindConfirmation` now use the owner recording's fields for correct vessel stripping, UT display, and future-recording count.
- **Fix timeline not refreshing after commits, rewinds, and KSC spending.** `LedgerOrchestrator.OnTimelineDataChanged` callback now wires to `TimelineWindowUI.InvalidateCache()`, ensuring the timeline view refreshes when data changes from commits, rewinds, time warp, KSC spending, and game load.
- **Fix FormatDuration overflow for long careers.** Changed `int` → `long` to support durations exceeding 68 years.
- **Fix timeline footer VesselSpawn count.** Footer now correctly counts all Recording-source entries instead of skipping VesselSpawn via early `continue`.

### Spawn System Hardening

- **Per-part identity regeneration on spawn (#234).** Spawned vessel copies now get fresh per-part
  persistent ids, flight ids, mission ids and launch ids, not just a new vessel GUID. Previously
  they shared all part PIDs with the original, causing tracking station / map view conflicts and
  likely contributing to spawns blocked by their own copy.
- **G-force suppression after spawn (#235).** `IgnoreGForces(240)` now called on newly spawned vessels in both `RespawnVessel` and `SpawnAtPosition`. Without this, KSP calculates extreme g-forces from position correction after `ProtoVessel.Load()` and can destroy the vessel immediately. The existing `MaxSpawnDeathCycles = 3` guard was treating this symptom.
- **Global PID registry cleanup (#237).** Old part `persistentId` values are now removed from `FlightGlobals.PersistentUnloadedPartIds` before assigning new ones during identity regeneration. Prevents phantom entries accumulating over spawn/revert cycles in long sessions.
- **Robotics reference patching (#238).** `PatchRoboticsReferences` remaps `ModuleRoboticController` (KAL-1000) part PID references in `CONTROLLEDAXES`/`CONTROLLEDACTIONS`/`SYMPARTS` after identity regeneration. Without this, Breaking Ground DLC robotics controllers lose their servo bindings on spawned copies.
- **Post-spawn velocity zeroing (#239).** `ApplyPostSpawnStabilization` zeroes linear and angular velocity on freshly spawned surface vessels (LANDED/SPLASHED/PRELAUNCH) to prevent physics jitter. Orbital spawns are excluded via `ShouldZeroVelocityAfterSpawn` guard.
- **isBackingUp investigation (#236).** Confirmed via decompilation that `Vessel.BackupVessel()` sets `isBackingUp = true` internally. No fix needed - added documentation comment.

### Recording Optimizer

- **All-boring leaf recordings now trimmed to minimal window.** After optimizer splits produce an all-SurfaceStationary or all-ExoBallistic leaf recording (e.g., vessel sitting on Mun after approach/surface split), `TrimBoringTail` now trims to `Points[1].ut + buffer` instead of skipping. Previously, these recordings survived indefinitely because `FindLastInterestingUT` returned NaN with no reference point. The ghost now finishes in seconds instead of replaying minutes of stationary vessel.
- **Documented ChildBranchPointId split invariant.** Added comments in `RecordingStore.RunOptimizationPass` explaining why unconditional move of `ChildBranchPointId` to the second half is safe (BP is always at recording's temporal end) and why `BranchPoint.ChildRecordingIds` doesn't need updating (chain linkage provides the connection).

### Code Quality

- **Remove dead forwarding properties (#133).** Removed unused `overlapGhosts` and `loopPhaseOffsets` private forwarding properties from ParsekFlight - zero internal callers, external code accesses `engine.*` directly.
- **Centralize time conversion system (#187).** One `ParsekTimeFormat` class now owns calendar-aware
  compact, full and countdown duration formatting, all respecting the Kerbin/Earth time setting,
  replacing four duplicate implementations. The merge dialog now correctly shows days and years for
  long recordings.
- **Timeline per-frame allocation cleanup.** Deduplicated vesselNameById dictionary, replaced `OrderBy().ToList()` with in-place `Sort()`, cached retired kerbals and stats text (rebuilt only on filter change), added `Dictionary<string, Recording>` for O(1) `FindRecordingById` lookup (was O(N) per row).

### Tests

- 119 new test cases. 5064 total passing.

### Location Context (Phase 10)

- **Biome captured at recording start and end.** Timeline shows "Landed at Midlands on Mun" instead of "Landed on Mun". Uses `ScienceUtil.GetExperimentBiome` - works for all stock bodies and biomes.
- **Vessel situation at recording start.** Humanized display: "Flying", "Orbiting", "Prelaunch" (not raw KSP ALL_CAPS enum names).
- **Stock launch site name captured.** Launch Pad, Runway, and Making History DLC sites (Desert Airfield, Woomerang Launch Site, Island Airfield) detected via `FlightDriver.LaunchSiteName`. Timeline shows "Launch: Vessel from Launch Pad on Kerbin".
- **Biome injected into spawn entries.** Surface situations (Landed, Splashed) get "at [biome] on [body]". Orbital situations pass through unchanged.

### Timeline Improvements

- **Tree branch recordings filtered from timeline.** Staging debris, booster separations, and decouple children no longer show as spurious "Launch:" or "Spawn:" entries. Only true launches and EVAs appear.
- **Destroyed terminal spawn entries removed.** "Spawn: Bob (Destroyed)" no longer appears - you can't spawn a destroyed vessel.
- **Spawn text shows body name for all terminal states.** Previously only orbital terminals showed the body.
- **Diagnostic logging for timeline construction.** Each included/excluded entry logged with classification flags and skip reasons.
- **Crew death entries in timeline (#229).** New `CrewDeath` timeline entry type (T1 significance). When a recording has `CrewEndStates` with `Dead` kerbals, "Lost: Bob Kerman (Vessel Name)" entries appear at recording EndUT with red-tinted color. Makes crew deaths visible in the mission narrative.
- **EVA crew reassignment noise filtered (#228).** KSP auto-reshuffles remaining crew when someone EVAs, generating spurious KerbalAssignment actions. These are now filtered by matching `(RecordingId, UT)` against EVA branch keys built from EVA recordings' parent info.

### Crew Reservation

- **Fix EVA kerbals disappearing after spawn or player EVA (#46, #233).** `RemoveReservedEvaVessels` was deleting any EVA vessel whose crew name was in the `crewReplacements` dict, including Parsek-spawned vessels (#233) and player-created EVAs (#46). Two guards added: (1) loaded EVA vessels (in the physics bubble) are always kept. (2) Vessels whose `persistentId` matches a committed recording's `SpawnedVesselPersistentId` are kept.

### Tests

- 4 new test cases (all-boring leaf trim, tree-with-branch-point optimizer integration, all-boring-too-few-points guard, end-to-end approach/surface split+trim). 4977 total passing.
- 23 new test cases (crew death timeline entries, EVA reassignment filtering, spawned EVA PID guard, BuildEvaBranchKeys, BuildSpawnedVesselPidSet). 5007 total passing.

### Documentation

- **Gloops design document rewritten.** `docs/dev/gloops-recorder-design.md` now grounded in actual codebase - maps 1:1 to existing types (IPlaybackTrajectory, GhostPlaybackEngine). Extraction plan identifies 17 files to move, 2 needing pre-extraction splitting.
- **Roadmap updated.** Phase 10 renamed to Location Context. Phase 11.5 (Recording Optimization & Observability) added. Phase 15 (Mod Compatibility) added as final phase - stock-first approach. Gloops extraction placed as Phase 13 prerequisite.
- `docs/dev/recording-optimizer-review.md` - full investigation of the recording post-processing optimizer covering multi-environment split logic, branch point re-parenting safety, and two end-to-end mission scenarios (Mun landing, Duna rover to Kerbin sample return).

---

## 0.7.0

### Timeline (Phase 9)

- **Unified timeline view replaces Game Actions window.** Chronological, read-only view of all committed career events sorted by UT. Current-UT divider separates past (full color) from future (dimmed). See `docs/parsek-timeline-design.md`.
- **Two-tier filtering.** Overview shows mission structure (launches, milestones, contracts, facilities). Detail adds all resource transactions (science, funds, reputation).
- **Three source filters.** Recordings (launches/spawns), Actions (deliberate player choices: tech, build, hire), Events (gameplay consequences: milestones, science earned, contract completions).
- **Rewind / Fast-Forward from timeline.** R button on past recordings, FF button on future recordings - same behavior as Recordings Manager.
- **GoTo cross-link.** GoTo button on recording entries opens the Recordings Manager, unhides the recording if hidden, expands parent groups, and scrolls to it.
- **Humanized display text.** Science subjects split and spaced (`crewReport@KerbinSrfLaunchpad` → `Crew Report @ Kerbin Launchpad`). Tech nodes, milestones, and strategy names humanized. Milestone IDs with `/` shown as ` - ` separator.
- **EVA-aware entries.** EVA recordings show `EVA: Jeb from Mun Lander (MET 5s)` instead of `Launch:`. Boarded kerbals show `Board: Jeb (Mun Lander)`. EVA self-assignment entries filtered out.
- **Spawn entries at EndUT with situation.** `Spawn: Vessel (Landed on Mun)` using KSP's VesselSituation. Falls back to terminal state + orbit body.
- **Mission Elapsed Time on launch entries.** `Launch: Vessel (MET 1d, 2h, 30m)` showing only non-zero components (KSP calendar: 6h days, 426d years). Chain recordings show full chain duration.
- **Resource budget summary.** Funds/science/reputation reserved vs. available at top of window. Game-mode aware (hidden in sandbox, science-only in science mode).
- **Footer statistics.** Recording count, revert count, action count, event count.
- 53 timeline-specific tests, 4870 total.

---

## 0.6.2

### Bug Fixes

- **Fix vessel not spawned at end of playback when parts break off on impact (#224).** Breakup-continuous foreground recordings (where `ProcessBreakupEvent` sets `ChildBranchPointId` without creating a same-PID continuation) are now recognized as effective leaves via `IsEffectiveLeafForVessel`. Snapshot refreshed post-breakup to reflect surviving vessel. Added diagnostic spawn-suppression-reason logging.
- **Fix spawn-in-air: altitude clamping for surface terminal states.** Breakup-continuous recordings used the last trajectory point (still descending) as spawn position. Splashed vessels spawned above sea level; KSP reclassified them to FLYING. Altitude now clamped to 0 for Splashed, terrain height for Landed.
- **Fix boring tail trim skipped for breakup-continuous leaves (#185).** `IsLeafRecording` in `RecordingOptimizer` rejected recordings with `ChildBranchPointId` without checking effective-leaf status. Ghost sat motionless on the surface for the full recording duration instead of trimming the idle tail and spawning promptly.
- **Fix camera black screen on distant vessel spawn.** `DeferredActivateVessel` called `ForceSetActiveVessel` on unloaded vessels (beyond physics range), triggering a full FLIGHT→FLIGHT scene reload. Now skips activation for unloaded vessels - camera stays on the pad.
- **Fix GhostChain.GhostStartUT set to rewindUT instead of earliest claim time (#225, T51).** `GhostStartUT` was initialized to the `rewindUT` parameter, making the in-game test `ChainTimeRangesValid` fail for all 13 chains with valid SpawnUT. Now set to `links[0].ut` (earliest chain link time).
- **Stateless spawn dedup bypass replaces fragile ForceSpawnNewVessel flag (#226).** Per-recording transient flag (lost on Recording object recreation mid-scene) replaced with single static `RecordingStore.SceneEntryActiveVesselPid`. `SpawnVesselOrChainTip` derives bypass decision from current game state at spawn time. Removed `MarkForceSpawnOnActiveVesselRecordings`, `MergeDialog.MarkForceSpawnOnTreeRecordings`, and all per-recording flag-setting code.

### Crew Reservation

- **Refactor kerbal reservation to not use rosterStatus=Assigned (T44).** Reserved kerbals now keep
  their natural roster status (typically Available) and the VAB/SPH crew dialog filters out reserved
  and retired kerbals instead. This ends the assignment-validation tug-of-war (~27 KSP warnings per
  session) and the Astronaut Complex count mismatch; both workaround patches and dead code are
  removed.

### Code Quality - Refactor-3

- **Pass 1: 48 sub-methods extracted across 9 files.** Method extraction within files for long methods in GhostPlaybackEngine, FlightRecorder, GhostVisualBuilder, GhostPlaybackLogic, ParsekUI, ParsekFlight, RecordingStore, VesselSpawner, ParsekScenario. No logic changes.
- **Pass 3A: SafeWriteConfigNode deduplicated.** Four independent safe-write implementations (Ledger, RecordingStore, GameStateStore, MilestoneStore) consolidated into shared `FileIOUtils.SafeWriteConfigNode`. MilestoneStore gains error handling it previously lacked.
- **Pass 3B: SuppressionGuard struct.** 10 manual try/finally suppression-flag blocks across 4 files replaced with `IDisposable` `SuppressionGuard` struct (Crew, Resources, ResourcesAndReplay factories).
- **Pass 3C: ParsekUI window extractions.** Three self-contained windows extracted from ParsekUI (4,773 → 3,698 lines): `UI/GroupPickerUI` (373 lines), `UI/SpawnControlUI` (321 lines), `UI/ActionsWindowUI` (500 lines).
- **T45: `HasOrbitSegments` added to `IPlaybackTrajectory` interface.** 13 inline `OrbitSegments != null && .Count > 0` checks replaced across 6 files. `MockTrajectory` updated.
- **Pass 4: Remaining UI & watch-mode extractions (T46-T50).** Five more extractions complete the
  refactor: the test runner, settings window and recordings table (now owning the group picker) move
  out of ParsekUI into `UI/`, and camera-follow / watch mode moves out of ParsekFlight into
  `WatchModeController`. Dead `MilestoneStore.SuppressLogging` code removed.
- 4,816 tests pass throughout. Zero logic changes.

### Tests

- **40 new in-game runtime tests across 9 categories (PR #130).** Nearly doubles the runtime suite
  (50 to 90). New categories cover ghost lifecycle, part-event FX, game-action health, ghost chains,
  tree integrity, scene and patch presence, KSP API sanity, ghost map orbits and spawn collision.
- **`InGameAssert.Skip()` for honest test reporting.** Tests that cannot exercise their assertions (no active ghosts, no committed trees, wrong game mode) now report as SKIPPED instead of silently passing. The test runner catches `InGameTestSkippedException` in both sync and coroutine paths, so results clearly distinguish "tested and passed" from "could not test".

---

## 0.6.1

### Game Actions & Resources

- **Fix career funds/science/reputation zeroed on save load (#222).** Loading a career save,
  especially after a sandbox save in the same session, set all resources to 0: no seed actions were
  created and the patcher zeroed KSP's correct values. Patching is now skipped without a seed, the
  seed check resets on each save load, and a deferred step captures the correct values after
  loading.

### Ghost Visuals

- **Fix invisible shrouds on ghost engines with variants (PR #124).** Engine shrouds (e.g. Poodle
  skirt, EP37 engine plate covers) were permanently invisible on ghosts. Variant names are now read
  where KSP persists them, multi-model part transforms match variant rules after stripping path
  prefixes, and variant-hidden transforms are no longer mistaken for jettisoned shrouds at recording
  start.

### Watch Mode

- **Fix watch camera cutting off on orbital ghosts.** The 300km camera cutoff was unconditionally exiting watch mode when a ghost exceeded the distance - even for orbital recordings that naturally travel far during ascent/orbit. Orbital recordings (those with orbit segments) are now exempt from both the watch-exit cutoff and the Watch button distance gate. Also added missing log entry on individual recording Watch button clicks.

### Recording

- **Close commit-to-save crash window (T15).** Recording data no longer lives only in RAM between commit and the next `OnSave()` cycle. New `FlushDirtyFiles()` writes `.prec`, `_vessel.craft`, and `_ghost.craft` to disk immediately on commit and again after the recording optimization pass (merge/split/trim). If the immediate write fails, `FilesDirty` stays true and `OnSave` retries as before - no behavior change in the failure path.

### Code Quality

- **ChainSegmentManager field encapsulation (T35).** Added `ApplyChainMetadataTo(Recording)`, `IsTrackingContinuation`/`IsTrackingUndockContinuation` properties, and `TryGetContinuationRecording`/`TryGetUndockContinuationRecording` accessors. ParsekFlight chain metadata copy sites and continuation access patterns now use these instead of direct field access.
- **Continuation recording index validation (T36).** `ContinuationRecordingId` and `UndockContinuationRecId` stored alongside int indices. `TryGet` accessors validate the ID matches before returning, detecting stale indices if recordings are ever removed mid-flight.
- **Breakup child recording dedup (T31).** Extracted `CreateBreakupChildRecording` static helper. 4 child-recording creation loops across `ProcessBreakupEvent` and `PromoteToTreeForBreakup` replaced with one-liner calls.

### UI

- **Simplified merge dialog.** All merge/commit confirmation dialogs (standalone, chain, tree, multi-vessel tree) now use a unified simple format: vessel/tree name and duration, with consistent "Merge to Timeline" / "Discard" buttons. Multi-vessel trees auto-apply default persist/ghost-only decisions (surviving vessels persist, destroyed are ghost-only) without per-vessel UI. Removed verbose per-vessel summaries, point counts, distances, and situation text.
- **In-game test runner.** New runtime test framework opened with **Ctrl+Shift+T** (any scene) or
  Settings > Diagnostics, running tests inside KSP for what xUnit cannot cover (Unity objects, live
  KSP APIs, ghost visuals, crew roster). Ships 50 tests across 13 categories, supports multi-frame
  tests and per-category runs, shows color-coded results and exports `parsek-test-results.txt` after
  each run.

### Showcase Recordings

- **Fix kerbal-with-flag height mismatch (T37).** Flag plant showcase kerbalEVA now uses `ShowcaseAltitudeOffset` for top-aligned height, matching other showcase parts.

### Ghost Playback

- **Fix ghost icon through planet (#212b).** In the tracking station the ghost vessel icon no longer
  follows the full Keplerian ellipse through the planet: its propagation is clamped to the visible
  arc, so the icon freezes at the arc endpoint instead of going underground. The earlier approach
  had silently failed for ghost vessels.
- **Chain-aware tracking station ghosts (#215).** Tracking station ghost creation now respects recording chains. Intermediate recordings superseded by later recordings in the same chain no longer get stale ghost ProtoVessels. Only chain-tip recordings with orbital data create ghosts.
- **Tracking station ghost lifecycle (#215).** Ghost ProtoVessels are now removed from the tracking station vessel list when game time passes their orbit segment endUT. Previously, ghosts were created once at scene init and persisted until scene exit regardless of time progression. Ghosts are also created dynamically during time warp when UT enters an orbit segment range.
- **Atmospheric ghost icons in tracking station.** Ghost vessel icons are now visible during
  atmospheric flight phases (launch, reentry) in the tracking station, drawn directly from
  trajectory data with the same projection as flight-scene map markers and no ProtoVessel (avoiding
  the position mismatch of #172). Icon rendering is shared between the flight and tracking station
  scenes.
- **Watch mode for distant ghosts (T39).** Watch button is no longer disabled for ghosts beyond the 120km visual rendering zone. The zone boundary is about rendering from the active vessel's camera - irrelevant for watch mode which moves the camera to the ghost. The only limit is now the user-configurable `ghostCameraCutoffKm` setting (default 300km).

### Recording

- **Debris recording filtering (T38).** Trivial crash fragments (single struts, panels, shroud pieces) are no longer recorded during breakup events. `ShouldRecordDebris` filters debris before Recording creation - vessels with fewer than 3 parts AND less than 0.5 tons are skipped entirely (no BackgroundRecorder tracking, no per-frame sampling). Spent boosters and multi-part stages pass the filter.

### Tests

- **ChainSegmentManager unit tests (T34).** New tests cover the continuation-sampling guard paths,
  the sampling wrappers, stop-all-continuations branching with chain identity preservation, and the
  snapshot-refresh guards.

### Architecture

- **KerbalsModule converted to IResourceModule (T42).** KerbalsModule now participates in the RecalculationEngine walk lifecycle instead of operating as a separate bridge. Added `PostWalk()` phase to IResourceModule interface. Removed 19 redundant `RecalculateAndApply()` calls. Added old-save migration for KerbalAssignment actions. Fixed latent bug where dead crew (absent from VesselSnapshot) weren't reserved for MIA respawn override.
- **Fix Astronaut Complex "Assigned" tab mismatch (#216).** KSP's `ValidateAssignments` set Parsek-reserved kerbals to Missing (not on any vessel), and `GetAssignedCrewCount` counted them despite the list being empty. Two Harmony postfixes: `KerbalAssignmentValidationPatch` restores Assigned status after validation, `AssignedCrewCountPatch` subtracts managed kerbals from the tab count.

### Documentation

- **TODO cleanup.** Marked T17 (game actions redesign), T25/D20 (playback engine extraction), T28/D2 (commit-pattern dedup), T32 (test audit), T34 (ChainSegmentManager tests), T41 (suborbital orbit line), T41b (atmosphere on-rails skip), T18/T35/T36/T37, T14, T29/T40 (closed), T31, and T13 as done.

---

## 0.6.0

### Ghost Playback

- **Suborbital orbit line (T41).** Ghost orbit lines now show during suborbital coasting, from
  recorded orbit segments or, for pure-physics recordings, from state vectors once above the
  atmosphere. Lines are hidden below the atmosphere (70km on Kerbin) or below 1500m on airless
  bodies, with hysteresis against flicker. Tracking station orbit lines stay limited to stable
  orbits.
- **Ghost orbit line suppression (Harmony).** New `GhostOrbitLinePatch` postfix on `OrbitRendererBase.LateUpdate` hides the orbit line for ghost ProtoVessels below atmosphere while keeping the native KSP map icon visible. Also hides Ap/Pe/AN/DN markers when orbit line is hidden.
- **Debris map markers hidden.** Debris ghost recordings no longer show green dot markers in map view.
- **Stock vessel type icons for ghost markers.** Ghost map markers now use KSP's actual vessel type icons (Ship, Probe, Rover, Station, Plane, etc.) from the orbit icon atlas instead of a plain green dot. Icons are color-tinted per vessel type. Falls back to a diamond shape before MapView initialization.
- **Ghost orbit arc clipping.** Tracking station ghost orbit lines now render only the arc between
  the orbit segment's start and end UT instead of the full ellipse, so suborbital trajectories no
  longer draw lines through the planet. Stable-orbit ghosts keep the full ellipse; Ap/Pe/AN/DN nodes
  are hidden on partial arcs to avoid misleading markers.
- **Fix ghost icon through planet (#212b).** Ghost vessel icon no longer circles through the planet on the underground portion of the orbit. Replaced broken eccentric/true anomaly arc check (sign mismatch bug) with orbital-time-based check using `orbit.getObtAtUT()`. Added rate-limited logging for icon visibility decisions.
- **Chain-aware tracking station ghosts (#215).** Tracking station ghost creation now respects recording chains. Intermediate recordings superseded by later recordings in the same chain no longer get stale ghost ProtoVessels. Only chain-tip recordings with orbital data create ghosts. Fixes stale orbit display for vessels that have deorbited or been destroyed.
- **Ghost ProtoVessel pressure protection.** New `GhostCheckKillPatch` prevents KSP from destroying ghost ProtoVessels due to on-rails atmospheric pressure. Deorbit orbits pass through the atmosphere, triggering KSP's stock vessel destruction - if the map camera was focused on the ghost, this caused a NullRef cascade that broke scaled space rendering (planet disappeared, stuck exit).
- **Ghost surface clamp.** Ghost mesh clamped to body surface when Keplerian orbit goes underground (deorbit orbits with sub-surface periapsis). Prevents ghost tunneling through the planet during orbit-only recording sections.

### Format Reset

- **Recording format reset to version 0 (PR #114).** Clean break: the recording format version goes
  from 7 to 0, and all legacy migration code, rotation version branching, legacy ghost geometry
  fields and a field-rename fallback are removed (-500 lines). No behavioral change: the removed
  paths were already dead.

### Release & Distribution

- **Parsek.version file (T1).** Added `GameData/Parsek/Parsek.version` for AVC and CKAN version detection. Auto-copied to KSP GameData on build.
- **UI version display (T2).** Version label ("v0.6.0") shown at the bottom of the main Parsek window, read from AssemblyVersion at runtime.

### Recording Optimizer

- **Fix optimizer over-splitting (PR #111).** The optimizer was splitting recordings at every ExoPropulsive↔ExoBallistic boundary (engine on/off), creating 10+ chain segments for multi-burn missions. Introduced `SplitEnvironmentClass` to coarsen split decisions: ExoPropulsive/ExoBallistic are the same class ("exo"), SurfaceMobile/SurfaceStationary are the same class ("surface"). Splits now only happen at meaningful boundaries: atmo↔exo, exo↔approach, approach↔surface.
- **Approach environment for airless bodies.** New `SegmentEnvironment.Approach` (=5) classifies vessels below approach altitude on airless bodies (Mun, Minmus). Enables the optimizer to split landing/takeoff recordings so they can be looped independently. A typical Kerbin→Mun landing now produces ~4 segments (atmo, exo, approach, surface) instead of 10+.
- **Unified tree root recording.** `PromoteToTreeForBreakup` no longer creates separate root and continuation recordings. The main vessel gets one continuous recording through all breakups. Decoupled part events handle ghost visual updates (booster detach) during playback. Eliminates the 14s root fragment that couldn't show later staging events.
- **Debris loop sync.** Debris ghosts (separated boosters, fairings) now replay in sync with the parent recording's loop cycle. New `LoopSyncParentIdx` field links debris to the parent recording whose loop clock drives their playback. Boosters visibly separate and fly away on each loop iteration.
- **Boring tail trimming.** Leaf recordings that end with a long idle period (surface stationary or orbital coasting) are automatically trimmed to ~10 seconds past the last meaningful activity. Prevents ghosts from sitting motionless for extended periods before the real vessel spawns. Only applies to leaf recordings (no child branches or chain continuations).

### Game Actions & Resources System

Full career-mode resource tracking across the rewind timeline. Science, funds, reputation, milestones, contracts, kerbals, facilities, and strategies are now recorded, reconciled on rewind, and patched back into KSP's singletons.

- **Ledger-based recalculation engine.** All game state changes are stored as `GameAction` entries in a chronological ledger. On every commit, rewind, warp exit, or load, the engine walks the full action list from UT=0 forward, recomputing derived state from scratch. Deterministic - same actions always produce the same result.
- **7 resource modules** participate in the recalculation walk: Science (per-subject totals,
  diminishing returns, tech costs), Funds (earnings, spending, affordability, hire and facility
  costs), Reputation (with KSP's curve), Milestones (once-ever, body-specific ids), Contracts (full
  lifecycle, slots, deadline failures), Facilities (levels and destruction) and Strategies
  (activation, reward diversion).
- **KSP state patching.** After recalculation, `KspStatePatcher` syncs KSP to the ledger's computed
  state: science pool and per-subject totals, funds, reputation (set directly, no double curve),
  facility levels and destruction state, milestone achievement flags, and active contracts restored
  from snapshots.
- **Contract deadline failures.** Accepted contracts with deadlines are tracked. If a deadline expires before the contract is resolved, the engine injects a synthetic `ContractFail` action at the deadline UT with the contract's failure penalties. Deadline and penalty data captured at accept time with backward-compatible structured detail format.
- **Kerbal rescue detection.** Subscribes to `GameEvents.onKerbalTypeChange` to detect Unowned-to-Crew transitions (rescue pickup). Covers all rescue scenarios: EVA boarding, docking, claw grab, crew transfer.
- **Game state event recording.** `GameStateRecorder` subscribes to 15+ KSP GameEvents (contract lifecycle, crew changes, facility upgrades, tech research, milestones, science experiments, kerbal type changes). Events stored in `GameStateStore` per recording, converted to ledger actions at commit time.
- **Milestone ID path qualification.** Body-specific milestones now captured as `"Mun/Landing"` instead of ambiguous bare `"Landing"`. Uses reflection to read the private `CelestialBody body` field on KSPAchievements subclasses.
- **Strategy commitment rates.** Strategy reward diversion uses the player's chosen commitment level (0.01-0.25) instead of a hardcoded 1.0.
- **Warp facility patching.** Facility visuals patched at warp start and full recalculation on warp exit.
- **Retired Stand-ins UI.** Game Actions window shows retired kerbals (stand-ins displaced by returning originals) with count header. Section hidden when empty.

### Kerbal Lifecycle Management

- **Crew end-state inference.** Each crew member's fate is inferred from the recording's terminal state and end-of-recording vessel snapshot (Aboard, Dead, Recovered, Unknown).
- **Reservation system.** Reserved kerbals (appearing in committed recordings) are set to Assigned status, preventing KSP from assigning them to new missions. Permanent reservations for dead crew, temporary for recovered.
- **Stand-in chain system.** When a reserved kerbal needs to fly again, a stand-in is hired with the same trait. Chains can go multiple levels deep. Stand-in names persisted in KERBAL_SLOTS ConfigNode.
- **Retirement tracking.** When a stand-in is displaced by the original returning, the stand-in becomes "retired" - kept in roster (may appear in recordings) but blocked from dismissal.
- **MIA respawn override.** KSP's respawn mechanic (Dead-to-Available after delay) is overridden on every recalculation - reserved kerbals stay Assigned regardless.

### Bug Fixes

- **Chain segment gap event loss (#204).** When the optimizer splits a recording into chain segments at TrackSection boundaries, events falling in the UT gap between consecutive segments (e.g., `RecordsAltitude` at the atmosphere/space transition) were silently lost. `NotifyLedgerTreeCommitted` now extends each chain continuation's event window backward to the predecessor's EndUT. In career mode, this prevented milestone rewards from being credited.
- **Ledger reconcile pruning KSC milestones (#205).** `Ledger.Reconcile` pruned earning-type actions with null `recordingId`, incorrectly removing legitimate KSC spending milestones like `FirstCrewToSurvive` that are not associated with any recording. Fixed condition to allow null-recordingId earnings through.
- **KerbalDismissalPatch Harmony failure (#206).** The patch targeting `KerbalRoster.Remove` failed with "Ambiguous match" because the method has multiple overloads. Switched to `TargetMethod()` with explicit parameter types `new[] { typeof(ProtoCrewMember) }`.
- **Duplicate CrewStatusChanged events (#207).** KSP's delayed `onKerbalStatusChange` callbacks fired after the crew mutation suppression window closed, producing redundant `Assigned->Missing` events on every save cycle. Added `KerbalsModule.IsManaged` check to suppress status change noise for reserved/stand-in kerbals.
- **Chain tip missing terminalState (#208).** In tree mode, the active recording is non-leaf (has debris branches) so `FinalizeIndividualRecording` skipped its terminalState. Added explicit terminalState determination for the active recording in `FinalizeTreeRecordings`, which the optimizer propagates to the chain tip via `SplitAtSection`.
- **Looping chain crew release (#209).** Fixing the terminalState alone would free crew at the tip's EndUT while the ghost still loops. Added a `loopingChains` pre-scan in `KerbalsModule.Recalculate`: Recovered crews on chains with any looping segment keep `endUT=Infinity`. Disabling the loop correctly releases them.
- **Ghost tunnels underground during atmospheric on-rails (#210, PR #116).** When a vessel went on-rails during atmospheric flight (e.g. reentry time warp), Keplerian orbit segments were recorded that ignore drag - the ghost dove through the planet. Added `ShouldSkipOrbitSegmentForAtmosphere` check: orbit segment creation is skipped when `altitude < atmosphereDepth`. Point interpolation lerps across the gap instead. Applies to FlightRecorder and BackgroundRecorder.

### Code Quality & Refactoring

- **RewindContext encapsulation (R3-3).** Extracted 8 scattered static rewind fields from `RecordingStore` into `RewindContext` static class with controlled `BeginRewind()`/`EndRewind()` mutation API.
- **Dock/undock state dedup (R3-5).** Extracted `ClearDockUndockState()` and `RestartRecordingAfterDockUndock()` from ParsekFlight, eliminating 4x duplicated cleanup and restart blocks.
- **Removed ActionReplay.** Legacy action replay system (499 lines) replaced by ledger-based recalculation.
- **Removed ResourceApplicator.** Legacy resource delta application (318 lines) replaced by KspStatePatcher.

### Bug Fixes

- **Fix #195: Ghost orbit lines not visible in tracking station.** Ghost vessels created too early
  in the tracking station had no orbit renderer, and one null reference aborted the whole
  vessel-list build. Missing orbit renderers are now added to ghosts before the list is built, and
  ghost vessels carry the defensive config children stock expects.
- **Fix: Ghost map missing in tracking station when TerminalOrbit fields empty.** `CreateGhostVesselsFromCommittedRecordings` only checked `HasOrbitData()` (terminal orbit fields) which returned false for all recordings. Now falls back to the last `OrbitSegment` - same pattern used by the flight scene's deferred creation path.
- **Fix: Duplicate ghost orbit lines during time warp across chain segments.** Multiple chain segments each created their own ghost map ProtoVessel during fast time warp. Added per-chain dedup via `chainMapOwner` dict - when a new chain segment creates a ghost map vessel, the previous segment's is removed.
- **Fix T41: Ghost orbit line persists after landing.** `CheckPendingMapVessels` skipped with `continue` when `FindOrbitSegment` returned null (ghost past all orbit segments). The stale orbit line remained indefinitely. Now removes the ghost map ProtoVessel when UT exits all orbit segments.

### Tests

- **4621 tests** (up from 2419 on main). 20 new test classes covering all game action modules, serialization round-trips, recalculation engine, kerbal reservation lifecycle, milestone patching, contract deadline injection, and ChainSegmentManager state management.

### Research & Documentation

- **3 API investigation reports** in `docs/dev/research/`: milestone ProgressNode tree, contract type registry, rescue docking detection.
- **Design document** updated to v0.5 (Phases 1-8 complete).
- **Recording format version 6** (v5-to-v6: SegmentEvents, TrackSections, ControllerInfo, extended BranchPoint types).

---

## 0.5.3

### Features

- **Departure-aware Real Spawn Warp.** When a nearby ghost will leave its orbit before spawn time
  (e.g. parking orbit to Mun transfer), the RSW window shows a "Departs T-Xm Xs" column and offers
  "Warp to Depart" instead of "Warp to Spawn", an epoch-shifted warp that preserves rendezvous
  geometry. Orbit changes are detected with tight element tolerances; SOI changes, surface
  terminals, off-rails gaps and return trips are handled.
- **T97: Altitude-based chain splits for airless bodies.** Recordings auto-split when crossing the approach altitude threshold on bodies without atmosphere (Mun, Minmus, Tylo, etc.). Uses KSP's native `timeWarpAltitudeLimits[4]` (100x warp limit) as the threshold, with `body.Radius * 0.15` as fallback. Enables selective looping of landing approaches without looping orbital coasts.
- **T97: "approach" phase tagging.** Airless body segments below the threshold are tagged `"approach"` (sky blue in UI) instead of `"space"`. All phase tagging sites updated.
- **T97: TrackSection altitude metadata.** Min/max altitude tracked per TrackSection during recording. Serialized as sparse keys, backward compatible with existing saves.
- **T97: Recording optimization pass.** Automatic housekeeping merges redundant consecutive chain segments on save load (same phase, same body, no branch points, no ghosting triggers, no user-modified settings).
- **T98: Per-phase looping for all recording modes.** Tree recordings are now split into per-phase segments after commit, matching chain mode's per-phase loop toggles. The optimizer's split pass (`FindSplitCandidatesForOptimizer`) breaks multi-environment recordings at environment boundaries without the conservative ghosting-trigger check. Each phase gets its own loop toggle in the UI. Auto loop range trims boring bookends (orbital coasts, surface idle) when loop is toggled on.
- **T98: Loop range fields.** New `LoopStartUT`/`LoopEndUT` fields on Recording narrow the loop range. Engine (`TryComputeLoopPlaybackUT`, `ShouldLoopPlayback`), save/load (both paths), and `CanAutoMerge` updated. Backward compatible (NaN defaults = existing behavior).
- **T98: Policy modularity refactor.** Migrated scattered `TreeId != null` / `ChainId != null` policy checks to `IsTreeRecording` / `IsChainRecording` / `ManagesOwnResources` query properties. Extracted `ClassifyVesselDestruction` and `ShouldSuppressBoundarySplit` as testable static methods.

### Ghost Map Presence (bug #60)

Ghost vessels now appear in KSP's tracking station, show orbit lines in map view, and can be targeted for rendezvous planning. Works for both ghost chain vessels and timeline playback ghosts.

- **ProtoVessel-based map integration** - lightweight ProtoVessel (single `sensorBarometer` part) per ghost provides automatic tracking station entry, orbit line (OrbitRenderer), clickable map icon (MapObject), and navigation targeting (ITargetable). Created on chain init or engine ghost spawn, removed on resolve/destroy/rewind/scene cleanup, stripped from saves.
- **Timeline playback + chain ghosts** - both recording-index ghosts (from the playback engine) and chain ghosts (from `VesselGhoster`) get ProtoVessels. Parallel tracking dicts with unified cleanup via `RemoveAllGhostPresenceForIndex`.
- **Deferred orbit line creation** - recordings that start pre-orbital (launch-to-orbit) don't show orbit lines during atmospheric ascent. ProtoVessel created when ghost enters first orbital segment, with the current segment's orbit (not terminal orbit).
- **Per-frame orbit segment tracking** - ghost ProtoVessel orbit updates as the ghost traverses segments (Hohmann transfers, SOI transitions). Both chain and recording-index ghosts use `ApplyOrbitToVessel` with direct element assignment via `Orbit.SetOrbit()`.
- **Terminal state filtering** - only Orbiting/Docked recordings get orbit lines. Destroyed, SubOrbital, Landed, Splashed skip (misleading orbit). Debris always skipped.
- **30 guard rails** across 10 source files - `IsGhostMapVessel(pid)` checks on all `FlightGlobals.Vessels` iteration sites and vessel GameEvent handlers.
- **6 Harmony patches** - `Vessel.GoOffRails` (prevent physics loading), `CommNetVessel.OnStart` (prevent duplicate CommNet nodes), `FlightGlobals.SetActiveVessel` (redirect to watch mode), `SpaceTracking.FlyVessel`/`OnVesselDeleteConfirm`/`OnRecoverConfirm` (block tracking station actions with screen message, release input lock via `OnDialogDismiss`).
- **Tracking station scene support** - `ParsekTrackingStation` addon creates ghost ProtoVessels from committed recordings when visiting tracking station directly.
- **Soft cap integration** - `Despawn` removes ProtoVessel; `ReduceFidelity` and `SimplifyToOrbitLine` keep it (orbit line stays visible when mesh is hidden).
- **Target transfer** - if ghost was the navigation target when chain resolves, the spawned vessel becomes the new target.
- **VesselType mirroring** - ghost uses the original vessel's type from snapshot for correct filter placement.
- **Green dot suppression** - `DrawMapMarkers` skips the old GUI overlay dot when a native KSP map icon exists for that ghost.
- **Merge dialog re-evaluation** - `MergeDialog.OnTreeCommitted` callback triggers chain re-evaluation so ghost ProtoVessels are created immediately after commit+revert.
- **46 tests** - PID tracking, HasOrbitData, ComputeGhostDisplayInfo, ResolveVesselType, terminal state filtering, debris filtering, StartsInOrbit, orbit segment tracking, log assertions.

### Group UI Enhancements

- **Group header columns in recordings window.** Groups now display Launch (earliest member StartUT), Duration (sum of member durations), and Status (closest active T- countdown) columns. Groups participate in column-based sorting alongside chains and standalone recordings instead of always rendering first. Six `internal static` helpers extracted for testability with 27 unit tests.
- **Fix #176: Group hide checkbox misaligned when expanded stats visible.** Group rows were missing spacers for the MaxAlt/MaxSpd/Dist/Pts columns, causing the trailing Hide checkbox to shift out of alignment when the Stats panel was open.

### Bug Fixes

- **Fix #175: EVA kerbal spawns at recording start position instead of endpoint.** EVA snapshots are
  captured on the pod's ladder, so spawning placed the kerbal on the parent vessel and triggered
  KSP's "Kerbals on a ladder - cannot save" error. EVA recordings now spawn at the trajectory
  endpoint.
- **Fix #179: Orbital vessel destroyed by pressure on spawn.** Orbiting terminal recordings are now
  spawn-eligible; KSC defers orbital spawns to the flight scene, where the orbit is built from the
  last trajectory point instead of the ascent snapshot whose periapsis was in atmosphere. An
  orbiting/docked terminal state also overrides a FLYING situation, so KSP's on-rails pressure check
  no longer destroys the vessel.
- **Fix #172: Ghost map icon position + orbit lines not rendering + icon click menu.** Ghost map
  icons no longer drift from floating-point error on near-circular orbits, looping ghosts now get
  map presence so their orbit lines render, and clicking a ghost icon offers "Set As Target" /
  "Watch". Ghost orbit lines are visual-only, and watch-mode entry distance follows the camera
  cutoff setting.
- **Fix #180: Clicking ghost vessel in tracking station traps user with input lock.** `GhostTrackingFlyPatch` blocked `FlyVessel` for ghost map vessels but didn't dismiss the dialog, leaving a stale input lock. Now calls `OnDialogDismiss` after blocking. Also fixed `GhostVesselSwitchPatch` overload targeting - replaced unreliable attribute-based `Type[]` with explicit `TargetMethod()` for `FlightGlobals.SetActiveVessel`.
- **Fix #171: Orbital ghost disappears during 50x time warp.** During warp >4x, ghosts with orbital segments are now exempt from zone-based mesh hiding (`ShouldExemptFromZoneHide` in `GhostPlaybackLogic`). Prevents orbital ghosts from completing playback while invisible in the Beyond zone.
- **Fix #172: Ghost destruction reason logged as "unknown".** `RetryHeldGhostSpawns` now passes per-action reason strings to `DestroyGhost`: `"held-spawn-succeeded"`, `"held-already-spawned"`, `"held-spawn-timeout"`, `"held-invalid-index"`.
- **Fix #173: Zero-point debris leaf recordings saved from same-frame destruction.** Added `PruneZeroPointLeaves` step in `FinalizeTreeRecordings` - removes leaf recordings with zero trajectory points, no orbit segments, and no surface position. Prevents `.prec` sidecar files and tree nodes for instantly-destroyed debris.
- **Fix #174: ChainWalker evaluates terminated chains every frame.** Two-level filtering: `IsTreeFullyTerminated` skips scanning trees where all leaves are Destroyed/Recovered; `EvaluateAndApplyGhostChains` excludes terminated chains from `activeGhostChains`.
- **Fix #158: Watch mode auto-follow picks debris instead of core vessel after separation.** `FindNextWatchTarget` now recursively descends through PID-matched continuations that have no active ghost (boundary seed recordings). If the PID-matched continuation exists but has no ghost anywhere in its subtree, debris fallback is suppressed - watch hold expires naturally instead of following a booster.
- **Fix #168: Spawned vessels not re-spawned after rewind/revert.** After vessel stripping on revert, `SpawnedVesselPersistentId` was restored from the save but pointed to a stripped vessel - blocking re-spawn permanently. Added `ReconcileSpawnStateAfterStrip` that checks surviving PIDs in flightState after all strip operations and resets spawn tracking for recordings whose vessel no longer exists.
- **Fix #170: Vessel spawned near launch pad collides with infrastructure, chain-explodes player's rocket.** Added 50m KSC exclusion zones around launch pad and runway start point (`IsWithinKscExclusionZone` in `SpawnCollisionDetector`) to block spawns near infrastructure. Fixed `RemoveDeadCrewFromSnapshot` to remove reserved crew who are Dead (reservation no longer overrides death). Added `ShouldBlockSpawnForDeadCrew` guard to abandon spawn when all crew are dead.
- **Fix #72: GhostCommNetRelay antenna combination formula wrong for non-combinable strongest.** Extracted `ResolveCombinationExponent` pure method. When the overall strongest antenna is non-combinable, the combination exponent now comes from the strongest *combinable* antenna, matching KSP's actual formula.
- **Fix #81: TrackSection struct shallow copy shares mutable list references.** Extracted `Recording.DeepCopyTrackSections` that creates independent `frames` and `checkpoints` lists for each copied TrackSection. Used in `ApplyPersistenceArtifactsFrom`.
- **Fix #122: Dead->Dead crew status identity transitions logged as events.** Added `IsRealStatusChange` guard in `GameStateRecorder.OnKerbalStatusChange` to filter identity transitions before recording.
- **Fix #123: #autoLOC localization keys in internal log messages.** Wrapped `v.vesselName` in `TimeJumpManager` and `other.vesselName` in `SpawnCollisionDetector` with `Recording.ResolveLocalizedName()`.
- **Fix #131: Explosion GO count can reach ~90 for overlapping reentry loops.** Added `MaxActiveExplosions = 30` cap in `TriggerExplosionIfDestroyed`. New explosions are skipped (with logging) when at cap; ghost parts are still hidden.

- **Fix #78: DetermineTerminalState maps DOCKED to Orbiting.** Changed `case 128` (DOCKED) to return `TerminalState.Docked` instead of `TerminalState.Orbiting`. Edge case for debris that docks.
- **Fix #80: TimeJumpManager.ExecuteJump no warp guard.** Added warp stop at the start of `ExecuteJump` - calls `TimeWarp.SetRate(0, true)` when `CurrentRateIndex > 0` to prevent desync from `SetUniversalTime` during warp.
- **Fix #75: GhostPlaybackLogic inconsistent negative interval handling.** Added early guard in `ComputeLoopPhaseFromUT` for `currentUT < recordingStartUT`, consistent with `TryComputeLoopPlaybackUT`. Removed redundant duplicate guard.
- **Fix #82: IsDebris, Controllers, SurfacePos not serialized for standalone recordings.** Added save/load for all three fields in `ParsekScenario.SaveStandaloneRecordings` / `LoadStandaloneRecordingsFromNodes`, matching the tree recording pattern.

- **Fix #134: CleanupOrphanedSpawnedVessels destroys freshly-spawned past vessels after rewind.** The rewind path populated `PendingCleanupNames` with all recording vessel names for `StripOrphanedSpawnedVessels`, but left them set for `CleanupOrphanedSpawnedVessels` in `OnFlightReady`, which then destroyed correctly-spawned past vessels. Fix: clear `PendingCleanupPids`/`PendingCleanupNames` immediately after the strip completes.
- **Fix #43: Update known-bugs status.** Shader fallback lookup (`FindShaderOnRenderers`) was already implemented in commit 25ccfa9 but doc status was stale.
- **Fix #95: Preserve VesselSnapshot on committed recordings.** Removed snapshot nulling from continuation vessel destroyed and EVA boarding handlers. `VesselDestroyed` flag gates spawn and is now reset by `ResetRecordingPlaybackFields` on revert/rewind. `UpdateRecordingsForTerminalEvent` skips all committed recordings. Items 3-5 (continuation sampling/refresh) deferred as tech debt.
- **Fix #96: Hold ghost until spawn succeeds.** Ghost no longer disappears when spawn is blocked or warp-deferred. `HandlePlaybackCompleted` holds the ghost at its final position via `heldGhosts` dict. `RetryHeldGhostSpawns` retries each frame, releasing on success or 5s timeout.
- **Fix #99: Spawn real vessels at KSC when ghost timelines complete.** `ParsekKSC.TrySpawnAtRecordingEnd` calls `VesselSpawner.RespawnVessel` when ghosts exit range. Chain mid-segment suppression via `IsChainMidSegment`. `OnSave` auto-unreserve guarded at SpaceCenter to prevent snapshot pre-emption.

- **Fix #48: Use actual body radius in ComputeBoundaryDiscontinuity.** Replaced hardcoded Kerbin radius (600,000m) with lookup from static dictionary of 17 stock KSP body radii. Diagnostic-only fix - logged discontinuity magnitude is now accurate on all bodies.
- **Fix #77: Use InvariantCulture for TerrainCorrector log formatting.** Replaced 8 `{val:F1}` interpolation sites with `.ToString("F1", IC)` to prevent comma-decimal output on non-English locales.
- **Fix #73: Filter vessel types in CheckWarningProximity.** Extracted `ShouldSkipVesselType` helper (Debris/EVA/Flag/SpaceObject) shared between `CheckOverlapAgainstLoadedVessels` and `CheckWarningProximity`.
- **Fix #129: Strip future PRELAUNCH vessels on rewind.** Unrecorded pad vessels from the future persisted after rewind because `StripOrphanedSpawnedVessels` only matched recorded names. Added PID-based quicksave whitelist: `PreProcessRewindSave` captures surviving vessel PIDs, `HandleRewindOnLoad` strips any PRELAUNCH vessel not in the whitelist.
- **Fix #137: Rescue reserved crew from Missing after EVA vessel removal.** `vessel.Unload()` in `RemoveReservedEvaVessels` orphaned crew → KSP set them Missing. Added `RescueReservedCrewAfterEvaRemoval` to restore Missing→Assigned for crew in `crewReplacements` dict.
- **Fix #64: Clear pending tree/recording on revert.** Merge dialog shown twice when reverting during tree destruction. `pendingTree` (static) persisted across scene transitions without cleanup. Now discarded in the OnLoad revert path.
- **Fix #71: Remove old CommNode before re-registration.** `RegisterNode` now removes existing node from CommNet before adding new one, preventing orphaned nodes.
- **Fix #79: SpawnCrossedChainTips no longer mutates caller's dict.** Returns spawned PIDs list; caller removes after call.
- **Fix #84: int→long for cycleIndex.** Prevents integer overflow in loop phase calculations for very long sessions. Updated across 10 files (state, events, logic, engine, KSC, flight).
- **Fix #101: BackgroundRecorder.SubscribePartEvents now called.** Part events (onPartDie, onPartJointBreak) are now subscribed for background vessels at both tree creation sites.
- **Fix #102: CreateSplitBranch copies FlagEvents and SegmentEvents.** Previously omitted, causing flag/segment data loss on tree split.
- **Fix #130: Cache vesselName on GhostPlaybackState.** Destroy events now show vessel name even when trajectory reference is null (loop restart).

- **Fix #139: Merge dialog not shown on revert to launch.** Bug #64 fix unconditionally discarded freshly-stashed pendings. Added `PendingStashedThisTransition` flag to distinguish fresh (keep) vs stale (discard) pendings across scene transitions.
- **Fix #140: Camera resets to active vessel on loop ghost cycle boundary.** Non-destroyed looped ghosts left FlightCamera with null target between destroy/respawn. `ExplosionHoldEnd` now creates a temporary camera bridge anchor; `RetargetToNewGhost` cleans it up.
- **Fix #141: Budget deduction drives science/funds/reputation negative.** Extracted `ClampDeduction(reserved, available)` pure method. All three resource types clamped to available balance.
- **Fix #142: Ghosts spawning into dying scene after DestroyAllGhosts.** Added `sceneChangeInProgress` flag to suppress `Update()`/`LateUpdate()` after `OnSceneChangeRequested`.
- **Fix #143: ApplyTreeResourceDeltas per-frame no-op overhead.** Added fast-path early-out when all trees already have `ResourcesApplied=true`.
- **Fix #144: Degraded trees (0 points) deduct budget.** Extracted `RecordingTree.IsDegraded`/`ComputeEndUT()`. Trees with no trajectory data skip budget application.
- **Fix #145: Ghoster WARN spam for non-existent synthetic vessels.** Pre-check vessel existence before ghosting; downgraded to VERBOSE.
- **Fix #22 (revised): Facility upgrade replay deferred instead of dropped.** Facility upgrades in Flight scene now set `deferred=true`, stopping the watermark so they are retried on next scene load (previously marked as replayed and permanently skipped).
- **Fix #146: Ghost frozen at final position after watch hold.** `watchEndHoldUntilUT` was set but never consumed - ghost held indefinitely. Added expiry check in `UpdateWatchCamera` that retries auto-follow during hold, then destroys ghost on timeout.
- **Fix #147: Watch mode auto-follow race condition.** Continuation ghost not yet spawned when `FindNextWatchTarget` runs at completion. Hold timer now retries every frame; auto-follows as soon as continuation appears.
- **Fix #148: Fast-forward doesn't transfer watch to target.** `FastForwardToRecording` now exits watch and defers entering on the FF target after engine positions ghosts.
- **Fix #149: RCS throttle event spam.** Deadband increased from 1% to 5% - reduces RCS part events by ~90% for SAS-active flights.

- **Fix #135: ParsePartPositions wrong key.** `SpawnCollisionDetector.ParsePartPositions` only checked `"pos"` but KSP vessel snapshots use `"position"`. Parsed 0/40 parts on real vessels, falling back to inaccurate 2m bounds. Now checks both keys.
- **Fix #150: Engine/RCS FX not stopped at on-rails.** `FlightRecorder.OnVesselGoOnRails` now calls `EmitTerminalEngineAndRcsEvents()` before going on-rails. Ghost engine plumes no longer persist during orbit segments.
- **Fix #151: FF watch renders broken scene.** Added 100km distance guard in `EnterWatchMode` - refuses watch when ghost is beyond rendering-safe distance from active vessel. Rate-limited `FindNextWatchTarget` logging during watch hold.
- **Fix: Enter key on camera cutoff input.** Enter key now commits the value (KeyDown was consumed by TextField before the check ran).
- **Fix #74: RELATIVE mode boundary point at on-rails.** `SamplePosition` recorded absolute lat/lon/alt into a RELATIVE TrackSection at on-rails boundaries. Moved RELATIVE clearing before boundary sampling.
- **Fix #107: Engine/SRB smoke trails vanish on ghost despawn.** Particle systems are now detached from the ghost hierarchy before destruction, allowing trails to fade naturally (8s linger).
- **Fix #125: Engine plate shrouds not visible on ghost.** Inactive-variant renderer filter preempted GAMEOBJECT rules. When explicit variant rules exist, they are now the sole authority on object inclusion.
- **Engine throttle deadband increased to 5%.** SRBs with smooth thrust curves generated excessive EngineThrottle events at 1% deadband. Matches RCS deadband (#149).
- **Fix #56: Auto-record EVA from any vessel situation.** Removed PRELAUNCH restriction - kerbals EVA'ing from landed bases, orbiting stations, etc. now auto-record.
- **Fix #57: Boarding confirmation timeout too short.** Increased from 3 frames (~60ms) to 10 frames (~200ms).
- **Fix #115/#116: Crew lost to Missing after rewind vessel strip.** New `RescueOrphanedCrew` sets orphaned Assigned crew to Available after vessel stripping, before KSP's validation marks them Missing.
- **Fix #155: Orphaned recording lost on auto-record vessel switch.** `StartRecording` now commits the orphaned recorder's data before creating a new one.
- **Fix #76: GhostExtender hyperbolic fallback negative altitude.** Added `Math.Max(0, ...)` to prevent ghost underground placement.
- **Fix #157: Green sphere ghost for ghost-only debris.** `ApplyVesselDecisions` now preserves `GhostVisualSnapshot` before nulling spawn snapshot.
- **Fix #161: EVA snapshot situation stale.** `ShouldSpawnAtRecordingEnd` overrides unsafe-situation check when terminal state is Landed/Splashed.
- **Fix #162: AutoCommitGhostOnly strips snapshot from landed EVAs.** Preserves `VesselSnapshot` for Landed/Splashed terminals.
- **Fix #163: KSC spawns vessels from the future after rewind.** `ShouldSpawnAtKscEnd` now checks `currentUT >= EndUT`.
- **Fix #165: Engine flame flash on ignition.** Seed events for engines at zero throttle (staged but idle on the pad) are now skipped entirely - no plume at playback start. The first real throttle-up event starts the plume at the correct time. Playback retains `Math.Max(0.01f)` floor for backward compatibility with older recordings.
- **Fix #169: EVA vessel spawned FLYING destroyed by on-rails pressure.** EVA snapshot captured `sit=FLYING` but terminal state was Landed. KSP's on-rails pressure check killed the vessel instantly, crew set to Dead. `CorrectUnsafeSnapshotSituation` now corrects FLYING/SUB_ORBITAL to LANDED/SPLASHED before spawning when terminal state indicates safe surface arrival.
- **Fix #164: Strip all future vessels on rewind, not just PRELAUNCH.** Flags, landed capsules, and other player-created vessels from the future now removed after rewind.
- **Fix #167: Crew swap not executed for KSC-spawned vessels.** `SwapReservedCrewInFlight` only runs in flight scene - KSC spawns via `TrySpawnAtRecordingEnd` never swapped reserved crew. Added `SwapReservedCrewInSnapshot` to replace reserved crew names directly in the snapshot ConfigNode before spawning.
- **DeferredActivateVessel timeout increased** from 10 frames to 5 seconds. Distant spawned vessels (37km+) couldn't load in 10 frames.
- **ComputeTotal logging removed.** Eliminated 52% of all Parsek log output (pure computation was logging every UI frame).
- **Status column widened** (95→120px) for longer T+ timestamps.
- **R/FF button state transition logging** for debugging enable/disable issues.
- **Fix #197: Ghost ProtoVessel missing for stable orbits reported as SUB_ORBITAL.** KSP reports `SUB_ORBITAL` for off-rails vessels in stable orbits (e.g., Mun orbit). Added `DetermineTerminalState(int, Vessel)` overload that checks `orbit.eccentricity < 1.0 && orbit.PeR > body.Radius` to override to Orbiting, enabling ghost ProtoVessel creation and orbit line rendering.
- **Fix #198: Duplicate green dot map markers during time warp.** During warp, multiple chain segments can be active simultaneously (short segments from optimizer splits). Added per-chain dedup in `DrawMapMarkers` - only the highest-index (latest) ghost per chain draws a marker.
- **Fix #199: Checkpoint log spam.** Downgraded `CheckpointAllVessels` and warp-rate-changed messages from Info to Verbose (~8,800 lines per Mun mission).
- **Fix: Recording optimizer hang on save load.** `RunOptimizationPass` called `SaveRecordingFiles` synchronously during OnLoad for every merge/split - with 400k+ trajectory points this blocked the main thread long enough for Windows to kill KSP as not responding. File saves now deferred to OnSave.
- **Fix: OnSave re-serializing unchanged recordings.** Added `FilesDirty` flag on Recording - OnSave skips `SaveRecordingFiles` for recordings whose sidecar data hasn't changed. Eliminates ~80 seconds of redundant I/O per session for large saves.
- **Fix #200: 128km trajectory gap at environment transitions.** Environment hysteresis transitions and anchor detection transitions called `CloseCurrentTrackSection` without sampling a boundary point. Added `SamplePosition(v)` before all 4 affected `CloseCurrentTrackSection` calls - matches the on-rails transition pattern.
- **Fix #202: Spawned vessel deleted when switching to it.** Vessel switching triggers FLIGHT→FLIGHT scene reload, which was misidentified as a revert. The spawned vessel was stripped, re-spawned, then immediately deleted by the orphan cleanup. Added `vesselSwitchPending` flag via `onVesselSwitching` to distinguish vessel switches from reverts.
- **Fix #201: Optimizer split creates temporal gap at section boundaries.** `SplitAtSection` now interpolates a synthetic boundary point at exactly `splitUT` when no trajectory point falls at the split time. Both halves share the boundary point, eliminating visible jumps during chain playback.
- **Fix map marker camera in flight view.** `DrawMapMarkerAt` used `PlanetariumCamera` unconditionally - correct for map view but wrong for flight view. Now uses `FlightCamera` in flight view, `PlanetariumCamera` + ScaledSpace in map view.
- **Default recordings sort: Launch time ascending.** Recordings window now defaults to chronological order (earliest launch at top) instead of index order.
- **Ghost orbit lines for intermediate chain segments.** ProtoVessels and orbit lines now appear during every coast phase (transfer orbits, parking orbits), not just the terminal orbit. `CreateGhostVesselFromSegment` builds from OrbitSegment data when terminal orbit is unavailable.
- **Fix: 10 tests failing due to FindObjectsOfType in KspStatePatcher.** `PatchDestructionState` called `UnityEngine.Object.FindObjectsOfType<DestructibleBuilding>()` which throws `SecurityException` outside Unity. `protoUpgradeables` is an empty dict (not null) in the test env, so `PatchFacilities` fell through to the Unity call. Added `SuppressUnityCallsForTesting` guard.

### Features

- **Settings window: "Ghosts" group.** Merged "Ghost Camera" and "Ghost Soft Caps" sections into a single "Ghosts" group. Added checkbox-to-label spacing for all settings toggles.
- **Fix #50: Chain block enable/loop checkboxes.** Chain headers now have aggregate enable and loop checkboxes (were empty spacers).
- **Fix #98: Merge Countdown into Status column.** Status now shows `T-Xm Xs` for future, `Active` for playing, terminal state name for past.
- **Fix #88: Commit approval dialog for landed/splashed vessels.** When leaving Flight to KSC or Tracking Station with a landed/splashed vessel, shows Keep/Discard dialog instead of auto-committing. Game exit still auto-commits.

- **Ghost camera cutoff setting.** Settings > Ghost Camera > Cutoff [300] km. Watch mode auto-exits when ghost exceeds this distance. Watch button disabled for ghosts beyond cutoff. Default 300km, configurable 10-10000km.
- **Watch mode distance overlay.** "Watching: Vessel (45.2 km)" in the notification bar shows distance from ghost to active vessel.
- **Watch mode auto-follow on stage separation.** Camera automatically follows the controller vessel through tree branch points and chain continuations.
- **T+ mission time in Countdown column.** Past/live recordings show elapsed time since launch (T+Xh Ym Zs) instead of "LIVE" or "-".
- **Debris subgroups in recordings window.** Debris recordings from stage separations are auto-grouped under a "Vessel / Debris" subgroup. Orphaned split segments adopted into the tree group on commit.

### Previously Fixed (Confirmed)

- **#43** (shader fallback), **#49** (RealVesselExists O(n)) - already fixed in prior releases.
- **#121** (Ghost SKIPPED log spam) - resolved by T25 Phase 9 engine extraction.
- **#133** - removed 6 dead forwarding methods + 2 unused properties from ParsekFlight, inlined call sites.
- **#63** - added `errorWhitelist` parameter to `ParsekLogContractChecker.ValidateLatestSession`.
- **#83** - CommNet stale nodes concern is not a bug; follows stock KSP re-registration pattern.
- **#108** - engine cutoff polling logic (`EngineIgnited && isOperational`) correctly catches flameout; remaining inconsistency needs in-game repro.
- **#113** - stock FX modules infeasible on ghost architecture; current reimplementation is correct.
- **#153** - AnimateHeat nose cone classification requires reflection hack for negligible visual effect; won't fix.
- **#156** - extracted `IsPadFailure` static method + 7 tests; remaining items need Unity runtime.

Log spam audit and cleanup. Analyzed a 28,923-line KSP.log from a 70-second KSC session with 273 recordings - Parsek was 68.4% of all output (19,771 lines). Identified and fixed the top spam sources.

### Log Cleanup

- **Removed `ParsekLog.Log()` method** - all 26 call sites (16 in EngineFxBuilder, 10 in GhostVisualBuilder) were using the subsystem-less `Log()` wrapper, producing 2,651 lines tagged as `[General]` (55% of all INFO output). Migrated to proper `Verbose("EngineFx")` / `Verbose("GhostVisual")` / `Info("GhostVisual")`. Deleted the method to prevent future untagged usage.
- **ReentryFx INFO→VERBOSE** - mesh combination and fire shell overlay messages fired per ghost build at INFO level (2,148 lines in 70s). Downgraded to Verbose.
- **KSC per-ghost spawn/destroy INFO→VERBOSE** - per-ghost spawn, enter-range, re-show, warp-hide, and no-longer-eligible messages at INFO level (1,347 lines). Downgraded to Verbose. Added batch summary in OnDestroy (`Destroyed N primary + N overlap KSC ghosts`).
- **FlightRecorder point logging rate-limited** - `Recorded point #N` logged every 10th physics frame at Verbose without rate limiting (~50 lines/sec during recording). Changed to `VerboseRateLimited` with 5s interval.
- **Mass ghost teardown batched** - KSC `DestroyKscGhost` per-ghost log (277 consecutive in one burst) changed to `VerboseRateLimited`. Overlap ghost destroy in `GhostPlaybackEngine` similarly rate-limited.
- **Per-renderer VERBOSE diagnostics removed** - individual MR[N]/SMR[N] per-renderer logs (1,041+ lines), per-renderer damaged-wheel skip logs, and per-SMR bone fallback logs removed. Per-part summary already captures the same counts.
- **Subsystem tag consolidation** - `Store`→`RecordingStore` (1 occurrence), `GhostBuild`→`GhostVisual` (5 occurrences). Reduces tag count from 63 to 61.

### Round 2 - Ghost Lifecycle Batch Logging

- **Frame batch summary** - replaced per-ghost spawn/destroy/build Verbose logs (15,489 Engine lines) with per-frame counters and one `VerboseRateLimited` summary: `Frame: spawned=N destroyed=N active=N`.
- **DestroyGhost reason parameter** - all 7+ call sites now pass a reason string (`"cycle transition"`, `"soft cap despawn"`, `"anchor unloaded"`, etc.). Per-ghost destroy log restored at 1s rate limit with full context.
- **SpawnGhost per-ghost log restored** - 1s rate-limited per-index key with build type (snapshot/sphere), part/engine/rcs counts.
- **ShouldTriggerExplosion skip logs removed** - 1,959 lines/session of pure predicate noise (caller already knows the result).
- **CrewReservation null snapshot log removed** - 515 lines of expected-path noise.
- **ReentryFx → shared rate-limit keys** - mesh combination messages now dedup across all ghosts (was per-ghost-index).
- **Overlap/explosion lifecycle → shared VRL keys** - overlap move, overlap expired, explosion created, parts hidden, loop restarted, overlap expired all changed from per-index to shared keys.
- **Zone rendering Info→VRL** - per-ghost zone transition messages downgraded from Info to VerboseRateLimited (1,008 lines).
- **Bug #135 cleanup** - fixed 12 garbled comments in ShouldSpawnAtRecordingEnd left from prior partial edit.

### Round 3 - Serialization Batch Summaries

- **Per-recording serialization logs removed** - 12 Verbose logs in RecordingStore (orbit segments, track sections, segment events, file summaries) and 2 per-recording metadata logs in ParsekScenario removed. These produced ~2,900 lines per save/load cycle.
- **4 batch summaries added** - standalone save/load and tree save/load now log one summary each with aggregate counters (points, orbit segments, part events, track sections, snapshots).
- **DeserializeSegmentEvents** - changed from always-log to Warn-only when events are skipped.

### Round 4 - Remaining Spam Sources

- **SpawnWarning FormatChainStatus** - Verbose → VerboseRateLimited shared key. Per-frame poll logging identical status (1,165 lines, 802-line burst).
- **Zone transition per-ghost** - Info → VerboseRateLimited shared key. 248-ghost bursts at scene switch collapsed to 1 line.
- **Scenario per-recording index dump** - Info → Verbose. Summary header stays at Info; per-recording detail demoted.
- **Per-recording "Loaded recording:"** - ScenarioLog (Info) → Verbose. Batch summary covers aggregates.
- **"Triggering explosion"** - Info → VerboseRateLimited per-index 10s. Looping overlap re-explosions deduplicated.

### Documentation

- Log audit report: `docs/dev/log-audit-2026-03-25.md`
- CLAUDE.md: added batch counting convention to Logging Requirements, removed obsolete `ParsekLog.Log` reference

### Design & Research

- Ghost orbits & trajectories investigation document (12 scenarios, 37 edge cases)
- KSP API decompilation reference (17 classes: ProtoVessel, OrbitRenderer, MapObject, SpaceTracking, etc.)
- KSPTrajectories mod architecture analysis (rendering, coordinate transforms, NavBall integration)

---

## 0.5.2

Second-pass structural refactoring + game action system modularization + continued decomposition. ~80 method extractions, ~105 logging additions, 103 new tests. 1 latent bug fixed, 1 latent IMGUI bugfix. Zero logic changes (except bug fixes).

### Code Refactor

- **Pass 1 - Method extraction + logging + tests** across 18 source files: large methods split (part
  visuals, scenario load, scene-change handling, orbital propagation); serialization, recorder
  finalization, orbit-segment creation, dictionary building and seed-event code deduplicated; and
  missing logging added to the ghost chain walker.
- **Pass 2 - Architecture analysis** (dependency graph, static state inventory, cross-file duplication analysis)
- **Pass 3 - SOLID restructuring**: `EngineFxBuilder` extracted from GhostVisualBuilder (-975
  lines), `MaterialCleanup` moved to its own file, loop constants and shared ghost interpolation
  consolidated, nested types promoted to top level, and dead fairing code and an unneeded wrapper
  removed.
- **T25 - Ghost Playback Engine extraction** (ParsekFlight 9900 to 8657 lines): ghost lifecycle,
  per-frame rendering, loop/overlap playback, zone transitions, soft caps and reentry FX move into
  `GhostPlaybackEngine`, which reads trajectories only through `IPlaybackTrajectory` and fires
  lifecycle events. `ParsekPlaybackPolicy` handles spawn, resource, camera and deferred-spawn
  decisions; `IGhostPositioner` leaves world placement to the host scene.
- **Pass 4 - Continued dedup**: animation-state sampling unified from four near-identical methods
  into one core with a parameterized lookup and a single cache, and the shared commit-and-restart
  tail extracted from the atmosphere/SOI split handlers.
- **Pass 5 - Game action system modularization** (ParsekScenario reduced by ~1020 lines):
  `GroupHierarchyStore`, `ResourceApplicator` and `CrewReservationManager` extracted, a pure
  testable resource delta added, two replay suppression flags merged into one, a duplicate parser
  removed, and guard logs added to every silent early return in the extracted classes.
- **Pass 6 - GhostPlaybackEngine decomposition** (D5, D8)
  - `ApplyFrameVisuals` extracted - deduplicates part events + flag events + reentry FX + RCS toggle from 4 call sites. `skipPartEvents` parameter preserves Site 1 semantics.
  - `RenderInRangeGhost` (~84 lines) + `HandlePastEndGhost` (~47 lines) extracted from `UpdatePlayback` loop body. Loop body reduced from ~207 to ~70 lines.
- **Pass 7 - ChainSegmentManager extraction** (T26, ParsekFlight 8657 to 8098 lines):
  `ChainSegmentManager` now owns the chain state fields and the continuation and commit methods,
  with a shared commit core and one chain-identity reset; the three orchestration methods that own
  the recording lifecycle stay on ParsekFlight.
- **Pass 8 - UI dedup** (T30/D18, D19)
  - `HandleResizeDrag` + `DrawResizeHandle` static helpers - 4 drag blocks + 4 handle blocks replaced with 8 one-liner calls
  - `DrawSortableHeaderCore<TCol>` generic method - unifies `DrawSortableHeader` and `DrawSpawnSortableHeader` via `ref` sort state + `Action onChanged`. `ToggleSpawnSort` removed.
- **Pass 9 - Encapsulation** (T33)
  - `GroupHierarchyStore` accessor migration - 5 new accessor methods (`AddHiddenGroup`, `RemoveHiddenGroup`, `IsGroupHidden`, `TryGetGroupParent`, `HasGroupParent`). All ~20 ParsekUI.cs direct field accesses migrated to accessors/read-only properties.
- **Performance**: per-frame allocations removed from part-event transition checks, timeline ghosts
  and resource budget totals cached per frame, chain ghost trajectory lookup amortized to O(1) via a
  persisted index, and real-vessel existence checks moved to an O(1) cached set.
- **Ghost Soft Caps** (T5)
  - `ReduceFidelity` implemented - disables 75% of renderers by index for coarse LOD silhouette
  - `SimplifyToOrbitLine` improved - hides ghost mesh with `simplified` flag, frame-skip to avoid re-processing
  - Caps-resolved branch restores fidelity and re-shows simplified ghosts
- **Audits**
  - C2: namespace consistency verified - all 73 files correct (`Parsek` or `Parsek.Patches`)
  - C3: one-class-per-file verified - 5 files have multiple types but all are acceptable data-type bundles or tightly coupled enum+class pairs
  - C4: inventory doc line counts updated to final values

### Bug Fixes

- **KSC ghost heat initialization** - KSC scene ghosts now properly start heat-animated parts in cold state. Previously, the KSC private copy of `PopulateGhostInfoDictionaries` missed the cold-state initialization that the flight scene had. Fixed by deleting the private copy and calling the shared `GhostPlaybackLogic` version.
- **Group Popup drag event leak** - Group popup window resize drag was missing `Event.current.Use()` on MouseDrag, allowing drag events to fall through to underlying windows. Fixed by extracting shared `HandleResizeDrag` helper that applies `Use()` uniformly across all 4 windows (T30/D18).
- **RestoreGhostFidelity renderer over-enable** - `RestoreGhostFidelity` previously re-enabled all renderers unconditionally, overriding part-event visibility state (decoupled/destroyed parts could reappear for one frame after soft cap resolution). Now tracks which renderers were disabled by `ReduceGhostFidelity` and only re-enables those.
- **CommitSegmentCore log index off-by-one** - Post-commit log message showed the *next* segment's index instead of the committed segment's index. Now captures index before increment.
- **ParsekUI build error** - Missing `using System` for `Action` type in `DrawSortableHeaderCore<TCol>` generic method.
- **Simplified ghost re-shown by warp-down logic** - `SimplifyToOrbitLine` soft cap hid a ghost (`activeSelf=false`, `simplified=true`), but the warp-down re-show logic saw an inactive ghost in a non-Beyond zone and re-activated it, defeating the soft cap. Fixed by adding `!state.simplified` to both re-show conditions.
- **CommitVesselSwitchTermination orphaned undock continuation** - Only cleaned up vessel continuation (`ContinuationVesselPid`) but not undock continuation. Could leave an active undock continuation until next `ClearAll()`.
- **StopContinuation incomplete reset** - Did not reset `ContinuationLastVelocity`/`ContinuationLastUT`, asymmetric with `ClearAll()` and `StopUndockContinuation`.
- **Log spam cleanup** - "Terminated chain spawn suppressed" (26k lines/session) rate-limited; "GetCachedBudget" (6.8k) rate-limited; per-save serialization logs (4k) downgraded to Verbose; explosion FX spawn log (237) downgraded to Verbose; redundant "0 segment events" log (1.8k) removed. Total ~53% reduction in Parsek log output.

### Test Suite Audit (T32)

Deep audit of all 110 test files (~55k lines). 43 files changed, +170/-1182 lines:
- 8 exact duplicate test pairs deleted
- 28 always-passing/tautological tests removed (zero-assertion, property setter, inline-math-only)
- 12 tests not exercising production code deleted (hand-written logic, ConfigNode API tests, ParsekLog direct calls)
- 17 test classes given `IDisposable` for proper shared state cleanup
- 4 misleading test names fixed
- 3 unused `logLines` captures removed, dead code cleaned up, `[Collection("Sequential")]` added to WaypointSearchTests
- 3 `.NET framework behavior` tests deleted (HashSet operations in AnchorLifecycleTests)

### Test Coverage

3227 → 3374 tests (net +147: +212 new, -65 from T32 audit cleanup). New test areas:
- GroupTreeDataTests (14): recordings tree data-computation
- PostSpawnTerminalStateTests (12): spawn terminal state clearing
- InterpolatePointsTests (11): trajectory interpolation edge cases
- SerializationEdgeCaseTests (16): POINT/OrbitSegment round-trip, NaN, InvariantCulture
- ParsePartPositions + WalkbackAlongTrajectory (14): spawn collision parsing and walkback
- ReindexTests (7): ghost dict reindexing after deletion
- AppendCapturedDataTests (7): recording data append + sort
- GhostSoftCapManager Enabled=false guard (T22)
- SessionMerger frame trimming verification (T23)
- EnvironmentDetector ORBITING/ESCAPING situations (T24, 5 tests)
- ComputeStandaloneDelta (3): no-advance, multi-point, negative-index edge cases
- ResourceApplicator.TickStandalone (6): skip tree/loop/short, advance index, no-advance
- ResourceApplicator.DeductBudget (2): marking recordings and trees as applied
- CrewReservationManager serialization (4): LoadCrewReplacements log assertions, SaveCrewReplacements round-trip

### Documentation

- Refactor plan, inventory, review checklist, architecture analysis
- 21 deferred items tracked in `refactor-2-deferred.md` with Open/Done/Closed status
- Deferred items completed: D2, D5, D7, D8, D15, D18, D19, D20, D21
- TODO items completed: T5, T9, T10, T19-T27, T28, T30, T33, C1-C4
- `CLAUDE.md` updated with `ChainSegmentManager.cs` description
- Inventory doc (C4) updated with final line counts for all modified files

---

## 0.5.1

Spawn safety hardening, ghost visual improvements, booster/debris tree recording, flag planting, Fast Forward redesign, Real Spawn Control window. 20 PRs merged, 26 bugs fixed.

### Bug Fixes (Late)

- **Localization key mismatch on rewind** - stock vessels using `#autoLOC` keys (e.g., Aeris 4A stored as `#autoLOC_501176`) survived rewind vessel strip because name comparisons failed. Now resolves localization keys via `ResolveLocalizedName()` at all 4 strip/cleanup sites and all recording-creation sites (#126)
- **Collision check at wrong position** - `SpawnOrRecoverIfTooClose` checked the trajectory endpoint for collisions but `RespawnVessel` spawned at the snapshot position, allowing vessels to materialize on top of existing vessels. Now reads lat/lon/alt from the vessel snapshot for the collision check, with trajectory fallback. Also fixed in chain-tip spawn path (#127)

### Spawn Safety & Reliability

- **Bounding box collision detection** - replaced proximity-offset heuristic with oriented bounding box overlap checks against all loaded vessels (active vessel, debris, EVA, flags excluded)
- **Spawn collision retry limit** - 150-frame (~2.5s) collision block limit for non-chain spawns; walkback exhaustion flag for chain-tip spawns; spawn abandoned with WARN after limit hit (#110)
- **Spawn-die-respawn prevention** - 3-cycle death counter with permanent abandon for vessels destroyed immediately after spawn (e.g., FLYING at sea level killed by on-rails aero) (#110b)
- **Spawn abandon flag** - `SpawnAbandoned` prevents vessel-gone reset cycle from re-triggering spawn indefinitely
- **Non-leaf spawn suppression** - non-leaf tree recordings and FLYING/SUB_ORBITAL snapshot situations blocked from spawning; crew stripped from Destroyed-terminal-state spawn snapshots (#114)
- **SubOrbital terminal spawn suppression** - recordings with SubOrbital terminal state no longer attempt vessel spawn (#45)
- **Debris spawn suppression** - debris recordings (`IsDebris=true`) blocked from spawning real vessels
- **Orphaned vessel cleanup** - spawned vessels stripped from FLIGHTSTATE on revert and rewind; guards preserve already-set cleanup data on second rewind (#109)
- **ForceSpawnNewVessel on tree merge** - tree recordings correctly set ForceSpawnNewVessel during merge dialog callback, preventing PID dedup from skipping spawn after revert (#120)
- **ForceSpawnNewVessel on flight entry** - all same-PID committed recordings marked at flight entry for standalone recordings
- **Terminal state protection** - recovered/destroyed terminal state no longer corrupts committed recordings (#94)
- **Save stale data leak** - `initialLoadDone` reset on main menu transition prevents old recordings leaking into new saves with the same name (#98)

### Recording Improvements

- **Booster/debris tree recording** - `PromoteToTreeForBreakup` auto-promotes standalone recordings to trees on staging; creates root, continuation, and debris child recordings with 60s debris TTL. Continuation seeded with post-breakup points from root recording (#106 watch camera fix)
- **Controlled child recording** - `ProcessBreakupEvent` now creates child recordings for controlled children (vessels with probe cores surviving breakup), not just debris. Added to BackgroundRecorder with no TTL. Fixes RELATIVE anchor availability during playback (#61)
- **Flag planting recording/playback** - flag planting captured via `afterFlagPlanted`, stored as `FlagEvent` with position/rotation/flagUrl. Ghost flags built from stock flagPole prefab. Flags spawn as real vessels at playback end with world-space distance dedup
- **Auto-record from LANDED** - recording now triggers from LANDED state (not just PRELAUNCH) with 5-second settle timer to filter physics bounces, enabling save-loaded pad vessels and Mun takeoffs
- **Settle timer seed on vessel switch** - `lastLandedUT` seeded in `OnVesselSwitchComplete` for already-landed vessels, fixing auto-record for spawned vessels (#111)
- **Terminal engine/RCS events** - synthetic EngineShutdown, RCSStopped, and RoboticMotionStopped events emitted at recording stop for all active entries, preventing ghost plumes from persisting past recording end (#108)
- **Localization resolution** - `#autoLOC` keys resolved to human-readable names in vessel names and group headers via `Localizer.Format()` (#103)
- **Group name dedup** - multiple launches of same craft get unique group names: "Flea (2)", "Flea (3)" etc. (#104)
- **Chain boundary fix** - boundary splits skip standalone chain commits during tree mode, preventing nested groups in UI (#87)

### Ghost Visual Improvements

- **Compound part visuals** - fuel lines and struts render correctly on ghosts via PARTDATA/CModuleLinkedMesh fixup
- **Plume bubble fix** - ghost plume bubble artifacts eliminated by using KSP-native `KSPParticleEmitter.emit` via reflection instead of Unity emission module (#105)
- **Smoke trail fix** - Unity emission only disabled on FX objects that have KSPParticleEmitter; objects without it (smoke trails) keep their emission intact
- **Engine plume persistence** - `ModelMultiParticlePersistFX`/`ModelParticleFX` kept alive on ghosts for native KSP plume visuals (stripping them killed smoke trails)
- **Fairing cap** - `GenerateFairingConeMesh` generates flat disc cap when top XSECTION has non-zero radius (#85)
- **Fairing internal structure** - prefab Cap/Truss meshes permanently hidden; internal structure revealed only on `FairingJettisoned` event (#91)
- **Heat material fallback** - fallback path only clones materials that are tracked in `materialStates`, preventing red tint on non-heat parts (#86)
- **Surface ghost slide fix** - orbit segments skipped for LANDED/SPLASHED/PRELAUNCH vessels; `IsSurfaceAtUT` suppresses orbit interpolation for surface TrackSections; SMA < 90% body radius rejected (#93)
- **Terrain clamp** - ghost positions clamped above terrain in LateUpdate, preventing underground ghosts regardless of interpolation source
- **RELATIVE anchor fallback** - ghosts freeze at last known position instead of hiding when RELATIVE section anchor vessel is missing
- **Part events in Visual zone** - structural part events (fairing jettison, staging, destruction) now applied in the Visual zone (2.3-120km), not just Physics zone

### UI Improvements

- **Real Spawn Control window** - proximity-based UI showing ghosts within 500m whose recording ends in the future. Per-craft Warp button, sortable columns (Craft, Dist, Spawns at, In T-), and "Warp to Next Spawn" quick-jump button
- **Countdown column** - `T-Xd Xh Xm Xs` countdown in Recordings Manager, updates live during playback
- **Screen notification** when ghost craft enters spawn proximity range (10-second duration)
- **Toggle button** - "Real Spawn Control (N)" in main window, grayed out when no candidates nearby
- **Fast Forward redesign** - FF button performs instant UT jump forward (like time warp) instead of loading a quicksave; uses reflection for `BaseConverter.lastUpdateTime` to prevent burst resource production
- **Pinned bottom buttons** - Warp, Close, and action buttons pinned to window bottom in Actions, Recordings, and Spawn Control windows
- **Recordings window widened** - 1106 collapsed, 1324 expanded for better readability
- **Spawn abandon status** - spawn warnings show "walkback exhausted" / "spawn abandoned" status instead of silently retrying
- **Watch exit key** - changed from Backspace (conflicts with KSP Abort action group) to `[` or `]` bracket keys (#124)
- **Watch button guards** - disabled for out-of-range ghosts (tooltip: "Ghost is beyond visual range") and past recordings (#89, #90)
- **Group-level W and R/FF buttons** - recording group headers now show Watch and Rewind/FastForward buttons targeting the group's main recording (earliest non-debris descendant), no need to expand groups to access these controls (#115)
- **Watch overlay repositioned** - moved to left half of screen to avoid altimeter overlap

### Performance & Logging

- **CanRewind/CanFastForward log spam removed** - per-frame VERBOSE logs eliminated (was 578K lines/session, 94% of all output) (#117)
- **Main menu hook warning downgraded** - "Failed to register main menu hook" from WARN to VERBOSE (#118)
- **Spawn collision log demotion** - per-frame overlap log from Info to VerboseRateLimited (was ~24K lines/session)
- **GC allocation reduction** - per-frame allocations reduced in spawn UI via cached vessel names and eliminated redundant scans
- **Ghost FX audit** - systematic review of KSP-native component usage on ghosts; `KSPParticleEmitter` kept alive with `emit` control, `SmokeTrailControl` stripped (sets alpha to 0 on ghosts), `FXPrefab` stripped (pollutes FloatingOrigin), engine heat/RCS glow reimplementations retained (#113)
- **ParsekLog thread safety** - test overrides made thread-static to prevent cross-test pollution (#47)

### Bug Fixes

- **#45**: SubOrbital terminal state recordings no longer attempt vessel spawn
- **#47**: ParsekLog test overrides made thread-static
- **#85**: Fairing nosecone cap added to generated cone mesh
- **#86**: Heat material fallback only clones tracked materials, preventing red tint
- **#87**: Chain boundary commits no longer create nested groups in tree mode
- **#89**: Watch button disabled for ghosts beyond visual range
- **#90**: Watch button disabled for past (finished) recordings
- **#91**: Fairing internal structure hidden on ghost, revealed on jettison
- **#92**: Zone rendering tests updated for Visual-zone part events
- **#93**: Surface ghost slide fixed via orbit segment skip and SMA sanity check
- **#94**: Recovered/destroyed terminal state no longer corrupts committed recordings
- **#98**: Save data leak on same-name save recreation fixed via main menu reset
- **#103**: Localization keys resolved in vessel names and group headers
- **#104**: Multiple launches of same craft get unique group names
- **#105**: Ghost plume bubble artifacts fixed by using KSP-native emission
- **#106**: Watch camera booster fix via continuation point seeding
- **#108**: Synthetic shutdown events emitted at recording stop for all active engines/RCS
- **#109**: Spawned vessel cleanup preserved on second rewind
- **#110**: Spawn collision retry limited to 150 frames with abandon
- **#110b**: Spawn-die-respawn infinite loop stopped after 3 death cycles
- **#111**: Auto-record settle timer seeded on vessel switch
- **#114**: Non-leaf and FLYING/SUB_ORBITAL recordings blocked from spawning; crew stripped from destroyed-vessel snapshots
- **#119**: Watched ghosts exempt from zone distance hiding
- **#120**: Tree recordings set ForceSpawnNewVessel on merge
- **#61**: Controlled children now recorded after breakup (was "deferred to Phase 2")
- **#124**: Watch exit key changed from Backspace to brackets (Abort action group conflict)

---

## 0.5.0

Recording system redesign: multi-vessel sessions, ghost chain paradox prevention, spawn safety, time jump, and rendering zones. Recording format v5 → v7 (backward compatible).

### Recording System Redesign

- **Segment boundary rule** - only physical structural separation creates new segments. Controller changes, part destruction without splitting, and crew transfers are recorded as SegmentEvents within a continuing segment.
- **Crash coalescing** - rapid split events grouped into single BREAKUP BranchPoints via 0.5s window.
- **Environment taxonomy** - 5-state classification (Atmospheric, ExoPropulsive, ExoBallistic, SurfaceMobile, SurfaceStationary) with hysteresis (1s thrust, 3s surface speed, 0.5s surface/atmospheric bounce).
- **TrackSections** - typed trajectory chunks tagged with environment, reference frame, and data source.
- **Reference frames** - ABSOLUTE for physics, ORBITAL_CHECKPOINT for on-rails, RELATIVE for anchor-vessel proximity.

### Multi-Vessel Sessions

- **Background vessel recording** - all vessels in the physics bubble sampled at proximity-based rates (<200m: 5Hz, 200m-1km: 2Hz, 1-2.3km: 0.5Hz) with full part event capture.
- **Background vessel split detection** - creates tree BranchPoints + child recordings for all new vessels from separations. Debris children get 30s TTL.
- **Debris split detection** - `onPartDeCoupleNewVesselComplete` catches booster/debris vessels synchronously at decouple time. Debris trajectory recording planned for v0.5.1.
- **Highest-fidelity-wins merge** - overlapping Active/Background/Checkpoint TrackSections merged per vessel with snap-switch at boundaries.
- **Per-vessel merge dialog** - extended dialog shows per-vessel persist/ghost-only decisions.

### Relative Frames & Anchoring

- **Anchor detection** - nearest in-flight vessel with 2300m entry / 2500m exit hysteresis. Landed/splashed vessels excluded (not loaded during playback far from surface).
- **Relative recording** - offsets stored as dx/dy/dz from anchor vessel for pixel-perfect docking playback.
- **Relative playback** - ghost positioned at anchor's current world position + stored offset, FloatingOrigin-safe.
- **Loop phase tracking** - preserves phase across anchor vessel load/unload via pure arithmetic.

### Ghost Chain Paradox Prevention

- **Ghost chain model** - committed recordings that interact with pre-existing vessels (docking, undocking, etc.) cause those vessels to become ghosts from rewind until the chain tip resolves.
- **Chain walker algorithm** - scans all committed trees for vessel-claiming events, builds ordered chains, resolves cross-tree links.
- **Intermediate spawn suppression** - multi-link chains (bare-S → S+A → S+A+B) only spawn at the tip.
- **Ghost conversion** - real vessels despawned and replaced with ghost GameObjects during chain windows.
- **PID preservation** - chain-tip spawns preserve the original vessel's persistentId for cross-tree chain linking.
- **Ghosting trigger taxonomy** - structural events, orbital changes, and part state changes trigger ghosting; cosmetic events (lights) do not.

### Spawn Safety

- **Bounding box collision detection** - spawn blocked when overlapping with loaded vessels (active vessel, debris, EVA, flags excluded).
- **Ghost extension** - ghost continues on propagated orbit/surface past recording end while spawn is blocked.
- **Trajectory walkback** - for immovable blockers, walks backward along recorded trajectory to find a valid spawn position.
- **Terrain correction** - surface spawns adjusted for terrain height changes between recording and playback.

### Time Jump

- **Relative-state time jump** - discrete UT skip that advances the game clock while keeping the physics bubble frozen in place, preserving rendezvous geometry across ghost chain windows.
- **Epoch-shifted orbits** - orbital elements recomputed at the new UT from captured state vectors for Keplerian consistency.
- **TIME_JUMP SegmentEvent** - records the discontinuity for playback handling.

### Ghost World Presence

- **CommNet relay** - ghost vessels register as CommNet nodes with antenna specs from ModuleDataTransmitter, maintaining communication network coverage during ghost windows.
- **Ghost labels** - floating text labels showing vessel name, ghost status, and chain tip UT.
- **Map view / tracking station** - infrastructure stubs for ghost orbit lines and nav targets (full KSP integration pending).

### Rendering & Performance

- **Distance-based zones** - Physics (<2.3km, full fidelity), Visual (2.3-120km, mesh only), Beyond (120km+, no mesh).
- **Zone-aware playback** - per-ghost distance computation, zone transition detection, part events gated to Physics zone.
- **Ghost soft caps** - configurable thresholds with priority-based despawning (LoopedOldest first, FullTimeline kept longest). Disabled by default until profiled.
- **Settings UI** - three slider controls for cap thresholds with enable toggle and live apply.
- **Log spam mitigation** - rate-limited high-volume diagnostics (SoftCap, zone, heat, engine FX).

### Bug Fixes (70 tracked, 48 fixed)

- **#51**: Chain ID lost on vessel-switch auto-stop - proper segment commit and chain termination
- **#52**: CanRewind log spam (485K lines) - verbose removed from success path
- **#53**: Re-show log spam (16K lines) - deduplicated via loggedReshow HashSet
- **#54**: Watch mode beyond terrain range - 2s grace period then auto-exit
- **#55**: RELATIVE anchor on debris - vessel type filtering + surface skip
- **#9**: Zero-frame TrackSections from brief RELATIVE flickers - discarded
- Active TrackSections not flushed to tree recordings - FlushRecorderToTreeRecording, CreateSplitBranch, CreateMergeBranch now copy TrackSections
- Watch mode camera re-targeting - deferred spawn no longer switches camera to spawned vessel after watch mode ends at recording boundary
- Rewind save propagation fixed across tree/EVA/split paths
- Soft cap spawn-despawn loop - suppression set prevents re-spawn after cap despawn
- Zone hide vs warp re-show loop - check currentZone before re-showing
- False RELATIVE anchor at launchpad - skip anchor detection on surface
- Watch mode on beyond-range looped ghost - loop phase offset reset
- Background split children capture vessel snapshots for ghost playback
- See `docs/dev/todo-and-known-bugs.md` for full list

### Format Changes

- Recording format v5 → v7 (additive, backward compatible)
- v6: SegmentEvents, TrackSections, ControllerInfo, extended BranchPoint types (Launch, Breakup, Terminal)
- v7: TerrainHeightAtEnd for surface spawn terrain correction
- Old recordings (v5) play back unchanged using legacy flat Points path

### Test Coverage

2994 tests (up from 1748 in v0.4.3).

---

## 0.4.3

Code refactor + UI improvements.

### Code Refactor

- ~73 methods extracted across 38 source files
- 6 new focused files: GhostTypes.cs, Recording.cs, GhostPlaybackState.cs, GhostPlaybackLogic.cs, PartStateSeeder.cs, GhostBuildResult
- ParsekFlight.cs reduced from 8,225 to ~7,000 lines
- ParsekKSC/ParsekFlight coupling eliminated

### New Features

- Hide column replaces Delete in Recordings Manager
- Group disband replaces group delete
- Context-aware rewind button (R for past, FF for future)
- Sandbox rewind fix

### Test Coverage

1748 tests (up from 1394 in v0.4.2).

---

## 0.4.2

### New Features

- Auto-loop with per-recording unit selector (sec/min/hr/auto)
- Recording groups with multi-membership and nesting
- KSC scene ghost playback with overlap support
- Time warp visual cutoffs and deferred spawn queue

### Visual Improvements

- 3-state heat model (cold/medium/hot)
- Heat shield ablation, smoke puff + spark FX on decouple/destroy
- FXModuleAnimateRCS, ModuleColorChanger, fairing ghost visuals
- EVA kerbal facing fix

### Bug Fixes

- #28-#44: 17 fixes including damaged wheel filtering, RCS debounce, FX activation, rate-limited log spam

---

## 0.4.1

### Bug Fixes

- #26: EVA crew swap after merging from KSC
- #40: Save contamination between saves
- #41: Watch camera stuck after loop explosion with time warp

### New Features

- Explosion visual effect on impact with camera hold
- Overlapping ghost support for negative loop intervals
- Loop interval editing per-recording
- KSC toolbar UI
- Short recording auto-discard (<10s AND <30m)

---

## 0.4.0

### New Features

- Orbital rotation fidelity - ghosts hold recorded SAS orientation during orbital playback
- PersistentRotation mod support - spinning vessels reproduced during ghost playback
- Camera recenters on ghost after separation events in Watch mode

### Bug Fixes

- #17: Re-entry FX too large - replaced with mesh-surface fire particles matching stock aeroFX
- #18: Engine nozzle glow persists after shutdown
- #19: Watch button broken for looped segments
- #21-#24: Ghost build spam, facility warnings, dead geometry stubs, variant warnings

### Test Coverage

1263 tests.

---

## 0.3.1

### Bug Fixes

- Auto-migrate v4 world-space rotation to v5 surface-relative
- Remove incorrect planetary spin correction
- Fix rewind save lost on atmosphere boundary false alarm
- Fix chain orphan on vessel destruction
- Fix EVA ghost showing capsule mesh

### Improvements

- Collapsible recording groups
- Recording format v5 (surface-relative rotation)

---

## 0.3.0

Initial public release.

- Position recording with adaptive sampling
- Ghost playback with opaque vessel replicas
- Rewind to any earlier timeline point
- Multi-vessel recording (undock, EVA, dock)
- Career mode: milestones, resource budgeting, action blocking
- 28 part event types replayed on ghosts
- Orbital recording with analytical Keplerian orbits
- Recordings Manager UI

**Dependencies:** Module Manager, HarmonyKSP, ClickThroughBlocker, ToolbarControl
