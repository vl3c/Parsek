// ---- state
const $ = (i) => document.getElementById(i);
let A = { b: "Kerbin", g: false, h: 100, hi: 100 }, // low: from the ground, by the low orbit that was flown
  Z = { b: "Mun", h: 20, hi: 20, tilt: 0, turn: 0 },
  cur,
  mode = "new",
  t = 0,
  playing = false,
  last = 0,
  RN, // the ideal launches
  RO, // today's launches, where they differ (between two bodies)
  RE, // the launches when everything has to fit by itself (round one body)
  BASE = 0, // the moment that this part of the page calls 0, on the clock of the bodies
  END,
  NOTE;
const RS = () => (mode == "ex" ? RE : RN);
// A trip between two bodies is a route of two stops, timed by the rules for whole routes. routes-view.js sets this:
// whole(c) gives {RN, RO, BASE, END, why}, whole.time(c) the seconds between two deliveries.
let whole = null;
const asleep = () => !whole || $("vS").hidden;
const nf = (v, d = 0) => v.toLocaleString("en-US", { minimumFractionDigits: d, maximumFractionDigits: d });
function clk(s) {
  s = Math.max(0, Math.round(s / 60) * 60);
  const y = Math.floor(s / KY);
  s -= y * KY;
  const d = Math.floor(s / KD),
    h = Math.floor((s % KD) / 3600),
    m = Math.floor((s % 3600) / 60);
  return (y ? `year ${y + 1}, ` : "") + `day ${d + 1}, ${h}:${String(m).padStart(2, "0")}`;
}
// The one way to write how long something takes. A day has 6 hours and a year 426 days (DAYS), so from 6 hours on it is days.
const DAYS = "1 day = 6 hours, 1 year = 426 days, as in KSP.";
const NB = "\u00a0", // a number and its unit stay on one line
  some = (n, w) => nf(n) + NB + w + (n == 1 ? "" : "s"),
  hm = (m) => Math.floor(m / 60) + NB + "h" + NB + String(m % 60).padStart(2, "0");
function dur(s) {
  if (s > 0 && s < 59.5) return Math.round(s) + NB + "s";
  const m = Math.round(s / 60),
    h = Math.round(m / 60),
    d = Math.round(m / 360);
  if (m < 60) return m + NB + "min";
  if (m < 360) return hm(m);
  if (d >= 426) return d >= 42600 ? some(Math.round(d / 426), "year") : some(Math.floor(d / 426), "year") + (d % 426 ? " " + some(d % 426, "day") : "");
  if (d >= 100) return some(d, "day");
  if (h >= 60) return some(Math.floor(h / 6), "day") + (h % 6 ? " " + (h % 6) + NB + "h" : "");
  return some(Math.floor(m / 360), "day") + (m % 360 ? " " + hm(m % 360) : "");
}
// the same for a table with little room: 1 d 2 h, 2 y 57 d
function sh(s) {
  if (s == null || s == Infinity) return "none";
  const h = Math.round(s / 3600),
    d = Math.round(s / KD);
  if (s < KD - 30) return dur(s);
  if (d >= 426) return d >= 4260 ? nf(d / 426) + " y" : `${Math.floor(d / 426)} y` + (d % 426 ? ` ${d % 426} d` : "");
  return d >= 20 ? d + " d" : `${Math.floor(h / 6)} d` + (h % 6 ? ` ${h % 6} h` : "");
}
const km = (h) => (h >= 1e6 ? nf(h / 1e6, h < 1e7 ? 1 : 0) + " million km" : nf(h) + " km");
const list = (a) => (a.length > 1 ? a.slice(0, -1).join(", ") + " and " : "") + a[a.length - 1];
// ---- drawing helpers
function kep(M, e) {
  let E = M;
  for (let i = 0; i < 14; i++) E -= (E - e * Math.sin(E) - M) / (1 - e * Math.cos(E));
  return E;
}
function pos(mu, r1, r2, s) {
  const a = (r1 + r2) / 2,
    e = Math.abs(r1 - r2) / (r1 + r2),
    out = r1 <= r2;
  let M = TAU * (s / per(mu, a));
  if (!out) M += Math.PI;
  const E = kep(mod(M, TAU), e),
    x = a * (Math.cos(E) - e),
    y = a * Math.sqrt(1 - e * e) * Math.sin(E);
  return out ? [x, y] : [-x, -y];
}
function path(r1, r2, from, to, pr) {
  const a = (r1 + r2) / 2,
    e = Math.abs(r1 - r2) / (r1 + r2),
    s = r1 <= r2 ? 1 : -1,
    o = s > 0 ? 0 : Math.PI,
    b = Math.sqrt(1 - e * e);
  let d = "";
  const N = 120;
  for (let i = 0; i <= N; i++) {
    const E = from + ((to - from) * i) / N + o,
      p = pr([s * a * (Math.cos(E) - e), s * a * b * Math.sin(E)]);
    d += (i ? "L" : "M") + p[0].toFixed(1) + " " + p[1].toFixed(1);
  }
  return d;
}
const dot = (id, col, l, r = 8) =>
  `<g id="${id}"><circle r="${r}" fill="${col}" stroke="var(--bg)" stroke-width="2"/><text y="${-r - 5}" text-anchor="middle" class="tg">${l}</text></g>`;
