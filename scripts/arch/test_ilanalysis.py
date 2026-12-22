"""Tests for the analyses and ratchets over the compiled-IL facts (ilanalysis.py).

The rule cells build small ikdasm-shaped assemblies inline (one class per
rule, so each cell names the rule it holds) plus a few cells on the verbatim
fixture test_ilfacts reads. The real-tree cells, the three ratchets among
them, need PARSEK_ARCH_IL like test_semantic's; CI's compiled-IL step runs
them against the built Debug DLL.
"""

import contextlib
import fnmatch
import io
import os
import re
import sys
import tomllib
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

import archview  # noqa: E402
import ilanalysis  # noqa: E402
import ilfacts  # noqa: E402
import ilgraph  # noqa: E402
import test_ilfacts  # noqa: E402
import test_semantic  # noqa: E402

IL_ENV = test_semantic.IL_ENV
CONFIG = ilanalysis.load_config()


def attr(name, args="", blob="01 00 00 00"):
    return "    .custom instance void %s::.ctor(%s) = ( %s )" % (name, args, blob)


def meth(name, body=("ret",), flags="public hidebysig static", ret="void", params="", attrs=()):
    lines = ["  .method %s %s %s(%s) cil managed" % (flags, ret, name, params), "  {"]
    lines.extend(attrs)
    lines.append("    .maxstack  8")
    for index, instruction in enumerate(body):
        lines.append("    IL_%04x:  %s" % (index, instruction))
    lines.append("  } // end of method %s" % name)
    return "\n".join(lines)


def ctor(base="[mscorlib]System.Object", flags="public hidebysig specialname rtspecialname instance"):
    return meth(".ctor", ["ldarg.0", "call       instance void %s::.ctor()" % base, "ret"], flags=flags)


def cls(name, *members, extends="[mscorlib]System.Object", implements=(), flags="public auto ansi beforefieldinit",
        attrs=()):
    head = [".class %s %s" % (flags, name), "       extends %s" % extends]
    if implements:
        head.append("       implements %s" % ", ".join(implements))
    return "\n".join(head + ["{"] + [a.replace("    .custom", "  .custom", 1) for a in attrs]
                     + list(members) + ["} // end of class %s" % name, ""])


def facts_of(il, tooling_types=()):
    parsed = ilgraph.parse_il(il)
    table = {path: {"Tools" if path in tooling_types else "Core"} for path in parsed["typeInfo"]}
    return ilfacts.build(parsed, table)


def analyse(il, tests_il=None, tooling_types=()):
    facts = facts_of(il, tooling_types)
    tests = ilfacts.build(ilgraph.parse_il(tests_il)) if tests_il else None
    return ilanalysis.report(facts, ("Tools",), CONFIG, tests)


_REAL_REPORT = {}


def real_tree_report(il_path):
    """ilanalysis.report over the real tree's facts, with the declared headless
    modules, built once per process: the ratchet cells here, test_ilheadless'
    and test_metrics' row read the same result (read-only)."""
    key = str(Path(il_path).resolve())
    if key not in _REAL_REPORT:
        import headless  # noqa: PLC0415

        facts, tooling = test_ilfacts.real_tree_facts(il_path)
        _REAL_REPORT.clear()
        _REAL_REPORT[key] = ilanalysis.report(facts, tooling, CONFIG, None,
                                              headless.declared(headless.load_headless()))
    return _REAL_REPORT[key]


def rule_of(result, key):
    for rule, keys in result["uncalled"]["rootedBy"].items():
        if key in keys:
            return rule
    return "uncalled" if key in result["uncalled"]["uncalled"] else "called"


VOID_CALL = "call       void %s()"
UNITY_BASE = "[UnityEngine.CoreModule]UnityEngine.MonoBehaviour"
# An attribute that roots the method carrying it: a live caller for a cell.
ROOT = [attr("Parsek.InGameTests.InGameTestAttribute")]


def dead_count(facts, tooling=("Tools",)):
    index = ilanalysis.Index(facts, tooling)
    return len(ilanalysis.uncalled_gate_keys(
        ilanalysis.uncalled(index, CONFIG, rooted_by=False), CONFIG))


def without(facts, key):
    """The model with one method deleted (its callers keep their call sites)."""
    out = dict(facts)
    out["methods"] = dict(facts["methods"])
    out["methods"].pop(key, None)
    return out


def sole_callers_of_several(index, dead):
    """Dead keys that are the only caller of two or more other production methods."""
    found = []
    for key in sorted(dead):
        sole = [c for c in index.methods[key]["calls"] if c != key and c in index.methods
                and index.production(index.methods[c]["type"]) and index.callers.get(c) == {key}]
        if len(sole) >= 2:
            found.append(key)
    return found


