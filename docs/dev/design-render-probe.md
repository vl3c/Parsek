# Render probe

Status: BUILT 2026-12-03 (branch `render-probe-scatterer`), todo RENDER-PROBE-WHITE-MASK.

## Why

The owner sees a white "mask" over the atmosphere in the FLIGHT view while watching ghosts
(far watch: the camera drone is the active vessel and follows a ghost) on his Steam install,
which runs Scatterer. Nothing in KSP.log explains it. The render probe is an instrument, not a
fix: the owner turns it on, plays until the mask shows, presses Ctrl+Shift+Y, and the log then
holds the camera, floating origin, warp, focus and Scatterer state around that moment.

## Contract

- Setting `renderProbe` (`ParsekSettings`, default off), Settings > Diagnostics > ` Render probe`.
  Install-wide like the tracing toggles: persisted in the `ParsekSettingsPersistence` sidecar
  (`GameData/Parsek/PluginData/settings.cfg`, key `renderProbe`) and restored on every save load
  (`[SettingsStore] Restored renderProbe <old> -> <new> from persistent store`). Not in the
  `SetSetting` seam whitelist, and the harness sidecar baseline pins it off with the tracer flags
  (`hlib.TRACER_SETTING_KEYS`): no lane turns it on.
- Host: `Diagnostics/RenderProbeAddon.cs`, `[KSPAddon(Startup.Flight)]`. FLIGHT only. While the
  setting is off it does one bool read per frame and logs nothing.
- Turning it on (or entering FLIGHT with it on) logs ONE full snapshot, then only changes. A
  poll runs at most every 0.25 s of real time. A channel whose stable key changes logs at most
  once per second; changes inside that second are held and the state they end in logs once the
  second has passed (`heldPolls=` counts them); a change that reverts inside the second logs
  nothing.
- Ctrl+Shift+Y (both modifiers, either side) logs a MARK line and a fresh snapshot. Y is
  unbound in stock and unused by Parsek and Scatterer. KSP's own key bindings ignore
  modifiers, so a chord on a bound key (M = map) would fire both. Left Shift and Left Ctrl are
  stock's throttle up / down in flight, so holding the chord can nudge the throttle of the
  active vessel (the two mostly cancel); the right-hand modifiers do not. The chord is read only
  while the probe is on.
- Pure half: `Diagnostics/RenderProbe.cs` (formats, thresholds, `RenderProbeChangeTracker`);
  Scatterer reflection: `Diagnostics/RenderProbeScattererReader.cs`; xUnit `RenderProbeTests`.
  Every Unity / KSP read sits in a `[MethodImpl(NoInlining)]` helper of the addon.

## Log lines

Every line is `[Parsek][INFO][RenderProbe] <text>` unless marked WARN. Numbers are invariant
culture; `?` is an unreadable value, `<none>` an absent object.

Lifecycle:

    snapshot begin reason=<scene-start|enabled|mark> ut=<F2>[ mark=<n>]
    snapshot <channel>: <key>[ <volatile>]
    snapshot end reason=<reason> lines=<n>
    change <channel>: <key>[ <volatile>] | was: <previous key>[ | heldPolls=<n>]
    change scatterer.<Body>: <gone> | was: <listed>
    MARK n=<k> ut=<F2>
    off ut=<F2>
    scene end ut=<F2>
    Scatterer found: type=<full name> assembly=<name>
    Scatterer not installed
    WARN Scatterer member <Type>.<member>: <why>; skipped
    WARN Scatterer lookup failed: <exception type>

Only the KEY is compared for change detection; the volatile part (altitude, speeds, distances,
frame velocity) rides along on snapshot and change lines but never causes one.

