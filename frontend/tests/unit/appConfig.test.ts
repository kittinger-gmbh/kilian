import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AppConfigError, loadAppConfig, resetAppConfigCache } from "../../src/config/appConfig";

const validConfig = {
  tenantId: "11111111-2222-3333-4444-555555555555",
  clientId: "66666666-7777-8888-9999-aaaaaaaaaaaa",
  apiScope: "api://66666666-7777-8888-9999-aaaaaaaaaaaa/access_as_user",
  releaseVersion: "abc1234",
  authMode: "msal",
};

function jsonResponse(body: unknown, init: ResponseInit = {}): Response {
  return new Response(JSON.stringify(body), {
    status: 200,
    headers: { "Content-Type": "application/json" },
    ...init,
  });
}

describe("loadAppConfig", () => {
  let fetchMock: ReturnType<typeof vi.fn<(input: string) => Promise<Response>>>;

  beforeEach(() => {
    resetAppConfigCache();
    fetchMock = vi.fn<(input: string) => Promise<Response>>();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("fetches /app-config.json once and returns the five fields", async () => {
    fetchMock.mockResolvedValue(jsonResponse(validConfig));

    const first = await loadAppConfig();
    const second = await loadAppConfig();

    expect(first).toEqual(validConfig);
    expect(second).toEqual(validConfig);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(fetchMock.mock.calls[0]?.[0]).toBe("/app-config.json");
  });

  it("drops unknown extra fields", async () => {
    fetchMock.mockResolvedValue(jsonResponse({ ...validConfig, secret: "nope" }));

    const config = await loadAppConfig();

    expect(config).toEqual(validConfig);
    expect(config).not.toHaveProperty("secret");
  });

  it.each(["tenantId", "clientId", "apiScope", "releaseVersion", "authMode"] as const)(
    "throws an invalid-config error when %s is missing",
    async (field) => {
      const body: Record<string, unknown> = { ...validConfig };
      delete body[field];
      fetchMock.mockResolvedValue(jsonResponse(body));

      const error = await loadAppConfig().catch((e: unknown) => e);

      expect(error).toBeInstanceOf(AppConfigError);
      expect((error as AppConfigError).reason).toBe("invalid");
    },
  );

  it("rejects a tenantId that is not a GUID", async () => {
    fetchMock.mockResolvedValue(jsonResponse({ ...validConfig, tenantId: "not-a-guid" }));

    const error = await loadAppConfig().catch((e: unknown) => e);

    expect(error).toBeInstanceOf(AppConfigError);
    expect((error as AppConfigError).reason).toBe("invalid");
  });

  it("rejects an authMode other than msal or test", async () => {
    fetchMock.mockResolvedValue(jsonResponse({ ...validConfig, authMode: "none" }));

    const error = await loadAppConfig().catch((e: unknown) => e);

    expect(error).toBeInstanceOf(AppConfigError);
    expect((error as AppConfigError).reason).toBe("invalid");
  });

  it("accepts authMode test", async () => {
    fetchMock.mockResolvedValue(jsonResponse({ ...validConfig, authMode: "test" }));

    await expect(loadAppConfig()).resolves.toMatchObject({ authMode: "test" });
  });

  it("throws an unavailable error when the response is not OK", async () => {
    fetchMock.mockResolvedValue(new Response("nope", { status: 503 }));

    const error = await loadAppConfig().catch((e: unknown) => e);

    expect(error).toBeInstanceOf(AppConfigError);
    expect((error as AppConfigError).reason).toBe("unavailable");
  });

  it("throws an unavailable error when the request fails", async () => {
    fetchMock.mockRejectedValue(new TypeError("Failed to fetch"));

    const error = await loadAppConfig().catch((e: unknown) => e);

    expect(error).toBeInstanceOf(AppConfigError);
    expect((error as AppConfigError).reason).toBe("unavailable");
  });

  it("throws an invalid error when the body is not JSON", async () => {
    fetchMock.mockResolvedValue(new Response("<html></html>", { status: 200 }));

    const error = await loadAppConfig().catch((e: unknown) => e);

    expect(error).toBeInstanceOf(AppConfigError);
    expect((error as AppConfigError).reason).toBe("invalid");
  });
});