class RootRuleTests(unittest.TestCase):
    """Each root rule keeps exactly what it says, and nothing it does not."""

    def check(self, il, key, expected, **kwargs):
        result = analyse(il, **kwargs)
        self.assertEqual(rule_of(result, key), expected, key)
        return result

    def test_a_plain_method_nothing_calls_is_listed(self):
        il = cls("Parsek.Lonely", meth("Unused"), meth("Used"),
                 meth("Caller", [VOID_CALL % "Parsek.Lonely::Used", "ret"], attrs=ROOT))
        result = self.check(il, "Parsek.Lonely::Unused()", "uncalled")
        self.assertEqual(rule_of(result, "Parsek.Lonely::Used()"), "called")
        # Recursion is no caller.
        il = cls("Parsek.Self", meth("Loop", [VOID_CALL % "Parsek.Self::Loop", "ret"]))
        self.check(il, "Parsek.Self::Loop()", "uncalled")

    def test_a_method_only_dead_code_calls_is_dead_too(self):
        il = cls("Parsek.Chain", meth("Head", [VOID_CALL % "Parsek.Chain::Middle", "ret"]),
                 meth("Middle", [VOID_CALL % "Parsek.Chain::Tail", "ret"]), meth("Tail"))
        result = analyse(il)
        self.assertEqual(result["uncalled"]["uncalled"],
                         ["Parsek.Chain::Head()", "Parsek.Chain::Middle()", "Parsek.Chain::Tail()"])
    def test_static_constructor(self):
        il = cls("Parsek.S", meth(".cctor", flags="private hidebysig specialname rtspecialname static"))
        self.check(il, "Parsek.S::.cctor()", "static constructor")

    def test_delegate_type(self):
        il = cls("Parsek.Handler", meth("Invoke", flags="public hidebysig newslot virtual instance"),
                 extends="[mscorlib]System.MulticastDelegate", flags="public auto ansi sealed")
        self.check(il, "Parsek.Handler::Invoke()", "delegate type")

    def test_attribute_on_the_method(self):
        il = cls("Parsek.T", meth("Run", attrs=[attr("Parsek.InGameTests.InGameTestAttribute")]),
                 meth("Ext", attrs=[attr("[mscorlib]System.Runtime.CompilerServices.ExtensionAttribute")]))
        result = self.check(il, "Parsek.T::Run()", "attribute")
        # An ignored attribute (an extension method's) roots nothing.
        self.assertEqual(rule_of(result, "Parsek.T::Ext()"), "uncalled")

    def test_harmony_patch_methods_by_attribute_and_by_typeof(self):
        patch = attr("['0Harmony']HarmonyLib.HarmonyPatch")
        il = (cls("Parsek.Patches.ByAttribute", meth("Postfix"), meth("Helper"), attrs=[patch])
              + cls("Parsek.Patches.ByTypeof", meth("TargetMethod", ret="class [mscorlib]System.Reflection.MethodBase"),
                    meth("Prefix", ret="bool"))
              + cls("Parsek.Patches.Installer", meth("Install", [
                  "ldtoken    Parsek.Patches.ByTypeof", "pop", "ret"]))
              + cls("Parsek.Patches.NotHandedOver", meth("Prefix", ret="bool")))
        result = self.check(il, "Parsek.Patches.ByAttribute::Postfix()", "harmony patch method")
        self.assertEqual(rule_of(result, "Parsek.Patches.ByAttribute::Helper()"), "uncalled")
        self.assertEqual(rule_of(result, "Parsek.Patches.ByTypeof::TargetMethod()"), "harmony patch method")
        self.assertEqual(rule_of(result, "Parsek.Patches.ByTypeof::Prefix()"), "harmony patch method")
        # Nothing names it, so nothing hands it to Harmony.
        self.assertEqual(rule_of(result, "Parsek.Patches.NotHandedOver::Prefix()"), "uncalled")

    def test_unity_messages_only_on_engine_types(self):
        instance = "private hidebysig instance"
        il = (cls("Parsek.Behaviour", meth("Update", flags=instance), meth("Other", flags=instance),
                  ctor(UNITY_BASE), extends=UNITY_BASE)
              + cls("Parsek.Derived", meth("OnGUI", flags=instance), extends="Parsek.Behaviour")
              + cls("Parsek.Plain", meth("Update", flags=instance)))
        result = self.check(il, "Parsek.Behaviour::Update()", "unity message")
        self.assertEqual(rule_of(result, "Parsek.Derived::OnGUI()"), "unity message")
        self.assertEqual(rule_of(result, "Parsek.Behaviour::Other()"), "uncalled")
        self.assertEqual(rule_of(result, "Parsek.Plain::Update()"), "uncalled")
        # The engine creates it: its constructor is rooted.
        self.assertEqual(rule_of(result, "Parsek.Behaviour::.ctor()"), "constructor of a used type")

    def test_object_members_and_operators(self):
        virtual = "public hidebysig virtual instance"
        il = cls("Parsek.V", meth("ToString", flags=virtual, ret="string"),
                 meth("op_Equality", flags="public hidebysig specialname static", ret="bool",
                      params="class Parsek.V a, class Parsek.V b"))
        result = self.check(il, "Parsek.V::ToString()", "object member or operator")
        self.assertEqual(rule_of(result, "Parsek.V::op_Equality(Parsek.V,Parsek.V)"), "object member or operator")

    def test_override_of_an_outside_method(self):
        il = cls("Parsek.Scenario", meth("OnLoad", flags="public hidebysig virtual instance",
                                        params="class ['Assembly-CSharp']ConfigNode node"),
                 extends="['Assembly-CSharp']ScenarioModule")
        self.check(il, "Parsek.Scenario::OnLoad(ConfigNode)", "overrides an outside method")

    def test_implementation_of_an_outside_interface(self):
        newslot = "public hidebysig newslot virtual final instance"
        il = (cls("Parsek.Res", meth("Dispose", flags=newslot), implements=["[mscorlib]System.IDisposable"])
              + cls("Parsek.ResX", meth("System.IDisposable.Dispose", flags="private hidebysig newslot virtual final instance"),
                    implements=["[mscorlib]System.IDisposable"]))
        result = self.check(il, "Parsek.Res::Dispose()", "implements an outside interface")
        self.assertEqual(rule_of(result, "Parsek.ResX::System.IDisposable.Dispose()"), "implements an outside interface")

    def test_dispatch_from_a_used_slot_and_not_from_an_unused_one(self):
        abstract = "public hidebysig newslot abstract virtual instance"
        impl = "public hidebysig newslot virtual final instance"
        il = (cls("Parsek.IThing", meth("Go", (), flags=abstract), meth("Idle", (), flags=abstract),
                  flags="public abstract auto ansi interface")
              + cls("Parsek.Thing", meth("Go", flags=impl), meth("Idle", flags=impl), ctor(),
                    implements=["Parsek.IThing"])
              + cls("Parsek.Explicit", meth("Parsek.IThing.Go", flags="private hidebysig newslot virtual final instance"),
                    implements=["Parsek.IThing"])
              + cls("Parsek.Base", meth("Run", flags="public hidebysig newslot virtual instance"))
              + cls("Parsek.Over", meth("Run", flags="public hidebysig virtual instance"), extends="Parsek.Base")
              + cls("Parsek.User", meth("Use", [
                  "ldnull", "callvirt   instance void Parsek.IThing::Go()",
                  "ldnull", "callvirt   instance void Parsek.Base::Run()", "ret"], attrs=ROOT)))
        result = self.check(il, "Parsek.Thing::Go()", "dispatch from a used slot")
        self.assertEqual(rule_of(result, "Parsek.Explicit::Parsek.IThing.Go()"), "dispatch from a used slot")
        self.assertEqual(rule_of(result, "Parsek.Over::Run()"), "dispatch from a used slot")
        self.assertEqual(rule_of(result, "Parsek.Thing::Idle()"), "uncalled")
        self.assertEqual(rule_of(result, "Parsek.IThing::Idle()"), "uncalled")

    def test_slot_with_a_used_implementation(self):
        il = (cls("Parsek.Shape", meth("Area", (), flags="public hidebysig newslot abstract virtual instance"),
                  flags="public abstract auto ansi beforefieldinit")
              + cls("Parsek.Square", meth("Area", flags="public hidebysig virtual instance"), extends="Parsek.Shape")
              + cls("Parsek.Circle", meth("Area", flags="public hidebysig virtual instance"), extends="Parsek.Shape")
              + cls("Parsek.Caller", meth("Use", ["ldnull", "call       instance void Parsek.Square::Area()", "ret"],
                                          attrs=ROOT)))
        result = self.check(il, "Parsek.Shape::Area()", "slot with a used implementation")
        # Kept for its implementation, the slot is not invoked: its other
        # implementations stay dead.
        self.assertEqual(rule_of(result, "Parsek.Circle::Area()"), "uncalled")

    def test_accessor_of_a_used_property(self):
        special = "public hidebysig specialname static"
        il = (cls("Parsek.P", meth("get_Value", ["ldc.i4.0", "ret"], flags=special, ret="int32"),
                  meth("set_Value", flags=special, params="int32 'value'"),
                  meth("get_Lost", ["ldc.i4.0", "ret"], flags=special, ret="int32"))
              + cls("Parsek.R", meth("Read", ["call       int32 Parsek.P::get_Value()", "pop", "ret"], attrs=ROOT)))
        result = self.check(il, "Parsek.P::set_Value(int32)", "accessor of a used property")
        self.assertEqual(rule_of(result, "Parsek.P::get_Lost()"), "uncalled")

    def test_constructor_of_a_used_type_and_of_an_unused_one(self):
        il = (cls("Parsek.Named", ctor()) + cls("Parsek.Orphan", ctor())
              + cls("Parsek.Namer", meth("Use", ["ldnull", "castclass  Parsek.Named", "pop", "ret"])))
        result = self.check(il, "Parsek.Named::.ctor()", "constructor of a used type")
        self.assertEqual(rule_of(result, "Parsek.Orphan::.ctor()"), "uncalled")

    def test_names_in_strings(self):
        il = (cls("Parsek.Co", meth("Tick"), meth("Start", ['ldstr      "Tick"', "pop", "ret"], attrs=ROOT))
              + cls("Parsek.Far", meth("Remote"), meth("Ghost"))
              + cls("Parsek.Reflector", meth("Find", ['ldstr      "Remote"', "pop", "ret"], attrs=ROOT))
              + cls("Parsek.DeadReflector", meth("Find", ['ldstr      "Ghost"', "pop", "ret"])))
        result = self.check(il, "Parsek.Co::Tick()", "named in a string of its own type")
        self.assertEqual(rule_of(result, "Parsek.Far::Remote()"), "named in a string elsewhere")
        # A string in dead code reflects nothing.
        self.assertEqual(rule_of(result, "Parsek.Far::Ghost()"), "uncalled")

    def test_compiler_generated(self):
        il = cls("Parsek.G", meth("EqualityContract",
                                  attrs=[attr("[mscorlib]System.Runtime.CompilerServices.CompilerGeneratedAttribute")]))
        self.check(il, "Parsek.G::EqualityContract()", "compiler-generated")

    def test_a_tooling_caller_is_a_caller_and_tooling_is_not_listed(self):
        il = cls("Parsek.Prod", meth("Hook")) + cls("Parsek.InGameTests.Probe", meth(
            "Run", [VOID_CALL % "Parsek.Prod::Hook", "ret"]), meth("Orphan"))
        result = analyse(il, tooling_types=("Parsek.InGameTests.Probe",))
        self.assertEqual(rule_of(result, "Parsek.Prod::Hook()"), "called")
        self.assertNotIn("Parsek.InGameTests.Probe::Orphan()", result["uncalled"]["uncalled"])

    def test_the_test_assembly_splits_the_list(self):
        il = cls("Parsek.Svc", meth("Dead"), meth("OnlyTested"), meth("SeedForTesting"))
        tests_il = ".assembly Parsek.Tests\n{\n}\n" + cls("Parsek.Tests.SvcTests", meth("Fact", [
            "call       void [Parsek]Parsek.Svc::OnlyTested()",
            "call       void [Parsek]Parsek.Svc::SeedForTesting()", "ret"]))
        result = analyse(il, tests_il)
        dead = result["uncalled"]
        self.assertEqual(dead["noCaller"], ["Parsek.Svc::Dead()"])
        self.assertEqual(dead["testOnly"], ["Parsek.Svc::OnlyTested()", "Parsek.Svc::SeedForTesting()"])
        self.assertEqual(dead["testOnlyBySuffix"], {"ForTesting": 1, "other": 1})
        # The ratchet's set reads Parsek.dll alone and leaves hooks by name out.
        self.assertEqual(result["gates"]["uncalledInAssembly"], ["Parsek.Svc::Dead()", "Parsek.Svc::OnlyTested()"])


