"""Does a game copy lead out of the harness's own folder?

A junction or symlink shares a whole folder with its target, and a hard link makes
two names ONE file, so a write through the copy is a write to the other install.
KSP and mods write below GameData at every start (squadcorefx.ksp, part pictures),
so a copy that shares anything with a game outside the umbrella changes that game
(todo STEAM-MIRROR-WROTE-INTO-STEAM; owner's rule: nothing writes to the Steam
install). ``find`` lists every such path. ``provision.py`` (CLONE before its first
write, VERIFY) and ``run.py`` (ADMIT) refuse a copy that has one.

The scan follows each link once, because a write goes through it: a copy whose
Squad folder leads to the dev install is only as safe as that folder.
Read only. Stdlib only.
"""

from __future__ import annotations

import os
import stat
from typing import Callable, List, NamedTuple, Optional, Sequence

FILE_ATTRIBUTE_REPARSE_POINT = 0x400
UNREADABLE = "(unreadable)"


NamesOf = Callable[[str], Optional[List[str]]]


class OutsideLink(NamedTuple):
    path: str    # the path inside the copy (or inside a folder it leads to)
    target: str  # where a write to it also lands
    kind: str    # "junction" | "hard-link" | "unknown"


def _long(path: str) -> str:
    if os.name != "nt" or path.startswith("\\\\?\\"):
        return path
    return "\\\\?\\" + os.path.abspath(path)


def _plain(path: str) -> str:
    return path[4:] if path.startswith("\\\\?\\") else path


def _key(path: str) -> str:
    return os.path.normcase(os.path.normpath(_plain(os.path.realpath(path))))


def _within(path: str, roots: Sequence[str]) -> bool:
    key = os.path.normcase(os.path.normpath(path))
    return any(key == r or key.startswith(r.rstrip("\\/") + os.sep) for r in roots)


def is_link(st: os.stat_result) -> bool:
    return (stat.S_ISLNK(st.st_mode)
            or bool(getattr(st, "st_file_attributes", 0) & FILE_ATTRIBUTE_REPARSE_POINT))


def is_linked_path(path: str) -> bool:
    """Is ``path``, or a folder above it, a junction or a symlink?"""
    path = os.path.abspath(path)
    while True:
        try:
            if is_link(os.lstat(_long(path))):
                return True
        except OSError:
            pass
        parent = os.path.dirname(path)
        if parent == path:
            return False
        path = parent


def hard_link_names(path: str) -> Optional[List[str]]:
    """Every full path that names the file at ``path`` (Windows). None where the
    system cannot list them (not Windows, or the call failed)."""
    if os.name != "nt":
        return None
    import ctypes
    from ctypes import wintypes
    k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    first, following, close = k32.FindFirstFileNameW, k32.FindNextFileNameW, k32.FindClose
    first.restype = wintypes.HANDLE
    first.argtypes = [wintypes.LPCWSTR, wintypes.DWORD, ctypes.POINTER(wintypes.DWORD),
                      wintypes.LPWSTR]
    following.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD), wintypes.LPWSTR]
    close.argtypes = [wintypes.HANDLE]
    size = 32768
    buf = ctypes.create_unicode_buffer(size)
    length = wintypes.DWORD(size)
    handle = first(_long(path), 0, ctypes.byref(length), buf)
    if handle in (None, wintypes.HANDLE(-1).value):
        return None
    # The names come back without their drive; a hard link never leaves its volume.
    drive = os.path.splitdrive(_plain(os.path.abspath(path)))[0]
    names = []
    try:
        while True:
            names.append(drive + buf.value)
            length = wintypes.DWORD(size)
            if not following(handle, ctypes.byref(length), buf):
                # 38 is ERROR_HANDLE_EOF; any other end is a listing cut short.
                return names if ctypes.get_last_error() == 38 else None
    finally:
        close(handle)


def stays_inside(path: str, allowed_roots: Sequence[str]) -> bool:
    """Does ``path`` itself, with every link on the way resolved, lie in the roots?"""
    return _within(_plain(os.path.realpath(_long(path))), [_key(r) for r in allowed_roots])


def leads_outside(target: str, allowed_roots: Sequence[str],
                  names_of: Optional[NamesOf] = None) -> List[OutsideLink]:
    """``find`` for a link that is about to be made to ``target``: the target itself
    must be allowed too."""
    real = _plain(os.path.realpath(_long(target)))
    if not _within(real, [_key(r) for r in allowed_roots]):
        return [OutsideLink(target, real, "junction")]
    return find(real, allowed_roots, names_of=names_of)


def find(start: str, allowed_roots: Sequence[str], limit: Optional[int] = 50,
         names_of: Optional[NamesOf] = None) -> List[OutsideLink]:
    """Every way a write below ``start`` could land outside ``allowed_roots`` (the
    umbrella, and the copy itself when it was put elsewhere), at most ``limit``
    (None = all). ``start`` is judged first: a copy whose own folder, or a folder
    above it, is a link out of the roots leads outside as a whole.

    A link whose target is allowed is followed, once per target. A file with more
    than one name is judged by all of them, also when a link leads to it. On Windows a file whose names, or a
    folder whose content, cannot be read is reported too: not knowing is not safe.
    Off Windows the names cannot be listed, and no game is flown there."""
    names_of = names_of or hard_link_names
    roots = [_key(r) for r in allowed_roots]
    if os.path.lexists(_long(start)):
        real = _plain(os.path.realpath(_long(start)))
        if not _within(real, roots):
            return [OutsideLink(start, real, "junction")]
    out: List[OutsideLink] = []
    seen = set()
    todo = [start]
    while todo and (limit is None or len(out) < limit):
        folder = todo.pop()
        key = _key(folder)
        if key in seen:
            continue
        seen.add(key)
        try:
            children = sorted(os.listdir(_long(folder)))
        except OSError:
            if os.path.lexists(_long(folder)):
                out.append(OutsideLink(folder, UNREADABLE, "unknown"))
            continue
        for name in children:
            path = file = os.path.join(folder, name)
            try:
                st = os.lstat(_long(path))
            except FileNotFoundError:
                continue
            except OSError:
                out.append(OutsideLink(path, UNREADABLE, "unknown"))
                continue
            if is_link(st):
                target = _plain(os.path.realpath(_long(path)))
                if not _within(target, roots):
                    out.append(OutsideLink(path, target, "junction"))
                    continue
                file = target
                try:
                    st = os.stat(_long(target))
                except OSError:
                    continue  # it leads to nothing
            if stat.S_ISDIR(st.st_mode):
                todo.append(file)
            elif st.st_nlink > 1:
                names = names_of(file)
                if names is None:
                    if os.name == "nt":
                        out.append(OutsideLink(path, UNREADABLE, "unknown"))
                    continue
                outside = [n for n in names if not _within(n, roots)]
                if outside:
                    out.append(OutsideLink(path, outside[0], "hard-link"))
    return out[:limit]


def describe(links: Sequence[OutsideLink], show: int = 3) -> str:
    """One line for a refusal: how many, and the first few by name."""
    head = "; ".join("%s %s -> %s" % (l.kind, l.path, l.target) for l in links[:show])
    more = "" if len(links) <= show else " (and %d more)" % (len(links) - show)
    return "%d path(s) lead outside the harness folder: %s%s" % (len(links), head, more)
