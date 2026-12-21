import react from '@vitejs/plugin-react';
import { loadEnv } from 'vite';
import { defineConfig } from 'vitest/config';

// The dev server sends the API's routes to the API's origin, read from PPA_API_ORIGIN (from the environment or a
// local .env file, which git ignores), so the page on the dev server reads the API as its own origin and needs no
// CORS. A built page reads the API at VITE_API_ORIGIN instead (src/vite-env.d.ts).
// The .env files are read from this file's own folder, whatever folder Vite is started from. Vite sets Node's
// import.meta.dirname when it loads this file; the cast types it, since the page carries no Node types.
const configFolder = (import.meta as ImportMeta & { readonly dirname: string }).dirname;

export default defineConfig(({ mode }) => {
  const apiOrigin = loadEnv(mode, configFolder, 'PPA_').PPA_API_ORIGIN;
  const toApi = apiOrigin ? { target: apiOrigin, changeOrigin: true } : undefined;
  return {
    plugins: [react()],
    server: {
      proxy: toApi ? { '/t/': toApi, '/health': toApi } : undefined,
    },
    test: {
      environment: 'jsdom',
    },
  };
});
