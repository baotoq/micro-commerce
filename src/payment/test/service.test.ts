import { randomInt, randomUUID } from 'node:crypto'
import { status } from '@grpc/grpc-js'
import { afterAll, beforeAll, describe, expect, it } from 'vitest'
import { Shop, until, type PaymentBody } from './shop.ts'

let shop: Shop
beforeAll(async () => {
  shop = await Shop.start()
})
afterAll(() => shop?.end())

const amount = 130_000
const refunded = (payment: PaymentBody) => payment.refunds.length > 0 && payment.refunds.every((r) => r.completedAt)
const problem = async (response: Response) =>
  (await response.json()) as { type?: string; title: string; status: number; errors?: Record<string, string[]> }

/** What the provider's own books say about a Refund. */
async function returnedByProvider(refundId: string): Promise<number> {
  const { rows } = await shop.db.query<{ amount: string }>('SELECT amount FROM simulated_provider.refunds WHERE id = $1', [refundId])
  return rows.reduce((sum, row) => sum + Number(row.amount), 0)
}

describe('paying', () => {
  it('takes the money that a Buyer approves, and tells Checkout once however often the provider confirms it', async () => {
    const buyer = await shop.opened()
    const started = await buyer.startAttempt()
    expect(started.status).toBe(201)
    const { attemptId, redirectUrl } = (await started.json()) as { attemptId: string; redirectUrl: string }
    expect(redirectUrl).toBe(`/simulated-provider/${attemptId}`)
    expect(
      await (await shop.request(`/api${redirectUrl.replace('/simulated-provider/', '/simulated-provider/payments/')}`)).json(),
    ).toEqual({ attemptId, amount, returnPath: `/orders/${buyer.orderId}`, status: 'Open' })

    expect((await shop.decide(attemptId, { approve: true, times: 3 })).status).toBe(204)

    const paid = await until(
      () => buyer.payment(),
      (p) => p.paidAt !== null,
    )
    expect(paid).toMatchObject({ orderId: buyer.orderId, amount, attempts: [{ id: attemptId, status: 'Succeeded' }], refunds: [] })
    await until(confirmationsLeft, (left) => left === 0)
    const events = await until(
      () => shop.about(buyer.orderId, 'payment-succeeded'),
      (e) => e.length > 0,
    )
    expect(events.map((e) => e.data)).toEqual([
      { eventId: `payment-succeeded:${buyer.orderId}`, orderId: buyer.orderId, amount, paidAt: paid.paidAt },
    ])
    expect(events[0]).toMatchObject({ id: `payment-succeeded:${buyer.orderId}`, type: 'microcommerce.payment.v1.payment-succeeded' })

    const again = await buyer.startAttempt()
    expect([again.status, (await problem(again)).type]).toEqual([409, 'payment-paid'])
    const decided = await shop.decide(attemptId, { approve: false })
    expect([decided.status, (await problem(decided)).type]).toEqual([409, 'simulated-payment-decided'])
  })

  it('counts two declines and an approval as three attempts and one payment', async () => {
    const buyer = await shop.opened()
    for (let declined = 1; declined <= 2; declined++) {
      await shop.decide(await buyer.started(), { approve: false })
      await until(
        () => buyer.payment(),
        (p) => p.attempts.filter((a) => a.status === 'Failed').length === declined,
      )
    }
    await shop.decide(await buyer.started(), { approve: true })

    const paid = await until(
      () => buyer.payment(),
      (p) => p.paidAt !== null,
    )
    expect(paid.attempts.map((a) => a.status)).toEqual(['Failed', 'Failed', 'Succeeded'])
  })

  it('returns the second payment of a Buyer who pays in two tabs, and announces it', async () => {
    const buyer = await shop.opened()
    const [first, second] = [await buyer.started(), await buyer.started()]
    expect((await buyer.payment()).attempts.map((a) => a.status)).toEqual(['Abandoned', 'InProgress'])

    await shop.decide(first, { approve: true })
    await until(
      () => buyer.payment(),
      (p) => p.paidAt !== null,
    )
    await shop.decide(second, { approve: true })

    const payment = await until(() => buyer.payment(), refunded)
    expect(payment.refunds).toMatchObject([{ amount, cause: 'AlreadyPaid' }])
    const refundId = payment.refunds[0]!.id
    expect(await returnedByProvider(refundId)).toBe(amount)
    const events = await until(
      () => shop.about(buyer.orderId, 'refund-completed'),
      (e) => e.length > 0,
    )
    expect(events.map((e) => e.data)).toEqual([
      { eventId: `refund-completed:${refundId}`, accountId: buyer.accountId, orderId: buyer.orderId, refundId, amount },
    ])
  })

  it('returns money that arrives after the deadline', async () => {
    const buyer = await shop.opened()
    const attemptId = await buyer.started()
    shop.aheadBy = 15 * 60_000
    try {
      expect((await shop.confirm({ attemptId, result: 'Approved', amount })).status).toBe(204)
      const refused = await buyer.startAttempt()
      expect([refused.status, (await problem(refused)).type]).toEqual([409, 'payment-closed'])
    } finally {
      shop.aheadBy = 0
    }

    const payment = await until(() => buyer.payment(), refunded)
    expect(payment).toMatchObject({ paidAt: null, refunds: [{ amount, cause: 'TooLate' }] })
  })

  it('counts confirmations that arrive at once, again and in the wrong order as one', async () => {
    const buyer = await shop.opened()
    const attemptId = await buyer.started()

    const answers = await Promise.all(Array.from({ length: 5 }, () => shop.confirm({ attemptId, result: 'Approved', amount })))
    answers.push(await shop.confirm({ attemptId, result: 'Declined', amount }))

    expect(answers.map((a) => a.status)).toEqual(Array.from({ length: 6 }, () => 204))
    expect(await buyer.payment()).toMatchObject({ attempts: [{ status: 'Succeeded' }], refunds: [] })
  })

  it('refuses confirmations that are made up', async () => {
    const buyer = await shop.opened()
    const attemptId = await buyer.started()
    const approved = { attemptId, result: 'Approved', amount }

    expect((await shop.confirm(approved, 'guessed')).status).toBe(401)
    expect((await shop.request('/api/payments/confirmations', { method: 'POST', body: approved })).status).toBe(401)
    for (const body of [
      'not json',
      'null',
      '{}',
      { ...approved, amount: 0 },
      { ...approved, amount: 1.5 },
      { ...approved, result: 'Maybe' },
    ]) {
      expect((await shop.confirm(body)).status).toBe(400)
    }
    expect((await shop.confirm({ ...approved, attemptId: randomUUID() })).status).toBe(404)

    expect(await buyer.payment()).toMatchObject({ paidAt: null, attempts: [{ status: 'InProgress' }] })
  })

  it('is only for the Buyer whose Order it is', async () => {
    const buyer = await shop.opened()
    const path = `/api/payments/${buyer.orderId}`
    const stranger = await shop.token(randomUUID(), { roles: ['admin'] })

    for (const [request, method] of [
      [path, 'GET'],
      [`${path}/attempts`, 'POST'],
    ] as const) {
      expect((await shop.request(request, { method, token: stranger })).status).toBe(404)
      expect((await shop.request(request, { method })).status).toBe(401)
      expect((await shop.request(request, { method, token: 'made-up' })).status).toBe(401)
      expect((await shop.request(request, { method, token: await shop.token(buyer.accountId, { expires: '-1m' }) })).status).toBe(401)
      expect((await shop.request(request, { method, token: await shop.token(buyer.accountId, { audience: 'another' }) })).status).toBe(401)
    }
  })

  it('names the fields of a decision that are out of range', async () => {
    const attemptId = await (await shop.opened()).started()
    const response = await shop.request(`/api/simulated-provider/payments/${attemptId}/decision`, {
      method: 'POST',
      body: { approve: true, delaySeconds: 3601, times: 0 },
    })

    expect(response.status).toBe(400)
    expect(response.headers.get('content-type')).toContain('application/problem+json')
    expect(Object.keys((await problem(response)).errors!).sort((a, b) => a.localeCompare(b))).toEqual(['delaySeconds', 'times'])
    expect((await shop.decide(randomUUID(), { approve: true })).status).toBe(404)
  })
})

