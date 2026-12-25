# ParsekTestMinorPlanetsTextures

Test-only config the `modded-minor-planets` profile installs beside Minor Planets Expansion
(`repoFolder` in `profiles/modded-minor-planets.toml`). Never part of a Parsek release.

- `BoulderTextures.cfg`: release 1.1.1 names the rock textures of Flake, Havous and Kal without the
  ` [Diffuse]` at the end that the game's own names have, so Kopernicus can't find them. Kopernicus then
  opens a "Missing Textures" window in the middle of the screen at the main menu, and up to release 257
  the window stays open in every later scene. It locks all controls while the mouse pointer is over it,
  so a lane's time warp is refused `warp-locked holders=Kopernicus_MissingTexturesWindow`. The file sets
  the names the mod's authors set themselves after 1.1.1 (their commit 743ae37).

Take the folder out when the pin moves to a release that has the right names. A player with 1.1.1 gets
the window too: its Close button ends it, and only those rocks are affected.