let V, PL, PR, LA, LB;
const ring = (f, n = 160) => {
  let d = "";
  for (let i = 0; i <= n; i++) {
    const p = f(i / n);
    d += (i ? "L" : "M") + p[0].toFixed(1) + " " + p[1].toFixed(1);
  }
  return d;
};
function drawSame() {
  const c = cur,
    W = 560,
    H = 520,
    pad = 40,
    til = c.tilt > 0,
    sv = til ? Math.sin(0.42) : 1,
    cv = til ? Math.cos(0.42) : 0,
    fl = (p, i) => [p[0], p[1] * Math.cos(i || 0) * sv + p[1] * Math.sin(i || 0) * cv],
    rA2 = 2 * c.aA - c.rD,
    bA = Math.sqrt(c.rD * rA2) * sv;
  let x0 = Math.min(-rA2, -c.R),
    x1 = Math.max(c.rD, c.R),
    y0 = -Math.max(bA, c.R),
    y1 = -y0;
  for (let i = 0; i < 240; i++) {
    const q = fl(posB(c, (c.TB * i) / 240), c.tilt);
    x0 = Math.min(x0, q[0]);
    x1 = Math.max(x1, q[0]);
    y0 = Math.min(y0, q[1]);
    y1 = Math.max(y1, q[1]);
  }
  const k = Math.min((W - 2 * pad) / (x1 - x0), (H - 2 * pad) / (y1 - y0)),
    cx = W / 2 - (k * (x0 + x1)) / 2,
    cy = H / 2 + (k * (y0 + y1)) / 2;
  V = {
    k,
    pr: (p, i) => {
      const q = fl(p, i);
      return [cx + k * q[0], cy - k * q[1]];
    },
  };
  const D = V.pr([c.rD, 0]),
    M = V.pr([-c.rM, 0]);
  let s = `<circle cx="${cx}" cy="${cy}" r="${Math.max(4, k * c.R)}" fill="${O[c.body].col}"/><path d="${ring((u) => V.pr(posB(c, c.TB * u), c.tilt))}" class="ob"/><path d="${path(c.rD, 2 * c.aA - c.rD, 0, TAU, (p) => V.pr(p))}" class="oa"/><path d="${path(c.rD, c.rM, 0, Math.PI, (p) => V.pr(p))}" class="plan"/><path id="cir" class="cir"/>`;
  s += `<g stroke="var(--ink)" stroke-width="2"><path d="M${D[0] - 7} ${D[1]}h14M${M[0] - 7} ${M[1]}h14"/></g><text x="${D[0] + 10}" y="${D[1] + 17}" class="pt">D</text><text x="${M[0] - 10}" y="${M[1] + 17}" text-anchor="end" class="pt">M</text>`;
  if (Math.abs(c.rD - c.rM) * k < 14 && !til)
    s += `<text x="280" y="514" text-anchor="middle">At true scale both orbits fall on almost one line</text>`;
  s +=
    dot("ga", "var(--a)", "A") +
    dot("gb", "var(--b)", "B") +
    dot("gs", "var(--ship)", "Ship", 6) +
    '<g id="gw"><circle r="14" fill="none" stroke="var(--b)" stroke-width="2.5" stroke-dasharray="4 3"/></g>';
  $("orb").setAttribute("viewBox", "0 0 560 520");
  $("orb").innerHTML = s;
}
const SEE = 0.42; // the ground view looks down on the equator from 24 degrees above it
function drawPad() {
  const c = cur,
    W = 560,
    H = 520,
    R = Math.max(c.R, c.rM, 2 * c.aB - c.B0[0] * 1e3 - c.R),
    k = 236 / R;
  V = { k, p3: ([x, y, z]) => [W / 2 + k * x, H / 2 - k * (y * Math.sin(SEE) + z * Math.cos(SEE))] };
  if (!c.tiltD) V.p3 = ([x, y]) => [W / 2 + k * x, H / 2 - k * y];
  let s = `<circle cx="${W / 2}" cy="${H / 2}" r="${k * c.R}" fill="${O[c.body].col}"/><path d="${ring((u) => V.p3(in3(c, posB(c, c.TB * u))))}" class="ob"/><path id="plan" class="plan"/><path id="cir" class="cir" style="stroke-width:4"/>`;
  s +=
    dot("ga", "var(--a)", "Launch site") +
    dot("gb", "var(--b)", "B") +
    dot("gs", "var(--ship)", "Ship", 6) +
    '<g id="gw"><circle r="14" fill="none" stroke="var(--b)" stroke-width="2.5" stroke-dasharray="4 3"/></g>';
  $("orb").setAttribute("viewBox", "0 0 560 520");
  $("orb").innerHTML = s;
}
function whyPad(c) {
  if (c.park) {
    const m = (R) => (R.length > 1 ? (R[R.length - 1].dock - R[0].dock) / (R.length - 1) : 0),
      wait = Math.max(...RN.slice(0, 200).map((r) => r.G - r.L - c.up));
    return `Your recorded flight went up into a low orbit first, so the ship can wait there (proposed). It takes off, circles for at most ${dur(wait)} and flies on when the station will be at the meeting point. The station comes there once in every lap, every <b>${dur(c.TB)}</b>. One delivery every <b>${dur(m(RN))}</b> on average.${m(RE) ? ` Straight up it would be one every ${dur(m(RE))}, because the station rarely passes the launch site at the right height.` : ""} Takeoff and climb always stay on their ground. Not built in the game.`;
  }
  const p =
    c.pass > 100 * KD
      ? "The station stands still over the ground"
      : `The station passes over the launch site every <b>${dur(c.pass)}</b>`;
  if (!c.turned)
    return `${p}, but ${c.use ? "that is not sooner than waiting without turning" : "never close enough to where the turned flight meets it"}. So the ship waits until the launch site and B both stand as in the recorded flight.`;
  return `${p}. ${c.use > 0.995 ? "The ship can take every pass" : `The ship can take about ${nf(100 * c.use)} of 100 passes: on the others the station is too far beside the path`}. It may be moved over by at most ${nf(c.far / 1e3, 1)} km on the last quarter lap (2% of the speed of B). Takeoff and climb always stay on their ground. Today's game does this too.`;
}
function drawCross() {
  const c = cur,
    R = Math.max(c.r1, c.r2),
    H = 336;
  const k = (H / 2 - 26) / R,
    cx = 280,
    cy = H / 2 + 4;
  V = { k, cx, cy };
  let s = `<text x="4" y="18" class="hd">The trip, around ${the(c.anc)}</text><circle cx="${cx}" cy="${cy}" r="${Math.max(O[c.anc].par ? 4 : 6, k * O[c.anc].R)}" fill="${O[c.anc].col}"/>`;
  s += `<circle cx="${cx}" cy="${cy}" r="${k * c.r1}" fill="none" stroke="${c.k1 ? "var(--soft)" : "var(--a)"}" stroke-width="1.5"/><circle cx="${cx}" cy="${cy}" r="${k * c.r2}" fill="none" stroke="${c.k2 ? "var(--soft)" : "var(--b)"}" stroke-width="1.5"/><path id="arc" class="plan"/><path id="done" class="cir" style="stroke-width:4"/>`;
  s +=
    dot("g1", c.k1 ? O[c.k1].col : "var(--a)", c.k1 || "A", c.k1 || k * c.r1 > 30 ? 7 : 4.5) +
    dot("g2", c.k2 ? O[c.k2].col : "var(--b)", c.k2 || "B", c.k2 || k * c.r2 > 30 ? 7 : 4.5) +
    dot("gt", "var(--ship)", "Ship", 6);
  const pane = (x, b, l, g) =>
    `<g transform="translate(${x} 346)"><rect width="272" height="250" fill="var(--sea)" opacity=".35"/><text x="8" y="18" class="hd">${l}, around ${the(b)}</text><g id="${g}"></g></g>`;
  s += pane(0, c.b1, "Leaving A", "pa") + pane(288, c.b2, "Arriving at B", "pb");
  $("orb").setAttribute("viewBox", "0 0 560 600");
  $("orb").innerHTML = s;
}
// one close-up: station at angle 0 every lap; the ship on its waiting orbit
function pane(g, b, r, T, Tp, st, ship, col, l, hold) {
  const q = O[b],
    a = Tp ? Math.cbrt(q.mu * (Tp / TAU) ** 2) : r,
    r2 = 2 * a - r,
    mx = Math.max(r, r2, q.R),
    mn = Math.min(Math.max(r, q.R), mx),
    k = Math.min(
      236 / (mx + (Tp ? Math.max(r, Math.min(r2, r)) : mx)),
      96 / Math.max(r, q.R, Math.sqrt(r * Math.max(r2, 1))),
    ),
    R = Math.max(r, r2),
    cx = Tp && r2 > r ? 136 + ((r2 - r) / 2) * k : Tp && r2 < r ? 136 - ((r - r2) / 2) * k * 0 : 136,
    cy = 136,
    pr = (p) => [cx + k * p[0], cy - k * p[1]];
  let s = `<circle cx="${cx}" cy="${cy}" r="${Math.max(3, k * q.R)}" fill="${O[b].col}"/><circle cx="${cx}" cy="${cy}" r="${k * r}" fill="none" stroke="${col}" stroke-width="2"/>`;
  if (Tp) s += `<path d="${path(r, r2, 0, TAU, pr)}" class="cir"/>`;
  const P = (p, cl, n, rr) =>
    `<g transform="translate(${p[0].toFixed(1)} ${p[1].toFixed(1)})"><circle r="${rr}" fill="${cl}" stroke="var(--bg)" stroke-width="2"/><text y="${n == "Ship" ? 19 : -12}" text-anchor="middle" class="tg">${n}</text></g>`;
  s += P(pr(pos(q.mu, r, r, hold ? 0 : st)), col, l, 8);
  if (ship != null) s += P(pr(pos(q.mu, r, r2, ship)), "var(--ship)", "Ship", 6);
  if (hold) s += `<text x="136" y="244" text-anchor="middle" class="sm">${l} goes round many times here</text>`;
  $(g).innerHTML = s;
}
// ---- plan: one time scale, round one body up to the third launch where everything fits by itself
const ph0 = (c = cur) => c.tau + (+$("ph").value / 360) * c.TB;
function plan(c, p) {
  if (c.kind == "cross") return whole(c);
  const f = (q) => gen(c, q, p),
    // to compare with: everything fits by itself, or, for a flight by the low orbit, the one that goes straight up
    up1 = c.park && pad(c.body, c.B0, 0, c.turn),
    other = (q) => (up1 ? gen(up1, q, p) : sameExact(c, q, p)),
    ex = [];
  let end = 0,
    note = "";
  let d = 0;
  while (ex.length < 600) {
    const r = other(d);
    if (!r) break;
    ex.push(r);
    d = r.dock;
  }
  let g = 0;
  for (let i = 1; i < ex.length; i++) g = Math.max(g, ex[i].L - ex[i - 1].L);
  let w = 0;
  for (let i = 0; i < ex.length && w < 3; i++)
    if (!i || ex[i].L - ex[i - 1].L > 0.25 * g) {
      w++;
      end = ex[i].dock;
    }
  const n = chain(f, 3);
  if (n.length) end = Math.max(end, n[n.length - 1].dock);
  end *= 1.03;
  const all = (f, l) => {
    const o = chain(f, MANY, end);
    while (o.length && o.length < l) {
      const r = f(o[o.length - 1].dock);
      if (!r) break;
      o.push(r);
    }
    return o;
  };
  if (!ex.length) note = "Never";
  return {
    BASE: 0,
    RN: all(f, 5),
    RE: all(other, 5),
    END: end,
    note,
  };
}
const sh2 = (q) => (q[0] == q[1] ? km(q[0]) : `${nf(q[0])} x ${km(q[1])}`),
  ttl = (c) =>
    c.kind == "pad"
      ? `${The(c.body)}, from the ground to ${sh2(c.B0)}${c.tiltD ? `, tilted ${c.tiltD} degrees` : ""}${c.park ? ", by a low orbit" : ""}`
      : c.kind == "same"
        ? `${The(c.body)}, ${sh2(c.A0)} to ${sh2(c.B0)}${c.tiltD ? `, tilted ${c.tiltD} degrees` : ""}${c.turn && c.eB ? `, turned ${c.turn}` : ""}`
        : `${The(c.b1)} ${km(c.h1)} to ${the(c.b2)} ${km(c.h2)}`;
