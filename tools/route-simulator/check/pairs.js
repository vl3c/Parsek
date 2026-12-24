// Works out the table "Every pair of bodies" for one planet system and writes it into src/pairs.json. Run it for both after a
// change to model.js:
//   node check/pairs.js [stock|opm]
const fs = require("fs"),
  path = require("path"),
  FILE = path.join(__dirname, "..", "src", "pairs.json"),
  all = JSON.parse(fs.readFileSync(FILE, "utf8"));
eval(require("./rules.js")("model.js"));
useSystem(process.argv[2] || "stock");
const circling = [],
  exactWindow = [];
for (const a of NAMES) {
  const row = [],
    exactRow = [];
  for (const b of NAMES) {
    const pair = make(a, O[a].lo, b, a == b ? O[b].mid : O[b].lo);
    row.push(Math.round(mean(pair, gen, 10)));
    const e = mean(pair, pair.kind == "same" ? exact : (c, d, p) => crossExact(c, d, p, 3000), 12);
    exactRow.push(e == Infinity ? null : Math.round(e));
  }
  circling.push(row);
  exactWindow.push(exactRow);
}
all[SYS] = { g: circling, e: exactWindow };
fs.writeFileSync(FILE, JSON.stringify(all) + "\n");
