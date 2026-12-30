// ---- the tab "Pushed station": how far a route or a loop follows a station that was pushed since the flight was recorded (push.js)
const CASES = [
    ["push", 1, "Pushed by 1 m/s", "an ordinary docking"],
    ["push", 5, "Pushed by 5 m/s", "several dockings, or RCS left on"],
    ["raise", 5, "Raised by 5 km"],
    ["raise", 10, "Raised by 10 km"],
    ["raise", 20, "Raised by 20 km"],
    ["raise", 50, "Raised by 50 km"],
    ["raise", 100, "Raised by 100 km", "on purpose"],
    ["sink", 10, "Sank by 10 km", "a mod with air drag"],
  ],
  KINDS = [
    ["push", "Pushed"],
    ["raise", "Raised"],
    ["sink", "Sank"],
  ],
  WAYS = ["half", "300", "120", "0"]; // the last coast, s
let W = { b: "Kerbin", h: 100, k: "push", v: 5, way: "half" }, // what is shown
  F, // the recorded flight
  G, // what the rule says about it
  S, // where the two pictures draw it (push-pictures.js)
  at = 0, // the moment shown, s from the dock
  from = -1,
  till = 1,
  runs = false,
  was = 0;
const by = (k = W.k, v = W.v) => (k == "push" ? { push: v } : { raise: k == "raise" ? v : -v }),
  lasts = (w) => (w == "half" ? Infinity : +w),
  // a push along its way of more than 0.41 times its speed would send the station off for good
  most = (k) => (k == "push" ? Math.min(20, Math.floor(0.7 * Math.sqrt(O[W.b].mu / (O[W.b].R + W.h * 1e3))) / 2) : k == "raise" ? 200 : Math.max(0, W.h - hmin(W.b))),
  far1 = (m) => (m < 950 ? nf(m) + " m" : nf(m / 1e3, m < 9950 && Math.abs(m / 1e3 - Math.round(m / 1e3)) > 0.05 ? 1 : 0) + " km"),
  ms1 = (v) => nf(v, v < 9.95 && Math.abs(v - Math.round(v)) > 0.05 ? 1 : 0) + " m/s",
  isLoop = () => REP == "loop",
  // what a loop docks with when the station is out of reach: a ghost of it, in today's game the recorded place alone
  ghosts = () => isLoop() && mo != "old",
  // how far off the station is, and how far the ship can follow: never rounded so that a station out of reach reads as one in reach
  up = (k) => (k < 100 ? nf(Math.ceil(k * 10 - 1e-6) / 10, 1) : nf(Math.ceil(k))) + " km",
  down = (k) => (k < 100 ? nf(Math.floor(k * 10 + 1e-6) / 10, 1) : nf(Math.floor(k))) + " km",
  offBy = () => (G.how == "far" && G.gap > 950 ? up(G.gap / 1e3) : far1(G.gap)),
  rule = () => (mo == "old" ? "game" : "new"),
  goes = (g) => g.how != "far";
