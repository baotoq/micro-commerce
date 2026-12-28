import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
import { fileURLToPath } from 'node:url'

// Aspire injects each service's address through service discovery. Proxying keeps the browser same-origin, so no
// service needs a CORS policy.
const cartUrl = process.env.services__cart__http__0
const catalogUrl = process.env.services__catalog__http__0
const notificationsUrl = process.env.services__notifications__http__0
const checkoutUrl = process.env.services__checkout__http__0
const inventoryUrl = process.env.services__inventory__http__0
const mediaUrl = process.env.services__media__http__0
const paymentUrl = process.env.services__payment__http__0

// Aspire also passes its dashboard's OTLP address and key. Browsers send their telemetry to /otlp and the proxy adds
// the key, so it never reaches the page (035). Browsers can't speak gRPC, so only an HTTP endpoint will do.
const { OTEL_EXPORTER_OTLP_ENDPOINT: otlpUrl, OTEL_EXPORTER_OTLP_PROTOCOL: otlpProtocol, OTEL_EXPORTER_OTLP_HEADERS: otlpHeaders } = process.env
const otlpProxy = otlpUrl && otlpProtocol?.startsWith('http/')
  ? {
      '/otlp': {
        target: otlpUrl,
        changeOrigin: true,
        secure: false,
        rewrite: (path: string) => path.replace(/^\/otlp/, ''),
        // "name=value,name=value"
        headers: Object.fromEntries((otlpHeaders ?? '').split(',').filter(Boolean).map((h) => {
          const [name, ...value] = h.split('=')
          return [name!.trim(), value.join('=')]
        })),
      },
    }
  : undefined

export default defineConfig(({ command }) => ({
  // Builds read it from .env.production instead.
  define: command === 'serve' && otlpProxy ? { 'import.meta.env.VITE_TELEMETRY': '"true"' } : {},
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
    proxy: {
      ...(catalogUrl && Object.fromEntries(
        ['/api/shop', '/api/admin/products', '/api/admin/categories'].map((path) => [path, { target: catalogUrl, changeOrigin: true }]),
      )),
      ...(checkoutUrl && Object.fromEntries(
        ['/api/orders', '/api/admin/orders'].map((path) => [path, { target: checkoutUrl, changeOrigin: true }]),
      )),
      ...(notificationsUrl && { '/api/notifications': { target: notificationsUrl, changeOrigin: true } }),
      ...(mediaUrl && { '/api/images': { target: mediaUrl, changeOrigin: true } }),
      ...(paymentUrl && Object.fromEntries(
        ['/api/payments', '/api/refunds', '/api/simulated-provider'].map((path) => [path, { target: paymentUrl, changeOrigin: true }]),
      )),
      ...(cartUrl && { '/api/cart': { target: cartUrl, changeOrigin: true } }),
      ...(inventoryUrl && Object.fromEntries(
        ['/api/availability', '/api/admin/stock'].map((path) => [path, { target: inventoryUrl, changeOrigin: true }]),
      )),
      ...otlpProxy,
    },
  },
}))
