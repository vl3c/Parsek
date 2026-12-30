using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>What a <see cref="PartEventType.DeployLimitSet"/> says, for the recorders and the ghost.</summary>
    internal static class DeployLimitEvents
    {
        /// <summary>The module index of a cargo bay's clip: the bay's own opened and closed events carry 0,
        /// which on a part with several clips is another module's.</summary>
        internal const int BayClipIndex = 255;

        /// <summary>Less than the 0.1 percent stock needs before it moves the clip.</summary>
        internal const float SameStop = 0.001f;

        /// <summary>
        /// Pure: the clip time a slider at <paramref name="deployPercent"/> puts the clip at. Stock's own
        /// lines (ModuleAnimateGeneric.FixedUpdate, KSP 1.12.5, decompiled): <c>deployPercent * 0.01</c>,
        /// 1 above 0.995, mirrored under <c>revClampPercent</c>. Unlike
        /// <see cref="FlightRecorder.ResolveCargoBayDeployLimitStop(bool, float, bool, float)"/> it has an
        /// answer at both ends too.
        /// </summary>
        internal static float StopTime(float deployPercent, bool revClampPercent)
        {
            float stop = deployPercent * 0.01f;
            if (!(stop > 0f)) stop = 0f;
            if (stop > 0.995f) stop = 1f;
            return revClampPercent ? 1f - stop : stop;
        }

        internal static bool Same(float a, float b) => Math.Abs(a - b) <= SameStop;
    }

    /// <summary>
    /// Records a Deploy Limit slider moved in flight: one <see cref="PartEventType.DeployLimitSet"/> for each
    /// finished move, dated at its last change, never one for each step of the drag, and nothing when it was
    /// not moved. Shared by the active and the background recorder, one object each; on a ship with no such
    /// slider a poll is one null check.
    /// <para>Stock moves the clip to the new stop at once from any state, shut too
    /// (ModuleAnimateGeneric.FixedUpdate: <c>|lastClamp - deployPercent| &gt; 0.1</c> sets
    /// <c>normalizedTime = animTime = stop</c>, speed 0), so a move can open or shut a bay with no motion.
    /// While the slider moves the bay's own opened and closed are held (<see cref="Holds"/>), and the one the
    /// move caused is written behind the level at the same UT, so the replay plays no motion for it.</para>
    /// <para>What the replay shows without another event is read from the recording (its last level of the
    /// clip, else its start snapshot), as <see cref="PartPaintPoll"/> does, so no start seed is needed.</para>
    /// </summary>
    internal sealed class DeployLimitPoll
    {
        /// <summary>A move is finished when the slider stood still for this long.</summary>
        internal const double SettleSeconds = 0.5;
        /// <summary>A level this near a recording's start is what the slider changed before it.</summary>
        internal const double StartSlackSeconds = 0.25;

        internal sealed class Track
        {
            /// <summary>The stop the replay has.</summary>
            internal float Recorded;
            internal bool Pending;
            internal float PendingStop;
            internal double SinceUT;
            /// <summary>The clip was seen at <see cref="PendingStop"/>.</summary>
            internal bool AtStop;
            /// <summary>The slider drags the clip: the clip was seen at a stop of this move.</summary>
            internal bool Moving;
        }

        private sealed class LimitedClip
        {
            internal Part Part;
            internal ModuleAnimateGeneric Module;
            internal int ModuleIndex;
            /// <summary>The cargo bay that names this clip, or null.</summary>
            internal ModuleCargoBay Bay;
            internal Track Track;
            internal int EventIndex => Bay != null ? DeployLimitEvents.BayClipIndex : ModuleIndex;
        }

        private List<LimitedClip> clips;
        private readonly Dictionary<ulong, Track> tracks = new Dictionary<ulong, Track>();

        internal bool HasClips => clips != null;

        /// <summary>Finds the ship's clips with a Deploy Limit slider. Called where the recorders collect their
        /// other modules; what is known of a clip that stays is kept.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Collect(Vessel v)
        {
            clips = null;
            if (v == null || v.parts == null) return;
            foreach (Part part in v.parts)
                if (part != null) CollectPart(part);
        }

        internal void Forget()
        {
            tracks.Clear();
            for (int i = 0; clips != null && i < clips.Count; i++) clips[i].Track = null;
        }

        // The clips PartStatePoller.PollCargoBays and PollAnimateGeneric read. A standalone clip with
        // revClampSpeed stops on its way back instead (ResolveAnimateGenericDeployLimitStop) and is left out.
        private void CollectPart(Part part)
        {
            bool any = false;
            for (int m = 0; part.Modules != null && m < part.Modules.Count && !any; m++)
                any = part.Modules[m] is ModuleAnimateGeneric g && g.allowDeployLimit;
            if (!any) return;

            ModuleCargoBay bay = part.FindModuleImplementing<ModuleCargoBay>();
            int bayIndex = bay == null ? -1 : bay.DeployModuleIndex;
            if (bayIndex >= 0 && bayIndex < part.Modules.Count
                && part.Modules[bayIndex] is ModuleAnimateGeneric bayClip && bayClip.allowDeployLimit
                && (bay.closedPosition > 0.9f || bay.closedPosition < 0.1f))
                Add(part, bayClip, bayIndex, bay);

            if (FlightRecorder.SkipsStandaloneAnimateGeneric(part, out int bayModuleIndex)) return;
            for (int m = 0; m < part.Modules.Count; m++)
                if (m != bayModuleIndex && part.Modules[m] is ModuleAnimateGeneric g && g.allowDeployLimit
                    && !g.revClampSpeed && !string.IsNullOrEmpty(g.animationName)
                    && !ModPartModulePoll.OwnsClip(part, g.animationName))
                    Add(part, g, m, null);
        }

        private void Add(Part part, ModuleAnimateGeneric module, int index, ModuleCargoBay bay)
        {
            if (clips == null) clips = new List<LimitedClip>();
            tracks.TryGetValue(FlightRecorder.EncodeEngineKey(part.persistentId, index), out Track known);
            clips.Add(new LimitedClip { Part = part, Module = module, ModuleIndex = index, Bay = bay, Track = known });
        }

        /// <summary>
        /// Reads the sliders and appends each finished move to the sink. Runs before the polls of the bays and
        /// of the standalone clips in the same physics frame, whose open sets it shares.
        /// <paramref name="recording"/> is what is saved of the flight so far.
        /// </summary>
        internal void Poll(Vessel v, double ut, Recording recording, List<PartEvent> events,
            HashSet<uint> openBays, HashSet<ulong> deployedClips, string logTag)
        {
            if (clips != null) PollClips(v, ut, recording, events, openBays, deployedClips, logTag, finish: false);
        }

        /// <summary>The recording ends: a move still settling is finished now.</summary>
        internal void Finish(Vessel v, double ut, Recording recording, List<PartEvent> events,
            HashSet<uint> openBays, HashSet<ulong> deployedClips, string logTag)
        {
            if (clips != null) PollClips(v, ut, recording, events, openBays, deployedClips, logTag, finish: true);
        }

        /// <summary>Whether the slider is moving this clip now, so its opened / closed waits for the level.</summary>
        internal bool Holds(uint pid, int moduleIndex)
        {
            if (clips == null) return false;
            for (int i = 0; i < clips.Count; i++)
                if (clips[i].Track != null && clips[i].Track.Moving && clips[i].ModuleIndex == moduleIndex
                    && clips[i].Part != null && clips[i].Part.persistentId == pid) return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void PollClips(Vessel v, double ut, Recording recording, List<PartEvent> events,
            HashSet<uint> openBays, HashSet<ulong> deployedClips, string logTag, bool finish)
        {
            for (int i = 0; i < clips.Count; i++)
            {
                LimitedClip c = clips[i];
                if (c.Part == null || c.Module == null || c.Part.vessel != v) continue;
                uint pid = c.Part.persistentId;
                float now = DeployLimitEvents.StopTime(c.Module.deployPercent, c.Module.revClampPercent);
                if (c.Track == null)
                {
                    c.Track = new Track
                    {
                        Recorded = Shown(recording, events, pid, c.ModuleIndex, c.Bay != null, c.Module.revClampPercent) ?? now,
                    };
                    tracks[FlightRecorder.EncodeEngineKey(pid, c.ModuleIndex)] = c.Track;
                }
                if (!c.Track.Pending && DeployLimitEvents.Same(now, c.Track.Recorded)) continue;
                double? setAt = Step(c.Track, now, c.Module.animTime, ut, finish);
                if (setAt.HasValue) Write(c, now, setAt.Value, events, openBays, deployedClips, logTag);
            }
        }

        private static void Write(LimitedClip c, float stop, double ut, List<PartEvent> events,
            HashSet<uint> openBays, HashSet<ulong> deployedClips, string logTag)
        {
            string name = c.Part.partInfo?.name ?? "unknown";
            uint pid = c.Part.persistentId;
            float percent = c.Module.deployPercent;
            PartEvent? moved = AppendMove(events, pid, name, c.ModuleIndex, c.Bay != null ? c.Bay.closedPosition : (float?)null,
                percent, c.Module.revClampPercent, ut, openBays, deployedClips);
            ParsekLog.Info(logTag, $"Part event: DeployLimitSet '{name}' " +
                $"pid={pid.ToString(CultureInfo.InvariantCulture)} midx={c.EventIndex.ToString(CultureInfo.InvariantCulture)} " +
                $"ut={ut.ToString("F2", CultureInfo.InvariantCulture)} stop={stop.ToString("F3", CultureInfo.InvariantCulture)} " +
                $"percent={percent.ToString("F1", CultureInfo.InvariantCulture)} with={(moved.HasValue ? moved.Value.eventType.ToString() : "none")}");
        }

        /// <summary>
        /// Pure: the level of a finished move, then the opened / closed it caused, if any (returned). A
        /// <paramref name="bayClosedPosition"/> makes it a cargo bay's clip, null a standalone one.
        /// </summary>
        internal static PartEvent? AppendMove(List<PartEvent> events, uint pid, string partName, int moduleIndex,
            float? bayClosedPosition, float deployPercent, bool revClampPercent, double ut,
            HashSet<uint> openBays, HashSet<ulong> deployedClips)
        {
            float stop = DeployLimitEvents.StopTime(deployPercent, revClampPercent);
            events.Add(new PartEvent
            {
                ut = ut, partPersistentId = pid, eventType = PartEventType.DeployLimitSet, partName = partName,
                value = stop, moduleIndex = bayClosedPosition.HasValue ? DeployLimitEvents.BayClipIndex : moduleIndex,
            });

            PartEvent? moved = null;
            bool open, shut;
            if (bayClosedPosition.HasValue)
            {
                FlightRecorder.ClassifyCargoBayState(stop, bayClosedPosition.Value,
                    FlightRecorder.ResolveCargoBayDeployLimitStop(true, deployPercent, revClampPercent, bayClosedPosition.Value),
                    out open, out shut);
                if (open || shut) moved = FlightRecorder.CheckCargoBayTransition(pid, partName, open, openBays, ut);
            }
            else
            {
                FlightRecorder.ClassifyAnimateGenericTime(stop,
                    FlightRecorder.ResolveAnimateGenericDeployLimitStop(true, deployPercent, revClampPercent, false),
                    out open, out shut);
                if (open || shut)
                    moved = FlightRecorder.CheckAnimationGroupTransition(FlightRecorder.EncodeEngineKey(pid, moduleIndex),
                        pid, partName, open, deployedClips, ut, moduleIndex);
            }
            if (moved.HasValue) events.Add(moved.Value);
            return moved;
        }

        /// <summary>
        /// Pure: the UT of a move that is finished at this poll, or null. Only a clip seen at the new stop
        /// is a move: a limit found changed while the doors are elsewhere (a recorder that starts after the
        /// slider moved and the doors shut again) waits until they next stop there.
        /// </summary>
        internal static double? Step(Track track, float now, float animTime, double ut, bool finish)
        {
            if (DeployLimitEvents.Same(now, track.Recorded))
            {
                track.Pending = track.Moving = track.AtStop = false;
                return null;
            }
            if (!track.Pending || Math.Abs(track.PendingStop - now) > 0f || ut < track.SinceUT)
            {
                track.Pending = true;
                track.PendingStop = now;
                track.SinceUT = ut;
                track.AtStop = false;
            }
            if (!track.AtStop && Math.Abs(animTime - now) <= FlightRecorder.CargoBayAnimEndTolerance)
            {
                // Moved a while ago and only now at the stop: the event is dated here.
                if (!track.Moving) track.SinceUT = ut;
                track.AtStop = track.Moving = true;
            }
            bool settled = finish || ut - track.SinceUT >= SettleSeconds;
            if (!settled) return null;
            track.Moving = false;
            if (!track.AtStop) return null;
            track.Recorded = now;
            track.Pending = track.AtStop = false;
            return track.SinceUT;
        }

        /// <summary>Pure: the stop a replay of the recording has for the clip at its end so far; null when the
        /// recording says nothing (no snapshot yet, a part or module it does not hold).</summary>
        internal static float? Shown(Recording recording, List<PartEvent> own, uint pid, int moduleIndex, bool bay,
            bool revClampPercent)
        {
            int eventIndex = bay ? DeployLimitEvents.BayClipIndex : moduleIndex;
            PartEvent? last = null;
            Take(recording?.PartEvents);
            if (!ReferenceEquals(own, recording?.PartEvents)) Take(own);
            if (last.HasValue) return last.Value.value;

            string id = pid.ToString(CultureInfo.InvariantCulture);
            ConfigNode[] saved = recording?.GhostVisualSnapshot?.GetNodes("PART");
            for (int i = 0; saved != null && i < saved.Length; i++)
            {
                if (saved[i].GetValue("persistentId") != id) continue;
                ConfigNode module;
                if (bay) module = PartStateSeeder.FindSnapshotCargoAnimateGenericNode(saved[i], moduleIndex);
                else
                {
                    ConfigNode[] modules = saved[i].GetNodes("MODULE");
                    module = moduleIndex >= 0 && moduleIndex < modules.Length ? modules[moduleIndex] : null;
                }
                return module != null && float.TryParse(module.GetValue("deployPercent"), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out float percent)
                    ? DeployLimitEvents.StopTime(percent, revClampPercent) : (float?)null;
            }
            return null;

            void Take(List<PartEvent> events)
            {
                for (int i = 0; events != null && i < events.Count; i++)
                    if (events[i].eventType == PartEventType.DeployLimitSet && events[i].partPersistentId == pid
                        && events[i].moduleIndex == eventIndex
                        && (!last.HasValue || events[i].ut >= last.Value.ut)) last = events[i];
            }
        }
    }
}
