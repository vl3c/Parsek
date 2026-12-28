using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// The readouts of the mod Kerbal Engineer Redux in a far watch and a Mission Rewatch, read
    /// from version 1.1.9.5 (docs/dev/mod-compatibility-notes.md, "Kerbal Engineer Redux"). The mod
    /// reads the active vessel, which there is the camera drone. The drone flies the watched ship's
    /// path, so its orbit, place, air and attitude are the ship's own. What differs is lent to the
    /// drone's fields while the mod reads them (<see cref="KerbalEngineerWatchShipPatch"/>), and
    /// a number that comes from a real ship's parts, which a replay has not got, reads "--".
    /// A near watch keeps the player's own ship active, and the mod shows that ship as ever.
    /// </summary>
    internal sealed class KerbalEngineerWatch
    {
        internal const string SectionTypeName = "KerbalEngineer.Flight.Sections.SectionModule";
        internal const string ReadoutTypeName = "KerbalEngineer.Flight.Readouts.ReadoutModule";
        internal const string RendezvousTypeName = "KerbalEngineer.Flight.Readouts.Rendezvous.RendezvousProcessor";
        internal const string EngineerModuleName = "FlightEngineerModule";
        internal const string EngineerTraitName = "Engineer";
        private const string ReadoutNamespace = "KerbalEngineer.Flight.Readouts.";

        /// <summary>The mod's own text for a number it cannot give.</summary>
        internal const string NoNumber = "--";

        internal static readonly KerbalEngineerWatch Live =
            new KerbalEngineerWatch(AccessTools.TypeByName, warnWhenUnknown: true);

        /// <summary>Whose number a readout shows while the camera drone is the active vessel.</summary>
        internal enum Source
        {
            /// <summary>Right on the drone, with the fields lent to it, while it follows a ship.</summary>
            Ship,
            /// <summary>The watched ship's throttle.</summary>
            Throttle,
            /// <summary>Needs the real ship: its parts, its fuel or the forces on it.</summary>
            Unknown,
            /// <summary>Not about a ship: the planet, a clock, a separator.</summary>
            NotAShip,
        }

        // The mod's Vessel readouts that read the path or the attitude. Any other one, a new one
        // of a later version too, reads parts and shows no number.
        private static readonly HashSet<string> VesselReadoutsOfThePath = new HashSet<string>
        {
            "AngleOfAttack", "AngleOfDisplacement", "AngleOfSideslip", "Glideslope", "Gravity", "Heading",
            "HeadingRate", "Name", "Pitch", "PitchRate", "Roll", "RollRate",
        };

        // The mod's Surface readouts that read parts or forces.
        private static readonly HashSet<string> SurfaceReadoutsOfTheParts = new HashSet<string>
        {
            "AtmosphericEfficiency", "GeeForce", "TerminalVelocity",
        };

        private readonly Dictionary<Type, Source> sources = new Dictionary<Type, Source>();
        private readonly Func<bool> kerbalLimited;
        private string shown;
        private string accessRecordingId;
        private bool accessKerbalLimited;
        private bool access;

        internal readonly MethodBase[] ReadingMethods;
        internal readonly MethodBase[] TextLines;
        internal readonly MethodBase PlainLine;
        internal readonly MethodBase DrawnLine;
        internal readonly MethodBase Displayable;
        internal readonly MethodBase RendezvousUpdate;
        internal readonly AccessTools.FieldRef<ITargetable> TrackingSource;

        /// <summary>Whether the mod is loaded in the shape this class was written against.</summary>
        internal readonly bool Known;

        internal KerbalEngineerWatch(Func<string, Type> findType, bool warnWhenUnknown)
        {
            Type core = findType(KerbalEngineerSwitch.CoreTypeName);
            if (core == null) return;
            Type section = findType(SectionTypeName);
            Type readout = findType(ReadoutTypeName);
            Type rendezvous = findType(RendezvousTypeName);
            ReadingMethods = new[] { Method(core, "Update"), Method(core, "FixedUpdate"), Method(section, "Draw") };
            Displayable = Getter(core, "IsDisplayable");
            MethodInfo limited = Getter(core, "IsKerbalLimited");
            kerbalLimited = limited != null ? (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), limited, false) : null;
            var text = new List<MethodBase>();
            foreach (MethodInfo m in readout != null ? AccessTools.GetDeclaredMethods(readout) : new List<MethodInfo>())
            {
                if (m.Name != "DrawLine") continue;
                if (HasParameter(m, "value", typeof(string)) && HasParameter(m, "section", null)) text.Add(m);
                if (HasParameter(m, "drawAction", typeof(Action)) && HasParameter(m, "section", null)) DrawnLine = m;
            }
            TextLines = text.ToArray();
            PlainLine = text.Find(m => m.GetParameters().Length == 2);
            RendezvousUpdate = Method(rendezvous, "Update");
            FieldInfo source = rendezvous != null ? AccessTools.DeclaredField(rendezvous, "TrackingStationSource") : null;
            if (source != null && source.IsStatic && source.FieldType == typeof(ITargetable))
                TrackingSource = AccessTools.StaticFieldRefAccess<ITargetable>(source);

            Known = Array.TrueForAll(ReadingMethods, m => m != null) && Displayable != null && kerbalLimited != null
                && TextLines.Length == 2 && PlainLine != null && DrawnLine != null && RendezvousUpdate != null && TrackingSource != null;
            if (!Known && warnWhenUnknown)
                ParsekLog.Warn(KerbalEngineerSwitch.Tag,
                    "Kerbal Engineer has another shape than the version read: while a far replay is watched it shows the camera's numbers");
        }

        private static MethodInfo Method(Type type, string name)
            => type != null ? AccessTools.DeclaredMethod(type, name, Type.EmptyTypes) : null;

        private static MethodInfo Getter(Type type, string name)
        {
            PropertyInfo property = type != null ? AccessTools.DeclaredProperty(type, name) : null;
            MethodInfo getter = property != null ? property.GetGetMethod(true) : null;
            return getter != null && getter.IsStatic && getter.ReturnType == typeof(bool) ? getter : null;
        }

        private static bool HasParameter(MethodInfo method, string name, Type type)
            => Array.Exists(method.GetParameters(), p => p.Name == name && (type == null || p.ParameterType == type));

        internal Source SourceOf(Type readout)
        {
            if (!sources.TryGetValue(readout, out Source source))
                sources[readout] = source = Classify(readout.FullName);
            return source;
        }

        /// <summary>Pure: the source of a readout by its full type name.</summary>
        internal static Source Classify(string typeName)
        {
            if (typeName == null || !typeName.StartsWith(ReadoutNamespace, StringComparison.Ordinal))
                return Source.NotAShip; // another mod's readout
            string[] path = typeName.Substring(ReadoutNamespace.Length).Split('.');
            switch (path[0])
            {
                case "Orbital":
                case "Rendezvous":
                    return Source.Ship;
                case "Surface":
                    return SurfaceReadoutsOfTheParts.Contains(path[path.Length - 1]) ? Source.Unknown : Source.Ship;
                case "Vessel":
                    if (path[path.Length - 1] == "Throttle") return Source.Throttle;
                    return VesselReadoutsOfThePath.Contains(path[path.Length - 1]) ? Source.Ship : Source.Unknown;
                case "Thermal":
                    return Source.Unknown;
                default:
                    return Source.NotAShip;
            }
        }

        /// <summary>Pure: the text of one line. <paramref name="following"/>: the drone follows a ship.</summary>
        internal static string LineText(Source source, bool following, float? throttle, string own)
        {
            switch (source)
            {
                case Source.NotAShip: return own;
                case Source.Ship: return following ? own : NoNumber;
                case Source.Throttle:
                    return following && throttle.HasValue
                        ? throttle.Value.ToString("0%", CultureInfo.InvariantCulture) : NoNumber;
                default: return NoNumber;
            }
        }

        /// <summary>
        /// The mod's career rule for the active vessel, read on the watched ship: an Engineer aboard,
        /// or a part with the mod's module. (Its third way in, the Tracking Station's level, is about
        /// no ship and is the mod's own answer already.)
        /// </summary>
        internal static bool ShipHasAccess(ConfigNode snapshot, bool kerbalLimited, Func<string, bool> isEngineer)
        {
            if (snapshot == null) return false;
            foreach (ConfigNode part in snapshot.GetNodes("PART"))
                foreach (ConfigNode module in part.GetNodes("MODULE"))
                    if (module.GetValue("name") == EngineerModuleName) return true;
            return kerbalLimited && CrewReservationManager.ExtractCrewFromSnapshot(snapshot).Exists(n => isEngineer(n));
        }

        internal bool WatchedShipHasAccess(string recordingId, ConfigNode snapshot, Func<string, bool> isEngineer)
        {
            bool limited = kerbalLimited();
            if (snapshot == null || recordingId == null) return false;
            if (recordingId != accessRecordingId || limited != accessKerbalLimited)
            {
                access = ShipHasAccess(snapshot, limited, isEngineer);
                accessRecordingId = recordingId;
                accessKerbalLimited = limited;
                ParsekLog.Info(KerbalEngineerSwitch.Tag,
                    $"career access of the watched ship rec={recordingId} shown={access} engineerCounts={limited}");
            }
            return access;
        }

        /// <summary>One line per change of the ship the mod shows.</summary>
        internal void NoteShown(bool droneActive, bool following, in WatchedShipReadings ship)
        {
            string now = !droneActive ? null : following ? ship.RecordingId ?? "(none)" : NoNumber;
            if (now == shown) return;
            shown = now;
            ParsekLog.Info(KerbalEngineerSwitch.Tag,
                now == null ? "readouts back on the ship flown"
                : following ? $"readouts show the watched ship rec={now} vessel='{ship.ShipName}'"
                : "readouts blank: the camera follows no ship");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryReadWatchedShip(out WatchedShipReadings ship)
        {
            ship = default(WatchedShipReadings);
            ParsekFlight flight = ParsekFlight.Instance;
            return flight != null && flight.FarWatch != null && flight.FarWatch.TryReadWatchedShip(out ship);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float? WatchedThrottle()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            return flight != null && flight.WatchMode != null ? flight.WatchMode.WatchedShipThrottle() : null;
        }
    }

    /// <summary>
    /// The watched ship's values in the drone's fields for the length of one call of the mod, so
    /// that the mod's own readouts, units and maximums work on them. The physics tick writes the
    /// drone's fields again, so nothing of stock ever reads the lent ones.
    /// </summary>
    internal struct LentVesselFields
    {
        internal Vessel Drone;
        private double altitude, terrainAltitude, verticalSpeed, horizontalSrfSpeed;
        private bool landed, splashed;
        private Vessel.Situations situation;
        private string vesselName;

        internal static LentVesselFields Lend(Vessel drone, in WatchedShipReadings ship)
        {
            var own = new LentVesselFields
            {
                Drone = drone,
                altitude = drone.altitude,
                terrainAltitude = drone.terrainAltitude,
                verticalSpeed = drone.verticalSpeed,
                horizontalSrfSpeed = drone.horizontalSrfSpeed,
                landed = drone.Landed,
                splashed = drone.Splashed,
                situation = drone.situation,
                vesselName = drone.vesselName,
            };
            drone.altitude = ship.Altitude;
            drone.terrainAltitude = ship.Altitude - ship.HeightAboveSurface;
            drone.verticalSpeed = ship.VerticalSpeed;
            drone.horizontalSrfSpeed = ship.HorizontalSpeed;
            drone.vesselName = ship.ShipName ?? KerbalEngineerWatch.NoNumber;
            if (ship.OnSurface)
            {
                drone.Landed = !ship.OverWater;
                drone.Splashed = ship.OverWater;
                drone.situation = ship.OverWater ? Vessel.Situations.SPLASHED : Vessel.Situations.LANDED;
            }
            return own;
        }

        internal void GiveBack()
        {
            if (ReferenceEquals(Drone, null)) return;
            Drone.altitude = altitude;
            Drone.terrainAltitude = terrainAltitude;
            Drone.verticalSpeed = verticalSpeed;
            Drone.horizontalSrfSpeed = horizontalSrfSpeed;
            Drone.Landed = landed;
            Drone.Splashed = splashed;
            Drone.situation = situation;
            Drone.vesselName = vesselName;
        }
    }

    /// <summary>
    /// Lends the drone the watched ship's values while the mod computes (<c>Update</c>,
    /// <c>FixedUpdate</c>) and while it draws a section, docked or floating.
    /// </summary>
    [HarmonyPatch]
    internal static class KerbalEngineerWatchShipPatch
    {
        static bool Prepare() => KerbalEngineerWatch.Live.Known;

        static IEnumerable<MethodBase> TargetMethods() => KerbalEngineerWatch.Live.ReadingMethods;

        static void Prefix(out LentVesselFields __state)
        {
            __state = default(LentVesselFields);
            if (ParsekGameModeGate.CheckInert("KerbalEngineerWatchShipPatch.Prefix")) return; // S9 game-mode gate
            bool droneActive = CameraDrone.IsActive();
            var ship = default(WatchedShipReadings);
            bool following = droneActive && KerbalEngineerWatch.TryReadWatchedShip(out ship);
            KerbalEngineerWatch.Live.NoteShown(droneActive, following, ship);
            // A pending "Switch to Target" changes the active vessel inside the mod's Update.
            if (!following || KerbalEngineerSwitchPatch.IsRequestPending) return;
            __state = LentVesselFields.Lend(FlightGlobals.ActiveVessel, ship);
            ParsekLog.VerboseRateLimited(KerbalEngineerSwitch.Tag, "ker-watched-ship", string.Format(
                CultureInfo.InvariantCulture,
                "watched ship lent: alt={0:F1} height={1:F1} vertical={2:F1} horizontal={3:F1} onSurface={4} water={5}",
                ship.Altitude, ship.HeightAboveSurface, ship.VerticalSpeed, ship.HorizontalSpeed,
                ship.OnSurface, ship.OverWater), 5.0);
        }

        static Exception Finalizer(Exception __exception, LentVesselFields __state)
        {
            __state.GiveBack();
            return __exception;
        }
    }

    /// <summary>The text of one line of the mod (<see cref="KerbalEngineerWatch.LineText"/>).</summary>
    [HarmonyPatch]
    internal static class KerbalEngineerWatchLinePatch
    {
        static bool Prepare() => KerbalEngineerWatch.Live.Known;

        static IEnumerable<MethodBase> TargetMethods() => KerbalEngineerWatch.Live.TextLines;

        static void Prefix(object __instance, ref string value)
        {
            if (ParsekGameModeGate.CheckInert("KerbalEngineerWatchLinePatch.Prefix")) return; // S9 game-mode gate
            if (!CameraDrone.IsActive()) return;
            KerbalEngineerWatch.Source source = KerbalEngineerWatch.Live.SourceOf(__instance.GetType());
            value = KerbalEngineerWatch.LineText(source, KerbalEngineerWatch.TryReadWatchedShip(out _),
                source == KerbalEngineerWatch.Source.Throttle ? KerbalEngineerWatch.WatchedThrottle() : null, value);
        }
    }

    /// <summary>A line the mod draws itself (G-Force with its button) becomes a plain "--" line.</summary>
    [HarmonyPatch]
    internal static class KerbalEngineerWatchDrawnLinePatch
    {
        static bool Prepare() => KerbalEngineerWatch.Live.Known;

        static MethodBase TargetMethod() => KerbalEngineerWatch.Live.DrawnLine;

        static bool Prefix(object __instance, object section)
        {
            if (ParsekGameModeGate.CheckInert("KerbalEngineerWatchDrawnLinePatch.Prefix")) return true; // S9 game-mode gate
            if (!CameraDrone.IsActive()
                || KerbalEngineerWatch.Live.SourceOf(__instance.GetType()) != KerbalEngineerWatch.Source.Unknown)
                return true;
            KerbalEngineerWatch.Live.PlainLine.Invoke(__instance, new[] { KerbalEngineerWatch.NoNumber, section });
            return false;
        }
    }

    /// <summary>
    /// In a career the mod shows itself only for a ship with an Engineer or one of its parts. The
    /// drone has neither, so the watched ship is asked.
    /// </summary>
    [HarmonyPatch]
    internal static class KerbalEngineerWatchAccessPatch
    {
        static bool Prepare() => KerbalEngineerWatch.Live.Known;

        static MethodBase TargetMethod() => KerbalEngineerWatch.Live.Displayable;

        static void Postfix(ref bool __result)
        {
            if (__result) return;
            if (ParsekGameModeGate.CheckInert("KerbalEngineerWatchAccessPatch.Postfix")) return; // S9 game-mode gate
            if (!CameraDrone.IsActive() || !IsInterfaceShown()) return;
            if (!KerbalEngineerWatch.TryReadWatchedShip(out WatchedShipReadings ship)) return;
            Recording rec = ParsekFlight.Instance.FarWatch.WatchedRecording;
            __result = KerbalEngineerWatch.Live.WatchedShipHasAccess(
                ship.RecordingId, GhostVisualBuilder.GetGhostSnapshot(rec), IsEngineer);
        }

        // The mod hides under F2 whatever the ship carries.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsInterfaceShown() => MainCanvasUtil.MainCanvas != null && MainCanvasUtil.MainCanvas.enabled;

        private static bool IsEngineer(string kerbal)
        {
            KerbalRoster roster = HighLogic.CurrentGame != null ? HighLogic.CurrentGame.CrewRoster : null;
            ProtoCrewMember member = roster != null ? roster[kerbal] : null;
            return member != null && member.experienceTrait != null
                && member.experienceTrait.TypeName == KerbalEngineerWatch.EngineerTraitName;
        }
    }

    /// <summary>
    /// In the Tracking Station the mod keeps the ship picked as its reference in a static. A replay's
    /// map vessel is taken away where the flight ends or leaves its orbit, and the mod would go on
    /// showing the numbers of an orbit nobody flies: without a reference it takes the ship in focus.
    /// </summary>
    [HarmonyPatch]
    internal static class KerbalEngineerWatchSourcePatch
    {
        static bool Prepare() => KerbalEngineerWatch.Live.Known;

        static MethodBase TargetMethod() => KerbalEngineerWatch.Live.RendezvousUpdate;

        static void Prefix()
        {
            if (ParsekGameModeGate.CheckInert("KerbalEngineerWatchSourcePatch.Prefix")) return; // S9 game-mode gate
            if (KerbalEngineerWatch.Live.TrackingSource() is Vessel ship && ship == null)
            {
                KerbalEngineerWatch.Live.TrackingSource() = null;
                ParsekLog.Info(KerbalEngineerSwitch.Tag, "Tracking Station reference dropped: its vessel is gone");
            }
        }
    }
}
