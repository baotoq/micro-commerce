import type { FastifyBaseLogger } from 'fastify'
import { newId, type AccountId, type OrderId, type PaymentAttemptId, type RefundId } from './ids.ts'
import { Payment } from './payment.ts'
import { problems } from './problems.ts'
import { ProviderUnavailable, type Confirmation, type PaymentProvider } from './provider.ts'
import type { PaymentStore } from './store.ts'
import { inTrace } from './trace.ts'

export type Clock = () => Date

/** What can be done with payments, for HTTP and gRPC alike. */
export class Payments {
  readonly #store: PaymentStore
  readonly #provider: PaymentProvider
  readonly #clock: Clock
  readonly #log: FastifyBaseLogger

  constructor(store: PaymentStore, provider: PaymentProvider, clock: Clock, log: FastifyBaseLogger) {
    this.#store = store
    this.#provider = provider
    this.#clock = clock
    this.#log = log
  }

  /** False when it is open already, but with other values. */
  async open(orderId: OrderId, accountId: AccountId, amount: number, deadline: Date): Promise<boolean> {
    if (await this.#store.add(Payment.open(orderId, accountId, amount, deadline, this.#clock()))) {
      this.#log.info({ orderId }, 'Payment opened')
      return true
    }
    const existing = await this.#store.find(orderId)
    return existing?.accountId === accountId && existing.amount === amount && existing.deadline.getTime() === deadline.getTime()
  }

  /** The payment as it is afterwards; null when it was never opened. */
  async close(orderId: OrderId): Promise<Payment | null> {
    const closed = await this.#store.change(orderId, (p) => p.close(this.#clock()))
    return closed?.payment ?? null
  }

  /** Null when it was never opened. */
  async refund(orderId: OrderId): Promise<RefundId | null> {
    const refunded = await this.#store.change(orderId, (p) => p.refundPaid(newId<RefundId>(), this.#clock()))
    if (refunded) this.#log.warn({ orderId, refundId: refunded.result.id }, 'The money is returned, because the Order was cancelled')
    return refunded?.result.id ?? null
  }

  /** An Account's own payment; null when it isn't theirs. */
  async ownedBy(accountId: AccountId, orderId: OrderId): Promise<Payment | null> {
    const payment = await this.#store.find(orderId)
    return payment?.accountId === accountId ? payment : null
  }

  /**
   * Sends the Buyer to the provider. The provider comes first: when it can't be reached, the payment stays as it was. When
   * saving fails instead, nobody ever learns the page's address.
   */
  async startAttempt(accountId: AccountId, orderId: OrderId): Promise<{ attemptId: PaymentAttemptId; redirectUrl: string }> {
    const payment = await this.ownedBy(accountId, orderId)
    if (!payment) throw problems.notFound()
    refuseUnpayable(payment, this.#clock())

    const attemptId = newId<PaymentAttemptId>()
    const redirectUrl = await this.#provider
      .start({ id: attemptId, amount: payment.amount, returnPath: `/orders/${orderId}` })
      .catch((error: unknown) => {
        if (!(error instanceof ProviderUnavailable)) throw error
        this.#log.warn({ err: error, orderId }, "A Payment Attempt couldn't be started")
        throw problems.unavailable()
      })

    // Asking the provider took time, so it may have been paid or closed meanwhile.
    await this.#store.change(orderId, (p) => {
      const now = this.#clock()
      refuseUnpayable(p, now)
      p.startAttempt(attemptId, now)
    })
    this.#log.info({ orderId, attemptId }, 'Payment Attempt started')
    return { attemptId, redirectUrl }
  }

  /** Records what the provider says. False when it names an attempt that doesn't exist. */
  async record({ attemptId, result, amount }: Confirmation): Promise<boolean> {
    const orderId = await this.#store.orderOf(attemptId)
    if (!orderId) return false
    await this.#store.change(orderId, (p) => {
      if (result === 'Approved') p.confirm(attemptId, amount, newId<RefundId>(), this.#clock())
      else p.decline(attemptId)
    })
    this.#log.info({ orderId, attemptId, result }, 'The provider reported a Payment Attempt')
    return true
  }

  /** Asks the provider for one Refund that is due, until it accepts it, for as long as that takes. */
  async payOneRefund(): Promise<boolean> {
    const refund = await this.#store.nextOpenRefund(this.#clock())
    if (!refund) return false
    await inTrace(refund.trace, async () => {
      try {
        await this.#provider.refund(refund)
      } catch (error) {
        this.#log.error({ err: error, refundId: refund.id }, "The provider didn't take a Refund. It is asked again")
        await this.#store.postponeRefund(refund.id, this.#clock())
        return
      }
      await this.#store.change(refund.orderId, (p) => p.completeRefund(refund.id, this.#clock()))
      this.#log.info({ orderId: refund.orderId, refundId: refund.id }, 'Refund complete')
    })
    return true
  }
}

function refuseUnpayable(payment: Payment, now: Date): void {
  const reason = payment.whyNotPayable(now)
  if (reason) throw reason === 'paid' ? problems.paid() : problems.closed()
}
