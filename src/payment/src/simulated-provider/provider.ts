import type { Database } from '../database.ts'
import { transact } from '../database.ts'
import { ProviderUnavailable, sign, signatureHeader, type Confirmation, type PaymentProvider } from '../provider.ts'
import type { PaymentAttemptId } from '../ids.ts'
import type { Clock } from '../payments.ts'
import { problems } from '../problems.ts'
import { currentTrace, inTrace, type Trace } from '../trace.ts'

/** Longer than the payment window, so that a Buyer can pay too late. */
const lifetime = 60 * 60_000
/** Like a real provider, it repeats a confirmation that wasn't accepted, but not for ever. */
const patience = 24 * 60 * 60_000
const pause = 5_000

export type SimulatedPayment = {
  attemptId: PaymentAttemptId
  amount: number
  returnPath: string
  status: 'Open' | 'Approved' | 'Declined' | 'Closed'
}

/** What to do with a payment: when to confirm it, and how many times. */
export type Decision = { approve: boolean; delaySeconds: number; times: number }

type PaymentRow = { attempt_id: PaymentAttemptId; amount: number; return_path: string; closes_at: Date; approved: boolean | null }

/**
 * A payment provider that moves no real money, for development and tests only. It plays another company: it has its own
 * tables, never touches the shop's, and tells the shop about a payment over HTTP.
 */
export class SimulatedProvider implements PaymentProvider {
  readonly #db: Database
  readonly #clock: Clock
  readonly #shop: { confirmationUrl: string; key: string }
  readonly #decided: () => void

  constructor(db: Database, clock: Clock, shop: { confirmationUrl: string; key: string }, decided: () => void) {
    this.#db = db
    this.#clock = clock
    this.#shop = shop
    this.#decided = decided
  }

  async start({ id, amount, returnPath }: Parameters<PaymentProvider['start']>[0]): Promise<string> {
    const closesAt = new Date(this.#clock().getTime() + lifetime)
    await this.#db
      .query('INSERT INTO simulated_provider.payments (attempt_id, amount, return_path, closes_at) VALUES ($1, $2, $3, $4)', [
        id,
        amount,
        returnPath,
        closesAt,
      ])
      .catch(unavailable)
    return `/simulated-provider/${id}`
  }

  async refund({ id, attemptId, amount }: Parameters<PaymentProvider['refund']>[0]): Promise<void> {
    // The same Refund again: it was already paid.
    await this.#db
      .query('INSERT INTO simulated_provider.refunds (id, attempt_id, amount) VALUES ($1, $2, $3) ON CONFLICT (id) DO NOTHING', [
        id,
        attemptId,
        amount,
      ])
      .catch(unavailable)
  }

  async find(id: PaymentAttemptId): Promise<SimulatedPayment | null> {
    const { rows } = await this.#db.query<PaymentRow>('SELECT * FROM simulated_provider.payments WHERE attempt_id = $1', [id])
    const row = rows[0]
    return row ? { attemptId: row.attempt_id, amount: row.amount, returnPath: row.return_path, status: statusOf(row, this.#clock()) } : null
  }

  async decide(id: PaymentAttemptId, { approve, delaySeconds, times }: Decision): Promise<void> {
    if (!(await this.find(id))) throw problems.notFound()
    const now = this.#clock()
    const due = new Date(now.getTime() + delaySeconds * 1_000)
    await transact(this.#db, async (tx) => {
      // Of two decisions at once, one finds it still open.
      const { rowCount } = await tx.query(
        'UPDATE simulated_provider.payments SET approved = $2 WHERE attempt_id = $1 AND approved IS NULL AND closes_at > $3',
        [id, approve, now],
      )
      if (rowCount !== 1) throw problems.decided()
      await tx.query(
        `INSERT INTO simulated_provider.confirmations (attempt_id, due_at, gives_up_at, trace)
         SELECT $1, $2, $3, $4 FROM generate_series(1, $5)`,
        [id, due, new Date(due.getTime() + patience), currentTrace(), times],
      )
    })
    this.#decided()
  }

  /** Sends the confirmation that is due, and sends it again later when the shop doesn't accept it. */
  sendOneConfirmation(): Promise<boolean> {
    return transact(this.#db, async (tx) => {
      const { rows } = await tx.query<{
        id: number
        attempt_id: PaymentAttemptId
        gives_up_at: Date
        trace: Trace
        amount: number
        approved: boolean
      }>(
        `SELECT c.*, p.amount, p.approved FROM simulated_provider.confirmations c JOIN simulated_provider.payments p USING (attempt_id)
         WHERE c.due_at <= $1 ORDER BY c.due_at, c.id LIMIT 1 FOR UPDATE OF c SKIP LOCKED`,
        [this.#clock()],
      )
      const row = rows[0]
      if (!row) return false
      const accepted = await inTrace(row.trace, () =>
        this.#send({ attemptId: row.attempt_id, result: row.approved ? 'Approved' : 'Declined', amount: row.amount }),
      )
      const again = new Date(this.#clock().getTime() + pause)
      if (accepted || again > row.gives_up_at) await tx.query('DELETE FROM simulated_provider.confirmations WHERE id = $1', [row.id])
      else await tx.query('UPDATE simulated_provider.confirmations SET due_at = $2 WHERE id = $1', [row.id, again])
      return true
    })
  }

  async #send(confirmation: Confirmation): Promise<boolean> {
    const body = JSON.stringify(confirmation)
    const response = await fetch(this.#shop.confirmationUrl, {
      method: 'POST',
      headers: { 'Content-Type': 'text/plain', [signatureHeader]: sign(body, this.#shop.key) },
      body,
      signal: AbortSignal.timeout(10_000),
    }).catch(() => null)
    return response?.ok ?? false
  }
}

function statusOf({ approved, closes_at }: PaymentRow, now: Date): SimulatedPayment['status'] {
  if (approved === null) return now < closes_at ? 'Open' : 'Closed'
  return approved ? 'Approved' : 'Declined'
}

function unavailable(error: unknown): never {
  throw new ProviderUnavailable("The simulated payment provider can't be reached", { cause: error })
}