describe('Refunds', () => {
  it('are listed for Admins only', async () => {
    const buyer = await shop.opened()
    const attemptId = await buyer.started()
    await shop.confirm({ attemptId, result: 'Approved', amount: 5 })
    await until(() => buyer.payment(), refunded)

    const response = await shop.request('/api/refunds?pageSize=500', { token: await shop.token(randomUUID(), { roles: ['admin'] }) })

    const page = (await response.json()) as { items: { orderId: string }[]; page: number; pageSize: number; totalCount: number }
    expect([page.page, page.pageSize, page.totalCount]).toEqual([1, 100, page.items.length])
    expect(page.items.find((r) => r.orderId === buyer.orderId)).toMatchObject({
      attemptId,
      amount: 5,
      orderTotal: amount,
      cause: 'WrongAmount',
    })
    expect((await shop.request('/api/refunds', { token: buyer.token })).status).toBe(403)
    expect((await shop.request('/api/refunds')).status).toBe(401)
  })
})

describe('Checkout', () => {
  const refusal = (work: Promise<unknown>) =>
    work.then(
      () => null,
      (error: { code: number }) => error.code,
    )

  it('opens a payment once, whatever it is asked', async () => {
    const request = {
      orderId: randomUUID(),
      accountId: randomUUID(),
      amount: 5_000,
      deadline: { seconds: 2_000_000_000, nanos: 123_456_700 },
    }

    await shop.call('OpenPayment', request)
    await shop.call('OpenPayment', request)

    expect(await refusal(shop.call('OpenPayment', { ...request, amount: 6_000 }))).toBe(status.ALREADY_EXISTS)
    for (const wrong of [{ orderId: 'x' }, { accountId: '' }, { amount: 0 }, { deadline: null }]) {
      expect(await refusal(shop.call('OpenPayment', { ...request, ...wrong }))).toBe(status.INVALID_ARGUMENT)
    }
  })

  it('closes a payment that nobody paid, so that late money comes back', async () => {
    const buyer = await shop.opened()
    const attemptId = await buyer.started()

    expect(await shop.call('ClosePayment', { orderId: buyer.orderId })).toEqual({ paidAt: null })
    expect(await shop.call('ClosePayment', { orderId: buyer.orderId })).toEqual({ paidAt: null })
    await shop.decide(attemptId, { approve: true })

    const payment = await until(() => buyer.payment(), refunded)
    expect(payment).toMatchObject({ attempts: [{ status: 'Abandoned' }], refunds: [{ cause: 'TooLate' }] })
    expect(shop.about(buyer.orderId, 'payment-succeeded')).toEqual([])
  })

  it('learns when it was paid instead of closing it, and can have the money returned once', async () => {
    const buyer = await shop.opened()
    expect(await refusal(shop.call('RefundPayment', { orderId: buyer.orderId }))).toBe(status.FAILED_PRECONDITION)
    await shop.confirm({ attemptId: await buyer.started(), result: 'Approved', amount })
    const paidAt = new Date((await buyer.payment()).paidAt!).getTime()

    const closed = await shop.call<object, { paidAt: { seconds: number; nanos: number } }>('ClosePayment', { orderId: buyer.orderId })
    expect(closed.paidAt.seconds * 1_000 + closed.paidAt.nanos / 1_000_000).toBe(paidAt)

    const [first, second] = await Promise.all(
      [1, 2].map(() => shop.call<object, { refundId: string }>('RefundPayment', { orderId: buyer.orderId })),
    )
    expect(second).toEqual(first)
    const payment = await until(() => buyer.payment(), refunded)
    expect(payment.refunds).toMatchObject([{ id: first!.refundId, amount, cause: 'OrderCancelled' }])
  })

  it('decides with the Buyer at the same moment, and exactly one of them wins', async () => {
    const outcomes = await Promise.all(
      Array.from({ length: 20 }, async () => {
        const buyer = await shop.opened()
        const attemptId = await buyer.started()
        const [closed] = await Promise.all([
          shop.call<object, { paidAt: unknown }>('ClosePayment', { orderId: buyer.orderId }),
          shop.confirm({ attemptId, result: 'Approved', amount }),
        ])
        return { saysPaid: closed.paidAt !== null, payment: await buyer.payment() }
      }),
    )

    for (const { saysPaid, payment } of outcomes) {
      expect(payment.paidAt !== null).toBe(saysPaid)
      expect(payment.refunds).toHaveLength(saysPaid ? 0 : 1)
    }
  })

  it('is the only one who can call', async () => {
    const orderId = randomUUID()
    expect(await refusal(shop.call('ClosePayment', { orderId }, 'guessed'))).toBe(status.UNAUTHENTICATED)
    expect(await refusal(shop.call('ClosePayment', { orderId }))).toBe(status.NOT_FOUND)
    expect(await refusal(shop.call('RefundPayment', { orderId }))).toBe(status.NOT_FOUND)
  })
})

