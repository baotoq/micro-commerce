import { useEffect, useEffectEvent } from 'react'
import { useRefreshNotifications } from './queries'

const firstDelay = 1000
const longestDelay = 30_000

/** `data: {"changed":true}`. The service sends false only to keep the connection open. */
function saysChanged(line: string) {
  return line.startsWith('data: ') && (JSON.parse(line.slice('data: '.length)) as { changed?: boolean }).changed === true
}

/**
 * Reads the stream until it ends, and calls back each time the Account's Notifications changed. EventSource can't
 * send the access token, and a token doesn't belong in an address, so this reads the events itself.
 */
async function follow(token: string, signal: AbortSignal, onChange: () => void): Promise<'missing' | 'ended'> {
  const response = await fetch('/api/notifications/live', { headers: { Authorization: `Bearer ${token}` }, signal })
  // The notification service isn't part of this Marketplace.
  if (response.status === 404) return 'missing'
  if (!response.ok || !response.body) throw new Error(`GET /api/notifications/live failed with ${response.status}`)

  const reader = response.body.pipeThrough(new TextDecoderStream()).getReader()
  let rest = ''
  for (;;) {
    const { done, value } = await reader.read()
    if (done) return 'ended'
    const lines = (rest + value).split('\n')
    rest = lines.pop()!
    if (lines.some(saysChanged)) onChange()
  }
}

/** Keeps the Notifications current while the Account is signed in, and reconnects by itself. */
export function useLiveNotifications(token: string | undefined) {
  const refresh = useRefreshNotifications()
  const onChange = useEffectEvent(() => void refresh())

  useEffect(() => {
    if (!token) return
    const stop = new AbortController()
    let timer: ReturnType<typeof setTimeout> | undefined
    let delay = firstDelay

    async function connect(accessToken: string) {
      try {
        const outcome = await follow(accessToken, stop.signal, () => {
          delay = firstDelay
          onChange()
        })
        if (outcome === 'missing') return
      } catch {
        // Try again below.
      }
      if (stop.signal.aborted) return
      timer = setTimeout(() => void connect(accessToken), delay)
      delay = Math.min(delay * 2, longestDelay)
    }

    void connect(token)
    return () => {
      stop.abort()
      clearTimeout(timer)
    }
  }, [token])
}
