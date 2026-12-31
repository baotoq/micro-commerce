/// <reference types="vite/client" />

interface ImportMetaEnv {
  readonly VITE_OIDC_AUTHORITY: string
  readonly VITE_OIDC_CLIENT_ID: string
  /** "true" where the API gateway or the web server forwards /otlp to a collector (035). */
  readonly VITE_TELEMETRY?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
