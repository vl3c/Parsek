using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Writes what the flight scene really did with every ghost of the followed trees: where the mesh stands, whether it is
    /// there and drawn, the recorded time it was placed for, its map icon, the watch and the camera
    /// (docs/dev/design-autotest-autorun-hooks.md, "Ghost samples"). An automation hook: without
    /// <see cref="GhostSampleLog.EnvVarName"/> at the start of a flight scene <see cref="Create"/> answers null and nothing of
    /// it runs. It only reads; what is right or wrong is decided offline (harness/tools/compare_ghost_samples.py).
    /// </summary>
    internal sealed class GhostSampler
    {
        private const string Tag = "GhostSamples";
        private const double NearVesselMeters = 2500.0;
        private const float TreeCheckSeconds = 2.0f;

        private readonly GhostSampleLog log;
        private readonly List<string> lines = new List<string>();
        private readonly Dictionary<string, string> treeLines = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> treesSeen = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<Renderer> renderers = new List<Renderer>();
        private float nextStep = float.NegativeInfinity, nextTreeCheck = float.NegativeInfinity;
        private string path;
        private long bytes;
        private bool begun, off;

        private GhostSampler(GhostSampleLog log) => this.log = log;

        /// <summary>The sampler of one flight scene, null when none was asked for.</summary>
        internal static GhostSampler Create() => For(Environment.GetEnvironmentVariable(GhostSampleLog.EnvVarName));

        internal static GhostSampler For(string value)
        {
            GhostSampleLog log = GhostSampleLog.For(value);
            return log == null ? null : new GhostSampler(log);
        }

        /// <summary>Reads this frame's ghosts. Called once a frame, after the last write of a ghost's place and of the watch
        /// camera.</summary>
        internal void Sample(ParsekFlight flight)
        {
            if (off)
                return;
            try
            {
                SampleCore(flight);
            }
            catch (Exception e)
            {
                // A measuring tool must not cost the flight a frame of its own work twice.
                off = true;
                ParsekLog.Warn(Tag, "stopped: " + e.GetType().Name + ": " + e.Message);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SampleCore(ParsekFlight flight)
        {
            if (flight == null || flight.Engine == null)
                return;
            float now = Time.realtimeSinceStartup;
            bool regular = now >= nextStep;
            int frame = Time.frameCount;
            double ut = Planetarium.GetUniversalTime();
            IReadOnlyList<Recording> rows = PlaybackRows.All;
            lines.Clear();
            foreach (KeyValuePair<int, GhostPlaybackState> kv in flight.Engine.ghostStates)
                Take(rows, kv.Key, kv.Value, frame, ut, regular);
            foreach (KeyValuePair<int, List<GhostPlaybackState>> kv in flight.Engine.overlapGhosts)
                for (int i = 0; kv.Value != null && i < kv.Value.Count; i++)
                    Take(rows, kv.Key, kv.Value[i], frame, ut, regular);
            List<DrawnGhostSample> gone = log.Gone(frame);
            for (int i = 0; gone != null && i < gone.Count; i++)
                lines.Add(GhostSampleLog.GhostLine(gone[i], "gone"));
            if (regular)
                nextStep = now + GhostSampleLog.StepSeconds;
            // Before the first ghost of a followed tree there is nothing to say; from then on a frame without a ghost says
            // that there is none.
            if (lines.Count == 0 && !(regular && treesSeen.Count > 0))
                return;
            var write = new List<string>();
            if (!begun)
                Begin(write, ut);
            if (now >= nextTreeCheck)
            {
                nextTreeCheck = now + TreeCheckSeconds;
                Trees(write, ut);
            }
            write.Add(FrameLine(flight, rows, frame, now, ut, regular));
            write.AddRange(lines);
            Append(write);
        }

        private void Take(IReadOnlyList<Recording> rows, int index, GhostPlaybackState state, int frame, double ut, bool regular)
        {
            if (state == null || index < 0 || index >= rows.Count || rows[index] == null || !log.Follows(rows[index].TreeId))
                return;
            DrawnGhostSample s = Read(rows[index], index, state, frame, ut);
            string why = log.Take(s, regular, out DrawnGhostSample? before);
            if (why == null)
                return;
            if (before.HasValue)
                lines.Add(GhostSampleLog.GhostLine(before.Value, "before"));
            // The costly half, only for a frame that is written.
            ReadMesh(ref s, state);
            ReadIcon(ref s, index, state, frame);
            lines.Add(GhostSampleLog.GhostLine(s, why));
            if (treesSeen.Add(s.TreeId ?? string.Empty))
                nextTreeCheck = float.NegativeInfinity;
        }

        private static DrawnGhostSample Read(Recording row, int index, GhostPlaybackState state, int frame, double ut)
        {
            var s = new DrawnGhostSample
            {
                Frame = frame, LiveUT = ut, RowId = row.RecordingId, RecordingId = ShipRowId.Recorded(row.RecordingId), TreeId = row.TreeId,
                Cycle = state.loopCycleIndex, VisibleParts = -1, NearMeters = double.NaN, IconMeters = double.NaN,
                // The placement's own clock: the live time less the replay offset it was drawn with.
                DrawnUT = state.loopTurnBackBodies != null ? state.loopTurnBackLiveUT - state.loopReplayOffsetSeconds : ut,
                Built = state.ghost != null, Active = state.ghost != null && state.ghost.activeInHierarchy,
                Hidden = HiddenBy(state),
            };
            if (state.ghost == null)
                return s;
            CelestialBody body = string.IsNullOrEmpty(state.lastInterpolatedBodyName) ? null : FlightGlobals.GetBodyByName(state.lastInterpolatedBodyName);
            if (body == null)
                return s;
            Vector3d at = state.ghost.transform.position;
            s.Body = body.bodyName;
            s.BodyRadius = body.Radius;
            s.OriginMeters = at.magnitude;
            body.GetLatLonAlt(at, out s.Latitude, out s.Longitude, out s.Altitude);
            return s;
        }

        private static string HiddenBy(GhostPlaybackState state)
            => state.explosionFired ? "exploded"
                : state.endedCopyHeld ? "ended"
                : state.pauseHidden ? "pause"
                : state.hiddenByZone || state.currentZone == RenderingZone.Beyond ? "far"
                : state.anchorRetiredThisFrame ? "anchor" : null;

        private void ReadMesh(ref DrawnGhostSample s, GhostPlaybackState state)
        {
            if (state.ghost == null)
                return;
            s.VisibleParts = GhostPlaybackEngine.CountVisibleGhostParts(state.ghost);
            s.AttachedParts = state.logicalPartIds != null ? state.logicalPartIds.Count : 0;
            state.ghost.GetComponentsInChildren(false, renderers);
            foreach (Renderer r in renderers)
            {
                if (r == null || !r.enabled || r is ParticleSystemRenderer)
                    continue;
                s.Renderers++;
                s.InView |= r.isVisible;
            }
            renderers.Clear();
            // The nearest real vessel: how a docking ship stands to its station.
            Vector3d at = state.ghost.transform.position;
            double nearest = NearVesselMeters;
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
            {
                if (v == null || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                    continue;
                double meters = Vector3d.Distance(at, v.transform.position);
                if (meters >= nearest)
                    continue;
                nearest = meters;
                s.NearPid = v.persistentId;
                s.NearMeters = meters;
            }
        }

        private static void ReadIcon(ref DrawnGhostSample s, int index, GhostPlaybackState state, int frame)
        {
            uint pid = GhostMapPresence.TryGetOverlapInstancePidForCycle(index, state.loopCycleIndex);
            if (pid == 0)
                pid = GhostMapPresence.GetGhostVesselPidForRecording(index);
            if (pid == 0)
                return;
            bool fresh = GhostIconPlacement.TryGetLatest(pid, out GhostIconPlacement icon) && GhostIconPlacement.IsFreshForDrive(icon.Frame, frame);
            s.IconMode = GhostIconPlacement.ModeToken(fresh, icon.Mode);
            s.IconRule = icon.LineRule.ToString();
            s.LinePainted = GhostMapPresence.IsPolylinePaintingGhostTrajectory(pid);
            if (!fresh || !icon.Shown || state.ghost == null)
                return;
            Vector3d at = state.ghost.transform.position;
            if (icon.HasPose && icon.Body != null)
                s.IconMeters = (icon.BodyRelative + icon.Body.position - at).magnitude;
            else if (FlightGlobals.PersistentVesselIds.TryGetValue(pid, out Vessel v) && v != null)
                s.IconMeters = (v.GetWorldPos3D() - at).magnitude;
        }

        // ------------------------------------------------------------------ the lines beside the ghosts

        private static string FrameLine(ParsekFlight flight, IReadOnlyList<Recording> rows, int frame, float real, double ut, bool regular)
        {
            WatchModeController watch = flight.WatchModeForSampler;
            int index = watch != null ? watch.WatchedRecordingIndex : -1;
            FarWatchController far = flight.FarWatch;
            var line = new GhostSampleLog.Line("f").Put("n", frame).Put("rt", real, "F3").Put("dt", Time.unscaledDeltaTime, "F3").Put("ut", ut, "F6")
                .Put("warp", TimeWarp.CurrentRate, "F2").Put("rails", TimeWarp.WarpMode == TimeWarp.Modes.HIGH ? 1 : 0)
                .Put("all", regular ? 1 : 0).Put("map", MapView.MapIsEnabled ? 1 : 0).Put("far", far != null ? far.State.ToString() : null)
                .Put("rewatch", far != null && far.IsRunning && far.IsRewatch ? 1 : 0);
            Scene(line);
            if (index < 0 || index >= rows.Count || rows[index] == null)
                return line.Put("watch", null).End();
            line.Put("watch", rows[index].RecordingId).Put("wc", watch.WatchedLoopCycleIndex);
            GhostPlaybackState state = flight.WatchedGhostStateForFarWatch(index);
            FlightCamera cam = FlightCamera.fetch;
            if (cam != null && cam.mainCamera != null)
            {
                if (state != null && state.ghost != null)
                    line.Put("cam", Vector3d.Distance(cam.mainCamera.transform.position, state.ghost.transform.position), "F1");
                line.Put("target", cam.Target != null ? cam.Target.name : null);
            }
            return line.End();
        }

        // Where the scene is: the ship in it, or the drone of a far watch. Farther from it than the range of a mesh a ghost is hidden,
        // and only against this place can that be checked for one that has no mesh.
        private static void Scene(GhostSampleLog.Line line)
        {
            Vessel at = FlightGlobals.ActiveVessel;
            if (at == null || at.mainBody == null)
                return;
            at.mainBody.GetLatLonAlt(at.transform.position, out double lat, out double lon, out double alt);
            line.Put("sbody", at.mainBody.bodyName).Put("slat", lat, "F6").Put("slon", lon, "F6").Put("salt", alt, "F0");
        }

        private void Begin(List<string> write, double ut)
        {
            begun = true;
            write.Add(new GhostSampleLog.Line("meta").Put("v", GhostSampleLog.FormatVersion).Put("ut", ut, "F6").Put("follow", log.Followed)
                .Put("save", HighLogic.SaveFolder).Put("scene", HighLogic.LoadedScene.ToString()).Put("step", GhostSampleLog.StepSeconds, "F2").End());
            foreach (CelestialBody b in FlightGlobals.Bodies)
            {
                Orbit o = b.orbitDriver != null ? b.orbitDriver.orbit : null;
                var line = new GhostSampleLog.Line("body").Put("name", b.bodyName).Put("parent", o != null && b.referenceBody != b ? b.referenceBody.bodyName : null)
                    .Put("radius", b.Radius, "R").Put("mu", b.gravParameter, "R").Put("day", b.rotationPeriod, "R").Put("turn0", b.initialRotation, "R")
                    .Put("locked", b.tidallyLocked ? 1 : 0).Put("soi", b.sphereOfInfluence, "R").Put("air", b.atmosphere ? b.atmosphereDepth : 0.0, "R")
                    .Put("turnsBelow", b.inverseRotThresholdAltitude, "R");
                if (o != null)
                    line.Put("sma", o.semiMajorAxis, "R").Put("ecc", o.eccentricity, "R").Put("inc", o.inclination, "R").Put("lan", o.LAN, "R")
                        .Put("argpe", o.argumentOfPeriapsis, "R").Put("mna", o.meanAnomalyAtEpoch, "R").Put("epoch", o.epoch, "R");
                write.Add(line.End());
            }
        }

        // The mission and the route as a save holds them: the offline side builds the same loop from them.
        private void Trees(List<string> write, double ut)
        {
            foreach (string id in treesSeen)
            {
                var line = new GhostSampleLog.Line("tree").Put("id", id);
                foreach (Mission m in MissionStore.Missions)
                    if (m != null && !m.IsRouteOwned && string.Equals(m.TreeId, id, StringComparison.Ordinal) && m.LoopPlayback)
                    {
                        var node = new ConfigNode("MISSION");
                        m.Save(node);
                        line.Put("name", m.Name).Put("mission", node.ToString());
                        break;
                    }
                foreach (Route r in RouteStore.CommittedRoutes)
                    if (r != null && string.Equals(r.BackingMissionTreeId, id, StringComparison.Ordinal))
                    {
                        var node = new ConfigNode("ROUTE");
                        RouteCodec.SerializeInto(r, node);
                        line.Put("route", node.ToString());
                        break;
                    }
                string text = line.End();
                if (treeLines.TryGetValue(id, out string had) && string.Equals(had, text, StringComparison.Ordinal))
                    continue;
                treeLines[id] = text;
                write.Add(text.Substring(0, text.Length - 1) + ",\"ut\":" + ut.ToString("F6", System.Globalization.CultureInfo.InvariantCulture) + "}");
            }
        }

        private void Append(List<string> write)
        {
            if (path == null)
            {
                path = Path.Combine(KSPUtil.ApplicationRootPath, GhostSampleLog.FileName);
                bytes = File.Exists(path) ? new FileInfo(path).Length : 0L;
                ParsekLog.Info(Tag, "sampling follow=" + log.Followed + " file=" + GhostSampleLog.FileName);
            }
            var text = new StringBuilder();
            foreach (string line in write)
                text.Append(line).Append('\n');
            if (bytes + text.Length > GhostSampleLog.MaxFileBytes)
            {
                off = true;
                text.Length = 0;
                text.Append(new GhostSampleLog.Line("full").Put("bytes", bytes).End()).Append('\n');
                ParsekLog.Warn(Tag, "stopped: the file is full bytes=" + bytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            // Pure ASCII, and closed after every write: a killed game loses nothing.
            File.AppendAllText(path, text.ToString(), Encoding.ASCII);
            bytes += text.Length;
        }
    }
}
