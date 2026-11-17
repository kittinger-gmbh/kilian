import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { admin, json, renderAt } from "../detailsTestUtils";
import { chooseOption, optionTextsOf } from "../selectHelpers";

// Contract (ui-routes.md, "Articles (changed)" → "Article form", and "Dialogs" → "Create prompt"; research R10):
//   - `?vendorId=…&ean=…` presets the vendor (select disabled, hint "Lieferant der Lieferung") and the EAN;
//     `name=…` presets the name; `manufacturerNumber=…` presets the manufacturer number (exactly one of the three).
//   - `returnTo=/start/lagerbewegungen/{id}` shows "Der Artikel wird nach dem Speichern zur Lieferung vom {dd.MM.yyyy}, {HH:mm}
//     hinzugefügt.", "Abbrechen" goes back to `returnTo`, and after saving the page
//     navigates to `{returnTo}?addArticle={articleId}`.
//   - a `returnTo` that does not start with `/start/lagerbewegungen/` is ignored.

const MOVEMENT = "0195f6a0-0000-7000-8000-0000000000d1";
const RETURN_TO = `/start/lagerbewegungen/${MOVEMENT}`;
const ARTICLE_ID = "0195f6a0-0000-7000-8000-0000000000e1";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const KERZEN = "00000000-0000-0000-0000-0000000000c2";
const EAN = "4006381333931";

const account = {
  id: "00000000-0000-0000-0000-0000000000b1",
  accountNumber: 4020,
  name: "Erlöse 20 %",
  isActive: true,
};

const vendors = [
  {
    id: DEKOWELT,
    name: "Dekowelt",
    calculationFactor: 2.5,
    isActive: true,
    activeArticleCount: 0,
    etag: '"v1"',
  },
  {
    id: "00000000-0000-0000-0000-0000000000a2",
    name: "Papierhaus",
    calculationFactor: 2,
    isActive: true,
    activeArticleCount: 0,
    etag: '"v2"',
  },
];

const categories = [
  {
    id: KERZEN,
    name: "Kerzen",
    displayName: "Kerzen",
    parentId: null,
    proceedsAccount: account,
    isActive: true,
    isLeaf: true,
    subcategoryCount: 0,
    activeArticleCount: 0,
    etag: `"${KERZEN}"`,
  },
];

const stamp = { at: new Date(2026, 2, 1, 9, 0).toISOString(), by: "Erika Muster" };
const created = {
  id: ARTICLE_ID,
  name: "Stumpenkerze rot",
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  category: { id: KERZEN, displayName: "Kerzen", isActive: true },
  buyingPrice: 3.98,
  sellingPrice: 9.95,
  isActive: true,
  eans: [],
  etag: '"1"',
  created: stamp,
  lastChanged: stamp,
};

const movement = {
  id: MOVEMENT,
  type: "delivery",
  status: "draft",
  created: { at: new Date(2026, 10, 1, 14, 32).toISOString(), by: "Erika Muster" },
  etag: '"m1"',
};
const MOVEMENT_TITLE = "Lieferung vom 01.11.2026, 14:32";

const fetchMock = vi.fn();
const posts = () =>
  fetchMock.mock.calls.filter(([, init]) => (init as RequestInit | undefined)?.method === "POST");

function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    if (url === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (url === "/api/categories") return Promise.resolve(json(200, categories));
    if (url === `/api/stock-movements/${MOVEMENT}`)
      return Promise.resolve(json(200, movement, { ETag: '"m1"' }));
    if (url === "/api/articles" && init?.method === "POST")
      return Promise.resolve(json(201, created, { ETag: '"1"' }));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

/** The User of the delivery flow: article maintenance and the movement list may be seen. */
const user: CurrentUser = {
  ...admin,
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
    "articles.edit",
    "stockMovements.view",
    "stockMovements.edit",
  ] as CurrentUser["permissions"],
};

const vendorSelect = () =>
  screen.getByRole("combobox", { name: new RegExp(`^${t("articles.form.vendor")}`) });
const nameField = () => screen.getByRole("textbox", { name: t("articles.form.name") });
const buyingField = () => screen.getByRole("textbox", { name: t("articles.form.buyingPrice") });

/** The vendors are loaded: a preset vendor shows its name (it cannot be opened); otherwise the options are read. */
async function waitForVendors(preset = true) {
  if (preset) await waitFor(() => expect(vendorSelect().textContent).toBe("Dekowelt"));
  else await waitFor(async () => expect(await optionTextsOf(vendorSelect())).toContain("Dekowelt"));
}