it('is healthy once it answers', async () => {
  expect((await shop.request('/health')).status).toBe(200)
})

describe('when something is away', () => {
  it('still tells Checkout of a payment that was stored right before the service stopped', async () => {
    const buyer = await shop.opened()
    const attemptId = await buyer.started()
    shop.brokerIsAway = true
    await shop.confirm({ attemptId, result: 'Approved', amount })
    await shop.halt()
    expect(shop.about(buyer.orderId, 'payment-succeeded')).toEqual([])

    shop.brokerIsAway = false
    await shop.run()

    await until(
      () => shop.about(buyer.orderId, 'payment-succeeded'),
      (e) => e.length === 1,
    )
  })

  it('starts nothing without a provider, and pays the Refunds that are open when there is one', async () => {
    const buyer = await shop.opened()
    const attemptId = await buyer.started()
    await shop.run({ simulatedProvider: false })

    const refused = await buyer.startAttempt()
    expect([refused.status, (await problem(refused)).type]).toEqual([503, 'payment-unavailable'])
    expect((await shop.request(`/api/simulated-provider/payments/${attemptId}`)).status).toBe(404)
    await shop.confirm({ attemptId, result: 'Approved', amount: 5 })
    const { rows } = await until(
      () => shop.db.query<{ tries: number }>('SELECT tries FROM refunds WHERE order_id = $1', [buyer.orderId]),
      (r) => r.rows[0]!.tries > 0,
    )
    expect(rows).toHaveLength(1)
    expect(await buyer.payment()).toMatchObject({ attempts: [{ status: 'Failed' }], refunds: [{ completedAt: null }] })

    await shop.run()
    const payment = await until(() => buyer.payment(), refunded)
    expect(await returnedByProvider(payment.refunds[0]!.id)).toBe(5)
  })
})

