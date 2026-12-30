// Copies the shared color styles of OpenCities into the package. Run it again after a style changes there:
// node --experimental-strip-types Tools~/styles.mjs ../opencities
import { writeFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { pathToFileURL } from "node:url";

const repo = process.argv[2];
if (!repo) throw new Error("Give the folder of the OpenCities repository.");
const engine = resolve(repo, "packages/opencities/src/engine");
const { STYLES } = await import(pathToFileURL(join(engine, "styles.ts")));
const KEEP = ["walls", "roofs", "ground", "road", "green", "tiles", "clay", "glass", "conifers"];
const out = Object.fromEntries(Object.entries(STYLES).map(([id, look]) => [id, Object.fromEntries(KEEP.flatMap((k) => (look[k] === undefined ? [] : [[k, look[k]]])))]));
writeFileSync(new URL("../Runtime/Resources/OpenCities/styles.json", import.meta.url), `${JSON.stringify(out, null, 1)}\n`);
console.log(`${Object.keys(out).length} styles`);
