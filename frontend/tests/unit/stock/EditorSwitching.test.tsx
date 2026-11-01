import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { chooseOption, optionTextsOf } from "../selectHelpers";
import { admin, json, renderAt } from "../detailsTestUtils";

// Switching between the movement editors through the "Aktionen" sidebar (ui-routes "Movement editor"): every entry route
// and every draft address is its own editor. An open editor must not carry its header, lines or draft into the next one,
// and a sidebar click leaves through the unsaved-changes dialog only while a save is pending or failed (spec US2, US5).

const DELIVERY = "0195f6a0-0000-7000-8000-0000000000d1";
const TRANSFER = "0195f6a0-0000-7000-8000-0000000000d2";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const REGAL = "00000000-0000-0000-0000-0000000000e1";
const KELLER = "00000000-0000-0000-0000-0000000000e2";
const UMLAGERUNG = "00000000-0000-7000-8000-000000000003";
const EINKAUF = "00000000-0000-7000-8000-000000000001";

const stamp = { at: new Date(2026, 2, 1, 9, 0).toISOString(), by: "Erika Muster" };

const vendors = [
  {
    id: DEKOWELT,
    name: "Dekowelt",
    calculationFactor: 2.5,
    isActive: true,
    activeArticleCount: 0,
    etag: '"v1"',
  },
];
const locations = [
  { id: REGAL, name: "Regal", isActive: true, etag: '"l1"' },
  { id: KELLER, name: "Keller", isActive: true, etag: '"l2"' },
];

const deliveryDraft = () => ({
  id: DELIVERY,
  type: "delivery",
  status: "draft",
  reason: { id: EINKAUF, name: "Einkauf", fixedKind: "purchase" },
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  locations: [{ id: REGAL, name: "Regal", isActive: true }],
  lines: [],
  created: stamp,
  lastChanged: stamp,
  etag: '"d1"',
});

const transferDraft = () => ({
  id: TRANSFER,
  type: "transfer",
  status: "draft",
  reason: { id: UMLAGERUNG, name: "Umlagerung", fixedKind: "transfer" },
  vendor: null,
  locations: null,
  sourceLocation: { id: KELLER, name: "Keller", isActive: true },
  destinationLocation: { id: REGAL, name: "Regal", isActive: true },
  lines: [],
  reverts: null,
  revertedBy: null,
  created: { ...stamp, at: new Date(2026, 2, 2, 10, 30).toISOString() },
  lastChanged: stamp,
  etag: '"d1"',
});

const user: CurrentUser = {
  ...admin,
  role: "User",
  permissions: [
    "sections.start.view",
    "stockMovements.view",
    "stockMovements.edit",
  ] as CurrentUser["permissions"],
};

let fetchMock: ReturnType<typeof vi.fn>;

/**
 * Fake server: the fixed lists, the two drafts by address, and `post` for creating a draft (a new delivery draft by default;
 * it may stay pending).
 */