class DeletingDeadCodeTests(unittest.TestCase):
    """Removing a dead method can never raise the dead count: every step of
    the fixpoint reads only live methods."""

    def test_on_a_chain_and_a_dead_reflector(self):
        il = (cls("Parsek.Chain", meth("Head", [VOID_CALL % "Parsek.Chain::Middle", VOID_CALL % "Parsek.Chain::Side",
                                                "ret"]),
                  meth("Middle", [VOID_CALL % "Parsek.Chain::Tail", "ret"]), meth("Tail"), meth("Side"))
              + cls("Parsek.Far", meth("Ghost"))
              + cls("Parsek.DeadReflector", meth("Find", ['ldstr      "Ghost"', "pop", "ret"])))
        facts = facts_of(il)
        before = dead_count(facts)
        self.assertEqual(before, 6)
        for key in ilanalysis.uncalled(ilanalysis.Index(facts, ("Tools",)), CONFIG)["uncalled"]:
            with self.subTest(key=key):
                self.assertLessEqual(dead_count(without(facts, key)), before - 1)

    def test_on_the_verbatim_fixture(self):
        parsed = test_ilfacts.fixture_parse()
        facts = ilfacts.build(parsed, {path: {"Core"} for path in parsed["typeInfo"]})
        dead = ilanalysis.uncalled(ilanalysis.Index(facts, ("Tools",)), CONFIG)["uncalled"]
        self.assertTrue(dead)
        before = dead_count(facts)
        for key in dead:
            with self.subTest(key=key):
                self.assertLessEqual(dead_count(without(facts, key)), before)