// the heights that are offered: low, middle, and where a station stands still over the ground or near it
function heights(b) {
  const still = (Math.cbrt(O[b].mu * (rot(b) / TAU) ** 2) - O[b].R) / 1e3,
    fit = (h) => Math.round(Math.min(hmax(b), Math.max(hmin(b), h)));
  return [...new Set([fit(Math.max(O[b].lo, 1.3 * O[b].min)), fit(O[b].mid), fit(still < hmax(b) ? still : 0.5 * hmax(b))])].sort((x, y) => x - y);
}
// ---- what is said
const what = () => (W.k == "push" ? `pushed by ${nf(W.v, W.v % 1 ? 1 : 0)} m/s` : W.k == "raise" ? `raised by ${nf(W.v)} km` : `sank by ${nf(W.v)} km`);
function verdict() {
  if (G.how == "far") return ghosts() ? "The loop goes on, with a ghost of the station" : isLoop() ? "The loop goes on, and docks at the recorded place" : "The route waits";
  const who = isLoop() ? "The loop" : "The route";
  return G.how == "same" ? `${who} goes on as recorded` : G.how == "aim" ? `${who} goes on: the ship changes its path by ${ms1(G.aimed.cost)}` : `${who} goes on: the ship slides over to the station`;
}
function because() {
  const old = mo == "old",
    off = `It now passes ${offBy()} from the place where the ship met it`;
  if (old)
    return G.how == "far"
      ? `${off}. Today's game goes on up to about ${far1(gapOf(F, station(F, { push: pushMost(F) })))}, as far as a push of ${ms1(pushMost(F))} can bring it, and takes more as "moved".`
      : `${off}. A push of ${ms1(pushMost(F))} can do that much, so today's game goes on too.`;
  const low = reachKm(F, -1),
    reach = W.k == "push" ? `when it is pushed up to ${down(pushedKm(F))} off` : `up to ${down(reachKm(F))} higher` + (low >= 0.5 ? ` or ${down(low)} lower` : "");
  if (G.how == "far") return `${off}, more than a push of ${ms1(pushMost(F))} can do, and ${G.coast ? `the ship would have to change its coast by ${ms1(G.coast.cost)}, over the limit of ${nf(reachMost(F))}` : "it has no coast that reaches there"}. This flight follows the station ${reach}. When it is back in reach, ${isLoop() ? "the loop docks with the real one again" : "the route goes on by itself"}.`;
  if (G.how == "slide")
    return `${off}. A push of up to ${ms1(pushMost(F))} never stops ${isLoop() ? "a loop" : "a route"}. ${W.way == "0" ? "This flight has no coast to change" : `To change the last coast would take ${G.coast ? ms1(G.coast.cost) : "far more"}, over the limit of ${nf(reachMost(F))}`}, so the ship slides over in the last ${dur(G.lead)}, at ${ms1(G.slide)} at most.`;
  return `${off}. ${G.small ? `A push of up to ${ms1(pushMost(F))} never stops ${isLoop() ? "a loop" : "a route"}` : `That is more than a push of ${ms1(pushMost(F))} can do, but the ship reaches it for less than ${nf(reachMost(F))} m/s`}. This flight follows the station ${reach}.`;
}
function saying(s) {
  const P = isLoop() ? "loop" : "route",
    left = dur(-s);
  if (G.how == "far")
    return !isLoop()
      ? `No ship leaves. The real station passes ${offBy()} away from where a ship would dock.`
      : s < 0
        ? `The ship flies the recorded path, to ${ghosts() ? "a ghost of the station" : "the place where the station was"}. ${left} to the dock.`
        : ghosts()
          ? "The ship is docked with the ghost of the station, where the recording had it."
          : "The ship is docked at the recorded place, as the recording shows it.";
  if (s > 0) return isLoop() ? "Docked with the real station." : "Docked with the real station. The cargo is delivered.";
  if (G.how == "aim")
    return s < G.aimed.from
      ? `The ship flies the recorded path. ${left} to the dock.`
      : `The ship coasts on the changed path: changed by ${ms1(G.aimed.start)} where it began, and by ${ms1(G.aimed.end)} at the station. ${left} to the dock.`;
  if (G.how == "slide" && s > -G.lead) {
    const slip = (u) => smooth((u + G.lead) / G.lead) * G.gap;
    return `The ship slides over to the station, now at ${ms1((slip(s + 1) - slip(s - 1)) / 2)}. ${left} to the dock.`;
  }
  return `The ship flies the recorded path. ${left} to the dock.`;
}
// ---- the two pictures
const line = (n, f) => {
    let d = "",
      pen = "M";
    for (let i = 0; i <= n; i++) {
      const p = f(i / n);
      if (!p) {
        pen = "M";
        continue;
      }
      d += pen + p[0].toFixed(1) + " " + p[1].toFixed(1);
      pen = "L";
    }
    return d;
  },
  // side: where the name stands: -1 left, 0 above, 1 right, 2 below
  mark = (id, col, l, side, open) =>
    `<g id="${id}" style="display:none"><circle r="${open ? 11 : 7}" ${open ? `fill="none" stroke="${col}" stroke-width="2" stroke-dasharray="4 3"` : `fill="${col}" stroke="var(--bg)" stroke-width="2"`}/><text x="${side == 2 ? 0 : 16 * side}" y="${side == 2 ? 30 : side ? 5 : -15}" text-anchor="${["end", "middle", "start", "middle"][side + 1]}" class="tg">${l}</text></g>`,
  ghost = () => G.how == "far" && ghosts();
