import { screen, waitFor, within } from "@testing-library/react";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { admin, json, plainUser, renderAt, text } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";

// Contract: specs/011-printer-selection/contracts/ui-routes.md "Printer page (/drucker/:id, Users and Admins)" and "Queue".
//   - Header with name and badges, group Status (no refused attempts) and group Warteschlange; no setup, history or setup
//     actions. Admins see the link "Verwalten" to /admin/drucker/:id.
//   - Clear: "Warteschlange leeren" (printers.queue.clear); the result is a status bar message.

/** Today at the given local time, as the API sends stamps (ISO). */
const today = (hour: number, minute: number, second: number) => {
  const d = new Date();
  d.setHours(hour, minute, second, 0);
  return d.toISOString();
};

const printer = {
  id: "p1",
  name: "Laden",
  model: "LW450",
  type: "label",
  isDefault: true,
  status: "ready",
  statusMessage: null,
  statusReportedAt: today(11, 15, 30),
  available: true,
  certificateNotAfter: null,
  queue: [
    { handedOverAt: today(10, 15, 2), labelCount: 24, state: "waiting" },
    { handedOverAt: today(10, 16, 0), labelCount: 3, state: "printing" },
  ],
  queueMore: 0,
};

const fetchMock = vi.fn();
type Handler = (method: string, path: string) => Response | Promise<Response>;
let handler: Handler = () => new Response(null, { status: 500 });

function serve(next: Handler) {
  handler = next;
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input), "http://localhost");
    return Promise.resolve(handler(init?.method ?? "GET", url.pathname));
  });
}

const user: CurrentUser = {
  ...plainUser,
  permissions: [
    "sections.start.view",
    "printers.view",
    "printers.queue.clear",
  ] as CurrentUser["permissions"],
};

describe("Drucker page (Users and Admins)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
    serve((method, path) =>
      method === "GET" && path === "/api/printers/p1"
        ? json(200, printer, { ETag: '"1"' })
        : new Response(null, { status: 404 }),
    );
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the status and the queue, but no setup, history or setup actions", async () => {
    renderAt("/drucker/p1", user);

    expect(await screen.findByRole("heading", { level: 1, name: /Laden/ })).toBeTruthy();
    expect(screen.getByText("Standarddrucker")).toBeTruthy();
    expect(screen.getByRole("heading", { level: 2, name: "Status" })).toBeTruthy();
    expect(screen.getByRole("heading", { level: 2, name: "Warteschlange" })).toBeTruthy();
    expect(screen.queryByRole("heading", { name: "Einrichtung" })).toBeNull();
    expect(screen.queryByRole("heading", { name: "Verlauf" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Umbenennen" })).toBeNull();
    expect(screen.queryByRole("link", { name: "Verwalten" })).toBeNull();
    expect(text(document.body)).toMatch(/Zuletzt gemeldet: \d{2}\.\d{2}\.\d{4} 11:15:30/);
    // The page sets the title in an effect after the details load, so wait for it rather than read it once.
    await waitFor(() => expect(document.title).toBe("Laden – KILIAN"));
  });

  it("lists the queue entries", async () => {
    renderAt("/drucker/p1", user);

    const queue = await screen.findByRole("table", { name: "Warteschlange" });
    const rows = within(queue).getAllByRole("row").slice(1);
    expect(rows).toHaveLength(2);
    expect(text(rows[0]!)).toContain("24");
    expect(text(rows[0]!)).toContain("Wartet");
    expect(text(rows[1]!)).toContain("Druckt");
  });

  it("links admins to the admin details page with Verwalten", async () => {
    renderAt("/drucker/p1", {
      ...admin,
      permissions: [...admin.permissions, "printers.view"] as CurrentUser["permissions"],
    });

    const link = await screen.findByRole("link", { name: "Verwalten" });
    expect(link.getAttribute("href")).toBe("/admin/drucker/p1");
  });

  it("has no accessibility violations", async () => {
    renderAt("/drucker/p1", user);
    await screen.findByRole("heading", { level: 1, name: /Laden/ });

    const results = await axe(document.body);
    expect(results.violations).toEqual([]);
  });
});

// Contract: ui-routes.md "Drucker (feature 011, changed)" (feature 012): a Bondrucker shows its type, the status "Kein Papier"
// and no "Standarddrucker"; its queue entries read "Beleg {Belegnummer} – {Kassa}" instead of "{n} Etiketten".
describe("Bondrucker page (Users, feature 012)", () => {
  const receiptPrinter = {
    id: "p3",
    name: "Bondrucker Theke",
    model: "TSP143",
    type: "receipt",
    isDefault: false,
    status: "noLabels",
    statusMessage: null,
    statusReportedAt: today(11, 15, 30),
    available: true,
    certificateNotAfter: null,
    queue: [
      { handedOverAt: today(10, 15, 2), receipt: "Beleg ft1A3#42 – Kassa 1", state: "waiting" },
      { handedOverAt: today(10, 16, 0), receipt: "Beleg ft1A3#43 – Kassa 2", state: "printing" },
    ],
    queueMore: 0,
  };

  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
    serve((method, path) =>
      method === "GET" && path === "/api/printers/p3"
        ? json(200, receiptPrinter, { ETag: '"1"' })
        : new Response(null, { status: 404 }),
    );
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows Kein Papier, the type Bondrucker and no Standarddrucker mark", async () => {
    renderAt("/drucker/p3", user);

    expect(await screen.findByRole("heading", { level: 1, name: /Bondrucker Theke/ })).toBeTruthy();
    expect(text(document.body)).toContain("Kein Papier");
    expect(text(document.body)).toContain("Bondrucker");
    expect(screen.queryByText("Standarddrucker")).toBeNull();
  });

  it("names the queue entries as receipts with their Kassa", async () => {
    renderAt("/drucker/p3", user);

    const queue = await screen.findByRole("table", { name: "Warteschlange" });
    const rows = within(queue).getAllByRole("row").slice(1);
    expect(rows).toHaveLength(2);
    expect(text(rows[0]!)).toContain("Beleg ft1A3#42 – Kassa 1");
    expect(text(rows[0]!)).toContain("Wartet");
    expect(text(rows[1]!)).toContain("Beleg ft1A3#43 – Kassa 2");
    expect(text(rows[1]!)).toContain("Druckt");
    expect(text(queue)).not.toMatch(/\d+ Etiketten/);
  });
});
