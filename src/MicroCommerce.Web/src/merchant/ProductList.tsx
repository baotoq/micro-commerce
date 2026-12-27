import { useCallback, useEffect, useState } from 'react'
import { PackageIcon, PlusIcon } from 'lucide-react'
import { Link } from 'react-router'
import { toast } from 'sonner'
import { ButtonLink } from '@/components/button-link'
import { EmptyState, ErrorAlert, Loading } from '@/components/page'
import { AuthPicture } from '@/components/picture'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { ApiError, getJson, sendJson } from '../api'
import { errorMessage } from '../lib/forms'
import { formatPriceRange } from '../lib/price'
import { useSession } from '../session'
import { conflictMessages, type MerchantProduct, type MerchantProductSummary, type Page } from './products'

/** Every one of the Merchant's own Products, in every status (User Story 2). */
export function ProductList() {
  const { token } = useSession()
  const [page, setPage] = useState<Page<MerchantProductSummary> | null>(null)
  const [error, setError] = useState<unknown>(null)

  const load = useCallback(() => {
    if (!token) return
    getJson<Page<MerchantProductSummary>>('/api/merchant/products?pageSize=100', token).then(setPage, setError)
  }, [token])

  useEffect(load, [load])

  const changeStatus = async (product: MerchantProductSummary, action: 'publish' | 'unpublish') => {
    setError(null)
    try {
      // The list has no version; read the Product's current one first.
      const current = await getJson<MerchantProduct>(`/api/merchant/products/${product.id}`, token)
      await sendJson(`/api/merchant/products/${product.id}/${action}`, { token, body: { version: current.version } })
      toast.success(`${product.name} is ${action === 'publish' ? 'published' : 'unpublished'}.`)
      load()
    } catch (e) {
      setError(e)
    }
  }

  if (!page) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />

  return (
    <section className="flex flex-col gap-4">
      <header className="flex items-center justify-between">
        <h3 className="text-lg font-semibold tracking-tight">Products</h3>
        <ButtonLink to="/merchant/products/new">
          <PlusIcon /> New Product
        </ButtonLink>
      </header>
      {error !== null && (
        <ErrorAlert>{error instanceof ApiError && error.type ? (conflictMessages[error.type] ?? errorMessage(error)) : errorMessage(error)}</ErrorAlert>
      )}
      {page.items.length === 0 ? (
        <EmptyState icon={<PackageIcon />}>You have no Products yet.</EmptyState>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead />
              <TableHead>Name</TableHead>
              <TableHead>Status</TableHead>
              <TableHead className="text-right">Variants</TableHead>
              <TableHead className="text-right">Price</TableHead>
              <TableHead className="text-right">Total stock</TableHead>
              <TableHead />
            </TableRow>
          </TableHeader>
          <TableBody className="tabular-nums">
            {page.items.map((p) => (
              <TableRow key={p.id}>
                <TableCell className="w-14">
                  <AuthPicture url={p.coverImageUrl} token={token} className="size-12" />
                </TableCell>
                <TableCell>
                  <Link to={`/merchant/products/${p.id}`} className="font-medium underline-offset-4 hover:underline">
                    {p.name}
                  </Link>
                </TableCell>
                <TableCell>
                  <ProductStatus status={p.status} />
                </TableCell>
                <TableCell className="text-right">{p.variantCount}</TableCell>
                <TableCell className="text-right">{formatPriceRange(p.minPrice, p.maxPrice)}</TableCell>
                <TableCell className="text-right">{p.totalStock}</TableCell>
                <TableCell className="text-right">
                  {p.status === 'Draft' && (
                    <Button size="sm" onClick={() => void changeStatus(p, 'publish')}>
                      Publish
                    </Button>
                  )}
                  {p.status === 'Published' && (
                    <Button variant="outline" size="sm" onClick={() => void changeStatus(p, 'unpublish')}>
                      Unpublish
                    </Button>
                  )}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </section>
  )
}

export function ProductStatus({ status }: { status: MerchantProduct['status'] }) {
  if (status === 'Removed') return <Badge variant="destructive">Removed by a Platform Operator</Badge>
  return <Badge variant={status === 'Published' ? 'default' : 'secondary'}>{status}</Badge>
}
