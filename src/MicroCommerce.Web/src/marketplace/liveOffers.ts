import { useEffect, useState } from 'react'
import type { MarketplaceVariant } from './types'

export type LiveOffers = { variants: MarketplaceVariant[]; /** How far the server's clock is ahead of this one, in ms. */ clockOffset: number }

type OffersEvent = { serverTime: string; variants: MarketplaceVariant[] }

/** The Product's prices and quantities as the API pushes them; null until the first event. The browser reconnects by itself. */
export function useLiveOffers(productId: string | undefined): LiveOffers | null {
  const [offers, setOffers] = useState<LiveOffers | null>(null)

  useEffect(() => {
    if (!productId) return
    const source = new EventSource(`/api/marketplace/products/${productId}/live`)
    source.addEventListener('offers', (event: MessageEvent<string>) => {
      const { serverTime, variants } = JSON.parse(event.data) as OffersEvent
      setOffers({ variants, clockOffset: Date.parse(serverTime) - Date.now() })
    })
    return () => {
      source.close()
      setOffers(null)
    }
  }, [productId])

  return offers
}
