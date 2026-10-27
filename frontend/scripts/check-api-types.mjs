// Fails when src/api/schema.d.ts is not what openapi-typescript generates from the committed openapi.json.
import { execFileSync } from "node:child_process";
import { mkdtempSync, readFileSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

const spec = "../backend/src/Kilian.Api/openapi.json";
const committed = "src/api/schema.d.ts";
const dir = mkdtempSync(join(tmpdir(), "api-check-"));
try {
  const fresh = join(dir, "schema.d.ts");
  execFileSync("npx", ["openapi-typescript", spec, "-o", fresh], { stdio: "inherit" });
  if (readFileSync(fresh, "utf8") !== readFileSync(committed, "utf8")) {
    console.error(`${committed} is stale. Run "npm run api:generate" and commit the result.`);
    process.exit(1);
  }
  console.log(`${committed} is up to date.`);
} finally {
  rmSync(dir, { recursive: true, force: true });
}
