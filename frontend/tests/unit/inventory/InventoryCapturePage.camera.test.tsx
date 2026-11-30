// Red until T081 (feature 007, US7; specs/007-inventur/spec.md "Camera scanner", contracts/ui-routes.md "Camera
// scanner", research R17). Contract for the implementation, as these tests define it:
//   - The capture page renders CameraScanButton (frontend/src/components/camera/CameraScanButton.tsx) right of the EAN
//     field, with mode "continuous" in Automatikmodus and mode "session" in manual mode, and passes a sessionRef.
//   - The button's onCode(digits) runs the same handler as typing the digits and pressing Enter in the field.
//   - Automatikmodus: the camera stays open; the StatusBar (role "status" / "alert") stays rendered above it.
//   - Manual mode: a code closes the camera (onClose("code")) and opens the count dialog; "Speichern" saves and calls
//     sessionRef.current.resume() so the camera opens again; "Abbrechen" or Escape leaves the camera closed and
//     returns the focus to the EAN field. A camera closed by hand ends the session: a later save does not reopen it.
//   - The camera module is replaced here by a stub with the same props. The stub's dialog has the role "dialog" named
//     "Kamera-Scanner" and carries data-mode; its button "Code 4006381333931 erkennen" delivers a code, and
//     "Kamera schließen" closes it by hand. Real camera behaviour is covered by CameraScanDialog.test.tsx.

import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { MemoryRouter, Route, Routes } from "react-router";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { InventoryCapturePage } from "../../../src/sections/inventory/InventoryCapturePage";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";

const EAN = "4006381333931";
const RUN = "7d1f0c9e-3b2a-4c5d-8e9f-0a1b2c3d4e5f";
const UNKNOWN_EAN = "4000000000006";
const ARTICLE_ID = "0195f6a0-0000-7000-8000-0000000000c1";

vi.mock("../../../src/sections/inventory/feedbackTones", () => ({
  playSuccess: vi.fn(),
  playError: vi.fn(),
}));

// The stub of the camera button: same props, a visible stand-in for the full-screen dialog.
vi.mock("../../../src/components/camera/CameraScanButton", async () => {
  const { useImperativeHandle, useState } = await import("react");
  const EAN_STUB = "4006381333931";
  return {
    CameraScanButton: function CameraScanButtonStub(props: {
      mode: "once" | "continuous" | "session";
      onCode: (digits: string) => void | boolean | Promise<boolean | void>;
      onClose?: (reason?: "code" | "user") => void;
      sessionRef?: { current: { resume(): void } | null };
    }) {
      const [open, setOpen] = useState(false);
      const [flash, setFlash] = useState<string | undefined>(undefined);
      const send = (digits: string) => {
        const result = props.onCode(digits);
        if (result instanceof Promise) {
          setFlash("pending");
          void result.then((found) => setFlash(found === false ? "error" : "ok"));
        }
      };
      useImperativeHandle(props.sessionRef, () => ({ resume: () => setOpen(true) }), []);
      if (!open) {
        return (
          <button type="button" onClick={() => setOpen(true)}>
            Mit Kamera scannen
          </button>
        );
      }
      return (
        <div role="dialog" aria-label="Kamera-Scanner" data-mode={props.mode} data-flash={flash}>
          <button
            type="button"
            onClick={() => {
              send(EAN_STUB);
              if (props.mode !== "continuous") {
                setOpen(false);
                props.onClose?.("code");
              }
            }}
          >
            Code 4006381333931 erkennen
          </button>
          <button type="button" onClick={() => send("4000000000006")}>
            Code 4000000000006 erkennen
          </button>
          <button
            type="button"
            onClick={() => {
              setOpen(false);
              props.onClose?.("user");
            }}
          >
            Kamera schließen
          </button>
        </div>
      );
    },
  };
});

const account = { homeAccountId: "h", localAccountId: "l", name: "Ben Nutzer" } as AccountInfo;
const counterUser: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000002",
  displayName: "Ben Nutzer",
  role: "User",
  permissions: ["sections.inventory.view", "inventory.view", "inventory.count"],
};
const auth = {
  client: {
    acquireTokenSilent: () => Promise.resolve({ accessToken: "tok" }),
    loginRedirect: () => Promise.resolve(),
  } as unknown as AuthClient,
  account,
  scopes: [],
  onSessionExpired: () => {},
};

const stamp = { at: "2026-11-07T09:00:00Z", by: "Ben Nutzer" };

