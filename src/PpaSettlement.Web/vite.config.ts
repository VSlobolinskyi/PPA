import react from '@vitejs/plugin-react';
import { loadEnv, type HtmlTagDescriptor, type Plugin } from 'vite';
import { defineConfig } from 'vitest/config';

/**
 * The form of a deployed API's origin: `https://`, a host of letters, digits, dots and hyphens, and an optional port.
 * So nothing but one source expression reaches the policy: no `;` that would start another directive, no quote, comma,
 * space or `*`.
 */
const originForm = /^https:\/\/[A-Za-z0-9.-]+(:[0-9]{1,5})?$/;

/**
 * The one form accepted over http: `127.0.0.1` or `localhost`, with its port. A page built for a test run reads an API
 * on the same machine, which has no certificate, and nothing it sends leaves the machine. `[::1]` is refused: a
 * policy's source cannot be written as an IPv6 address, so the browser would ignore it and block every read.
 */
const loopbackForm = /^http:\/\/(127\.0\.0\.1|localhost):[0-9]{1,5}$/;

/**
 * Whether the URL parser reads the value as an origin and writes it back unchanged; false where it cannot parse it,
 * such as a port above 65535.
 */
function parsesAsItself(origin: string): boolean {
  try {
    return new URL(origin).origin === origin;
  } catch {
    return false;
  }
}

/**
 * The built page's Content-Security-Policy for the API's origin, `VITE_API_ORIGIN`: its own origin for everything,
 * and the API's origin for its reads. One trailing `/` is dropped, as the page's client drops it. Throws, naming the
 * variable, when the value is unset or in neither form above.
 */
export function contentSecurityPolicyFor(apiOrigin: string | undefined): string {
  const origin = (apiOrigin ?? '').replace(/\/$/, '');
  if (!origin) {
    throw new Error(
      'VITE_API_ORIGIN is not set: a built page reads the API at that origin, such as https://api.example.com.',
    );
  }
  // The form first, then the URL parser's own reading of it: a host in capitals or a default port (:443, or :80 over
  // http) would be written differently by the browser, and the policy names the origin as the browser does.
  if (!(originForm.test(origin) || loopbackForm.test(origin)) || !parsesAsItself(origin)) {
    throw new Error(
      `VITE_API_ORIGIN must be an https origin alone, https://<host>[:port] in lower case, such as https://api.example.com, or this machine's over http, http://127.0.0.1:<port> or http://localhost:<port>: ${origin}`,
    );
  }
  return `default-src 'self'; connect-src 'self' ${origin}`;
}

/** The meta tag that carries the policy, first in the built page's head. */
export function contentSecurityPolicyTag(policy: string): HtmlTagDescriptor {
  return {
    tag: 'meta',
    attrs: { 'http-equiv': 'Content-Security-Policy', content: policy },
    injectTo: 'head-prepend',
  };
}

/**
 * The built page's Content-Security-Policy, as a meta tag at the top of `dist/index.html`'s head. Applied to the build
 * alone: the dev server's HTML carries the React plugin's preamble, an inline script that `default-src 'self'` would
 * block. A build without a valid `VITE_API_ORIGIN` fails before it starts, since a built page reads the API there and
 * Vite would leave an unset value out without a word.
 */
export function contentSecurityPolicy(apiOrigin: string | undefined): Plugin {
  let policy = '';
  return {
    name: 'ppa-content-security-policy',
    apply: 'build',
    configResolved() {
      policy = contentSecurityPolicyFor(apiOrigin);
    },
    transformIndexHtml() {
      return [contentSecurityPolicyTag(policy)];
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
