import { cn } from 'cn'
import { ImageOffIcon } from 'lucide-react'
import { useAuthImage } from '@/lib/authImage'

/** A Product image cropped to its box, or a placeholder. Size it with `className`. */
export function Picture({ src, alt = '', className }: { src: string | null | undefined; alt?: string; className?: string }) {
  const box = cn('aspect-square shrink-0 rounded-2xl bg-muted', className)
  if (src) return <img src={src} alt={alt} className={cn(box, 'object-cover')} />
  return (
    <div role="img" aria-label="No image" className={cn(box, 'flex items-center justify-center text-muted-foreground/50')}>
      <ImageOffIcon className="size-1/4 max-w-10 min-w-4" />
    </div>
  )
}

/** A Product image that only the signed-in Account may load. */
export function AuthPicture({ url, token, className }: { url: string | null; token: string | undefined; className?: string }) {
  return <Picture src={useAuthImage(url, token)} className={className} />
}
