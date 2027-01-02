import { useQuery } from '@tanstack/react-query'
import { BellIcon } from 'lucide-react'
import { Link } from 'react-router'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuGroup,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { useSession } from '../session'
import { useLiveNotifications } from './live'
import { NotificationText } from './NotificationText'
import { notificationsQuery, useMarkRead } from './queries'

const shown = 5

/** How many Notifications are unread, and the newest ones. Without the notification service there is no bell. */
export function Bell() {
  const { token } = useSession()
  useLiveNotifications(token)
  const { data } = useQuery(notificationsQuery(1, token))
  const markRead = useMarkRead(token)
  if (!token || !data) return null
  const unread = data.unreadCount

  return (
    <DropdownMenu>
      <DropdownMenuTrigger
        render={
          <Button
            variant="ghost"
            size="icon"
            className="relative"
            aria-label={unread > 0 ? `Notifications, ${unread} unread` : 'Notifications'}
          />
        }
      >
        <BellIcon />
        {unread > 0 && (
          <Badge className="absolute -top-1 -right-1 h-4.5 min-w-4.5 px-1 text-[0.65rem] tabular-nums">
            {unread > 99 ? '99+' : unread}
          </Badge>
        )}
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-88 max-w-[calc(100vw-2rem)]">
        <DropdownMenuGroup>
          <DropdownMenuLabel>Notifications</DropdownMenuLabel>
          {data.items.length === 0 && <p className="px-3 pb-3 text-sm text-muted-foreground">Nothing has happened yet.</p>}
          {data.items.slice(0, shown).map((n) => (
            <DropdownMenuItem
              key={n.id}
              className="items-start"
              render={<Link to={n.link} />}
              onClick={() => !n.readAt && markRead.mutate(n.id)}
            >
              <NotificationText notification={n} />
            </DropdownMenuItem>
          ))}
        </DropdownMenuGroup>
        <DropdownMenuSeparator />
        {unread > 0 && (
          <DropdownMenuItem closeOnClick={false} onClick={() => markRead.mutate(undefined)}>
            Mark all as read
          </DropdownMenuItem>
        )}
        <DropdownMenuItem render={<Link to="/notifications" />}>See all and choose your emails</DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  )
}
