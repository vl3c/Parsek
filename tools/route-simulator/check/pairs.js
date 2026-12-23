// Works out the table "Every pair of bodies" and writes src/pairs.json (about a minute). Run it after a change to model.js.
const fs = require("fs"),
  path = require("path");
const at = (f) => path.join(__dirname, "..", "src", f);
eval(
  fs
    .readFileSync(at("model.js"), "utf8")
    .replace(/^const /gm, "var ")
    .replace(/^let /gm, "var "),
);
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
fs.writeFileSync(at("pairs.json"), JSON.stringify({ g: circling, e: exactWindow }) + "\n");