function use(c) {
  cur = c;
  const s = c.kind != "cross",
    g = c.kind == "pad";
  A = { b: c.b1, g, low: !!c.park, h: g ? O[c.b1].lo : c.h1, hi: c.kind == "same" ? c.A0[1] : g ? O[c.b1].lo : c.h1 };
  Z = { b: c.b2, h: s ? c.B0[0] : c.h2, hi: s ? c.B0[1] : c.h2, tilt: s ? c.tiltD : 0, turn: s ? c.turn : 0 };
  sync();
  calc();
  lists();
}
function calc() {
  if (asleep()) return;
  const c = cur;
  if (c.kind == "cross") mode = "new";
  segs();
  ({ RN, RO, RE, BASE, END, note: NOTE } = plan(c, ph0()));
  $("ttl").textContent = ttl(c);
  const d = +$("ph").value;
  $("pho").textContent =
    d == 0 ? "nothing" : Math.abs(d) == 180 ? "half a lap" : `${Math.abs(d)} degrees ${d > 0 ? "behind" : "ahead"}`;
  // between two bodies the ship circles at both ends, so where B starts hardly matters
  $("phw").parentNode.hidden = $("mode").parentNode.hidden = c.kind == "cross";
  $("keyA").textContent = c.kind == "pad" ? "Launch site" : "Station A";
  stop();
  t = 0;
  ({ same: drawSame, pad: drawPad, cross: drawCross })[c.kind]();
  why();
  tline();
  runs();
  frame();
  changed();
}
function why() {
  const c = cur;
  let s;
  if (c.kind == "pad") s = whyPad(c);
  else if (c.kind == "same") {
    s = `The ship circles until B is in place: after leaving A or, where it meets B fast, near the height of B. Extra fuel limit: ${nf(c.max, c.max < 10 ? 1 : 0)} m/s, 2% of the speed of A.`;
    if (c.tiltD) {
      const v = (Math.sqrt(c.mu * c.aB * (1 - c.eB * c.eB)) / c.rM) * 2 * Math.sin(c.tilt / 2);
      s += ` <b>The tilt costs about ${nf(v)} m/s on every flight</b>, to turn into the plane of B. Your recorded flight needed that too, so it is not in the extra fuel.`;
    }
    const m = RN.length > 1 ? (RN[RN.length - 1].dock - RN[0].dock) / (RN.length - 1) : 0,
      w = !c.tiltD && c.A0[0] == c.A0[1] && c.B0[0] == c.B0[1] ? whole.time(c) : 0;
    if (m) s += ` Today's game makes one delivery every <b>${dur(m)}</b> on average.`;
    if (w && w < 0.98 * m) s += ` The Ideal can also wait docked and turn the path (proposed): one every ${dur(w)}. "Whole routes" shows that, this tab does not.`;
  } else
    s =
      (RN.length > 1 ? `One delivery every <b>${dur((RN[RN.length - 1].dock - RN[0].dock) / (RN.length - 1))}</b> on average. ` : "") +
      whole.why() +
      ` The trip takes ${dur(c.tau)}.` +
      (c.m1 || c.m2
        ? ` The ship also has to ${[c.m1 && "leave when " + inPlaces(c.C1), c.m2 && "arrive when " + inPlaces(c.C2)].filter(Boolean).join(" and ")}. For that it may leave a little early or late. The extra fuel is counted against the ${nf(c.dv)} m/s of the best trip.`
        : "");
  $("why").innerHTML = s;
}
const inPlaces = (C) => `${list(C.map((q) => the(q.m)))} ${C.length > 1 ? "are in their places" : "is in its place"}`;
function segAt() {
  const R = RS();
  if (!R || !R.length) return null;
  let i = R.findIndex((r) => t <= r.dock);
  if (i < 0) i = R.length - 1;
  const r = R[i],
    p = i ? R[i - 1].dock : 0;
  const s =
    t < r.L
      ? ["w", p, r.L]
      : t < r.G - 1
        ? ["c", r.L, r.G]
        : t <= r.E || r.E >= r.dock - 1
          ? ["t", r.G, r.E]
          : ["b", r.E, r.dock];
  return { i, r, s };
}
function frame() {
  const Q = RS() || [];
  if (Q.length >= MANY) t = Math.min(t, Q[Q.length - 1].dock); // those that were worked out
  const c = cur,
    q = segAt();
  $("to").textContent = clk(t);
  $("t").value = (t / END) * 1000;
  const X = $("ph1");
  X && X.setAttribute("transform", `translate(${TX(t)} 0)`);
  if (!q) {
    $("say").textContent = NOTE || "";
    return;
  }
  ({ same: frSame, pad: frPad, cross: frCross })[c.kind](c, q);
}
const put = (g, q) => {
  const e = $(g);
  if (!q) {
    e.style.display = "none";
    return;
  }
  e.style.display = "";
  e.setAttribute("transform", `translate(${q[0].toFixed(1)} ${q[1].toFixed(1)})`);
};
function frSame(c, { i, r, s }) {
  const p = ph0(),
    real = t,
    hop = mode == "ex" && r.L - t > c.TA;
  if (hop) t = Math.floor(t / c.TA) * c.TA;
  const PA = V.pr(pos(c.mu, c.rD, 2 * c.aA - c.rD, t)),
    PB = V.pr(posB(c, t - p), c.tilt);
  let S = null,
    say,
    cir = "";
  if (s[0] == "w")
    say =
      mode == "ex"
        ? `Ship ${i + 1} waits docked at A for ${dur(r.L - t)}, until B passes the empty circle while A is at D.${hop ? " Shown once per lap of A." : ""}`
        : `Ship ${i + 1} waits docked at A. It leaves in ${dur(r.L - t)}.`;
  else if (s[0] == "c") {
    const r2 = 2 * smaOf(c, r.Tp) - c.rD,
      k = Math.min(r.n, Math.floor((t - r.L) / r.Tp) + 1);
    S = pos(c.mu, c.rD, r2, t - r.L);
    cir = path(c.rD, r2, 0, TAU, (q) => V.pr(q));
    say = `Ship ${i + 1} circles, lap ${k} of ${r.n}, ${dur(r.Tp)} each, while B moves into place.`;
  } else if (s[0] == "b") {
    const r2 = 2 * smaOf(c, r.Tb) - c.rM,
      k = Math.min(r.nb, Math.floor((t - r.E) / r.Tb) + 1),
      half = (q) => [-q[0], -q[1]];
    S = half(pos(c.mu, c.rM, r2, t - r.E));
    cir = path(c.rM, r2, 0, TAU, (q) => V.pr(half(q)));
    say = `Ship ${i + 1} circles close to the height of B, lap ${k} of ${r.nb}, ${dur(r.Tb)} each, while B moves into place.`;
  } else {
    S = pos(c.mu, c.rD, c.rM, Math.max(0, t - (r.nb ? r.L : r.dock - c.tau)));
    say = r.ok
      ? `Ship ${i + 1} flies to B and docks at M.`
      : `Ship ${i + 1} flies to B, but it started at D while A was somewhere else.`;
  }
  $("cir").setAttribute("d", cir);
  put("ga", PA);
  put("gb", PB);
  put("gs", S && V.pr(S));
  put("gw", mode == "ex" && V.pr(posB(c, -c.tau), c.tilt));
  t = real;
  $("say").textContent = say;
}
function frPad(c, { i, r, s }) {
  if (r.at) return frParked(c, r, i, s);
  const p = ph0(),
    real = t,
    hop = mode == "ex" && r.L - t > c.TA;
  if (hop) t = Math.floor(t / c.TA) * c.TA;
  const turn = (q, L) => spin(in3(c, q), c.wr * L),
    L = r.miss == null ? Math.round(r.L / c.TA) * c.TA : r.L,
    way = (a, b) => ring((u) => V.p3(turn(posPad(c, a + (b - a) * u), L)), 90),
    fly = s[0] != "w",
    f = Math.min(c.tau, Math.max(0, t - r.L));
  // on the last quarter lap the ship is moved over to where the station really is
  const at = turn(posPad(c, f), L),
    end = turn(posPad(c, c.tau), L),
    real3 = in3(c, posB(c, r.dock - p)),
    u = Math.min(1, Math.max(0, 1 - (c.tau - f) / (c.TB / 4))),
    w = r.miss == null ? 0 : u * u * (3 - 2 * u);
  $("plan").setAttribute("d", way(0, c.tau));
  $("cir").setAttribute("d", fly && f > 1 ? way(0, f) : "");
  put("ga", V.p3([c.R * Math.sin(c.wr * t), -c.R * Math.cos(c.wr * t), 0]));
  put("gb", V.p3(in3(c, posB(c, t - p))));
  put("gs", fly && V.p3(at.map((q, j) => q + w * (real3[j] - end[j]))));
  put("gw", !fly && V.p3(in3(c, posB(c, r.L - p))));
  t = real;
  $("say").textContent = fly
    ? `Ship ${i + 1} flies to B, ${dur(r.dock - t)} left.${r.miss > 50 ? ` B passes ${nf(r.miss / 1e3, 1)} km beside the path, so the ship is moved over at the end.` : ""}`
    : `Ship ${i + 1} stands on the ground for ${dur(r.L - t)}, until ${mode == "ex" ? "the launch site and B both stand as in the recorded flight" : "B passes the empty circle"}.${hop ? " Shown once per turn of the ground." : ""}`;
}
// from the ground by the low orbit that was flown
function frParked(c, r, i, s) {
  const way = (a, b) => ring((u) => V.p3(in3(c, posParked(c, r, a + (b - a) * u))), 120),
    fly = s[0] != "w",
    a = r.L + c.up;
  $("plan").setAttribute("d", way(r.L, a) + ring((u) => V.p3([c.rD * Math.cos(TAU * u), c.rD * Math.sin(TAU * u), 0]), 120) + way(r.G, r.dock));
  $("cir").setAttribute("d", fly && t > r.L + 1 ? way(t > r.G ? r.G : t > a ? a : r.L, t) : "");
  put("ga", V.p3([c.R * Math.sin(c.wr * t), -c.R * Math.cos(c.wr * t), 0]));
  put("gb", V.p3(in3(c, posB(c, t - ph0()))));
  put("gs", fly && V.p3(in3(c, posParked(c, r, t))));
  put("gw", null);
  $("say").textContent = !fly
    ? `Ship ${i + 1} stands on the ground for ${dur(r.L - t)}, so that it does not have to circle longer than one lap.`
    : t < a
      ? `Ship ${i + 1} goes up into its low orbit.`
      : t < r.G
        ? `Ship ${i + 1} circles in the low orbit, until B will be at the meeting point when the ship gets there. ${dur(r.G - t)} left.`
        : `Ship ${i + 1} flies to B, ${dur(r.dock - t)} left.`;
}
function frCross(c, { i, r, s }) {
  const G = r.G,
    E = r.E,
    a1 = (u) => (c.k1 || c.turn ? c.a1 + c.w1 * (u + BASE) : c.a2 + c.w2 * (E + BASE) - Math.PI),
    a2 = (u) => (c.k2 || c.turn ? c.a2 + c.w2 * (u + BASE) : c.a1 + c.w1 * (G + BASE) + Math.PI);
  const P = (rr, th) => [V.cx + V.k * rr * Math.cos(th), V.cy - V.k * rr * Math.sin(th)];
  const g1 = a1(G),
    sweep = c.turn ? mod(a2(E) - g1, TAU) : Math.PI,
    at = (c.r1 + c.r2) / 2,
    out = c.r1 < c.r2,
    e = Math.abs(c.r1 - c.r2) / (c.r1 + c.r2);
  const tr = (f) => {
    const M = Math.PI * f + (out ? 0 : Math.PI),
      Ek = kep(M, e),
      nu = 2 * Math.atan2(Math.sqrt(1 + e) * Math.sin(Ek / 2), Math.sqrt(1 - e) * Math.cos(Ek / 2)),
      u = mod(nu - (out ? 0 : Math.PI), TAU) || 0,
      rr = at * (1 - e * Math.cos(Ek));
    return P(rr, g1 + ((f >= 1 ? Math.PI : u) * sweep) / Math.PI);
  };
  const arc = (m) => {
    let d = "";
    for (let j = 0; j <= 60; j++) {
      const q = tr((m * j) / 60);
      d += (j ? "L" : "M") + q[0].toFixed(1) + " " + q[1].toFixed(1);
    }
    return d;
  };
  $("arc").setAttribute("d", arc(1));
  const fr = (t - G) / (E - G);
  $("done").setAttribute("d", s[0] == "t" && fr > 0.01 ? arc(Math.min(1, fr)) : "");
  put("g1", P(c.r1, a1(t)));
  put("g2", P(c.r2, a2(t)));
  put("gt", s[0] == "t" ? tr(Math.min(1, Math.max(0, fr))) : null);
  const hA = (s[0] == "w" && s[2] - s[1] > 4 * c.TA) || s[0] == "t" || s[0] == "b",
    hB = s[0] != "b";
  pane("pa", c.b1, c.rA, c.TA, s[0] == "c" ? r.Tp : 0, t - r.L, s[0] == "c" ? t - r.L : null, "var(--a)", "A", hA);
  pane(
    "pb",
    c.b2,
    c.rB,
    c.TB,
    s[0] == "b" ? r.Tb : 0,
    t - r.dock,
    s[0] == "b" ? t - r.E : null,
    "var(--b)",
    "B",
    hB && s[2] - s[1] > 4 * c.TB,
  );
  const n2 = c.k2 ? the(c.k2) : "B",
    laps = (n, T, u) => (n ? `, lap ${Math.min(n, Math.floor(u / T) + 1)} of ${n}, ${dur(T)} each` : "");
  $("say").textContent =
    s[0] == "w"
      ? `Ship ${i + 1} waits docked at A. It leaves in ${dur(r.L - t)}.`
      : s[0] == "c"
        ? `Ship ${i + 1} circles ${the(c.b1)}${laps(r.n, r.Tp, t - r.L)}, so it departs at the right moment.`
        : s[0] == "t"
          ? `Ship ${i + 1} is on the way to ${n2}, ${dur(E - t)} left.${r.x >= 0.5 ? ` ${nf(r.x)} m/s extra fuel.` : ""}`
          : `Ship ${i + 1} circles ${the(c.b2)}${laps(r.nb, r.Tb, t - E)}, until B is in place. Then it docks.`;
}
// ---- timelines
let X0 = 150,
  X1 = 1150;
