"""What a frozen KSP stands in (pure half of tools/hang_dump.py).

A game that stops answering is killed by its budget, and the kill takes every
trace of the cause with it. Just before that kill the harness asks the debugger
for the stacks of every thread; a debugger that knows nothing of Mono prints a
mod's function as a bare address. This module turns those addresses into names.

Nothing is run inside the game: the shell hands in a ``read(address, size)`` over
the game's memory and this module walks Mono's own table of compiled methods with
it. Where each field sits is read from the accessor functions of the very DLL the
game runs (``mono_method_get_name`` is one ``mov rax,[rcx+18h]`` and a ``ret``),
so no offset is typed here and a changed DLL is refused instead of misread.

Also here: when a silent game counts as frozen, where the evidence goes and how
much may be written, and the text of the report.

ASCII only; stdlib only; no I/O.
"""

from __future__ import annotations

import bisect
import re
import struct
from dataclasses import dataclass, field
from typing import Callable, Dict, List, Optional, Sequence, Tuple

KSP_EXE = "KSP_x64.exe"
MONO_DLL = "mono-2.0-bdwgc.dll"
MONO_DLL_RELPATH = ("MonoBleedingEdge", "EmbedRuntime", MONO_DLL)

# Parsek and the mods log every few seconds while the game runs; a budget kill of a
# game that still writes is a slow or a waiting lane, not a frozen one.
SILENT_SECONDS = 60.0
STACK_LISTINGS = 3
SECONDS_BETWEEN_LISTINGS = 5.0
CDB_TIMEOUT_SECONDS = 90.0
SMALL_DUMP_TIMEOUT_SECONDS = 120.0
FULL_DUMP_TIMEOUT_SECONDS = 900.0
# A full dump is as large as the game's memory (17 GB on the modded copy), so it is
# written on request only, and only when this much stays free after it.
DISK_FLOOR_BYTES = 20 * 2 ** 30
SMALL_DUMP_ROOM_BYTES = 2 * 2 ** 30
FULL_DUMP_ENV = "PARSEK_HARNESS_HANG_FULL_DUMP"
OFF_ENV = "PARSEK_HARNESS_NO_HANG_DUMP"
MAX_STACK_SCAN_BYTES = 2 * 2 ** 20
MAX_JIT_CHUNKS = 200000
MAX_DOMAINS = 64

Reader = Callable[[int, int], Optional[bytes]]


class LayoutError(ValueError):
    """The mono DLL does not look the way this module knows."""


# ---------------------------------------------------------------------------
# When, where, how much
# ---------------------------------------------------------------------------

def is_frozen(now: float, log_mtimes: Sequence[Optional[float]],
              silent_seconds: float = SILENT_SECONDS) -> Tuple[bool, float]:
    """(frozen, seconds since the newest of the game's logs was written). No log at
    all reads as not frozen: there is nothing to judge by."""
    times = [t for t in log_mtimes if t is not None]
    if not times:
        return False, 0.0
    silent = max(0.0, now - max(times))
    return silent >= silent_seconds, silent


def safe_label(text: str) -> str:
    return re.sub(r"[^A-Za-z0-9._-]+", "-", text or "").strip("-.") or "ksp"


def dump_choice(want_full: bool, free_bytes: int, process_bytes: Optional[int]) -> str:
    """"full", "small" or "none"."""
    if want_full and process_bytes and free_bytes - process_bytes >= DISK_FLOOR_BYTES:
        return "full"
    return "small" if free_bytes >= SMALL_DUMP_ROOM_BYTES else "none"


def stack_commands() -> str:
    return ".time;!runaway 3;lm;~*k 100;qd"


def dump_command(choice: str, path: str) -> str:
    """/ma is everything; /mhi keeps the stacks, the handles and the memory the
    stacks point at."""
    return ".dump %s %s;qd" % ("/ma" if choice == "full" else "/mhi", path)


# ---------------------------------------------------------------------------
# Mono: where the fields sit
# ---------------------------------------------------------------------------

