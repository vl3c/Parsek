// ---- the tab "Shared depot": which ship may leave when a depot does not hold enough for all of its routes (depot.js)
const SIDES = ["none", "turns"], // who comes first takes it, and the rule
  INK = ["var(--a)", "var(--b)", "var(--s3)"];
let which = 0, // the example
  D = SHARED[0][1], // what is shown
  L = [], // what happened under each rule
  sum = [],
  span = "two", // how much of it the pictures show
  at = 0; // the moment, in days
const U = (v) => nf(v, Math.abs(v - Math.round(v)) > 0.05 ? 1 : 0),
  days = (v) => `${U(v)} day${Math.abs(v - 1) < 0.05 ? "" : "s"}`,
  signed = (p) => (p > 0 ? "+" + p : p < 0 ? "-" + -p : "0"),
  // the last route but one is drawn in the third colour, so that the most important one keeps its own
  ink = (i) => INK[i == 0 ? 0 : i == D.routes.length - 1 ? 1 : 2],
  often = () => Math.min(...D.routes.map((r) => r.every)),
  rare = () => Math.max(...D.routes.map((r) => r.every)),
  spans = () => {
    const near = Math.min(D.end, 40 * often()),
      two = Math.min(D.end, 2.2 * rare());
    return [["near", `The first ${days(near)}`, near], ["two", `Two launches of ${D.routes.find((r) => r.every == rare()).name}`, two], ["all", `All ${days(D.end)}`, D.end]].filter(([, , t], i, a) => i == 2 || t < 0.9 * a[2][2]);
  },
  till = () => (spans().find(([k]) => k == span) || spans().slice(-1)[0])[2];
function play2() {
  L = SIDES.map(() => []);
  sum = SIDES.map((rule, i) => tally(D, rule, (e) => L[i].push(e)));
}
// what the depot was like at a moment: the last thing that happened before it
const state = (l, t) => l.findLast((e) => e.t <= t + 1e-9) || { stock: D.start || 0, promised: 0, kept: 0 };
// ---- what is said
const savedFor = (e) => list(e.for.map((o) => (o.turn ? `${o.name}, whose turn it is` : o.name)));
function told(e) {
  const n = e.r.name;
  if (e.what == "go") return `${n} leaves with ${U(e.load)}.`;
  if (e.why == "kept") return `${n} waits: the depot keeps ${U(e.k)} for ${savedFor(e)}. It needs ${U(e.load)}, and ${U(e.free)} is free.`;
  if (e.why == "other") return `${n} waits: the other depot has too little.`;
  if (e.why == "full") return `${n} waits: its station is full.`;
  if (e.why == "paused") return `${n} is paused.`;
  return `${n} waits: it needs ${U(e.load)}, and ${U(e.free)} is free.`;
}
function saying(i) {
  const now = L[i].filter((e) => Math.abs(e.t - at) < 1e-6 && e.r && e.what != "dock"),
    s = state(L[i], at),
    parts = [`${U(s.stock)} in the depot`];
  if (s.promised > 0.05) parts.push(`${U(s.promised)} of it promised to ships under way`);
  if (D.second) parts.push(`${U(s.other ?? (D.second.start || 0))} in the other depot`);
  return [...now.map(told), parts.join(", ") + "."].join(" ");
}
function verdict() {
  const n = (k, i) => sum[k].all[i].left,
    gain = (i) => (n(1, i) + 1) / (n(0, i) + 1),
    all = D.routes.map((_, i) => i),
    most = all.reduce((a, i) => (gain(i) > gain(a) ? i : a)), // the route that the rule helps most
    flown = (i) => `${D.routes[i].name} makes ${nf(n(1, i))} flights instead of ${nf(n(0, i))}`,
    big = D.routes.filter((r) => D.cap < r.load + (r.burn || 0)).map((r) => r.name);
  if (all.every((i) => n(0, i) == n(1, i))) return ["Every route leaves as often as when who comes first takes it", big.length ? `The tanks cannot hold a load of ${list(big)}, so nothing is kept for it.` : ""];
  return [
    `${D.routes[most].name} leaves ${nf(n(1, most))} of ${nf(n(1, most) + sum[1].all[most].home)} times instead of ${nf(n(0, most))}`,
    `${list(all.filter((i) => i != most).map(flown))}. The longest wait for a ship of ${D.routes[0].name} is ${days(Math.round(sum[1].stop))} instead of ${days(Math.round(sum[0].stop))}.`,
  ];
}
// ---- the pictures
const LEFT = 64,
  TOP = 12,
  HIGH = 150,
  LANE = 24;
