// ---- "All trips": a small graph for every trip from one place to another, with the launches of the Ideal and of today's game under each
// other. The Ideal is worked out here (route.js). Today's game is read from TRIPS (trips.json): what the game's own scheduler and replay
// do with a test flight of that trip, written by SimulatorTripsTests in Source/Parsek.Tests in the way of game.json, with the ways in it. Trips with a body of another planet system are not in the file: with Outer Planets Mod routes have the estimate of today.js there, and loops nothing. Among larger planets there is only the Ideal.
const tripBodies = () => {
    const at = (b) => (up(b).includes("Kerbin") ? 0 : 1);
    return NAMES.filter((b) => O[b].par && b != DOT).sort((a, b) => at(a) - at(b));
  },
  inFile = (b) => !larger() && (SYS == STOCK || !BODIES[SYS][b]),
  placeName2 = (p) => (p.b == "Kerbin" && p.g ? "KSC" : `${p.b} ${p.g ? "base" : "station"}`),
  // the places of the planet system that is shown: the ground of every body and a station round it
  // Kerbin and its moons first, then outwards
  tripPlaces = () =>
    tripBodies().flatMap((b) =>
      (hasGround(b) ? [1, 0] : [0]).map((g) => {
        const p = { b, g },
          at = inFile(b) && TRIPS[placeName2(p)];
        return g ? { ...p, lat: at ? at[0] : 5, lon: at ? at[1] : 40 } : { ...p, h: at ? at[0] : O[b].lo, h2: at ? at[1] : O[b].mid };
      }),
    ),
  tripStop = (p, second) => (!p.g ? OR(p.b, second ? p.h2 : p.h) : p.b == "Kerbin" ? ksc() : GD(p.b, p.lat, p.lon)),
  // from a station to the same place it is a second station, higher up; from the ground there is no such trip
  allTrips = () => {
    const P = tripPlaces();
    return P.flatMap((a) => P.filter((z) => z != a || !a.g).map((z) => ({ a, z, key: `${placeName2(a)} > ${placeName2(z)}`, S: () => [tripStop(a), tripStop(z, a == z)] })));
  };
// a time that is easy to compare with another one
const tripEvery = (c) => "every " + (c >= KY ? nf(c / KY, c < 100 * KY ? 1 : 0) + " years" : c >= KD ? nf(c / KD, c < 100 * KD ? 1 : 0) + " days" : dur(c));
// What the game does with a trip, as gameOf() has it, and more: N, a launch for every start in the file. Only the first ones have their parts there; the
// later ones are drawn like the last of those. c: the time between two of them. P: the places of the trip.
function tripGame(t, replay, P = t.S().map((s, i) => ({ ...s, o: { no: i + 1 } }))) {
  const g = TRIPS[`${t.key} | ${replay}`];
  if (!g) return null;
  if (g.none) return { no: "No test flight of this trip could be made." };
  const G = gameOf(t.key.replace(" > ", " to "), replay, P, g, g.way || []);
  if (G.no) return G;
  G.wrong = wrongs(g);
  const l = G.Q[G.Q.length - 1],
    S = g.starts,
    later = (d) => ({ ...l, L: l.L + d, got: l.got + d, end: l.end + d, ph: l.ph.map((p) => ({ ...p, a: p.a + d, b: p.b + d })), drawn: false });
  G.N = [...G.Q, ...S.slice(G.Q.length).map((u) => later(u - S[G.Q.length - 1]))];
  G.c = G.N.c = G.Q.c = mean(S);
  return G;
}
// what the game does with the route from a low station of one body to that of another: { c, h1, h2, at }, at its address in this tab. null: not in the file
function gamePair(b1, b2) {
  const [a, z] = [b1, b2].map((b) => (O[b].par && inFile(b) ? TRIPS[b + " station"] : null)),
    g = a && z && TRIPS[`${b1} station > ${b2} station | route`],
    c = g && g.starts ? mean(g.starts) : 0;
  return c ? { c, h1: a[0], h2: z[b1 == b2 ? 1 : 0], at: `#trips&from=${b1}%20station&to=${b2}%20station${SYS == STOCK ? "" : "&" + SYS}` } : null;
}
// both ways of timing one trip: { plan, old }, each { Q, c } with c the time between two deliveries, or { no } with the reason; est: an estimate
function tripOf(t) {
  if (t.is && t.is.rep == REP) return t.is;
  const more = (R, runs, n) => (R ? runs(R, n) : []),
    both = (Q, c) => (Q.length ? { Q, c } : { no: "No launch fits." });
  let R = null;
  try {
    R = route(t.S(), false);
  } catch (e) {}
  const N = R ? many(R) : 0,
    P = more(R, runsNew, N),
    is = { rep: REP, T0: R ? R.end0 : 0, plan: both(P, cad(P)), far: (n) => runsNew(R, n) };
  if (inFile(t.a.b) && inFile(t.z.b)) {
    const G = tripGame(t, REP);
    is.old = G ? { ...G, Q: G.N } : { no: "Not worked out yet." };
  }
  // the estimate is made for stock's sizes: here it would show faults that the game does not have
  else if (larger()) is.old = { no: "Not worked out for larger planets, but for the numbered examples.", say: "not worked out" };
  else if (R && notToday(R)) is.old = { no: "Not worked out: a loop to a station round the body it starts at is not timed like a route.", say: "not worked out" };
  else {
    const o = more(R, runsOld, N);
    is.old = { ...both(o, cad(o)), est: true };
  }
  return (t.is = is);
}
// how many times rarer, or more often, today's game delivers than the Ideal. ONCE: it flies a single time
const ONCE = 1e12,
  tripOff = (is) => (is.plan.c && is.old.Q ? (is.old.c ? is.old.c / is.plan.c : ONCE) : null),
  UNLIKE = 1.25;
