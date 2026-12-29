using System;
using System.Collections.Generic;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The docking ports Parsek knows (<see cref="DockingPortModules"/>): stock's and the three of IR
    /// ConnectionSystem. The stubs carry the mod's own field names (IR-ConnectionSystem 1.0.13).
    /// </summary>
    [Collection("Sequential")]
    public class DockingPortModulesTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public DockingPortModulesTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private sealed class PortStub
        {
            public DockedVesselInfo vesselInfo = new DockedVesselInfo { name = "Tug", rootPartUId = 42 };
            public uint dockedPartUId = 7;
            public string DockStatus = "Docked";
        }

        private sealed class RenamedPortStub
        {
            public DockedVesselInfo info = null;
            public uint dockedPartUId = 7;
        }

        [Theory]
        [InlineData("ModuleDockingNode", true)]
        [InlineData("FlexoTube", true)]
        [InlineData("ModuleIRLEE", true)]
        [InlineData("ModuleIRGF", true)]
        [InlineData("ModuleIRBM", true)]
        [InlineData("ModuleIRAttachment", false)]
        [InlineData("ModuleGrappleNode", false)]
        [InlineData(null, false)]
        public void WhatIsADockingPort(string moduleName, bool expected)
        {
            Assert.Equal(expected, DockingPortModules.IsDockingPortName(moduleName));
        }

        [Fact]
        public void AModsPortIsReadByItsFieldNames()
        {
            Assert.True(DockingPortModules.TryReadFields(new PortStub(), "ModuleIRLEE", out DockingPortModules.PortState port));
            Assert.Equal(7u, port.DockedPartUId);
            Assert.Equal(42u, port.VesselInfo.rootPartUId);
        }

        [Fact]
        public void ARenamedFieldIsSaidOnce()
        {
            Assert.False(DockingPortModules.TryReadFields(new RenamedPortStub(), "ModuleIRBM", out _));
            Assert.False(DockingPortModules.TryReadFields(new RenamedPortStub(), "ModuleIRBM", out _));
            Assert.Single(logLines, l => l.Contains("[DockingPorts]") && l.Contains("ModuleIRBM") && l.Contains("NOT found"));
        }

        [Theory]
        [InlineData("Captured", true)]
        [InlineData("Pre Latched", true)]
        [InlineData("Latched", false)]
        [InlineData("Docked", false)]
        [InlineData("Ready", false)]
        public void WhichStatesPullAtAnotherShip(string state, bool expected)
        {
            Assert.Equal(expected, DockingPortModules.IsConnectionSystemCaptureState(state));
        }

        [Theory]
        [InlineData("ModuleIRLEE")]
        [InlineData("ModuleIRGF")]
        [InlineData("ModuleIRBM")]
        public void ARouteReadsTheDockFromASave(string moduleName)
        {
            var module = new ConfigNode("MODULE");
            module.AddValue("name", moduleName);
            module.AddValue("dockUId", "900");
            ConfigNode docked = module.AddNode("DOCKEDVESSEL");
            docked.AddValue("vesselName", "Tug");
            docked.AddValue("rootUId", "901");

            Assert.True(RouteEndpointPartScope.TryReadDockNode(
                moduleName, module, 3, out RouteEndpointPartScope.DockNodeRecord node));
            Assert.Equal(900u, node.DockedPartUId);
            Assert.True(node.HasVesselInfo);
        }

        private static ConfigNode Vessel(params (string uid, string module, string partner, string state)[] parts)
        {
            var vessel = new ConfigNode("VESSEL");
            foreach (var p in parts)
            {
                ConfigNode part = vessel.AddNode("PART");
                part.AddValue("uid", p.uid);
                ConfigNode module = part.AddNode("MODULE");
                module.AddValue("name", p.module);
                module.AddValue("state", p.state);
                module.AddValue("dockUId", p.partner);
                module.AddNode("DOCKEDVESSEL").AddValue("vesselName", "Other");
            }
            return vessel;
        }

        [Fact]
        public void APortWhosePartnerIsAboardKeepsIt()
        {
            ConfigNode vessel = Vessel(("1", "ModuleIRLEE", "2", "Docked"), ("2", "ModuleIRGF", "1", "Docked"));
            string before = vessel.ToString();
            Assert.Equal(0, DockingPortModules.ReleasePortsWithAbsentPartner(vessel));
            Assert.Equal(before, vessel.ToString());
        }

        // The player's rule for routes: a berthing ring or a latching end counts as a docking port. Any
        // other coupling is refused, and a joint that joins no two ships is no dock at all.
        [Theory]
        [InlineData("ModuleIRLEE", "ModuleIRGF", "DockingPort")]
        [InlineData("ModuleIRBM", "ModuleIRBM", "DockingPort")]
        [InlineData("ModuleDockingNode", "ModuleDockingNode", "DockingPort")]
        [InlineData("ModuleIRLEE", "ModuleGrappleNode", "Grapple")]
        [InlineData("ModuleIRLEE", null, "Unknown")]
        [InlineData("ModuleIRAttachment", "ModuleIRGF", "Unknown")]
        [InlineData("ModuleIRAttachment", "ModuleIRAttachment", "Unknown")]
        [InlineData("ModuleIRServo_v3", "ModuleIRServo_v3", "Unknown")]
        [InlineData("KASJointCableBase", "KASJointCableBase", "Unknown")]
        public void WhatARouteTakesForADock(string from, string to, string expected)
        {
            Assert.Equal(expected, ConnectionProducerClassifier.ClassifyCore(
                DockingPortModules.IsDockingPortName(from), DockingPortModules.IsDockingPortName(to),
                from == "ModuleGrappleNode", to == "ModuleGrappleNode").ToString());
        }

        [Theory]
        [InlineData("Captured")]
        [InlineData("Latched")]
        public void AnEndThatOnlyHoldsAShipIsNoDock(string state)
        {
            // "Captured" and "Latched" are a physics joint between two ships: no DOCKEDVESSEL is saved,
            // and the scope takes a record without one for no seam.
            var module = new ConfigNode("MODULE");
            module.AddValue("name", "ModuleIRLEE");
            module.AddValue("state", state);
            module.AddValue("dockUId", "900");
            Assert.True(RouteEndpointPartScope.TryReadDockNode(
                "ModuleIRLEE", module, 3, out RouteEndpointPartScope.DockNodeRecord node));
            Assert.False(node.HasVesselInfo);
        }

        [Fact]
        public void ARouteDockIsReadFromTheGamesOwnCoupleAlone()
        {
            // Stock fires onPartCouple from Part.Couple, which makes one ship of two; a joint fires nothing.
            var callers = new List<string>();
            foreach (string file in System.IO.Directory.GetFiles(System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek")), "*.cs", System.IO.SearchOption.AllDirectories))
            {
                if (file.Contains("InGameTests") || file.Contains(System.IO.Path.DirectorySeparatorChar + "obj")) continue;
                string code = SourceTextCache.ReadAllText(file);
                if (!code.Contains("ConnectionProducerClassifier.Classify(")) continue;
                callers.Add(System.IO.Path.GetFileName(file));
                int call = code.IndexOf("ConnectionProducerClassifier.Classify(", StringComparison.Ordinal);
                int couple = code.IndexOf("void OnPartCouple(GameEvents.FromToAction<Part, Part> data)", StringComparison.Ordinal);
                Assert.InRange(couple, 0, call);
                Assert.DoesNotContain("\n        internal void ", code.Substring(couple + 10, call - couple - 10));
            }
            Assert.Equal(new[] { "ParsekFlightSplitBrancher.cs" }, callers);
        }

        [Theory]
        [InlineData("ModuleIRLEE", "Latched", "Ready")]
        [InlineData("ModuleIRGF", "Latched", "Ready")]
        [InlineData("ModuleIRBM", "Latched", "Active")]
        [InlineData("ModuleIRBM", "Latched (passive)", "Passive")]
        public void APortThatHeldAShipNotAboardSpawnsOpen(string moduleName, string state, string rests)
        {
            ConfigNode vessel = Vessel(("1", moduleName, "77", state));
            Assert.Equal(1, DockingPortModules.ReleasePortsWithAbsentPartner(vessel));
            ConfigNode module = vessel.GetNode("PART").GetNode("MODULE");
            Assert.Equal("0", module.GetValue("dockUId"));
            Assert.Equal(rests, module.GetValue("state"));
            Assert.Null(module.GetNode("DOCKEDVESSEL"));
        }

        [Fact]
        public void StockPortsAreLeftToStock()
        {
            ConfigNode vessel = Vessel(("1", "ModuleDockingNode", "77", "Docked (docker)"));
            Assert.Equal(0, DockingPortModules.ReleasePortsWithAbsentPartner(vessel));
        }
    }
}
