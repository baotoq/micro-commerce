import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
import { fileURLToPath } from 'node:url'

// Aspire injects the ApiService's address through service discovery. Proxying keeps the browser
// same-origin, so the API needs no CORS policy (research R9).
const apiUrl = process.env.services__apiservice__https__0 ?? process.env.services__apiservice__http__0

export default defineConfig({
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
    proxy: apiUrl
      ? {
          '/api': { target: apiUrl, changeOrigin: true, secure: false },
          '/health': { target: apiUrl, changeOrigin: true, secure: false },
        }
      : undefined,
  },
})
