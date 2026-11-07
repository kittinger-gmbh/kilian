import { act, fireEvent, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { useAutoMode } from "../../../src/sections/inventory/useAutoMode";

const KEY = "kilian.inventory.autoMode";

describe("useAutoMode", () => {
  beforeEach(() => {
    window.localStorage.clear();
  });

  afterEach(() => {
    vi.restoreAllMocks();
    window.localStorage.clear();
  });

  it("is off by default", () => {
    const { result } = renderHook(() => useAutoMode());
    expect(result.current[0]).toBe(false);
  });

  it("persists the choice in localStorage and restores it on mount", () => {
    const first = renderHook(() => useAutoMode());
    act(() => first.result.current[1](true));
    expect(first.result.current[0]).toBe(true);
    expect(window.localStorage.getItem(KEY)).not.toBeNull();
    first.unmount();

    const second = renderHook(() => useAutoMode());
    expect(second.result.current[0]).toBe(true);
  });

  it("turns off again and stores that choice", () => {
    window.localStorage.setItem(KEY, "true");
    const { result } = renderHook(() => useAutoMode());
    expect(result.current[0]).toBe(true);
    act(() => result.current[1](false));
    expect(result.current[0]).toBe(false);
    expect(renderHook(() => useAutoMode()).result.current[0]).toBe(false);
  });

  it("treats a storage read that throws as the default", () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
      throw new Error("blocked");
    });
    const { result } = renderHook(() => useAutoMode());
    expect(result.current[0]).toBe(false);
  });

  it("swallows a storage write that throws and still changes the mode", () => {
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
      throw new Error("quota");
    });
    const { result } = renderHook(() => useAutoMode());
    expect(() => act(() => result.current[1](true))).not.toThrow();
    expect(result.current[0]).toBe(true);
  });

  it("toggles on Alt+A while mounted", () => {
    const { result } = renderHook(() => useAutoMode());
    fireEvent.keyDown(document, { key: "a", code: "KeyA", altKey: true });
    expect(result.current[0]).toBe(true);
    fireEvent.keyDown(document, { key: "a", code: "KeyA", altKey: true });
    expect(result.current[0]).toBe(false);
  });

  it("ignores other keys and A without Alt", () => {
    const { result } = renderHook(() => useAutoMode());
    fireEvent.keyDown(document, { key: "b", code: "KeyB", altKey: true });
    fireEvent.keyDown(document, { key: "a", code: "KeyA" });
    expect(result.current[0]).toBe(false);
  });

  it("stops listening after unmount", () => {
    const { result, unmount } = renderHook(() => useAutoMode());
    unmount();
    fireEvent.keyDown(document, { key: "a", code: "KeyA", altKey: true });
    expect(result.current[0]).toBe(false);
  });
});
