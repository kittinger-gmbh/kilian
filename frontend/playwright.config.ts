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

// Specs that loop over their own viewports (posViewports, or a local map with test.use({ viewport })) in every test. The
// phone project would run each of their cases twice (once at its own 360 px, once at the loop's 360 px), so it skips
// them; the desktop project keeps them, and their loop still covers the phone and tablet sizes there.
const ownViewportFiles = [
  "customers-us1-list",
  "customers-us2-till",
  "customers-us3-levels",
  "customers-us4-sales",
  "customers-us6-label",
  "card-us1-pay",
  "card-us2-abort",
  "card-us3-setup",
  "card-us4-split",
  "card-us5-closing",
  "card-us6-cancel",
  "pos-us1-sell",
  "pos-us2-closing",
  "pos-us3-overview",
  "pos-us4-setup",
  "pos-us5-cash",
  "pos-us6-discount",
  "pos-us7-cancel",
  "printers-us1-setup",
  "printers-us2-choose",
  "printers-us3-default",
  "printers-us4-maintain",
  "printers-us5-status-queue",
];
const ownViewportSpecs = new RegExp(`(?:${ownViewportFiles.join("|")})\\.spec\\.ts$`);

// The retention spec runs the job that sweeps every customer due on the day: it runs in its own project after all other projects,
// so no other spec of the same app instance runs next to it.
const retentionFiles = ["customers-us5-erase"];
const retentionSpecs = new RegExp(`(?:${retentionFiles.join("|")})\\.spec\\.ts$`);

const printerStateFiles = [
  "printers-us2-choose",
  "printers-us3-default",
  "printers-us4-maintain",
  "labels-us1-details",
  "labels-us3-delivery",
];
const printerStateProjects: Project[] = [];
let previous = ["phone", "desktop"];
for (const [device, viewport] of Object.entries(viewports)) {
  for (const file of printerStateFiles) {
    // An own-viewport spec already runs its tagged tests at every viewport in the desktop project: no phone project.
    if (device === "phone" && ownViewportFiles.includes(file)) continue;
    const name = `${device}-printer-state-${file}`;
    printerStateProjects.push({
      name,
      testMatch: `**/${file}.spec.ts`,
      grep: PRINTER_STATE,
      // The tagged tests share one printer state per app instance: they run one at a time, in file order.
      fullyParallel: false,
      dependencies: previous,
      use: { viewport },
    });
    previous = [name];
  }
}

// The package is an ES module, so __dirname is not defined: the fixture path is resolved against import.meta.url.
// Chromium's fake camera plays this clip (EAN-13 4006381333931) as the video capture device (feature 007, US7).
const cameraClip = decodeURIComponent(
  new URL("tests/e2e/fixtures/ean13.y4m", import.meta.url).pathname,
);

// Only the camera specs use the fake camera; every other spec runs in the phone and desktop projects as before.
const cameraSpecs = /inventory-us7-camera\.spec\.ts$/;

export default defineConfig({
  testDir: "tests/e2e",
  // Tests (not files) are the unit of work, so `--shard=N/M` splits the suite evenly. Every test seeds its own data under a
  // unique tag; specs whose tests form a sequence say so with `test.describe.configure({ mode: "serial" })`.
  fullyParallel: true,
  // The list reporter prints every test with its duration on CI too (Playwright's default there is `dot`).
  reporter: "list",
  // A failed test keeps its trace in test-results, which CI uploads, so a flaky failure can be replayed.
  use: { baseURL: "http://localhost:8080", trace: "retain-on-failure" },
  projects: [
    {
      name: "phone",
      grepInvert: PRINTER_STATE,
      testIgnore: [cameraSpecs, ownViewportSpecs, retentionSpecs],
      use: { viewport: viewports.phone },
    },
    {
      name: "desktop",
      grepInvert: PRINTER_STATE,
      testIgnore: [cameraSpecs, retentionSpecs],
      use: { viewport: viewports.desktop },
    },
    {
      name: "retention",
      testMatch: retentionSpecs,
      // One worker, after the other projects of the same run: the job's sweep must not catch another spec's customer.
      fullyParallel: false,
      // Every other project runs first: the sweep acts on every customer of the app instance that is due on the fake date.
      dependencies: [
        "phone",
        "desktop",
        "camera",
        ...printerStateProjects.map((project) => project.name!),
      ],
      use: { viewport: viewports.desktop },
    },
    ...printerStateProjects,
    {
      name: "camera",
      testMatch: cameraSpecs,
      use: {
        viewport: viewports.phone,
        permissions: ["camera"],
        launchOptions: {
          args: [
            "--use-fake-device-for-media-stream",
            // Without this flag headless Chromium rejects getUserMedia with NotSupportedError even with the permission granted.
            "--use-fake-ui-for-media-stream",
            `--use-file-for-fake-video-capture=${cameraClip}`,
          ],
        },
      },
    },
  ],
});
