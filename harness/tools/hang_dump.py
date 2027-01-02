"""Write down what a frozen KSP stands in, before anything ends it (shell).

run.py calls ``capture_if_frozen`` right before every budget kill of a live game;
the decisions and the decoding live in harness/lib/hangdump.py. A game whose
KSP.log and Player.log still move is left alone. For a silent one this takes,
with the Windows debugger attached WITHOUT stopping the game for good
(``cdb -pv``, then ``qd``), three listings of every thread's stack, then reads
Mono's table of compiled methods out of the game's memory to name the functions
of the mods, and last writes a small dump. Nothing is run inside the game and
nothing of it is changed.

Output: ``<umbrella>/logs/dumps/<YYYY-MM-DD>/<label>/`` with ``report.txt`` (read
this), ``stacks-<n>.txt``, ``meta.json`` and ``small.dmp`` / ``full.dmp``. It holds
the owner's save data: it stays on the PC and never goes to GitHub.

Never raises and never changes a verdict. Does nothing off Windows, for a process
that is not KSP, without cdb (Windows SDK, "Debugging Tools"), or with
PARSEK_HARNESS_NO_HANG_DUMP=1. PARSEK_HARNESS_HANG_FULL_DUMP=1 asks for a full
dump (as large as the game's memory) instead of the small one.

CLI, for a game that is not frozen too (a trial):

    python harness/tools/hang_dump.py --instance <install dir> --pid <pid> --label <name>
        [--umbrella-root DIR] [--no-dump]

ASCII only; stdlib only.
"""

from __future__ import annotations

import argparse
import glob
import json
import os
import shutil
import subprocess
import sys
import time
from typing import Callable, Dict, List, Optional, Tuple

HERE = os.path.dirname(os.path.abspath(__file__))
LIB_DIR = os.path.join(os.path.dirname(HERE), "lib")
if LIB_DIR not in sys.path:
    sys.path.insert(0, LIB_DIR)

import hangdump  # noqa: E402

LogFn = Callable[[str, str], None]

CDB_CANDIDATES = (
    r"C:\Program Files (x86)\Windows Kits\10\Debuggers\x64\cdb.exe",
    r"C:\Program Files\Windows Kits\10\Debuggers\x64\cdb.exe",
)
GAME_LOGS = ("KSP.log", "Player.log")


def find_cdb() -> Optional[str]:
    for path in CDB_CANDIDATES:
        if os.path.isfile(path):
            return path
    return shutil.which("cdb")


def log_mtimes(instance_dir: str) -> List[Optional[float]]:
    out: List[Optional[float]] = []
    for name in GAME_LOGS:
        try:
            out.append(os.stat(os.path.join(instance_dir, name)).st_mtime)
        except OSError:
            out.append(None)
    return out


