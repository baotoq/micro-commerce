import { useEffect, useState } from 'react'
import { cn } from 'cn'
import { ChevronLeftIcon, ChevronRightIcon, PackageSearchIcon, ZapIcon } from 'lucide-react'
import { Link } from 'react-router'
import { EmptyState, ErrorAlert } from '@/components/page'
import { Picture } from '@/components/picture'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { getJson } from '../api'
import { errorMessage } from '../lib/forms'
import { formatPriceRange } from '../lib/price'
import type { FromSearch } from '../lib/traffic'
import type { Page, ProductCard } from './types'

const PAGE_SIZE = 20

const GRID = 'grid grid-cols-2 gap-x-4 gap-y-8 sm:grid-cols-3 lg:grid-cols-4'

/** A paged grid of Product cards for a Marketplace query (search, Category, Shop). */
export function ProductGrid({ query, categoryId, shopId }: { query?: string; categoryId?: string; shopId?: string }) {
  const filter = JSON.stringify([query, categoryId, shopId])
  const [paging, setPaging] = useState({ filter, page: 1 })
  // Reset while rendering, not in an effect, so the old page is never requested for a new filter.
  if (paging.filter !== filter) setPaging({ filter, page: 1 })
  const page = paging.page
  const setPage = (next: number) => setPaging({ filter, page: next })
  const [result, setResult] = useState<Page<ProductCard> | null>(null)
  const [error, setError] = useState<unknown>(null)

  useEffect(() => {
    const params = new URLSearchParams({ page: String(page), pageSize: String(PAGE_SIZE) })
    if (query) params.set('query', query)
    if (categoryId) params.set('categoryId', categoryId)
    if (shopId) params.set('shopId', shopId)
    let cancelled = false
    setError(null)
    getJson<Page<ProductCard>>(`/api/marketplace/products?${params}`).then(
      (r) => !cancelled && setResult(r),
      (e: unknown) => !cancelled && setError(e),
    )
    return () => {
      cancelled = true
    }
  }, [query, categoryId, shopId, page])

  if (error) return <ErrorAlert>{errorMessage(error)}</ErrorAlert>
  if (!result) return <GridSkeleton />
  if (result.items.length === 0) return <EmptyState icon={<PackageSearchIcon />}>No Products found.</EmptyState>

  const fromSearch: FromSearch = query ? { searchQuery: query } : null
  const pages = Math.max(1, Math.ceil(result.totalCount / result.pageSize))
  return (
    <>
      <ul className={GRID}>
        {result.items.map((p) => (
          <li key={p.id} className="group flex flex-col gap-1">
            <Link
              to={`/products/${p.id}`}
              state={fromSearch}
              className="flex flex-col gap-3 rounded-xl outline-none focus-visible:ring-3 focus-visible:ring-ring/50"
            >
              <div className="relative overflow-hidden rounded-xl">
                <Picture src={p.coverImageUrl} className={cn('w-full transition-transform duration-300 group-hover:scale-105', !p.available && 'opacity-50')} />
                {p.onFlashSale && (
                  <Badge className="absolute top-2 left-2 bg-sale text-background">
                    <ZapIcon /> Flash Sale
                  </Badge>
                )}
                {!p.available && (
                  <Badge variant="secondary" className="absolute top-2 right-2">
                    Sold out
                  </Badge>
                )}
              </div>
              <span className="line-clamp-2 text-sm font-medium group-hover:underline">{p.name}</span>
            </Link>
            <span className={cn('font-semibold tabular-nums', p.onFlashSale && 'text-sale')}>{formatPriceRange(p.minPrice, p.maxPrice)}</span>
            <Link to={`/shops/${p.shop.id}`} className="w-fit text-xs text-muted-foreground hover:text-foreground hover:underline">
              {p.shop.shopName}
            </Link>
          </li>
        ))}
      </ul>
      <nav className="mt-4 flex items-center justify-center gap-4 text-sm text-muted-foreground">
        <Button variant="outline" disabled={page <= 1} onClick={() => setPage(page - 1)}>
          <ChevronLeftIcon /> Previous
        </Button>
        <span>
          Page {page} of {pages}
        </span>
        <Button variant="outline" disabled={page >= pages} onClick={() => setPage(page + 1)}>
          Next <ChevronRightIcon />
        </Button>
      </nav>
    </>
  )
}

function GridSkeleton() {
  return (
    <div className={GRID} aria-busy="true" aria-label="Loading…">
      {Array.from({ length: 8 }, (_, i) => (
        <div key={i} className="flex flex-col gap-3">
          <Skeleton className="aspect-square w-full rounded-xl" />
          <Skeleton className="h-4 w-3/4" />
          <Skeleton className="h-4 w-1/3" />
        </div>
      ))}
    </div>
  )
}
