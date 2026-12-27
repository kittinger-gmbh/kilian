// Red until T029 (feature 012, US4). Contract for the implementation, as these tests define it:
//   - Page: frontend/src/sections/admin/company/CompanyProfilePage.tsx, default export CompanyProfilePage, no props.
//     Route /admin/firmendaten (permission companyProfile.manage). Document title "Firmendaten – KILIAN".
//     Rendered here inside a MemoryRouter and the auth/session contexts, like the vendor page tests.
//   - Fields (labels from de.ts, `company.field.*`): name, street, postalCode, town, country (default "Österreich" when
//     the server has none yet), vatId (hint "z. B. ATU12345678"), phone, email, website, headerText and footerText
//     (textareas with the counter "{count}/200, max. 4 Zeilen").
//     Required: name, street, postalCode, town, country. A required field that is empty on save gets aria-invalid="true"
//     and an error text linked with aria-describedby; the texts start with "Bitte". (de.ts has no `company.error.*`
//     required texts yet; the maintainer adds them with T029.) An invalid UID number shows `company.error.vatId`.
//   - Hook: frontend/src/sections/admin/company/useCompanyProfile.ts, named export useCompanyProfile():
//       { profile: CompanyProfile | null; etag: string | null; loading: boolean;
//         save(input: CompanyProfileInput, options: { firstSave: boolean }): Promise<"saved" | "conflict">;
//         reload(): Promise<void>; previewPng(input: CompanyProfileInput): Promise<Blob> }
//     GET /api/company-profile (ETag, no ETag before the first save); PUT /api/company-profile with If-None-Match: *
//     on the first save and If-Match on later saves; 412 -> `company.conflict` and a reload.
//   - Preview: frontend/src/sections/admin/company/ReceiptPreview.tsx, named export ReceiptPreview, props
//       { input: CompanyProfileInput; previewPng(input): Promise<Blob> }. It calls previewPng 500 ms after the last
//     change (debounce, never per keystroke), shows the PNG as an <img alt="Vorschau des Belegs"> through
//     URL.createObjectURL and is sticky from 1024 px.
//   - Logo: frontend/src/sections/admin/company/LogoDialog.tsx, named export LogoDialog, props
//       { open: boolean; onClose(): void; onApply(logo: { pbm: Uint8Array; width: number; height: number }): void }
//     A dialog titled "Logo hochladen" with the file input "Bilddatei (PNG, JPEG oder SVG, höchstens 2 MB)", the slider
//     "Helligkeitsschwelle", the switch "Raster (für Fotos)" and "Übernehmen". Wrong type -> `company.logo.error.type`;
//     larger than 2 MB -> `company.logo.error.tooLarge`. "Übernehmen" calls onApply with the logoToPbm result.
//     The page opens it with the button "Logo hochladen …"; "Übernehmen" in the page sets the logo that the next save
//     sends as base64 PBM (`logo`).
//   - logoToPbm is mocked here (no canvas in jsdom); see logoToPbm.test.ts for its own contract.
//   - Save: "Speichern" sends the whole form; success shows `company.saved` in the status bar.
//
// The GET profile of a new company is empty: every field "" and complete false.

import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { MemoryRouter } from "react-router";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { t } from "../../../src/i18n/de";
import CompanyProfilePage from "../../../src/sections/admin/company/CompanyProfilePage";
import { SessionContext } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { admin, json } from "../detailsTestUtils";

const logo = vi.hoisted(() => ({
  // P4 bytes of a 3 × 2 image, as logoToPbm returns them for the chosen file.
  pbm: new Uint8Array([0x50, 0x34, 0x0a, 0x33, 0x20, 0x32, 0x0a, 0xa0, 0x40]),
}));

vi.mock("../../../src/sections/admin/company/logoToPbm", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../../../src/sections/admin/company/logoToPbm")>()),
  fileToSource: vi.fn(async () => ({})),
  logoToPbm: vi.fn(async () => ({ width: 3, height: 2, pbm: logo.pbm })),
}));

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;

const complete = {
  name: "Muster GmbH",
  street: "Hauptplatz 1",
  postalCode: "4020",
  town: "Linz",
  country: "Österreich",
  vatId: "ATU12345678",
  phone: null,
  email: null,
  website: null,
  headerText: null,
  footerText: null,
  complete: true,
  logoWidth: null,
  logoHeight: null,
  lastChanged: { at: "2026-03-02T10:00:00", by: "Erika Muster" },
};

