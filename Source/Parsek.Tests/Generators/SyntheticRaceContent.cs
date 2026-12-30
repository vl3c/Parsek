using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.InGameTests;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// A made-up game of fifteen parts in the three installs a race content table is built from,
    /// run through the dump tool's own code. Its parts change from install to install the way spike
    /// S6 measured the real ones to; the numbers are invented and no text is stock's. The dumps
    /// and the table the script makes of them are committed under
    /// <c>Fixtures/RaceContent/synthetic/</c>; <c>PARSEK_WRITE_RACE_CONTENT=1</c> writes the dumps anew.
    /// </summary>
    internal static class SyntheticRaceContent
    {
        internal const string TableId = "race-content-999";
        internal static readonly string[] Sources = { "stock", "restock", "restock-plus" };

        internal static string Folder => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "..", "..", "..", "Fixtures", "RaceContent"));

        internal static string DumpPath(string folder, string source)
        {
            return Path.Combine(Folder, folder, source + ".dump.cfg");
        }

        internal sealed class Part
        {
            internal string Name, Url, Node;
            internal int EntryCost;
            internal float Cost;
            internal ConfigNode Config;

            /// <summary>As the dump reads it: the made-up modules of mods are ModSomething, never ModuleSomething.</summary>
            internal GameplayValues Values => RaceContentDump.ReadStock(Config, Cost,
                name => !name.StartsWith("Mod", StringComparison.Ordinal) || name.StartsWith("Module", StringComparison.Ordinal));
        }

        internal static ConfigNode Cfg(string text)
        {
            return ConfigNode.Parse(text.Replace("{", "\n{\n").Replace("}", "\n}\n").Replace(";", "\n"));
        }

        internal static List<Part> Parts(string source)
        {
            bool restock = source != "stock", plus = source == "restock-plus";
            var parts = new List<Part>
            {
                // ReStock+ makes the small tank cheaper, lighter and smaller.
                New("miniFuelTank", "Squad/Parts/FuelTank/a", "general", 900, plus ? 20 : 75,
                    "mass = " + (plus ? "0.01" : "0.025") + "; crashTolerance = 6; RESOURCE { name = Oxidizer; maxAmount = "
                    + (plus ? "8" : "22") + " } RESOURCE { name = LiquidFuel; maxAmount = " + (plus ? "6" : "18") + " }"),
                // ReStock+ halves its gimbal range.
                New("liquidEngineT91", "SquadExpansion/MakingHistory/Parts/Engine/b", "general", 5000, 1100,
                    Engine("ModuleEnginesFX", "210", "; flowMultCap = 1.15; UPGRADES { UPGRADE { name__ = moreThrust; techRequired__ = heavy; maxThrust = 230; description__ = Made up } }")
                    + " MODULE { name = ModuleGimbal; gimbalRange = " + (plus ? "2" : "4") + " }"),
                New("InflatableAirlock", "Squad/Parts/Utility/c", "general", 4000, 700,
                    "mass = 0.2; MODULE { name = ModuleInflatableDoor } " + (restock ? "MODULE { name = ModuleDecouple; ejectionForce = 40 }" : "")),
                New("Clydesdale", "SquadExpansion/MakingHistory/Parts/Engine/d", "heavy", 15000, 18500,
                    Engine("ModuleEnginesFX", "3300") + " MODULE { name = ModuleGimbal; gimbalRange = 1.5 } "
                    + (restock ? "MODULE { name = ModuleGimbal; gimbalRange = 0.5 } MODULE { name = ModRestockGlow }" : "MODULE { name = FXModuleAnimateThrottle }")),
                New("LaunchEscapeSystem", "Squad/Parts/Engine/e", "general", 2000, 1000,
                    Engine("ModuleEngines", "750") + (plus ? " MODULE { name = ModuleDecouple; ejectionForce = 55 }" : "")),
                New("probeCore", "Squad/Parts/Command/f", "start", 0, 300,
                    "mass = 0.05; skinMaxTemp = 1200; MODULE { name = ModuleCommand } MODULE { name = ModuleReactionWheel; PitchTorque = 0.3; YawTorque = 0.3; RollTorque = 0.3 }"
                    + " MODULE { name = ModuleDataTransmitter; antennaType = INTERNAL; antennaPower = 5000; antennaCombinable = True; antennaCombinableExponent = 0.8 } MODULE { name = ModKrpcHook }"),
                // Two paint jobs, and one that is heavier; ReStock+ adds a third shape, and lists it twice as it does on five tubes.
                New("adapter", "Squad/Parts/Structural/g", "general", 100, 50,
                    "mass = 0.1; MODULE { name = ModulePartVariants; VARIANT { name = White; mass = 0.0; cost = 0 } VARIANT { name = Orange } VARIANT { name = Solid; mass = 0.05; cost = 25 } "
                    + (plus ? "VARIANT { name = Truss; mass = -0.02 } VARIANT { name = Truss; mass = -0.02 }" : "") + " }"),
                New("rotor", "SquadExpansion/Serenity/Parts/Rotor/h", "heavy", 8000, 900,
                    "mass = 0.4; MODULE { name = ModuleRoboticServoRotor }"),
                New("rtg", "Squad/Parts/Electrical/i", "heavy", 12000, 23300,
                    "mass = 0.08; MODULE { name = ModuleGenerator; isAlwaysActive = True; OUTPUT_RESOURCE { name = ElectricCharge; rate = 0.8 } }"),
                New("chutePod", "Squad/Parts/Command/n", "general", 600, 450,
                    "mass = 0.7; CrewCapacity = 1; RESOURCE { name = Ablator; maxAmount = 90 }"
                    + " MODULE { name = ModuleParachute; fullyDeployedDrag = 480; deployAltitude = 900; canopyName = made up }"
                    + " MODULE { name = ModuleAblator; ablativeResource = Ablator; lossExp = -7000; lossConst = 0.2 }"),
                New("flapWing", "Squad/Parts/Aero/o", "general", 300, 220,
                    "mass = 0.06; MODULE { name = ModuleLiftingSurface; deflectionLiftCoeff = 0.9 } MODULE { name = ModuleControlSurface; deflectionLiftCoeff = 0.3; ctrlSurfaceRange = 18 }"),
                New("kerbalEVA", "Squad/Parts/Prebuilt/j", "", 0, 0, "mass = 0.045; MODULE { name = KerbalEVA }"),
                New("kerbalEVAVintage", "SquadExpansion/MakingHistory/Parts/Prebuilt/k", "", 0, 0, "mass = 0.045; MODULE { name = KerbalEVA }"),
                New("mumech.box", "MechJeb2/Parts/l", "general", 1, 1, "mass = 0.001; MODULE { name = ModMechJeb }"),
            };
            if (plus)
                parts.Add(New("restock.tank", "ReStockPlus/Parts/FuelTank/m", "general", 700, 40,
                    "mass = 0.03; RESOURCE { name = LiquidFuel; maxAmount = 40 }"));
            return parts;
        }

        internal static Dictionary<string, string> Resources()
        {
            return new Dictionary<string, string>
            {
                { "Ablator", RaceContentTable.ResourceValues(0.002f, 0.6f, 350, "NO_FLOW", "NONE") },
                { "ElectricCharge", RaceContentTable.ResourceValues(0, 0, 0, "STAGE_PRIORITY_FLOW", "PUMP") },
                { "LiquidFuel", RaceContentTable.ResourceValues(0.004f, 0.7f, 2000, "STAGE_STACK_FLOW", "PUMP") },
                { "Oxidizer", RaceContentTable.ResourceValues(0.006f, 0.2f, 1500, "STAGE_STACK_FLOW", "PUMP") },
            };
        }

        /// <summary>Made-up physics, but for the names, and two planets.</summary>
        internal static RaceWorldReading World()
        {
            var world = new RaceWorldReading();
            foreach (KeyValuePair<string, int> name in RaceWorldValues.PhysicsNames)
                world.Physics.Add(name.Key, Enumerable.Range(0, name.Value).Select(i => name.Value == 1 ? 1 : 0.5 + i / 8.0).ToArray());
            world.Physics["DragMultiplier"][0] = 8;
            world.Physics["KerbalCrewMass"][0] = 0.045;
            world.Planets.Add("Kerbin", new[] { 600000, 1.0012, 21549.42518309, 70000, 1.2, 1, 13500000000, 0, 0 });
            world.Planets.Add("Mun", new[] { 200000, 0.166, 138984.4, 0, 0, 0, 12000000, 0.01, 0.2 });
            foreach (string planet in world.Planets.Keys)
                world.Places.Add(planet, RacePlanetPlace.Stock[planet]);
            return world;
        }

        /// <summary>The table the script made of the three installs.</summary>
        internal static RaceContentTable Table(string id = TableId)
        {
            RaceContentTable table;
            string reason;
            if (!RaceContentTable.TryParse(Encoding.UTF8.GetBytes(File.ReadAllText(Path.Combine(Folder, "synthetic", "table.cfg")).Replace(TableId, id)), out table, out reason))
                throw new InvalidDataException(reason);
            return table;
        }

        /// <summary>One of the three installs as the live probe reads it, titled as a player knows it.</summary>
        internal static RaceContentSeen Seen(string source = "stock")
        {
            RaceContentTable table = Table();
            var seen = new RaceContentSeen { Resources = Resources() };
            seen.Nodes.AddRange(table.Nodes.Values);
            foreach (KeyValuePair<string, string> upgrade in table.Upgrades)
                seen.Upgrades.Add(upgrade.Key, upgrade.Value);
            foreach (KeyValuePair<string, string> experiment in table.Experiments)
                seen.Experiments.Add(experiment.Key, experiment.Value);
            foreach (KeyValuePair<string, string> body in table.Bodies)
                seen.Bodies.Add(body.Key, body.Value);
            foreach (string[] title in new[]
            {
                new[] { "node/start", "Start" }, new[] { "node/general", "General Rocketry" }, new[] { "node/heavy", "Heavy Rocketry" },
                new[] { "upgrade/moreThrust", "More Thrust" }, new[] { "experiment/look", "Look Around" }, new[] { "resource/LiquidFuel", "Liquid Fuel" },
            })
                seen.Titles.Add(title[0], title[1]);
            foreach (Part part in Parts(source))
                seen.Parts.Add(new RaceSeenPart
                {
                    Name = part.Name, Title = "The " + part.Name, Node = part.Node, EntryCost = part.EntryCost,
                    Values = GameplayFingerprint.Read(part.Config, part.Cost), FolderName = RaceModCatalog.FolderOf(part.Url),
                });
            foreach (string module in seen.Parts.SelectMany(p => p.Values.Modules).Select(m => m.Name).Distinct())
                seen.ModuleFolders.Add(module, module == "ModMechJeb" ? "MechJeb2" : module == "ModKrpcHook" ? "kRPC"
                    : module == "ModRestockGlow" ? "ReStock" : "Squad");
            return seen;
        }

        internal static string Dump(string source)
        {
            var dump = new RaceContentDump();
            string[] added = source == "stock" ? new string[0] : source == "restock" ? new[] { "ReStock" } : new[] { "ReStock", "ReStockPlus" };
            foreach (string folder in new[] { "000_Harmony", "MechJeb2", "Parsek", "Squad", "SquadExpansion" }.Concat(added))
                dump.Add("folder", folder);
            dump.Add("trees", "1");
            foreach (string key in new[] { "node", "stockNode" })
                dump.AddTree(key, new[]
                {
                    Cfg("id = start; cost = 0; hideEmpty = False; anyToUnlock = False"),
                    Cfg("id = general; cost = 20.0; hideEmpty = false; anyToUnlock = False; Parent { parentID = start; lineFrom = RIGHT }"),
                    Cfg("id = heavy; cost = 90; hideEmpty = True; anyToUnlock = True; Parent { parentID = start } Parent { parentID = general }"),
                });
            dump.AddUpgrade(Cfg("name = moreThrust; techRequired = heavy; entryCost = 500"));
            dump.AddExperiment(Cfg("id = look; baseValue = 3; scienceCap = 6; dataScale = 1; situationMask = 7"));
            dump.AddBody("Kerbin", RaceContentTable.BodyValues(0.3f, 0.4f, 0.7f, 0.9f, 1f, 1.5f, 1f));
            dump.AddBody("Mun", RaceContentTable.BodyValues(4f, 1f, 1f, 1f, 3f, 2f, 2f));
            foreach (KeyValuePair<string, string> resource in Resources())
                dump.AddResource(resource.Key, resource.Value);
            dump.AddWorld(World());
            foreach (Part part in Parts(source))
                dump.AddPart(part.Name, part.Url, part.Node, part.EntryCost, part.Values);
            return string.Join("\n", dump.Lines) + "\n";
        }

        internal static string Engine(string module, string thrust, string more = "")
        {
            return "mass = 1.5; maxTemp = 2000; maximum_drag = 0.2; MODULE { name = " + module + "; minThrust = 0; maxThrust = " + thrust
                + "; fxOffset = 0, 0, 0.1" + more + "; atmosphereCurve { key = 0 310; key = 1 270.50; key = 6 0.001 }"
                + " PROPELLANT { name = LiquidFuel; ratio = 0.8 } PROPELLANT { name = Oxidizer; ratio = 1.2 } }";
        }

        private static Part New(string name, string url, string node, int entryCost, float cost, string config)
        {
            return new Part { Name = name, Url = url, Node = node, EntryCost = entryCost, Cost = cost, Config = Cfg(config) };
        }
    }
}
