import type { FastifyInstance } from 'fastify'
import type { PaymentAttemptId } from '../ids.ts'
import { problems } from '../problems.ts'
import { schemas } from '../schemas.ts'
import type { Decision, SimulatedProvider } from './provider.ts'

/**
 * What the simulated provider's page calls. Public, as a real provider's page is: whoever has the attempt's ID can decide
 * it, and only its Buyer gets that.
 */
export function simulatedProviderRoutes(app: FastifyInstance, provider: SimulatedProvider): void {
  app.get<{ Params: { id: PaymentAttemptId } }>(
    '/api/simulated-provider/payments/:id',
    { schema: schemas.simulatedPayment },
    async (request) => {
      const payment = await provider.find(request.params.id)
      if (!payment) throw problems.notFound()
      return payment
    },
  )

  app.post<{ Params: { id: PaymentAttemptId }; Body: Decision }>(
    '/api/simulated-provider/payments/:id/decision',
    { schema: schemas.decide },
    async (request, reply) => {
      await provider.decide(request.params.id, request.body)
      return reply.status(204).send()
    },
  )
}
