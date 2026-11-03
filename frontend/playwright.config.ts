import { defineConfig, type Project } from "@playwright/test";

// The fake label printer is one global state per app instance (`POST /api/test/label-printer`). Tests that switch it
// to offline/paused carry the tag `@printer-state` in their title. The ordinary projects (phone, desktop) skip them and
// stay parallel; the tagged tests run afterwards, one project at a time (each depends on the one before), so no other
// print runs while the printer is not `ok`.
const PRINTER_STATE = /@printer-state/;
const viewports = {
  phone: { width: 360, height: 740 },
  desktop: { width: 1280, height: 800 },
};

const printerStateFiles = ["labels-us1-details", "labels-us3-delivery"];
const printerStateProjects: Project[] = [];
let previous = ["phone", "desktop"];
for (const [device, viewport] of Object.entries(viewports)) {
  for (const file of printerStateFiles) {
    const name = `${device}-printer-state-${file}`;
    printerStateProjects.push({
      name,
      testMatch: `**/${file}.spec.ts`,
      grep: PRINTER_STATE,
      dependencies: previous,
      use: { viewport },
    });
    previous = [name];
  }
}

export default defineConfig({
  testDir: "tests/e2e",
  use: { baseURL: "http://localhost:8080" },
  projects: [
    { name: "phone", grepInvert: PRINTER_STATE, use: { viewport: viewports.phone } },
    { name: "desktop", grepInvert: PRINTER_STATE, use: { viewport: viewports.desktop } },
    ...printerStateProjects,
  ],
});
