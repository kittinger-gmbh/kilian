import { InteractionRequiredAuthError } from "@azure/msal-browser";
import type { AccountInfo, AuthenticationResult } from "@azure/msal-browser";
import { currentPath, type AuthClient } from "./authClient";

const PERSONA_KEY = "kilian.testAuth.persona";
const PENDING_KEY = "kilian.testAuth.pendingState";
const DEFAULT_PERSONA = "admin";

function storage(): Storage {
  return window.sessionStorage;
}

function decodePayload(token: string): Record<string, unknown> {
  const part = token.split(".")[1] ?? "";
  const json = atob(part.replace(/-/g, "+").replace(/_/g, "/"));
  return JSON.parse(new TextDecoder().decode(Uint8Array.from(json, (c) => c.charCodeAt(0))));
}

async function fetchToken(persona: string): Promise<string> {
  const response = await fetch(`/test-auth/token?as=${encodeURIComponent(persona)}`);
  if (!response.ok) {
    throw new InteractionRequiredAuthError("test_auth_unavailable", "");
  }
  const body = (await response.json()) as { accessToken: string };
  return body.accessToken;
}

function toAccount(token: string): AccountInfo {
  const claims = decodePayload(token);
  const oid = String(claims.oid ?? "");
  return {
    homeAccountId: oid,
    localAccountId: oid,
    environment: "test",
    tenantId: "test",
    username: String(claims.preferred_username ?? ""),
    name: String(claims.name ?? ""),
  };
}

function toResult(token: string, state: string): AuthenticationResult {
  return { accessToken: token, account: toAccount(token), state } as AuthenticationResult;
}

/**
 * Stand-in for MSAL, used only when `/app-config.json` reports `authMode: "test"` (E2E mode).
 * The persona (admin, user, norole) comes from the `?as=` query or sessionStorage.
 */
export function createTestAuthClient(): AuthClient {
  let active: AccountInfo | null = null;
  let redirectResult: Promise<AuthenticationResult | null> | undefined;

  async function readRedirectResult(): Promise<AuthenticationResult | null> {
    // An explicit ?as= switches persona even when a session already exists.
    const requested = new URLSearchParams(window.location.search).get("as");
    if (requested) {
      storage().setItem(PERSONA_KEY, requested);
    }
    const persona = storage().getItem(PERSONA_KEY);
    if (!persona) {
      return null;
    }
    const token = await fetchToken(persona);
    active = toAccount(token);
    const state = storage().getItem(PENDING_KEY);
    storage().removeItem(PENDING_KEY);
    return state === null ? null : toResult(token, state);
  }

  return {
    handleRedirectPromise() {
      // Like MSAL, return the same result when called again (React StrictMode runs effects twice).
      redirectResult ??= readRedirectResult();
      return redirectResult;
    },
    getAllAccounts() {
      return active ? [active] : [];
    },
    setActiveAccount(account) {
      active = account;
    },
    async loginRedirect(request) {
      const persona =
        new URLSearchParams(window.location.search).get("as") ??
        storage().getItem(PERSONA_KEY) ??
        DEFAULT_PERSONA;
      storage().setItem(PERSONA_KEY, persona);
      const state = request?.state ?? currentPath();
      storage().setItem(PENDING_KEY, state);
      window.location.assign(state.startsWith("/") ? state : "/");
    },
    async logoutRedirect() {
      active = null;
      storage().removeItem(PERSONA_KEY);
      storage().removeItem(PENDING_KEY);
      window.location.assign("/");
    },
    async acquireTokenSilent() {
      const persona = storage().getItem(PERSONA_KEY);
      if (!persona) {
        throw new InteractionRequiredAuthError("no_account", "");
      }
      return toResult(await fetchToken(persona), "");
    },
  };
}
