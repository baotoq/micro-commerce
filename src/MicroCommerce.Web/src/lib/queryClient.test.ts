import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api'
import { createQueryClient } from './queryClient'

describe('createQueryClient', () => {
  it.each([
    ["the API's refusal once", new ApiError(404, undefined, undefined), 1],
    ["the API's failure again", new ApiError(503, undefined, undefined), 3],
    ['an unreachable API again', new TypeError('Failed to fetch'), 3],
  ])('asks after %s', async (_, error, times) => {
    const queryFn = vi.fn(() => Promise.reject(error))
    const queryClient = createQueryClient()

    // fetchQuery alone turns retries off, so name the default.
    const { retry } = queryClient.getDefaultOptions().queries!
    await expect(queryClient.fetchQuery({ queryKey: ['x'], queryFn, retry, retryDelay: 0 })).rejects.toBe(error)

    expect(queryFn).toHaveBeenCalledTimes(times)
  })
})
