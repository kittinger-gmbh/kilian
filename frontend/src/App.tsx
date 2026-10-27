import { useState } from "react";
import { RouterProvider, createBrowserRouter } from "react-router";
import { useClientErrorReporting } from "./telemetry/useClientErrorReporting";
import { SessionProvider } from "./session/SessionProvider";
import { routes } from "./routes";

interface AppProps {
  releaseVersion: string;
}

export function App({ releaseVersion }: AppProps) {
  const [router] = useState(() => createBrowserRouter(routes));
  useClientErrorReporting(releaseVersion);
  return (
    <SessionProvider>
      <RouterProvider router={router} />
    </SessionProvider>
  );
}
