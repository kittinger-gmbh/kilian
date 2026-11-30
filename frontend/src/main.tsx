import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { App } from "./App";
import { AuthGate } from "./auth/AuthGate";
import type { AuthClient } from "./auth/authClient";
import { createMsalClient } from "./auth/msal";
import { createTestAuthClient } from "./auth/testAuth";
import { loadAppConfig } from "./config/appConfig";
import { setReleaseVersion } from "./config/releaseVersion";
import { t } from "./i18n/de";
import { ErrorFallback } from "./pages/ErrorFallback";
import { ErrorBoundary } from "./shell/ErrorBoundary";
import "@fontsource-variable/inter/wght.css";
import "@fontsource-variable/fraunces/wght.css";
import interLatinUrl from "@fontsource-variable/inter/files/inter-latin-wght-normal.woff2?url";
import "./styles/tokens.css";
import "./styles/global.css";

const fontPreload = document.createElement("link");
fontPreload.rel = "preload";
fontPreload.as = "font";
fontPreload.type = "font/woff2";
fontPreload.crossOrigin = "anonymous";
fontPreload.href = interLatinUrl;
document.head.appendChild(fontPreload);

const root = createRoot(document.getElementById("root")!);

async function start() {
  root.render(<p role="status">{t("loading")}</p>);
  try {
    const config = await loadAppConfig();
    setReleaseVersion(config.releaseVersion);
    const client: AuthClient =
      config.authMode === "test" ? createTestAuthClient() : await createMsalClient(config);
    root.render(
      <StrictMode>
        <ErrorBoundary>
          <AuthGate client={client} scopes={[config.apiScope]}>
            <App releaseVersion={config.releaseVersion} />
          </AuthGate>
        </ErrorBoundary>
      </StrictMode>,
    );
  } catch {
    root.render(<ErrorFallback variant="unexpected" onAction={() => window.location.reload()} />);
  }
}

void start();
