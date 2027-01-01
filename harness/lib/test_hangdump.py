"""The evidence taken of a frozen KSP before its kill (hangdump.py, tools/hang_dump.py)."""

import importlib.util
import os
import struct
import sys
import tempfile
import time
import unittest
import unittest.mock

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

import hangdump  # noqa: E402

_spec = importlib.util.spec_from_file_location(
    "parsek_hang_dump_test", os.path.join(HERE, "..", "tools", "hang_dump.py"))
hang_dump = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(hang_dump)

TEXT_RVA = 0x1000
MONO_BASE = 0x7FF800000000
COUNT_RVA, LIST_RVA = 0x9034, 0x9040


def _getter(disp, wide=True):
    return (b"\x48" if wide else b"") + b"\x8b\x41" + bytes([disp]) + b"\xc3"


def _rip(opcode, at, target):
    """An instruction of a 4-byte rip displacement placed at rva `at`."""
    return opcode + struct.pack("<i", target - (at + len(opcode) + 4))


def mono_dll(**changed):
    """A DLL file with the accessors of KSP 1.12.5's mono, byte for byte their shape."""
    code = {
        "mono_jit_info_get_code_start": _getter(0x10),
        "mono_jit_info_get_code_size": _getter(0x1C, wide=False),
        "mono_method_get_name": _getter(0x18),
        "mono_method_get_class": _getter(0x08),
        "mono_class_get_name": _getter(0x48),
        "mono_class_get_namespace": _getter(0x50),
        "mono_class_get_image": _getter(0x40),
        "mono_class_get_nesting_type": _getter(0x38),
        "mono_image_get_name": _getter(0x28),
        "mono_jit_info_get_method": (b"\x40\x53\x48\x83\xec\x20\xf7\x41\x20\x00\x00\x00\x02"
                                     b"\x48\x8b\xd9\x74\x20" + b"\x90" * 32 +
                                     b"\xf7\x43\x20\x00\x00\x00\x10"),
    }
    names = sorted(list(code) + ["mono_domain_get_by_id", "mono_jit_info_table_find"])
    rva = {n: TEXT_RVA + 0x100 * i for i, n in enumerate(names)}
    at = rva["mono_domain_get_by_id"]
    lead = b"\x48\x89\x5c\x24\x08\x57\x48\x83\xec\x20"
    body = lead + _rip(b"\x0f\xb7\x05", at + len(lead), COUNT_RVA) + b"\x3b\xf8\x7d\x0d"
    code["mono_domain_get_by_id"] = body + _rip(b"\x48\x8b\x05", at + len(body), LIST_RVA)
    code["mono_jit_info_table_find"] = (
        b"\x45\x33\xc9\x45\x8d\x41\x01\xe9\x04\x00\x00\x00" + b"\xcc" * 4
        + b"\x4c\x8b\xf9\x49\x8d\x8f\x48\x01\x00\x00\xc3")
    code.update(changed)

    size = 0x1000 * 9
    image = bytearray(0x400 + size)
    image[:2] = b"MZ"
    struct.pack_into("<I", image, 0x3C, 0x80)
    image[0x80:0x84] = b"PE\0\0"
    struct.pack_into("<H", image, 0x86, 1)
    struct.pack_into("<H", image, 0x94, 240)
    struct.pack_into("<H", image, 0x98, 0x20B)
    exports = 0x6000
    struct.pack_into("<I", image, 0x98 + 112, exports)
    struct.pack_into("<8sIIII", image, 0x98 + 240, b".text", size, TEXT_RVA, size, 0x400)

    def put(at_rva, raw):
        image[at_rva - TEXT_RVA + 0x400:at_rva - TEXT_RVA + 0x400 + len(raw)] = raw

    funcs, ptrs, ords, strings = exports + 0x100, exports + 0x200, exports + 0x300, exports + 0x400
    put(exports + 24, struct.pack("<IIII", len(names), funcs, ptrs, ords))
    for i, name in enumerate(names):
        put(rva[name], code[name])
        put(funcs + 4 * i, struct.pack("<I", rva[name]))
        put(ptrs + 4 * i, struct.pack("<I", strings))
        put(ords + 2 * i, struct.pack("<H", i))
        put(strings, name.encode() + b"\0")
        strings += len(name) + 1
    return bytes(image)


