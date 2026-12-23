#!/usr/bin/env python3
"""Survey Kerbin's equator for space-race site candidates (design spike S1).

docs/dev/design-competitive-multiplayer.md (section 7.3) places three copies of
the KSC on Kerbin's equator, a quarter and a half turn away from the stock one.
Whether those places are dry and flat cannot be read from files, so this tool
asks the running game: it samples the stock terrain height through kRPC and
ranks the spots near each target longitude.

It only READS (body.surface_height / body.biome_at). It flies nothing, changes
nothing in the save, and needs KSP to sit in any loaded scene (Space Center is
enough) with the kRPC server up, as the provisioned automation instance has it
(127.0.0.1:50000/50001).

What it writes, under ``<umbrella>/logs/terrain/<YYYY-MM-DD>/`` by default
(never the repo tree):

    coarse.csv           lat, lon, height (0 = ocean), one row per coarse sample
    biomes.csv           lon, biome along the KSC latitude
    ksc_fine.csv         fine grid around the stock KSC (the reference footprint)
    fine_<target>_<n>.csv  fine grid around each shortlisted candidate
    summary.json         everything below, machine readable
    summary.txt          the shortlist per target, human readable

Usage (from harness/, with the mission venv python)::

    missions/.venv/Scripts/python tools/kerbin_equator_scan.py
        [--host 127.0.0.1] [--rpc-port 50000] [--stream-port 50001]
        [--out DIR] [--coarse-step 0.1] [--fine-step 0.025]
        [--search-deg 30] [--shortlist 4] [--selftest]

``--rescore DIR`` needs no game: it scores every possible site centre on the KSC's
latitude (spike S1b) over the band files in DIR (see ``read_band``) and writes
``score.txt`` and ``score.json`` beside them.

``--selftest`` runs the pure analysis over a synthetic planet with no game and
no kRPC, and exits non-zero on a wrong answer.
"""

from __future__ import annotations

import argparse
import array
import csv
import datetime
import json
import math
import os
import sys
import tempfile
import time
from typing import Callable, Dict, Iterable, List, Optional, Sequence, Tuple

KERBIN_RADIUS_M = 600000.0
METERS_PER_DEG = KERBIN_RADIUS_M * math.pi / 180.0  # 10471.98 m at the equator

# The stock KSC, from Source/Parsek/Ghost/SpawnCollisionDetector.cs (pad and runway
# threshold) and their midpoint as the footprint centre.
KSC_PAD = (-0.0972, -74.5575)
KSC_RUNWAY = (-0.0502, -74.7300)
KSC_CENTER = (-0.0737, -74.6438)

# Site targets: a half turn and the two quarter turns from the KSC centre.
TARGETS = (("opposite", 180.0), ("quarter_east", 90.0), ("quarter_west", -90.0))

# Coarse rows: latitudes around the KSC's, so a footprint can be judged in both
# directions. The fine grids are centred on the KSC latitude itself.
COARSE_LAT_HALF_SPAN = 0.5
# Radii (m) over which a candidate's flatness is reported.
REPORT_RADII_M = (1500.0, 3000.0, 5000.0, 7500.0)
FINE_HALF_SPAN_M = 7500.0
# A coarse window must be dry everywhere within this radius to be shortlisted.
SHORTLIST_DRY_RADIUS_M = 3000.0
OCEAN_HEIGHT_M = 0.5  # surface_height reports 0 over ocean


def wrap_lon(lon: float) -> float:
    """Longitude into [-180, 180)."""
    return (lon + 180.0) % 360.0 - 180.0


def lon_delta(a: float, b: float) -> float:
    """Signed shortest difference a - b in degrees."""
    return wrap_lon(a - b)


def frange(start: float, stop: float, step: float) -> List[float]:
    n = int(round((stop - start) / step))
    return [round(start + i * step, 6) for i in range(n + 1)]


def surface_offset_m(lat: float, lon: float, lat0: float, lon0: float) -> Tuple[float, float]:
    """(east, north) metres of (lat, lon) from (lat0, lon0), small-angle."""
    east = lon_delta(lon, lon0) * METERS_PER_DEG * math.cos(math.radians(lat0))
    north = (lat - lat0) * METERS_PER_DEG
    return east, north