const run = {
  id: RUN,
  location: { id: "s1", name: "Laden", isActive: true },
  inventoryDate: "2026-12-31",
  status: "open",
  articleCount: 0,
  inventoryValue: 0,
  etag: '"r-open-v1"',
  stichzeitpunkt: "2026-12-31T23:59:59.9999999+01:00",
  cutoffPassed: false,
  closableFrom: "2027-01-01",
  hasEntries: false,
  movement: null,
  created: stamp,
  lastChanged: stamp,
  booked: null,
};

const kaffee = {
  id: ARTICLE_ID,
  name: "Kaffeebohnen",
  manufacturerNumber: "HK-7",
  vendor: { id: "vendor-1", name: "Dekowelt", calculationFactor: 2.5 },
  categoryDisplayName: "Weihnachten | Kerzen",
  buyingPrice: 3.98,
  sellingPrice: 10,
  valuation: null,
  defaultValuation: 3.98,
  valueBasis: "buyingPrice",
  isActive: true,
  etag: '"a1"',
};

/** A saved entry as the scan and the entry save answer it. */
function savedEntry(id: string, quantity: number) {
  return {
    id,
    article: { id: ARTICLE_ID, name: "Kaffeebohnen", isActive: true, eans: [] },
    vendor: { id: "vendor-1", name: "Dekowelt" },
    buyingPrice: 3.98,
    valuation: 3.98,
    isValuationAdjusted: false,
    quantity,
    created: stamp,
    lastChanged: stamp,
    etag: `"e-${id}"`,
    revaluedCount: 0,
  };
}

function json(status: number, body: unknown, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });
}

const fetchMock = vi.fn();
let scans: string[] = [];

