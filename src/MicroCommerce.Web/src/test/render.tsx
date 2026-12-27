import type { ReactNode } from 'react'
import { QueryClientProvider } from '@tanstack/react-query'
import { render } from '@testing-library/react'
import { createQueryClient } from '../lib/queryClient'

/** Renders with an empty cache of its own, and no retries, so a failure shows at once. */
export function renderWithQueries(ui: ReactNode) {
  return render(<QueryClientProvider client={createQueryClient(0)}>{ui}</QueryClientProvider>)
}
