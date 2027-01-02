import { signatureHeader } from './provider.ts'

// What each call takes and gives. Fastify checks requests against it, and writes only the fields of a response that are
// named here. openapi.yaml is made from it, so after a change run `pnpm generate`.

const uuid = { type: 'string', format: 'uuid' } as const
const time = { type: 'string', format: 'date-time' } as const
const timeOrNull = { type: ['string', 'null'], format: 'date-time' } as const
const money = { type: 'integer', format: 'int64', description: 'In whole đồng.' } as const

/** An object that always has all of its fields. */
const all = <T extends Record<string, object>>(properties: T) =>
  ({ type: 'object', required: Object.keys(properties), properties }) as const

/** Every refusal. The service registers it once, and the others refer to it by its name. */
export const problem = {
  $id: 'ProblemDetails',
  type: 'object',
  required: ['title', 'status'],
  properties: {
    type: { type: 'string', description: 'Tells conflicts apart. It is left out when the status says enough.' },
    title: { type: 'string' },
    status: { type: 'integer' },
    errors: {
      type: 'object',
      description: 'What is wrong with each field.',
      additionalProperties: { type: 'array', items: { type: 'string' } },
    },
  },
} as const

const refusals = (described: Record<number, string>) =>
  Object.fromEntries(
    Object.entries({ ...described, default: 'Something went wrong.' }).map(([status, description]) => [
      status,
      { description, content: { 'application/problem+json': { schema: { $ref: 'ProblemDetails#' } } } },
    ]),
  )

const answer = (description: string, schema: object) => ({ description, content: { 'application/json': { schema } } })
const done = (description: string) => ({ description, type: 'null' }) as const

const signedIn = [{ bearer: [] }]
const notSignedIn = { 401: 'Not signed in.', 503: "sign-in-unavailable: the token can't be checked now." }
const params = all({ id: uuid })

const refund = {
  id: uuid,
  amount: money,
  cause: { type: 'string', enum: ['TooLate', 'AlreadyPaid', 'WrongAmount', 'OrderCancelled'] },
  requestedAt: time,
  completedAt: timeOrNull,
} as const

export const schemas = {
  payment: {
    operationId: 'getPayment',
    summary: "The payment of one of the Buyer's own Orders",
    security: signedIn,
    params,
    response: {
      200: answer(
        'The payment.',
        all({
          orderId: uuid,
          amount: money,
          deadline: time,
          paidAt: timeOrNull,
          attempts: {
            type: 'array',
            items: all({ id: uuid, status: { type: 'string', enum: ['InProgress', 'Succeeded', 'Failed', 'Abandoned'] }, startedAt: time }),
          },
          refunds: { type: 'array', items: all(refund) },
        }),
      ),
      ...refusals({ 400: "The ID isn't valid.", 404: 'The Buyer has no such payment.', ...notSignedIn }),
    },
  },
  startAttempt: {
    operationId: 'startPaymentAttempt',
    summary: "Start a Payment Attempt, and learn where the provider's page is",
    security: signedIn,
    params,
    response: {
      201: answer('Started.', all({ attemptId: uuid, redirectUrl: { type: 'string' } })),
      ...refusals({
        400: "The ID isn't valid.",
        404: 'The Buyer has no such payment.',
        409: 'payment-paid or payment-closed',
        ...notSignedIn,
        503: 'payment-unavailable or sign-in-unavailable',
      }),
    },
  },
  confirm: {
    operationId: 'confirmPayment',
    summary: 'What the payment provider says about an attempt',
    description: `The body is JSON sent as text/plain: {"attemptId", "result": "Approved" or "Declined", "amount"}. The ${signatureHeader} header holds the HMAC-SHA256 of these exact characters, in hex.`,
    security: [{ signature: [] }],
    response: {
      204: done('Recorded, now or before.'),
      ...refusals({ 400: "The body isn't a confirmation.", 401: "The signature isn't the provider's.", 404: 'No such attempt.' }),
    },
  },
  refunds: {
    operationId: 'listRefunds',
    summary: 'Every Refund, newest first, for Admins',
    security: signedIn,
    querystring: {
      type: 'object',
      properties: {
        page: { type: 'integer', minimum: 1, default: 1 },
        pageSize: { type: 'integer', minimum: 1, default: 20, description: 'At most 100: a larger page is cut.' },
      },
    },
    response: {
      200: answer(
        'A page of Refunds.',
        all({
          items: { type: 'array', items: all({ ...refund, orderId: uuid, attemptId: uuid, orderTotal: money }) },
          page: { type: 'integer' },
          pageSize: { type: 'integer' },
          totalCount: { type: 'integer' },
        }),
      ),
      ...refusals({ 400: 'page or pageSize is invalid.', 403: 'Not an Admin.', ...notSignedIn }),
    },
  },
  simulatedPayment: {
    operationId: 'getSimulatedPayment',
    summary: "What the simulated provider's page shows",
    params,
    response: {
      200: answer(
        'The payment at the provider.',
        all({
          attemptId: uuid,
          amount: money,
          returnPath: { type: 'string' },
          status: { type: 'string', enum: ['Open', 'Approved', 'Declined', 'Closed'] },
        }),
      ),
      ...refusals({ 400: "The ID isn't valid.", 404: 'No such payment.' }),
    },
  },
  decide: {
    operationId: 'decideSimulatedPayment',
    summary: 'Approve or decline a simulated payment',
    params,
    body: {
      type: 'object',
      required: ['approve'],
      properties: {
        approve: { type: 'boolean' },
        delaySeconds: { type: 'integer', minimum: 0, maximum: 3600, default: 0 },
        times: { type: 'integer', minimum: 1, maximum: 10, default: 1, description: 'How often the confirmation is sent.' },
      },
    },
    response: {
      204: done('Decided.'),
      ...refusals({ 400: 'The ID or the decision is invalid.', 404: 'No such payment.', 409: 'simulated-payment-decided' }),
    },
  },
}
