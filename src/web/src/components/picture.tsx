import { cn } from 'cn'
import { ImageOffIcon } from 'lucide-react'
import { imageUrl, imageWidths } from '@/lib/images'

type PictureProps = {
  imageId: string | null | undefined
  /** How wide the picture is shown, as in <img sizes>. The browser downloads the smallest file that is sharp there. */
  sizes: string
  alt?: string
  className?: string
}

/** A Product image cropped to its box, or a placeholder. Size it with `className`. */
export function Picture({ imageId, sizes, alt = '', className }: Readonly<PictureProps>) {
  const box = cn('aspect-square shrink-0 rounded-2xl bg-muted', className)
  if (imageId) {
    return (
      <img
        src={imageUrl(imageId, imageWidths[0])}
        srcSet={imageWidths.map((width) => `${imageUrl(imageId, width)} ${width}w`).join(', ')}
        sizes={sizes}
        alt={alt}
        className={cn(box, 'object-cover')}
      />
    )
  }
  return (
    <div role="img" aria-label="No image" className={cn(box, 'flex items-center justify-center text-muted-foreground/50')}>
      <ImageOffIcon className="size-1/4 max-w-10 min-w-4" />
    </div>
  )
}