let TT = [], // the trips that are shown, in order
  TA = [], // all of them
  tShow = { from: "", to: "", by: "place" },
  tSys = "",
  tEye = null,
  tJob = 0;
function tripSvg(t, W) {
  const is = tripOf(t),
    x0 = 44,
    x1 = W - 106,
    ways = [is.plan, is.old],
    last = (w) => w.Q && w.Q[w.Q.length - 1],
    lasts = (w) => (w.Q ? Math.max(...w.Q.slice(0, 5).map((r) => r.end - r.L)) : 0),
    cs = ways.map((w) => w.c || 0);
  // Each row begins at its own first launch. Long enough for three launches of the rarer way and for a whole flight, and not past what the game's file has
  let span = Math.max(3.3 * Math.max(...cs), 1.1 * Math.max(...ways.map(lasts)));
  if (is.old.Q && !is.old.est && is.old.Q.length > 1) span = Math.min(span, Math.max(last(is.old).end - is.old.Q[0].L, 1.1 * lasts(is.plan), 1.2 * cs[0]));
  let s = "";
  ways.forEach((w, i) => {
    const y = 2 + i * 19,
      name = i ? "Today" : "Ideal";
    s += `<text x="0" y="${y + 12}" class="tn">${name}</text><rect x="${x0}" y="${y}" width="${x1 - x0}" height="16" fill="var(--sea)" opacity=".6"/>`;
    if (!w.Q) {
      s += `<text x="${x0 + 6}" y="${y + 12}" class="tq">${w.say || (w.no.length > 40 ? "none" : w.no)}</text>`;
      return;
    }
    let Q = w.Q;
    const t0 = Q[0].L,
      end = t0 + span,
      X = (u) => x0 + (x1 - x0) * Math.min(1, Math.max(0, (u - t0) / span));
    if (w.c && last(w).L < end) {
      const n = Math.min(400, Math.ceil((1.1 * span) / w.c) + 2);
      if (!i && n > Q.length) Q = is.far(n);
    }
    s += bars(Q, y, 16, X, end).s;
    // so many launches that they run into each other
    const l = Q[Q.length - 1];
    if (!i && l.L < end - 2 * (w.c || span)) s += `<rect x="${X(l.end).toFixed(1)}" y="${y}" width="${Math.max(0, x1 - X(l.end)).toFixed(1)}" height="16" ${FI.c}/>`;
    const unlike = i && tripOff(is) > UNLIKE;
    s += `<text x="${W}" y="${y + 12.5}" text-anchor="end" class="tc${unlike ? " rare" : ""}">${w.c ? tripEvery(w.c) : "only once"}</text>`;
  });
  return `${s}${axis(x0, x1, 38, span, 3, 11).replace(/(<text[^>]*y=")60"/g, '$154"')}${is.old.est ? `<text x="${W}" y="54" text-anchor="end" class="te">an estimate</text>` : ""}`;
}
const tripName = (t, whole) => (whole ? placeName2(t.a) + " to " : "to ") + (t.a == t.z ? "a higher station" : placeName2(t.z));
function tripTitle(t) {
  const is = tripOf(t),
    say = (n, w) => (w.Q ? `${n}: every ${w.c ? dur(w.c) : "(only once)"}, one flight takes ${dur(w.Q[0].got ? w.Q[0].got - w.Q[0].L : w.Q[0].end - w.Q[0].L)}, the first one leaves ${dur(Math.max(0, w.Q[0].L - (w.T0 ?? is.T0)))} after your flight.` : `${n}: ${w.no}`);
  return `${say("Ideal", is.plan)}\n${say(is.old.est ? "Today's game, an estimate" : "Today's game", is.old)}${is.old.note ? "\n" + is.old.note : ""}`;
}
function tripDraw(f) {
  const t = TT[f.dataset.i],
    svg = f.querySelector("svg"),
    W = Math.round(f.clientWidth) || 380;
  if (!t || f.dataset.w == W + REP) return;
  f.dataset.w = W + REP;
  svg.setAttribute("viewBox", `0 0 ${W} 58`);
  svg.innerHTML = tripSvg(t, W);
  f.title = tripTitle(t);
  const k = tripOff(t.is);
  f.classList.toggle("bad", !!(t.is.old.wrong || []).length);
  f.querySelector("em").textContent = k == ONCE ? "only once today" : k > UNLIKE ? `${nf(k, k < 10 ? 1 : 0)} times rarer today` : k && k < 1 / UNLIKE ? `${nf(1 / k, 1)} times as often today` : "";
}
// how bad the faults of a trip are, for the order: a missed dock first, then the largest jump, then a corner
const wrongest = (w = []) => Math.max(0, ...w.map(([k, v]) => (k.includes("dock") || k.startsWith("hidden") ? 1e9 + v : k.startsWith("turns") ? v / 1e4 : v)));
// the trips that the two lists of places leave
function tripsLeft() {
  const is = (p, v) => !v || v == p.b || v == placeName2(p);
  return TA.filter((t) => is(t.a, tShow.from) && is(t.z, tShow.to));
}
function tripList() {
  const { by } = tShow;
  TT = tripsLeft();
  const flat = by != "place";
  if (flat) {
    const v = (t) => (by == "off" ? tripOff(tripOf(t)) || 0 : by == "wrong" ? wrongest(tripOf(t).old.wrong) : tripOf(t).old.c || (tripOf(t).old.Q ? ONCE : 0));
    TT = TT.map((t) => [v(t), t]).sort((a, b) => b[0] - a[0]).map((x) => x[1]);
  }
  let s = "",
    was = null;
  TT.forEach((t, i) => {
    if (!flat && t.a != was) {
      s += `${was ? "</div>" : ""}<h3>From ${t.a.b == "Kerbin" && t.a.g ? "the Space Center (KSC)" : placeName2(t.a)}${t.a.g ? "" : `, ${km(t.a.h)}`}</h3><div class="tg">`;
      was = t.a;
    }
    s += `<figure data-i="${i}"><button type="button" class="go">${tripName(t, flat)}</button><em></em><svg role="img" aria-label="Launches of ${tripName(t, true)}"></svg></figure>`;
  });
  E("tlist").innerHTML = TT.length ? (flat ? '<div class="tg">' : "") + s + "</div>" : "<p>No trip like that.</p>";
  E("tcount").textContent = `${nf(TT.length, 0)} trips`;
  tEye && tEye.disconnect();
  tEye = new IntersectionObserver((all) => all.forEach((x) => x.isIntersecting && tripDraw(x.target)), { rootMargin: "300px 0px" });
  E("tlist").querySelectorAll("figure").forEach((f) => tEye.observe(f));
}
// The orders that need every trip worked out first do that a bit at a time.
function tripSort() {
  const me = ++tJob;
  if (tShow.by == "place") return tripList();
  let i = 0;
  const W = tripsLeft();
  const step = () => {
    // on another tab the rules can be those of the other kind of replay; the tab starts this again when it is opened
    if (me != tJob || tab != "t") return;
    for (const t0 = Date.now(); i < W.length && Date.now() - t0 < 60; i++) tripOf(W[i]);
    if (i < W.length) {
      E("tcount").textContent = `Working out ${nf(i, 0)} of ${nf(W.length, 0)} trips...`;
      return void setTimeout(step, 0);
    }
    tripList();
  };
  step();
}
function tripsShow() {
  if (tSys != SYS) {
    tSys = SYS;
    TA = allTrips();
    const opts = (first) =>
      `<option value="">${first}</option>` +
      tripBodies()
        .map((b) => {
          const p = TA.filter((t) => t.a.b == b).map((t) => placeName2(t.a)),
            two = [...new Set(p)];
          return `${two.length > 1 ? `<option value="${b}">${b}, ground and station</option>` : ""}${two.map((n) => `<option value="${n}">${n == "KSC" ? "Space Center (KSC)" : n}</option>`).join("")}`;
        })
        .join("");
    E("tfrom").innerHTML = opts("Every place");
    E("tto").innerHTML = opts("Every place");
  }
  for (const k of ["from", "to"]) {
    E("t" + k).value = tShow[k];
    if (E("t" + k).selectedIndex < 0) E("t" + k).value = tShow[k] = "";
  }
  seg("tby", [["place", "By place"], ["off", "Largest difference first"], ["rare", "Rarest today first"], ["wrong", "Faults first"]], tShow.by, (v) => {
    tShow.by = v;
    tripSort();
    toLink();
  });
  tripSort();
}
// the address of the tab: #trips, or with &from=Mun%20base, &to=Duna, &by=off (or rare, wrong), &loop and &opm
const tripAddress = () =>
  ["from", "to", "by"].map((k) => (tShow[k] && tShow[k] != "place" ? `&${k}=${encodeURIComponent(tShow[k])}` : "")).join("") + (SYS == STOCK ? "" : "&" + SYS) + (REP == "loop" ? "&loop" : "");
