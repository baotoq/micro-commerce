import { SearchXIcon } from 'lucide-react'
import { Route, Routes } from 'react-router'
import { EmptyState } from '@/components/page'
import { CartPage } from './buying/CartPage'
import { CheckoutList, CheckoutPage } from './buying/Checkouts'
import { PlaceCheckout } from './buying/PlaceCheckout'
import { SimulatedProvider } from './buying/SimulatedProvider'
import { Home } from './marketplace/Home'
import { ProductPage } from './marketplace/ProductPage'
import { ShopPage } from './marketplace/ShopPage'
import { OpenShop } from './merchant/OpenShop'
import { MerchantCentre } from './merchant/MerchantCentre'
import { NotificationsPage } from './notifications/NotificationsPage'
import { OpsArea } from './ops/OpsArea'

/** Every page of the web app (research R10). */
export function AppRoutes() {
  return (
    <Routes>
      <Route path="/" element={<Home />} />
      <Route path="/products/:id" element={<ProductPage />} />
      <Route path="/shops/:id" element={<ShopPage />} />
      <Route path="/cart" element={<CartPage />} />
      <Route path="/checkout" element={<PlaceCheckout />} />
      <Route path="/checkouts" element={<CheckoutList />} />
      <Route path="/checkouts/:id" element={<CheckoutPage />} />
      <Route path="/simulated-provider/:id" element={<SimulatedProvider />} />
      <Route path="/notifications" element={<NotificationsPage />} />
      <Route path="/open-shop" element={<OpenShop />} />
      <Route path="/merchant/*" element={<MerchantCentre />} />
      <Route path="/ops/*" element={<OpsArea />} />
      <Route path="*" element={<EmptyState icon={<SearchXIcon />}>Page not found.</EmptyState>} />
    </Routes>
  )
}