const TX = (s) => X0 + (X1 - X0) * Math.min(1, s / END);
const MANY = 6000; // flights worked out one by one; after that they go on in the same way
function strip(R, y, h, x0, x1, end) {
  const X = (q) => x0 + (x1 - x0) * Math.min(1, q / end);
  let s = `<rect x="${x0}" y="${y}" width="${x1 - x0}" height="${h}" fill="var(--sea)" opacity=".45"/>`,
    n = 0,
    pale = "",
    full = "",
    last = "",
    off = "";
  const seen = (R || []).filter((r) => r.L < end),
    min = Math.min(2, Math.max(0.6, ((x1 - x0) / Math.max(1, seen.length)) * 0.45)),
    box = (a, b) => `M${a.toFixed(1)} ${y}H${b.toFixed(1)}V${y + h}H${a.toFixed(1)}Z`;
  for (const r of seen) {
    const a = X(r.L),
      b = X(r.dock);
    let g = X(r.G),
      e = X(r.E);
    if (e - g < min) ((g = Math.max(a, e - min)), (e = Math.max(e, g + min)));
    if (r.dock <= end) n++;
    if (!r.ok) {
      off += box(Math.min(a, b - min), b);
      continue;
    }
    if (g - a > 0.3) pale += box(a, g);
    if (b - e > 0.3) pale += box(e, b);
    const f = box(g, e);
    if (f != last) full += last = f; // thousands of flights fall on the same pixels
  }
  if (R && R.length >= MANY && R[MANY - 1].dock < end) {
    const d = R[MANY - 1].dock;
    full += box(X(d), x1);
    n = Math.round((n * end) / d);
  }
  return {
    s:
      s +
      `<path d="${pale}" fill="var(--ship)" opacity=".3"/><path d="${full}" fill="var(--ship)"/><path d="${off}" fill="var(--soft)" opacity=".75"/>`,
    n,
  };
}
const STEP = [
  3600,
  7200,
  10800,
  KD,
  2 * KD,
  5 * KD,
  10 * KD,
  20 * KD,
  50 * KD,
  100 * KD,
  200 * KD,
  KY,
  2 * KY,
  5 * KY,
  10 * KY,
  20 * KY,
  50 * KY,
  100 * KY,
  200 * KY,
  500 * KY,
];
function axis(x0, x1, y, end, max, fs) {
  const st = STEP.find((z) => end / z <= max) || 1e3 * KY;
  let s = "";
  for (let z = 0; z <= end; z += st) {
    const x = x0 + ((x1 - x0) * z) / end,
      u = st >= KY ? [KY, " year"] : st >= KD ? [KD, " day"] : [3600, " h"],
      v = Math.round(z / u[0]);
    s += `<path d="M${x} ${y}v6" stroke="var(--ink)"/><text x="${x}" y="${y + 22}" text-anchor="${z ? (x > x1 - 26 ? "end" : "middle") : "start"}" style="fill:var(--soft);font-size:${fs}px">${z ? v + u[1] + (v > 1 && u[1] != " h" ? "s" : "") : ((x1 - x0) * st) / end > 5 * fs ? "start" : "0"}</text>`;
  }
  return s;
}
// the ways to time the ship, by the names of the first part of the page
const alone = (c) => (c.park ? "Straight up" : c.kind == "pad" ? "Without turning" : "Without circling"),
  // from the ground both ways are the same. Between two stations of one body this tab only circles, as today's game does: the ideal rules also turn the path
  own1 = (c) => (c.park ? "By the low orbit" : c.kind == "pad" ? "Ideal and today" : "Today's game"),
  rows = (c) =>
    c.kind == "cross"
      ? [
          ["Ideal", "RN"],
          ["Today's game", "RO"],
        ]
      : [
          [own1(c), "RN"],
          [alone(c), "RE"],
        ];
