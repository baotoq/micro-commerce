import { create } from 'zustand'
import type { DeliveryAddress } from './types'

type DeliveryAddressState = {
  address: DeliveryAddress
  change: (part: Partial<DeliveryAddress>) => void
  clear: () => void
}

const empty: DeliveryAddress = { recipientName: '', phone: '', street: '', ward: '', province: '' }

/**
 * The Delivery Address being typed, so that a Buyer who goes back to the Cart finds it again.
 * Kept in memory only: it is personal data, so it must not stay in the browser's storage.
 */
export const useDeliveryAddress = create<DeliveryAddressState>()((set) => ({
  address: empty,
  change: (part) => set((state) => ({ address: { ...state.address, ...part } })),
  clear: () => set({ address: empty }),
}))
