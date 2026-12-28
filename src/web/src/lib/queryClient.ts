import { QueryClient } from '@tanstack/react-query'
import { ApiError } from '../api'

/** The cache of everything the API returned. Pages show what it holds at once and read it again in the background. */
export function createQueryClient(retries = 2) {
  return new QueryClient({
    defaultOptions: {
      queries: {
        // The API's refusals stay the same however often they are asked for; only its failures may pass.
        retry: (failures, error) => failures < retries && !(error instanceof ApiError && error.status < 500),
        // A developer's machine reaches the API without an internet connection, so don't wait for one.
        networkMode: 'always',
      },
      mutations: { networkMode: 'always' },
    },
  })
}

/**
 * For data a form starts from: read again every time the form opens, never while it is open. A newer version
 * would otherwise slip in below the edits, and saving would overwrite someone else's change unseen.
 */
export const forForm = { staleTime: Infinity, gcTime: 0 }
