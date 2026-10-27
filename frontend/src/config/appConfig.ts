export type AuthMode = "msal" | "test";

/** Public runtime configuration served by the backend at /app-config.json (no secrets). */
export interface AppConfig {
  tenantId: string;
  clientId: string;
  apiScope: string;
  releaseVersion: string;
  authMode: AuthMode;
}

/**
 * - `unavailable`: the file could not be fetched (network error or non-2xx response).
 * - `invalid`: the file was fetched but does not match the contract.
 */
export type AppConfigErrorReason = "unavailable" | "invalid";

export class AppConfigError extends Error {
  readonly reason: AppConfigErrorReason;

  constructor(reason: AppConfigErrorReason, message: string) {
    super(message);
    this.name = "AppConfigError";
    this.reason = reason;
  }
}

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const AUTH_MODES: readonly string[] = ["msal", "test"];

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function parseAppConfig(value: unknown): AppConfig {
  if (!isRecord(value)) {
    throw new AppConfigError("invalid", "app-config.json is not an object");
  }

  const { tenantId, clientId, apiScope, releaseVersion, authMode } = value;

  if (typeof tenantId !== "string" || !GUID.test(tenantId)) {
    throw new AppConfigError("invalid", "tenantId must be a GUID");
  }
  if (typeof clientId !== "string" || !GUID.test(clientId)) {
    throw new AppConfigError("invalid", "clientId must be a GUID");
  }
  if (typeof apiScope !== "string" || !apiScope.startsWith("api://")) {
    throw new AppConfigError("invalid", "apiScope must start with api://");
  }
  if (typeof releaseVersion !== "string" || releaseVersion.length === 0) {
    throw new AppConfigError("invalid", "releaseVersion must be a non-empty string");
  }
  if (typeof authMode !== "string" || !AUTH_MODES.includes(authMode)) {
    throw new AppConfigError("invalid", "authMode must be msal or test");
  }

  return {
    tenantId,
    clientId,
    apiScope,
    releaseVersion,
    authMode: authMode as AuthMode,
  };
}

let cached: Promise<AppConfig> | undefined;

/**
 * Fetches /app-config.json once per page load and returns the validated configuration.
 * Concurrent and later callers share the same request. A failed load is not cached, so a
 * retry fetches again.
 */
export function loadAppConfig(): Promise<AppConfig> {
  cached ??= fetchAppConfig().catch((error: unknown) => {
    cached = undefined;
    throw error;
  });
  return cached;
}

async function fetchAppConfig(): Promise<AppConfig> {
  let response: Response;
  try {
    response = await fetch("/app-config.json", { headers: { Accept: "application/json" } });
  } catch {
    throw new AppConfigError("unavailable", "app-config.json could not be requested");
  }
  if (!response.ok) {
    throw new AppConfigError("unavailable", `app-config.json returned ${response.status}`);
  }

  let body: unknown;
  try {
    body = await response.json();
  } catch {
    throw new AppConfigError("invalid", "app-config.json is not valid JSON");
  }
  return parseAppConfig(body);
}

/** Clears the cached configuration. Intended for tests only. */
export function resetAppConfigCache(): void {
  cached = undefined;
}
