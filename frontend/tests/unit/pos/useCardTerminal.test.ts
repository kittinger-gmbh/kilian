// Contract: specs/013-card-payments-sumup/contracts/ui-routes.md "Payment step" (re-evaluated every 10 s), research R8.
// The hook returns the terminal of the register: the given one at first, then, while active (the basket has an article), the
// answer of `GET …/card-terminal` at once and every 10 s, paused while the tab is hidden and refreshed at once when it is visible again.
import { renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { useCardTerminal } from "../../../src/sections/pos/useCardTerminal";
import { AuthWrapper } from "../labels/labelTestUtils";
import { REGISTER_ID } from "./posTestUtils";
import { serveCard, settle, terminal, terminalPolls, tick } from "./cardTestUtils";

function setVisibility(state: "visible" | "hidden") {
  Object.defineProperty(document, "visibilityState", { configurable: true, get: () => state });
  document.dispatchEvent(new Event("visibilitychange"));
}

describe("useCardTerminal", () => {
  beforeEach(() => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
  });
  afterEach(() => {
    setVisibility("visible");
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  const render = (initial = terminal("online"), active = true) =>
    renderHook(({ on }) => useCardTerminal(REGISTER_ID, initial, on), {
      wrapper: AuthWrapper,
      initialProps: { on: active },
    });

  it("asks at once and then every 10 s", async () => {
    const { server, fetchMock } = serveCard({ terminal: terminal("offline") });
    const { result } = render(terminal("online"));
    expect(result.current.terminal?.status).toBe("online");
    expect(result.current.checked).toBe(false);
    await settle();
    expect(terminalPolls(fetchMock)).toBe(1);
    expect(result.current.terminal?.status).toBe("offline");
    expect(result.current.checked).toBe(true);

    server.terminal = terminal("busy");
    await tick(9_000);
    expect(terminalPolls(fetchMock)).toBe(1);
    await tick(1_000);
    expect(terminalPolls(fetchMock)).toBe(2);
    expect(result.current.terminal?.status).toBe("busy");
  });

  it("does not ask while inactive and starts when it becomes active", async () => {
    const { server, fetchMock } = serveCard({ terminal: terminal("lockInactive") });
    const { result, rerender } = render(terminal("online"), false);
    await tick(30_000);
    expect(terminalPolls(fetchMock)).toBe(0);
    expect(result.current.terminal?.status).toBe("online");
    expect(result.current.checked).toBe(false);

    server.terminal = terminal("lockInactive");
    rerender({ on: true });
    await settle();
    expect(terminalPolls(fetchMock)).toBe(1);
    expect(result.current.terminal?.status).toBe("lockInactive");
    expect(result.current.checked).toBe(true);
  });

  it("follows a terminal that is removed from the register", async () => {
    const { server } = serveCard({ terminal: terminal() });
    const { result } = render(terminal());
    server.terminal = null;
    await tick(10_000);
    expect(result.current.terminal).toBeNull();
  });

  it("keeps the last known terminal when a request fails, and is checked after the attempt", async () => {
    const { fetchMock } = serveCard({ terminal: terminal("online") });
    fetchMock.mockImplementation(() => Promise.reject(new TypeError("Failed to fetch")));
    const { result } = render(terminal("busy"));
    await tick(10_000);
    expect(result.current.terminal?.status).toBe("busy");
    expect(result.current.checked).toBe(true);
  });

  it("pauses while the tab is hidden and refreshes at once when it is visible again", async () => {
    const { server, fetchMock } = serveCard({ terminal: terminal("online") });
    const { result } = render(terminal("online"));
    await settle();
    expect(terminalPolls(fetchMock)).toBe(1);
    setVisibility("hidden");
    server.terminal = terminal("lockInactive");
    await tick(30_000);
    expect(terminalPolls(fetchMock)).toBe(1);

    setVisibility("visible");
    await settle();
    expect(terminalPolls(fetchMock)).toBe(2);
    expect(result.current.terminal?.status).toBe("lockInactive");
  });

  it("takes the status as the server states it: only lockInactive reports the lock, never a derived hint", async () => {
    // An unavailable or unknown menu lock is `online` for the register (R17); the hook adds nothing of its own.
    const { server } = serveCard({ terminal: terminal("lockInactive") });
    const { result } = renderHook(() => useCardTerminal(REGISTER_ID, terminal("lockInactive")), {
      wrapper: AuthWrapper,
    });
    server.terminal = terminal("online");
    await tick(10_000);
    expect(result.current?.status).toBe("online");
    expect(Object.keys(result.current ?? {}).sort()).toEqual(["id", "name", "status"]);
  });

  it("stops asking after unmount", async () => {
    const { fetchMock } = serveCard();
    const { unmount } = render(terminal());
    await settle();
    unmount();
    const before = terminalPolls(fetchMock);
    await tick(30_000);
    expect(terminalPolls(fetchMock)).toBe(before);
  });
});