class WindowsProcess:
    """Read-only access to another process's memory."""

    PROCESS_VM_READ = 0x0010
    PROCESS_QUERY_INFORMATION = 0x0400
    MEM_COMMIT = 0x1000
    PAGE_GUARD_OR_NONE = 0x101
    TH32CS_SNAPMODULE = 0x18      # 64-bit and 32-bit modules

    def __init__(self, pid: int):
        import ctypes
        from ctypes import wintypes
        self._c = ctypes
        self._k = ctypes.WinDLL("kernel32", use_last_error=True)
        k = self._k
        k.OpenProcess.restype = wintypes.HANDLE
        k.OpenProcess.argtypes = (wintypes.DWORD, wintypes.BOOL, wintypes.DWORD)
        k.CloseHandle.argtypes = (wintypes.HANDLE,)
        k.ReadProcessMemory.argtypes = (wintypes.HANDLE, ctypes.c_void_p, ctypes.c_void_p,
                                        ctypes.c_size_t, ctypes.POINTER(ctypes.c_size_t))
        k.VirtualQueryEx.restype = ctypes.c_size_t
        k.VirtualQueryEx.argtypes = (wintypes.HANDLE, ctypes.c_void_p, ctypes.c_void_p,
                                     ctypes.c_size_t)
        k.QueryFullProcessImageNameW.argtypes = (wintypes.HANDLE, wintypes.DWORD,
                                                 wintypes.LPWSTR,
                                                 ctypes.POINTER(wintypes.DWORD))
        k.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
        k.CreateToolhelp32Snapshot.argtypes = (wintypes.DWORD, wintypes.DWORD)
        self.pid = pid
        self.handle = k.OpenProcess(
            self.PROCESS_VM_READ | self.PROCESS_QUERY_INFORMATION, False, pid)
        if not self.handle:
            raise OSError("OpenProcess failed: error %d" % ctypes.get_last_error())

    def close(self) -> None:
        if self.handle:
            self._k.CloseHandle(self.handle)
            self.handle = None

    def exe_path(self) -> str:
        from ctypes import wintypes
        size = wintypes.DWORD(1024)
        buf = self._c.create_unicode_buffer(size.value)
        if not self._k.QueryFullProcessImageNameW(self.handle, 0, buf, self._c.byref(size)):
            return ""
        return buf.value

    def read(self, address: int, size: int) -> Optional[bytes]:
        buf = self._c.create_string_buffer(size)
        got = self._c.c_size_t(0)
        ok = self._k.ReadProcessMemory(self.handle, self._c.c_void_p(address), buf, size,
                                       self._c.byref(got))
        return buf.raw[:got.value] if ok else None

    def module_base(self, name: str) -> int:
        ctypes = self._c
        from ctypes import wintypes

        class ModuleEntry(ctypes.Structure):
            _fields_ = [("dwSize", wintypes.DWORD), ("th32ModuleID", wintypes.DWORD),
                        ("th32ProcessID", wintypes.DWORD), ("GlblcntUsage", wintypes.DWORD),
                        ("ProccntUsage", wintypes.DWORD), ("modBaseAddr", ctypes.c_void_p),
                        ("modBaseSize", wintypes.DWORD), ("hModule", wintypes.HMODULE),
                        ("szModule", wintypes.WCHAR * 256), ("szExePath", wintypes.WCHAR * 260)]

        k = self._k
        k.Module32FirstW.argtypes = k.Module32NextW.argtypes = (
            wintypes.HANDLE, ctypes.POINTER(ModuleEntry))
        snap = k.CreateToolhelp32Snapshot(self.TH32CS_SNAPMODULE, self.pid)
        if not snap or snap == ctypes.c_void_p(-1).value:
            raise OSError("module list failed: error %d" % ctypes.get_last_error())
        try:
            entry = ModuleEntry()
            entry.dwSize = ctypes.sizeof(entry)
            more = k.Module32FirstW(snap, ctypes.byref(entry))
            while more:
                if entry.szModule.lower() == name.lower():
                    return entry.modBaseAddr or 0
                more = k.Module32NextW(snap, ctypes.byref(entry))
        finally:
            k.CloseHandle(snap)
        return 0

    def stack_bytes(self, stack_pointer: int) -> bytes:
        """The stack from its pointer up to the end of its committed region."""
        ctypes = self._c
        from ctypes import wintypes

        class Region(ctypes.Structure):
            _fields_ = [("BaseAddress", ctypes.c_void_p), ("AllocationBase", ctypes.c_void_p),
                        ("AllocationProtect", wintypes.DWORD), ("PartitionId", wintypes.WORD),
                        ("RegionSize", ctypes.c_size_t), ("State", wintypes.DWORD),
                        ("Protect", wintypes.DWORD), ("Type", wintypes.DWORD)]

        region = Region()
        if not self._k.VirtualQueryEx(self.handle, ctypes.c_void_p(stack_pointer),
                                      ctypes.byref(region), ctypes.sizeof(region)):
            return b""
        if region.State != self.MEM_COMMIT or region.Protect & self.PAGE_GUARD_OR_NONE:
            return b""
        size = (region.BaseAddress or 0) + region.RegionSize - stack_pointer
        return self.read(stack_pointer, min(size, hangdump.MAX_STACK_SCAN_BYTES)) or b""


def private_bytes(pid: int) -> Optional[int]:
    try:
        out = subprocess.run(
            ["powershell.exe", "-NoProfile", "-Command",
             "(Get-Process -Id %d).PrivateMemorySize64" % pid],
            capture_output=True, text=True, timeout=30).stdout.strip()
        return int(out)
    except (OSError, ValueError, subprocess.SubprocessError):
        return None


