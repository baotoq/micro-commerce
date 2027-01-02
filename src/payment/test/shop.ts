import { randomBytes, randomUUID } from 'node:crypto'
import { createServer, type IncomingMessage, type Server } from 'node:http'
import type { AddressInfo } from 'node:net'
import { setTimeout as sleep } from 'node:timers/promises'
import * as grpc from '@grpc/grpc-js'
import { loadSync } from '@grpc/proto-loader'
import { PostgreSqlContainer, type StartedPostgreSqlContainer } from '@testcontainers/postgresql'
import { exportJWK, generateKeyPair, SignJWT, type CryptoKey } from 'jose'
import pg from 'pg'
import type { Config } from '../src/config.ts'
import type { PaymentServiceClient } from '../src/generated/microcommerce/payment/v1/PaymentService.ts'
import type { ProtoGrpcType } from '../src/generated/payment.ts'
import { sign, type Confirmation } from '../src/provider.ts'
import { startPaymentService } from '../src/service.ts'

const issuer = 'http://localhost:8080/realms/micro-commerce'
const audience = 'micro-commerce-api'

export type PaymentBody = {
  orderId: string
  amount: number
  deadline: string
  paidAt: string | null
  attempts: { id: string; status: string; startedAt: string }[]
  refunds: { id: string; amount: number; cause: string; completedAt: string | null }[]
}
export type Published = {
  topic: string
  id: string | null
  type: string | null
  data: Record<string, unknown>
  traceparent: string | undefined
}

/**
 * The whole service as it runs, on a real PostgreSQL. Around it stand an identity provider that signs with a key of its own
 * and a sidecar that notes what is published, both over HTTP.
 */
export class Shop {
  static async start(): Promise<Shop> {
    const [database, keys] = await Promise.all([new PostgreSqlContainer('postgres:18-alpine').start(), generateKeyPair('RS256')])
    const shop = new Shop(database, keys.privateKey)
    const jwk = { ...(await exportJWK(keys.publicKey)), kid: 'test', alg: 'RS256' }
    shop.#servers = await Promise.all([
      listen((request) => {
        if (request.url === '/keys') return { status: 200, body: { keys: [jwk] } }
        return { status: 200, body: { issuer, jwks_uri: `http://${request.headers.host}/keys` } }
      }),
      listen(async (request) => {
        if (shop.brokerIsAway) return { status: 500 }
        const { traceparent } = request.headers
        const [path, query] = request.url!.split('?')
        const attributes = new URLSearchParams(query)
        shop.published.push({
          topic: path!.split('/').at(-1)!,
          id: attributes.get('metadata.cloudevent.id'),
          type: attributes.get('metadata.cloudevent.type'),
          data: await readJson(request),
          traceparent: traceparent as string | undefined,
        })
        return { status: 204 }
      }),
    ])
    await shop.run()
    return shop
  }

  readonly published: Published[] = []
  brokerIsAway = false
  /** How far the service's clock is ahead. */
  aheadBy = 0
  config!: Config

  readonly #database: StartedPostgreSqlContainer
  readonly #key: CryptoKey
  readonly db: pg.Pool
  #servers: Server[] = []
  #stop: (() => Promise<void>) | null = null
  #client: PaymentServiceClient | null = null

  private constructor(database: StartedPostgreSqlContainer, key: CryptoKey) {
    this.#database = database
    this.#key = key
    this.db = new pg.Pool({ connectionString: database.getConnectionUri() })
  }

  /** Starts the service, or starts it again on the same database. */
  async run(changes: Partial<Config> = {}): Promise<void> {
    await this.halt()
    const [identity, sidecar] = this.#servers.map((s) => `http://127.0.0.1:${(s.address() as AddressInfo).port}`)
    this.config = {
      host: '127.0.0.1',
      port: await freePort(),
      grpcPort: await freePort(),
      databaseUrl: this.#database.getConnectionUri(),
      oidc: { authority: identity!, audience },
      grpcToken: randomBytes(16).toString('hex'),
      confirmationKey: randomBytes(16).toString('hex'),
      daprUrl: sidecar!,
      simulatedProvider: true,
      ...changes,
    }
    this.#stop = await startPaymentService(this.config, { logger: false, clock: () => new Date(Date.now() + this.aheadBy) })
    const contract = grpc.loadPackageDefinition(
      loadSync(new URL('../proto/payment/v1/payment.proto', import.meta.url).pathname, { longs: Number, defaults: true, oneofs: true }),
    ) as unknown as ProtoGrpcType
    this.#client = new contract.microcommerce.payment.v1.PaymentService(
      `127.0.0.1:${this.config.grpcPort}`,
      grpc.credentials.createInsecure(),
    )
  }

  async halt(): Promise<void> {
    this.#client?.close()
    this.#client = null
    await this.#stop?.()
    this.#stop = null
  }

  async end(): Promise<void> {
    await this.halt()
    this.#servers.forEach((s) => s.close())
    await this.db.end()
    await this.#database.stop()
  }

  /** What Checkout calls. */
  call<Request, Response>(
    method: 'OpenPayment' | 'ClosePayment' | 'RefundPayment',
    request: Request,
    token = this.config.grpcToken,
  ): Promise<Response> {
    const metadata = new grpc.Metadata()
    metadata.set('authorization', `Bearer ${token}`)
    return new Promise((resolve, reject) => {
      const answer = (error: grpc.ServiceError | null, response?: unknown) => (error ? reject(error) : resolve(response as Response))
      this.#client![method](request as object, metadata, answer)
    })
  }

  /** A payment of 130,000 that is open for 15 minutes, with a Buyer of its own. */
  async opened(): Promise<Buyer> {
    const accountId = randomUUID()
    const orderId = randomUUID()
    const deadline = Math.floor(Date.now() / 1_000) + 15 * 60
    await this.call('OpenPayment', { orderId, accountId, amount: 130_000, deadline: { seconds: deadline } })
    return new Buyer(this, orderId, accountId, await this.token(accountId))
  }

  token(accountId: string, { roles = [] as string[], expires = '5m', audience: forWhom = audience } = {}): Promise<string> {
    return new SignJWT({ roles })
      .setProtectedHeader({ alg: 'RS256', kid: 'test' })
      .setIssuer(issuer)
      .setAudience(forWhom)
      .setSubject(accountId)
      .setExpirationTime(expires)
      .sign(this.#key)
  }

  request(
    path: string,
    {
      token,
      body,
      method = 'GET',
      headers = {},
    }: { token?: string; body?: unknown; method?: string; headers?: Record<string, string> } = {},
  ) {
    return fetch(`http://127.0.0.1:${this.config.port}${path}`, {
      method,
      headers: {
        ...(token && { Authorization: `Bearer ${token}` }),
        ...(body !== undefined && { 'Content-Type': 'application/json' }),
        ...headers,
      },
      ...(body !== undefined && { body: JSON.stringify(body) }),
    })
  }

  /** What the payment provider sends, signed with its key unless the test gives another. */
  confirm(confirmation: Confirmation | Record<string, unknown> | string, key = this.config.confirmationKey) {
    const body = typeof confirmation === 'string' ? confirmation : JSON.stringify(confirmation)
    return fetch(`http://127.0.0.1:${this.config.port}/api/payments/confirmations`, {
      method: 'POST',
      headers: { 'Content-Type': 'text/plain', 'Payment-Signature': sign(body, key) },
      body,
    })
  }

  decide(attemptId: string, decision: { approve: boolean; delaySeconds?: number; times?: number }) {
    return this.request(`/api/simulated-provider/payments/${attemptId}/decision`, { method: 'POST', body: decision })
  }

  about(orderId: string, topic: string): Published[] {
    return this.published.filter((p) => p.topic === topic && p.data.orderId === orderId)
  }
}

