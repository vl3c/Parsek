using System;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    [Collection("Sequential")]
    public class RuleAuditTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private LoopWorld world;

        public RuleAuditTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        [Theory]
        [InlineData("mun-landing-recorded", false)]
        [InlineData("station-direct-recorded", false)]
        [InlineData("station-direct-recorded", true)]
        [InlineData("depot-route-recorded", true)]
        [InlineData("duna-direct-landing-recorded", false)]
        [InlineData("minmus-duna-recorded", false)]
        [InlineData("mun-orbit-recorded", false)]
        [InlineData("minmus-orbit-recorded", false)]
        [InlineData("mun-minmus-recorded", false)]
        [InlineData("mun-duna-recorded", false)]
        [InlineData("minmus-ground-duna-recorded", false)]
        [InlineData("duna-long-park-landing-recorded", false)]
        [InlineData("moho2-landing-stock", false)]
        [InlineData("duna-ike-recorded", false)]
        [InlineData("jool-laythe-recorded", false)]
        [InlineData("jool-tour-recorded", false)]
        [InlineData("laythe-tylo-recorded", false)]
        [InlineData("vall-transfer-recorded", false)]
        [InlineData("kerbin-return-recorded", false)]
        [InlineData("station-phasing-recorded", true)]
        [InlineData("station-stay-recorded", true)]
        [InlineData("station-trio-recorded", true)]
        [InlineData("rover-route-recorded", true)]
        [InlineData("bdock-recorded", true)]
        [InlineData("bdock-redock-transfer-recorded", true)]
        [InlineData("interbody-route-recorded", true)]
        public void Look(string fixture, bool route)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture);
            if (route) f.AsRoute(); else f.Loop();
            Assert.True(f.Refusal == null, f.Refusal);
            output.WriteLine(f.Trip()?.ToString());
            output.WriteLine("line " + string.Join(" ", RuleAudit.ShipLine(f).Select(l => l.ToString())));
            output.WriteLine(RuleAudit.Run(f, 3).Table());
        }
    }
}