/** Fake server: the run, an empty entry list, the EAN lookup, scans and saved entries. */
function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const parsed = new URL(url, "http://localhost");
    const path = parsed.pathname;
    if (path === `/api/inventory-runs/${RUN}` && method === "GET") {
      return Promise.resolve(json(200, run, { ETag: run.etag }));
    }
    if (path === `/api/inventory-runs/${RUN}/entries` && method === "GET") {
      return Promise.resolve(
        json(200, { items: [], page: 1, pageSize: 25, pageCount: 1, matchCount: 0 }),
      );
    }
    if (path === `/api/inventory-runs/${RUN}/lookup` && method === "GET") {
      if (parsed.searchParams.get("ean") === EAN) {
        return Promise.resolve(json(200, kaffee, { ETag: kaffee.etag }));
      }
      return Promise.resolve(json(422, { status: 422, code: "noArticle", ean: "", traceId: "t" }));
    }
    if (path === `/api/inventory-runs/${RUN}/scans` && method === "POST") {
      const body = JSON.parse(init!.body as string) as { entryId: string; ean: string };
      scans.push(body.ean);
      if (body.ean === UNKNOWN_EAN) {
        return Promise.resolve(
          json(422, { status: 422, code: "noArticle", ean: "", traceId: "t" }),
        );
      }
      return Promise.resolve(json(201, savedEntry(body.entryId, 1)));
    }
    if (path === `/api/inventory-runs/${RUN}/entries` && method === "POST") {
      const body = JSON.parse(init!.body as string) as { id: string; quantity: number };
      return Promise.resolve(
        json(201, savedEntry(body.id, body.quantity), { ETag: `"e-${body.id}"` }),
      );
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

function renderPage() {
  return render(
    <AuthContext.Provider value={auth}>
      <SessionContext.Provider value={{ user: counterUser, reload: async () => {} }}>
        <MemoryRouter initialEntries={[`/inventur/${RUN}`]}>
          <Routes>
            <Route path="/inventur/:id" element={<InventoryCapturePage />} />
          </Routes>
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

const field = () =>
  screen.getByRole<HTMLInputElement>("textbox", { name: "EAN scannen oder eingeben" });
const autoCheckbox = () => screen.getByRole("checkbox", { name: "Automatikmodus" });
const cameraButton = () => screen.getByRole("button", { name: "Mit Kamera scannen" });
const cameraDialog = () => screen.queryByRole("dialog", { name: "Kamera-Scanner" });

beforeEach(() => {
  setViewport(false);
  document.body.innerHTML = "";
  window.localStorage.clear();
  scans = [];
  vi.clearAllMocks();
  vi.stubGlobal("fetch", fetchMock);
  serve();
});

afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  window.localStorage.clear();
});

describe("InventoryCapturePage: camera (US7)", () => {
  it("Automatikmodus: a camera code runs the scan queue and the camera stays open with the status message", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });
    await user.click(autoCheckbox());

    await user.click(cameraButton());
    expect(cameraDialog()?.getAttribute("data-mode")).toBe("continuous");
    await user.click(screen.getByRole("button", { name: "Code 4006381333931 erkennen" }));

    await waitFor(() => expect(scans).toEqual([EAN]));
    expect(await screen.findByText("„Kaffeebohnen“ +1")).toBeTruthy();
    expect(screen.getByRole("status").textContent).toContain("„Kaffeebohnen“ +1");
    // The status message is visible while the camera is open: the dialog is still there.
    expect(cameraDialog()).not.toBeNull();
    expect(field().value).toBe("");
  });

  it("Automatikmodus: the frame is neutral while the scan is queued, green for a found article, red for an unknown one", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });
    await user.click(autoCheckbox());
    await user.click(cameraButton());

    await user.click(screen.getByRole("button", { name: "Code 4006381333931 erkennen" }));
    await waitFor(() => expect(cameraDialog()?.getAttribute("data-flash")).toBe("ok"));

    await user.click(screen.getByRole("button", { name: "Code 4000000000006 erkennen" }));
    await waitFor(() => expect(cameraDialog()?.getAttribute("data-flash")).toBe("error"));
    expect(
      (await screen.findAllByText(/Kein Artikel mit der EAN 4000000000006/)).length,
    ).toBeGreaterThan(0);
  });

  it("manual mode: a camera code closes the camera and opens the count dialog", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });
    expect((autoCheckbox() as HTMLInputElement).checked).toBe(false);

    await user.click(cameraButton());
    expect(cameraDialog()?.getAttribute("data-mode")).toBe("session");
    await user.click(screen.getByRole("button", { name: "Code 4006381333931 erkennen" }));

    expect(await screen.findByRole("heading", { level: 2, name: "Kaffeebohnen" })).toBeTruthy();
    expect(cameraDialog()).toBeNull();
  });

  it("manual mode: saving the count opens the camera again for the next article", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });
    await user.click(cameraButton());
    await user.click(screen.getByRole("button", { name: "Code 4006381333931 erkennen" }));
    await screen.findByRole("heading", { level: 2, name: "Kaffeebohnen" });

    await user.type(screen.getByRole("textbox", { name: "Anzahl" }), "3");
    await user.click(screen.getByRole("button", { name: "Speichern" }));

    expect(await screen.findByRole("dialog", { name: "Kamera-Scanner" })).toBeTruthy();
  });

  it("manual mode: cancelling the count dialog keeps the camera closed and focuses the field", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });
    await user.click(cameraButton());
    await user.click(screen.getByRole("button", { name: "Code 4006381333931 erkennen" }));
    await screen.findByRole("heading", { level: 2, name: "Kaffeebohnen" });

    await user.click(screen.getByRole("button", { name: "Abbrechen" }));

    expect(cameraDialog()).toBeNull();
    expect(field()).toBe(document.activeElement);
  });

  it("manual mode: Escape in the count dialog keeps the camera closed", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });
    await user.click(cameraButton());
    await user.click(screen.getByRole("button", { name: "Code 4006381333931 erkennen" }));
    await screen.findByRole("heading", { level: 2, name: "Kaffeebohnen" });

    await user.keyboard("{Escape}");

    expect(screen.queryByRole("heading", { level: 2, name: "Kaffeebohnen" })).toBeNull();
    expect(cameraDialog()).toBeNull();
    expect(field()).toBe(document.activeElement);
  });

  it("manual mode: a camera closed by hand ends the session, so a later save does not reopen it", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });
    await user.click(cameraButton());
    await user.click(screen.getByRole("button", { name: "Kamera schließen" }));

    await user.type(field(), `${EAN}{Enter}`);
    await screen.findByRole("heading", { level: 2, name: "Kaffeebohnen" });
    await user.type(screen.getByRole("textbox", { name: "Anzahl" }), "3");
    await user.click(screen.getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(screen.getByRole("status").textContent).toContain("erfasst"));
    expect(cameraDialog()).toBeNull();
  });

  it("has no accessibility violations with the camera dialog open", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });
    await user.click(cameraButton());
    expect(cameraDialog()).not.toBeNull();

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
