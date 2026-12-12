import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import { json, renderAt, text } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";

// Contract (specs/015-customer-management/contracts/ui-routes.md, "Discount levels"):
//   - /admin/rabattstufen/:id: back link, h1 with the name (+ "Standard" badge), actions "Bearbeiten",
//     "Als Standard festlegen" / "Standard entfernen" (each confirmed), "Löschen"; a <dl> with Rabatt and Kunden,
//     the stamps group and the expanded history "Verlauf".
//   - Delete refused while customers use the level: "Die Rabattstufe wird von {n} Kunden verwendet."
//   - 412 on a save or a default change: the current state is read again and shown with the conflict text.
//   - 404: the gone text.

const id = "l1";
const fetchMock = vi.fn();

const detail = {
  id,
  name: "Gold",
  percent: 10,
  isDefault: false,
  customerCount: 3,
  created: { at: "2026-03-01T09:00:00Z", by: "Erika Muster" },
  changed: { at: "2026-03-04T14:05:00Z", by: "Max Beispiel" },
};
const history = [
  {
    id: 2,
    event: "Changed",
    occurredAt: "2026-03-04T14:05:00Z",
    by: "Max Beispiel",
    changes: [{ field: "percent", old: 8, new: 10 }],
  },
  {
    id: 1,
    event: "Created",
    occurredAt: "2026-03-01T09:00:00Z",
    by: "Erika Muster",
    changes: [
      { field: "name", old: null, new: "Gold" },
      { field: "percent", old: null, new: 8 },
    ],
  },
];

type Overrides = {
  detail?: () => Response;
  put?: () => Response;
  defaultPut?: () => Response;
  remove?: () => Response;
};

function serve(overrides: Overrides = {}) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    if (url === `/api/discount-levels/${id}` && method === "GET")
      return Promise.resolve(overrides.detail?.() ?? json(200, detail, { ETag: '"4"' }));
    if (url === `/api/discount-levels/${id}` && method === "PUT")
      return Promise.resolve(overrides.put?.() ?? json(200, { ...detail, name: "Gold" }));
    if (url === `/api/discount-levels/${id}` && method === "DELETE")
      return Promise.resolve(overrides.remove?.() ?? new Response(null, { status: 204 }));
    if (url === `/api/discount-levels/${id}/default` && method === "PUT")
      return Promise.resolve(
        overrides.defaultPut?.() ?? json(200, { ...detail, isDefault: true }, { ETag: '"5"' }),
      );
    if (url === `/api/discount-levels/${id}/history`) return Promise.resolve(json(200, history));
    if (url === "/api/discount-levels") return Promise.resolve(json(200, []));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const callsTo = (path: string, method: string) =>
  fetchMock.mock.calls.filter(
    ([url, init]) => String(url) === path && (init?.method ?? "GET") === method,
  );

