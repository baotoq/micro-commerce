import type { FastifyInstance } from 'fastify'
import type { PaymentAttemptId } from '../ids.ts'
import { problems } from '../problems.ts'
import { idParams } from '../http.ts'
import type { Decision, SimulatedProvider } from './provider.ts'

const decision = {
  type: 'object',
  required: ['approve'],
  properties: {
    approve: { type: 'boolean' },
    delaySeconds: { type: 'integer', minimum: 0, maximum: 3600, default: 0 },
    times: { type: 'integer', minimum: 1, maximum: 10, default: 1 },
  },
} as const

/**
 * What the simulated provider's page calls. Public, as a real provider's page is: whoever has the attempt's ID can decide
 * it, and only its Buyer gets that.
 */
export function simulatedProviderRoutes(app: FastifyInstance, provider: SimulatedProvider): void {
  app.get<{ Params: { id: PaymentAttemptId } }>('/api/simulated-provider/payments/:id', { schema: { params: idParams } }, async (request) => {
    const payment = await provider.find(request.params.id)
    if (!payment) throw problems.notFound()
    return payment
  })

  app.post<{ Params: { id: PaymentAttemptId }; Body: Decision }>(
    '/api/simulated-provider/payments/:id/decision', { schema: { params: idParams, body: decision } }, async (request, reply) => {
      await provider.decide(request.params.id, request.body)
      return reply.status(204).send()
    })
}
