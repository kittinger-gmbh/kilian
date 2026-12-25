// Feature 012 (T098): the table "Jahresbelege" of the Fiskalisierung tab: "Als geprüft markieren" on each yearly receipt
// that is not checked yet (`PUT …/fiscal/yearly-receipts/{transactionId}/checked`), the stamp of a checked one. The info text
// with the 15 February deadline is the warning `yearlyReceiptUnchecked`. Contract: ui-routes.md "Admin: Kassa › Fiskalisierung"
// section "Betrieb" and openapi `markYearlyReceiptChecked`.
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, describe, expect, it, vi } from "vitest";
import { FiscalYearly } from "../../../src/sections/admin/registers/fiscal/FiscalYearly";
import type { RegisterFiscal } from "../../../src/sections/admin/registers/fiscal/useRegisterFiscal";
import { t } from "../../../src/i18n/de";
import { json, renderWithAuth } from "../pos/posTestUtils";

const id = "r1";
const TX = "0195f6a0-0000-7000-8000-0000000000c1";
const TX_UNCHECKED = "0195f6a0-0000-7000-8000-0000000000c2";
const CHECK_PATH = `/api/registers/${id}/fiscal/yearly-receipts/${TX_UNCHECKED}/checked`;

const yearly = [
  {
    transactionId: TX,
    year: 2025,
    receiptNumber: "KASSA-40",
    checked: { at: "2026-02-10T08:00:00Z", by: "Erika Muster" },
  },
  {
    transactionId: TX_UNCHECKED,
    year: 2026,
    receiptNumber: null,
    checked: null,
  },
];

const fetchMock = vi.fn();
function serve(answer: (method: string, path: string) => Response | undefined) {
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const path = new URL(String(input), "http://localhost").pathname;
    const method = init?.method ?? "GET";
    return Promise.resolve(answer(method, path) ?? new Response(null, { status: 404 }));
  });
  vi.stubGlobal("fetch", fetchMock);
}

const calls = (method: string, path: string) =>
  fetchMock.mock.calls.filter(
    ([input, init]) =>
      ((init as RequestInit | undefined)?.method ?? "GET") === method &&
      new URL(String(input), "http://localhost").pathname === path,
  );

afterEach(() => {
  vi.unstubAllGlobals();
  fetchMock.mockReset();
});

function renderYearly(
  overrides: { onChanged?: () => void; onMessage?: (message: unknown) => void } = {},
) {
  const onChanged = overrides.onChanged ?? vi.fn();
  const onMessage = overrides.onMessage ?? vi.fn();
  const view = renderWithAuth(
    <FiscalYearly
      registerId={id}
      fiscal={{ yearlyReceipts: yearly } as unknown as RegisterFiscal}
      onChanged={onChanged}
      onMessage={onMessage}
    />,
  );
  return { ...view, onChanged, onMessage };
}

describe("Jahresbelege (Fiskalisierung tab)", () => {
  it("lists the yearly receipts with number and check; only the unchecked one offers the check", () => {
    serve(() => undefined);
    renderYearly();

    const table = screen.getByRole("table", { name: "Jahresbelege" });
    const rows = within(table).getAllByRole("row");
    expect(within(rows[1] as HTMLElement).getByText("2025")).toBeTruthy();
    expect(within(rows[1] as HTMLElement).getByText("KASSA-40")).toBeTruthy();
    expect(within(rows[1] as HTMLElement).getByText("Erika Muster", { exact: false })).toBeTruthy();
    expect(within(rows[1] as HTMLElement).queryByRole("button")).toBeNull();
    expect(within(rows[2] as HTMLElement).getByText("2026")).toBeTruthy();
    expect(
      within(rows[2] as HTMLElement).getByRole("button", { name: t("fiscal.yearly.markChecked") }),
    ).toBeTruthy();
  });

  it("shows no section without yearly receipts", () => {
    serve(() => undefined);
    renderWithAuth(
      <FiscalYearly
        registerId={id}
        fiscal={{ yearlyReceipts: [] } as unknown as RegisterFiscal}
        onChanged={vi.fn()}
        onMessage={vi.fn()}
      />,
    );

    expect(screen.queryByRole("table", { name: "Jahresbelege" })).toBeNull();
  });

  it("'Als geprüft markieren' stamps the receipt once and reloads the tab", async () => {
    const user = userEvent.setup();
    serve((method, path) =>
      method === "PUT" && path === CHECK_PATH ? json(200, { yearlyReceipts: [] }) : undefined,
    );
    const { onChanged } = renderYearly();

    await user.click(screen.getByRole("button", { name: t("fiscal.yearly.markChecked") }));

    await waitFor(() => expect(onChanged).toHaveBeenCalledTimes(1));
    expect(calls("PUT", CHECK_PATH)).toHaveLength(1);
  });

  it("a failed check reports an error and does not reload the tab", async () => {
    const user = userEvent.setup();
    serve((method, path) =>
      method === "PUT" && path === CHECK_PATH ? new Response(null, { status: 500 }) : undefined,
    );
    const { onChanged, onMessage } = renderYearly();

    await user.click(screen.getByRole("button", { name: t("fiscal.yearly.markChecked") }));

    await waitFor(() =>
      expect(onMessage).toHaveBeenCalledWith({ tone: "error", text: t("fiscal.actionFailed") }),
    );
    expect(onChanged).not.toHaveBeenCalled();
  });

  it("has no axe violations", async () => {
    serve(() => undefined);
    const { container } = renderYearly();

    expect((await axe(container)).violations).toEqual([]);
  });
});