class StaticStateTests(unittest.TestCase):
    LIST = "class [mscorlib]System.Collections.Generic.List`1<string>"

    def build(self):
        fields = "\n".join([
            "  .field public static int32 Counter",
            "  .field public static int32 Quiet",
            "  .field public static int32 Version",
            "  .field public static int32 Inner",
            "  .field public static initonly %s Items" % self.LIST,
            "  .field public static initonly %s Table" % self.LIST,
            "  .field public static initonly string[] Names",
            "  .field public static literal int32 Max = int32(0x00000005)",
            "  .field private static int32 '<Mode>k__BackingField'",
        ])
        add = "callvirt   instance void %s::Add(!0)" % self.LIST
        owner = cls(
            "Parsek.Store",
            fields,
            meth(".cctor", ["ldsfld     %s Parsek.Store::Table" % self.LIST, 'ldstr      "x"', add, "ret"],
                 flags="private hidebysig specialname rtspecialname static"),
            meth("Bump", ["ldc.i4.1", "stsfld     int32 Parsek.Store::Quiet", "ret"]),
            meth("set_Mode", ["ldarg.0", "stsfld     int32 Parsek.Store::'<Mode>k__BackingField'", "ret"],
                 flags="public hidebysig specialname static", params="int32 'value'"),
            # A nested type of the owner is the owner: its write does not count.
            cls("Parsek.Store/Nest", meth("Set", ["ldc.i4.5", "stsfld     int32 Parsek.Store::Inner", "ret"]),
                flags="nested public auto ansi beforefieldinit").replace(".class nested public auto ansi "
                                                                         "beforefieldinit Parsek.Store/Nest",
                                                                         ".class nested public auto ansi "
                                                                         "beforefieldinit Nest"),
        )
        other = cls(
            "Parsek.Other",
            meth("Poke", [
                "ldc.i4.2", "stsfld     int32 Parsek.Store::Counter",
                "ldsfld     %s Parsek.Store::Items" % self.LIST, 'ldstr      "y"', add,
                "ldc.i4.3", "call       void Parsek.Store::set_Mode(int32)",
                # An element store whose VALUE is the static is no mutation of it.
                "ldnull", "ldc.i4.0", "ldsfld     string[] Parsek.Store::Names", "stelem.ref",
                # `Store.Version.ToString()` takes the address to read it: no write.
                "ldsflda    int32 Parsek.Store::Version",
                "call       instance string [mscorlib]System.Int32::ToString()", "pop", "ret"]),
            # A type nested in ANOTHER type is another type: its write counts.
            cls("Parsek.Other/Nest", meth("Set", ["ldc.i4.6", "stsfld     int32 Parsek.Store::Quiet", "ret"]),
                flags="nested public auto ansi beforefieldinit").replace(".class nested public auto ansi "
                                                                         "beforefieldinit Parsek.Other/Nest",
                                                                         ".class nested public auto ansi "
                                                                         "beforefieldinit Nest"),
        )
        tool = cls("Parsek.InGameTests.Poker", meth("Poke", ["ldc.i4.4", "stsfld     int32 Parsek.Store::Quiet", "ret"]))
        return analyse(owner + other + tool, tooling_types=("Parsek.InGameTests.Poker",))["statics"]

    def test_rows(self):
        statics = self.build()
        rows = statics["fields"]
        self.assertNotIn("Parsek.Store::Max", rows)
        self.assertEqual(sorted(k for k, r in rows.items() if r["reassignable"]), [
            "Parsek.Store::<Mode>k__BackingField", "Parsek.Store::Counter", "Parsek.Store::Inner",
            "Parsek.Store::Quiet", "Parsek.Store::Version"])
        # Mutated by Add outside the static constructor; Table only inside it.
        self.assertTrue(rows["Parsek.Store::Items"]["mutated"])
        self.assertFalse(rows["Parsek.Store::Table"]["mutated"])
        self.assertFalse(rows["Parsek.Store::Names"]["mutated"])
        self.assertEqual(rows["Parsek.Store::Items"]["mutatedElsewhereBy"], ["Parsek.Other::Poke()"])

    def test_written_by_another_production_type(self):
        statics = self.build()
        # stsfld from Other, from a type nested in Other, and a static
        # auto-property setter Other calls; the owner's own write (its nested
        # type's included), the tooling write and Other's address read of
        # Version do not count.
        self.assertEqual(sorted(statics["crossTypeWrites"]), [
            "Parsek.Store::<Mode>k__BackingField", "Parsek.Store::Counter", "Parsek.Store::Quiet"])
        self.assertEqual(statics["crossTypeWrites"]["Parsek.Store::Quiet"], ["Parsek.Other/Nest::Set()"])
        self.assertEqual(statics["byModule"]["Core"]["writtenElsewhere"], 3)
        self.assertEqual(statics["byType"]["Parsek.Store"]["reassignable"], 5)

    def build_holder(self):
        holder = "Parsek.Held/ColdResetState"
        state = "ldsfld     class %s Parsek.Held::state" % holder
        nested = cls("Parsek.Held/ColdResetState",
                     "  .field assembly int32 Mode",
                     "  .field assembly int32 Other",
                     ctor(),
                     flags="nested private auto ansi sealed beforefieldinit").replace(
            ".class nested private auto ansi sealed beforefieldinit Parsek.Held/ColdResetState",
            ".class nested private auto ansi sealed beforefieldinit ColdResetState")
        setter = "public hidebysig specialname static"
        owner = cls(
            "Parsek.Held",
            "  .field private static class %s state" % holder,
            "  .field private static int32 Loose",
            # A setter over the holder: the property is the write.
            meth("set_Mode", [state, "ldarg.0", "stfld      int32 %s::Mode" % holder, "ret"],
                 flags=setter, params="int32 'value'"),
            # A static setter that does not read the holder is no holder write.
            meth("set_Plain", ["ret"], flags=setter, params="int32 'value'"),
            # A method that assigns a holder field is a call, not a write.
            meth("Bump", [state, "ldc.i4.1", "stfld      int32 %s::Other" % holder, "ret"]),
            # The swap is the owner's own write of its holder static.
            meth("Reset", ["newobj     instance void %s::.ctor()" % holder,
                           "stsfld     class %s Parsek.Held::state" % holder, "ret"]),
            meth("Own", ["ldc.i4.7", "call       void Parsek.Held::set_Mode(int32)", "ret"]),
            nested,
        )
        # A static setter of a type with no holder is no write either.
        bare = cls("Parsek.Bare", meth("set_Mode", ["ret"], flags=setter, params="int32 'value'"))
        other = cls("Parsek.Caller", meth("Poke", [
            "ldc.i4.1", "call       void Parsek.Held::set_Mode(int32)",
            "ldc.i4.2", "call       void Parsek.Held::set_Plain(int32)",
            "call       void Parsek.Held::Bump()",
            "call       void Parsek.Held::Reset()",
            "ldc.i4.3", "call       void Parsek.Bare::set_Mode(int32)", "ret"]))
        tool = cls("Parsek.InGameTests.Poker",
                   meth("Poke", ["ldc.i4.4", "call       void Parsek.Held::set_Mode(int32)", "ret"]))
        return analyse(owner + bare + other + tool, tooling_types=("Parsek.InGameTests.Poker",))["statics"]

    def test_a_holder_property_setter_called_from_another_type_is_a_write(self):
        statics = self.build_holder()
        # Only the holder setter Caller calls; not the owner's own call, the
        # tooling call, the setter that does not read the holder, the method
        # that assigns a holder field, or the holder-less type's setter.
        self.assertEqual(sorted(statics["crossTypeWrites"]), ["Parsek.Held::Mode"])
        self.assertEqual(statics["crossTypeWrites"]["Parsek.Held::Mode"], ["Parsek.Caller::Poke()"])
        row = statics["fields"]["Parsek.Held::Mode"]
        self.assertTrue(row["holderProperty"])
        # The property row adds a write, not a reassignable static: the holder
        # static is the one the type owns.
        self.assertFalse(row["reassignable"])
        self.assertNotIn("Parsek.Held::Plain", statics["fields"])
        self.assertEqual(statics["byType"]["Parsek.Held"]["reassignable"], 2)
        self.assertEqual(statics["byType"]["Parsek.Held"]["writtenElsewhere"], 1)

    def test_a_holder_property_written_only_by_its_owner_is_no_cross_write(self):
        statics = self.build_holder()
        own_only = {k: v for k, v in statics["fields"].items() if v.get("holderProperty")}
        self.assertEqual(sorted(own_only), ["Parsek.Held::Mode"])
        # The holder store alone: its own call to the setter is no cross write.
        statics = analyse(
            cls("Parsek.Held",
                "  .field private static class Parsek.Held/ColdResetState state",
                meth("set_Mode", ["ldsfld     class Parsek.Held/ColdResetState Parsek.Held::state", "ldarg.0",
                                  "stfld      int32 Parsek.Held/ColdResetState::Mode", "ret"],
                     flags="public hidebysig specialname static", params="int32 'value'"),
                meth("Own", ["ldc.i4.7", "call       void Parsek.Held::set_Mode(int32)", "ret"]),
                cls("Parsek.Held/ColdResetState", "  .field assembly int32 Mode", ctor(),
                    flags="nested private auto ansi sealed beforefieldinit").replace(
                    ".class nested private auto ansi sealed beforefieldinit Parsek.Held/ColdResetState",
                    ".class nested private auto ansi sealed beforefieldinit ColdResetState")))["statics"]
        self.assertEqual(statics["crossTypeWrites"], {})
        self.assertEqual(statics["fields"]["Parsek.Held::Mode"]["writtenElsewhereBy"], [])

    def test_an_address_taken_elsewhere_is_reported_not_gated(self):
        statics = self.build()
        rows = statics["fields"]
        self.assertEqual(rows["Parsek.Store::Version"]["addressTakenElsewhereBy"], ["Parsek.Other::Poke()"])
        self.assertEqual(rows["Parsek.Store::Version"]["writtenElsewhereBy"], [])
        self.assertEqual(statics["byModule"]["Core"]["addressTakenElsewhere"], 1)