@dataclass(frozen=True)
class MonoLayout:
    domain_list_rva: int      # MonoDomain **appdomains_list
    domain_count_rva: int     # guint16 appdomain_list_size
    domain_jit_table: int     # MonoDomain.jit_info_table
    jit_code_start: int
    jit_code_size: int
    jit_flags: int
    jit_not_a_method: int     # mask: async or trampoline
    method_class: int
    method_name: int
    class_name: int
    class_namespace: int
    class_image: int
    class_nested_in: int
    image_name: int


# struct _MonoJitInfoTable / _MonoJitInfoTableChunk (mono/metadata/domain-internals.h,
# unity-2019.4-mbe): domain, num_chunks, num_valid, chunks[]; refcount, num_elements,
# last_code_end, next_tombstone, data[64].
TABLE_NUM_CHUNKS = 8
TABLE_CHUNKS = 16
CHUNK_NUM_ELEMENTS = 4
CHUNK_DATA = 24
CHUNK_SIZE = 64


class PeImage:
    """The few parts of a 64-bit DLL file that are needed: exports and bytes by RVA."""

    def __init__(self, data: bytes):
        self.data = data
        try:
            pe = struct.unpack_from("<I", data, 0x3C)[0]
            if data[:2] != b"MZ" or data[pe:pe + 4] != b"PE\0\0":
                raise LayoutError("not a DLL")
            count = struct.unpack_from("<H", data, pe + 6)[0]
            opt_size = struct.unpack_from("<H", data, pe + 20)[0]
            opt = pe + 24
            if struct.unpack_from("<H", data, opt)[0] != 0x20B:
                raise LayoutError("not a 64-bit DLL")
            self.sections = []
            for i in range(count):
                _, vsize, rva, rsize, raw = struct.unpack_from(
                    "<8sIIII", data, opt + opt_size + 40 * i)
                self.sections.append((rva, max(vsize, rsize), raw))
            self.exports = self._read_exports(struct.unpack_from("<I", data, opt + 112)[0])
        except (struct.error, IndexError) as exc:
            raise LayoutError("unreadable DLL: %s" % exc)

    def offset(self, rva: int) -> int:
        for start, size, raw in self.sections:
            if start <= rva < start + size:
                return rva - start + raw
        raise LayoutError("address 0x%x is in no section" % rva)

    def code(self, rva: int, size: int) -> bytes:
        at = self.offset(rva)
        return self.data[at:at + size]

    def _read_exports(self, rva: int) -> Dict[str, int]:
        at = self.offset(rva)
        names, funcs, name_ptrs, ordinals = struct.unpack_from("<IIII", self.data, at + 24)
        out: Dict[str, int] = {}
        for i in range(names):
            name_rva = struct.unpack_from("<I", self.data, self.offset(name_ptrs) + 4 * i)[0]
            start = self.offset(name_rva)
            name = self.data[start:self.data.index(b"\0", start)].decode("ascii", "replace")
            ordinal = struct.unpack_from("<H", self.data, self.offset(ordinals) + 2 * i)[0]
            out[name] = struct.unpack_from("<I", self.data, self.offset(funcs) + 4 * ordinal)[0]
        return out


def _export(image: PeImage, name: str) -> int:
    if name not in image.exports:
        raise LayoutError("no export %s" % name)
    return image.exports[name]


def _getter(image: PeImage, name: str) -> int:
    """The field offset a one-line accessor reads: mov (r|e)ax,[rcx+disp]; ret."""
    code = image.code(_export(image, name), 12)
    m = re.match(rb"\x48?\x8b(?:\x41(.)|\x81(.{4}))\xc3", code, re.S)
    if m is None:
        raise LayoutError("%s is not a plain accessor" % name)
    return m.group(1)[0] if m.group(1) is not None else struct.unpack("<I", m.group(2))[0]


def _rip_target(rva: int, match: "re.Match[bytes]") -> int:
    return rva + match.end() + struct.unpack("<i", match.group(1))[0]


