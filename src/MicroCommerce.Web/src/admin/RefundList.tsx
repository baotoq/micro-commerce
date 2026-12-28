import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { UndoIcon } from 'lucide-react'
import { EmptyState, ErrorAlert, Loading, Pager } from '@/components/page'
import { Badge } from '@/components/ui/badge'
import { Card } from '@/components/ui/card'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { refundCauses } from '../buying/Payment'
import { errorMessage } from '../lib/forms'
import { formatPrice } from '../lib/price'
import { useSession } from '../session'
import { adminRefundsQuery } from './queries'

/** Money the shop received but couldn't keep, and why. A wrong amount is what an Admin has to look into. */
export function RefundList() {
  const { token } = useSession()
  const [page, setPage] = useState(1)
  const { data: result, error } = useQuery(adminRefundsQuery(page, token))

  if (!result) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />
  if (result.totalCount === 0) return <EmptyState icon={<UndoIcon />}>No Refunds yet.</EmptyState>

  return (
    <div className="flex flex-col gap-6">
      <Card className="py-2">
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Requested</TableHead>
              <TableHead>Order</TableHead>
              <TableHead>Cause</TableHead>
              <TableHead className="text-right">Refund</TableHead>
              <TableHead className="text-right">Order total</TableHead>
              <TableHead>State</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {result.items.map((r) => (
              <TableRow key={r.id}>
                <TableCell>{new Date(r.requestedAt).toLocaleString()}</TableCell>
                <TableCell className="font-mono text-xs">{r.orderId}</TableCell>
                <TableCell className="whitespace-normal">{refundCauses[r.cause]}</TableCell>
                <TableCell className="text-right tabular-nums">{formatPrice(r.amount)}</TableCell>
                <TableCell className="text-right tabular-nums">{formatPrice(r.orderTotal)}</TableCell>
                <TableCell>
                  <Badge variant={r.completedAt ? 'secondary' : 'default'}>{r.completedAt ? 'Complete' : 'In progress'}</Badge>
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </Card>
      <Pager page={page} result={result} onChange={setPage} />
    </div>
  )
}
