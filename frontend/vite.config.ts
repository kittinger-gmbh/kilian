import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";

// @types/node is not a dependency; this is the only Node global the config uses.
declare const process: { env: Record<string, string | undefined> };

const backend = "http://localhost:5000";

export default defineConfig({
  plugins: [react()],
  define: { __BUILD_VERSION__: JSON.stringify(process.env.RELEASE_VERSION || "dev") },
  server: {
    proxy: {
      "/api": backend,
      "/app-config.json": backend,
      "/test-auth": backend,
    },
  },
});
