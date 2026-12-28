import { randomUUID } from 'node:crypto'

declare const kind: unique symbol

/** A UUID that names one kind of thing, so that an Order's can't be passed where an Account's is expected. */
type Id<Kind extends string> = string & { readonly [kind]: Kind }

export type OrderId = Id<'Order'>
export type AccountId = Id<'Account'>
export type PaymentAttemptId = Id<'PaymentAttempt'>
export type RefundId = Id<'Refund'>

const uuid = /^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i

/** Null when it isn't a UUID. */
export function parseId<T extends OrderId | AccountId | PaymentAttemptId | RefundId>(value: unknown): T | null {
  return typeof value === 'string' && uuid.test(value) ? (value.toLowerCase() as T) : null
}

export const newId = <T extends PaymentAttemptId | RefundId>() => randomUUID() as string as T