describe("Article form page: presets from a delivery (US2)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("presets the vendor (fixed, with its hint) and the EAN, and names the movement", async () => {
    renderAt(
      `/artikelverwaltung/artikel/neu?vendorId=${DEKOWELT}&ean=${EAN}&returnTo=${RETURN_TO}`,
      user,
    );
    await waitForVendors();

    expect(vendorSelect().textContent).toBe("Dekowelt");
    expect(vendorSelect().getAttribute("aria-disabled")).toBe("true");
    expect(screen.getByText(t("articles.form.presetVendor.hint"))).toBeTruthy();
    expect(screen.getByText("4 006381 333931")).toBeTruthy();
    expect((nameField() as HTMLInputElement).value).toBe("");
    expect(
      await screen.findByText(t("articles.form.presetInfo", { title: MOVEMENT_TITLE })),
    ).toBeTruthy();
  });

  it("presets the name", async () => {
    renderAt(
      `/artikelverwaltung/artikel/neu?vendorId=${DEKOWELT}&name=Stumpenkerze%20rot&returnTo=${RETURN_TO}`,
      user,
    );
    await waitForVendors();

    expect((nameField() as HTMLInputElement).value).toBe("Stumpenkerze rot");
  });

  it("after saving, returns to the delivery and adds the article", async () => {
    const router = renderAt(
      `/artikelverwaltung/artikel/neu?vendorId=${DEKOWELT}&ean=${EAN}&returnTo=${RETURN_TO}`,
      user,
    );
    await waitForVendors();
    await chooseOption(
      screen.getByRole("combobox", { name: new RegExp(`^${t("articles.form.category")}`) }),
      "Kerzen",
    );
    await userEvent.type(nameField(), "Stumpenkerze rot");
    await userEvent.type(buyingField(), "3,98");

    await userEvent.click(screen.getByRole("button", { name: t("articles.form.save") }));

    await waitFor(() => expect(posts()).toHaveLength(1));
    await waitFor(() => expect(router.state.location.pathname).toBe(RETURN_TO));
    expect(router.state.location.search).toBe(`?addArticle=${ARTICLE_ID}`);
  });

  it("presets the manufacturer number, and the article saved with it returns to the delivery", async () => {
    const router = renderAt(
      `/artikelverwaltung/artikel/neu?vendorId=${DEKOWELT}&manufacturerNumber=HK-1043&returnTo=${RETURN_TO}`,
      user,
    );
    await waitForVendors();

    const number = screen.getByRole("textbox", { name: t("articles.form.manufacturerNumber") });
    expect((number as HTMLInputElement).value).toBe("HK-1043");
    expect((nameField() as HTMLInputElement).value).toBe("");
    await chooseOption(
      screen.getByRole("combobox", { name: new RegExp(`^${t("articles.form.category")}`) }),
      "Kerzen",
    );
    await userEvent.type(nameField(), "Stumpenkerze rot");
    await userEvent.type(buyingField(), "3,98");

    await userEvent.click(screen.getByRole("button", { name: t("articles.form.save") }));

    await waitFor(() => expect(posts()).toHaveLength(1));
    expect(JSON.parse(String(posts()[0]?.[1]?.body)).manufacturerNumber).toBe("HK-1043");
    await waitFor(() => expect(router.state.location.pathname).toBe(RETURN_TO));
    expect(router.state.location.search).toBe(`?addArticle=${ARTICLE_ID}`);
  });

  it("Abbrechen goes back to the delivery without saving", async () => {
    const router = renderAt(
      `/artikelverwaltung/artikel/neu?vendorId=${DEKOWELT}&ean=${EAN}&returnTo=${RETURN_TO}`,
      user,
    );
    await waitForVendors();

    await userEvent.click(screen.getByRole("button", { name: t("articles.form.cancel") }));

    await waitFor(() => expect(router.state.location.pathname).toBe(RETURN_TO));
    expect(router.state.location.search).toBe("");
    expect(posts()).toHaveLength(0);
  });

  it("has no axe violations with the presets and the delivery note", async () => {
    renderAt(
      `/artikelverwaltung/artikel/neu?vendorId=${DEKOWELT}&ean=${EAN}&returnTo=${RETURN_TO}`,
      user,
    );
    await waitForVendors();
    await screen.findByText(t("articles.form.presetInfo", { title: MOVEMENT_TITLE }));

    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("ignores a returnTo outside the deliveries", async () => {
    const router = renderAt("/artikelverwaltung/artikel/neu?returnTo=/admin/lagerorte", user);
    await waitForVendors(false);

    expect(screen.queryByText(/zur Lieferung vom/)).toBeNull();
    await userEvent.click(screen.getByRole("button", { name: t("articles.form.cancel") }));
    await waitFor(() => expect(router.state.location.pathname).toBe("/artikelverwaltung/artikel"));
  });
});
