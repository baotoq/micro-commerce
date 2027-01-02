import { useQuery } from '@tanstack/react-query'
import { cn } from 'cn'
import { Link } from 'react-router'
import { Picture } from '@/components/picture'
import { Badge } from '@/components/ui/badge'
import { formatPrice } from '../lib/price'
import { availabilityQuery } from './queries'
import type { ProductCard } from './types'

export const CARD_GRID = 'grid grid-cols-2 gap-x-4 gap-y-8 sm:grid-cols-3 lg:grid-cols-4'

/** Products to choose from. Those that are sold out say so as soon as that is known. */
export function ProductCards({ products }: Readonly<{ products: ProductCard[] }>) {
  const { data: availability } = useQuery(availabilityQuery(products.map((p) => p.id)))

  return (
    <ul className={CARD_GRID}>
      {products.map((p) => {
        const soldOut = availability?.get(p.id) === 0
        return (
          <li key={p.id} className="group flex flex-col gap-1">
            <Link
              to={`/products/${p.id}`}
              className="flex flex-col gap-3 rounded-3xl outline-none focus-visible:ring-3 focus-visible:ring-ring/30"
            >
              <div className="relative overflow-hidden rounded-3xl">
                <Picture
                  imageId={p.coverImageId}
                  sizes="(min-width: 1024px) 25vw, (min-width: 640px) 33vw, 50vw"
                  className={cn('w-full rounded-none transition-transform duration-300 group-hover:scale-105', soldOut && 'opacity-50')}
                />
                {soldOut && (
                  <Badge variant="secondary" className="absolute top-3 right-3">
                    Sold out
                  </Badge>
                )}
              </div>
              <span className="line-clamp-2 text-sm font-medium group-hover:underline">{p.name}</span>
            </Link>
            <span className="font-semibold tabular-nums">{formatPrice(p.price)}</span>
          </li>
        )
      })}
    </ul>
  )
}