def window_stats(samples: Iterable[Tuple[float, float, float]], lat0: float, lon0: float,
                 radius_m: float) -> Optional[Dict[str, float]]:
    """Height statistics of the samples within radius_m of (lat0, lon0)."""
    hs: List[float] = []
    for lat, lon, h in samples:
        east, north = surface_offset_m(lat, lon, lat0, lon0)
        if east * east + north * north <= radius_m * radius_m:
            hs.append(h)
    if not hs:
        return None
    n = len(hs)
    mean = sum(hs) / n
    var = sum((h - mean) ** 2 for h in hs) / n
    ocean = sum(1 for h in hs if h <= OCEAN_HEIGHT_M)
    return {
        "samples": n,
        "min": min(hs),
        "max": max(hs),
        "mean": mean,
        "stddev": math.sqrt(var),
        "range": max(hs) - min(hs),
        "oceanFraction": ocean / float(n),
    }


def shortlist_candidates(coarse: Sequence[Tuple[float, float, float]], center_lat: float,
                         target_lon: float, search_deg: float, ksc_mean: float,
                         keep: int, min_separation_deg: float = 1.0) -> List[Dict[str, float]]:
    """Rank coarse longitudes near target_lon as site centres. Pure.

    A centre qualifies when every coarse sample within SHORTLIST_DRY_RADIUS_M is
    dry. The score (lower is better) is the height range in that window, plus
    how far the mean sits from the KSC's own ground, plus a small cost per
    degree away from the target so that the nearest good spot wins a tie.
    """
    lons = sorted({lon for lat, lon, _ in coarse
                   if abs(lon_delta(lon, target_lon)) <= search_deg})
    near = [s for s in coarse if abs(lon_delta(s[1], target_lon)) <= search_deg + 1.0]
    scored: List[Dict[str, float]] = []
    for lon in lons:
        st = window_stats(near, center_lat, lon, SHORTLIST_DRY_RADIUS_M)
        if st is None or st["oceanFraction"] > 0.0:
            continue
        off = abs(lon_delta(lon, target_lon))
        score = st["range"] + 0.25 * abs(st["mean"] - ksc_mean) + 2.0 * off
        scored.append({"lon": lon, "offsetDeg": off, "score": score,
                       "coarseRange": st["range"], "coarseMean": st["mean"]})
    scored.sort(key=lambda c: c["score"])
    picked: List[Dict[str, float]] = []
    for c in scored:
        if all(abs(lon_delta(c["lon"], p["lon"])) >= min_separation_deg for p in picked):
            picked.append(c)
        if len(picked) >= keep:
            break
    return picked


def max_step_slope_deg(grid: Dict[Tuple[float, float], float], step_deg: float,
                       lat0: float, lon0: float, radius_m: float) -> float:
    """Steepest slope (degrees) between neighbouring fine samples within radius_m."""
    worst = 0.0
    for (lat, lon), h in grid.items():
        east, north = surface_offset_m(lat, lon, lat0, lon0)
        if east * east + north * north > radius_m * radius_m:
            continue
        for dlat, dlon in ((step_deg, 0.0), (0.0, step_deg)):
            other = grid.get((round(lat + dlat, 6), round(wrap_lon(lon + dlon), 6)))
            if other is None:
                continue
            run = step_deg * METERS_PER_DEG
            worst = max(worst, math.degrees(math.atan2(abs(other - h), run)))
    return worst


def describe_fine(grid: Dict[Tuple[float, float], float], step_deg: float,
                  lat0: float, lon0: float) -> Dict[str, object]:
    samples = [(lat, lon, h) for (lat, lon), h in grid.items()]
    out: Dict[str, object] = {"lat": lat0, "lon": lon0, "radii": {}}
    for r in REPORT_RADII_M:
        st = window_stats(samples, lat0, lon0, r)
        if st is not None:
            st["maxSlopeDeg"] = max_step_slope_deg(grid, step_deg, lat0, lon0, r)
        out["radii"][str(int(r))] = st
    return out


# --- sampling (the only part that needs the game) ---------------------------

def sample_grid(height_fn: Callable[[float, float], float], lats: Sequence[float],
                lons: Sequence[float], label: str,
                progress: Callable[[str], None]) -> Dict[Tuple[float, float], float]:
    grid: Dict[Tuple[float, float], float] = {}
    total = len(lats) * len(lons)
    done = 0
    start = time.monotonic()
    last = start
    for lat in lats:
        for lon in lons:
            grid[(round(lat, 6), round(wrap_lon(lon), 6))] = float(height_fn(lat, wrap_lon(lon)))
            done += 1
            now = time.monotonic()
            if now - last >= 15.0:
                rate = done / max(now - start, 1e-6)
                progress("%s: %d/%d samples, %.0f/s, about %.0f s left"
                         % (label, done, total, rate, (total - done) / max(rate, 1e-6)))
                last = now
    progress("%s: %d samples in %.1f s" % (label, total, time.monotonic() - start))
    return grid