let WIDE = 1160;
const X = (t) => LEFT + (t / till()) * (WIDE - LEFT - 12),
  Y = (v) => TOP + HIGH * (1 - v / D.cap);
// A band between two heights. In a long picture thousands of moments fall on one point of the screen: the last one of each half point is drawn.
function bands(l) {
  const pts = [];
  let seen = -1;
  for (const e of [{ t: 0, stock: D.start || 0, promised: 0, kept: 0 }, ...l]) {
    if (e.t > till()) break;
    const x = Math.round(X(e.t) * 2) / 2,
      low = Math.min(e.promised, e.stock),
      mid = low + Math.min(e.kept, e.stock - low),
      p = [x, low, mid, e.stock];
    if (x == seen) pts[pts.length - 1] = p;
    else pts.push(p);
    seen = x;
  }
  const end = X(till()),
    run = (k) => pts.flatMap((p, i) => [[p[0], p[k]], [i + 1 < pts.length ? pts[i + 1][0] : end, p[k]]]).map(([x, v]) => `${x.toFixed(1)} ${Y(v).toFixed(1)}`),
    floor = [`${end} ${Y(0)}`, `${LEFT} ${Y(0)}`];
  return [floor, run(1), run(2), run(3)].map((b, i, all) => (i ? `M${b.join("L")}L${(i == 1 ? floor : [...all[i - 1]].reverse()).join("L")}Z` : "")).slice(1);
}
function picture(i) {
  const l = L[i],
    lanes = D.routes.length,
    high = TOP + HIGH + 26 + lanes * LANE,
    [prom, kept, free] = bands(l),
    step = [1, 2, 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000].find((s) => till() / s < WIDE / 90) || 1e4,
    ticks = [];
  for (let t = 0; t <= till() + 1e-9; t += step) ticks.push(`<text x="${X(t).toFixed(1)}" y="${TOP + HIGH + 16}" text-anchor="${t ? "middle" : "start"}" class="ax2">${t ? nf(t) : "Day 0"}</text>`);
  const lane = (r, j) => {
    const y = TOP + HIGH + 26 + j * LANE,
      left = { go: new Set(), stay: new Set() };
    for (const e of l) if (e.r && left[e.what] && e.r.name == r.name && e.t <= till()) left[e.what].add(X(e.t).toFixed(till() / r.every > WIDE / 4 ? 0 : 1));
    const line = (s, a, b) => [...s].map((x) => `M${x} ${y + a}V${y + b}`).join(""),
      w = Math.max(1, Math.min(4, (WIDE / (till() / r.every)) * 0.4));
    return `<circle cx="${LEFT - 14}" cy="${y + 11}" r="5" fill="${ink(j)}"/><path d="${line(left.stay, 14, 19)}" stroke="var(--soft)" stroke-width="${w}" opacity=".7"/><path d="${line(left.go, 2, 19)}" stroke="${ink(j)}" stroke-width="${w}"/>`;
  };
  E("d" + i).setAttribute("viewBox", `0 0 ${WIDE} ${high}`);
  E("d" + i).innerHTML =
    [0, 0.5, 1].map((f) => `<path d="M${LEFT} ${Y(f * D.cap)}H${WIDE - 12}" stroke="var(--line)"/><text x="${LEFT - 8}" y="${Y(f * D.cap) + 4}" text-anchor="end" class="ax2">${nf(f * D.cap)}</text>`).join("") +
    `<path d="${free}" fill="var(--a)" opacity=".55"/><path d="${kept}" fill="var(--b)" opacity=".75"/><path d="${prom}" fill="var(--soft)" opacity=".45"/>` +
    ticks.join("") +
    D.routes.map(lane).join("") +
    `<path id="dm${i}" stroke="var(--ink)" stroke-width="1.5"/>`;
  E("dl" + i).innerHTML = D.routes.map((r, j) => `<span><i style="background:${ink(j)}"></i>${r.name}: <b>${nf(sum[i].all[j].left)}</b> of ${nf(sum[i].all[j].left + sum[i].all[j].home)}</span>`).join("");
}
function moment() {
  for (const i of [0, 1]) {
    E("dm" + i).setAttribute("d", `M${X(at).toFixed(1)} ${TOP - 6}V${TOP + HIGH + 26 + D.routes.length * LANE}`);
    E("dsay" + i).textContent = saying(i);
  }
  E("dt").value = (1000 * at) / till();
  E("dto").textContent = `day ${U(at)}`;
}
// the next launch of any route, or the one before: both rows have the same launches
function jump(way) {
  const all = L[0].filter((e) => (e.what == "go" || e.what == "stay") && e.t <= till() && (way > 0 ? e.t > at + 1e-6 : e.t < at - 1e-6)).map((e) => e.t);
  if (all.length) at = way > 0 ? all[0] : all[all.length - 1];
  moment();
}
E("dnext").onclick = () => jump(1);
E("dprev").onclick = () => jump(-1);
E("dt").oninput = (e) => {
  at = Math.round(((till() * e.target.value) / 1000) * 10) / 10;
  moment();
};
for (const i of [0, 1])
  E("d" + i).onclick = (e) => {
    const b = E("d" + i).getBoundingClientRect(),
      x = ((e.clientX - b.left) / b.width) * WIDE;
    at = Math.round(Math.min(till(), Math.max(0, ((x - LEFT) / (WIDE - LEFT - 12)) * till())) * 10) / 10;
    moment();
  };