function tline() {
  const c = cur,
    W = $("tl").clientWidth || 1160,
    sm = W < 700,
    q = rows(c),
    H = 24 + q.length * 48 + (sm ? 44 : 40);
  $("tl").setAttribute("viewBox", `0 0 ${W} ${H}`);
  X0 = sm ? 122 : 160;
  X1 = W - (sm ? 44 : 96);
  const o = { RN, RO, RE };
  let s = `<text x="${W}" y="14" text-anchor="end" style="font-size:13px;fill:var(--soft)">Deliveries</text>`;
  q.forEach(([l, k], i) => {
    const y = 24 + i * 48,
      v = strip(o[k], y, 38, X0, X1, END);
    s += `<text x="0" y="${y + 25}" style="font-size:${sm ? 14 : 17}px;font-weight:800">${l}</text>${v.s}<text x="${W}" y="${y + 25}" text-anchor="end" style="font-size:17px;font-weight:800">${v.n}</text>`;
    if (NOTE && k == "RE" && !v.n)
      s += `<text x="${X0 + 10}" y="${y + 24}" style="font-size:${sm ? 13 : 15}px">${NOTE}</text>`;
  });
  const y = 22 + q.length * 48;
  s +=
    axis(X0, X1, y, END, sm ? 4 : 9, 14) +
    `<g id="ph1"><path d="M0 18V${y}" stroke="var(--ink)" stroke-width="2.5"/></g>`;
  $("tl").innerHTML = s;
}
$("tl").onclick = (e) => {
  const b = $("tl").getBoundingClientRect(),
    x = e.clientX - b.left;
  if (x < X0 - 6 || x > X1 + 6) return;
  stop();
  t = Math.max(0, Math.min(1, (x - X0) / (X1 - X0))) * END;
  frame();
};
// the page address follows this part too (set by routes-view.js)
let changed = () => {};
let job = 0;
function lists() {
  const me = ++job;
  if (asleep()) return;
  const box = $("many"),
    // from the ground the graphs start in a low orbit
    h = A.g ? O[A.b].lo : A.h,
    b1 = A.b,
    W = Math.max(300, Math.min(560, box.clientWidth > 760 ? (box.clientWidth - 40) / 2 : box.clientWidth));
  $("manyh").textContent =
    `From ${A.g ? "a low orbit" : "Station A"} at ${the(b1)}, ${km(h)}, to every other place`;
  const lo = O[b1].lo,
    sameH = [O[b1].mid, Math.round(hmax(b1) * 0.9)].filter((x) => Math.abs(x - h) > 1),
    L = [...sameH.slice(0, 2).map((x) => [b1, x]), ...NAMES.filter((n) => n != b1).map((n) => [n, O[n].lo])];
  box.innerHTML = L.map(
    ([n, x], i) =>
      `<figure><button type="button" class="go" data-b="${n}" data-h="${x}">${The(n)}, ${km(x)}</button><svg id="mm${i}" role="img" aria-label="Timeline to ${n}"></svg></figure>`,
  ).join("");
  let i = 0;
  const one = () => {
    if (me != job || i >= L.length) return;
    const c = make(b1, h, ...L[i]),
      o = plan(c, ph0(c)),
      q = rows(c),
      x0 = 122,
      x1 = W - 50;
    let s = "";
    q.forEach(([l, k], j) => {
      const y = 4 + j * 27,
        v = strip(o[k], y, 21, x0, x1, o.END);
      s += `<text x="0" y="${y + 16}" style="font-size:14px;font-weight:700">${l}</text>${v.s}<text x="${W}" y="${y + 16}" text-anchor="end" style="font-size:15px;font-weight:800">${v.n}</text>`;
      if (k == "RE" && o.note && !v.n)
        s += `<text x="${x0 + 8}" y="${y + 15}" style="font-size:13px">${o.note}</text>`;
    });
    const y = 4 + q.length * 27;
    s += axis(x0, x1, y, o.END, 4, 13);
    const v = $("mm" + i);
    v.setAttribute("viewBox", `0 0 ${W} ${y + 27}`);
    v.innerHTML = s;
    i++;
    setTimeout(one, 0);
  };
  clearTimeout(lists.h);
  lists.h = setTimeout(one, 150);
}
$("many").onclick = (e) => {
  const b = e.target.closest(".go");
  if (b) pick(b.dataset.b, +b.dataset.h);
};
const top_ = () =>
  $("stagesec").scrollIntoView({ behavior: matchMedia("(prefers-reduced-motion:reduce)").matches ? "auto" : "smooth" });