def fine_axes(lat0: float, lon0: float, step_deg: float) -> Tuple[List[float], List[float]]:
    half = FINE_HALF_SPAN_M / METERS_PER_DEG
    n = int(math.ceil(half / step_deg))
    lats = [round(lat0 + i * step_deg, 6) for i in range(-n, n + 1)]
    lons = [round(wrap_lon(lon0 + i * step_deg), 6) for i in range(-n, n + 1)]
    return lats, lons


def write_grid_csv(path: str, grid: Dict[Tuple[float, float], float]) -> None:
    with open(path, "w", newline="", encoding="ascii") as f:
        w = csv.writer(f)
        w.writerow(["lat", "lon", "height_m"])
        for (lat, lon) in sorted(grid):
            w.writerow(["%.6f" % lat, "%.6f" % lon, "%.2f" % grid[(lat, lon)]])


def run_survey(height_fn: Callable[[float, float], float],
               biome_fn: Optional[Callable[[float, float], str]],
               out_dir: Optional[str], coarse_step: float, fine_step: float,
               search_deg: float, keep: int,
               progress: Callable[[str], None]) -> Dict[str, object]:
    """The whole survey over a height function. Game-free apart from height_fn."""
    center_lat, center_lon = KSC_CENTER
    summary: Dict[str, object] = {
        "kscCenter": {"lat": center_lat, "lon": center_lon},
        "coarseStepDeg": coarse_step, "fineStepDeg": fine_step,
        "searchDeg": search_deg, "targets": {},
    }

    # 1. The reference: what the stock KSC footprint looks like.
    lats, lons = fine_axes(center_lat, center_lon, fine_step)
    ksc_grid = sample_grid(height_fn, lats, lons, "KSC reference", progress)
    ksc = describe_fine(ksc_grid, fine_step, center_lat, center_lon)
    ksc["padHeight"] = float(height_fn(*KSC_PAD))
    ksc["runwayHeight"] = float(height_fn(*KSC_RUNWAY))
    summary["ksc"] = ksc
    ksc_mean = ksc["radii"]["1500"]["mean"]  # type: ignore[index]

    # 2. Coarse rows around the KSC latitude, all the way round.
    coarse_lats = frange(center_lat - COARSE_LAT_HALF_SPAN, center_lat + COARSE_LAT_HALF_SPAN,
                         coarse_step)
    coarse_lons = [round(wrap_lon(-180.0 + i * coarse_step), 6)
                   for i in range(int(round(360.0 / coarse_step)))]
    coarse_grid = sample_grid(height_fn, coarse_lats, coarse_lons, "coarse scan", progress)
    coarse = [(lat, lon, h) for (lat, lon), h in coarse_grid.items()]

    biomes: List[Tuple[float, str]] = []
    if biome_fn is not None:
        for lon in coarse_lons:
            biomes.append((lon, str(biome_fn(center_lat, lon))))
        progress("biomes: %d samples" % len(biomes))

    # How much of the KSC latitude row is dry at all.
    row = [h for (lat, lon), h in coarse_grid.items()
           if abs(lat - min(coarse_lats, key=lambda v: abs(v - center_lat))) < 1e-6]
    summary["equatorDryFraction"] = (sum(1 for h in row if h > OCEAN_HEIGHT_M) / float(len(row))
                                     if row else None)

    # 3. Shortlist near each target and look closely.
    fine_grids: Dict[str, Dict[Tuple[float, float], float]] = {}
    for name, turn in TARGETS:
        target_lon = wrap_lon(center_lon + turn)
        picks = shortlist_candidates(coarse, center_lat, target_lon, search_deg, ksc_mean, keep)
        entries = []
        for i, c in enumerate(picks):
            lats, lons = fine_axes(center_lat, c["lon"], fine_step)
            grid = sample_grid(height_fn, lats, lons, "%s #%d" % (name, i + 1), progress)
            fine_grids["%s_%d" % (name, i + 1)] = grid
            d = describe_fine(grid, fine_step, center_lat, c["lon"])
            d.update(c)
            if biome_fn is not None:
                d["biome"] = str(biome_fn(center_lat, c["lon"]))
            entries.append(d)
        summary["targets"][name] = {  # type: ignore[index]
            "targetLon": target_lon,
            "targetHeight": float(height_fn(center_lat, target_lon)),
            "targetBiome": str(biome_fn(center_lat, target_lon)) if biome_fn else None,
            "candidates": entries,
        }

    if out_dir:
        os.makedirs(out_dir, exist_ok=True)
        write_grid_csv(os.path.join(out_dir, "coarse.csv"), coarse_grid)
        write_grid_csv(os.path.join(out_dir, "ksc_fine.csv"), ksc_grid)
        for key, grid in fine_grids.items():
            write_grid_csv(os.path.join(out_dir, "fine_%s.csv" % key), grid)
        if biomes:
            with open(os.path.join(out_dir, "biomes.csv"), "w", newline="", encoding="ascii") as f:
                w = csv.writer(f)
                w.writerow(["lon", "biome"])
                for lon, b in biomes:
                    w.writerow(["%.6f" % lon, b])
        with open(os.path.join(out_dir, "summary.json"), "w", encoding="ascii") as f:
            json.dump(summary, f, indent=2, sort_keys=True)
        with open(os.path.join(out_dir, "summary.txt"), "w", encoding="ascii") as f:
            f.write(format_summary(summary))
    return summary