class ComplexityAndCouplingTests(unittest.TestCase):
    def test_complexity_folds_generated_code_and_the_gate_merges_overloads(self):
        branches = ["ldarg.0", "brtrue.s   IL_0000"] * 25
        il = cls("Parsek.Big", meth("Run", branches + ["ret"], params="bool a"),
                 meth("Run", branches + ["ret"], params="int32 a"), meth("Small", ["ret"]))
        result = analyse(il)
        self.assertEqual(result["complexity"]["atLeast"], {20: 2, 50: 0, 100: 0})
        il = cls("Parsek.Big", meth("Run", branches * 2 + ["ret"], params="bool a"),
                 meth("Run", branches * 2 + ["ret"], params="int32 a"))
        result = analyse(il)
        self.assertEqual(result["gates"]["complexity50"], ["Parsek.Big::Run"])
        self.assertEqual(result["complexity"]["methods"][0]["complexity"], 51)

    def test_the_gate_and_the_watch_band_include_their_edges(self):
        def at(decisions):
            return meth("D%d" % decisions, ["ldarg.0", "brtrue.s   IL_0000"] * decisions + ["ret"], params="bool a")
        gate = ilanalysis.COMPLEXITY_GATE
        low = gate - ilanalysis.COMPLEXITY_WATCH_BAND
        result = analyse(cls("Parsek.Edge", at(gate - 1), at(gate - 2), at(low - 1), at(low - 2)))
        # decisions + 1: D49 is at the gate, D48 just under it, D44 at the band's floor.
        self.assertEqual(result["gates"]["complexity50"], ["Parsek.Edge::D%d" % (gate - 1)])
        self.assertEqual(result["gates"]["complexityWatch"],
                         ["Parsek.Edge::D%d" % (low - 1), "Parsek.Edge::D%d" % (gate - 2), "Parsek.Edge::D%d" % (gate - 1)])

    def test_the_fixture_folds_lambda_decisions(self):
        facts = ilfacts.build(test_ilfacts.fixture_parse())
        key = "Parsek.HeaviestSpawnBuildTypeExtensions::ToLogToken(Parsek.HeaviestSpawnBuildType)"
        self.assertEqual(ilanalysis.complexity(facts["methods"][key]), 4)
        # Emit's own body has no decision; its iterator's MoveNext has four.
        emit = facts["methods"]["Parsek.MapRender.TracedPhase::Emit(Parsek.MapRender.SampleContext)"]
        self.assertEqual((emit["decisions"], ilanalysis.complexity(emit)), (0, 5))

    def test_game_reach_follows_calls_and_dispatch_and_stops_at_seams(self):
        abstract = "public hidebysig newslot abstract virtual instance"
        il = (cls("Parsek.ILive", meth("Touch", (), flags=abstract), flags="public abstract auto ansi interface")
              + cls("Parsek.Live", meth("Touch", ["call       class ['Assembly-CSharp']FlightGlobals"
                                                  " ['Assembly-CSharp']FlightGlobals::get_fetch()", "pop", "ret"],
                                        flags="public hidebysig newslot virtual final instance"),
                    implements=["Parsek.ILive"])
              + cls("Parsek.Uses", meth("ViaInterface", ["ldnull", "callvirt   instance void Parsek.ILive::Touch()", "ret"]),
                    meth("ViaLog", [VOID_CALL % "Parsek.ParsekLog::Info", "ret"]),
                    meth("Math", ["call       valuetype [UnityEngine.CoreModule]UnityEngine.Vector3"
                                  " [UnityEngine.CoreModule]UnityEngine.Vector3::get_zero()", "pop", "ret"]),
                    meth("Euler", ["call       valuetype [UnityEngine.CoreModule]UnityEngine.Quaternion"
                                   " [UnityEngine.CoreModule]UnityEngine.Quaternion::Euler(float32,float32,float32)",
                                   "pop", "ret"]),
                    meth("TakesPart", params="class ['Assembly-CSharp']Part p"),
                    meth("Caller", [VOID_CALL % "Parsek.Uses::TakesPart", "ret"]))
              + cls("Parsek.ParsekLog", meth("Info", ["call       class ['Assembly-CSharp']FlightGlobals"
                                                     " ['Assembly-CSharp']FlightGlobals::get_fetch()", "pop", "ret"])))
        index = ilanalysis.Index(facts_of(il))
        direct, reach = ilanalysis.game_reach(index, CONFIG)
        self.assertIn("Parsek.Live::Touch()", direct)
        self.assertIn("Parsek.Uses::ViaInterface()", reach)
        self.assertIn("Parsek.ParsekLog::Info()", direct)
        self.assertNotIn("Parsek.Uses::ViaLog()", reach)  # not followed
        self.assertNotIn("Parsek.Uses::Math()", reach)  # an inert value type
        self.assertIn("Parsek.Uses::Euler()", direct)  # a live member of an inert type
        self.assertIn("Parsek.Uses::TakesPart(Part)", direct)  # the signature counts
        self.assertNotIn("Parsek.Uses::Caller()", reach)  # a TakesPart(null) call passes no Part

    def test_module_shares(self):
        il = (cls("Parsek.A", meth("Live", ["call       class ['Assembly-CSharp']FlightGlobals"
                                            " ['Assembly-CSharp']FlightGlobals::get_fetch()", "pop", "ret"]),
                  meth("Pure", ["ldc.i4.0", "pop", "ret"])))
        coupling = analyse(il)["coupling"]
        self.assertAlmostEqual(coupling["byModule"]["Core"]["share"], 0.5)

    def test_the_fixture_patch_reaches_the_game(self):
        facts = ilfacts.build(test_ilfacts.fixture_parse())
        _direct, reach = ilanalysis.game_reach(ilanalysis.Index(facts), CONFIG)
        self.assertIn("Parsek.Patches.GhostOrbitDominantBodyPatch::Prefix(OrbitDriver,bool&)", reach)
        self.assertNotIn("Parsek.Logistics.RouteIds::Short(string)", reach)


