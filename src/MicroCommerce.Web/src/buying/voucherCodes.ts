import { create } from 'zustand'

type VoucherCodesState = {
  /** The applied code by Merchant: at most one each. */
  codes: Record<string, string>
  apply: (merchantId: string, code: string) => void
  remove: (merchantId: string) => void
  clear: () => void
}

/** The Vouchers applied to the Checkout being filled in, so that a Buyer who goes back to the Cart finds them again. */
export const useVoucherCodes = create<VoucherCodesState>()((set) => ({
  codes: {},
  apply: (merchantId, code) => set((state) => ({ codes: { ...state.codes, [merchantId]: code } })),
  remove: (merchantId) => set((state) => ({ codes: Object.fromEntries(Object.entries(state.codes).filter(([id]) => id !== merchantId)) })),
  clear: () => set({ codes: {} }),
}))
