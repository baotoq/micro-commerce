import { fileURLToPath } from 'node:url'
import * as grpc from '@grpc/grpc-js'
import { loadSync } from '@grpc/proto-loader'
import type { FastifyBaseLogger } from 'fastify'
import type { Timestamp__Output } from './generated/google/protobuf/Timestamp.ts'
import type { PaymentServiceHandlers } from './generated/microcommerce/payment/v1/PaymentService.ts'
import type { ProtoGrpcType } from './generated/payment.ts'
import { parseId, type AccountId, type OrderId } from './ids.ts'
import { maxAmount, PaymentRuleViolation } from './payment.ts'
import type { Payments } from './payments.ts'
import { isSame } from './provider.ts'

const contract = fileURLToPath(new URL('../proto/payment/v1/payment.proto', import.meta.url))

class Refused extends Error {
  readonly code: grpc.status

  constructor(code: grpc.status, message: string) {
    super(message)
    this.code = code
  }
}

/** Serves what Checkout asks of Payment (see the contract in proto/). */
export async function serveGrpc(address: string, token: string, payments: Payments, log: FastifyBaseLogger): Promise<grpc.Server> {
  // The options are those that the types in generated/ were made with.
  const definition = grpc.loadPackageDefinition(
    loadSync(contract, { longs: Number, defaults: true, oneofs: true }),
  ) as unknown as ProtoGrpcType

  /** Checks who calls, and turns an answer or an error into the callback that gRPC wants. */
  const unary =
    <Request, Response>(handle: (request: Request) => Promise<Response>): grpc.handleUnaryCall<Request, Response> =>
    (call, reply) => {
      const answer = async () => {
        if (!isSame(String(call.metadata.get('authorization')[0] ?? ''), `Bearer ${token}`))
          throw new Refused(grpc.status.UNAUTHENTICATED, 'Not a known caller')
        return handle(call.request)
      }
      answer().then(
        (response) => reply(null, response),
        (error: unknown) => {
          if (error instanceof Refused) return reply({ code: error.code, details: error.message })
          log.error({ err: error, method: call.getPath() }, 'The call failed')
          return reply({ code: grpc.status.INTERNAL, details: 'Something went wrong' })
        },
      )
    }

  const handlers: PaymentServiceHandlers = {
    OpenPayment: unary(async ({ orderId, accountId, amount, deadline }) => {
      const account = parseId<AccountId>(accountId)
      if (!account) throw new Refused(grpc.status.INVALID_ARGUMENT, "account_id isn't a UUID")
      if (amount <= 0 || amount > maxAmount) throw new Refused(grpc.status.INVALID_ARGUMENT, `amount must be 1 to ${maxAmount}`)
      if (!deadline) throw new Refused(grpc.status.INVALID_ARGUMENT, 'deadline is missing')
      if (!(await payments.open(orderIdOf(orderId), account, amount, toDate(deadline)))) {
        throw new Refused(grpc.status.ALREADY_EXISTS, 'The payment is open with other values')
      }
      return {}
    }),

    ClosePayment: unary(async ({ orderId }) => {
      const payment = await payments.close(orderIdOf(orderId))
      if (!payment) throw new Refused(grpc.status.NOT_FOUND, 'The payment was never opened')
      return { paidAt: payment.paidAt && toTimestamp(payment.paidAt) }
    }),

    RefundPayment: unary(async ({ orderId }) => {
      const refundId = await payments.refund(orderIdOf(orderId)).catch((error: unknown) => {
        throw error instanceof PaymentRuleViolation ? new Refused(grpc.status.FAILED_PRECONDITION, error.message) : error
      })
      if (!refundId) throw new Refused(grpc.status.NOT_FOUND, 'The payment was never opened')
      return { refundId }
    }),
  }

  const server = new grpc.Server()
  server.addService(definition.microcommerce.payment.v1.PaymentService.service, handlers)
  await new Promise<void>((resolve, reject) => {
    server.bindAsync(address, grpc.ServerCredentials.createInsecure(), (error) => (error ? reject(error) : resolve()))
  })
  return server
}

function orderIdOf(value: string): OrderId {
  const id = parseId<OrderId>(value)
  if (!id) throw new Refused(grpc.status.INVALID_ARGUMENT, "order_id isn't a UUID")
  return id
}

const toDate = ({ seconds, nanos }: Timestamp__Output) => new Date(seconds * 1_000 + Math.floor(nanos / 1_000_000))
const toTimestamp = (date: Date) => ({ seconds: Math.floor(date.getTime() / 1_000), nanos: (date.getTime() % 1_000) * 1_000_000 })
