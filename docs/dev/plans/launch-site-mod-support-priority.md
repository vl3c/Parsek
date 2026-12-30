# Plan: launch sites, bases and colonies mods to support (todo LAUNCH-SITE-MOD-SUPPORT-PRIORITY)

Status: list settled by the owner 2026-12-16 ("we will see later what we build"). Ranks 1 and 2 were
started on the owner's word 2026-12-22 ("ok, start work on them"), are built and flew green that day
(lanes KKS-1 and KSW-1): section 9. Ships built at a
base (rank 3, with USI Konstruction of rank 4) are built and flown on his go of 2026-12-28 (lanes PP-147 to PP-150); the
rest waits for his word. Sections 2 to 7 are the analysis as it stood before that work.
The gaps are read from Parsek's code on main a101804 and from the mods' public pages and source
where it was readable; nothing was flown when this was written. Working copy of the same list:
https://claude.ai/artifact/UvpiDA1bUaLGDj7rZ81aG9

## 1. Owner rulings (2026-12-16)

- A launch site on another world (a Kerbal Konstructs site on the Mun) is a free cargo source for
  supply routes, like the KSC.
- A ship built at a base (Extraplanetary Launchpads, Simple Construction) is recorded as its own
  new flight, and the base joins that flight as a claimed member, so a rewind holds the base until
  the ship's flight ends and the rocket parts cannot be spent twice. This is the version a Fable
  second opinion proposed in place of a decoupler-style separation (section 4, rank 3).
- Kerbal Konstructs hangars: supported only if players explicitly ask for it; until then a README
  line says storing ships in a hangar is not supported.
- VesselMover: not supported ("it breaks Parsek and also multiplayer probably"). Later, maybe
  detect it and turn it off or show a message.
- Only mods whose source is public (2026-12-28): Parsek does not support, download or test a mod that
  comes only as a closed download. The rule and what was checked: `docs/dev/plans/part-mod-support-priority.md`
  section 1. On this list no public source was found for Kerbin Side Remastered and Real Launch Sites.
- Multiplayer (Space Race): moving the KSC is not allowed; extending the KSC or replacing it with
  something nicer is fine if it is done for all players.

## 2. What Parsek does with launch sites and bases today

**Stock and Making History sites work.** A recording keeps the name of the site it launched from
(the Launch Pad, the Runway and the four Making History sites), the Recordings table and Timeline
show it, and a ship that ends its flight parked on any of the six sites is put away instead of
coming back as a real vessel that blocks the pad (owner ruling 2026-09-27). The Making History
positions are read from the game at run time, with a fallback table; lanes MC-4, PADG-1, LF-1 and
LF-2 cover them.

**Bases anywhere in stock work.** A base is an ordinary landed vessel: EVA construction, ground
science, flags and inventory moves are recorded, and a supply route can deliver to any vessel a
recorded run docked with, on any body.

**Where mod sites fall through.** Four places know only the stock sites:

- Parking on a site: the end-of-flight put-away and the rule that hides the replay of a ship that
  never left the pad read stock sites on the home world only (`Controllers/LaunchSiteExclusionZones.cs`
  filters `PSystemSetup.LaunchSites` to `IsStockLaunchSite`; `Ghost/LaunchSiteOnlyGhost.cs`). A ship
  parked on a mod pad comes back as a real vessel on that pad when its replay ends.
- The KSC's own pad and runway are fixed coordinates (`Ghost/SpawnCollisionDetector.cs`,
  `KscPadLatitude` / `KscPadLongitude`). If a mod moves the KSC, the put-away circle stays at the
  old spot.
- A ship standing on a site after a reload is recognised by the six stock names only
  (`FlightRecorder.ResolveLandedAtLaunchSite`, `Recording/FlightRecorder.StartRecording.cs`). A
  launch straight from a mod site still keeps its name, because the name comes from
  `FlightDriver.LaunchSiteName`, which a Kerbal Konstructs site sets through the stock editor.