def format_summary(summary: Dict[str, object]) -> str:
    lines: List[str] = []
    ksc = summary["ksc"]  # type: ignore[assignment]
    lines.append("Kerbin equator survey (heights in metres above sea level, 0 = ocean)")
    lines.append("")
    lines.append("Stock KSC reference at lat %.4f lon %.4f: pad %.1f, runway %.1f"
                 % (ksc["lat"], ksc["lon"], ksc["padHeight"], ksc["runwayHeight"]))  # type: ignore[index]
    lines.extend(_radius_lines(ksc["radii"]))  # type: ignore[index]
    dry = summary.get("equatorDryFraction")
    if dry is not None:
        lines.append("")
        lines.append("Dry fraction of the KSC latitude all the way round: %.0f%%" % (100.0 * dry))
    for name, t in summary["targets"].items():  # type: ignore[union-attr]
        lines.append("")
        lines.append("Target %s: lon %.3f (height there %.1f, biome %s)"
                     % (name, t["targetLon"], t["targetHeight"], t.get("targetBiome")))
        if not t["candidates"]:
            lines.append("  no dry spot within the search range")
        for i, c in enumerate(t["candidates"]):
            lines.append("  #%d lon %.3f (%.2f deg from target, biome %s, score %.1f)"
                         % (i + 1, c["lon"], c["offsetDeg"], c.get("biome"), c["score"]))
            lines.extend("  " + ln for ln in _radius_lines(c["radii"]))
    lines.append("")
    return "\n".join(lines)


def _radius_lines(radii: Dict[str, Optional[Dict[str, float]]]) -> List[str]:
    out = []
    for r in sorted(radii, key=lambda k: int(k)):
        st = radii[r]
        if st is None:
            continue
        out.append("  within %5s m: min %7.1f max %7.1f mean %7.1f range %6.1f "
                   "ocean %3.0f%% steepest %4.1f deg (%d samples)"
                   % (r, st["min"], st["max"], st["mean"], st["range"],
                      100.0 * st["oceanFraction"], st.get("maxSlopeDeg", 0.0), st["samples"]))
    return out


# --- scoring site centres over a dense band (spike S1b, no game) ---------------

# The site table's own centre (Source/Parsek/RaceCore/SiteTable.cs), the point the buildings stand
# around; KSC_CENTER above is the older midpoint the first survey used.
SITE_CENTER = (-0.074, -74.64)
# Stock's KSC ground patch is NOT centred there: PQSMod_MapDecalTangent position (157000, -3000, -570000),
# angle 220. A site's patch is that one turned by the site's longitude, so it keeps this offset.
PATCH_CENTER = (-0.290727, -74.600388)
PATCH_POSITION = (157000.0, -3000.0, -570000.0)
PATCH_ANGLE_DEG = 220.0
FOOTPRINT_RADIUS_M = 3000.0
PATCH_HALF_M = 7500.0  # its `radius` (spike S4a), half the side: OnVertexBuildHeight tests a square
RING_WIDTH_M = 500.0
DRY_MIN_M = 5.0
SHORE_MARGIN_M = 1000.0  # no sea this near to the footprint's edge
MAX_OFFSET_DEG = 3.5
RING_LIMIT = 1.5  # times the stock KSC's own step
CENTRE_STEP_DEG = 0.02
# Slot -> (the centre in the site table now, its ground level).
SITES = {1: (106.7, 135.0), 2: (18.8, 520.0), 3: (-166.56, 716.0)}


# From how far north of a shape's middle a row runs, the metres east where it enters and leaves the shape;
# the first above the second when it misses it.
Span = Callable[[float], Tuple[float, float]]


