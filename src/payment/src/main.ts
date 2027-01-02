import { readConfig } from './config.ts'
import { startPaymentService } from './service.ts'
import { stopTelemetry } from './telemetry.ts'

const stop = await startPaymentService(readConfig(process.env))

const shutDown = () => {
  stop()
    .then(stopTelemetry)
    .then(
      () => process.exit(0),
      (error: unknown) => {
        console.error(error)
        process.exit(1)
      },
    )
}
process.once('SIGTERM', shutDown)
process.once('SIGINT', shutDown)
