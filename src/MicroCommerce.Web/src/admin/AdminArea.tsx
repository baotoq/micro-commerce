import { ShieldIcon } from 'lucide-react'
import { Route, Routes } from 'react-router'
import { AreaNav, EmptyState, Loading } from '@/components/page'
import { useSession } from '../session'
import { AdminOrders } from './AdminOrders'
import { CategoryTree } from './CategoryTree'
import { ProductForm } from './ProductForm'
import { ProductList } from './ProductList'
import { RefundList } from './RefundList'

/** Where Admins run the shop: Products, Orders, Categories and Refunds. */
export function AdminArea() {
  const { token, me } = useSession()

  if (!token) return <EmptyState icon={<ShieldIcon />}>Sign in as an Admin.</EmptyState>
  if (!me) return <Loading />
  if (!me.isAdmin) return <EmptyState icon={<ShieldIcon />}>Only Admins can use this area.</EmptyState>

  return (
    <section className="flex flex-col gap-6">
      <h2 className="text-2xl font-semibold tracking-tight">Admin</h2>
      <AreaNav
        links={[
          { to: '/admin', label: 'Products', end: true },
          { to: '/admin/orders', label: 'Orders' },
          { to: '/admin/categories', label: 'Categories' },
          { to: '/admin/refunds', label: 'Refunds' },
        ]}
      />
      <Routes>
        <Route index element={<ProductList />} />
        <Route path="products/new" element={<ProductForm />} />
        <Route path="products/:id" element={<ProductForm key="edit" />} />
        <Route path="orders" element={<AdminOrders />} />
        <Route path="categories" element={<CategoryTree />} />
        <Route path="refunds" element={<RefundList />} />
      </Routes>
    </section>
  )
}
