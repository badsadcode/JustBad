// Adrian Vale, the hero (M2, D39): BadCharacters seed 221 in the "explorer" look, PS1 style (Tom's pick from the Lineup
// Lab, 2026-12-01), a sun-tanned skin (he was born in Vardessa; the roll came out pale). Run by make_adrian.py inside a
// work copy of BadCharacters (refs/ stays read-only). Change the style here to re-dress him: every style shares the
// same 25-bone skeleton and the same clips, so nothing in the game depends on it.
import { mkdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { generateCharacter } from '../../src/core/character';
import { randomRecipe, StyleId } from '../../src/core/recipe';
import { exportGlb } from '../../src/export/gltf';

const STYLE: StyleId = 'ps1';
const SEED = 221, THEME = 'explorer', SKIN = '#b57b55';

const dir = process.argv[2] ?? 'out/adrian';
mkdirSync(dir, { recursive: true });
const rc = randomRecipe(SEED, STYLE, THEME);
rc.name = 'Adrian Vale';
rc.body.skin = SKIN;
const ch = generateCharacter(rc);
const glb = exportGlb(ch);
writeFileSync(join(dir, 'adrian.glb'), glb);
writeFileSync(join(dir, 'adrian.badchar.json'), JSON.stringify(rc, null, 2) + '\n');
console.log(`adrian.glb ${(glb.length / 1024).toFixed(0)} KB, ${ch.stats.triangles} tris, ${ch.stats.bones} bones, ${STYLE}`);
