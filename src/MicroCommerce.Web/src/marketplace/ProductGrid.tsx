import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { cn } from 'cn'
import { ChevronLeftIcon, ChevronRightIcon, PackageSearchIcon, ZapIcon } from 'lucide-react'
import { Link } from 'react-router'
import { EmptyState, ErrorAlert } from '@/components/page'
import { Picture } from '@/components/picture'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { errorMessage } from '../lib/forms'
import { formatPriceRange } from '../lib/price'
import type { FromSearch } from '../lib/traffic'
import { productsQuery, type ProductFilter } from './queries'

const GRID = 'grid grid-cols-2 gap-x-4 gap-y-8 sm:grid-cols-3 lg:grid-cols-4'

/** A paged grid of Product cards for a Marketplace query (search, Category, Shop). */
export function ProductGrid({ query, categoryId, shopId }: ProductFilter) {
  const filter = JSON.stringify([query, categoryId, shopId])
  const [paging, setPaging] = useState({ filter, page: 1 })
  // Reset while rendering, not in an effect, so the old page is never requested for a new filter.
  if (paging.filter !== filter) setPaging({ filter, page: 1 })
  const page = paging.page
  const setPage = (next: number) => setPaging({ filter, page: next })
  const { data: result, error } = useQuery(productsQuery({ query, categoryId, shopId }, page))

  if (!result) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <GridSkeleton />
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
              className="flex flex-col gap-3 rounded-3xl outline-none focus-visible:ring-3 focus-visible:ring-ring/30"
            >
              <div className="relative overflow-hidden rounded-3xl">
                <Picture
                  src={p.coverImageUrl}
                  className={cn('w-full rounded-none transition-transform duration-300 group-hover:scale-105', !p.available && 'opacity-50')}
                />
                {p.onFlashSale && (
                  <Badge className="absolute top-3 left-3 bg-sale text-background">
                    <ZapIcon /> Flash Sale
                  </Badge>
                )}
                {!p.available && (
                  <Badge variant="secondary" className="absolute top-3 right-3">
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
          <Skeleton className="aspect-square w-full rounded-3xl" />
          <Skeleton className="h-4 w-3/4" />
          <Skeleton className="h-4 w-1/3" />
        </div>
      ))}
    </div>
  )
}