def read_mono_layout(image: PeImage) -> MonoLayout:
    rva = _export(image, "mono_domain_get_by_id")
    code = image.code(rva, 0x80)
    count = re.search(rb"\x0f\xb7\x05(.{4})", code, re.S)           # movzx eax,word [rip+x]
    listing = (re.compile(rb"\x48\x8b\x05(.{4})", re.S).search(code, count.end())
               if count else None)                                  # mov rax,[rip+x]
    if count is None or listing is None:
        raise LayoutError("mono_domain_get_by_id reads no domain list")

    rva_find = _export(image, "mono_jit_info_table_find")
    code = image.code(rva_find, 16)
    jump = re.search(rb"\xe9(.{4})", code, re.S)
    body = image.code(_rip_target(rva_find, jump) if jump else rva_find, 0x60)
    table = re.search(rb"[\x48\x49]\x8d[\x88-\x8f](.{4})", body, re.S)   # lea rcx,[domain+x]
    if table is None:
        raise LayoutError("mono_jit_info_table_find reads no table")

    code = image.code(_export(image, "mono_jit_info_get_method"), 0x60)
    masks = re.findall(rb"\xf7[\x40-\x47](.)(.{4})", code, re.S)    # test [info+flags],mask
    if len(masks) < 2 or masks[0][0] != masks[1][0]:
        raise LayoutError("mono_jit_info_get_method checks no flags")
    return MonoLayout(
        domain_list_rva=_rip_target(rva, listing),
        domain_count_rva=_rip_target(rva, count),
        domain_jit_table=struct.unpack("<I", table.group(1))[0],
        jit_code_start=_getter(image, "mono_jit_info_get_code_start"),
        jit_code_size=_getter(image, "mono_jit_info_get_code_size"),
        jit_flags=masks[0][0][0],
        jit_not_a_method=(struct.unpack("<I", masks[0][1])[0]
                          | struct.unpack("<I", masks[1][1])[0]),
        method_class=_getter(image, "mono_method_get_class"),
        method_name=_getter(image, "mono_method_get_name"),
        class_name=_getter(image, "mono_class_get_name"),
        class_namespace=_getter(image, "mono_class_get_namespace"),
        class_image=_getter(image, "mono_class_get_image"),
        class_nested_in=_getter(image, "mono_class_get_nesting_type"),
        image_name=_getter(image, "mono_image_get_name"))


# ---------------------------------------------------------------------------
# Mono: the table of compiled methods
# ---------------------------------------------------------------------------

class Memory:
    """Typed reads over ``read``, one 4 KB page at a time and each page once."""

    PAGE = 4096

    def __init__(self, read: Reader):
        self._read = read
        self._pages: Dict[int, Optional[bytes]] = {}

    def bytes_at(self, address: int, size: int) -> Optional[bytes]:
        if address <= 0 or size < 0:
            return None
        out = b""
        while size > 0:
            base = address - address % self.PAGE
            if base not in self._pages:
                page = self._read(base, self.PAGE)
                self._pages[base] = page if page and len(page) == self.PAGE else None
            page = self._pages[base]
            if page is None:
                return None
            part = page[address - base:address - base + size]
            out += part
            address += len(part)
            size -= len(part)
        return out

    def _number(self, address: int, fmt: str, size: int) -> int:
        raw = self.bytes_at(address, size)
        return struct.unpack(fmt, raw)[0] if raw is not None else 0

    def ptr(self, address: int) -> int:
        return self._number(address, "<Q", 8)

    def u32(self, address: int) -> int:
        return self._number(address, "<I", 4)

    def u16(self, address: int) -> int:
        return self._number(address, "<H", 2)

    def text(self, address: int, limit: int = 512) -> str:
        out = b""
        while address and len(out) < limit:
            raw = self.bytes_at(address, 1)
            if not raw or raw == b"\0":
                break
            out += raw
            address += 1
        return out.decode("utf-8", "replace")


