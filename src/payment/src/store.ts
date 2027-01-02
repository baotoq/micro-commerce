import type { Database, Transaction } from './database.ts'
import { transact } from './database.ts'
import { count } from './figures.ts'
import type { AccountId, OrderId, PaymentAttemptId, RefundId } from './ids.ts'
import { announce, type OutgoingEvent } from './outbox.ts'
import { Payment, type AttemptStatus, type PaymentAttempt, type PaymentEvent, type Refund, type RefundCause } from './payment.ts'
import { currentTrace, type Trace } from './trace.ts'

type PaymentRow = { order_id: OrderId; account_id: AccountId; amount: number; deadline: Date; opened_at: Date; closed_at: Date | null }
type AttemptRow = {
  id: PaymentAttemptId
  status: AttemptStatus
  started_at: Date
  received_amount: number | null
  received_at: Date | null
}
type RefundRow = {
  id: RefundId
  attempt_id: PaymentAttemptId
  amount: number
  cause: RefundCause
  requested_at: Date
  completed_at: Date | null
}

export type ListedRefund = Refund & { readonly orderId: OrderId; readonly orderTotal: number }
export type OpenRefund = { id: RefundId; orderId: OrderId; attemptId: PaymentAttemptId; amount: number; trace: Trace }

/** Reads and saves payments. Changes to one payment take turns, whichever copy of the service makes them. */
export class PaymentStore {
  readonly #db: Database
  readonly #changed: () => void

  /** `changed` is told after each save that may have left an event or a Refund to deal with. */
  constructor(db: Database, changed: () => void) {
    this.#db = db
    this.#changed = changed
  }

  find(id: OrderId): Promise<Payment | null> {
    return transact(this.#db, (tx) => read(tx, id, 'FOR SHARE'))
  }

  /** False when there is one for the Order already. */
  async add(payment: Payment): Promise<boolean> {
    const { rowCount } = await this.#db.query(
      `INSERT INTO payments (order_id, account_id, amount, deadline, opened_at) VALUES ($1, $2, $3, $4, $5)
       ON CONFLICT (order_id) DO NOTHING`,
      [payment.orderId, payment.accountId, payment.amount, payment.deadline, payment.openedAt],
    )
    return rowCount === 1
  }

  /** Changes a payment and stores its events with it. Null when there is no such payment. */
  async change<T>(id: OrderId, work: (payment: Payment) => T): Promise<{ payment: Payment; result: T } | null> {
    const changed = await transact(this.#db, async (tx) => {
      const payment = await read(tx, id, 'FOR UPDATE')
      if (!payment) return null
      const result = work(payment)
      await save(tx, payment)
      return { payment, result }
    })
    if (changed && changed.payment.events.length > 0) {
      count(changed.payment.events)
      this.#changed()
    }
    return changed
  }

  async orderOf(attempt: PaymentAttemptId): Promise<OrderId | null> {
    const { rows } = await this.#db.query<{ order_id: OrderId }>('SELECT order_id FROM payment_attempts WHERE id = $1', [attempt])
    return rows[0]?.order_id ?? null
  }

  /** Newest first. */
  async refunds(page: number, pageSize: number): Promise<{ items: ListedRefund[]; totalCount: number }> {
    const { rows } = await this.#db.query<RefundRow & { order_id: OrderId; order_total: number }>(
      `SELECT r.*, p.amount AS order_total FROM refunds r JOIN payments p USING (order_id)
       ORDER BY r.requested_at DESC, r.id DESC LIMIT $1 OFFSET $2`,
      [pageSize, (page - 1) * pageSize],
    )
    const total = await this.#db.query<{ count: number }>('SELECT count(*) AS count FROM refunds')
    return {
      items: rows.map((r) => ({ ...toRefund(r), orderId: r.order_id, orderTotal: r.order_total })),
      totalCount: total.rows[0]!.count,
    }
  }

  /** The Refund that has waited longest for the provider, if one is due. */
  async nextOpenRefund(now: Date): Promise<OpenRefund | null> {
    const { rows } = await this.#db.query<RefundRow & { order_id: OrderId; trace: Trace }>(
      'SELECT * FROM refunds WHERE completed_at IS NULL AND next_try_at <= $1 ORDER BY next_try_at LIMIT 1',
      [now],
    )
    const row = rows[0]
    return row ? { id: row.id, orderId: row.order_id, attemptId: row.attempt_id, amount: row.amount, trace: row.trace } : null
  }

  /** The provider didn't take it: asks again after a pause that grows to a minute. */
  async postponeRefund(id: RefundId, now: Date): Promise<void> {
    await this.#db.query(
      `UPDATE refunds SET tries = tries + 1, next_try_at = $2::timestamptz + least(60, 2 ^ least(tries, 6)) * interval '1 second' WHERE id = $1`,
      [id, now],
    )
  }

  isReachable(): Promise<boolean> {
    return this.#db.query('SELECT 1').then(
      () => true,
      () => false,
    )
  }
}

