import { describe, expect, it } from 'vitest'
import { newId, type AccountId, type OrderId, type PaymentAttemptId, type RefundId } from '../src/ids.ts'
import { Payment, PaymentRuleViolation } from '../src/payment.ts'

const opened = new Date('2026-12-28T09:00:00Z')
const after = (minutes: number) => new Date(opened.getTime() + minutes * 60_000)
const amount = 130_000

const open = () => Payment.open('order' as OrderId, 'buyer' as AccountId, amount, after(15), opened)

function start(payment: Payment, minutes: number): PaymentAttemptId {
  const id = newId<PaymentAttemptId>()
  payment.startAttempt(id, after(minutes))
  return id
}

const confirm = (payment: Payment, id: PaymentAttemptId, minutes: number, received = amount) =>
  payment.confirm(id, received, newId<RefundId>(), after(minutes))

const statuses = (payment: Payment) => payment.attempts.map((a) => a.status)

/** What was counted and announced: the events, without what they are about. */
const happened = (payment: Payment) => payment.events.map((e) => (e.type === 'attempt' ? e.status : e.type))

describe('a payment', () => {
  it('is paid once by the right amount in time', () => {
    const payment = open()
    const attempt = start(payment, 0)

    confirm(payment, attempt, 1)
    confirm(payment, attempt, 2)
    payment.decline(attempt)
    payment.close(after(3))

    expect(payment.paidAt).toEqual(after(1))
    expect(payment.whyNotPayable(after(3))).toBe('paid')
    expect(payment.refunds).toEqual([])
    expect(happened(payment)).toEqual(['InProgress', 'Succeeded'])
    expect(() => start(payment, 3)).toThrow(PaymentRuleViolation)
  })

  it('can be tried again until its deadline', () => {
    const payment = open()
    payment.decline(start(payment, 0))
    const second = start(payment, 1)
    start(payment, 2)
    payment.decline(second)

    expect(statuses(payment)).toEqual(['Failed', 'Abandoned', 'InProgress'])
    expect(payment.whyNotPayable(after(14.9))).toBeNull()
    expect(payment.whyNotPayable(after(15))).toBe('closed')
    expect(() => start(payment, 15)).toThrow(PaymentRuleViolation)
  })

  it.each(['declined', 'abandoned'])('counts the first money even from an attempt that was %s, and returns the second', (before) => {
    const payment = open()
    const first = start(payment, 0)
    if (before === 'declined') payment.decline(first)
    const second = start(payment, 1)

    confirm(payment, first, 2)
    confirm(payment, second, 3)

    expect(statuses(payment)).toEqual(['Succeeded', 'Abandoned'])
    expect(payment.refunds).toMatchObject([{ attemptId: second, amount, cause: 'AlreadyPaid', completedAt: null }])
  })

  it.each([
    ['after the deadline', false, 15],
    ['after it was closed', true, 5],
  ])('returns money that arrives %s, once', (_, close, minutes) => {
    const payment = open()
    const attempt = start(payment, 0)
    if (close) payment.close(after(4))

    confirm(payment, attempt, minutes)
    confirm(payment, attempt, minutes + 1)

    expect(payment.paidAt).toBeNull()
    expect(payment.refunds).toMatchObject([{ amount, cause: 'TooLate' }])
  })

  it('returns a wrong amount and can still be paid', () => {
    const payment = open()
    confirm(payment, start(payment, 0), 1, 5)

    expect(statuses(payment)).toEqual(['Failed'])
    expect(payment.refunds).toMatchObject([{ amount: 5, cause: 'WrongAmount' }])
    expect(payment.whyNotPayable(after(1))).toBeNull()
  })

  it('returns the money that counted when its Order was cancelled, once', () => {
    const payment = open()
    expect(() => payment.refundPaid(newId<RefundId>(), after(1))).toThrow(PaymentRuleViolation)
    confirm(payment, start(payment, 0), 1)

    const refund = payment.refundPaid(newId<RefundId>(), after(2))
    expect(payment.refundPaid(newId<RefundId>(), after(3))).toBe(refund)
    payment.completeRefund(refund.id, after(4))
    payment.completeRefund(refund.id, after(5))

    expect(payment.refunds).toMatchObject([{ amount, cause: 'OrderCancelled', completedAt: after(4) }])
    expect(happened(payment)).toEqual(['InProgress', 'Succeeded', 'refund-requested', 'refund-completed'])
  })

  it.each([0, -1, 1.5, Number.MAX_SAFE_INTEGER + 1])('is never for %d', (wrong) => {
    expect(() => Payment.open('order' as OrderId, 'buyer' as AccountId, wrong, after(15), opened)).toThrow(PaymentRuleViolation)
  })
})
