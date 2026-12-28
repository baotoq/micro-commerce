// Loaded before everything else (see "start" in package.json), because it changes the libraries as they are loaded. The
// address to send to comes from the OTEL_* variables that Aspire sets. Without one, nothing is sent.
// Node's newer registerHooks doesn't work here yet: this hook is the only one that OpenTelemetry supports.
import { register } from 'node:module' // eslint-disable-line sonarjs/deprecation
import { FastifyOtelInstrumentation } from '@fastify/otel'
import { GrpcInstrumentation } from '@opentelemetry/instrumentation-grpc'
import { HttpInstrumentation } from '@opentelemetry/instrumentation-http'
import { PgInstrumentation } from '@opentelemetry/instrumentation-pg'
import { PinoInstrumentation } from '@opentelemetry/instrumentation-pino'
import { UndiciInstrumentation } from '@opentelemetry/instrumentation-undici'
import { NodeSDK } from '@opentelemetry/sdk-node'

let sdk: NodeSDK | null = null

if (process.env.OTEL_EXPORTER_OTLP_ENDPOINT) {
  register('@opentelemetry/instrumentation/hook.mjs', import.meta.url) // eslint-disable-line sonarjs/deprecation
  sdk = new NodeSDK({
    instrumentations: [
      new HttpInstrumentation({ ignoreIncomingRequestHook: (request) => request.url === '/health' }),
      new FastifyOtelInstrumentation({ registerOnInitialization: true }),
      new GrpcInstrumentation(),
      // The workers read their tables every second. Without a parent, each of those would be a trace of its own.
      new PgInstrumentation({ requireParentSpan: true }),
      new UndiciInstrumentation({ requireParentforSpans: true }),
      new PinoInstrumentation(),
    ],
  })
  sdk.start()
}

/** Sends what is left. */
export const stopTelemetry = (): Promise<void> => sdk?.shutdown() ?? Promise.resolve()
