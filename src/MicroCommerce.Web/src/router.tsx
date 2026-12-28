import { SearchXIcon } from 'lucide-react'
import { Route, Routes } from 'react-router'
import { EmptyState } from '@/components/page'
import { AdminArea } from './admin/AdminArea'
import { CartPage } from './buying/CartPage'
import { OrderList, OrderPage } from './buying/Orders'
import { PlaceOrder } from './buying/PlaceOrder'
import { SimulatedProvider } from './buying/SimulatedProvider'
import { NotificationsPage } from './notifications/NotificationsPage'
import { Home } from './shop/Home'
import { ProductPage } from './shop/ProductPage'

/** Every page of the web app. */
export function AppRoutes() {
  return (
    <Routes>
      <Route path="/" element={<Home />} />
      <Route path="/products/:id" element={<ProductPage />} />
      <Route path="/cart" element={<CartPage />} />
      <Route path="/checkout" element={<PlaceOrder />} />
      <Route path="/orders" element={<OrderList />} />
      <Route path="/orders/:id" element={<OrderPage />} />
      <Route path="/simulated-provider/:id" element={<SimulatedProvider />} />
      <Route path="/notifications" element={<NotificationsPage />} />
      <Route path="/admin/*" element={<AdminArea />} />
      <Route path="*" element={<EmptyState icon={<SearchXIcon />}>Page not found.</EmptyState>} />
    </Routes>
  )
}
