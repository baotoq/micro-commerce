import { useEffect, useState } from 'react'
import { timeLeft } from '../buying/countdown'
import { formatPrice } from '../lib/price'
import type { MarketplaceVariant } from './types'

/** The normal price, how many are left and the time that remains of a running Flash Sale. */
export function FlashSale({ sale, clockOffset }: { sale: NonNullable<MarketplaceVariant['flashSale']>; clockOffset: number }) {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [])
  const left = timeLeft(sale.endsAt, now + clockOffset)

  return (
    <p style={{ color: 'crimson' }}>
      <strong>Flash Sale</strong> · instead of <s>{formatPrice(sale.normalPrice)}</s> · {sale.remaining} left ·{' '}
      {left ? `ends in ${left}` : 'ending…'}
    </p>
  )
}
