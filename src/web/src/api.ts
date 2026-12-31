/** A failed API call, with the ProblemDetails `type` and per-field validation errors when present. */
export class ApiError extends Error {
  readonly status: number
  readonly type: string | undefined
  readonly errors: Record<string, string[]>

  constructor(status: number, type: string | undefined, title: string | undefined, errors: Record<string, string[]> = {}) {
    super(title ?? `Request failed with ${status}`)
    this.status = status
    this.type = type
    this.errors = errors
  }
}

type RequestOptions = { token?: string; method?: string; body?: unknown }

function authHeaders(token: string | undefined): Record<string, string> {
  return token ? { Authorization: `Bearer ${token}` } : {}
}

async function toError(response: Response): Promise<ApiError> {
  try {
    const problem = (await response.json()) as { type?: string; title?: string; errors?: Record<string, string[]> }
    return new ApiError(response.status, problem.type, problem.title, problem.errors ?? {})
  } catch {
    return new ApiError(response.status, undefined, undefined)
  }
}

type RenewToken = () => Promise<string | undefined>

let renewToken: RenewToken = () => Promise.resolve(undefined)
let renewal: Promise<string | undefined> | undefined

/** How to get a new access token when a service refuses the old one. */
export function renewTokenWith(renew: RenewToken) {
  renewToken = renew
}

/** Calls that are refused together wait for the same new token. */
function newToken() {
  renewal ??= renewToken().finally(() => (renewal = undefined))
  return renewal
}

async function send<T>(path: string, token: string | undefined, init: RequestInit = {}): Promise<T> {
  const ask = (accessToken: string | undefined) => fetch(path, { ...init, headers: { ...init.headers, ...authHeaders(accessToken) } })
  let response = await ask(token)
  if (response.status === 401 && token) {
    // While the computer slept, nothing renewed the token. A refused call did nothing, so it is safe to send it again.
    const renewed = await newToken()
    if (renewed) response = await ask(renewed)
  }
  if (!response.ok) throw await toError(response)
  if (response.status === 204) return undefined as T
  const text = await response.text()
  return (text ? JSON.parse(text) : undefined) as T
}

/** GET a JSON resource; signed in when a token is given. */
export function getJson<T>(path: string, token?: string, headers: Record<string, string> = {}): Promise<T> {
  return send<T>(path, token, { headers })
}

/** POST, PUT or DELETE with an optional JSON body. */
export function sendJson<T>(path: string, { token, method = 'POST', body }: RequestOptions): Promise<T> {
  return send<T>(path, token, {
    method,
    headers: body === undefined ? {} : { 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  })
}

/** POST one file as the whole body. */
export function sendFile<T>(path: string, file: File, token?: string): Promise<T> {
  return send<T>(path, token, { method: 'POST', body: file })
}
