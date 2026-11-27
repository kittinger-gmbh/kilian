import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { usePrinters } from "../../../src/sections/printers/usePrinters";
import type { Printer } from "../../../src/sections/printers/types";
import { json } from "../detailsTestUtils";
import { AuthWrapper } from "../labels/labelTestUtils";

// Contract (specs/011-printer-selection/research.md R8, tasks.md T027): one shared poll of GET /api/printers per interval
// for all subscribers of a page, paused while the tab is hidden, an immediate refresh when it becomes visible again,
// `refresh()` for after-actions, and the timer stops when the last subscriber unmounts.

const printer = (over: Partial<Printer>): Printer => ({
  id: "00000000-0000-0000-0000-000000000001",
  name: "Kasse",
  model: "LW450",
  type: "label",
  isDefault: false,
  status: "ready",
  statusMessage: null,
  statusReportedAt: null,
  available: true,
  certificateNotAfter: null,
  ...over,
});
const KASSE = printer({ id: "p1", name: "Kasse", isDefault: true });
const KELLER = printer({ id: "p2", name: "Keller", status: "switchedOff", available: false });
const DACH = printer({ id: "p3", name: "Dach", status: "noLabels" });

const fetchMock = vi.fn();
const calls = () => fetchMock.mock.calls.filter(([url]) => url === "/api/printers");

function setVisibility(state: "visible" | "hidden") {
  Object.defineProperty(document, "visibilityState", { configurable: true, get: () => state });
  document.dispatchEvent(new Event("visibilitychange"));
}

/** Lets pending promises (token, fetch, json) settle under fake timers. */
const settle = () => act(async () => vi.advanceTimersByTimeAsync(0));
const tick = (ms: number) => act(async () => vi.advanceTimersByTimeAsync(ms));

describe("usePrinters", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.stubGlobal("fetch", fetchMock);
    fetchMock.mockImplementation(async () => json(200, [KELLER, KASSE, DACH]));
  });
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
    fetchMock.mockReset();
    setVisibility("visible");
  });

  it("loads once on mount and derives the lists", async () => {
    const { result } = renderHook(() => usePrinters(15_000), { wrapper: AuthWrapper });
    expect(result.current.loading).toBe(true);
    await settle();
    expect(calls()).toHaveLength(1);
    expect(result.current.loading).toBe(false);
    expect(result.current.error).toBe(false);
    expect(result.current.printers.map((p) => p.name)).toEqual(["Keller", "Kasse", "Dach"]);
    expect(result.current.labelPrinters).toHaveLength(3);
    expect(result.current.defaultPrinter?.id).toBe("p1");
    expect(result.current.available.map((p) => p.id)).toEqual(["p1", "p3"]);
  });

  it("polls on the interval", async () => {
    renderHook(() => usePrinters(5_000), { wrapper: AuthWrapper });
    await settle();
    await tick(5_000);
    await tick(5_000);
    expect(calls()).toHaveLength(3);
  });

  it("sends one request per tick for two subscribers with the same interval", async () => {
    const first = renderHook(() => usePrinters(15_000), { wrapper: AuthWrapper });
    const second = renderHook(() => usePrinters(15_000), { wrapper: AuthWrapper });
    await settle();
    expect(calls()).toHaveLength(1);
    await tick(15_000);
    expect(calls()).toHaveLength(2);
    expect(second.result.current.printers).toEqual(first.result.current.printers);
    expect(second.result.current.printers).toHaveLength(3);
  });

  it("keeps the poll running until the last subscriber unmounts, then stops the timer", async () => {
    const first = renderHook(() => usePrinters(15_000), { wrapper: AuthWrapper });
    const second = renderHook(() => usePrinters(15_000), { wrapper: AuthWrapper });
    await settle();
    first.unmount();
    await tick(15_000);
    expect(calls()).toHaveLength(2);
    second.unmount();
    await tick(60_000);
    expect(calls()).toHaveLength(2);
    expect(vi.getTimerCount()).toBe(0);
  });

  it("makes no request while the tab is hidden and refreshes at once when it is visible again", async () => {
    renderHook(() => usePrinters(15_000), { wrapper: AuthWrapper });
    await settle();
    setVisibility("hidden");
    await tick(60_000);
    expect(calls()).toHaveLength(1);
    setVisibility("visible");
    await settle();
    expect(calls()).toHaveLength(2);
    await tick(15_000);
    expect(calls()).toHaveLength(3);
  });

  it("does not request on mount while hidden, only when visible", async () => {
    setVisibility("hidden");
    renderHook(() => usePrinters(15_000), { wrapper: AuthWrapper });
    await tick(30_000);
    expect(calls()).toHaveLength(0);
    setVisibility("visible");
    await settle();
    expect(calls()).toHaveLength(1);
  });

  it("refresh() reloads at once and shares one in-flight request", async () => {
    const { result } = renderHook(() => usePrinters(15_000), { wrapper: AuthWrapper });
    await settle();
    fetchMock.mockImplementation(async () => json(200, [{ ...KASSE, name: "Kasse neu" }]));
    await act(async () => {
      void result.current.refresh();
      void result.current.refresh();
      await vi.advanceTimersByTimeAsync(0);
    });
    expect(calls()).toHaveLength(2);
    expect(result.current.printers.map((p) => p.name)).toEqual(["Kasse neu"]);
  });

  it("reports an error but keeps the last printers, and recovers on the next tick", async () => {
    const { result } = renderHook(() => usePrinters(15_000), { wrapper: AuthWrapper });
    await settle();
    fetchMock.mockImplementation(async () => new Response(null, { status: 500 }));
    await tick(15_000);
    expect(result.current.error).toBe(true);
    expect(result.current.printers).toHaveLength(3);
    fetchMock.mockImplementation(async () => json(200, [KASSE]));
    await tick(15_000);
    expect(result.current.error).toBe(false);
    expect(result.current.printers).toHaveLength(1);
  });

  it("reports an error and no printers when the first load fails", async () => {
    fetchMock.mockImplementation(async () => new Response(null, { status: 500 }));
    const { result } = renderHook(() => usePrinters(15_000), { wrapper: AuthWrapper });
    await settle();
    expect(result.current.loading).toBe(false);
    expect(result.current.error).toBe(true);
    expect(result.current.printers).toEqual([]);
    expect(result.current.defaultPrinter).toBeUndefined();
  });

  it("uses separate polls for different intervals", async () => {
    renderHook(() => usePrinters(5_000), { wrapper: AuthWrapper });
    renderHook(() => usePrinters(30_000), { wrapper: AuthWrapper });
    await settle();
    expect(calls()).toHaveLength(2);
    await tick(30_000);
    // 5 s store: ticks at 5..30 s (6), 30 s store: tick at 30 s (1).
    expect(calls()).toHaveLength(2 + 6 + 1);
  });
});
