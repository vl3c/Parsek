using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The Ghost audio setting for the explosions stock plays for a ghost. Stock's <c>FXMonger.LateUpdate</c> (decompiled,
    /// KSP 1.12.5) takes its queue in order, skips an entry with a NaN position, makes the effect object, adds it to
    /// <c>explosionObjects</c> and plays the clip on its AudioSource with
    /// <c>PlayOneShot(effectSound, GameSettings.SHIP_VOLUME)</c>. So the source is turned down right after that call, in the
    /// same frame (<c>Patches/FxMongerGhostVolumePatch.cs</c>). The effect's own <c>VolumeController</c> would undo that: its
    /// <c>Start</c>, one frame later, sets the source's pitch and its volume to <c>SHIP_VOLUME</c>.
    /// A blast within 10 m of a queued one joins it there. One that a real part takes part in stays as loud as stock's.
    /// </summary>
    internal static class GhostExplosionVolume
    {
        // The queue entries a ghost's blast made since the last FXMonger.LateUpdate, by reference.
        private static readonly List<object> ghostBlasts = new List<object>();
        // For the FXMonger.LateUpdate that runs now: for each effect object it will add, whether the blast is a ghost's alone.
        private static readonly List<bool> playedNow = new List<bool>();
        private static int firstPlayedNow;

        private static FieldInfo queueField;
        private static bool warned;

        /// <summary>Queues a ghost's blast with stock and remembers the queue entry it made, if it made one.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Explode(FXMonger monger, Vector3 worldPosition, double power)
        {
            IList queue = QueueOf(monger);
            int before = queue?.Count ?? 0;
            // Passing null for the source is safe: stock only stores it in the entry's sources list and never
            // dereferences it. A ghost has no Part to give.
            FXMonger.Explode(null, worldPosition, power);
            if (queue != null && queue.Count > before)
                ghostBlasts.Add(queue[queue.Count - 1]);
        }

        /// <summary>Whether a ghost queued a blast since stock last played its queue. Drops the last frame's answers, which
        /// stay when stock's LateUpdate throws.</summary>
        internal static bool StartFrame()
        {
            playedNow.Clear();
            return ghostBlasts.Count > 0;
        }

        /// <summary>Before <c>FXMonger.LateUpdate</c>: which of the effect objects it is about to add to
        /// <paramref name="objects"/> are a ghost's.</summary>
        internal static void BeforeStockPlays(FXMonger monger, List<FXObject> objects)
        {
            try
            {
                if (objects == null)
                    Warn("FXMonger.explosionObjects not found");
                else
                {
                    firstPlayedNow = objects.Count;
                    PlanPlayed(QueueOf(monger), ghostBlasts, playedNow);
                }
            }
            catch (Exception ex)
            {
                playedNow.Clear();
                Warn(ex.Message);
            }
            ghostBlasts.Clear();
        }

        /// <summary>Whether stock has just played a blast of a ghost's.</summary>
        internal static bool HasPlayed => playedNow.Count > 0;

        /// <summary>After it: turns the ghosts' explosions down to <paramref name="setting"/>, 0 to 1.</summary>
        internal static void AfterStockPlayed(List<FXObject> objects, float setting)
        {
            try
            {
                int turnedDown = 0, withARealPart = 0, controllers = 0;
                for (int i = 0; objects != null && i < playedNow.Count && firstPlayedNow + i < objects.Count; i++)
                {
                    if (!playedNow[i])
                    {
                        withARealPart++;
                        continue;
                    }
                    if (TurnDown(objects[firstPlayedNow + i]?.effectObj, setting, ref controllers))
                        turnedDown++;
                }
                ParsekLog.VerboseRateLimited("ExplosionFx", "ghost-explosion-volume",
                    $"Ghost explosions at the Ghost audio setting: setting={setting.ToString("F2", CultureInfo.InvariantCulture)} " +
                    $"turnedDown={turnedDown.ToString(CultureInfo.InvariantCulture)} " +
                    $"atStockVolume={withARealPart.ToString(CultureInfo.InvariantCulture)} " +
                    $"volumeControllers={controllers.ToString(CultureInfo.InvariantCulture)}", 5.0);
            }
            catch (Exception ex)
            {
                Warn(ex.Message);
            }
            playedNow.Clear();
        }

        /// <summary>Pure over the queue: one answer for each entry stock makes an effect object of, in its order (none for an
        /// entry it skips): true when a ghost's blast made the entry and no real part joined it.</summary>
        internal static void PlanPlayed(IList queue, IList<object> ghostBlasts, List<bool> into)
        {
            if (queue == null || queue.Count == 0)
                return;
            FieldInfo positionField = null, sourcesField = null;
            for (int i = 0; i < queue.Count; i++)
            {
                object entry = queue[i];
                if (entry == null)
                    continue;
                if (positionField == null)
                {
                    positionField = Field(entry.GetType(), "position");
                    sourcesField = Field(entry.GetType(), "sources");
                }
                var position = (Vector3d)positionField.GetValue(entry);
                if (double.IsNaN(position.x) || double.IsNaN(position.y) || double.IsNaN(position.z))
                    continue;
                into.Add(IsIn(ghostBlasts, entry) && !HasARealPart(sourcesField.GetValue(entry) as IList));
            }
        }

        private static bool IsIn(IList<object> list, object entry)
        {
            for (int i = 0; i < list.Count; i++)
                if (ReferenceEquals(list[i], entry))
                    return true;
            return false;
        }

        // By reference: a part that is destroyed by now, as an exploding one is, reads as null to Unity's own comparison.
        private static bool HasARealPart(IList sources)
        {
            for (int i = 0; sources != null && i < sources.Count; i++)
                if (!ReferenceEquals(sources[i], null))
                    return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TurnDown(GameObject effect, float setting, ref int controllers)
        {
            if (effect == null)
                return false;
            // What VolumeController.Start does (decompiled, 1.12.5), done now. A script disabled before its Start never runs it.
            foreach (VolumeController controller in effect.GetComponentsInChildren<VolumeController>(includeInactive: true))
            {
                controller.enabled = false;
                controllers++;
                AudioSource its = controller.GetComponent<AudioSource>();
                if (its == null)
                    continue;
                its.pitch = UnityEngine.Random.Range(0.8f, 1.2f);
                its.volume = GameSettings.SHIP_VOLUME;
            }
            AudioSource[] sources = effect.GetComponentsInChildren<AudioSource>(includeInactive: true);
            for (int i = 0; i < sources.Length; i++)
                sources[i].volume *= setting;
            return sources.Length > 0;
        }

        private static IList QueueOf(FXMonger monger)
        {
            if (queueField == null)
                queueField = typeof(FXMonger).GetField("queuedExplosions", BindingFlags.Instance | BindingFlags.NonPublic);
            if (queueField == null)
                Warn("FXMonger.queuedExplosions not found");
            return queueField?.GetValue(monger) as IList;
        }

        private static FieldInfo Field(Type type, string name)
            => type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingFieldException(type.Name, name);

        private static void Warn(string reason)
        {
            if (warned)
                return;
            warned = true;
            ParsekLog.Warn("ExplosionFx", $"Ghost explosions stay at stock's volume: {reason}");
        }
    }
}
