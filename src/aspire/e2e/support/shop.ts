/** The running shop, as TypeScriptTests.cs hands it over. */
export const shop = {
  webUrl: fromEnvironment('SHOP_WEB_URL'),
  keycloakUrl: fromEnvironment('SHOP_KEYCLOAK_URL'),
  mailpitUrl: fromEnvironment('SHOP_MAILPIT_URL'),
  adminPassword: fromEnvironment('SHOP_ADMIN_PASSWORD'),
  keycloakAdminPassword: fromEnvironment('SHOP_KEYCLOAK_ADMIN_PASSWORD'),
  /** Of every Account that a test makes. C# chose it, so that it can remove it from the evidence of a failed test. */
  accountPassword: fromEnvironment('SHOP_ACCOUNT_PASSWORD'),
}

/** A name that no other test and no other run has. */
export function unique(prefix: string): string {
  return `${prefix} ${crypto.randomUUID().slice(0, 13)}`
}

/** Calls an API and returns its JSON answer. An error names the request, never the token or the body that was sent. */
export async function call<T>(
  method: string,
  url: string,
  { token, json, form }: { token?: string; json?: unknown; form?: Record<string, string> } = {},
): Promise<T> {
  const headers = new Headers()
  if (token) headers.set('Authorization', `Bearer ${token}`)
  if (json !== undefined) headers.set('Content-Type', 'application/json')

  const response = await fetch(url, { method, headers, body: form ? new URLSearchParams(form) : (JSON.stringify(json) ?? null) })
  const text = await response.text()
  if (!response.ok) throw new Error(`${method} ${url} answered ${response.status}: ${text}`)
  return (text ? JSON.parse(text) : undefined) as T
}

function fromEnvironment(name: string): string {
  const value = process.env[name]
  if (!value) throw new Error(`${name} is missing. Start these tests with "pnpm test" or "pnpm ui", which start the shop first.`)
  return value
}