class Band:
    """Heights on a regular grid: rows from the south, columns from the west, one step in both."""

    def __init__(self, lat0: float, lon0: float, step: float, rows: int, columns: int,
                 heights: Sequence[float]):
        if len(heights) != rows * columns:
            raise ValueError("%d heights for %d x %d" % (len(heights), rows, columns))
        self.lat0, self.lon0, self.step = lat0, lon0, step
        self.rows, self.columns, self.heights = rows, columns, heights

    def around(self, lat: float, lon: float, radius: float) -> Optional[List[float]]:
        """The heights within a radius of a point; None when the band ends before it."""
        return self._between(lat, lon, radius, lambda north: _disk_span(north, radius), None)

    def square(self, lat: float, lon: float, half_in: float, half_out: float) -> Optional[List[float]]:
        """The heights between two squares turned like the ground patch around a point; None when the band
        ends before the outer one."""
        reach = half_out * max(abs(a) + abs(b) for a, b in zip(*PATCH_AXES))
        return self._between(lat, lon, reach, lambda north: _square_span(north, half_out),
                             (lambda north: _square_span(north, half_in)) if half_in > 0.0 else None)

    def _between(self, lat: float, lon: float, reach_m: float, outer: Span, inner: Optional[Span]
                 ) -> Optional[List[float]]:
        cell = self.step * METERS_PER_DEG
        row0 = (lat - self.lat0) / self.step
        col0 = lon_delta(lon, self.lon0) / self.step
        reach = reach_m / cell
        if row0 - reach < 0 or col0 - reach < 0 or row0 + reach > self.rows - 1 \
                or col0 + reach > self.columns - 1:
            return None
        out: List[float] = []
        for row in range(int(math.ceil(row0 - reach)), int(row0 + reach) + 1):
            north = (row - row0) * cell
            base = row * self.columns
            west, east = outer(north)
            if west > east:
                continue
            first, last = base + int(math.ceil(col0 + west / cell)), base + int(col0 + east / cell)
            hole = inner(north) if inner is not None else (1.0, 0.0)
            if hole[0] > hole[1]:
                out.extend(self.heights[first:last + 1])
            else:
                out.extend(self.heights[first:base + int(math.ceil(col0 + hole[0] / cell))])
                out.extend(self.heights[base + int(col0 + hole[1] / cell) + 1:last + 1])
        return out


def _disk_span(north: float, radius: float) -> Tuple[float, float]:
    left = radius * radius - north * north
    return (-math.sqrt(left), math.sqrt(left)) if left >= 0.0 else (1.0, 0.0)


def _square_span(north: float, half: float) -> Tuple[float, float]:
    west, east = -math.inf, math.inf
    for e, n in PATCH_AXES:  # both parts of both sides are far from 0: the patch stands askew
        a, b = sorted(((-half - n * north) / e, (half - n * north) / e))
        west, east = max(west, a), min(east, b)
    return west, east


def _patch_axes() -> Tuple[Tuple[float, float], Tuple[float, float]]:
    """The patch's two sides as (east, north) directions, from stock's rot = AngleAxis(angle, up) *
    FromToRotation(position, up), which lays north along -position and leaves the east-west axis alone."""
    x, _, z = PATCH_POSITION
    size = math.hypot(x, z)
    x, z = x / size, z / size
    c, s = math.cos(math.radians(PATCH_ANGLE_DEG)), math.sin(math.radians(PATCH_ANGLE_DEG))

    def turned(a: float, b: float) -> Tuple[float, float]:
        return a * c + b * s, -a * s + b * c
    east, north = turned(-z, x), turned(-x, -z)
    return (east[0], north[0]), (east[1], north[1])


PATCH_AXES = _patch_axes()


def patch_center(lat: float, lon: float) -> Tuple[float, float]:
    """Where the ground patch of a space center at (lat, lon) is centred."""
    return lat + PATCH_CENTER[0] - SITE_CENTER[0], wrap_lon(lon + PATCH_CENTER[1] - SITE_CENTER[1])


def read_band(path: str) -> Band:
    """A band file: one ASCII line ``lat0 lon0 step rows columns``, then the heights as little-endian
    32-bit floats, row by row from the south-west corner."""
    with open(path, "rb") as f:
        lat0, lon0, step, rows, columns = f.readline().decode("ascii").split()
        heights = array.array("f")
        heights.frombytes(f.read())
    if sys.byteorder == "big":
        heights.byteswap()
    return Band(float(lat0), float(lon0), float(step), int(rows), int(columns), heights)


def percentile(values: Sequence[float], share: float) -> float:
    ordered = sorted(values)
    return ordered[min(len(ordered) - 1, int(share * len(ordered)))]


def ring_jump(band: Band, lat: float, lon: float, level: float) -> Optional[Dict[str, float]]:
    """How far the natural ground just outside the patch of a space center at (lat, lon), the sea's
    surface where it is lower, lies from the patch's level."""
    ring = band.square(*patch_center(lat, lon), PATCH_HALF_M, PATCH_HALF_M + RING_WIDTH_M)
    if not ring:
        return None
    jumps = [abs(max(h, 0.0) - level) for h in ring]
    return {"max": max(jumps), "mean": sum(jumps) / len(jumps), "p95": percentile(jumps, 0.95)}


