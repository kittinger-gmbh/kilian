import { MemoryRouter, Route, Routes } from "react-router";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import MovementReasonDetailsPage from "../../../src/sections/admin/movementReasons/MovementReasonDetailsPage";
import MovementReasonsPage from "../../../src/sections/admin/movementReasons/MovementReasonsPage";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { allPermissions, setViewport } from "../shellTestUtils";

// Assumed contract (implemented by T032, texts from contracts/ui-routes.md#admin-lagerorte-and-bewegungsgründe):
//   - `MovementReasonsPage` is the default export of sections/admin/movementReasons/MovementReasonsPage.tsx and uses
//     GET/POST /api/movement-reasons, PUT …/{id}, PUT …/{id}/active, DELETE …/{id}, GET …/{id}/history.
//   - Fixed reasons (`fixedKind` not null) show the badge "Fest" and no row actions. Their muted note is
//     "Wird vom System verwaltet." and "—" in the column "Erlaubt bei Korrekturen".
//   - The Admin-created reasons carry `correctionDirection` (`both`, `increase`, `decrease`): a column, a radio group
//     "Erlaubt bei Korrekturen" in the dialog (default "Erhöhen und verringern (+/−)") and a field on the details page.
//   - Headings and labels: "Bewegungsgründe", "Bewegungsgründe suchen", "Neuer Bewegungsgrund", "Bewegungsgrund bearbeiten".
//   - Refusals: `fixedReason` ("„{name}“ ist ein fester Bewegungsgrund und kann nicht geändert oder gelöscht werden."),
//     `inUse` and `duplicate` as in the "Messages" table; they are shown in the status alert region.

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;
const user: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: allPermissions,
};

type FixedKind = "purchase" | "sale" | "transfer" | "reversal" | null;

type Direction = "both" | "increase" | "decrease";

interface Reason {
  id: string;
  name: string;
  isActive: boolean;
  fixedKind: FixedKind;
  correctionDirection: Direction;
  etag: string;
}

const fetchMock = vi.fn();
let reasons: Reason[];

function json(status: number, body: unknown, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });
}

const reason = (
  id: string,
  name: string,
  fixedKind: FixedKind = null,
  correctionDirection: Direction = "both",
): Reason => ({
  id,
  name,
  isActive: true,
  fixedKind,
  correctionDirection,
  etag: `"${id.replace(/\D/g, "").slice(-16).padStart(16, "0")}"`,
});

const problem = (status: number, body: Record<string, unknown>) =>
  new Response(JSON.stringify({ status, ...body }), {
    status,
    headers: { "Content-Type": "application/problem+json" },
  });

const FIXED: Reason[] = [
  reason("00000000-0000-7000-8000-000000000001", "Einkauf", "purchase"),
  reason("00000000-0000-7000-8000-000000000002", "Verkauf", "sale"),
  reason("00000000-0000-7000-8000-000000000003", "Umlagerung", "transfer"),
  reason("00000000-0000-7000-8000-000000000004", "Storno", "reversal"),
];

