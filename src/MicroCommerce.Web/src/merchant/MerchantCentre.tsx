import { ExternalLinkIcon, StoreIcon } from 'lucide-react'
import { Navigate, Route, Routes } from 'react-router'
import { ButtonLink } from '@/components/button-link'
import { AreaNav, EmptyState, Loading } from '@/components/page'
import { useSession } from '../session'
import { FlashSales } from './FlashSales'
import { ProductForm } from './ProductForm'
import { ProductList } from './ProductList'
import { ShopProfile } from './ShopProfile'
import { TrafficOverview } from './TrafficOverview'
import { Vouchers } from './Vouchers'

/** The Merchant Centre: the signed-in Account's own Shop, Products and traffic. */
export function MerchantCentre() {
  const { token, me } = useSession()

  if (!token) return <EmptyState icon={<StoreIcon />}>Sign in to use the Merchant Centre.</EmptyState>
  if (!me) return <Loading />
  if (!me.merchant) return <Navigate to="/open-shop" replace />

  return (
    <section className="flex flex-col gap-6">
      <header className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="text-2xl font-semibold tracking-tight">Merchant Centre: {me.merchant.shopName}</h2>
        <ButtonLink variant="outline" to={`/shops/${me.merchant.merchantId}`}>
          View Shop page <ExternalLinkIcon />
        </ButtonLink>
      </header>
      <AreaNav
        links={[
          { to: '/merchant', label: 'Products', end: true },
          { to: '/merchant/flash-sales', label: 'Flash Sales' },
          { to: '/merchant/vouchers', label: 'Vouchers' },
          { to: '/merchant/traffic', label: 'Traffic' },
          { to: '/merchant/shop', label: 'Shop profile' },
        ]}
      />
      <Routes>
        <Route index element={<ProductList />} />
        <Route path="products/new" element={<ProductForm />} />
        <Route path="products/:id" element={<ProductForm key="edit" />} />
        <Route path="flash-sales" element={<FlashSales />} />
        <Route path="vouchers" element={<Vouchers />} />
        <Route path="traffic" element={<TrafficOverview />} />
        <Route path="shop" element={<ShopProfile />} />
      </Routes>
    </section>
  )
}
