// The table "Every pair of bodies" of the page: works it out by the rules for whole routes and writes it into src/pairs.json. Run it after a
// change of the rules (about a minute):
//   node check/pairs.js            write all planet systems, both halves
//   node check/pairs.js jnsq       write only this one again
//   node check/pairs.js --check 5  only compare every 5th pair of the file with the rules
// The two halves come from different rules: "ideal" from src/route.js, "today" from src/today.js.
const fs = require("fs"),
  path = require("path"),
  FILE = path.join(__dirname, "..", "src", "pairs.json");
require("./rules.js")();
const HALF = { ideal: runsNew, today: runsOld },
  sec = (v) => (v == null ? null : Math.round(v));
if (process.argv[2] == "--check") {
  const all = JSON.parse(fs.readFileSync(FILE, "utf8")),
    step = +process.argv[3] || 1;
  let n = 0,
    bad = 0;
  for (const s in SYSTEMS) {
    useSystem(s);
    for (const half in HALF)
      for (let k = 0; k < NAMES.length ** 2; k += step) {
        const i = Math.floor(k / NAMES.length),
          j = k % NAMES.length,
          was = all[s][half][i][j],
          is = sec(pairTime(NAMES[i], NAMES[j], HALF[half]));
        n++;
        if (was === is || (was && is && Math.abs(was - is) < 2 + 1e-6 * is)) continue;
        bad++;
        console.log(`BAD ${s}, ${half}, ${NAMES[i]} to ${NAMES[j]}: file ${was}, rules ${is}. Run node check/pairs.js`);
      }
  }
  console.log("pairs", n, "bad", bad);
  process.exit(bad ? 1 : 0);
}
const only = process.argv[2],
  out = only ? JSON.parse(fs.readFileSync(FILE, "utf8")) : {};
for (const s of only ? [only] : Object.keys(SYSTEMS)) {
  useSystem(s);
  out[s] = Object.fromEntries(Object.entries(HALF).map(([half, runs]) => [half, NAMES.map((a) => NAMES.map((b) => sec(pairTime(a, b, runs))))]));
}
fs.writeFileSync(FILE, JSON.stringify(out) + "\n");
console.log("wrote src/pairs.json");
