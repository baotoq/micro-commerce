import { useQuery } from '@tanstack/react-query'
import { StoreIcon } from 'lucide-react'
import { useParams } from 'react-router'
import { EmptyState, ErrorAlert, Loading } from '@/components/page'
import { ApiError } from '../api'
import { errorMessage } from '../lib/forms'
import { ProductGrid } from './ProductGrid'
import { shopQuery } from './queries'

/** A Merchant's Shop page and its Published Products (User Story 3). */
export function ShopPage() {
  const id = useParams().id!
  const { data: shop, error } = useQuery(shopQuery(id))

  if (error instanceof ApiError && error.status === 404) return <EmptyState icon={<StoreIcon />}>This Shop does not exist.</EmptyState>
  if (!shop) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />

  return (
    <section className="flex flex-col gap-6">
      <header className="flex items-center gap-4 rounded-4xl bg-muted p-6">
        <span className="flex size-14 shrink-0 items-center justify-center rounded-full bg-primary text-primary-foreground">
          <StoreIcon className="size-6" />
        </span>
        <div>
          <h2 className="text-2xl font-semibold tracking-tight">{shop.shopName}</h2>
          {shop.description && <p className="text-muted-foreground">{shop.description}</p>}
        </div>
      </header>
      <ProductGrid shopId={shop.id} />
    </section>
  )
}