function tripsFrom(h) {
  const v = (k) => (new RegExp(`&${k}=([^&]+)`).exec(h) || [])[1] || "";
  tShow = { from: v("from"), to: v("to"), by: ["off", "rare", "wrong"].includes(v("by")) ? v("by") : "place" };
}
for (const k of ["from", "to"])
  document.getElementById("t" + k).onchange = (e) => {
    tShow[k] = e.target.value;
    tripSort();
    toLink();
  };
// A trip of the list in the first tab, with the map running.
let tripListed = false, // it was opened from the list
  tripTop = 0; // how far the list was scrolled then
function tripShow(i) {
  ST = TT[i].S();
  tripListed = true;
  BK = false;
  vw = "auto";
  if (!tripOf(TT[i]).old.Q) mo = "plan";
  modes();
  tab = "r"; // the rules for it are those of the first tab
  engine();
  solve();
  edit();
  open("r");
  toRoute();
  if (K().length && !go && !matchMedia("(prefers-reduced-motion:reduce)").matches) E("rplay").click();
}
// A click on the row of today's game shows the way the game flies it, else the Ideal.
document.getElementById("tlist").onclick = (e) => {
  const f = e.target.closest("figure");
  if (!f) return;
  const b = f.querySelector("svg").getBoundingClientRect();
  tripTop = scrollY;
  leave();
  mo = e.clientY > b.top + 20 && e.clientY < b.bottom ? "old" : "plan";
  tripShow(+f.dataset.i);
};
// for the first tab: what the game does with the route there when it is one of the trips, else nothing. P: its places
function tripHere(P) {
  const t = ST.length == 2 && allTrips().find((t) => same2(ST, t.S()));
  return t && inFile(t.a.b) && inFile(t.z.b) ? tripGame(t, loop() ? "loop" : "route", P) : null;
}
