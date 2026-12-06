# Render probe

Status: BUILT 2026-12-03 (branch `render-probe-scatterer`; the `space` and EVE channels on
branch `render-probe-eve` the same day), todo RENDER-PROBE-WHITE-MASK.

## Why

The owner sees a white "mask" over the atmosphere in the FLIGHT view while watching ghosts
(far watch: the camera drone is the active vessel and follows a ghost) on his Steam install,
which runs Scatterer. Nothing in KSP.log explains it. The render probe is an instrument, not a
fix: the owner turns it on, plays until the mask shows, presses Ctrl+Shift+Y, and the log then
holds the camera, floating origin, warp, focus and Scatterer state around that moment.

The same evening (22:05 to 22:11) he saw EVE's cloud layer drawn offset from Kerbin during a
far watch (drone packed at about 220 km, Krakensbane off, the flight camera on
`horizonProxy`), with Scatterer holding Kerbin in `mode=scaled`. EVE's `Kerbin-Weather-1` is a
volumetric (raymarched) layer that EVE draws in LOCAL space while the camera is below its
`scaledFadeEndAltitude` (260 km there; fading from 200 km), at the same time as Kerbin itself
is drawn in scaled space, so a cloud layer out of step with the planet means the two spaces
disagree, the rotating frame is wrong for that altitude, or EVE's own layer state is off. The
`space` and `eve` channels measure those three.

## Contract

- Setting `renderProbe` (`ParsekSettings`, default off), Settings > Diagnostics > ` Render probe`.
  Install-wide like the tracing toggles: persisted in the `ParsekSettingsPersistence` sidecar
  (`GameData/Parsek/PluginData/settings.cfg`, key `renderProbe`) and restored on every save load
  (`[SettingsStore] Restored renderProbe <old> -> <new> from persistent store`). Not in the
  `SetSetting` seam whitelist, and the harness sidecar baseline pins it off with the tracer flags
  (`hlib.TRACER_SETTING_KEYS`): no lane turns it on.
- Host: `Diagnostics/RenderProbeAddon.cs`, `[KSPAddon(Startup.Flight)]`. FLIGHT only. While the
  setting is off it does one bool read per frame and logs nothing. While it is on, a coroutine
  also samples the `space` comparison once per frame after the frame rendered
  (`WaitForEndOfFrame`), so scaled and local space are compared as the frame showed them; it
  starts when the probe turns on and stops when it turns off.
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
  reflection: `Diagnostics/RenderProbeMemberReader.cs` (the shared member lookup and warn-once
  cache), `Diagnostics/RenderProbeScattererReader.cs`, `Diagnostics/RenderProbeEveReader.cs`;
  xUnit `RenderProbeTests`. Every Unity / KSP read sits in a `[MethodImpl(NoInlining)]` helper
  of the addon.
- EVE's layer objects (`Object.FindObjectsOfType(Atmosphere.CloudsPQS)`) are listed again at
  most every 5 s of real time, and on every snapshot; each poll reads the listed layers.

## Log lines

Every line is `[Parsek][INFO][RenderProbe] <text>` unless marked WARN. Numbers are invariant
culture; `?` is an unreadable value, `<none>` an absent object.

