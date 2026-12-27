import { useEffect, useState } from 'react'
import { StoreIcon } from 'lucide-react'
import { useParams } from 'react-router'
import { EmptyState, ErrorAlert, Loading } from '@/components/page'
import { ApiError, getJson } from '../api'
import { errorMessage } from '../lib/forms'
import { ProductGrid } from './ProductGrid'

type ShopPageResponse = { id: string; shopName: string; description: string | null }

/** A Merchant's Shop page and its Published Products (User Story 3). */
export function ShopPage() {
  const { id } = useParams()
  const [shop, setShop] = useState<ShopPageResponse | null>(null)
  const [error, setError] = useState<unknown>(null)

  useEffect(() => {
    let cancelled = false
    setShop(null)
    setError(null)
    getJson<ShopPageResponse>(`/api/marketplace/shops/${id}`).then(
      (s) => !cancelled && setShop(s),
      (e: unknown) => !cancelled && setError(e),
    )
    return () => {
      cancelled = true
    }
  }, [id])

  if (error instanceof ApiError && error.status === 404) return <EmptyState icon={<StoreIcon />}>This Shop does not exist.</EmptyState>
  if (error) return <ErrorAlert>{errorMessage(error)}</ErrorAlert>
  if (!shop) return <Loading />

  return (
    <section className="flex flex-col gap-6">
      <header className="flex items-center gap-4 rounded-xl bg-muted p-6">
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
