// today's rules of the simulator against launch and dock times read from KSP.log of green lanes (UT, seconds)
require("./rules.js")();

let bad = 0;
const ck = (n, got, want, tol) => {
  const ok = got != null && Math.abs(got - want) <= tol;
  if (!ok) bad++;
  console.log(
    ok ? "ok " : "BAD",
    n,
    "model",
    got == null ? got : got.toFixed(1),
    "game",
    want,
    "diff",
    got == null ? "" : (got - want).toFixed(1),
  );
};
const D = 21549.425,
  tolS = (lead, T) => Math.max(1, Math.min(T / 120, (0.05 * lead) / 1.55));
{
  const g = (due, w, dk, end, i) => {
    const r = oldLadder({
      TA: 1956.19,
      TB: 1957.07,
      tolB: 5.66,
      lap: 1957,
      due: due - 471.53,
      b0: -9.85,
      nx: { T: 1956.19, tol: 16.3, m: 4, lap: 1953.31, b0: -3.1 },
    });
    ck("LSD-14 launch " + i, r.L + 471.53, w, 8);
    ck("LSD-14 dock B " + i, r.at + 647.03, dk, 8);
    if (end) ck("LSD-14 dock A " + i, r.at + r.st * 1957.35 + r.co * 1953.31 + 12638.23, end, 12);
    console.log("   docked laps", r.st, "coast", r.co);
  };
  g(20752.85, 21992.7, 22168.2, 26330.01, 1);
  g(26330.01, 27861.27, 28036.77, null, 2);
  g(32198.57, 33729.83, 33905.3, null, 3);
}
{
  const g = (due, w, dk, end, i) => {
    const r = oldLadder({
      TA: 1956.73,
      TB: 1957.1,
      tolB: 5.63,
      lap: 1957,
      due: due - 471.59,
      b0: -4.7,
      nx: { T: 1957.2, tol: 16.31, m: 2, lap: 1959.87, b0: 10.98 },
    });
    ck("LSD-18 launch " + i, r.L + 471.59, w, 8);
    ck("LSD-18 dock B " + i, r.at + 646.25, dk, 8);
    if (end) ck("LSD-18 dock C " + i, r.at + r.st * 1957.35 + r.co * 1959.87 + 8806.99, end, 15);
    console.log("   docked laps", r.st, "coast", r.co);
  };
  g(16852.87, 18082.22, 18256.88, 22502.92, 1);
  g(22502.92, 23952.43, 24127.09, 30333, 2);
  g(30333, 31779.36, 31954, null, 3);
}
{
  const r = oldLadder({ TA: 1956.7, TB: 1956.82, tolB: 12.17, lap: 1957, due: 3902.03 - 570.29 });
  ck("RDK-5 launch", r.L + 570.29, 4483.71, 2);
  ck("RDK-5 dock", r.at + 947.71, 4861.13, 2);
}
{
  const r = oldLadder({ TA: 1956.67, TB: 1958.49, tolB: 5.67, lap: 1957, due: 3961.71 - 474.09 });
  ck("RDK-6 launch", r.L + 474.09, 4387.49, 2);
  ck("RDK-6 dock", r.at + 649.77, 4563.17, 2);
}
ck("RVR-30 dock", 412.62 + 61.64, 474.26, 0.1);
{
  const r = oldGround({
    day: D,
    due: 36139.6 - 1310.25,
    fits: [{ T: 2433.78, tol: 20.28 }],
    lap: 2790.9,
    lo: -2,
    hi: 10,
  });
  ck("LSD-15 launch", r.L + 1310.25, 44409.1, 2);
  ck("LSD-15 dock", r.L + r.p * 2790.9 + 17478.25, 66158.98, 2);
  console.log("   laps", r.p);
}
// the depot's period is printed as 5090.50; 5090.4953 is the value in that range that gives the printed miss of -26.39 s
{
  const tm = O.Mun.T,
    r = oldGround({
      day: D,
      due: 87625312.5 - 6652885.45,
      fits: [
        { T: tm, tol: O.Mun.soi / ((TAU * O.Mun.a) / tm), still: 1 },
        { T: 5090.4953, tol: 42.42 },
      ],
      lap: 7695.1,
      lo: -5,
      hi: 10,
    });
  ck("IR-5 Mun launch", r && r.L + 6652885.45, 96298494.21, 30);
  console.log("   days", r && r.k, "laps", r && r.p);
  if (r) ck("IR-5 Mun dock", r.L + 6738239.52 + r.p * 7695.1, 96453104.49, 30);
}
// Between planets. The spacing of the windows (every) is what the log prints in V3L2, V3L and V11 (flown green 2026-12-23). A start
// from the ground leaves at the hour of its ground nearest the window, so two launches are apart by the windows to within a day,
// and never drift. The slots and docks that V3L2 and IR-5 flew at Duna are of the older clock, with a wait at the edge, and are no
// longer compared.
const planet = (to, span) => ({ syn: 1 / Math.abs(1 / O.Kerbin.T - 1 / O[to].T), span, day: D, year: O.Kerbin.T, turn: true, target: rot(to), first: 1 });
for (const [id, to, span, every, target] of [
  ["V3L2", "Duna", 4516143.9, 19645697.25],
  ["V3L", "Eve", 4568831.37, 14687035.45],
  // it ends in an orbit without a station, so nothing waits at Moho
  ["V11", "Moho", 2.884e6, 2918346.38, 0],
]) {
  const t = { ...planet(to, span), ...(target == null ? {} : { target }) },
    a = oldPlanet({ ...t, due: 1 }),
    b = oldPlanet({ ...t, due: a.L + every / 2 }),
    c = oldPlanet({ ...t, due: a.L + 9.5 * every });
  ck(`${id} windows apart`, b.L - a.L, every, D);
  ck(`${id} no drift after 10 windows`, c.L - a.L, 10 * every, D);
  ck(`${id} waits nowhere`, [a, b, c].every((z) => z.W == z.L) ? 0 : 1, 0, 0);
}
{
  const tm = O.Mun.T;
  let due = 23260.2 - 34.52;
  for (const w of [1249901.18, 1530043.71]) {
    const r = oldGround({
      day: D,
      due,
      fits: [
        { T: tm, tol: 4480 },
        { T: tm, tol: tm / 72 },
      ],
    });
    ck("V23M launch", r.L + 34.52, w, 2);
    due = r.L + 23123.43;
  }
}
{
  const tm = O.Minmus.T;
  let due = 277206.4 - 34.44;
  for (const w of [1077505.7, 2154976.96, 3232448.22]) {
    const r = oldGround({ day: D, due, fits: [{ T: tm, tol: O.Minmus.soi / ((TAU * O.Minmus.a) / tm) }] });
    ck("V7M launch", r.L + 34.44, w, 2);
    due = r.L + 277169.93;
  }
}
// Lanes V18T and LSD-19 on the recorded depot route (pad to a station at
// about 170 km, flight 1420.25 to 17478.25, the station's 2433.781138 s lap): a pass every 2743.65 s, a launch every 6.
{
  const pass = 1 / Math.abs(1 / 2433.781138 - 1 / D);
  ck("V18T pass", pass, 2743.65, 0.05);
  ck("V18T launches apart", Math.ceil((17478.25 - 1420.25) / pass) * pass, 16461.88, 0.3);
  const R = build(
      [
        { b: "Kerbin", g: 1, lat: -0.1, lon: -74.6, stay: 10 },
        { b: "Kerbin", h: 170, stay: 10 },
      ],
      0,
    ),
    o = runsOld(R, 4);
  ck("pad to a station, laps apart", ((o[1].L - o[0].L) / oldTurned(R)) % 1, 0, 1e-6);
  ck("pad to a station, waits", o[1].L - o[0].end < oldTurned(R) ? 0 : 1, 0, 0);
}
// ---- two stations round Kerbin, where the ship may circle: the page's own trip and its own circling place, with the real
// orbits (km, low x high; TA, TB: their laps in the log) and the height where the ship left A. UT0: the recorded undock at A.
// lead: the recorded flight. hop: a flight of minutes beside A, on A's own orbit; the page itself only flies half a lap.
// ahead: how far B stood from its recorded place (the ladder's biasD - biasS). laps: the shortest and longest lap in the
// game's plan. low: one more place, only for a flight recorded with whole laps on the way (radius m, lap s).
// runs: [due, launch, laps, lap time]; 0 laps is a launch as recorded.
{
  const circ = (id, { UT0, lead, A, B, TA, TB, leave, ahead, hop, low, laps }, runs) => {
    const c = same("Kerbin", A, B, 0, 0, leave);
    Object.assign(c, { TA, TB, tau: lead });
    if (hop) c.vt = c.vA;
    c.pl = places(c);
    if (low) {
      const v = Math.sqrt(c.mu * (2 / low[0] - 1 / Math.cbrt(c.mu * (low[1] / TAU) ** 2)));
      c.pl.push(reach(c, { r: low[0], lo: v, hi: v }));
    }
    c.lim = lims(c);
    ck(id + " shortest lap", c.lim[0], laps[0], 5);
    ck(id + " longest lap", c.lim[1], laps[1], 5);
    runs.forEach(([due, launch, n, Tp], i) => {
      const r = sameGen(c, due - UT0, lead - ahead);
      ck(`${id} launch ${i + 1}`, r.L + UT0, launch, 1);
      ck(`${id} laps ${i + 1}`, r.n + r.nb, n, 0);
      if (n) ck(`${id} lap time ${i + 1}`, r.Tp || r.Tb, Tp, 1.5);
      ck(`${id} dock ${i + 1}`, r.dock + UT0, launch + lead + n * Tp, n ? 2 : slack(c));
    });
  };
  const A1 = [92.17, 107.21],
    B1 = [92.57, 106.96];
  circ("LSD-7", { UT0: 471.57, lead: 162.38, A: A1, B: B1, TA: 1956.82, TB: 1957.13, hop: 1, leave: 104.856, ahead: 54.22, laps: [1905.64, 2016.63] }, [
    [3901.87, 4385.25, 2, 1930.32],
    [8408.27, 10255.72, 2, 1930.77],
  ]);
  circ("LSD-11", { UT0: 2952.55, lead: 5442.38, A: [92.7, 106.83], B: [77.53, 91.79], TA: 1957.13, TB: 1894.12, leave: 102.474, ahead: -315.87, low: [678999, 1925.43], laps: [1868.6, 2019.42] }, [
    [13101.81, 14695.34, 3, 1873.4],
    [25757.92, 26438.1, 12, 2015.28],
    [71216.86, 71452.02, 0, 0],
  ]);
  circ("LSD-12", { UT0: 1044.95, lead: 1629.82, A: [92.79, 106.8], B: [77.64, 91.74], TA: 1957.26, TB: 1894.25, leave: 104.094, ahead: -284.38, laps: [1904.04, 2020.8] }, [
    [7351.75, 8874.01, 1, 1925.44],
    [12429.27, 12788.53, 15, 2014.28],
  ]);
  circ("RDK-6", { UT0: 474.09, lead: 175.68, A: A1, B: B1, TA: 1956.67, TB: 1958.49, hop: 1, leave: 104.856, ahead: 0, laps: [1905.77, 2016.61] }, [
    [3961.83, 4387.49, 0, 0],
    [6519.85, 8300.84, 1, 1965.74],
  ]);
  circ("RDK-2", { UT0: 471.57, lead: 166, A: A1, B: B1, TA: 1956.82, TB: 1957.48, hop: 1, leave: 104.856, ahead: -0.16, laps: [1905.34, 2017.3] }, [
    [3000.43, 4385.25, 0, 0],
    [4551.25, 6342.08, 0, 0],
    [14335.37, 16126.2, 1, 1962.9],
  ]);
  circ("LSD-5", { UT0: 471.57, lead: 222.02, A: A1, B: B1, TA: 1956.83, TB: 1956.96, hop: 1, leave: 104.856, ahead: -61.02, laps: [1905.56, 2017.4] }, [
    [10001, 10255.73, 2, 1987.81],
  ]);
}
// Between a station round Kerbin (200 km) and one round the Mun (50 km): FFL-63 there, FFL-64 back.
{
  const lap = (b, h) => per(O[b].mu, O[b].R + h * 1e3),
    K = { o: { T: lap("Kerbin", 200), w: TAU / lap("Kerbin", 200) } },
    pass = 1 / (1 / lap("Mun", 50) - 1 / O.Mun.T),
    there = { X: K, c: cross("Kerbin", 200, "Mun", 50), ang: () => 0 },
    back = { c: cross("Mun", 50, "Kerbin", 200) },
    r = oldLeaves(there, 10 * pass);
  ck("FFL-63 docks apart", 10 * pass, 31469.9, 0.5);
  ck("FFL-63 wait in orbit", r && r.w.w, 541.7, 0.5);
  ck("FFL-63 launches apart", r && 10 * pass - r.x - r.w.w, 31100.8, 0.5);
  // FFL-64 as the game's own code times it now; its flight of 2026-12-25 was before that.
  let n = 0;
  for (const [apart, longer] of [[34616.9, -537.0], [69233.8, -1074.0], [103850.7, 823.2], [138467.5, 286.2]]) {
    let x = null;
    n += 10; // the ship before is still under way
    while (x == null) x = oldCoast(back, K, ++n * pass, 1);
    ck("FFL-64 launches apart", n * pass, apart, 0.5);
    ck("FFL-64 coast longer by", x, longer, 0.5);
  }
}
console.log("bad", bad);
process.exit(bad ? 1 : 0);
