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
  "commission-us1-setup",
  "commission-us2-button",
  "commission-us3-price",
  "commission-us5-clearing",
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

// The retention spec runs the job that sweeps every customer due on the day. It has no dependencies: CI runs it in its own job
// (image-e2e-retention) with its own app instance and one worker, so no other spec of that database runs next to it. Listing
// the project together with the others would make `--shard` put every test of the run into one shard.
const retentionFiles = ["customers-us5-erase"];
const retentionSpecs = new RegExp(`(?:${retentionFiles.join("|")})\\.spec\\.ts$`);

const printerStateFiles = [
  "printers-us2-choose",
  "printers-us3-default",
  "printers-us4-maintain",
  "labels-us1-details",
  "labels-us3-delivery",
  // Feature 012: the outage tests switch the fake fiskaltrust cloud (one state per app instance), the status tests of US2
  // switch it too, and the offline receipt test switches the shared receipt printer.
  "fiscal-us6-outage",
  "fiscal-us2-setup",
  "fiscal-us1-receipt",
  "fiscal-us8-reprint",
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
      // One worker: the job's sweep acts on every customer of the app instance that is due on the fake date.
      fullyParallel: false,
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
