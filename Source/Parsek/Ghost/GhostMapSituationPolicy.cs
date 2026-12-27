using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// Owns the situation of a ghost map vessel so a ghost never announces one.
    ///
    /// A ghost map vessel is a real, Owned KSP <see cref="Vessel"/>. Stock recomputes every
    /// vessel's situation in the private <c>Vessel.updateSituation</c> (from
    /// <c>Vessel.LateUpdate</c>, <c>Vessel.Load</c> and <c>UpdateLandedSplashed</c>; decompiled
    /// KSP 1.12.5, the only <c>onVesselSituationChange.Fire</c> in Assembly-CSharp) and fires
    /// <c>GameEvents.onVesselSituationChange</c> whenever the result differs from the private
    /// <c>lastSituation</c>. The stock progress nodes (<c>CelestialBodyOrbit</c>,
    /// <c>CelestialBodySuborbit</c>, <c>CelestialBodyFlight</c>, <c>ReachSpace</c>,
    /// <c>CelestialBodyLanding</c>, <c>CelestialBodySplashdown</c>, <c>CelestialBodyReturn</c>)
    /// judge that event for ANY Owned vessel, and <c>CelestialBodyOrbit</c> fires
    /// <c>VesselSituation.onOrbit</c>, which completes the <c>EnterOrbit</c> contract goal.
    /// <c>ProtoVessel.Load</c> does not seed <c>lastSituation</c>, so a freshly built ghost would
    /// announce (none) -> ORBITING on its first LateUpdate and pay the orbit milestone.
    ///
    /// The Harmony prefix <c>Parsek.Patches.GhostMapSituationPatch</c> routes a ghost here
    /// instead of the stock body: the situation comes from the ghost's orbit alone (never a
    /// surface situation) and is written to BOTH <c>situation</c> and <c>lastSituation</c>, so
    /// the event never fires. The far-watch camera drone is not routed here: it is
    /// <c>DiscoveryLevels.None</c>, which every Owned-gated node above skips, and the ungated
    /// listeners are its own career fences (design-far-watch.md 10.1 / 10.2).
    /// </summary>
    internal static class GhostMapSituationPolicy
    {
        internal const string Tag = "GhostMapSituation";

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>
        /// The situation of a ghost map vessel, from its orbit only. Mirrors stock
        /// <c>updateSituation</c>'s airborne branches (FLYING inside an atmosphere; ESCAPING for an
        /// open orbit or one whose apoapsis leaves the SOI, NaN included; SUB_ORBITAL when the
        /// periapsis is below the atmosphere top, or below the surface on an airless body;
        /// ORBITING otherwise) and never answers LANDED, SPLASHED or PRELAUNCH.
        /// </summary>
        internal static Vessel.Situations Resolve(
            bool insideAtmosphere,
            double eccentricity,
            double apoapsisRadius,
            double sphereOfInfluence,
            double periapsisAltitude,
            bool bodyHasAtmosphere,
            double atmosphereDepth)
        {
            if (insideAtmosphere)
                return Vessel.Situations.FLYING;
            if (!(eccentricity < 1.0) || !(apoapsisRadius < sphereOfInfluence))
                return Vessel.Situations.ESCAPING;
            double floor = bodyHasAtmosphere ? atmosphereDepth : 0.0;
            return periapsisAltitude < floor
                ? Vessel.Situations.SUB_ORBITAL
                : Vessel.Situations.ORBITING;
        }

        /// <summary>
        /// PURE: the situation on a conic given by its two shape elements: the one a ghost flies
        /// while the placement pass holds its line off and its vessel carries another orbit
        /// (<see cref="GhostIconPlacement.PathBody"/>).
        /// </summary>
        internal static Vessel.Situations ResolveOnConic(
            bool insideAtmosphere, double semiMajorAxis, double eccentricity,
            double sphereOfInfluence, double bodyRadius, bool bodyHasAtmosphere, double atmosphereDepth)
        {
            return Resolve(insideAtmosphere, eccentricity,
                semiMajorAxis * (1.0 + eccentricity), sphereOfInfluence,
                semiMajorAxis * (1.0 - eccentricity) - bodyRadius, bodyHasAtmosphere, atmosphereDepth);
        }

        /// <summary>The situations a ghost must never hold or announce.</summary>
        internal static bool IsSurfaceSituation(Vessel.Situations s)
        {
            return s == Vessel.Situations.LANDED
                || s == Vessel.Situations.SPLASHED
                || s == Vessel.Situations.PRELAUNCH;
        }

        /// <summary>
        /// Writes <paramref name="resolved"/> to both the situation and the last-announced
        /// situation, so stock sees no change to announce. Logs once per ghost and situation
        /// (<c>VerboseOnChange</c>) and warns, rate-limited, when the ghost arrived holding a
        /// surface situation, a Landed / Splashed flag or a landedAt.
        /// Returns the situation written.
        /// </summary>
        internal static Vessel.Situations Apply(
            uint persistentId,
            string vesselName,
            Vessel.Situations previous,
            Vessel.Situations resolved,
            bool landed,
            bool splashed,
            string landedAt,
            string site,
            ref Vessel.Situations situation,
            ref Vessel.Situations lastSituation)
        {
            if (IsSurfaceSituation(resolved))
                resolved = Vessel.Situations.SUB_ORBITAL;

            // Runs from every ghost's LateUpdate: format the log line only on a frame that
            // actually writes a new value, so a stable ghost allocates nothing here.
            bool changed = situation != resolved || lastSituation != resolved;
            situation = resolved;
            lastSituation = resolved;

            string name = vesselName ?? "(null)";
            string siteText = site ?? "?";
            if (changed)
            {
                ParsekLog.VerboseOnChange(Tag,
                    identity: "ghost-situation|" + persistentId.ToString(ic),
                    stateKey: resolved.ToString(),
                    message: string.Format(ic,
                        "Ghost map vessel situation owned: pid={0} vessel='{1}' situation={2} previous={3} site={4} (situation and lastSituation written together, no onVesselSituationChange)",
                        persistentId, name, resolved, previous, siteText));
            }

            if (landed || splashed || !string.IsNullOrEmpty(landedAt) || IsSurfaceSituation(previous))
            {
                ParsekLog.WarnRateLimited(Tag, "ghost-surface|" + persistentId.ToString(ic),
                    string.Format(ic,
                        "Ghost map vessel seen with a surface state: pid={0} vessel='{1}' previous={2} landed={3} splashed={4} landedAt='{5}' site={6}; situation kept {7}",
                        persistentId, name, previous, landed, splashed, landedAt ?? "", siteText, resolved),
                    30.0);
            }
            return resolved;
        }

        /// <summary>
        /// The prefix body: owns the situation of a ghost map vessel. Returns false (run stock)
        /// when <paramref name="isGhostMapVessel"/> is false or there is no vessel. Never throws
        /// into the stock caller: on a failed read the current situation is kept and only
        /// <paramref name="lastSituation"/> is aligned to it, which still announces nothing.
        /// The ghost decision is the caller's (<c>GhostMapSituationPatch.ShouldOwnSituation</c>,
        /// or the ghost builder itself), so this type names no ghost store.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryOwnSituation(Vessel v, bool isGhostMapVessel,
            ref Vessel.Situations lastSituation, string site)
        {
            return TryOwnSituationCore(v, isGhostMapVessel, ref lastSituation, site, atCreate: false);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryOwnSituationCore(Vessel v, bool isGhostMapVessel,
            ref Vessel.Situations lastSituation, string site, bool atCreate)
        {
            if ((object)v == null || !isGhostMapVessel)
                return false;
            try
            {
                Vessel.Situations resolved = ResolveForVessel(v, atCreate);
                Apply(v.persistentId, v.vesselName, v.situation, resolved,
                    v.Landed, v.Splashed, v.landedAt, site,
                    ref v.situation, ref lastSituation);
            }
            catch (Exception ex)
            {
                lastSituation = v.situation;
                ParsekLog.WarnRateLimited(Tag, "ghost-situation-error|" + v.persistentId.ToString(ic),
                    string.Format(ic,
                        "Ghost map vessel situation read failed: pid={0} site={1}: {2}; situation kept {3}, nothing announced",
                        v.persistentId, site ?? "?", ex.Message, v.situation),
                    30.0);
            }
            return true;
        }

        /// <summary>
        /// Seeds a freshly loaded ghost map vessel's situation and last-announced situation from
        /// its orbit, so its first stock update has no change to announce even if the prefix
        /// failed to apply. Called only by the ghost builder, for a vessel it just made.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SeedOnCreate(Vessel v, string logContext)
        {
            if ((object)v == null)
                return;
            AccessTools.FieldRef<Vessel, Vessel.Situations> lastRef = LastSituationField.Ref;
            if (lastRef == null)
            {
                ParsekLog.Warn(Tag, string.Format(ic,
                    "Ghost map vessel situation not seeded: Vessel.lastSituation not found pid={0} for {1}",
                    v.persistentId, logContext ?? "?"));
                return;
            }
            TryOwnSituationCore(v, true, ref lastRef(v), "create " + (logContext ?? "?"), atCreate: true);
        }

        /// <summary>Reads the ghost's orbit and body and resolves its situation.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vessel.Situations ResolveForVessel(Vessel v, bool atCreate)
        {
            Orbit orbit = v.orbitDriver != null ? v.orbitDriver.orbit : null;
            CelestialBody body = orbit != null ? orbit.referenceBody : null;
            if (orbit == null || body == null)
                return IsSurfaceSituation(v.situation) ? Vessel.Situations.SUB_ORBITAL : v.situation;
            // Per frame (map icons step 6): the placement pass's pose answers, by its own body and
            // altitude, when it placed the ghost this frame or the one before; otherwise the
            // orbit's own altitude at the current UT does. Never staticPressurekPa: stock measures
            // it at the vessel's transform, which for a ghost is wherever its icon was last put
            // (a ghost made near a vessel in an atmosphere read FLYING for one frame).
            bool havePose = false;
            bool poseBodyHasAtmosphere = false;
            double poseAltitude = double.NaN;
            double poseAtmosphereDepth = 0.0;
            CelestialBody pathBody = null;
            double pathSma = double.NaN;
            double pathEcc = double.NaN;
            if (!atCreate
                && GhostIconPlacement.TryGetLatest(v.persistentId, out GhostIconPlacement placement)
                && placement.HasPose && (object)placement.Body != null
                && GhostIconPlacement.IsFreshForDrive(placement.Frame, UnityEngine.Time.frameCount))
            {
                havePose = true;
                poseBodyHasAtmosphere = placement.Body.atmosphere;
                poseAltitude = placement.Altitude;
                poseAtmosphereDepth = placement.Body.atmosphereDepth;
                pathBody = placement.PathBody;
                pathSma = placement.PathSemiMajorAxis;
                pathEcc = placement.PathEccentricity;
            }
            bool insideAtmosphere = GhostIconPlacement.ResolveInsideAtmosphere(
                havePose, poseBodyHasAtmosphere, poseAltitude, poseAtmosphereDepth,
                havePose ? false : IsInsideAtmosphereByOrbit(orbit, body));
            // Held off its line, the ghost still flies the conic put aside: its vessel's orbit is the
            // carrier of the pose, or that conic, by who wrote it last.
            if ((object)pathBody != null)
                return ResolveOnConic(insideAtmosphere, pathSma, pathEcc, pathBody.sphereOfInfluence,
                    pathBody.Radius, pathBody.atmosphere, pathBody.atmosphereDepth);
            return Resolve(insideAtmosphere, orbit.eccentricity, orbit.ApR,
                body.sphereOfInfluence, orbit.PeA, body.atmosphere, body.atmosphereDepth);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsInsideAtmosphereByOrbit(Orbit orbit, CelestialBody body)
        {
            if (!body.atmosphere)
                return false;
            double radius = orbit.getRelativePositionAtUT(Planetarium.GetUniversalTime()).magnitude;
            double altitude = radius - body.Radius;
            return !double.IsNaN(altitude) && altitude < body.atmosphereDepth;
        }

        /// <summary>
        /// The private <c>Vessel.lastSituation</c>, resolved on first use only (a nested holder,
        /// so a headless caller of the pure members never builds it).
        /// </summary>
        private static class LastSituationField
        {
            internal static readonly AccessTools.FieldRef<Vessel, Vessel.Situations> Ref = ResolveRef();

            private static AccessTools.FieldRef<Vessel, Vessel.Situations> ResolveRef()
            {
                try
                {
                    return AccessTools.FieldRefAccess<Vessel, Vessel.Situations>("lastSituation");
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, "Vessel.lastSituation field ref failed: " + ex.Message);
                    return null;
                }
            }
        }
    }
}
