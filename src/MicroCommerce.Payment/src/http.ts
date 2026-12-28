import type { FastifyError, FastifyInstance, FastifyReply, FastifyRequest } from 'fastify'
import type { Auth } from './auth.ts'
import { parseId, type OrderId, type PaymentAttemptId } from './ids.ts'
import { maxAmount, type Payment } from './payment.ts'
import type { Payments } from './payments.ts'
import { Problem, problems } from './problems.ts'
import { isSigned, signatureHeader, type Confirmation } from './provider.ts'
import type { ListedRefund, PaymentStore } from './store.ts'

export const idParams = { type: 'object', properties: { id: { type: 'string', format: 'uuid' } } } as const

const paging = {
  type: 'object',
  properties: { page: { type: 'integer', minimum: 1, default: 1 }, pageSize: { type: 'integer', minimum: 1, default: 20 } },
} as const
const maxPageSize = 100

type Dependencies = { payments: Payments; store: PaymentStore; auth: Auth; confirmationKey: string }

/** What the web app and the payment provider call. */
export function paymentRoutes(app: FastifyInstance, { payments, store, auth, confirmationKey }: Dependencies): void {
  app.get('/health', async (_request, reply) => reply.status((await store.isReachable()) ? 200 : 503).send())

  app.get<{ Params: { id: OrderId } }>('/api/payments/:id', { schema: { params: idParams } }, async (request) => {
    const { accountId } = await auth.signedIn(request.headers.authorization)
    const payment = await payments.ownedBy(accountId, request.params.id)
    if (!payment) throw problems.notFound()
    return toResponse(payment)
  })

  app.post<{ Params: { id: OrderId } }>('/api/payments/:id/attempts', { schema: { params: idParams } }, async (request, reply) => {
    const { accountId } = await auth.signedIn(request.headers.authorization)
    return reply.status(201).send(await payments.startAttempt(accountId, request.params.id))
  })

  // Public: the signature takes the place of a token. It covers these exact characters, so they are checked before they are
  // read. The provider repeats a confirmation until it gets a 2xx.
  app.post<{ Body: string }>('/api/payments/confirmations', async (request, reply) => {
    if (typeof request.body !== 'string' || !isSigned(request.body, request.headers[signatureHeader], confirmationKey)) {
      request.log.warn("A payment confirmation without the provider's signature was refused")
      throw problems.notSigned()
    }
    const confirmation = parseConfirmation(request.body)
    if (!confirmation) throw problems.notAConfirmation()
    if (!(await payments.record(confirmation))) {
      request.log.error({ attemptId: confirmation.attemptId }, "A confirmation named a Payment Attempt that doesn't exist")
      throw problems.notFound()
    }
    return reply.status(204).send()
  })

  // For Admins, who must see money of a wrong amount. It names no Buyer.
  app.get<{ Querystring: { page: number; pageSize: number } }>('/api/refunds', { schema: { querystring: paging } }, async (request) => {
    await auth.admin(request.headers.authorization)
    const { page } = request.query
    const pageSize = Math.min(request.query.pageSize, maxPageSize)
    const { items, totalCount } = await store.refunds(page, pageSize)
    return { items: items.map(toAdminResponse), page, pageSize, totalCount }
  })
}

/** Answers every failure with problem details, and tells nothing about those that nobody expected. */
export function answerErrors(error: FastifyError | Problem, request: FastifyRequest, reply: FastifyReply): FastifyReply {
  const problem = toProblem(error)
  if (problem.status >= 500) request.log.error({ err: error }, 'The request failed')
  const { status, type, message: title, errors } = problem
  return reply.status(status).type('application/problem+json').send({ type, title, status, errors })
}

function toProblem(error: FastifyError | Problem): Problem {
  if (error instanceof Problem) return error
  if (error.validation) {
    const errors: Record<string, string[]> = {}
    for (const { instancePath, params, message } of error.validation) {
      const field = instancePath.slice(1) || String(params.missingProperty ?? '')
      errors[field] = [...(errors[field] ?? []), `${field} ${message}.`.trimStart()]
    }
    return new Problem(400, 'One or more validation errors occurred.', undefined, errors)
  }
  const status = error.statusCode ?? 500
  return status < 500 ? new Problem(status, error.message) : new Problem(500, 'Something went wrong.')
}

function parseConfirmation(body: string): Confirmation | null {
  let value: Partial<Record<keyof Confirmation, unknown>> | null
  try {
    value = JSON.parse(body) as typeof value
  } catch {
    return null
  }
  const attemptId = parseId<PaymentAttemptId>(value?.attemptId)
  const { result, amount } = value ?? {}
  if (!attemptId || (result !== 'Approved' && result !== 'Declined')) return null
  return Number.isInteger(amount) && Number(amount) > 0 && Number(amount) <= maxAmount ? { attemptId, result, amount: Number(amount) } : null
}

const toResponse = (payment: Payment) => ({
  orderId: payment.orderId,
  amount: payment.amount,
  deadline: payment.deadline,
  paidAt: payment.paidAt,
  attempts: payment.attempts.map(({ id, status, startedAt }) => ({ id, status, startedAt })),
  refunds: payment.refunds.map(({ id, amount, cause, requestedAt, completedAt }) => ({ id, amount, cause, requestedAt, completedAt })),
})

const toAdminResponse = ({ id, orderId, attemptId, amount, orderTotal, cause, requestedAt, completedAt }: ListedRefund) =>
  ({ id, orderId, attemptId, amount, orderTotal, cause, requestedAt, completedAt })
