import { render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createElement } from "react";
import {
  installClientErrorTelemetry,
  createClientErrorReporter,
} from "../../src/telemetry/clientErrors";
import { ErrorBoundary } from "../../src/shell/ErrorBoundary";

const RELEASE = "abc1234";
const TOKEN = "tok-123";

function okResponse(): Response {
  return new Response(null, { status: 202 });
}

function sentBodies(fetchMock: ReturnType<typeof vi.fn>): Record<string, unknown>[] {
  return fetchMock.mock.calls.map(
    (call) => JSON.parse((call[1] as RequestInit).body as string) as Record<string, unknown>,
  );
}

describe("client error telemetry", () => {
  let fetchMock: ReturnType<typeof vi.fn>;
  let uninstall: (() => void) | undefined;
  let getAccessToken: ReturnType<typeof vi.fn<() => Promise<string | undefined>>>;
  let consoleError: ReturnType<typeof vi.spyOn>;

  function install({ signedIn = true }: { signedIn?: boolean } = {}) {
    getAccessToken = vi
      .fn<() => Promise<string | undefined>>()
      .mockResolvedValue(signedIn ? TOKEN : undefined);
    uninstall = installClientErrorTelemetry({
      releaseVersion: RELEASE,
      getAccessToken,
      fetchImpl: fetchMock as unknown as typeof fetch,
    });
  }

  beforeEach(() => {
    window.history.replaceState(null, "", "/admin");
    fetchMock = vi.fn().mockImplementation(async () => okResponse());
    // React logs caught render errors to console.error; keep test output clean.
    consoleError = vi.spyOn(console, "error").mockImplementation(() => {});
  });

  afterEach(() => {
    uninstall?.();
    uninstall = undefined;
    consoleError.mockRestore();
  });

  it("window.onerror sends one report with route, release, traceId and the bearer token", async () => {
    install();

    window.onerror?.call(window, "boom", "", 0, 0, new Error("boom"));

    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(1));
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(url).toBe("/api/client-errors");
    expect(init.method).toBe("POST");
    const headers = init.headers as Record<string, string>;
    expect(headers.Authorization).toBe(`Bearer ${TOKEN}`);
    expect(headers["Content-Type"]).toBe("application/json");

    const body = sentBodies(fetchMock)[0] as Record<string, unknown>;
    expect(body).toMatchObject({ message: "boom", route: "/admin", releaseVersion: RELEASE });
    expect(body.traceId).toMatch(/^[0-9a-f]{32}$/);
    expect(headers.traceparent).toMatch(
      new RegExp(`^00-${body.traceId as string}-[0-9a-f]{16}-01$`),
    );
    expect(typeof body.stack).toBe("string");
    expect(Number.isNaN(Date.parse(body.occurredAt as string))).toBe(false);
  });

  it("unhandledrejection sends one report with the rejection reason", async () => {
    install();

    const event = Object.assign(new Event("unhandledrejection"), {
      reason: new Error("rejected"),
    });
    window.dispatchEvent(event);

    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(1));
    const body = sentBodies(fetchMock)[0] as Record<string, unknown>;
    expect(body).toMatchObject({ message: "rejected", route: "/admin", releaseVersion: RELEASE });
  });

  it("the error boundary sends one report and shows the same traceId as Fehler-ID", async () => {
    install();

    function Broken(): null {
      throw new Error("render failed");
    }
    render(createElement(ErrorBoundary, null, createElement(Broken)));

    expect((await screen.findByRole("alert")).textContent).toContain("Etwas ist schiefgelaufen");
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(1));

    const body = sentBodies(fetchMock)[0] as Record<string, unknown>;
    expect(body).toMatchObject({
      message: "render failed",
      route: "/admin",
      releaseVersion: RELEASE,
    });
    expect(screen.getByRole("alert").textContent).toContain(`Fehler-ID: ${body.traceId as string}`);
  });

  it("sends nothing before sign-in (no token available)", async () => {
    install({ signedIn: false });

    window.onerror?.call(window, "early", "", 0, 0, new Error("early"));
    window.dispatchEvent(Object.assign(new Event("unhandledrejection"), { reason: "late" }));
    await new Promise((resolve) => setTimeout(resolve, 0));

    expect(getAccessToken).toHaveBeenCalled();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("truncates message to 1000 and stack to 8000 characters", async () => {
    const reporter = createClientErrorReporter({
      releaseVersion: RELEASE,
      getAccessToken: async () => TOKEN,
      fetchImpl: fetchMock as unknown as typeof fetch,
    });
    const error = new Error("m".repeat(1500));
    error.stack = "s".repeat(9000);

    await reporter.report(error);

    const body = sentBodies(fetchMock)[0] as Record<string, unknown>;
    expect((body.message as string).length).toBe(1000);
    expect((body.stack as string).length).toBe(8000);
  });

  it("describes non-Error reasons as plain text", async () => {
    const reporter = createClientErrorReporter({
      releaseVersion: RELEASE,
      getAccessToken: async () => TOKEN,
      fetchImpl: fetchMock as unknown as typeof fetch,
    });

    await reporter.report("plain failure");

    const body = sentBodies(fetchMock)[0] as Record<string, unknown>;
    expect(body.message).toBe("plain failure");
    expect(body).not.toHaveProperty("stack");
  });

  it("sending failures never throw", async () => {
    fetchMock.mockRejectedValue(new TypeError("Failed to fetch"));
    install();

    expect(() => window.onerror?.call(window, "boom", "", 0, 0, new Error("boom"))).not.toThrow();

    const reporter = createClientErrorReporter({
      releaseVersion: RELEASE,
      getAccessToken: async () => {
        throw new Error("silent renew failed");
      },
      fetchImpl: fetchMock as unknown as typeof fetch,
    });
    await expect(reporter.report(new Error("x"))).resolves.toBeUndefined();
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it("uninstall restores the previous handler and stops reporting", async () => {
    const previous = vi.fn();
    window.onerror = previous;
    install();
    uninstall?.();
    uninstall = undefined;

    expect(window.onerror).toBe(previous);
    window.onerror?.call(window, "after", "", 0, 0, new Error("after"));
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(fetchMock).not.toHaveBeenCalled();
    window.onerror = null;
  });
});
