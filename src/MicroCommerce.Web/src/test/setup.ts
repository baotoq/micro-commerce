import { afterEach } from 'vitest'
import { cleanup } from '@testing-library/react'
import { useDeliveryAddress } from '../buying/deliveryAddress'
import { useVoucherCodes } from '../buying/voucherCodes'
import { useThemeChoice } from '../components/theme'

// jsdom has no media queries.
window.matchMedia = () => ({ matches: false, addEventListener: () => {}, removeEventListener: () => {} }) as unknown as MediaQueryList

// Stores live as long as the module, so each test starts them over.
afterEach(() => {
  cleanup()
  localStorage.clear()
  useThemeChoice.setState(useThemeChoice.getInitialState(), true)
  useDeliveryAddress.setState(useDeliveryAddress.getInitialState(), true)
  useVoucherCodes.setState(useVoucherCodes.getInitialState(), true)
})
