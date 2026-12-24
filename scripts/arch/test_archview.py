"""Unit tests for scripts/arch/archview.py.

Run from the repo root:

    python -m unittest scripts/arch/test_archview.py

Stdlib only. The smoke tests at the end scan the real Source/Parsek tree and
the worktree's git history, so the extractor, the atlas and the history
metrics are exercised end to end. The history tests skip when the checkout
has no git history (a tarball or shallow clone).
"""

import contextlib
import datetime
import functools
import io
import json
import pathlib
import re
import sys
import tempfile
import unittest
from collections import Counter

_HERE = pathlib.Path(__file__).resolve().parent
if str(_HERE) not in sys.path:
    sys.path.insert(0, str(_HERE))

import archview  # noqa: E402

REPO_ROOT = _HERE.parents[1]
REAL_SOURCE = REPO_ROOT / "Source" / "Parsek"

RULES = [
    {"name": "Missions", "prefix": "^Mission"},
    {"name": "Logistics", "folder": "Logistics"},
    {"name": "Core", "prefix": ".*"},
]


class AssignModuleTests(unittest.TestCase):
    def test_folder_rule_beats_prefix_rule(self):
        rules = [
            {"name": "Missions", "prefix": "^Mission"},
            {"name": "Logistics", "folder": "Logistics"},
            {"name": "Core", "prefix": ".*"},
        ]
        self.assertEqual(archview.assign_module("Logistics/MissionRoute.cs", rules), "Logistics")

    def test_first_matching_prefix_wins(self):
        rules = [
            {"name": "First", "prefix": "^Mission"},
            {"name": "Second", "prefix": "^Miss"},
        ]
        self.assertEqual(archview.assign_module("MissionStore.cs", rules), "First")

    def test_catch_all_catches_unmatched_root_file(self):
        self.assertEqual(archview.assign_module("RandomThing.cs", RULES), "Core")

    def test_unknown_folder_is_unclassified(self):
        self.assertIsNone(archview.assign_module("NewFolder/Thing.cs", RULES))

    def test_backslash_paths_are_accepted(self):
        self.assertEqual(archview.assign_module("Logistics\\RouteModule.cs", RULES), "Logistics")

    def test_bin_obj_and_properties_directories_are_skipped(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            for directory in ("bin", "obj", "Properties", "Logistics"):
                (root / directory).mkdir()
            (root / "bin" / "Skipped.cs").write_text("class Skipped {}", encoding="utf-8")
            (root / "obj" / "Skipped.cs").write_text("class Skipped {}", encoding="utf-8")
            (root / "Properties" / "Skipped.cs").write_text("class Skipped {}", encoding="utf-8")
            (root / "Logistics" / "Kept.cs").write_text("class Kept {}", encoding="utf-8")
            (root / "Root.cs").write_text("class Root {}", encoding="utf-8")
            found = [path.as_posix() for path in archview.iter_source_files(root)]
        self.assertEqual(found, ["Logistics/Kept.cs", "Root.cs"])


class StripTests(unittest.TestCase):
    def test_line_comment_inside_string_does_not_strip_the_rest(self):
        source = 'var url = "http://example.test/x"; var after = 1;'
        stripped = archview.strip_comments_and_strings(source)
        self.assertIn("after", stripped)
        self.assertNotIn("http", stripped)

    def test_block_comment_spanning_lines_is_removed(self):
        source = "class Alpha {}\n/* hidden\n   hidden */\nclass Bravo {}"
        stripped = archview.strip_comments_and_strings(source)
        self.assertIn("Alpha", stripped)
        self.assertIn("Bravo", stripped)
        self.assertNotIn("hidden", stripped)

    def test_line_comment_is_removed(self):
        source = "class Alpha {} // class Bravo {}\nclass Charlie {}"
        stripped = archview.strip_comments_and_strings(source)
        self.assertIn("Alpha", stripped)
        self.assertIn("Charlie", stripped)
        self.assertNotIn("Bravo", stripped)

    def test_type_name_in_string_literal_is_not_a_reference(self):
        source = 'var message = "MissionStore";'
        type_modules = {"MissionStore": "Missions"}
        stripped = archview.strip_comments_and_strings(source)
        self.assertEqual(archview.references(stripped, type_modules, "Core"), [])

    def test_verbatim_string_is_stripped(self):
        source = 'var path = @"C:\\Temp\\MissionStore"; var after = 1;'
        stripped = archview.strip_comments_and_strings(source)
        self.assertNotIn("MissionStore", stripped)
        self.assertIn("after", stripped)

    def test_preprocessor_directive_lines_are_removed(self):
        source = "class Alpha {}\n    #region Spawn Decision\nclass Bravo {}\n#endregion\n"
        stripped = archview.strip_comments_and_strings(source)
        self.assertIn("Alpha", stripped)
        self.assertIn("Bravo", stripped)
        self.assertNotIn("Decision", stripped)
        self.assertNotIn("endregion", stripped)

    def test_hash_inside_a_line_is_not_a_directive(self):
        source = "var color = Parse(x); Decision d = null; // #region not here\nint y = 1;"
        stripped = archview.strip_comments_and_strings(source)
        self.assertIn("Decision d", stripped)
        self.assertIn("int y", stripped)


class DeclaredTypesAndReferencesTests(unittest.TestCase):
    SNIPPET = """
    namespace Demo
    {
        internal class LogisticsThing { }

        internal class MissionThing { }

        internal class UsesBoth
        {
            LogisticsThing first;
            MissionThing second;
        }
    }
    """

    def test_plain_method_call_sharing_a_type_name_is_not_a_reference(self):
        type_modules = {"Decision": "GameActions"}
        source = "return Decision(true, false, x);"
        self.assertEqual(archview.references(source, type_modules, "Ghost"), [])
        source = "var d = new Decision(true);"
        self.assertEqual(archview.references(source, type_modules, "Ghost"), [("Decision", "GameActions")])
        source = "Decision d = Make(); List<Decision> all;"
        self.assertEqual(archview.references(source, type_modules, "Ghost"), [("Decision", "GameActions")])

    def test_qualified_constructor_call_is_a_reference(self):
        type_modules = {
            "SeamNodeRecord": "Logistics",
            "AnchorFrame": "Rendering",
            "ParentAnchoredChild": "Rendering",
        }
        source = "var x = new RouteProofCapture.SeamNodeRecord();"
        self.assertEqual(
            archview.references(source, type_modules, "Recorder"),
            [("SeamNodeRecord", "Logistics")],
        )
        source = "var x = new AnchorFrame.ParentAnchoredChild(a, b);"
        self.assertEqual(
            archview.references(source, type_modules, "Recorder"),
            [("AnchorFrame", "Rendering"), ("ParentAnchoredChild", "Rendering")],
        )

    def test_declared_types(self):
        stripped = archview.strip_comments_and_strings(self.SNIPPET)
        self.assertEqual(
            archview.declared_types(stripped),
            ["LogisticsThing", "MissionThing", "UsesBoth"],
        )

    def test_references_from_a_third_module(self):
        stripped = archview.strip_comments_and_strings(self.SNIPPET)
        type_modules = {
            "LogisticsThing": "Logistics",
            "MissionThing": "Missions",
            "UsesBoth": "Core",
        }
        self.assertEqual(
            archview.references(stripped, type_modules, "Core"),
            [("LogisticsThing", "Logistics"), ("MissionThing", "Missions")],
        )

    def test_references_exclude_own_module(self):
        stripped = archview.strip_comments_and_strings(self.SNIPPET)
        type_modules = {
            "LogisticsThing": "Logistics",
            "MissionThing": "Missions",
            "UsesBoth": "Logistics",
        }
        self.assertEqual(
            archview.references(stripped, type_modules, "Logistics"),
            [("MissionThing", "Missions")],
        )

    def test_declared_types_ignore_short_names(self):
        stripped = archview.strip_comments_and_strings("class Key { } class Router { }")
        self.assertEqual(archview.declared_types(stripped), ["Router"])


class TypeDeclarationTests(unittest.TestCase):
    def test_modifiers_bases_and_where_clause(self):
        source = (
            "[SomeAttr(1)]\n"
            "public sealed partial class OuterThing : MonoBehaviour, Parsek.Logistics.Route, List<FooThing>\n"
            "    where T : class\n"
            "{\n"
            "    private static class InnerHelper : IRunnable { int Value; }\n"
            "}\n"
        )
        declaration_list = archview.type_declarations(source)
        declarations = {d["name"]: d for d in declaration_list}
        outer = declarations["OuterThing"]
        self.assertEqual(outer["kind"], "class")
        self.assertEqual(outer["modifiers"], {"public", "sealed", "partial"})
        self.assertEqual(outer["bases"], ["MonoBehaviour", "Route", "List"])
        self.assertIsNone(outer["enclosing"])
        helper = declarations["InnerHelper"]
        self.assertEqual(helper["enclosing"], "OuterThing")
        self.assertEqual(declaration_list[helper["parent"]]["name"], "OuterThing")

    def test_span_is_the_brace_body(self):
        source = "class BodyThing\n{\n    int Value;\n}\nclass NextThing { }"
        declarations = {d["name"]: d for d in archview.type_declarations(source)}
        start, end = declarations["BodyThing"]["span"]
        self.assertEqual(source[start], "{")
        self.assertEqual(source[end - 1], "}")
        self.assertEqual(source[start:end], "{\n    int Value;\n}")

    def test_record_declarations_are_ignored(self):
        source = "record PointPair(int X, int Y);\nrecord Pair(int X) { }\nclass AfterRecord { }"
        self.assertEqual(archview.declared_types(source), ["AfterRecord"])
        self.assertEqual([d["name"] for d in archview.type_declarations(source)], ["AfterRecord"])

    def test_record_class_and_struct_declarations_are_ignored(self):
        source = (
            "public record struct PairThing(int X);\n"
            "internal record class WrapThing(int Y);\n"
            "class AfterThing { }\n"
        )
        declarations = archview.type_declarations(source)
        self.assertEqual([d["name"] for d in declarations], ["AfterThing"])
        start, end = declarations[0]["span"]
        self.assertEqual(source[start:end], "{ }")

    def test_enum_underlying_type_is_not_a_base(self):
        declarations = archview.type_declarations("internal enum ModeThing : byte { A, B }")
        self.assertEqual(declarations[0]["kind"], "enum")
        self.assertEqual(declarations[0]["bases"], [])

    def test_interface_bases_are_kept(self):
        declarations = archview.type_declarations("interface IReaderThing : IBaseThing { }")
        self.assertEqual(declarations[0]["bases"], ["IBaseThing"])


def _role_of(snippet):
    return {d["name"]: archview.type_role(d) for d in archview.type_declarations(snippet)}


class TypeRoleTests(unittest.TestCase):
    def test_one_snippet_per_role(self):
        self.assertEqual(
            _role_of("[KSPAddon(KSPAddon.Startup.Flight, false)]\npublic class AddonThing { }")[
                "AddonThing"
            ],
            "entry",
        )
        self.assertEqual(_role_of("class MonoThing : MonoBehaviour { }")["MonoThing"], "entry")
        self.assertEqual(_role_of("interface IReaderThing { }")["IReaderThing"], "interface")
        self.assertEqual(_role_of("abstract class BaseThing { }")["BaseThing"], "abstract")
        self.assertEqual(_role_of("internal enum ModeThing { A, B }")["ModeThing"], "enum")
        self.assertEqual(_role_of("static class HelperThing { }")["HelperThing"], "static")
        self.assertEqual(
            _role_of("class ImplThing : IReaderThing { }")["ImplThing"], "implements"
        )
        self.assertEqual(_role_of("internal struct PairThing { public int X; }")["PairThing"], "data")
        self.assertEqual(_role_of("class DataThing { public int X = 1; }")["DataThing"], "data")
        self.assertEqual(_role_of("class ServiceThing { void Work() { } }")["ServiceThing"], "service")

    def test_order_static_beats_implements(self):
        self.assertEqual(_role_of("static class BothThing : IReaderThing { }")["BothThing"], "static")

    def test_order_interface_beats_bases(self):
        self.assertEqual(_role_of("interface IChildThing : IBaseThing { }")["IChildThing"], "interface")

    def test_harmony_patch_attribute_is_entry(self):
        roles = _role_of("[HarmonyPatch(typeof(FooThing))]\nclass PatchThing { }")
        self.assertEqual(roles["PatchThing"], "entry")


class TypeReferenceTests(unittest.TestCase):
    def test_reference_inside_nested_type_is_not_credited_to_outer(self):
        source = "class OuterThing { AlphaThing a; class InnerThing { BetaThing b; } GammaThing c; }"
        declarations = archview.type_declarations(source)
        table = {"OuterThing", "InnerThing", "AlphaThing", "BetaThing", "GammaThing"}
        refs = archview.type_references(source, declarations, table)
        self.assertEqual(refs["OuterThing"], {"AlphaThing", "GammaThing"})
        self.assertEqual(refs["InnerThing"], {"BetaThing"})

    def test_plain_method_call_is_not_a_reference(self):
        source = "class CallerThing { void Run() { Decision(true); var d = new Decision(); } }"
        declarations = archview.type_declarations(source)
        refs = archview.type_references(source, declarations, {"CallerThing", "Decision"})
        self.assertEqual(refs["CallerThing"], {"Decision"})


class MemberNameRuleTests(unittest.TestCase):
    # 2026-11-01: fields, enum members and member accesses that share a type's
    # name were read as references to the type, holding GameAction in the knot.

    def _refs(self, source, table):
        return archview.type_references(source, archview.type_declarations(source), table)

    def test_enum_member_named_like_a_class_is_not_a_reference(self):
        source = "enum SourceKind { None, Milestone, [Obsolete] Contract = 2 }"
        refs = self._refs(source, {"SourceKind", "Milestone", "Contract"})
        self.assertEqual(refs["SourceKind"], set())

    def test_member_access_on_a_value_is_not_a_reference(self):
        source = "class UserThing { void Run() { var n = row.Ledger; var m = Get().Ledger; } }"
        refs = self._refs(source, {"UserThing", "Ledger"})
        self.assertEqual(refs["UserThing"], set())

    def test_type_qualified_access_is_still_a_reference(self):
        source = "class UserThing { void Run() { Ledger.Bump(); var k = Parsek.CaptureSequence.Key; } }"
        refs = self._refs(source, {"UserThing", "Ledger", "CaptureSequence"})
        self.assertEqual(refs["UserThing"], {"Ledger", "CaptureSequence"})

    def test_own_field_shadows_the_type_name(self):
        source = (
            "class RowThing { public string ConversionCause; public long CaptureSequence = 0;"
            " void Save() { if (ConversionCause != null) Write(CaptureSequence); } }"
        )
        refs = self._refs(source, {"RowThing", "ConversionCause", "CaptureSequence"})
        self.assertEqual(refs["RowThing"], set())

    def test_parsek_qualified_name_reaches_the_type_despite_a_same_named_field(self):
        source = (
            "class RowThing { public long CaptureSequence;"
            " void Save() { Write(Parsek.CaptureSequence.Key, CaptureSequence); } }"
        )
        refs = self._refs(source, {"RowThing", "CaptureSequence"})
        self.assertEqual(refs["RowThing"], {"CaptureSequence"})

    def test_field_type_is_still_a_reference(self):
        source = "class RowThing { public SourceKind Source; private Ledger owner; }"
        refs = self._refs(source, {"RowThing", "SourceKind", "Ledger"})
        self.assertEqual(refs["RowThing"], {"SourceKind", "Ledger"})

    def test_object_initializer_member_does_not_hide_the_type(self):
        source = (
            "class StationThing { void Draw() { Recording rec = Pick();"
            " var e = new Entry {\n Index = i,\n Recording = rec,\n}; } }"
        )
        refs = self._refs(source, {"StationThing", "Recording", "Entry"})
        self.assertEqual(refs["StationThing"], {"Recording", "Entry"})

    def test_property_named_like_its_type_is_still_a_reference(self):
        source = "class SegmentThing { internal Treatment Treatment { get; } }"
        refs = self._refs(source, {"SegmentThing", "Treatment"})
        self.assertEqual(refs["SegmentThing"], {"Treatment"})

    def test_generic_field_type_with_a_comma_still_declares_a_member(self):
        source = (
            "class MapThing { Dictionary<string, int> Ledger = null;"
            " void Run() { Ledger.Clear(); } }"
        )
        refs = self._refs(source, {"MapThing", "Ledger"})
        self.assertEqual(refs["MapThing"], set())


class TypeLevelTests(unittest.TestCase):
    def test_chain_levels(self):
        levels = archview.type_levels({"AThing": ["BThing"], "BThing": ["CThing"], "CThing": []})
        self.assertEqual(levels["CThing"], 0)
        self.assertEqual(levels["BThing"], 1)
        self.assertEqual(levels["AThing"], 2)

    def test_cycle_shares_one_level(self):
        levels = archview.type_levels(
            {"AThing": ["BThing"], "BThing": ["AThing"], "CThing": ["AThing"]}
        )
        self.assertEqual(levels["AThing"], levels["BThing"])
        self.assertEqual(levels["CThing"], levels["AThing"] + 1)

    def test_type_with_no_references_is_level_zero(self):
        self.assertEqual(archview.type_levels({"LonelyThing": []})["LonelyThing"], 0)


class TypeFanInTests(unittest.TestCase):
    def test_fanin_counts_files_not_references(self):
        file_references = {"a.cs": {"FooThing"}, "b.cs": {"FooThing"}, "c.cs": {"BarThing"}}
        self.assertEqual(archview.type_fanin("FooThing", file_references, {"a.cs"}), 1)
        self.assertEqual(archview.type_fanin("FooThing", file_references, set()), 2)
        self.assertEqual(archview.type_fanin("BarThing", file_references, set()), 1)

    def test_fanin_counts_files_not_other_names_in_them(self):
        file_references = {"a.cs": {"FooThing", "BarThing", "BazThing"}, "b.cs": {"FooThing"}}
        self.assertEqual(archview.type_fanin("FooThing", file_references, set()), 2)
        self.assertEqual(archview.type_fanin("BarThing", file_references, set()), 1)
        self.assertEqual(archview.type_fanin("BazThing", file_references, set()), 1)


def _place_evidence(name, external, by_module=None):
    by = sorted(by_module or [], key=lambda item: (-item[1], item[0]))
    return {
        "file": name,
        "types": 1,
        "knotTypes": 0,
        "externalRefs": external,
        "byModule": by,
        "share": (by[0][1] / external) if (external and by) else 0.0,
        "hub": "",
        "hubFanIn": 0,
    }


class PlacementEvidenceTests(unittest.TestCase):
    @staticmethod
    def _model():
        return {
            "catchAll": "CatchAll",
            "fileModules": {
                "AlphaFile.cs": "CatchAll",
                "LocalFile.cs": "CatchAll",
                "EmptyFile.cs": "CatchAll",
                "BetaFile.cs": "Beta",
                "GammaFile.cs": "Gamma",
            },
            "declaredTypeCounts": {
                "AlphaFile.cs": 1,
                "LocalFile.cs": 2,
                "EmptyFile.cs": 0,
                "BetaFile.cs": 2,
                "GammaFile.cs": 1,
            },
            "types": [
                {
                    "name": "AlphaThing",
                    "file": "AlphaFile.cs",
                    "module": "CatchAll",
                    "knot": 1,
                    "fanIn": 5,
                    "referencedBy": ["BetaThing", "BetaThingTwo", "GammaThing", "LocalThing"],
                },
                {
                    "name": "LocalThing",
                    "file": "LocalFile.cs",
                    "module": "CatchAll",
                    "knot": None,
                    "fanIn": 1,
                    "referencedBy": [],
                },
                {
                    "name": "BetaThing",
                    "file": "BetaFile.cs",
                    "module": "Beta",
                    "knot": None,
                    "fanIn": 1,
                    "referencedBy": [],
                },
                {
                    "name": "BetaThingTwo",
                    "file": "BetaFile.cs",
                    "module": "Beta",
                    "knot": None,
                    "fanIn": 0,
                    "referencedBy": [],
                },
                {
                    "name": "GammaThing",
                    "file": "GammaFile.cs",
                    "module": "Gamma",
                    "knot": None,
                    "fanIn": 0,
                    "referencedBy": [],
                },
            ],
        }

    def test_share_and_bymodule_count_only_other_modules(self):
        evidence = archview.placement_evidence(self._model())
        self.assertEqual(
            [entry["file"] for entry in evidence],
            ["AlphaFile.cs", "EmptyFile.cs", "LocalFile.cs"],
        )
        alpha = evidence[0]
        self.assertEqual(alpha["types"], 1)
        self.assertEqual(alpha["knotTypes"], 1)
        self.assertEqual(alpha["externalRefs"], 3)
        self.assertEqual(alpha["byModule"], [("Beta", 2), ("Gamma", 1)])
        self.assertAlmostEqual(alpha["share"], 2 / 3)
        self.assertEqual(alpha["hub"], "AlphaThing")
        self.assertEqual(alpha["hubFanIn"], 5)
        local = evidence[2]
        self.assertEqual(local["types"], 2)
        self.assertEqual(local["externalRefs"], 0)
        self.assertEqual(local["byModule"], [])

    def test_file_with_no_external_references_reports_zero(self):
        evidence = {entry["file"]: entry for entry in archview.placement_evidence(self._model())}
        empty = evidence["EmptyFile.cs"]
        self.assertEqual(empty["types"], 0)
        self.assertEqual(empty["externalRefs"], 0)
        self.assertEqual(empty["share"], 0.0)
        self.assertEqual(empty["byModule"], [])

    def test_hub_is_the_highest_fanin_among_the_file_types(self):
        model = {
            "catchAll": "CatchAll",
            "fileModules": {"MultiFile.cs": "CatchAll"},
            "declaredTypeCounts": {"MultiFile.cs": 2},
            "types": [
                {
                    "name": "FirstThing",
                    "file": "MultiFile.cs",
                    "module": "CatchAll",
                    "knot": None,
                    "fanIn": 2,
                    "referencedBy": [],
                },
                {
                    "name": "SecondThing",
                    "file": "MultiFile.cs",
                    "module": "CatchAll",
                    "knot": None,
                    "fanIn": 9,
                    "referencedBy": [],
                },
            ],
        }
        evidence = archview.placement_evidence(model)
        self.assertEqual(evidence[0]["hub"], "SecondThing")
        self.assertEqual(evidence[0]["hubFanIn"], 9)
        self.assertEqual(evidence[0]["types"], 2)


class PlaceTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.rules = archview.default_placement_rules()

    def test_r1_family_wins_over_r2(self):
        entry = _place_evidence("GuiTreeFunnels.cs", 100, [("Logistics", 100)])
        self.assertEqual(archview.place(entry, self.rules), ("GuiTree", "R1", ""))

    def test_r1_families(self):
        cases = {
            "GameStateEvent.cs": "GameActions",
            "ParsekSettings.cs": "Config",
            "ParsekUI.cs": "UI",
            "MapRenderTrace.cs": "MapRender",
            "RouteProofMetadata.cs": "Logistics",
            "PartEvent.cs": "Recording",
            "MissionStore.cs": "Missions",
        }
        for name, destination in cases.items():
            self.assertEqual(
                archview.place(_place_evidence(name, 0), self.rules),
                (destination, "R1", ""),
            )

    def test_r2_majority_share_at_the_boundary(self):
        # exactly half of ten: the share clause fires, the dominance clause
        # (5 >= 2 * 5) does not, so this pins minShare == 0.5 and >=
        entry = _place_evidence("SomeFile.cs", 10, [("Logistics", 5), ("Recording", 5)])
        self.assertEqual(archview.place(entry, self.rules), ("Logistics", "R2", ""))

    def test_r2_dominance_without_a_majority(self):
        # 0.40 share is below the floor, but 2 >= 2 * 1 carries the rule
        entry = _place_evidence("SomeFile.cs", 5, [("Rewind", 2), ("Recording", 1)])
        self.assertEqual(archview.place(entry, self.rules), ("Rewind", "R2", ""))

    def test_r2_needs_the_floor(self):
        entry = _place_evidence("SomeFile.cs", 4, [("Logistics", 4)])
        self.assertEqual(archview.place(entry, self.rules), (None, "R5", "UNDECIDED"))

    def test_r3_two_owners_without_a_majority(self):
        entry = _place_evidence("SomeFile.cs", 5, [("Missions", 2), ("UI", 2)])
        self.assertEqual(
            archview.place(entry, self.rules),
            (None, "R3", "SPLIT-CANDIDATE: Missions, UI"),
        )

    def test_r2_wins_over_r3_at_the_share_boundary(self):
        # 5 of 10 is 0.50: R2 fires; R3 must not be checked first (it would
        # also match: pair 0.8 with the top below 0.6)
        entry = _place_evidence("SomeFile.cs", 10, [("Missions", 5), ("UI", 3)])
        self.assertEqual(archview.place(entry, self.rules), ("Missions", "R2", ""))

    def test_r4_orphan_needs_zero_references(self):
        self.assertEqual(
            archview.place(_place_evidence("SomeFile.cs", 1, [("Missions", 1)]), self.rules),
            (None, "R5", "UNDECIDED"),
        )
        self.assertEqual(
            archview.place(_place_evidence("SomeFile.cs", 0), self.rules),
            (None, "R4", "ORPHAN"),
        )

    def test_r5_undecided(self):
        entry = _place_evidence("SomeFile.cs", 3, [("Missions", 1), ("UI", 1)])
        self.assertEqual(archview.place(entry, self.rules), (None, "R5", "UNDECIDED"))


class PlacementReportTests(unittest.TestCase):
    def test_main_place_writes_the_report_and_prints_evidence(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            src = root / "src"
            src.mkdir()
            (src / "GuiTreeFunnels.cs").write_text("class GuiFunnelThing { }", encoding="utf-8")
            (src / "OrphanFile.cs").write_text("class OrphanThing { }", encoding="utf-8")
            (src / "SoloFile.cs").write_text("class SoloThing { }", encoding="utf-8")
            (src / "OtherFile.cs").write_text("class OtherThing { SoloThing s; }", encoding="utf-8")
            modules = root / "modules.toml"
            modules.write_text(
                '[[module]]\nname = "GuiTree"\nprefix = "^GuiTree"\nplacement = "R1"\n\n'
                '[[module]]\nname = "Other"\nprefix = "^Other"\n\n'
                '[[module]]\nname = "Cell"\nprefix = "^SoloFile[.]cs$"\n',
                encoding="utf-8",
            )
            captured = io.StringIO()
            with contextlib.redirect_stdout(captured), contextlib.redirect_stderr(io.StringIO()):
                rc_a = archview.main(
                    [
                        "--source",
                        str(src),
                        "--modules",
                        str(modules),
                        "--out",
                        str(root / "out-a"),
                        "--place",
                    ]
                )
                rc_b = archview.main(
                    [
                        "--source",
                        str(src),
                        "--modules",
                        str(modules),
                        "--out",
                        str(root / "out-b"),
                        "--place",
                    ]
                )
            self.assertEqual((rc_a, rc_b), (0, 0))
            report = (root / "out-a" / "core-placement.md").read_text(encoding="utf-8")
            self.assertEqual(report, (root / "out-b" / "core-placement.md").read_text(encoding="utf-8"))
            atlas = (root / "out-a" / "atlas.html").read_text(encoding="utf-8")
            history = json.loads((root / "out-a" / "history.json").read_text(encoding="utf-8"))
        self.assertIn("Parsek Atlas", atlas)
        # The history is the worktree's own git history; without it (no git, a
        # shallow clone) the payload says so instead of carrying zeros.
        expected = {"measured", "changeKinds", "commits", "since"}
        if history["measured"]:
            expected |= {
                "anchor", "dropped", "filePairs", "files", "head", "hotspots", "largestSweep",
                "modulePairs", "modules", "moves", "renamedFiles", "renames", "skippedSweeps",
                "splits", "starts", "windows",
            }
        else:
            expected |= {"reason"}
        self.assertEqual(set(history), expected)
        self.assertIn("PLACEMENT EVIDENCE", captured.getvalue())
        self.assertIn("| GuiTreeFunnels.cs | 1 | 0 | 0 | 0.00 | - | - | R1 | GuiTree |", report)
        self.assertIn("## ORPHAN", report)
        self.assertIn("- OrphanFile.cs", report)
        self.assertIn("## UNDECIDED", report)
        self.assertIn("- SoloFile.cs", report)
        # The before-state needs the historical catch-all rebuild: the live last
        # rule is an explicit one-file list, so without it the before count is 1.
        self.assertIn("Catch-all (Cell): 3 files before, 1 files after.", report)
        self.assertIn(
            "Placement rules whose destination does not match the current map: none.", report
        )


class BandForTests(unittest.TestCase):
    BANDS = {
        "entry": {"min": 0.70, "label": "Entry"},
        "feature": {"min": 0.25, "label": "Feature"},
        "model": {"min": 0.18, "label": "Model"},
        "floor": {"min": 0.00, "label": "Floor"},
    }

    def test_boundaries(self):
        self.assertEqual(archview.band_for(0.70, self.BANDS), ("entry", "Entry"))
        self.assertEqual(archview.band_for(0.699, self.BANDS), ("feature", "Feature"))
        self.assertEqual(archview.band_for(0.25, self.BANDS), ("feature", "Feature"))
        self.assertEqual(archview.band_for(0.249, self.BANDS), ("model", "Model"))
        self.assertEqual(archview.band_for(0.18, self.BANDS), ("model", "Model"))
        self.assertEqual(archview.band_for(0.0, self.BANDS), ("floor", "Floor"))

    def test_real_bands_reproduce_the_page_grouping(self):
        prose = archview.load_prose(archview.DEFAULT_ATLAS)
        bands = prose["bands"]
        self.assertEqual(archview.band_for(0.7216, bands)[0], "entry")
        self.assertEqual(archview.band_for(0.6612, bands)[0], "feature")
        self.assertEqual(archview.band_for(0.1925, bands)[0], "model")
        self.assertEqual(archview.band_for(0.0137, bands)[0], "floor")


class ProseTests(unittest.TestCase):
    @staticmethod
    def _model(module_names=("Alpha",), type_names=()):
        return {
            "modules": [
                {
                    "name": name,
                    "files": 1,
                    "fanIn": 0,
                    "fanOut": 0,
                    "instability": 0.5,
                    "tooling": False,
                }
                for name in module_names
            ],
            "edges": [],
            "types": [
                {
                    "name": name,
                    "module": "Alpha",
                    "file": "Alpha/f.cs",
                    "role": "service",
                    "level": 0,
                    "knot": None,
                    "sublevel": None,
                    "fanIn": 100 - index,
                    "fanOut": 0,
                    "referencesTo": [],
                    "referencedBy": [],
                }
                for index, name in enumerate(type_names)
            ],
        }

    def test_load_prose_reads_a_toml_file(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = pathlib.Path(tmp) / "prose.toml"
            path.write_text('[page]\nlede = "Hello."\n', encoding="utf-8")
            prose = archview.load_prose(path)
        self.assertEqual(prose["page"]["lede"], "Hello.")

    def test_missing_summaries(self):
        findings = archview.prose_findings(self._model(), {})
        self.assertEqual(findings["missingSummaries"], ["Alpha"])

    def test_missing_glossary_type(self):
        prose = {"glossary": {"GhostThing": {"meaning": "x"}}}
        findings = archview.prose_findings(self._model(), prose)
        self.assertEqual(findings["missingGlossary"], ["GhostThing"])

    def test_stale_glossary_outside_the_top_eighteen(self):
        names = ["Type%02d" % index for index in range(1, 20)]
        prose = {"glossary": {"Type19": {"meaning": "x"}}}
        findings = archview.prose_findings(self._model(type_names=names), prose)
        self.assertEqual(findings["staleGlossary"], ["Type19"])

    def test_stale_readings(self):
        prose = {
            "upward_readings": [
                {"edge": "Gone -> Type", "reading": "x"},
                {"edge": "NoArrow", "reading": "x"},
                {"edge": 5, "reading": "x"},
            ]
        }
        findings = archview.prose_findings(self._model(), prose)
        self.assertEqual(findings["staleReadings"], ["Gone -> Type", "NoArrow", "5"])

    def test_missing_reading_order_types(self):
        prose = {"reading_order": [{"title": "t", "types": ["NopeThing"], "text": "x"}]}
        findings = archview.prose_findings(self._model(), prose)
        self.assertEqual(findings["missingReadingOrder"], ["NopeThing"])

    def test_missing_opportunity_types(self):
        prose = {
            "opportunities": [
                {"rank": 1, "item": "x", "types": ["KeptThing", "GoneThing"]},
                {"rank": 2, "item": "y"},
                "not a table",
            ]
        }
        findings = archview.prose_findings(self._model(type_names=["KeptThing"]), prose)
        self.assertEqual(findings["missingOpportunityTypes"], ["GoneThing"])
        self.assertEqual(archview.prose_findings(self._model(), {})["missingOpportunityTypes"], [])

    def test_findings_review_age(self):
        today = datetime.date(2026, 10, 30)
        self.assertEqual(
            archview.findings_review({"findings": {"reviewed": "2026-09-22"}}, today),
            ("2026-09-22", 38),
        )
        self.assertEqual(
            archview.findings_review({"findings": {"reviewed": datetime.date(2026, 10, 29)}}, today),
            ("2026-10-29", 1),
        )
        self.assertEqual(
            archview.findings_review({"findings": {"reviewed": "soon"}}, today), ("soon", None)
        )
        self.assertEqual(archview.findings_review({"findings": {}}, today), (None, None))
        self.assertEqual(archview.findings_review({}, today), (None, None))


def _atlas_model():
    return {
        "modules": [
            {"name": "Alpha", "files": 1, "fanIn": 0, "fanOut": 6, "instability": 0.75,
             "tooling": False},
            {"name": "Beta", "files": 2, "fanIn": 4, "fanOut": 1, "instability": 0.2,
             "tooling": False},
            {"name": "Tool", "files": 1, "fanIn": 0, "fanOut": 0, "instability": 0.0,
             "tooling": True},
        ],
        "edges": [
            {"from": "Beta", "to": "Alpha", "weight": 4, "upward": True,
             "types": ["AlphaThing", "BetaThing"], "files": [], "cyclic": False},
        ],
        "types": [
            {"name": "AlphaThing", "module": "Alpha", "file": "Alpha/A.cs", "role": "service",
             "level": 1, "knot": None, "sublevel": None, "fanIn": 5, "fanOut": 0,
             "referencesTo": [], "referencedBy": []},
            {"name": "BetaThing", "module": "Beta", "file": "Beta/B.cs", "role": "data",
             "level": 0, "knot": None, "sublevel": None, "fanIn": 2, "fanOut": 0,
             "referencesTo": [], "referencedBy": []},
            {"name": "GammaThing", "module": "Alpha", "file": "Alpha/A.cs", "role": "data",
             "level": 0, "knot": None, "sublevel": None, "fanIn": 1, "fanOut": 0,
             "referencesTo": [], "referencedBy": []},
        ],
        "typeLevels": {"max": 1, "histogram": {0: 2, 1: 1}},
        "knots": [
            {
                "index": 1,
                "size": 2,
                "members": ["AlphaThing", "BetaThing"],
                "modules": {"Alpha": 1, "Beta": 1},
                "cuts": [
                    {"step": 1, "sink": "AlphaThing", "sizeBefore": 2, "sizeAfter": 1,
                     "droppedReferences": ["BetaThing"]}
                ],
            }
        ],
    }


def _atlas_prose():
    return {
        "page": {
            "lede": "Lede text.",
            "approximation_note": "Foot text.",
            "history_reading": "Co-change sentence.",
        },
        "bands": {
            "entry": {"min": 0.70, "label": "Entry"},
            "floor": {"min": 0.00, "label": "Floor"},
        },
        "modules": {
            "Alpha": {"summary": "Alpha summary."},
            "Beta": {"summary": "Beta summary."},
        },
        "glossary": {"AlphaThing": {"meaning": "Alpha meaning."}},
        "upward_readings": [
            {"edge": "Beta -> Alpha", "reading": "Reading text."},
            {"edge": "Gone -> Type", "reading": "Vanished reading."},
        ],
        "reading_order": [{"title": "Step one.", "types": ["AlphaThing"], "text": "Do it."}],
    }


class AtlasRenderTests(unittest.TestCase):
    def test_markers_replaced_and_regions_rendered(self):
        text = archview.render_atlas_html(
            _atlas_model(), _atlas_prose(), None, ["Beta -> Alpha"]
        )
        self.assertNotIn("@@", text)
        self.assertIn("modules.svg is missing", text)
        self.assertIn("Alpha summary.", text)
        self.assertIn("Beta summary.", text)
        self.assertIn("Alpha meaning.", text)
        self.assertIn("(no meaning yet)", text)
        self.assertIn("Reading text.", text)
        self.assertNotIn("Vanished reading.", text)
        self.assertIn(
            '<div class="n">4</div><div class="l">C&#35; files in one assembly</div>', text
        )
        self.assertIn(
            '<div class="n">3</div><div class="l">production types across 2 modules</div>', text
        )
        self.assertIn('<div class="n">2</div><div class="l">of those types depend on nothing', text)
        self.assertIn(
            '<div class="n knot">2</div><div class="l">types locked in one dependency cycle,'
            " 67 percent of all</div>",
            text,
        )
        self.assertIn("2 types, 67 percent", text)
        self.assertIn("Step one.", text)
        self.assertIn('<strong>Step one.</strong> <span class="id">AlphaThing</span>. Do it.', text)

    def test_reverse_reading_is_rendered(self):
        prose = _atlas_prose()
        prose["upward_readings"] = [{"edge": "Alpha -> Beta", "reading": "Reverse reading."}]
        text = archview.render_atlas_html(_atlas_model(), prose, None, ["Beta -> Alpha"])
        self.assertIn("Reverse reading.", text)

    def test_atlas_history_section(self):
        history = {
            "since": "2025-03-01",
            "commits": 10,
            "skippedSweeps": 0,
            "largestSweep": 0,
            "hotspots": [
                {"name": "AlphaThing", "module": "Alpha", "file": "Alpha/A.cs",
                 "fileCommits": 4, "fanIn": 5, "hotspot": 20}
            ],
            "modulePairs": [
                {"a": "Alpha", "b": "Beta", "both": 2, "either": 5, "jaccard": 0.4}
            ],
            "filePairs": [
                {"a": "Alpha/A.cs", "b": "Beta/B.cs", "moduleA": "Alpha",
                 "moduleB": "Beta", "count": 6}
            ],
            "modules": [],
        }
        text = archview.render_atlas_html(_atlas_model(), _atlas_prose(), None, [], history)
        self.assertIn("What changes together", text)
        self.assertIn("Co-change sentence.", text)
        self.assertIn("Alpha &harr; Beta", text)
        self.assertIn("Alpha/A.cs", text)
        self.assertIn("AlphaThing", text)

    def test_atlas_history_draws_the_windows_and_the_change_kinds(self):
        windows = {key: {"commits": count} for key, count in (("30d", 2), ("90d", 5), ("18m", 9))}
        history = {
            "measured": True, "head": "abcdef1234567", "anchor": "2026-11-12",
            "starts": {"30d": "2026-10-13", "90d": "2026-08-14", "18m": "2025-05-01"},
            "since": "2025-05-01", "commits": 10, "skippedSweeps": 1, "largestSweep": 44,
            "moves": 2, "dropped": 3, "renames": 4,
            "renamedFiles": {"files": 1, "commits": 6, "top": []},
            "splits": {"files": 3, "bases": 1, "baseCommits": 9, "commits": 7, "top": []},
            "hotspots": [{"name": "AlphaThing", "module": "Alpha", "file": "Alpha/A.cs",
                          "fileCommits": 9, "fanIn": 5, "hotspot": 45,
                          "byWindow": {"30d": {"fileCommits": 2, "hotspot": 10},
                                       "90d": {"fileCommits": 5, "hotspot": 25},
                                       "18m": {"fileCommits": 9, "hotspot": 45}}}],
            "files": [{"file": "Alpha/A.cs", "module": "Alpha", "commits": 9,
                       "byWindow": {key: dict(value, fix=1) for key, value in windows.items()}}],
            "modules": [{"name": "Alpha", "commits": 9, "byWindow": windows}],
            "modulePairs": [], "filePairs": [],
            "changeKinds": {
                "measured": True,
                "windows": {key: {"units": 3, "pr": 2, "direct": 1, "merge": 0, "fixUnits": 2,
                                  "sweeps": 0, "kinds": {"fix": 2, "docs": 1}}
                            for key in archview.HISTORY_WINDOWS},
                "modules": [{"name": "Alpha", "byWindow": {key: {"units": 3, "fix": 2, "kinds": {"fix": 2}}
                                                           for key in archview.HISTORY_WINDOWS}}],
                "fixFiles": {"90d": [{"file": "Alpha/A.cs", "module": "Alpha", "fix": 2, "units": 3,
                                      "commits": 5, "kinds": {"fix": 2}}], "18m": []},
            },
        }
        body = archview._atlas_history(history)
        self.assertIn("Anchored to 2026-11-12, the committer date of abcdef123: 30 days since"
                      " 2026-10-13, 90 days since 2026-08-14, 18 months since 2025-05-01.", body)
        self.assertIn("4 rename events; 6 commits credited to 1 current files", body)
        self.assertIn("2 pure-move commits not counted; 3 commits dropped", body)
        self.assertIn("Splits not followed: 3 partial files born beside 1 base files; the 7 commits"
                      " that touched a base before its first split", body)
        self.assertIn("<h3>Busiest files</h3>", body)
        self.assertIn("<h3>Where fixes land, per module</h3>", body)
        self.assertIn("<h3>Top files by fix units, 90 days</h3>", body)
        self.assertIn('<td class="name">fix</td><td class="num">2</td>', body)
        self.assertIn('<td class="num">2 / 1 / 0</td>', body)
        self.assertEqual(body.count("<table>"), body.count("</table>"))
        self.assertEqual(body.count("<tr>"), body.count("</tr>"))
        text = archview.render_atlas_html(_atlas_model(), _atlas_prose(), None, [], history)
        self.assertNotIn("@@", text)

    def test_atlas_history_says_not_measured(self):
        history = {"measured": False, "reason": "shallow clone (the history is cut short)",
                   "commits": 0, "since": None,
                   "changeKinds": {"measured": False, "reason": "shallow clone"}}
        text = archview.render_atlas_html(_atlas_model(), _atlas_prose(), None, [], history)
        self.assertIn("Not measured: shallow clone (the history is cut short).", text)
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(_atlas_model(), [], [], None, history)
        self.assertIn("not measured: shallow clone (the history is cut short).", captured.getvalue())
        kinds_only = dict(history, measured=True, commits=3, since="2025-05-01", hotspots=[],
                          modulePairs=[], filePairs=[])
        self.assertIn("Not measured: shallow clone.", archview._atlas_history(kinds_only))

    def test_history_tiles_come_from_the_model(self):
        history = {
            "since": "2025-03-01",
            "commits": 10,
            "hotspots": [
                {"name": "AlphaThing", "module": "Alpha", "file": "Alpha/A.cs",
                 "fileCommits": 3, "fanIn": 50, "hotspot": 150},
                {"name": "BetaThing", "module": "Beta", "file": "Beta/B.cs",
                 "fileCommits": 4, "fanIn": 2, "hotspot": 8},
            ],
            "modulePairs": [
                {"a": "Alpha", "b": "Tool", "both": 1, "either": 5, "jaccard": 0.2},
                {"a": "Alpha", "b": "Beta", "both": 2, "either": 5, "jaccard": 0.4},
            ],
            "filePairs": [],
            "modules": [],
        }
        text = archview.render_atlas_html(_atlas_model(), _atlas_prose(), None, [], history)
        self.assertIn(
            '<div class="n">0.40</div><div class="l">highest co-change ratio between two'
            " modules (Alpha, Beta)</div>",
            text,
        )
        # The most-churned type is the one with the most commits, not the top hotspot.
        self.assertIn(
            '<div class="n">40%</div><div class="l">of commits since 2025-03-01 touch'
            " BetaThing, the most-churned type</div>",
            text,
        )

    def test_history_tiles_absent_without_history(self):
        text = archview.render_atlas_html(_atlas_model(), _atlas_prose(), None, [], None)
        self.assertNotIn("highest co-change ratio", text)
        self.assertNotIn("the most-churned type", text)
        self.assertEqual(text.count('<div class="tile">'), 4)

    def test_findings_and_opportunities_render(self):
        prose = _atlas_prose()
        prose["page"]["findings_note"] = "Findings note."
        prose["page"]["opportunities_note"] = "Opportunities note."
        prose["findings"] = {
            "reviewed": "2026-09-22",
            "items": [
                {"title": "First finding.", "body": "Body <em>one</em>."},
                {"title": "Second finding.", "body": "Body two."},
            ],
        }
        prose["opportunities"] = [
            {"rank": 2, "item": "Later item", "evidence": "Ev two.", "size": "small",
             "status": "Done, PR #12."},
            {"rank": 1, "item": "First item", "evidence": "Ev one.", "size": "large",
             "status": "Open.", "types": ["AlphaThing"]},
        ]
        text = archview.render_atlas_html(_atlas_model(), prose)
        self.assertNotIn("@@", text)
        self.assertIn("<h2>Main findings</h2>", text)
        self.assertIn("<p>Findings note. Last reviewed 2026-09-22.</p>", text)
        self.assertIn("<li><strong>First finding.</strong> Body <em>one</em>.</li>", text)
        self.assertLess(text.index("First finding."), text.index("Second finding."))
        self.assertIn("<h2>Opportunities, ranked</h2>", text)
        self.assertIn("<p>Opportunities note.</p>", text)
        self.assertIn(
            '<tr><td class="num">1</td><td>First item<br><span class="id">AlphaThing</span>'
            "</td><td>Ev one.</td><td>large</td><td>Open.</td></tr>",
            text,
        )
        self.assertIn("Done, PR #12.", text)
        self.assertLess(text.index("First item"), text.index("Later item"))
        # Findings sit right after the tiles, opportunities right before Reading order.
        self.assertLess(text.index("Main findings"), text.index("<h2>The map</h2>"))
        self.assertLess(text.index("Largest files and types"), text.index("Opportunities, ranked"))
        self.assertLess(text.index("Opportunities, ranked"), text.index("<h2>Reading order</h2>"))

    def test_absent_findings_and_opportunities_render_nothing(self):
        prose = _atlas_prose()
        prose["findings"] = {"reviewed": "2026-09-22"}
        prose["opportunities"] = "not a list"
        for candidate in (_atlas_prose(), prose):
            text = archview.render_atlas_html(_atlas_model(), candidate)
            self.assertNotIn("@@", text)
            self.assertNotIn("Main findings", text)
            self.assertNotIn("Opportunities, ranked", text)
            self.assertIn("<h2>The map</h2>", text)
            self.assertIn("<h2>Reading order</h2>", text)

    def test_committed_atlas_prose_renders_both_sections(self):
        prose = archview.load_prose(archview.DEFAULT_ATLAS)
        text = archview.render_atlas_html(_atlas_model(), prose)
        self.assertIn("<h2>Main findings</h2>", text)
        self.assertIn("<h2>Opportunities, ranked</h2>", text)
        for item in prose["findings"]["items"]:
            self.assertIn(item["title"], text)
        for row in prose["opportunities"]:
            self.assertIn(row["status"], text)
        reviewed, age = archview.findings_review(prose)
        self.assertIsNotNone(age, "atlas.toml [findings] reviewed must be a YYYY-MM-DD date")

    def test_atlas_history_notice_when_empty(self):
        text = archview.render_atlas_html(_atlas_model(), _atlas_prose(), None, [], None)
        self.assertIn("No co-change history in the window.", text)

    def test_atlas_history_truncates_to_ten_rows(self):
        history = {
            "since": "2025-03-01",
            "commits": 3,
            "skippedSweeps": 0,
            "largestSweep": 0,
            "hotspots": [
                {"name": "Hot%02d" % index, "module": "Alpha", "file": "Alpha/A.cs",
                 "fileCommits": 1, "fanIn": 1, "hotspot": 1}
                for index in range(12)
            ],
            "modulePairs": [
                {"a": "Alpha", "b": "Mod%02d" % index, "both": 1, "either": 2, "jaccard": 0.5}
                for index in range(12)
            ],
            "filePairs": [
                {"a": "Alpha/F%02d.cs" % index, "b": "Beta/B.cs", "moduleA": "Alpha",
                 "moduleB": "Beta", "count": 9}
                for index in range(12)
            ],
            "modules": [],
        }
        text = archview.render_atlas_html(_atlas_model(), _atlas_prose(), None, [], history)
        self.assertIn("Hot09", text)
        self.assertNotIn("Hot10", text)
        self.assertIn("Mod09", text)
        self.assertNotIn("Mod10", text)
        self.assertIn("Alpha/F09.cs", text)
        self.assertNotIn("Alpha/F10.cs", text)

    def test_eyebrow_format_and_fallback(self):
        self.assertRegex(
            archview._atlas_eyebrow(),
            r"^Source snapshot, \d{4}-\d{2}-\d{2}, branch \S+$",
        )
        import unittest.mock as mock

        with mock.patch.object(archview.subprocess, "run", side_effect=OSError("no git")):
            eyebrow = archview._atlas_eyebrow()
        self.assertRegex(
            eyebrow, r"^Source snapshot, \d{4}-\d{2}-\d{2}, branch unknown$"
        )

    def test_module_without_a_summary(self):
        prose = _atlas_prose()
        del prose["modules"]["Beta"]
        text = archview.render_atlas_html(_atlas_model(), prose)
        self.assertIn("(no summary yet)", text)

    def test_vanished_reading_is_not_rendered(self):
        prose = _atlas_prose()
        prose["upward_readings"] = [{"edge": "Gone -> Type", "reading": "Vanished reading."}]
        text = archview.render_atlas_html(_atlas_model(), prose)
        self.assertNotIn("Vanished reading.", text)

    def test_svg_is_inlined_without_prolog_or_size(self):
        svg = (
            '<?xml version="1.0" encoding="UTF-8"?>\n'
            '<!DOCTYPE svg PUBLIC "-//W3C//DTD SVG 1.1//EN" "http://x/x.dtd">\n'
            "<!-- Generated by graphviz -->\n"
            '<svg width="100pt" height="50pt" viewBox="0 0 100 50">'
            "<g/></svg>"
        )
        text = archview.render_atlas_html(_atlas_model(), _atlas_prose(), svg)
        self.assertNotIn("<?xml", text)
        self.assertEqual(text.count("<!DOCTYPE"), 1)
        self.assertNotIn("Generated by graphviz", text)
        self.assertIn('<svg viewBox="0 0 100 50">', text)
        self.assertNotIn('width="100pt"', text)


class KnotTests(unittest.TestCase):
    def test_two_cycles_and_a_chain_largest_first(self):
        graph = {
            "AOne": ["ATwo"],
            "ATwo": ["AOne", "DOne"],
            "BOne": ["BTwo", "BThree"],
            "BTwo": ["BOne"],
            "BThree": ["BTwo"],
            "DOne": ["DTwo"],
            "DTwo": [],
        }
        modules = {
            "AOne": "ModA",
            "ATwo": "ModA",
            "BOne": "ModB",
            "BTwo": "ModB",
            "BThree": "ModB",
            "DOne": "ModD",
            "DTwo": "ModD",
        }
        result = archview.knots(graph, modules)
        self.assertEqual([knot["size"] for knot in result], [3, 2])
        self.assertEqual(result[0]["members"], ["BOne", "BThree", "BTwo"])
        self.assertEqual(result[0]["modules"], {"ModB": 3})
        self.assertEqual(result[1]["members"], ["AOne", "ATwo"])
        self.assertEqual(result[1]["modules"], {"ModA": 2})

    def test_dag_has_no_knots(self):
        graph = {"AOne": ["BTwo"], "BTwo": ["CThree"], "CThree": []}
        self.assertEqual(archview.knots(graph, {"AOne": "M", "BTwo": "M", "CThree": "M"}), [])


class KnotHubTests(unittest.TestCase):
    def test_outside_referrer_does_not_count(self):
        graph = {
            "InsideOne": ["InsideTwo"],
            "InsideTwo": ["InsideOne", "Outside"],
            "Outside": ["InsideOne"],
        }
        hubs = archview.knot_hubs(["InsideOne", "InsideTwo"], graph)
        by_name = {hub["name"]: hub for hub in hubs}
        self.assertEqual(by_name["InsideOne"]["fanIn"], 1)
        self.assertEqual(by_name["InsideTwo"]["fanIn"], 1)
        self.assertEqual(by_name["InsideTwo"]["references"], ["InsideOne"])

    def test_hubs_sorted_by_fanin_then_name(self):
        graph = {
            "HubOne": ["HubTwo"],
            "HubTwo": ["HubOne"],
            "HubThree": ["HubOne", "HubTwo"],
        }
        hubs = archview.knot_hubs(["HubThree", "HubTwo", "HubOne"], graph)
        self.assertEqual([hub["name"] for hub in hubs], ["HubOne", "HubTwo", "HubThree"])
        self.assertEqual(hubs[0]["fanIn"], 2)


class GreedySinkCutTests(unittest.TestCase):
    @staticmethod
    def _two_cycle_graph(alpha_names, beta_names):
        """Two cycles joined by alpha[0] -> beta[0] and beta[-1] -> alpha[0]."""
        graph = {}
        for index, name in enumerate(alpha_names):
            graph[name] = [alpha_names[(index + 1) % len(alpha_names)]]
        for index, name in enumerate(beta_names):
            graph[name] = [beta_names[(index + 1) % len(beta_names)]]
        graph[alpha_names[0]].append(beta_names[0])
        graph[beta_names[-1]].append(alpha_names[0])
        return graph

    def test_picks_the_sink_that_shrinks_the_component_most(self):
        # ZSink sits in the 5-cycle, ASink in the 3-cycle. Both have equal
        # in-knot fan-in, and only the size criterion can separate them: the
        # cut that leaves the 3-cycle (ZSink, alphabetically last) wins. The
        # residual 3-cycle is under 30, so the sequence must stop after it.
        graph = self._two_cycle_graph(
            ["ZSink", "QOne", "QTwo", "QThree", "QFour"], ["ASink", "POne", "PTwo"]
        )
        component = sorted(graph)
        cuts = archview.greedy_sink_cuts(component, graph)
        self.assertEqual(len(cuts), 1)
        self.assertEqual(cuts[0]["sink"], "ZSink")
        self.assertEqual(cuts[0]["sizeBefore"], 8)
        self.assertEqual(cuts[0]["sizeAfter"], 3)
        self.assertEqual(cuts[0]["droppedReferences"], ["ASink", "QOne"])

    def test_equal_result_ties_break_by_name(self):
        graph = self._two_cycle_graph(
            ["BetaSink", "XOne", "XTwo"], ["AlphaSink", "YOne", "YTwo"]
        )
        component = sorted(graph)
        cuts = archview.greedy_sink_cuts(component, graph)
        self.assertEqual(cuts[0]["sink"], "AlphaSink")
        self.assertEqual(cuts[0]["sizeAfter"], 3)

    def test_small_knot_stops_after_one_cut(self):
        graph = {"AOne": ["BTwo"], "BTwo": ["CThree"], "CThree": ["DFour"], "DFour": ["AOne"]}
        component = ["AOne", "BTwo", "CThree", "DFour"]
        cuts = archview.greedy_sink_cuts(component, graph)
        self.assertEqual(len(cuts), 1)
        self.assertLess(cuts[0]["sizeAfter"], 30)

    def test_max_steps_zero_returns_nothing(self):
        graph = {"AOne": ["BTwo"], "BTwo": ["AOne"]}
        self.assertEqual(archview.greedy_sink_cuts(["AOne", "BTwo"], graph, max_steps=0), [])


class ReplayCutResidueTests(unittest.TestCase):
    def test_matches_the_greedy_residue_for_the_greedy_order(self):
        graph = GreedySinkCutTests._two_cycle_graph(
            ["ZSink", "QOne", "QTwo", "QThree", "QFour"], ["ASink", "POne", "PTwo"]
        )
        cuts = archview.greedy_sink_cuts(sorted(graph), graph)
        order = [cut["sink"] for cut in cuts]
        self.assertEqual(archview.replay_cut_residue(graph, order), cuts[-1]["sizeAfter"])

    def test_no_cut_is_the_largest_component(self):
        graph = GreedySinkCutTests._two_cycle_graph(["AOne", "ATwo"], ["BOne", "BTwo", "BThree"])
        self.assertEqual(archview.replay_cut_residue(graph, []), 5)

    def test_a_name_absent_from_the_graph_is_skipped(self):
        graph = {"AOne": ["BTwo"], "BTwo": ["AOne"], "CThree": []}
        self.assertEqual(archview.replay_cut_residue(graph, ["GoneType"]), 2)
        self.assertEqual(archview.replay_cut_residue(graph, ["GoneType", "AOne"]), 1)

    def test_deleting_an_edge_never_raises_it(self):
        # The monotonicity the residue ratchet relies on, checked over every
        # single-edge deletion.
        graph = GreedySinkCutTests._two_cycle_graph(
            ["ZSink", "QOne", "QTwo", "QThree", "QFour"], ["ASink", "POne", "PTwo"]
        )
        graph["QTwo"].append("POne")
        order = [cut["sink"] for cut in archview.greedy_sink_cuts(sorted(graph), graph)]
        before = archview.replay_cut_residue(graph, order)
        for name, targets in graph.items():
            for target in targets:
                trimmed = {key: [t for t in value if (key, t) != (name, target)]
                           for key, value in graph.items()}
                self.assertLessEqual(archview.replay_cut_residue(trimmed, order), before)


class SublevelTests(unittest.TestCase):
    def test_cutting_one_sink_turns_the_cycle_into_a_chain(self):
        graph = {"AOne": ["BTwo"], "BTwo": ["CThree"], "CThree": ["DFour"], "DFour": ["AOne"]}
        component = ["AOne", "BTwo", "CThree", "DFour"]
        cuts = archview.greedy_sink_cuts(component, graph)
        self.assertEqual(cuts[0]["sink"], "AOne")
        sublevels = archview.sublevels(component, graph, cuts)
        self.assertEqual(sublevels, {"AOne": 0, "DFour": 1, "CThree": 2, "BTwo": 3})

    def test_residual_cycle_shares_a_sublevel(self):
        graph = {
            "SinkThing": ["LoopOne"],
            "LoopOne": ["LoopTwo"],
            "LoopTwo": ["LoopOne", "LeafThing"],
            "LeafThing": ["SinkThing"],
        }
        component = sorted(graph)
        cuts = [
            {
                "step": 1,
                "sink": "SinkThing",
                "sizeBefore": 4,
                "sizeAfter": 3,
                "droppedReferences": ["LoopOne"],
            }
        ]
        sublevels = archview.sublevels(component, graph, cuts)
        self.assertEqual(sublevels["LoopOne"], sublevels["LoopTwo"])
        self.assertGreater(sublevels["LoopOne"], sublevels["LeafThing"])
        self.assertEqual(sublevels["SinkThing"], 0)

    def test_every_cut_in_the_sequence_orders_the_subgraph(self):
        graph = {
            "SinkOne": ["AOne"],
            "SinkTwo": ["BTwo"],
            "AOne": ["BTwo", "SinkTwo"],
            "BTwo": ["CThree"],
            "CThree": ["AOne", "SinkOne"],
        }
        component = sorted(graph)
        both_cuts = archview.sublevels(
            component,
            graph,
            [
                {"sink": "SinkOne", "droppedReferences": ["AOne"]},
                {"sink": "SinkTwo", "droppedReferences": ["BTwo"]},
            ],
        )
        first_cut_only = archview.sublevels(
            component, graph, [{"sink": "SinkOne", "droppedReferences": ["AOne"]}]
        )
        self.assertNotEqual(both_cuts, first_cut_only)
        self.assertEqual(both_cuts["SinkTwo"], 0)
        self.assertEqual(first_cut_only["SinkTwo"], 1)


class LadderRenderTests(unittest.TestCase):
    @staticmethod
    def _payload(text):
        match = re.search(r"const DATA = (\{.*?\});", text, re.S)
        if match is None:
            raise AssertionError("embedded DATA not found")
        return json.loads(match.group(1))

    def test_ladder_html_is_self_contained(self):
        model = {
            "modules": [{"name": "Alpha", "files": 1, "instability": 0.5, "tooling": False}],
            "types": [
                {
                    "name": "SomeThing",
                    "module": "Alpha",
                    "file": "Alpha/A.cs",
                    "kind": "class",
                    "modifiers": [],
                    "bases": [],
                    "enclosing": None,
                    "role": "service",
                    "level": 0,
                    "fanIn": 3,
                    "fanOut": 0,
                    "referencesTo": [],
                    "referencedBy": [],
                }
            ],
            "typeLevels": {"max": 0, "histogram": {0: 1}},
        }
        text = archview.render_ladder_html(model)
        self.assertNotIn("http", text)
        self.assertIn('"name":"SomeThing"', text)
        self.assertIn('"role":"service"', text)

    def test_ladder_payload_pins_modules_maxlevel_and_knots(self):
        model = {
            "modules": [
                {"name": "Tooling", "files": 1, "instability": 0.9, "tooling": True},
                {"name": "Beta", "files": 2, "instability": 0.2, "tooling": False},
                {"name": "Alpha", "files": 3, "instability": 0.8, "tooling": False},
            ],
            "types": [
                {
                    "name": "KnotThing",
                    "module": "Alpha",
                    "file": "Alpha/A.cs",
                    "kind": "class",
                    "modifiers": [],
                    "bases": [],
                    "enclosing": None,
                    "role": "service",
                    "level": 4,
                    "knot": 1,
                    "sublevel": 0,
                    "fanIn": 2,
                    "fanOut": 1,
                    "referencesTo": ["OtherThing"],
                    "referencedBy": [],
                }
            ],
            "typeLevels": {"max": 4, "histogram": {4: 1}},
            "knots": [
                {
                    "index": 1,
                    "size": 2,
                    "members": ["KnotThing", "OtherThing"],
                    "cuts": [{"sink": "KnotThing", "droppedReferences": ["OtherThing"]}],
                }
            ],
        }
        payload = self._payload(archview.render_ladder_html(model))
        self.assertEqual([m["name"] for m in payload["modules"]], ["Alpha", "Beta"])
        self.assertEqual(payload["maxLevel"], 4)
        self.assertEqual(payload["knots"][0]["index"], 1)
        self.assertEqual(payload["knots"][0]["size"], 2)
        self.assertEqual(payload["knots"][0]["sinks"], {"KnotThing": ["OtherThing"]})
        self.assertEqual(payload["types"][0]["knot"], 1)
        self.assertEqual(payload["types"][0]["sublevel"], 0)


class ExploreRenderTests(unittest.TestCase):
    def test_explore_html_is_self_contained_and_substituted(self):
        model = {
            "modules": [
                {
                    "name": "Alpha",
                    "files": 1,
                    "fanIn": 0,
                    "fanOut": 0,
                    "instability": 0.5,
                    "tooling": False,
                }
            ],
            "edges": [],
        }
        text = archview.render_explore_html(model, 8)
        self.assertNotIn("<script src", text)
        self.assertNotIn("<link", text)
        self.assertNotIn("@@", text)
        self.assertIn('"name":"Alpha"', text)


class MetricsTests(unittest.TestCase):
    def test_pure_sink_is_zero_and_pure_source_is_one(self):
        result = archview.metrics(
            {"Source": 2, "Sink": 3},
            [("Source", "Sink", 5)],
        )
        self.assertEqual(result["Sink"]["fanIn"], 5)
        self.assertEqual(result["Sink"]["fanOut"], 0)
        self.assertEqual(result["Sink"]["instability"], 0.0)
        self.assertEqual(result["Source"]["fanOut"], 5)
        self.assertEqual(result["Source"]["fanIn"], 0)
        self.assertEqual(result["Source"]["instability"], 1.0)

    def test_isolated_module_has_zero_instability(self):
        result = archview.metrics({"Lonely": 1}, [])
        self.assertEqual(result["Lonely"]["instability"], 0.0)

    def test_mixed_module_splits(self):
        result = archview.metrics(
            {"A": 1, "B": 1, "C": 1},
            [("A", "B", 3), ("C", "A", 1)],
        )
        self.assertAlmostEqual(result["A"]["instability"], 0.75)


class SccTests(unittest.TestCase):
    def test_two_node_cycle_is_one_component(self):
        components = archview.sccs(["A", "B"], [("A", "B"), ("B", "A")])
        self.assertEqual(len(components), 1)
        self.assertEqual(sorted(components[0]), ["A", "B"])

    def test_chain_is_n_components(self):
        components = archview.sccs(["A", "B", "C"], [("A", "B"), ("B", "C")])
        self.assertEqual(len(components), 3)

    def test_self_loop_does_not_join_foreign_nodes(self):
        components = archview.sccs(["A", "B"], [("A", "A"), ("A", "B")])
        self.assertEqual(len(components), 2)


class CheckerHelperTests(unittest.TestCase):
    def test_parse_edge_spec(self):
        self.assertEqual(archview.parse_edge_spec("Missions -> Logistics"), ("Missions", "Logistics"))

    def test_parse_edge_spec_rejects_bad_input(self):
        with self.assertRaises(ValueError):
            archview.parse_edge_spec("Missions Logistics")

    def test_two_way_couplings(self):
        model = {
            "modules": [
                {"name": "A", "tooling": False},
                {"name": "B", "tooling": False},
                {"name": "C", "tooling": True},
            ],
            "edges": [
                {"from": "A", "to": "B", "weight": 2},
                {"from": "B", "to": "A", "weight": 5},
                {"from": "A", "to": "C", "weight": 9},
                {"from": "C", "to": "A", "weight": 9},
            ],
        }
        pairs = archview.two_way_couplings(model)
        self.assertEqual(pairs, [("A", "B", 2, 5)])


    def test_parse_edge_spec_rejects_extra_arrows(self):
        with self.assertRaises(ValueError):
            archview.parse_edge_spec("A -> B -> C")

    def test_parse_edge_spec_rejects_empty_side(self):
        with self.assertRaises(ValueError):
            archview.parse_edge_spec("A -> ")

    def test_parse_edge_spec_rejects_non_strings(self):
        with self.assertRaises(ValueError):
            archview.parse_edge_spec(5)

    def test_parse_edge_spec_rejects_an_unexpanded_list(self):
        # Never a module named "B | C".
        for spec in ("A -> B | C", "A | B -> C", "A -> B |"):
            with self.subTest(spec=spec), self.assertRaises(ValueError):
                archview.parse_edge_spec(spec)

    def test_expand_keeps_a_plain_spec_unchanged(self):
        self.assertEqual(archview.expand_edge_specs(["Missions -> Logistics"]), ["Missions -> Logistics"])
        self.assertEqual(archview.expand_edge_specs(["A->B"]), ["A->B"])
        self.assertEqual(archview.expand_edge_specs([]), [])
        self.assertEqual(archview.expand_edge_specs(None), [])

    def test_expand_splits_a_list_in_order(self):
        self.assertEqual(
            archview.expand_edge_specs(["Ghost -> GameActions | Missions | Core", "Missions -> Logistics"]),
            ["Ghost -> GameActions", "Ghost -> Missions", "Ghost -> Core", "Missions -> Logistics"],
        )
        # Each element parses to its own edge.
        self.assertEqual(
            [archview.parse_edge_spec(spec) for spec in archview.expand_edge_specs(["A -> C | B"])],
            [("A", "C"), ("A", "B")],
        )

    def test_expand_ignores_whitespace(self):
        self.assertEqual(archview.expand_edge_specs(["  A->B|C  |\tD "]), ["A -> B", "A -> C", "A -> D"])

    def test_expand_drops_exact_duplicates(self):
        self.assertEqual(
            archview.expand_edge_specs(["A -> B | C | B", "A -> C", "A -> D", "A -> D"]),
            ["A -> B", "A -> C", "A -> D"],
        )

    def test_expand_passes_malformed_specs_through(self):
        malformed = ["A -> B |", "A | B -> C", "A -> B -> C", "A -> | B", " -> B | C", "A -> B || C", None, 5]
        self.assertEqual(archview.expand_edge_specs(malformed), malformed)
        for spec in malformed:
            with self.subTest(spec=spec), self.assertRaises(ValueError):
                archview.parse_edge_spec(spec)

    def test_expand_is_idempotent(self):
        once = archview.expand_edge_specs(["A -> B | C", "A -> B |", "D -> E"])
        self.assertEqual(archview.expand_edge_specs(once), once)

    def test_load_rules_expands_a_forbidden_list(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = pathlib.Path(tmp) / "modules.toml"
            path.write_text(
                '[forbidden]\nedges = ["Ghost -> GameActions | Missions", "Missions -> Logistics"]\n'
                '[allowed]\nedges = ["A -> B"]\n',
                encoding="utf-8",
            )
            _rules, _tooling, forbidden, allowed = archview.load_rules(path)
        self.assertEqual(forbidden, ["Ghost -> GameActions", "Ghost -> Missions", "Missions -> Logistics"])
        self.assertEqual(allowed, ["A -> B"])


class InterpolatedStringTests(unittest.TestCase):
    def test_nested_string_literal_in_hole_does_not_leak(self):
        source = 'var s = $"{(flag ? "Scenario" : lifecycle)}: failed";'
        stripped = archview.strip_comments_and_strings(source)
        self.assertNotIn("Scenario", stripped)
        self.assertEqual(
            archview.references(stripped, {"Scenario": "InGameTests"}, "Controllers"),
            [],
        )

    def test_hole_code_is_kept_as_a_reference(self):
        source = 'var s = $"value {MissionStore.Instance} done"; var after = 1;'
        stripped = archview.strip_comments_and_strings(source)
        self.assertIn("MissionStore", stripped)
        self.assertIn("after", stripped)
        self.assertEqual(
            archview.references(stripped, {"MissionStore": "Missions"}, "Core"),
            [("MissionStore", "Missions")],
        )

    def test_verbatim_interpolated_string(self):
        source = 'var s = $@"a ""quoted"" {MissionStore.Instance} b"; var after = 1;'
        stripped = archview.strip_comments_and_strings(source)
        self.assertIn("after", stripped)
        self.assertIn("MissionStore", stripped)
        self.assertNotIn("quoted", stripped)

    def test_raw_string_with_trailing_quote_does_not_swallow_code(self):
        source = 'var s = """text""""; var after = MissionStore.Instance;'
        stripped = archview.strip_comments_and_strings(source)
        self.assertIn("after", stripped)
        self.assertIn("MissionStore", stripped)

    def test_escaped_quote_in_regular_string(self):
        source = 'var s = "a\\"MissionStore b"; var after = 1;'
        stripped = archview.strip_comments_and_strings(source)
        self.assertNotIn("MissionStore", stripped)
        self.assertIn("after", stripped)


class WalkerEdgeCaseTests(unittest.TestCase):
    def test_nested_bin_directory_is_skipped(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            (root / "Foo" / "bin").mkdir(parents=True)
            (root / "Foo" / "Kept.cs").write_text("class Kept {}", encoding="utf-8")
            (root / "Foo" / "bin" / "Skipped.cs").write_text("class Skipped {}", encoding="utf-8")
            found = [path.as_posix() for path in archview.iter_source_files(root)]
        self.assertEqual(found, ["Foo/Kept.cs"])


class HistoryParseTests(unittest.TestCase):
    def test_default_since_is_eighteen_months_back_on_the_first(self):
        today = datetime.date.today()
        if today.month > 6:
            expected = datetime.date(today.year - 1, today.month - 6, 1)
        else:
            expected = datetime.date(today.year - 2, today.month + 6, 1)
        self.assertEqual(archview.default_since(), expected.isoformat())

    def test_default_since_reads_the_anchor_not_the_clock(self):
        self.assertEqual(archview.default_since("2026-11-12"), "2025-05-01")
        self.assertEqual(archview.default_since("2026-06-30"), "2024-12-01")
        self.assertEqual(archview.default_since(datetime.date(2026, 1, 31)), "2024-07-01")

    def test_window_starts_are_anchored_to_the_commit_date(self):
        self.assertEqual(
            archview.window_starts("2026-11-12"),
            {"30d": "2026-10-13", "90d": "2026-08-14", "18m": "2025-05-01"},
        )
        starts = archview.window_starts("2026-11-12")
        self.assertEqual(archview._windows_of("2026-10-13", starts), ("30d", "90d", "18m"))
        self.assertEqual(archview._windows_of("2026-10-12", starts), ("90d", "18m"))
        self.assertEqual(archview._windows_of("2025-04-30", starts), ())

    def test_history_git_args_pin_the_window_and_format(self):
        # The read starts two days early (git's --since keeps the wall-clock
        # time of day); parse_history cuts on the committer date itself.
        self.assertEqual(
            archview.history_git_args("2025-03-01"),
            [
                "git",
                "log",
                "--no-merges",
                "--date-order",
                "-M",
                "-l0",
                "--since=2025-02-27",
                "--date=short",
                "--pretty=format:COMMIT%x09%H%x09%ad%x09%cd",
                "--name-status",
                "HEAD",
                "--",
                "Source/Parsek",
            ],
        )

    def test_parse_history_filters_skips_and_dates(self):
        sweep = "\n".join("Source/Parsek/Sweep%02d.cs" % index for index in range(41))
        text = (
            "COMMIT\tabc123\t2026-09-01\n"
            "Source/Parsek/Alpha.cs\n"
            "Source/Parsek/UI/Thing.cs\n"
            "Source/Parsek/Properties/AssemblyInfo.cs\n"
            "Source/Parsek/notes.txt\n"
            "docs/Other.cs\n"
            "\n"
            "COMMIT\tdef456\t2026-08-15\n"
            "Source/Parsek/Beta.cs\r\n"
            "\n"
            "COMMIT\ttext1\t2026-08-01\n"
            "docs/readme.md\n"
            "\n"
            "COMMIT\tsweep1\t2026-07-01\n" + sweep + "\n"
        )
        parsed = archview.parse_history(text)
        self.assertEqual([commit["sha"] for commit in parsed["commits"]], ["abc123", "def456"])
        self.assertEqual(parsed["commits"][0]["date"], "2026-09-01")
        self.assertEqual(parsed["commits"][0]["files"], ["Alpha.cs", "UI/Thing.cs"])
        self.assertEqual(parsed["commits"][1]["files"], ["Beta.cs"])
        self.assertEqual(parsed["skipped"], 1)
        self.assertEqual(parsed["largest"], 41)

    def test_parse_history_without_commits_is_empty(self):
        parsed = archview.parse_history("")
        self.assertEqual(
            {key: parsed[key] for key in ("commits", "skipped", "largest", "moves", "dropped", "renames")},
            {"commits": [], "skipped": 0, "largest": 0, "moves": 0, "dropped": 0, "renames": 0},
        )
        self.assertEqual(parsed["renamedFiles"], {})
        self.assertEqual(parsed["splits"]["files"], 0)

    def test_parse_history_dedups_and_keeps_exactly_forty(self):
        text = (
            "COMMIT\td1\t2026-09-01\n"
            "Source/Parsek/Alpha.cs\n"
            "Source/Parsek/Alpha.cs\n"
            "\n"
            "COMMIT\td2\t2026-09-02\n"
            + "\n".join("Source/Parsek/Keep%02d.cs" % index for index in range(40))
            + "\n"
        )
        parsed = archview.parse_history(text)
        self.assertEqual(parsed["commits"][0]["files"], ["Alpha.cs"])
        self.assertEqual(len(parsed["commits"][1]["files"]), 40)
        self.assertEqual(parsed["skipped"], 0)

    def test_parse_history_unquotes_a_quoted_path(self):
        text = 'COMMIT\tq1\t2026-09-01\n"Source/Parsek/Quoted.cs"\n'
        parsed = archview.parse_history(text)
        self.assertEqual(parsed["commits"][0]["files"], ["Quoted.cs"])


def _log(*commits):
    """Synthetic `git log --name-status` text, newest commit first.

    Each commit is (sha, committer date, [lines]); a line is a name-status row
    with Source/Parsek/ paths written short ("M\\tA.cs").
    """
    out = []
    for sha, date, rows in commits:
        out.append("COMMIT\t%s\t%s\t%s" % (sha, date, date))
        for row in rows:
            parts = row.split("\t")
            out.append("\t".join([parts[0]] + ["Source/Parsek/" + path for path in parts[1:]]))
        out.append("")
    return "\n".join(out)


class HistoryRenameTests(unittest.TestCase):
    """Part 1 of the history model: every commit counts for the file's current name."""

    @staticmethod
    def _files(parsed):
        return {commit["sha"]: commit["files"] for commit in parsed["commits"]}

    def test_a_rename_carries_the_older_commits_to_the_new_name(self):
        parsed = archview.parse_history(_log(
            ("c3", "2026-09-03", ["M\tNew.cs"]),
            ("c2", "2026-09-02", ["R087\tOld.cs\tNew.cs"]),
            ("c1", "2026-09-01", ["M\tOld.cs", "M\tOther.cs"]),
        ))
        self.assertEqual(self._files(parsed), {"c3": ["New.cs"], "c2": ["New.cs"],
                                               "c1": ["New.cs", "Other.cs"]})
        self.assertEqual(parsed["renames"], 1)
        # c1 is the one commit credited through an earlier name; the rename
        # commit itself already wrote the new name.
        self.assertEqual(parsed["renamedFiles"], {"New.cs": 1})

    def test_a_file_renamed_twice_resolves_to_its_last_name(self):
        parsed = archview.parse_history(_log(
            ("c4", "2026-09-04", ["R100\tB.cs\tSub/C.cs"]),
            ("c3", "2026-09-03", ["M\tB.cs"]),
            ("c2", "2026-09-02", ["R090\tA.cs\tB.cs"]),
            ("c1", "2026-09-01", ["M\tA.cs"]),
        ))
        self.assertEqual(self._files(parsed), {"c3": ["Sub/C.cs"], "c2": ["Sub/C.cs"],
                                               "c1": ["Sub/C.cs"]})
        self.assertEqual(parsed["renamedFiles"], {"Sub/C.cs": 3})

    def test_a_recreated_path_does_not_swallow_the_old_files_history(self):
        # Newest first: P.cs is a NEW file (c3) after the old P.cs was renamed
        # to Q.cs (c2). The rename's old side is the visible end of the old
        # P.cs, so c1 belongs to Q.cs and only c3 and c4 to the new P.cs.
        parsed = archview.parse_history(_log(
            ("c4", "2026-09-04", ["M\tP.cs"]),
            ("c3", "2026-09-03", ["A\tP.cs"]),
            ("c2", "2026-09-02", ["R095\tP.cs\tQ.cs"]),
            ("c1", "2026-09-01", ["M\tP.cs"]),
        ))
        self.assertEqual(self._files(parsed), {"c4": ["P.cs"], "c3": ["P.cs"], "c2": ["Q.cs"],
                                               "c1": ["Q.cs"]})

    def test_a_deleted_then_recreated_path_drops_the_deleted_files_commits(self):
        parsed = archview.parse_history(_log(
            ("c4", "2026-09-04", ["M\tP.cs"]),
            ("c3", "2026-09-03", ["A\tP.cs"]),
            ("c2", "2026-09-02", ["D\tP.cs"]),
            ("c1", "2026-09-01", ["M\tP.cs"]),
        ))
        self.assertEqual(self._files(parsed), {"c4": ["P.cs"], "c3": ["P.cs"]})
        # c2 deleted the old file and c1 edited it: deleted code, counted apart.
        self.assertEqual(parsed["dropped"], 2)

    def test_an_add_after_a_visible_delete_drops_the_older_commits(self):
        # Edits between the delete and the re-creation belong to the new file;
        # everything at or before the delete is the dead one's.
        parsed = archview.parse_history(_log(
            ("c5", "2026-09-05", ["M\tP.cs"]),
            ("c4", "2026-09-04", ["A\tP.cs", "M\tOther.cs"]),
            ("c3", "2026-09-03", ["M\tOther.cs"]),
            ("c2", "2026-09-02", ["D\tP.cs"]),
            ("c1", "2026-09-01", ["M\tP.cs", "M\tOther.cs"]),
        ))
        self.assertEqual(self._files(parsed), {"c5": ["P.cs"], "c4": ["Other.cs", "P.cs"],
                                               "c3": ["Other.cs"], "c1": ["Other.cs"]})
        self.assertEqual(parsed["dropped"], 1)

    def test_parallel_adds_of_one_path_are_one_file(self):
        # Two branches each created P.cs and a merge joined them: the log shows
        # two adds and no delete. An add alone ends nothing, so every commit is
        # the file's, and nothing is dropped.
        parsed = archview.parse_history(_log(
            ("c5", "2026-09-05", ["M\tP.cs"]),
            ("c4", "2026-09-04", ["A\tP.cs"]),
            ("c3", "2026-09-03", ["M\tP.cs"]),
            ("c2", "2026-09-02", ["M\tP.cs"]),
            ("c1", "2026-09-01", ["A\tP.cs"]),
        ))
        self.assertEqual(self._files(parsed), {sha: ["P.cs"] for sha in ("c1", "c2", "c3", "c4", "c5")})
        self.assertEqual(parsed["dropped"], 0)
        self.assertEqual(parsed["renamedFiles"], {})

    @staticmethod
    def _finals(entries, alive):
        resolved = archview.resolve_renames(entries, lambda path: path in alive)
        return [[final for _path, final, _move in touched] for touched in resolved]

    def test_a_late_commit_on_the_old_name_follows_the_rename(self):
        # Newest first: `late` edits A on a branch that forked before A -> B
        # (and B -> C) but carries a later date.
        entries = [[("M", None, ["A"])], [("R", 90, ["B", "C"])], [("R", 100, ["A", "B"])]]
        self.assertEqual(self._finals(entries, {"C"}), [["C"], ["C"], ["C"]])
        # Without `is_alive` the walk is the plain newest-first rule.
        self.assertEqual([[f for _p, f, _m in t] for t in archview.resolve_renames(entries)],
                         [["A"], ["C"], ["C"]])
        # A name alive at the commit read is never moved, late rename or not.
        self.assertEqual(self._finals(entries, {"A", "C"})[0], ["A"])

    def test_a_late_hop_never_resurrects_a_deleted_file(self):
        # A -> B, then B deleted, then a new B: the late A commit's file is the
        # deleted one, not the new B.
        entries = [[("A", None, ["B"])], [("M", None, ["A"])], [("D", None, ["B"])],
                   [("R", 95, ["A", "B"])]]
        self.assertEqual(self._finals(entries, {"B"})[1], [None])

    def test_a_name_that_left_twice_stays_unresolved(self):
        # A -> B, A created again, A -> C: a late A commit could be either file.
        entries = [[("M", None, ["A"])], [("R", 90, ["A", "C"])], [("A", None, ["A"])],
                   [("R", 90, ["A", "B"])]]
        self.assertEqual(self._finals(entries, {"B", "C"})[0], ["A"])
        # Renamed and deleted: the same.
        entries = [[("M", None, ["A"])], [("D", None, ["A"])], [("A", None, ["A"])],
                   [("R", 90, ["A", "B"])]]
        self.assertEqual(self._finals(entries, {"B"})[0], ["A"])

    def test_a_rename_cycle_terminates(self):
        entries = [[("M", None, ["A"])], [("R", 90, ["B", "A"])], [("R", 90, ["A", "B"])]]
        self.assertEqual(self._finals(entries, set())[0], ["A"])

    def test_the_late_rule_reaches_parse_history_and_growth(self):
        text = _log(("late", "2026-09-03", ["M\tA.cs"]), ("mv", "2026-09-02", ["R100\tA.cs\tOne/A.cs"]),
                    ("c1", "2026-09-01", ["M\tA.cs"]))
        parsed = archview.parse_history(text, alive={"One/A.cs"})
        self.assertEqual(self._files(parsed), {"late": ["One/A.cs"], "c1": ["One/A.cs"]})
        self.assertEqual((parsed["dropped"], parsed["moves"]), (0, 1))
        numstat = ("COMMIT\tlate\n2\t0\tSource/Parsek/A.cs\n"
                   "COMMIT\tmv\n0\t0\tSource/Parsek/{A.cs => One/A.cs}\n"
                   "COMMIT\tc1\n5\t1\tSource/Parsek/A.cs\n")
        self.assertEqual(archview.parse_growth(numstat, parsed["resolution"])["files"], {"One/A.cs": 6})

    def test_the_new_side_of_a_rename_does_not_end_the_path(self):
        # B.cs on one branch, A.cs renamed to B.cs on another (no delete of the
        # first B.cs in the log): the older B.cs commits stay with B.cs.
        parsed = archview.parse_history(_log(
            ("c3", "2026-09-03", ["R090\tA.cs\tB.cs"]),
            ("c2", "2026-09-02", ["M\tB.cs"]),
            ("c1", "2026-09-01", ["M\tA.cs"]),
        ))
        self.assertEqual(self._files(parsed), {"c3": ["B.cs"], "c2": ["B.cs"], "c1": ["B.cs"]})
        self.assertEqual(parsed["dropped"], 0)

    def test_deleted_code_is_dropped_and_counted(self):
        parsed = archview.parse_history(_log(
            ("c2", "2026-09-02", ["D\tGone.cs", "M\tKept.cs"]),
            ("c1", "2026-09-01", ["M\tGone.cs"]),
        ))
        self.assertEqual(self._files(parsed), {"c2": ["Kept.cs"]})
        self.assertEqual(parsed["dropped"], 1)

    def test_a_name_missing_at_the_commit_read_is_dropped(self):
        # `alive` is the tree at the commit read: a name the walk never saw
        # deleted (a merge deleted it) still is not a current file.
        text = _log(("c1", "2026-09-01", ["M\tLost.cs", "M\tHere.cs"]),
                    ("c0", "2026-08-30", ["M\tLost.cs"]))
        parsed = archview.parse_history(text, alive={"Here.cs"})
        self.assertEqual(self._files(parsed), {"c1": ["Here.cs"]})
        self.assertEqual(parsed["dropped"], 1)

    def test_a_pure_move_is_not_a_change_and_a_rename_with_edits_is(self):
        parsed = archview.parse_history(_log(
            ("c3", "2026-09-03", ["R100\tA.cs\tMod/A.cs"]),
            ("c2", "2026-09-02", ["R100\tB.cs\tMod/B.cs", "M\tC.cs"]),
            ("c1", "2026-09-01", ["R080\tD.cs\tMod/D.cs"]),
        ))
        # c3 only moved a file: it is not a commit on any file (counted in
        # `moves`). c2's move of B.cs is no change to B.cs, its edit of C.cs
        # is. c1 renamed with edits, so it is a commit on Mod/D.cs.
        self.assertEqual(self._files(parsed), {"c2": ["C.cs"], "c1": ["Mod/D.cs"]})
        self.assertEqual(parsed["moves"], 1)

    def test_moves_do_not_make_a_sweep_but_edits_and_deletes_do(self):
        moves = ["R100\tF%02d.cs\tMod/F%02d.cs" % (index, index)
                 for index in range(archview.HISTORY_SWEEP_LIMIT + 5)]
        edits = ["M\tE%02d.cs" % index for index in range(archview.HISTORY_SWEEP_LIMIT)]
        parsed = archview.parse_history(_log(
            ("big", "2026-09-04", moves + ["M\tOne.cs"]),
            ("edits", "2026-09-03", edits + ["D\tGone.cs"]),
            ("ok", "2026-09-02", edits),
        ))
        self.assertEqual(self._files(parsed)["big"], ["One.cs"])
        self.assertNotIn("edits", self._files(parsed))
        self.assertIn("ok", self._files(parsed))
        self.assertEqual((parsed["skipped"], parsed["largest"]),
                         (1, archview.HISTORY_SWEEP_LIMIT + 1))

    def test_the_window_cut_reads_the_committer_date(self):
        text = (
            "COMMIT\tnew\t2025-01-01\t2026-09-02\nM\tSource/Parsek/A.cs\n\n"
            "COMMIT\told\t2026-09-01\t2026-08-01\nM\tSource/Parsek/A.cs\n"
        )
        parsed = archview.parse_history(text, since="2026-09-01")
        self.assertEqual([commit["sha"] for commit in parsed["commits"]], ["new"])
        self.assertEqual(parsed["commits"][0]["date"], "2025-01-01")
        self.assertEqual(parsed["commits"][0]["cdate"], "2026-09-02")

    def test_a_split_is_counted_not_followed(self):
        parsed = archview.parse_history(_log(
            ("c4", "2026-09-04", ["A\tFlight.Merge.cs", "M\tFlight.cs"]),
            ("c3", "2026-09-03", ["A\tFlight.Spawn.cs", "A\tFlight.Spawn.Host.cs", "M\tFlight.cs"]),
            ("c2", "2026-09-02", ["M\tFlight.cs"]),
            ("c1", "2026-09-01", ["M\tFlight.cs", "A\tOther.Thing.cs"]),
        ))
        files = self._files(parsed)
        self.assertEqual(files["c3"], ["Flight.Spawn.Host.cs", "Flight.Spawn.cs", "Flight.cs"])
        self.assertEqual(files["c1"], ["Flight.cs", "Other.Thing.cs"])
        # Three partials from one base; the base's two commits before its FIRST
        # split (c3) are counted once, and the partials inherit nothing.
        self.assertEqual(
            parsed["splits"],
            {"files": 3, "bases": 1, "baseCommits": 2, "commits": 2,
             "rows": [{"base": "Flight.cs", "files": 3, "firstSplit": "2026-09-03",
                       "baseCommits": 2}]},
        )

    def test_the_split_total_counts_each_commit_once(self):
        # c1 and c2 touched both bases before their splits: the per-base rows
        # keep 2 each, the distinct total is 2, the per-base sum 4.
        parsed = archview.parse_history(_log(
            ("c3", "2026-09-03", ["A\tFlight.Merge.cs", "M\tFlight.cs", "A\tStore.Io.cs", "M\tStore.cs"]),
            ("c2", "2026-09-02", ["M\tFlight.cs", "M\tStore.cs"]),
            ("c1", "2026-09-01", ["M\tFlight.cs", "M\tStore.cs"]),
        ))
        splits = parsed["splits"]
        self.assertEqual((splits["bases"], splits["commits"], splits["baseCommits"]), (2, 2, 4))
        self.assertEqual([row["baseCommits"] for row in splits["rows"]], [2, 2])

    def test_name_status_lines(self):
        self.assertEqual(archview._change_line("R087\tSource/Parsek/a.cs\tSource/Parsek/b.cs"),
                         ("R", 87, ["Source/Parsek/a.cs", "Source/Parsek/b.cs"]))
        self.assertEqual(archview._change_line("M\t\"Source/Parsek/q a.cs\""),
                         ("M", None, ["Source/Parsek/q a.cs"]))
        self.assertEqual(archview._change_line("Source/Parsek/bare.cs"), ("M", None, ["Source/Parsek/bare.cs"]))
        self.assertIsNone(archview._change_line("Source/Parsek/bare.cs", bare_is_modify=False))
        self.assertIsNone(archview._change_line("R087\tonly-one.cs"))
        self.assertIsNone(archview._change_line("Zed\tx.cs"))


class HistoryModuleMoveTests(unittest.TestCase):
    """Plan item 18 moves every source file into one folder per module in one
    commit. That commit must not reset any history table."""

    FILES = {"Alpha.cs": "One", "AlphaHelper.cs": "One", "Beta.cs": "Two", "Gamma.cs": "Two"}

    def _model(self, moved):
        def path(rel):
            return "%s/%s" % (self.FILES[rel], rel) if moved else rel

        return {
            "modules": [
                {"name": "One", "files": 2, "fanIn": 0, "fanOut": 0, "instability": 0.5, "tooling": False},
                {"name": "Two", "files": 2, "fanIn": 0, "fanOut": 0, "instability": 0.5, "tooling": False},
            ],
            "fileModules": {path(rel): module for rel, module in self.FILES.items()},
            "types": [
                {"name": "AlphaThing", "file": path("Alpha.cs"), "files": [path("Alpha.cs"), path("AlphaHelper.cs")],
                 "module": "One", "fanIn": 10},
                {"name": "BetaThing", "file": path("Beta.cs"), "module": "Two", "fanIn": 3},
                {"name": "GammaThing", "file": path("Gamma.cs"), "module": "Two", "fanIn": 7},
            ],
        }

    HISTORY = [
        ("c6", "2026-09-06", ["M\tAlpha.cs", "M\tBeta.cs"]),
        ("c5", "2026-08-20", ["M\tAlphaHelper.cs", "M\tAlpha.cs"]),
        ("c4", "2026-07-01", ["R090\tOldGamma.cs\tGamma.cs"]),
        ("c3", "2026-06-01", ["M\tOldGamma.cs", "M\tBeta.cs"]),
        ("c2", "2026-05-01", ["M\tBeta.cs", "M\tAlpha.cs"]),
    ] + [("p%d" % index, "2026-04-%02d" % (5 - index), ["M\tAlpha.cs", "M\tOldGamma.cs"]) for index in range(5)] + [
        # Outside the 18-month window of the 2026-09-10 anchor.
        ("c1", "2025-01-01", ["M\tBeta.cs", "M\tOldGamma.cs", "M\tAlpha.cs"]),
    ]

    def _move_commit(self):
        return ("move", "2026-09-10",
                ["R100\t%s\t%s/%s" % (rel, module, rel) for rel, module in sorted(self.FILES.items())])

    def _tables(self, text, moved, alive=None):
        starts = archview.window_starts("2026-09-12")
        parsed = archview.parse_history(text, alive, since=starts["18m"])
        tables = archview.history_metrics(parsed["commits"], self._model(moved), [], starts)
        return parsed, tables

    def _unmove(self, value):
        """The moved result with every `<Module>/` prefix taken off again."""
        if isinstance(value, dict):
            return {key: self._unmove(item) for key, item in value.items()}
        if isinstance(value, list):
            return [self._unmove(item) for item in value]
        if isinstance(value, str) and "/" in value and value.split("/", 1)[1] in self.FILES:
            return value.split("/", 1)[1]
        return value

    def test_the_module_folder_move_leaves_every_table_unchanged(self):
        before_parsed, before = self._tables(_log(*self.HISTORY), moved=False)
        after_parsed, after = self._tables(_log(self._move_commit(), *self.HISTORY), moved=True)
        self.assertEqual(after_parsed["moves"], 1)
        self.assertEqual(len(after_parsed["commits"]), len(before_parsed["commits"]))
        for key in ("files", "hotspots", "modules", "modulePairs", "filePairs", "windows"):
            self.assertEqual(self._unmove(after[key]), before[key], key)
        # The fixture is not empty: the renamed OldGamma.cs history and a
        # cross-module pair are in both.
        files = {row["file"]: row["commits"] for row in before["files"]}
        self.assertEqual(files, {"Alpha.cs": 8, "AlphaHelper.cs": 1, "Beta.cs": 3, "Gamma.cs": 7})
        self.assertTrue(before["filePairs"])

    def _alive(self, moved):
        return {"%s/%s" % (module, rel) if moved else rel for rel, module in self.FILES.items()}

    def test_a_branch_open_across_the_move_keeps_its_commits(self):
        # A branch forked before the move edits Alpha.cs and Beta.cs a day after
        # the move commit, so the date-ordered log lists those commits NEWER than
        # the move, under the old names. They are the moved files' commits: every
        # table equals the run without the move.
        late = [("late2", "2026-09-12", ["M\tAlpha.cs"]),
                ("late1", "2026-09-11", ["M\tAlpha.cs", "M\tBeta.cs"])]
        before_parsed, before = self._tables(_log(*(late + self.HISTORY)), False, self._alive(False))
        after_parsed, after = self._tables(_log(*(late + [self._move_commit()] + self.HISTORY)), True,
                                           self._alive(True))
        self.assertEqual((after_parsed["dropped"], len(after_parsed["commits"])),
                         (0, len(before_parsed["commits"])))
        for key in ("files", "hotspots", "modules", "modulePairs", "filePairs", "windows"):
            self.assertEqual(self._unmove(after[key]), before[key], key)
        files = {row["file"]: row["commits"] for row in after["files"]}
        self.assertEqual(files["One/Alpha.cs"], 10)
        self.assertEqual(files["Two/Beta.cs"], 4)

    def test_the_growth_column_follows_the_move_too(self):
        numstat = (
            "COMMIT\tmove\n"
            + "".join("0\t0\tSource/Parsek/{%s => %s/%s}\n" % (rel, module, rel)
                      for rel, module in sorted(self.FILES.items()))
            + "COMMIT\tc4\n3\t1\tSource/Parsek/{OldGamma.cs => Gamma.cs}\n"
            + "COMMIT\tc3\n5\t0\tSource/Parsek/OldGamma.cs\n2\t2\tSource/Parsek/Beta.cs\n"
        )
        before_text = numstat.split("COMMIT\tc4", 1)[1]
        before_parsed = archview.parse_history(_log(*self.HISTORY))
        after_parsed = archview.parse_history(_log(self._move_commit(), *self.HISTORY))
        before = archview.parse_growth("COMMIT\tc4" + before_text, before_parsed["resolution"])
        after = archview.parse_growth(numstat, after_parsed["resolution"])
        self.assertEqual(before["files"], {"Gamma.cs": 7, "Beta.cs": 0})
        self.assertEqual({self._unmove(key): value for key, value in after["files"].items()},
                         before["files"])
        self.assertEqual((after["commits"], after["skipped"]), (before["commits"], before["skipped"]))


class GrowthRenameTests(unittest.TestCase):
    def test_quoted_git_paths_are_decoded(self):
        # git C-quotes a path with a special or non-ASCII byte: octal escapes
        # are UTF-8 bytes, and tab, newline, quote and backslash are escaped.
        self.assertEqual(archview._unquote_git_path('"Source/Parsek/Sub Dir/\\303\\251t\\303\\251.cs"'),
                         "Source/Parsek/Sub Dir/\u00e9t\u00e9.cs")
        self.assertEqual(archview._unquote_git_path('"a\\tb\\nc\\"d\\\\e.cs"'), 'a\tb\nc"d\\e.cs')
        self.assertEqual(archview._unquote_git_path("Plain.cs"), "Plain.cs")
        self.assertEqual(archview._change_line('M\t"Source/Parsek/\\303\\251.cs"'),
                         ("M", None, ["Source/Parsek/\u00e9.cs"]))

    def test_numstat_rename_paths(self):
        self.assertEqual(archview._numstat_paths("Source/Parsek/{A.cs => B.cs}"),
                         ("Source/Parsek/A.cs", "Source/Parsek/B.cs"))
        self.assertEqual(archview._numstat_paths("Source/Parsek/{Debug => }/X.cs"),
                         ("Source/Parsek/Debug/X.cs", "Source/Parsek/X.cs"))
        self.assertEqual(archview._numstat_paths("Source/Parsek/{ => UI}/Y.cs"),
                         ("Source/Parsek/Y.cs", "Source/Parsek/UI/Y.cs"))
        self.assertEqual(archview._numstat_paths("old/A.cs => new/B.cs"), ("old/A.cs", "new/B.cs"))
        self.assertEqual(archview._numstat_paths("Source/Parsek/Plain.cs"),
                         ("Source/Parsek/Plain.cs", "Source/Parsek/Plain.cs"))

    def test_growth_credits_the_current_name_and_drops_deleted_code(self):
        history = archview.parse_history(_log(
            ("c3", "2026-09-03", ["R100\tB.cs\tUI/B.cs"]),
            ("c2", "2026-09-02", ["R090\tA.cs\tB.cs", "D\tGone.cs"]),
            ("c1", "2026-09-01", ["M\tA.cs", "M\tGone.cs"]),
        ))
        numstat = (
            "COMMIT\tc3\n0\t0\tSource/Parsek/{B.cs => UI/B.cs}\n"
            "COMMIT\tc2\n4\t1\tSource/Parsek/{A.cs => B.cs}\n0\t9\tSource/Parsek/Gone.cs\n"
            "COMMIT\tc1\n10\t0\tSource/Parsek/A.cs\n9\t0\tSource/Parsek/Gone.cs\n"
            "COMMIT\toutside\n50\t0\tSource/Parsek/A.cs\n"
        )
        growth = archview.parse_growth(numstat, history["resolution"])
        # A.cs's 10 lines and the rename's +3 belong to UI/B.cs; Gone.cs is
        # deleted code; the pure move adds nothing and is not a commit; a
        # commit the history did not read is outside the window.
        self.assertEqual(growth, {"files": {"UI/B.cs": 13}, "commits": 2, "skipped": 0})

    def test_growth_does_not_count_a_commit_of_deleted_code_only(self):
        history = archview.parse_history(_log(
            ("c3", "2026-09-03", ["D\tGone.cs"]),
            ("c2", "2026-09-02", ["M\tGone.cs"]),
            ("c1", "2026-09-01", ["M\tGone.cs", "M\tKept.cs"]),
        ))
        numstat = ("COMMIT\tc3\n0\t9\tSource/Parsek/Gone.cs\n"
                   "COMMIT\tc2\n4\t0\tSource/Parsek/Gone.cs\n"
                   "COMMIT\tc1\n5\t0\tSource/Parsek/Gone.cs\n2\t0\tSource/Parsek/Kept.cs\n")
        growth = archview.parse_growth(numstat, history["resolution"])
        # The history keeps c1 only; the growth agrees.
        self.assertEqual(len(history["commits"]), growth["commits"])
        self.assertEqual(growth, {"files": {"Kept.cs": 2}, "commits": 1, "skipped": 0})

    def test_size_report_caps_growth_at_the_file(self):
        model = {"sizes": {"files": [
            {"file": "A.cs", "module": "M", "lines": 100, "declaredTypes": 1, "topLevelTypes": 1, "types": ["A"]},
            {"file": "B.cs", "module": "M", "lines": 50, "declaredTypes": 1, "topLevelTypes": 1, "types": ["B"]},
        ], "types": []}, "types": []}
        report = archview.size_report(model, {"since": "2025-05-01"},
                                      {"files": {"A.cs": 240, "B.cs": -7}, "commits": 3, "skipped": 0})
        rows = {row["file"]: (row["netLinesAdded"], row["netLinesCapped"]) for row in report["files"]}
        self.assertEqual(rows, {"A.cs": (100, True), "B.cs": (-7, False)})
        self.assertEqual(report["growth"]["capped"], 1)
        self.assertEqual(archview.format_growth(report["files"][0], "n/a"), "+100*")
        self.assertEqual(archview.format_growth(report["files"][1], "n/a"), "-7")
        self.assertIn("1 file capped at its line count", archview.growth_cap_note(1))

    def test_growth_follows_the_same_identity_rule(self):
        # Parallel adds of P.cs are one file; Q.cs deleted and created again
        # loses the dead file's lines.
        history = archview.parse_history(_log(
            ("c4", "2026-09-04", ["A\tP.cs", "A\tQ.cs"]),
            ("c3", "2026-09-03", ["D\tQ.cs"]),
            ("c2", "2026-09-02", ["M\tP.cs", "M\tQ.cs"]),
            ("c1", "2026-09-01", ["A\tP.cs"]),
        ))
        numstat = (
            "COMMIT\tc4\n5\t0\tSource/Parsek/P.cs\n7\t0\tSource/Parsek/Q.cs\n"
            "COMMIT\tc3\n0\t20\tSource/Parsek/Q.cs\n"
            "COMMIT\tc2\n3\t1\tSource/Parsek/P.cs\n2\t0\tSource/Parsek/Q.cs\n"
            "COMMIT\tc1\n10\t0\tSource/Parsek/P.cs\n"
        )
        growth = archview.parse_growth(numstat, history["resolution"])
        self.assertEqual(growth["files"], {"P.cs": 17, "Q.cs": 7})


def _changelog_patch(*units):
    """Synthetic `git log -p -U0 -- CHANGELOG.md` text, newest first.

    Each unit is (sha, [hunk]); a hunk is (old start, old count, new start,
    new count, [added lines]).
    """
    out = []
    for sha, hunks in units:
        out.extend(["UNIT\t%s" % sha, "", "diff --git a/CHANGELOG.md b/CHANGELOG.md",
                    "--- a/CHANGELOG.md", "+++ b/CHANGELOG.md"])
        for old_start, old_count, new_start, new_count, plus in hunks:
            out.append("@@ -%d,%d +%d,%d @@ context" % (old_start, old_count, new_start, new_count))
            out.extend("-removed" for _ in range(old_count))
            out.extend("+" + line for line in plus)
    return "\n".join(out) + "\n"


class ChangeKindTests(unittest.TestCase):
    BASE = ["# Changelog", "", "## 1.0", "", "### Fixed", "", "- Old fix.", "", "### Added", "",
            "- Old feature.", "", "### Changed", "", "- Old change."]

    def _patches(self):
        return _changelog_patch(
            # u3: a Highlights line (no kind), a Dev-led bullet under Changed
            # with a continuation line, and a plain Changed line.
            ("u3", [(17, 0, 18, 6, ["- **Dev: a tool.** It", "  does a thing.", "- New change.",
                                    "### Highlights", "", "- Summary."])]),
            # u2: one line under Fixed, one under Added.
            ("u2", [(7, 0, 8, 1, ["- New fix."]), (11, 0, 13, 1, ["- New feature."])]),
            ("u1", [(0, 0, 1, len(self.BASE), list(self.BASE))]),
        )

    def _rebuilt(self):
        return list(self.BASE[:7]) + ["- New fix."] + self.BASE[7:11] + ["- New feature."] + \
            self.BASE[11:] + ["- **Dev: a tool.** It", "  does a thing.", "- New change.",
                              "### Highlights", "", "- Summary."]

    def test_added_lines_take_their_post_image_section(self):
        units = archview.parse_changelog_patch(self._patches())
        self.assertEqual([unit["sha"] for unit in units], ["u3", "u2", "u1"])
        kinds, reason = archview.changelog_unit_kinds(units, self._rebuilt())
        self.assertEqual(reason, "")
        self.assertEqual(dict(kinds["u2"]), {"fix": 1, "feature": 1})
        self.assertEqual(dict(kinds["u3"]), {"dev": 2, "change": 1})
        self.assertEqual(dict(kinds["u1"]), {"fix": 1, "feature": 1, "change": 1})

    def test_a_rebuild_that_differs_from_the_file_is_not_measured(self):
        units = archview.parse_changelog_patch(self._patches())
        kinds, reason = archview.changelog_unit_kinds(units, self._rebuilt()[:-1])
        self.assertEqual(kinds, {})
        self.assertIn("differs", reason)
        broken = archview.parse_changelog_patch(_changelog_patch(("u1", [(5, 2, 5, 0, [])])))
        self.assertEqual(archview.changelog_unit_kinds(broken)[0], {})

    def test_a_diff_header_inside_a_hunk_is_content(self):
        text = _changelog_patch(("u2", [(1, 0, 2, 2, ["++ b/odd line", "UNIT\tnot a unit"])]),
                                ("u1", [(0, 0, 1, 1, ["### Fixed"])]))
        units = archview.parse_changelog_patch(text)
        self.assertEqual([unit["sha"] for unit in units], ["u2", "u1"])
        self.assertEqual(units[0]["hunks"][0][4], ["++ b/odd line", "UNIT\tnot a unit"])

    def test_section_kinds(self):
        table = {
            "### Fixed": "fix", "### Bug Fixes - Quickload": "fix", "### Fixes": "fix",
            "### Added": "feature", "### New Features": "feature",
            "### Changed": "change", "### UI": "change", "### Timeline Improvements": "change",
            "### Dev": "dev", "### Internals & Tests": "dev", "### Developer Tools": "dev",
            "### Highlights": "ignored", "### Ghost Visuals": "other",
        }
        for heading, kind in table.items():
            self.assertEqual(archview.changelog_section_kind(heading), kind, heading)
        self.assertIsNone(archview.changelog_section_kind(None))

    def test_unit_kind_precedence_and_path_classes(self):
        self.assertEqual(archview.classify_unit(["x"], {"dev": 3, "fix": 1, "feature": 2}),
                         ("fix", ["fix", "feature", "dev"]))
        self.assertEqual(archview.classify_unit(["docs/a.md", "CHANGELOG.md"]), ("docs", ["docs"]))
        self.assertEqual(archview.classify_unit(["harness/a.py", "docs/dev/todo.md"]), ("harness", ["harness"]))
        self.assertEqual(archview.classify_unit(["Source/Parsek/A.cs", "Source/Parsek.Tests/T.cs"]),
                         ("unlabelled", ["unlabelled"]))
        self.assertEqual(archview.classify_unit(["Source/Parsek/InGameTests/T.cs"]), ("tests", ["tests"]))
        self.assertEqual(archview.classify_unit(["scripts/x.py", "Source/Parsek.Tests/T.cs"]),
                         ("mixed", ["mixed"]))
        self.assertEqual(archview.classify_unit(["scripts/arch/archview.py"]), ("tooling", ["tooling"]))
        self.assertEqual(archview.classify_unit([]), ("empty", ["empty"]))

    def test_units_parse_titles_and_types(self):
        text = (
            "UNIT\tm1\tp1 b1\t2026-11-10\tMerge pull request #12 from me/branch\n"
            "    Fix the thing\n    \n    More words.\nENDBODY\n\n"
            "M\tSource/Parsek/A.cs\nR100\tdocs/a.md\tdocs/b.md\n"
            "UNIT\td1\tp0\t2026-11-09\tTidy the docs (#11)\nENDBODY\n\nM\tdocs/c.md\n"
            "UNIT\tm0\tq1 q2\t2026-11-08\tMerge branch 'main' of somewhere\nENDBODY\n\n"
        )
        units = archview.parse_units(text)
        self.assertEqual(
            [(unit["sha"], unit["type"], unit["pr"], unit["title"]) for unit in units],
            [("m1", "pr", 12, "Fix the thing"), ("d1", "direct", 11, "Tidy the docs (#11)"),
             ("m0", "merge", None, "Merge branch 'main' of somewhere")],
        )
        self.assertEqual(units[0]["changes"], [("M", None, ["Source/Parsek/A.cs"]),
                                               ("R", 100, ["docs/a.md", "docs/b.md"])])

    def test_change_kinds_attribute_fixes_to_current_files_and_modules(self):
        model = HistoryModuleMoveTests()._model(False)
        # Newest first. u4 is a fix too large to attribute (a sweep); ur, a
        # direct commit newer than u1, renamed OldGamma.cs, so u1's fix is
        # Gamma.cs's today. The chain is linear, so the order is the chain's.
        units = archview.parse_units(
            "UNIT\tu4\tp a\t2026-09-09\tMerge pull request #4 from x/y\n    Big sweep\nENDBODY\n\n"
            + "".join("M\tSource/Parsek/S%02d.cs\n" % index
                      for index in range(archview.HISTORY_SWEEP_LIMIT + 1))
            + "M\tSource/Parsek/Alpha.cs\n"
            "UNIT\tu3\tp b\t2026-09-08\tMerge pull request #3 from x/y\n    Fix beta\nENDBODY\n\n"
            "M\tSource/Parsek/Beta.cs\nM\tCHANGELOG.md\n"
            "UNIT\tu2\tp\t2026-09-01\tTouch docs\nENDBODY\n\nM\tdocs/x.md\n"
            "UNIT\tur\tp\t2026-06-01\tRename gamma\nENDBODY\n\n"
            "R095\tSource/Parsek/OldGamma.cs\tSource/Parsek/Gamma.cs\n"
            "UNIT\tu1\tp c\t2026-05-01\tMerge pull request #1 from x/y\n    Old fix\nENDBODY\n\n"
            "M\tSource/Parsek/OldGamma.cs\nM\tSource/Parsek/Alpha.cs\n"
        )
        cl_kinds = {"u4": Counter({"fix": 1}), "u3": Counter({"fix": 1}),
                    "u1": Counter({"fix": 2, "dev": 1})}
        starts = archview.window_starts("2026-09-10")
        out = archview.change_kinds(units, cl_kinds, starts, model, [])
        self.assertEqual(out["windows"]["30d"]["units"], 3)
        self.assertEqual(out["windows"]["30d"]["kinds"], {"fix": 2, "docs": 1})
        self.assertEqual(out["windows"]["30d"]["sweeps"], 1)
        self.assertEqual(out["windows"]["18m"]["kinds"], {"fix": 3, "unlabelled": 1, "docs": 1})
        self.assertEqual(out["windows"]["18m"]["fixUnits"], 3)
        self.assertEqual((out["windows"]["18m"]["pr"], out["windows"]["18m"]["direct"]), (3, 2))
        modules = {row["name"]: row["byWindow"] for row in out["modules"]}
        # The sweep (u4) is counted by kind but attributed to no module.
        self.assertEqual(modules["Two"]["30d"], {"units": 1, "fix": 1, "kinds": {"fix": 1}})
        self.assertEqual(modules["One"]["18m"], {"units": 1, "fix": 1, "kinds": {"fix": 1}})
        self.assertEqual(modules["Two"]["18m"]["units"], 3)
        self.assertEqual(
            [(row["file"], row["fix"], row["units"]) for row in out["fixFiles"]["18m"]],
            [("Gamma.cs", 1, 2), ("Alpha.cs", 1, 1), ("Beta.cs", 1, 1)],
        )
        self.assertEqual([row["file"] for row in out["fixFiles"]["90d"]], ["Beta.cs"])
        self.assertEqual([row["primary"] for row in out["units"]],
                         ["fix", "fix", "docs", "unlabelled", "fix"])

    def test_a_unit_counts_once_per_module_however_many_of_its_files_it_touched(self):
        model = HistoryModuleMoveTests()._model(False)
        units = archview.parse_units(
            "UNIT\tu1\tp c\t2026-09-01\tMerge pull request #1 from x/y\n    Fix two\nENDBODY\n\n"
            "M\tSource/Parsek/Beta.cs\nM\tSource/Parsek/Gamma.cs\nM\tSource/Parsek/Alpha.cs\n"
        )
        out = archview.change_kinds(units, {"u1": Counter({"fix": 1})},
                                    archview.window_starts("2026-09-10"), model, [])
        modules = {row["name"]: row["byWindow"]["30d"] for row in out["modules"]}
        self.assertEqual(modules["Two"], {"units": 1, "fix": 1, "kinds": {"fix": 1}})
        self.assertEqual(modules["One"], {"units": 1, "fix": 1, "kinds": {"fix": 1}})


class HistoryWindowDateTests(unittest.TestCase):
    def test_the_windows_cut_on_the_committer_date(self):
        # Authored long ago, committed inside the 30 days (a rebase or a cherry
        # pick), and the reverse: the committer date decides both.
        text = (
            "COMMIT\tnew\t2025-01-01\t2026-09-05\nM\tSource/Parsek/Alpha.cs\n\n"
            "COMMIT\told\t2026-09-04\t2026-05-01\nM\tSource/Parsek/Beta.cs\n"
        )
        starts = archview.window_starts("2026-09-10")
        parsed = archview.parse_history(text, since=starts["18m"])
        out = archview.history_metrics(parsed["commits"], HistoryModuleMoveTests()._model(False), [], starts)
        self.assertEqual({key: out["windows"][key]["commits"] for key in archview.HISTORY_WINDOWS},
                         {"30d": 1, "90d": 1, "18m": 2})
        files = {row["file"]: row["byWindow"] for row in out["files"]}
        self.assertEqual(files["Alpha.cs"]["30d"]["commits"], 1)
        self.assertEqual(files["Beta.cs"]["90d"]["commits"], 0)


@functools.lru_cache(maxsize=None)
def real_tree():
    """(model, history, growth) of the real tree and repository, read once per process
    for the two real-tree classes below (read-only)."""
    rules, tooling, _forbidden, _allowed = archview.load_rules(archview.DEFAULT_MODULES)
    model = archview.build_model(REAL_SOURCE, rules, tooling)
    return (model, *archview.read_history(archview.REPO_ROOT, model, rules))


@unittest.skipUnless((REPO_ROOT / ".git").exists(), "no git checkout")
class RealHistorySmokeTests(unittest.TestCase):
    """The real repository's history, read the way the Atlas reads it. Skips
    when git is missing or the clone is shallow (the reader says not measured)."""

    @classmethod
    def setUpClass(cls):
        cls.model, cls.history, cls.growth = real_tree()

    def setUp(self):
        if not self.history.get("measured"):
            self.skipTest("history not measured: %s" % self.history.get("reason"))

    def test_the_windows_are_anchored_to_the_head_commit(self):
        _sha, date = archview.git_head(archview.REPO_ROOT)
        self.assertEqual(self.history["anchor"], date)
        self.assertEqual(self.history["starts"], archview.window_starts(date))
        windows = self.history["windows"]
        self.assertLessEqual(windows["30d"]["commits"], windows["90d"]["commits"])
        self.assertLessEqual(windows["90d"]["commits"], windows["18m"]["commits"])
        self.assertEqual(windows["18m"]["commits"], self.history["commits"])

    def test_every_credited_file_exists_at_head(self):
        alive = archview.git_alive_paths(archview.REPO_ROOT)
        counted = {row["file"] for row in self.history["files"] if row["commits"]}
        self.assertTrue(counted)
        self.assertLessEqual(counted, alive)

    def test_change_kinds_add_up(self):
        kinds = self.history["changeKinds"]
        self.assertTrue(kinds["measured"], kinds.get("reason"))
        for key in archview.HISTORY_WINDOWS:
            window = kinds["windows"][key]
            self.assertEqual(sum(window["kinds"].values()), window["units"], key)
            self.assertEqual(window["pr"] + window["direct"] + window["merge"], window["units"], key)

class HistoryMetricsTests(unittest.TestCase):
    @staticmethod
    def _model():
        return {
            "modules": [
                {"name": "One", "files": 2, "fanIn": 0, "fanOut": 0, "instability": 0.5,
                 "tooling": False},
                {"name": "Two", "files": 1, "fanIn": 0, "fanOut": 0, "instability": 0.5,
                 "tooling": False},
                {"name": "Tool", "files": 1, "fanIn": 0, "fanOut": 0, "instability": 0.5,
                 "tooling": True},
            ],
            "fileModules": {
                "One/A.cs": "One",
                "One/B.cs": "One",
                "Two/C.cs": "Two",
                "Tool/T.cs": "Tool",
            },
            "types": [
                {"name": "AlphaThing", "file": "One/A.cs", "module": "One", "fanIn": 10},
                {"name": "BetaThing", "file": "One/B.cs", "module": "One", "fanIn": 3},
                {"name": "GammaThing", "file": "Two/C.cs", "module": "Two", "fanIn": 7},
                {"name": "ToolThing", "file": "Tool/T.cs", "module": "Tool", "fanIn": 5},
            ],
        }

    def test_counts_hotspots_and_jaccard(self):
        commits = [
            {"sha": "c1", "date": "2026-09-01", "files": ["One/A.cs", "One/A.cs", "Two/C.cs"]},
            {"sha": "c2", "date": "2026-08-01", "files": ["One/A.cs", "One/B.cs"]},
            {"sha": "c3", "date": "2026-07-01", "files": ["One/B.cs"]},
            {"sha": "c4", "date": "2026-07-02", "files": ["Tool/T.cs"]},
        ]
        metrics = archview.history_metrics(commits, self._model(), [])
        files = {row["file"]: row for row in metrics["files"]}
        self.assertEqual(files["One/A.cs"]["commits"], 2)
        self.assertEqual(files["One/B.cs"]["commits"], 2)
        self.assertEqual(files["Two/C.cs"]["commits"], 1)
        self.assertNotIn("Tool/T.cs", files)
        self.assertEqual(files["One/A.cs"]["lastTouched"], "2026-09-01")
        self.assertEqual(files["One/A.cs"]["churnRank"], 1)
        self.assertEqual(files["One/B.cs"]["churnRank"], 2)
        self.assertEqual(files["Two/C.cs"]["churnRank"], 3)
        hotspots = {row["name"]: row for row in metrics["hotspots"]}
        self.assertEqual(hotspots["AlphaThing"]["fileCommits"], 2)
        self.assertEqual(hotspots["AlphaThing"]["hotspot"], 20)
        self.assertNotIn("ToolThing", hotspots)
        pair = [
            row for row in metrics["modulePairs"] if (row["a"], row["b"]) == ("One", "Two")
        ][0]
        self.assertEqual(pair["both"], 1)
        self.assertEqual(pair["either"], 3)
        self.assertAlmostEqual(pair["jaccard"], round(1 / 3, 4))
        # One cross-module co-change is below the count >= 5 floor for the list.
        self.assertEqual(metrics["filePairs"], [])

    def test_cross_module_file_pair_counted_once_per_commit(self):
        commits = [
            {"sha": "c%d" % index, "date": "2026-09-0%d" % index,
             "files": ["One/A.cs", "One/A.cs", "Two/C.cs"] if index == 1
             else ["One/A.cs", "Two/C.cs"]}
            for index in range(1, 6)
        ]
        metrics = archview.history_metrics(commits, self._model(), [])
        self.assertEqual(
            metrics["filePairs"],
            [{"a": "One/A.cs", "b": "Two/C.cs", "moduleA": "One", "moduleB": "Two", "count": 5}],
        )

    def test_cross_module_file_pair_below_the_floor(self):
        commits = [
            {"sha": "c%d" % index, "date": "2026-09-%02d" % index,
             "files": ["One/A.cs", "Two/C.cs"]}
            for index in range(1, 5)
        ]
        metrics = archview.history_metrics(commits, self._model(), [])
        self.assertEqual(metrics["filePairs"], [])

    def test_unknown_history_files_go_through_the_rules(self):
        commits = [{"sha": "c1", "date": "2026-09-01", "files": ["LegacyOld.cs"]}]
        metrics = archview.history_metrics(
            commits, self._model(), [{"name": "One", "prefix": "^Legacy"}]
        )
        files = {row["file"]: row for row in metrics["files"]}
        self.assertEqual(files["LegacyOld.cs"]["commits"], 1)
        self.assertEqual(files["LegacyOld.cs"]["module"], "One")


class KernelGuardTests(unittest.TestCase):
    def test_unplaced_root_file_is_reported_as_an_error_and_skipped(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            src = root / "src"
            src.mkdir()
            (src / "KernelFile.cs").write_text("class KernelThing { }", encoding="utf-8")
            (src / "MysteryFile.cs").write_text("class MysteryThing { }", encoding="utf-8")
            (src / "Other").mkdir()
            (src / "Other" / "Thing.cs").write_text("class OtherThing { }", encoding="utf-8")
            modules = root / "modules.toml"
            modules.write_text(
                '[[module]]\nname = "Core"\nprefix = "^KernelFile[.]cs$"\n',
                encoding="utf-8",
            )
            captured = io.StringIO()
            with contextlib.redirect_stdout(captured), contextlib.redirect_stderr(io.StringIO()):
                rc = archview.main(
                    [
                        "--source",
                        str(src),
                        "--modules",
                        str(modules),
                        "--out",
                        str(root / "out"),
                    ]
                )
            self.assertEqual(rc, 0)
            output = captured.getvalue()
            self.assertIn(
                "ERROR root-level source file: MysteryFile.cs (move it into its module's folder,"
                " Source/Parsek/<Module>/; the folder is the module)",
                output,
            )
            self.assertIn(
                "WARN unclassified file: Other/Thing.cs (add a rule to modules.toml)",
                output,
            )
            rules, tooling, _forbidden, _allowed = archview.load_rules(modules)
            model = archview.build_model(src, rules, tooling)
            self.assertEqual(model["fileModules"], {"KernelFile.cs": "Core"})
            self.assertEqual(model["unclassified"], ["MysteryFile.cs", "Other/Thing.cs"])


class ModelWiringTests(unittest.TestCase):
    @staticmethod
    def _write(root, rel, text):
        path = root / rel
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def test_cyclic_flag_marks_mutual_references(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            self._write(root, "One/A.cs", "namespace N { class AlphaThing { BetaThing b; } }")
            self._write(
                root,
                "Two/B.cs",
                "namespace N { class BetaThing { AlphaThing a; GammaThing g; } }",
            )
            self._write(root, "Three/C.cs", "namespace N { class GammaThing { } }")
            rules = [
                {"name": "One", "folder": "One"},
                {"name": "Two", "folder": "Two"},
                {"name": "Three", "folder": "Three"},
            ]
            model = archview.build_model(root, rules, set())
        edges = {(e["from"], e["to"]): e for e in model["edges"]}
        self.assertTrue(edges[("One", "Two")]["cyclic"])
        self.assertTrue(edges[("Two", "One")]["cyclic"])
        self.assertFalse(edges[("Two", "Three")]["cyclic"])
        # One: out 1, in 1 -> I=0.5. Two: out 2, in 1 -> I=0.67. Three: sink -> I=0.
        # The stable module One depending on the less stable Two is the upward edge.
        self.assertTrue(edges[("One", "Two")]["upward"])
        self.assertFalse(edges[("Two", "One")]["upward"])
        self.assertFalse(edges[("Two", "Three")]["upward"])

    def test_type_declared_in_two_modules_is_excluded(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            self._write(root, "One/A.cs", "class Entry {} class AlphaOnly {}")
            self._write(root, "Two/B.cs", "class Entry {} class BetaOnly {}")
            self._write(root, "Three/C.cs", "class Uses { Entry e; AlphaOnly a; }")
            rules = [
                {"name": "One", "folder": "One"},
                {"name": "Two", "folder": "Two"},
                {"name": "Three", "folder": "Three"},
            ]
            model = archview.build_model(root, rules, set())
        edges = {(e["from"], e["to"]): e["types"] for e in model["edges"]}
        self.assertEqual(model["ambiguousTypes"], ["Entry"])
        self.assertEqual(edges, {("Three", "One"): ["AlphaOnly"]})

    def test_is_upward(self):
        self.assertTrue(archview.is_upward(0.2, 0.8))
        self.assertFalse(archview.is_upward(0.8, 0.2))
        self.assertFalse(archview.is_upward(0.5, 0.5))

    def test_unclassified_files_are_recorded(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            self._write(root, "Mystery/X.cs", "class MysteryThing {}")
            model = archview.build_model(root, [{"name": "Core", "prefix": ".*"}], set())
        self.assertEqual(model["unclassified"], ["Mystery/X.cs"])
        self.assertEqual([m["name"] for m in model["modules"]], [])

    def test_tooling_types_are_not_in_the_graph(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            self._write(root, "Prod/A.cs", "class UsesThing { ToolThing t; }")
            self._write(root, "Tool/T.cs", "class ToolThing { }")
            rules = [{"name": "Prod", "folder": "Prod"}, {"name": "Tool", "folder": "Tool"}]
            model = archview.build_model(root, rules, {"Tool"})
        types = {t["name"]: t for t in model["types"]}
        self.assertEqual(sorted(types), ["UsesThing"])
        self.assertEqual(types["UsesThing"]["referencesTo"], [])
        self.assertEqual(types["UsesThing"]["level"], 0)

    def test_partial_declarations_merge_bases_for_the_role(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            self._write(root, "One/A.cs", "public partial class BigThing { }")
            self._write(root, "One/B.cs", "public partial class BigThing : MonoBehaviour { }")
            model = archview.build_model(root, [{"name": "One", "folder": "One"}], set())
        types = {t["name"]: t for t in model["types"]}
        self.assertEqual(types["BigThing"]["role"], "entry")
        self.assertEqual(types["BigThing"]["bases"], ["MonoBehaviour"])

    def test_types_carry_knot_and_sublevel(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            self._write(root, "One/A.cs", "class AlphaThing { BetaThing b; }")
            self._write(root, "One/B.cs", "class BetaThing { AlphaThing a; }")
            self._write(root, "One/C.cs", "class GammaThing { AlphaThing a; }")
            model = archview.build_model(root, [{"name": "One", "folder": "One"}], set())
        types = {t["name"]: t for t in model["types"]}
        self.assertEqual(types["AlphaThing"]["knot"], 1)
        self.assertEqual(types["BetaThing"]["knot"], 1)
        self.assertIsNotNone(types["AlphaThing"]["sublevel"])
        self.assertIsNone(types["GammaThing"]["knot"])
        self.assertIsNone(types["GammaThing"]["sublevel"])
        self.assertEqual(len(model["knots"]), 1)
        self.assertEqual(model["knots"][0]["size"], 2)

    def test_repeated_mentions_in_one_file_count_once(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            self._write(root, "One/A.cs", "class AlphaThing { BetaThing b; BetaThing c; }")
            self._write(root, "Two/B.cs", "class BetaThing { }")
            rules = [{"name": "One", "folder": "One"}, {"name": "Two", "folder": "Two"}]
            model = archview.build_model(root, rules, set())
        types = {t["name"]: t for t in model["types"]}
        self.assertEqual(types["BetaThing"]["fanIn"], 1)


SIZE_SAMPLE = """namespace N
{
    public class SampleThing
    {
        private static int counter;
        private static readonly int Cap = 4;
        private const int Limit = 8;
        private int instanceField;
        private static readonly Dictionary<string, int> Cache = new Dictionary<string, int>();
        private static readonly Dictionary<int, (double a, double b)> Spans =
            new Dictionary<int, (double a, double b)>();
        private static readonly int[] Steps = { 1, 2, 3 };
        private static readonly string Label = "x";
        private static readonly IReadOnlyList<int> Fixed = new List<int>();
        private static SampleThing instance;
        internal static SampleThing Instance => instance;
        internal static bool Armed { get; set; }
        internal static int Seen { get; }
        internal static event Action<int> Changed;

        public SampleThing(int seed)
        {
            instanceField = seed;
        }

        internal static (bool ok, int size) Measure(string key)
        {
            return (true, key.Length);
        }

        internal static System.Collections.IEnumerator Walk()
        {
            yield return null;
        }

        internal static int Cached(string key)
        {
            return Cache[key];
        }

        internal static bool IsBig(int value)
        {
            return value > Limit;
        }

        /* a block comment
           that spans
           four lines
           in the source */
        public IEnumerator Run()
        {
            yield return null;
        }

        internal static int Doubled(int value) => value * 2;

        internal static bool TryPick<T>(T candidate) where T : class
        {
            return candidate != null;
        }

        private void Touch(Vessel v)
        {
            counter = counter + 1;
        }

        private static int Bumped(int value)
        {
            return counter + value;
        }

        public int Ratio
        {
            get
            {
                if (instanceField == 0)
                {
                    return 0;
                }
                return Doubled(instanceField);
            }
        }

        public class Nested
        {
            public void Inner()
            {
            }
        }
    }
}
"""


def _scan_sample(source, name):
    drops = []
    stripped = archview.strip_comments_and_strings(source, drops)
    line_at = archview.line_index(stripped, drops)
    declarations = archview.type_declarations(stripped)
    index = next(i for i, d in enumerate(declarations) if d["name"] == name)
    return archview.scan_declaration_members(stripped, declarations, index, line_at), stripped


class LineIndexTests(unittest.TestCase):
    def test_offsets_map_back_to_original_lines_across_a_block_comment(self):
        source = "line1\n/* two\nthree\nfour */\nTARGET\n"
        drops = []
        stripped = archview.strip_comments_and_strings(source, drops)
        line_at = archview.line_index(stripped, drops)
        self.assertEqual(line_at(stripped.index("TARGET")), 5)
        # Two newlines live inside the comment span; the one that ends the
        # `four */` line survives the strip and is counted the ordinary way.
        self.assertEqual(drops, [(6, 2)])

    def test_multi_line_string_bodies_keep_the_line_count(self):
        source = 'var x = @"one\ntwo\nthree";\nTARGET\n'
        drops = []
        stripped = archview.strip_comments_and_strings(source, drops)
        line_at = archview.line_index(stripped, drops)
        self.assertEqual(line_at(stripped.index("TARGET")), 4)

    def test_the_stripped_text_is_identical_with_and_without_the_list(self):
        source = "class A { /* x\ny */ int i; }\n"
        self.assertEqual(
            archview.strip_comments_and_strings(source),
            archview.strip_comments_and_strings(source, []),
        )


class MemberScanTests(unittest.TestCase):
    def setUp(self):
        self.facts, self.stripped = _scan_sample(SIZE_SAMPLE, "SampleThing")
        self.methods = {method["name"]: method for method in self.facts["methods"]}

    def test_block_expression_generic_tuple_and_constructor_members_are_delimited(self):
        self.assertEqual(
            sorted(self.methods),
            [
                "Bumped",
                "Cached",
                "Doubled",
                "IsBig",
                "Measure",
                "Run",
                "SampleThing",
                "Touch",
                "TryPick",
                "Walk",
            ],
        )
        self.assertEqual(self.facts["skipped"], 0)

    def test_a_constructor_is_a_member_with_a_body(self):
        ctor = self.methods["SampleThing"]
        self.assertTrue(ctor["constructor"])
        self.assertEqual(ctor["lines"], 4)
        self.assertFalse(ctor["static"])
        self.assertFalse(any(m["constructor"] for name, m in self.methods.items() if name != "SampleThing"))

    def test_a_tuple_return_type_is_read_as_the_return_type(self):
        measure = self.methods["Measure"]
        self.assertEqual(measure["ret"], "(bool ok, int size)")
        self.assertEqual(measure["lines"], 4)

    def test_a_name_that_is_a_modifier_is_a_scan_failure_not_a_member(self):
        # The shape that used to print `static 110 lines at ...`.
        source = "class Oddity\n{\n    internal static (bool a, int b) Go(int x) { return (true, x); }\n}\n"
        facts, _stripped = _scan_sample(source, "Oddity")
        self.assertEqual([m["name"] for m in facts["methods"]], ["Go"])
        self.assertEqual(facts["skipped"], 0)
        blind = "class Oddity\n{\n    internal Thing static (int x) { }\n}\n"
        facts, _stripped = _scan_sample(blind, "Oddity")
        self.assertEqual(facts["methods"], [])
        self.assertEqual(facts["skipped"], 1)

    def test_start_lines_are_the_real_source_lines(self):
        lines = SIZE_SAMPLE.splitlines()
        for name, method in self.methods.items():
            self.assertIn(name, lines[method["startLine"] - 1], name)

    def test_method_length_counts_header_to_closing_brace(self):
        self.assertEqual(self.methods["IsBig"]["lines"], 4)
        self.assertEqual(self.methods["Doubled"]["lines"], 1)

    def test_nested_type_members_belong_to_the_nested_type(self):
        self.assertNotIn("Inner", self.methods)
        self.assertEqual(self.facts["nested"], 1)
        nested, _stripped = _scan_sample(SIZE_SAMPLE, "Nested")
        self.assertEqual([m["name"] for m in nested["methods"]], ["Inner"])

    def test_statements_inside_a_property_body_are_not_members(self):
        # `return Doubled(instanceField);` and `if (instanceField == 0)` read
        # like declarations to the header pattern; neither may be counted.
        self.assertEqual(len(self.facts["methods"]), 10)

    def test_mutable_static_detection(self):
        fields = {field["name"]: field for field in self.facts["fields"]}
        self.assertEqual(
            sorted(fields),
            ["Armed", "Cache", "Cap", "Changed", "Fixed", "Label", "Limit", "Spans", "Steps",
             "counter", "instance", "instanceField"],
        )
        self.assertTrue(fields["counter"]["mutableStatic"])
        self.assertFalse(fields["Cap"]["mutableStatic"])
        self.assertFalse(fields["Limit"]["mutableStatic"])
        self.assertFalse(fields["instanceField"]["mutableStatic"])

    def test_an_expression_bodied_property_is_not_a_field(self):
        # `internal static SampleThing Instance => instance;` is a forward, not
        # state; counting its `=` made every such property read as a
        # reassignable static.
        self.assertNotIn("Instance", {field["name"] for field in self.facts["fields"]})

    def test_a_static_auto_property_with_a_setter_is_reassignable_state(self):
        fields = {field["name"]: field for field in self.facts["fields"]}
        self.assertTrue(fields["Armed"]["mutableStatic"])
        self.assertEqual(fields["Armed"]["kind"], "autoProperty")
        # Get-only has no setter to reassign through, so it is left out.
        self.assertNotIn("Seen", fields)

    def test_a_static_event_is_reassignable_state(self):
        fields = {field["name"]: field for field in self.facts["fields"]}
        self.assertTrue(fields["Changed"]["mutableStatic"])

    def test_readonly_collection_statics_are_counted_as_static_state(self):
        fields = {field["name"]: field for field in self.facts["fields"]}
        # Fixed handle, mutable contents. `Spans` also proves a tuple inside
        # the generic arguments does not hide the field from the scan.
        for name in ["Cache", "Spans", "Steps"]:
            self.assertTrue(fields[name]["readonlyCollectionStatic"], name)
            self.assertFalse(fields[name]["mutableStatic"], name)
        for name in ["Cap", "Label", "Fixed", "counter", "instanceField"]:
            self.assertFalse(fields[name]["readonlyCollectionStatic"], name)

    def test_coroutine_flag(self):
        self.assertTrue(self.methods["Run"]["coroutine"])
        self.assertFalse(self.methods["IsBig"]["coroutine"])

    def test_a_qualified_or_generic_enumerator_is_still_a_coroutine(self):
        self.assertTrue(self.methods["Walk"]["coroutine"])
        self.assertTrue(archview.is_enumerator_return("System.Collections.IEnumerator"))
        self.assertTrue(archview.is_enumerator_return("IEnumerator<int>"))
        self.assertTrue(archview.is_enumerator_return("System.Collections.Generic.IEnumerator<T>"))
        self.assertFalse(archview.is_enumerator_return("IEnumerable"))
        self.assertFalse(archview.is_enumerator_return("int"))

    def test_purity_estimate_rejects_live_types_and_shared_statics(self):
        merged = archview.merge_type_size(
            [{"file": "One/A.cs", "facts": self.facts}],
            lambda _file, start, end: self.stripped[start:end],
        )
        self.assertEqual(merged["mutableStaticNames"], ["Armed", "Changed", "counter", "instance"])
        self.assertEqual(merged["readonlyCollectionStaticNames"], ["Cache", "Spans", "Steps"])
        self.assertEqual(merged["mutableStatics"], 4)
        self.assertEqual(merged["readonlyCollectionStatics"], 3)
        # IsBig, Doubled, TryPick and Measure are static and name no shared
        # state; Bumped reads `counter`, Cached reads the shared `Cache`;
        # Touch is not static; Run and Walk are coroutines.
        self.assertEqual(merged["pureStaticMethods"], 4)
        self.assertEqual(merged["coroutines"], 2)


class PurityEstimateTests(unittest.TestCase):
    def test_a_live_ksp_identifier_is_impure(self):
        for body in [
            "{ return ResearchAndDevelopment.Instance != null; }",
            "{ File.WriteAllText(path, text); }",
            "{ var r = Resources.Load(name); }",
            "{ return part.vessel != null && Part.Count > 0; }",
            "{ return CelestialBody.Count; }",
        ]:
            self.assertFalse(archview.method_is_pure_candidate(body, []), body)

    def test_a_singleton_access_is_impure_whatever_the_type(self):
        self.assertFalse(archview.method_is_pure_candidate("{ return Whatever.Instance.X; }", []))
        self.assertFalse(archview.method_is_pure_candidate("{ return Widget.fetch.Y; }", []))
        self.assertTrue(archview.method_is_pure_candidate("{ return instanceCount; }", []))

    def test_reaching_another_type_that_holds_static_state_is_impure(self):
        body = "{ return RecordingStore.CommittedRecordings.Count; }"
        self.assertFalse(
            archview.method_is_pure_candidate(body, [], {"RecordingStore"}, "Other")
        )
        # The same call into a type with no static state stays pure.
        self.assertTrue(archview.method_is_pure_candidate(body, [], {"SomethingElse"}, "Other"))

    def test_a_types_own_name_does_not_disqualify_it(self):
        body = "{ return Thing.Parse(text); }"
        self.assertTrue(archview.method_is_pure_candidate(body, [], {"Thing"}, "Thing"))

    def test_logging_is_exempt(self):
        body = "{ ParsekLog.Verbose(\"[Size] x\"); return 1; }"
        self.assertTrue(
            archview.method_is_pure_candidate(body, [], {"ParsekLog", "RecordingStore"}, "Thing")
        )


class MutableCollectionTypeTests(unittest.TestCase):
    def test_collections_arrays_and_builders_count(self):
        for text in [
            "Dictionary<string, int>",
            "HashSet<uint>",
            "List<Recording>",
            "ConcurrentDictionary<int, string>",
            "SortedSet<int>",
            "Queue<string>",
            "Stack<int>",
            "StringBuilder",
            "int[]",
            "Vector3[,]",
            "Dictionary<int, (double a, double b)>",
        ]:
            self.assertTrue(archview.is_mutable_collection_type(text), text)

    def test_scalars_and_read_only_handles_do_not(self):
        for text in [
            "int",
            "string",
            "double",
            "CultureInfo",
            "IReadOnlyList<int>",
            "ReadOnlyCollection<string>",
            "ImmutableArray<int>",
            "FrozenDictionary<int, int>",
            "GhostState",
        ]:
            self.assertFalse(archview.is_mutable_collection_type(text), text)

    def test_a_header_the_scan_cannot_follow_is_skipped_not_guessed(self):
        source = "class Broken\n{\n    public void Cut(int a) % { }\n}\n"
        facts, _stripped = _scan_sample(source, "Broken")
        self.assertEqual(facts["methods"], [])
        self.assertEqual(facts["skipped"], 1)

    def test_member_body_kinds(self):
        self.assertEqual(archview._member_body(" { }", 0, 4)[0], "block")
        self.assertEqual(archview._member_body(" => 1;", 0, 6)[0], "expression")
        self.assertEqual(archview._member_body(";", 0, 1)[0], "none")
        self.assertEqual(archview._member_body(" % {", 0, 4)[0], "skip")

    def test_bodyless_declarations_are_counted_apart_from_methods(self):
        # An interface or abstract declaration has no body to extract from, so
        # it is not a method here; it is not a scan failure either.
        source = "interface IShape\n{\n    bool Fits(int size);\n    void Draw();\n}\n"
        facts, _stripped = _scan_sample(source, "IShape")
        self.assertEqual(facts["methods"], [])
        self.assertEqual(facts["bodyless"], 2)
        self.assertEqual(facts["skipped"], 0)


class MergeTypeSizeTests(unittest.TestCase):
    def test_partial_parts_merge_into_one_type(self):
        big = "public partial class BigThing\n{\n%s\n}\n" % "\n".join(
            "    private static int Field%d;" % index for index in range(30)
        )
        small = (
            "public partial class BigThing\n{\n    internal static bool Ok()\n    {\n"
            "        return true;\n    }\n}\n"
        )
        big_facts, big_text = _scan_sample(big, "BigThing")
        small_facts, small_text = _scan_sample(small, "BigThing")
        texts = {"Big.cs": big_text, "Small.cs": small_text}
        merged = archview.merge_type_size(
            [
                {"file": "Big.cs", "facts": big_facts},
                {"file": "Small.cs", "facts": small_facts},
            ],
            lambda name, start, end: texts[name][start:end],
        )
        self.assertEqual(merged["fields"], 30)
        self.assertEqual(merged["mutableStatics"], 30)
        self.assertEqual(merged["methods"], 1)
        self.assertEqual([row["file"] for row in merged["files"]], ["Big.cs", "Small.cs"])
        self.assertEqual(merged["lines"], sum(row["lines"] for row in merged["files"]))


def _size_entry(**overrides):
    entry = {
        "name": "Thing",
        "module": "Recording",
        "file": "One/Thing.cs",
        "files": [{"file": "One/Thing.cs", "lines": 400}],
        "lines": 400,
        "methods": 20,
        "longMethods": 0,
        "topMethods": [],
        "coroutines": 0,
        "fields": 4,
        "mutableStatics": 0,
        "readonlyCollectionStatics": 0,
        "nestedTypes": 0,
        "topLevelTypesInFile": 1,
        "primaryTypeOfItsFile": True,
        "enclosing": None,
        "partial": False,
        "pureStaticMethods": 0,
        "pureStaticLines": 0,
        "skippedMembers": 0,
        "hotspotRank": None,
        "fileCommits": 0,
        "fanIn": 3,
    }
    entry.update(overrides)
    return entry


class SizeRuleTests(unittest.TestCase):
    @staticmethod
    def _rules(entry, runtime_coupled=("Ghost",)):
        return {
            row["rule"]: row["text"]
            for row in archview.size_recommendations(entry, runtime_coupled)
        }

    def test_no_rule_fires_on_a_small_quiet_type(self):
        self.assertEqual(self._rules(_size_entry()), {})

    def test_s1_fires_on_long_methods_and_names_the_coroutines(self):
        entry = _size_entry(
            longMethods=2,
            coroutines=3,
            topMethods=[
                {"name": "Huge", "file": "One/Thing.cs", "startLine": 12, "lines": 300},
                {"name": "Small", "file": "One/Thing.cs", "startLine": 400, "lines": 10},
            ],
        )
        rules = self._rules(entry)
        self.assertIn("S1", rules)
        self.assertIn("Huge 300 lines at One/Thing.cs:12", rules["S1"])
        self.assertNotIn("Small", rules["S1"])
        self.assertIn("3 IEnumerator", rules["S1"])
        self.assertNotIn("S1", self._rules(_size_entry(longMethods=0)))

    def test_s2_needs_a_big_pool_and_a_big_share(self):
        lines = 4000
        share = int(lines * archview.PURE_POOL_SHARE) + 10
        self.assertIn(
            "S2",
            self._rules(
                _size_entry(
                    lines=lines,
                    pureStaticMethods=archview.PURE_POOL_METHODS,
                    pureStaticLines=share,
                )
            ),
        )
        self.assertIn(
            "S2",
            self._rules(
                _size_entry(
                    lines=lines,
                    pureStaticMethods=1,
                    pureStaticLines=max(archview.PURE_POOL_LINES, share),
                )
            ),
        )
        # A big pool that is a small share of a huge type does not fire: that
        # was the shape that made S2 hit 25 of the top 25 types.
        self.assertNotIn(
            "S2",
            self._rules(
                _size_entry(
                    lines=30000,
                    pureStaticMethods=300,
                    pureStaticLines=6000,
                )
            ),
        )
        self.assertNotIn(
            "S2",
            self._rules(
                _size_entry(
                    lines=lines,
                    pureStaticMethods=archview.PURE_POOL_METHODS - 1,
                    pureStaticLines=archview.PURE_POOL_LINES - 1,
                )
            ),
        )

    def test_s3_fires_on_the_largest_file_and_cites_it(self):
        entry = _size_entry(
            lines=archview.GIANT_TYPE_LINES + 2000,
            files=[
                {"file": "One/Thing.cs", "lines": archview.GIANT_TYPE_LINES},
                {"file": "One/Thing.Extra.cs", "lines": 2000},
            ],
        )
        text = self._rules(entry)["S3"]
        self.assertIn("One/Thing.cs holds", text)
        self.assertIn("across 2 file(s)", text)

    def test_s3_does_not_fire_on_a_type_already_split_into_ordinary_files(self):
        # Six 1,000-line partial files: the total clears the giant threshold,
        # but the rule asks for a split that has already happened.
        entry = _size_entry(
            lines=6000,
            files=[{"file": "One/Thing.%d.cs" % index, "lines": 1000} for index in range(6)],
        )
        self.assertNotIn("S3", self._rules(entry))

    def test_s4_fires_on_the_sum_of_both_static_kinds(self):
        half = archview.MUTABLE_STATIC_FLOOR // 2
        entry = _size_entry(
            mutableStatics=half,
            readonlyCollectionStatics=archview.MUTABLE_STATIC_FLOOR - half,
        )
        text = self._rules(entry)["S4"]
        self.assertIn("%d reassignable" % half, text)
        self.assertIn("%d readonly collections" % (archview.MUTABLE_STATIC_FLOOR - half), text)
        self.assertIn(
            "S4", self._rules(_size_entry(readonlyCollectionStatics=archview.MUTABLE_STATIC_FLOOR))
        )
        self.assertNotIn(
            "S4",
            self._rules(
                _size_entry(mutableStatics=half, readonlyCollectionStatics=half - 1)
            ),
        )

    def test_s5_gives_sibling_advice_only_to_the_row_that_owns_the_file(self):
        crowded = dict(topLevelTypesInFile=archview.SIBLING_TYPE_FLOOR + 5)
        # A nested type has no siblings of its own to move.
        self.assertNotIn(
            "S5", self._rules(_size_entry(enclosing="Outer", **crowded))
        )
        # Neither does a small top-level type sharing a file it does not own;
        # otherwise all 17 types in one file each get the same advice.
        self.assertNotIn(
            "S5", self._rules(_size_entry(primaryTypeOfItsFile=False, **crowded))
        )
        self.assertIn("S5", self._rules(_size_entry(**crowded)))

    def test_s5_sends_nested_types_to_a_partial_file_and_siblings_to_their_own(self):
        nested = self._rules(
            _size_entry(nestedTypes=archview.NESTED_TYPE_FLOOR, partial=True)
        )["S5"]
        self.assertIn("partial file of Thing itself (it is partial today)", nested)
        self.assertNotIn("their own files", nested)
        not_partial = self._rules(_size_entry(nestedTypes=archview.NESTED_TYPE_FLOOR))["S5"]
        self.assertIn("it is not partial today", not_partial)
        siblings = self._rules(
            _size_entry(topLevelTypesInFile=archview.SIBLING_TYPE_FLOOR)
        )["S5"]
        self.assertIn("sibling top-level type(s) in One/Thing.cs move to their own files", siblings)
        self.assertNotIn(
            "S5",
            self._rules(
                _size_entry(
                    nestedTypes=archview.NESTED_TYPE_FLOOR - 1,
                    topLevelTypesInFile=archview.SIBLING_TYPE_FLOOR - 1,
                )
            ),
        )

    def test_s6_fires_only_for_a_runtime_coupled_module(self):
        self.assertIn("S6", self._rules(_size_entry(module="Ghost")))
        self.assertNotIn("S6", self._rules(_size_entry(module="Recording")))

    def test_s7_fires_inside_the_hotspot_window(self):
        self.assertIn("S7", self._rules(_size_entry(hotspotRank=archview.HOTSPOT_PRIORITY_RANK)))
        self.assertNotIn(
            "S7", self._rules(_size_entry(hotspotRank=archview.HOTSPOT_PRIORITY_RANK + 1))
        )


class SizeTierTests(unittest.TestCase):
    def test_small_quiet_type_is_a_watch(self):
        self.assertEqual(archview.size_tier(_size_entry(lines=100)), ("watch", 0))

    def test_large_file_alone_is_one_point(self):
        self.assertEqual(
            archview.size_tier(_size_entry(lines=archview.LARGE_FILE_LINES)), ("watch", 1)
        )

    def test_giant_plus_long_methods_reaches_tier_one(self):
        entry = _size_entry(lines=archview.GIANT_TYPE_LINES, longMethods=8)
        self.assertEqual(archview.size_tier(entry), ("Tier 1", 4))

    def test_each_axis_contributes_once(self):
        entry = _size_entry(
            lines=archview.GIANT_TYPE_LINES,
            longMethods=3,
            mutableStatics=archview.MUTABLE_STATIC_FLOOR,
            hotspotRank=1,
        )
        self.assertEqual(archview.size_tier(entry), ("Tier 1", 5))
        self.assertEqual(
            archview.size_tier(_size_entry(lines=archview.LARGE_FILE_LINES, longMethods=3)),
            ("Tier 2", 2),
        )

    def test_the_static_point_reads_both_kinds_together(self):
        half = archview.MUTABLE_STATIC_FLOOR // 2
        entry = _size_entry(
            lines=100,
            mutableStatics=half,
            readonlyCollectionStatics=archview.MUTABLE_STATIC_FLOOR - half,
        )
        self.assertEqual(archview.size_tier(entry), ("watch", 1))

    def test_size_points_follow_the_total_not_the_largest_file(self):
        # The same 6,000 lines spread over six files: still a big type (2
        # points), even though S3 does not fire on it.
        spread = _size_entry(
            lines=6000,
            files=[{"file": "One/Thing.%d.cs" % index, "lines": 1000} for index in range(6)],
        )
        self.assertEqual(archview.size_tier(spread), ("Tier 2", 2))
        self.assertNotIn(
            "S3", [row["rule"] for row in archview.size_recommendations(spread)]
        )


class GrowthParseTests(unittest.TestCase):
    def test_no_git_output_is_an_empty_table(self):
        self.assertEqual(archview.parse_growth(""), {"files": {}, "commits": 0, "skipped": 0})

    def test_added_minus_deleted_per_file(self):
        text = (
            "COMMIT\taaa\n"
            "10\t2\tSource/Parsek/One.cs\n"
            "5\t0\tSource/Parsek/Two.cs\n"
            "COMMIT\tbbb\n"
            "1\t7\tSource/Parsek/One.cs\n"
        )
        parsed = archview.parse_growth(text)
        # One.cs: +10-2 then +1-7, so the net over the window is 2, not 11.
        self.assertEqual(parsed["files"], {"One.cs": 2, "Two.cs": 5})
        self.assertEqual(parsed["commits"], 2)

    def test_binary_rename_and_foreign_rows_are_ignored(self):
        text = (
            "COMMIT\taaa\n"
            "-\t-\tSource/Parsek/Art.png\n"
            "4\t1\tSource/Parsek/{Old => New}/Thing.cs\n"
            "3\t0\tdocs/dev/notes.md\n"
            "2\t0\tSource/Parsek/bin/Generated.cs\n"
            "6\t1\tSource/Parsek/Real.cs\n"
        )
        self.assertEqual(archview.parse_growth(text)["files"], {"Real.cs": 5})

    def test_a_sweep_commit_is_skipped(self):
        rows = "".join(
            "1\t0\tSource/Parsek/File%d.cs\n" % index
            for index in range(archview.HISTORY_SWEEP_LIMIT + 1)
        )
        parsed = archview.parse_growth("COMMIT\taaa\n" + rows)
        self.assertEqual(parsed["files"], {})
        self.assertEqual(parsed["skipped"], 1)
        self.assertEqual(parsed["commits"], 0)


class PartialFileAttributionTests(unittest.TestCase):
    """The primary file of a partial type, and the hotspot join that reads it."""

    @staticmethod
    def _write(root, rel, text):
        path = root / rel
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def _partial_model(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            # The SMALL part sorts first, so a first-seen rule attributes the
            # type to it and the churn join then reads the wrong file.
            self._write(root, "One/Aside.cs", "public partial class BigThing\n{\n    int a;\n}\n")
            self._write(
                root,
                "One/Main.cs",
                "public partial class BigThing\n{\n%s\n}\n"
                % "\n".join("    int f%d;" % index for index in range(30)),
            )
            return archview.build_model(root, [{"name": "One", "folder": "One"}], set())

    def test_two_nested_types_sharing_a_name_are_two_size_rows(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            self._write(
                root,
                "One/AlphaOwner.cs",
                "public class AlphaOwner\n{\n    internal class Handlers\n    {\n"
                "        internal static void Go() { }\n    }\n}\n",
            )
            self._write(
                root,
                "One/BetaOwner.cs",
                "public class BetaOwner\n{\n    internal class Handlers\n    {\n"
                "        internal static void Stop() { }\n        internal static void Wait() { }\n"
                "    }\n}\n",
            )
            model = archview.build_model(root, [{"name": "One", "folder": "One"}], set())
        rows = {row["name"]: row for row in model["sizes"]["types"]}
        # `Handlers` is declared twice and is not partial: one row each, keyed
        # by the enclosing type, instead of one row with both bodies in it.
        self.assertIn("AlphaOwner.Handlers", rows)
        self.assertIn("BetaOwner.Handlers", rows)
        self.assertEqual(rows["AlphaOwner.Handlers"]["methods"], 1)
        self.assertEqual(rows["BetaOwner.Handlers"]["methods"], 2)
        self.assertEqual(rows["AlphaOwner.Handlers"]["typeName"], "Handlers")

    def test_a_partial_type_still_merges_across_files(self):
        model = self._partial_model()
        rows = {row["name"]: row for row in model["sizes"]["types"]}
        self.assertEqual(len(rows["BigThing"]["files"]), 2)

    def test_primary_file_is_the_one_holding_the_most_body_lines(self):
        model = self._partial_model()
        entry = {row["name"]: row for row in model["types"]}["BigThing"]
        self.assertEqual(entry["file"], "One/Main.cs")
        self.assertEqual(entry["files"], ["One/Main.cs", "One/Aside.cs"])

    def test_hotspot_counts_the_union_of_the_commits_touching_any_part(self):
        model = self._partial_model()
        commits = [
            {"sha": "a", "date": "2026-01-01", "files": ["One/Main.cs"]},
            {"sha": "b", "date": "2026-01-02", "files": ["One/Main.cs", "One/Aside.cs"]},
            {"sha": "c", "date": "2026-01-03", "files": ["One/Aside.cs"]},
        ]
        metrics = archview.history_metrics(commits, model, [{"name": "One", "folder": "One"}])
        hotspot = {row["name"]: row for row in metrics["hotspots"]}["BigThing"]
        # Three commits touched the type; commit b touched two parts and must
        # not count twice (a sum would say 4, the primary file alone 2).
        self.assertEqual(hotspot["fileCommits"], 3)
        self.assertEqual(hotspot["file"], "One/Main.cs")
        self.assertEqual(sorted(hotspot["files"]), ["One/Aside.cs", "One/Main.cs"])


def _size_model():
    return {
        "types": [
            {
                "name": "Thing",
                "module": "Ghost",
                "file": "One/Thing.cs",
                "role": "static",
                "level": 2,
                "knot": 1,
                "fanIn": 9,
            }
        ],
        "sizes": {
            "files": [
                {
                    "file": "One/Thing.cs",
                    "module": "Ghost",
                    "lines": 6000,
                    "declaredTypes": 2,
                    "topLevelTypes": 1,
                    "types": ["Thing"],
                }
            ],
            "types": [
                {
                    "name": "Thing",
                    "module": "Ghost",
                    "file": "One/Thing.cs",
                    "files": [{"file": "One/Thing.cs", "lines": 5900}],
                    "lines": 5900,
                    "methods": 40,
                    "longMethods": 4,
                    "topMethods": [
                        {"name": "Big", "file": "One/Thing.cs", "startLine": 10, "lines": 200}
                    ],
                    "coroutines": 0,
                    "fields": 20,
                    "mutableStatics": 8,
                    "mutableStaticNames": ["one"],
                    "readonlyCollectionStatics": 4,
                    "readonlyCollectionStaticNames": ["cache"],
                    "nestedTypes": 1,
                    "topLevelTypesInFile": 1,
                    "pureStaticMethods": 2,
                    "pureStaticLines": 30,
                    "skippedMembers": 0,
                }
            ],
        },
    }


class SizeReportTests(unittest.TestCase):
    def test_history_and_growth_join_onto_the_rows(self):
        history = {
            "since": "2025-03-01",
            "files": [{"file": "One/Thing.cs", "commits": 42, "churnRank": 3}],
            "hotspots": [{"name": "Thing", "fileCommits": 42, "fanIn": 9, "hotspot": 378}],
            "filePairs": [
                {
                    "a": "One/Thing.cs",
                    "b": "Two/Other.cs",
                    "count": 9,
                    "moduleA": "Ghost",
                    "moduleB": "UI",
                }
            ],
        }
        growth = {"files": {"One/Thing.cs": 1234}, "commits": 7, "skipped": 0}
        payload = archview.size_report(_size_model(), history, growth, {"runtimeCoupled": ["Ghost"]})
        row = payload["types"][0]
        self.assertEqual(row["churnRank"], 3)
        self.assertEqual(row["hotspotRank"], 1)
        self.assertEqual(row["netLinesAdded"], 1234)
        self.assertEqual(row["coChangePartners"], [{"file": "Two/Other.cs", "count": 9}])
        self.assertEqual(row["tier"], "Tier 1")
        self.assertEqual(
            sorted(item["rule"] for item in row["recommendations"]),
            ["S1", "S3", "S4", "S6", "S7"],
        )
        # S4 fired on 8 reassignable plus 4 readonly collections.
        self.assertEqual(row["mutableStatics"], 8)
        self.assertEqual(row["readonlyCollectionStatics"], 4)
        self.assertNotIn("mutableStaticNames", row)
        self.assertNotIn("readonlyCollectionStaticNames", row)
        self.assertEqual(payload["files"][0]["netLinesAdded"], 1234)
        self.assertTrue(payload["growth"]["available"])

    def test_missing_history_and_growth_leave_null_columns(self):
        payload = archview.size_report(_size_model())
        row = payload["types"][0]
        self.assertIsNone(row["churnRank"])
        self.assertIsNone(row["hotspotRank"])
        self.assertIsNone(row["netLinesAdded"])
        self.assertEqual(row["coChangePartners"], [])
        self.assertFalse(payload["growth"]["available"])
        self.assertNotIn("S7", [item["rule"] for item in row["recommendations"]])

    def test_check_section_prints_the_tables_and_the_rules(self):
        payload = archview.size_report(_size_model(), None, None, {"runtimeCoupled": ["Ghost"]})
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.print_size_section(payload)
        text = captured.getvalue()
        self.assertIn("SIZE (text-scan approximation", text)
        self.assertIn("One/Thing.cs", text)
        self.assertIn("S3", text)
        self.assertIn("no git history", text)

    def test_recommendation_lines_are_wrapped_for_a_terminal(self):
        payload = archview.size_report(_size_model(), None, None, {"runtimeCoupled": ["Ghost"]})
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.print_size_section(payload)
        body = captured.getvalue().splitlines()
        rules = body[body.index("  Recommendations (candidates and evidence, never a verdict):"):]
        self.assertTrue(any(line.strip().startswith("S1") for line in rules))
        for line in rules:
            self.assertLessEqual(len(line), archview.SIZE_CHECK_WIDTH, line)
        # A wrapped rule keeps its continuation indented under the rule text.
        continuations = [line for line in rules if line.startswith("         ") and line.strip()]
        self.assertTrue(continuations)

    def test_empty_size_data_says_so(self):
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.print_size_section(None)
        self.assertIn("no size data", captured.getvalue())

    def test_atlas_renders_the_size_section(self):
        payload = archview.size_report(_size_model(), None, None, {"runtimeCoupled": ["Ghost"]})
        text = archview._atlas_sizes(payload)
        self.assertIn("Largest files", text)
        self.assertIn("Thing", text)
        self.assertIn("S3", text)
        self.assertIn("No size data", archview._atlas_sizes(None))


class SizeSettingsTests(unittest.TestCase):
    def test_the_committed_map_names_the_runtime_coupled_modules(self):
        settings = archview.load_size_settings(archview.DEFAULT_MODULES)
        self.assertIn("Ghost", settings["runtimeCoupled"])
        self.assertIn("UI", settings["runtimeCoupled"])

    def test_a_map_without_a_size_table_falls_back_to_the_defaults(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = pathlib.Path(tmp) / "modules.toml"
            path.write_text('[[module]]\nname = "One"\nfolder = "One"\n', encoding="utf-8")
            settings = archview.load_size_settings(path)
        self.assertEqual(settings["runtimeCoupled"], sorted(archview.DEFAULT_RUNTIME_COUPLED))

    def test_a_missing_file_falls_back_to_the_defaults(self):
        settings = archview.load_size_settings(pathlib.Path("no-such-modules.toml"))
        self.assertEqual(settings["runtimeCoupled"], sorted(archview.DEFAULT_RUNTIME_COUPLED))


def _small_model():
    return {
        "modules": [
            {"name": "A", "files": 1, "fanIn": 1, "fanOut": 1, "instability": 0.5, "tooling": False},
            {"name": "B", "files": 1, "fanIn": 1, "fanOut": 1, "instability": 0.5, "tooling": False},
        ],
        "edges": [
            {
                "from": "A",
                "to": "B",
                "weight": 3,
                "cyclic": False,
                "upward": False,
                "files": ["A/FileA.cs"],
                "types": ["TypeB"],
            },
            {
                "from": "B",
                "to": "A",
                "weight": 2,
                "cyclic": False,
                "upward": True,
                "files": ["B/FileB.cs"],
                "types": ["TypeA"],
            },
        ],
        "unclassified": [],
    }


class CheckerOutputTests(unittest.TestCase):
    @staticmethod
    def _last_line(text):
        return [line for line in text.splitlines() if line.strip()][-1]

    def test_violation_reported_with_files_and_marker_last(self):
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(_small_model(), ["A -> B"], [])
        text = captured.getvalue()
        self.assertIn("VIOLATION A -> B: weight=3", text)
        self.assertIn("referenced types: TypeB", text)
        self.assertIn("A/FileA.cs", text)
        self.assertNotIn("not in [allowed]", text)
        self.assertEqual(self._last_line(text), "ARCH-CHECK report-only")

    def test_declared_layer_section_beside_the_upward_list(self):
        model = dict(
            _small_model(),
            types=[
                {"name": "TypeA", "module": "A", "referencesTo": ["TypeB"], "fanIn": 1, "role": "service",
                 "level": 0},
                {"name": "TypeB", "module": "B", "referencesTo": ["TypeA"], "fanIn": 1, "role": "service",
                 "level": 0},
            ],
            typeLevels={"max": 0, "histogram": {0: 2}},
            knots=[],
        )
        table = {"order": ["low", "high"], "modules": {"low": ["A"], "high": ["B"]}}
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(model, [], [], layers=table)
        text = captured.getvalue()
        self.assertIn("Upward edges by MEASURED instability", text)
        self.assertIn("Backward edges by DECLARED layer", text)
        self.assertIn("A -> B (low -> high): type pairs=1 weight=3; TypeA -> TypeB", text)
        self.assertLess(text.index("MEASURED instability"), text.index("DECLARED layer"))
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(model, [], [], layers={"order": ["low"], "modules": {"low": ["A"]}})
        self.assertIn("LAYER B has no layer", captured.getvalue())
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(model, [], [])
        self.assertIn("no [layers] declaration", captured.getvalue())
        self.assertEqual(self._last_line(captured.getvalue()), "ARCH-CHECK report-only")

    def test_allowlist_section_only_when_nonempty(self):
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(_small_model(), [], ["A -> B"])
        text = captured.getvalue()
        self.assertIn("not in [allowed]", text)
        self.assertIn("B -> A: weight=2", text)
        self.assertNotIn("A -> B: weight=3", text)

    def test_bad_policy_specs_are_warned_not_raised(self):
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(_small_model(), ["NoArrow"], ["Also Bad"])
        text = captured.getvalue()
        self.assertIn("WARN bad [forbidden] edge spec", text)
        self.assertIn("WARN bad [allowed] edge spec", text)
        self.assertEqual(self._last_line(text), "ARCH-CHECK report-only")

    def test_main_check_exits_zero_on_bad_edge_spec(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            (root / "src").mkdir()
            (root / "src" / "Thing.cs").write_text("class Thing {}", encoding="utf-8")
            modules = root / "modules.toml"
            modules.write_text(
                '[[module]]\nname = "Core"\nprefix = ".*"\n\n'
                '[forbidden]\nedges = ["NoArrowHere"]\n',
                encoding="utf-8",
            )
            captured = io.StringIO()
            with contextlib.redirect_stdout(captured), contextlib.redirect_stderr(io.StringIO()):
                rc = archview.main(
                    [
                        "--source",
                        str(root / "src"),
                        "--out",
                        str(root / "out"),
                        "--modules",
                        str(modules),
                        "--check",
                    ]
                )
        self.assertEqual(rc, 0)
        self.assertEqual(self._last_line(captured.getvalue()), "ARCH-CHECK report-only")

    def test_main_check_exits_zero_on_missing_modules_file(self):
        with tempfile.TemporaryDirectory() as tmp:
            captured = io.StringIO()
            with contextlib.redirect_stdout(captured), contextlib.redirect_stderr(io.StringIO()):
                rc = archview.main(
                    [
                        "--modules",
                        str(pathlib.Path(tmp) / "missing.toml"),
                        "--out",
                        str(pathlib.Path(tmp) / "out"),
                        "--check",
                    ]
                )
        self.assertEqual(rc, 0)
        self.assertEqual(self._last_line(captured.getvalue()), "ARCH-CHECK report-only")

    def test_atlas_section_reports_prose_staleness(self):
        model = {
            "modules": [
                {"name": "Alpha", "files": 1, "fanIn": 0, "fanOut": 0, "instability": 0.5,
                 "tooling": False}
            ],
            "edges": [],
            "types": [],
            "typeLevels": {"max": 0, "histogram": {}},
            "knots": [],
        }
        prose = {
            "modules": {},
            "glossary": {"GoneThing": {"meaning": "x"}},
            "upward_readings": [{"edge": "Gone -> Type", "reading": "x"}],
            "reading_order": [{"title": "t", "types": ["NopeThing"], "text": "x"}],
        }
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(model, [], [], prose)
        text = captured.getvalue()
        self.assertIn("ATLAS (prose against the live model)", text)
        self.assertIn("production modules without a summary (1): Alpha", text)
        self.assertIn("glossary entries naming a missing type (1): GoneThing", text)
        self.assertIn("upward readings whose edge no longer exists (1): Gone -> Type", text)
        self.assertIn("reading-order types not in the model (1): NopeThing", text)
        self.assertIn("glossary entries outside the live top 18: none.", text)
        self.assertIn("opportunity types not in the model: none.", text)
        self.assertIn("main findings: no [findings] reviewed date.", text)
        self.assertLess(text.index("ATLAS"), text.index("Forbidden edges"))

    def test_atlas_section_reports_findings_age_and_opportunity_types(self):
        model = {
            "modules": [
                {"name": "Alpha", "files": 1, "fanIn": 0, "fanOut": 0, "instability": 0.5,
                 "tooling": False}
            ],
            "edges": [],
            "types": [],
            "typeLevels": {"max": 0, "histogram": {}},
            "knots": [],
        }
        old = (datetime.date.today() - datetime.timedelta(days=45)).isoformat()
        fresh = (datetime.date.today() - datetime.timedelta(days=3)).isoformat()
        prose = {
            "modules": {"Alpha": {"summary": "x"}},
            "findings": {"reviewed": old, "items": [{"title": "t", "body": "b"}]},
            "opportunities": [{"rank": 1, "item": "x", "types": ["GoneThing"]}],
        }
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(model, [], [], prose)
        text = captured.getvalue()
        self.assertIn("opportunity types not in the model (1): GoneThing", text)
        self.assertIn("main findings reviewed %s (45 days ago)." % old, text)
        self.assertIn("main findings older than 30 days", text)
        self.assertEqual(self._last_line(text), "ARCH-CHECK report-only")

        prose["findings"]["reviewed"] = fresh
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(model, [], [], prose)
        text = captured.getvalue()
        self.assertIn("main findings reviewed %s (3 days ago)." % fresh, text)
        self.assertNotIn("older than 30 days", text)

        prose["findings"]["reviewed"] = "someday"
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(model, [], [], prose)
        self.assertIn("main findings: reviewed 'someday' is not a YYYY-MM-DD date.",
                      captured.getvalue())

    def test_atlas_section_reports_a_stale_glossary_entry(self):
        names = ["Type%02d" % index for index in range(1, 20)]
        model = {
            "modules": [
                {"name": "Alpha", "files": 1, "fanIn": 0, "fanOut": 0, "instability": 0.5,
                 "tooling": False}
            ],
            "edges": [],
            "types": [
                {"name": name, "module": "Alpha", "file": "Alpha/f.cs", "role": "service",
                 "level": 0, "knot": None, "sublevel": None, "fanIn": 100 - index, "fanOut": 0,
                 "referencesTo": [], "referencedBy": []}
                for index, name in enumerate(names)
            ],
            "typeLevels": {"max": 0, "histogram": {0: len(names)}},
            "knots": [],
        }
        prose = {"glossary": {"Type15": {"meaning": "x"}, "Type19": {"meaning": "x"}}}
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(model, [], [], prose)
        # Type15 is inside the top 18 and must not be flagged; Type19 is not.
        self.assertIn("glossary entries outside the live top 18 (1): Type19", captured.getvalue())

    @staticmethod
    def _two_module_model():
        return {
            "modules": [
                {"name": "Alpha", "files": 1, "fanIn": 0, "fanOut": 0, "instability": 0.5,
                 "tooling": False},
                {"name": "Beta", "files": 1, "fanIn": 0, "fanOut": 0, "instability": 0.5,
                 "tooling": False},
            ],
            "edges": [],
            "types": [],
            "typeLevels": {"max": 0, "histogram": {}},
            "knots": [],
        }

    @staticmethod
    def _small_history():
        return {
            "since": "2025-03-01",
            "commits": 10,
            "skippedSweeps": 1,
            "largestSweep": 42,
            "hotspots": [
                {"name": "HubThing", "module": "Alpha", "file": "Alpha/A.cs",
                 "fileCommits": 4, "fanIn": 9, "hotspot": 36}
            ],
            "modulePairs": [
                {"a": "Alpha", "b": "Beta", "both": 2, "either": 5, "jaccard": 0.4}
            ],
            "filePairs": [
                {"a": "Alpha/A.cs", "b": "Beta/B.cs", "moduleA": "Alpha",
                 "moduleB": "Beta", "count": 6}
            ],
            "modules": [],
        }

    def test_history_section_reports_the_window(self):
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(
                self._two_module_model(), ["Beta -> Alpha"], [], None, self._small_history()
            )
        text = captured.getvalue()
        self.assertIn("HISTORY (co-change over Source/Parsek):", text)
        self.assertIn(
            "10 commits since 2025-03-01 (1 sweeps skipped, largest 42 files).", text
        )
        self.assertIn("HubThing", text)
        self.assertIn("Alpha <-> Beta: both=2, either=5, jaccard=0.40", text)
        self.assertIn("Alpha/A.cs <-> Beta/B.cs: count=6 (Alpha, Beta)", text)
        self.assertIn("Beta -> Alpha: 2", text)
        self.assertLess(text.index("ATLAS"), text.index("HISTORY"))
        self.assertLess(text.index("HISTORY"), text.index("Forbidden edges"))
        self.assertEqual(self._last_line(text), "ARCH-CHECK report-only")

    def test_history_section_without_history(self):
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(self._two_module_model(), [], [])
        self.assertIn("no co-change history", captured.getvalue())

    def test_history_section_truncates_to_the_top_slices(self):
        def hotspot(index):
            return {"name": "Hub%02d" % index, "module": "Alpha", "file": "Alpha/A.cs",
                    "fileCommits": 1, "fanIn": 1, "hotspot": 1}

        def module_pair(index):
            return {"a": "Alpha", "b": "M%02d" % index, "both": 1, "either": 2, "jaccard": 0.5}

        def file_pair(index):
            return {"a": "Alpha/A%02d.cs" % index, "b": "Beta/B.cs", "moduleA": "Alpha",
                    "moduleB": "Beta", "count": 9}

        history = dict(self._small_history())
        history["hotspots"] = [hotspot(index) for index in range(20)]
        history["modulePairs"] = [module_pair(index) for index in range(12)]
        history["filePairs"] = [file_pair(index) for index in range(20)]
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(self._two_module_model(), [], [], None, history)
        text = captured.getvalue()
        self.assertIn("Hub14", text)
        self.assertNotIn("Hub15", text)
        self.assertIn("M09", text)
        self.assertNotIn("M10", text)
        self.assertIn("Alpha/A14.cs", text)
        self.assertNotIn("Alpha/A15.cs", text)

    def test_non_string_policy_specs_are_warned_not_raised(self):
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(_small_model(), [5], [5])
        text = captured.getvalue()
        self.assertIn("WARN bad [forbidden] edge spec", text)
        self.assertIn("WARN bad [allowed] edge spec", text)
        self.assertEqual(self._last_line(text), "ARCH-CHECK report-only")

    def test_main_warns_about_unclassified_files(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            (root / "src" / "Mystery").mkdir(parents=True)
            (root / "src" / "Mystery" / "X.cs").write_text("class X {}", encoding="utf-8")
            modules = root / "modules.toml"
            modules.write_text('[[module]]\nname = "Core"\nprefix = ".*"\n', encoding="utf-8")
            captured = io.StringIO()
            with contextlib.redirect_stdout(captured), contextlib.redirect_stderr(io.StringIO()):
                rc = archview.main(
                    [
                        "--source",
                        str(root / "src"),
                        "--out",
                        str(root / "out"),
                        "--modules",
                        str(modules),
                    ]
                )
        self.assertEqual(rc, 0)
        self.assertIn("WARN unclassified file: Mystery/X.cs", captured.getvalue())

    def test_type_sections_print_before_forbidden(self):
        def typed(name, role, level, fan_in):
            return {
                "name": name,
                "module": "Alpha",
                "file": "Alpha/A.cs",
                "kind": "class",
                "modifiers": [],
                "bases": [],
                "enclosing": None,
                "role": role,
                "level": level,
                "fanIn": fan_in,
                "fanOut": 0,
                "referencesTo": [],
                "referencedBy": [],
            }

        model = {
            "modules": [
                {"name": "Alpha", "files": 1, "fanIn": 0, "fanOut": 0, "instability": 0.0, "tooling": False}
            ],
            "edges": [],
            "unclassified": [],
            "types": [typed("HubThing", "static", 2, 7), typed("LeafThing", "data", 0, 1)],
            "typeLevels": {"max": 2, "histogram": {0: 1, 2: 1}},
        }
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(model, [], [])
        text = captured.getvalue()
        self.assertIn("HUB TYPES", text)
        self.assertIn("HubThing", text)
        self.assertIn("TYPE ROLES", text)
        self.assertIn("LEVEL PROFILE", text)
        self.assertIn("Overall max level: 2", text)
        self.assertLess(text.index("HUB TYPES"), text.index("Forbidden edges"))
        self.assertEqual(self._last_line(text), "ARCH-CHECK report-only")

    def test_knot_section_reports_sizes_hubs_and_cuts(self):
        def typed(name, refs):
            return {
                "name": name,
                "module": "Alpha",
                "file": "Alpha/A.cs",
                "kind": "class",
                "modifiers": [],
                "bases": [],
                "enclosing": None,
                "role": "service",
                "level": 1,
                "knot": 1,
                "sublevel": 0,
                "fanIn": 1,
                "fanOut": 1,
                "referencesTo": refs,
                "referencedBy": [],
            }

        model = {
            "modules": [
                {"name": "Alpha", "files": 1, "fanIn": 0, "fanOut": 0, "instability": 0.0, "tooling": False}
            ],
            "edges": [],
            "unclassified": [],
            "types": [typed("AlphaThing", ["BetaThing"]), typed("BetaThing", ["AlphaThing"])],
            "typeLevels": {"max": 1, "histogram": {1: 2}},
            "knots": [
                {
                    "index": 1,
                    "members": ["AlphaThing", "BetaThing"],
                    "size": 2,
                    "modules": {"Alpha": 2},
                    "cuts": [
                        {
                            "step": 1,
                            "sink": "AlphaThing",
                            "sizeBefore": 2,
                            "sizeAfter": 1,
                            "droppedReferences": ["BetaThing"],
                        }
                    ],
                }
            ],
        }
        captured = io.StringIO()
        with contextlib.redirect_stdout(captured):
            archview.run_check(model, [], [])
        text = captured.getvalue()
        self.assertIn("KNOTS", text)
        self.assertIn("size=2", text)
        self.assertIn("Alpha=2", text)
        self.assertIn("in-knot fan-in", text)
        self.assertIn("2 -> cut AlphaThing -> 1 (drops: BetaThing)", text)
        self.assertLess(text.index("KNOTS"), text.index("Forbidden edges"))
        self.assertEqual(self._last_line(text), "ARCH-CHECK report-only")


# The cut order the text residue replays (test_cut_sequence_halves_the_largest_knot):
# the greedy sequence on the refactor branch after wave 2 W3b (2026-11-07). The ratchet
# itself reads the semantic graph since W4a2 (semantic.SEMANTIC_CUT_ORDER); keep this
# list equal to archview.RATCHET_CUT_ORDER (test_semantic.CutOrderTests).
RATCHET_CUT_ORDER = [
    "GhostPlaybackLogic",
    "ParsekFlight",
    "Route",
    "ParsekScenario",
    "RecordingStore",
    "RecordingTree",
    "Mission",
    "GameStateRecorder",
    "EffectiveState",
    "ParsekUI",
    "RouteOrchestrator",
    "FlightRecorder",
]


@unittest.skipUnless(REAL_SOURCE.is_dir(), "Source/Parsek is not present")
class RealTreeSmokeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.model, cls.history, growth = real_tree()
        cls.by_name = {module["name"]: module for module in cls.model["modules"]}
        cls.types = {entry["name"]: entry for entry in cls.model["types"]}
        cls.has_history = cls.history["commits"] > 0
        cls.sizes = archview.size_report(
            cls.model, cls.history, growth, archview.load_size_settings(archview.DEFAULT_MODULES)
        )
        cls.size_types = {row["name"]: row for row in cls.sizes["types"]}

    def test_every_production_file_is_placed(self):
        # The placement contract, gated: a file no rule in modules.toml matches
        # is skipped from every figure, so a new root file without a rule makes
        # the map silently wrong. 50 such files accumulated unseen between
        # 2026-09-25 and 2026-11-01 while nothing ran this suite in CI.
        self.assertEqual(self.model["unclassified"], [])

    def test_no_source_file_sits_in_the_root_of_source_parsek(self):
        # The folder is the module: a .cs file in the root of Source/Parsek belongs to no
        # module folder, so it reds here by name (scripts/refactor/move_to_module_folders.py
        # --check reports the same list).
        root_files = archview.root_level_files(REAL_SOURCE)
        self.assertEqual(
            root_files,
            [],
            "move each file into its module's folder, Source/Parsek/<Module>/"
            " (the folder is the module; scripts/arch/modules.toml)",
        )

    def test_modules_toml_places_every_module_by_its_folder(self):
        # One folder rule per module, the folder named after the module, and no
        # prefix rule: a file's path is its module.
        rules, _tooling, _forbidden, _allowed = archview.load_rules(archview.DEFAULT_MODULES)
        self.assertEqual([r for r in rules if r.get("prefix") or r.get("folder") != r["name"]], [])
        self.assertEqual(len({r["name"] for r in rules}), len(rules))
        folders = sorted(p.name for p in REAL_SOURCE.iterdir()
                         if p.is_dir() and p.name not in archview.SKIP_DIR_NAMES)
        self.assertEqual(sorted(r["folder"] for r in rules), folders)

    def test_the_walk_sees_every_source_file(self):
        # A floor against a walk that silently stops descending: every module folder
        # holds files, and the model covers every .cs under Source/Parsek outside
        # bin / obj / Properties (1,249 at the 2026-11-14 folder move).
        on_disk = len(archview.iter_source_files(REAL_SOURCE))
        self.assertGreaterEqual(on_disk, 1200)
        self.assertEqual(sum(m["files"] for m in self.model["modules"]), on_disk)
        self.assertTrue(all(m["files"] > 0 for m in self.model["modules"]))

    def test_logio_is_a_pure_sink(self):
        self.assertIn("LogIO", self.by_name)
        self.assertLess(self.by_name["LogIO"]["instability"], 0.1)

    def test_logistics_reads_missions(self):
        edges = {(edge["from"], edge["to"]) for edge in self.model["edges"]}
        self.assertIn(("Logistics", "Missions"), edges)

    def test_every_source_file_is_classified(self):
        self.assertEqual(self.model["unclassified"], [])

    def test_atlas_carries_findings_opportunities_and_headline_tiles(self):
        prose = archview.load_prose(archview.DEFAULT_ATLAS)
        text = archview.render_atlas_html(
            self.model, prose, None, [], self.history, self.sizes
        )
        self.assertNotIn("@@", text)
        self.assertIn("<h2>Main findings</h2>", text)
        self.assertIn("<h2>Opportunities, ranked</h2>", text)
        self.assertEqual(text.count('<div class="tile">'), 6 if self.has_history else 4)
        self.assertEqual(archview.prose_findings(self.model, prose)["missingOpportunityTypes"], [])

    def test_parseklog_has_the_highest_fanin(self):
        top = max(self.model["types"], key=lambda entry: entry["fanIn"])
        self.assertEqual(top["name"], "ParsekLog")

    def test_recording_fanin_is_above_one_hundred(self):
        self.assertGreater(self.types["Recording"]["fanIn"], 100)

    def test_interface_count_is_between_twenty_and_eighty(self):
        # A smoke band against a classifier that stops recognising interfaces (or calls
        # everything one), not a ratchet: a seam that needs an interface adds one.
        count = sum(1 for entry in self.model["types"] if entry["role"] == "interface")
        self.assertGreaterEqual(count, 20)
        self.assertLessEqual(count, 80)

    def test_every_type_has_a_level_and_max_is_at_least_four(self):
        self.assertTrue(all(isinstance(entry["level"], int) for entry in self.model["types"]))
        self.assertGreaterEqual(self.model["typeLevels"]["max"], 4)

    def test_largest_knot_is_large_and_spans_modules(self):
        # The intent, not a snapshot: the kernel is ONE large cycle that runs
        # through most of the map. A refactor that shrinks it by a few dozen
        # types must not red this cell; only one that breaks the kernel apart
        # should, and then this floor is the thing to celebrate and rewrite.
        # The exact sizes are pinned by test_knot_sizes_match_the_documented_tree.
        largest = self.model["knots"][0]
        self.assertGreaterEqual(largest["size"], 200)
        self.assertGreaterEqual(len(largest["modules"]), 10)

    def test_knot_sizes_match_the_documented_tree(self):
        # A snapshot of the current tree, re-derived 2026-11-06 on the refactor
        # branch claude/project-thread-bkwmrr (main at 7eb3770e0, 1.0.0, plus
        # the re-landed Recording, GameAction and dead-code slices). Placing 50
        # root files the map had skipped took the kernel knot to 584 on
        # 2026-11-01 (the 7-type stock-screen decoration knot merged into it);
        # teaching the scanner member names (a field or enum member spelled
        # like a type is not a reference) split off a 3-type stock-UI grey knot,
        # and main's code is 542 with that scanner. Here Recording is plain data
        # and GameAction's real CaptureSequence call goes through the leaf
        # CaptureSequenceCodec, so both are outside the knot: 457, one more than
        # main's 542 with those three references cut, because the RecordingStore
        # type initialiser that installs Recording.GhostHiddenRule keeps
        # LaunchSiteOnlyGhost inside. Each RecordingStore service the
        # 2026-11-06 plan moves into its own type adds that type when it still
        # sits on a cycle: 458 after RecordingSegmentLabels (PR1, it calls
        # RecordingOptimizer), 459 after RecordingChainQueries (PR4), 460 after
        # RewindSpawnScope (PR5), 461 after RecordingFileJanitor (PR6). File-placement
        # PR 8 split LiveVesselSnapshot out of VesselSpawner; its follow-up keeps the
        # capture entry points (TryBackupSnapshot, SnapshotVessel) on FlightRecorder,
        # whose crew-name reverse map and terminal-state calls reach KerbalsModule,
        # CrewReservationManager and RecordingTree, so LiveVesselSnapshot references
        # no knot member and stays outside: still 461; 462 after
        # CommittedListOptimizer (services PR8), 463 after CommittedTreeRestoreAttempt
        # (services PR9), 464 after PendingTreeSlot (services PR10), 465 after
        # SwitchSegmentAttempts (services PR11), 466 after TreeDiscardService
        # (services PR12 K), 467 after TreeCommitService (services PR12 L), 468 after
        # RewindCarry (services PR13 N), 469 after RewindLauncher (services PR13 O),
        # 470 after ParsekFlightGhostPositioner (ParsekFlight plan PF2: the flight
        # scene's IGhostPositioner, which reaches its host), 471 after
        # ParsekFlightPostSwitchAutoRecord (PF3), 472 after ParsekFlightPlaybackHost (PF4),
        # 473 after ParsekFlightSpawnHost (PF5), 474 after ParsekFlightSurfaceCapture (PF6),
        # 475 after ParsekFlightSplitBrancher (PF7), 476 after ParsekFlightMergeFlow (PF8),
        # 477 after ParsekFlightSwitchContinuation (PF9). Wave 2 W1a (2026-11-07) makes
        # VesselLaunchIdentity a sink: its link-row test and sidecar hydration are rules
        # VesselNameStore and RecordingSidecarStore install, so the knot drops to 459 and
        # OrbitReseed / RecordedTailVelocityResolver, which only reached it through
        # launch identity, are left as their own 2-type knot. W1b moves the hold decision
        # record out of ReFlyInvokeHold into the plain ReFlyHoldEntry, so the rewind hold
        # (RewindVesselHold.Hold) no longer reaches the classifier: 450. Wave 2 W3b moves the
        # ReasonColorHex const and AppendReason from StockUiRnDDecoration onto StockUiText,
        # the two references that held 18 stock-screen types in the kernel: 432, and nine of
        # them (the overlay controller, the RnD / facility / astronaut decorations, the live
        # snapshot, the reason tooltip, the Mission Control UI and two patches, which call
        # each other) are left as their own 9-type knot. Wave 2 W6 moves the flight map
        # markers out of ParsekUI into ParsekFlightMapMarkers, which reaches the knot and is
        # reached from its host: 433. W6's window set (ParsekUI holds its windows through
        # interfaces; ParsekWindowSet builds and holds them typed) adds three: the set, which
        # its hosts reach and which reaches the windows, ISpawnControlWindow, whose DrawIfOpen
        # names ParsekFlight, and IParsekUIWindows, which names ISpawnControlWindow: 436.
        # The supply route overview line's two types (RouteTrajectoryLineRenderer and
        # RouteMemberRunExpansion) were knot members and were deleted with it: 434.
        # Plan item 17 (B5) gives ParsekFlightMergeFlow its host through IMergeFlowHost, which
        # ParsekFlight implements and which names knot types (the recorders, the tree): 435.
        # B3's shared part-state poller adds three: PartStatePoller, which calls the
        # recorders' transition statics and which both recorders call, and the two nested
        # sinks (FlightRecorder's and BackgroundRecorder's), each reaching its owner and
        # reached from it: 438. The dead-method removal (item 25) deleted
        # RouteOriginCargoCheck.RequiresInventoryDebit, the type's only reference into the
        # knot, so RouteOriginCargoCheck leaves it: 437. The crash coalescer moved into the
        # Recording module (the background recorder coalesces its own separations, owner
        # ruling Q15) and owns the broke-off cause constant SegmentBoundaryLogic now reads,
        # its only reference into the knot, so CrashCoalescer leaves it: 436.
        # PredictedEndingTakeover (owner ruling Q1b: a takeover of an abandoned stage drops
        # its predicted ending) reads Recording and is called from the flight controller's
        # restore and switch services, so it joins: 437.
        # The Mission Profile window (P1b) calls MissionProfileBuilder.BuildProfile, whose
        # analyzer, line builder, request, labels and row context read Recording, so the
        # window, its shared LogTableWindowFrame and those eight profile types join beside
        # the Mission Log's builder: 446 (one on the cut side of the first cut, eight on the
        # uncut side of all three).
        # ReplayedFlagCatchUp (todo FLAG-LOST-WHEN-REPLAY-HAD-NO-GHOST-2026-11-24) is called
        # from the Space Center and the flight playback host and calls GhostPlaybackLogic's
        # flag walk, so it joins: 447.
        # Far watch step 2: FarWatchController (held by the flight controller, which it
        # calls back as its host) and CameraDrone (called from the flight controller and
        # the patches, calling GhostMapPresence's vessel-node hardening) join: 449.
        # The science data tracker (held by the flight controller, reading its recorder and
        # tree and calling the ghost / drone guard from its vessel event handlers) joins: 450.
        # The Re-Fly interaction seal (SlotInteractionSeal, rewind design 1.8) reads the
        # committed trees, the hold's future-use test and the routes, and the classifier and
        # the start gate call it, so it joins: 451 (its SealingClaim record names nothing).
        # Mission Rewatch step 1: RewatchSession (called by the scenario module, the flight
        # controller, the far watch and the Missions window, and calling the stores, the
        # rewind launcher and the load policy back) joins: 452. Its pure decisions, the return
        # point, its hooks and the seam verb's pure half stay out (they reference no knot member
        # back); it reaches the far watch and the scene-exit interceptor only through the flight
        # controller, so the first cut still drops them, and the far watch and the Missions
        # window reach it only through RewatchHooks, so the scenario cut drops it.
        # The Recordings table's section headers: RecordingSections (the recording-to-sections
        # lookup, design-mission-profile.md 4.9) calls the Profile builder and the Recordings
        # table calls it, so it joins: 453. Its answer types, the reasons, the cache and the
        # grouping stay out (the cache takes the tree builder as a delegate and none of them
        # names a knot member back).
        # Map lines by section, step 3: the polyline Driver and the flight / Tracking Station
        # controllers read the map group lookup (MapGroupLookup), which calls the group builder
        # (MapLineGroups), whose G2b conic reading and body facts name MissionPhaseAnalyzer and
        # RecordingOptimizer, so both join: 455 (the compiled-IL residue does not move).
        # Map icons plan step 3: both scenes' plain icons read one placement resolver
        # (GhostMapPlacementResolver), which names the playback tail finders
        # (GhostPlaybackLogic) and the body-fixed coverage predicate (ParsekFlight) so the
        # icon and the ghost agree by construction, and both scene controllers call it, so
        # it joins: 456.
        # Split rule version 4, build step 4: the optimizer pass, the merge guard and the
        # commits call SplitRuleV4, which reads RecordingOptimizer and RecordingStore back,
        # so it joins: 457.
        # Map icons plan step 7: the placement pass asks the arc clip patch whether it clips
        # this frame (GhostOrbitArcPatch.PredictClipThisFrame) and the line Postfix reads its
        # clip stamp, while the patch reads the Director and GhostMapPresence, so the patch
        # and its two nested types (ArcClipPlan, ArcLogState) join: 460.
        # Recorder format step 1: the PSK0 reader / writer dispatches format 2 to
        # TrajectorySidecarV2, which calls the v1 row helpers back and reads
        # RecordingStore and TrajectoryTextSidecarCodec, so it joins: 461.
        # Looped station dock step 1 (todo LOOPED-DOCK-LIVE-STATION): the loop unit builder
        # calls StationMeetingDiagnostic, which reads the tree, the member windows, the
        # relaunch schedule and MissionPeriodicity, and StationOrbitMatch, which it calls and
        # which reads MissionPeriodicity's phase-anchor rule, so both join: 463.
        # Looped station dock step 3: the builder calls StationPhaseLock (which reads
        # StationMeetingDiagnostic, whose lock line reads it back) and StationLockMemo (which
        # calls StationOrbitMatch), so both join: 465.
        # Looped station dock step 5: the builder calls StationApproachPlanBuilder, which
        # reads the tree, the member windows, the schedule and StationMeetingDiagnostic, so
        # it joins: 466 (LoopStationAnchor holds its skew rate as a literal and stays out).
        # Looped station dock step 5, the re-keyed station: the lock (FlightGlobalsBodyInfo)
        # and the flight positioner find the live station through LiveStationVessels, whose
        # vessel set scans FlightGlobals.Vessels with GhostMapPresence's ghost / drone guard
        # and the flight recorder's vessel list, so it and its set type join: 468
        # (LiveStationIdentity, the pure rule in Core, stays out).
        # Looped station dock step 6: the loop cancel (StationLoopCancel) reads the lock's
        # result, the mission and the committed recordings and is called by the unit builder,
        # so it joins: 469 (the miss rounding lives on StationLockMemo, so the memo keeps its
        # references and the ghost playback cut still takes it).
        # Looped station dock step 7: the route's station gate (RouteStationOrbitGate) reads
        # the route, its backing mission id and the loop cancel's reading and is read by the
        # dispatch evaluator, the ghost selector and the Logistics window, so it joins: 470.
        # The station approach hide outside the flight engine (review E3): the scene live
        # query (SceneStationLiveQuery) reads LiveStationVessels and is the default the ghost
        # playback rules hand the map, Tracking Station and Space Center, so it joins: 471.
        # The Route Trim window (ROUTE-LOOP-TRIM Step D): the window set builds
        # RouteTrimWindowUI and the Logistics window greys its Trim... button on
        # RouteTrimService's live gate, and the service reads the route store and builder, so
        # the window, the service and six of its types (the apply context and outcome, the
        # presentation, the preview, the section and the section set) join: 479. The route
        # origin reading (StationOriginLock, called by the unit builder) joins too: 480. The
        # openers live on the window, reached through ParsekWindowSet, not on ParsekUI, so
        # ParsekUI takes no RouteCandidate reference and the flight cut keeps it.
        # The watch warp cap's live side (WatchWarpCapController, owned by ParsekFlight and
        # reading the committed list and the rewatch jump) joins: 481.
        # The coast arc (GHOST-COAST-CHORD-BOB): RelativeAnchorCoastArc measures a section
        # through RelativeAnchorResolver, which asks it, and GhostNearVesselTrace reads the ghost
        # map vessel set and is owned by the playback host, so both join: 483.
        # The lost switch link repair (SWITCH-LINK-LOST-AT-COMMIT-OLD-SAVES): LostSwitchLinkRepair
        # and its context, called only from the scenario module's tree loads, join: 485.
        # The route warp catch-up's run row (RouteOrchestrator.LoopRouteRun, step 2b), which
        # the route tick builds and which holds the route and its loop unit, joins: 486.
        # The station timing ladder (StationLadder, C3 step 2b), which builds the relaunch
        # schedule and which MissionPeriodicity's schedule build dispatches to, joins: 487.
        # The route's ladder chain (RouteLadderChain, C3 step 2b part 2), which reads the
        # route and the relaunch schedule and is read by the backing mission build and the
        # route tick, joins: 488.
        # On the `multiplayer` branch five types move beside main's list. R1-02's shared
        # scenario-node lookup (LogIO's ScenarioNodeLookup.ParsekScenarioName in place of
        # nameof(ParsekScenario)) removes the only knot reference of LedgerHeldWindow and
        # PlaybackScopeTracker: two fewer. P2a-05 adds the playback catalog port and its
        # own-timeline class: RecordingPlaybackCatalog reads RecordingStore and
        # PendingTreeSlot, IPlaybackCatalog names Recording and RecordingTree, and the
        # recorded-anchor pose resolver (a knot member) calls both: two more. The shared
        # table-window chrome (TableWindowChrome, lifted out of StructureListWindowUI) calls
        # ParsekUI's window helpers and the log-table window holds one: one more. The ghost
        # map vessel service (GhostMapVessels, P3-04) reads GhostMapPresence for the conic
        # icon mode (GhostConicDrawIcons), so it and ForeignLaneGhostRefusal, which asks it
        # for a pid's owner, join: two more. It must not read VesselNameStore: that one
        # reference takes the semantic residue (test_semantic) from 123 to 192.
        # The mod part module poll (ModPartModulePoll, MOD-PART-MODULE-REPLAY), which calls the
        # recorder's transition checks and which both recorders and the seeder call, joins: 489.
        # The ladder's extra laps (C3 step 4): StationLadderCoast is read from the loop builder's
        # phasing run and carried by StationLadderInput, so both join: 491.
        # The folded runs of a warp catch-up (sequence step R5): RouteRunTable is part of the
        # route event it is stored in and RouteEventRows is the log's expanded view of it; the
        # Route History's CatchUpRuns and StopTotal hold route events while they add up a
        # catch-up, so all four join: 495.
        # MissionMemberWindows (the loop span rule the route's stop render asks without naming
        # the loop builder) reads the ghost logic's member window, so it joins: 496.
        # The re-aim resolver is asked by window, not by live time
        # (REAIM-WINDOW-PICK-IGNORES-EARLY-LAUNCH), so it calls no span clock and leaves: 495.
        # The offer of a flight that is a route only in part (T4.2): the Logistics window
        # owns RouteTrimService.TrimOfferCache, which holds one TrimOfferSearch per flight,
        # and both read the recording tree and the route candidate, so both join: 497.
        # The attached meshes (GhostAttachedMeshes, KPBS-BASE-MODULES), which read the ghost
        # state and the visual builder's snapshot helpers and which the ghost logic's strut
        # check asks, join: 498.
        # The playback lane (ParsekFlightPlaybackLane, P2b-02 to P2b-06) names LoopUnitSet through
        # GhostPlaybackLogic, and its entry names two types nested in ParsekFlight, so both join:
        # two more, 501. It must not call the positioner: that reference takes the semantic residue to 124.
        # The race session and its facade (R1-08) are a pair of their own, one more 2:
        # RaceSession owns its RaceRuntime, and RaceRuntime.Current forwards to it.
        # The one routine that moves recorded data into a recording (RecordedDataAppend), which
        # reads the recording and the recorder and which the flight controller and the parked
        # split call in place of their own four copies, joins: 499.
        # The keeper of other mods' progress (ModProgressKeeper, SCANSAT-SCANNERS-AND-MAPS), which
        # reads the effective ledger and which the scenario module polls, joins: 500.
        # The edge census's tracker (SeamCrossingTracker, REAIM-SOI-EDGE-DEPARTURE-JUMP), which
        # reads the recording and the ghost logic's loop clock and which the map render probe asks,
        # joins: 501.
        # The switch to the shorter run (RouteStaySwitch, ROUTE-DOCKED-TIME-IN-RUN), which the
        # route tick calls and which asks it for the loop unit, joins: 502.
        # RouteEndpointNames (a depot or stop named by its vessel) reads the effective
        # recordings for the Logistics window and the origin text, so it joins: 503.
        # The reading of the station a route flies on to (StationNextLock), which reads the mission
        # and the recorded dock and which the loop unit builder asks, joins: 504.
        # The docked time a relaunch schedule leaves out (MissionRelaunchSchedule.StayCuts), which
        # reads the ghost logic's loop cuts and which the schedule build asks, joins: 505.
        # A ship another flight destroyed (DESIGN-REVIEW-2026-12-23, S2-G1): RecordedShipLosses
        # reads the recording trees for the scenario module, and the rewind hold's ChangeClaim
        # carries the lost ship's recording, so both join: 507.
        # A route end held for a saved flight, and one that is lost (X1-G1, S7-G3): SavedFlightHold
        # reads the committed timeline for the endpoint resolver and RouteLostEnd reads the route's
        # last hold for the Logistics window, so both join: 509.
        # The table of the orbits a route leg may circle in (CirclingDeparture), which the ladder
        # input carries and which asks the ladder's coast whether an orbit is safe, joins: 510.
        # Fill until full (DESIGN-REVIEW-2026-12-23, S7-G1): RouteRunCargo reads the route and its
        # written rows, RouteRunRoom and RouteRunForecast hold it and RouteRunRoomReader asks the
        # stops for the dispatch gates, so the four join; RouteOriginDebitPlanner, which no longer
        # reads the route, leaves: 513.
        # A circling run's extra propellant (RouteCirclingFuel, plan-route-catch-up-hop.md G4) reads
        # the ladder's launch for the run's gate and joins: 514 (515 with the next one).
        # What one after-walk check has already worked out (PostWalkActionReconciler.PassAnswers,
        # MAX-PROGRESSION-RECALC-STORM), which asks the reconciler and which its loop asks, so a
        # burst of rows is not worked out again per row, joins: 514.
        # The passes of a station over a launch from the ground (StationOverhead,
        # ROUTE-GROUND-LAUNCH-WAITS-DAYS), which reads the station lock and which the ladder
        # input carries, joins: 516.
        # The trip a loop-unit build reads from the recording (MissionTrip, its start, stop and
        # station types and MissionTripReader, plan-one-launch-planner.md step 1) joins: 521.
        # Which trip times a mission (TripTiming, step 1b), which reads the mission and the trip
        # reader and which the loop unit builder asks, joins: 522.
        # The flight that counts after a merged Re-Fly (MissionCountingFlight and
        # MissionCountingRows, LOOP-TIMED-FROM-REPLACED-ATTEMPT) joins: 524.
        # RouteSplitStay (ROUTE-SPLIT-STAY-WINDOW-NEVER-CLOSED), which reads the tree the split
        # brancher and the analysis hand it, joins: 525.
        # The launch planner (step 2a): what it reads (LaunchPlanRequest, LaunchSettings), what it
        # gives (LaunchPlan) and the choice itself (LaunchPlanner) join: 529. The table of methods
        # stands on the loop unit builder, so the planner asks it nothing.
        # The launches of a unit (LaunchTimings, step 4) and its two adapters that read the relaunch
        # schedule (ListedLaunches) and the ghost playback logic (EvenLaunches) join: 532.
        # The run a loop finishes on the clock it was started with (EarlierLoopRun, which holds a
        # LoopUnit and which the unit carries) and the rules one build is timed by (UnitTiming) join,
        # plan step 3: 534.
        # The turned moon flight (MoonTurn and MoonTrip, which the launch table asks) joins: 536.
        # What the launches without a list share (SteppedLaunches) joins: 537.
        # Its aimed coasts (MoonBends), which read the recordings, join: 538.
        # MoonTrip.TryRead takes the drawn pieces instead of the unit's member windows, so the moon
        # trip and its aimed coasts (MoonBends) leave: 536.
        # The same for a flight that ends at a moon of its target (MoonArrivalAim) takes the pieces too and
        # stays out. The re-aim plan carries it as IMoonAim; naming the class there would pull in eleven
        # re-aim types.
        # The hand-over at the end of a stretch beside a station (StationLeaveBlend) joins: 537.
        # The leg on to the next station (StationLegOn) joins: 538.
        # The launches of a flight past several planets (step 6): the search the relaunch schedule asks
        # (ISearchedLaunches), the reader of the mission (MissionTour) and the seven Reaim/Tour* types behind it,
        # which cut time in the ghost playback's LoopCut and LaunchTimingEntry, join: 547.
        # It was [301, 7, 4, 2, 2] on 2026-09-25,
        # [286, 4, 2, 2] on 2026-09-22 and [391, 4, 2] before the 2026-09-14
        # arch PRs shrank the kernel.
        # It is a canary: when it reds, re-derive it and the README numbers
        # from a fresh run in the same commit as whatever moved them.
        # The multiplayer line's three on top of main's eight: 499; the lane's two: 501.
        # Main at 4f3faca0b in this tree: TrimOfferSearch and TrimOfferCache join, ReaimPlaybackResolver leaves: 502.
        # Main at c863b1cf5: GhostAttachedMeshes joins: 503.
        # Main at a7be1c905: RecordedDataAppend and ModProgressKeeper join: 505.
        # Main at 5b73dc048: SeamCrossingTracker joins: 506.
        # The rivals in the flight scene (R3W-09): ParsekFlight owns the rival lane, which goes through the
        # race session, the store and the loader back to what the ghost code names, so the lane, its policy,
        # the store, the loader, the empty catalog and the pair of the session and its facade join.
        # The load in steps (R3W-10): the lane names the loader's PayloadLoad, so it joins too: 514.
        # The Settings section and the setup dialog behind it (R1-18, R1-14) name the session, which is in
        # the knot now, and a window of ParsekUI names them, so their six types join: 520. The session's
        # pair was the sixth knot.
        # Main at cb4fc65c0: RouteStaySwitch and RouteEndpointNames (see above) join: 522.
        # The Space Race window, which names the session too, joins: 523.
        # Main at b568a87c1: RecordedShipLosses and ChangeClaim join: 525.
        # The rivals on the map (R3W-18): the lane owns the map presence and its stock half: 527.
        # The rivals in the Tracking Station (R3W-20): a lane of that scene, beside the flight lane: 528.
        # The rivals' suits (R5-09): the style source names the dresser, which asks the ghost builder what is
        # installed, so both join: 530.
        # Main at df272056c2: StationNextLock, MissionRelaunchSchedule.StayCuts, SavedFlightHold, RouteLostEnd and
        # CirclingDeparture (see above) join: 535.
        # Main at 358d7b1e9f: RouteRunCargo, RouteRunForecast, RouteRunRoom, RouteRunRoomReader and
        # PostWalkActionReconciler.PassAnswers join and one type leaves: 539.
        # Main at 8dfecaa848: RouteCirclingFuel, StationOverhead and the five trip types (see above) join: 546.
        # The debug menu's buttons (R3E-09): DebugActions notes a press on the recorder, which asks it what a press
        # left on, and CheatSwitchMemory puts its heat switch back for the scenario module, so both join: 548.
        # The setup dialog's suit pictures, which name the dresser, and the own ghosts' suits, the dresser of the
        # crew with the engine's source of it, join: 551.
        # Main at ac16f4adc: TripTiming, the counting flight's two, RouteSplitStay, the launch planner's four, the
        # launch timings' three, EarlierLoopRun, UnitTiming, the turned moon flight's two and SteppedLaunches
        # (see above) join: 567.
        # Main at 648bb6384: StationLegOn and the nine tour types (see above) join: 577.
        self.assertEqual([knot["size"] for knot in self.model["knots"]], [577, 9, 4, 3, 2])

    def test_phase_two_catch_all_count(self):
        # Phase 2's revised placement policy (R1 name families first, then
        # externalRefs >= 5 AND (share >= 0.5 OR top >= 2 * second) on the
        # rebuilt evidence) moved 48 files and left 75; the R0 operator rules
        # then placed 67 of those by hand, leaving the kernel files that are
        # used across many modules (see README, "Editing modules.toml").
        # VesselSnapshotOps.cs joined them in the 2026-09-14 VesselSpawner
        # split, which named it in the Core rule; file-placement PR 9 moved
        # VesselSpawner.cs itself to Controllers, so the kernel is 8 files. Far watch
        # step 2 adds CameraDroneIdentity.cs (the drone's plain ids, read by Recording,
        # GameActions and Ghost below Controllers): 9. The recorder format step adds
        # Crc32.cs (the CRC-32 every Parsek file container shares, read by Recording
        # and the rewind containers): 10. The looped station dock adds LiveStationIdentity.cs
        # (the one rule that finds the live vessel which IS a recorded launch identity, read
        # by Missions' live lock and the Ghost / Controllers live approach): 11.
        # The multiplayer branch adds SafeFileId.cs (the id check under every sidecar path)
        # and HomeSpaceCenter.cs (the KSC pad / runway position): 13, then LaunchArea.cs (the
        # launch-area shape test the Ghost and Controllers launch-site rules call): 14.
        # PlaybackTrajectoryStyle.cs (the color and label prefix of a trajectory, read by Ghost and
        # the map displays): 15.
        # The modded calendars add GameCalendar.cs (the lengths the game counts time in, a pure
        # value read by Missions, Controllers and UI): 12.
        self.assertEqual(self.by_name["Core"]["files"], 16)

    def test_kernel_files_resolve_to_core(self):
        kernel = [
            "Core/BranchPoint.cs",
            "Core/CameraDroneIdentity.cs",
            "Core/Crc32.cs",
            "Core/GameCalendar.cs",
            "Core/IPlaybackTrajectory.cs",
            "Core/PlaybackTrajectoryStyle.cs",
            "Core/VesselLaunchIdentity.cs",
            "Core/VesselSnapshotOps.cs",
            "Core/MilestoneStore.cs",
            "Core/GroupHierarchyStore.cs",
            "Core/InventoryManifest.cs",
            "Core/PlaybackTrajectoryBoundsResolver.cs",
            "Core/SafeFileId.cs",
            "Core/HomeSpaceCenter.cs",
            "Core/LaunchArea.cs",
            "Core/LiveStationIdentity.cs",
        ]
        for name in kernel:
            self.assertEqual(self.model["fileModules"][name], "Core")
        self.assertEqual(
            sorted(f for f, m in self.model["fileModules"].items() if m == "Core"),
            sorted(kernel),
        )

    def test_phase_two_placements(self):
        modules = self.model["fileModules"]
        self.assertEqual(modules["Logistics/RouteProofMetadata.cs"], "Logistics")
        self.assertEqual(modules["GuiTree/GuiTreeFunnels.cs"], "GuiTree")
        self.assertEqual(modules["GameActions/GameStateEvent.cs"], "GameActions")
        self.assertEqual(modules["Logistics/ResourceManifest.cs"], "Logistics")
        self.assertEqual(modules["GameActions/RecoveryPayoutContext.cs"], "GameActions")

    def test_committed_placement_report_matches_a_fresh_render(self):
        rules, tooling, _forbidden, _allowed = archview.load_rules(archview.DEFAULT_MODULES)
        before_rules = archview.historical_catch_all_rules(
            [rule for rule in rules if not rule.get("placement")]
        )
        after_r1_rules = archview.historical_catch_all_rules(
            [
                rule
                for rule in rules
                if not rule.get("placement") or rule.get("placement") == "R1"
            ]
        )
        before_model = archview.build_model(
            REAL_SOURCE, before_rules, tooling, measure_sizes=False
        )
        after_r1_model = archview.build_model(
            REAL_SOURCE, after_r1_rules, tooling, measure_sizes=False
        )
        fresh = archview.render_placement_report(
            before_model, after_r1_model, self.model, archview.default_placement_rules()
        )
        again = archview.render_placement_report(
            before_model, after_r1_model, self.model, archview.default_placement_rules()
        )
        # The report is generated, gitignored output; pin determinism and the
        # facts a reader relies on rather than a committed copy.
        self.assertEqual(fresh, again)
        # The historical before-state scored the root files a catch-all prefix rule
        # collected ("| Core | 216 | 8 |" before the folder move). Every file now
        # sits in its module's folder, so the rebuilt catch-all is empty and the
        # report records no placement; the phase's evidence is in git history.
        self.assertIn("Catch-all (%s): 0 files before" % rules[-1]["name"], fresh)
        self.assertIn("## Files moved\n\n- none", fresh)

    def test_atlas_prose_matches_the_tree(self):
        prose = archview.load_prose(archview.DEFAULT_ATLAS)
        findings = archview.prose_findings(self.model, prose)
        self.assertEqual(findings["missingSummaries"], [])
        self.assertEqual(findings["missingGlossary"], [])
        self.assertEqual(findings["staleReadings"], [])
        self.assertEqual(findings["missingReadingOrder"], [])
        # A literal number in an undated prose string must match the model
        # (archview.PROSE_NUMBER_CLAIMS); a dated one is history.
        self.assertEqual(findings["staleNumbers"], [])

    def test_no_forbidden_edge_is_crossed_on_the_text_scan(self):
        # The DLL-free half of the forbidden-edge gate (the compiled-IL half is
        # test_semantic_layers.RealTreeLayerTests): any text reference from the
        # first module to the second reds, with the referenced types named.
        import layers  # noqa: PLC0415

        _rules, _tooling, forbidden, _allowed = archview.load_rules(archview.DEFAULT_MODULES)
        production, tooling = layers.declared_modules()
        self.assertEqual(
            layers.forbidden_problems(forbidden, layers.text_module_edges(self.model), production | tooling), []
        )

    def test_every_modelled_module_has_a_declared_layer(self):
        import layers  # noqa: PLC0415

        production = {m["name"] for m in self.model["modules"] if not m["tooling"]}
        tooling = {m["name"] for m in self.model["modules"] if m["tooling"]}
        self.assertEqual(layers.layer_problems(layers.load_layers(), production, tooling), [])

    def test_atlas_draws_the_declared_layers(self):
        import layers  # noqa: PLC0415

        prose = archview.load_prose(archview.DEFAULT_ATLAS)
        text = archview.render_atlas_html(self.model, prose, None, [], layers=layers.load_layers())
        self.assertIn("Backward edge (declared layers)", text)
        self.assertIn("<strong>floor</strong> (", text)
        self.assertIn("backward module pairs (", text)
        self.assertNotIn("@@", text)

    def test_rendered_atlas_contains_the_live_facts(self):
        prose = archview.load_prose(archview.DEFAULT_ATLAS)
        text = archview.render_atlas_html(self.model, prose, None, [])
        self.assertIn("ParsekLog", text)
        self.assertIn("%d types," % self.model["knots"][0]["size"], text)
        self.assertNotIn("(no summary yet)", text)
        self.assertNotIn("(no meaning yet)", text)

    def test_rendering_twice_is_identical_apart_from_the_date(self):
        prose = archview.load_prose(archview.DEFAULT_ATLAS)
        first = archview.render_atlas_html(self.model, prose, None, [])
        second = archview.render_atlas_html(self.model, prose, None, [])
        pattern = r"Source snapshot, \d{4}-\d{2}-\d{2}, branch \S+"

        def normalized(page):
            return re.sub(pattern, "SNAPSHOT", page)

        self.assertEqual(normalized(first), normalized(second))

    def test_production_module_count(self):
        production = [module for module in self.model["modules"] if not module["tooling"]]
        # 23 since RaceCore, RaceWorld and RaceExport registered with their first files.
        self.assertEqual(len(production), 23)

    def test_first_cut_matches_the_documented_tree(self):
        # Re-derived 2026-11-06 on the refactor branch: Recording and GameAction
        # are outside the knot, so the first cut is the supply route type and
        # the second the flight controller. On main's code (542) Recording
        # (-> 496) and GameAction (-> 456) are the first two cuts; on 2026-09-25
        # GameAction was first (301 -> 273, dropping Ledger) and RecordingStore
        # second. Same canary contract as the knot sizes above.
        # ParsekFlight plan PF4 (2026-11-07) adds ParsekFlightPlaybackHost, which only its
        # host reaches: the flight controller's cut now drops it too and ties the route cut
        # (18 each), so the flight controller goes first and the route cut second, with the
        # same five references; it was route 471 -> 453, launch identity -> 435 and the
        # flight controller -> 419 before. PF5's ParsekFlightSpawnHost is the same shape
        # (473 before, the cut still lands on 454), and so is PF6's ParsekFlightSurfaceCapture
        # (474 before, still 454 after), and PF7's ParsekFlightSplitBrancher (475 before,
        # still 454 after), and PF8's ParsekFlightMergeFlow (476 before, still 454 after),
        # and PF9's ParsekFlightSwitchContinuation (477 before, still 454 after).
        # Wave 2 W1a takes VesselLaunchIdentity out of the knot (459 before, 437 after),
        # W1b the rewind hold record (450 before, 428 after).
        # W1c (MissionPeriodicity takes the trimmed member windows as an input instead of
        # calling MissionLoopUnitBuilder) leaves the knot at 450 but reorders the greedy
        # cuts: the ghost playback logic now ties the flight controller (22 each) and goes
        # first, the flight controller second, and the route cut third without its
        # GhostPlaybackLogic and LoopUnit references (the first cut already dropped them).
        # W3b takes 18 stock-screen types out of the knot (432 before; each of the first
        # three cuts lands 18 lower). W6 adds ParsekFlightMapMarkers (the flight map markers
        # moved out of ParsekUI), which only its host reaches: the flight controller's cut
        # now drops it too and breaks the 22-each tie, so the flight controller goes first
        # (433 -> 410) and the ghost playback logic second (410 -> 388, the same references).
        # W6's window set (three more knot types, see the knot sizes above) is reached from
        # the flight controller, which builds it: the first cut drops it too and lands lower
        # (436 -> 405), and the ghost playback cut follows from there (405 -> 383).
        # The two deleted route-line types were on the uncut side of all three cuts, so
        # each lands two lower (434 -> 403, 403 -> 381, 381 -> 362).
        # Plan item 17's IMergeFlowHost joins the knot on the cut side (435 before, the cut still
        # lands on 403). B3's three poller types (see the knot sizes above) stay on the uncut
        # side until the recorder cut, so each of the first three lands three higher
        # (438 -> 406, 406 -> 384, 384 -> 365). Item 25's RouteOriginCargoCheck (out of the
        # knot, see above) sat on the uncut side until the route cut, so the first two land one
        # lower and the route cut starts one lower and lands where it did (437 -> 405,
        # 405 -> 383, 383 -> 365). CrashCoalescer leaving the knot (see above) was on the cut
        # side of the first cut, which therefore starts one lower and lands where it did
        # (436 -> 405). PredictedEndingTakeover joining the knot (see above) sits on the cut
        # side of the first cut, which therefore starts one higher and lands where it did
        # (437 -> 405). The Mission Profile window's nine (see the knot sizes above) put one on
        # the cut side of the first cut and eight on the uncut side of all three
        # (446 -> 413, 413 -> 391, 391 -> 373). ReplayedFlagCatchUp (see the knot sizes above)
        # leaves with GhostPlaybackLogic: one higher until the second cut, which lands where it
        # did (447 -> 414, 414 -> 391). Far watch step 2's two (see the knot sizes above) put
        # FarWatchController on the cut side of the first cut and CameraDrone on the uncut
        # side of the first two (449 -> 415, 415 -> 392). ScienceHoldingsTracker (see the knot
        # sizes above) is reached only from the flight controller, so the first cut drops it
        # and lands where it did (450 -> 415). The cold-load switch-segment relink
        # (ParsekScenario calls SwitchSegmentBuilder, todo SWITCH-SEGMENT-CHAIN-PIECES-
        # AMBIGUOUS) keeps SwitchSegmentBuilder on the uncut side of the first three cuts,
        # each one higher (450 -> 416, 416 -> 393, 393 -> 375, 375 -> 358). The interaction
        # seal (see the knot sizes above) sits on the uncut side of the first four cuts, each
        # one higher (451 -> 417, 417 -> 394, 394 -> 376, 376 -> 359). RewatchSession (see the
        # knot sizes above) sits on the uncut side of the first four cuts, each one higher
        # (452 -> 418, 418 -> 395, 395 -> 377, 377 -> 360). RecordingSections (see the knot
        # sizes above) sits on the uncut side of the first four cuts, each one higher
        # (453 -> 419, 419 -> 396, 396 -> 378, 378 -> 361). The map group lookup and the
        # group builder (see the knot sizes above) sit on the uncut side of the first four
        # cuts, each two higher (455 -> 421, 421 -> 398, 398 -> 380, 380 -> 363). The map
        # placement resolver (see the knot sizes above) sits on the uncut side of the first
        # four cuts, each one higher (456 -> 422, 422 -> 399, 399 -> 381, 381 -> 364).
        # SplitRuleV4 (see the knot sizes above) sits on the uncut side of the first four
        # cuts, each one higher (457 -> 423, 423 -> 400, 400 -> 382, 382 -> 365).
        # GhostOrbitArcPatch and its two nested types (see the knot sizes above) sit on the
        # uncut side of the first four cuts, each three higher (460 -> 426, 426 -> 403,
        # 403 -> 385, 385 -> 368). TrajectorySidecarV2 (see the knot sizes above) sits on
        # the uncut side of the first four cuts, each one higher (461 -> 427, 427 -> 404,
        # 404 -> 386, 386 -> 369). The station meeting pair (see the knot sizes above) sits on
        # the uncut side of the first cut; the ghost playback cut drops StationMeetingDiagnostic
        # with it, so the second cut starts two higher and lands one higher, and the third and
        # fourth are one higher (463 -> 429, 429 -> 405, 405 -> 386, 386 -> 368). The station
        # lock pair (step 3) sits on the uncut side of the first three cuts, each two higher
        # at the start of the first and one higher after the ghost playback cut takes
        # StationPhaseLock's reference (465 -> 431, 431 -> 406, 406 -> 387, 387 -> 369).
        # StationApproachPlanBuilder (step 5) sits on the uncut side of all four, each one
        # higher (466 -> 432, 432 -> 407, 407 -> 388, 388 -> 370). LiveStationVessels and its
        # vessel set (the re-keyed station) sit there too, each two higher (468 -> 434,
        # 434 -> 409, 409 -> 390, 390 -> 372). StationLoopCancel (step 6) sits there too,
        # each one higher (469 -> 435, 435 -> 410, 410 -> 391, 391 -> 373). The route's
        # station gate (step 7) sits there too, each one higher (470 -> 436, 436 -> 411,
        # 411 -> 392, 392 -> 374). The scene live query (E3) sits on the uncut side of the
        # first cut only; the ghost playback cut takes it (471 -> 437, 437 -> 411).
        # The Route Trim window's eight types (see the knot sizes above) sit on the uncut
        # side of the first two cuts (479 -> 445, 445 -> 419); the route cut now beats the
        # scenario module for third (419 -> 399), and the scenario cut is fourth
        # (399 -> 380). The route origin reading (StationOriginLock) sits on the uncut side
        # of all four, each one higher (480 -> 446, 446 -> 420, 420 -> 400, 400 -> 381).
        # The watch warp cap's controller sits on the knot side of the flight cut only, so
        # the cut drops it (481 -> 446).
        # RelativeAnchorCoastArc sits on the uncut side of all four, GhostNearVesselTrace on
        # the knot side of the first only (483 -> 447, 447 -> 421, 421 -> 401, 401 -> 382).
        # The lost switch link repair's two types sit on the uncut side of the first two cuts
        # (485 -> 449, 449 -> 423); reached only from the scenario module, they go with its cut,
        # which beats the route for third again (423 -> 402); the route is fourth (402 -> 382).
        # The route warp catch-up's run row (RouteOrchestrator.LoopRouteRun, step 2b) sits on
        # the uncut side of the first three cuts and goes with the route cut (486 -> 450,
        # 450 -> 424, 424 -> 403, 403 -> 382).
        # The station timing ladder (StationLadder, step 2b) sits on the uncut side of the
        # first cut and goes with the ghost playback cut (487 -> 451, 451 -> 424).
        # The route's ladder chain (RouteLadderChain) sits on the uncut side of the first two
        # cuts and goes with the route cut, which then drops one type more than the scenario
        # cut and is third (488 -> 452, 452 -> 425, 425 -> 403); the scenario is fourth
        # (403 -> 382).
        # The multiplayer branch's five (see the knot sizes above): R1-02's two leave the
        # uncut side of all the cuts, P2a-05's two catalog types join it, and TableWindowChrome
        # is reached from the window set the flight controller builds, so the first cut drops
        # it. GhostMapVessels and ForeignLaneGhostRefusal stay on the uncut side of the first
        # three (491 -> 454, 454 -> 427, 427 -> 405); the scenario is fourth (405 -> 386).
        # The mod part module poll (ModPartModulePoll) stays on the uncut side of all four, so
        # each is one more; the extra-laps coast and the ladder input (see above) go with the
        # ghost playback cut (491 -> 455, 455 -> 426).
        # The folded catch-up runs' four types (see above) sit on the uncut side of all four
        # cuts (495 -> 459, 459 -> 430, 430 -> 408, 408 -> 387); MissionMemberWindows goes with
        # the ghost playback cut (496 -> 460, 460 -> 430).
        # The re-aim resolver's leaving (see above) goes with the ghost playback cut
        # (495 -> 459, 459 -> 430).
        # The trim offer's search and cache sit on the uncut side of all four (497 -> 461,
        # 461 -> 432).
        # The attached meshes (see above) sit there too.
        # The recorded-data append (see above), on main, sits on the uncut side of the first two and goes
        # with the scenario cut, which then drops as many types as the route cut and is third
        # (499 -> 463, 463 -> 434, 434 -> 412); the route is fourth (412 -> 390).
        # The mod progress keeper (see above) goes with the scenario cut too
        # (500 -> 464, 464 -> 435, 435 -> 412).
        # On main alone:
        # The edge census's tracker, RouteEndpointNames and RouteStaySwitch sit on the uncut side of
        # all four (503 -> 467, 467 -> 438, 438 -> 415, 415 -> 393).
        # StationNextLock (see above) sits there too (504 -> 468, 468 -> 439, 439 -> 416, 416 -> 394).
        # MissionRelaunchSchedule.StayCuts (see above) goes with the ghost playback cut
        # (505 -> 469, 469 -> 439).
        # RecordedShipLosses and ChangeClaim sit on the uncut side of all four
        # (507 -> 471, 471 -> 441, 441 -> 418, 418 -> 396).
        # SavedFlightHold and RouteLostEnd do too (509 -> 473, 473 -> 443, 443 -> 420, 420 -> 398).
        # CirclingDeparture goes with the ghost playback cut (510 -> 474, 474 -> 443).
        # The run cargo types stay in the knot after the route cut, which so drops fewer types
        # (513 -> 477, 477 -> 446, 446 -> 423, 423 -> 405).
        # PostWalkActionReconciler.PassAnswers sits on the uncut side of all four
        # (514 -> 478, 478 -> 447, 447 -> 424, 424 -> 406), and so does RouteCirclingFuel
        # (515 -> 479, 479 -> 448, 448 -> 425, 425 -> 407).
        # StationOverhead (see above) goes with the ghost playback cut (516 -> 480, 480 -> 448).
        # The five trip types stay after the first cut; the playback cut takes three of them
        # (521 -> 485, 485 -> 450, 450 -> 427, 427 -> 409).
        # TripTiming sits on the uncut side of all four (522 -> 486, 486 -> 451, 451 -> 428, 428 -> 410).
        # The two counting flight types and RouteSplitStay stay in all four (525 -> 489, 489 -> 454,
        # 454 -> 431, 431 -> 413).
        # LaunchPlan goes with the ghost playback cut, which so drops as many types as the flight
        # controller and is first; the other three planner types stay after all four
        # (529 -> 493, 493 -> 457, 457 -> 434, 434 -> 416). The three launch types of step 4 go with
        # the first cut too (532 -> 493), and so do EarlierLoopRun and UnitTiming (534 -> 493)
        # and StationLegOn (538 -> 493),
        # and the nine tour types (547 -> 493).
        # On the multiplayer line:
        # The edge census's tracker sits on the uncut side of all four (501 -> 465, 465 -> 436,
        # 436 -> 413).
        # The playback lane and its entry sit on the knot side of the first cut only, so it
        # drops both (501 -> 462).
        # Main at 4f3faca0b in this tree: the resolver leaves and the trim offer's two join
        # (502 -> 463, 463 -> 434, 434 -> 412, 412 -> 393).
        # Main at c863b1cf5: the attached meshes, one more in each (503 -> 464, 464 -> 435,
        # 435 -> 413, 413 -> 394).
        # Main at a7be1c905: the recorded-data append sits on the uncut side of all but the scenario
        # cut and the mod progress keeper goes with that cut too; here the route stays third
        # (505 -> 466, 466 -> 437, 437 -> 415, 415 -> 394).
        # Main at 5b73dc048: the edge census's tracker, one more in each (506 -> 467, 467 -> 438,
        # 438 -> 416, 416 -> 395).
        # The rival lane and what it brings (see above): the lane, its policy, the store, the loader and the
        # load in steps, and since R3W-18 the map presence with its stock half, leave with the first cut. The empty catalog, and since the setup screens the session
        # with their types, stay on the uncut side of all four (520 -> 479, 479 -> 450, 450 -> 428, 428 -> 407).
        # Main at cb4fc65c0: the two route types, one more each in all four (522 -> 481, 481 -> 452,
        # 452 -> 430, 430 -> 409).
        # The Space Race window, and main at b568a87c1 with RecordedShipLosses and ChangeClaim: three more
        # in each (525 -> 484, 484 -> 455, 455 -> 433, 433 -> 412).
        # The rivals on the map: 527 -> 484, the rest unchanged.
        # The Tracking Station's lane (R3W-20) does not hang on ParsekFlight, so it and the map presence it
        # shares with the flight lane stay on the uncut side, and so do the style source and the dresser
        # (R5-09): 530 -> 489, 489 -> 460, 460 -> 438, 438 -> 417.
        # Main at df272056c2: five more, of which StayCuts and CirclingDeparture go with the ghost playback cut
        # (535 -> 494, 494 -> 463, 463 -> 441, 441 -> 420).
        # Main at 358d7b1e9f: the run cargo types and PostWalkActionReconciler.PassAnswers, none of which hangs
        # on the flight controller, the ghost playback or the scenario module, whose cut is third again
        # (539 -> 498, 498 -> 467, 467 -> 446); the route is fourth (446 -> 428).
        # Main at 8dfecaa848: seven more, of which StationOverhead and three of the trip types go with the ghost
        # playback cut (546 -> 505, 505 -> 470, 470 -> 449, 449 -> 431).
        # The debug menu's two (R3E-09): 548 -> 507, 507 -> 472, 472 -> 450, 450 -> 432.
        # The suit pictures and the own ghosts' suits: 551 -> 509, 509 -> 474, 474 -> 452, 452 -> 434.
        # Main at ac16f4adc: sixteen more, and as on main LaunchPlan puts the ghost playback cut first
        # (567 -> 523, 523 -> 481, 481 -> 459, 459 -> 441).
        # Main at 648bb6384: StationLegOn and the nine tour types all go with that cut (577 -> 523).
        first, second, third = self.model["knots"][0]["cuts"][:3]
        self.assertEqual(first["sink"], "GhostPlaybackLogic")
        self.assertEqual(first["sizeBefore"], 577)
        self.assertEqual(first["sizeAfter"], 523)
        for dropped in ("LoopUnit", "MissionPeriodicity", "MissionRelaunchSchedule"):
            self.assertIn(dropped, first["droppedReferences"])
        self.assertEqual(second["sink"], "ParsekFlight")
        self.assertEqual(second["sizeBefore"], 523)
        self.assertEqual(second["sizeAfter"], 481)
        for service in ("ParsekFlightGhostPositioner", "ParsekFlightMapMarkers", "ParsekWindowSet",
                        "ParsekFlightMergeFlow",
                        "ParsekFlightPlaybackHost", "ParsekFlightPostSwitchAutoRecord",
                        "ParsekFlightSpawnHost", "ParsekFlightSplitBrancher",
                        "ParsekFlightSurfaceCapture", "ParsekFlightSwitchContinuation"):
            self.assertIn(service, second["droppedReferences"])
        # File-placement PR 4 (2026-11-07) deleted OrbitReseed -> GhostMapPresence;
        # that made the launch-identity cut (dropping its RecordingSidecarStore and
        # VesselNameStore references) beat the flight controller for second
        # place (426 before). The residue ratchet below is immune to this reorder.
        # File-placement PR 5 (2026-11-07) deleted the Ghost -> GameActions call,
        # which tightened this cut by one (426 before); services PR8's
        # CommittedListOptimizer is one more knot member on the uncut side
        # (425 before), and so are PR9's CommittedTreeRestoreAttempt (426 before),
        # PR10's PendingTreeSlot (427 before), PR11's SwitchSegmentAttempts
        # (428 before), PR12 K's TreeDiscardService (429 before), PR12 L's
        # TreeCommitService (430 before), PR13 N's RewindCarry (431 before), PR13 O's
        # RewindLauncher (432 before), ParsekFlight plan PF2's
        # ParsekFlightGhostPositioner (433 before) and PF3's
        # ParsekFlightPostSwitchAutoRecord (434 before); PF4 moved it to third
        # (436 -> 419). Wave 2 W1a made launch identity a sink (installed rules), so it is
        # no longer a cut; the third cut was the scenario module (419 -> 404 then, 410 -> 395
        # after W1b). Since W1c the third cut is the route (406 -> 387; 388 -> 369 after W3b;
        # 383 -> 364 after W6's window set; 383 -> 365 after item 25).
        # Far watch step 2: the route stays third (392 -> 374, the two far-watch types on its
        # uncut side) and the recorder cut is fourth (374 -> 357).
        # Removing the manual folders (2026-12-09) deletes GroupPickerUI and
        # GroupPickerPresentation from the knot and adds ManualFolderFoldBack and its Work
        # type, reached only from the scenario's cold load, so the scenario cut takes them
        # with it and is third again (404 -> 385); the route is fourth (385 -> 367).
        # The Route Trim window (see above) puts the route third (419 -> 399) and the
        # scenario module fourth (399 -> 380).
        self.assertEqual(third["sink"], "ParsekScenario")
        self.assertEqual(third["sizeBefore"], 481)
        self.assertEqual(third["sizeAfter"], 459)
        self.assertIn("CommittedListOptimizer", third["droppedReferences"])
        fourth = self.model["knots"][0]["cuts"][3]
        self.assertEqual(fourth["sink"], "Route")
        self.assertEqual(fourth["sizeBefore"], 459)
        self.assertEqual(fourth["sizeAfter"], 441)
        self.assertEqual(
            fourth["droppedReferences"], ["RouteCodec", "RouteDispatchEvaluator", "RouteIds"])

    def test_cut_sequence_halves_the_largest_knot(self):
        # It did halve it until 2026-09-25. On 2026-11-01 the greedy cuts leave
        # a residue of about 300 types (328 of 584 before the scanner learned
        # member names; 306 of 542 on main's production code at 7eb3770e0 with
        # it): the god objects at the end of the sequence hold a core the cheap
        # cuts cannot reach. On this branch, where Recording and GameAction are
        # cut, it is 282 of 457. The bound is that residue, a ratchet the
        # refactor program tightens toward half the knot; refactor work must
        # never loosen it by adding a reference. Moving a member out of a cut
        # sink is the one exception, because it moves no reference: the sink's
        # cut used to drop the member's edges with it. RecordingSegmentLabels
        # (PR1 of the RecordingStore plan) keeps its RecordingOptimizer edge,
        # which the RecordingStore cut dropped, so it and RecordingsTableFormatters
        # stay in the residue: 284 of 458. PR2 points GroupPickerPresentation's
        # IsInvalidGroupName call at RecordingGroupStore (uncut) instead of the
        # RecordingStore forwarder (cut): 285 of 458. PR3 deletes the sidecar
        # forwarders, so their callers reach RecordingSidecarStore and
        # RouteProofCodec directly and both stay in the residue: 287 of 458,
        # the value pinned here (still 287 of 459 after PR4's
        # RecordingChainQueries, which the RecordingStore cut drops with it, and
        # 287 of 460 after PR5's RewindSpawnScope and of 461 after PR6's
        # RecordingFileJanitor). The bound is never loosened, not even for a
        # new type that only splits an existing residue member: file-placement
        # PR 8's LiveVesselSnapshot did that (288 of 462), and its follow-up
        # moved the capture entry points that carry the knot edges onto
        # FlightRecorder, a cut type, which takes LiveVesselSnapshot out of the
        # knot. The replayed residue is then 283 of 461 (still 283 of 462 after
        # services PR8's CommittedListOptimizer, which the RecordingStore cut
        # drops with it, of 463 after PR9's CommittedTreeRestoreAttempt and of
        # 464 after PR10's PendingTreeSlot and of 465 after PR11's
        # SwitchSegmentAttempts); the bound stayed 287.
        # Still 283, of 466, after services PR12 K's TreeDiscardService, of 467
        # after PR12 L's TreeCommitService, of 468 after PR13 N's RewindCarry, and of
        # 469 after PR13 O's RewindLauncher, and of 470 after ParsekFlight plan
        # PF2's ParsekFlightGhostPositioner (only its host reaches it, and the
        # ParsekFlight cut drops that edge, so it is not in the residue), and of
        # 471 after PF3's ParsekFlightPostSwitchAutoRecord, of 472 after PF4's
        # ParsekFlightPlaybackHost, of 473 after PF5's ParsekFlightSpawnHost and of 474
        # after PF6's ParsekFlightSurfaceCapture and of 475 after PF7's
        # ParsekFlightSplitBrancher, of 476 after PF8's ParsekFlightMergeFlow and of 477
        # after PF9's ParsekFlightSwitchContinuation (the same shape).
        # The bound ratchets: it is tightened to the measured replayed residue, 283.
        # Wave 2 W1a (VesselLaunchIdentity's two store calls become installed rules) takes
        # it to 272 of 459 (greedy 272 too); W1b (RewindVesselHold.Hold carries the plain
        # ReFlyHoldEntry, not ReFlyInvokeHold's nested type) to 263 of 450; W1c
        # (MissionPeriodicity no longer calls MissionLoopUnitBuilder) to 246 of 450 on the
        # then pinned order, with the greedy sequence reordered (GhostPlaybackLogic first) and
        # the greedy residue at 201. Wave 2 W3b (ReasonColorHex and AppendReason move onto
        # StockUiText) takes 18 stock-screen types out of the knot: the greedy sequence ends at
        # 179 of 432, while the W1c-era order replays to 228. The order above is re-pinned to
        # the new greedy one, which replays to 179, the last text bound pinned here.
        #
        # The bound applies to min(greedy residue, replayed residue). The greedy
        # sequence is a heuristic: deleting a real reference can change which
        # sink wins an early step and leave a LARGER residue after the same 12
        # steps (file-placement PR 4 deletes OrbitReseed -> GhostMapPresence and
        # the greedy residue rises 285 -> 290 on the tree it was measured on).
        # The replay removes the outgoing edges of the fixed order pinned below
        # (the greedy order after wave 2 W3b; a name that leaves the model is
        # skipped), and for a fixed set of cut types deleting an edge can only
        # shrink the remaining components, so the replayed residue never rises
        # when a reference is removed. The greedy sequence stays the reported,
        # documented one (test_first_cut_matches_the_documented_tree); the
        # minimum is only the ratchet's measure.
        #
        # RETIRED as the ratchet 2026-11-07 (W4a2): the bound moved to the
        # semantic graph read from the compiled IL, where a call through a
        # forwarder counts as a call to the forwarded type, so code can no
        # longer move this text residue by adding or deleting forwarders
        # (test_semantic.RealTreeSemanticTests.test_the_semantic_residue_ratchet,
        # bound 150 = the semantic residue on 668a03255, a tree that still
        # passed the text bound 179 here). The text residue stays measured and
        # reported (`archview.py --check`, `semantic.py`), not bounded:
        # deleting the RecordingStore metric forwarders (W4c) raises it.
        largest = self.model["knots"][0]
        graph = {entry["name"]: entry["referencesTo"] for entry in self.model["types"]}
        replayed = archview.replay_cut_residue(graph, RATCHET_CUT_ORDER)
        self.assertLessEqual(min(largest["cuts"][-1]["sizeAfter"], replayed), largest["size"])

    def test_largest_knot_has_many_sublevels(self):
        sublevels = {entry["sublevel"] for entry in self.model["types"] if entry["knot"] == 1}
        self.assertGreater(len(sublevels), 5)

    def test_types_outside_a_knot_have_no_sublevel(self):
        outside = [entry for entry in self.model["types"] if entry["knot"] is None]
        self.assertTrue(outside)
        self.assertTrue(all(entry["sublevel"] is None for entry in outside))
        inside = [entry for entry in self.model["types"] if entry["knot"] is not None]
        self.assertTrue(all(entry["knot"] >= 1 for entry in inside))
        self.assertTrue(all(entry["sublevel"] is not None for entry in inside))

    def test_history_window_has_commits(self):
        if not self.has_history:
            self.skipTest("no git history available in this checkout")
        self.assertGreater(self.history["commits"], 100)

    def test_history_hotspots_exist_in_the_model(self):
        if not self.has_history:
            self.skipTest("no git history available in this checkout")
        self.assertTrue(any(row["fileCommits"] > 0 for row in self.history["hotspots"]))
        for row in self.history["hotspots"]:
            self.assertIn(row["name"], self.types)

    def test_top_hotspot_fan_in_is_at_least_thirty(self):
        if not self.has_history:
            self.skipTest("no git history available in this checkout")
        self.assertGreaterEqual(self.history["hotspots"][0]["fanIn"], 30)

    def test_module_pairs_are_symmetric_free(self):
        if not self.has_history:
            self.skipTest("no git history available in this checkout")
        self.assertEqual(len(self.history["modulePairs"]), 253)
        self.assertTrue(self.history["filePairs"])
        seen = set()
        for row in self.history["modulePairs"]:
            self.assertNotIn((row["a"], row["b"]), seen)
            self.assertNotIn((row["b"], row["a"]), seen)
            seen.add((row["a"], row["b"]))

    def test_history_caps(self):
        if not self.has_history:
            self.skipTest("no git history available in this checkout")
        self.assertEqual(len(self.history["hotspots"]), 30)
        self.assertEqual(len(self.history["filePairs"]), 40)

    def test_the_legacy_giants_lead_the_size_view(self):
        top = [row["name"] for row in self.sizes["types"][:10]]
        for name in ["ParsekFlight", "GhostMapPresence", "FlightRecorder"]:
            self.assertIn(name, top)

    def test_ghostmappresence_gets_a_split_and_a_runtime_note(self):
        row = self.size_types["GhostMapPresence"]
        rules = {item["rule"] for item in row["recommendations"]}
        # S3 (partial-class split) or S4 (static state map first), plus the
        # runtime-coupled note: this type is the case the view exists for.
        self.assertTrue(rules & {"S3", "S4"}, rules)
        self.assertIn("S6", rules)
        self.assertEqual(row["tier"], "Tier 1")
        self.assertGreater(row["lines"], archview.GIANT_TYPE_LINES)
        self.assertGreater(len(row["files"]), 1)

    def test_size_lines_do_not_exceed_the_files_they_are_measured_in(self):
        file_lines = {row["file"]: row["lines"] for row in self.sizes["files"]}
        for row in self.sizes["types"][:25]:
            for part in row["files"]:
                self.assertLessEqual(part["lines"], file_lines[part["file"]], part["file"])

    def test_the_largest_partials_are_in_the_top_hotspots(self):
        if not self.has_history:
            self.skipTest("no git history available in this checkout")
        top = [row["name"] for row in self.history["hotspots"][:10]]
        # Both are partial classes whose main file carries the churn; a
        # first-seen file attribution dropped them out of this table.
        self.assertIn("ParsekFlight", top)
        self.assertIn("GhostMapPresence", top)

    def test_growth_is_available_on_a_real_checkout(self):
        if not self.has_history:
            self.skipTest("no git history available in this checkout")
        self.assertTrue(self.sizes["growth"]["available"])
        self.assertGreater(self.size_types["ParsekFlight"]["netLinesAdded"], 0)

    def test_almost_every_member_is_delimited(self):
        skipped = sum(row["skippedMembers"] for row in self.sizes["types"])
        methods = sum(row["methods"] for row in self.sizes["types"])
        self.assertGreater(methods, 5000)
        self.assertLess(skipped, methods / 100)

    def test_no_member_is_named_after_a_modifier(self):
        # `internal static (bool ok, int n) Foo(` misparsed as name `static`
        # used to reach the output as a 110-line method called "static".
        for row in self.sizes["types"]:
            for method in row["topMethods"]:
                self.assertNotIn(method["name"], archview.MEMBER_MODIFIERS, row["name"])

    def test_the_purity_pool_discriminates(self):
        # It fired on 25 of the top 25 before the estimate was tightened,
        # which told a reader nothing.
        top = self.sizes["types"][:archview.SIZE_TOP_N]
        firing = [
            row["name"]
            for row in top
            if any(item["rule"] == "S2" for item in row["recommendations"])
        ]
        self.assertLess(len(firing), len(top) / 2)
        self.assertTrue(firing)

    def test_expression_bodied_properties_are_not_counted_as_static_state(self):
        # RecordingStore forwards about twenty of them; each used to read as a
        # reassignable static. The lower bound proves real statics still count:
        # the RecordingStore services plan moves the store's own statics out
        # (20 left after PR10's PendingTreeSlot took ten, 13 after PR13 O's
        # RewindLauncher took the cleanup sets and the persistent-write seams),
        # so it sits below that.
        row = self.size_types["RecordingStore"]
        self.assertLess(row["mutableStatics"], 45)
        self.assertGreater(row["mutableStatics"], 8)

    def test_nested_types_that_share_a_name_are_separate_rows(self):
        names = [row["name"] for row in self.sizes["types"]]
        self.assertEqual(len(names), len(set(names)))
        self.assertTrue(any("." in name for name in names))

    def test_no_record_declarations_in_the_tree(self):
        # The literal `\brecord\b` grep would also match a local variable named
        # `record` (KspStatePatcher.cs has one), so this pins the declaration
        # shape instead: the record keyword, an optional class/struct, then a
        # type name.
        pattern = re.compile(r"\brecord\s+(?:class\s+|struct\s+)?[A-Z]")
        for rel in archview.iter_source_files(REAL_SOURCE):
            text = (REAL_SOURCE / rel).read_text(encoding="utf-8-sig", errors="replace")
            stripped = archview.scan_source(text)[0]
            self.assertIsNone(pattern.search(stripped), "record declaration in %s" % rel.as_posix())


RACE_LOADER_ALLOWLIST = REPO_ROOT / "scripts" / "race-loader-files-allowlist.txt"
RACE_WORLD_FOLDER = "RaceWorld"
RECORDING_MODULE = "Recording"


def parse_race_loader_allowlist(text):
    """Return ({repo-relative path: reason}, [problem]) for race-loader-files-allowlist.txt."""
    entries = {}
    problems = []
    for number, raw in enumerate(text.splitlines(), 1):
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        parts = line.split(None, 1)
        path = parts[0]
        if len(parts) < 2 or not parts[1].strip():
            problems.append("line %d: no reason given for %s" % (number, path))
        elif not (path.startswith("Source/Parsek/%s/" % RACE_WORLD_FOLDER) and path.endswith(".cs")):
            problems.append("line %d: not a RaceWorld source file: %s" % (number, path))
        elif path in entries:
            problems.append("line %d: listed twice: %s" % (number, path))
        else:
            entries[path] = parts[1].strip()
    return entries, problems


_RACE_STRIP_CACHE = {}


def race_recording_names_outside_the_loader(source_root, rules, loader_files, extra=None):
    """The design 15.4 loader rule over the text scan's type-to-module map.

    Every type declared in the Recording module's folder (by the modules.toml
    rules, so the list is never typed by hand) that a RaceWorld file names,
    unless the file is a listed loader. `extra` maps a source-relative path to
    text, added to the tree as if on disk (the planted-red cell). Returns
    (violations, facts); a name declared in two modules is dropped from the map,
    as in build_model.
    """
    from collections import defaultdict

    source_root = pathlib.Path(source_root)
    texts = {}
    for rel in archview.iter_source_files(source_root):
        texts[rel.as_posix()] = (source_root / rel).read_text(encoding="utf-8-sig", errors="replace")
    texts.update(extra or {})
    modules = {}
    for rel in texts:
        module = archview.assign_module(rel, rules)
        if module is None and rel.split("/")[0] == RACE_WORLD_FOLDER:
            module = RACE_WORLD_FOLDER  # before R3W-02 registers the module rule
        modules[rel] = module
    stripped = {}
    for rel, text in texts.items():
        key = (rel, text)
        if key not in _RACE_STRIP_CACHE:
            _RACE_STRIP_CACHE[key] = archview.strip_comments_and_strings(text)
        stripped[rel] = _RACE_STRIP_CACHE[key]
    declaring = defaultdict(set)
    for rel, module in modules.items():
        for name in archview.declared_types(stripped[rel]):
            declaring[name].add(module)
    type_modules = {name: next(iter(mods)) for name, mods in declaring.items() if len(mods) == 1}
    recording_types = sorted(name for name, module in type_modules.items() if module == RECORDING_MODULE)
    world_files = sorted(rel for rel in texts if rel.split("/")[0] == RACE_WORLD_FOLDER)
    violations = []
    named = {}
    for rel in world_files:
        names = sorted({
            name
            for name, target in archview.references(stripped[rel], type_modules, RACE_WORLD_FOLDER)
            if target == RECORDING_MODULE
        })
        named[rel] = names
        if names and ("Source/Parsek/" + rel) not in loader_files:
            violations.append("Source/Parsek/%s names %s" % (rel, ", ".join(names)))
    return violations, {"recordingTypes": recording_types, "worldFiles": world_files, "named": named}


class RaceLoaderFilesTests(unittest.TestCase):
    """Design 15.4, "Recording types only in the loader" (plan R1-06, OV-12).

    RaceWorld may reference the Recording module (the sidecar codecs and the
    recording data types), but only in the loader files of
    scripts/race-loader-files-allowlist.txt. A grep cannot know which module a
    type belongs to, so this cell reads the text scan's type-to-module map. The
    other half of the rule, the recorder ban in every race file, is the grep
    gate scripts/grep-audit-race-no-recorder.ps1. The RaceWorld folder does not
    exist until R3W-02; the cell scans it the day it lands, and the planted cell
    below proves the rule on the real map meanwhile.
    """

    @classmethod
    def setUpClass(cls):
        cls.rules, _tooling, _forbidden, _allowed = archview.load_rules(archview.DEFAULT_MODULES)
        cls.loader, cls.problems = parse_race_loader_allowlist(
            RACE_LOADER_ALLOWLIST.read_text(encoding="utf-8")
        )
        cls.violations, cls.facts = race_recording_names_outside_the_loader(
            REAL_SOURCE, cls.rules, cls.loader
        )

    def test_recording_types_are_named_only_in_the_loader(self):
        self.assertEqual(
            self.violations,
            [],
            "a RaceWorld file names a Recording type and is not a listed loader "
            "(scripts/race-loader-files-allowlist.txt, design 15.4)",
        )

    def test_the_loader_allowlist_parses_and_names_real_files(self):
        self.assertTrue(RACE_LOADER_ALLOWLIST.exists())
        self.assertEqual(self.problems, [])
        world = REAL_SOURCE / RACE_WORLD_FOLDER
        for path in self.loader:
            self.assertTrue(world.is_dir(), "%s is listed but RaceWorld does not exist yet" % path)
            self.assertTrue((REPO_ROOT / path).is_file(), "listed loader file is missing: %s" % path)

    def test_the_scan_is_not_vacuous(self):
        # The Recording type list comes from the modules.toml folder rule.
        self.assertTrue(any(rule.get("name") == RECORDING_MODULE and rule.get("folder") for rule in self.rules))
        types = set(self.facts["recordingTypes"])
        self.assertGreaterEqual(len(types), 100, "the Recording module's type list is too short; the map broke")
        for name in ("RecordingStore", "FlightRecorder", "PendingTreeSlot"):
            self.assertIn(name, types)
        # Every RaceWorld .cs file on disk is in the scan (none until R3W-02).
        world = REAL_SOURCE / RACE_WORLD_FOLDER
        on_disk = sorted(
            p.relative_to(REAL_SOURCE).as_posix() for p in world.rglob("*.cs")
        ) if world.is_dir() else []
        self.assertEqual(self.facts["worldFiles"], on_disk)

    def test_a_planted_recording_name_in_a_temp_raceworld_file_reds(self):
        planted = {
            "RaceWorld/RivalProbe.cs": (
                "namespace Parsek\n{\n"
                "    // RecordingTree in a comment is not a reference\n"
                "    internal static class RivalProbe\n    {\n"
                "        static string s = \"TrajectorySidecarBinary\";\n"
                "        static object o = RecordingStore.CommittedRecordings;\n"
                "    }\n}\n"
            ),
        }
        violations, facts = race_recording_names_outside_the_loader(
            REAL_SOURCE, self.rules, self.loader, planted
        )
        self.assertEqual(violations, ["Source/Parsek/RaceWorld/RivalProbe.cs names RecordingStore"])
        self.assertEqual(facts["named"]["RaceWorld/RivalProbe.cs"], ["RecordingStore"])
        listed = dict(self.loader)
        listed["Source/Parsek/RaceWorld/RivalProbe.cs"] = "planted loader"
        violations, _facts = race_recording_names_outside_the_loader(
            REAL_SOURCE, self.rules, listed, planted
        )
        self.assertEqual(violations, [])

    def test_the_allowlist_parser_refuses_bad_lines(self):
        entries, problems = parse_race_loader_allowlist(
            "# header\n"
            "Source/Parsek/RaceWorld/A.cs reads rival sidecars\n"
            "Source/Parsek/RaceWorld/B.cs\n"
            "Source/Parsek/Ghost/C.cs not a race file\n"
            "Source/Parsek/RaceWorld/A.cs twice\n"
        )
        self.assertEqual(entries, {"Source/Parsek/RaceWorld/A.cs": "reads rival sidecars"})
        self.assertEqual(len(problems), 3)


if __name__ == "__main__":
    unittest.main()