class JitMap:
    """Every compiled method of every domain, by address."""

    def __init__(self, memory: Memory, layout: MonoLayout, mono_base: int):
        self.memory = memory
        self.layout = layout
        self.domains = 0
        found: Dict[int, Tuple[int, int]] = {}
        listing = memory.ptr(mono_base + layout.domain_list_rva)
        count = memory.u16(mono_base + layout.domain_count_rva)
        for i in range(min(count, MAX_DOMAINS)):
            domain = memory.ptr(listing + 8 * i) if listing else 0
            if domain:
                self.domains += 1
                self._read_domain(domain, found)
        self._starts = sorted(found)
        self._methods = [found[s] for s in self._starts]
        self._names: Dict[int, str] = {}

    def __len__(self) -> int:
        return len(self._starts)

    def _read_domain(self, domain: int, found: Dict[int, Tuple[int, int]]) -> None:
        mem, lay = self.memory, self.layout
        table = mem.ptr(domain + lay.domain_jit_table)
        if not table or mem.ptr(table) != domain:
            return
        for c in range(min(mem.u32(table + TABLE_NUM_CHUNKS), MAX_JIT_CHUNKS)):
            chunk = mem.ptr(table + TABLE_CHUNKS + 8 * c)
            for e in range(min(mem.u32(chunk + CHUNK_NUM_ELEMENTS), CHUNK_SIZE) if chunk else 0):
                info = mem.ptr(chunk + CHUNK_DATA + 8 * e)
                method = mem.ptr(info) if info else 0
                if not method or mem.u32(info + lay.jit_flags) & lay.jit_not_a_method:
                    continue
                start = mem.ptr(info + lay.jit_code_start)
                size = mem.u32(info + lay.jit_code_size)
                if start and 0 < size < 2 ** 27:
                    found[start] = (size, method)

    @property
    def span(self) -> Tuple[int, int]:
        if not self._starts:
            return 0, 0
        return self._starts[0], self._starts[-1] + self._methods[-1][0]

    def name_at(self, address: int) -> Optional[str]:
        """"Assembly!Namespace.Type:Method+0x1c", or None outside compiled code."""
        i = bisect.bisect_right(self._starts, address) - 1
        if i < 0 or address >= self._starts[i] + self._methods[i][0]:
            return None
        method = self._methods[i][1]
        if method not in self._names:
            self._names[method] = self._method_name(method)
        return "%s+0x%x" % (self._names[method], address - self._starts[i])

    def _method_name(self, method: int) -> str:
        mem, lay = self.memory, self.layout
        klass = mem.ptr(method + lay.method_class)
        name = mem.text(mem.ptr(method + lay.method_name)) or "?"
        parts: List[str] = []
        image = mem.ptr(klass + lay.class_image) if klass else 0
        namespace = ""
        while klass and len(parts) < 8:
            parts.insert(0, mem.text(mem.ptr(klass + lay.class_name)) or "?")
            namespace = mem.text(mem.ptr(klass + lay.class_namespace))
            klass = mem.ptr(klass + lay.class_nested_in)
        owner = "/".join(parts) or "?"
        path = mem.text(mem.ptr(image + lay.image_name)) if image else ""
        assembly = re.split(r"[\\/]", path)[-1] or "?"
        return "%s!%s%s:%s" % (assembly, namespace + "." if namespace else "", owner, name)


def is_after_call(before: bytes) -> bool:
    """True when the bytes before an address end in a call, so that the address can be
    where a function returns to."""
    if len(before) >= 5 and before[-5] == 0xE8:
        return True
    # call r/m64: FF /2, two bytes by register up to seven with a displacement and a SIB.
    for size, mods in ((2, (0, 3)), (3, (0, 1)), (4, (1,)), (6, (0, 2)), (7, (2,))):
        if len(before) >= size and before[-size] == 0xFF:
            modrm = before[-size + 1]
            if (modrm >> 3) & 7 == 2 and modrm >> 6 in mods:
                return True
    return False


