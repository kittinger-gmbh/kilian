import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../../src/i18n/de";
import { setViewport } from "../../shellTestUtils";
import { json, renderAt } from "../../detailsTestUtils";

// Contract: ui-routes.md "Admin: „Kartenterminal hinzufügen“ dialog". Steps as an ordered list, Name and Kopplungscode
// (uppercase, monospace, autocomplete off). Errors per code: pairingCodeInvalid at the code field, duplicate at the name
// field, terminalOffline / serviceUnavailable / configuration in the dialog. Busy text "Wird gekoppelt …".

const theke = {
  id: "t1",
  name: "Solo Theke",
  status: "online",
  isActive: true,
  menuLock: { active: true, state: "active", error: null },
  registers: [],
  etag: '"1"',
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

const posts = () =>
  fetchMock.mock.calls.filter(
    ([url, init]) => String(url) === "/api/card-terminals" && init?.method === "POST",
  );

async function openDialog() {
  await userEvent.click(await screen.findByRole("button", { name: t("cardTerminals.add") }));
  return screen.findByRole("dialog");
}

async function fill(name: string, code: string) {
  await userEvent.type(screen.getByRole("textbox", { name: t("cardTerminals.field.name") }), name);
  await userEvent.type(screen.getByRole("textbox", { name: t("cardTerminals.field.code") }), code);
}

describe("Kartenterminal hinzufügen (admin)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
    serve((method, path) => {
      if (method === "GET" && path === "/api/card-terminals") return json(200, [theke]);
      return new Response(null, { status: 404 });
    });
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the three pairing steps in order and the two fields", async () => {
    renderAt("/admin/kartenterminals");
    const dialog = await openDialog();

    const steps = within(dialog)
      .getAllByRole("listitem")
      .map((item) => item.textContent?.trim());
    expect(steps).toEqual([
      t("cardTerminals.add.step1"),
      t("cardTerminals.add.step2"),
      t("cardTerminals.add.step3"),
    ]);
    const code = within(dialog).getByRole("textbox", { name: t("cardTerminals.field.code") });
    expect(code.getAttribute("autocomplete")).toBe("off");
  });

  it("pairs with the code in uppercase and opens the details page with the status message", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/card-terminals") return json(200, [theke]);
      if (method === "POST" && path === "/api/card-terminals")
        return json(
          201,
          { ...theke, menuLock: { active: true, state: "active", error: null } },
          { ETag: '"1"' },
        );
      if (method === "GET" && path === "/api/card-terminals/t1")
        return json(200, { ...theke, deviceModel: "SumUp Solo" }, { ETag: '"1"' });
      if (method === "GET" && path === "/api/card-terminals/t1/history") return json(200, []);
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/kartenterminals");
    const dialog = await openDialog();
    await fill("Solo Theke", "test0001");

    await userEvent.click(
      within(dialog).getByRole("button", { name: t("cardTerminals.add.submit") }),
    );

    await waitFor(() => expect(posts()).toHaveLength(1));
    const body = JSON.parse((posts()[0]![1] as RequestInit).body as string);
    expect(body).toEqual({ name: "Solo Theke", pairingCode: "TEST0001" });
    expect(await screen.findByText(t("cardTerminals.paired", { name: "Solo Theke" }))).toBeTruthy();
  });

  it.each([
    ["active", "active", null, false],
    ["unavailable", "unavailable", null, false],
    ["unknown", "unknown", "readerOffline", true],
  ])(
    "pairing with a %s lock %s the note about the lock check",
    async (state, _label, error, hasNote) => {
      serve((method, path) => {
        if (method === "GET" && path === "/api/card-terminals") return json(200, [theke]);
        if (method === "POST" && path === "/api/card-terminals")
          return json(
            201,
            { ...theke, menuLock: { active: state === "active", state, error } },
            { ETag: '"1"' },
          );
        if (method === "GET" && path === "/api/card-terminals/t1")
          return json(200, { ...theke, deviceModel: "SumUp Solo" }, { ETag: '"1"' });
        if (method === "GET" && path === "/api/card-terminals/t1/history") return json(200, []);
        return new Response(null, { status: 404 });
      });
      renderAt("/admin/kartenterminals");
      const dialog = await openDialog();
      await fill("Solo Theke", "TEST0001");
      await userEvent.click(
        within(dialog).getByRole("button", { name: t("cardTerminals.add.submit") }),
      );

      const bar = (
        await screen.findByText(new RegExp(t("cardTerminals.paired", { name: "Solo Theke" })))
      ).closest("[data-tone]") as HTMLElement;
      expect(bar.textContent).toContain("Kartenterminal Solo Theke gekoppelt.");
      expect(
        bar.textContent?.includes("Menüsperre konnte nicht geprüft werden, siehe Details."),
      ).toBe(hasNote);
      expect(bar.getAttribute("data-tone")).toBe("success");
    },
  );

  it("shows the expired code error at the code field", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/card-terminals") return json(200, [theke]);
      if (method === "POST") return json(409, { status: 409, code: "pairingCodeInvalid" });
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/kartenterminals");
    const dialog = await openDialog();
    await fill("Solo Neu", "TEST0002");

    await userEvent.click(
      within(dialog).getByRole("button", { name: t("cardTerminals.add.submit") }),
    );

    const code = within(dialog).getByRole("textbox", { name: t("cardTerminals.field.code") });
    expect(
      await within(dialog).findByText(t("cardTerminals.error.pairingCodeInvalid")),
    ).toBeTruthy();
    expect(code.getAttribute("aria-invalid")).toBe("true");
  });

  it("shows a duplicate name at the name field", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/card-terminals") return json(200, [theke]);
      if (method === "POST") return json(400, { status: 400, errors: { name: ["duplicate"] } });
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/kartenterminals");
    const dialog = await openDialog();
    await fill("Solo Theke", "TEST0001");

    await userEvent.click(
      within(dialog).getByRole("button", { name: t("cardTerminals.add.submit") }),
    );

    expect(await within(dialog).findByText(t("cardTerminals.error.name.duplicate"))).toBeTruthy();
  });

  it("shows an offline terminal as a message in the dialog", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/card-terminals") return json(200, [theke]);
      if (method === "POST") return json(409, { status: 409, code: "terminalOffline" });
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/kartenterminals");
    const dialog = await openDialog();
    await fill("Solo Neu", "TEST0001");

    await userEvent.click(
      within(dialog).getByRole("button", { name: t("cardTerminals.add.submit") }),
    );

    expect(await within(dialog).findByText(t("cardTerminals.error.terminalOffline"))).toBeTruthy();
  });

  it("shows the busy text while the pairing runs", async () => {
    let answer: (response: Response) => void = () => {};
    serve((method, path) => {
      if (method === "GET" && path === "/api/card-terminals") return json(200, [theke]);
      if (method === "POST")
        return new Promise<Response>((resolve) => {
          answer = resolve;
        });
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/kartenterminals");
    const dialog = await openDialog();
    await fill("Solo Neu", "TEST0001");

    await userEvent.click(
      within(dialog).getByRole("button", { name: t("cardTerminals.add.submit") }),
    );

    expect(
      await within(dialog).findByRole("button", { name: t("cardTerminals.add.submitting") }),
    ).toBeTruthy();
    answer(json(409, { status: 409, code: "serviceUnavailable" }));
    expect(
      await within(dialog).findByText(t("cardTerminals.error.serviceUnavailable")),
    ).toBeTruthy();
  });

  it("has no accessibility violations", async () => {
    renderAt("/admin/kartenterminals");
    await openDialog();

    const results = await axe(document.body);
    expect(results.violations).toEqual([]);
  });
});
