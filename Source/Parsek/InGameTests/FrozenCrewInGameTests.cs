using System.Linq;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The kerbals lane FRZ-1 freezes, rewinds and thaws again (mods DeepFreeze and USI Life Support,
    /// todo DEEPFREEZE-FROZEN-KERBAL-READS-AS-DEAD), read on the ship the lane flies at its end.
    /// </summary>
    public class FrozenCrewInGameTests
    {
        private const string Freezer = "CRY-1300Freezer";
        private const string CryoTank = "USILS.CryoTank250";

        [InGameTest(Category = "FrozenCrewThawed", Scene = GameScenes.FLIGHT,
            Description = "The kerbals thawed on the ship Parsek brought back sit in the part they were frozen in, as living crew, and neither mod lists them as frozen")]
        public void TheThawedKerbalsSitInTheirFreezers()
        {
            Vessel ship = FlightGlobals.ActiveVessel;
            if (!FrozenCrewReader.AnyModLoaded)
                InGameAssert.Skip("neither DeepFreeze nor USI Life Support is installed");
            if (!ship.parts.Any(p => p.partInfo.name == Freezer) || !ship.parts.Any(p => p.partInfo.name == CryoTank))
                InGameAssert.Skip("the ship flown has no " + Freezer + " and " + CryoTank + " (lane FRZ-1's ship)");
            Expect(ship, "Jebediah Kerman", Freezer);
            Expect(ship, "Valentina Kerman", Freezer);
            Expect(ship, "Bill Kerman", CryoTank);
            string frozen = string.Join(", ", FrozenCrewReader.ReadShips().Aboard(ship).ToArray());
            InGameAssert.IsTrue(frozen.Length == 0, "still frozen aboard: " + frozen);
        }

        private static void Expect(Vessel ship, string name, string partName)
        {
            ProtoCrewMember pcm = HighLogic.CurrentGame.CrewRoster[name];
            Part seat = ship.parts.FirstOrDefault(p => p.protoModuleCrew.Contains(pcm));
            string read = $"{name}: part={(seat != null ? seat.partInfo.name : "none")} status={pcm.rosterStatus} type={pcm.type}";
            ParsekLog.Info("TestRunner", "FrozenCrewThawed " + read);
            InGameAssert.IsTrue(seat != null && seat.partInfo.name == partName
                && pcm.rosterStatus == ProtoCrewMember.RosterStatus.Assigned
                && pcm.type == ProtoCrewMember.KerbalType.Crew, read);
        }
    }
}
