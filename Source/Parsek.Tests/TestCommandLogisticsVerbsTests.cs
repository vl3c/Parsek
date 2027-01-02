using System;
using System.Collections.Generic;
using Parsek.Logistics;
using Parsek.TestCommands;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Pure coverage for the <c>SealSlot</c> decision core (the fifth strict promotion
    /// out of the M-A2 reserved list). The verb's whole arg grammar and its
    /// already-sealed / incomplete classification are decidable without KSP, so they
    /// are pinned here; the Unity applier only calls
    /// <c>UnfinishedFlightSealHandler.TrySeal</c> and reads the store.
    /// </summary>
    public class TestCommandSealSlotTests
    {
        // ---- ResolveTarget ----

        [Fact]
        public void ResolveTarget_NoArgs_RejectsTargetArgMissing()
        {
            SealTargetSelection sel = TestCommandSealSlot.ResolveTarget(null, null, null);
            Assert.False(sel.Ok);
            Assert.Equal(TestCommandSealSlot.TargetArgMissingReason, sel.RejectReason);
            Assert.Equal(SealTargetMode.None, sel.Mode);
        }

        [Fact]
        public void ResolveTarget_EmptyArgs_RejectsTargetArgMissing()
        {
            SealTargetSelection sel = TestCommandSealSlot.ResolveTarget("", "", "");
            Assert.False(sel.Ok);
            Assert.Equal(TestCommandSealSlot.TargetArgMissingReason, sel.RejectReason);
        }

        [Fact]
        public void ResolveTarget_TreeOnly_SelectsTreeMode()
        {
            SealTargetSelection sel = TestCommandSealSlot.ResolveTarget(null, null, "tree-1");
            Assert.True(sel.Ok);
            Assert.Equal(SealTargetMode.Tree, sel.Mode);
            Assert.Equal("tree-1", sel.TreeId);
        }

        [Fact]
        public void ResolveTarget_RpAndSlot_SelectsSlotMode()
        {
            SealTargetSelection sel = TestCommandSealSlot.ResolveTarget("rp-7", "2", null);
            Assert.True(sel.Ok);
            Assert.Equal(SealTargetMode.Slot, sel.Mode);
            Assert.Equal("rp-7", sel.RewindPointId);
            Assert.Equal(2, sel.SlotIndex);
        }

        // An absent / unparseable / negative slot all ride InvokeRewind's unknown-slot
        // token rather than a separate missing-arg reason - that verb's documented
        // choice, kept so the two slot-addressed verbs share one vocabulary.
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("abc")]
        [InlineData("1.5")]
        [InlineData("-1")]
        public void ResolveTarget_RpWithBadSlot_RejectsUnknownSlot(string slotArg)
        {
            SealTargetSelection sel = TestCommandSealSlot.ResolveTarget("rp-7", slotArg, null);
            Assert.False(sel.Ok);
            Assert.Equal(TestCommandSealSlot.UnknownSlotReason, sel.RejectReason);
        }

        // The SimulateStockSwitchClick pid-beats-vessel precedent: a caller who supplies
        // both spellings gets the PRECISE selector, never a refusal to debug.
        [Fact]
        public void ResolveTarget_BothSpellings_RpWins()
        {
            SealTargetSelection sel = TestCommandSealSlot.ResolveTarget("rp-7", "0", "tree-1");
            Assert.True(sel.Ok);
            Assert.Equal(SealTargetMode.Slot, sel.Mode);
            Assert.Null(sel.TreeId);
        }

        // ---- RecordingIdsNeedingSeal / CountUnsealed ----

        [Fact]
        public void RecordingIdsNeedingSeal_NullTree_IsEmpty()
        {
            Assert.Empty(TestCommandSealSlot.RecordingIdsNeedingSeal(null));
            Assert.Equal(0, TestCommandSealSlot.CountUnsealed(new RecordingTree { Id = "t" }));
        }

        [Fact]
        public void RecordingIdsNeedingSeal_AllImmutable_IsEmpty()
        {
            RecordingTree tree = TreeWith(MergeState.Immutable, MergeState.Immutable);
            Assert.Empty(TestCommandSealSlot.RecordingIdsNeedingSeal(tree));
            Assert.Equal(0, TestCommandSealSlot.CountUnsealed(tree));
        }

        [Fact]
        public void RecordingIdsNeedingSeal_ReportsEveryOpenMember()
        {
            RecordingTree tree = TreeWith(
                MergeState.Immutable,
                MergeState.CommittedProvisional,
                MergeState.NotCommitted);

            List<string> pending = TestCommandSealSlot.RecordingIdsNeedingSeal(tree);
            Assert.Equal(2, pending.Count);
            Assert.Contains("r1", pending);
            Assert.Contains("r2", pending);
            Assert.DoesNotContain("r0", pending);
            Assert.Equal(2, TestCommandSealSlot.CountUnsealed(tree));
        }

        // A null slot cannot prove un-sealed - the same reason
        // RouteCandidateFinder.IsTreeFullySealed skips it. If this ever counted a null
        // as open, a tree with a stale dictionary hole could never be sealed and the
        // verb would report seal-incomplete forever.
        [Fact]
        public void RecordingIdsNeedingSeal_SkipsNullSlots()
        {
            RecordingTree tree = TreeWith(MergeState.Immutable);
            tree.Recordings["hole"] = null;
            Assert.Empty(TestCommandSealSlot.RecordingIdsNeedingSeal(tree));
        }

        // ---- terminal classification ----

        [Fact]
        public void ClassifyTreeSealVerdict_SplitsOnRemaining()
        {
            Assert.Equal("OK", TestCommandSealSlot.ClassifyTreeSealVerdict(0));
            Assert.Equal("ERROR", TestCommandSealSlot.ClassifyTreeSealVerdict(1));
        }

        // The incomplete tail must NEVER be "unknown". TrySeal seals a recording's
        // slot's EFFECTIVE tip rather than the recording, so a member that is not its
        // own slot's tip stays open after a SUCCESSFUL seal and nothing ever closes it -
        // that is a KNOWN, named, fixture-shape state, and calling it unknown sends an
        // operator hunting a handler failure that never happened.
        [Fact]
        public void ResolveIncompleteReason_NamesTheNoRefusalCase()
        {
            Assert.Equal("member-not-slot-tip",
                TestCommandSealSlot.ResolveIncompleteReason(null));
            Assert.Equal("member-not-slot-tip",
                TestCommandSealSlot.ResolveIncompleteReason(""));
            // A real handler refusal still wins - it is the more specific fact.
            Assert.Equal("tip-unresolvable",
                TestCommandSealSlot.ResolveIncompleteReason("tip-unresolvable"));
        }

        // The RVR-2 "no-op guard" shape: a lane may issue SealSlot against a fixture
        // whose trees are already sealed and must get OK, never a reject.
        [Fact]
        public void IsAlreadySealed_OnlyWhenNothingSealedAndNothingLeft()
        {
            Assert.True(TestCommandSealSlot.IsAlreadySealed(0, 0));
            Assert.False(TestCommandSealSlot.IsAlreadySealed(2, 0));
            Assert.False(TestCommandSealSlot.IsAlreadySealed(0, 1));
        }

        private static RecordingTree TreeWith(params MergeState[] states)
        {
            var tree = new RecordingTree { Id = "t", RootRecordingId = "r0" };
            for (int i = 0; i < states.Length; i++)
            {
                tree.AddOrReplaceRecording(new Recording
                {
                    RecordingId = "r" + i,
                    TreeId = "t",
                    MergeState = states[i]
                });
            }
            return tree;
        }
    }

    /// <summary>
    /// Pure coverage for the <c>RouteCommand</c> decision core (the sixth strict
    /// promotion out of the M-A2 reserved list): the sub-action grammar, the optional
    /// args, the three-tier route selector, and the create-refusal classification that
    /// tells a lane WHICH candidacy gate closed.
    /// </summary>
    public class TestCommandRouteCommandTests
    {
        // ---- action grammar ----

        [Theory]
        [InlineData("create")]
        [InlineData("send-once")]
        [InlineData("pause")]
        [InlineData("activate")]
        [InlineData("cancel")]
        public void IsKnownAction_AcceptsTheV1Vocabulary(string action)
        {
            Assert.True(TestCommandRouteCommand.IsKnownAction(action));
        }

        // Fail-closed and case-sensitive, the scene= / site= convention: a silently
        // accepted mis-spelling would drive the wrong sub-command.
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("Create")]
        [InlineData("CREATE")]
        [InlineData("send_once")]
        [InlineData("sendonce")]
        [InlineData("Delete")]
        [InlineData("remove")]
        [InlineData("dismiss")]
        public void IsKnownAction_RefusesEverythingElse(string action)
        {
            Assert.False(TestCommandRouteCommand.IsKnownAction(action));
        }

        [Theory]
        [InlineData("link")]
        [InlineData("unlink")]
        [InlineData("set-cadence")]
        [InlineData("rescan")]
        [InlineData("delete")]
        public void IsKnownAction_AcceptsTheRoundTripAndCadenceActions(string action)
        {
            Assert.True(TestCommandRouteCommand.IsKnownAction(action));
        }

        [Fact]
        public void IsRouteOperation_IsEveryNonCreateActionAndStatusOpsAreItsSubset()
        {
            Assert.False(TestCommandRouteCommand.IsRouteOperation("create"));
            foreach (string action in new[] { "send-once", "pause", "activate",
                                              "link", "unlink", "set-cadence", "rescan",
                                              "delete", "cancel" })
            {
                Assert.True(TestCommandRouteCommand.IsRouteOperation(action),
                    action + " addresses an existing route and needs route=");
            }

            // The status subset is what still hands the route to RouteOrchestrator and
            // reports only its status; the other three call different production surfaces
            // and report different before/after fields, so they must NOT be in it.
            Assert.True(TestCommandRouteCommand.IsStatusOperation("send-once"));
            Assert.True(TestCommandRouteCommand.IsStatusOperation("pause"));
            Assert.True(TestCommandRouteCommand.IsStatusOperation("activate"));
            Assert.True(TestCommandRouteCommand.IsStatusOperation("cancel"));
            Assert.False(TestCommandRouteCommand.IsStatusOperation("link"));
            Assert.False(TestCommandRouteCommand.IsStatusOperation("unlink"));
            Assert.False(TestCommandRouteCommand.IsStatusOperation("set-cadence"));
            Assert.False(TestCommandRouteCommand.IsStatusOperation("rescan"));
            Assert.False(TestCommandRouteCommand.IsStatusOperation("delete"));
            Assert.False(TestCommandRouteCommand.IsStatusOperation("goto"));
            Assert.False(TestCommandRouteCommand.IsStatusOperation("watch"));
            Assert.False(TestCommandRouteCommand.IsStatusOperation("warp-next"));
            Assert.False(TestCommandRouteCommand.IsStatusOperation("create"));
            Assert.False(TestCommandRouteCommand.IsStatusOperation(null));
        }

        [Fact]
        public void TheActionVocabularyIsExactlyTheSixteenTokens()
        {
            Assert.Equal(
                new[] { "create", "send-once", "pause", "activate",
                        "link", "unlink", "set-cadence", "rescan", "delete", "trim", "sections",
                        "goto", "watch", "cancel", "cargo", "warp-next" },
                TestCommandRouteCommand.KnownActions);
            // Every admitted action is either create or a route operation - no token can
            // pass IsKnownAction and then fall through both appliers.
            foreach (string action in TestCommandRouteCommand.KnownActions)
            {
                Assert.True(action == TestCommandRouteCommand.ActionCreate
                            || TestCommandRouteCommand.IsRouteOperation(action));
            }
        }

        // ---- action=delete ----

        // Fails if: delete stops being route-addressed (it would fall into the create
        // branch and demand tree=), joins the status subset (the applier would hand the
        // route to RouteOrchestrator instead of RouteStore.RemoveRoute), or its refusals
        // stop being the shared selector tokens and the post-act compound.
        [Fact]
        public void Delete_IsRouteAddressed_RefusesThroughTheSharedSelector()
        {
            Assert.Equal("delete", TestCommandRouteCommand.ActionDelete);
            Assert.True(TestCommandRouteCommand.IsRouteOperation(TestCommandRouteCommand.ActionDelete));
            Assert.False(TestCommandRouteCommand.IsStatusOperation(TestCommandRouteCommand.ActionDelete));

            List<Route> routes = Routes(("aaaa1111", "Alpha"), ("aaaa2222", "Beta"));
            Assert.Equal(TestCommandRouteCommand.RouteArgMissingReason,
                TestCommandRouteCommand.ResolveRoute(routes, null).RejectReason);
            Assert.Equal(TestCommandRouteCommand.RouteArgMissingReason,
                TestCommandRouteCommand.ResolveRoute(routes, "").RejectReason);
            Assert.Equal(TestCommandRouteCommand.UnknownRouteReason,
                TestCommandRouteCommand.ResolveRoute(routes, "zzzz").RejectReason);
            Assert.Equal(TestCommandRouteCommand.RouteAmbiguousReason,
                TestCommandRouteCommand.ResolveRoute(routes, "aaaa").RejectReason);
            Assert.Equal("route-action-refused delete",
                TestCommandRouteCommand.ActionRefusedMsg(TestCommandRouteCommand.ActionDelete));
        }

        // ---- cadence= ----

        [Fact]
        public void CadenceArg_IsItsOwnKeyAndNotInterval()
        {
            // interval= already means SECONDS on action=create. Reusing it for a
            // multiplier is how a spec author writes 3 and gets three seconds.
            Assert.Equal("cadence", TestCommandRouteCommand.CadenceArg);
            Assert.Equal("partner", TestCommandRouteCommand.PartnerArg);
            Assert.NotEqual("interval", TestCommandRouteCommand.CadenceArg);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void TryParseCadenceArg_AbsentIsMissingRatherThanADefault(string raw)
        {
            Assert.False(TestCommandRouteCommand.TryParseCadenceArg(
                raw, out int n, out string reject));
            Assert.Equal(0, n);
            Assert.Equal(TestCommandRouteCommand.CadenceArgMissingReason, reject);
        }

        [Theory]
        [InlineData("1", 1)]
        [InlineData("2", 2)]
        [InlineData("14", 14)]
        public void TryParseCadenceArg_AcceptsAnIntegerOfAtLeastOne(string raw, int expected)
        {
            Assert.True(TestCommandRouteCommand.TryParseCadenceArg(
                raw, out int n, out string reject));
            Assert.Equal(expected, n);
            Assert.Null(reject);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-1")]
        [InlineData("1.5")]
        [InlineData("1,5")]
        [InlineData("two")]
        [InlineData("2x")]
        public void TryParseCadenceArg_SubOneAndNonIntegerAreInvalidRatherThanClamped(
            string raw)
        {
            // ApplyMultiplier clamps N >= 1 SILENTLY, so a spec that wrote 0 and was
            // clamped would read as a successful edit to 1. Refused instead.
            Assert.False(TestCommandRouteCommand.TryParseCadenceArg(
                raw, out _, out string reject));
            Assert.Equal(TestCommandRouteCommand.CadenceArgInvalidReason, reject);
        }

        [Fact]
        public void TryParseCadenceArg_IsInvariantCultureUnderACommaDecimalCulture()
        {
            // Proves the site is invariant rather than making a culture-dependent one
            // pass: "1,5" must stay invalid and "12" must stay 12 under de-DE.
            System.Globalization.CultureInfo saved =
                System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    new System.Globalization.CultureInfo("de-DE");
                Assert.True(TestCommandRouteCommand.TryParseCadenceArg(
                    "12", out int n, out _));
                Assert.Equal(12, n);
                Assert.False(TestCommandRouteCommand.TryParseCadenceArg(
                    "1,5", out _, out _));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // ---- link classification ----

        [Fact]
        public void ClassifyLink_AcceptsAFreshPair()
        {
            Assert.Equal(RouteLinkRefusal.None,
                TestCommandRouteCommand.ClassifyLink("a", null, "b", null));
        }

        [Fact]
        public void ClassifyLink_AnAlreadyBidirectionalSamePairIsAnIdempotentAccept()
        {
            // The store treats it as a true that deliberately PRESERVES the live
            // alternation cursors, so a lane re-asserting a link must see that success
            // rather than a complaint.
            Assert.Equal(RouteLinkRefusal.None,
                TestCommandRouteCommand.ClassifyLink("a", "b", "b", "a"));
        }

        [Fact]
        public void ClassifyLink_AOneSidedHalfLinkOfTheSamePairStillReachesTheRepair()
        {
            // The store's own guard does not match a half-link either: it falls through to
            // the mutation, which repairs it. Classifying it as a refusal would make that
            // repair unreachable from the seam.
            Assert.Equal(RouteLinkRefusal.None,
                TestCommandRouteCommand.ClassifyLink("a", "b", "b", null));
            Assert.Equal(RouteLinkRefusal.None,
                TestCommandRouteCommand.ClassifyLink("a", null, "b", "a"));
        }

        [Fact]
        public void ClassifyLink_SelfLinkIsNamed()
        {
            Assert.Equal(RouteLinkRefusal.SelfLink,
                TestCommandRouteCommand.ClassifyLink("a", null, "a", null));
            Assert.Equal("link-self", TestCommandRouteCommand.LinkRefusalToken(
                RouteLinkRefusal.SelfLink));
        }

        [Fact]
        public void ClassifyLink_EitherEndpointLinkedElsewhereIsNamed_InBothDirections()
        {
            // The mirror direction matters: the store refuses on EITHER endpoint, so a
            // classification that only checked the subject would send a lane to the wrong
            // fix half the time.
            Assert.Equal(RouteLinkRefusal.AlreadyLinkedElsewhere,
                TestCommandRouteCommand.ClassifyLink("a", "z", "b", null));
            Assert.Equal(RouteLinkRefusal.AlreadyLinkedElsewhere,
                TestCommandRouteCommand.ClassifyLink("a", null, "b", "z"));
            Assert.Equal(RouteLinkRefusal.AlreadyLinkedElsewhere,
                TestCommandRouteCommand.ClassifyLink("a", "z", "b", "y"));
            Assert.Equal("link-already-linked",
                TestCommandRouteCommand.LinkRefusalToken(
                    RouteLinkRefusal.AlreadyLinkedElsewhere));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void ClassifyLink_NoPartnerAtAllIsTheNoCandidateReject(string partnerId)
        {
            Assert.Equal(RouteLinkRefusal.NoCandidate,
                TestCommandRouteCommand.ClassifyLink("a", null, partnerId, null));
            Assert.Equal("link-no-candidate",
                TestCommandRouteCommand.LinkRefusalToken(RouteLinkRefusal.NoCandidate));
        }

        // catches: an action=link without partner= taking itself, a route that already has a
        // partner, or a broken row, instead of the first free route in list order.
        [Fact]
        public void FirstUnlinkedPartner_IsTheFirstOtherFreeRoute()
        {
            Route R(string id, string linkedTo = null) => new Parsek.Tests.Generators.RouteFixtureBuilder()
                .WithId(id).WithLinkedRouteId(linkedTo).Build();
            var routes = new List<Route> { R("a"), null, R(""), R("b", "c"), R("c", "b"), R("z"), R("m") };

            Assert.Equal("z", TestCommandRouteCommand.FirstUnlinkedPartner(routes, "a").Id);
            Assert.Equal("a", TestCommandRouteCommand.FirstUnlinkedPartner(routes, "z").Id);
            Assert.Null(TestCommandRouteCommand.FirstUnlinkedPartner(new List<Route> { R("a"), R("b", "c") }, "a"));
            Assert.Null(TestCommandRouteCommand.FirstUnlinkedPartner(routes, ""));
            Assert.Null(TestCommandRouteCommand.FirstUnlinkedPartner(null, "a"));
        }

        [Fact]
        public void LinkRefusalToken_IsNullForNone()
        {
            Assert.Null(TestCommandRouteCommand.LinkRefusalToken(RouteLinkRefusal.None));
        }

        // catches: the cargo action changing another stop than the player's row would, a resource
        // given a number of spaces, or a bad argument doing something.
        [Theory]
        [InlineData("evaChute", null, "false", null, "1 part off 0")]
        [InlineData("evaChute", null, null, "3", "1 part - 3")]
        [InlineData("evaChute", "1", "true", "99", "1 part on 99")]
        [InlineData("LiquidFuel", null, "false", null, "0 resource off 0")]
        [InlineData("LiquidFuel", "1", "false", null, "1 resource off 0")]
        [InlineData("LiquidFuel", null, null, "2", "cargo-arg-invalid")]
        [InlineData("evaChute", null, null, null, "cargo-arg-invalid")]
        [InlineData("evaChute", null, "no", null, "cargo-arg-invalid")]
        [InlineData("evaChute", null, null, "0", "cargo-arg-invalid")]
        [InlineData("evaChute", null, null, "100", "cargo-arg-invalid")]
        [InlineData("evaChute", "-1", "false", null, "cargo-arg-invalid")]
        [InlineData(null, null, "false", null, "cargo-arg-invalid")]
        [InlineData("evaChute", "0", "false", null, "cargo-item-unknown")]
        [InlineData("evaChute", "7", "false", null, "cargo-item-unknown")]
        [InlineData("Ore", null, "false", null, "cargo-item-unknown")]
        public void TheCargoArguments(string item, string stop, string deliver, string spaces, string expected)
        {
            var fuel = new Dictionary<string, double> { { "LiquidFuel", 10.0 } };
            var route = new Route
            {
                Id = "r", Stops = new List<RouteStop>
                {
                    new RouteStop { DeliveryManifest = fuel },
                    new RouteStop
                    {
                        DeliveryManifest = fuel,
                        InventoryDeliveryManifest = new List<InventoryPayloadItem>
                        {
                            new InventoryPayloadItem { PartName = "evaChute", IdentityHash = "h", Quantity = 1 },
                        },
                    },
                },
            };

            bool ok = TestCommandRouteCommand.TryParseCargoArgs(route, item, stop, deliver, spaces,
                out TestCommandRouteCommand.RouteCargoArgs args, out string reject);

            Assert.Equal(expected, ok
                ? args.StopIndex + (args.IsPart ? " part " : " resource ")
                    + (args.Deliver.HasValue ? args.Deliver.Value ? "on" : "off" : "-") + " " + args.Spaces
                : reject);
        }

        [Fact]
        public void MapPartnerReject_KeepsTheTwoSelectorsApart()
        {
            // route= and partner= are both resolved by ResolveRoute, so one shared token
            // would leave a lane guessing WHICH selector missed.
            Assert.Equal("partner-ambiguous", TestCommandRouteCommand.MapPartnerReject(
                TestCommandRouteCommand.RouteAmbiguousReason));
            Assert.Equal("unknown-partner", TestCommandRouteCommand.MapPartnerReject(
                TestCommandRouteCommand.UnknownRouteReason));
            Assert.Equal("unknown-partner", TestCommandRouteCommand.MapPartnerReject(
                TestCommandRouteCommand.RouteArgMissingReason));
            Assert.Equal("unknown-partner", TestCommandRouteCommand.MapPartnerReject(null));
        }

        [Fact]
        public void EveryNewRejectTokenIsDistinctAndSpelledAsTheHarnessMirrorsIt()
        {
            var tokens = new[]
            {
                TestCommandRouteCommand.UnknownPartnerReason,
                TestCommandRouteCommand.PartnerAmbiguousReason,
                TestCommandRouteCommand.LinkSelfReason,
                TestCommandRouteCommand.LinkAlreadyLinkedReason,
                TestCommandRouteCommand.LinkNoCandidateReason,
                TestCommandRouteCommand.RouteNotLinkedReason,
                TestCommandRouteCommand.CadenceArgMissingReason,
                TestCommandRouteCommand.CadenceArgInvalidReason,
                TestCommandRouteCommand.CadenceUnchangedReason,
            };
            Assert.Equal(
                new[] { "unknown-partner", "partner-ambiguous", "link-self",
                        "link-already-linked", "link-no-candidate", "route-not-linked",
                        "cadence-arg-missing", "cadence-arg-invalid",
                        "cadence-unchanged" },
                tokens);
            // Distinct from each other and from the pre-existing route tokens, so no
            // lane's existing gate changes meaning.
            Assert.Equal(tokens.Length, new HashSet<string>(tokens).Count);
            foreach (string t in tokens)
            {
                Assert.NotEqual(TestCommandRouteCommand.UnknownRouteReason, t);
                Assert.NotEqual(TestCommandRouteCommand.RouteAmbiguousReason, t);
                Assert.NotEqual(TestCommandRouteCommand.RouteActionRefusedReason, t);
            }
        }

        [Fact]
        public void TheActionRefusedCompoundStillCoversTheNewActions()
        {
            // The generic compound stays as the answer to a production false the
            // pre-call classification did not predict.
            Assert.Equal("route-action-refused link",
                TestCommandRouteCommand.ActionRefusedMsg(
                    TestCommandRouteCommand.ActionLink));
            Assert.Equal("route-action-refused unlink",
                TestCommandRouteCommand.ActionRefusedMsg(
                    TestCommandRouteCommand.ActionUnlink));
            Assert.Equal("route-action-refused set-cadence",
                TestCommandRouteCommand.ActionRefusedMsg(
                    TestCommandRouteCommand.ActionSetCadence));
        }

        // ---- interval= ----

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void TryParseIntervalArg_AbsentIsTheDefaultSentinel(string raw)
        {
            double seconds;
            Assert.True(TestCommandRouteCommand.TryParseIntervalArg(raw, out seconds));
            Assert.Equal(0.0, seconds);
        }

        [Fact]
        public void TryParseIntervalArg_AcceptsInvariantCultureDouble()
        {
            double seconds;
            Assert.True(TestCommandRouteCommand.TryParseIntervalArg("451.25", out seconds));
            Assert.Equal(451.25, seconds, 9);
        }

        [Theory]
        [InlineData("abc")]
        [InlineData("0")]
        [InlineData("-5")]
        [InlineData("NaN")]
        [InlineData("Infinity")]
        [InlineData("451,25")]  // comma locale must not sneak through
        public void TryParseIntervalArg_RefusesNonPositiveOrNonFinite(string raw)
        {
            double seconds;
            Assert.False(TestCommandRouteCommand.TryParseIntervalArg(raw, out seconds));
        }

        [Fact]
        public void ResolveName_EmptyMeansBuilderNamesIt()
        {
            Assert.Null(TestCommandRouteCommand.ResolveName(null));
            Assert.Null(TestCommandRouteCommand.ResolveName(""));
            Assert.Equal("Runway Fuel Run", TestCommandRouteCommand.ResolveName("Runway Fuel Run"));
        }

        // ---- ResolveRoute ----

        [Fact]
        public void ResolveRoute_MissingSelector_RejectsRouteArgMissing()
        {
            RouteSelection sel = TestCommandRouteCommand.ResolveRoute(Routes(), null);
            Assert.False(sel.Ok);
            Assert.Equal(TestCommandRouteCommand.RouteArgMissingReason, sel.RejectReason);
        }

        [Fact]
        public void ResolveRoute_NoRoutes_RejectsUnknownRoute()
        {
            RouteSelection sel = TestCommandRouteCommand.ResolveRoute(new List<Route>(), "abc");
            Assert.False(sel.Ok);
            Assert.Equal(TestCommandRouteCommand.UnknownRouteReason, sel.RejectReason);
        }

        [Fact]
        public void ResolveRoute_ExactId_Matches()
        {
            List<Route> routes = Routes(("aaaa1111", "Alpha"), ("bbbb2222", "Beta"));
            RouteSelection sel = TestCommandRouteCommand.ResolveRoute(routes, "bbbb2222");
            Assert.True(sel.Ok);
            Assert.Equal("bbbb2222", sel.Route.Id);
            Assert.Equal("id", sel.MatchKind);
        }

        // The tier that makes a logged handle usable: every route line prints
        // RouteIds.Short (the first 8 chars), which is what a lane HAS - a full
        // Guid("N") id is minted at create time and cannot be pinned in a spec.
        [Fact]
        public void ResolveRoute_UniqueIdPrefix_Matches()
        {
            List<Route> routes = Routes(("aaaa1111ffff", "Alpha"), ("bbbb2222ffff", "Beta"));
            RouteSelection sel = TestCommandRouteCommand.ResolveRoute(routes, "bbbb2222");
            Assert.True(sel.Ok);
            Assert.Equal("bbbb2222ffff", sel.Route.Id);
            Assert.Equal("id-prefix", sel.MatchKind);
        }

        [Fact]
        public void ResolveRoute_IdPrefixIsCaseInsensitive()
        {
            List<Route> routes = Routes(("abcdef0123", "Alpha"));
            RouteSelection sel = TestCommandRouteCommand.ResolveRoute(routes, "ABCDEF");
            Assert.True(sel.Ok);
            Assert.Equal("id-prefix", sel.MatchKind);
        }

        [Fact]
        public void ResolveRoute_AmbiguousPrefix_RejectsRouteAmbiguous()
        {
            List<Route> routes = Routes(("aaaa1111", "Alpha"), ("aaaa2222", "Beta"));
            RouteSelection sel = TestCommandRouteCommand.ResolveRoute(routes, "aaaa");
            Assert.False(sel.Ok);
            Assert.Equal(TestCommandRouteCommand.RouteAmbiguousReason, sel.RejectReason);
            Assert.Equal(2, sel.Matches);
        }

        // An exact id wins outright, so an unrelated route appearing later can never
        // turn a caller's precise handle into an ambiguity.
        [Fact]
        public void ResolveRoute_ExactIdBeatsAnAmbiguousPrefix()
        {
            List<Route> routes = Routes(("aaaa", "Alpha"), ("aaaa1111", "Beta"));
            RouteSelection sel = TestCommandRouteCommand.ResolveRoute(routes, "aaaa");
            Assert.True(sel.Ok);
            Assert.Equal("Alpha", sel.Route.Name);
            Assert.Equal("id", sel.MatchKind);
        }

        [Fact]
        public void ResolveRoute_UniqueName_Matches()
        {
            List<Route> routes = Routes(("aaaa1111", "Runway Fuel Run"), ("bbbb2222", "Beta"));
            RouteSelection sel = TestCommandRouteCommand.ResolveRoute(routes, "Runway Fuel Run");
            Assert.True(sel.Ok);
            Assert.Equal("aaaa1111", sel.Route.Id);
            Assert.Equal("name", sel.MatchKind);
        }

        // RouteBuilder generates DEFAULT names, so duplicates are ordinary rather than
        // exotic; an arbitrary pick would silently operate the wrong route.
        [Fact]
        public void ResolveRoute_DuplicateName_RejectsRouteAmbiguous()
        {
            List<Route> routes = Routes(("aaaa1111", "Supply Run"), ("bbbb2222", "Supply Run"));
            RouteSelection sel = TestCommandRouteCommand.ResolveRoute(routes, "Supply Run");
            Assert.False(sel.Ok);
            Assert.Equal(TestCommandRouteCommand.RouteAmbiguousReason, sel.RejectReason);
        }

        [Fact]
        public void ResolveRoute_NoMatch_RejectsUnknownRoute()
        {
            List<Route> routes = Routes(("aaaa1111", "Alpha"));
            RouteSelection sel = TestCommandRouteCommand.ResolveRoute(routes, "zzzz");
            Assert.False(sel.Ok);
            Assert.Equal(TestCommandRouteCommand.UnknownRouteReason, sel.RejectReason);
        }

        // ---- ClassifyCreateRefusal ----

        [Fact]
        public void ClassifyCreateRefusal_EligibleCandidate_IsNone()
        {
            Assert.Equal(RouteCreateRefusal.None,
                TestCommandRouteCommand.ClassifyCreateRefusal(
                    treeFound: true, dismissed: false, treeFinished: true,
                    analysisEligible: true, alreadyPromoted: false));
        }

        // The gate order mirrors RouteCandidateFinder.DeriveCandidates' own walk
        // (dismissed -> sealed -> eligible -> promoted) so the token names the FIRST
        // closed gate. Each row below fails EVERY later gate too, so a reordering
        // shows up as the wrong token rather than as a silent pass.
        [Fact]
        public void ClassifyCreateRefusal_NamesTheFirstClosedGate()
        {
            Assert.Equal(RouteCreateRefusal.UnknownTree,
                TestCommandRouteCommand.ClassifyCreateRefusal(false, true, false, false, true));
            Assert.Equal(RouteCreateRefusal.CandidateDismissed,
                TestCommandRouteCommand.ClassifyCreateRefusal(true, true, false, false, true));
            Assert.Equal(RouteCreateRefusal.TreeNotFinished,
                TestCommandRouteCommand.ClassifyCreateRefusal(true, false, false, false, true));
            Assert.Equal(RouteCreateRefusal.CandidateIneligible,
                TestCommandRouteCommand.ClassifyCreateRefusal(true, false, true, false, true));
            Assert.Equal(RouteCreateRefusal.CandidateAlreadyPromoted,
                TestCommandRouteCommand.ClassifyCreateRefusal(true, false, true, true, true));
        }

        [Fact]
        public void RefusalToken_MapsEveryRefusal()
        {
            Assert.Equal("unknown-tree",
                TestCommandRouteCommand.RefusalToken(RouteCreateRefusal.UnknownTree));
            Assert.Equal("candidate-dismissed",
                TestCommandRouteCommand.RefusalToken(RouteCreateRefusal.CandidateDismissed));
            Assert.Equal("tree-not-finished",
                TestCommandRouteCommand.RefusalToken(RouteCreateRefusal.TreeNotFinished));
            Assert.Equal("candidate-ineligible",
                TestCommandRouteCommand.RefusalToken(RouteCreateRefusal.CandidateIneligible));
            Assert.Equal("candidate-already-promoted",
                TestCommandRouteCommand.RefusalToken(RouteCreateRefusal.CandidateAlreadyPromoted));
            Assert.Null(TestCommandRouteCommand.RefusalToken(RouteCreateRefusal.None));
        }

        // The analysis status rides as a compound tail so a lane learns WHY the
        // analysis rejected, not merely that it did. The harness classifies off the
        // head token (the refly-gate shape), so the tail costs nothing there.
        [Fact]
        public void RefusalMsg_IneligibleCarriesTheAnalysisStatus()
        {
            Assert.Equal("candidate-ineligible MissingRouteProof",
                TestCommandRouteCommand.RefusalMsg(
                    RouteCreateRefusal.CandidateIneligible,
                    RouteAnalysisStatus.MissingRouteProof));
            Assert.Equal("candidate-ineligible UndockedStartOrigin",
                TestCommandRouteCommand.RefusalMsg(
                    RouteCreateRefusal.CandidateIneligible,
                    RouteAnalysisStatus.UndockedStartOrigin));
            // Every other refusal is a bare token - the status would be noise.
            Assert.Equal("tree-not-finished",
                TestCommandRouteCommand.RefusalMsg(
                    RouteCreateRefusal.TreeNotFinished, RouteAnalysisStatus.Eligible));
        }

        [Fact]
        public void CompoundMsgs_CarryTheirDetailAndNeverGoEmpty()
        {
            // `source-no-longer-eligible` rather than `interval-below-transit`: the
            // funnel always passes allowIntervalBelowTransit:true, so the builder
            // CLAMPS a short interval instead of rejecting it and that reason is
            // unreachable from this verb. An example that pins an unreachable token
            // teaches a spec author the wrong thing to grep for.
            Assert.Equal("route-build-rejected source-no-longer-eligible",
                TestCommandRouteCommand.BuildRejectedMsg("source-no-longer-eligible"));
            Assert.Equal("route-build-rejected unknown",
                TestCommandRouteCommand.BuildRejectedMsg(null));
            Assert.Equal("route-action-refused activate",
                TestCommandRouteCommand.ActionRefusedMsg("activate"));
            Assert.Equal("route-action-refused unknown",
                TestCommandRouteCommand.ActionRefusedMsg(""));
        }

        private static List<Route> Routes(params (string id, string name)[] rows)
        {
            var list = new List<Route>();
            foreach ((string id, string name) in rows)
                list.Add(new Route { Id = id, Name = name });
            return list;
        }
    }

    /// <summary>
    /// End-to-end coverage for what the two logistics verbs actually DRIVE, using the
    /// production surfaces they call: the candidacy gate the seal opens
    /// (<c>RouteCandidateFinder</c>), the shared create funnel
    /// (<c>RouteCreationService</c>, which the Logistics window's "Create Route"
    /// button now also calls), and the three <c>RouteOrchestrator</c> operations.
    ///
    /// <para>The fixture is the committed ground-supply shape
    /// (<see cref="RouteWindowFixtures"/>, save <c>logistics-rover-a</c>): a
    /// KSC-Runway launch, a surface dock, a fuel + inventory transfer.</para>
    /// </summary>
    [Collection("Sequential")]
    public class TestCommandLogisticsVerbSeamTests : IDisposable
    {
        private const string TreeId = "tree-seam-supply";
        private const string RootRecordingId = "seam-rover-root";
        private const string DockChildRecordingId = "seam-rover-dock-merge";
        private const string BranchPointId = "bp-seam-rover-dock";

        private readonly List<string> logLines = new List<string>();

        public TestCommandLogisticsVerbSeamTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResourceTransferability.ResetForTesting();
            RouteStore.ResetForTesting();
            MissionStore.ResetForTesting();
        }

        public void Dispose()
        {
            MissionStore.ResetForTesting();
            RouteStore.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------
        // SealSlot: what the seal is FOR
        // ------------------------------------------------------------------

        // What the seal does, stated as the decision core sees it: one member open, and after
        // the production flip nothing is. The flight is a route candidate either way.
        [Fact]
        public void UnsealedTree_IsACandidate_BeforeAndAfterTheSeal()
        {
            RecordingTree tree = BuildSupplyTree();
            tree.Recordings[DockChildRecordingId].MergeState = MergeState.CommittedProvisional;

            Assert.False(RouteCandidateFinder.IsTreeFullySealed(tree));
            Assert.Single(RouteCandidateFinder.DeriveCandidates(
                new List<RecordingTree> { tree }, new List<Route>()));
            Assert.Equal(new[] { DockChildRecordingId }, TestCommandSealSlot.RecordingIdsNeedingSeal(tree));

            tree.Recordings[DockChildRecordingId].MergeState = MergeState.Immutable;

            Assert.Equal(0, TestCommandSealSlot.CountUnsealed(tree));
            Assert.Equal("OK", TestCommandSealSlot.ClassifyTreeSealVerdict(
                TestCommandSealSlot.CountUnsealed(tree)));
            Assert.True(RouteCandidateFinder.IsTreeFullySealed(tree));
            Assert.Single(RouteCandidateFinder.DeriveCandidates(
                new List<RecordingTree> { tree }, new List<Route>()));
        }

        // The gate input the create executor feeds ClassifyCreateRefusal, read off the real
        // finder: an open Re-Fly slot passes, a recording not committed yet does not.
        [Fact]
        public void CreateGate_OpenReFlySlotPasses_NotCommittedClassifiesTreeNotFinished()
        {
            RecordingTree tree = BuildSupplyTree();
            tree.Recordings[RootRecordingId].MergeState = MergeState.CommittedProvisional;
            Assert.Equal(RouteCreateRefusal.None, TestCommandRouteCommand.ClassifyCreateRefusal(
                true, false, RouteCandidateFinder.IsTreeFinished(tree), analysisEligible: true, alreadyPromoted: false));

            tree.Recordings[RootRecordingId].MergeState = MergeState.NotCommitted;
            RouteCreateRefusal refusal = TestCommandRouteCommand.ClassifyCreateRefusal(
                treeFound: true,
                dismissed: RouteStore.IsCandidateDismissed(TreeId),
                treeFinished: RouteCandidateFinder.IsTreeFinished(tree),
                analysisEligible: false,
                alreadyPromoted: false);
            Assert.Equal(RouteCreateRefusal.TreeNotFinished, refusal);
            Assert.Equal("tree-not-finished",
                TestCommandRouteCommand.RefusalMsg(refusal, RouteAnalysisStatus.Eligible));
        }

        // SEAL-LEAVES-SPLIT-CHAIN-HEAD-PROVISIONAL: the dock child
        // split into a chain whose head kept CommittedProvisional while the seal closed
        // the tip. The read behind the Create Route window's Re-Fly line must say sealed.
        [Fact]
        public void SealedSplitChain_ReadsSealed()
        {
            RecordingTree tree = BuildSupplyTree();
            Recording head = tree.Recordings[DockChildRecordingId];
            head.ChainId = "seam-dock-chain";
            head.ChainIndex = 0;
            head.MergeState = MergeState.CommittedProvisional;
            tree.AddOrReplaceRecording(new Recording
            {
                RecordingId = "seam-dock-chain-tip",
                TreeId = TreeId,
                ChainId = "seam-dock-chain",
                ChainIndex = 1,
                MergeState = MergeState.Immutable,
            });

            Assert.True(RouteCandidateFinder.IsTreeFullySealed(tree));
            Assert.Empty(TestCommandSealSlot.RecordingIdsNeedingSeal(tree));

            // The mirror: the same chain with the tip still open.
            tree.Recordings["seam-dock-chain-tip"].MergeState = MergeState.CommittedProvisional;
            Assert.False(RouteCandidateFinder.IsTreeFullySealed(tree));
        }

        // A sealed but analysis-rejected tree must carry the ANALYSIS token, not a
        // generic refusal: the fix for "no route proof" is a different flight, and the
        // status is the only thing that says so.
        [Fact]
        public void CreateGate_IneligibleTree_CarriesTheAnalysisStatus()
        {
            // Strip the root's origin proof: a sealed tree that starts undocked.
            RecordingTree tree = BuildSupplyTree();
            tree.Recordings[RootRecordingId].StartBodyName = null;
            tree.Recordings[RootRecordingId].LaunchSiteName = null;

            Assert.True(RouteCandidateFinder.IsTreeFullySealed(tree));
            RouteAnalysisResult analysis =
                RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.False(analysis.IsEligible);

            RouteCreateRefusal refusal = TestCommandRouteCommand.ClassifyCreateRefusal(
                true, false, true, analysis.IsEligible, false);
            Assert.Equal(RouteCreateRefusal.CandidateIneligible, refusal);
            Assert.Equal("candidate-ineligible " + analysis.Status,
                TestCommandRouteCommand.RefusalMsg(refusal, analysis.Status));
        }

        // ------------------------------------------------------------------
        // RouteCommand action=create: the shared production funnel
        // ------------------------------------------------------------------

        // catches: the seam verb and the Logistics window's "Create Route" button
        // drifting apart. Both call this one method, so what is pinned here (Paused,
        // stored, manual loop cleared, snapped cadence) is what a player click does.
        [Fact]
        public void CreatePausedFromCandidate_StoresAPausedRouteThroughTheProductionFunnel()
        {
            RouteCandidate candidate = BuildCandidate();
            double span = RouteWindowFixtures.RoverDockUT - RouteWindowFixtures.RoverRootSpanStartUT;

            RouteCreationService.RouteCreateOutcome outcome =
                RouteCreationService.CreatePausedFromCandidate(
                    candidate, "Seam Fuel Run", span, Game.Modes.SANDBOX, currentUT: 1000.0);

            Assert.Null(outcome.RejectReason);
            Assert.NotNull(outcome.Route);
            Route route = outcome.Route;

            // Paused, never Active: the operator verifies with send-once first, and an
            // activate is a separate explicit act.
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.Equal("Seam Fuel Run", route.Name);
            Assert.Single(route.Stops);

            // The interval is SNAPPED to N * TransitDuration by the builder; feeding the
            // rendered span back yields the N=1 floor.
            Assert.Equal(1, route.CadenceMultiplier);
            Assert.Equal(span, route.TransitDuration, 6);
            Assert.Equal(span, route.DispatchInterval, 6);

            // Stored, and findable by the selector the operation actions use.
            Route stored;
            Assert.True(RouteStore.TryGetRoute(route.Id, out stored));
            Assert.Same(route, stored);
            RouteSelection sel = TestCommandRouteCommand.ResolveRoute(
                RouteStore.CommittedRoutes, route.Id.Substring(0, 8));
            Assert.True(sel.Ok);
            Assert.Same(route, sel.Route);

            Assert.Contains(logLines, l =>
                l.Contains("[Route]") && l.Contains("CreatePausedFromCandidate created")
                && l.Contains("status=Paused"));
        }

        // Absent name= with no mission and no tree name: the from/to fallback, never an
        // empty string stamped over the default.
        [Fact]
        public void CreatePausedFromCandidate_NullName_NoMissionName_FallsBackToFromTo()
        {
            RouteCandidate candidate = BuildCandidate();
            double span = RouteWindowFixtures.RoverDockUT - RouteWindowFixtures.RoverRootSpanStartUT;

            RouteCreationService.RouteCreateOutcome outcome =
                RouteCreationService.CreatePausedFromCandidate(
                    candidate, null, span, Game.Modes.SANDBOX, currentUT: 1000.0);

            Assert.NotNull(outcome.Route);
            Assert.StartsWith("Route: ", outcome.Route.Name);
            Assert.Contains(logLines, l =>
                l.Contains("[Route]") && l.Contains("CreatePausedFromCandidate default name")
                && l.Contains("source=fallback-from-to"));
        }

        // catches: a created route still taking the from/to default when its mission has
        // a name, or the Create path and the Candidates row disagreeing on it (both read
        // RouteCreationService.ResolveDefaultName).
        [Fact]
        public void CreatePausedFromCandidate_NullName_TakesTheMissionName()
        {
            RouteCandidate candidate = BuildCandidate();
            MissionStore.EnsureDefaultsForTrees(new[] { candidate.Tree });
            MissionStore.RenameMission(MissionStore.FindOriginalMission(TreeId), "Duna Supply 1");
            double span = RouteWindowFixtures.RoverDockUT - RouteWindowFixtures.RoverRootSpanStartUT;

            string shown = RouteCreationService.ResolveDefaultName(candidate, out bool fromMission, out _);
            RouteCreationService.RouteCreateOutcome outcome =
                RouteCreationService.CreatePausedFromCandidate(
                    candidate, null, span, Game.Modes.SANDBOX, currentUT: 1000.0);

            Assert.True(fromMission);
            Assert.Equal("Duna Supply 1", shown);
            Assert.Equal("Duna Supply 1", outcome.Route.Name);
            Assert.Contains(logLines, l =>
                l.Contains("[Route]") && l.Contains("CreatePausedFromCandidate default name")
                && l.Contains("source=mission") && l.Contains("name='Duna Supply 1'"));
        }

        // catches: numbering that ignores the stored routes (committed AND dormant), and
        // any rename of an existing route by the create - existing names are untouched,
        // the old from/to form included.
        [Fact]
        public void CreatePausedFromCandidate_NullName_NumbersAgainstStoredRoutes_AndRenamesNone()
        {
            RouteCandidate candidate = BuildCandidate();
            MissionStore.EnsureDefaultsForTrees(new[] { candidate.Tree });
            MissionStore.RenameMission(MissionStore.FindOriginalMission(TreeId), "Duna Supply 1");
            Route first = StoreMinimalRoute("route-first", RouteStatus.Active);
            first.Name = "Duna Supply 1";
            Route old = StoreMinimalRoute("route-old", RouteStatus.Paused);
            old.Name = "Route: KSC → Duna";
            var dormant = new Route
            {
                Id = "route-dormant",
                Name = "Duna Supply 1 [2]",
                Status = RouteStatus.Paused,
                RecordingIds = new List<string>(),
                SourceRefs = new List<RouteSourceRef>(),
                Stops = new List<RouteStop> { new RouteStop() },
            };
            RouteStore.InstallRoutesAtRewind(
                new List<Route>(RouteStore.CommittedRoutes), new List<Route> { dormant });
            double span = RouteWindowFixtures.RoverDockUT - RouteWindowFixtures.RoverRootSpanStartUT;

            RouteCreationService.RouteCreateOutcome outcome =
                RouteCreationService.CreatePausedFromCandidate(
                    candidate, null, span, Game.Modes.SANDBOX, currentUT: 1000.0);

            Assert.Equal("Duna Supply 1 [3]", outcome.Route.Name);
            Assert.Equal("Duna Supply 1", first.Name);
            Assert.Equal("Route: KSC → Duna", old.Name);
            Assert.Equal("Duna Supply 1 [2]", dormant.Name);
        }

        // An explicit name= is taken verbatim, never numbered, even when it collides.
        [Fact]
        public void CreatePausedFromCandidate_ExplicitName_IsNotNumbered()
        {
            RouteCandidate candidate = BuildCandidate();
            MissionStore.EnsureDefaultsForTrees(new[] { candidate.Tree });
            MissionStore.RenameMission(MissionStore.FindOriginalMission(TreeId), "Duna Supply 1");
            StoreMinimalRoute("route-first", RouteStatus.Active).Name = "relay-c";
            double span = RouteWindowFixtures.RoverDockUT - RouteWindowFixtures.RoverRootSpanStartUT;

            RouteCreationService.RouteCreateOutcome outcome =
                RouteCreationService.CreatePausedFromCandidate(
                    candidate, "relay-c", span, Game.Modes.SANDBOX, currentUT: 1000.0);

            Assert.Equal("relay-c", outcome.Route.Name);
        }

        // The builder's own reject must surface verbatim as the compound tail so the
        // seam never reports a bare failure for a typed refusal. An interval below
        // transit is rejected only when the permissive flag is off, so drive the
        // reject the funnel CAN produce: a null analysis.
        [Fact]
        public void CreatePausedFromCandidate_NullCandidate_RejectsWithoutStoring()
        {
            RouteCreationService.RouteCreateOutcome outcome =
                RouteCreationService.CreatePausedFromCandidate(
                    null, null, 100.0, Game.Modes.SANDBOX, currentUT: 0.0);

            Assert.Null(outcome.Route);
            Assert.Equal(RouteCreationService.NullCandidateReason, outcome.RejectReason);
            Assert.Empty(RouteStore.CommittedRoutes);
            Assert.Equal("route-build-rejected null-candidate",
                TestCommandRouteCommand.BuildRejectedMsg(outcome.RejectReason));
        }

        // Once a route claims the source recording the tree stops being a candidate;
        // the executor reads exactly this and answers candidate-already-promoted.
        [Fact]
        public void CreatedRoute_MakesItsTreeAlreadyPromoted()
        {
            RouteCandidate candidate = BuildCandidate();
            double span = RouteWindowFixtures.RoverDockUT - RouteWindowFixtures.RoverRootSpanStartUT;
            RouteCreationService.CreatePausedFromCandidate(
                candidate, null, span, Game.Modes.SANDBOX, currentUT: 1000.0);

            Assert.Empty(RouteCandidateFinder.DeriveCandidates(
                new List<RecordingTree> { candidate.Tree },
                new List<Route>(RouteStore.CommittedRoutes)));

            Assert.Equal(RouteCreateRefusal.CandidateAlreadyPromoted,
                TestCommandRouteCommand.ClassifyCreateRefusal(
                    true, false, true, true, alreadyPromoted: true));
        }

        // ------------------------------------------------------------------
        // RouteCommand action=send-once | pause | activate
        // ------------------------------------------------------------------

        [Fact]
        public void Activate_OnAPausedRoute_Applies()
        {
            Route route = StoreMinimalRoute("route-activate", RouteStatus.Paused);

            Assert.True(RouteOrchestrator.TryActivate(route, 500.0));
            Assert.Equal(RouteStatus.Active, route.Status);
        }

        // TryActivate is Paused-only, so an already-Active route declines - and that
        // decline is the verb's ERROR route-action-refused, never a false OK.
        [Fact]
        public void Activate_OnAnActiveRoute_IsRefused()
        {
            Route route = StoreMinimalRoute("route-active", RouteStatus.Active);

            Assert.False(RouteOrchestrator.TryActivate(route, 500.0));
            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.Equal("route-action-refused activate",
                TestCommandRouteCommand.ActionRefusedMsg(TestCommandRouteCommand.ActionActivate));
        }

        [Fact]
        public void Pause_OnAnActiveRoute_Applies_AndIsRefusedWhenAlreadyPaused()
        {
            Route route = StoreMinimalRoute("route-pause", RouteStatus.Active);

            Assert.True(RouteOrchestrator.TryPause(route, 500.0));
            Assert.Equal(RouteStatus.Paused, route.Status);

            // Idempotence is NOT silent success here: a second pause declines, which the
            // verb reports as ERROR. That is deliberate - "pause" answering OK on an
            // already-paused route would make a lane's assertion vacuous.
            Assert.False(RouteOrchestrator.TryPause(route, 500.0));
        }

        [Fact]
        public void SendOnce_OnAPausedRoute_ArmsOneCycle()
        {
            Route route = StoreMinimalRoute("route-sendonce", RouteStatus.Paused);

            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 500.0));
            Assert.True(route.SendOnceArmed);
            Assert.True(route.PauseAfterCurrentCycle);
            Assert.Equal(RouteStatus.Active, route.Status);
        }

        // The statuses TrySendOneCycleNow refuses are the ones a lane must see as a
        // typed ERROR rather than as a green no-op.
        [Fact]
        public void SendOnce_OnAnInTransitRoute_IsRefused()
        {
            Route route = StoreMinimalRoute("route-intransit", RouteStatus.InTransit);

            Assert.False(RouteOrchestrator.TrySendOneCycleNow(route, 500.0));
            Assert.False(route.SendOnceArmed);
        }

        // The unknown / ambiguous selector rejects, read off the REAL store rather than
        // a hand-built list.
        [Fact]
        public void ResolveRoute_AgainstTheLiveStore_RejectsAnUnknownSelector()
        {
            StoreMinimalRoute("route-live", RouteStatus.Paused);

            RouteSelection miss = TestCommandRouteCommand.ResolveRoute(
                RouteStore.CommittedRoutes, "no-such-route");
            Assert.False(miss.Ok);
            Assert.Equal(TestCommandRouteCommand.UnknownRouteReason, miss.RejectReason);

            RouteSelection hit = TestCommandRouteCommand.ResolveRoute(
                RouteStore.CommittedRoutes, "route-live");
            Assert.True(hit.Ok);
        }

        // ------------------------------------------------------------------
        // Fixture
        // ------------------------------------------------------------------

        private static Route StoreMinimalRoute(string id, RouteStatus status)
        {
            var route = new Route
            {
                Id = id,
                Name = "Parsek Seam " + id,
                Status = status,
                CreatedUT = 0.0,
                NextDispatchUT = double.MaxValue,
                RecordingIds = new List<string>(),
                SourceRefs = new List<RouteSourceRef>(),
                Stops = new List<RouteStop> { new RouteStop() },
            };
            RouteStore.AddRoute(route);
            return route;
        }

        private static RouteCandidate BuildCandidate()
        {
            RecordingTree tree = BuildSupplyTree();
            RouteAnalysisResult analysis =
                RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible,
                $"the seam fixture must analyze Eligible, got {analysis.Status}");
            return new RouteCandidate { Tree = tree, Analysis = analysis };
        }

        /// <summary>The committed ground-supply shape: KSC-Runway root + a dock-merge
        /// child carrying the one surface delivery window. Every recording is born
        /// <see cref="MergeState.Immutable"/> (the Recording default), so the tree is
        /// SEALED unless a cell deliberately opens a member.</summary>
        private static RecordingTree BuildSupplyTree()
        {
            Recording root = Materialize(
                new RecordingBuilder("Supply Rover")
                    .WithRecordingId(RootRecordingId)
                    .WithLaunchIdentity(RouteWindowFixtures.RoverLaunchSiteName),
                RootRecordingId,
                treeOrder: 0,
                startUT: RouteWindowFixtures.RoverRootSpanStartUT,
                endUT: RouteWindowFixtures.RoverDockUT);

            Recording dockChild = Materialize(
                new RecordingBuilder("Supply Rover + Depot Rover")
                    .WithRecordingId(DockChildRecordingId)
                    .WithRouteConnectionWindow(RouteWindowFixtures.SurfaceDeliveryWindow()),
                DockChildRecordingId,
                treeOrder: 1,
                startUT: RouteWindowFixtures.RoverDockUT,
                endUT: RouteWindowFixtures.RoverUndockUT,
                parentBranchPointId: BranchPointId);

            var tree = new RecordingTree
            {
                Id = TreeId,
                RootRecordingId = RootRecordingId,
                ActiveRecordingId = DockChildRecordingId
            };
            tree.AddOrReplaceRecording(root);
            tree.AddOrReplaceRecording(dockChild);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = BranchPointId,
                ParentRecordingIds = new List<string> { RootRecordingId },
                ChildRecordingIds = new List<string> { DockChildRecordingId }
            });
            return tree;
        }

        private static Recording Materialize(
            RecordingBuilder builder,
            string recordingId,
            int treeOrder,
            double startUT,
            double endUT,
            string parentBranchPointId = null)
        {
            ConfigNode node = builder.BuildV3Metadata();

            var rec = new Recording { RecordingId = recordingId };
            RecordingTree.LoadRecordingResourceAndState(node, rec);

            rec.TreeId = TreeId;
            rec.TreeOrder = treeOrder;
            rec.ParentBranchPointId = parentBranchPointId;
            rec.StartBodyName = RouteWindowFixtures.RoverBodyName;
            rec.ExplicitStartUT = startUT;
            rec.ExplicitEndUT = endUT;
            return rec;
        }
    }
}
