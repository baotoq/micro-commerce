import { ShieldIcon } from 'lucide-react'
import { Route, Routes } from 'react-router'
import { AreaNav, EmptyState, Loading } from '@/components/page'
import { useSession } from '../session'
import { CategoryTree } from './CategoryTree'
import { ProductModeration } from './ProductModeration'
import { RefundList } from './RefundList'

/** The Platform Operator area: Categories, Product moderation and Refunds. */
export function OpsArea() {
  const { token, me } = useSession()

  if (!token) return <EmptyState icon={<ShieldIcon />}>Sign in as a Platform Operator.</EmptyState>
  if (!me) return <Loading />
  if (!me.isPlatformOperator) return <EmptyState icon={<ShieldIcon />}>Only Platform Operators can use this area.</EmptyState>

  return (
    <section className="flex flex-col gap-6">
      <h2 className="text-2xl font-semibold tracking-tight">Platform operations</h2>
      <AreaNav
        links={[
          { to: '/ops', label: 'Categories', end: true },
          { to: '/ops/products', label: 'Products' },
          { to: '/ops/refunds', label: 'Refunds' },
        ]}
      />
      <Routes>
        <Route index element={<CategoryTree />} />
        <Route path="products" element={<ProductModeration />} />
        <Route path="refunds" element={<RefundList />} />
      </Routes>
    </section>
  )
}