function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    if (url === "/api/movement-reasons" && method === "POST") {
      const body = JSON.parse(init!.body as string) as {
        name: string;
        correctionDirection?: Direction;
      };
      const created = reason(
        `00000000-0000-0000-0000-00000000010${reasons.length}`,
        body.name.trim(),
        null,
        body.correctionDirection,
      );
      reasons.push(created);
      return Promise.resolve(json(201, created, { ETag: created.etag }));
    }
    if (url === "/api/movement-reasons") {
      return Promise.resolve(json(200, reasons));
    }
    const removed = /^\/api\/movement-reasons\/([^/]+)$/.exec(url);
    if (removed && method === "DELETE") {
      reasons = reasons.filter((r) => r.id !== removed[1]);
      return Promise.resolve(new Response(null, { status: 204 }));
    }
    if (/\/history$/.test(url)) {
      return Promise.resolve(json(200, []));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

function renderPage() {
  const client = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    loginRedirect: vi.fn(),
  } as unknown as AuthClient;
  return render(
    <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
      <SessionContext.Provider value={{ user, reload: async () => {} }}>
        <MemoryRouter>
          <MovementReasonsPage />
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

const rowOf = (name: string) =>
  within(screen.getByRole("table"))
    .getAllByRole("row")
    .find((row) => within(row).queryByRole("rowheader", { name: new RegExp(`^${name}`) }))!;

describe("MovementReasonsPage", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    reasons = [reason("00000000-0000-0000-0000-000000000020", "Bruch"), ...FIXED];
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });

  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("marks the four fixed reasons with the badge Fest and their notes, and gives them no actions", async () => {
    renderPage();
    await screen.findByRole("table");

    for (const name of ["Einkauf", "Verkauf", "Umlagerung", "Storno"]) {
      const row = rowOf(name);
      expect(within(row).getByText("Fest")).toBeTruthy();
      expect(within(row).getByText("Wird vom System verwaltet.")).toBeTruthy();
      expect(within(row).getByText("—")).toBeTruthy();
      expect(within(row).queryAllByRole("button")).toEqual([]);
    }

    const bruch = rowOf("Bruch");
    expect(within(bruch).queryByText("Fest")).toBeNull();
    expect(within(bruch).getByRole("button", { name: "Bruch bearbeiten" })).toBeTruthy();
  });

  it("shows the allowed correction direction of each Admin-created reason in its column", async () => {
    reasons = [
      reason("00000000-0000-0000-0000-000000000020", "Bruch", null, "decrease"),
      reason("00000000-0000-0000-0000-000000000021", "Fund", null, "increase"),
      reason("00000000-0000-0000-0000-000000000022", "Inventur"),
      ...FIXED,
    ];
    renderPage();
    await screen.findByRole("table");

    expect(screen.getByRole("columnheader", { name: "Erlaubt bei Korrekturen" })).toBeTruthy();
    expect(within(rowOf("Bruch")).getByText("Nur verringern (−)")).toBeTruthy();
    expect(within(rowOf("Fund")).getByText("Nur erhöhen (+)")).toBeTruthy();
    expect(within(rowOf("Inventur")).getByText("Erhöhen und verringern (+/−)")).toBeTruthy();
  });

  it("offers the three directions as radios, preselects both and sends the chosen one", async () => {
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: "Neuer Bewegungsgrund" }));
    const dialog = screen.getByRole("dialog", { name: "Neuer Bewegungsgrund" });
    const group = within(dialog).getByRole("group", { name: "Erlaubt bei Korrekturen" });

    expect(
      (
        within(group).getByRole("radio", {
          name: "Erhöhen und verringern (+/−)",
        }) as HTMLInputElement
      ).checked,
    ).toBe(true);
    expect(within(group).getAllByRole("radio")).toHaveLength(3);

    await userEvent.type(within(dialog).getByRole("textbox", { name: "Name" }), "Schwund");
    await userEvent.click(within(group).getByRole("radio", { name: "Nur verringern (−)" }));
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    await waitFor(() =>
      expect(within(rowOf("Schwund")).getByText("Nur verringern (−)")).toBeTruthy(),
    );
    const post = fetchMock.mock.calls.find((call) => call[1]?.method === "POST");
    expect(JSON.parse(String(post?.[1]?.body))).toEqual({
      name: "Schwund",
      correctionDirection: "decrease",
    });
  });

  it("starts the edit dialog with the stored direction and sends the changed one", async () => {
    reasons = [reason("00000000-0000-0000-0000-000000000020", "Bruch", null, "decrease"), ...FIXED];
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (
        url === "/api/movement-reasons/00000000-0000-0000-0000-000000000020" &&
        init?.method === "PUT"
      ) {
        return Promise.resolve(json(200, reasons[0], { ETag: reasons[0]!.etag }));
      }
      return Promise.resolve(json(200, reasons));
    });
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: "Bruch bearbeiten" }));
    const dialog = screen.getByRole("dialog", { name: "Bewegungsgrund bearbeiten" });

    expect(
      (within(dialog).getByRole("radio", { name: "Nur verringern (−)" }) as HTMLInputElement)
        .checked,
    ).toBe(true);
    await userEvent.click(within(dialog).getByRole("radio", { name: "Nur erhöhen (+)" }));
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    await waitFor(() => {
      const put = fetchMock.mock.calls.find((call) => call[1]?.method === "PUT");
      expect(JSON.parse(String(put?.[1]?.body))).toEqual({
        name: "Bruch",
        correctionDirection: "increase",
      });
    });
  });

  it("adds a reason, shows it in the list and announces it", async () => {
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: "Neuer Bewegungsgrund" }));
    const dialog = screen.getByRole("dialog", { name: "Neuer Bewegungsgrund" });

    await userEvent.type(within(dialog).getByRole("textbox", { name: "Name" }), "Schwund");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    await waitFor(() =>
      expect(screen.queryByRole("dialog", { name: "Neuer Bewegungsgrund" })).toBeNull(),
    );
    expect(screen.getByRole("status").textContent).toContain("Schwund");
    expect(rowOf("Schwund")).toBeTruthy();
  });

  it("refuses a name that exists in another capitalisation with the duplicate message", async () => {
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (url === "/api/movement-reasons" && init?.method === "POST") {
        return Promise.resolve(
          problem(409, { title: "Conflict", errors: { name: ["duplicate"] } }),
        );
      }
      return Promise.resolve(json(200, reasons));
    });
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: "Neuer Bewegungsgrund" }));
    const dialog = screen.getByRole("dialog", { name: "Neuer Bewegungsgrund" });

    await userEvent.type(within(dialog).getByRole("textbox", { name: "Name" }), "einkauf");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    expect(
      await within(dialog).findByText("Es gibt bereits einen Bewegungsgrund „einkauf“."),
    ).toBeTruthy();
  });

  it("deletes an Admin reason after confirmation", async () => {
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: "Bruch löschen" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Bewegungsgrund löschen?" });

    await userEvent.click(within(dialog).getByRole("button", { name: "Endgültig löschen" }));

    await waitFor(() => expect(screen.getByRole("status").textContent).toContain("Bruch"));
    expect(screen.queryByRole("rowheader", { name: /^Bruch/ })).toBeNull();
  });

  it("explains a refused change of a fixed reason with the fixedReason message", async () => {
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (init?.method === "DELETE") {
        return Promise.resolve(problem(409, { code: "fixedReason", title: "Conflict" }));
      }
      return Promise.resolve(json(200, reasons));
    });
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: "Bruch löschen" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Bewegungsgrund löschen?" });

    await userEvent.click(within(dialog).getByRole("button", { name: "Endgültig löschen" }));

    await waitFor(() =>
      expect(screen.getByRole("alert").textContent).toContain(
        "„Bruch“ ist ein fester Bewegungsgrund und kann nicht geändert oder gelöscht werden.",
      ),
    );
  });

  it("has no axe violations on the page", async () => {
    const { container } = renderPage();
    await screen.findByRole("table");

    expect((await axe(container)).violations).toEqual([]);
  });
});