it('accounts for every amount that it received', async () => {
  const received = { kept: 0, returned: 0, total: 0 }
  await Promise.all(
    Array.from({ length: 40 }, async () => {
      const buyer = await shop.opened()
      const attempts: string[] = []
      for (let i = randomInt(1, 4); i > 0; i--) attempts.push(await buyer.started())
      if (randomInt(3) === 0) await shop.call('ClosePayment', { orderId: buyer.orderId })
      const approved = await decideAll(attempts)
      const payment = await until(
        () => buyer.payment(),
        (p) => p.refunds.length === approved - (p.paidAt ? 1 : 0) && p.refunds.every((r) => r.completedAt),
      )
      received.total += approved * amount
      received.kept += payment.paidAt ? amount : 0
      for (const refund of payment.refunds) {
        // Not in one line: `+=` would read the sum before it waits, and lose what others add meanwhile.
        const returned = await returnedByProvider(refund.id)
        received.returned += returned
      }
    }),
  )

  expect(received.kept).toBeGreaterThan(0)
  expect(received.returned).toBeGreaterThan(0)
  expect(received.kept + received.returned).toBe(received.total)
})

async function decideAll(attempts: string[]): Promise<number> {
  const decisions = attempts.map((id) => ({ id, approve: randomInt(3) > 0 }))
  await Promise.all(decisions.map(({ id, approve }) => shop.decide(id, { approve, delaySeconds: randomInt(3), times: randomInt(1, 4) })))
  return decisions.filter((d) => d.approve).length
}

async function confirmationsLeft(): Promise<number> {
  const { rows } = await shop.db.query<{ left: string }>('SELECT count(*) AS left FROM simulated_provider.confirmations')
  return Number(rows[0]!.left)
}
