import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { getJson, renewTokenWith, sendJson } from './api'

const refused = () => new Response('{"title":"Unauthorized"}', { status: 401 })

/** Answers like a service that knows only the token "new". */
function serve() {
  const calls = vi.fn((_: string, init: RequestInit) =>
    Promise.resolve((init.headers as Record<string, string>).Authorization === 'Bearer new' ? new Response('{"ok":true}') : refused()),
  )
  vi.stubGlobal('fetch', calls)
  return calls
}

describe('a call with an access token that has expired', () => {
  beforeEach(() => renewTokenWith(() => Promise.resolve(undefined)))
  afterEach(() => vi.unstubAllGlobals())

  it('is sent again, whole, with a new one', async () => {
    const calls = serve()
    renewTokenWith(() => Promise.resolve('new'))

    await expect(sendJson('/api/x', { token: 'old', method: 'PUT', body: { a: 1 } })).resolves.toEqual({ ok: true })

    expect(calls).toHaveBeenCalledTimes(2)
    expect(calls.mock.lastCall).toEqual([
      '/api/x',
      { method: 'PUT', body: '{"a":1}', headers: { 'Content-Type': 'application/json', Authorization: 'Bearer new' } },
    ])
  })

  it('shares the new token with the others that were refused', async () => {
    serve()
    const renew = vi.fn(() => Promise.resolve('new'))
    renewTokenWith(renew)

    await Promise.all([getJson('/api/x', 'old'), getJson('/api/y', 'old')])

    expect(renew).toHaveBeenCalledTimes(1)
  })

  it('fails when there is no new one', async () => {
    const calls = serve()

    await expect(getJson('/api/x', 'old')).rejects.toMatchObject({ status: 401, message: 'Unauthorized' })

    expect(calls).toHaveBeenCalledTimes(1)
  })

  it('fails when the new one is refused too', async () => {
    const calls = serve()
    renewTokenWith(() => Promise.resolve('other'))

    await expect(getJson('/api/x', 'old')).rejects.toMatchObject({ status: 401 })

    expect(calls).toHaveBeenCalledTimes(2)
  })

  it('is not renewed for a visitor', async () => {
    serve()
    const renew = vi.fn(() => Promise.resolve('new'))
    renewTokenWith(renew)

    await expect(getJson('/api/x')).rejects.toMatchObject({ status: 401 })

    expect(renew).not.toHaveBeenCalled()
  })
})
