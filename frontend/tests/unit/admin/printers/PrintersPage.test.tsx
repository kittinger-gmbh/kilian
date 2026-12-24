import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { setViewport } from "../../shellTestUtils";
import { json, renderAt, text } from "../../detailsTestUtils";
import { chooseOption, optionTextsOf } from "../../selectHelpers";

// Contract: specs/011-printer-selection/contracts/ui-routes.md "Printer list", "Create / rename dialog".
//   - /admin/drucker (printers.manage) lists every printer by name: Name (link), Modell, Typ, Status (badge and text),
//     Standard; toolbar with "Drucker anlegen"; empty state "Noch keine Drucker eingerichtet.".
//   - Create: "Name" and "Modell" (SearchableSelect, one option), read-only "Typ: Etikettendrucker"; a duplicate name is an
//     error at the field; success navigates to the details page with "Drucker „{name}“ angelegt.".

const laden = {
  id: "p1",
  name: "Laden",
  model: "LW450",
  type: "label",
  isDefault: true,
  status: "ready",
  statusMessage: null,
  statusReportedAt: "2026-03-02T10:00:00Z",
  available: true,
  certificateNotAfter: "2028-01-01T00:00:00Z",
};
const keller = {
  id: "p2",
  name: "Lager Keller",
  model: "LW450",
  type: "label",
  isDefault: false,
  status: "notConnected",
  statusMessage: null,
  statusReportedAt: null,
  available: false,
  certificateNotAfter: null,
};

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

const rows = () => screen.getAllByRole("row").slice(1);

describe("Drucker list (admin)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("lists the printers with model, type, status and the default mark", async () => {
    serve((method, path) =>
      method === "GET" && path === "/api/printers"
        ? json(200, [laden, keller])
        : new Response(null, { status: 404 }),
    );
    renderAt("/admin/drucker");

    expect(await screen.findByRole("heading", { level: 1, name: "Drucker" })).toBeTruthy();
    const first = await screen.findByRole("link", { name: "Laden" });
    expect(text(first.closest("tr")!)).toContain("LW450");
    expect(text(first.closest("tr")!)).toContain("Etikettendrucker");
    expect(text(first.closest("tr")!)).toContain("Bereit");
    expect(text(first.closest("tr")!)).toContain("Standarddrucker");
    expect(first.getAttribute("href")).toBe("/admin/drucker/p1");

    const second = screen.getByRole("link", { name: "Lager Keller" }).closest("tr")!;
    expect(text(second)).toContain("Nicht verbunden");
    expect(text(second)).not.toContain("Standarddrucker");
    expect(rows()).toHaveLength(2);
  });

  it("shows the empty state with the add button", async () => {
    serve((method, path) =>
      path === "/api/printers" ? json(200, []) : new Response(null, { status: 404 }),
    );
    renderAt("/admin/drucker");

    expect(await screen.findByText("Noch keine Drucker eingerichtet.")).toBeTruthy();
    expect(screen.getAllByRole("button", { name: "Drucker anlegen" }).length).toBeGreaterThan(0);
  });

  it("creates a printer and opens its details page", async () => {
    let created = false;
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers") {
        return json(200, created ? [laden] : []);
      }
      if (method === "POST" && path === "/api/printers") {
        created = true;
        return json(201, { ...laden, id: "p9", name: "Keller" }, { ETag: '"1"' });
      }
      return new Response(null, { status: 404 });
    });
    const router = renderAt("/admin/drucker");
    await screen.findByText("Noch keine Drucker eingerichtet.");

    await userEvent.click(screen.getAllByRole("button", { name: "Drucker anlegen" })[0]!);
    const dialog = await screen.findByRole("dialog", { name: "Drucker anlegen" });
    expect(within(dialog).getByText("Typ: Etikettendrucker")).toBeTruthy();
    await userEvent.type(within(dialog).getByRole("textbox", { name: "Name" }), "Keller");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(router.state.location.pathname).toBe("/admin/drucker/p9"));
    const post = fetchMock.mock.calls.find(([, init]) => init?.method === "POST");
    expect(JSON.parse(String(post![1]!.body))).toEqual({ name: "Keller", model: "LW450" });
  });

  it("names a duplicate at the name field and keeps the dialog open", async () => {
    serve((method) => {
      if (method === "GET") return json(200, [laden]);
      if (method === "POST")
        return json(409, { status: 409, traceId: "t", errors: { name: ["duplicate"] } });
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker");
    await screen.findByRole("link", { name: "Laden" });

    await userEvent.click(screen.getByRole("button", { name: "Drucker anlegen" }));
    const dialog = await screen.findByRole("dialog", { name: "Drucker anlegen" });
    await userEvent.type(within(dialog).getByRole("textbox", { name: "Name" }), "Laden");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    expect(await within(dialog).findByText("Dieser Name wird bereits verwendet.")).toBeTruthy();
    expect(dialog.hasAttribute("open")).toBe(true);
  });

  it("has no accessibility violations", async () => {
    serve((method, path) =>
      path === "/api/printers" ? json(200, [laden, keller]) : new Response(null, { status: 404 }),
    );
    renderAt("/admin/drucker");
    await screen.findByRole("link", { name: "Laden" });
    const results = await axe(document.body);
    expect(results.violations).toEqual([]);
  });
});