Lifecycle:

    snapshot begin reason=<scene-start|enabled|mark> ut=<F2>[ mark=<n>]
    snapshot <channel>: <key>[ <volatile>]
    snapshot end reason=<reason> lines=<n>
    change <channel>: <key>[ <volatile>] | was: <previous key>[ | heldPolls=<n>]
    change scatterer.<Body>: <gone> | was: <listed>
    change eve.<layer>: <gone> | was: <listed>
    MARK n=<k> ut=<F2>
    off ut=<F2>
    scene end ut=<F2>
    Scatterer found: type=<full name> assembly=<name>
    Scatterer not installed
    WARN Scatterer member <Type>.<member>: <why>; skipped
    WARN Scatterer lookup failed: <exception type>
    EVE found: type=<full name> assembly=<name>
    EVE not installed
    WARN EVE member <Type>.<member>: <why>; skipped
    WARN EVE lookup failed: <exception type>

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
    space: body=<name> refBody=<name> rotatingFrame=<b> inverseRotation=<b> expectedRotating=<b>
           scaledSync=<ok|off|?> camSync=<ok|off|?>[ threshold=<m> scaledErrM=<m> camErrM=<m>
           syncTolM=<m> desyncFrames=<n> at=<frameEnd|update>]
           (no active vessel: body=<none>)
    eve: layers=<on the focused body> total=<all live layers>[ shown=<n>]
         (only when EVE is installed)
    eve.<layer>: active=<b> scaled=<b> volume=<b|none|?> layer2D=<b>[ volFade=<F2|none|?>
                 sphereOffM=<m> camAltKm=<km>[ fadeKm=<start>-<end>]]
                 (one per EVE cloud layer on the focused vessel's body, sorted by name, at most
                 16; the name is the GameObject's after `EVE Clouds: `, spaces as _, a repeated
                 name gets #2, #3)

`<obj>` is `null`, `destroyed`, `'<name>'(enabled=<b>)` for a camera or `'<name>'` for another
Unity object. A channel whose read throws logs `error=<exception type>` as its key.
`mode=local` means Scatterer draws that body's sky with its local (near) effects, `scaled` its
scaled-space effects (`SkyNode.inScaledSpace`, which Scatterer sets from the body's PQS
activity).

`space` (stock, for the focused vessel's main body): `rotatingFrame` is
`FlightGlobals.RefFrameIsRotating` (the frame `FlightGlobals.currentMainBody`, named by
`refBody`, computes in), `inverseRotation` the body's own flag, and `expectedRotating` what
stock's `OrbitPhysicsManager.checkReferenceFrame` would set at the vessel's altitude (on below
`inverseRotThresholdAltitude`, the volatile `threshold`, off above it, never for a body that
does not rotate). `scaledErrM` is how far `ScaledSpace.ScaledToLocalSpace` of the body's scaled
transform (`CelestialBody.scaledBody`) lies from `CelestialBody.position`; `camErrM` how far
`ScaledSpace.ScaledToLocalSpace` of the scaled-space camera (`ScaledCamera.Instance`) lies from
the flight camera (`FlightCamera.fetch.mainCamera`, the camera EVE places its volume
against; the scaled camera follows the FlightCamera transform, expected at the same place, so a
steady `camErrM` with `scaledErrM` near 0 would mean those two differ). Either is `ok` up to `syncTolM`: 1000 m,
or 16 float steps of the compared point's distance from the world origin (2^-19 of it) when
that is larger, which happens only past about 524,000 km. The 1000 m floor: scaled space is
local space divided by 6000 in floats, so Kerbin from a 220 km orbit (about 137 scaled units
away) rounds to about 0.1 m, and a full frame of orbital motion is about 40 m; a kilometre
is neither rounding nor a one-frame lag. `at=frameEnd` values come from the last frame-end
sample; `at=update` means none was taken yet (the first snapshot after turning the probe on)
and the values were read in Update, where a fixed step or an origin shift since the last
LateUpdate can show as a transient error. `desyncFrames` counts the frame-end samples since
the previous poll in which either comparison was off.

`eve.<layer>`: `active` is the layer sphere's `PQS.isActive`, `scaled` EVE's own flag (set
while it draws the layer for scaled space), `volume` whether the volumetric
(`CloudsRaymarchedVolume`) part is enabled (`none` for a 2D-only layer), `layer2D` whether a 2D
layer exists; `volFade` is the volume's `VolumetricLayerScaledFade` (1 below the fade start, 0
at the fade end), `fadeKm` its `scaledFadeStartAltitude`-`scaledFadeEndAltitude`, `camAltKm`
the flight camera's height over the body measured as EVE's `checkVisible` does, and
`sphereOffM` the layer sphere's distance from `CelestialBody.position` (EVE parents the layer
to the body's PQS, so 0 while both sit in one frame).

Events (rate-limited to one line per second per kind):

    origin-shift d=<m> offset=(x,y,z) nonFrame=(x,y,z) ut=<F2>
        a floating-origin shift of 1 km or more (GameEvents.onFloatingOriginShift)
    vessel-jump vessel='<name>' pid=<u> isDrone=<b> d=<m> raw=<m> originShift=<m> speed=<m/s>
                dtGame=<s> ut=<F2>
        the focused vessel's world position moved, after adding back the origin shifts between
        two polls, further than its speed explains (speed x game seconds x 1.5 + 2500 m): a
        teleport such as the drone's re-park; checked only for the same pid between two polls
    space-desync kind=<scaled|cam> body=<name> errM=<m> tolM=<m> ut=<F2>
        a frame-end sample in which that comparison went from in sync to out of sync; a
        steady offset logs once, and the space channel's key carries it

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

## EVE members read

Reflection only (no compile-time reference), EVE as decompiled 2026-12-03 (the
StockVolumetricClouds build, `logs/decompile/eve-2026-12-03`); the same resolve-once,
warn-once-and-skip rule. Type `Atmosphere.CloudsPQS` (one MonoBehaviour per cloud layer, on a
GameObject named `EVE Clouds: <layer>`, parented to the body's PQS), live objects through
`Object.FindObjectsOfType`; its private fields `celestialBody`, `body` (the body name, used to
match the layer only when `celestialBody` cannot be read), `sphere`, `scaled`,
`layerRaymarchedVolume`, `layer2D`; stock `PQS.isActive` on the sphere;
`CloudsRaymarchedVolume.enabled` and `VolumetricLayerScaledFade` (properties), private
`scaledFadeStartAltitude`, `scaledFadeEndAltitude`. `CloudsPQS.Update` enables the volume only
while `checkVisible` finds the flight camera below the fade end altitude; `OnSphereActive` /
`OnSphereInactive` clear and set `scaled` as the body's PQS comes and goes.

Stock members the `space` channel reads (Assembly-CSharp 1.12.5, decompiled into
`logs/decompile/ksp-eve-probe-2026-12-03` and `ksp-fo-2026-12-03`): `FlightGlobals.RefFrameIsRotating`,
`FlightGlobals.currentMainBody`, `CelestialBody.inverseRotation`, `inverseRotThresholdAltitude`,
`rotates`, `position`, `scaledBody`, `Radius`; `ScaledSpace.ScaledToLocalSpace`
(`(scaled + totalOffset) * ScaleFactor`); `ScaledCamera.Instance` (its transform is the scaled
camera's; `ScaledCamera.LateUpdate` puts it at `LocalToScaledSpace(tgtRef.position)`, where
`tgtRef` is the FlightCamera's transform after `ResetTarget`); `FlightCamera.fetch.mainCamera`.

## Reading a report

Find `MARK n=` lines, then read the snapshot after each and the `change` lines just before it.
Questions the lines answer: was the drone the active vessel (`isDrone`), did the floating origin
or the drone jump (`origin-shift`, `vessel-jump`), which camera stack was enabled with which clip
planes (`cameras`), and did Scatterer hold the body in scaled or local mode (`mode=`).

For a cloud layer out of step with its planet, read `space` and the `eve.<layer>` lines around
the MARK: `scaledSync=off` (with `space-desync kind=scaled` lines) means scaled space draws the
planet somewhere local space does not have it, so EVE's local-space volume and the scaled
planet are drawn apart (hypothesis a: the floating origin and `ScaledSpace` offset disagree,
for example after the drone's own `FloatingOrigin.SetOffset`); `camSync=off` means the scaled camera is not
where the flight camera is (map view reads `camSync=?`: stock turns `ScaledCamera` off there
and the map camera drives the scaled camera); `rotatingFrame` or `inverseRotation` differing from
`expectedRotating` means the frame is wrong for the vessel's altitude (hypothesis b: the
drone's cross-body writes); a layer with `volume=True` and `camAltKm` inside `fadeKm` is the
local-space volume drawing while Kerbin is scaled, and a nonzero `sphereOffM` or an `active` /
`scaled` pair that disagree point at EVE's own layer state (hypothesis c). EVE forces
`scaled=True` on every layer while map view is open (`CloudsPQS.Update`), so read the layer
pair only from a flight-view snapshot (`map=False` on the `vessel` line).
