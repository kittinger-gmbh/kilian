import { defineConfig } from "@playwright/test";

// The package is an ES module, so __dirname is not defined: the fixture path is resolved against import.meta.url.
// Chromium's fake camera plays this clip (EAN-13 4006381333931) as the video capture device (feature 006, US7).
const cameraClip = decodeURIComponent(
  new URL("tests/e2e/fixtures/ean13.y4m", import.meta.url).pathname,
);

// Only the camera specs use the fake camera; every other spec runs in the phone and desktop projects as before.
const cameraSpecs = /inventory-us7-camera\.spec\.ts$/;

export default defineConfig({
  testDir: "tests/e2e",
  use: { baseURL: "http://localhost:8080" },
  projects: [
    {
      name: "phone",
      use: { viewport: { width: 360, height: 740 } },
      testIgnore: cameraSpecs,
    },
    {
      name: "desktop",
      use: { viewport: { width: 1280, height: 800 } },
      testIgnore: cameraSpecs,
    },
    {
      name: "camera",
      testMatch: cameraSpecs,
      use: {
        viewport: { width: 360, height: 740 },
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
