// Contract: specs/013-card-payments-sumup/contracts/ui-routes.md "Payment step" (re-evaluated every 10 s), research R8.
// The hook returns the terminal of the register: the given one at first, then the answer of `GET …/card-terminal` every 10 s,
// paused while the tab is hidden and refreshed at once when it is visible again.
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

  it("starts with the given terminal and asks again every 10 s", async () => {
    const { server, fetchMock } = serveCard({ terminal: terminal("online") });
    const { result } = renderHook(() => useCardTerminal(REGISTER_ID, terminal("online")), {
      wrapper: AuthWrapper,
    });
    await settle();
    expect(result.current?.status).toBe("online");
    expect(terminalPolls(fetchMock)).toBe(0);

    server.terminal = terminal("offline");
    await tick(9_000);
    expect(terminalPolls(fetchMock)).toBe(0);
    await tick(1_000);
    expect(terminalPolls(fetchMock)).toBe(1);
    expect(result.current?.status).toBe("offline");

    server.terminal = terminal("busy");
    await tick(10_000);
    expect(terminalPolls(fetchMock)).toBe(2);
    expect(result.current?.status).toBe("busy");
  });

  it("follows a terminal that is removed from the register", async () => {
    const { server } = serveCard({ terminal: terminal() });
    const { result } = renderHook(() => useCardTerminal(REGISTER_ID, terminal()), {
      wrapper: AuthWrapper,
    });
    server.terminal = null;
    await tick(10_000);
    expect(result.current).toBeNull();
  });

  it("keeps the last known terminal when a request fails", async () => {
    const { fetchMock } = serveCard({ terminal: terminal("online") });
    fetchMock.mockImplementation(() => Promise.reject(new TypeError("Failed to fetch")));
    const { result } = renderHook(() => useCardTerminal(REGISTER_ID, terminal("busy")), {
      wrapper: AuthWrapper,
    });
    await tick(10_000);
    expect(result.current?.status).toBe("busy");
  });

  it("pauses while the tab is hidden and refreshes at once when it is visible again", async () => {
    const { server, fetchMock } = serveCard({ terminal: terminal("online") });
    const { result } = renderHook(() => useCardTerminal(REGISTER_ID, terminal("online")), {
      wrapper: AuthWrapper,
    });
    setVisibility("hidden");
    server.terminal = terminal("lockInactive");
    await tick(30_000);
    expect(terminalPolls(fetchMock)).toBe(0);

    setVisibility("visible");
    await settle();
    expect(terminalPolls(fetchMock)).toBe(1);
    expect(result.current?.status).toBe("lockInactive");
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
    const { unmount } = renderHook(() => useCardTerminal(REGISTER_ID, terminal()), {
      wrapper: AuthWrapper,
    });
    unmount();
    await tick(30_000);
    expect(terminalPolls(fetchMock)).toBe(0);
  });
});