async function read(tx: Transaction, id: OrderId, lock: 'FOR SHARE' | 'FOR UPDATE'): Promise<Payment | null> {
  const payments = await tx.query<PaymentRow>(`SELECT * FROM payments WHERE order_id = $1 ${lock}`, [id])
  const row = payments.rows[0]
  if (!row) return null
  const attempts = await tx.query<AttemptRow>('SELECT * FROM payment_attempts WHERE order_id = $1 ORDER BY started_at, id', [id])
  const refunds = await tx.query<RefundRow>('SELECT * FROM refunds WHERE order_id = $1 ORDER BY requested_at, id', [id])
  return new Payment({
    orderId: row.order_id,
    accountId: row.account_id,
    amount: row.amount,
    deadline: row.deadline,
    openedAt: row.opened_at,
    closedAt: row.closed_at,
    attempts: attempts.rows.map(toAttempt),
    refunds: refunds.rows.map(toRefund),
  })
}

async function save(tx: Transaction, payment: Payment): Promise<void> {
  await tx.query('UPDATE payments SET closed_at = $2 WHERE order_id = $1', [payment.orderId, payment.closedAt])
  for (const a of payment.attempts) {
    await tx.query(
      `INSERT INTO payment_attempts (id, order_id, status, started_at, received_amount, received_at) VALUES ($1, $2, $3, $4, $5, $6)
       ON CONFLICT (id) DO UPDATE SET status = excluded.status, received_amount = excluded.received_amount, received_at = excluded.received_at`,
      [a.id, payment.orderId, a.status, a.startedAt, a.received?.amount, a.received?.at],
    )
  }
  for (const r of payment.refunds) {
    await tx.query(
      `INSERT INTO refunds (id, order_id, attempt_id, amount, cause, requested_at, completed_at, next_try_at, trace)
       VALUES ($1, $2, $3, $4, $5, $6, $7, $6, $8)
       ON CONFLICT (id) DO UPDATE SET completed_at = excluded.completed_at`,
      [r.id, payment.orderId, r.attemptId, r.amount, r.cause, r.requestedAt, r.completedAt, currentTrace()],
    )
  }
  for (const event of payment.events) {
    const outgoing = toOutgoing(payment, event)
    if (outgoing) await announce(tx, outgoing)
  }
}

function toOutgoing(payment: Payment, event: PaymentEvent): OutgoingEvent | null {
  const { orderId, accountId } = payment
  if (event.type === 'attempt' && event.status === 'Succeeded') {
    const { amount, at } = event.attempt.received!
    return { topic: 'payment-succeeded', data: { eventId: `payment-succeeded:${orderId}`, orderId, amount, paidAt: at.toISOString() } }
  }
  if (event.type === 'refund-completed') {
    const { id, amount } = event.refund
    return { topic: 'refund-completed', data: { eventId: `refund-completed:${id}`, accountId, orderId, refundId: id, amount } }
  }
  return null
}

const toAttempt = (row: AttemptRow): PaymentAttempt => ({
  id: row.id,
  startedAt: row.started_at,
  status: row.status,
  received: row.received_amount !== null && row.received_at !== null ? { amount: row.received_amount, at: row.received_at } : null,
})

const toRefund = (row: RefundRow): Refund => ({
  id: row.id,
  attemptId: row.attempt_id,
  amount: row.amount,
  cause: row.cause,
  requestedAt: row.requested_at,
  completedAt: row.completed_at,
})