const incomplete = { ...complete, name: "", street: "", complete: false };

const empty = {
  name: "",
  street: "",
  postalCode: "",
  town: "",
  country: "",
  vatId: null,
  phone: null,
  email: null,
  website: null,
  headerText: null,
  footerText: null,
  complete: false,
  logoWidth: null,
  logoHeight: null,
  lastChanged: null,
};

const png = () =>
  new Response(new Uint8Array([0x89, 0x50, 0x4e, 0x47]), {
    status: 200,
    headers: { "Content-Type": "image/png" },
  });

const fetchMock = vi.fn();
type Handler = (method: string, path: string, init?: RequestInit) => Response | Promise<Response>;
let handler: Handler = () => new Response(null, { status: 500 });

function serve(next: Handler) {
  handler = next;
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input), "http://localhost");
    return Promise.resolve(handler(init?.method ?? "GET", url.pathname, init));
  });
}

const callsTo = (method: string) =>
  fetchMock.mock.calls.filter(([, init]) => init?.method === method);
const firstInit = (method: string): RequestInit | undefined => callsTo(method)[0]?.[1];
const previewCalls = () =>
  fetchMock.mock.calls.filter(([input]) => String(input).includes("/receipt-preview"));

/** Reads a request header from a plain object or a Headers instance. */
function requestHeader(init: RequestInit | undefined, name: string): string | null {
  const headers = init?.headers;
  if (!headers) return null;
  if (headers instanceof Headers) return headers.get(name);
  const record = headers as Record<string, string>;
  return record[name] ?? record[name.toLowerCase()] ?? null;
}

const bodyOf = (init: RequestInit | undefined) =>
  JSON.parse(String(init?.body)) as Record<string, unknown>;

function renderPage() {
  const client = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    logoutRedirect: vi.fn(),
  } as unknown as AuthClient;
  render(
    <MemoryRouter>
      <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
        <SessionContext.Provider value={{ user: admin, reload: async () => {} }}>
          <CompanyProfilePage />
        </SessionContext.Provider>
      </AuthContext.Provider>
    </MemoryRouter>,
  );
}

/** Default server: a complete company, the preview renders a PNG, the save echoes the data with a new ETag. */
function serveDefault(profile: unknown = complete, etag = '"3"') {
  serve((method, path) => {
    if (method === "GET" && path === "/api/company-profile")
      return json(200, profile, etag ? { ETag: etag } : {});
    if (method === "POST" && path === "/api/company-profile/receipt-preview") return png();
    if (method === "PUT" && path === "/api/company-profile")
      return json(200, complete, { ETag: '"4"' });
    return new Response(null, { status: 404 });
  });
}

const field = (label: string) => screen.getByLabelText(new RegExp(`^${label}`));

