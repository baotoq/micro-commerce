import type { AccountId, OrderId, RefundId } from './ids.ts'
import type { Database, Transaction } from './database.ts'
import { transact } from './database.ts'
import { currentTrace, inTrace, type Trace } from './trace.ts'

/**
 * The events that this service publishes. An event ID follows from what happened, so one that is sent twice carries the
 * same. Fields may be added; none may change its meaning or go.
 */
export type OutgoingEvent =
  /** The money for an Order arrived in full and in time. */
  | { topic: 'payment-succeeded'; data: { eventId: string; orderId: OrderId; amount: number; paidAt: string } }
  /** Money that the shop couldn't keep was returned. */
  | { topic: 'refund-completed'; data: { eventId: string; accountId: AccountId; orderId: OrderId; refundId: RefundId; amount: number } }

/** Stores an event in the transaction of the change that it announces (transactional outbox). */
export async function announce(tx: Transaction, event: OutgoingEvent): Promise<void> {
  await tx.query('INSERT INTO outbox (topic, payload, trace) VALUES ($1, $2, $3)', [event.topic, event.data, currentTrace()])
}

export type Publish = (topic: string, data: { eventId: string }) => Promise<void>

/** Hands the oldest event to the message broker, then forgets it. Between the two it can stop, and then sends it again. */
export const relayEvent = (db: Database, publish: Publish) => (): Promise<boolean> =>
  transact(db, async (tx) => {
    const { rows } = await tx.query<{ id: number; topic: string; payload: { eventId: string }; trace: Trace }>(
      'SELECT id, topic, payload, trace FROM outbox ORDER BY id LIMIT 1 FOR UPDATE SKIP LOCKED',
    )
    const event = rows[0]
    if (!event) return false
    await inTrace(event.trace, () => publish(event.topic, event.payload))
    await tx.query('DELETE FROM outbox WHERE id = $1', [event.id])
    return true
  })

/**
 * Publishes through the Dapr sidecar, which wraps the data in a CloudEvent. Without an ID from here, Dapr makes up another one
 * each time that the same event is sent. The type begins like the package of the protobuf file.
 */
export const daprPublisher =
  (daprUrl: string): Publish =>
  async (topic, data) => {
    const attributes = new URLSearchParams({
      'metadata.cloudevent.id': data.eventId,
      'metadata.cloudevent.type': `microcommerce.payment.v1.${topic}`,
    })
    const response = await fetch(`${daprUrl}/v1.0/publish/pubsub/${topic}?${attributes}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(data),
      signal: AbortSignal.timeout(10_000),
    })
    if (!response.ok) throw new Error(`The sidecar answered ${response.status} to ${topic}`)
  }
