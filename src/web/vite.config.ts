import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
import { fileURLToPath } from 'node:url'

// Aspire passes its dashboard's OTLP address. Where there is one, browsers send their telemetry to /otlp, which the API
// gateway (src/gateway) passes on (035). Browsers can't speak gRPC, so only an HTTP endpoint will do.
const { OTEL_EXPORTER_OTLP_ENDPOINT: otlpUrl, OTEL_EXPORTER_OTLP_PROTOCOL: otlpProtocol } = process.env
const telemetry = otlpUrl && otlpProtocol?.startsWith('http/')

export default defineConfig(({ command }) => ({
  // Builds read it from .env.production instead.
  define: command === 'serve' && telemetry ? { 'import.meta.env.VITE_TELEMETRY': '"true"' } : {},
  plugins: [react({ compiler: true }), tailwindcss()],
  resolve: {
    alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) },
  },
  test: {
    environment: 'jsdom',
    setupFiles: './src/test/setup.ts',
  },
  server: {
    port: process.env.PORT ? Number(process.env.PORT) : undefined,
    strictPort: true,
  },
}))