def score_centre(band: Band, lat: float, lon: float, level: Optional[float] = None) -> Optional[Dict[str, float]]:
    """One centre's readings; None too near to the band's edge. The level is the footprint's median
    height unless one is given."""
    footprint = band.around(lat, lon, FOOTPRINT_RADIUS_M)
    shore = band.around(lat, lon, FOOTPRINT_RADIUS_M + SHORE_MARGIN_M)
    patch = band.square(*patch_center(lat, lon), 0.0, PATCH_HALF_M)
    if not footprint or not shore or not patch:
        return None
    if level is None:
        level = percentile(footprint, 0.5)
    ring = ring_jump(band, lat, lon, level)
    if ring is None:
        return None
    return {"lat": lat, "lon": wrap_lon(lon), "level": level,
            "footprintMin": min(footprint), "footprintMax": max(footprint), "shoreMin": min(shore),
            "seaInPatch": sum(1 for h in patch if h <= OCEAN_HEIGHT_M) / float(len(patch)),
            "ringMax": ring["max"], "ringMean": ring["mean"], "ringP95": ring["p95"]}


def failures(c: Dict[str, float], ideal_lon: float, stock_p95: float) -> List[str]:
    """What keeps a centre from being a site; empty when it passes."""
    out = []
    if c["footprintMin"] < DRY_MIN_M:
        out.append("footprint wet")
    if c["shoreMin"] <= OCEAN_HEIGHT_M:
        out.append("sea at the footprint")
    if c["ringP95"] > RING_LIMIT * stock_p95:
        out.append("step at the edge")
    if abs(lon_delta(c["lon"], ideal_lon)) > MAX_OFFSET_DEG:
        out.append("too far from the ideal place")
    return out


def rescore(stock: Band, bands: Dict[int, Band]) -> Dict[str, object]:
    """Every centre on the KSC's latitude within MAX_OFFSET_DEG of each ideal place, by the step at
    the patch's edge; the site table's own centre is scored with the level it has."""
    lat = SITE_CENTER[0]
    ksc = score_centre(stock, lat, SITE_CENTER[1])
    if ksc is None:
        raise ValueError("the stock band does not hold the whole patch and its ring")
    out: Dict[str, object] = {"stock": ksc, "sites": {}}
    for slot, band in sorted(bands.items()):
        ideal = wrap_lon(SITE_CENTER[1] + {1: 180.0, 2: 90.0, 3: -90.0}[slot])
        passing, high_edge, reasons = [], [], {}
        steps = int(round(MAX_OFFSET_DEG / CENTRE_STEP_DEG))
        for i in range(-steps, steps + 1):
            c = score_centre(band, lat, ideal + i * CENTRE_STEP_DEG)
            why = ["outside the band"] if c is None else failures(c, ideal, ksc["ringP95"])
            for reason in why:
                reasons[reason] = reasons.get(reason, 0) + 1
            if not why:
                passing.append(c)
            elif why == ["step at the edge"]:
                high_edge.append(c)
        passing.sort(key=lambda c: c["ringP95"])
        high_edge.sort(key=lambda c: c["ringP95"])
        now = score_centre(band, lat, SITES[slot][0], SITES[slot][1])
        out["sites"][slot] = {  # type: ignore[index]
            "idealLon": ideal, "now": now,
            "nowFailures": ["outside the band"] if now is None else failures(now, ideal, ksc["ringP95"]),
            "passing": len(passing), "failed": reasons, "best": passing[:5],
            # With none that passes, the plan takes a dry place with a higher edge.
            "highEdge": [] if passing else high_edge}
    return out


def format_rescore(result: Dict[str, object]) -> str:
    def line(c: Dict[str, float]) -> str:
        return ("lon %9.3f level %6.1f footprint %6.1f to %6.1f shore min %6.1f sea in patch %4.1f%% "
                "edge step p95 %6.1f mean %6.1f max %6.1f"
                % (c["lon"], c["level"], c["footprintMin"], c["footprintMax"], c["shoreMin"],
                   100.0 * c["seaInPatch"], c["ringP95"], c["ringMean"], c["ringMax"]))
    out = ["stock KSC   " + line(result["stock"])]  # type: ignore[arg-type]
    for slot, s in result["sites"].items():  # type: ignore[union-attr]
        out.append("site %d, ideal %.2f: %d centres pass, the others: %s"
                   % (slot, s["idealLon"], s["passing"], s["failed"] or "none"))
        if s["now"] is not None:
            out.append("  now       " + line(s["now"]) + "  " + (", ".join(s["nowFailures"]) or "passes"))
        else:
            out.append("  now       outside the band")
        out.extend("  best #%d   " % (i + 1) + line(c) for i, c in enumerate(s["best"]))
        out.extend("  dry  #%d   " % (i + 1) + line(c) for i, c in enumerate(s["highEdge"]))
    return "\n".join(out) + "\n"