class TestReachTests(unittest.TestCase):
    def test_direct_calls_and_dispatch_are_credited(self):
        abstract = "public hidebysig newslot abstract virtual instance"
        branches = ["ldarg.0", "brtrue.s   IL_0000"] * 31
        il = (cls("Parsek.IJob", meth("Do", (), flags=abstract), flags="public abstract auto ansi interface")
              + cls("Parsek.Job", meth("Do", flags="public hidebysig newslot virtual final instance"),
                    implements=["Parsek.IJob"])
              + cls("Parsek.Hard", meth("Tangle", branches + ["ret"], params="bool a"), meth("Easy")))
        tests_il = cls("Parsek.Tests.T", meth("Fact", [
            "ldnull", "callvirt   instance void [Parsek]Parsek.IJob::Do()",
            "call       void [Parsek]Parsek.Hard::Easy()", "ret"]))
        reach = analyse(il, tests_il)["testReach"]
        row = reach["byModule"]["Core"]
        self.assertEqual((row["methods"], row["reachedMethods"]), (4, 3))
        self.assertEqual([r["key"] for r in reach["untestedComplex"]], ["Parsek.Hard::Tangle(bool)"])
        self.assertEqual(reach["unmatchedTestCalls"], [])

    def test_direct_test_callers_are_counted_per_test_method(self):
        abstract = "public hidebysig newslot abstract virtual instance"
        il = (cls("Parsek.IJob", meth("Do", (), flags=abstract), flags="public abstract auto ansi interface")
              + cls("Parsek.Job", meth("Do", flags="public hidebysig newslot virtual final instance"),
                    implements=["Parsek.IJob"])
              + cls("Parsek.Other", meth("Do", flags="public hidebysig newslot virtual final instance"),
                    implements=["Parsek.IJob"])
              + cls("Parsek.Calc", meth("Add"), meth("Unused"))
              + cls("Parsek.Idle", meth("Never")))
        job = "callvirt   instance void [Parsek]Parsek.IJob::Do()"
        add = "call       void [Parsek]Parsek.Calc::Add()"
        tests_il = cls("Parsek.Tests.T",
                       # Calls Add twice: one test method, one caller.
                       meth("One", [add, add, "ret"]),
                       meth("Two", [add, "ldnull", job, "ret"]),
                       # A call on the concrete type credits only that implementation.
                       meth("Three", ["ldnull", "callvirt   instance void [Parsek]Parsek.Job::Do()", "ret"]))
        reach = analyse(il, tests_il)["testReach"]
        self.assertEqual(reach["testCallers"], {
            "Parsek.Calc::Add()": 2,
            # The interface call credits the slot and both implementations.
            "Parsek.IJob::Do()": 1, "Parsek.Other::Do()": 1, "Parsek.Job::Do()": 2,
        })
        self.assertEqual(reach["types"], {"production": 5, "reached": 4})
        # The yes / no reach is what it was: the count's keys.
        self.assertEqual(reach["byModule"]["Core"]["reachedMethods"], 4)

    def test_the_score_is_monotone_in_each_input(self):
        score = ilanalysis.risk_score
        self.assertEqual(score(10, 0, 0), 20)
        self.assertEqual(score(10, 1, 0), 10)
        self.assertEqual(score(10, 5, 0), score(10, 1, 0))
        self.assertEqual(score(10, 1, 10), 15)
        self.assertEqual(score(10, 0, 20), 40)
        # Capped: more commits than the cap add nothing more.
        self.assertEqual(score(10, 0, 500), score(10, 0, ilanalysis.RISK_CHURN_CAP))
        self.assertEqual(score(10, 0, None), score(10, 0, 0))
        # Coverage: not measured is no factor; fully covered keeps a fifth.
        self.assertEqual(score(10, 0, 0, None), score(10, 0, 0, 0.0))
        self.assertAlmostEqual(score(10, 0, 0, 1.0), 4.0)
        self.assertAlmostEqual(score(10, 0, 0, 0.5), 12.0)
        for decisions in range(0, 40, 7):
            for commits in range(0, 30, 3):
                for share in (None, 0.0, 0.3, 0.9):
                    with self.subTest(decisions=decisions, commits=commits, share=share):
                        self.assertLessEqual(score(decisions, 1, commits, share), score(decisions, 0, commits, share))
                        self.assertLessEqual(score(decisions, 0, commits, share),
                                             score(decisions + 1, 0, commits, share))
                        self.assertLessEqual(score(decisions, 0, commits, share),
                                             score(decisions, 0, commits + 1, share))
                        self.assertLessEqual(score(decisions, 0, commits, (share or 0) + 0.1),
                                             score(decisions, 0, commits, share))

    @staticmethod
    def risk_input(coverage=None):
        def method(key, decisions):
            return {"key": key, "module": "Core", "complexity": decisions + 1, "ownComplexity": decisions + 1,
                    "instructions": 10}

        return {
            "complexity": {"methods": [method("P.Big::Tested()", 40), method("P.Mid::Untested()", 25),
                                       method("P.Hot::Churned()", 18), method("P.Big::Sibling()", 12),
                                       method("P.Flat::Leaf()", 0)]},
            "testReach": {"testCallers": {"P.Big::Tested()": 3}},
            "coverage": coverage,
        }

    CHURN = {"since": "2025-05-01", "commits": 300, "typeCommits": {"P.Hot": 40, "P.Big": 2, "P.Mid": 0}}

    def test_the_risk_table_ranks_by_score_and_shows_its_inputs(self):
        result = self.risk_input()
        risk = ilanalysis.risk_table(result, self.CHURN)
        # Not measured: Mid 25 x 2 x 1 = 50; Hot 18 x 2 x 2 = 72; Big::Tested 40 x 1 x 1.1 = 44;
        # Big::Sibling 12 x 2 x 1.1 = 26.4; a method with no decision is no candidate.
        self.assertEqual([r["key"] for r in risk["rows"]],
                         ["P.Hot::Churned()", "P.Mid::Untested()", "P.Big::Tested()", "P.Big::Sibling()"])
        self.assertEqual([r["score"] for r in risk["rows"]], [72.0, 50.0, 44.0, 26.4])
        self.assertEqual(risk["candidates"], 4)
        sibling = risk["rows"][3]
        self.assertEqual((sibling["testCallers"], sibling["typeReached"], sibling["fileCommits"],
                          sibling["lineShare"], sibling["lineShareOf"]), (0, True, 2, None, None))
        self.assertEqual(risk["rows"][0]["typeReached"], False)
        self.assertIn("since 2025-05-01", ilanalysis.risk_explanation(risk))
        self.assertIn("not measured", ilanalysis.risk_explanation(risk))
        # Without history the commits column is blank and the ranking falls back to the rest.
        bare = ilanalysis.risk_table(result, None, top=2)
        self.assertEqual([r["key"] for r in bare["rows"]], ["P.Mid::Untested()", "P.Big::Tested()"])
        self.assertIsNone(bare["rows"][0]["fileCommits"])
        self.assertIn("no history", ilanalysis.risk_explanation(bare))
        self.assertIsNone(ilanalysis.risk_table({"testReach": None, "complexity": result["complexity"]}))

    def test_coverage_lowers_the_score_with_the_method_share_before_the_type_share(self):
        # Type coverage only: Big's two methods take 1 - 0.8 x 0.75 = 0.4,
        # Tested 44 -> 17.6, Sibling 26.4 -> 10.56; the rest are not measured.
        typed = ilanalysis.risk_table(self.risk_input({"byType": {"P.Big": 0.75}, "byMethod": {}}), self.CHURN)
        self.assertEqual([(r["key"], r["score"]) for r in typed["rows"]],
                         [("P.Hot::Churned()", 72.0), ("P.Mid::Untested()", 50.0), ("P.Big::Tested()", 17.6),
                          ("P.Big::Sibling()", 10.56)])
        self.assertEqual([(r["lineShare"], r["lineShareOf"]) for r in typed["rows"]],
                         [(None, None), (None, None), (0.75, "type"), (0.75, "type")])
        self.assertIn("its type's line share", ilanalysis.risk_explanation(typed))
        # Method shares win over the type's: Sibling ran no line (26.4 again), Mid
        # ran every line (50 x 0.2 = 10), and the order turns over.
        methods = ilanalysis.risk_table(self.risk_input({"byType": {"P.Big": 0.75},
                                                         "byMethod": {"P.Big::Sibling": 0.0, "P.Mid::Untested": 1.0}}),
                                        self.CHURN)
        self.assertEqual([(r["key"], r["score"]) for r in methods["rows"]],
                         [("P.Hot::Churned()", 72.0), ("P.Big::Sibling()", 26.4), ("P.Big::Tested()", 17.6),
                          ("P.Mid::Untested()", 10.0)])
        self.assertEqual([(r["lineShare"], r["lineShareOf"]) for r in methods["rows"]],
                         [(None, None), (0.0, "method"), (0.75, "type"), (1.0, "method")])
        self.assertEqual([ilanalysis.line_share_text(r) for r in methods["rows"]], ["-", "0%", "75% type", "100%"])
        self.assertIn("1 - 0.8 x line share", ilanalysis.risk_explanation(methods))
        self.assertIn("the method's line share", ilanalysis.risk_explanation(methods))
        self.assertIn("75% type", "\n".join(ilanalysis.format_risk(methods)))
        self.assertIn("75% <i>type</i>", "\n".join(archview._atlas_risk(methods)))

    def test_the_report_carries_the_risk_table_and_the_cli_prints_its_top(self):
        branches = ["ldarg.0", "brtrue.s   IL_0000"] * 3
        il = cls("Parsek.Hard", meth("Tangle", branches + ["ret"], params="bool a"), meth("Easy"))
        tests_il = cls("Parsek.Tests.T", meth("Fact", ["call       void [Parsek]Parsek.Hard::Easy()", "ret"]))
        result = analyse(il, tests_il)
        rows = result["testReach"]["risk"]["rows"]
        self.assertEqual([(r["key"], r["decisions"], r["testCallers"]) for r in rows],
                         [("Parsek.Hard::Tangle(bool)", 3, 0)])
        text = ilanalysis.format_report(result)
        self.assertIn("where a test is worth most", text)
        self.assertIn("Parsek.Hard::Tangle", text)
        self.assertIn("Where a test is worth most", archview._atlas_code_facts(result))

    def test_type_churn_is_the_busiest_file_of_the_type(self):
        table = {"Parsek.Flight": ["ParsekFlight.cs", "ParsekFlight.Merge.cs"],
                 "Parsek.Flight/Inner": ["ParsekFlight.Merge.cs"],
                 "Parsek.Box": ["Box.cs"]}
        commits = [{"files": ["ParsekFlight.cs", "ParsekFlight.Merge.cs"]}, {"files": ["ParsekFlight.cs"]},
                   {"files": ["ParsekFlight.cs"]}, {"files": ["ParsekFlight.Merge.cs", "Box.cs"]}]
        counts = ilanalysis.file_commit_counts(commits)
        self.assertEqual(counts, {"ParsekFlight.cs": 3, "ParsekFlight.Merge.cs": 2, "Box.cs": 1})
        churn = ilanalysis.type_commits(
            ["Parsek.Flight", "Parsek.Flight/Inner", "Parsek.Flight/Inner/Deeper", "Parsek.Box`1", "Parsek.Lost"],
            table, counts)
        # The max over the partial files (3), not the sum (5) nor the union (4);
        # a nested type undeclared in source takes its nearest declared enclosing
        # type's files; a generic arity is matched without it; no file, no entry.
        self.assertEqual(churn, {"Parsek.Flight": 3, "Parsek.Flight/Inner": 2, "Parsek.Flight/Inner/Deeper": 2,
                                 "Parsek.Box`1": 1})