function pick(b, h) {
  use(make(A.b, A.g ? O[A.b].lo : A.h, b, h));
  top_();
}
const ck = (s) => (s < KY ? clk(s) : clk(s).replace(/, [^,]*$/, ""));
function runs() {
  const R = RS() || [],
    x = cur.kind == "cross",
    g = cur.kind == "pad",
    off = (r) => (r.at ? dur(r.G - r.L - cur.up) : r.miss == null ? "as recorded" : r.miss < 50 ? "nothing" : nf(r.miss / 1e3, 1) + " km");
  $("runs").innerHTML =
    `<thead><tr><th class="l">Ship</th><th>${g ? "Takes off" : "Leaves A"}</th>${g ? `<th>${R[0] && R[0].at ? "Circles" : "Moved over by"}</th>` : `<th>${x ? "Laps at A" : "Circles"}</th>`}${x ? "<th>Laps at B</th>" : ""}<th>Docks</th><th>Extra fuel</th></tr></thead><tbody>` +
    R.slice(0, 5)
      .map(
        (r, i) =>
          `<tr><td class="l">${i + 1}</td><td>${r.ok ? ck(r.L) : "A is not there"}</td><td>${g ? off(r) : x ? r.n : `${r.n + r.nb} lap${r.n + r.nb == 1 ? "" : "s"}${r.nb ? " near B" : ""}`}</td>${x ? `<td>${r.nb}</td>` : ""}<td>${ck(r.dock)}</td><td>${r.x >= 0.05 ? nf(r.x, r.x < 10 ? 1 : 0) + " m/s" : "none"}</td></tr>`,
      )
      .join("") +
    "</tbody>";
}
// ---- every pair, worked out by the rules for whole routes: src/pairs.json, written by check/pairs.js
let mk = "ideal"; // or "today"
function matrix() {
  const cell = (v) => {
    const p = v ? Math.max(4, Math.min(60, ((Math.log10(v) - 3.6) / 5.6) * 60)) : 0;
    return `color-mix(in srgb,var(--seq) ${p.toFixed(0)}%,var(--bg))`;
  };
  $("mx").innerHTML =
    `<thead><tr><th class="l">From \\ to</th>${NAMES.map((n) => `<th>${n}</th>`).join("")}</tr></thead><tbody>` +
    NAMES.map(
      (a, i) =>
        `<tr><th class="l" scope="row">${a}</th>${NAMES.map((b, j) => {
          const v = PAIRS[SYS][mk][i][j];
          return `<td style="background:${cell(v)}"><button type="button" data-i="${a}" data-j="${b}" title="${a} to ${b}">${sh(v)}</button></td>`;
        }).join("")}</tr>`,
    ).join("") +
    "</tbody>";
}
$("mx").onclick = (e) => {
  const b = e.target.closest("button");
  if (!b) return;
  const { i, j } = b.dataset;
  use(make(i, O[i].lo, j, i == j ? O[j].mid : O[j].lo));
  top_();
};
// ---- choosing
const s2h = (b, v) => {
    const a = hmin(b),
      z = hmax(b),
      R = (O[b].R / 1e3) * 0.25,
      h = (a + R) * ((z + R) / (a + R)) ** (v / 1000) - R,
      p = 10 ** Math.max(0, Math.floor(Math.log10(Math.max(1, h))) - 1);
    return Math.min(z, Math.max(a, Math.round(h / p) * p));
  },
  h2s = (b, h) => {
    const a = hmin(b),
      z = hmax(b),
      R = (O[b].R / 1e3) * 0.25;
    return (1000 * Math.log((h + R) / (a + R))) / Math.log((z + R) / (a + R));
  };
