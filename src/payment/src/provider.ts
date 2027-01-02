import { createHmac, timingSafeEqual } from 'node:crypto'
import type { PaymentAttemptId, RefundId } from './ids.ts'

/**
 * The company that collects and returns the money. The rest of the service knows it only through this contract and the
 * confirmations that it sends, so a real one can replace the simulated one. Card and bank details stay with it.
 */
export type PaymentProvider = {
  /** Opens its page for an attempt and returns where the Buyer finds it. */
  start(attempt: { id: PaymentAttemptId; amount: number; returnPath: string }): Promise<string>
  /** Returns money. It pays each Refund once, however often it is asked. */
  refund(refund: { id: RefundId; attemptId: PaymentAttemptId; amount: number }): Promise<void>
}

export class ProviderUnavailable extends Error {}

/** Stands in where no provider is configured: nothing can be paid. */
export const noProvider: PaymentProvider = {
  start: () => Promise.reject(new ProviderUnavailable('No payment provider is configured')),
  refund: () => Promise.reject(new ProviderUnavailable('No payment provider is configured')),
}

/** What the provider reports about an attempt. The amount is what it received, or was asked for when it declined. */
export type Confirmation = { attemptId: PaymentAttemptId; result: 'Approved' | 'Declined'; amount: number }

export const signatureHeader = 'payment-signature'

/** HMAC-SHA256 over the exact body, in hex. */
export const sign = (body: string, key: string) => createHmac('sha256', key).update(body).digest('hex')

export const isSigned = (body: string, signature: unknown, key: string) =>
  typeof signature === 'string' && isSame(signature, sign(body, key))

/** Compares secrets without telling, by the time it takes, how much of a guess was right. */
export function isSame(guess: string, secret: string): boolean {
  const [a, b] = [Buffer.from(guess), Buffer.from(secret)]
  return a.length === b.length && timingSafeEqual(a, b)
}
