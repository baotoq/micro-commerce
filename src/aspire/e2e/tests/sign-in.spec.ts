import { expect, test } from '@playwright/test'
import { createBuyer, signIn } from '../support/accounts.ts'

test('Back right after signing in keeps the buyer signed in', async ({ page }) => {
  const buyer = await createBuyer()
  await signIn(page, buyer)

  // Through the identity provider, which knows the Buyer by now and sends the browser straight back.
  await page.goBack()

  await expect(page).toHaveURL('/')
  await expect(page.getByRole('button', { name: buyer.displayName, exact: true })).toBeVisible()
  await expect(page.getByRole('alert')).toHaveCount(0)
})

test('a page whose access token has expired gets a new one and shows its data', async ({ page }) => {
  const buyer = await createBuyer()
  await signIn(page, buyer)

  // As after a long sleep of the computer: the token that the page holds is refused, and only a new one will do.
  let old: string | undefined
  await page.route('**/api/checkout/orders?*', (route) => {
    const token = route.request().headers()['authorization']
    old ??= token
    if (token !== old) return route.continue()
    return route.fulfill({ status: 401, contentType: 'application/problem+json', json: { title: 'Unauthorized', status: 401 } })
  })
  await page.getByRole('link', { name: 'Orders' }).click()

  await expect(page.getByText("You haven't placed an Order yet.")).toBeVisible()
  await expect(page.getByRole('alert')).toHaveCount(0)
  expect(old).toBeDefined()
})
