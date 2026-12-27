import { useState } from 'react'
import { queryOptions, useQuery } from '@tanstack/react-query'
import { useAuth } from 'react-oidc-context'
import { CircleUserRoundIcon, FingerprintIcon, LogOutIcon, ReceiptTextIcon, ShieldIcon, ShoppingBagIcon, ShoppingCartIcon, StoreIcon } from 'lucide-react'
import { Link } from 'react-router'
import { ButtonLink } from '@/components/button-link'
import { ErrorAlert } from '@/components/page'
import { ThemeToggle, useApplyTheme } from '@/components/theme'
import { Alert, AlertDescription } from '@/components/ui/alert'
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
import { cartQuery } from './buying/queries'
import { Bell } from './notifications/Bell'
import { AppRoutes } from './router'
import { useSession } from './session'

const healthQuery = queryOptions({
  queryKey: ['health'],
  queryFn: async () => {
    const response = await fetch('/health')
    if (!response.ok) throw new Error(`GET /health failed with ${response.status}`)
    return true
  },
  // The visitor should know at once, not after more attempts.
  retry: false,
})

function Account() {
  const auth = useAuth()
  const { me, meError } = useSession()

  if (auth.isLoading) return <p className="text-sm text-muted-foreground">Checking your session…</p>

  if (auth.error) {
    // Usually Keycloak is still starting (spec edge case): let the Account try again.
    return <Button onClick={() => void auth.signinRedirect()}>Try again</Button>
  }

  if (!auth.isAuthenticated) return <Button onClick={() => void auth.signinRedirect()}>Sign in</Button>

  return (
    <DropdownMenu>
      <DropdownMenuTrigger render={<Button variant="outline" />}>
        <CircleUserRoundIcon />
        <span className="max-w-32 truncate max-sm:sr-only">{me?.displayName ?? 'Account'}</span>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-72">
        {me && (
          <>
            <DropdownMenuGroup>
              <DropdownMenuLabel>
                Account ID
                <div className="font-mono text-[0.7rem] font-normal">{me.accountId}</div>
                {me.isPlatformOperator && (
                  <Badge variant="secondary" className="mt-1.5">
                    Platform Operator
                  </Badge>
                )}
              </DropdownMenuLabel>
            </DropdownMenuGroup>
            <DropdownMenuSeparator />
          </>
        )}
        {meError && <p className="px-1.5 py-1 text-xs text-destructive">Couldn't load your Account.</p>}
        {/* Keycloak registers the passkey on its own page, then returns here. The web app never sees it. */}
        <DropdownMenuItem onClick={() => void auth.signinRedirect({ extraQueryParams: { kc_action: 'webauthn-register-passwordless' } })}>
          <FingerprintIcon /> Add a passkey
        </DropdownMenuItem>
        <DropdownMenuItem onClick={() => void auth.signoutRedirect()}>
          <LogOutIcon /> Sign out
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  )
}

/** Where the signed-in Account can go, by what it is: Buyer, Merchant or Platform Operator. */
function HeaderNav() {
  const { token, me } = useSession()
  // Without an answer the header shows no number; the Cart page reports the problem.
  const { data: count } = useQuery({ ...cartQuery(token), select: (cart) => cart.lines.length })
  if (!me) return null

  return (
    <nav className="flex flex-wrap items-center gap-1 max-sm:-mx-2.5 max-sm:w-full max-sm:[&_svg]:hidden">
      {me.isPlatformOperator && (
        <ButtonLink variant="ghost" to="/ops">
          <ShieldIcon /> Platform operations
        </ButtonLink>
      )}
      {me.merchant ? (
        <ButtonLink variant="ghost" to="/merchant">
          <StoreIcon /> Merchant Centre
        </ButtonLink>
      ) : (
        <ButtonLink variant="ghost" to="/open-shop">
          <StoreIcon /> Open your Shop
        </ButtonLink>
      )}
      <ButtonLink variant="ghost" to="/checkouts">
        <ReceiptTextIcon /> Checkouts
      </ButtonLink>
      <ButtonLink variant="ghost" to="/cart">
        <ShoppingCartIcon /> Cart{count !== undefined && ` (${count})`}
      </ButtonLink>
    </nav>
  )
}

/** What the visitor should know before anything else on the page. */
function Notices() {
  const auth = useAuth()
  const { meError } = useSession()
  const { isError: unreachable } = useQuery(healthQuery)
  // Read on load, before the sign-in callback clears the query string. Keycloak adds it when an action it was
  // asked for (kc_action above) ends: "success", "cancelled" or "error".
  const [passkeyAdded] = useState(() => new URLSearchParams(window.location.search).get('kc_action_status') === 'success')

  return (
    <div className="flex flex-col gap-4 not-empty:mb-6">
      {unreachable && <ErrorAlert>MicroCommerce can't be reached right now. Try again in a moment.</ErrorAlert>}
      {auth.error && <ErrorAlert>Sign-in isn't available yet. The identity provider may still be starting.</ErrorAlert>}
      {auth.isAuthenticated && meError && <ErrorAlert>Couldn't load your Account: {meError}</ErrorAlert>}
      {auth.isAuthenticated && passkeyAdded && (
        <Alert role="status">
          <FingerprintIcon />
          <AlertDescription>Passkey added. You can use it the next time you sign in.</AlertDescription>
        </Alert>
      )}
    </div>
  )
}

export function App() {
  useApplyTheme()

  return (
    <>
      <header className="sticky top-0 z-40 border-b bg-background/85 backdrop-blur">
        <div className="mx-auto flex max-w-6xl flex-wrap items-center gap-x-4 gap-y-2 px-4 py-3">
          <h1 className="mr-auto text-lg font-semibold tracking-tight">
            <Link to="/" className="flex items-center gap-2">
              <ShoppingBagIcon className="size-5 text-brand" />
              MicroCommerce
            </Link>
          </h1>
          <div className="flex items-center gap-2 sm:order-last">
            <Bell />
            <ThemeToggle />
            <Account />
          </div>
          <HeaderNav />
        </div>
      </header>
      <main className="mx-auto max-w-6xl px-4 py-8">
        <Notices />
        <AppRoutes />
      </main>
    </>
  )
}
