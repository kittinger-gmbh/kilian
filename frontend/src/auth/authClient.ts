import type { AccountInfo, IPublicClientApplication } from "@azure/msal-browser";

/**
 * The part of MSAL's `IPublicClientApplication` the SPA uses. The E2E test-auth adapter implements
 * the same interface, so the rest of the app does not know which one it talks to.
 */
export type AuthClient = Pick<
  IPublicClientApplication,
  | "handleRedirectPromise"
  | "getAllAccounts"
  | "setActiveAccount"
  | "loginRedirect"
  | "logoutRedirect"
  | "acquireTokenSilent"
>;

export type { AccountInfo };

/** Accepts only same-origin paths ("/x"), never absolute URLs, "//host" or backslash tricks (FR-004). */
export function isLocalPath(value: string | undefined | null): value is string {
  return (
    typeof value === "string" &&
    value.startsWith("/") &&
    !value.startsWith("//") &&
    !value.includes("\\") &&
    ![...value].some((char) => char.charCodeAt(0) < 0x20)
  );
}

export function currentPath(): string {
  return window.location.pathname + window.location.search + window.location.hash;
}
