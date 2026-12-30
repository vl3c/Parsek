using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Crew Manifest, FreeIva, Ship Manifest and TRP-Hire against the kerbals the timeline holds
    /// (todos CREW-MANIFEST-SKIPS-THE-KERBAL-RULES, FREEIVA-SEAT-MOVES-A-HELD-KERBAL,
    /// CREW-MODS-SKIP-THE-KERBAL-RULES). The stand-ins carry
    /// the signatures of the versions read; the live calls are the lane's.
    /// </summary>
    [Collection("Sequential")]
    public class CrewModPatchTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const string Bill = "Bill Kerman";
        private readonly List<string> logLines = new List<string>();
        private readonly List<ProtoCrewMember> roster = new List<ProtoCrewMember>();

        public CrewModPatchTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            StockPoolReference.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ModCrewScope.ResetForTesting();
            ModCrewScope.RosterProviderForTesting = () => roster;
        }

        public void Dispose()
        {
            ModCrewScope.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            StockPoolReference.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

#pragma warning disable IDE0051, IDE0060
        private class ControllerShape
        {
            private void AddCrew(int count, Part part, bool fireVesselUpdate) { }
            private void AddCrew(Part part, ProtoCrewMember kerbal, bool fireVesselUpdate) { }
            private void RemoveCrew(ProtoCrewMember member, Part part, bool fireVesselUpdate) { }
            private void MoveKerbal(Part source, Part target, ProtoCrewMember kerbal) { }
            private void FillVessel() { }
            private void EmptyVessel() { }
        }

        private class EditorShape
        {
            public ProtoCrewMember Kerbal { get; set; }
            public bool IsNew { get; set; }
            public string Name;
            public ProtoCrewMember.KerbalType Type;
            public string SubmitChanges() => string.Empty;
        }

        private class FreeIvaRelease
        {
            public void MoveKerbalToSeat(ProtoCrewMember crewMember, InternalSeat newSeat) { }
        }

        private class FreeIvaNewer
        {
            internal static void MoveKerbalToSeat(ProtoCrewMember crewMember, InternalSeat newSeat) { }
        }

        private class ShipManifestShape
        {
            internal static void FillCrew(Part part) { }
            internal static void DumpCrew(Part part) { }
            internal void FillCrew() { }
            internal void EmptyCrew() { }
            internal static void RemoveCrewMember(ProtoCrewMember pKerbal, Part part) { }
            internal static void AddCrewMember(ProtoCrewMember pKerbal, Part part, InternalSeat seat = null) { }
            internal void CrewTransferStopAction() { }
            internal void CrewTransferAbort() { }
            internal void CrewTransferBegin(ProtoCrewMember crewMember, Part fromPart, Part toPart) { }
            internal void CrewTransfersBegin(List<ProtoCrewMember> crewMembers, List<Part> fromParts, List<Part> toParts) { }
            internal static void HireKerbal(ProtoCrewMember kerbal) { }
        }

        private class ShipManifestEditorShape
        {
            public ProtoCrewMember Kerbal { get; set; }
            public bool IsNew { get; set; }
            public string Name;
            public string Trait;
            public string SubmitChanges() => string.Empty;
        }

        private class TrpHireShape
        {
            private void kHire() { }
            private int costMath() => 25000;
        }

        private class OtherShape
        {
            private void AddCrew(Part part, ProtoCrewMember kerbal) { }
            public string Name;
        }
#pragma warning restore IDE0051, IDE0060

        [Fact]
        public void EveryMethodResolves_OnTheModsShape()
        {
            var missing = new List<string>();
            Func<string, Type> types = name =>
                name == CrewModCompat.EditorTypeName ? typeof(EditorShape) : typeof(ControllerShape);
            List<MethodBase> scopes = CrewModCompat.Resolve(CrewModCompat.CrewManifestScopes, types, missing);
            Assert.Empty(missing);
            Assert.Equal(new[] { "AddCrew", "FillVessel", "RemoveCrew", "EmptyVessel", "MoveKerbal", "SubmitChanges" },
                scopes.Select(m => m.Name).ToArray());

            // The argument each prefix reads by its number.
            MethodInfo add = CrewModCompat.CrewManifestAdd.Resolve(typeof(ControllerShape));
            Assert.Equal(typeof(ProtoCrewMember), add.GetParameters()[1].ParameterType);
            MethodInfo move = CrewModCompat.CrewManifestMove.Resolve(typeof(ControllerShape));
            Assert.Equal("MoveKerbal", move.Name);
            Assert.True(CrewModCompat.CrewManifestMove.Moves);
            Assert.Equal(typeof(Part), move.GetParameters()[0].ParameterType);
            Assert.Equal(typeof(ProtoCrewMember), move.GetParameters()[2].ParameterType);
            Assert.Equal("SubmitChanges", CrewModCompat.CrewManifestEdit.Resolve(typeof(EditorShape)).Name);
            Assert.True(new CrewModEditPatch.EditorFields(typeof(EditorShape), "Type", "type").CanRead);
        }

        // catches: FreeIva's method found in one of its two places only (the release has it on the
        // addon, the newer source on the static class, and both have both types).
        [Fact]
        public void FreeIvasSeatChange_IsFoundInTheReleaseAndInTheNewerSource()
        {
            Assert.Equal(typeof(FreeIvaRelease), CrewFreeIvaSeatPatch.ResolveMove(name =>
                name == "FreeIva.KerbalIvaAddon" ? typeof(FreeIvaRelease) : typeof(OtherShape)).DeclaringType);
            Assert.Equal(typeof(FreeIvaNewer), CrewFreeIvaSeatPatch.ResolveMove(name =>
                name == "FreeIva.FreeIva" ? typeof(FreeIvaNewer) : typeof(OtherShape)).DeclaringType);
        }

        // catches: a changed signature patched with the wrong argument.
        [Fact]
        public void AnotherShape_IsNamedAndLeftAlone()
        {
            var missing = new List<string>();
            Assert.Empty(CrewModCompat.Resolve(new[] { CrewModCompat.CrewManifestAdd }, name => typeof(OtherShape), missing));
            Assert.Equal("CrewManifest.ManifestController.AddCrew", Assert.Single(missing));
            Assert.False(new CrewModEditPatch.EditorFields(typeof(OtherShape), "Type", "type").CanRead);
            Assert.False(new CrewModEditPatch.EditorFields(null, "Type", "type").CanRead);
            Assert.Null(CrewFreeIvaSeatPatch.ResolveMove(name => typeof(OtherShape)));
            Assert.Null(CrewFreeIvaSeatPatch.ResolveMove(name => null));
        }

        [Fact]
        public void TheOutermostScope_NamesTheCrewTheRosterGained()
        {
            roster.Add(Kerbal(Jeb));
            ModCrewScope.Open("Crew Manifest");
            Assert.True(ModCrewScope.IsOpen);
            ModCrewScope.Open("Crew Manifest");
            ProtoCrewMember made = Kerbal("Random Kerman");
            roster.Add(made);
            roster.Add(Kerbal("Guest Kerman", ProtoCrewMember.KerbalType.Tourist));
            Assert.Null(ModCrewScope.Close(false, out _));
            Assert.True(ModCrewScope.IsOpen);
            // The mod names him after stock has made him.
            SetName(made, "Named Kerman");

            List<ProtoCrewMember> gained = ModCrewScope.Close(false, out string mod);
            Assert.Equal("Crew Manifest", mod);
            Assert.Equal("Named Kerman", Assert.Single(gained).name);
            Assert.False(ModCrewScope.IsOpen);
            Assert.Null(ModCrewScope.CurrentMod);
            Assert.Null(ModCrewScope.Close(false, out _));
        }

        // catches: the mod's transfer taking a kerbal out of his part and its Add then refusing him.
        [Fact]
        public void WhileAModMovesAKerbal_ItsAddStandsDown()
        {
            ModCrewScope.Open("Crew Manifest", moves: true);
            Assert.True(ModCrewScope.IsMoving);
            ModCrewScope.Open("Crew Manifest");
            ModCrewScope.Close(false, out _);
            Assert.True(ModCrewScope.IsMoving);
            ModCrewScope.Close(true, out _);
            Assert.False(ModCrewScope.IsMoving);
        }

        [Fact]
        public void AMadeKerbal_IsAFreeHireUnderTheModsName_NotACheat()
        {
            ProtoCrewMember made = Kerbal("Named Kerman");
            made.courage = 0.25f;
            made.stupidity = 0.75f;
            made.isBadass = true;

            ModCrewScope.FileMade("Crew Manifest", new List<ProtoCrewMember> { made }, 150);

            GameAction row = Assert.Single(Ledger.Actions, a => a.Type == GameActionType.KerbalHire);
            Assert.Equal("Named Kerman", row.KerbalName);
            Assert.Equal(0f, row.HireCost);
            Assert.Equal(150, row.UT);
            Assert.Equal(0.25f, row.Courage);
            Assert.True(row.KerbalBadass);
            Assert.True(row.CarriesCreatedKerbalStats);
            Assert.False(LiveOnlyIncome.IsCheatRow(row));
            Assert.False(LiveOnlyIncome.IsAbsorbRow(row));
            // A rewind to before him keeps him; a revert of that flight does not.
            Assert.False(LiveOnlyIncome.ShouldDropOnLoad(row, LoadKind.PlainRewind, 100, null));
            Assert.True(LiveOnlyIncome.ShouldDropOnLoad(row, LoadKind.StockRevert, 100, null));
            Assert.Equal("Hire (Crew Manifest): Named Kerman", GameActionDisplay.GetDescription(row, Game.Modes.CAREER));
            Assert.Contains(logLines, l => l.Contains("[ModCrew]") && l.Contains("Crew Manifest made kerbal 'Named Kerman'"));
        }

        [Theory]
        [InlineData(Jeb, Jeb, ProtoCrewMember.KerbalType.Crew, false, false)]
        [InlineData(Jeb, "Jeb II", ProtoCrewMember.KerbalType.Crew, false, true)]
        [InlineData(Jeb, Jeb, ProtoCrewMember.KerbalType.Applicant, false, true)]
        [InlineData(Jeb, "Jeb II", ProtoCrewMember.KerbalType.Crew, true, false)]
        [InlineData(Bill, "Bill II", ProtoCrewMember.KerbalType.Tourist, false, false)]
        public void AnEdit_KeepsTheNameAndTypeOfAKerbalOnTheTimeline(string name, string newName,
            ProtoCrewMember.KerbalType newType, bool isNew, bool refused)
        {
            string why = CrewModCompat.DescribeEditRefusal(name, newName, "Crew", newType.ToString(), "type",
                isNew, n => n == Jeb);
            Assert.Equal(refused, why != null);
            if (refused) Assert.Contains(Jeb, why);
        }

        [Fact]
        public void TheEditorIsRead_AsTheModKeepsIt()
        {
            var fields = new CrewModEditPatch.EditorFields(typeof(EditorShape), "Type", "type");
            var edit = new EditorShape { Kerbal = Kerbal(Jeb), Name = "Jeb II", Type = ProtoCrewMember.KerbalType.Crew };
            Assert.NotNull(fields.DescribeRefusal(edit, n => true));
            Assert.Null(fields.DescribeRefusal(edit, n => false));
            edit.IsNew = true;
            Assert.Null(fields.DescribeRefusal(edit, n => true));
        }

        [Fact]
        public void ShipManifestAndTrpHire_ResolveOnTheirShapes()
        {
            var missing = new List<string>();
            Func<string, Type> types = name => name == CrewModCompat.ShipManifestEditorTypeName
                ? typeof(ShipManifestEditorShape)
                : name == CrewModCompat.TrpHireTypeName ? typeof(TrpHireShape) : typeof(ShipManifestShape);
            Assert.Equal(CrewModCompat.ShipManifestScopes.Length,
                CrewModCompat.Resolve(CrewModCompat.ShipManifestScopes, types, missing).Distinct().Count());
            Assert.Equal(5, CrewModCompat.Resolve(new[] { CrewModCompat.ShipManifestAdd, CrewModCompat.ShipManifestMove,
                CrewModCompat.ShipManifestMoveMany, CrewModCompat.ShipManifestHire, CrewModCompat.ShipManifestEdit },
                types, missing).Count);
            Assert.Single(CrewModCompat.Resolve(CrewModCompat.TrpHireScopes, types, missing));
            Assert.Empty(missing);
            // The two halves of a transfer that call its Add.
            Assert.Equal(new[] { "CrewTransferStopAction", "CrewTransferAbort" },
                CrewModCompat.ShipManifestScopes.Where(m => m.Moves).Select(m => m.Name).ToArray());
        }

        // catches: a profession changed in Ship Manifest's editor going through because only the type
        // is compared.
        [Fact]
        public void ShipManifestsEditor_KeepsTheNameAndProfession()
        {
            var fields = new CrewModEditPatch.EditorFields(typeof(ShipManifestEditorShape), "Trait", "profession");
            Assert.True(fields.CanRead);
            ProtoCrewMember jeb = Kerbal(Jeb);
            jeb.trait = "Pilot";
            var edit = new ShipManifestEditorShape { Kerbal = jeb, Name = Jeb, Trait = "Pilot" };
            Assert.Null(fields.DescribeRefusal(edit, n => true));
            edit.Trait = "Engineer";
            Assert.Contains("profession", fields.DescribeRefusal(edit, n => true));
            Assert.Null(fields.DescribeRefusal(edit, n => false));
        }

        // catches: a kerbal made in Ship Manifest keeping stock's random name for good (stock refuses the
        // mod's rename, Parsek a later one), and a rename of a kerbal who was not made just now.
        [Fact]
        public void AKerbalMadeInShipManifestsEditor_IsDueTheTypedName()
        {
            var fields = new CrewModEditPatch.EditorFields(typeof(ShipManifestEditorShape), "Trait", "profession");
            ProtoCrewMember made = Kerbal("Dunson Kerman");
            var edit = new ShipManifestEditorShape { Kerbal = made, IsNew = true, Name = "Shipmod Kerman" };
            Assert.Same(made, fields.AddedUnderAnotherName(edit, out string typed));
            Assert.Equal("Shipmod Kerman", typed);
            edit.Name = made.name;
            Assert.Null(fields.AddedUnderAnotherName(edit, out typed));
            edit.Name = " ";
            Assert.Null(fields.AddedUnderAnotherName(edit, out typed));
            edit.Name = "Shipmod Kerman";
            edit.IsNew = false;
            Assert.Null(fields.AddedUnderAnotherName(edit, out typed));
        }

        [Fact]
        public void ATransferOfSelectedKerbals_ChecksEachAgainstThePartHeSitsIn()
        {
            ProtoCrewMember jeb = Kerbal(Jeb), bill = Kerbal(Bill), gone = Kerbal("Gone Kerman");
            var aboard = new Dictionary<string, ProtoCrewMember[]> { ["pod"] = new[] { jeb }, ["lab"] = new[] { bill } };
            List<KeyValuePair<ProtoCrewMember, string>> movers = ShipManifestRules.Movers(
                new[] { jeb, bill, gone, null }, new[] { "pod", "lab", null }, (part, k) => aboard[part].Contains(k));
            Assert.Equal(new[] { "pod", "lab" }, movers.Select(m => m.Value).ToArray());
            Assert.Equal(new[] { jeb, bill }, movers.Select(m => m.Key).ToArray());
        }

        // The price of a TRP-Hire press: one cost row under the mod's name, kept after a rewind and
        // never matched with another press.
        [Fact]
        public void TrpHiresPrice_IsOneCostRow_AndTwoHiresNeverCountAsOne()
        {
            Assert.Equal(25000.0, TrpHirePatch.CostOf(new TrpHireShape()));
            Assert.Equal(0.0, TrpHirePatch.CostOf(new OtherShape()));
            Assert.Contains(logLines, l => l.Contains("[ModCrew]") && l.Contains("costMath"));

            string reason = TrpHirePatch.BuildReason(150.25);
            Assert.NotEqual(reason, TrpHirePatch.BuildReason(151.0));
            Assert.Equal("TRP-Hire: hiring", ModMoneyScope.DisplayReason(reason));
            Assert.Equal(1, LiveOnlyIncome.CaptureModQuery(
                new StrategyConversionQuery { InputFunds = -50000f, Reason = "CrewRecruited" }, 150.25, reason));
            GameAction row = Assert.Single(Ledger.Actions, a => a.Type == GameActionType.FundsSpending);
            Assert.True(LiveOnlyIncome.IsModCostRow(row));
            Assert.Equal(50000f, row.FundsSpent);
            Assert.False(LiveOnlyIncome.ShouldDropOnLoad(row, LoadKind.PlainRewind, 100, null));
            Assert.Equal("Loss (TRP-Hire: hiring) -50000", GameActionDisplay.GetDescription(row, Game.Modes.CAREER));
        }

        // A kerbal only a hire row names: renamed, flown and rewound he would come back twice.
        [Fact]
        public void AHiredKerbal_IsOnTheTimeline()
        {
            var rows = new List<GameAction>
            {
                new GameAction { Type = GameActionType.KerbalHire, KerbalName = Jeb },
                new GameAction { Type = GameActionType.KerbalDismissal, KerbalName = Bill },
            };
            Assert.True(CrewModCompat.HasHireRow(rows, Jeb));
            Assert.False(CrewModCompat.HasHireRow(rows, Bill));
            Assert.False(CrewModCompat.HasHireRow(null, Jeb));
        }

        // catches: renaming a kerbal in the middle of the recorded flight, who would then be missing at its end.
        [Fact]
        public void TheFlightBeingRecorded_NamesWhoStartedAboardAndWhoWasTakenOut()
        {
            var ship = new ConfigNode("VESSEL");
            ship.AddNode("PART").AddValue("crew", Jeb);
            var recordings = new[]
            {
                new Recording { RecordingId = "empty" },
                new Recording
                {
                    RecordingId = "ship", GhostVisualSnapshot = ship,
                    CrewTakenOutAlive = new List<CrewTakenOut> { new CrewTakenOut { UT = 5, Kerbal = Bill } },
                },
            };
            Assert.True(CrewModCompat.IsNamedByRecordings(recordings, Jeb));
            Assert.True(CrewModCompat.IsNamedByRecordings(recordings, Bill));
            Assert.False(CrewModCompat.IsNamedByRecordings(recordings, "Bob Kerman"));
            Assert.False(CrewModCompat.IsNamedByRecordings(null, Jeb));
        }

        [Fact]
        public void ThePick_PassesOverTheHeldOnes()
        {
            var available = new[] { Kerbal(Jeb), Kerbal(Bill) };
            Assert.Equal(Bill, KerbalModPickPatch.NextFree(available, n => n == Jeb).name);
            Assert.Null(KerbalModPickPatch.NextFree(available, n => true));
        }

        [Fact]
        public void ThePick_TakesOneWhoClosesAReFly_OnlyWhenNobodyElseIsFree()
        {
            var available = new[] { Kerbal(Jeb), Kerbal(Bill) };
            Assert.Equal(Bill, KerbalModPickPatch.NextFree(available, n => false, n => n == Jeb).name);
            Assert.Equal(Jeb, KerbalModPickPatch.NextFree(available, n => n == Bill, n => n == Jeb).name);
            Assert.Equal(Jeb, KerbalModPickPatch.NextFree(available, n => false, n => true).name);
        }

        [Theory]
        [InlineData(true, false, 0, 3, false)]
        [InlineData(false, false, 0, 3, true)]
        [InlineData(false, false, 3, 3, false)]
        [InlineData(false, false, 0, 0, false)]
        // back from a docking port's seat to the pod whose crew he never left
        [InlineData(false, true, 1, 3, false)]
        public void AFreeIvaSeat_IsAMoveOnlyIntoAnotherPartWithRoom(
            bool same, bool alreadyItsCrew, int crew, int capacity, bool moves)
        {
            Assert.Equal(moves, CrewFreeIvaSeatPatch.ChangesPart(same, alreadyItsCrew, crew, capacity));
        }

        // catches: patching Ship Manifest at the start of the program. Its roster window's static
        // constructor then throws without the mod's texts, and the mod is dead for the session.
        [Fact]
        public void ShipManifest_IsPatchedOnceAGameIsUp()
        {
            Assembly parsek = typeof(ParsekHarmony).Assembly;
            List<Type> atStart = ParsekHarmony.PatchClasses(parsek, whenAGameIsUp: false);
            List<Type> later = ParsekHarmony.PatchClasses(parsek, whenAGameIsUp: true);
            Assert.Equal(new[]
            {
                "CrewModScopePatch", "ShipManifestAddPatch", "ShipManifestEditPatch",
                "ShipManifestHirePatch", "ShipManifestMoveManyPatch", "ShipManifestMovePatch",
            }, later.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal));
            Assert.Empty(atStart.Intersect(later));
            Assert.Contains(typeof(CrewModAddPatch), atStart);
        }

        private sealed class FakeTransfer
        {
            public ProtoCrewMember FromCrewMember { get; internal set; }
            public bool IsStockXfer { get; internal set; }
        }

        // catches: a refused transfer that starts again every frame, or a kerbal lost on his way.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ARefusedTransfer_DropsOnlyOneTakenOverFromStock(bool takenOver)
        {
            var transfer = new FakeTransfer { FromCrewMember = Kerbal(Jeb), IsStockXfer = takenOver };
            ShipManifestMovePatch.DropTakenOver(transfer);
            Assert.False(transfer.IsStockXfer);
            Assert.Equal(takenOver, transfer.FromCrewMember == null);
        }

        [Fact]
        public void StocksPick_ResolvesForTheHook()
        {
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(KerbalRoster), nameof(KerbalRoster.GetNextAvailableKerbal),
                new[] { typeof(ProtoCrewMember.KerbalType) }));
        }

        private static ProtoCrewMember Kerbal(string name,
            ProtoCrewMember.KerbalType type = ProtoCrewMember.KerbalType.Crew)
        {
            // The constructor asks the live game for his trait.
            var kerbal = (ProtoCrewMember)FormatterServices.GetUninitializedObject(typeof(ProtoCrewMember));
            SetName(kerbal, name);
            kerbal.trait = "Pilot";
            Field("_type").SetValue(kerbal, type);
            return kerbal;
        }

        private static void SetName(ProtoCrewMember kerbal, string name) => Field("_name").SetValue(kerbal, name);

        private static FieldInfo Field(string name) => AccessTools.DeclaredField(typeof(ProtoCrewMember), name);
    }
}