- Supply routes: any named launch site on the home world counts as the KSC, a free source of cargo
  (`RouteAnalysisEngine.IsKscOriginRecording`, mirrored in `RouteBuilder`). A run launched from a
  site on another world, or a ship built at a base, has no proven cargo source and is refused
  unless it started docked to a depot (`RouteAnalysisEngine.IsUndockedStartOrigin`).

**Money and time travel.** Income a mod pays under its own reason is booked once on the timeline
(`GameActions/LiveOnlyIncome.cs`). A mod's spending is not booked: it shows up only as a
correction of the funds total. Anything a mod keeps in its own save data (open sites, stored
ships, colony stock) goes back to the rewind point on a rewind, the same limit as for other mods
(`docs/dev/mod-compatibility-notes.md`, "Any mod with its own saved state").

## 3. The ranked list

Small and medium work on popular mods first, as on the part mod list. Downloads are CKAN lifetime
totals (section 6).

| Rank | Mod or family | CKAN downloads | What a player sees wrong today | Work |
| --- | --- | --- | --- | --- |
| 1 | Kerbal Konstructs launch sites, with site packs (KSC Extended, KSC++, Water Launch Sites; Kerbin Side Remastered: no public source found, so not supported) | 0.68M; packs 0.04M to 0.20M | BUILT 2026-12-22 (section 9; lane KKS-1 green). Before: the site name was kept; a ship parked on a mod pad came back as a real vessel on it; site purchases are not booked on the timeline | Small to medium |
| 2 | KSC Switcher (moves the KSC; mostly used with Real Solar System) | 0.56M | BUILT 2026-12-22 (section 9; lane KSW-1 green). Before: ships parked on the moved pad came back as real vessels, and the put-away circle sat on empty ground where the KSC used to be | Small |
| 3 | Extraplanetary Launchpads and Simple Construction (one shared builder) | 0.12M + 0.16M (+0.04M Not So Simple Construction) | The link of a built ship to its base BUILT 2026-12-28 for Extraplanetary Launchpads and Konstruction's orbital shipyards (lanes PP-149, PP-150 green 2026-12-29; recorder design 4.12). Simple Construction: no code in its public repository, so not supported (rule of 2026-12-28). Before: a rewind to before the build let the same parts be built twice | Medium |
| 4 | Colony mods: MKS and USI Konstruction, Pathfinder, Kerbal Colonies | 0.52M / 0.48M / 0.08M / 0.03M | MKS and Konstruction READ 2026-12-28, owner go the same day (section 4). Konstruction's weld, arms and shipyards and the MKS parts BUILT, lanes PP-147 to PP-149 green 2026-12-29. Open: MKS catches up its production and its own logistics network on load, outside Parsek's timeline; Kerbal Colonies builds colonies from scenery with no vessel, so routes cannot deliver to them | Medium, measure first |
| 5 | Kerbal Konstructs facilities: hangars, barracks, fuel tanks, merchants, research and business buildings | in the 0.68M | A hangar takes a ship out of the world without destroying it and brings it back later, so a rewind could leave the ship both stored and replayed; merchant purchases are not booked | Medium to large |
| 6 | Ground Construction (kits assembled by kerbals at a base) | 0.33M | Never flown; listed as outdated for 1.12.4 and later | Medium; only if it is maintained |
| 7 | 3D printing: Sandcastle, OSE Workshop | 0.06M / 0.02M + 0.02M | Never flown. Sandcastle also builds whole ships, with the gap of rank 3. OSE Workshop prints into KIS inventories, which Parsek does not support | Small, measure only |

## 4. What each one needs

