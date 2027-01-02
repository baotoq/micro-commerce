import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { BellIcon } from 'lucide-react'
import { Link } from 'react-router'
import { EmptyState, ErrorAlert, Loading, Pager } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader } from '@/components/ui/card'
import { Switch } from '@/components/ui/switch'
import { sendJson } from '../api'
import { errorMessage } from '../lib/forms'
import { useSession } from '../session'
import { NotificationText } from './NotificationText'
import { emailPreferencesQuery, notificationsQuery, useMarkRead, type EmailPreference } from './queries'

/** Everything that happened to the Account, and which of it is also emailed (019). */
export function NotificationsPage() {
  const { token } = useSession()
  const [page, setPage] = useState(1)
  const { data: result, error } = useQuery(notificationsQuery(page, token))
  const markRead = useMarkRead(token)

  if (!token) return <EmptyState icon={<BellIcon />}>Sign in to see your Notifications.</EmptyState>
  if (!result) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />

  return (
    <section className="flex flex-col gap-6">
      <header className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="text-2xl font-semibold tracking-tight">Notifications</h2>
        {result.unreadCount > 0 && (
          <Button variant="outline" disabled={markRead.isPending} onClick={() => markRead.mutate(undefined)}>
            Mark all as read
          </Button>
        )}
      </header>
      {markRead.error && <ErrorAlert>{errorMessage(markRead.error)}</ErrorAlert>}
      <div className="grid items-start gap-6 lg:grid-cols-[1fr_20rem]">
        {result.totalCount === 0 ? (
          <EmptyState icon={<BellIcon />}>Nothing has happened yet. Payments and Refunds show up here.</EmptyState>
        ) : (
          <div className="flex flex-col gap-6">
            <Card className="py-2">
              <ul className="divide-y">
                {result.items.map((n) => (
                  <li key={n.id}>
                    <Link
                      to={n.link}
                      onClick={() => !n.readAt && markRead.mutate(n.id)}
                      className="flex gap-3 px-6 py-4 text-sm outline-none hover:bg-muted/50 focus-visible:bg-muted/50"
                    >
                      <NotificationText notification={n} />
                    </Link>
                  </li>
                ))}
              </ul>
            </Card>
            <Pager page={page} result={result} onChange={setPage} />
          </div>
        )}
        <EmailPreferences token={token} />
      </div>
    </section>
  )
}

function EmailPreferences({ token }: { token: string }) {
  const query = emailPreferencesQuery(token)
  const { data: preferences, error } = useQuery(query)
  const queryClient = useQueryClient()
  const change = useMutation({
    mutationFn: ({ kind, email }: Pick<EmailPreference, 'kind' | 'email'>) =>
      sendJson<void>(`/api/notifications/email-preferences/${kind}`, { token, method: 'PUT', body: { email } }),
    onSettled: () => queryClient.invalidateQueries({ queryKey: query.queryKey }),
  })
  // The switch moves at once, and back if the change fails.
  const wanted = ({ kind, email }: EmailPreference) => (change.isPending && change.variables.kind === kind ? change.variables.email : email)

  return (
    <Card>
      <CardHeader>
        <h3 className="font-medium">Emails</h3>
      </CardHeader>
      <CardContent className="flex flex-col gap-4">
        {(error ?? change.error) && <ErrorAlert>{errorMessage(error ?? change.error)}</ErrorAlert>}
        {preferences?.map((p) => (
          <label key={p.kind} className="flex items-center justify-between gap-4 text-sm">
            <span>
              {p.label}
              {!p.optional && <span className="block text-xs text-muted-foreground">Always sent</span>}
            </span>
            <Switch
              checked={wanted(p)}
              disabled={!p.optional || change.isPending}
              onCheckedChange={(email) => change.mutate({ kind: p.kind, email })}
            />
          </label>
        ))}
      </CardContent>
    </Card>
  )
}
