using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A real ship in the world now, as the ship-on-ship rule reads it. Its place is its root part's,
    /// whichever it is read from: stock takes a landed Vessel's latitude, longitude and altitude from
    /// <c>vesselTransform</c> while it is off rails and holds them otherwise, and a ProtoVessel copies
    /// them. The note reads the same fields (<see cref="StandingShipCapture"/>).
    /// </summary>
    internal sealed class StandingShipView
    {
        internal uint persistentId;
        internal string guid;
        internal string body;
        internal double latitude;
        internal double longitude;
        internal double altitude;
        internal Quaternion rotation;
        /// <summary>The saved node of the module a pose names, by its part's place, that part's name, the
        /// module's name and its number on the part; null when the ship has no such module there.</summary>
        internal Func<StandingPartPose, ConfigNode> readModule;
    }

    /// <summary>
    /// The live half of the ship-on-ship rule (todo SHIP-STANDING-ON-A-SHIP-MOVED-OFF): at the end of
    /// a recording, which real ships the recorded one touches and which stand near; at its spawn,
    /// where the real ships stand. The decision is
    /// <see cref="CoexistingTreeSiblingSpawn.ClassifyStoodOnShip"/>.
    /// </summary>
    internal static class StandingShipCapture
    {
        private const string Tag = "SpawnCollision";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Two colliders this near to each other touch: a ship at rest leaves a gap of a
        /// few centimetres, and a wheel's collider ends short of its tyre.</summary>
        internal const float TouchMeters = 0.25f;

        /// <summary>What a part reaches from its own origin, for the size of a ship here.</summary>
        private const float PartReachMeters = 5f;

        /// <summary>
        /// The notes for the end of <paramref name="vessel"/>'s recording: null unless it is loaded,
        /// stands or floats, is no kerbal and no placed part, and touches another such ship. The
        /// colliders are asked, not <c>Part.currentCollisions</c>: that list is filled by physics
        /// contacts, and a packed ship gets none.
        /// </summary>
        internal static List<StandingShipNote> Capture(Vessel vessel)
        {
            if (ReferenceEquals(vessel, null) || !vessel.loaded || vessel.parts == null || !IsStandingShip(vessel))
                return null;

            Dictionary<Vessel, HashSet<Part>> touched = FindTouchedParts(vessel);
            if (touched.Count == 0)
            {
                ParsekLog.Verbose(Tag, "Ships at the end: '" + vessel.vesselName + "' touches no other ship");
                return null;
            }

            var notes = new List<StandingShipNote>();
            foreach (KeyValuePair<Vessel, HashSet<Part>> t in touched)
                notes.Add(BuildNote(t.Key, t.Value));
            int near = 0;
            float reach = ReachOf(vessel);
            foreach (Vessel other in FlightGlobals.Vessels)
            {
                if (other == null || other == vessel || touched.ContainsKey(other) || !other.loaded
                    || other.mainBody != vessel.mainBody || !IsStandingShip(other, wreckageToo: true))
                    continue;
                // The widest range either spawn check has (the de-overlap's separation, or the two
                // ships' size), so no ship that stood here is taken for one that came later.
                double range = Math.Max(SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters,
                    reach + ReachOf(other) + 2.0 * SpawnCollisionDetector.LandedFootprintMarginMeters);
                if (Vector3.Distance(other.transform.position, vessel.transform.position) > range) continue;
                notes.Add(BuildNote(other, null));
                near++;
            }
            ParsekLog.Info(Tag, string.Format(IC,
                "Ships at the end: '{0}' stands on or against {1} ship(s), {2} more near: {3}",
                vessel.vesselName, touched.Count, near, Describe(notes)));
            return notes;
        }

        internal static string Describe(IList<StandingShipNote> notes)
        {
            var parts = new List<string>();
            for (int i = 0; notes != null && i < notes.Count; i++)
                parts.Add(string.Format(IC, "guid={0} pid={1} touching={2} movingModules={3}",
                    notes[i].guid, notes[i].persistentId, notes[i].touching, notes[i].pose.Count));
            return string.Join("; ", parts.ToArray());
        }

        // The blockers of the spawn checks, less kerbals and the parts stock anchors to the ground. Of the
        // other ships wreckage counts too: it is an obstacle for a surface return.
        private static bool IsStandingShip(Vessel v, bool wreckageToo = false)
            => v.LandedOrSplashed && !v.isEVA && v.mainBody != null
                && v.vesselType != VesselType.DeployedScienceController
                && v.vesselType != VesselType.DeployedSciencePart
                && v.vesselType != VesselType.DeployedGroundPart
                && !SpawnCollisionDetector.ShouldSkipVesselType(v.vesselType, surfaceReturn: wreckageToo)
                && !GhostMapPresence.IsGhostOrDroneVessel(v.persistentId);

        private static float ReachOf(Vessel v)
        {
            float reach = 0f;
            foreach (Part p in v.parts)
                if (p != null)
                    reach = Mathf.Max(reach, Vector3.Distance(p.transform.position, v.transform.position));
            return reach + PartReachMeters;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Dictionary<Vessel, HashSet<Part>> FindTouchedParts(Vessel vessel)
        {
            var touched = new Dictionary<Vessel, HashSet<Part>>();
            var asked = new HashSet<Collider>();
            Physics.SyncTransforms();
            foreach (Part part in vessel.parts)
            {
                if (part == null) continue;
                foreach (Collider own in part.GetComponentsInChildren<Collider>())
                {
                    if (!own.enabled || own.isTrigger || !asked.Add(own)) continue;
                    Bounds box = own.bounds;
                    Collider[] hits = Physics.OverlapBox(box.center,
                        box.extents + TouchMeters * Vector3.one, Quaternion.identity,
                        LayerUtil.DefaultEquivalent, QueryTriggerInteraction.Ignore);
                    foreach (Collider hit in hits)
                    {
                        Part other = hit != null ? FlightGlobals.GetPartUpwardsCached(hit.gameObject) : null;
                        Vessel ship = other != null ? other.vessel : null;
                        if (ship == null || ship == vessel || !ship.loaded || !IsStandingShip(ship, wreckageToo: true)
                            || (touched.TryGetValue(ship, out HashSet<Part> known) && known.Contains(other))
                            || !Near(own, hit))
                            continue;
                        if (known == null) touched[ship] = known = new HashSet<Part>();
                        known.Add(other);
                    }
                }
            }
            return touched;
        }

        /// <summary>
        /// Whether two colliders lie within <see cref="TouchMeters"/>. The box around a slanted wing
        /// also holds a ship parked beside it, so the shapes themselves are asked: the nearest point
        /// of one to the other, back and forth, which closes in on the gap between two convex shapes.
        /// Unity answers that for convex shapes only; for the rest (a wheel) the box is the answer.
        /// </summary>
        private static bool Near(Collider a, Collider b)
        {
            if (!HasNearestPoint(a) || !HasNearestPoint(b)) return true;
            Vector3 onA = a.bounds.center;
            Vector3 onB = b.ClosestPoint(onA);
            for (int i = 0; i < 16; i++)
            {
                onA = a.ClosestPoint(onB);
                if ((onA - onB).sqrMagnitude <= TouchMeters * TouchMeters) return true;
                onB = b.ClosestPoint(onA);
            }
            return (onA - onB).sqrMagnitude <= TouchMeters * TouchMeters;
        }

        private static bool HasNearestPoint(Collider c)
            => c is BoxCollider || c is SphereCollider || c is CapsuleCollider || (c is MeshCollider mesh && mesh.convex);

        private static StandingShipNote BuildNote(Vessel ship, HashSet<Part> touchedParts)
        {
            var note = new StandingShipNote
            {
                guid = ship.id.ToString("N", IC),
                persistentId = ship.persistentId,
                body = ship.mainBody.name,
                latitude = ship.latitude,
                longitude = ship.longitude,
                altitude = ship.altitude,
                rotation = ship.srfRelRotation,
                touching = touchedParts != null,
            };
            var under = new HashSet<Part>();
            if (touchedParts != null)
                foreach (Part touchedPart in touchedParts)
                    for (Part p = touchedPart; p != null && under.Add(p); p = p.parent) { }
            for (int i = 0; under.Count > 0 && i < ship.parts.Count; i++)
                if (under.Contains(ship.parts[i]))
                    AddPose(note.pose, i, ship.parts[i]);
            return note;
        }

        private static void AddPose(List<StandingPartPose> pose, int partIndex, Part part)
        {
            var names = new List<string>(part.Modules.Count);
            foreach (PartModule m in part.Modules) names.Add(m.ClassName);
            for (int i = 0; i < names.Count; i++)
            {
                List<string> keys = StandingShipPose.KeysOf(part.Modules[i], names[i], names);
                if (keys == null) continue;
                var entry = new StandingPartPose
                {
                    partIndex = partIndex,
                    partName = part.partInfo?.name,
                    moduleName = names[i],
                    nth = names.GetRange(0, i).FindAll(n => n == names[i]).Count,
                };
                ConfigNode saved = SaveModule(part.Modules[i]);
                foreach (string key in keys)
                    entry.values.Add(new KeyValuePair<string, string>(
                        key, saved?.GetValue(key) ?? StandingShipPose.Unreadable));
                pose.Add(entry);
            }
        }

        // What stock does for every module at each save.
        private static ConfigNode SaveModule(PartModule module)
        {
            var node = new ConfigNode("MODULE");
            try
            {
                module.Save(node);
                return node;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "standing-ship-module-save-" + module.ClassName,
                    $"Ships at the end: {module.ClassName} did not save ({ex.GetType().Name}: {ex.Message})");
                return null;
            }
        }

        /// <summary>Test seam for <see cref="ReadWorld"/>, which needs the running game.</summary>
        internal static Func<List<StandingShipView>> WorldForTesting;

        /// <summary>Every ship of the world now, unloaded ones from their save; empty when KSP is not running.</summary>
        internal static List<StandingShipView> ReadWorld()
        {
            if (WorldForTesting != null) return WorldForTesting();
            var views = new List<StandingShipView>();
            try
            {
                ReadWorldCore(views);
            }
            catch (Exception ex)
            {
                if (!VesselSpawner.IsHeadlessKspAccessFailure(ex)) throw;
            }
            return views;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadWorldCore(List<StandingShipView> views)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; FlightGlobals.Vessels != null && i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (v == null || !v.LandedOrSplashed || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)) continue;
                if (!v.loaded && v.protoVessel != null)
                {
                    AddProto(views, seen, v.protoVessel, v.mainBody, v);
                    continue;
                }
                string guid = v.id.ToString("N", IC);
                if (v.mainBody == null || !seen.Add(guid)) continue;
                views.Add(new StandingShipView
                {
                    persistentId = v.persistentId, guid = guid, body = v.mainBody.name,
                    latitude = v.latitude, longitude = v.longitude, altitude = v.altitude,
                    rotation = v.srfRelRotation,
                    readModule = pose => LiveModule(v, pose),
                });
            }
            List<ProtoVessel> protos = HighLogic.CurrentGame?.flightState?.protoVessels;
            for (int i = 0; protos != null && i < protos.Count; i++)
            {
                ProtoVessel pv = protos[i];
                if (pv == null || pv.orbitSnapShot == null || !(pv.landed || pv.splashed)
                    || GhostMapPresence.IsGhostOrDroneVessel(pv.persistentId)) continue;
                int bodyIndex = pv.orbitSnapShot.ReferenceBodyIndex;
                if (bodyIndex >= 0 && bodyIndex < FlightGlobals.Bodies.Count)
                    AddProto(views, seen, pv, FlightGlobals.Bodies[bodyIndex]);
            }
        }

        private static void AddProto(
            List<StandingShipView> views, HashSet<string> seen, ProtoVessel pv, CelestialBody body, Vessel unloaded = null)
        {
            string guid = VesselLaunchIdentity.ReadLaunchGuid(pv);
            if (guid == null || body == null || !seen.Add(guid)) return;
            views.Add(new StandingShipView
            {
                persistentId = pv.persistentId, guid = guid, body = body.name,
                // The Vessel's own place first: a mod that drives unloaded rovers writes that one.
                latitude = unloaded != null ? unloaded.latitude : pv.latitude,
                longitude = unloaded != null ? unloaded.longitude : pv.longitude,
                altitude = unloaded != null ? unloaded.altitude : pv.altitude,
                rotation = unloaded != null ? unloaded.srfRelRotation : pv.rotation,
                readModule = pose => SavedModule(pv, pose),
            });
        }

        private static ConfigNode LiveModule(Vessel v, StandingPartPose pose)
        {
            if (v.parts == null || pose.partIndex < 0 || pose.partIndex >= v.parts.Count) return null;
            Part part = v.parts[pose.partIndex];
            if (part == null || part.partInfo?.name != pose.partName) return null;
            int nth = 0;
            foreach (PartModule m in part.Modules)
                if (m.ClassName == pose.moduleName && nth++ == pose.nth)
                    return SaveModule(m);
            return null;
        }

        private static ConfigNode SavedModule(ProtoVessel pv, StandingPartPose pose)
        {
            if (pv.protoPartSnapshots == null || pose.partIndex < 0 || pose.partIndex >= pv.protoPartSnapshots.Count)
                return null;
            ProtoPartSnapshot part = pv.protoPartSnapshots[pose.partIndex];
            if (part?.modules == null || part.partName != pose.partName) return null;
            int nth = 0;
            foreach (ProtoPartModuleSnapshot m in part.modules)
                if (m.moduleName == pose.moduleName && nth++ == pose.nth)
                    return m.moduleValues;
            return null;
        }
    }
}