// Contract: ui-routes.md "Admin: Drucker" (feature 012, changed): the model list offers "LW450" and "TSP143"; "TSP143" shows
// the type "Bondrucker" read-only; a Bondrucker shows no "Standarddrucker" mark and its status reads "Kein Papier".
describe("Bondrucker in the printer list and create dialog (feature 012)", () => {
  const receipt = {
    id: "p3",
    name: "Bondrucker Theke",
    model: "TSP143",
    type: "receipt",
    isDefault: false,
    status: "noLabels",
    statusMessage: null,
    statusReportedAt: null,
    available: true,
    certificateNotAfter: null,
  };

  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("offers the models LW450 and TSP143 and shows TSP143 as the read-only type Bondrucker", async () => {
    serve((method, path) =>
      path === "/api/printers" ? json(200, [laden]) : new Response(null, { status: 404 }),
    );
    renderAt("/admin/drucker");
    await userEvent.click(await screen.findByRole("button", { name: "Drucker anlegen" }));
    const dialog = await screen.findByRole("dialog", { name: "Drucker anlegen" });

    const model = within(dialog).getByRole("combobox", { name: /Modell/ });
    expect(await optionTextsOf(model)).toEqual(["LW450 (Dymo LabelWriter 450)", "TSP143 (Star)"]);
    await chooseOption(model, "TSP143 (Star)");

    expect(within(dialog).getByText("Typ: Bondrucker")).toBeTruthy();
    expect(within(dialog).queryByText("Typ: Etikettendrucker")).toBeNull();
    expect(within(dialog).queryByRole("combobox", { name: /Typ/ })).toBeNull();
  });

  it("creates a Bondrucker with the model TSP143", async () => {
    let created = false;
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers") return json(200, created ? [receipt] : []);
      if (method === "POST" && path === "/api/printers") {
        created = true;
        return json(201, receipt, { ETag: '"1"' });
      }
      return new Response(null, { status: 404 });
    });
    const router = renderAt("/admin/drucker");
    await screen.findByText("Noch keine Drucker eingerichtet.");

    await userEvent.click(screen.getAllByRole("button", { name: "Drucker anlegen" })[0]!);
    const dialog = await screen.findByRole("dialog", { name: "Drucker anlegen" });
    await chooseOption(within(dialog).getByRole("combobox", { name: /Modell/ }), "TSP143 (Star)");
    await userEvent.type(within(dialog).getByRole("textbox", { name: "Name" }), "Bondrucker Theke");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(router.state.location.pathname).toBe("/admin/drucker/p3"));
    const post = fetchMock.mock.calls.find(([, init]) => init?.method === "POST");
    expect(JSON.parse(String(post![1]!.body))).toEqual({
      name: "Bondrucker Theke",
      model: "TSP143",
    });
  });

  it("lists a Bondrucker as Bondrucker with Kein Papier and no default mark", async () => {
    serve((method, path) =>
      path === "/api/printers" ? json(200, [laden, receipt]) : new Response(null, { status: 404 }),
    );
    renderAt("/admin/drucker");

    const link = await screen.findByRole("link", { name: "Bondrucker Theke" });
    const row = text(link.closest("tr")!);
    expect(row).toContain("TSP143");
    expect(row).toContain("Bondrucker");
    expect(row).toContain("Kein Papier");
    expect(row).not.toContain("Standarddrucker");
    expect(row).not.toContain("Keine Etiketten");
  });
});