// two stations on one orbit are one place: B goes to another height
const apart = () => {
  if (!A.g && A.b == Z.b && A.h == Z.h && A.hi == Z.hi) Z.h = Z.hi = A.h == O[A.b].mid ? O[A.b].lo : O[A.b].mid;
};
// everything on this part of the page that lists the bodies, at the start and after a change of the planet system
function newBodies() {
  document.querySelectorAll(".chips").forEach(
    (e) =>
      (e.innerHTML = GR.map(
        (g) => `<span>${g.map((n) => `<button type="button" data-n="${n}"><i style="background:${O[n].col}"></i>${n}</button>`).join("")}</span>`,
      ).join("")),
  );
  matrix();
  if (![A, Z].every((s) => O[s.b])) return use(EX[0]());
  for (const s of [A, Z]) for (const k of ["h", "hi"]) s[k] = Math.min(hmax(s.b), Math.max(hmin(s.b), s[k]));
  apart();
  use(now2());
}
for (const [k, l] of [
  ["A", "Station A: the ship starts here"],
  ["Z", "Station B: the ship delivers here"],
]) {
  $("p" + k).innerHTML =
    `<h3><i style="background:var(--${k == "A" ? "a" : "b"})"></i>${l}</h3><div class="chips" role="group" aria-label="${l}"></div>${[
      ["h", "Height"],
      ["g", "Highest point"],
      ...(k == "Z"
        ? [
            ["i", "Tilt against the orbit of A"],
            ["u", "Highest point turned away from the meeting point by"],
          ]
        : []),
    ]
      .map(
        ([p, l]) =>
          `<div id="f${p + k}"><label class="l" for="${p + k}"><span>${l}</span>: <output id="o${p + k}"></output></label><input type="range" id="${p + k}" ${p == "i" ? 'min="0" max="180" step="0.1"' : p == "u" ? 'min="0" max="355" step="5"' : 'min="0" max="1000" step="any"'}></div>`,
      )
      .join("")}${k == "A" ? '<div class="seg" id="gsA" style="margin-top:14px"></div><div id="lowA" style="margin-top:14px"><p class="l">Your recorded flight went up to B</p><div class="seg" id="glA"></div></div>' : ""}`;
  const S = () => (k == "A" ? A : Z);
  $("p" + k).onclick = (e) => {
    const b = e.target.closest("button");
    if (!b) return;
    const s = S(),
      n = b.dataset.n;
    s.b = n;
    s.h = s.hi = O[n].lo;
    if (A.g) {
      A.g = hasGround(n);
      if (A.g && A.b != Z.b) Object.assign(k == "A" ? Z : A, { b: n, h: O[n].lo, hi: O[n].lo });
    }
    apart();
    use(now2());
  };
  for (const p of k == "Z" ? ["h", "g", "i", "u"] : ["h", "g"])
    $(p + k).oninput = (e) => {
      const s = S(),
        v = +e.target.value;
      if (p == "i") s.tilt = v;
      else if (p == "u") s.turn = v;
      else {
        const x = s2h(s.b, v),
          c = s.h == s.hi;
        if (p == "h") {
          s.h = x;
          s.hi = c ? x : Math.max(x, s.hi);
        } else {
          s.hi = x;
          s.h = Math.min(x, s.h);
        }
      }
      cur = now2();
      sync(p + k);
      calc();
      clearTimeout(calc.h);
      calc.h = setTimeout(lists, 400);
    };
}
function sync(skip) {
  for (const [k, s] of [
    ["A", A],
    ["Z", Z],
  ]) {
    document.querySelectorAll(`#p${k} button`).forEach((b) => b.setAttribute("aria-pressed", b.dataset.n == s.b));
    const m = A.b == Z.b;
    $("fh" + k).hidden = k == "A" && A.g;
    $("fh" + k).querySelector("span").textContent = m ? "Lowest point" : "Height";
    for (const p of k == "Z" ? ["g", "i", "u"] : ["g"])
      $("f" + p + k).hidden = !m || (p == "u" && s.h == s.hi) || (k == "A" && A.g);
    $("oh" + k).textContent = km(s.h);
    $("og" + k).textContent = s.h == s.hi ? km(s.hi) + " (a circle)" : km(s.hi);
    if ("h" + k != skip) $("h" + k).value = h2s(s.b, s.h);
    if ("g" + k != skip) $("g" + k).value = h2s(s.b, s.hi);
    if (k == "Z") {
      $("oiZ").textContent = s.tilt + " degrees";
      $("ouZ").textContent = s.turn + " degrees";
      if (skip != "iZ") $("iZ").value = s.tilt;
      if (skip != "uZ") $("uZ").value = s.turn;
    }
  }
  $("fiZ").querySelector("span").textContent = A.g ? "Tilt against the equator" : "Tilt against the orbit of A";
  seg(
    "gsA",
    [
      ["o", "In orbit"],
      ["g", "On the ground, equator"],
    ],
    A.g ? "g" : "o",
    (v) => {
      A.g = v == "g" && hasGround(A.b);
      if (A.g && Z.b != A.b) Object.assign(Z, { b: A.b, h: O[A.b].lo, hi: O[A.b].lo });
      apart();
      use(now2());
    },
  );
  // a level, stretched station: only there it makes a difference that the first part of the page does not show
  $("lowA").hidden = !A.g || !!Z.tilt || Z.h == Z.hi;
  seg(
    "glA",
    [
      ["0", "Straight"],
      ["1", "By a low orbit (proposed)"],
    ],
    +!!A.low,
    (v) => {
      A.low = v == "1";
      use(now2());
    },
  );
  $("ex")
    .querySelectorAll("button")
    .forEach((b, i) => b.setAttribute("aria-pressed", ttl(EX[i]()) == ttl(cur)));
}
const now2 = () =>
    A.g
      ? pad(A.b, [Z.h, Z.hi], Z.tilt, Z.turn, A.low && Z.h != Z.hi)
      : A.b == Z.b
        ? same(A.b, [A.h, A.hi], [Z.h, Z.hi], Z.tilt, Z.turn)
        : make(A.b, A.h, Z.b, Z.h),
  EX = [
    () => make("Kerbin", 100, "Mun", 20),
    () => pad("Kerbin", [150, 150]),
    () => pad("Kerbin", [203, 215], 0.1, 90),
    () => pad("Kerbin", [150, 150], 5),
    () => pad("Kerbin", [100, 500], 0, 30, true),
    () => make("Mun", 20, "Minmus", 15),
    () => make("Kerbin", 100, "Duna", 60),
    () => make("Kerbin", 100, "Laythe", 70),
    () => make("Kerbin", 100, "Kerbin", 250),
    () => same("Kerbin", [2863.33, 2863.33], [2873.33, 2873.33]),
    () => same("Kerbin", [100, 100], [150, 3000]),
    () => same("Kerbin", [100, 100], [250, 250], 30),
    () => same("Kerbin", [100, 1500], [300, 4000], 45, 120),
    () => same("Kerbin", [100, 100], [103, 103]),
    () => make("Jool", 250, "Jool", 15000),
  ];
