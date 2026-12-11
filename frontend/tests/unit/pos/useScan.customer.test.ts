// Red until T078 (frontend/src/sections/pos/useScan.ts): the customer branch does not exist yet.
// Rules: spec US2-1 and US2-3, FR-022/FR-023, research R9; ui-routes.md "Kassa": a scan with the prefix 2147391 goes to
// the customer lookup and never to the article lookup; a wrong check digit follows the invalid-EAN path of 010.
//
// Assumed options (documented for the implementer, T078):
//   lookupCard(cardNumber) resolves to one of
//     { kind: "customer", customer: TillCustomer }   the card belongs to an active customer
//     { kind: "unknown" }                             404 unknownCard (or a deleted, anonymised or replaced card)
//     { kind: "inactive", displayName: string }       409 customerInactive
//   onCustomer(customer) is called once with the TillCustomer that the page links.
import { act, renderHook } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { useScan, type ScanOptions } from "../../../src/sections/pos/useScan";
import type { LookupResult } from "../../../src/sections/pos/types";
import { ERIKA, CARD_ERIKA, CARD_UNKNOWN, CARD_WRONG_CHECK } from "./customerTestUtils";
import { EAN_KERZE, KERZE } from "./posTestUtils";

type CardAnswer =
  | { kind: "customer"; customer: typeof ERIKA }
  | { kind: "unknown" }
  | { kind: "inactive"; displayName: string };

let lookup: ReturnType<typeof vi.fn<(input: string) => Promise<LookupResult>>>;
let lookupCard: ReturnType<typeof vi.fn<(cardNumber: string) => Promise<CardAnswer>>>;
let onAdd: ReturnType<typeof vi.fn<(article: unknown) => void>>;
let onSearch: ReturnType<typeof vi.fn<(q: string) => void>>;
let onCustomer: ReturnType<typeof vi.fn<(customer: typeof ERIKA) => void>>;

function setup(answer: CardAnswer = { kind: "customer", customer: ERIKA }) {
  lookup = vi.fn(() => Promise.resolve({ kind: "ean" } as LookupResult));
  lookupCard = vi.fn(() => Promise.resolve(answer));
  onAdd = vi.fn<(article: unknown) => void>();
  onSearch = vi.fn<(q: string) => void>();
  onCustomer = vi.fn<(customer: typeof ERIKA) => void>();
  const options = {
    lookup,
    onAdd,
    onSearch,
    lookupCard,
    onCustomer,
  } as unknown as ScanOptions;
  return renderHook(() => useScan(options));
}

beforeEach(() => {
  vi.clearAllMocks();
});

describe("scan of a customer card", () => {
  it("sends a valid card number of the customer range to the card lookup, not to the article lookup", async () => {
    const { result } = setup();
    await act(() => result.current.scan(CARD_ERIKA));
    expect(lookupCard).toHaveBeenCalledWith(CARD_ERIKA);
    expect(lookup).not.toHaveBeenCalled();
    expect(onAdd).not.toHaveBeenCalled();
  });

  it("normalises spaces and hyphens of the card number before the lookup", async () => {
    const { result } = setup();
    await act(() => result.current.scan("21473 91-000016"));
    expect(lookupCard).toHaveBeenCalledWith(CARD_ERIKA);
    expect(lookup).not.toHaveBeenCalled();
  });

  it("links the customer of the card and adds no article", async () => {
    const { result } = setup({ kind: "customer", customer: ERIKA });
    await act(() => result.current.scan(CARD_ERIKA));
    expect(onCustomer).toHaveBeenCalledTimes(1);
    expect(onCustomer).toHaveBeenCalledWith(ERIKA);
    expect(onAdd).not.toHaveBeenCalled();
    expect(onSearch).not.toHaveBeenCalled();
    expect(result.current.message).toBeNull();
  });

  it("reports a number that belongs to no customer with the German error and links nothing", async () => {
    const { result } = setup({ kind: "unknown" });
    await act(() => result.current.scan(CARD_UNKNOWN));
    expect(onCustomer).not.toHaveBeenCalled();
    expect(onAdd).not.toHaveBeenCalled();
    expect(result.current.message).toEqual({
      text: `Unbekannte Kundenkarte ${CARD_UNKNOWN}.`,
      advancedSearch: false,
    });
  });

  it("reports a deactivated customer by name and links nothing", async () => {
    const { result } = setup({ kind: "inactive", displayName: "Erika Muster" });
    await act(() => result.current.scan(CARD_ERIKA));
    expect(onCustomer).not.toHaveBeenCalled();
    expect(result.current.message).toEqual({
      text: "Kunde „Erika Muster“ ist deaktiviert.",
      advancedSearch: false,
    });
  });

  it("keeps article scans unchanged: a valid article EAN still goes to the article lookup", async () => {
    const { result } = setup();
    lookup.mockResolvedValueOnce({
      kind: "ean",
      match: { ...KERZE, customerDiscountEligible: true },
    });
    await act(() => result.current.scan(EAN_KERZE));
    expect(lookupCard).not.toHaveBeenCalled();
    expect(lookup).toHaveBeenCalledWith(EAN_KERZE);
  });
});

describe("scan with the customer prefix and a wrong check digit", () => {
  it("follows the invalid-EAN path: the search is prefilled with the text and nothing is linked", async () => {
    const { result } = setup();
    await act(() => result.current.scan(CARD_WRONG_CHECK));
    expect(lookupCard).not.toHaveBeenCalled();
    expect(lookup).not.toHaveBeenCalled();
    expect(onCustomer).not.toHaveBeenCalled();
    expect(onAdd).not.toHaveBeenCalled();
    expect(onSearch).toHaveBeenCalledWith(CARD_WRONG_CHECK);
  });
});
