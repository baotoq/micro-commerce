#!/usr/bin/env node
// Tells the shop that many Orders were paid, all at once, so that work waits for Notifications and KEDA adds copies of it.
//   kubectl -n dev port-forward deployment/checkout 3500
//   node deploy/events.mjs [--count 5000] [--url http://localhost:3500]
// The Orders and their Accounts are made up, so nobody gets an email.
import { randomUUID } from 'node:crypto'
import { parseArgs } from 'node:util'

const { values } = parseArgs({
  options: {
    count: { type: 'string', default: '5000' },
    url: { type: 'string', default: 'http://localhost:3500' }, // Checkout's Dapr sidecar
  },
})
const count = Number(values.count)
const started = performance.now()
let sent = 0
let failed = 0

async function send() {
  while (sent < count) {
    sent++
    const orderId = randomUUID()
    const event = { eventId: `order-paid:${orderId}`, accountId: randomUUID(), orderId, total: 100_000 }
    const response = await fetch(`${values.url}/v1.0/publish/pubsub/order-paid`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(event),
    })
    if (!response.ok) failed++
  }
}

await Promise.all(Array.from({ length: 50 }, send))
console.log(`${count} events, ${failed} failed, in ${((performance.now() - started) / 1000).toFixed(1)} s`)
