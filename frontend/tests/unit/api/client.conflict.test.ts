import type { AccountInfo } from "@azure/msal-browser";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError, ConflictError, ValidationError, createApiClient } from "../../../src/api/client";
import type { AuthClient } from "../../../src/auth/authClient";

const account = { homeAccountId: "h" } as AccountInfo;
const scopes = ["api://x/access_as_user"];

function setup() {
  const auth = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok-123" }),
    loginRedirect: vi.fn().mockResolvedValue(undefined),
  } as unknown as AuthClient;
  return createApiClient({ auth, account, scopes, onSessionExpired: vi.fn() });
}

function problem(status: number, body: Record<string, unknown>): Response {
  return new Response(JSON.stringify({ status, traceId: "trace-1", ...body }), {
    status,
    headers: { "Content-Type": "application/problem+json" },
  });
}

describe("api client: 409 refusal members of the point of sale", () => {
  const fetchMock = vi.fn();

  beforeEach(() => {
    vi.stubGlobal("fetch", fetchMock);
    window.history.replaceState(null, "", "/kassa");
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("keeps the location name of a locationInactive refusal", async () => {
    fetchMock.mockResolvedValue(problem(409, { code: "locationInactive", location: "Lager Nord" }));
    const error = (await setup()
      .send("POST", "/api/pos/registers/r1/transactions/t1/cancel", { body: { id: "c1" } })
      .catch((e: unknown) => e)) as ConflictError;
    expect(error).toBeInstanceOf(ConflictError);
    expect(error.code).toBe("locationInactive");
    expect(error.location).toBe("Lager Nord");
  });

  it("keeps the cancellation id and number of an alreadyCancelled refusal", async () => {
    fetchMock.mockResolvedValue(
      problem(409, { code: "alreadyCancelled", cancellation: { id: "c9", number: 4 } }),
    );
    const error = (await setup()
      .send("POST", "/api/pos/registers/r1/transactions/t1/cancel", { body: { id: "c1" } })
      .catch((e: unknown) => e)) as ConflictError;
    expect(error.code).toBe("alreadyCancelled");
    expect(error.cancellation).toEqual({ id: "c9", number: 4 });
    expect(error.location).toBeUndefined();
  });
});

describe("api client: 409 and 405", () => {
  const fetchMock = vi.fn();

  beforeEach(() => {
    vi.stubGlobal("fetch", fetchMock);
    window.history.replaceState(null, "", "/admin/steuersaetze");
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("throws ConflictError with code and count for 409 inUse without errors", async () => {
    fetchMock.mockResolvedValue(problem(409, { code: "inUse", count: 3 }));
    const error = await setup()
      .send("DELETE", "/api/tax-rates/t1", { etag: '"1"' })
      .catch((e: unknown) => e);
    expect(error).toBeInstanceOf(ConflictError);
    expect(error).toBeInstanceOf(ApiError);
    expect(error).not.toBeInstanceOf(ValidationError);
    const conflict = error as ConflictError;
    expect(conflict.status).toBe(409);
    expect(conflict.code).toBe("inUse");
    expect(conflict.count).toBe(3);
    expect(conflict.traceId).toBe("trace-1");
  });

  it("exposes blockedBy for reactivationBlocked", async () => {
    fetchMock.mockResolvedValue(
      problem(409, {
        code: "reactivationBlocked",
        blockedBy: { type: "taxRate", id: "r1", label: "10 %" },
      }),
    );
    const error = (await setup()
      .send("PUT", "/api/proceeds-accounts/a1/active", { body: { isActive: true }, etag: '"1"' })
      .catch((e: unknown) => e)) as ConflictError;
    expect(error).toBeInstanceOf(ConflictError);
    expect(error.code).toBe("reactivationBlocked");
    expect(error.blockedBy).toEqual({ type: "taxRate", id: "r1", label: "10 %" });
    expect(error.count).toBeUndefined();
  });

  it("builds the blockedBy label from the API fields of a tax rate and of a proceeds account", async () => {
    const send = () =>
      setup()
        .send("PUT", "/api/x/active", { body: { isActive: true }, etag: '"1"' })
        .catch((e: unknown) => e) as Promise<ConflictError>;
    fetchMock.mockResolvedValueOnce(
      problem(409, {
        code: "reactivationBlocked",
        blockedBy: { type: "taxRate", id: "r1", percentage: 7.5 },
      }),
    );
    expect((await send()).blockedBy).toEqual({
      type: "taxRate",
      id: "r1",
      label: "7,5\u00a0%",
    });
    fetchMock.mockResolvedValueOnce(
      problem(409, {
        code: "reactivationBlocked",
        blockedBy: { type: "proceedsAccount", id: "a1", accountNumber: 4020, name: "Erlöse 20 %" },
      }),
    );
    expect((await send()).blockedBy).toEqual({
      type: "proceedsAccount",
      id: "a1",
      label: "4020 – Erlöse 20 %",
    });
  });

  it("still throws ValidationError for 409 with errors", async () => {
    fetchMock.mockResolvedValue(problem(409, { errors: { name: ["duplicate"] } }));
    const error = await setup()
      .send("POST", "/api/vendors", { body: {} })
      .catch((e: unknown) => e);
    expect(error).toBeInstanceOf(ValidationError);
    expect(error).not.toBeInstanceOf(ConflictError);
    expect((error as ValidationError).errors).toEqual({ name: ["duplicate"] });
  });

  it("throws a plain ApiError for 405", async () => {
    fetchMock.mockResolvedValue(problem(405, {}));
    const error = await setup()
      .send("PUT", "/api/tax-rates/t1", { body: {}, etag: '"1"' })
      .catch((e: unknown) => e);
    expect(error).toBeInstanceOf(ApiError);
    expect(error).not.toBeInstanceOf(ConflictError);
    expect((error as ApiError).status).toBe(405);
  });
});

describe("api client: article 409 refusals", () => {
  const fetchMock = vi.fn();

  beforeEach(() => {
    vi.stubGlobal("fetch", fetchMock);
    window.history.replaceState(null, "", "/artikelverwaltung/artikel/neu");
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("exposes the EAN and the assigned article for eanAssigned", async () => {
    fetchMock.mockResolvedValue(
      problem(409, {
        code: "eanAssigned",
        ean: "4006381333931",
        article: {
          id: "0195f6a0-0000-7000-8000-000000000002",
          name: "Kerzenhalter",
        },
      }),
    );
    const error = (await setup()
      .send("POST", "/api/articles", { body: {} })
      .catch((e: unknown) => e)) as ConflictError;
    expect(error).toBeInstanceOf(ConflictError);
    expect(error.code).toBe("eanAssigned");
    expect(error.ean).toBe("4006381333931");
    expect(error.article).toEqual({
      id: "0195f6a0-0000-7000-8000-000000000002",
      name: "Kerzenhalter",
    });
    expect(error.count).toBeUndefined();
  });

  it("exposes the assigned article for manufacturerNumberAssigned, without any article number", async () => {
    fetchMock.mockResolvedValue(
      problem(409, {
        code: "manufacturerNumberAssigned",
        manufacturerNumber: "HK-77",
        article: {
          id: "0195f6a0-0000-7000-8000-000000000002",
          name: "Kerzenhalter",
          articleNumber: 17,
        },
      }),
    );
    const error = (await setup()
      .send("POST", "/api/articles", { body: {} })
      .catch((e: unknown) => e)) as ConflictError;
    expect(error).toBeInstanceOf(ConflictError);
    expect(error.code).toBe("manufacturerNumberAssigned");
    expect(error.article).toEqual({
      id: "0195f6a0-0000-7000-8000-000000000002",
      name: "Kerzenhalter",
    });
  });

  it("keeps customRangeExhausted without article details", async () => {
    fetchMock.mockResolvedValue(problem(409, { code: "customRangeExhausted" }));
    const error = (await setup()
      .send("POST", "/api/articles", { body: {} })
      .catch((e: unknown) => e)) as ConflictError;
    expect(error.code).toBe("customRangeExhausted");
    expect(error.ean).toBeUndefined();
    expect(error.article).toBeUndefined();
  });

  it("exposes the count for hasArticles", async () => {
    fetchMock.mockResolvedValue(problem(409, { code: "hasArticles", count: 4 }));
    const error = (await setup()
      .send("DELETE", "/api/vendors/v1", { etag: '"1"' })
      .catch((e: unknown) => e)) as ConflictError;
    expect(error.code).toBe("hasArticles");
    expect(error.count).toBe(4);
  });
});

describe("api client: stockkeeping 409 refusals", () => {
  const fetchMock = vi.fn();

  beforeEach(() => {
    vi.stubGlobal("fetch", fetchMock);
    window.history.replaceState(null, "", "/start/lieferung");
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  async function refusal(body: Record<string, unknown>): Promise<ConflictError> {
    fetchMock.mockResolvedValue(problem(409, body));
    return (await setup()
      .send("POST", "/api/stock-movements/m1/finalize", { etag: '"1"' })
      .catch((e: unknown) => e)) as ConflictError;
  }

  it.each([["hasStock"], ["fixedReason"], ["notDraft"], ["notFinalized"], ["noLines"]])(
    "exposes the code %s",
    async (code) => {
      const error = await refusal({ code });
      expect(error).toBeInstanceOf(ConflictError);
      expect(error.code).toBe(code);
    },
  );

  it.each([["hasStock"], ["inUse"], ["hasStockMovements"]])(
    "exposes the count for %s",
    async (code) => {
      const error = await refusal({ code, count: 2 });
      expect(error.code).toBe(code);
      expect(error.count).toBe(2);
    },
  );

  it("exposes the missing fields for incomplete", async () => {
    const error = await refusal({ code: "incomplete", fields: ["vendorId", "locationIds"] });
    expect(error.code).toBe("incomplete");
    expect(error.fields).toEqual(["vendorId", "locationIds"]);
  });

  it.each([["zeroQuantity"], ["articleDeleted"]])("exposes the line ids for %s", async (code) => {
    const error = await refusal({ code, lineIds: ["l1", "l2"] });
    expect(error.code).toBe(code);
    expect(error.lineIds).toEqual(["l1", "l2"]);
  });

  it("exposes the location ids for locationInactive", async () => {
    const error = await refusal({ code: "locationInactive", locationIds: ["s1"] });
    expect(error.code).toBe("locationInactive");
    expect(error.locationIds).toEqual(["s1"]);
  });

  it("exposes the stored and current base stock for stockChanged", async () => {
    const error = await refusal({
      code: "stockChanged",
      lines: [{ lineId: "l1", baseStock: 4, currentStock: 6.5 }],
    });
    expect(error.code).toBe("stockChanged");
    expect(error.lines).toEqual([{ lineId: "l1", baseStock: 4, currentStock: 6.5 }]);
  });

  it("exposes the available stock per line for insufficientStock", async () => {
    const error = await refusal({
      code: "insufficientStock",
      lines: [{ lineId: "l1", articleId: "a1", locationId: "s1", available: 5 }],
    });
    expect(error.code).toBe("insufficientStock");
    expect(error.lines).toEqual([
      { lineId: "l1", articleId: "a1", locationId: "s1", available: 5 },
    ]);
  });

  it("exposes the movement that already reverts for alreadyReverted", async () => {
    const error = await refusal({
      code: "alreadyReverted",
      movement: {
        id: "m2",
        type: "correction",
        status: "draft",
        createdAt: "2026-11-01T10:00:00Z",
      },
    });
    expect(error.code).toBe("alreadyReverted");
    expect(error.movement).toEqual({
      id: "m2",
      type: "correction",
      status: "draft",
      createdAt: "2026-11-01T10:00:00Z",
    });
  });

  it("leaves the stockkeeping details undefined for other conflicts", async () => {
    const error = await refusal({ code: "inUse", count: 1 });
    expect(error.fields).toBeUndefined();
    expect(error.lineIds).toBeUndefined();
    expect(error.locationIds).toBeUndefined();
    expect(error.lines).toBeUndefined();
    expect(error.movement).toBeUndefined();
  });
});