def rescore_dir(folder: str) -> str:
    result = rescore(read_band(os.path.join(folder, "band_stock.f32")),
                     {slot: read_band(os.path.join(folder, "band_site%d.f32" % slot)) for slot in SITES})
    text = format_rescore(result)
    with open(os.path.join(folder, "score.txt"), "w", encoding="ascii") as f:
        f.write(text)
    with open(os.path.join(folder, "score.json"), "w", encoding="ascii") as f:
        json.dump(result, f, indent=2)
    return text


# --- self test ---------------------------------------------------------------

def _selftest() -> int:
    """A synthetic Kerbin: ocean everywhere except a flat plateau near the
    opposite target and a rough ridge nearer to it. The plateau must win."""
    center_lat, center_lon = KSC_CENTER
    opposite = wrap_lon(center_lon + 180.0)
    plateau = wrap_lon(opposite + 6.0)
    ridge = wrap_lon(opposite + 2.0)

    def height(lat: float, lon: float) -> float:
        if abs(lon_delta(lon, center_lon)) < 2.0:
            return 65.0
        if abs(lon_delta(lon, plateau)) < 1.5:
            return 70.0
        if abs(lon_delta(lon, ridge)) < 1.0:
            return 400.0 + 300.0 * math.sin(math.radians(lon * 400.0)) + 2000.0 * abs(lat - center_lat)
        return 0.0

    summary = run_survey(height, None, None, coarse_step=0.25, fine_step=0.1,
                         search_deg=20.0, keep=2, progress=lambda s: None)
    cands = summary["targets"]["opposite"]["candidates"]  # type: ignore[index]
    problems: List[str] = []
    if not cands:
        problems.append("no candidate found for the opposite target")
    else:
        best = cands[0]
        if abs(lon_delta(best["lon"], plateau)) > 1.5:
            problems.append("best candidate at lon %.2f, expected the plateau near %.2f"
                            % (best["lon"], plateau))
        if best["radii"]["3000"]["range"] > 1.0:
            problems.append("plateau reported as not flat")
    if summary["targets"]["quarter_east"]["candidates"]:  # type: ignore[index]
        problems.append("a candidate was found in open ocean")
    if abs(wrap_lon(190.0) - (-170.0)) > 1e-9 or abs(lon_delta(-179.0, 179.0) - 2.0) > 1e-9:
        problems.append("longitude wrap is wrong")
    problems.extend(_selftest_rescore())
    for p in problems:
        print("SELFTEST FAIL: " + p)
    print("selftest %s" % ("FAILED" if problems else "ok"))
    return 1 if problems else 0