def run_cdb(cdb: str, pid: int, command: str, log_path: str, timeout: float) -> str:
    """One noninvasive debugger pass. ``-pv`` suspends the game's threads and ``qd`` lets
    them go on; a debugger ended by the timeout leaves them suspended, which is why this
    only ever runs on a game that is about to be killed or in an attended trial."""
    try:
        done = subprocess.run(
            [cdb, "-pv", "-p", str(pid), "-y", r"C:\Windows\System32", "-logo", log_path,
             "-c", command],
            stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
            timeout=timeout)
        return "rc=%d" % done.returncode
    except subprocess.TimeoutExpired:
        return "timeout"
    except OSError as exc:
        return "failed (%s)" % exc


def read_jit(process: WindowsProcess, instance_dir: str
             ) -> Tuple[Optional[hangdump.JitMap], hangdump.Memory, str]:
    memory = hangdump.Memory(process.read)
    try:
        with open(os.path.join(instance_dir, *hangdump.MONO_DLL_RELPATH), "rb") as handle:
            layout = hangdump.read_mono_layout(hangdump.PeImage(handle.read()))
        base = process.module_base(hangdump.MONO_DLL)
        if not base:
            return None, memory, "no names: the game has not loaded %s" % hangdump.MONO_DLL
        jit = hangdump.JitMap(memory, layout, base)
        if not len(jit):
            return None, memory, "no names: the table of compiled methods reads empty"
        return jit, memory, "%d in %d domains" % (len(jit), jit.domains)
    except (OSError, ValueError) as exc:
        return None, memory, "no names: %s" % exc