function serve(options: { post?: () => Promise<Response> } = {}) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const path = url.split("?")[0] ?? url;
    if (method === "GET" && path === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (method === "GET" && path === "/api/stock-locations")
      return Promise.resolve(json(200, locations));
    if (method === "GET" && path === "/api/movement-reasons") return Promise.resolve(json(200, []));
    if (method === "GET" && path === "/api/stock-movements/open-count")
      return Promise.resolve(json(200, { count: 0 }));
    if (method === "GET" && path === "/api/stock-movements")
      return Promise.resolve(
        json(200, {
          open: [],
          finalized: { items: [], page: 1, pageSize: 50, pageCount: 1, matchCount: 0 },
        }),
      );
    if (method === "GET" && path === `/api/stock-movements/${DELIVERY}`)
      return Promise.resolve(json(200, deliveryDraft(), { ETag: '"d1"' }));
    if (method === "GET" && path === `/api/stock-movements/${TRANSFER}`)
      return Promise.resolve(json(200, transferDraft(), { ETag: '"d1"' }));
    if (method === "POST" && path === "/api/stock-movements")
      return options.post
        ? options.post()
        : Promise.resolve(
            json(201, deliveryDraft(), {
              ETag: '"d1"',
              Location: `/api/stock-movements/${DELIVERY}`,
            }),
          );
    if (method === "PUT" && path === `/api/stock-movements/${DELIVERY}`)
      return Promise.resolve(json(200, deliveryDraft(), { ETag: '"d2"' }));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const sidebarLink = (name: string) =>
  within(screen.getByRole("complementary", { name: "Aktionen" })).getByRole("link", { name });
const vendorField = () => screen.queryByRole("combobox", { name: /^Lieferant/ });
const fromField = () => screen.queryByRole("combobox", { name: /^Von/ });
const postCalls = () => fetchMock.mock.calls.filter(([, init]) => init?.method === "POST");
const leaveDialog = () => screen.queryByText(t("stock.leave.title"));

async function chooseVendorAndLocation() {
  await waitFor(async () =>
    expect(await optionTextsOf(screen.getByRole("combobox", { name: /^Lieferant/ }))).toContain(
      "Dekowelt",
    ),
  );
  await chooseOption(screen.getByRole("combobox", { name: /^Lieferant/ }), "Dekowelt");
  await userEvent.click(screen.getByRole("checkbox", { name: "Regal" }));
}

beforeEach(() => {
  setViewport(false);
  fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  vi.unstubAllGlobals();
});

describe("switching between movement editors (sidebar)", () => {
  it("Umlagern replaces an empty delivery editor (no draft yet)", async () => {
    serve();
    const router = renderAt("/start/lieferung", user);
    await waitFor(() => expect(vendorField()).toBeTruthy());

    await userEvent.click(sidebarLink("Umlagern"));

    await waitFor(() => expect(router.state.location.pathname).toBe("/start/umlagern"));
    expect(await screen.findByRole("combobox", { name: /^Von/ })).toBeTruthy();
    expect(screen.getByRole("combobox", { name: /^Nach/ })).toBeTruthy();
    expect(vendorField()).toBeNull();
  });

  it("Umlagern replaces an open delivery editor, also after its draft was created", async () => {
    serve();
    const router = renderAt("/start/lieferung", user);
    await chooseVendorAndLocation();
    await waitFor(() => expect(postCalls()).toHaveLength(1));
    await screen.findByText(t("stock.autosave.saved"));

    await userEvent.click(sidebarLink("Umlagern"));

    await waitFor(() => expect(router.state.location.pathname).toBe("/start/umlagern"));
    expect(await screen.findByRole("combobox", { name: /^Von/ })).toBeTruthy();
    expect(screen.getByRole("combobox", { name: /^Nach/ })).toBeTruthy();
    expect(vendorField()).toBeNull();
    expect(screen.queryByRole("checkbox", { name: "Regal" })).toBeNull();
  });

  it("Lieferung erfassen from a transfer draft opens an empty delivery editor", async () => {
    serve();
    const router = renderAt(`/start/lagerbewegungen/${TRANSFER}`, user);
    expect(
      await screen.findByRole("heading", { level: 1, name: /Umlagerung vom 02\.03\.2026, 10:30/ }),
    ).toBeTruthy();

    await userEvent.click(sidebarLink("Lieferung erfassen"));

    await waitFor(() => expect(router.state.location.pathname).toBe("/start/lieferung"));
    await waitFor(() => expect(fromField()).toBeNull());
    expect(
      screen.queryByRole("heading", { level: 1, name: /Umlagerung vom 02\.03\.2026, 10:30/ }),
    ).toBeNull();
    expect(vendorField()?.textContent).toBe(t("stock.header.pleaseChoose"));
    expect(screen.getByText(t("stock.delivery.incompleteHint"))).toBeTruthy();
  });

  it("Lieferung erfassen from a delivery draft opens an empty delivery editor", async () => {
    serve();
    const router = renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    expect(
      await screen.findByRole("heading", { level: 1, name: /Lieferung vom 01\.03\.2026, 09:00/ }),
    ).toBeTruthy();

    await userEvent.click(sidebarLink("Umlagern"));
    await waitFor(() => expect(router.state.location.pathname).toBe("/start/umlagern"));
    expect(await screen.findByRole("combobox", { name: /^Von/ })).toBeTruthy();

    await userEvent.click(sidebarLink("Lieferung erfassen"));
    await waitFor(() => expect(router.state.location.pathname).toBe("/start/lieferung"));
    await waitFor(() => expect(fromField()).toBeNull());
    expect(vendorField()?.textContent).toBe(t("stock.header.pleaseChoose"));
  });

  it("a draft replaces another draft when the address changes", async () => {
    serve();
    const router = renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    expect(
      await screen.findByRole("heading", { level: 1, name: /Lieferung vom 01\.03\.2026, 09:00/ }),
    ).toBeTruthy();

    await act(() => router.navigate(`/start/lagerbewegungen/${TRANSFER}`));

    expect(
      await screen.findByRole("heading", { level: 1, name: /Umlagerung vom 02\.03\.2026, 10:30/ }),
    ).toBeTruthy();
    expect(await screen.findByRole("combobox", { name: /^Von/ })).toBeTruthy();
    expect(vendorField()).toBeNull();
  });

  it("Lagerbewegungen from an open editor shows the movement list", async () => {
    serve();
    const router = renderAt("/start/umlagern", user);
    expect(await screen.findByRole("combobox", { name: /^Von/ })).toBeTruthy();

    await userEvent.click(sidebarLink("Lagerbewegungen"));

    await waitFor(() => expect(router.state.location.pathname).toBe("/start/lagerbewegungen"));
    expect(await screen.findByRole("heading", { level: 1, name: "Lagerbewegungen" })).toBeTruthy();
    expect(vendorField()).toBeNull();
  });

  it("asks before leaving while a save is pending, and stays on Bleiben", async () => {
    serve({ post: () => new Promise<Response>(() => {}) });
    const router = renderAt("/start/lieferung", user);
    await chooseVendorAndLocation();
    await waitFor(() => expect(postCalls()).toHaveLength(1));

    await userEvent.click(sidebarLink("Umlagern"));
    expect(await screen.findByText(t("stock.leave.title"))).toBeTruthy();
    expect(router.state.location.pathname).toBe("/start/lieferung");

    await userEvent.click(screen.getByRole("button", { name: t("stock.leave.cancel") }));
    await waitFor(() => expect(leaveDialog()).toBeNull());
    expect(router.state.location.pathname).toBe("/start/lieferung");
    expect(vendorField()?.textContent).toBe("Dekowelt");

    await userEvent.click(sidebarLink("Umlagern"));
    await userEvent.click(await screen.findByRole("button", { name: t("stock.leave.confirm") }));
    await waitFor(() => expect(router.state.location.pathname).toBe("/start/umlagern"));
    expect(await screen.findByRole("combobox", { name: /^Von/ })).toBeTruthy();
    expect(vendorField()).toBeNull();
  });

  it("does not ask when the draft is saved", async () => {
    serve();
    const router = renderAt("/start/lieferung", user);
    await chooseVendorAndLocation();
    await waitFor(() => expect(postCalls()).toHaveLength(1));
    await screen.findByText(t("stock.autosave.saved"));

    await userEvent.click(sidebarLink("Umlagern"));

    await waitFor(() => expect(router.state.location.pathname).toBe("/start/umlagern"));
    expect(leaveDialog()).toBeNull();
  });
});
