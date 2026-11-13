import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../../src/i18n/de";
import { setViewport } from "../../shellTestUtils";
import { json, notFound, renderAt, text } from "../../detailsTestUtils";

// Contract (ui-routes.md "Admin: Kassen"; data-model "Registers"): /admin/kassen/:id shows the register with its
// location, account, balance and day status, the created/last-changed stamps and the expanded history (one line
// per changed field). Deactivation and deletion are confirmed (design guidelines section 5); refusals:
// 409 { code: "dayOpen" } and { code: "hasRegisterTransactions" }; 409 nameTaken on the name field of the form.

const id = "r1";
const register = {
  id,
  name: "Kasse Eingang",
  location: { id: "l1", name: "Laden", isActive: true },
  account: { id: "a1", accountNumber: 2700, name: "Kasse 2700", kind: "asset", isActive: true },
  isActive: true,
  balance: 125.5,
  dayStatus: "open",
  openDayDate: "2026-11-14",
  openedAt: "2026-11-14T08:01:00+01:00",
  hasTransactions: true,
  created: { at: "2026-11-01T09:00:00+01:00", by: "Erika Muster" },
  lastChanged: { at: "2026-11-05T14:05:00+01:00", by: "Max Beispiel" },
};
const history = [
  {
    id: 3,
    event: "Changed",
    occurredAt: "2026-11-05T14:05:00+01:00",
    by: "Max Beispiel",
    changes: [{ field: "name", old: "Kasse 1", new: "Kasse Eingang" }],
  },
  {
    id: 1,
    event: "Created",
    occurredAt: "2026-11-01T09:00:00+01:00",
    by: "Erika Muster",
    changes: [
      { field: "name", old: null, new: "Kasse 1" },
      { field: "isActive", old: null, new: true },
    ],
  },
];

const fetchMock = vi.fn();
let deleteResponse: Response;
let activeResponse: Response;

function serve() {
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input), "http://localhost").pathname;
    const method = init?.method ?? "GET";
    if (url === `/api/registers/${id}` && method === "GET") {
      return Promise.resolve(json(200, register, { ETag: '"4"' }));
    }
    if (url === `/api/registers/${id}/history`) return Promise.resolve(json(200, history));
    if (url === `/api/registers/${id}` && method === "DELETE")
      return Promise.resolve(deleteResponse);
    if (url === `/api/registers/${id}/active` && method === "PUT")
      return Promise.resolve(activeResponse);
    return Promise.resolve(notFound());
  });
}

const sent = (method: string) =>
  fetchMock.mock.calls.filter(
    ([url, init]) =>
      String(url).startsWith(`/api/registers/${id}`) &&
      ((init as RequestInit | undefined)?.method ?? "GET") === method,
  );

describe("Kasse details page (admin)", () => {
  beforeEach(() => {
    setViewport(false);
    deleteResponse = new Response(null, { status: 204 });
    activeResponse = json(200, { ...register, isActive: false }, { ETag: '"5"' });
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the register, its figures, the stamps and the expanded history", async () => {
    serve();
    renderAt(`/admin/kassen/${id}`);

    expect(await screen.findByRole("heading", { level: 1, name: "Kasse Eingang" })).toBeTruthy();
    const figures = screen.getByRole("main");
    expect(text(figures)).toContain("Laden");
    expect(text(figures)).toContain("2700 – Kasse 2700");
    expect(text(figures)).toContain("125,50 €");
    expect(text(figures)).toContain("14.11.2026");
    expect(
      await screen.findByRole("heading", { level: 2, name: t("common.history.title") }),
    ).toBeTruthy();
    // The history is fetched after the page is shown: wait for its entry, not for the first list items.
    await waitFor(() => {
      const items = screen.getAllByRole("listitem");
      expect(
        items.some(
          (item) => text(item).includes("Kasse 1") && text(item).includes("Kasse Eingang"),
        ),
      ).toBe(true);
    });
  });

  it("refuses deactivation with an open day and names the reason", async () => {
    activeResponse = json(409, { status: 409, traceId: "t", code: "dayOpen" });
    serve();
    renderAt(`/admin/kassen/${id}`);
    await screen.findByRole("heading", { level: 1, name: "Kasse Eingang" });

    await userEvent.click(screen.getByRole("button", { name: /deaktivieren/ }));
    const dialog = await screen.findByRole("alertdialog");
    await userEvent.click(within(dialog).getByRole("button", { name: /deaktivieren/ }));

    expect(await screen.findByText(t("registers.refusal.dayOpen"))).toBeTruthy();
    await waitFor(() => expect(sent("PUT")).toHaveLength(1));
    expect(sent("PUT")[0]![1]!.headers).toMatchObject({ "If-Match": '"4"' });
  });

  it("refuses deletion of a register with transactions", async () => {
    deleteResponse = json(409, { status: 409, traceId: "t", code: "hasRegisterTransactions" });
    serve();
    renderAt(`/admin/kassen/${id}`);
    await screen.findByRole("heading", { level: 1, name: "Kasse Eingang" });

    await userEvent.click(screen.getByRole("button", { name: /löschen/ }));
    const dialog = await screen.findByRole("alertdialog");
    await userEvent.click(within(dialog).getByRole("button", { name: /löschen/ }));

    expect(await screen.findByText(t("registers.refusal.hasTransactions"))).toBeTruthy();
    expect(sent("DELETE")).toHaveLength(1);
  });

  it("confirms deletion with a danger dialog before sending the request", async () => {
    serve();
    renderAt(`/admin/kassen/${id}`);
    await screen.findByRole("heading", { level: 1, name: "Kasse Eingang" });

    await userEvent.click(screen.getByRole("button", { name: /löschen/ }));

    const dialog = await screen.findByRole("alertdialog");
    expect(within(dialog).getByRole("heading", { name: /Kasse Eingang löschen\?/ })).toBeTruthy();
    expect(sent("DELETE")).toHaveLength(0);
  });

  it("has no axe violations", async () => {
    serve();
    renderAt(`/admin/kassen/${id}`);
    await screen.findByRole("heading", { level: 1, name: "Kasse Eingang" });

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
