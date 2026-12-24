"""Keep a harness-launched KSP muted in Windows' own volume mixer.

settings.cfg already carries MASTER_VOLUME = 0, but a mod can play past it: an
AudioSource with ignoreListenerVolume, or a mixer of its own. Measured on
steam-mirror 2026-12-24: peaks up to 1.46 of full scale for the first 18 s of a
flight at MASTER_VOLUME 0. The mixer's mute sits outside the game, so no mod gets
past it. It belongs to one program (the copy's own KSP_x64.exe path): the owner's
Steam and dev installs are never touched.

``mute_process`` is the Windows Core Audio call (ctypes, stdlib only);
``keep_muted`` is the loop around it, with everything passed in for the tests.
"""

from __future__ import annotations

import ctypes
import os
import threading
import time
import uuid
from typing import Callable

# The session appears some seconds after the start; a changed output device or a
# second audio stream opens a new one later.
FAST_POLL_SECONDS = 0.25
FAST_POLL_FOR_SECONDS = 180.0
SLOW_POLL_SECONDS = 2.0
MAX_FAILURES = 5

_CLSCTX_ALL = 23
_E_RENDER = 0
_DEVICE_STATE_ACTIVE = 1
_CLSID_DEVICE_ENUMERATOR = "BCDE0395-E52F-467C-8E3D-C4579291692E"
_IID_DEVICE_ENUMERATOR = "A95664D2-9614-4F35-A746-DE8DB63617E6"
_IID_SESSION_MANAGER2 = "77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"
_IID_SESSION_CONTROL2 = "BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"
_IID_SIMPLE_VOLUME = "87CE5498-68D6-44E5-9215-6DA47EF883D8"


def keep_muted(is_alive: Callable[[], bool], mute_once: Callable[[], int],
               log: Callable[[str, str], None], sleep: Callable[[float], None] = time.sleep,
               now: Callable[[], float] = time.monotonic) -> int:
    """Mute every new audio session of a process until it exits; returns how many
    were muted. ``mute_once`` mutes the ones not muted yet and returns their number."""
    start, muted, failures = now(), 0, 0
    while is_alive():
        try:
            count = mute_once()
            failures = 0
        except Exception as exc:  # noqa: BLE001 - sound never decides a run
            count = 0
            failures += 1
            if failures >= MAX_FAILURES:
                log("warn", "KSP could not be muted in Windows, giving up (%s)" % exc)
                return muted
        if count:
            muted += count
            log("info", "muted KSP in Windows' volume mixer (sessions=%d)" % count)
        sleep(FAST_POLL_SECONDS if now() - start < FAST_POLL_FOR_SECONDS else SLOW_POLL_SECONDS)
    return muted


def start(proc, log: Callable[[str, str], None]):
    """Run ``keep_muted`` for a started KSP on a daemon thread. Windows only."""
    if os.name != "nt":
        return None

    def work():
        ole32 = ctypes.windll.ole32
        ole32.CoInitializeEx(None, 0)
        try:
            keep_muted(lambda: proc.poll() is None, lambda: mute_process(proc.pid), log)
        finally:
            ole32.CoUninitialize()

    thread = threading.Thread(target=work, name="ksp-mute", daemon=True)
    thread.start()
    return thread


def _guid(text: str):
    return (ctypes.c_byte * 16).from_buffer_copy(uuid.UUID(text).bytes_le)


def _call(obj, index: int, *args) -> None:
    """Call method ``index`` of a COM object's vtable; raise on a failed HRESULT."""
    table = ctypes.cast(obj, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p)))[0]
    kinds = [type(a) if isinstance(a, ctypes._SimpleCData) else ctypes.c_void_p for a in args]
    method = ctypes.WINFUNCTYPE(ctypes.c_long, ctypes.c_void_p, *kinds)(table[index])
    passed = [a if isinstance(a, ctypes._SimpleCData) else ctypes.cast(a, ctypes.c_void_p)
              for a in args]
    hr = method(obj, *passed)
    if hr < 0:
        raise OSError("COM call %d failed: 0x%08X" % (index, hr & 0xFFFFFFFF))


def _release(obj) -> None:
    if obj:
        table = ctypes.cast(obj, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p)))[0]
        ctypes.WINFUNCTYPE(ctypes.c_ulong, ctypes.c_void_p)(table[2])(obj)


def _get(obj, index: int, *args):
    """A method whose last argument is the returned interface."""
    out = ctypes.c_void_p()
    _call(obj, index, *args, ctypes.byref(out))
    return out


def mute_process(pid: int) -> int:
    """Mute every audio session of ``pid`` that is not muted yet, on every active
    output device; returns how many. The calling thread has COM initialised."""
    enumerator = ctypes.c_void_p()
    hr = ctypes.windll.ole32.CoCreateInstance(
        ctypes.byref(_guid(_CLSID_DEVICE_ENUMERATOR)), None, _CLSCTX_ALL,
        ctypes.byref(_guid(_IID_DEVICE_ENUMERATOR)), ctypes.byref(enumerator))
    if hr < 0:
        raise OSError("no audio device enumerator: 0x%08X" % (hr & 0xFFFFFFFF))
    held = [enumerator]
    muted = 0
    try:
        devices = _get(enumerator, 3, ctypes.c_int(_E_RENDER), ctypes.c_int(_DEVICE_STATE_ACTIVE))
        held.append(devices)
        n_devices = ctypes.c_uint()
        _call(devices, 3, ctypes.byref(n_devices))
        for d in range(n_devices.value):
            device = _get(devices, 4, ctypes.c_uint(d))
            held.append(device)
            manager = _get(device, 3, ctypes.byref(_guid(_IID_SESSION_MANAGER2)),
                           ctypes.c_int(_CLSCTX_ALL), ctypes.c_void_p())
            held.append(manager)
            sessions = _get(manager, 5)
            held.append(sessions)
            n_sessions = ctypes.c_int()
            _call(sessions, 3, ctypes.byref(n_sessions))
            for s in range(n_sessions.value):
                session = _get(sessions, 4, ctypes.c_int(s))
                held.append(session)
                control = _get(session, 0, ctypes.byref(_guid(_IID_SESSION_CONTROL2)))
                held.append(control)
                owner = ctypes.c_uint()
                _call(control, 14, ctypes.byref(owner))
                if owner.value != pid:
                    continue
                volume = _get(session, 0, ctypes.byref(_guid(_IID_SIMPLE_VOLUME)))
                held.append(volume)
                is_muted = ctypes.c_int()
                _call(volume, 6, ctypes.byref(is_muted))
                if not is_muted.value:
                    _call(volume, 5, ctypes.c_int(1), ctypes.c_void_p())
                    muted += 1
    finally:
        for obj in reversed(held):
            _release(obj)
    return muted
