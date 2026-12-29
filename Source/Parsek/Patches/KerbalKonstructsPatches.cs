using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Kerbal Konstructs hooks (launch sites and buildings added by configs), resolved by type name
    /// so Parsek has no compile-time reference to the mod. Shapes read from the decompiled version
    /// 1.12.3.0 (docs/dev/mod-compatibility-notes.md, "Kerbal Konstructs"):
    /// <list type="bullet">
    /// <item><c>BaseManager.drawBaseManagerWindow(int)</c> and
    /// <c>BaseBossFlight.DrawBaseManagerWindow(int)</c>: the two windows whose Open and Close
    /// buttons call <c>LaunchSiteManager.OpenLaunchSite</c> / <c>CloseLaunchSite</c> and then charge
    /// or refund under stock's <c>Cheating</c> reason, in one call.</item>
    /// <item><c>KerbalKonstructs.OnProcessRecoveryProcessing(ProtoVessel, MissionRecoveryDialog,
    /// float)</c>: when an open site is nearer than the KSC, pays a second amount under
    /// <c>VesselRecovery</c> after stock's own payout.</item>
    /// <item><c>LaunchSiteManager.OpenLaunchSite</c> and <c>KSCManager.RepairAllBuildings</c>: stand
    /// a destroyed building up again through <c>DestructibleBuilding.Reset()</c>, which fires no
    /// event.</item>
    /// </list>
    /// When the mod is not loaded each patch class's <c>Prepare</c> answers false and Harmony skips
    /// it without an error.
    /// </summary>
    internal static class KerbalKonstructsCompat
    {
        internal const string Tag = "KerbalKonstructs";
        internal const string ModName = "Kerbal Konstructs";
        internal const string AssemblyName = "KerbalKonstructs";
        internal const string MainTypeName = "KerbalKonstructs.KerbalKonstructs";
        internal const string SiteManagerTypeName = "KerbalKonstructs.Core.LaunchSiteManager";
        internal const string SiteTypeName = "KerbalKonstructs.Core.KKLaunchSite";
        internal const string DatabaseTypeName = "KerbalKonstructs.Core.StaticDatabase";
        internal const string InstanceTypeName = "KerbalKonstructs.Core.StaticInstance";
        internal const string ModelTypeName = "KerbalKonstructs.Core.StaticModel";
        internal const string BaseWindowTypeName = "KerbalKonstructs.UI.BaseManager";
        internal const string FlightWindowTypeName = "KerbalKonstructs.UI.BaseBossFlight";
        internal const string KscWindowTypeName = "KerbalKonstructs.UI2.KSCManager";

        internal const string RecoveryMethod = "OnProcessRecoveryProcessing";
        internal const string OpenSiteMethod = "OpenLaunchSite";
        internal const string CloseSiteMethod = "CloseLaunchSite";
        internal const string RepairAllMethod = "RepairAllBuildings";
        internal const string BaseWindowMethod = "drawBaseManagerWindow";
        internal const string FlightWindowMethod = "DrawBaseManagerWindow";
        internal const string SiteNameField = "LaunchSiteName";

        /// <summary>What the mod puts in the title of a model whose config names none.</summary>
        internal const string UntitledModel = "No Titel Set";

        /// <summary>The depth the open site window's scope closes to; negative outside one.</summary>
        private static int windowDepth = -1;

        /// <summary>The Prepare answer: the mod is there. Says once why it is not.</summary>
        internal static bool IsLoaded(string patchName)
        {
            if (AccessTools.TypeByName(MainTypeName) != null)
                return true;
            ParsekLog.VerboseRateLimited(Tag, "absent",
                LoadedMods.DescribeMissingType(ModName, MainTypeName, AssemblyName) + " - " + patchName
                + " and the other Kerbal Konstructs hooks are skipped", 60.0);
            return false;
        }

        /// <summary>The declared method of a mod type with that many arguments, or null.</summary>
        internal static MethodInfo FindMethod(Type type, string name, int arguments)
        {
            if (type == null)
                return null;
            foreach (MethodInfo m in AccessTools.GetDeclaredMethods(type))
                if (m.Name == name && m.GetParameters().Length == arguments)
                    return m;
            return null;
        }

        /// <summary>The found ones of (type, method, argument count), with a log line for the rest.</summary>
        internal static List<MethodBase> Resolve(string what, params object[] typeMethodCount)
        {
            var found = new List<MethodBase>();
            for (int i = 0; i + 2 < typeMethodCount.Length; i += 3)
            {
                string typeName = (string)typeMethodCount[i];
                string method = (string)typeMethodCount[i + 1];
                MethodInfo m = FindMethod(AccessTools.TypeByName(typeName), method, (int)typeMethodCount[i + 2]);
                if (m != null)
                    found.Add(m);
                else
                    ParsekLog.Warn(Tag, "Kerbal Konstructs is loaded but " + typeName + "." + method
                        + " was not found - " + what + " is not followed there");
            }
            ParsekLog.Info(Tag, "Hooks resolved for " + what + ": " + found.Count + " of "
                + (typeMethodCount.Length / 3));
            return found;
        }

        // ---------------- money ----------------

        internal static void EnterSiteWindow()
        {
            windowDepth = ModMoneyScope.Open(null);
        }

        internal static void ExitSiteWindow()
        {
            if (windowDepth >= 0)
                ModMoneyScope.CloseTo(windowDepth);
            windowDepth = -1;
        }

        /// <summary>
        /// A site was opened or closed. Inside one of the mod's site windows the money follows in the
        /// same call, so the scope opened here lasts until the window's method returns. Outside one
        /// (another mod, a config) no money follows and nothing is opened.
        /// </summary>
        internal static void NoteSiteChange(string siteName, bool closed)
        {
            if (windowDepth < 0 || string.IsNullOrEmpty(siteName))
                return;
            string reason = ModMoneyScope.BuildReason(ModName, siteName, closed);
            ModMoneyScope.Open(reason, takesCheatReason: true);
            ParsekLog.Info(Tag, "Launch site '" + siteName + "' " + (closed ? "closed" : "opened")
                + " by the player - its money is filed as '" + reason + "'");
        }

        /// <summary>Pure: the ledger reason of the extra recovery payment for one vessel.</summary>
        internal static string RecoveryReason(string vesselName, uint rootFlightId)
        {
            return ModMoneyScope.BuildVesselReason(
                ModName, "recovery of " + (string.IsNullOrEmpty(vesselName) ? "a vessel" : vesselName), rootFlightId);
        }

        /// <summary>The site's name, or null when the mod's object has no such field.</summary>
        internal static string ReadSiteName(object site)
        {
            return ReadField(site, SiteNameField) as string;
        }

        private static object ReadField(object target, string name)
        {
            FieldInfo field = target != null ? AccessTools.Field(target.GetType(), name) : null;
            return field != null ? field.GetValue(target) : null;
        }

        // ---------------- buildings ----------------

        /// <summary>The added or stock buildings registered with the game that lie destroyed now.</summary>
        internal static List<DestructibleBuilding> DestroyedBuildings()
        {
            var destroyed = new List<DestructibleBuilding>();
            if (ScenarioDestructibles.protoDestructibles == null)
                return destroyed;
            foreach (ScenarioDestructibles.ProtoDestructible proto in ScenarioDestructibles.protoDestructibles.Values)
            {
                for (int i = 0; proto != null && proto.dBuildingRefs != null && i < proto.dBuildingRefs.Count; i++)
                {
                    DestructibleBuilding db = proto.dBuildingRefs[i];
                    if (db != null && db.IsDestroyed && !destroyed.Contains(db))
                        destroyed.Add(db);
                }
            }
            return destroyed;
        }

        /// <summary>
        /// Reports the buildings the mod just stood up again, so the ledger has their repair. Without
        /// it the ledger still holds the collapse as its last word on them, and the recalculation the
        /// site's price starts would knock the building down again at once.
        /// </summary>
        internal static void ReportStoodUp(List<DestructibleBuilding> destroyedBefore)
        {
            if (destroyedBefore == null || destroyedBefore.Count == 0)
                return;
            var ids = new List<string>();
            for (int i = 0; i < destroyedBefore.Count; i++)
                if (destroyedBefore[i] != null && !destroyedBefore[i].IsDestroyed
                    && !string.IsNullOrEmpty(destroyedBefore[i].id))
                    ids.Add(destroyedBefore[i].id);
            if (ids.Count == 0)
                return;
            ParsekLog.Info(Tag, "Stood up again by the mod: " + string.Join(", ", ids.ToArray()));
            FacilityRepairCapture.ReportStructuresResetTogether(ModName, ids);
        }

        /// <summary>
        /// The mod's name for a placed object: its launch site, else its model's title. Null when the
        /// object is not there any more or the mod changed shape.
        /// </summary>
        internal static string ReadObjectName(string objectId)
        {
            Type database = AccessTools.TypeByName(DatabaseTypeName);
            FieldInfo table = database != null ? AccessTools.Field(database, "instancedByUUID") : null;
            return ReadObjectName(table != null ? table.GetValue(null) as IDictionary : null, objectId);
        }

        /// <summary><see cref="ReadObjectName(string)"/> over the mod's table of placed objects.</summary>
        internal static string ReadObjectName(IDictionary instances, string objectId)
        {
            object instance = instances != null && objectId != null ? instances[objectId] : null;
            if (instance == null)
                return null;
            string site = ReadSiteName(ReadField(instance, "launchSite"));
            if (!string.IsNullOrEmpty(site))
                return site;
            string title = ReadField(ReadField(instance, "model"), "title") as string;
            return title == UntitledModel ? null : title;
        }

        internal static void ResetForTesting()
        {
            windowDepth = -1;
        }
    }

    /// <summary>The mod's two windows that open and close a launch site for money.</summary>
    [HarmonyPatch]
    internal static class KerbalKonstructsSiteWindowPatch
    {
        static bool Prepare()
        {
            return KerbalKonstructsCompat.IsLoaded(nameof(KerbalKonstructsSiteWindowPatch));
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return KerbalKonstructsCompat.Resolve("launch site prices",
                KerbalKonstructsCompat.BaseWindowTypeName, KerbalKonstructsCompat.BaseWindowMethod, 1,
                KerbalKonstructsCompat.FlightWindowTypeName, KerbalKonstructsCompat.FlightWindowMethod, 1);
        }

        static void Prefix()
        {
            if (ParsekGameModeGate.CheckInert("KerbalKonstructsSiteWindowPatch.Prefix")) return; // S9 game-mode gate
            KerbalKonstructsCompat.EnterSiteWindow();
        }

        static void Finalizer()
        {
            KerbalKonstructsCompat.ExitSiteWindow();
        }
    }

    /// <summary>
    /// A launch site is opened: names the price that follows, and files the repair of a building the
    /// mod stands up again with it.
    /// </summary>
    [HarmonyPatch]
    internal static class KerbalKonstructsOpenSitePatch
    {
        static bool Prepare()
        {
            bool loaded = KerbalKonstructsCompat.IsLoaded(nameof(KerbalKonstructsOpenSitePatch));
            AddedBuildings.SetNameLookup(loaded ? KerbalKonstructsCompat.ReadObjectName : (Func<string, string>)null);
            return loaded;
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return KerbalKonstructsCompat.Resolve("opened launch sites",
                KerbalKonstructsCompat.SiteManagerTypeName, KerbalKonstructsCompat.OpenSiteMethod, 1);
        }

        static void Prefix(out List<DestructibleBuilding> __state)
        {
            __state = null;
            if (ParsekGameModeGate.CheckInert("KerbalKonstructsOpenSitePatch.Prefix")) return; // S9 game-mode gate
            __state = KerbalKonstructsCompat.DestroyedBuildings();
        }

        static void Postfix(object __0, List<DestructibleBuilding> __state)
        {
            KerbalKonstructsCompat.ReportStoodUp(__state);
            KerbalKonstructsCompat.NoteSiteChange(KerbalKonstructsCompat.ReadSiteName(__0), false);
        }
    }

    /// <summary>A launch site is closed: names the refund that follows.</summary>
    [HarmonyPatch]
    internal static class KerbalKonstructsCloseSitePatch
    {
        static bool Prepare()
        {
            return KerbalKonstructsCompat.IsLoaded(nameof(KerbalKonstructsCloseSitePatch));
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return KerbalKonstructsCompat.Resolve("closed launch sites",
                KerbalKonstructsCompat.SiteManagerTypeName, KerbalKonstructsCompat.CloseSiteMethod, 1);
        }

        static void Postfix(object __0)
        {
            KerbalKonstructsCompat.NoteSiteChange(KerbalKonstructsCompat.ReadSiteName(__0), true);
        }
    }

    /// <summary>The mod's "repair all buildings" button.</summary>
    [HarmonyPatch]
    internal static class KerbalKonstructsRepairAllPatch
    {
        static bool Prepare()
        {
            return KerbalKonstructsCompat.IsLoaded(nameof(KerbalKonstructsRepairAllPatch));
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return KerbalKonstructsCompat.Resolve("repaired buildings",
                KerbalKonstructsCompat.KscWindowTypeName, KerbalKonstructsCompat.RepairAllMethod, 0);
        }

        static void Prefix(out List<DestructibleBuilding> __state)
        {
            __state = null;
            if (ParsekGameModeGate.CheckInert("KerbalKonstructsRepairAllPatch.Prefix")) return; // S9 game-mode gate
            __state = KerbalKonstructsCompat.DestroyedBuildings();
        }

        static void Postfix(List<DestructibleBuilding> __state)
        {
            KerbalKonstructsCompat.ReportStoodUp(__state);
        }
    }

    /// <summary>
    /// The extra money for a recovery near an open launch site, filed under its own reason: stock's
    /// payout is paired with the vessel by its funds event, and a second event under
    /// <c>VesselRecovery</c> could be taken for another vessel's payout or stay unfiled.
    /// </summary>
    [HarmonyPatch]
    internal static class KerbalKonstructsRecoveryPatch
    {
        static bool Prepare()
        {
            return KerbalKonstructsCompat.IsLoaded(nameof(KerbalKonstructsRecoveryPatch));
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return KerbalKonstructsCompat.Resolve("recovery near a launch site",
                KerbalKonstructsCompat.MainTypeName, KerbalKonstructsCompat.RecoveryMethod, 3);
        }

        static void Prefix(ProtoVessel __0, out int __state)
        {
            __state = -1;
            if (ParsekGameModeGate.CheckInert("KerbalKonstructsRecoveryPatch.Prefix")) return; // S9 game-mode gate
            if (__0 == null)
                return;
            __state = ModMoneyScope.Open(KerbalKonstructsCompat.RecoveryReason(
                Recording.ResolveLocalizedName(__0.vesselName), RecoveryDispatchScope.ReadRootFlightId(__0)));
        }

        static void Finalizer(int __state)
        {
            if (__state >= 0)
                ModMoneyScope.CloseTo(__state);
        }
    }
}
