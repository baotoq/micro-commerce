import { useMutation, useQueryClient } from '@tanstack/react-query'
import { StoreIcon } from 'lucide-react'
import { Navigate } from 'react-router'
import { EmptyState, ErrorAlert } from '@/components/page'
import { ApiError, sendJson } from '../api'
import { errorMessage, fieldErrors } from '../lib/forms'
import { meQuery, useSession } from '../session'
import { emptyShop, ShopForm, type ShopFormValues } from './ShopForm'

const conflictMessages: Record<string, string> = {
  'merchant-exists': 'You already own a Merchant.',
  'shop-name-taken': 'That Shop name is taken. Try another one.',
}

/** An Account without a Merchant opens one (User Story 1). */
export function OpenShop() {
  const { token, me } = useSession()
  const queryClient = useQueryClient()
  const open = useMutation({
    mutationFn: (values: ShopFormValues) => sendJson('/api/me/merchant', { token, body: { ...values, description: values.description || null } }),
    // The Account then owns a Merchant, which leads on to the Merchant Centre below.
    onSuccess: () => queryClient.invalidateQueries({ queryKey: meQuery(token).queryKey }),
  })

  if (!token) return <EmptyState icon={<StoreIcon />}>Sign in to open your Shop.</EmptyState>
  if (me?.merchant) return <Navigate to="/merchant" replace />

  const { error } = open
  const conflict = error instanceof ApiError && error.type ? conflictMessages[error.type] : undefined

  return (
    <section className="mx-auto flex max-w-2xl flex-col gap-6">
      <h2 className="text-2xl font-semibold tracking-tight">Open your Shop</h2>
      {error && !(error instanceof ApiError && error.status === 400) && <ErrorAlert>{conflict ?? errorMessage(error)}</ErrorAlert>}
      <ShopForm initial={emptyShop} submitLabel="Open your Shop" errors={fieldErrors(error)} busy={open.isPending} onSubmit={(v) => open.mutate(v)} />
    </section>
  )
}