def scan_stack(raw: bytes, base: int, jit: JitMap, memory: Memory) -> List[Tuple[int, str]]:
    """(stack address, method) of every return address into compiled mod or game code in a
    raw stack, innermost first. The debugger loses its way at the first such frame (Mono
    gives Windows no unwind data it can read from outside), this does not; the price is
    that a value left behind by an earlier call can show up too."""
    low, high = jit.span
    out: List[Tuple[int, str]] = []
    for (value,), at in zip(struct.iter_unpack("<Q", raw[:len(raw) - len(raw) % 8]),
                            range(base, base + len(raw), 8)):
        if not low < value <= high:
            continue
        name = jit.name_at(value - 1)
        if name is None:
            continue
        before = memory.bytes_at(value - 7, 7)
        if before is not None and is_after_call(before):
            out.append((at, name))
    return out


# ---------------------------------------------------------------------------
# The debugger's listing
# ---------------------------------------------------------------------------

@dataclass
class Frame:
    child_sp: int
    ret: int
    site: str


@dataclass
class Thread:
    index: int
    tid: str
    frames: List[Frame] = field(default_factory=list)


@dataclass
class Listing:
    threads: List[Thread] = field(default_factory=list)
    cpu_seconds: Dict[str, float] = field(default_factory=dict)   # by thread id, user + kernel
    modules: List[Tuple[int, int, str]] = field(default_factory=list)


_ADDR = r"([0-9a-f]{8}`[0-9a-f]{8})"
_THREAD_RE = re.compile(r"^[.# ]*\s*(\d+)\s+Id: ([0-9a-f]+)\.([0-9a-f]+) ", re.I)
_FRAME_RE = re.compile(r"^(?:[0-9a-f]{2,3} )?%s %s\s+(\S.*)$" % (_ADDR, _ADDR), re.I)
_CPU_RE = re.compile(r"^\s+\d+:([0-9a-f]+)\s+(\d+) days (\d+):(\d+):(\d+\.\d+)", re.I)
_MODULE_RE = re.compile(r"^%s %s\s+(\S+)" % (_ADDR, _ADDR), re.I)


def _address(text: str) -> int:
    return int(text.replace("`", ""), 16)


def parse_listing(text: str) -> Listing:
    """One cdb log of ``stack_commands()``."""
    out = Listing()
    thread: Optional[Thread] = None
    in_modules = False
    for line in text.splitlines():
        m = _THREAD_RE.match(line)
        if m:
            thread, in_modules = Thread(int(m.group(1)), m.group(3).lower()), False
            out.threads.append(thread)
            continue
        if re.match(r"^start\s+end\s+module name", line):
            in_modules = True
            continue
        m = _CPU_RE.match(line)
        if m and thread is None:
            days, hours, minutes = (int(m.group(i)) for i in (2, 3, 4))
            tid = m.group(1).lower()
            out.cpu_seconds[tid] = (out.cpu_seconds.get(tid, 0.0) + float(m.group(5))
                                    + 60 * (minutes + 60 * (hours + 24 * days)))
            continue
        if thread is not None:
            m = _FRAME_RE.match(line)
            if m:
                thread.frames.append(Frame(_address(m.group(1)), _address(m.group(2)),
                                           m.group(3).strip()))
        elif in_modules:
            m = _MODULE_RE.match(line)
            if m:
                out.modules.append((_address(m.group(1)), _address(m.group(2)), m.group(3)))
    return out


def module_at(modules: Sequence[Tuple[int, int, str]], address: int) -> Optional[str]:
    for start, end, name in modules:
        if start <= address < end:
            return "%s+0x%x" % (name, address - start)
    return None