Channels (in snapshot order):

    vessel: active='<name>' pid=<u> isDrone=<b> droneExists=<b> dronePid=<u> shipPid=<u>
            rewatch=<b> body=<name> packed=<b> map=<b>
            [ alt=<m> obtSpeed=<m/s> srfSpeed=<m/s> worldPosMag=<m>]
            (no active vessel: active=<none> droneExists=<b> map=<b>)
    watch: watching=<b> index=<i> farWatch=<FarWatchState>   (no ParsekFlight: flight=<none>)
    warp: index=<i> rate=<G4> mode=<LOW|HIGH>
    flightCamera: mode=<FlightCamera.Modes> FoR=<FoRModes> targetMode=<TargetMode>
                  target='<transform>' main=<camera> fov=<deg> updateActive=<b>[ dist=<m>]
                  (no FlightCamera: flightCamera=<none>)
    cameras: enabled=<n> ['<name>' depth=<d> near=<G3> far=<G3> mask=0x<8 hex> clear=<flags>[ rt=True]]...
             (every enabled Unity camera, sorted by depth then name; clip planes at 3 significant
             digits so float noise is no change)
    origin: krakensbane=<b>[ frameVel=(x,y,z) |frameVel|=<m/s> shiftsSinceLastPoll=<n>]
    scatterer: instance=True isActive=<b> unifiedCam=<b> nearCam=<obj> farCam=<obj>
               scaledCam=<obj> underwater=<b> pqsOnScattererPlanet=<b> customOcean=<b>
               useOceanShaders=<b> overrideNearClip=<b> nearClip=<f> quarterRes=<b>
               mergeDepthPrePass=<b> terrainShadows=<b> bodies=<found>/<configured>
               (Scatterer installed but no instance yet: instance=<none>)
    scatterer.<Body>: found=<b> active=<b> hasOcean=<b> manager=<b>[ sky=<b>[ mode=<scaled|local>
                      postprocessing=<b> configPoint=<i> skyInitiated=<b> oceanInteraction=<b>]
                      oceanNode=<b>][ distFromCamKm=<km>[ skyAlt=<m>]]
                      (one per body Scatterer found; spaces in the name become _)

`<obj>` is `null`, `destroyed`, `'<name>'(enabled=<b>)` for a camera or `'<name>'` for another
Unity object. A channel whose read throws logs `error=<exception type>` as its key.
`mode=local` means Scatterer draws that body's sky with its local (near) effects, `scaled` its
scaled-space effects (`SkyNode.inScaledSpace`, which Scatterer sets from the body's PQS
activity).

Events (rate-limited to one line per second per kind):

    origin-shift d=<m> offset=(x,y,z) nonFrame=(x,y,z) ut=<F2>
        a floating-origin shift of 1 km or more (GameEvents.onFloatingOriginShift)
    vessel-jump vessel='<name>' pid=<u> isDrone=<b> d=<m> raw=<m> originShift=<m> speed=<m/s>
                dtGame=<s> ut=<F2>
        the focused vessel's world position moved, after adding back the origin shifts between
        two polls, further than its speed explains (speed x game seconds x 1.5 + 2500 m): a
        teleport such as the drone's re-park; checked only for the same pid between two polls

## Scatterer members read

Reflection only (no compile-time reference), Scatterer 0.0908 as decompiled; each member is
resolved once and cached, a member that is missing or throws is warned once and skipped. Root
type `Scatterer.Scatterer` (then a bare `Scatterer`), static property `Instance`; fields
`isActive`, `unifiedCameraMode`, `nearCamera`, `farCamera`, `scaledSpaceCamera`,
`mainSettings`, `planetsConfigsReader`, `scattererCelestialBodiesManager`;
`MainSettingsReadWrite.useOceanShaders`, `overrideNearClipPlane`, `nearClipPlane`,
`quarterResScattering`, `mergeDepthPrePass`, `terrainShadows`;
`ScattererCelestialBodiesManager.underwater`, `isPQSEnabledOnScattererPlanet`,
`isCustomOceanEnabledOnScattererPlanet`; `ConfigReader.scattererCelestialBodies`;
`ScattererCelestialBody.celestialBodyName`, `isFound`, `active`, `hasOcean`,
`currentDistanceFromCamera`, `prolandManager`; `ProlandManager.skyNode`, `GetOceanNode()`;
`SkyNode.inScaledSpace`, `postprocessingEnabled`, `currentConfigPoint`, `altitude`,
`simulateOceanInteraction`, private `skyNodeInitiated`.

## Reading a report

Find `MARK n=` lines, then read the snapshot after each and the `change` lines just before it.
Questions the lines answer: was the drone the active vessel (`isDrone`), did the floating origin
or the drone jump (`origin-shift`, `vessel-jump`), which camera stack was enabled with which clip
planes (`cameras`), and did Scatterer hold the body in scaled or local mode (`mode=`).
