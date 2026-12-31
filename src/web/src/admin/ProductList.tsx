import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { PackageIcon, PlusIcon } from 'lucide-react'
import { Link } from 'react-router'
import { toast } from 'sonner'
import { ButtonLink } from '@/components/button-link'
import { EmptyState, ErrorAlert, Loading, Pager } from '@/components/page'
import { Picture } from '@/components/picture'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { getJson, sendJson } from '../api'
import { conflictMessage, errorMessage } from '../lib/forms'
import { formatPrice } from '../lib/price'
import { useSession } from '../session'
import { adminProductsQuery, stockQuery } from './queries'
import { conflictMessages, type AdminProduct, type AdminProductSummary } from './types'

/** Every Product, in every status. */
export function ProductList() {
  const { token } = useSession()
  const [page, setPage] = useState(1)
  const queryClient = useQueryClient()
  const { data: result, error: loadError } = useQuery(adminProductsQuery(page, token))
  const { data: stock } = useQuery(stockQuery(result?.items.map((p) => p.id) ?? [], token))
  const changeStatus = useMutation({
    mutationFn: async ({ product, action }: { product: AdminProductSummary; action: 'publish' | 'unpublish' }) => {
      // The list has no version; read the Product's current one first.
      const current = await getJson<AdminProduct>(`/api/catalog/admin/products/${product.id}`, token)
      return sendJson(`/api/catalog/admin/products/${product.id}/${action}`, { token, body: { version: current.version } })
    },
    onSuccess: (_, { product, action }) => {
      toast.success(`${product.name} is ${action === 'publish' ? 'published' : 'unpublished'}.`)
      return queryClient.invalidateQueries({ queryKey: ['admin', 'products'] })
    },
  })
  const error = changeStatus.error ?? loadError

  if (!result) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />

  return (
    <section className="flex flex-col gap-4">
      <header className="flex items-center justify-between">
        <h3 className="text-lg font-semibold tracking-tight">Products</h3>
        <ButtonLink to="/admin/products/new">
          <PlusIcon /> New Product
        </ButtonLink>
      </header>
      {error && <ErrorAlert>{conflictMessage(error, conflictMessages)}</ErrorAlert>}
      {result.items.length === 0 ? (
        <EmptyState icon={<PackageIcon />}>The shop has no Products yet.</EmptyState>
      ) : (
        <>
          <Card className="py-3">
            <CardContent className="px-3">
              <Table>
                <TableHeader>
                  <TableRow>
                    <TableHead />
                    <TableHead>Name</TableHead>
                    <TableHead>Status</TableHead>
                    <TableHead className="text-right">Price</TableHead>
                    <TableHead className="text-right">Stock</TableHead>
                    <TableHead />
                  </TableRow>
                </TableHeader>
                <TableBody className="tabular-nums">
                  {result.items.map((p) => (
                    <TableRow key={p.id}>
                      <TableCell className="w-14">
                        <Picture imageId={p.coverImageId} sizes="3rem" className="size-12" />
                      </TableCell>
                      <TableCell>
                        <Link to={`/admin/products/${p.id}`} className="font-medium underline-offset-4 hover:underline">
                          {p.name}
                        </Link>
                      </TableCell>
                      <TableCell>
                        <ProductStatus status={p.status} />
                      </TableCell>
                      <TableCell className="text-right">{formatPrice(p.price)}</TableCell>
                      <TableCell className="text-right">{stock?.get(p.id) ?? '–'}</TableCell>
                      <TableCell className="text-right">
                        {p.status === 'Draft' && (
                          <Button size="sm" onClick={() => changeStatus.mutate({ product: p, action: 'publish' })}>
                            Publish
                          </Button>
                        )}
                        {p.status === 'Published' && (
                          <Button variant="outline" size="sm" onClick={() => changeStatus.mutate({ product: p, action: 'unpublish' })}>
                            Unpublish
                          </Button>
                        )}
                      </TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            </CardContent>
          </Card>
          <Pager page={page} result={result} onChange={setPage} />
        </>
      )}
    </section>
  )
}

export function ProductStatus({ status }: Readonly<{ status: AdminProduct['status'] }>) {
  return <Badge variant={status === 'Published' ? 'default' : 'secondary'}>{status}</Badge>
}
