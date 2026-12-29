using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Draws the recorded lines and cables of the flight scene's ghosts (design:
    /// docs/parsek-flight-recorder-design.md section 4.17). It runs once a frame when every ghost stands
    /// where the picture is taken, because a cable ends on two of them. The far end is looked for among
    /// the ghosts that play the same moment of the same flight, then among the real ships; when it is not
    /// there, nothing is drawn. Visual only: no collider, no force, nothing saved.
    /// </summary>
    internal sealed class GhostCables
    {
        private const string Tag = "GhostCables";
        /// <summary>From here on a cable, 4 cm thick, is far less than a pixel wide.</summary>
        internal const float MaxDistanceMeters = 600f;
        /// <summary>Two ghosts are at the same moment of one flight when their clocks differ by no more.</summary>
        internal const double SameMomentSeconds = 1.0;
        private const float SearchAgainSeconds = 0.5f;
        private const int GroundPoints = 12;
        private const float GroundRayAboveMeters = 2f;
        private const int SceneryLayer = 15;
        private const string BackpackBone = "bn_jetpack01";
        private static readonly Vector3 BackpackOffset = new Vector3(0f, 0.049f, -0.09f);

        /// <summary>One cable of one ghost: its mesh and where its ends were found.</summary>
        private sealed class Drawn
        {
            internal GhostPlaybackState near;
            internal string key;
            internal CableMesh mesh;
            internal GameObject nearGhost;
            internal Transform nearPart, nearBone, farPart, farBone;
            internal GhostPlaybackState far;
            internal GameObject farGhost;
            internal Vessel farShip;
            internal float searchedAt = float.NegativeInfinity;
            /// <summary>The frame it was last drawn in, and the one its ghost last had it hanging in.</summary>
            internal int frame, hungFrame;
            internal bool logged;
            /// <summary>What draws a KAS link; not found again when it could not be built.</summary>
            internal KasLinkVisual link;
            internal bool linkBuilt;

            internal void Hide()
            {
                mesh.Hide();
                link?.Hide();
            }

            internal void Destroy()
            {
                mesh.Destroy();
                link?.Destroy();
            }
        }

        private readonly List<Drawn> drawn = new List<Drawn>();
        private readonly List<CableSample> hanging = new List<CableSample>();
        private readonly Vector3[] nodes = new Vector3[CableShape.MaxNodes];
        private readonly float[] clearance = new float[GroundPoints];
        private readonly KspTethersLook tethers = new KspTethersLook();
        private Dictionary<int, GhostPlaybackState> ghosts;
        private Dictionary<int, List<GhostPlaybackState>> moreGhosts;
        private int lastFrame = -1;
        private int failures;
        internal int CountForTesting => drawn.Count;
        private readonly Func<GameObject, uint, Transform> findPart;

        /// <param name="findPart">Finds a part of a ghost by its recorded persistentId; null when it has none.</param>
        internal GhostCables(Func<GameObject, uint, Transform> findPart) { this.findPart = findPart; }

        /// <param name="ghosts">The ghosts in play, by row.</param>
        /// <param name="moreGhosts">The further ghosts of the same rows, when launches of a loop overlap.</param>
        internal void Draw(Dictionary<int, GhostPlaybackState> ghosts, Dictionary<int, List<GhostPlaybackState>> moreGhosts,
            IReadOnlyList<Recording> rows, Camera camera, int frame)
        {
            if (frame == lastFrame || ghosts == null || moreGhosts == null || failures > 5) return;
            lastFrame = frame;
            this.ghosts = ghosts;
            this.moreGhosts = moreGhosts;
            try
            {
                if (!MapView.MapIsEnabled)
                {
                    foreach (KeyValuePair<int, GhostPlaybackState> kv in ghosts)
                        DrawOf(rows, kv.Key, kv.Value, camera, frame);
                    foreach (KeyValuePair<int, List<GhostPlaybackState>> kv in moreGhosts)
                        for (int i = 0; kv.Value != null && i < kv.Value.Count; i++)
                            DrawOf(rows, kv.Key, kv.Value[i], camera, frame);
                }
                for (int i = drawn.Count - 1; i >= 0; i--)
                {
                    if (drawn[i].frame == frame) continue;
                    drawn[i].Hide();
                    // One that hangs undrawn (no far end, too far away) keeps its place, and with it the time of its search.
                    if (frame == drawn[i].hungFrame || (drawn[i].nearGhost != null && frame - drawn[i].hungFrame < 600)) continue;
                    drawn[i].Destroy();
                    drawn.RemoveAt(i);
                }
                for (int i = 0; i < drawn.Count; i++)
                    if (drawn[i].frame == frame) drawn[i].link?.HideParked();
            }
            catch (Exception ex)
            {
                failures++;
                ParsekLog.Warn(Tag, $"Cables not drawn: {ex.GetType().Name}: {ex.Message}"
                    + (failures > 5 ? "; given up for this scene" : ""));
                if (failures > 5) Clear();
            }
        }

        internal void Clear()
        {
            for (int i = 0; i < drawn.Count; i++) drawn[i].Destroy();
            drawn.Clear();
            tethers.Destroy();
        }

        private void DrawOf(IReadOnlyList<Recording> rows, int index,
            GhostPlaybackState state, Camera camera, int frame)
        {
            if (!IsShown(state) || rows == null || index < 0 || index >= rows.Count) return;
            List<SegmentEvent> events = rows[index]?.SegmentEvents;
            if (events == null || events.Count == 0) return;
            if (!ReferenceEquals(state.cableSamplesSource, events) || state.cableSamplesSourceCount != events.Count)
            {
                state.cableSamples = CableTrack.Read(events, out int unreadable);
                state.cableSamplesSource = events;
                state.cableSamplesSourceCount = events.Count;
                if (unreadable > 0)
                    ParsekLog.Warn(Tag, $"rec={state.recordingId} {unreadable} cable event(s) unreadable; skipped");
            }
            if (state.cableSamples == null) return;

            CableTrack.Evaluate(state.cableSamples, state.drawnUT, hanging);
            for (int i = 0; i < hanging.Count; i++)
                DrawOne(rows, index, state, hanging[i], camera, frame);
        }

        private void DrawOne(IReadOnlyList<Recording> rows, int index,
            GhostPlaybackState state, CableSample sample, Camera camera, int frame)
        {
            Drawn d = Find(state, sample.key);
            d.hungFrame = frame;
            CableState cable = sample.state;
            if (d.nearGhost != state.ghost)
            {
                d.nearGhost = state.ghost;
                TakeEnd(state.ghost, cable.near, out d.nearPart, out d.nearBone);
                d.farPart = null;
            }
            if (!Stands(d.nearPart)) return;
            if (!FarEndStands(d, state) && !FindFarEnd(rows, index, state, cable, d)) return;

            if (cable.mod == CableTrack.Kas)
            {
                DrawKasLink(d, cable, state, camera, frame);
                return;
            }
            Place(cable.near, d.nearPart, d.nearBone, out Vector3 a, out Vector3 dirA);
            Place(cable.far, d.farPart, d.farBone, out Vector3 b, out Vector3 dirB);
            float distance = (b - a).magnitude;
            if (!IsInReach(a, b, distance, cable, camera)) return;

            var shape = new CableShapeInput
            {
                b = b - a, dirA = dirA, dirB = dirB, length = cable.length, time = state.drawnUT,
            };
            if (cable.hangs)
            {
                CelestialBody body = FlightGlobals.getMainBody(a);
                if (body != null) shape.down = ((Vector3)(body.position - (Vector3d)a)).normalized;
                shape.clearance = cable.length > distance && MeasureGround(a, b, shape.down, cable.length) ? clearance : null;
            }
            int count = CableShape.NodeCountFor(Math.Max(cable.length, distance));
            CableShape.Solve(shape, nodes, count);
            Transform upFrom = d.nearBone != null ? d.nearBone : d.nearPart;
            d.mesh.Show(a, nodes, count, dirA, dirB, upFrom.up, !cable.near.backpack, !cable.far.backpack, tethers.For(cable.line));
            Drew(d, cable.line ? "line" : "cable", cable, state, distance, frame);
        }

        private void DrawKasLink(Drawn d, CableState cable, GhostPlaybackState state, Camera camera, int frame)
        {
            KasNodePose near = KasNodePose.Of(cable.near, d.nearPart, d.nearBone), far = KasNodePose.Of(cable.far, d.farPart, d.farBone);
            float distance = (far.position - near.position).magnitude;
            if (!IsInReach(near.position, far.position, distance, cable, camera)) return;
            if (!d.linkBuilt)
            {
                d.linkBuilt = true;
                d.link = KasLinkVisual.Build(cable.look);
            }
            if (d.link == null) return;
            if (cable.lookIsFar) d.link.Show(d.farPart, d.farShip == null, far, near);
            else d.link.Show(d.nearPart, true, near, far);
            Drew(d, cable.look, cable, state, distance, frame);
        }

        private static bool IsInReach(Vector3 a, Vector3 b, float distance, CableState cable, Camera camera)
        {
            // Two ends this far apart are not the two the cable hung between.
            if (distance > cable.length * 2f + 10f) return false;
            return camera == null || (camera.transform.position - (a + b) * 0.5f).magnitude <= MaxDistanceMeters + distance;
        }

        private static void Drew(Drawn d, string kind, CableState cable, GhostPlaybackState state, float distance, int frame)
        {
            d.frame = frame;
            if (d.logged) return;
            d.logged = true;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Cable drawn: rec={0} cycle={1} ut={2:F2} kind={3} length={4:F2} apart={5:F2} hangs={6} far={7} key={8}",
                state.recordingId, state.loopCycleIndex, state.drawnUT, kind, cable.length, distance,
                cable.hangs, d.farShip != null ? "ship:" + d.farShip.persistentId.ToString(CultureInfo.InvariantCulture)
                    : "replay:" + d.far?.recordingId, d.key));
        }

        private Drawn Find(GhostPlaybackState state, string key)
        {
            for (int i = 0; i < drawn.Count; i++)
                if (ReferenceEquals(drawn[i].near, state) && string.Equals(drawn[i].key, key, StringComparison.Ordinal))
                    return drawn[i];
            var made = new Drawn { near = state, key = key, mesh = new CableMesh("Parsek_GhostCable") };
            drawn.Add(made);
            return made;
        }

        // ------------------------------------------------------------------ the ends

        private static bool IsShown(GhostPlaybackState state)
            => state?.ghost != null && state.ghost.activeInHierarchy && !state.anchorRetiredThisFrame;

        private static bool Stands(Transform part) => part != null && part.gameObject.activeInHierarchy;

        private static bool FarEndStands(Drawn d, GhostPlaybackState near)
        {
            if (!Stands(d.farPart)) return false;
            if (d.farShip != null) return d.farShip.loaded;
            return d.far != null && IsShown(d.far) && d.far.ghost == d.farGhost
                && Math.Abs(d.far.drawnUT - near.drawnUT) <= SameMomentSeconds;
        }

        private void TakeEnd(GameObject ghost, CableEnd end, out Transform part, out Transform bone)
        {
            part = findPart(ghost, end.partPid);
            bone = part != null && end.backpack ? GhostKerbalRig.FindBelow(part, BackpackBone) : null;
        }

        private static void Place(CableEnd end, Transform part, Transform bone, out Vector3 at, out Vector3 dir)
        {
            if (!end.backpack)
            {
                at = part.TransformPoint(end.pos);
                dir = part.TransformDirection(end.normal);
                dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : part.up;
            }
            else if (bone != null)
            {
                at = bone.TransformPoint(BackpackOffset);
                dir = bone.TransformDirection(BackpackOffset).normalized;
            }
            else
            {
                at = part.position + part.up * 0.2f - part.forward * 0.18f;
                dir = -part.forward;
            }
        }

        private bool FindFarEnd(IReadOnlyList<Recording> rows, int index,
            GhostPlaybackState near, CableState cable, Drawn d)
        {
            float now = Time.realtimeSinceStartup;
            if (now - d.searchedAt < SearchAgainSeconds) return false;
            d.searchedAt = now;
            d.farPart = d.farBone = null;
            d.far = null;
            d.farShip = null;

            int best = 0;
            foreach (KeyValuePair<int, GhostPlaybackState> kv in ghosts)
                TryGhost(rows, index, kv.Key, near, kv.Value, cable, d, ref best);
            foreach (KeyValuePair<int, List<GhostPlaybackState>> kv in moreGhosts)
                for (int i = 0; kv.Value != null && i < kv.Value.Count; i++)
                    TryGhost(rows, index, kv.Key, near, kv.Value[i], cable, d, ref best);
            if (best > 1 || TryRealShip(cable, d) || best == 1)
            {
                // Found: a loss of it is searched for at once.
                d.searchedAt = float.NegativeInfinity;
                return true;
            }
            ParsekLog.VerboseRateLimited(Tag, "far-end-" + near.recordingId,
                $"Cable not drawn: rec={near.recordingId} no far end in play, part={cable.far.partPid} ship={cable.farShipPid} guid={cable.farShipGuid ?? "?"}", 30.0);
            return false;
        }

        private void TryGhost(IReadOnlyList<Recording> rows, int nearIndex, int index, GhostPlaybackState near,
            GhostPlaybackState state, CableState cable, Drawn d, ref int best)
        {
            if (!IsShown(state) || index < 0 || index >= rows.Count) return;
            int rank = FarEndRank(rows[nearIndex], near.drawnUT, rows[index], state.drawnUT, cable.farShipGuid);
            // The near ship itself, under another launch guid than recorded: only when no other ship has the part.
            if (rank == 2 && ReferenceEquals(state, near)) rank = 1;
            if (rank <= best) return;
            TakeEnd(state.ghost, cable.far, out Transform part, out Transform bone);
            if (!Stands(part)) return;
            best = rank;
            d.far = state;
            d.farGhost = state.ghost;
            d.farPart = part;
            d.farBone = bone;
        }

        /// <summary>
        /// How well a ghost fits as the far ship of a cable, before its parts are looked at: 0 not at all,
        /// 3 the ship of that launch, 2 another ship of the same flight (the ship's guid changes when two
        /// dock). Both must play the same moment, on the same ship number of a looped flight. Pure.
        /// </summary>
        internal static int FarEndRank(Recording near, double nearUT, Recording far, double farUT, string farShipGuid)
        {
            if (near == null || far == null || !(Math.Abs(nearUT - farUT) <= SameMomentSeconds)) return 0;
            if (ShipRowId.ShipOf(near.RecordingId) != ShipRowId.ShipOf(far.RecordingId)) return 0;
            if (VesselLaunchIdentity.GuidsPositivelySameIdentity(far.RecordedVesselGuid, farShipGuid)) return 3;
            return !string.IsNullOrEmpty(near.TreeId) && near.TreeId == far.TreeId ? 2 : 0;
        }

        /// <summary>The far ship may be a real one: a station that was there before the flight, or one Parsek put back.</summary>
        private static bool TryRealShip(CableState cable, Drawn d)
        {
            if (string.IsNullOrEmpty(cable.farShipGuid)) return false;
            List<Vessel> ships = FlightGlobals.VesselsLoaded;
            for (int i = 0; ships != null && i < ships.Count; i++)
            {
                Vessel ship = ships[i];
                if (ship == null || ship.parts == null || VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(
                        VesselLaunchIdentity.LaunchGuidToText(ship.id), cable.farShipGuid)) continue;
                Part part = PartOf(ship, cable.far.partPid);
                if (part == null) continue;
                d.far = null;
                d.farShip = ship;
                d.farPart = part.transform;
                d.farBone = cable.far.backpack ? GhostKerbalRig.FindBelow(part.transform, BackpackBone) : null;
                return true;
            }
            return false;
        }

        private static Part PartOf(Vessel ship, uint recordedPid)
        {
            List<uint> same = SpawnIdentityMap.SamePartPids(recordedPid);
            for (int i = 0; i < ship.parts.Count; i++)
            {
                Part part = ship.parts[i];
                if (part != null && (part.persistentId == recordedPid || (same != null && same.Contains(part.persistentId))))
                    return part;
            }
            return null;
        }

        // ------------------------------------------------------------------ the ground

        /// <summary>Measures how far down the ground is along the straight line between the ends. False when there is none near.</summary>
        private bool MeasureGround(Vector3 a, Vector3 b, Vector3 down, float length)
        {
            bool any = false;
            float reach = GroundRayAboveMeters + length;
            for (int i = 0; i < GroundPoints; i++)
            {
                Vector3 from = Vector3.Lerp(a, b, i / (float)(GroundPoints - 1)) - down * GroundRayAboveMeters;
                bool hit = Physics.Raycast(from, down, out RaycastHit ground, reach, 1 << SceneryLayer, QueryTriggerInteraction.Ignore);
                clearance[i] = hit ? ground.distance - GroundRayAboveMeters - 0.03f : float.PositiveInfinity;
                any |= hit;
            }
            return any;
        }
    }
}