$("ex").innerHTML = [
  "Kerbin to the Mun",
  "Space Center to a round orbit",
  "Space Center to a real station",
  "Space Center to a tilted orbit",
  "Space Center to a stretched orbit, by a low orbit",
  "Mun to Minmus",
  "Kerbin to Duna",
  "Kerbin to Laythe",
  "Kerbin, 100 to 250 km",
  "Both on one-day orbits",
  "Stretched orbit",
  "Tilted orbit",
  "Both stretched, tilted and turned",
  "Almost the same orbit",
  "Jool, 250 to 15,000 km",
]
  .map((n, i) => `<button type="button" data-i="${i}">${n}</button>`)
  .join("");
$("ex").onclick = (e) => {
  const b = e.target.closest("button");
  if (b) {
    use(EX[b.dataset.i]());
    top_();
  }
};
function seg(id, opts, val, cb) {
  $(id).innerHTML = opts
    .map(
      ([v, l]) =>
        `<label><input type="radio" name="${id}" value="${v}" ${v == val ? "checked" : ""}><span>${l}</span></label>`,
    )
    .join("");
  $(id).onchange = (e) => cb(e.target.value);
}
function segs() {
  seg(
    "mode",
    [
      ["new", cur.park ? "By the low orbit (proposed)" : cur.kind == "pad" ? "Ideal and today's game" : own1(cur)],
      ["ex", alone(cur)],
    ],
    mode,
    (v) => {
      mode = v;
      stop();
      t = 0;
      tline();
      runs();
      frame();
    },
  );
}
seg(
  "mm",
  [
    ["ideal", "Ideal"],
    ["today", "Today's game"],
  ],
  mk,
  (v) => {
    mk = v;
    matrix();
  },
);
$("ph").oninput = () => {
  calc();
  clearTimeout(calc.h);
  calc.h = setTimeout(lists, 400);
};
$("t").oninput = (e) => {
  t = (e.target.value / 1000) * END;
  stop();
  frame();
};
function stop() {
  playing = false;
  $("play").textContent = "Play";
}
$("play").onclick = () => {
  if (playing) return stop();
  if (t >= END * 0.999) t = 0;
  playing = true;
  $("play").textContent = "Pause";
  last = performance.now();
  requestAnimationFrame(tick);
};
function speed() {
  const c = cur,
    q = segAt();
  if (!q) return END / 20;
  const { r, s } = q,
    d = Math.max(1, s[2] - s[1]);
  if (c.kind != "cross") {
    if (mode == "ex" && r.L - t > c.TA) return d / Math.min(22, Math.max(3, (d / c.TA) * 0.35));
    return Math.max(
      RN.length
        ? RN[Math.min(2, RN.length - 1)].dock /
            Math.min(70, Math.max(18, (RN[Math.min(2, RN.length - 1)].dock / Math.min(c.TA, c.TB)) * 1.3))
        : 1,
      1,
    );
  }
  return (
    d / (s[0] == "w" ? (d < 1.5 * c.TA ? 2.5 : 4.5) : s[0] == "t" ? 6 : Math.min(9, 2.8 * (s[0] == "c" ? r.n : r.nb)))
  );
}
function tick(n) {
  if (!playing) return;
  const q = segAt(),
    e = q && q.s[2];
  // the ship sets the pace: a lap of it takes about 7 seconds, half of that on the way from A to B round one body
  let v = speed();
  if (q) {
    const [k, a, b] = q.s;
    if (k == "c" || k == "b") v = (b - a) / (7 * Math.max(1, (k == "c" ? q.r.n : q.r.nb) || 1));
    else if (k == "t" && cur.kind != "cross") v = (b - a) / 3.5;
  }
  let x = t + Math.min(0.1, (n - last) / 1000) * v;
  if (cur.kind == "cross" && t < e && x > e) x = e + 1;
  t = x;
  last = n;
  if (t >= END) {
    t = END;
    stop();
  }
  frame();
  if (playing) requestAnimationFrame(tick);
}
cur = EX[0]();
document.querySelectorAll(".days").forEach((e) => (e.textContent = DAYS));
newBodies();
use(cur);
let rw = innerWidth;
addEventListener("resize", () => {
  if (innerWidth == rw) return;
  rw = innerWidth;
  if (asleep()) return;
  tline();
  frame();
  lists();
});
