import { metrics } from '@opentelemetry/api'
import type { PaymentEvent } from './payment.ts'

const meter = metrics.getMeter('MicroCommerce.Payment')
const attempts = meter.createCounter('shop.payment_attempts', { unit: '{attempt}', description: 'Payment Attempts that reached a status.' })
const refunds = meter.createCounter('shop.refunds', { unit: '{refund}', description: 'Refunds that were requested or completed.' })

/**
 * Counts what happens to Payment Attempts and Refunds. Confirmations can arrive more than once, so it counts what a save
 * changed and not the calls. The figures name no Account and no amount; the database stays the source of truth.
 */
export function count(events: readonly PaymentEvent[]): void {
  for (const event of events) {
    if (event.type === 'attempt') attempts.add(1, { status: event.status })
    else refunds.add(1, { status: event.type === 'refund-requested' ? 'Requested' : 'Completed', cause: event.refund.cause })
  }
}
