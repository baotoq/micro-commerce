import { expect, test } from '@playwright/test'
import { createBuyer, signIn } from '../support/accounts.ts'
import { publishProduct } from '../support/catalog.ts'
import { getEmailPage, getEmailsTo } from '../support/inbox.ts'

// A whole purchase, from the Product's page to the email that says it is paid.
test('a buyer fills the cart, checks out, pays and is told once in the bell and by email', async ({ page }) => {
  const mug = await publishProduct('Purchased mug', { price: 120_000, stock: 1 })
  const buyer = await createBuyer()
  await signIn(page, buyer)

  await page.goto(`/products/${mug.id}`)
  await page.getByRole('button', { name: 'Add to Cart' }).click()
  await page.getByRole('link', { name: 'View Cart' }).click()
  await expect(page.getByRole('link', { name: mug.name })).toBeVisible()
  await page.getByRole('link', { name: 'Go to Checkout' }).click()
  await page.getByLabel('Recipient name').fill('Bea Buyer')
  await page.getByLabel('Phone').fill('0901234567')
  await page.getByLabel('Street').fill('12 Lê Lợi')
  await page.getByLabel('Ward').fill('Bến Thành')
  await page.getByLabel('Province').selectOption('Hồ Chí Minh')
  await page.getByRole('button', { name: 'Place Order' }).click()
  await expect(page.getByText('Awaiting Payment')).toBeVisible()
  await expect(page).toHaveURL(/\/orders\/[0-9a-f-]{36}$/)
  const order = page.url()

  // The provider confirms three times, as real ones may. The Buyer must still be told once.
  await page.getByRole('button', { name: 'Pay 150,000' }).click()
  await page.getByLabel('Times sent').fill('3')
  await page.getByRole('button', { name: 'Approve' }).click()
  await expect(page.getByText('Your payment arrived on')).toBeVisible()

  const bellWithNothingNew = page.getByRole('button', { name: 'Notifications', exact: true })
  await page.getByRole('button', { name: 'Notifications, 1 unread' }).click()
  await page.getByRole('menuitem', { name: 'Payment received' }).click()
  await expect(page).toHaveURL(order)
  await expect(bellWithNothingNew).toBeVisible()

  await expect.poll(() => getEmailsTo(buyer.email), { message: 'the email arrives', timeout: 60_000 }).not.toHaveLength(0)
  const [email] = await getEmailsTo(buyer.email)
  expect(email!.Subject).toBe('Payment received')
  await page.goto(getEmailPage(email!))
  await expect(page.getByText('Your Order of 150,000 is paid.')).toBeVisible()
  await page.getByRole('link', { name: 'See it on MicroCommerce' }).click()
  await expect(page).toHaveURL(order)
  await expect(page.getByText('Paid', { exact: true })).toBeVisible()

  // Last, so that a second email has had time to arrive.
  expect(await getEmailsTo(buyer.email)).toHaveLength(1)
  await expect(bellWithNothingNew).toBeVisible()
})
