import { useState, type SubmitEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate, useParams } from 'react-router'
import { toast } from 'sonner'
import { ErrorAlert, Loading } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { FieldSet } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select'
import { Textarea } from '@/components/ui/textarea'
import { ApiError, sendJson } from '../api'
import { errorMessage, Field, fieldErrors } from '../lib/forms'
import { flatten } from '../shop/categories'
import { categoriesQuery } from '../shop/queries'
import { useSession } from '../session'
import { ImageManager } from './ImageManager'
import { ProductStatus } from './ProductList'
import { adminProductQuery } from './queries'
import { conflictMessages, type AdminProduct } from './types'

type FormState = { name: string; description: string; categoryId: string; price: string; stock: string }

const emptyForm: FormState = {
  name: '',
  description: '',
  categoryId: '',
  price: '',
  stock: '',
}

function fromProduct(p: AdminProduct): FormState {
  return {
    name: p.name,
    description: p.description ?? '',
    categoryId: p.categoryId,
    price: String(p.price),
    stock: String(p.stock),
  }
}

/** Create or edit a Product: details, price, stock and images. */
export function ProductForm() {
  const { id } = useParams()
  const { token } = useSession()
  const { data: product, error } = useQuery(adminProductQuery(id, token))

  if (id && !product) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />
  return <ProductEditor product={product} />
}

function ProductEditor({ product }: Readonly<{ product: AdminProduct | undefined }>) {
  const { token } = useSession()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const { data: tree = [] } = useQuery(categoriesQuery)
  const leaves = flatten(tree).filter((c) => c.isLeaf)
  const [form, setForm] = useState(() => (product ? fromProduct(product) : emptyForm))
  const save = useMutation({
    mutationFn: (body: object) =>
      product
        ? sendJson<AdminProduct>(`/api/admin/products/${product.id}`, { token, method: 'PUT', body: { ...body, version: product.version } })
        : sendJson<AdminProduct>('/api/admin/products', { token, body }),
    onSuccess: (saved) => {
      if (!product) return navigate(`/admin/products/${saved.id}`)
      queryClient.setQueryData(adminProductQuery(saved.id, token).queryKey, saved)
      setForm(fromProduct(saved))
      toast.success('Saved.')
    },
  })

  const submit = (e: SubmitEvent) => {
    e.preventDefault()
    save.mutate({
      name: form.name,
      description: form.description || null,
      categoryId: form.categoryId || null,
      price: form.price === '' ? null : Number(form.price),
      stock: form.stock === '' ? null : Number(form.stock),
    })
  }

  const { error } = save
  const errors = fieldErrors(error)
  let message: string | undefined
  if (error instanceof ApiError && error.type) message = conflictMessages[error.type] ?? errorMessage(error)
  else if (error && Object.keys(errors).length === 0) message = errorMessage(error)

  return (
    <section className="flex flex-col gap-6">
      <header className="flex flex-wrap items-center gap-3">
        <h3 className="text-lg font-semibold tracking-tight">{product ? `Edit ${product.name}` : 'New Product'}</h3>
        {product && <ProductStatus status={product.status} />}
      </header>
      {message && <ErrorAlert>{message}</ErrorAlert>}
      <div className="grid items-start gap-6 lg:grid-cols-[1fr_20rem]">
        <form onSubmit={submit} className="min-w-0">
          <FieldSet disabled={save.isPending} className="min-w-0 gap-6">
            <Card>
              <CardContent className="flex flex-col gap-4">
                <Field label="Name" field="name" errors={errors}>
                  <Input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} required maxLength={200} />
                </Field>
                <Field label="Description" field="description" errors={errors}>
                  <Textarea value={form.description} onChange={(e) => setForm({ ...form, description: e.target.value })} maxLength={5000} />
                </Field>
                <Field label="Category" field="categoryId" errors={errors}>
                  <NativeSelect className="w-full" value={form.categoryId} onChange={(e) => setForm({ ...form, categoryId: e.target.value })} required>
                    <NativeSelectOption value="">Choose a Category…</NativeSelectOption>
                    {leaves.map((c) => (
                      <NativeSelectOption key={c.id} value={c.id}>
                        {c.path}
                      </NativeSelectOption>
                    ))}
                  </NativeSelect>
                </Field>
                <div className="grid gap-4 sm:grid-cols-2">
                  <Field label="Price" field="price" errors={errors}>
                    <Input type="number" min={1} value={form.price} onChange={(e) => setForm({ ...form, price: e.target.value })} required />
                  </Field>
                  <Field label="Stock" field="stock" errors={errors}>
                    <Input type="number" min={0} value={form.stock} onChange={(e) => setForm({ ...form, stock: e.target.value })} required />
                  </Field>
                </div>
                {product && product.reserved > 0 && (
                  <p className="text-sm text-muted-foreground">Unpaid Orders hold {product.reserved} of the stock.</p>
                )}
              </CardContent>
            </Card>
            <Button type="submit" size="lg" className="self-start px-6">
              {product ? 'Save' : 'Create Product'}
            </Button>
          </FieldSet>
        </form>
        {product && <ImageManager product={product} />}
      </div>
    </section>
  )
}