class RatchetTests(unittest.TestCase):
    PINS = {
        "crossTypeStaticWrites": {"bound": 2, "keys": ["A::x", "A::y"]},
        "uncalledInAssembly": {"bound": 1, "keys": ["B::M()"]},
        "complexityWatch": {"keys": ["C::Big", "C::Huge", "C::Near"]},
    }

    def gates(self, **changes):
        out = {"crossTypeStaticWrites": ["A::x", "A::y"], "uncalledInAssembly": ["B::M()"],
               "complexity50": ["C::Big", "C::Huge"], "complexityWatch": ["C::Big", "C::Huge", "C::Near"]}
        out.update(changes)
        return out

    def test_the_pinned_tree_holds(self):
        self.assertEqual(ilanalysis.ratchet_problems(self.gates(), self.PINS), [])

    def test_a_rename_and_a_removal_do_not_red(self):
        for gates in (self.gates(crossTypeStaticWrites=["A::x", "A::renamed"]),
                      self.gates(crossTypeStaticWrites=["A::x"]), self.gates(uncalledInAssembly=[]),
                      self.gates(complexity50=["C::Big"])):
            with self.subTest(gates=gates):
                self.assertEqual(ilanalysis.ratchet_problems(gates, self.PINS), [])

    def test_a_rise_reds_naming_what_moved_and_how_to_repin(self):
        gates = self.gates(crossTypeStaticWrites=["A::x", "A::y", "D::z"], uncalledInAssembly=["B::M()", "E::N()"])
        problems = ilanalysis.ratchet_problems(gates, self.PINS, {"D::z": "written by F::G()"})
        self.assertEqual(len(problems), 2)
        self.assertIn("3, pinned bound 2 (+1)", problems[0])
        self.assertIn("D::z (written by F::G())", problems[0])
        self.assertIn("E::N()", problems[1])
        for problem in problems:
            self.assertIn("--write-pins", problem)

    def test_a_check_can_be_limited_to_one_ratchet(self):
        gates = self.gates(crossTypeStaticWrites=["A::x", "A::y", "D::z"], complexity50=["C::New"])
        self.assertEqual(ilanalysis.ratchet_problems(gates, self.PINS, names={"uncalledInAssembly"}), [])
        self.assertEqual(len(ilanalysis.ratchet_problems(gates, self.PINS, names={"complexity50"})), 1)

    def test_a_new_complex_method_reds_even_when_another_left(self):
        problems = ilanalysis.ratchet_problems(self.gates(complexity50=["C::Big", "C::New"]), self.PINS)
        self.assertEqual(len(problems), 1)
        self.assertIn("C::New", problems[0])

    def test_a_method_in_the_watch_band_may_drift_to_the_gate(self):
        # A compiler that counts C::Near a decision or two higher does not red.
        self.assertEqual(ilanalysis.ratchet_problems(self.gates(complexity50=["C::Big", "C::Huge", "C::Near"]),
                                                     self.PINS), [])

    def test_rendered_pins_read_back(self):
        pins = tomllib.loads(ilanalysis.render_pins(self.gates(), "Parsek.dll", "2026-11-11"))
        self.assertEqual(pins["crossTypeStaticWrites"], self.PINS["crossTypeStaticWrites"])
        self.assertEqual(pins["complexityWatch"], self.PINS["complexityWatch"])
        self.assertEqual(ilanalysis.ratchet_problems(self.gates(), pins), [])

    def test_the_committed_pins_are_consistent(self):
        pins = ilanalysis.load_pins()
        for name in ("crossTypeStaticWrites", "uncalledInAssembly"):
            with self.subTest(pin=name):
                self.assertEqual(pins[name]["bound"], len(pins[name]["keys"]))
                self.assertEqual(len(set(pins[name]["keys"])), len(pins[name]["keys"]))
        self.assertTrue(pins["complexityWatch"]["keys"])

    def test_the_config_names_every_list_the_rules_read(self):
        for section, keys in {
            "coupling": ("game_assemblies", "inert_types", "live_members", "not_followed"),
            "statics": ("mutating_members",),
            "uncalled": ("ignored_attributes", "patch_type_attributes", "patch_hooks", "patch_methods",
                         "unity_messages", "object_members", "test_hook_suffixes"),
        }.items():
            for key in keys:
                with self.subTest(key=key):
                    self.assertTrue(CONFIG[section][key])


