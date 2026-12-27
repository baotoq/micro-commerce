import { useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { SearchIcon } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select'
import { recordSearch } from '../lib/traffic'
import { flatten } from './categories'
import { ProductGrid } from './ProductGrid'
import { categoriesQuery } from './queries'

/** The Marketplace home: search, Category filter and every Published Product (User Story 3). */
export function Home() {
  const { data: tree = [] } = useQuery(categoriesQuery)
  const categories = flatten(tree)
  const [draft, setDraft] = useState('')
  const [query, setQuery] = useState('')
  const [categoryId, setCategoryId] = useState('')

  const search = (e: FormEvent) => {
    e.preventDefault()
    const text = draft.trim()
    setQuery(text)
    if (text) recordSearch(text)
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
        <NativeSelect aria-label="Category" className="max-sm:flex-1 [&_select]:h-10" value={categoryId} onChange={(e) => setCategoryId(e.target.value)}>
          <NativeSelectOption value="">All Categories</NativeSelectOption>
          {categories.map((c) => (
            <NativeSelectOption key={c.id} value={c.id}>
              {c.path}
            </NativeSelectOption>
          ))}
        </NativeSelect>
        <Button type="submit" className="h-10 px-4">
          Search
        </Button>
      </form>
      <ProductGrid query={query} categoryId={categoryId} />
    </section>
  )
}
