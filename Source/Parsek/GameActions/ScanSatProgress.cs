using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The coverage of one body's SCANsat map, as SCANsat keeps it: one short per degree cell
    /// (360 x 180), each bit one kind of scan (altimetry, biome, anomalies, resources, ...).
    /// Scanning only ever sets bits, so a coverage is an absolute set and OR is its merge. Pure.
    /// </summary>
    internal static class ScanSatCoverage
    {
        internal const int Cells = 360 * 180;
        private const int PlaneBytes = Cells / 8;
        private const byte FormatVersion = 1;

        /// <summary>The bits set in <paramref name="live"/> and not in <paramref name="known"/>
        /// (null: none), or null when there are fewer than <paramref name="smallest"/>.</summary>
        internal static short[] Missing(short[] known, short[] live, int smallest)
        {
            short[] result = null;
            int bits = 0;
            for (int i = 0; i < Cells; i++)
            {
                int fresh = known == null ? live[i] & 0xFFFF : live[i] & ~known[i] & 0xFFFF;
                if (fresh == 0)
                    continue;
                if (result == null)
                    result = new short[Cells];
                result[i] = (short)fresh;
                for (; fresh != 0; fresh &= fresh - 1)
                    bits++;
            }
            return bits >= smallest ? result : null;
        }

        /// <summary>True when a bit of <paramref name="known"/> is gone from <paramref name="live"/>.</summary>
        internal static bool HasLost(short[] known, short[] live)
        {
            for (int i = 0; i < Cells; i++)
            {
                if ((known[i] & ~live[i]) != 0)
                    return true;
            }
            return false;
        }

        internal static short[] Union(short[] a, short[] b)
        {
            var result = (short[])(a ?? b).Clone();
            if (a != null && b != null)
            {
                for (int i = 0; i < Cells; i++)
                    result[i] |= b[i];
            }
            return result;
        }

        /// <summary>
        /// Version byte, the mask of the scan kinds present (2 bytes, little-endian), then one
        /// bitmap of 8100 bytes per kind present, lowest bit first; deflated as text
        /// (<see cref="ModProgressRows.PackBytes"/>).
        /// </summary>
        internal static string Encode(short[] coverage)
        {
            int mask = 0;
            for (int i = 0; i < Cells; i++)
                mask |= coverage[i] & 0xFFFF;
            int planes = 0;
            for (int m = mask; m != 0; m &= m - 1)
                planes++;
            var bytes = new byte[3 + planes * PlaneBytes];
            bytes[0] = FormatVersion;
            bytes[1] = (byte)mask;
            bytes[2] = (byte)(mask >> 8);
            int at = 3;
            for (int bit = 0; bit < 16; bit++)
            {
                if ((mask & (1 << bit)) == 0)
                    continue;
                for (int i = 0; i < Cells; i++)
                {
                    if ((coverage[i] & (1 << bit)) != 0)
                        bytes[at + (i >> 3)] |= (byte)(1 << (i & 7));
                }
                at += PlaneBytes;
            }
            return ModProgressRows.PackBytes(bytes);
        }

        /// <summary>The reverse of <see cref="Encode"/>; null for a damaged or newer text.</summary>
        internal static short[] Decode(string text)
        {
            byte[] bytes;
            if (!ModProgressRows.TryUnpackBytes(text, out bytes) || bytes.Length < 3 || bytes[0] != FormatVersion)
                return null;
            int mask = bytes[1] | (bytes[2] << 8);
            int planes = 0;
            for (int m = mask; m != 0; m &= m - 1)
                planes++;
            if (bytes.Length != 3 + planes * PlaneBytes)
                return null;
            var coverage = new short[Cells];
            int at = 3;
            for (int bit = 0; bit < 16; bit++)
            {
                if ((mask & (1 << bit)) == 0)
                    continue;
                for (int b = 0; b < PlaneBytes; b++)
                {
                    // Most of a row is empty map, and every past row is read at each load.
                    for (int set = bytes[at + b], i = b << 3; set != 0; set >>= 1, i++)
                    {
                        if ((set & 1) != 0)
                            coverage[i] |= (short)(1 << bit);
                    }
                }
                at += PlaneBytes;
            }
            return coverage;
        }
    }

    /// <summary>
    /// SCANsat's maps for <see cref="ModProgressKeeper"/> (docs/dev/mod-compatibility-notes.md,
    /// "SCANsat"). A subject is a body, its state the coverage. No flight owns coverage, not even
    /// one its own satellite made: SCANsat keeps one map per body and does not say which vessel
    /// saw a cell. SCANsat is reached by reflection only; members read in SCANsat 22.3.
    /// </summary>
    internal sealed class ScanSatProgressAdapter : IModProgressAdapter
    {
        internal static readonly ScanSatProgressAdapter Instance = new ScanSatProgressAdapter();

        internal const string AssemblyName = "SCANsat";

        /// <summary>Set bits a row of its own needs: 4 % of one kind of map. Less waits for the
        /// next save.</summary>
        internal const int SmallestRowBits = ScanSatCoverage.Cells / 25;

        private const BindingFlags AnyMember =
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>SCANsat's members; null fields never happen, a missing one leaves Api null.</summary>
        internal sealed class Api
        {
            internal PropertyInfo Controller;
            internal FieldInfo Loaded;
            internal PropertyInfo AllData;
            internal MethodInfo AddBody;
            internal ConstructorInfo NewData;
            internal PropertyInfo Coverage;
            internal PropertyInfo Body;
            internal MethodInfo RefreshPercentages;
            internal MethodInfo RegisterSensor;
        }

        private bool resolved;
        private Api api;
        private short[] scratch;

        public string ModId => "SCANsat";

        public bool TryReadLive(out Dictionary<string, object> state)
        {
            state = null;
            object controller = LiveController();
            if (controller == null)
                return false;
            state = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (object data in (IEnumerable)api.AllData.GetValue(controller, null))
            {
                var body = data == null ? null : api.Body.GetValue(data, null) as CelestialBody;
                var coverage = data == null ? null : api.Coverage.GetValue(data, null) as short[,];
                if (body == null || coverage == null)
                    continue;
                if (HasKnownSize(coverage, body.bodyName))
                    state[body.bodyName] = coverage;
            }
            return true;
        }

        public object Diff(string subject, object known, object live, bool everything)
        {
            return ScanSatCoverage.Missing((short[])known, Flat(live), everything ? 1 : SmallestRowBits);
        }

        public bool IsCleared(string subject, object known, object live)
        {
            return ScanSatCoverage.HasLost((short[])known, Flat(live));
        }

        public object Merge(object a, object b)
        {
            // Flat reuses one buffer, so a live map is only ever one of the two.
            return ScanSatCoverage.Union(a == null ? null : Flat(a), b == null ? null : Flat(b));
        }

        public string Encode(object state) => ScanSatCoverage.Encode((short[])state);

        public bool TryDecode(string text, out object state)
        {
            state = ScanSatCoverage.Decode(text);
            return state != null;
        }

        public ModProgressOwner Owner(string subject, object delta) => ModProgressOwner.NoFlight;

        public string Label(string subject, object delta) => null;

        public int MergeIntoLive(IDictionary<string, object> states)
        {
            object controller = LiveController();
            if (controller == null)
                return 0;
            Dictionary<string, object> dataByBody = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (object data in (IEnumerable)api.AllData.GetValue(controller, null))
            {
                var body = data == null ? null : api.Body.GetValue(data, null) as CelestialBody;
                if (body != null)
                    dataByBody[body.bodyName] = data;
            }

            int changed = 0;
            foreach (KeyValuePair<string, object> kv in states)
            {
                object data;
                if (!dataByBody.TryGetValue(kv.Key, out data))
                {
                    CelestialBody body = FindBody(kv.Key);
                    if (body == null)
                    {
                        ParsekLog.WarnRateLimited(ModProgressRows.Tag, "scansat-no-body|" + kv.Key,
                            $"SCANsat: map of '{kv.Key}' not given back: this game has no such body", 300.0);
                        continue;
                    }
                    data = api.NewData.Invoke(new object[] { body });
                    api.AddBody.Invoke(controller, new[] { body, data });
                }
                var live = api.Coverage.GetValue(data, null) as short[,];
                if (live == null || !HasKnownSize(live, kv.Key))
                    continue;
                int added = MergeCells(live, (short[])kv.Value);
                if (added == 0)
                    continue;
                changed++;
                api.RefreshPercentages.Invoke(data, null);
                ParsekLog.Verbose(ModProgressRows.Tag,
                    $"SCANsat: map of '{kv.Key}' given back, cells changed={added.ToString(IC)}");
            }
            return changed;
        }

        /// <summary>A vessel Parsek spawned at the end of its replay goes on making progress: its
        /// scanners are switched on in the mod. Never fails the spawn.</summary>
        internal void OnVesselSpawned(Vessel vessel, string context)
        {
            try
            {
                int scanners = RegisterRunningScanners(vessel);
                if (scanners > 0)
                    ParsekLog.Info(ModProgressRows.Tag, string.Format(IC,
                        "SCANsat: {0} running scanner(s) of spawned '{1}' pid={2} registered ({3})",
                        scanners, vessel.vesselName, vessel.persistentId, context));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(ModProgressRows.Tag,
                    $"SCANsat: scanners of a spawned vessel not registered ({context}): {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Registers the running scanners of a vessel Parsek spawned. SCANsat registers a
        /// vessel's scanners itself only when the vessel is loaded, so a satellite that spawns
        /// unloaded at the end of its replay would scan nothing until the player visited it.
        /// Returns how many were registered.
        /// </summary>
        internal int RegisterRunningScanners(Vessel vessel)
        {
            if (vessel == null || vessel.loaded || vessel.protoVessel == null || LiveController() == null)
                return 0;
            int registered = 0;
            List<ProtoPartSnapshot> parts = vessel.protoVessel.protoPartSnapshots;
            for (int p = 0; p < parts.Count; p++)
            {
                ProtoPartSnapshot part = parts[p];
                for (int m = 0; m < part.modules.Count; m++)
                {
                    ProtoPartModuleSnapshot module = part.modules[m];
                    if (!IsRunningScanner(module.moduleName, module.moduleValues) || part.partInfo?.partPrefab == null)
                        continue;
                    if ((bool)api.RegisterSensor.Invoke(null, new object[] { vessel, module, part.partInfo.partPrefab }))
                        registered++;
                }
            }
            return registered;
        }

        /// <summary>Pure: a saved SCANsat scanner module that is switched on.</summary>
        internal static bool IsRunningScanner(string moduleName, ConfigNode values)
        {
            bool scanning;
            return (moduleName == "SCANsat" || moduleName == "ModuleSCANresourceScanner")
                && values != null && bool.TryParse(values.GetValue("scanning"), out scanning) && scanning;
        }

        /// <summary>Whether a live map has a cell per degree. One of another size (a SCANsat with a finer
        /// map) is left alone, with one line for the body.</summary>
        internal static bool HasKnownSize(short[,] live, string bodyName)
        {
            if (live.Length == ScanSatCoverage.Cells)
                return true;
            ParsekLog.WarnRateLimited(ModProgressRows.Tag, "scansat-map-size|" + bodyName, string.Format(IC,
                "SCANsat: map of '{0}' is {1} x {2} cells, not 360 x 180: it is not kept on the timeline",
                bodyName, live.GetLength(0), live.GetLength(1)), 300.0);
            return false;
        }

        /// <summary>ORs <paramref name="add"/> into the live map; returns the cells changed.</summary>
        internal static int MergeCells(short[,] live, short[] add)
        {
            int columns = live.GetLength(0);
            int rows = live.GetLength(1);
            int changed = 0;
            for (int x = 0; x < columns; x++)
            {
                for (int y = 0; y < rows; y++)
                {
                    short merged = (short)(live[x, y] | add[x * rows + y]);
                    if (merged == live[x, y])
                        continue;
                    live[x, y] = merged;
                    changed++;
                }
            }
            return changed;
        }

        /// <summary>A live map copied into the scratch buffer (row by row, SCANsat's own array
        /// order); a coverage of ours as it is.</summary>
        private short[] Flat(object state)
        {
            var live = state as short[,];
            if (live == null)
                return (short[])state;
            if (scratch == null)
                scratch = new short[ScanSatCoverage.Cells];
            Buffer.BlockCopy(live, 0, scratch, 0, scratch.Length * sizeof(short));
            return scratch;
        }

        private static CelestialBody FindBody(string bodyName)
        {
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            for (int i = 0; bodies != null && i < bodies.Count; i++)
            {
                if (bodies[i] != null && bodies[i].bodyName == bodyName)
                    return bodies[i];
            }
            return null;
        }

        /// <summary>SCANsat's scenario module once it has read its save; null without the mod, in
        /// the editor, and between a scene's start and its load. SCANsat never clears its own
        /// reference, so a destroyed one is read as none.</summary>
        internal object LiveController()
        {
            if (!resolved)
            {
                resolved = true;
                api = ResolveApi();
            }
            if (api == null)
                return null;
            object controller = api.Controller.GetValue(null, null);
            return IsAlive(controller) && (bool)api.Loaded.GetValue(controller) ? controller : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsAlive(object controller) => controller is UnityEngine.Object o && o != null;

        private static Api ResolveApi()
        {
            Assembly assembly = LoadedMods.Find(AssemblyName)?.assembly;
            if (assembly == null)
            {
                ParsekLog.Verbose(ModProgressRows.Tag, "SCANsat is not installed");
                return null;
            }
            return ResolveApi(assembly);
        }

        /// <summary>Every member in one go: with one missing (another SCANsat version) the maps
        /// are left alone and one line says which.</summary>
        private static Api ResolveApi(Assembly assembly)
        {
            Api found = FindApi(assembly.GetType("SCANsat.SCANcontroller"), assembly.GetType("SCANsat.SCAN_Data.SCANdata"),
                assembly.GetType("SCANsat.SCANUtil"), out List<string> missing);
            if (missing.Count > 0)
            {
                ParsekLog.Warn(ModProgressRows.Tag,
                    $"SCANsat {assembly.GetName().Version}: members not found ({string.Join(", ", missing.ToArray())}) - " +
                    "its maps are not kept on the timeline");
                return null;
            }
            ParsekLog.Info(ModProgressRows.Tag, $"SCANsat {assembly.GetName().Version} found: its maps are kept on the timeline");
            return found;
        }

        /// <summary>The members the maps are kept with, and what this SCANsat lacks of them.</summary>
        internal static Api FindApi(Type controller, Type data, Type util, out List<string> missing)
        {
            var found = new Api
            {
                Controller = controller?.GetProperty("controller", AnyMember),
                Loaded = controller?.GetField("loaded", AnyMember),
                AllData = controller?.GetProperty("GetAllData", AnyMember),
                AddBody = data == null ? null : controller?.GetMethod("addToBodyData", AnyMember, null, new[] { typeof(CelestialBody), data }, null),
                NewData = data?.GetConstructor(AnyMember & ~BindingFlags.Static, null, new[] { typeof(CelestialBody) }, null),
                Coverage = data?.GetProperty("Coverage", AnyMember),
                Body = data?.GetProperty("Body", AnyMember),
                RefreshPercentages = data?.GetMethod("updateCoverage", AnyMember, null, Type.EmptyTypes, null),
                RegisterSensor = util?.GetMethod("registerSensorExternal", AnyMember, null,
                    new[] { typeof(Vessel), typeof(ProtoPartModuleSnapshot), typeof(Part) }, null),
            };
            missing = new List<string>();
            foreach (FieldInfo field in typeof(Api).GetFields(AnyMember))
            {
                if (field.GetValue(found) == null)
                    missing.Add(field.Name);
            }
            if (found.Coverage != null && found.Coverage.PropertyType != typeof(short[,]))
                missing.Add("Coverage as short[,]");
            return found;
        }
    }
}
