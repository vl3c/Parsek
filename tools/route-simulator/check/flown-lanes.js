// today's rules of the simulator against launch and dock times read from KSP.log of green lanes (UT, seconds)
// Loads the simulator's own rules (src/model.js, src/route.js) into this scope.
const fs = require("fs"),
  path = require("path");
const src = (f) => fs.readFileSync(path.join(__dirname, "..", "src", f), "utf8");
eval((src("model.js") + src("route.js")).replace(/^const /gm, "var ").replace(/^let /gm, "var "));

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
{
  const L = oldPlanet({ syn: 1 / Math.abs(1 / O.Kerbin.T - 1 / O.Duna.T), span: 8527812.44, due: 1, day: D }),
    h = oldHold(L, 4789.43);
  ck("IR-5 Duna slot", L + 63825684.64, 83478760.41, 30);
  ck("IR-5 Duna dock", L + h + 72353218.82, 92009059.01, 45);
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
{
  const L = oldPlanet({ syn: 1 / Math.abs(1 / O.Kerbin.T - 1 / O.Duna.T), span: 4516143.9, due: 1, day: D }),
    h = oldHold(L, 65517.859, O.Duna.T);
  ck("V3L2 slot", L + 4653504.3, 24306580.07, 30);
  ck("V3L2 wait at Duna", h, 12252.94, 1500);
}
// Not flown yet: the numbers of the game's own test StationOverheadTests on the recorded depot route (pad to a station at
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
console.log("bad", bad);