export class Buyer {
  readonly orderId: string
  readonly accountId: string
  readonly token: string
  readonly #shop: Shop

  constructor(shop: Shop, orderId: string, accountId: string, token: string) {
    this.#shop = shop
    this.orderId = orderId
    this.accountId = accountId
    this.token = token
  }

  startAttempt() {
    return this.#shop.request(`/api/payments/${this.orderId}/attempts`, { method: 'POST', token: this.token })
  }

  /** Starts an attempt and returns its ID. */
  async started(): Promise<string> {
    const response = await this.startAttempt()
    if (response.status !== 201) throw new Error(`No attempt: ${response.status} ${await response.text()}`)
    return ((await response.json()) as { attemptId: string }).attemptId
  }

  async payment(): Promise<PaymentBody> {
    return (await (await this.#shop.request(`/api/payments/${this.orderId}`, { token: this.token })).json()) as PaymentBody
  }
}

/** Waits for what happens on its own. */
export async function until<T>(read: () => Promise<T> | T, done: (value: T) => boolean): Promise<T> {
  const deadline = Date.now() + 20_000
  for (;;) {
    const value = await read()
    if (done(value)) return value
    if (Date.now() > deadline) throw new Error(`It never got there: ${JSON.stringify(value)}`)
    await sleep(50)
  }
}

type Answer = { status: number; body?: unknown }

function listen(answer: (request: IncomingMessage) => Answer | Promise<Answer>): Promise<Server> {
  const server = createServer((request, response) => {
    void Promise.resolve(answer(request)).then(({ status, body }) =>
      response.writeHead(status, { 'Content-Type': 'application/json' }).end(body === undefined ? undefined : JSON.stringify(body)),
    )
  })
  return new Promise((resolve) => {
    server.listen(0, '127.0.0.1', () => resolve(server))
  })
}

async function readJson(request: IncomingMessage): Promise<Record<string, unknown>> {
  const chunks: Buffer[] = []
  for await (const chunk of request) chunks.push(chunk as Buffer)
  return JSON.parse(Buffer.concat(chunks).toString()) as Record<string, unknown>
}

async function freePort(): Promise<number> {
  const server = await listen(() => ({ status: 404 }))
  const { port } = server.address() as AddressInfo
  await new Promise((resolve) => {
    server.close(resolve)
  })
  return port
}
