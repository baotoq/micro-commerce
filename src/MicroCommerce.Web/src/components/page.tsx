import type { ReactNode } from 'react'
import { CircleAlertIcon } from 'lucide-react'
import { NavLink } from 'react-router'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Empty, EmptyDescription, EmptyHeader, EmptyMedia } from '@/components/ui/empty'

/** Something that failed, announced to screen readers. */
export function ErrorAlert({ children }: { children: ReactNode }) {
  return (
    <Alert variant="destructive">
      <CircleAlertIcon />
      <AlertDescription>{children}</AlertDescription>
    </Alert>
  )
}

/** A page or list with nothing to show, and why. */
export function EmptyState({ icon, children }: { icon: ReactNode; children: ReactNode }) {
  return (
    <Empty className="border py-16">
      <EmptyHeader>
        <EmptyMedia variant="icon">{icon}</EmptyMedia>
        <EmptyDescription>{children}</EmptyDescription>
      </EmptyHeader>
    </Empty>
  )
}

export function Loading() {
  return <p className="py-16 text-center text-sm text-muted-foreground">Loading…</p>
}

/** The tabs of an area, such as the Merchant Centre. The current one is underlined. */
export function AreaNav({ links }: { links: { to: string; label: string; end?: boolean }[] }) {
  return (
    <nav className="flex gap-1 overflow-x-auto border-b">
      {links.map(({ to, label, end }) => (
        <NavLink
          key={to}
          to={to}
          end={end}
          className="-mb-px border-b-2 border-transparent px-3 py-2 text-sm font-medium whitespace-nowrap text-muted-foreground transition-colors hover:text-foreground aria-[current=page]:border-primary aria-[current=page]:text-foreground"
        >
          {label}
        </NavLink>
      ))}
    </nav>
  )
}
