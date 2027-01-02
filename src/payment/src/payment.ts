import type { AccountId, OrderId, PaymentAttemptId, RefundId } from './ids.ts'

/** The largest amount that the shop can charge, which is also what a number holds exactly. */
export const maxAmount = Number.MAX_SAFE_INTEGER

/** In progress → Succeeded, Failed or Abandoned. Only the provider's confirmation makes it Succeeded. */
export type AttemptStatus = 'InProgress' | 'Succeeded' | 'Failed' | 'Abandoned'

export type RefundCause =
  /** The payment window had closed. */
  | 'TooLate'
  /** Another attempt had already paid. */
  | 'AlreadyPaid'
  /** The provider received another amount than was asked for. */
  | 'WrongAmount'
  /** It counted, but its Order was cancelled before Checkout heard of it. */
  | 'OrderCancelled'

/** One try at collecting the money. It keeps what the provider says it received, whether or not that counted. */
export type PaymentAttempt = {
  readonly id: PaymentAttemptId
  readonly startedAt: Date
  status: AttemptStatus
  /** Set once, which is what makes a repeated confirmation harmless. */
  received: { readonly amount: number; readonly at: Date } | null
}

/** Money that an attempt brought in and the shop can't keep, returned in full. */
export type Refund = {
  readonly id: RefundId
  readonly attemptId: PaymentAttemptId
  readonly amount: number
  readonly cause: RefundCause
  readonly requestedAt: Date
  /** When the provider accepted it. */
  completedAt: Date | null
}

/** What a change did, for the outbox and the figures. */
export type PaymentEvent =
  | { readonly type: 'attempt'; readonly attempt: PaymentAttempt; readonly status: AttemptStatus }
  | { readonly type: 'refund-requested'; readonly refund: Refund }
  | { readonly type: 'refund-completed'; readonly refund: Refund }

export class PaymentRuleViolation extends Error {}

type PaymentState = {
  orderId: OrderId
  accountId: AccountId
  amount: number
  /** When the payment window closes. */
  deadline: Date
  openedAt: Date
  closedAt: Date | null
  attempts: PaymentAttempt[]
  refunds: Refund[]
}

/**
 * The money for one Order. It owns its attempts and Refunds, because "at most one attempt succeeds" and "what can't be kept
 * is returned once" hold only if they all change together.
 */
export class Payment {
  readonly #state: PaymentState
  readonly #events: PaymentEvent[] = []

  constructor(state: PaymentState) {
    this.#state = state
  }

  static open(orderId: OrderId, accountId: AccountId, amount: number, deadline: Date, now: Date): Payment {
    if (!Number.isInteger(amount) || amount <= 0 || amount > maxAmount)
      throw new PaymentRuleViolation(`An amount is a whole number from 1 to ${maxAmount}`)
    return new Payment({ orderId, accountId, amount, deadline, openedAt: now, closedAt: null, attempts: [], refunds: [] })
  }

  get orderId() {
    return this.#state.orderId
  }
  get accountId() {
    return this.#state.accountId
  }
  get amount() {
    return this.#state.amount
  }
  get deadline() {
    return this.#state.deadline
  }
  get openedAt() {
    return this.#state.openedAt
  }
  get closedAt() {
    return this.#state.closedAt
  }
  /** Oldest first. */
  get attempts(): readonly PaymentAttempt[] {
    return this.#state.attempts
  }
  /** Oldest first; at most one per attempt. */
  get refunds(): readonly Refund[] {
    return this.#state.refunds
  }
  get events(): readonly PaymentEvent[] {
    return this.#events
  }

  /** When the money that counts arrived. */
  get paidAt(): Date | null {
    return this.#succeeded?.received?.at ?? null
  }

