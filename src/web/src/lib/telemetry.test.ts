import { createServer, type Server } from 'node:http'
import type { AddressInfo } from 'node:net'
import { afterEach, beforeEach, expect, test, vi } from 'vitest'
import { frames, startTelemetry, template, withoutQuery } from './telemetry'

const id = '0197f0a1-1111-7222-8333-444455556666'

type Attribute = { key: string; value: { stringValue?: string; intValue?: number } }
type Exported = {
  resourceSpans?: { scopeSpans: { spans: { name: string; traceId: string; spanId: string; attributes: Attribute[] }[] }[] }[]
  resourceLogs?: { scopeLogs: { logRecords: { eventName: string; body?: { stringValue?: string }; attributes: Attribute[] }[] }[] }[]
}

const network = vi.fn<typeof fetch>()
let sdk: ReturnType<typeof startTelemetry>
let received: string[]
let collector: Server

/** What the collector received, as text and parsed. */
async function exported() {
  await sdk.shutdown()
  const parsed = received.map((b) => JSON.parse(b) as Exported)
  return {
    text: received.join(),
    spans: parsed
      .flatMap((p) => p.resourceSpans ?? [])
      .flatMap((r) => r.scopeSpans)
      .flatMap((s) => s.spans),
    events: parsed
      .flatMap((p) => p.resourceLogs ?? [])
      .flatMap((r) => r.scopeLogs)
      .flatMap((s) => s.logRecords),
  }
}

const attribute = (attributes: Attribute[], key: string) => attributes.find((a) => a.key === key)?.value.stringValue

beforeEach(async () => {
  received = []
  collector = createServer((request, response) => {
    let body = ''
    request.on('data', (chunk: Buffer) => (body += chunk.toString()))
    request.on('end', () => {
      received.push(body)
      response.writeHead(200, { 'Content-Type': 'application/json', 'Access-Control-Allow-Origin': '*' }).end('{}')
    })
  })
  await new Promise<void>((resolve) => collector.listen(0, '127.0.0.1', resolve))
  network.mockReset().mockImplementation(async () => new Response('{}', { status: 200 }))
  vi.stubGlobal('fetch', network)
  // jsdom has none; Web Vitals then reports nothing.
  vi.stubGlobal(
    'PerformanceObserver',
    class {
      static supportedEntryTypes = []
      observe() {}
      disconnect() {}
    },
  )
  sdk = startTelemetry(`http://127.0.0.1:${(collector.address() as AddressInfo).port}`)
})

afterEach(async () => {
  await sdk.shutdown()
  collector.closeAllConnections()
  collector.close()
  vi.unstubAllGlobals()
})

test('an API call is traced by its route, and the API joins the trace', async () => {
  await (await fetch(`/api/catalog/shop/products/${id}?q=secret-gift`)).text()

  const headers = new Headers(network.mock.calls[0]![1]?.headers)
  const { spans, text } = await exported()
  expect(spans).toHaveLength(1)
  expect(spans[0]!.name).toBe('GET /api/catalog/shop/products/{id}')
  expect(headers.get('traceparent')).toBe(`00-${spans[0]!.traceId}-${spans[0]!.spanId}-01`)
  expect(attribute(spans[0]!.attributes, 'url.full')).toBe(`${window.location.origin}/api/catalog/shop/products/${id}`)
  expect(text).not.toContain('secret-gift')
})

test('the open stream of Notifications is not traced, and other origins get no trace header', async () => {
  await fetch('/api/notifications/live')
  await (await fetch('https://identity.example/token', { headers: { Authorization: 'Bearer top-secret' } })).text()

  expect(new Headers(network.mock.calls[1]![1]?.headers).has('traceparent')).toBe(false)
  const { spans, text } = await exported()
  expect(spans.map((s) => s.name)).toEqual(['GET /token'])
  expect(text).not.toContain('top-secret')
})

test('an uncaught error is reported without its message', async () => {
  const error = new TypeError('12 Lê Lợi is not a number')
  window.dispatchEvent(new ErrorEvent('error', { error, message: error.message }))
  window.dispatchEvent(Object.assign(new Event('unhandledrejection'), { reason: 'Bea Buyer' }))

  const { events, text } = await exported()
  expect(events.map((e) => attribute(e.attributes, 'exception.message'))).toEqual(['Uncaught TypeError', 'Uncaught Error'])
  expect(events[0]!.body?.stringValue).toBe('Uncaught TypeError on /')
  expect(attribute(events[0]!.attributes, 'exception.stacktrace')).toContain('telemetry.test.ts')
  expect(text).not.toContain('Lê Lợi')
  expect(text).not.toContain('Bea Buyer')
})

test('addresses lose their query and their IDs', () => {
  expect(withoutQuery('http://localhost/?code=abc&state=def#x')).toBe('http://localhost/')
  expect(template(`/shops/${id}/products/${id.toUpperCase()}`)).toBe('/shops/{id}/products/{id}')
  expect(frames(undefined, 'x')).toBeUndefined()
})
