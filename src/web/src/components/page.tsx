import { useEffect, useRef, type ReactNode } from 'react'
import { CircleAlertIcon } from 'lucide-react'
import { NavLink, useLocation } from 'react-router'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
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

/** Moves through a list that is newest first. */
export function Pager({
  page,
  result,
  onChange,
}: {
  page: number
  result: { pageSize: number; totalCount: number }
  onChange: (page: number) => void
}) {
  return (
    <nav className="flex justify-center gap-2">
      <Button variant="outline" disabled={page === 1} onClick={() => onChange(page - 1)}>
        Newer
      </Button>
      <Button variant="outline" disabled={page * result.pageSize >= result.totalCount} onClick={() => onChange(page + 1)}>
        Older
      </Button>
    </nav>
  )
}

/** The tabs of an area, such as the Admin area. The current one is raised. */
export function AreaNav({ links }: { links: { to: string; label: string; end?: boolean }[] }) {
  const nav = useRef<HTMLElement>(null)
  const { pathname } = useLocation()

  // On a narrow screen the bar scrolls sideways: keep the current tab in view.
  useEffect(() => {
    const bar = nav.current
    const current = bar?.querySelector<HTMLElement>('[aria-current=page]')
    if (bar && current) bar.scrollLeft = current.offsetLeft - (bar.clientWidth - current.offsetWidth) / 2
  }, [pathname])

  return (
    <nav ref={nav} className="relative flex w-fit max-w-full gap-1 overflow-x-auto rounded-4xl bg-muted p-1">
      {links.map(({ to, label, end }) => (
        <NavLink
          key={to}
          to={to}
          end={end}
          className="rounded-4xl px-4 py-1.5 text-sm font-medium whitespace-nowrap text-muted-foreground transition-colors outline-none hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/30 aria-[current=page]:bg-background aria-[current=page]:text-foreground aria-[current=page]:shadow-sm dark:aria-[current=page]:bg-input"
        >
          {label}
        </NavLink>
      ))}
    </nav>
  )
}
