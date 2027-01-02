using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Every place in Parsek.dll that makes a vessel, or hands one to a method that does, with where it asks
    /// whether the spot is free (owner ruling 2027-01-02: a real vessel is never put into another one, at any
    /// place). Reads the compiled IL, so a comment or another spelling hides nothing. A new maker reds here:
    /// ask for its place (<c>VesselSpawner.AskPlace</c>, <c>AskHeldShipPlace</c>, <c>TakeCopyPlace</c>,
    /// <c>TakePlaceOffTheGround</c>) and wait when it is taken, then list it with that answer.
    /// </summary>
    public class VesselMakerGateTests
    {
        private readonly ITestOutputHelper output;
        public VesselMakerGateTests(ITestOutputHelper output) { this.output = output; }

        // Method: what it calls and how often, and where it asks.
        private static readonly Dictionary<string, (string makers, string asks)> Listed =
            new Dictionary<string, (string makers, string asks)>
        {
            ["CameraDrone.TryBuild"] =
                ("List<ProtoVessel>.Add x1, ProtoVessel.Load x1, new ProtoVessel x1", "the camera drone: no ship of the player, never in his save"),
            ["ChainTipStaleVessel.RestoreStaleVesselCore"] =
                ("RespawnVessel x1", "puts back in the same frame, in its own place, the ship it has just taken out"),
            ["ClaimedVesselDisposalGate.FindHeldLive"] =
                ("List<ProtoVessel>.Add x1", "only a list of found vessels"),
            ["GhostMapPresence.BuildAndLoadGhostProtoVesselCore"] =
                ("List<ProtoVessel>.Add x1, ProtoVessel.Load x1, new ProtoVessel x1", "a ghost map vessel: never loaded, no real ship"),
            ["GhostMapPresence.RunTrackingStationSpawnHandoffForEligibleIndex"] =
                ("SpawnOrRecoverIfTooClose x2", "SpawnOrRecoverIfTooClose asks; the first call only asks (ChainTipStaleVessel.StopAtFreePlace)"),
            ["GhostVisualBuilder.SpawnFlagVessel"] =
                ("List<ProtoVessel>.Add x1, ProtoVessel.Load x1, new ProtoVessel x1", "a flag, put where it was planted (todo SPAWN-OVERLAPS-LEFT-2027-01-02 F8)"),
            ["LaunchSiteUnnamedVesselListPatch.Postfix"] =
                ("List<ProtoVessel>.Add x1", "only the list of ships stock clears off a launch site"),
            ["ParsekFlightSpawnHost.SpawnTreeLeaves"] =
                ("SpawnOrRecoverIfTooClose x1", "SpawnOrRecoverIfTooClose asks"),
            ["ParsekFlightSpawnHost.SpawnVesselOrChainTip"] =
                ("SpawnOrRecoverIfTooClose x2", "SpawnOrRecoverIfTooClose asks; the first call only asks (ChainTipStaleVessel.StopAtFreePlace)"),
            ["ParsekKSC.SpawnAtKscEnd"] =
                ("RespawnVessel x1, SpawnAtPosition x1", "ResolveSurfaceSpawnPlace, TakePlaceOffTheGround or TakeCopyPlace before both"),
            ["ParsekScenario.ApplyUnrecordedCopies"] =
                ("CopyUnrecordedVessel x1", "FindSurfaceBlocker in ResolveCopyPlan; a taken place becomes a hold that waits"),
            ["ParsekScenario.CopyUnrecordedVessel"] =
                ("List<ProtoVessel>.Add x1, RespawnVessel x1, new ProtoVessel x1", "its two callers ask"),
            ["ParsekScenario.ReleaseDueRescuePods"] =
                ("RespawnVessel x1", "AskPlaceOfHeldShip"),
            ["ParsekScenario.ReturnHeldShipToTheWorld"] =
                ("CopyUnrecordedVessel x1", "AskPlaceOfHeldShip in RescanCarriedHolds"),
            ["ParsekScenario.StripStaleDamagedShip"] =
                ("List<ProtoVessel>.set_Item x1, RespawnVessel x2, new ProtoVessel x1", "the ship that stands there, put back in the same frame without its lost parts"),
            ["RewatchSession.BeginEnteringCore"] =
                ("List<ProtoVessel>.Insert x1, new ProtoVessel x1", "the camera drone of a Mission Rewatch"),
            ["VesselGhoster.GhostResolvedVessel"] =
                ("RespawnVessel x1", "puts back in the same frame, in its own place, the ship that could not be made a ghost"),
            ["VesselGhoster.RetryBlockedTipFromSnapshot"] =
                ("RespawnValidatedRecording x1", "AskPlace, or RespawnValidatedRecording itself"),
            ["VesselGhoster.SpawnAtChainTip"] =
                ("RespawnValidatedRecording x1", "AskPlace, or RespawnValidatedRecording itself"),
            ["VesselGhoster.SpawnChainTipWithResolvedState"] =
                ("RespawnVessel x1, SpawnAtPosition x1", "its callers ask for the place they pass; its snapshot fallback asks by TakeCopyPlace"),
            ["VesselSpawner.RespawnValidatedRecording"] =
                ("RespawnVessel x1", "TakeCopyPlace, unless the caller has asked for the place in the snapshot"),
            ["VesselSpawner.RespawnVessel"] =
                ("List<ProtoVessel>.Add x1, ProtoVessel.Load x1, new ProtoVessel x1", "the maker: its callers ask"),
            ["VesselSpawner.SpawnAtPosition"] =
                ("List<ProtoVessel>.Add x1, ProtoVessel.Load x1, new ProtoVessel x1", "the maker: its callers ask"),
            ["VesselSpawner.SpawnOrRecoverIfTooClose"] =
                ("RespawnValidatedRecording x3, SpawnAtPosition x1, SpawnOrRecoverIfTooClose x1", "ApplyEndOfRecordingLandedDeOverlap and CheckSpawnCollisions, or RespawnValidatedRecording itself"),
        };

        [Fact]
        public void EveryVesselMakerIsListedWithWhereItAsks()
        {
            List<string> found = FindMakers(out int scanned);
            foreach (string f in found) output.WriteLine(f);
            Assert.True(scanned > 5000, "only " + scanned + " methods read");
            List<string> listed = Listed.SelectMany(l => l.Value.makers.Split(new[] { ", " }, StringSplitOptions.None)
                .Select(maker => l.Key + " -> " + maker)).OrderBy(s => s, StringComparer.Ordinal).ToList();
            Assert.True(found.SequenceEqual(listed), "not listed: " + string.Join("; ", found.Except(listed))
                + " | listed but gone: " + string.Join("; ", listed.Except(found)));
            Assert.DoesNotContain(Listed.Values, l => string.IsNullOrEmpty(l.asks));
        }

        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => f.GetValue(null)).OfType<OpCode>()
            .GroupBy(op => op.Value).ToDictionary(g => g.Key, g => g.First());

        // Parsek's own makers: who calls one answers for the place, or the maker asks itself.
        private static readonly string[] OwnMakers =
        {
            "RespawnVessel", "SpawnAtPosition", "RespawnValidatedRecording", "SpawnOrRecoverIfTooClose", "CopyUnrecordedVessel",
        };

        private static string MakerName(MethodBase m)
        {
            Type t = m.DeclaringType;
            if (t == typeof(ProtoVessel))
            {
                // new ProtoVessel(Vessel) only reads a vessel.
                if (m.IsConstructor)
                    return m.GetParameters().FirstOrDefault()?.ParameterType == typeof(ConfigNode) ? "new ProtoVessel" : null;
                return m.Name == "Load" ? "ProtoVessel.Load" : null;
            }
            if (t == typeof(List<ProtoVessel>))
                return m.Name == "Add" || m.Name == "AddRange" || m.Name == "Insert" || m.Name == "InsertRange" || m.Name == "set_Item"
                    ? "List<ProtoVessel>." + m.Name : null;
            if (t == typeof(Game)) return m.Name == "AddVessel" ? "Game.AddVessel" : null;
            if (t == typeof(ShipConstruction)) return m.Name == "AssembleForLaunch" ? "ShipConstruction.AssembleForLaunch" : null;
            return (t == typeof(VesselSpawner) || t == typeof(ParsekScenario)) && OwnMakers.Contains(m.Name) ? m.Name : null;
        }

        /// <summary>The method as the source has it: a lambda, a local function or an iterator answers by the
        /// method it stands in, so its compiler-made number does not matter.</summary>
        private static string SourceName(MethodBase m)
        {
            string name = m.Name;
            Type t = m.DeclaringType;
            while (t != null && t.Name.StartsWith("<", StringComparison.Ordinal))
            {
                if (!name.StartsWith("<", StringComparison.Ordinal)) name = t.Name;
                t = t.DeclaringType;
            }
            int close = name.IndexOf('>');
            if (name.StartsWith("<", StringComparison.Ordinal) && close > 1) name = name.Substring(1, close - 1);
            return t?.Name + "." + name;
        }

        private static List<string> FindMakers(out int scanned)
        {
            scanned = 0;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            Type[] types;
            try { types = typeof(VesselSpawner).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
            foreach (Type t in types)
            {
                if ((t.Namespace ?? "").StartsWith("Parsek.InGameTests", StringComparison.Ordinal)) continue;
                foreach (MethodBase m in t.GetMethods(All).Cast<MethodBase>().Concat(t.GetConstructors(All)))
                {
                    scanned++;
                    foreach (MethodBase called in Calls(m))
                    {
                        string maker = MakerName(called);
                        if (maker == null) continue;
                        string key = SourceName(m) + " -> " + maker;
                        counts[key] = counts.TryGetValue(key, out int n) ? n + 1 : 1;
                    }
                }
            }
            return counts.Select(c => c.Key + " x" + c.Value).OrderBy(s => s, StringComparer.Ordinal).ToList();
        }

        // Calls, constructors and method groups (ldftn) of one body.
        private static IEnumerable<MethodBase> Calls(MethodBase m)
        {
            byte[] il;
            try { il = m.GetMethodBody()?.GetILAsByteArray(); }
            catch (Exception) { yield break; }
            if (il == null) yield break;
            Type[] typeArgs = m.DeclaringType != null && m.DeclaringType.IsGenericType ? m.DeclaringType.GetGenericArguments() : null;
            Type[] methodArgs = m.IsGenericMethod ? m.GetGenericArguments() : null;
            int pos = 0;
            while (pos < il.Length)
            {
                short value = il[pos++];
                if (value == 0xFE) value = unchecked((short)(0xFE00 | il[pos++]));
                OpCode op = OpCodesByValue[value];
                if (op.OperandType == OperandType.InlineMethod)
                {
                    MethodBase called = null;
                    try { called = m.Module.ResolveMethod(BitConverter.ToInt32(il, pos), typeArgs, methodArgs); }
                    catch (Exception) { }
                    if (called != null) yield return called;
                }
                switch (op.OperandType)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: pos += 1; break;
                    case OperandType.InlineVar: pos += 2; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: pos += 8; break;
                    case OperandType.InlineSwitch: pos += 4 + 4 * BitConverter.ToInt32(il, pos); break;
                    default: pos += 4; break;
                }
            }
        }
    }
}
