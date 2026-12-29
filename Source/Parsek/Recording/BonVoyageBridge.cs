using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// BonVoyage read by type name, so Parsek has no compile-time reference to it. Shapes read from
    /// its source, version 1.5.1.4 (docs/dev/mod-compatibility-notes.md, "BonVoyage").
    ///
    /// <para>BonVoyage keeps one controller per ship and moves the unloaded ships with an order once
    /// per real second: along a path with a corner every 1000 m, straight in between, on the
    /// terrain. Parsek records loaded ships only, so it looks at those controllers at the same pace
    /// and logs the drive (<see cref="AwayDriveLog"/>); it never moves a ship itself. Two more
    /// things follow from the mod: an order the player gave or changed during a visit is a reason to
    /// keep that visit (<see cref="OrderChangedSince"/>), and a ship Parsek puts back needs a
    /// controller of its own, because the mod makes them at a scene's start only
    /// (<see cref="StartController"/>). Each is a no-op without the mod.</para>
    /// </summary>
    internal static class BonVoyageBridge
    {
        internal const string Tag = "AwayDrive";
        internal const string ModName = "BonVoyage";
        internal const string AssemblyName = "BonVoyage";
        /// <summary>The part module's class name, which is also its name in a save.</summary>
        internal const string PartModuleName = "BonVoyageModule";
        internal const string ModTypeName = "BonVoyage.BonVoyage";
        internal const string ControllerTypeName = "BonVoyage.BVController";
        internal const string RoverTypeName = "BonVoyage.RoverController";
        internal const string ShipTypeName = "BonVoyage.ShipController";
        internal const string KerbalTypeName = "BonVoyage.KerbalController";
        internal const string PathTypeName = "BonVoyage.PathFinder";
        internal const string CornerTypeName = "BonVoyage.PathUtils+WayPoint";

        internal const string InstanceProperty = "Instance";
        internal const string ControllersField = "BVControllers";
        internal const string VesselField = "vessel";
        internal const string ActiveField = "active";
        internal const string DrivenField = "distanceTravelled";
        internal const string ClockField = "lastTimeUpdated";
        internal const string TargetLatitudeField = "targetLatitude";
        internal const string TargetLongitudeField = "targetLongitude";
        internal const string PathField = "path";
        internal const string LatitudeField = "latitude";
        internal const string LongitudeField = "longitude";
        internal const string CornerSpacingField = "StepSize";
        internal const string CreateMethod = "Create";

        private const string OrderNone = "none";
        private const float SampleIntervalSeconds = 1f;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        internal sealed class Members
        {
            internal PropertyInfo Instance;
            internal FieldInfo Controllers;
            internal FieldInfo Vessel;
            internal FieldInfo Active;
            internal FieldInfo Driven;
            internal FieldInfo Clock;
            internal FieldInfo TargetLatitude;
            internal FieldInfo TargetLongitude;
            internal FieldInfo Path;
            internal FieldInfo CornerLatitude;
            internal FieldInfo CornerLongitude;
            internal double CornerSpacing;
            internal MethodInfo CreateRover;
            internal MethodInfo CreateShip;
            internal MethodInfo CreateKerbal;

            internal bool Complete => Instance != null && Controllers != null && Vessel != null && Active != null
                && Driven != null && Clock != null && TargetLatitude != null && TargetLongitude != null && Path != null
                && CornerLatitude != null && CornerLongitude != null && CornerSpacing > 0.0
                && CreateRover != null && CreateShip != null && CreateKerbal != null;

            /// <summary>Reads the members off the mod's types; <paramref name="find"/> gives a type by name.</summary>
            internal static Members Read(Func<string, Type> find)
            {
                Type mod = find(ModTypeName), controller = find(ControllerTypeName), corner = find(CornerTypeName);
                return new Members
                {
                    Instance = mod != null ? AccessTools.DeclaredProperty(mod, InstanceProperty) : null,
                    Controllers = Field(mod, ControllersField),
                    Vessel = Field(controller, VesselField),
                    Active = Field(controller, ActiveField),
                    Driven = Field(controller, DrivenField),
                    Clock = Field(controller, ClockField),
                    TargetLatitude = Field(controller, TargetLatitudeField),
                    TargetLongitude = Field(controller, TargetLongitudeField),
                    Path = Field(controller, PathField),
                    CornerLatitude = Field(corner, LatitudeField),
                    CornerLongitude = Field(corner, LongitudeField),
                    CornerSpacing = Field(find(PathTypeName), CornerSpacingField)?.GetRawConstantValue() is double metres
                        ? metres : 0.0,
                    CreateRover = Create(find(RoverTypeName)),
                    CreateShip = Create(find(ShipTypeName)),
                    CreateKerbal = Create(find(KerbalTypeName))
                };
            }

            private static FieldInfo Field(Type type, string name)
                => type != null ? AccessTools.DeclaredField(type, name) : null;

            private static MethodInfo Create(Type type)
                => type != null
                    ? AccessTools.DeclaredMethod(type, CreateMethod, new[] { typeof(Vessel), typeof(ConfigNode) }) : null;
        }

        /// <summary>One controller as read in one look.</summary>
        internal struct ControllerState
        {
            public string Guid;
            public uint Pid;
            public string BodyName;
            public bool Loaded;
            public bool Active;
            /// <summary>The UT of the mod's last step, 0 before its first one in this scene.</summary>
            public double Clock;
            public double Driven;
            public double TargetLatitude;
            public double TargetLongitude;
            /// <summary>Where the ship stands; its UT is <see cref="Clock"/>.</summary>
            public AwayDrivePoint Position;
        }

        private static bool resolved;
        private static Members members;
        private static float nextSampleRealtime;
        // The orders of the loaded ships, by ship, as last seen.
        private static readonly Dictionary<string, string> orders = new Dictionary<string, string>(StringComparer.Ordinal);
        // The ships seen driving, so the place where a drive ends is looked at once more.
        private static readonly HashSet<string> driving = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Whether the mod is loaded with every member this bridge names.</summary>
        internal static bool Available
        {
            get
            {
                if (!resolved) Resolve();
                return members != null;
            }
        }

        internal static void ResetForTesting(Members fake = null)
        {
            resolved = fake != null;
            members = fake;
            ResetForLoad();
        }

        /// <summary>Another world is loaded: the mod makes new controllers for it.</summary>
        internal static void ResetForLoad()
        {
            orders.Clear();
            driving.Clear();
            nextSampleRealtime = 0f;
        }

        private static void Resolve()
        {
            resolved = true;
            members = null;
            LoadedMod mod = LoadedMods.Find(AssemblyName);
            if (mod?.assembly == null) return;
            Members found = Members.Read(name => mod.assembly.GetType(name, false));
            if (!found.Complete)
            {
                ParsekLog.Warn(Tag, ModName + " " + mod.assembly.GetName().Version +
                    " has changed: a member Parsek reads is gone, drives of unloaded ships are not recorded");
                return;
            }
            members = found;
            ParsekLog.Info(Tag, ModName + " found: version=" + mod.assembly.GetName().Version);
        }

        // ------------------------------------------------------------------ looking at the controllers

        /// <summary>Looks at every controller once per real second. Driven by the scenario's Update.</summary>
        internal static void Tick(float realtimeNow)
        {
            if (realtimeNow < nextSampleRealtime || !Available) return;
            nextSampleRealtime = realtimeNow + SampleIntervalSeconds;
            LookAtControllers("tick");
        }

        internal static void LookBeforeSave()
        {
            if (Available) LookAtControllers("save");
        }

        private static void LookAtControllers(string context)
        {
            try
            {
                IDictionary controllers = Controllers(members);
                if (controllers == null) return;
                foreach (object controller in controllers.Values)
                    if (controller != null && TryReadState(members, controller, out ControllerState state))
                        Note(state, members.CornerSpacing, k => Corner(members, controller, k));
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "look-threw", string.Format(ic,
                    "Reading {0}'s drives threw ({1}) {2}: {3}", ModName, context, ex.GetType().Name, ex.Message), 60.0);
            }
        }

        private static IDictionary Controllers(Members m)
        {
            object mod = m.Instance.GetValue(null, null);
            return mod != null ? m.Controllers.GetValue(mod) as IDictionary : null;
        }

        // A replay's map ship has no autopilot part, so the mod makes no controller for it.
        private static bool TryReadState(Members m, object controller, out ControllerState state)
        {
            state = default(ControllerState);
            var vessel = m.Vessel.GetValue(controller) as Vessel;
            if (vessel == null || vessel.mainBody == null)
                return false;
            state.Guid = AnchorDetector.TryReadLiveVesselGuid(vessel);
            if (string.IsNullOrEmpty(state.Guid)) return false;
            state.Pid = vessel.persistentId;
            state.BodyName = vessel.mainBody.name;
            state.Loaded = vessel.loaded;
            state.Active = (bool)m.Active.GetValue(controller);
            state.Clock = (double)m.Clock.GetValue(controller);
            state.Driven = (double)m.Driven.GetValue(controller);
            state.TargetLatitude = (double)m.TargetLatitude.GetValue(controller);
            state.TargetLongitude = (double)m.TargetLongitude.GetValue(controller);
            if (!state.Loaded)
                state.Position = new AwayDrivePoint
                {
                    UT = state.Clock,
                    Latitude = vessel.latitude,
                    Longitude = vessel.longitude,
                    Altitude = vessel.altitude,
                    Clearance = vessel.situation == Vessel.Situations.SPLASHED
                        ? double.NaN
                        : vessel.altitude - vessel.mainBody.TerrainAltitude(vessel.latitude, vessel.longitude, true)
                };
            return true;
        }

        /// <summary>
        /// Corner <paramref name="index"/> of a controller's path, on the ground at the height the ship
        /// drives at (on water at its own height), or null past the path's end. No UT.
        /// </summary>
        private static AwayDrivePoint? Corner(Members m, object controller, int index)
        {
            var path = m.Path.GetValue(controller) as IList;
            if (path == null || index < 0 || index >= path.Count) return null;
            object corner = path[index];
            var vessel = (Vessel)m.Vessel.GetValue(controller);
            var point = new AwayDrivePoint
            {
                Latitude = (double)m.CornerLatitude.GetValue(corner),
                Longitude = (double)m.CornerLongitude.GetValue(corner),
                Altitude = vessel.altitude,
                Clearance = double.NaN
            };
            if (vessel.situation == Vessel.Situations.SPLASHED) return point;
            point.Clearance = vessel.altitude - vessel.mainBody.TerrainAltitude(vessel.latitude, vessel.longitude, true);
            point.Altitude = vessel.mainBody.TerrainAltitude(point.Latitude, point.Longitude, true) + point.Clearance;
            return point;
        }

        /// <summary>
        /// What one look at a controller means: a loaded ship is recorded by the recorder and only its
        /// order is watched; an unloaded ship with an order is logged, and once more after its order
        /// ended, which is where it arrived or ran out of power.
        /// </summary>
        internal static void Note(ControllerState state, double cornerSpacing, Func<int, AwayDrivePoint?> cornerAt)
        {
            if (state.Loaded)
            {
                NoteOrder(state);
                driving.Remove(state.Guid);
                AwayDriveLog.Find(state.Guid)?.Break();
                return;
            }
            orders.Remove(state.Guid);
            bool wasDriving = driving.Contains(state.Guid);
            if (!state.Active && !wasDriving) return;
            // The mod has not made its first step in this scene: its clock is not set yet.
            if (!(state.Clock > 0.0)) return;
            AwayDrive drive = AwayDriveLog.FindOrAdd(state.Guid, state.Pid, state.BodyName);
            if (drive == null) return;
            if (!wasDriving)
            {
                driving.Add(state.Guid);
                ParsekLog.Info(Tag, string.Format(ic, "Drive logged from UT {0:F1}: pid={1} body={2} lat={3:F4} lon={4:F4}",
                    state.Clock, state.Pid, state.BodyName, state.Position.Latitude, state.Position.Longitude));
            }
            drive.AddSample(state.Position, state.Driven, cornerSpacing, cornerAt);
            if (state.Active) return;
            driving.Remove(state.Guid);
            drive.Break();
            ParsekLog.Info(Tag, string.Format(ic, "Drive ended at UT {0:F1}: pid={1} driven={2:F0} m points={3} lat={4:F4} lon={5:F4}",
                state.Clock, state.Pid, state.Driven, drive.Points.Count, state.Position.Latitude, state.Position.Longitude));
        }

        // ------------------------------------------------------------------ orders

        private static void NoteOrder(ControllerState state)
        {
            string text = state.Active
                ? state.TargetLatitude.ToString("R", ic) + "," + state.TargetLongitude.ToString("R", ic) : OrderNone;
            if (!orders.TryGetValue(state.Guid, out string order))
            {
                orders[state.Guid] = text;
                return;
            }
            if (string.Equals(order, text, StringComparison.Ordinal)) return;
            double changedUT = ReadUT();
            AwayDriveLog.NoteOrderChange(state.Guid, state.Pid, changedUT);
            ParsekLog.Info(Tag, string.Format(ic, "Drive order of pid={0} changed at UT {1:F1}: {2} -> {3}",
                state.Pid, changedUT, order, text));
            orders[state.Guid] = text;
        }

        internal static Func<double> UTOverrideForTesting;

        private static double ReadUT()
            => UTOverrideForTesting != null ? UTOverrideForTesting() : Planetarium.GetUniversalTime();

        /// <summary>
        /// Whether the player gave the ship of <paramref name="rec"/> a drive order, or changed or
        /// cancelled one, at or after <paramref name="sinceUT"/>, while it was loaded. It leaves no
        /// trace in a recording, but the ship goes somewhere else because of it.
        /// </summary>
        internal static bool OrderChangedSince(Recording rec, double sinceUT)
        {
            if (rec == null) return false;
            if (Available) LookAtControllers("visit check");
            return AwayDriveLog.OrderChangedSince(rec.RecordedVesselGuid, rec.VesselPersistentId, sinceUT);
        }

        // ------------------------------------------------------------------ ships Parsek puts back

        /// <summary>
        /// Gives a ship Parsek put back its controller, so that one with an order drives on now and
        /// not only after the next scene change. The same choice as the mod's own
        /// <c>LoadControllers</c>, for this one ship.
        /// </summary>
        internal static bool StartController(Vessel vessel, string context)
        {
            if (vessel?.protoVessel?.protoPartSnapshots == null || !Available) return false;
            try
            {
                ConfigNode values = null;
                foreach (ProtoPartSnapshot part in vessel.protoVessel.protoPartSnapshots)
                {
                    values = part.FindModule(PartModuleName)?.moduleValues;
                    if (values != null) break;
                }
                if (values == null) return false;
                IDictionary controllers = Controllers(members);
                if (controllers == null || controllers.Contains(vessel.id)) return false;
                MethodInfo create = vessel.isEVA ? members.CreateKerbal
                    : values.GetValue("vesselType") == "1" ? members.CreateShip : members.CreateRover;
                controllers[vessel.id] = create.Invoke(null, new object[] { vessel, values });
                ParsekLog.Info(Tag, string.Format(ic, "Controller made for a ship put back ({0}): pid={1} order={2}",
                    context, vessel.persistentId, values.GetValue(ActiveField) ?? OrderNone));
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, string.Format(ic, "Making a controller for pid={0} threw ({1}) {2}: {3}",
                    vessel.persistentId, context, ex.GetType().Name, ex.Message));
                return false;
            }
        }
    }
}
