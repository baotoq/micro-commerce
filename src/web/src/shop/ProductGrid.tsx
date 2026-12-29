import { useQuery } from '@tanstack/react-query'
import { ChevronLeftIcon, ChevronRightIcon, PackageSearchIcon } from 'lucide-react'
import { EmptyState, ErrorAlert } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { errorMessage } from '../lib/forms'
import { CARD_GRID, ProductCards } from './ProductCards'
import { productsQuery, type ProductFilter } from './queries'

type Props = ProductFilter & { page: number; onPage: (page: number) => void }

/** A paged grid of Product cards for a search or a Category. */
export function ProductGrid({ query, categoryId, page, onPage }: Readonly<Props>) {
  const { data: result, error } = useQuery(productsQuery({ query, categoryId }, page))

  if (!result) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <GridSkeleton />

  const pages = Math.ceil(result.totalCount / result.pageSize)
  return (
    <>
      {result.items.length === 0 ? (
        <EmptyState icon={<PackageSearchIcon />}>No Products found.</EmptyState>
      ) : (
        <ProductCards products={result.items} />
      )}
      {/* It also stands under an empty page: an old link may lead beyond the last one. */}
      {pages > 0 && (
        <nav className="mt-4 flex items-center justify-center gap-4 text-sm text-muted-foreground">
          <Button variant="outline" disabled={page <= 1} onClick={() => onPage(Math.min(page - 1, pages))}>
            <ChevronLeftIcon /> Previous
          </Button>
          <span>
            Page {page} of {pages}
          </span>
          <Button variant="outline" disabled={page >= pages} onClick={() => onPage(page + 1)}>
            Next <ChevronRightIcon />
          </Button>
        </nav>
      )}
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