class FakeGame:
    """A sparse address space holding what the walk reads."""

    def __init__(self):
        self.pages = {}
        self.next = 0x10000000

    def put(self, address, raw):
        for i, b in enumerate(raw):
            page = self.pages.setdefault((address + i) // 4096, bytearray(4096))
            page[(address + i) % 4096] = b

    def alloc(self, raw):
        at, self.next = self.next, self.next + len(raw) + (16 - len(raw) % 16)
        self.put(at, raw)
        return at

    def text(self, s):
        return self.alloc(s.encode() + b"\0")

    def fields(self, size, **at):
        raw = bytearray(size)
        for key, (offset, value, fmt) in at.items():
            struct.pack_into(fmt, raw, offset, value)
        return self.alloc(bytes(raw))

    def read(self, address, size):
        page = self.pages.get(address // 4096)
        return bytes(page) if page is not None and size == 4096 else None

    def klass(self, image, namespace, name, nested_in=0):
        return self.fields(0x60, a=(0x38, nested_in, "<Q"), b=(0x40, image, "<Q"),
                           c=(0x48, self.text(name), "<Q"), d=(0x50, self.text(namespace), "<Q"))

    def jit_info(self, klass, name, start, size, flags=0):
        method = self.fields(0x20, a=(8, klass, "<Q"), b=(0x18, self.text(name), "<Q"))
        return self.fields(0x28, a=(0, method, "<Q"), b=(0x10, start, "<Q"),
                           c=(0x1C, size, "<I"), d=(0x20, flags, "<I"))

    def domain(self, chunks):
        refs = []
        for infos in chunks:
            raw = struct.pack("<IIQQ", 1, len(infos), 0, 0)
            refs.append(self.alloc(raw + b"".join(struct.pack("<Q", i) for i in infos)))
        table = self.alloc(struct.pack("<QII", 0, len(refs), 0)
                           + b"".join(struct.pack("<Q", r) for r in refs))
        domain = self.fields(0x150, a=(0x148, table, "<Q"))
        self.put(table, struct.pack("<Q", domain))
        return domain

    def publish(self, domains):
        listing = self.alloc(b"".join(struct.pack("<Q", d) for d in domains))
        self.put(MONO_BASE + LIST_RVA, struct.pack("<Q", listing))
        self.put(MONO_BASE + COUNT_RVA, struct.pack("<H", len(domains)))


CODE = 0x2A0000000


def game_with_methods():
    g = FakeGame()
    image = g.fields(0x30, a=(0x28, g.text(r"C:\KSP\GameData\Parallax\Parallax.dll"), "<Q"))
    outer = g.klass(image, "Parallax", "Loader")
    nested = g.klass(image, "", "<Load>d__3", nested_in=outer)
    child = g.domain([[g.jit_info(outer, "Wait", CODE, 0x100),
                       0,                                                   # an empty slot
                       g.alloc(struct.pack("<QQQ", 0, 0, CODE + 0x100) + b"\0" * 16)],  # tombstone
                      [g.jit_info(nested, "MoveNext", CODE + 0x200, 0x80),
                       g.jit_info(outer, "a trampoline", CODE + 0x300, 0x80, 0x10000000),
                       g.jit_info(outer, "still loading", CODE + 0x400, 0x80, 0x02000000)]])
    root = g.domain([[g.jit_info(outer, "InRoot", CODE + 0x1000, 0x40)]])
    g.publish([0, root, child])
    layout = hangdump.read_mono_layout(hangdump.PeImage(mono_dll()))
    memory = hangdump.Memory(g.read)
    return g, memory, hangdump.JitMap(memory, layout, MONO_BASE)


class LayoutTests(unittest.TestCase):
    def test_offsets_are_read_from_the_accessors(self):
        lay = hangdump.read_mono_layout(hangdump.PeImage(mono_dll()))
        self.assertEqual((LIST_RVA, COUNT_RVA, 0x148),
                         (lay.domain_list_rva, lay.domain_count_rva, lay.domain_jit_table))
        self.assertEqual((0x10, 0x1C, 0x20, 0x12000000),
                         (lay.jit_code_start, lay.jit_code_size, lay.jit_flags,
                          lay.jit_not_a_method))
        self.assertEqual((8, 0x18, 0x48, 0x50, 0x40, 0x38, 0x28),
                         (lay.method_class, lay.method_name, lay.class_name,
                          lay.class_namespace, lay.class_image, lay.class_nested_in,
                          lay.image_name))

    def test_a_wide_offset_is_read_too(self):
        wide = b"\x48\x8b\x81\xd8\x01\x00\x00\xc3"
        lay = hangdump.read_mono_layout(hangdump.PeImage(mono_dll(mono_image_get_name=wide)))
        self.assertEqual(0x1D8, lay.image_name)

    def test_a_dll_of_another_shape_is_refused(self):
        for change in ({"mono_method_get_name": b"\x40\x53\x48\x83\xec\x20\x48\x8b\x41\x18\xc3"},
                       {"mono_jit_info_table_find": b"\x33\xc0\xc3"},
                       {"mono_domain_get_by_id": b"\x33\xc0\xc3"},
                       {"mono_jit_info_get_method": b"\x48\x8b\x01\xc3"}):
            with self.assertRaises(hangdump.LayoutError, msg=str(change)):
                hangdump.read_mono_layout(hangdump.PeImage(mono_dll(**change)))

    def test_not_a_dll(self):
        for raw in (b"", b"MZ", b"text" * 100):
            with self.assertRaises(hangdump.LayoutError):
                hangdump.PeImage(raw)


class JitMapTests(unittest.TestCase):
    def test_names_from_every_domain(self):
        _, _, jit = game_with_methods()
        self.assertEqual((3, 2), (len(jit), jit.domains))
        self.assertEqual("Parallax.dll!Parallax.Loader:Wait+0x1c", jit.name_at(CODE + 0x1C))
        self.assertEqual("Parallax.dll!Parallax.Loader/<Load>d__3:MoveNext+0x0",
                         jit.name_at(CODE + 0x200))
        self.assertEqual("Parallax.dll!Parallax.Loader:InRoot+0x3f", jit.name_at(CODE + 0x103F))

    def test_no_name_between_methods_or_for_trampolines(self):
        _, _, jit = game_with_methods()
        for address in (0, CODE - 1, CODE + 0x100, CODE + 0x310, CODE + 0x410, CODE + 0x1040):
            self.assertIsNone(jit.name_at(address), hex(address))

    def test_unreadable_memory_gives_an_empty_map(self):
        layout = hangdump.read_mono_layout(hangdump.PeImage(mono_dll()))
        jit = hangdump.JitMap(hangdump.Memory(lambda a, n: None), layout, MONO_BASE)
        self.assertEqual(0, len(jit))
        self.assertIsNone(jit.name_at(CODE))

    def test_the_stack_scan_keeps_return_addresses_only(self):
        g, memory, jit = game_with_methods()
        g.put(CODE, b"\x90" * 0x1100)
        g.put(CODE + 0x1B, b"\xe8\x01\x02\x03\x04")         # a call ending at +0x20
        g.put(CODE + 0x23D, b"\x41\xff\xd3")                # call r11 ending at +0x240
        raw = struct.pack("<6Q", 5, CODE + 0x20, CODE + 0x50, CODE + 0x240, 2 ** 63, CODE + 0x800)
        self.assertEqual(
            [(0x7000 + 8, "Parallax.dll!Parallax.Loader:Wait+0x1f"),
             (0x7000 + 24, "Parallax.dll!Parallax.Loader/<Load>d__3:MoveNext+0x3f")],
            hangdump.scan_stack(raw + b"\1\2\3", 0x7000, jit, memory))

    def test_calls(self):
        for code in (b"\xe8\0\0\0\0", b"\xff\xd0", b"\x41\xff\xd3", b"\xff\x50\x18",
                     b"\xff\x54\x24\x08", b"\xff\x90\0\1\0\0", b"\xff\x15\0\1\0\0",
                     b"\xff\x94\x24\0\1\0\0"):
            self.assertTrue(hangdump.is_after_call(b"\x90" * (7 - len(code)) + code), code.hex())
        for code in (b"\x90" * 7, b"\xff\xe0", b"\xff\x60\x18", b""):
            self.assertFalse(hangdump.is_after_call(code), code.hex())


# The shape of cdb 10.0.26100's log for ".time;!runaway 3;lm;~*k 100;qd".
LISTING = """Opened log file 'x'
Debug session time: Fri Jan  1 06:02:07.694 2027 (UTC + 2:00)
 User Mode Time
  Thread       Time
    0:9a90     0 days 0:01:%(user)s
    1:1a54     0 days 0:00:00.000
 Kernel Mode Time
  Thread       Time
    0:9a90     0 days 0:00:01.000
    1:1a54     0 days 0:00:00.000
start             end                 module name
00007ffa`10000000 00007ffa`12000000   UnityPlayer   (export symbols)       UnityPlayer.dll
00007ffb`19430000 00007ffb`19690000   ntdll      (pdb symbols)          C:\\x\\ntdll.pdb

.  0  Id: 52ac.9a90 Suspend: 1 Teb: 00000023`ed5de000 Unfrozen
Child-SP          RetAddr               Call Site
00000023`ed8df078 00007ffa`10001234     ntdll!ZwWaitForMultipleObjects+0x14
00000023`ed8df080 00000002`a0000020     UnityPlayer!UnityMain+0x1111
00000023`ed8df370 00000000`00000000     0x00000002`a0000020

   1  Id: 52ac.1a54 Suspend: 1 Teb: 00000023`ed5e0000 Unfrozen "Loading.Worker"
 # Child-SP          RetAddr               Call Site
00 00000023`ed9df078 00007ffb`1650ab53     ntdll!ZwWaitForSingleObject+0x14
0:000> qd
"""


class ListingTests(unittest.TestCase):
    def listing(self, user="02.500"):
        return hangdump.parse_listing(LISTING % {"user": user})

    def test_threads_frames_cpu_and_modules(self):
        got = self.listing()
        self.assertEqual([(0, "9a90", 3), (1, "1a54", 1)],
                         [(t.index, t.tid, len(t.frames)) for t in got.threads])
        self.assertEqual({"9a90": 63.5, "1a54": 0.0}, got.cpu_seconds)
        self.assertEqual(["UnityPlayer", "ntdll"], [m[2] for m in got.modules])

    def test_a_mod_function_gets_its_name_and_a_unity_one_its_offset(self):
        _, _, jit = game_with_methods()
        got = self.listing()
        self.assertEqual(["ntdll!ZwWaitForMultipleObjects+0x14",
                          "UnityPlayer!UnityMain+0x1111  [UnityPlayer+0x1234]",
                          "Parallax.dll!Parallax.Loader:Wait+0x1f"],
                         hangdump.frame_lines(got.threads[0], got, jit))
        self.assertEqual("0x00000002`a0000020",
                         hangdump.frame_lines(got.threads[0], got, None)[2])

    def test_report_tells_a_wait_from_a_loop(self):
        for user, word in (("02.500", "WAITS"), ("07.000", "RUNS"), ("02.900", "mostly waits")):
            text = hangdump.format_report(
                {"run": "r"}, [self.listing(), self.listing(user)], 10.0, None, "none",
                {"9a90": [(0x7008, "A!B:C+0x1")]})
            self.assertIn(word, text)
            self.assertIn("thread 0 9a90 (main)", text)
            self.assertIn("    000000007008 A!B:C+0x1", text)
            self.assertIn("threads whose stack changed between the listings: none", text)

    def test_no_listing_still_gives_a_report(self):
        text = hangdump.format_report({"run": "r"}, [], 0.0, None, "no names", {})
        self.assertIn("compiled methods: no names", text)
        self.assertEqual("no threads listed",
                         hangdump.main_thread_summary(hangdump.Listing(), None, []))


class DecisionTests(unittest.TestCase):
    def test_frozen_is_both_logs_silent(self):
        self.assertEqual((True, 60.0), hangdump.is_frozen(1000.0, [900.0, 940.0]))
        self.assertEqual((False, 10.0), hangdump.is_frozen(1000.0, [900.0, 990.0]))
        self.assertEqual((True, 100.0), hangdump.is_frozen(1000.0, [900.0, None]))
        self.assertEqual((False, 0.0), hangdump.is_frozen(1000.0, [None, None]))

    def test_a_full_dump_only_on_request_and_with_room(self):
        gb = 2 ** 30
        self.assertEqual("small", hangdump.dump_choice(False, 500 * gb, None))
        self.assertEqual("full", hangdump.dump_choice(True, 40 * gb, 17 * gb))
        self.assertEqual("small", hangdump.dump_choice(True, 32 * gb, 17 * gb))
        self.assertEqual("small", hangdump.dump_choice(True, 500 * gb, None))
        self.assertEqual("none", hangdump.dump_choice(False, gb, None))

    def test_label(self):
        self.assertEqual("2027-01-01_0347_RSC-19", hangdump.safe_label("2027-01-01_0347_RSC-19"))
        self.assertEqual("a-b", hangdump.safe_label("../a\\b"))
        self.assertEqual("ksp", hangdump.safe_label(""))


class ShellTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(__import__("shutil").rmtree, self.tmp, True)
        self.lines = []

    def log(self, level, message):
        self.lines.append("%s %s" % (level, message))

    def frozen(self, age, platform="win32", capture=None, env=None):
        path = os.path.join(self.tmp, "KSP.log")
        with open(path, "w") as handle:
            handle.write("x")
        os.utime(path, (time.time() - age,) * 2)
        calls = []

        def default(pid, instance, out, log, header):
            calls.append((pid, out, header["killReason"]))
            return os.path.join(out, "report.txt")
        with unittest.mock.patch.object(hang_dump.sys, "platform", platform), \
                unittest.mock.patch.object(hang_dump, "capture", capture or default), \
                unittest.mock.patch.dict(os.environ, env or {}):
            got = hang_dump.capture_if_frozen(7, self.tmp, self.tmp, "run1", "step:LoadGame",
                                              self.log)
        return got, calls

    def test_a_silent_game_is_captured(self):
        got, calls = self.frozen(300)
        self.assertEqual("run1", os.path.basename(got))
        self.assertEqual([(7, got, "step:LoadGame")], calls)

    def test_left_alone(self):
        for age, platform, env in ((5, "win32", {}), (300, "linux", {}),
                                   (300, "win32", {hangdump.OFF_ENV: "1"})):
            self.assertEqual((None, []), self.frozen(age, platform, env=env))

    def test_a_failure_is_only_a_warning(self):
        def boom(*args):
            raise RuntimeError("no access")
        self.assertIsNone(self.frozen(300, capture=boom)[0])
        self.assertIn("RuntimeError: no access", self.lines[-1])

    def test_a_second_capture_of_one_run_gets_its_own_folder(self):
        first = hang_dump.output_dir(self.tmp, "run1")
        os.makedirs(first)
        self.assertEqual(first + "-2", hang_dump.output_dir(self.tmp, "run1"))


if __name__ == "__main__":
    unittest.main()
