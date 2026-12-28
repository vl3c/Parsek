using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// The mod Physics Range Extender beside Parsek. Its long range is off while the camera is away
    /// from the player's ship (a far watch, a Mission Rewatch): the camera drone stands far from
    /// everything, so ships would load around it and the mod would move the focus off it. The near
    /// clip plane is Parsek's while a replay is watched, because the mod measures it from the
    /// player's ship. Its focus jumps are told to <see cref="BorrowedFocus"/>. The player's choices are never
    /// written: the mod's own steps are skipped, its settings and its file stay as they are.
    /// Shapes read from the mod's source, version 1.22.0 (docs/dev/mod-compatibility-notes.md,
    /// "Physics Range Extender"); a member that is gone costs only what it served, with one log line.
    /// </summary>
    internal sealed class PhysicsRangeExtenderHold
    {
        internal const string Tag = "RangeExtender";
        internal const string MainTypeName = "PhysicsRangeExtender.PhysicsRangeExtender";
        internal const string TerrainTypeName = "PhysicsRangeExtender.TerrainExtender";
        internal const string SettingsTypeName = "PhysicsRangeExtender.PreSettings";
        internal const string FrameStepName = "Update";
        internal const string GroundStepName = "FixedUpdate";
        internal const string ClipStepName = "UpdateNearClipPlane";
        internal const string RestoreName = "RestoreStockRanges";
        internal const string ApplyName = "UpdateRanges";
        internal const string QueueName = "VesselsLandedToLoad";
        internal const string QueuedShipName = "Vessel";
        internal const string FocusedShipName = "_focusedVessel";
        internal const string EnabledName = "ModEnabled";
        internal const string FreezeListName = "VesselToFreeze";
        internal const string CrashShieldName = "SetNoCrashDamage";

        /// <summary>
        /// The mod's steps that write ranges or the world origin, beside its frame step: none runs
        /// while the camera is away. RestoreStockRanges is not among them.
        /// </summary>
        internal static readonly string[] RangeStepNames =
        {
            "LateUpdate", "FixedUpdate", "ApplyPhysRange", "ApplyPhysRangeOnLoad", ApplyName,
            "ApplyRangesToVessels",
        };

        private const BindingFlags AnyMember = BindingFlags.Static | BindingFlags.Instance
            | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private readonly Func<string, Type> findType;
        private bool resolved;
        private MethodInfo restoreRanges;
        private MethodInfo applyRanges;
        private MethodInfo crashShield;
        private PropertyInfo enabled;
        private PropertyInfo queue;
        private PropertyInfo queuedShip;
        private PropertyInfo freezeList;
        private FieldInfo focusedShip;

        internal PhysicsRangeExtenderHold() : this(AccessTools.TypeByName) { }

        internal PhysicsRangeExtenderHold(Func<string, Type> findType)
        {
            this.findType = findType;
        }

        /// <summary>True from the first frame the camera is away to the first frame after it.</summary>
        internal bool RangeIsOff { get; private set; }

        /// <summary>
        /// The mod's own frame step, once a frame: switches the range off or on when the camera left
        /// or came back. True lets the step run.
        /// </summary>
        internal bool AllowFrameStep(object mod, bool cameraAway)
        {
            Resolve();
            if (cameraAway && !RangeIsOff)
            {
                RangeIsOff = true;
                bool on = IsEnabled();
                ParsekLog.Info(Tag, "Long range off: the camera leaves the player's ship, the mod is "
                    + (on ? "on" : "off"));
                if (on) Call(restoreRanges, null, RestoreName, new object[0]);
                DropCrashShield(mod);
            }
            else if (!cameraAway && RangeIsOff)
            {
                RangeIsOff = false;
                bool on = IsEnabled();
                ParsekLog.Info(Tag, "Long range back: the camera is on the player's ship, the mod is "
                    + (on ? "on" : "off"));
                if (on) Call(applyRanges, null, ApplyName, new object[] { false });
            }
            return !cameraAway;
        }

        // The mod keeps landed ships still and unbreakable after a switch to a ship in space, and
        // lets go of them in the steps that are skipped now.
        private void DropCrashShield(object mod)
        {
            if (mod == null) return;
            var frozen = freezeList != null ? freezeList.GetValue(mod, null) as IList : null;
            if (frozen != null) frozen.Clear();
            Call(crashShield, null, CrashShieldName, new object[] { mod, false });
        }

        private bool IsEnabled() => enabled == null || (bool)enabled.GetValue(null, null);

        private static void Call(MethodInfo method, object target, string what, object[] args)
        {
            if (method == null) return;
            try
            {
                method.Invoke(target, args);
            }
            catch (Exception ex)
            {
                Exception cause = ex.InnerException ?? ex;
                ParsekLog.Warn(Tag, "Physics Range Extender call failed: " + what + " "
                    + cause.GetType().Name + ": " + cause.Message);
            }
        }

        /// <summary>The ships in the mod's queue for ground; null when it is empty, which is the usual case.</summary>
        internal ICollection<uint> ReadQueuedShips(Func<object, uint> readPid)
        {
            Resolve();
            var ships = queue != null ? queue.GetValue(null, null) as IList : null;
            if (ships == null || ships.Count == 0) return null;
            var pids = new HashSet<uint>();
            for (int i = 0; i < ships.Count; i++)
            {
                object item = ships[i];
                if (item == null) continue;
                if (queuedShip == null)
                {
                    queuedShip = item.GetType().GetProperty(QueuedShipName, AnyMember);
                    if (queuedShip == null) return null;
                }
                uint pid = readPid(queuedShip.GetValue(item, null));
                if (pid != 0) pids.Add(pid);
            }
            return pids;
        }

        /// <summary>The ship the mod put the focus on and will take it from again; null when none.</summary>
        internal object ReadFocusedShip(object terrainStep)
        {
            Resolve();
            return focusedShip != null && terrainStep != null ? focusedShip.GetValue(terrainStep) : null;
        }

        private void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type main = findType(MainTypeName);
            Type terrain = findType(TerrainTypeName);
            Type settings = findType(SettingsTypeName);
            restoreRanges = Method(main, RestoreName);
            applyRanges = Method(main, ApplyName);
            freezeList = main != null ? main.GetProperty(FreezeListName, AnyMember) : null;
            crashShield = Method(terrain, CrashShieldName);
            queue = terrain != null ? terrain.GetProperty(QueueName, AnyMember) : null;
            focusedShip = terrain != null ? terrain.GetField(FocusedShipName, AnyMember) : null;
            enabled = settings != null ? settings.GetProperty(EnabledName, AnyMember) : null;
            string missing = Missing();
            if (missing.Length == 0)
                ParsekLog.Info(Tag, "Physics Range Extender found: version=" + main.Assembly.GetName().Version);
            else
                ParsekLog.Warn(Tag, "Physics Range Extender has another shape than the version read, not found: " + missing);
        }

        internal string Missing()
        {
            string missing = "";
            if (restoreRanges == null) missing += " " + RestoreName;
            if (applyRanges == null) missing += " " + ApplyName;
            if (freezeList == null) missing += " " + FreezeListName;
            if (crashShield == null) missing += " " + CrashShieldName;
            if (queue == null) missing += " " + QueueName;
            if (focusedShip == null) missing += " " + FocusedShipName;
            if (enabled == null) missing += " " + EnabledName;
            return missing.TrimStart();
        }

        private static MethodInfo Method(Type type, string name)
        {
            return type != null ? type.GetMethod(name, AnyMember) : null;
        }

        /// <summary>Pid of a ship in the mod's queue, 0 for the ship the player flies or a dead one.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static uint ReadQueuedPid(object ship)
        {
            var v = ship as Vessel;
            if (v == null || ReferenceEquals(v, BorrowedFocus.FlownVessel())) return 0u;
            return v.persistentId;
        }

        /// <summary>Unity's null check: a destroyed ship counts as none.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsAliveShip(object ship) => ship as Vessel != null;
    }
}
