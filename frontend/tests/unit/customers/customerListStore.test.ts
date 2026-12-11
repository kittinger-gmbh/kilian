import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { useCustomerListStore } from "../../../src/sections/customers/customerListStore";

// Contract (specs/015-customer-management/contracts/ui-routes.md, "Customer list"; FR-003):
//   - The list filters, the sort and the switch "Deaktivierte anzeigen" live in a module-level store.
//   - They survive an unmount and a remount (going to a customer's details and back).
//   - `reset()` (button "Filter zurücksetzen") clears every filter, the switch and the sort (back to Name ascending).
//   - Nothing is written to the address, `localStorage` or `sessionStorage`; only `page` may be in the address.

beforeEach(() => {
  const { result, unmount } = renderHook(() => useCustomerListStore());
  act(() => result.current.reset());
  unmount();
});

afterEach(() => {
  vi.restoreAllMocks();
});

describe("customerListStore (FR-003)", () => {
  it("starts with no filters, the switch off and the sort Name ascending", () => {
    const { result } = renderHook(() => useCustomerListStore());

    expect(result.current.filters).toEqual({
      name: "",
      address: "",
      email: "",
      phone: "",
      cardNumber: "",
      discountLevel: "",
    });
    expect(result.current.includeInactive).toBe(false);
    expect(result.current.sort).toBe("name");
    expect(result.current.direction).toBe("asc");
  });

  it("keeps filters, switch and sort across an unmount and a remount", () => {
    const first = renderHook(() => useCustomerListStore());
    act(() => {
      first.result.current.setFilter("name", "Muster");
      first.result.current.setFilter("discountLevel", "none");
      first.result.current.setIncludeInactive(true);
      first.result.current.setSort("address", "desc");
    });
    first.unmount();

    // Back from the details page: the list mounts again and reads the store.
    const second = renderHook(() => useCustomerListStore());

    expect(second.result.current.filters.name).toBe("Muster");
    expect(second.result.current.filters.discountLevel).toBe("none");
    expect(second.result.current.includeInactive).toBe(true);
    expect(second.result.current.sort).toBe("address");
    expect(second.result.current.direction).toBe("desc");
  });

  it("reset clears every filter, the switch and the sort", () => {
    const { result } = renderHook(() => useCustomerListStore());
    act(() => {
      result.current.setFilter("name", "Muster");
      result.current.setFilter("address", "Wien");
      result.current.setFilter("email", "@example.test");
      result.current.setFilter("phone", "123");
      result.current.setFilter("cardNumber", "2147391");
      result.current.setFilter("discountLevel", "00000000-0000-0000-0000-0000000000d1");
      result.current.setIncludeInactive(true);
      result.current.setSort("cardNumber", "desc");
    });

    act(() => result.current.reset());

    expect(result.current.filters).toEqual({
      name: "",
      address: "",
      email: "",
      phone: "",
      cardNumber: "",
      discountLevel: "",
    });
    expect(result.current.includeInactive).toBe(false);
    expect(result.current.sort).toBe("name");
    expect(result.current.direction).toBe("asc");
  });

  it("writes nothing to the address, localStorage or sessionStorage", () => {
    const setItem = vi.spyOn(Storage.prototype, "setItem");
    const pushState = vi.spyOn(window.history, "pushState");
    const replaceState = vi.spyOn(window.history, "replaceState");
    const location = window.location.href;
    const { result } = renderHook(() => useCustomerListStore());

    act(() => {
      result.current.setFilter("name", "Muster");
      result.current.setFilter("email", "erika@example.test");
      result.current.setIncludeInactive(true);
      result.current.setSort("phone", "asc");
      result.current.reset();
    });

    expect(setItem).not.toHaveBeenCalled();
    expect(pushState).not.toHaveBeenCalled();
    expect(replaceState).not.toHaveBeenCalled();
    expect(window.location.href).toBe(location);
    expect(window.localStorage.length).toBe(0);
    expect(window.sessionStorage.length).toBe(0);
  });
});
