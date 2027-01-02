import { cn } from 'cn'
import type { Notification } from './queries'

/** What one Notification says. An unread one has a dot, which screen readers hear as "Unread". */
export function NotificationText({ notification: { title, text, createdAt, readAt } }: { notification: Notification }) {
  return (
    <>
      <span className={cn('mt-1.5 size-2 shrink-0 rounded-full', readAt ? 'bg-transparent' : 'bg-brand')}>
        {!readAt && <span className="sr-only">Unread:</span>}
      </span>
      <span className="flex min-w-0 flex-col gap-0.5">
        <span className={readAt ? 'font-normal' : 'font-medium'}>{title}</span>
        <span className="text-sm font-normal text-pretty wrap-anywhere text-muted-foreground">{text}</span>
        <time dateTime={createdAt} className="text-xs font-normal text-muted-foreground">
          {new Date(createdAt).toLocaleString()}
        </time>
      </span>
    </>
  )
}
