import { PublicClientApplication } from "@azure/msal-browser";
import type { AppConfig } from "../config/appConfig";

/** Creates the MSAL client (redirect flow only, no popups). */
export async function createMsalClient(config: AppConfig): Promise<PublicClientApplication> {
  const client = new PublicClientApplication({
    auth: {
      clientId: config.clientId,
      authority: `https://login.microsoftonline.com/${config.tenantId}`,
      redirectUri: window.location.origin,
      postLogoutRedirectUri: window.location.origin,
    },
    cache: { cacheLocation: "sessionStorage" },
  });
  await client.initialize();
  return client;
}