function pictures() {
  // the whole orbits
  const ring = (s0, T) => line(180, (u) => S.map(fly(F.mu, s0, T * u)[0])),
    way = (to, n, a, b, w) => (b > a ? line(n, (u) => ((q) => q && to(q[0]))(S.places(a + (b - a) * u)[w])) : ""),
    noShip = G.how == "far" && !isLoop(),
    rec = ghost() ? "Ghost" : "Recorded place";
  E("pmap").innerHTML =
    `<circle cx="280" cy="262" r="${Math.max(3, S.k * F.R)}" fill="${O[W.b].col}"/>` +
    `<path d="${ring(F.then, F.TA)}" fill="none" stroke="var(--soft)" stroke-width="1.5" stroke-dasharray="4 4"/>` +
    `<path d="${ring(G.now, S.T)}" class="ob"/><path d="${way(S.map, 90, from, 0, "rec")}" class="plan"/>` +
    (noShip ? "" : `<path d="${way(S.map, 90, from, 0, "ship")}" class="cir"/>`) +
    (G.gap * S.k < 5 ? `<text x="280" y="514" text-anchor="middle">At true scale the two orbits fall on almost one line</text>` : "") +
    mark("pm0", "var(--soft)", ghost() ? rec : "", -1, 1) +
    mark("pm1", "var(--b)", "Station", 0) +
    mark("pm2", "var(--ship)", "Ship", 1);
  // the last part of it, larger
  const a = -Math.min(1.6 * S.back, 0.24 * F.TA),
    b = 0.24 * F.TA,
    unit = [1, 2, 5, 10, 20, 50, 100, 200, 500, 1e3, 2e3, 5e3, 1e4, 2e4, 5e4].map((k) => k * 1e3).find((m) => m * S.scale > 60) || 1e8;
  E("pnear").innerHTML =
    `<path d="${way(S.near, 300, a, b, "then")}" fill="none" stroke="var(--soft)" stroke-width="1.5" stroke-dasharray="4 4"/>` +
    `<path d="${way(S.near, 300, a, b, "now")}" class="ob"/><path d="${way(S.near, 300, Math.max(a, from), 0, "rec")}" class="plan"/>` +
    (noShip ? "" : `<path d="${way(S.near, 300, Math.max(a, from), 0, "ship")}" class="cir"/>`) +
    `<path d="M24 492v8h${unit * S.scale}v-8" fill="none" stroke="var(--ink)" stroke-width="1.5"/><text x="${34 + unit * S.scale}" y="502">${far1(unit)} along the orbit</text>` +
    mark("pn0", ghost() ? "var(--ink)" : "var(--soft)", rec, 2, 1) +
    mark("pn1", "var(--b)", "Station", 0) +
    mark("pn2", "var(--ship)", "Ship", 1);
  E("pcap").textContent = "Near the dock" + (S.larger > 1.5 ? `, heights enlarged ${nf(S.larger)} times` : "");
}
function frame1() {
  const P = S.places(at),
    set = (id, q) => {
      const e = E(id);
      e.style.display = q ? "" : "none";
      if (q) e.setAttribute("transform", `translate(${q[0].toFixed(1)} ${q[1].toFixed(1)})`);
    };
  for (const [i, w] of ["then", "now", "ship"].entries()) {
    set("pm" + i, P[w] && S.map(P[w][0]));
    set("pn" + i, P[w] && S.near(P[w][0]));
  }
  E("pt").value = (1000 * (at - from)) / (till - from);
  E("pto").textContent = at <= 0 ? `${dur(-at)} before the dock` : `${dur(at)} after the dock`;
  E("psay").textContent = saying(at);
}
// Play goes fast on the long way and slowly through the second picture, where the paths part.
function step1(n) {
  if (!runs) return;
  const dt = Math.min(0.1, (n - was) / 1e3);
  was = n;
  at = Math.min(till, at + dt * Math.max(S.back / 9, Math.abs(at) / 4.5));
  if (at >= till) halt();
  frame1();
  if (runs) requestAnimationFrame(step1);
}
function halt() {
  runs = false;
  E("pplay").textContent = "Play";
}
E("pplay").onclick = () => {
  if (runs) return halt();
  if (at >= till) at = from;
  runs = true;
  was = performance.now();
  E("pplay").textContent = "Pause";
  requestAnimationFrame(step1);
};
E("pt").oninput = (e) => {
  halt();
  at = from + ((till - from) * e.target.value) / 1000;
  frame1();
};
// ---- the choices
const wayName = (w) => (w == "half" ? `Half a lap, ${dur(flown(W.b, W.h, Infinity).half)}` : w == "0" ? "None, flown without time warp" : dur(+w));
function choices1() {
  seg("pk", KINDS, W.k, (v) => {
    W.k = v;
    W.v = v == "push" ? 5 : Math.min(most(v), v == "raise" ? 20 : 10);
    show1();
  });
  seg("pw", WAYS.filter((w) => w == "half" || +w < flown(W.b, W.h, Infinity).half).map((w) => [w, wayName(w)]), W.way, (v) => {
    W.way = v;
    show1();
  });
  seg("pr", MO, mo, (v) => {
    mo = v;
    modes();
    show1();
  });
  const pick = (id, opts, val, cb) => {
    E(id).innerHTML = opts.map(([v, l]) => `<option value="${v}" ${v == val ? "selected" : ""}>${l}</option>`).join("");
    E(id).onchange = (e) => cb(e.target.value);
  };
  pick("pb", NAMES.filter((n) => n != DOT).map((n) => [n, n]), W.b, (v) => {
    Object.assign(W, { b: v, h: heights(v)[0] });
    show1();
  });
  pick("ph1", [...new Set([...heights(W.b), W.h])].sort((x, y) => x - y).map((h) => [h, km(h)]), W.h, (v) => {
    W.h = +v;
    show1();
  });
  amount();
}
function amount() {
  Object.assign(E("pv"), { min: 0, max: most(W.k), step: W.k == "push" ? 0.5 : 1, value: W.v });
  E("pvo").textContent = W.k == "push" ? `${nf(W.v, W.v % 1 ? 1 : 0)} m/s, all pushes together` : `${nf(W.v)} km`;
}
E("pv").oninput = (e) => {
  W.v = +e.target.value;
  amount();
  work();
};
// ---- every case at once
function cell(g, old) {
  if (g.how == "far") return `<td class="no">${!isLoop() ? "Waits" : old ? "Recorded place" : "Ghost"}</td>`;
  return `<td>${g.how == "aim" ? ms1(g.aimed.cost) : g.how == "slide" ? "Slides over" : "As recorded"}</td>`;
}
function table() {
  const ways = WAYS.filter((w) => w == "half" || +w < F.half),
    list = CASES.filter(([k, v]) => k == "raise" || v <= most(k)),
    // for the coast that is chosen: where today's game goes on, the coast decides how
    today = (k, v) => cell(follow(F, by(k, v), "game"), 1);
  E("ptab").innerHTML =
    `<thead><tr><th rowspan="2">The station was</th><th colspan="${ways.length}">Ideal, by the last coast before the dock</th><th rowspan="2">Today's game, with the coast chosen above</th></tr><tr>${ways.map((w) => `<th>${w == "0" ? "None" : w == "half" ? dur(F.half) : dur(+w)}</th>`).join("")}</tr></thead><tbody>` +
    list
      .map(([k, v, l, more]) => {
        const me = k == W.k && v == W.v;
        return `<tr${me ? ' class="on"' : ""}><td><button type="button" class="ln" data-k="${k}" data-v="${v}">${l}</button>${more ? `<small>${more}</small>` : ""}</td>${ways.map((w) => cell(follow(flown(W.b, W.h, lasts(w)), by(k, v), "new"))).join("")}${today(k, v)}</tr>`;
      })
      .join("") +
    `<tr class="sum"><td>Follows it up to</td>${ways.map((w) => `<td>${nf(Math.floor(reachKm(flown(W.b, W.h, lasts(w)))))} km higher</td>`).join("")}<td>${far1(1e3 * reachKm(F, 1, "game"))} higher</td></tr></tbody>`;
}
E("ptab").onclick = (e) => {
  const b = e.target.closest("button");
  if (!b) return;
  Object.assign(W, { k: b.dataset.k, v: +b.dataset.v });
  show1();
  E("pstage").scrollIntoView({ behavior: matchMedia("(prefers-reduced-motion:reduce)").matches ? "auto" : "smooth" });
};
// ---- the whole tab
function work() {
  F = flown(W.b, W.h, lasts(W.way));
  G = follow(F, by(), rule());
  const T = W.way == "0" ? F.half : F.way;
  from = -Math.min(F.half, G.how == "slide" ? Math.max(T, G.lead) : T);
  S = sights(F, G, isLoop(), from, Math.min(600, 0.15 * F.half));
  till = S.after;
  at = Math.min(till, Math.max(from, at));
  E("pttl").textContent = verdict();
  E("pwhy").textContent = `The station, ${km(W.h)} over ${the(W.b)}, was ${what()}`.replace("was sank", "sank") + `. ${because()}`;
  const text = G.how != "far" ? "" : isLoop() ? "" : mo == "old" ? "Supply route Fuel Run paused: Station A was moved off the orbit the route was recorded to. Put it back to resume deliveries." : `Station A is ${offBy()} off this route's orbit. The ship can follow it up to ${down(W.k == "push" ? pushedKm(F) : reachKm(F, W.k == "sink" ? -1 : 1))}.`;
  E("ptext").hidden = !text;
  E("ptext").innerHTML = text && `<b>What the game says:</b> ${text}`;
  E("psoon").hidden = mo == "old";
  pictures();
  frame1();
  table();
  if (toLink.on) toLink();
}
function show1() {
  if (!O[W.b]) Object.assign(W, { b: "Kerbin", h: heights("Kerbin")[0] });
  W.h = Math.min(hmax(W.b), Math.max(hmin(W.b), W.h));
  W.v = Math.min(most(W.k), W.v);
  if (W.way != "half" && +W.way >= flown(W.b, W.h, Infinity).half) W.way = "half";
  halt();
  work();
  at = from;
  choices1();
  frame1();
}
// ---- the address: #pushed&at=Kerbin,100&raise=20&coast=300
const link = () => `&at=${W.b.replace(/ /g, "_")},${num(W.h)}&${W.k}=${num(W.v)}&coast=${W.way}`;
function read1(h) {
  const a = /&at=([^,&]+),(\d+(?:\.\d+)?)/.exec(h),
    k = /&(push|raise|sink)=(\d+(?:\.\d+)?)/.exec(h),
    w = /&coast=(\w+)/.exec(h),
    b = a && a[1].replace(/_/g, " ");
  if (a && NAMES.includes(b)) Object.assign(W, { b, h: +a[2] });
  if (k) Object.assign(W, { k: k[1], v: +k[2] });
  if (w && WAYS.includes(w[1])) W.way = w[1];
}
return { show: show1, halt, link, read: read1 };