class AtlasTests(unittest.TestCase):
    def test_the_section_says_not_measured_without_facts(self):
        self.assertIn("Not measured", archview._atlas_code_facts(None))

    def test_the_section_renders_a_report(self):
        il = cls("Parsek.Svc", meth("Dead"), meth("Live", ["call       class ['Assembly-CSharp']FlightGlobals"
                                                         " ['Assembly-CSharp']FlightGlobals::get_fetch()", "pop", "ret"]))
        tests_il = cls("Parsek.Tests.T", meth("Fact", ["call       void [Parsek]Parsek.Svc::Live()", "ret"]))
        text = archview._atlas_code_facts(analyse(il, tests_il))
        for needle in ("Core", "Svc::Dead", "Static state", "Uncalled code", "Test reach"):
            self.assertIn(needle, text)


class WorkflowTests(unittest.TestCase):
    def test_the_compiled_il_step_runs_these_cells(self):
        # The ratchets below skip without PARSEK_ARCH_IL; the step that sets it
        # must discover this file too (test_semantic guards the step itself).
        steps = test_semantic.workflow_steps(test_semantic.WORKFLOW.read_text(encoding="utf-8"))
        runs = [run for _name, _keys, env, run in steps if IL_ENV in env and "scripts/arch" in run]
        patterns = [m.group(1) for run in runs for m in [re.search(r"-p\s+['\"]?([^'\"\s]+)", run)] if m]
        self.assertTrue(any(fnmatch.fnmatch("test_ilanalysis.py", p) for p in patterns), patterns)


@unittest.skipUnless(os.environ.get(IL_ENV), "%s is not set (CI sets it after the build)" % IL_ENV)
class RealTreeRatchetTests(unittest.TestCase):
    """The three ratchets over the built Debug Parsek.dll, pinned in facts_pins.toml."""

    @classmethod
    def setUpClass(cls):
        il_path = Path(os.environ[IL_ENV])
        if not il_path.is_file():
            raise AssertionError("%s=%s does not exist (build Parsek first)" % (IL_ENV, il_path))
        facts, tooling = test_ilfacts.real_tree_facts(il_path)
        cls.facts = (facts, tooling)
        cls.result = real_tree_report(il_path)
        cls.pins = ilanalysis.load_pins()
        cls.details = ilanalysis.gate_details(cls.result)
        report = io.StringIO()
        with contextlib.redirect_stdout(report):
            print(ilanalysis.format_report(cls.result, top=5))
            for line in ilanalysis.ratchet_slack(cls.result["gates"], cls.pins):
                print("  slack (re-pin to tighten): " + line)
        sys.stderr.write("\n" + report.getvalue() + "\n")

    def check(self, name):
        self.assertEqual(ilanalysis.ratchet_problems(self.result["gates"], self.pins, self.details, {name}), [])

    def test_statics_written_by_another_production_type(self):
        self.check("crossTypeStaticWrites")

    def test_no_new_method_at_complexity_50(self):
        self.check("complexity50")

    def test_uncalled_production_methods(self):
        self.check("uncalledInAssembly")

    def test_the_pinned_watch_band_covers_the_gate(self):
        self.assertFalse(set(self.result["gates"]["complexity50"]) - set(self.pins["complexityWatch"]["keys"]))

    def test_deleting_dead_code_never_raises_the_count(self):
        facts, tooling = self.facts
        index = ilanalysis.Index(facts, tooling)
        dead = ilanalysis.uncalled(index, CONFIG)["uncalled"]
        sole = sole_callers_of_several(index, dead)
        # A floor on the sample's cascade cases, not a pin: deleting dead code removes them
        # (the 2026-11-15 really-dead removal took three, 11 -> 8).
        self.assertGreaterEqual(len(sole), 8)
        step = max(1, len(dead) // 50)
        sample = sorted(set(sole) | set(dead[::step]))
        self.assertGreaterEqual(len(sample), 50)
        before = dead_count(facts, tooling)
        for key in sample:
            with self.subTest(key=key):
                self.assertLessEqual(dead_count(without(facts, key), tooling), before)

    def test_every_production_type_has_source_files_for_its_churn(self):
        # The risk table's commits column maps a type to its files through the
        # same scan that places it in a module (cached, so this re-reads nothing).
        facts, tooling = self.facts
        index = ilanalysis.Index(facts, tooling)
        table = ilfacts.source_type_files(test_semantic.REAL_SOURCE)
        missing = sorted(path for path in facts["types"] if index.production(path)
                         and not ilfacts.files_for(path, table))
        self.assertEqual(missing, [])

    def test_the_roots_keep_what_the_runtime_calls(self):
        listed = set(self.result["uncalled"]["uncalled"])
        for key in listed:
            name = key.split("::", 1)[1].split("(", 1)[0]
            with self.subTest(key=key):
                self.assertNotIn(name, (".cctor", "ToString", "Equals", "GetHashCode"))
        kept = self.result["uncalled"]["rootedBy"]
        self.assertTrue(kept["harmony patch method"])
        self.assertTrue(kept["unity message"])
        self.assertTrue(kept["dispatch from a used slot"])


if __name__ == "__main__":
    unittest.main()
