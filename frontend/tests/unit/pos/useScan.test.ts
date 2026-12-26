// Red until T071 (frontend/src/sections/pos/useScan.ts): the hook is a stub that does nothing.
// Rules: research R9 (valid EAN → lookup; anything else → search dialog), spec FR-014–FR-016, ui-routes "Sales screen".
import { act, renderHook } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { useScan } from "../../../src/sections/pos/useScan";
import type { LookupResult, PosArticle } from "../../../src/sections/pos/types";

const KERZE: PosArticle = {
  id: "0195f6a0-0000-7000-8000-0000000000d1",
  name: "Stumpenkerze rot",
  manufacturerNumber: null,
  vendor: { id: "00000000-0000-0000-0000-0000000000a1", name: "Dekowelt", isActive: true },
  categoryDisplayName: "Kerzen",
  isActive: true,
  eans: ["4006381333931"],
  mainEan: "4006381333931",
  stockTotal: 4,
  customerDiscountEligible: true,
  isCommission: false,
  sellingPrice: 9.9,
};

let lookup: ReturnType<typeof vi.fn<(input: string) => Promise<LookupResult>>>;
let onAdd: ReturnType<typeof vi.fn<(article: PosArticle) => void>>;
let onSearch: ReturnType<typeof vi.fn<(q: string) => void>>;

function setup(answer: LookupResult = { kind: "ean" }) {
  lookup = vi.fn(() => Promise.resolve(answer));
  onAdd = vi.fn<(article: PosArticle) => void>();
  onSearch = vi.fn<(q: string) => void>();
  return renderHook(() => useScan({ lookup, onAdd, onSearch }));
}

beforeEach(() => {
  vi.clearAllMocks();
});

describe("scan classification", () => {
  it("removes spaces and hyphens before the lookup", async () => {
    const { result } = setup({ kind: "ean", match: KERZE });
    await act(() => result.current.scan("4006-3813 33931"));
    expect(lookup).toHaveBeenCalledWith("4006381333931");
  });

  it("adds the one active article of a valid EAN", async () => {
    const { result } = setup({ kind: "ean", match: KERZE });
    await act(() => result.current.scan("4006381333931"));
    expect(onAdd).toHaveBeenCalledTimes(1);
    expect(onAdd).toHaveBeenCalledWith(
      expect.objectContaining({ id: KERZE.id, sellingPrice: 9.9 }),
    );
    expect(result.current.message).toBeNull();
    expect(onSearch).not.toHaveBeenCalled();
  });

  it("refuses a deactivated article and names it, adding nothing", async () => {
    const { result } = setup({ kind: "ean", match: { ...KERZE, isActive: false } });
    await act(() => result.current.scan("4006381333931"));
    expect(onAdd).not.toHaveBeenCalled();
    expect(result.current.message).toEqual({
      text: "Stumpenkerze rot ist deaktiviert und kann nicht verkauft werden.",
      advancedSearch: false,
    });
  });

  it("reports a valid EAN without an article with the scanned value and offers Erweiterte Suche", async () => {
    const { result } = setup({ kind: "ean" });
    await act(() => result.current.scan("4006381333931"));
    expect(onAdd).not.toHaveBeenCalled();
    expect(result.current.message).toEqual({
      text: "Kein Artikel mit der EAN 4006381333931.",
      advancedSearch: true,
    });
  });

  it("hands a text that is no valid EAN to the search, without a lookup and without adding", async () => {
    const { result } = setup({ kind: "ean", match: KERZE });
    await act(() => result.current.scan("Duftkerze"));
    expect(lookup).not.toHaveBeenCalled();
    expect(onSearch).toHaveBeenCalledWith("Duftkerze");
    expect(onAdd).not.toHaveBeenCalled();
  });

  it("treats digits with a wrong check digit or a wrong length as text for the search", async () => {
    const { result } = setup({ kind: "ean", match: KERZE });
    await act(() => result.current.scan("4006381333932"));
    await act(() => result.current.scan("12345"));
    expect(lookup).not.toHaveBeenCalled();
    expect(onSearch).toHaveBeenNthCalledWith(1, "4006381333932");
    expect(onSearch).toHaveBeenNthCalledWith(2, "12345");
    expect(onAdd).not.toHaveBeenCalled();
  });
});