1. Kerbal Konstructs launch sites. Kerbal Konstructs adds its sites to the game's own site list
   (`PSystemSetup`, `EditorLogic.launchSiteName`), so launches from them go through the same
   launch, cost and pad-clear checks Parsek already handles (`Patches/LaunchReservationPatches.cs`,
   `Patches/ClaimedVesselLaunchSitePatches.cs`). Work: read every site from the game's list for the
   put-away and pad rules instead of the stock six, on every body a site sits on; recognise a ship
   standing on a mod site; let the route origin rule accept a named site on any body (ruling,
   section 1); one test install with Kerbal Konstructs and KerbinSide Remastered, with lanes for a
   launch from a mod pad, a ship parked back on it, and a route launched from a mod site. Opening a
   site costs funds (`OpenCost`, saved per career) under a reason Parsek does not book, so a rewind
   to before a purchase can give the money back while Kerbal Konstructs' own record of the open
   site also rolls back; check how it charges, then book it like a building upgrade or state the
   limit.
2. KSC Switcher. Read the KSC pad and runway positions from the game's live spawn points instead of
   fixed numbers, so the put-away circle follows the moved KSC. Test together with the planet pack
   list's Real Solar System row (`docs/dev/plans/planet-mod-support-priority.md`). The multiplayer
   design already studied how KSC Switcher moves the KSC (`docs/dev/design-competitive-multiplayer.md`
   section 12, `docs/dev/plans/multiplayer/r2-sites.md` 3.3) and refuses a race on such an install;
   nothing here changes that.
3. BUILT 2026-12-28 (recorder design 4.12); what was planned:
   Extraplanetary Launchpads and Simple Construction. The builder (EL `Source/BuildControl.cs`,
   which Simple Construction ships as its `Launchpad.dll`) assembles the ship with
   `ShipConstruction.AssembleForLaunch`, makes it the active vessel with
   `FlightGlobals.ForceSetActiveVessel` and sets it LANDED; Parsek probably starts a new flight when
   it first moves (`ParsekFlightPostSwitchAutoRecord.EvaluateAutoRecordLaunchDecision`), with no
   launch site and no link to the base. The owner's ruling (section 1): the built ship is its own
   new flight and the base joins it as a claimed member, following the existing claimed-member
   branch kinds (`GroundPartPlaced`, `InventoryTransfer` in `Core/BranchPoint.cs`;
   `docs/parsek-flight-recorder-design.md`). A decoupler-style split was rejected because a base
   usually has no live recording at the build and the brancher aborts without one
   (`Controllers/ParsekFlightSplitBrancher.cs`). An orbital build couples the new ship to the yard
   (`craftRoot.Couple`) and undocks it on release (`craftRoot.Undock`): if the yard is being
   recorded, that already reads as a dock and an undock. Rocket parts are an ordinary resource, so
   routes can already carry them to a base. Open facts for the first test flight: how Parsek
   detects the build moment without an EL hook; whether a capture-mode ship, briefly active before
   it couples, starts a recording that carries a stale `FlightDriver.LaunchSiteName` (which would
   pass the route origin check wrongly); the built ship's recording carries no launch site.
4. Colony mods. Pin MKS and Pathfinder on a test install and fly a base-building run with a route
   delivering to it. Expected limits: MKS production, its planetary logistics and its route system
   (WOLF) live in its own save data and catch up when a base loads, so they roll back on a rewind
   like other mod data (a user guide line); Konstruction and MKS were read
   from source on 2026-12-28 (compatibility notes, "Umbra Space Industries"): the weld fault, the
   crane arms and the missing MKS motions are small to medium (todo
   KONSTRUCTION-WELD-HIDES-HALF-THE-SHIP, USI-KONSTRUCTION-AND-MKS), ships built at the orbital
   shipyard belong with rank 3, and MKS's career, logistics and WOLF stay limits. Owner go 2026-12-28 (card, "The same, plus
   shipyard-built ships"): the weld, the arms and frames, the MKS motions, and the link between a
   built ship and its base, once for Konstruction and rank 3 together; after the current bug fixes.
   Kerbal Colonies colonies are Kerbal Konstructs scenery, not
   vessels: a route delivers only to a vessel, so they stay outside routes unless the owner wants
   otherwise. Kerbal Planetary Base Systems (part mod list, rank 7) pairs with this install.
