import { useEffect, useState, type FormEvent } from 'react'
import { PlusIcon, XIcon } from 'lucide-react'
import { useNavigate, useParams } from 'react-router'
import { toast } from 'sonner'
import { ErrorAlert } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { FieldLegend, FieldSet } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { Textarea } from '@/components/ui/textarea'
import { ApiError, getJson, sendJson } from '../api'
import { errorMessage, Field, fieldErrors, FieldMessages } from '../lib/forms'
import { buildVariantGrid, type OptionInput, type VariantRow } from '../lib/variantGrid'
import { flatten, useCategoryTree } from '../marketplace/categories'
import { useSession } from '../session'
import { ImageManager } from './ImageManager'
import { ProductStatus } from './ProductList'
import { conflictMessages, type MerchantProduct } from './products'

type FormState = { name: string; description: string; categoryId: string; options: OptionInput[]; rows: VariantRow[] }

const emptyForm: FormState = {
  name: '',
  description: '',
  categoryId: '',
  options: [],
  rows: buildVariantGrid([], []),
}

function fromProduct(p: MerchantProduct): FormState {
  return {
    name: p.name,
    description: p.description ?? '',
    categoryId: p.categoryId,
    options: p.options.map((o) => ({ name: o.name, values: [...o.values] })),
    rows: p.variants.map((v) => ({
      optionValues: v.optionValues,
      price: String(v.price),
      stock: String(v.stock),
      weightGrams: String(v.weightGrams),
    })),
  }
}

/** Create or edit a Product: details, up to two Options, the Variant grid and images (User Stories 2, 4, 5). */
export function ProductForm() {
  const { id } = useParams()
  const { token } = useSession()
  const navigate = useNavigate()
  const { tree } = useCategoryTree()
  const leaves = flatten(tree).filter((c) => c.isLeaf)
  const [product, setProduct] = useState<MerchantProduct | null>(null)
  const [form, setForm] = useState<FormState>(emptyForm)
  const [error, setError] = useState<unknown>(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    if (!id || !token) return
    let cancelled = false
    getJson<MerchantProduct>(`/api/merchant/products/${id}`, token).then(
      (p) => {
        if (cancelled) return
        setProduct(p)
        setForm(fromProduct(p))
      },
      (e: unknown) => !cancelled && setError(e),
    )
    return () => {
      cancelled = true
    }
  }, [id, token])

  const readOnly = product?.status === 'Removed'

  const setOptions = (options: OptionInput[]) => setForm((f) => ({ ...f, options, rows: buildVariantGrid(options, f.rows) }))
  const setRow = (index: number, field: 'price' | 'stock' | 'weightGrams', value: string) =>
    setForm((f) => ({ ...f, rows: f.rows.map((r, i) => (i === index ? { ...r, [field]: value } : r)) }))

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    setError(null)
    const body = {
      name: form.name,
      description: form.description || null,
      categoryId: form.categoryId || null,
      options: form.options.filter((o) => o.name.trim() && o.values.length > 0),
      variants: form.rows.map((r) => ({
        optionValues: r.optionValues,
        price: r.price === '' ? null : Number(r.price),
        stock: r.stock === '' ? null : Number(r.stock),
        weightGrams: r.weightGrams === '' ? null : Number(r.weightGrams),
      })),
    }
    try {
      if (product) {
        const updated = await sendJson<MerchantProduct>(`/api/merchant/products/${product.id}`, {
          token,
          method: 'PUT',
          body: { ...body, version: product.version },
        })
        setProduct(updated)
        setForm(fromProduct(updated))
        toast.success('Saved.')
      } else {
        const created = await sendJson<MerchantProduct>('/api/merchant/products', { token, body })
        navigate(`/merchant/products/${created.id}`)
      }
    } catch (e) {
      setError(e)
    } finally {
      setBusy(false)
    }
  }

  const errors = fieldErrors(error)
  const message =
    error instanceof ApiError && error.type
      ? (conflictMessages[error.type] ?? errorMessage(error))
      : error !== null && Object.keys(errors).length === 0
        ? errorMessage(error)
        : null

  return (
    <section className="flex flex-col gap-6">
      <header className="flex flex-wrap items-center gap-3">
        <h3 className="text-lg font-semibold tracking-tight">{product ? `Edit ${product.name}` : 'New Product'}</h3>
        {product && <ProductStatus status={product.status} />}
      </header>
      {message && <ErrorAlert>{message}</ErrorAlert>}
      <div className="grid items-start gap-6 lg:grid-cols-[1fr_20rem]">
        <form onSubmit={(e) => void submit(e)} className="min-w-0">
          <FieldSet disabled={readOnly || busy} className="min-w-0 gap-6">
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
              </CardContent>
            </Card>
            <OptionEditor options={form.options} onChange={setOptions} errors={errors} />
            <VariantGrid rows={form.rows} reserved={reservedBy(product)} onChange={setRow} errors={errors} />
            <Button type="submit" size="lg" className="self-start px-6">
              {product ? 'Save' : 'Create Product'}
            </Button>
          </FieldSet>
        </form>
        {product && !readOnly && <ImageManager product={product} onChange={setProduct} />}
      </div>
    </section>
  )
}

