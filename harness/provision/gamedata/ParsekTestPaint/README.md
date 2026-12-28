# ParsekTestPaint

Test-only texture sets the `modded-paint` profile installs beside Textures Unlimited and ReStock Recolour
(`repoFolder` in `profiles/modded-paint.toml`). Never part of a Parsek release.

ReStock Recolour gives the twelve Making History panels a `TUPartVariant` and names a set on each stock
variant, but copies those sets from two sets that only the TURD pack defines, so without that pack the
panels stay plain. This folder defines the six sets under the same names, with stock pictures and plain
colours: four like the stock variants, two paintable over the whole panel. Lane PP-142 (todo
TEXTURES-UNLIMITED-SUPPORT) flies them, the only parts of the install whose skin follows a stock variant.

It also puts one gold set on two stock fairings (`fairingSize1`, `fairingSize2`) through a `TUPartVariant`
with `stockFairing`, the switch that makes the mod paint fairing panels. Only the TURD pack uses it, and not
with ReStock. Lane PP-157 flies them.
