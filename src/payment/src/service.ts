import Fastify, { LogController, type FastifyBaseLogger, type FastifyInstance } from 'fastify'
import { Auth } from './auth.ts'
import type { Config } from './config.ts'
import { connect, migrate } from './database.ts'
import { serveGrpc } from './grpc.ts'
import { answerErrors, paymentRoutes } from './http.ts'
import { daprPublisher, relayEvent } from './outbox.ts'
import { Payments, type Clock } from './payments.ts'
import { problems } from './problems.ts'
import { noProvider } from './provider.ts'
import { SimulatedProvider } from './simulated-provider/provider.ts'
import { simulatedProviderRoutes } from './simulated-provider/routes.ts'
import { PaymentStore } from './store.ts'
import { Worker } from './worker.ts'

type Options = {
  clock?: Clock
  /** Set false in tests. */
  logger?: boolean
}

/** Starts everything. Returns how to stop it, which finishes what is under way. */
export async function startPaymentService(
  config: Config,
  { clock = () => new Date(), logger = true }: Options = {},
): Promise<() => Promise<void>> {
  const app: FastifyInstance = Fastify({
    // No addresses of people in the logs.
    logger: logger && { serializers: { req: ({ method, url }: { method: string; url: string }) => ({ method, url }) } },
    // The health check runs every few seconds and says nothing new.
    logController: new LogController({ disableRequestLogging: (request) => request.url === '/health' }),
    ajv: { customOptions: { allErrors: true } },
  })
  const log: FastifyBaseLogger = app.log
  await migrate(config.databaseUrl, log)
  const db = connect(config.databaseUrl, log)

  const workers: Worker[] = []
  const wake = () => workers.forEach((w) => w.wake())
  const store = new PaymentStore(db, wake)
  const simulated = config.simulatedProvider
    ? new SimulatedProvider(
        db,
        clock,
        { confirmationUrl: `http://127.0.0.1:${config.port}/api/payments/confirmations`, key: config.confirmationKey },
        wake,
      )
    : null
  const payments = new Payments(store, simulated ?? noProvider, clock, log)

  app.setErrorHandler(answerErrors)
  app.setNotFoundHandler(() => {
    throw problems.notFound()
  })
  paymentRoutes(app, { payments, store, auth: new Auth(config.oidc), confirmationKey: config.confirmationKey })
  if (simulated) simulatedProviderRoutes(app, simulated)

  const grpc = await serveGrpc(`${config.host}:${config.grpcPort}`, config.grpcToken, payments, log)
  await app.listen({ host: config.host, port: config.port })
  workers.push(
    new Worker('Sending an event', log, relayEvent(db, daprPublisher(config.daprUrl))),
    new Worker('Paying a Refund', log, () => payments.payOneRefund()),
  )
  if (simulated) workers.push(new Worker('Confirming a simulated payment', log, () => simulated.sendOneConfirmation()))
  workers.forEach((w) => w.start())

  return async () => {
    await Promise.all(workers.map((w) => w.stop()))
    await Promise.all([
      app.close(),
      new Promise<void>((resolve) => {
        grpc.tryShutdown(() => resolve())
      }),
    ])
    await db.end()
  }
}