def _selftest_rescore() -> List[str]:
    """Flat dry ground at a site's own place passes, sea beside it and a steep slope do not, and
    the flattest edge is the best centre. The patch reaches further south than north of a centre."""
    step = 0.02

    def band(centre: float, half: float, height: Callable[[float], float]) -> Band:
        rows, columns = int(round(2.6 / step)) + 1, int(round(2.0 * half / step)) + 1
        west = centre - half
        row = [height(lon_delta(west + i * step, centre)) for i in range(columns)]
        return Band(SITE_CENTER[0] - 1.3, wrap_lon(west), step, rows, columns, array.array("f", row * rows))

    problems: List[str] = []
    stock = band(SITE_CENTER[1], 1.3, lambda d: 66.0 + 40.0 * abs(d))
    ideal = wrap_lon(SITE_CENTER[1] + 180.0)
    flat = band(ideal, 4.8, lambda d: 130.0 + 30.0 * abs(d - 1.0))
    sea = band(wrap_lon(SITE_CENTER[1] + 90.0), 4.8, lambda d: 60.0 if d < 0.25 - 0.4 * (d > 1.0) else -50.0)
    slope = band(wrap_lon(SITE_CENTER[1] - 90.0), 4.8, lambda d: 5000.0 + 500.0 * d)
    with tempfile.TemporaryDirectory() as folder:
        for name, b in (("stock", stock), ("site1", flat), ("site2", sea), ("site3", slope)):
            with open(os.path.join(folder, "band_%s.f32" % name), "wb") as f:
                f.write(("%r %r %r %d %d\n" % (b.lat0, b.lon0, b.step, b.rows, b.columns)).encode("ascii"))
                data = array.array("f", b.heights)
                if sys.byteorder == "big":
                    data.byteswap()
                f.write(data.tobytes())
        rescore_dir(folder)
        with open(os.path.join(folder, "score.json"), encoding="ascii") as f:
            sites = json.load(f)["sites"]
    best = sites["1"]["best"]
    if not best or abs(lon_delta(best[0]["lon"], ideal + 1.0)) > 0.1 or sites["1"]["nowFailures"]:
        problems.append("rescore: the flattest place of site 1 is not the best, or its own centre fails")
    failed = sites["2"]["failed"]
    if any(lon_delta(c["lon"], sites["2"]["idealLon"]) > 0.25 - 4000.0 / METERS_PER_DEG
           for c in sites["2"]["best"]) \
            or not failed.get("sea at the footprint", 0) > failed.get("footprint wet", 0) > 0:
        problems.append("rescore: a centre beside the sea passes")
    if sites["3"]["passing"] or not sites["3"]["failed"].get("step at the edge"):
        problems.append("rescore: a centre on a steep slope passes")
    if flat.around(SITE_CENTER[0] + 1.2, ideal, 3000.0) is not None \
            or flat.square(SITE_CENTER[0] + 0.6, ideal, 0.0, PATCH_HALF_M) is not None:
        problems.append("rescore: ground past the band's edge is read")
    # Sea from 8.2 km south of the centre: nearer than the patch's southern edge, and beyond its northern
    # one if the rows were read the wrong way round.
    shore = SITE_CENTER[0] - 8200.0 / METERS_PER_DEG
    heights = array.array("f")
    for row in range(flat.rows):
        heights.extend([130.0 if flat.lat0 + row * step > shore else -50.0] * flat.columns)
    south = Band(flat.lat0, flat.lon0, step, flat.rows, flat.columns, heights)
    c = score_centre(south, SITE_CENTER[0], ideal)
    if c is None or c["ringP95"] != 130.0 or not 0.03 < c["seaInPatch"] < 0.3 or c["shoreMin"] != 130.0:
        problems.append("rescore: the sea south of a centre is not at the patch's edge")
    if abs(math.hypot(*PATCH_AXES[0]) - 1.0) > 1e-9 or abs(PATCH_AXES[0][1] + 0.416287) > 1e-5:
        problems.append("rescore: the patch is turned the wrong way")
    return problems


# --- shell -------------------------------------------------------------------

def _default_out_dir() -> str:
    here = os.path.dirname(os.path.abspath(__file__))
    umbrella = os.path.dirname(os.path.dirname(os.path.dirname(here)))
    return os.path.join(umbrella, "logs", "terrain", datetime.date.today().isoformat())


def main(argv: Optional[Sequence[str]] = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("--host", default="127.0.0.1")
    ap.add_argument("--rpc-port", type=int, default=50000)
    ap.add_argument("--stream-port", type=int, default=50001)
    ap.add_argument("--out", default=None, help="output directory (default: <umbrella>/logs/terrain/<date>)")
    ap.add_argument("--coarse-step", type=float, default=0.1)
    ap.add_argument("--fine-step", type=float, default=0.025)
    ap.add_argument("--search-deg", type=float, default=30.0,
                    help="how far from each target longitude to look")
    ap.add_argument("--shortlist", type=int, default=4, help="candidates looked at closely per target")
    ap.add_argument("--rescore", metavar="DIR", default=None,
                    help="score the site centres over the band files in DIR; no game")
    ap.add_argument("--selftest", action="store_true")
    args = ap.parse_args(argv)

    if args.selftest:
        return _selftest()
    if args.rescore:
        print(rescore_dir(args.rescore), end="")
        return 0

    import krpc  # lazy: the self test and the import must work without the venv

    out_dir = args.out or _default_out_dir()
    print("connecting to kRPC at %s:%d" % (args.host, args.rpc_port))
    conn = krpc.connect(name="kerbin-equator-scan", address=args.host,
                        rpc_port=args.rpc_port, stream_port=args.stream_port)
    try:
        kerbin = conn.space_center.bodies["Kerbin"]
        probe = kerbin.surface_height(KSC_PAD[0], KSC_PAD[1])
        print("connected; pad height reads %.1f m" % probe)
        summary = run_survey(kerbin.surface_height, kerbin.biome_at, out_dir,
                             args.coarse_step, args.fine_step, args.search_deg,
                             args.shortlist, progress=lambda s: print(s, flush=True))
    finally:
        conn.close()
    print(format_summary(summary))
    print("written to %s" % out_dir)
    return 0


if __name__ == "__main__":
    sys.exit(main())