5. Kerbal Konstructs facilities. The hangar stores a ship by taking it out of the game
   (`FlightGlobals.RemoveVessel`, no `Die`) and saving it inside Kerbal Konstructs, then rolls it
   out as the same ship (`Hangar.StoreVessel` / `RollOutVessel`). Parsek sees a ship vanish without
   being destroyed. Not supported unless players ask (section 1). Research and business buildings
   pay under the mod's own reason, which Parsek already books once; merchant buying and selling is
   spending Parsek does not book.
6. Ground Construction. Same questions as rank 3, through its own kit containers. Only if a 1.12.5
   build exists.
7. 3D printing. Pin one on the test install of rank 4 and check printed parts in inventories and
   EVA construction with them.

## 5. Already supported or left out

| Mod or feature | CKAN downloads | Decision |
| --- | --- | --- |
| Making History launch sites | DLC, not on CKAN | Supported: site names, parked-ship put-away, lanes MC-4, PADG-1, LF-1, LF-2. |
| Stock base building (EVA construction, inventories, Breaking Ground deployables) | stock | Supported: recorded on flights; any base vessel can be a route stop. |
| VesselMover (move or spawn a ship anywhere) | 0.25M + 0.04M (Continued + original) | Not supported (owner, 2026-12-16): its moves and free spawns break Parsek's timeline, and probably multiplayer too. Later: detect it and turn it off, or show a message. A README line until then. |
| HyperEdit | almost none on CKAN | A cheat; same answer as VesselMover. |
| Hangar (allista) | 0.14M | Not supported yet: a hangar part takes a ship out of the game and brings it back later, the same gap as Kerbal Konstructs hangars (rank 5). |
| Kerbal Planetary Base Systems | 0.95M | Supported since 2026-12-22 (part mod list, rank 7). |
| Modular Launch Pads | 0.48M | Part mod (launch towers and clamps), on the part mod list, section 9. In work since 2026-12-28: its swing arms do not move on replays yet. |
| Kerbal Construction Time | 0.23M (+0.58M with RP-1) | Note only: a career mod that changes when ships launch and keeps its build queue in its own save data; not tried. With RP-1 it is out, as on the part mod list. |
| Launch Sites Appended | 0.02M | Site pack for Kerbal Konstructs; covered by rank 1. |
| Real Launch Sites | 0.03M | Site pack for Kerbal Konstructs. No public source found, so not supported (rule of 2026-12-28, section 1). |

The README's table "Not supported yet" (owner, 2026-12-28) names the building and colony mods of ranks 3, 4, 6 and 7 as one
group: "we may support them in the future but not yet". Extraplanetary Launchpads and Konstruction left it on
2026-12-29, when ships built with them were supported. The PR that builds a
rank takes its mods out of that table.

## 6. Overlap with the other lists

- Planet pack list (`docs/dev/plans/planet-mod-support-priority.md`), Real Solar System with KSC
  Switcher: the KSC position fix of rank 2 here is the launch-site half of that row; test them on
  one install. That list left Kerbal Konstructs to this one.
- Part mod list (`docs/dev/plans/part-mod-support-priority.md`), rank 7 Kerbal Planetary Base
  Systems: base modules for depots; it pairs with rank 4 here on one colony test install.
- Multiplayer (Space Race): its four KSC sites are Parsek's own, and a race refuses installs where
  a mod moved the KSC (owner ruling in section 1). Reading site positions from the game (ranks 1
  and 2) helps both.

## 7. Suggested first step when this resumes

