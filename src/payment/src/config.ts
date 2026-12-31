export type Config = {
  /** The address to listen on. */
  host: string
  /** Where the web app's requests and the provider's confirmations arrive. */
  port: number
  /** Where Checkout calls. */
  grpcPort: number
  databaseUrl: string
  oidc: { authority: string; audience: string }
  /** Proves to this service that a gRPC call comes from Checkout. */
  grpcToken: string
  /** The secret shared with the payment provider, which proves that a confirmation comes from it. */
  confirmationKey: string
  /** The sidecar that takes the events. */
  daprUrl: string
  /** Whether the simulated provider exists. Without one, nothing can be paid. */
  simulatedProvider: boolean
}

export function readConfig(env: NodeJS.ProcessEnv): Config {
  const text = (name: string) => {
    const value = env[name]
    if (!value) throw new Error(`${name} is not set`)
    return value
  }
  const port = (name: string) => {
    const value = Number(text(name))
    if (!Number.isInteger(value) || value < 1 || value > 65_535) throw new Error(`${name} is not a port`)
    return value
  }
  return {
    // Only this machine, unless a container says that others may reach it.
    host: env.HOST || '127.0.0.1',
    port: port('PORT'),
    grpcPort: port('GRPC_PORT'),
    databaseUrl: text('DATABASE_URL'),
    oidc: { authority: text('OIDC_AUTHORITY'), audience: text('OIDC_AUDIENCE') },
    grpcToken: text('GRPC_TOKEN'),
    confirmationKey: text('CONFIRMATION_KEY'),
    daprUrl: `http://127.0.0.1:${env.DAPR_HTTP_PORT ?? 3500}`,
    simulatedProvider: env.SIMULATED_PROVIDER === 'true',
  }
}