describe("MovementReasonDetailsPage", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    vi.stubGlobal("fetch", fetchMock);
    fetchMock.mockImplementation((url: string) => {
      if (/\/history$/.test(url)) {
        return Promise.resolve(json(200, []));
      }
      return Promise.resolve(
        json(
          200,
          {
            id: "00000000-0000-7000-8000-000000000001",
            name: "Einkauf",
            isActive: true,
            fixedKind: "purchase",
            correctionDirection: "both",
            etag: '"0000000000000001"',
            created: { at: "2026-03-14T09:26:53Z", by: null },
            lastChanged: { at: "2026-03-14T09:26:53Z", by: null },
          },
          { ETag: '"0000000000000001"' },
        ),
      );
    });
  });

  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the name, the status Fest and the history of a fixed reason", async () => {
    const client = {
      acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
      loginRedirect: vi.fn(),
    } as unknown as AuthClient;
    const { container } = render(
      <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
        <SessionContext.Provider value={{ user, reload: async () => {} }}>
          <MemoryRouter
            initialEntries={["/admin/bewegungsgruende/00000000-0000-7000-8000-000000000001"]}
          >
            <Routes>
              <Route path="/admin/bewegungsgruende/:id" element={<MovementReasonDetailsPage />} />
            </Routes>
          </MemoryRouter>
        </SessionContext.Provider>
      </AuthContext.Provider>,
    );

    expect(await screen.findByRole("heading", { level: 1, name: /Einkauf/ })).toBeTruthy();
    expect(screen.getByText("Fest")).toBeTruthy();
    expect(screen.getByText("Wird vom System verwaltet.")).toBeTruthy();
    expect(screen.getByText("Status")).toBeTruthy();
    expect(screen.getByRole("heading", { name: "Verlauf" })).toBeTruthy();
    expect((await axe(container)).violations).toEqual([]);
  });
});

describe("MovementReasonDetailsPage of an Admin-created reason", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    vi.stubGlobal("fetch", fetchMock);
    fetchMock.mockImplementation((url: string) => {
      if (/\/history$/.test(url)) {
        return Promise.resolve(
          json(200, [
            {
              id: "h1",
              event: "Changed",
              occurredAt: "2026-03-14T10:00:00Z",
              actorName: "Erika Muster",
              changes: [{ field: "correctionDirection", old: "both", new: "decrease" }],
            },
          ]),
        );
      }
      return Promise.resolve(
        json(
          200,
          {
            id: "00000000-0000-0000-0000-000000000020",
            name: "Bruch",
            isActive: true,
            fixedKind: null,
            correctionDirection: "decrease",
            etag: '"0000000000000020"',
            created: { at: "2026-03-14T09:26:53Z", by: "Erika Muster" },
            lastChanged: { at: "2026-03-14T10:00:00Z", by: "Erika Muster" },
          },
          { ETag: '"0000000000000020"' },
        ),
      );
    });
  });

  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the allowed direction and its change in the history", async () => {
    const client = {
      acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
      loginRedirect: vi.fn(),
    } as unknown as AuthClient;
    render(
      <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
        <SessionContext.Provider value={{ user, reload: async () => {} }}>
          <MemoryRouter
            initialEntries={["/admin/bewegungsgruende/00000000-0000-0000-0000-000000000020"]}
          >
            <Routes>
              <Route path="/admin/bewegungsgruende/:id" element={<MovementReasonDetailsPage />} />
            </Routes>
          </MemoryRouter>
        </SessionContext.Provider>
      </AuthContext.Provider>,
    );

    await screen.findByRole("heading", { level: 1, name: /Bruch/ });
    expect(screen.getByText("Erlaubt bei Korrekturen")).toBeTruthy();
    expect(screen.getAllByText("Nur verringern (−)").length).toBeGreaterThan(0);
    // The history arrives with its own request after the details.
    expect(await screen.findByText("Erhöhen und verringern (+/−)")).toBeTruthy();
  });
});
