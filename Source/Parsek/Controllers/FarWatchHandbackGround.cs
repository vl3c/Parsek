using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>What the hand-back's ground placement did with the saved ship before the release (7.2 step 6).</summary>
    internal enum FarWatchGroundPlacement
    {
        /// <summary>The packed ship was moved along the local up axis back to its rest height over the ground.</summary>
        Placed,
        /// <summary>The ship already stood at its rest height (within the tolerance): nothing written.</summary>
        WithinTolerance,
        /// <summary>No ship, or the ship is not landed (or is splashed): stock does not ground-position it either.</summary>
        NotLanded,
        /// <summary>The ship is not packed (it never went on rails): its position is physics', not ours to write.</summary>
        NotPacked,
        /// <summary>No rest height was read at the hand-over out.</summary>
        NoRestHeight,
        /// <summary>The ray under the ship hit nothing at the release.</summary>
        NoGroundHit,
        /// <summary>The gap is larger than the bound: nothing written, and the ship is not released
        /// until that ground is known to be right (<see cref="FarWatchGroundSettle"/>).</summary>
        TooFar,
    }

    /// <summary>The hand-back's backstop decision for a ship that was PRELAUNCH when the watch began.</summary>
    internal enum FarWatchPrelaunchRestore
    {
        /// <summary>The ship was not PRELAUNCH at the watch start: nothing to keep.</summary>
        NotPrelaunchAtStart,
        /// <summary>No ship.</summary>
        NoShip,
        /// <summary>The ship is still PRELAUNCH (the guard held it).</summary>
        StillPrelaunch,
        /// <summary>The ship is not LANDED now, or is splashed: a real change, left alone.</summary>
        NotLanded,
        /// <summary>No spot was captured at the watch start, or the ship is on another body.</summary>
        NoSpot,
        /// <summary>The ship left its spot: a real move, left alone.</summary>
        Moved,
        /// <summary>LANDED on the same spot: PRELAUNCH is put back.</summary>
        Restore,
    }

    /// <summary>One Update of the wait for the still loaded ship to unload before the hand-back (7.2 step 1).</summary>
    internal enum FarWatchUnloadStep
    {
        /// <summary>The ship is still loaded, or its neighbours have not had their own Update yet.</summary>
        Wait,
        /// <summary>The ship is unloaded: the drone goes beside it and it loads anew.</summary>
        PlaceBeside,
        /// <summary>The ship never unloaded: the hand-back goes on with it as it stands.</summary>
        GiveUp,
    }

    /// <summary>One tick of the teardown's wait for the ground under the vessel (7.2 step 6).</summary>
    internal enum FarWatchTerrainStep
    {
        Wait,
        /// <summary>The ground answered long enough: the unpack hold is released.</summary>
        Release,
        /// <summary>No ground within the wait: the watch ends, the vessel stays on rails until the ground answers.</summary>
        KeepOnRails,
    }

    /// <summary>What one tick does about ground that is not where the ship rests on it.</summary>
    internal enum FarWatchGroundFixStep
    {
        /// <summary>The ground is where it was: nothing to do.</summary>
        None,
        /// <summary>The first such tick of a watch: the kept ground is checked against the body once more.</summary>
        Realign,
        /// <summary>It could not be checked: stock builds the ground anew, once per watch.</summary>
        Rebuild,
        Wait,
    }

    /// <summary>What one tick says about the ground found under the ship.</summary>
    internal enum FarWatchGroundVerdict
    {
        /// <summary>The ship is near its rest height over it, or is no ship to be placed.</summary>
        Right,
        Wait,
        /// <summary>The ship is far from its rest height, but the ground is right: the ship goes to it.</summary>
        SettleAsItIs,
    }

    /// <summary>
    /// How long ground on which the ship is not at its rest height has been there and still.
    /// <para>Such ground is no fault in itself. Stock's <c>Vessel.Load</c> raises a landed ship to
    /// the calculated surface (<c>getCorrectedLandedAltitude</c>: the larger of the saved altitude
    /// and <c>PQS.GetSurfaceHeight</c>), and the ground a ship stands on is the flat triangles of
    /// the tile, which lie lower where the land is domed: 0.78 m at a one-part ship on Kerbin.
    /// A tall ship's root is over both surfaces and never moves. So once no tile is tilted and
    /// the ground stands still it is right, however far the ship is from it.</para>
    /// </summary>
    internal sealed class FarWatchGroundSettle
    {
        /// <summary>The ground still counts as still within this: one step of a single at Kerbin's
        /// radius is 0.0625 m.</summary>
        internal const double StillMeters = 0.07;
        /// <summary>Ticks (1.5 s) the terrain must stand still.</summary>
        internal const int TerrainTicks = 75;
        /// <summary>Ticks (5 s) for a ship that stood on something else, or whose terrain is not what was
        /// found: a runway or a base may still be on its way.</summary>
        internal const int OtherTicks = 250;
        /// <summary>Ticks (10 s) after which ground that is there without a break is taken although it
        /// moves. Twice that while a tile may still be tilted.</summary>
        internal const int MaxTicks = 500;

        internal int StillTicks { get; private set; }
        /// <summary>Ticks in a row with ground: the one bound of the wait. Only missing ground (a full
        /// rebuild takes it away too) starts it over; no realign, no turned tile and no height does.</summary>
        internal int ThereTicks { get; private set; }
        /// <summary>Ticks in a row the ship was not at its rest height.</summary>
        internal int OffTicks { get; private set; }
        internal FarWatchGroundVerdict Verdict { get; private set; }
        /// <summary>What the caller has to do about the ground after this tick.</summary>
        internal FarWatchGroundFixStep Fix { get; private set; }
        /// <summary>The ticks the mismatch line tells this tick; 0 = no line. At most four lines per watch.</summary>
        internal int LineTicks { get; private set; }

        private double reference = double.NaN;
        private bool tilesTurned;
        private bool realigned;
        private bool rebuildAsked;
        private bool rebuilt;
        private bool lineOpen;

        /// <summary>A new watch.</summary>
        internal void Reset()
        {
            Missing();
            OffTicks = LineTicks = 0;
            Verdict = FarWatchGroundVerdict.Wait;
            Fix = FarWatchGroundFixStep.None;
            tilesTurned = realigned = rebuildAsked = rebuilt = lineOpen = false;
        }

        private void Missing()
        {
            ThereTicks = 0;
            Moved();
        }

        private void Moved()
        {
            StillTicks = 0;
            reference = double.NaN;
        }

        /// <summary>Tiles were turned this tick: their colliders follow with the next physics step.</summary>
        internal void TilesTurned()
        {
            tilesTurned = true;
            Moved();
        }

        /// <summary>The answer to <see cref="FarWatchGroundFixStep.Rebuild"/>: whether stock really started it.</summary>
        internal void Rebuilt(bool started)
        {
            rebuilt = started;
            if (started)
                Missing();
        }

        /// <summary>
        /// One tick of the wait; returns the ticks in a row the ship could have been released.
        /// Without ground (<paramref name="hitGround"/> false, or no surface in the root's own
        /// column) the wait has no end: a release there drops the ship through the planet (FW-30:
        /// 29.6 km). With ground it always has one (<see cref="ThereTicks"/>).
        /// <para>A tile is known not to be tilted when the last pass over them read them all
        /// (<paramref name="tilesChecked"/>), after a full rebuild, or on a body that does not
        /// turn. Tiles that could not be read (<paramref name="checkFailed"/>), and those never
        /// read by the bound, are built anew once.</para>
        /// </summary>
        internal int Count(int readyTicks, int needed, bool hitGround, FarWatchGroundPlacement kind, double heightNow,
            bool foundTerrain, bool restOnTerrain, bool tilesChecked, bool checkFailed, bool bodyTurns)
        {
            bool turned = tilesTurned;
            tilesTurned = false;
            Verdict = FarWatchGroundVerdict.Wait;
            Fix = FarWatchGroundFixStep.None;
            LineTicks = 0;
            if (!hitGround)
            {
                OffTicks = 0;
                Missing();
                return 0;
            }
            bool far = FarWatchHandbackGround.IsOffItsGround(kind);
            bool placeable = far || kind == FarWatchGroundPlacement.Placed || kind == FarWatchGroundPlacement.WithinTolerance;
            bool surface = !placeable || FarWatchHandbackGround.IsSurface(heightNow);
            bool tiltRuledOut = tilesChecked || rebuilt || !bodyTurns;
            if (surface)
                ThereTicks++;
            else
                Missing();

            int offBefore = OffTicks;
            OffTicks = far ? OffTicks + 1 : 0;
            Fix = FarWatchHandbackGround.DecideGroundFix(far, realigned,
                checkFailed || (!tiltRuledOut && ThereTicks >= MaxTicks), rebuildAsked);
            if (Fix == FarWatchGroundFixStep.Realign)
            {
                realigned = true;
                tiltRuledOut = false;
            }
            else if (Fix == FarWatchGroundFixStep.Rebuild)
                realigned = rebuildAsked = true;
            if (Fix == FarWatchGroundFixStep.Realign || Fix == FarWatchGroundFixStep.Rebuild)
            {
                lineOpen = true;
                LineTicks = OffTicks;
            }
            else if (!far && lineOpen)
            {
                lineOpen = false;
                LineTicks = Math.Max(1, offBefore);
            }
            if (!surface || Fix == FarWatchGroundFixStep.Rebuild)
                return 0;

            if (far && !tiltRuledOut)
                Moved();
            else if (Math.Abs(heightNow - reference) <= StillMeters)
                StillTicks++;
            else
            {
                reference = heightNow;
                StillTicks = 1;
            }
            bool right = !placeable || (!far && foundTerrain == restOnTerrain);
            int still = restOnTerrain && foundTerrain ? TerrainTicks : OtherTicks;
            int limit = tiltRuledOut && !turned ? MaxTicks : 2 * MaxTicks;
            if (ThereTicks >= limit || (!right && StillTicks >= still))
            {
                Verdict = FarWatchGroundVerdict.SettleAsItIs;
                return needed;
            }
            if (!right)
                return 0;
            Verdict = FarWatchGroundVerdict.Right;
            return readyTicks + 1;
        }
    }

    /// <summary>The surface the ship stands on, picked from every one found in the root part's column.</summary>
    internal struct FarWatchGroundPick
    {
        internal double Height;
        /// <summary>A tile of the body's own ground, not a building, a runway or a mod's rock.</summary>
        internal bool OnTerrain;
        private readonly double restHeight;
        private readonly bool restOnTerrain;

        internal FarWatchGroundPick(double restHeight, bool restOnTerrain)
        {
            Height = double.NaN;
            OnTerrain = false;
            this.restHeight = restHeight;
            this.restOnTerrain = restOnTerrain;
        }

        /// <summary>
        /// <see cref="FarWatchHandbackGround.PickSurface"/> decides, except that terrain goes
        /// before all else for a ship that stood on it. Not the other way round: a base has parts
        /// under the ground, and its floor may not be there yet.
        /// </summary>
        internal void Add(double height, bool terrain)
        {
            if (!FarWatchHandbackGround.IsSurface(height))
                return;
            if (FarWatchHandbackGround.IsSurface(Height))
            {
                if (restOnTerrain && terrain != OnTerrain)
                {
                    if (!terrain)
                        return;
                }
                else if (FarWatchHandbackGround.PickSurface(restHeight, Height, height) == Height)
                    return;
            }
            Height = height;
            OnTerrain = terrain;
        }
    }

    /// <summary>One tick of a vessel kept on rails after the watch, for want of ground under it.</summary>
    internal enum FarWatchGroundHoldStep
    {
        Keep,
        Release,
        /// <summary>The vessel is gone, not the active one, unloaded or off rails already: not ours any more.</summary>
        Drop,
    }

    internal struct FarWatchGroundPlacementDecision
    {
        internal FarWatchGroundPlacement Kind;
        /// <summary>The altitude change to apply (rest height minus the height now; negative lowers).</summary>
        internal double DeltaMeters;
    }

    /// <summary>
    /// The pure half of the hand-back's ground placement of the saved ship (todo
    /// FAR-WATCH-HANDBACK-UNPACK-BOUNCE, design-far-watch.md 7.2 step 6). A landed ship the far
    /// watch kept unloaded comes back 0.06 to 0.12 m above where it rested. Stock's one ground
    /// snap, <c>Vessel.CheckGroundCollision</c> inside the first <c>GoOffRails</c> (decompiled
    /// 1.12.5), leaves any error under 0.1 m in place and is skipped outright for a LANDED vessel
    /// of several parts whose stored PQS levels equal the body's (one of a single part is checked),
    /// so the ship free-falls the gap. Before the
    /// release the packed ship is put back at the height over the ground it rested at when the
    /// watch began (the root part's signed height), and a PRELAUNCH ship is
    /// kept PRELAUNCH over the reload with stock's own spawn flag (<c>Vessel.vesselSpawning</c>,
    /// which <c>updateSituation</c> reads before it turns PRELAUNCH into LANDED and which
    /// <c>GoOffRails</c> clears at the unpack).
    /// </summary>
    internal static class FarWatchHandbackGround
    {
        /// <summary>A gap this small is not written (millimetres of float noise in the ray).</summary>
        internal const double PlacementToleranceMeters = 0.005;
        /// <summary>A larger gap is not the reload offset: the ground is not as it was, or stock raised the
        /// ship at the load (<see cref="FarWatchGroundSettle"/>). Stock's own ground check does not
        /// answer it: <c>Vessel.GoOffRails</c> skips it for a LANDED ship of several parts whose
        /// stored PQS levels equal the body's.</summary>
        internal const double PlacementMaxMeters = 0.5;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>
        /// Whether the hand-back arms the PRELAUNCH guard: a PRELAUNCH ship that is landed, not
        /// splashed, and unloaded or packed (an unpacked ship never meets the packed-frame
        /// speed that flips it, and stock's unpack would not clear the flag), not already armed.
        /// </summary>
        internal static bool ShouldArmPrelaunchGuard(bool prelaunch, bool landed, bool splashed,
            bool loaded, bool packed, bool alreadyArmed)
        {
            if (alreadyArmed || !prelaunch || !landed || splashed)
                return false;
            return !loaded || packed;
        }

        /// <summary>
        /// Whether the far watch arms the PRELAUNCH guard at its start, before the switch to the
        /// drone (todo FAR-WATCH-PAD-SHIP-PRELAUNCH-LOST-AT-SOI-HOP): a PRELAUNCH ship that is
        /// landed and not splashed, loaded or not. Stock's <c>Vessel.updateSituation</c> runs for
        /// every vessel every LateUpdate and turns PRELAUNCH into LANDED at a surface speed over
        /// 2.5 m/s unless the spawn flag is set, and an unloaded vessel's surface speed is read
        /// in the active vessel's primary frame (<c>Orbit.GetVel</c> subtracts the frame velocity
        /// of <c>FlightGlobals.ActiveVessel.orbitDriver.referenceBody</c>), so once the drone is
        /// in another body's sphere of influence the pad ship reads hundreds of m/s and flips.
        /// The guard therefore holds for the whole watch, not only for the hand-back's reload.
        /// </summary>
        internal static bool ShouldArmPrelaunchGuardAtWatchStart(bool prelaunch, bool landed, bool splashed,
            bool alreadyArmed)
        {
            return !alreadyArmed && prelaunch && landed && !splashed;
        }

        /// <summary>
        /// Whether a tick of the watch sets the spawn flag again: stock's <c>GoOffRails</c> clears
        /// it when the ship unpacks during the watch (the drone came within physics range), and
        /// the ship is packed or unloaded again and still PRELAUNCH.
        /// </summary>
        internal static bool ShouldRearmPrelaunchGuard(bool armedForShip, bool prelaunch, bool flagNow,
            bool loaded, bool packed)
        {
            if (!armedForShip || !prelaunch || flagNow)
                return false;
            return !loaded || packed;
        }

        /// <summary>The largest surface drift a ship may show and still count as not moved (the reload offsets are centimetres).</summary>
        internal const double PrelaunchRestoreMaxDriftMeters = 2.0;

        /// <summary>
        /// The hand-back's backstop for a ship that was PRELAUNCH at the watch start and is
        /// LANDED now: put PRELAUNCH back when it has not moved (stock's own packed-frame flip,
        /// not a real move), never for a ship that left its spot, is no longer landed, or is
        /// splashed.
        /// </summary>
        internal static FarWatchPrelaunchRestore DecidePrelaunchRestore(bool prelaunchAtStart, bool alive,
            bool prelaunchNow, bool landedSituationNow, bool landed, bool splashed, double driftMeters)
        {
            if (!prelaunchAtStart)
                return FarWatchPrelaunchRestore.NotPrelaunchAtStart;
            if (!alive)
                return FarWatchPrelaunchRestore.NoShip;
            if (prelaunchNow)
                return FarWatchPrelaunchRestore.StillPrelaunch;
            if (!landedSituationNow || !landed || splashed)
                return FarWatchPrelaunchRestore.NotLanded;
            if (double.IsNaN(driftMeters) || double.IsInfinity(driftMeters))
                return FarWatchPrelaunchRestore.NoSpot;
            if (driftMeters > PrelaunchRestoreMaxDriftMeters)
                return FarWatchPrelaunchRestore.Moved;
            return FarWatchPrelaunchRestore.Restore;
        }

        /// <summary>
        /// Whether the guard's end puts the flag back: unless the hand-back released a still
        /// packed ship to stock (whose <c>GoOffRails</c> clears the flag at the unpack), a flag
        /// that still differs from its prior value is restored, so no other load sees it.
        /// </summary>
        internal static bool ShouldRestoreSpawnFlag(bool releasedToStock, bool alive, bool packed,
            bool flagNow, bool prior)
        {
            if (!alive || flagNow == prior)
                return false;
            return !(releasedToStock && packed);
        }

        /// <summary>
        /// The placement at the release: restore the ship's rest height over the ground when
        /// the gap is real (over the tolerance) and plausible (within the bound), in either
        /// direction. Heights are signed, from the vessel transform (the root part): under zero the
        /// root is under the surface. NaN = no ground.
        /// </summary>
        internal static FarWatchGroundPlacementDecision DecidePlacement(bool alive, bool landed, bool splashed,
            bool packed, double restHeight, double heightNow)
        {
            var d = new FarWatchGroundPlacementDecision { Kind = FarWatchGroundPlacement.NotLanded, DeltaMeters = 0.0 };
            if (!alive || !landed || splashed)
                return d;
            if (!packed)
            {
                d.Kind = FarWatchGroundPlacement.NotPacked;
                return d;
            }
            if (!IsRestHeight(restHeight))
            {
                d.Kind = FarWatchGroundPlacement.NoRestHeight;
                return d;
            }
            if (!IsSurface(heightNow))
            {
                d.Kind = FarWatchGroundPlacement.NoGroundHit;
                return d;
            }
            double delta = restHeight - heightNow;
            double gap = Math.Abs(delta);
            if (gap <= PlacementToleranceMeters)
            {
                d.Kind = FarWatchGroundPlacement.WithinTolerance;
                return d;
            }
            if (gap > PlacementMaxMeters)
            {
                d.Kind = FarWatchGroundPlacement.TooFar;
                return d;
            }
            d.Kind = FarWatchGroundPlacement.Placed;
            d.DeltaMeters = delta;
            return d;
        }

        // ------------------------------------------------------------------ ground that is not as it was

        /// <summary>
        /// Whether the ship is not at its rest height over the ground found: over the placement
        /// bound in either direction (released too low it is thrown up, too high it falls), or no
        /// ground in the root's column at all. A root a few centimetres under its surface is not
        /// off: its signed height is in the bound and the placement lifts it.
        /// A splashed or flying ship, an unpacked one and one with no rest height are never held.
        /// </summary>
        internal static bool IsOffItsGround(FarWatchGroundPlacement kind)
        {
            return kind == FarWatchGroundPlacement.TooFar || kind == FarWatchGroundPlacement.NoGroundHit;
        }

        /// <summary>
        /// What this tick does about it: one more check of the tiles per watch, and one full
        /// rebuild when they cannot be checked. A passed check says they are right.
        /// </summary>
        internal static FarWatchGroundFixStep DecideGroundFix(bool off, bool realigned, bool cannotCheck, bool rebuildAsked)
        {
            if (!off)
                return FarWatchGroundFixStep.None;
            if (cannotCheck && !rebuildAsked)
                return FarWatchGroundFixStep.Rebuild;
            return realigned ? FarWatchGroundFixStep.Wait : FarWatchGroundFixStep.Realign;
        }

        /// <summary>How far over the root a surface still counts as the one the ship stands on: the deepest
        /// rest (<see cref="RestBelowSurfaceMaxMeters"/>) plus the placement bound. A roof is higher.</summary>
        internal const double GroundNearAboveMeters = RestBelowSurfaceMaxMeters + PlacementMaxMeters;
        /// <summary>The deepest a resting ship's root part may have its origin under the surface.</summary>
        internal const double RestBelowSurfaceMaxMeters = 0.6;
        internal static bool IsRestHeight(double h)
        {
            return IsSurface(h) && h >= -RestBelowSurfaceMaxMeters;
        }

        /// <summary>A signed height over some surface (not the NaN of no ground).</summary>
        internal static bool IsSurface(double h)
        {
            return !double.IsNaN(h) && !double.IsInfinity(h);
        }

        internal static bool IsWithinPlacement(double restHeight, double height)
        {
            return IsSurface(height) && Math.Abs(restHeight - height) <= PlacementMaxMeters;
        }

        /// <summary>How far from the rest height a surface may be and still be the one the ship came back
        /// to: the reload offset (-0.23 to +0.17 m over the archived hand-backs).</summary>
        internal const double ReloadOffsetMeters = 0.25;

        /// <summary>
        /// The one of two signed heights that is the ship's ground. Within
        /// <see cref="ReloadOffsetMeters"/> of the rest height the higher surface (the smaller
        /// height) wins, because a ship stands on a slab and not on the terrain just under it;
        /// with none that near, the closest to the rest height. NaN is no height.
        /// </summary>
        internal static double PickSurface(double restHeight, double best, double candidate)
        {
            if (!IsSurface(candidate))
                return best;
            if (!IsSurface(best))
                return candidate;
            double bestOff = Math.Abs(restHeight - best), candidateOff = Math.Abs(restHeight - candidate);
            if (bestOff <= ReloadOffsetMeters && candidateOff <= ReloadOffsetMeters)
                return Math.Min(best, candidate);
            return candidateOff < bestOff ? candidate : best;
        }

        /// <summary>
        /// The placement on ground that is right although the ship is far from its rest height
        /// (<see cref="FarWatchGroundVerdict.SettleAsItIs"/>): the ship goes there, up or down.
        /// Released where it is it would be thrown or fall.
        /// </summary>
        internal static FarWatchGroundPlacementDecision PlaceOnGroundAsItIs(double restHeight, double heightNow)
        {
            var d = new FarWatchGroundPlacementDecision { Kind = FarWatchGroundPlacement.NoGroundHit, DeltaMeters = 0.0 };
            if (!IsSurface(heightNow) || !IsRestHeight(restHeight))
                return d;
            d.Kind = FarWatchGroundPlacement.Placed;
            d.DeltaMeters = restHeight - heightNow;
            return d;
        }

        internal static string FormatGroundMismatchLine(FarWatchGroundFixStep step, FarWatchGroundPlacement kind,
            uint pid, double restHeight, double heightNow, int ticks)
        {
            return string.Format(ic,
                "ground under the ship {0} step={1} found={2} shipPid={3} restHeightM={4} heightNowM={5} ticks={6}",
                step == FarWatchGroundFixStep.None ? "is where it was again" : "is not where it was; the ship is not released",
                step, kind, pid, F3(restHeight), F3(heightNow), ticks);
        }

        /// <summary>The line of a ship that is put on ground far from where it came back.</summary>
        internal static string FormatGroundSettledLine(uint pid, double restHeight, double heightNow, bool restOnTerrain,
            bool foundTerrain, int stillTicks, int thereTicks)
        {
            return string.Format(ic,
                "ground under the ship is right but the ship is not at its rest height; it is put there shipPid={0} restHeightM={1} heightNowM={2} stoodOn={3} found={4} stillTicks={5} thereTicks={6}",
                pid, F3(restHeight), F3(heightNow), restOnTerrain ? "terrain" : "building",
                foundTerrain ? "terrain" : "building", stillTicks, thereTicks);
        }

        // ------------------------------------------------------------------ unload first

        /// <summary>How far past the ship's own unload range the drone goes, so stock's range test is clearly met.</summary>
        internal const double UnloadPlacementMarginMeters = 500.0;
        /// <summary>The placement when the ship has no usable unload range (stock's landed range is 2500 m).</summary>
        internal const double UnloadPlacementMinMeters = 3000.0;
        /// <summary>The farthest placement, as a part of the body's sphere of influence: the drone must stay in it.</summary>
        internal const double UnloadPlacementMaxSoiFraction = 0.5;
        /// <summary>Updates in a row the ship must read unloaded: one more than the ship's own needs, so every
        /// vessel beside it has run its own range test with the drone away.</summary>
        internal const int UnloadedFramesNeeded = 2;
        /// <summary>Updates after which a ship that never unloads is handed back as it stands.</summary>
        internal const int UnloadMaxFrames = 300;

        /// <summary>
        /// Whether the hand-back first sends the drone out of the ship's range so stock unloads it
        /// (todo FAR-WATCH-PULLS-A-CLAMPED-SHIP). The far watch moves the floating origin while a
        /// landed ship is loaded, which stock never does (<c>Krakensbane.SafeToEngage</c>), and
        /// <c>FloatingOrigin.setOffset</c> leaves every joint pinned to a world point behind: a
        /// launch clamp's (<c>LaunchClamp.SetJoint</c>; not removed on rails unless the clamp is
        /// the root part) and a standing kerbal's. They pull the ship to the old point when it
        /// comes off rails. An unload destroys them and the reload makes new ones in the right
        /// place. A ship that is not on the ground has none. Not for debris that stock marked for
        /// its clean-up (<c>FlightState</c>: landed at KSC or on a launch site), which
        /// <c>Vessel.Update</c> removes as soon as it is unloaded, nor when the drone would have to
        /// go more than <see cref="UnloadPlacementMaxSoiFraction"/> of the body's sphere of
        /// influence away (a mod's unload range).
        /// </summary>
        internal static bool ShouldUnloadBeforeHandback(bool shipLoaded, bool landedOrSplashed, bool autoClean,
            double placementMeters, double sphereOfInfluenceMeters)
        {
            return shipLoaded && landedOrSplashed && !autoClean
                && !(placementMeters > UnloadPlacementMaxSoiFraction * sphereOfInfluenceMeters);
        }

        /// <summary>The drone's height over the ship while the ship unloads: past its own unload range.</summary>
        internal static double UnloadPlacementMeters(double unloadRangeMeters)
        {
            if (double.IsNaN(unloadRangeMeters) || double.IsInfinity(unloadRangeMeters))
                return UnloadPlacementMinMeters;
            return Math.Max(UnloadPlacementMinMeters, unloadRangeMeters + UnloadPlacementMarginMeters);
        }

        /// <summary>One Update of the unload wait.</summary>
        internal static FarWatchUnloadStep DecideUnloadStep(int unloadedFrames, int frames)
        {
            if (unloadedFrames >= UnloadedFramesNeeded)
                return FarWatchUnloadStep.PlaceBeside;
            return frames > UnloadMaxFrames ? FarWatchUnloadStep.GiveUp : FarWatchUnloadStep.Wait;
        }

        // ------------------------------------------------------------------ the ground wait

        /// <summary>The ground ray starts this far over the vessel, as stock's own does at the least
        /// (<c>Vessel.CheckGroundCollision</c>), so ground above a sunken vessel answers too.</summary>
        internal const double GroundRayStartMeters = 500.0;
        /// <summary>The ground ray's shortest length (180 m below the vessel); a known rest height is added to it.</summary>
        internal const double GroundRayMinMeters = GroundRayStartMeters + 180.0;

        /// <summary>
        /// The ground ray's length from <see cref="GroundRayStartMeters"/> over the vessel: at least
        /// <see cref="GroundRayMinMeters"/>, and always past the height the ship rested at when the
        /// watch began.
        /// </summary>
        internal static double GroundRayLengthMeters(double restHeight)
        {
            return IsHeight(restHeight) ? GroundRayMinMeters + restHeight : GroundRayMinMeters;
        }

        /// <summary>
        /// The teardown's ground wait: release once the ray hit <paramref name="needed"/> ticks in a
        /// row. A vessel whose ground never answered is not released: stock keeps such a vessel on
        /// rails too (<c>Vessel.CheckGroundCollision</c> with no hit), except where it skips that check.
        /// </summary>
        internal static FarWatchTerrainStep DecideTerrainWait(int readyTicks, int needed, int ticks, int maxTicks)
        {
            if (readyTicks >= needed)
                return FarWatchTerrainStep.Release;
            return ticks < maxTicks ? FarWatchTerrainStep.Wait : FarWatchTerrainStep.KeepOnRails;
        }

        /// <summary>One tick of the hold that outlives the watch: only for the active vessel, loaded and packed.</summary>
        internal static FarWatchGroundHoldStep DecideGroundHold(bool alive, bool active, bool loaded, bool packed,
            int readyTicks, int needed)
        {
            if (!alive || !active || !loaded || !packed)
                return FarWatchGroundHoldStep.Drop;
            return readyTicks >= needed ? FarWatchGroundHoldStep.Release : FarWatchGroundHoldStep.Keep;
        }

        private static bool IsHeight(double h)
        {
            return !double.IsNaN(h) && !double.IsInfinity(h) && h >= 0.0;
        }

        /// <summary>
        /// The decision line (Info, once per hand-back of the ship):
        /// <c>hand-back ground placement decision=&lt;kind&gt; shipPid=&lt;pid&gt; sit=&lt;s&gt;
        /// restHeightM=&lt;x&gt; heightBeforeM=&lt;x&gt; heightAfterM=&lt;x&gt; deltaM=&lt;x&gt; altBeforeM=&lt;x&gt;
        /// altAfterM=&lt;x&gt; prelaunchGuard=&lt;armed|off&gt; vesselSpawning=&lt;b&gt;
        /// calculatedGroundAltM=&lt;x&gt; sideM=&lt;x&gt;</c>. The calculated ground is the one stock
        /// raises a loading ship to; sideM is how far the ship is from where it stood when the
        /// watch began, along the ground.
        /// </summary>
        internal static string FormatPlacementLine(FarWatchGroundPlacement kind, uint shipPid, string situation,
            double restHeight, double heightBefore, double heightAfter, double delta, double altBefore, double altAfter,
            bool guardArmed, bool vesselSpawning, double calculatedGroundAlt, double sideMeters)
        {
            return string.Format(ic,
                "hand-back ground placement decision={0} shipPid={1} sit={2} restHeightM={3} heightBeforeM={4} heightAfterM={5} deltaM={6} altBeforeM={7} altAfterM={8} prelaunchGuard={9} vesselSpawning={10} calculatedGroundAltM={11} sideM={12}",
                kind, shipPid, situation ?? "none", F3(restHeight), F3(heightBefore), F3(heightAfter), F3(delta),
                F3(altBefore), F3(altAfter), guardArmed ? "armed" : "off", vesselSpawning,
                F3(calculatedGroundAlt), F3(sideMeters));
        }

        private static string F3(double v)
        {
            return double.IsNaN(v) || double.IsInfinity(v) ? "nan" : v.ToString("F3", ic);
        }
    }
}
