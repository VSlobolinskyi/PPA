/// <reference types="vite/client" />

interface ImportMetaEnv {
  /**
   * The API's origin, such as `https://api.example.com`, with no trailing slash. Vite replaces it in the code at build
   * time. Unset, the page reads the API at its own origin, as on the dev server, whose proxy forwards the API's routes.
   */
  readonly VITE_API_ORIGIN?: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
