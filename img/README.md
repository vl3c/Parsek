# Parsek logo and banner

All drawings are SVG; the PNG files are renders of them (headless Chromium) on a white background.

| File | What it is |
|---|---|
| `parsek logo - square painted.svg` | The painted square logo. The toolbar icon in the game is made from this one. |
| `parsek logo - 32.png`, `- 64.png` | The toolbar textures (`scripts/release.py` and the harness provisioner copy them): the painted square logo rendered at 2048 px and scaled down (Lanczos), which keeps more of it than a direct render that small. |
| `parsek logo - 730.png` | The painted square logo, large. |
| `parsek logo - square.svg` | The basic square logo, flat colours. The source the painted one was made from. |
| `parsek logo - wide.svg`, `.png` | The basic wide logo. |
| `parsek logo - wide painted.svg`, `.png` | The painted wide logo. |
| `parsek banner.svg`, `.png`, `- 2x.png` | The banner: painted wide logo, name and feature words (1600 x 420, and twice that). The repo README shows the `- 2x.png`. |
| `parsek banner - basic.svg`, `.png` | The same banner with the basic wide logo. |
| `ksp-parsek-stylized.jpg` | The earlier README header picture, kept so that links to it from outside keep working. |

Colours: red `#E82121`, blue `#1877F2`, black `#020202`.

The painted drawings use SVG filters (blur, noise), so a viewer other than a browser can draw them a little
differently: use the PNG where that matters.

The banner's text is stored as outlines, so no font is needed to show it. The name is set in Gruppo and the
feature words in Jura Medium, both under the SIL Open Font License 1.1.