def frame_lines(thread: Thread, listing: Listing, jit: Optional[JitMap]) -> List[str]:
    """The thread's frames, innermost first. A frame's own address is the return address
    of the frame above it; a module's plain offset is added where the debugger had only
    its exports to name a function by, so that symbols can be applied later."""
    out: List[str] = []
    address = 0
    for frame in thread.frames:
        text = frame.site
        if address:
            named = jit.name_at(address - 1) if jit is not None else None
            where = module_at(listing.modules, address)
            if named:
                text = named
            elif where and where.split("+")[0].lower() not in ("ntdll", "kernelbase", "kernel32"):
                text = "%s  [%s]" % (frame.site, where)
        out.append(text)
        address = frame.ret
    return out


# ---------------------------------------------------------------------------
# The report
# ---------------------------------------------------------------------------

def cpu_use(listings: Sequence[Listing]) -> Dict[str, float]:
    """Seconds of CPU each thread used between the first and the last listing."""
    if len(listings) < 2:
        return {}
    first, last = listings[0].cpu_seconds, listings[-1].cpu_seconds
    return {tid: max(0.0, last[tid] - first.get(tid, 0.0)) for tid in last}


def judge_main_thread(used: Optional[float], elapsed: float) -> str:
    """Between two listings the debugger itself holds the game still for a while, so a
    thread that runs without pause shows clearly less than the whole time."""
    if used is None or elapsed <= 0:
        return "not measured"
    if used >= 0.2 * elapsed:
        return ("RUNS (a loop, or ordinary long work such as a load: only the stacks below "
                "can tell the two apart)")
    return "WAITS (for another thread, a lock or the graphics card)" if used < 0.02 * elapsed \
        else "mostly waits"


def main_thread_summary(listing: Listing, jit: Optional[JitMap],
                        scanned: Sequence[Tuple[int, str]], limit: int = 6) -> str:
    """One line for the harness log: the innermost frames and the innermost mod or game
    functions of the main thread. Function names only."""
    if not listing.threads:
        return "no threads listed"
    native = frame_lines(listing.threads[0], listing, jit)[:limit]
    managed = [name for _, name in scanned][:limit]
    return "native: %s | managed: %s" % (" < ".join(native) or "-", " < ".join(managed) or "-")


def format_report(header: Dict[str, object], listings: Sequence[Listing], elapsed: float,
                  jit: Optional[JitMap], jit_note: str,
                  scans: Dict[str, List[Tuple[int, str]]]) -> str:
    out = ["%s: %s" % (k, header[k]) for k in header]
    out.append("compiled methods: %s" % jit_note)
    used = cpu_use(listings)
    last = listings[-1] if listings else Listing()
    if last.threads:
        main = last.threads[0].tid
        out.append("main thread %s: %.2f s of CPU in %.1f s: %s" % (
            main, used.get(main, 0.0), elapsed,
            judge_main_thread(used.get(main), elapsed)))
    busy = sorted(((s, t) for t, s in used.items() if s >= 0.05), reverse=True)
    out.append("threads that used CPU between the listings: %s" % (
        ", ".join("%s %.2f s" % (t, s) for s, t in busy[:12]) or "none"))
    moved = [t.tid for t in last.threads
             if len(listings) > 1 and _tops(listings[0]).get(t.tid) != _tops(last).get(t.tid)]
    out.append("threads whose stack changed between the listings: %s"
               % (", ".join(moved) or "none"))
    out.append("")
    out.append("Under each thread: the debugger's frames, then every return address into mod or "
               "game code")
    out.append("found in its stack, innermost first (one left behind by an earlier call can be "
               "among them).")
    for thread in last.threads:
        out.append("")
        out.append("thread %d %s%s" % (thread.index, thread.tid,
                                       " (main)" if thread is last.threads[0] else ""))
        out.extend("  " + line for line in frame_lines(thread, last, jit))
        for at, name in scans.get(thread.tid, []):
            out.append("    %012x %s" % (at, name))
    return "\n".join(out) + "\n"


def _tops(listing: Listing) -> Dict[str, Tuple]:
    return {t.tid: tuple((f.child_sp, f.ret) for f in t.frames) for t in listing.threads}
