import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ChevronLeftIcon, ChevronRightIcon, PackageSearchIcon } from 'lucide-react'
import { EmptyState, ErrorAlert } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { errorMessage } from '../lib/forms'
import { CARD_GRID, ProductCards } from './ProductCards'
import { productsQuery, type ProductFilter } from './queries'

/** A paged grid of Product cards for a search or a Category. */
export function ProductGrid({ query, categoryId }: Readonly<ProductFilter>) {
  const filter = JSON.stringify([query, categoryId])
  const [paging, setPaging] = useState({ filter, page: 1 })
  // Reset while rendering, not in an effect, so the old page is never requested for a new filter.
  if (paging.filter !== filter) setPaging({ filter, page: 1 })
  const page = paging.page
  const setPage = (next: number) => setPaging({ filter, page: next })
  const { data: result, error } = useQuery(productsQuery({ query, categoryId }, page))

  if (!result) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <GridSkeleton />
  if (result.items.length === 0) return <EmptyState icon={<PackageSearchIcon />}>No Products found.</EmptyState>

  const pages = Math.max(1, Math.ceil(result.totalCount / result.pageSize))
  return (
    <>
      <ProductCards products={result.items} />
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
    <div className={CARD_GRID} aria-busy="true" aria-label="Loading…">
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
