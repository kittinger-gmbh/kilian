import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";

const backend = "http://localhost:5000";

export default defineConfig({
  plugins: [react()],
  server: {
    proxy: {
      "/api": backend,
      "/app-config.json": backend,
      "/test-auth": backend,
    },
  },
});
