// Numbers in words: distances, times and lists, as the page writes them everywhere.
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
