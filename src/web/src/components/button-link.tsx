import type { VariantProps } from 'class-variance-authority'
import { cn } from 'cn'
import { Link, type LinkProps } from 'react-router'
import { buttonVariants } from '@/components/ui/button'

/** A link that looks like a button. It stays a link for screen readers, which `Button` would not. */
export function ButtonLink({ variant, size, className, ...props }: LinkProps & VariantProps<typeof buttonVariants>) {
  return <Link className={cn(buttonVariants({ variant, size }), className)} {...props} />
}
