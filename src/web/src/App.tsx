import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useAuth } from 'react-oidc-context'
import { CircleUserRoundIcon, FingerprintIcon, LogOutIcon, ReceiptTextIcon, ShieldIcon, ShoppingBagIcon, ShoppingCartIcon } from 'lucide-react'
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
import { returnHere } from './lib/returnPath'
import { Bell } from './notifications/Bell'
import { AppRoutes } from './router'
import { useSession } from './session'

function Account() {
  const auth = useAuth()
  const { me, ended } = useSession()
  const signIn = () => void auth.signinRedirect({ state: returnHere() })

  if (auth.isLoading) return <p className="text-sm text-muted-foreground">Checking your session…</p>

  // Usually Keycloak is still starting (spec edge case): let the Account try again.
  if (auth.error && !ended) return <Button onClick={signIn}>Try again</Button>

  if (!me) return <Button onClick={signIn}>Sign in</Button>

  return (
    <DropdownMenu>
      <DropdownMenuTrigger render={<Button variant="outline" />}>
        <CircleUserRoundIcon />
        <span className="max-w-32 truncate max-sm:sr-only">{me.displayName}</span>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-72">
        <DropdownMenuGroup>
          <DropdownMenuLabel>
            Account ID
            <div className="font-mono text-[0.7rem] font-normal">{me.accountId}</div>
            {me.isAdmin && (
              <Badge variant="secondary" className="mt-1.5">
                Admin
              </Badge>
            )}
          </DropdownMenuLabel>
        </DropdownMenuGroup>
        <DropdownMenuSeparator />
        {/* Keycloak registers the passkey on its own page, then returns here. The web app never sees it. */}
        <DropdownMenuItem
          onClick={() => void auth.signinRedirect({ state: returnHere(), extraQueryParams: { kc_action: 'webauthn-register-passwordless' } })}
        >
          <FingerprintIcon /> Add a passkey
        </DropdownMenuItem>
        <DropdownMenuItem onClick={() => void auth.signoutRedirect()}>
          <LogOutIcon /> Sign out
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  )
}

/** Where the signed-in Account can go, by what it is: Buyer or Admin. */
function HeaderNav() {
  const { token, me } = useSession()
  // Without an answer the header shows no number; the Cart page reports the problem.
  const { data: count } = useQuery({ ...cartQuery(token), select: (cart) => cart.lines.length })
  if (!me) return null

  return (
    <nav className="flex flex-wrap items-center gap-1 max-sm:-mx-2.5 max-sm:w-full max-sm:[&_svg]:hidden">
      {me.isAdmin && (
        <ButtonLink variant="ghost" to="/admin">
          <ShieldIcon /> Admin
        </ButtonLink>
      )}
      <ButtonLink variant="ghost" to="/orders">
        <ReceiptTextIcon /> Orders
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
  const { ended } = useSession()
  // Read on load, before the sign-in callback clears the query string. Keycloak adds it when an action it was
  // asked for (kc_action above) ends: "success", "cancelled" or "error".
  const [passkeyAdded] = useState(() => new URLSearchParams(window.location.search).get('kc_action_status') === 'success')

  return (
    <div className="flex flex-col gap-4 not-empty:mb-6">
      {auth.error && (
        <ErrorAlert>
          {ended ? 'Your session has ended. Sign in again to continue.' : "Sign-in isn't available yet. The identity provider may still be starting."}
        </ErrorAlert>
      )}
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
