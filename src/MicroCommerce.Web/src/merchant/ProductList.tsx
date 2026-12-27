import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { PackageIcon, PlusIcon } from 'lucide-react'
import { Link } from 'react-router'
import { toast } from 'sonner'
import { ButtonLink } from '@/components/button-link'
import { EmptyState, ErrorAlert, Loading } from '@/components/page'
import { AuthPicture } from '@/components/picture'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { getJson, sendJson } from '../api'
import { conflictMessage, errorMessage } from '../lib/forms'
import { formatPriceRange } from '../lib/price'
import { useSession } from '../session'
import { merchantProductsQuery } from './queries'
import { conflictMessages, type MerchantProduct, type MerchantProductSummary } from './types'

/** Every one of the Merchant's own Products, in every status (User Story 2). */
export function ProductList() {
  const { token } = useSession()
  const queryClient = useQueryClient()
  const { data: page, error: loadError } = useQuery(merchantProductsQuery(token))
  const changeStatus = useMutation({
    mutationFn: async ({ product, action }: { product: MerchantProductSummary; action: 'publish' | 'unpublish' }) => {
      // The list has no version; read the Product's current one first.
      const current = await getJson<MerchantProduct>(`/api/merchant/products/${product.id}`, token)
      return sendJson(`/api/merchant/products/${product.id}/${action}`, { token, body: { version: current.version } })
    },
    onSuccess: (_, { product, action }) => {
      toast.success(`${product.name} is ${action === 'publish' ? 'published' : 'unpublished'}.`)
      return queryClient.invalidateQueries({ queryKey: merchantProductsQuery(token).queryKey })
    },
  })
  const error = changeStatus.error ?? loadError

  if (!page) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />

  return (
    <section className="flex flex-col gap-4">
      <header className="flex items-center justify-between">
        <h3 className="text-lg font-semibold tracking-tight">Products</h3>
        <ButtonLink to="/merchant/products/new">
          <PlusIcon /> New Product
        </ButtonLink>
      </header>
      {error && <ErrorAlert>{conflictMessage(error, conflictMessages)}</ErrorAlert>}
      {page.items.length === 0 ? (
        <EmptyState icon={<PackageIcon />}>You have no Products yet.</EmptyState>
      ) : (
        <Card className="py-3">
          <CardContent className="px-3">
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
      )}
    </section>
  )
}

export function ProductStatus({ status }: { status: MerchantProduct['status'] }) {
  if (status === 'Removed') return <Badge variant="destructive">Removed by a Platform Operator</Badge>
  return <Badge variant={status === 'Published' ? 'default' : 'secondary'}>{status}</Badge>
}
