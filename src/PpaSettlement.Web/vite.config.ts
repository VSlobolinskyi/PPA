import react from '@vitejs/plugin-react';
import { loadEnv } from 'vite';
import { defineConfig } from 'vitest/config';

// The dev server sends the API's routes to the API's origin, read from PPA_API_ORIGIN (from the environment or a
// local .env file, which git ignores), so the page on the dev server reads the API as its own origin and needs no
// CORS. A built page reads the API at VITE_API_ORIGIN instead (src/vite-env.d.ts).
// The .env files are read from the folder the dev server starts in, which is the page's folder: npm run dev runs there.
export default defineConfig(({ mode }) => {
  const apiOrigin = loadEnv(mode, '.', 'PPA_').PPA_API_ORIGIN;
  const toApi = apiOrigin ? { target: apiOrigin, changeOrigin: true } : undefined;
  return {
    plugins: [react()],
    server: {
      proxy: toApi
        ? {
            // The page's own routes share the API's /t/ prefix. A browser opening or reloading one of them asks for
            // HTML and gets the page; the fetch layer's reads never ask for HTML, and go to the API.
            '/t/': {
              ...toApi,
              bypass: (request) => (request.headers.accept?.includes('text/html') ? '/index.html' : undefined),
            },
            '/health': toApi,
          }
        : undefined,
    },
    test: {
      environment: 'jsdom',
    },
  };
});
