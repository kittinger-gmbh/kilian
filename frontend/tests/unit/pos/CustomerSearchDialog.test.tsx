// Red until T079 (frontend/src/sections/pos/CustomerSearchDialog.tsx) exists: the import fails today.
// Contract: specs/015-customer-management/contracts/ui-routes.md "Kassa" (field, results, Enter, Escape), openapi
// `searchCustomers` (POST /api/customers/search with { term }, at most 20, slim `TillCustomer`), spec US2-4, FR-024.
import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { CustomerSearchDialog } from "../../../src/sections/pos/CustomerSearchDialog";
import { ERIKA, MAX, postsTo, problem, serveTill } from "./customerTestUtils";
import { json, renderWithAuth } from "./posTestUtils";

const FIELD_LABEL = "Name, Adresse, E-Mail, Telefon oder Kartennummer";

/** The search answer as the server sends it, plus private fields a faulty server might add (they must not be shown). */
const leaking = (customer: typeof ERIKA) => ({
  ...customer,
  email: "erika.muster@example.test",
  phone: "030 1234567",
  street: "Lindenstraße 4",
});

function renderDialog(options: { open?: boolean } = {}) {
  const onPick = vi.fn();
  const onClose = vi.fn();
  renderWithAuth(
    <CustomerSearchDialog open={options.open ?? true} onPick={onPick} onClose={onClose} />,
  );
  return { onPick, onClose };
}

const field = () => screen.getByLabelText(FIELD_LABEL);

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("CustomerSearchDialog", () => {
  it("opens as Kunde suchen with the one field for every attribute", () => {
    serveTill();
    renderDialog();
    expect(screen.getByRole("dialog", { name: "Kunde suchen" })).toBeTruthy();
    expect(field()).toBeTruthy();
  });

  it("searches after a short pause, with one request for the typed term", async () => {
    const user = userEvent.setup();
    const fetchMock = serveTill({ search: () => json(200, [leaking(ERIKA)]) });
    renderDialog();
    expect(postsTo(fetchMock, "/api/customers/search")).toEqual([]);

    await user.type(field(), "Muster");
    await screen.findByText("Erika Muster");
    const requests = postsTo(fetchMock, "/api/customers/search");
    expect(requests).toHaveLength(1);
    expect(requests[0]).toEqual({ term: "Muster" });
  });

  it("lists each result with name, PLZ and Ort, card number and level", async () => {
    const user = userEvent.setup();
    serveTill({ search: () => json(200, [ERIKA, MAX]) });
    renderDialog();
    await user.type(field(), "a");

    const erika = await screen.findByRole("button", { name: /Erika Muster/ });
    expect(erika.textContent).toContain("10115 Berlin");
    expect(erika.textContent).toContain("2147391000016");
    expect(erika.textContent).toContain("Stammkunde");
    expect(erika.textContent).toContain("10 %");

    const max = screen.getByRole("button", { name: /Max Beispiel/ });
    expect(max.textContent).toContain("20095 Hamburg");
    expect(max.textContent).toContain("Vielkunde");
  });

  it("never shows email, phone or street, even when the answer carries them", async () => {
    const user = userEvent.setup();
    serveTill({ search: () => json(200, [leaking(ERIKA)]) });
    renderDialog();
    await user.type(field(), "Muster");
    await screen.findByText("Erika Muster");

    const text = document.body.textContent ?? "";
    expect(text).not.toContain("erika.muster@example.test");
    expect(text).not.toContain("030 1234567");
    expect(text).not.toContain("Lindenstraße 4");
  });

  it("picks the first result with Enter", async () => {
    const user = userEvent.setup();
    serveTill({ search: () => json(200, [ERIKA, MAX]) });
    const { onPick } = renderDialog();
    await user.type(field(), "a");
    await screen.findByRole("button", { name: /Max Beispiel/ });

    await user.type(field(), "{Enter}");
    expect(onPick).toHaveBeenCalledTimes(1);
    expect(onPick).toHaveBeenCalledWith(expect.objectContaining({ id: ERIKA.id }));
  });

  it("picks a row with a click and passes the customer on", async () => {
    const user = userEvent.setup();
    serveTill({ search: () => json(200, [ERIKA]) });
    const { onPick } = renderDialog();
    await user.type(field(), "Muster");
    await user.click(await screen.findByRole("button", { name: /Erika Muster/ }));
    expect(onPick).toHaveBeenCalledWith(
      expect.objectContaining({ id: ERIKA.id, cardNumber: ERIKA.cardNumber }),
    );
  });

  it("closes with Escape and picks nothing", async () => {
    const user = userEvent.setup();
    serveTill();
    const { onPick, onClose } = renderDialog();
    await user.click(field());
    await user.keyboard("{Escape}");
    expect(onClose).toHaveBeenCalledTimes(1);
    expect(onPick).not.toHaveBeenCalled();
  });

  it("shows the refusal of the search in the dialog and keeps it open", async () => {
    const user = userEvent.setup();
    serveTill({ search: () => problem(500, "unexpected") });
    const { onPick } = renderDialog();
    await user.type(field(), "Muster");
    expect(await screen.findByRole("alert")).toBeTruthy();
    expect(screen.getByRole("dialog", { name: "Kunde suchen" })).toBeTruthy();
    expect(onPick).not.toHaveBeenCalled();
  });
});

describe("CustomerSearchDialog: results are current", () => {
  it("replaces the results when the term changes", async () => {
    const user = userEvent.setup();
    serveTill({
      search: (term) => json(200, term === "Muster" ? [ERIKA] : [MAX]),
    });
    renderDialog();
    await user.type(field(), "Muster");
    await screen.findByRole("button", { name: /Erika Muster/ });
    await user.clear(field());
    await user.type(field(), "Beispiel");
    await waitFor(() => expect(screen.queryByRole("button", { name: /Erika Muster/ })).toBeNull());
    expect(screen.getByRole("button", { name: /Max Beispiel/ })).toBeTruthy();
  });
});