  /** Null when an attempt can be started, and otherwise why not. */
  whyNotPayable(now: Date): 'paid' | 'closed' | null {
    if (this.#succeeded) return 'paid'
    return this.closedAt || now >= this.deadline ? 'closed' : null
  }

  /** Starts an attempt. One that is still in progress is abandoned; the deadline stays as it is. */
  startAttempt(id: PaymentAttemptId, now: Date): void {
    if (this.whyNotPayable(now)) throw new PaymentRuleViolation('Only an open payment that nobody paid can be paid')
    this.#abandonAttempts()
    const attempt: PaymentAttempt = { id, startedAt: now, status: 'InProgress', received: null }
    this.#state.attempts.push(attempt)
    this.#events.push({ type: 'attempt', attempt, status: attempt.status })
  }

  /**
   * The provider received `amount` for an attempt. The first right amount in time counts, even from an attempt that was
   * abandoned or declined before. Any other money gets a Refund. Repeating it changes nothing.
   */
  confirm(id: PaymentAttemptId, amount: number, refundId: RefundId, now: Date): void {
    const attempt = this.#attempt(id)
    if (attempt.received) return
    const cause = this.#whyRefund(amount, now)
    attempt.received = { amount, at: now }
    if (cause) {
      if (attempt.status === 'InProgress') this.#move(attempt, 'Failed')
      this.#refund(refundId, attempt, amount, cause, now)
      return
    }
    this.#move(attempt, 'Succeeded')
    this.#abandonAttempts()
  }

  /** The provider declined an attempt. A confirmation or an abandonment that came first stands. */
  decline(id: PaymentAttemptId): void {
    const attempt = this.#attempt(id)
    if (attempt.status === 'InProgress') this.#move(attempt, 'Failed')
  }

  /** Nothing can pay it from now on, unless something already did. Repeating it changes nothing. */
  close(now: Date): void {
    if (this.closedAt || this.#succeeded) return
    this.#state.closedAt = now
    this.#abandonAttempts()
  }

  /** Returns the money that counted, because its Order can't be paid any more. Repeating it finds the same Refund. */
  refundPaid(refundId: RefundId, now: Date): Refund {
    const attempt = this.#succeeded
    if (!attempt?.received) throw new PaymentRuleViolation('Nobody paid it')
    return (
      this.refunds.find((r) => r.attemptId === attempt.id) ??
      this.#refund(refundId, attempt, attempt.received.amount, 'OrderCancelled', now)
    )
  }

  /** The provider accepted a Refund. Repeating it changes nothing. */
  completeRefund(id: RefundId, now: Date): void {
    const refund = this.refunds.find((r) => r.id === id)
    if (!refund) throw new PaymentRuleViolation('The payment has no such Refund')
    if (refund.completedAt) return
    refund.completedAt = now
    this.#events.push({ type: 'refund-completed', refund })
  }

  get #succeeded(): PaymentAttempt | undefined {
    return this.attempts.find((a) => a.status === 'Succeeded')
  }

  #attempt(id: PaymentAttemptId): PaymentAttempt {
    const attempt = this.attempts.find((a) => a.id === id)
    if (!attempt) throw new PaymentRuleViolation('The payment has no such attempt')
    return attempt
  }

  #whyRefund(amount: number, now: Date): RefundCause | null {
    if (amount !== this.amount) return 'WrongAmount'
    const reason = this.whyNotPayable(now)
    if (reason === 'paid') return 'AlreadyPaid'
    return reason === 'closed' ? 'TooLate' : null
  }

  #refund(id: RefundId, attempt: PaymentAttempt, amount: number, cause: RefundCause, now: Date): Refund {
    const refund: Refund = { id, attemptId: attempt.id, amount, cause, requestedAt: now, completedAt: null }
    this.#state.refunds.push(refund)
    this.#events.push({ type: 'refund-requested', refund })
    return refund
  }

  #move(attempt: PaymentAttempt, status: AttemptStatus): void {
    attempt.status = status
    this.#events.push({ type: 'attempt', attempt, status })
  }

  #abandonAttempts(): void {
    for (const attempt of this.attempts) if (attempt.status === 'InProgress') this.#move(attempt, 'Abandoned')
  }
}