The two small fixes (every registered site for the put-away and pad rules, the KSC position from
the game) plus one test install with Kerbal Konstructs, a site pack with public source and Simple
Construction, flying three lanes: a launch from a mod pad parked back on it, a route from a mod
site, and a build at a base followed by a rewind. One small code PR and one PC turn. Each mod then
lands as: the fixes, the mod pinned on a test install (`harness/provision/pins.toml`), and its name in the
README's Supported Mods table (owner, 2026-12-30: one row per general category and short notes, so a mod
joins a row and gets none of its own; what it does with Parsek goes in the user guide, Supported Mods in Detail).

## 8. How popularity was measured

CKAN's own download totals for 3,902 mods, read 2026-12-16 from
https://github.com/KSP-CKAN/CKAN-meta/blob/master/download_counts.json . They are lifetime totals,
so older mods rank higher than their current use. KSC Switcher, Konstruction and the USI core count
every install of the packs that need them (Real Solar System, MKS), and installs from SpaceDock,
CurseForge or GitHub are not counted.

Sources for the mod facts: Kerbal Konstructs source (https://github.com/GER-Space/Kerbal-Konstructs:
`src/Core/LaunchSites/LaunchSite.cs`, `LaunchSiteManager.cs`, `src/Facilities/Hangar/Hangar.cs`),
Extraplanetary Launchpads source (https://github.com/taniwha/Extraplanetary-Launchpads,
`Source/BuildControl.cs`), Simple Construction (https://spacedock.info/mod/59), Kerbal Colonies
(https://spacedock.info/mod/3896), Ground Construction (https://spacedock.info/mod/1123), KSC
Switcher (https://github.com/KSP-RO/KSCSwitcher), and the Kerbal Konstructs and MKS forum threads.

## 9. Ranks 1 and 2 as built (2026-12-22)

Flown green 2026-12-22: lanes KKS-1 (Kerbal Konstructs pads on Kerbin and the Mun) and KSW-1 (KSC
Switcher), on the install `modded-sites`.

Rules in the design docs: `docs/parsek-flight-recorder-design.md` 13.1 "Which launch sites" and
`docs/parsek-logistics-supply-routes-design.md` "Launch sites". Corrections to the analysis above:

- Kerbal Konstructs registers its sites as `PSystemSetup.SpaceCenterFacilities`, not in
  `PSystemSetup.LaunchSites`; both lists are read.
- A ship that launched straight from a mod site already kept the name. The new part is the other
  direction: a name whose site stands on another body is refused, because stock never clears the last one.
- KerbinSide Remastered is not on the test install: three small test pads (Kerbin, the Mun and Duna) in
  `harness/provision/gamedata/ParsekTestLaunchSites` show the same registration without its models.
- Opening costs: they are booked under the site's name since 2026-12-28 (before, as a Cheat row, because
  the mod charges them under stock's Cheating reason). An opened site stays open after a rewind and is paid
  once, at its date (todo KK-SITE-OPENING-PAID-TWICE-AFTER-REWIND, closed).
- The put-away rule now holds on every body (a ship parked on a Mun pad is put away when its replay
  ends), which is this list's "on every body a site sits on".

## 10. KSC Enhanced (2026-12-28)

Owner request 2026-12-28: "i will install KSC Enhanced in my steam game, add support for it". It is a pack for
rank 1: two launch pads, a runway, a helipad and other buildings beside the stock KSC, all placed by Kerbal
Konstructs. The pack and the three model packs it needs hold configs, models and textures and no code, so
there is nothing closed to trust; the zips come from the owner's own CKAN folder, never from SpaceDock.
What did not work and is fixed (`docs/dev/mod-compatibility-notes.md`, "Kerbal Konstructs"):

- A plane from KSC Runway 2 was recorded as started on the stock Runway.
- Opening or closing a site was a Cheat row, and the extra money for a recovery near an open site had no row
  of its own.
- A destroyed copy of a stock building showed by its raw id, and came down again after it was rebuilt.

Lanes KSCE-1 (sandbox launches) and KSCE-2 (career money), on `modded-sites`.
