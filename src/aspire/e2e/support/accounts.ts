import { expect, type Page } from '@playwright/test'
import { call, shop } from './shop.ts'

export interface Account {
  username: string
  password: string
  /** What the header shows once signed in. */
  displayName: string
  email: string
}

/** A new Buyer, ready to sign in: Keycloak asks for no other password or profile. */
export async function createBuyer(): Promise<Account> {
  const username = `e2e-buyer-${crypto.randomUUID()}`
  const account = { username, password: shop.accountPassword, displayName: 'E2E Buyer', email: `${username}@micro-commerce.test` }

  await call('POST', `${shop.keycloakUrl}/admin/realms/micro-commerce/users`, {
    token: await getToken('master', 'admin-cli', 'admin', shop.keycloakAdminPassword),
    json: {
      username,
      enabled: true,
      email: account.email,
      emailVerified: true,
      firstName: 'E2E',
      lastName: 'Buyer',
      credentials: [{ type: 'password', value: account.password, temporary: false }],
      requiredActions: [],
    },
  })
  return account
}

/** An access token of the seeded Admin, for what a test arranges through the API. */
export function getAdminToken(): Promise<string> {
  return getToken('micro-commerce', 'micro-commerce-tests', 'admin', shop.adminPassword)
}

/** Signs in on Keycloak's own page, as a person does. */
export async function signIn(page: Page, account: Account): Promise<void> {
  await page.goto('/')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()

  await expect(page).toHaveURL((url) => url.origin === shop.keycloakUrl)
  await page.getByLabel('Username or email').fill(account.username)
  await page.getByLabel('Password', { exact: true }).fill(account.password)
  await page.getByRole('button', { name: 'Sign In' }).click()

  await expect(page.getByRole('button', { name: account.displayName, exact: true })).toBeVisible()
}

async function getToken(realm: string, client: string, username: string, password: string): Promise<string> {
  const answer = await call<{ access_token: string }>('POST', `${shop.keycloakUrl}/realms/${realm}/protocol/openid-connect/token`, {
    form: { grant_type: 'password', client_id: client, username, password, scope: 'openid' },
  })
  return answer.access_token
}
