import { useState, type ChangeEvent } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ArrowLeftIcon, ArrowRightIcon, Trash2Icon } from 'lucide-react'
import { ErrorAlert } from '@/components/page'
import { AuthPicture } from '@/components/picture'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { Input } from '@/components/ui/input'
import { sendJson, uploadFile } from '../api'
import { conflictMessage } from '../lib/forms'
import { moveImage } from '../lib/imageOrder'
import { useSession } from '../session'
import { adminProductQuery } from './queries'
import { conflictMessages, type ImageRef, type AdminProduct } from './types'

const MAX_IMAGES = 9
const MAX_BYTES = 5 * 1024 * 1024
const ACCEPTED = ['image/jpeg', 'image/png', 'image/webp']

/** Upload, reorder and remove a Product's images; the first is the cover. */
export function ImageManager({ product }: Readonly<{ product: AdminProduct }>) {
  const { token } = useSession()
  const queryClient = useQueryClient()
  const [fileError, setFileError] = useState<string | null>(null)
  const change = useMutation({
    mutationFn: (request: () => Promise<AdminProduct>) => request(),
    onMutate: () => setFileError(null),
    onSuccess: (updated) => queryClient.setQueryData(adminProductQuery(product.id, token).queryKey, updated),
  })
  const busy = change.isPending
  const error = fileError ?? (change.error && conflictMessage(change.error, conflictMessages))

  const upload = (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0]
    e.target.value = ''
    if (!file) return
    // Quick checks for a friendlier message; the server judges the file's content and decides.
    if (!ACCEPTED.includes(file.type)) return setFileError('Choose a JPEG, PNG or WebP image.')
    if (file.size > MAX_BYTES) return setFileError('An image must be at most 5 MB.')
    change.mutate(() => uploadFile<AdminProduct>(`/api/admin/products/${product.id}/images`, file, token))
  }

  const move = (from: number, to: number) => {
    const ids = moveImage(
      product.images.map((i) => i.id),
      from,
      to,
    )
    change.mutate(() =>
      sendJson<AdminProduct>(`/api/admin/products/${product.id}/images/order`, {
        token,
        method: 'PUT',
        body: { imageIds: ids, version: product.version },
      }),
    )
  }

  const remove = (image: ImageRef) =>
    change.mutate(() => sendJson<AdminProduct>(`/api/admin/products/${product.id}/images/${image.id}?version=${product.version}`, { token, method: 'DELETE' }))

  return (
    <Card>
      <CardContent className="flex flex-col gap-4">
        <h4 className="text-base font-medium">
          Images ({product.images.length} of {MAX_IMAGES})
        </h4>
        {error && <ErrorAlert>{error}</ErrorAlert>}
        <ol className="grid grid-cols-2 gap-3">
          {product.images.map((image, i) => (
            <li key={image.id} className="flex flex-col gap-1">
              <div className="relative">
                <AuthPicture url={image.url} token={token} className="w-full" />
                {i === 0 && <Badge className="absolute top-1.5 left-1.5">Cover</Badge>}
              </div>
              <div className="flex items-center">
                <Button type="button" variant="ghost" size="icon-sm" disabled={busy || i === 0} onClick={() => move(i, i - 1)} aria-label="Move left">
                  <ArrowLeftIcon />
                </Button>
                <Button
                  type="button"
                  variant="ghost"
                  size="icon-sm"
                  disabled={busy || i === product.images.length - 1}
                  onClick={() => move(i, i + 1)}
                  aria-label="Move right"
                >
                  <ArrowRightIcon />
                </Button>
                <Button type="button" variant="ghost" size="icon-sm" className="ml-auto" disabled={busy} onClick={() => remove(image)} aria-label="Delete">
                  <Trash2Icon />
                </Button>
              </div>
            </li>
          ))}
        </ol>
        {product.images.length < MAX_IMAGES && (
          <div className="flex flex-col gap-2 font-medium">
            <label htmlFor="new-image">Add an image</label>
            <Input id="new-image" type="file" accept={ACCEPTED.join(',')} disabled={busy} onChange={upload} />
          </div>
        )}
      </CardContent>
    </Card>
  )
}
