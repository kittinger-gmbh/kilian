import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { App } from "./App";
import { AuthGate } from "./auth/AuthGate";
import type { AuthClient } from "./auth/authClient";
import { createMsalClient } from "./auth/msal";
import { createTestAuthClient } from "./auth/testAuth";
import { loadAppConfig } from "./config/appConfig";
import { ReleaseVersionContext } from "./config/releaseVersion";
import { t } from "./i18n/de";
import { ErrorFallback } from "./pages/ErrorFallback";
import { ErrorBoundary } from "./shell/ErrorBoundary";
import "./styles/tokens.css";
import "./styles/global.css";

const root = createRoot(document.getElementById("root")!);

async function start() {
  root.render(<p role="status">{t("loading")}</p>);
  try {
    const config = await loadAppConfig();
    const client: AuthClient =
      config.authMode === "test" ? createTestAuthClient() : await createMsalClient(config);
    root.render(
      <StrictMode>
        <ReleaseVersionContext value={config.releaseVersion}>
          <ErrorBoundary>
            <AuthGate client={client} scopes={[config.apiScope]}>
              <App releaseVersion={config.releaseVersion} />
            </AuthGate>
          </ErrorBoundary>
        </ReleaseVersionContext>
      </StrictMode>,
    );
  } catch {
    root.render(<ErrorFallback variant="unexpected" onAction={() => window.location.reload()} />);
  }
}

void start();
