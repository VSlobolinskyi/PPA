import react from '@vitejs/plugin-react';
import { loadEnv, type Plugin } from 'vite';
import { defineConfig } from 'vitest/config';

/**
 * The built page's Content-Security-Policy, as a meta tag at the top of `dist/index.html`'s head: its own origin for
 * everything, and the API's origin for its reads. Applied to the build alone: the dev server's HTML carries the React
 * plugin's preamble, an inline script that `default-src 'self'` would block. A build without `VITE_API_ORIGIN` fails,
 * since a built page reads the API there and Vite would leave an unset value out without a word.
 */
function contentSecurityPolicy(apiOrigin: string | undefined): Plugin {
  let policy = '';
  return {
    name: 'ppa-content-security-policy',
    apply: 'build',
    configResolved() {
      const origin = (apiOrigin ?? '').replace(/\/$/, '');
      if (!origin) {
        throw new Error(
          'VITE_API_ORIGIN is not set: a built page reads the API at that origin, such as https://api.example.com.',
        );
      }
      let parsed: URL;
      try {
        parsed = new URL(origin);
      } catch {
        throw new Error(`VITE_API_ORIGIN is not a URL: ${origin}`);
      }
      // An origin alone, so the policy gets one source expression and nothing else of the value.
      if (parsed.origin !== origin) {
        throw new Error(`VITE_API_ORIGIN must be an origin alone, such as https://api.example.com: ${origin}`);
      }
      policy = `default-src 'self'; connect-src 'self' ${origin}`;
    },
    transformIndexHtml() {
      return [
        {
          tag: 'meta',
          attrs: { 'http-equiv': 'Content-Security-Policy', content: policy },
          injectTo: 'head-prepend',
        },
      ];
    },
  };
}

// The dev server sends the API's routes to the API's origin, read from PPA_API_ORIGIN (from the environment or a
// local .env file, which git ignores), so the page on the dev server reads the API as its own origin and needs no
// CORS. A built page reads the API at VITE_API_ORIGIN instead (src/vite-env.d.ts), which the build requires.
// The .env files are read from the folder the dev server starts in, which is the page's folder: npm run dev runs there.
export default defineConfig(({ mode }) => {
  const apiOrigin = loadEnv(mode, '.', 'PPA_').PPA_API_ORIGIN;
  const toApi = apiOrigin ? { target: apiOrigin, changeOrigin: true } : undefined;
  return {
    plugins: [react(), contentSecurityPolicy(loadEnv(mode, '.', 'VITE_').VITE_API_ORIGIN)],
    server: {
      proxy: toApi ? { '/t/': toApi, '/health': toApi } : undefined,
    },
    test: {
      environment: 'jsdom',
    },
  };
});
