#!/usr/bin/env node
// Asks what is in stock and reports failed requests.
//   node deploy/load.mjs [--seconds 60] [--rps 100] [--url http://localhost:5173/api/inventory/availability?productIds=00000000-0000-0000-0000-000000000001]
// --rps 0 sends as fast as 64 connections allow, which is what makes Inventory scale out.
import http from 'node:http'
import { parseArgs } from 'node:util'

const { values } = parseArgs({
  options: {
    seconds: { type: 'string', default: '60' },
    rps: { type: 'string', default: '100' },
    url: { type: 'string', default: 'http://localhost:5173/api/inventory/availability?productIds=00000000-0000-0000-0000-000000000001' },
  },
})
const seconds = Number(values.seconds)
const rps = Number(values.rps)
const connections = 64
const agent = new http.Agent({ keepAlive: true, maxSockets: rps ? Infinity : connections })
const start = performance.now()
const elapsed = () => (performance.now() - start) / 1000

const times = []
const failures = new Map() // second -> { reason: count }

function get() {
  const sent = performance.now()
  return new Promise((resolve) => {
    const done = (reason) => {
      if (!reason) times.push(performance.now() - sent)
      else {
        const second = Math.floor((sent - start) / 1000)
        const reasons = failures.get(second) ?? {}
        reasons[reason] = (reasons[reason] ?? 0) + 1
        failures.set(second, reasons)
      }
      resolve()
    }
    const request = http.get(values.url, { agent, timeout: 10_000 }, (response) => {
      response.resume()
      response.on('end', () => done(response.statusCode === 200 ? undefined : response.statusCode))
      response.on('error', (e) => done(e.code))
    })
    request.on('timeout', () => request.destroy(Object.assign(new Error('No answer within 10 s'), { code: 'TIMEOUT' })))
    request.on('error', (e) => done(e.code))
  })
}

const pending = []
if (rps) {
  for (let sent = 0; elapsed() < seconds; ) {
    for (; sent < elapsed() * rps; sent++) pending.push(get())
    await new Promise((r) => setTimeout(r, 5))
  }
} else {
  for (let i = 0; i < connections; i++) {
    pending.push((async () => { while (elapsed() < seconds) await get() })())
  }
}
await Promise.all(pending)

times.sort((a, b) => a - b)
const failed = [...failures.values()].flatMap(Object.values).reduce((a, b) => a + b, 0)
const total = times.length + failed
const p = (q) => `${Math.round(times[Math.floor(times.length * q)] ?? 0)} ms`
console.log(`${total} requests, ${failed} failed (${((failed / total) * 100).toFixed(2)}%), p50 ${p(0.5)}, p95 ${p(0.95)}, p99 ${p(0.99)}`)
for (const [second, reasons] of [...failures].sort(([a], [b]) => a - b)) console.log(`  at ${second} s:`, reasons)
agent.destroy()
