import { keepPreviousData, queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import { getJson, sendJson } from '../api'
import type { Page } from '../marketplace/types'

/** Something that happened to the Account, and where to see it. */
export type Notification = { id: string; kind: string; title: string; text: string; link: string; createdAt: string; readAt: string | null }

export type Notifications = Page<Notification> & { unreadCount: number }

/** Whether the Account wants emails of one kind. Those that aren't optional are always sent. */
export type EmailPreference = { kind: string; label: string; email: boolean; optional: boolean }

const all = ['notifications']

/** One page of the Account's Notifications, newest first. The bell shows the start of the first one. */
export const notificationsQuery = (page: number, token: string | undefined) =>
  queryOptions({
    queryKey: [...all, page],
    queryFn: () => getJson<Notifications>(`/api/notifications?page=${page}`, token),
    enabled: token !== undefined,
    placeholderData: keepPreviousData,
  })

export const emailPreferencesQuery = (token: string | undefined) =>
  queryOptions({
    queryKey: ['email-preferences'],
    queryFn: async () => (await getJson<{ preferences: EmailPreference[] }>('/api/notifications/email-preferences', token)).preferences,
    enabled: token !== undefined,
  })

/** Reads the list and the unread count again. */
export function useRefreshNotifications() {
  const queryClient = useQueryClient()
  return () => queryClient.invalidateQueries({ queryKey: all })
}

/** Marks one Notification as read, or all of them when it gets none. */
export function useMarkRead(token: string | undefined) {
  const refresh = useRefreshNotifications()
  return useMutation({
    mutationFn: (id?: string) => sendJson<void>(id ? `/api/notifications/${id}/read` : '/api/notifications/read', { token }),
    onSettled: refresh,
  })
}
