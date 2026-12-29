import { useState, type SubmitEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { SearchIcon } from 'lucide-react'
import { useSearchParams } from 'react-router'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select'
import { flatten } from './categories'
import { ProductGrid } from './ProductGrid'
import { categoriesQuery } from './queries'

/**
 * The home page: search, Category filter and every Published Product. The address says which of them are shown, so that Back
 * returns to them and a link shows them to others.
 */
export function Home() {
  const { data: tree = [] } = useQuery(categoriesQuery)
  const categories = flatten(tree)
  const [params, setParams] = useSearchParams()
  const query = params.get('query') ?? ''
  const categoryId = params.get('categoryId') ?? ''
  const page = Math.max(1, Number.parseInt(params.get('page') ?? '', 10) || 1)

  const [draft, setDraft] = useState(query)
  const [searched, setSearched] = useState(query)
  // Back and Forward change the search without the box, so the box follows. Reset while rendering, which keeps the focus.
  if (searched !== query) {
    setSearched(query)
    setDraft(query)
  }

  /** Shows other Products, from their first page unless it is another page of the same ones. */
  const show = (change: { query?: string; categoryId?: string; page?: string }) => {
    const next = new URLSearchParams(Object.entries({ query, categoryId, ...change }).filter(([, value]) => value))
    // The same address twice would need two steps back.
    setParams(next, { replace: next.toString() === params.toString() })
  }

  const search = (e: SubmitEvent) => {
    e.preventDefault()
    show({ query: draft.trim() })
  }

  return (
    <section className="flex flex-col gap-6">
      <form role="search" onSubmit={search} className="flex flex-wrap gap-2">
        <div className="relative flex-1 max-sm:basis-full">
          <SearchIcon className="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted-foreground" />
          <Input
            type="search"
            aria-label="Search Products"
            placeholder="Search Products"
            className="h-10 pl-9"
            value={draft}
            maxLength={200}
            onChange={(e) => setDraft(e.target.value)}
          />
        </div>
        <NativeSelect
          aria-label="Category"
          className="max-sm:flex-1 [&_select]:h-10"
          value={categoryId}
          onChange={(e) => show({ categoryId: e.target.value })}
        >
          <NativeSelectOption value="">All Categories</NativeSelectOption>
          {categories.map((c) => (
            <NativeSelectOption key={c.id} value={c.id}>
              {c.path}
            </NativeSelectOption>
          ))}
        </NativeSelect>
        <Button type="submit" size="lg">
          Search
        </Button>
      </form>
      <ProductGrid query={query} categoryId={categoryId} page={page} onPage={(next) => show({ page: next > 1 ? String(next) : '' })} />
    </section>
  )
}
