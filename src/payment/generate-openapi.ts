// Writes openapi.yaml from the routes and their schemas. `pnpm generate` runs it.
import { writeFile } from 'node:fs/promises'
import swagger from '@fastify/swagger'
import Fastify from 'fastify'
import { stringify } from 'yaml'
import { paymentRoutes } from './src/http.ts'
import { signatureHeader } from './src/provider.ts'
import { simulatedProviderRoutes } from './src/simulated-provider/routes.ts'

const app = Fastify()
await app.register(swagger, {
  openapi: {
    openapi: '3.1.0',
    info: { title: 'Payment', version: '1.0.0' },
    components: {
      securitySchemes: {
        bearer: { type: 'http', scheme: 'bearer', bearerFormat: 'JWT' },
        signature: { type: 'apiKey', in: 'header', name: signatureHeader },
      },
    },
  },
  refResolver: { buildLocalReference: (json, _baseUri, _fragment, i) => String(json.$id ?? `schema-${i}`) },
})
// Nothing is called, so the routes get nothing to work with.
const nothing = {} as never
paymentRoutes(app, { payments: nothing, store: nothing, auth: nothing, confirmationKey: '' })
simulatedProviderRoutes(app, nothing)
await app.ready()
await writeFile(new URL('openapi.yaml', import.meta.url), stringify(app.swagger(), { aliasDuplicateObjects: false, lineWidth: 0 }))
await app.close()