/** What active Reservations hold of a saved Variant, by its option values. */
function reservedBy(product: MerchantProduct | null): (optionValues: string[]) => number {
  const reserved = new Map(product?.variants.map((v) => [v.optionValues.join('/'), v.reserved]))
  return (optionValues) => reserved.get(optionValues.join('/')) ?? 0
}

function OptionEditor({ options, onChange, errors }: { options: OptionInput[]; onChange: (o: OptionInput[]) => void; errors: Record<string, string[]> }) {
  const [drafts, setDrafts] = useState<string[]>([])
  const update = (i: number, option: OptionInput) => onChange(options.map((o, j) => (j === i ? option : o)))

  return (
    <Card>
      <CardContent>
        <FieldSet>
          <FieldLegend>Options (at most 2)</FieldLegend>
          <FieldMessages messages={errors['options']} />
          {options.map((option, i) => (
            <div key={i} className="flex flex-wrap items-center gap-2">
              <Input
                aria-label={`Option ${i + 1} name`}
                placeholder="e.g. Colour"
                className="w-36"
                value={option.name}
                onChange={(e) => update(i, { ...option, name: e.target.value })}
              />
              {option.values.map((value) => (
                <Button
                  key={value}
                  type="button"
                  variant="secondary"
                  title="Remove value"
                  onClick={() => update(i, { ...option, values: option.values.filter((v) => v !== value) })}
                >
                  {value} <XIcon />
                </Button>
              ))}
              <Input
                aria-label={`Option ${i + 1} new value`}
                placeholder="Add a value, then Enter"
                className="w-48"
                value={drafts[i] ?? ''}
                onChange={(e) => setDrafts((d) => Object.assign([...d], { [i]: e.target.value }))}
                onKeyDown={(e) => {
                  const value = (drafts[i] ?? '').trim()
                  if (e.key !== 'Enter') return
                  e.preventDefault()
                  if (value && !option.values.some((v) => v.toLowerCase() === value.toLowerCase())) update(i, { ...option, values: [...option.values, value] })
                  setDrafts((d) => Object.assign([...d], { [i]: '' }))
                }}
              />
              <Button type="button" variant="ghost" onClick={() => onChange(options.filter((_, j) => j !== i))}>
                Remove option
              </Button>
            </div>
          ))}
          {options.length < 2 && (
            <Button type="button" variant="outline" className="self-start" onClick={() => onChange([...options, { name: '', values: [] }])}>
              <PlusIcon /> Add option
            </Button>
          )}
        </FieldSet>
      </CardContent>
    </Card>
  )
}

function VariantGrid({
  rows,
  reserved,
  onChange,
  errors,
}: {
  rows: VariantRow[]
  reserved: (optionValues: string[]) => number
  onChange: (index: number, field: 'price' | 'stock' | 'weightGrams', value: string) => void
  errors: Record<string, string[]>
}) {
  return (
    <Card>
      <CardContent>
        <FieldSet className="min-w-0">
          <FieldLegend>Variants</FieldLegend>
          <FieldMessages messages={errors['variants']} />
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Variant</TableHead>
                <TableHead>Price</TableHead>
                <TableHead>Stock</TableHead>
                <TableHead>Weight (g)</TableHead>
                <TableHead>Reserved</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {rows.map((row, i) => (
                <TableRow key={row.optionValues.join('/') || 'default'}>
                  <TableCell>{row.optionValues.length ? row.optionValues.join(' / ') : 'Default'}</TableCell>
                  {(['price', 'stock', 'weightGrams'] as const).map((field) => (
                    <TableCell key={field}>
                      <Input
                        type="number"
                        className="w-28"
                        aria-label={`${row.optionValues.join(' / ') || 'Default'} ${field}`}
                        value={row[field]}
                        onChange={(e) => onChange(i, field, e.target.value)}
                      />
                      <FieldMessages messages={errors[`variants[${i}].${field}`]} />
                    </TableCell>
                  ))}
                  <TableCell>{reserved(row.optionValues)}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </FieldSet>
      </CardContent>
    </Card>
  )
}
