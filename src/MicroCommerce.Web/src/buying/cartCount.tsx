import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { getJson } from '../api'
import { useSession } from '../session'
import type { Cart } from './types'

type CartCount = {
  /** How many lines the Cart has; null until known. */
  count: number | null
  setCount: (count: number) => void
}

const CartCountContext = createContext<CartCount>({ count: null, setCount: () => {} })

/** Keeps the number of Cart lines for the header. Pages that change the Cart report the new number. */
export function CartCountProvider({ children }: { children: ReactNode }) {
  const { token } = useSession()
  const [count, setCount] = useState<number | null>(null)

  useEffect(() => {
    if (!token) {
      setCount(null)
      return
    }
    let cancelled = false
    getJson<Cart>('/api/cart', token).then(
      (cart) => !cancelled && setCount(cart.lines.length),
      () => {}, // The header then shows no number; the Cart page reports the problem.
    )
    return () => {
      cancelled = true
    }
  }, [token])

  const value = useMemo(() => ({ count, setCount }), [count])
  return <CartCountContext.Provider value={value}>{children}</CartCountContext.Provider>
}

export function useCartCount(): CartCount {
  return useContext(CartCountContext)
}
