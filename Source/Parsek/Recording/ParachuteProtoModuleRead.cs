using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Reads a parachute's canopy state from a persisted part module node (a proto module of
    /// an unloaded vessel, or a module a caller saved to a node), so the chute descent
    /// prediction sees every chute an unloaded vessel carries, not only the stock
    /// <c>ModuleParachute</c>. ConfigNode reads only: no reflection, no live module.
    /// <list type="bullet">
    /// <item><c>ModuleParachute</c> and its one stock subclass <c>ModuleEvaChute</c> (an EVA
    /// kerbal's personal chute, decompiled KSP 1.12.5): the persisted <c>persistentState</c>
    /// (STOWED / ACTIVE / SEMIDEPLOYED / DEPLOYED / CUT) and <c>deployAltitude</c> (full
    /// deployment height above the ground).</item>
    /// <item>RealChute's <c>RealChuteModule</c>: one <c>PARACHUTE</c> child node per canopy,
    /// each with <c>depState</c> (the name of RealChute's DeploymentStates: NONE, STOWED,
    /// PREDEPLOYED, LOWDEPLOYED, DEPLOYED, CUT) and <c>deploymentAlt</c> (full deployment
    /// height above the ground). PREDEPLOYED and LOWDEPLOYED read as SEMIDEPLOYED; the most
    /// open canopy decides. The descent planner reads its rate from the vessel's own vertical
    /// speed, as for a stock chute; the full-canopy estimate scales it by the open canopies'
    /// area (<c>preDeployedDiameter</c> / <c>deployedDiameter</c>,
    /// <see cref="TryReadRealChuteCanopyArea"/>). A LOADED RealChute module is read into the
    /// same node shape by <c>RealChuteLiveRead</c>.</item>
    /// <item>Ferram's <c>RealChuteFAR</c>: one canopy, its state a translated word, read into
    /// RealChute's node shape by <see cref="FerramChuteRead"/>.</item>
    /// </list>
    /// The returned state is a stock-style <c>persistentState</c> string, so a caller that
    /// classifies stock chutes classifies all of them the same way. Pure.
    /// </summary>
    internal static class ParachuteProtoModuleRead
    {
        internal const string StockParachuteModuleName = "ModuleParachute";
        /// <summary>WildBlueCore's steerable chute: a stock parachute by another name, with its saved state.</summary>
        internal const string ParafoilModuleName = "ModuleParafoil";
        internal const string StockEvaChuteModuleName = "ModuleEvaChute";
        internal const string RealChuteModuleName = RealChuteNode.ModuleName;
        internal const string RealChuteCanopyNodeName = RealChuteNode.CanopyNodeName;
        // RealChute does not persist it; RealChuteLiveRead adds it to the node of a loaded part.
        internal const string RealChuteCurrentAreaKey = "currentArea";

        private const string Deployed = "DEPLOYED";
        private const string SemiDeployed = "SEMIDEPLOYED";

        /// <summary>
        /// Pure: copies the <c>PARACHUTE</c> canopy children of the <paramref name="ordinal"/>-th
        /// RealChute <c>MODULE</c> node of a part config into <paramref name="target"/> (an
        /// authored part's MODULE node). RealChute builds its canopy list only from those
        /// children (<c>RealChuteModule.OnLoad</c> -> <c>LoadParachutes</c>), so a part authored
        /// with a bare MODULE node loads with no canopy, and its <c>ProceduralChute.OnStart</c>
        /// throws on <c>parachutes[0]</c>. Returns how many were copied (0 for no such module).
        /// </summary>
        internal static int CopyRealChuteCanopyNodes(ConfigNode partConfig, int ordinal, ConfigNode target)
        {
            if (partConfig == null || target == null || ordinal < 0) return 0;
            int seen = 0;
            foreach (ConfigNode module in partConfig.GetNodes("MODULE"))
            {
                if (!string.Equals(module.GetValue("name"), RealChuteModuleName, StringComparison.Ordinal)) continue;
                if (seen++ != ordinal) continue;
                int copied = 0;
                foreach (ConfigNode canopy in module.GetNodes(RealChuteCanopyNodeName))
                {
                    target.AddNode(canopy.CreateCopy());
                    copied++;
                }
                return copied;
            }
            return 0;
        }

        /// <summary>Pure: is <paramref name="moduleName"/> a parachute module this reader reads?</summary>
        internal static bool IsChuteModuleName(string moduleName)
        {
            return string.Equals(moduleName, StockParachuteModuleName, StringComparison.Ordinal)
                || string.Equals(moduleName, ParafoilModuleName, StringComparison.Ordinal)
                || string.Equals(moduleName, StockEvaChuteModuleName, StringComparison.Ordinal)
                || IsCanopyModuleName(moduleName);
        }

        /// <summary>Pure: a chute module read canopy by canopy: RealChute's, or Ferram's
        /// (<see cref="FerramChuteRead"/>), which counts as one with a single canopy.</summary>
        internal static bool IsCanopyModuleName(string moduleName)
        {
            return string.Equals(moduleName, RealChuteModuleName, StringComparison.Ordinal)
                || FerramChuteRead.IsModuleName(moduleName);
        }

        /// <summary>
        /// Pure: the canopy state of one persisted chute module. False for a module that is not
        /// a chute (<see cref="IsChuteModuleName"/>) or has no values. Otherwise true, with
        /// <paramref name="persistentState"/> the stock-style state (null when the node names
        /// none) and <paramref name="deployAltitude"/> the full-deployment height above the
        /// ground (NaN when absent or unreadable).
        /// </summary>
        internal static bool TryReadCanopy(
            string moduleName, ConfigNode moduleValues,
            out string persistentState, out double deployAltitude)
        {
            persistentState = null;
            deployAltitude = double.NaN;
            if (moduleValues == null || !IsChuteModuleName(moduleName))
                return false;

            if (!IsCanopyModuleName(moduleName))
            {
                persistentState = moduleValues.GetValue("persistentState");
                deployAltitude = ParseFinite(moduleValues.GetValue("deployAltitude"));
                return true;
            }

            if (FerramChuteRead.IsModuleName(moduleName))
                moduleValues = FerramChuteRead.BuildSavedNode(moduleValues, null);
            ConfigNode[] canopies = moduleValues.GetNodes(RealChuteCanopyNodeName);
            int bestRank = -1;
            for (int i = 0; i < canopies.Length; i++)
            {
                ConfigNode canopy = canopies[i];
                string mapped = MapRealChuteState(canopy?.GetValue("depState"));
                int rank = Rank(mapped);
                if (rank <= bestRank)
                    continue;
                bestRank = rank;
                persistentState = mapped;
                deployAltitude = ParseFinite(canopy.GetValue("deploymentAlt"));
            }
            return true;
        }

        /// <summary>
        /// Pure: RealChute's <c>depState</c> as a stock <c>persistentState</c>. DEPLOYED stays;
        /// PREDEPLOYED / LOWDEPLOYED are a partly open canopy (SEMIDEPLOYED); STOWED, CUT and
        /// NONE pass through (they never count as open); an unknown name is null.
        /// </summary>
        internal static string MapRealChuteState(string depState)
        {
            if (string.IsNullOrEmpty(depState))
                return null;
            switch (depState.Trim().ToUpperInvariant())
            {
                case "DEPLOYED":
                    return Deployed;
                case "PREDEPLOYED":
                case "LOWDEPLOYED":
                    return SemiDeployed;
                case "STOWED":
                    return "STOWED";
                case "CUT":
                    return "CUT";
                case "NONE":
                    return "NONE";
                default:
                    return null;
            }
        }

        /// <summary>Pure: a persisted stock chute's <c>animTime</c>, its current clip's
        /// normalized time (0 to 1, 1 once the clip is over); NaN when absent.</summary>
        internal static double ReadStockAnimTime(ConfigNode moduleValues)
        {
            return ParseFinite(moduleValues?.GetValue("animTime"));
        }

        /// <summary>Pure: the canopy state a stock-style <c>persistentState</c> string names
        /// (DEPLOYED, SEMIDEPLOYED; anything else is not open).</summary>
        internal static ParachuteCanopyState ClassifyPersistentState(string persistentState)
        {
            if (string.Equals(persistentState, Deployed, StringComparison.OrdinalIgnoreCase))
                return ParachuteCanopyState.Deployed;
            if (string.Equals(persistentState, SemiDeployed, StringComparison.OrdinalIgnoreCase))
                return ParachuteCanopyState.SemiDeployed;
            return ParachuteCanopyState.None;
        }

        /// <summary>
        /// Pure: the summed canopy area (m^2) of a <c>RealChuteModule</c> node's OPEN canopies,
        /// now and fully open, the RealChute counterpart of the stock chute drag sums. RealChute
        /// pulls each canopy toward an area (<c>Parachute.DragForce</c>): PREDEPLOYED toward its
        /// <c>preDeployedDiameter</c> area, LOWDEPLOYED and DEPLOYED toward its
        /// <c>deployedDiameter</c> area. A LOWDEPLOYED or DEPLOYED canopy that is not there yet
        /// (<see cref="TryReadRealChuteOpening"/>) counts the area it has reached and is added
        /// to <paramref name="openings"/>; one whose timer is absent counts as fully open. One drag
        /// coefficient is assumed for every canopy (it cancels within one canopy; canopies of
        /// different materials are weighted by area only). A canopy not open (stowed, cut, none,
        /// unknown) adds nothing (owner ruling Q10b). An open canopy whose diameters are absent
        /// or not positive makes both sums NaN, so the planner falls back.
        /// False when <paramref name="moduleValues"/> is null; <paramref name="openCanopies"/>
        /// counts the open canopies read.
        /// </summary>
        internal static bool TryReadRealChuteCanopyArea(
            ConfigNode moduleValues, out double areaNow, out double areaFull, out int openCanopies,
            List<ParachuteOpening> openings = null)
        {
            areaNow = 0.0;
            areaFull = 0.0;
            openCanopies = 0;
            if (moduleValues == null)
                return false;
            ConfigNode[] canopies = moduleValues.GetNodes(RealChuteCanopyNodeName);
            for (int i = 0; i < canopies.Length; i++)
            {
                ConfigNode canopy = canopies[i];
                string rawState = canopy?.GetValue("depState");
                string mapped = MapRealChuteState(rawState);
                if (Rank(mapped) < 1)
                    continue;
                openCanopies++;
                double deployedDiameter = ParseFinite(canopy.GetValue("deployedDiameter"));
                bool predeployed = string.Equals(
                    rawState.Trim(), "PREDEPLOYED", StringComparison.OrdinalIgnoreCase);
                double nowDiameter = predeployed
                    ? ParseFinite(canopy.GetValue("preDeployedDiameter"))
                    : deployedDiameter;
                if (!(deployedDiameter > 0.0) || !(nowDiameter > 0.0))
                {
                    areaNow = double.NaN;
                    areaFull = double.NaN;
                    continue;
                }
                areaFull += CircleArea(deployedDiameter);
                if (!predeployed && TryReadRealChuteOpening(
                        canopy, string.Equals(mapped, Deployed, StringComparison.Ordinal),
                        deployedDiameter, out ParachuteOpening opening))
                {
                    areaNow += opening.DragIn(0.0);
                    openings?.Add(opening);
                    continue;
                }
                areaNow += CircleArea(nowDiameter);
            }
            return true;
        }

        /// <summary>
        /// Pure: a LOWDEPLOYED or DEPLOYED RealChute canopy that is still opening, from its
        /// persisted <c>time</c> (seconds into the opening) and opening times
        /// (<c>deploymentSpeed</c>, a low-deployed one <c>preDeploymentSpeed</c> on top). False
        /// when it is full, or when one of them or its <c>preDeployedDiameter</c> is not read.
        /// A canopy that opens from half open restarts its timer at once but writes <c>time</c>
        /// only at its next physics step, so for one frame a loaded canopy reads its old, longer
        /// time; the area RealChute last pulled with (<c>currentArea</c>, live only) tells it.
        /// </summary>
        private static bool TryReadRealChuteOpening(
            ConfigNode canopy, bool deployed, double deployedDiameter, out ParachuteOpening opening)
        {
            opening = default(ParachuteOpening);
            double elapsed = ParseFinite(canopy.GetValue("time"));
            double total = ParseFinite(canopy.GetValue("deploymentSpeed"));
            if (!deployed)
                total += ParseFinite(canopy.GetValue("preDeploymentSpeed"));
            double startDiameter = ParseFinite(canopy.GetValue("preDeployedDiameter"));
            if (!(elapsed >= 0.0) || !(total > 0.0)
                || !(startDiameter > 0.0) || !(startDiameter < deployedDiameter))
                return false;
            double full = CircleArea(deployedDiameter);
            if (elapsed >= total)
            {
                double currentArea = ParseFinite(canopy.GetValue(RealChuteCurrentAreaKey));
                if (!(currentArea >= 0.0) || currentArea >= full * 0.999)
                    return false;
                elapsed = 0.0;
            }
            opening = new ParachuteOpening
            {
                StartDrag = CircleArea(startDiameter),
                FullDrag = full,
                ElapsedSeconds = elapsed,
                TotalSeconds = total,
                EvenDiameter = canopy.HasValue(RealChuteNode.EvenDiameterGrowthKey),
            };
            return true;
        }

        private static double CircleArea(double diameter)
        {
            return Math.PI * diameter * diameter / 4.0;
        }

        private static int Rank(string persistentState)
        {
            if (string.Equals(persistentState, Deployed, StringComparison.Ordinal))
                return 2;
            if (string.Equals(persistentState, SemiDeployed, StringComparison.Ordinal))
                return 1;
            return persistentState != null ? 0 : -1;
        }

        private static double ParseFinite(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return double.NaN;
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                || double.IsNaN(v) || double.IsInfinity(v))
                return double.NaN;
            return v;
        }
    }
}