describe("Firmendaten (admin)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
    // jsdom has no object URLs; the preview and the logo use them.
    URL.createObjectURL = vi.fn(() => "blob:preview");
    URL.revokeObjectURL = vi.fn();
    serveDefault();
  });

  afterEach(() => {
    vi.useRealTimers();
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the title, the fields and Österreich as the default country of a new company", async () => {
    serveDefault(empty, "");
    renderPage();

    expect(await screen.findByRole("heading", { level: 1, name: t("company.title") })).toBeTruthy();
    expect(document.title).toBe(t("company.pageTitle"));
    expect((field(t("company.field.country")) as HTMLInputElement).value).toBe("Österreich");
    expect(screen.getByLabelText(new RegExp(`^${t("company.field.vatId")}`))).toBeTruthy();
    expect(screen.getByRole("button", { name: t("company.save") })).toBeTruthy();
  });

  it("shows a validation message for each empty required field and does not save", async () => {
    serveDefault(empty, "");
    renderPage();
    await screen.findByRole("heading", { level: 1, name: t("company.title") });

    await userEvent.click(screen.getByRole("button", { name: t("company.save") }));

    for (const label of [
      t("company.field.name"),
      t("company.field.street"),
      t("company.field.postalCode"),
      t("company.field.city"),
    ]) {
      const input = field(label);
      expect(input.getAttribute("aria-invalid")).toBe("true");
      const message = document.getElementById(
        // The error follows the hint, when the field has one.
        input.getAttribute("aria-describedby")?.split(" ").at(-1) ?? "",
      );
      expect(message?.textContent ?? "").toMatch(/^Bitte /);
    }
    expect(callsTo("PUT")).toHaveLength(0);
  });

  it("shows the UID error for a malformed UID number", async () => {
    renderPage();
    await screen.findByDisplayValue("Muster GmbH");

    await userEvent.clear(field(t("company.field.vatId")));
    await userEvent.type(field(t("company.field.vatId")), "ABC123");
    await userEvent.click(screen.getByRole("button", { name: t("company.save") }));

    expect(await screen.findByText(t("company.error.vatId"))).toBeTruthy();
    expect(callsTo("PUT")).toHaveLength(0);
  });

  it("saves a company name of two lines and refuses a third line", async () => {
    renderPage();
    await screen.findByDisplayValue("Muster GmbH");
    const user = userEvent.setup();
    const name = field(t("company.field.name"));

    await user.type(name, "{Enter}Zweite Zeile{Enter}Dritte Zeile");
    await user.click(screen.getByRole("button", { name: t("company.save") }));

    expect(await screen.findByText(t("company.error.tooManyLines", { max: 2 }))).toBeTruthy();
    expect(callsTo("PUT")).toHaveLength(0);

    await user.clear(name);
    await user.type(name, "Muster GmbH{Enter}Zweite Zeile");
    await user.click(screen.getByRole("button", { name: t("company.save") }));

    expect(await screen.findByText(t("company.saved"))).toBeTruthy();
    expect(bodyOf(firstInit("PUT"))).toMatchObject({ name: "Muster GmbH\nZweite Zeile" });
  });

  it("shows the incomplete banner while the name or the address is missing", async () => {
    serveDefault(incomplete, '"2"');
    renderPage();

    expect(await screen.findByText(t("company.incompleteBanner"))).toBeTruthy();
  });

  it("hides the incomplete banner for complete company data", async () => {
    renderPage();
    await screen.findByDisplayValue("Muster GmbH");

    expect(screen.queryByText(t("company.incompleteBanner"))).toBeNull();
  });

  it("counts the characters of the header text against 200", async () => {
    renderPage();
    await screen.findByDisplayValue("Muster GmbH");

    await userEvent.type(field(t("company.field.header")), "Hallo");

    expect(screen.getByText(t("company.field.textCounter", { count: 5 }))).toBeTruthy();
  });

  it("requests the receipt preview 500 ms after the last change, not per keystroke", async () => {
    renderPage();
    await screen.findByDisplayValue("Muster GmbH");
    // Let any preview of the loaded data settle before the timers are faked.
    await new Promise((resolve) => setTimeout(resolve, 600));
    fetchMock.mockClear();
    serveDefault();

    // Plain fake timers keep the clock still between the keystrokes and the checks, so the 500 ms are exact.
    // user-event is not used here: its waits and the Testing Library drain never resolve under fake timers.
    vi.useFakeTimers();
    const name = field(t("company.field.name"));
    for (const value of ["", "A", "AB", "ABC"]) {
      fireEvent.change(name, { target: { value } });
    }

    await vi.advanceTimersByTimeAsync(499);
    expect(previewCalls()).toHaveLength(0);

    await vi.advanceTimersByTimeAsync(1);
    // The request leaves after the token is read: let the pending promises run, then there must be exactly one.
    for (let i = 0; i < 10; i += 1) await vi.advanceTimersByTimeAsync(0);
    expect(previewCalls()).toHaveLength(1);
    expect(bodyOf(previewCalls()[0]?.[1])).toMatchObject({ name: "ABC" });

    vi.useRealTimers();
    expect(await screen.findByAltText(t("company.preview.alt"))).toBeTruthy();
  });

  it("refuses a logo file of the wrong type and one above 2 MB", async () => {
    renderPage();
    await screen.findByDisplayValue("Muster GmbH");
    const user = userEvent.setup({ applyAccept: false });

    await user.click(screen.getByRole("button", { name: t("company.logo.upload") }));
    const dialog = await screen.findByRole("dialog", { name: t("company.logo.dialog.title") });
    const input = within(dialog).getByLabelText(t("company.logo.file"));

    await user.upload(input, new File(["hallo"], "notizen.txt", { type: "text/plain" }));
    expect(await within(dialog).findByText(t("company.logo.error.type"))).toBeTruthy();

    await user.upload(
      input,
      new File([new Uint8Array(2 * 1024 * 1024 + 1)], "gross.png", { type: "image/png" }),
    );
    expect(await within(dialog).findByText(t("company.logo.error.tooLarge"))).toBeTruthy();
  });

  it("applies the converted logo with Übernehmen and sends it with the next save", async () => {
    renderPage();
    await screen.findByDisplayValue("Muster GmbH");
    const user = userEvent.setup({ applyAccept: false });

    await user.click(screen.getByRole("button", { name: t("company.logo.upload") }));
    const dialog = await screen.findByRole("dialog", { name: t("company.logo.dialog.title") });
    const input = within(dialog).getByLabelText(t("company.logo.file"));
    await user.upload(
      input,
      new File([new Uint8Array([0x89, 0x50, 0x4e, 0x47])], "logo.png", { type: "image/png" }),
    );
    await user.click(within(dialog).getByRole("button", { name: t("company.logo.apply") }));

    await waitFor(() =>
      expect(screen.queryByRole("dialog", { name: t("company.logo.dialog.title") })).toBeNull(),
    );
    expect(await screen.findByRole("button", { name: t("company.logo.remove") })).toBeTruthy();

    await user.click(screen.getByRole("button", { name: t("company.save") }));

    await waitFor(() => expect(callsTo("PUT")).toHaveLength(1));
    expect(bodyOf(firstInit("PUT")).logo).toBe(btoa(String.fromCharCode(...logo.pbm)));
  });

  it("creates the company with If-None-Match on the first save and shows the saved text", async () => {
    serveDefault(empty, "");
    renderPage();
    await screen.findByRole("heading", { level: 1, name: t("company.title") });
    const user = userEvent.setup();

    await user.type(field(t("company.field.name")), "Muster GmbH");
    await user.type(field(t("company.field.street")), "Hauptplatz 1");
    await user.type(field(t("company.field.postalCode")), "4020");
    await user.type(field(t("company.field.city")), "Linz");
    await user.click(screen.getByRole("button", { name: t("company.save") }));

    expect(await screen.findByText(t("company.saved"))).toBeTruthy();
    const init = firstInit("PUT");
    expect(requestHeader(init, "If-None-Match")).toBe("*");
    expect(requestHeader(init, "If-Match")).toBeNull();
    expect(bodyOf(init)).toMatchObject({
      name: "Muster GmbH",
      street: "Hauptplatz 1",
      postalCode: "4020",
      town: "Linz",
    });
  });

  it("saves later changes with If-Match and the ETag of the data read", async () => {
    renderPage();
    await screen.findByDisplayValue("Muster GmbH");
    const user = userEvent.setup();

    await user.clear(field(t("company.field.city")));
    await user.type(field(t("company.field.city")), "Wien");
    await user.click(screen.getByRole("button", { name: t("company.save") }));

    expect(await screen.findByText(t("company.saved"))).toBeTruthy();
    const init = firstInit("PUT");
    expect(requestHeader(init, "If-Match")).toBe('"3"');
    expect(requestHeader(init, "If-None-Match")).toBeNull();
    expect(bodyOf(init)).toMatchObject({ town: "Wien" });
  });

  it("shows the conflict text on 412 and reads the company data again", async () => {
    let reads = 0;
    serve((method, path) => {
      if (method === "GET" && path === "/api/company-profile") {
        reads += 1;
        return reads === 1
          ? json(200, complete, { ETag: '"3"' })
          : json(200, { ...complete, town: "Wien" }, { ETag: '"5"' });
      }
      if (method === "POST" && path === "/api/company-profile/receipt-preview") return png();
      if (method === "PUT" && path === "/api/company-profile")
        return json(412, { status: 412, traceId: "t" });
      return new Response(null, { status: 404 });
    });
    renderPage();
    await screen.findByDisplayValue("Muster GmbH");
    const user = userEvent.setup();

    await user.click(screen.getByRole("button", { name: t("company.save") }));

    expect(await screen.findByText(t("company.conflict"))).toBeTruthy();
    await waitFor(() =>
      expect((field(t("company.field.city")) as HTMLInputElement).value).toBe("Wien"),
    );
    expect(reads).toBeGreaterThanOrEqual(2);
  });

  it("has no axe violations with the company data and the banner", async () => {
    serveDefault(incomplete, '"2"');
    renderPage();
    await screen.findByText(t("company.incompleteBanner"));

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