// ---- the choices
const field = (k, v, min, step, unit) => `<input type="number" data-k="${k}" value="${v}" min="${min}" step="${step}" aria-label="${unit}">`;
function choices2() {
  E("dex").innerHTML = SHARED.map(([name], i) => `<option value="${i}" ${i == which ? "selected" : ""}>${name}</option>`).join("");
  const f = (D.feed || [])[0];
  E("dset").innerHTML =
    `<label>Tanks hold${field("cap", D.cap, 100, 100, "Units that the tanks hold")}</label><label>In it at the start${field("start", D.start || 0, 0, 100, "Units at the start")}</label>` +
    `<label>A tanker brings${field("in", f ? f.amount : 0, 0, 50, "Units that a tanker brings")}</label><label>every (days)${field("inEvery", f ? f.every : 10, 0.5, 0.5, "Days between two tankers")}</label>`;
  E("drt").innerHTML =
    `<thead><tr><th>Route</th><th>Priority</th><th>Flies</th><th>Takes</th><th>Leaves every (days)</th><th>Docks after (days)</th></tr></thead><tbody>` +
    D.routes
      .map(
        (r, i) =>
          `<tr><td><i style="background:${ink(i)}"></i>${r.name}</td><td><select data-k="p" data-i="${i}" aria-label="Priority of ${r.name}">${[-2, -1, 0, 1, 2].map((p) => `<option value="${p}" ${p == r.p ? "selected" : ""}>${signed(p)}</option>`).join("")}</select></td><td><select data-k="planet" data-i="${i}" aria-label="Where ${r.name} flies"><option value="0">near home</option><option value="1" ${r.planet ? "selected" : ""}>to another planet</option></select></td>` +
          [["load", 1, 50, "Units that it takes"], ["every", 0.5, 0.5, "Days between two launches"], ["flight", 0, 0.1, "Days until it docks"]].map(([k, min, step, l]) => `<td>${field(k, r[k], min, step, `${l}: ${r.name}`).replace("<input", `<input data-i="${i}"`)}</td>`).join("") +
          "</tr>",
      )
      .join("") +
    "</tbody>";
  if (!spans().some(([k]) => k == span)) span = spans()[0][0];
  seg("dspan", spans().map(([k, l]) => [k, l]), span, (v) => {
    span = v;
    at = Math.min(at, till());
    draw2();
  });
}
// a value of the setup; out of range it is brought back into it
function put(k, v, i) {
  const least = { cap: 100, start: 0, in: 0, inEvery: 0.5, load: 1, every: 0.5, flight: 0, p: -2, planet: 0 }[k],
    most = { start: D.cap, p: 2, planet: 1, inEvery: D.end, every: D.end, flight: 20 * D.end }[k] ?? 1e6;
  if (!isFinite(v) || least == null) return;
  v = Math.min(most, Math.max(least, v));
  const f = (D.feed || [])[0] || { first: 2, every: 10, amount: 0 };
  if (k == "cap") D = { ...D, cap: v, start: Math.min(v, D.start || 0) };
  else if (k == "start") D = { ...D, start: v };
  else if (k == "in") D = { ...D, feed: v ? [{ ...f, amount: v }] : [] };
  else if (k == "inEvery") D = { ...D, feed: f.amount ? [{ ...f, every: v, first: Math.min(f.first, v) }] : [] };
  else if (D.routes[i]) D = { ...D, routes: D.routes.map((r, j) => (j != i ? r : { ...r, [k]: v, ...(k == "every" ? { first: v } : {}) })) };
}
const change = (e) => {
  const { k, i } = e.target.dataset;
  if (!k || e.target.value === "") return;
  put(k, +e.target.value, +i);
  show2();
};
E("dset").onchange = change;
E("drt").onchange = change;
const take = (i) => {
  which = i;
  D = SHARED[i][1];
  at = 0;
  span = "two";
};
E("dex").onchange = (e) => {
  take(+e.target.value);
  show2();
};
// ---- every example at once
const ROWS = SHARED.map(([, s]) => ["none", "kept", "turns"].map((rule) => tally(s, rule)));
function table2() {
  const cell = (s, i, k) => `<td>${s.routes.map((r, j) => `${ROWS[i][k].all[j].left == ROWS[i][0].all[j].left ? "" : "<b>"}${nf(ROWS[i][k].all[j].left)}${ROWS[i][k].all[j].left == ROWS[i][0].all[j].left ? "" : "</b>"}`).join(" / ")}</td>`;
  E("dtab").innerHTML =
    "<thead><tr><th>Depot</th><th>Flights of</th><th>Who comes first</th><th>A load always kept</th><th>The rule</th><th>Longest wait for the first one, by the rule</th></tr></thead><tbody>" +
    SHARED.map(
      ([name, s], i) =>
        `<tr${i == which && D == s ? ' class="on"' : ""}><td><button type="button" class="ln" data-i="${i}">${name}</button></td><td>${s.routes.map((r) => r.name).join(" / ")}</td>${cell(s, i, 0)}${cell(s, i, 1)}${cell(s, i, 2)}<td>${days(Math.round(ROWS[i][2].stop))}</td></tr>`,
    ).join("") +
    "</tbody>";
}
E("dtab").onclick = (e) => {
  const b = e.target.closest("button");
  if (!b) return;
  take(+b.dataset.i);
  show2();
  E("dstage").scrollIntoView({ behavior: matchMedia("(prefers-reduced-motion:reduce)").matches ? "auto" : "smooth" });
};
// ---- the whole tab
function draw2() {
  WIDE = Math.max(340, Math.min(1160, E("d0").clientWidth || 1160));
  picture(0);
  picture(1);
  moment();
}
function show2() {
  play2();
  const [title, why] = verdict();
  E("dttl").textContent = title;
  E("dwhy").textContent = why;
  choices2();
  at = Math.min(at, till());
  draw2();
  table2();
  if (toLink.on) toLink();
}
addEventListener("resize", () => E("vD").hidden || draw2());
// ---- the address: #depot&ex=2&tank=6000,0&in=500,3&r0=0,300,1,0.2&r1=1,2000,400,300. Only what differs from the example is written.
function link2() {
  const was = SHARED[which][1],
    store = (s) => `&tank=${s.cap},${s.start || 0}`,
    feed = (s) => ((f) => `&in=${f ? f.amount : 0},${f ? f.every : 10}`)((s.feed || [])[0]),
    route = (s, i) => ((r) => `&r${i}=${r.p},${r.load},${r.every},${r.flight}${!r.planet == !SHARED[which][1].routes[i].planet ? "" : "," + (r.planet ? 1 : 0)}`)(s.routes[i]),
    ifNew = (f, ...a) => (f(D, ...a) == f(was, ...a) ? "" : f(D, ...a));
  return (which ? `&ex=${which + 1}` : "") + ifNew(store) + ifNew(feed) + D.routes.map((r, i) => ifNew(route, i)).join("");
}
function read2(h) {
  const got = (k) => ((m) => m && m[1].split(",").map(Number))(new RegExp(`&${k}=(-?[\\d.,-]+)`).exec(h)),
    ex = got("ex");
  take(ex && SHARED[ex[0] - 1] ? ex[0] - 1 : 0);
  const all = (k, names, i) => (got(k) || []).forEach((v, j) => names[j] && put(names[j], v, i));
  all("tank", ["cap", "start"]);
  all("in", ["in", "inEvery"]);
  D.routes.forEach((r, i) => all("r" + i, ["p", "load", "every", "flight", "planet"], i));
}
return { show: show2, link: link2, read: read2 };
