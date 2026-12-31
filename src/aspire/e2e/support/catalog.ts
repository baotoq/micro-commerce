import { getAdminToken } from './accounts.ts'
import { call, shop, unique } from './shop.ts'

export interface Product {
  id: string
  name: string
}

interface Category {
  id: string
  name: string
  children: Category[]
}

/** A Product that Buyers can see and buy, arranged by the seeded Admin through the API. */
export async function publishProduct(prefix: string, { price, stock }: { price: number; stock: number }): Promise<Product> {
  const token = await getAdminToken()
  const name = unique(prefix)
  const product = await call<{ id: string; version: number }>('POST', `${shop.webUrl}/api/catalog/admin/products`, {
    token,
    json: { name, description: 'Created by the e2e suite', categoryId: await getKitchenId(), price },
  })

  const [current] = await call<{ version: number }[]>('GET', `${shop.webUrl}/api/inventory/admin/stock?productIds=${product.id}`, { token })
  await call('PUT', `${shop.webUrl}/api/inventory/admin/stock/${product.id}`, { token, json: { stock, version: current?.version } })

  await call('POST', `${shop.webUrl}/api/catalog/admin/products/${product.id}/publish`, { token, json: { version: product.version } })
  return { id: product.id, name }
}

/** The seeded Category "Home › Kitchen". */
async function getKitchenId(): Promise<string> {
  const categories = await call<Category[]>('GET', `${shop.webUrl}/api/catalog/shop/categories`)
  const kitchen = categories.find(({ name }) => name === 'Home')?.children.find(({ name }) => name === 'Kitchen')
  if (!kitchen) throw new Error('The Category "Home › Kitchen" is missing.')
  return kitchen.id
}