def capture(pid: int, instance_dir: str, out_dir: str, log: LogFn,
            header: Optional[Dict[str, object]] = None, write_dump: bool = True) -> Optional[str]:
    """Take the evidence of a live KSP into ``out_dir``. Returns the report's path, or
    None when nothing could be taken."""
    cdb = find_cdb()
    if cdb is None:
        log("Warn", "no cdb.exe (Windows SDK debugging tools): no stacks taken")
        return None
    process = WindowsProcess(pid)
    try:
        exe = process.exe_path()
        if os.path.basename(exe).lower() != hangdump.KSP_EXE.lower():
            log("Verbose", "pid=%d is %s, not KSP: nothing taken" % (pid, exe or "unknown"))
            return None
        os.makedirs(out_dir, exist_ok=True)
        listings: List[hangdump.Listing] = []
        taken: List[float] = []
        for i in range(hangdump.STACK_LISTINGS):
            if i:
                time.sleep(hangdump.SECONDS_BETWEEN_LISTINGS)
            path = os.path.join(out_dir, "stacks-%d.txt" % (i + 1))
            started = time.time()
            outcome = run_cdb(cdb, pid, hangdump.stack_commands(), path,
                              hangdump.CDB_TIMEOUT_SECONDS)
            log("Verbose", "stack listing %d: %s in %.1fs" % (i + 1, outcome,
                                                              time.time() - started))
            try:
                with open(path, "r", encoding="utf-8", errors="replace") as handle:
                    listing = hangdump.parse_listing(handle.read())
            except OSError:
                continue
            if listing.threads:
                listings.append(listing)
                taken.append(started)
            if outcome == "timeout":
                break
        started = time.time()
        jit, memory, jit_note = read_jit(process, instance_dir)
        log("Verbose", "compiled methods: %s in %.1fs" % (jit_note, time.time() - started))
        scans: Dict[str, List[Tuple[int, str]]] = {}
        if jit is not None and listings:
            for thread in listings[-1].threads:
                if thread.frames:
                    sp = thread.frames[0].child_sp
                    scans[thread.tid] = hangdump.scan_stack(process.stack_bytes(sp), sp, jit,
                                                            memory)
        elapsed = taken[-1] - taken[0] if len(taken) > 1 else 0.0
        head: Dict[str, object] = dict(header or {})
        head.update(pid=pid, exe=exe, takenAt=time.strftime("%Y-%m-%d %H:%M:%S"))
        report = os.path.join(out_dir, "report.txt")
        with open(report, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(hangdump.format_report(head, listings, elapsed, jit, jit_note, scans))
        with open(os.path.join(out_dir, "meta.json"), "w", encoding="utf-8",
                  newline="\n") as handle:
            json.dump({k: str(v) for k, v in head.items()}, handle, indent=1, sort_keys=True)
        if listings:
            main = listings[-1].threads[0]
            log("Warn", "main thread %s; %s" % (
                hangdump.judge_main_thread(
                    hangdump.cpu_use(listings).get(main.tid), elapsed),
                hangdump.main_thread_summary(listings[-1], jit, scans.get(main.tid, []))))
        if write_dump:
            want_full = os.environ.get(hangdump.FULL_DUMP_ENV) == "1"
            choice = hangdump.dump_choice(want_full, shutil.disk_usage(out_dir).free,
                                          private_bytes(pid) if want_full else None)
            if choice == "none":
                log("Warn", "no dump written: the disk is nearly full")
            else:
                outcome = run_cdb(
                    cdb, pid,
                    hangdump.dump_command(choice, os.path.join(out_dir, choice + ".dmp")),
                    os.path.join(out_dir, "dump.txt"),
                    hangdump.FULL_DUMP_TIMEOUT_SECONDS if choice == "full"
                    else hangdump.SMALL_DUMP_TIMEOUT_SECONDS)
                log("Verbose", "%s dump: %s" % (choice, outcome))
        return report
    finally:
        process.close()


def output_dir(umbrella_root: str, label: str) -> str:
    base = os.path.join(umbrella_root, "logs", "dumps", time.strftime("%Y-%m-%d"),
                        hangdump.safe_label(label))
    taken = len(glob.glob(glob.escape(base) + "*"))
    return base if not taken else "%s-%d" % (base, taken + 1)


def capture_if_frozen(pid: int, instance_dir: str, umbrella_root: str, label: str, reason: str,
                      log: LogFn) -> Optional[str]:
    """run.py's entry, right before a kill. Returns the folder with the evidence or None."""
    if sys.platform != "win32" or os.environ.get(hangdump.OFF_ENV) == "1":
        return None
    try:
        frozen, silent = hangdump.is_frozen(time.time(), log_mtimes(instance_dir))
        if not frozen:
            log("Verbose", "the game still writes its log (%.0fs ago): no stacks taken" % silent)
            return None
        log("Info", "the game has written nothing for %.0fs; taking its stacks before the kill"
            % silent)
        report = capture(pid, instance_dir, output_dir(umbrella_root, label), log,
                         {"run": label, "killReason": reason,
                          "silentSeconds": "%.0f" % silent})
        if report is None:
            return None
        log("Warn", "stacks of the frozen game: %s (stays on this PC)" % report)
        return os.path.dirname(report)
    except Exception as exc:  # noqa: BLE001 - evidence must never cost a run its kill
        log("Warn", "no stacks taken: %s: %s" % (type(exc).__name__, exc))
        return None


def main(argv: Optional[List[str]] = None) -> int:
    parser = argparse.ArgumentParser(description="Stacks of a live KSP, with the mods' functions named.")
    parser.add_argument("--instance", required=True)
    parser.add_argument("--pid", type=int, required=True)
    parser.add_argument("--label", required=True)
    parser.add_argument("--umbrella-root",
                        default=os.path.abspath(os.path.join(HERE, "..", "..", "..")))
    parser.add_argument("--no-dump", action="store_true")
    args = parser.parse_args(argv)
    if sys.platform != "win32":
        print("hang_dump: Windows only", file=sys.stderr)
        return 2

    def log(level: str, message: str) -> None:
        print("[%s] %s" % (level, message), flush=True)

    report = capture(args.pid, os.path.abspath(args.instance),
                     output_dir(args.umbrella_root, args.label), log,
                     {"run": args.label, "killReason": "none (trial)"},
                     write_dump=not args.no_dump)
    print(report or "nothing taken")
    return 0 if report else 1


if __name__ == "__main__":
    sys.exit(main())