describe("Discount level details (US3)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the name, percent, customer count, stamps and the history", async () => {
    serve();
    renderAt(`/admin/rabattstufen/${id}`);

    expect(await screen.findByRole("heading", { level: 1, name: "Gold" })).toBeTruthy();
    expect(screen.getAllByRole("term").map(text)).toEqual([
      "Rabatt",
      "Kunden",
      "Angelegt",
      "Zuletzt geändert",
    ]);
    expect(screen.getAllByRole("definition").map(text)).toEqual([
      "10 %",
      "3",
      "01.03.2026, 09:00 von Erika Muster",
      "04.03.2026, 14:05 von Max Beispiel",
    ]);
    expect(screen.getByRole("heading", { level: 2, name: "Verlauf" })).toBeTruthy();
    expect(screen.getAllByRole("listitem").length).toBeGreaterThanOrEqual(2);
  });

  it("shows the Standard badge and offers to remove the mark", async () => {
    serve({ detail: () => json(200, { ...detail, isDefault: true }, { ETag: '"4"' }) });
    renderAt(`/admin/rabattstufen/${id}`);

    // The badge is part of the heading, so its name starts with the level name.
    await screen.findByRole("heading", { level: 1, name: /^Gold/ });
    expect(screen.getByText("Standard", { selector: "span" })).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: "Standard entfernen" }));
    const dialog = await screen.findByRole("alertdialog");
    await userEvent.click(within(dialog).getByRole("button", { name: "Standard entfernen" }));

    await waitFor(() =>
      expect(callsTo(`/api/discount-levels/${id}/default`, "PUT")).toHaveLength(1),
    );
    const [, init] = callsTo(`/api/discount-levels/${id}/default`, "PUT")[0]!;
    expect(JSON.parse(String(init?.body))).toEqual({ isDefault: false });
    expect((init?.headers as Record<string, string>)["If-Match"]).toBe('"4"');
  });

  it("sets the default after confirmation", async () => {
    serve();
    renderAt(`/admin/rabattstufen/${id}`);

    await userEvent.click(await screen.findByRole("button", { name: "Als Standard festlegen" }));
    const dialog = await screen.findByRole("alertdialog");
    await userEvent.click(within(dialog).getByRole("button", { name: "Festlegen" }));

    await waitFor(() =>
      expect(callsTo(`/api/discount-levels/${id}/default`, "PUT")).toHaveLength(1),
    );
    const [, init] = callsTo(`/api/discount-levels/${id}/default`, "PUT")[0]!;
    expect(JSON.parse(String(init?.body))).toEqual({ isDefault: true });
    expect(await screen.findByText("Rabattstufe „Gold“ ist jetzt Standard.")).toBeTruthy();
  });

  it("refuses the delete of a level in use and says how many customers use it", async () => {
    serve({
      remove: () => json(409, { code: "discountLevelInUse", customerCount: 3 }),
    });
    renderAt(`/admin/rabattstufen/${id}`);

    await userEvent.click(await screen.findByRole("button", { name: "Gold löschen" }));
    const dialog = await screen.findByRole("alertdialog");
    await userEvent.click(within(dialog).getByRole("button", { name: "Löschen" }));

    expect(await screen.findByText("Die Rabattstufe wird von 3 Kunden verwendet.")).toBeTruthy();
    expect(screen.getByRole("heading", { level: 1, name: "Gold" })).toBeTruthy();
  });

  it("deletes after confirmation and returns to the list with the message", async () => {
    serve();
    renderAt(`/admin/rabattstufen/${id}`);

    await userEvent.click(await screen.findByRole("button", { name: "Gold löschen" }));
    const dialog = await screen.findByRole("alertdialog");
    await userEvent.click(within(dialog).getByRole("button", { name: "Löschen" }));

    expect(await screen.findByRole("heading", { level: 1, name: "Rabattstufen" })).toBeTruthy();
    expect(await screen.findByText("Rabattstufe „Gold“ wurde gelöscht.")).toBeTruthy();
  });

  it("re-reads and shows the current values after a 412 on save", async () => {
    let reads = 0;
    serve({
      detail: () => {
        reads += 1;
        return json(200, reads === 1 ? detail : { ...detail, name: "Gold neu", percent: 12 }, {
          ETag: reads === 1 ? '"4"' : '"6"',
        });
      },
      put: () => new Response(null, { status: 412 }),
    });
    renderAt(`/admin/rabattstufen/${id}`);

    await userEvent.click(await screen.findByRole("button", { name: "Gold bearbeiten" }));
    const dialog = await screen.findByRole("dialog", { name: "Rabattstufe bearbeiten" });
    const name = await within(dialog).findByRole("textbox", { name: "Name" });
    await userEvent.clear(name);
    await userEvent.type(name, "Platin");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    expect(
      await within(dialog).findByText(
        "Diese Rabattstufe wurde inzwischen geändert. Die aktuellen Werte werden angezeigt.",
      ),
    ).toBeTruthy();
    await waitFor(() =>
      expect(
        (within(dialog).getByRole("textbox", { name: "Name" }) as HTMLInputElement).value,
      ).toBe("Gold neu"),
    );
  });

  it("shows the gone text for a level that does not exist", async () => {
    serve({ detail: () => new Response(null, { status: 404 }) });
    renderAt(`/admin/rabattstufen/${id}`);

    expect(await screen.findByText("Diese Rabattstufe gibt es nicht mehr.")).toBeTruthy();
  });

  it("has no accessibility violations on the page", async () => {
    serve();
    renderAt(`/admin/rabattstufen/${id}`);
    await screen.findByRole("heading", { level: 1, name: "Gold" });

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
