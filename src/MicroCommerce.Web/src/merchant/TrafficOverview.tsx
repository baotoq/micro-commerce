import { useEffect, useState } from 'react'
import { cn } from 'cn'
import { RefreshCwIcon } from 'lucide-react'
import { Link } from 'react-router'
import { ErrorAlert, Loading } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { getJson } from '../api'
import { errorMessage } from '../lib/forms'
import { describeChange } from '../lib/traffic'
import { useSession } from '../session'
import { formatDay, ViewsChart, type DayViews } from './ViewsChart'

type Traffic = {
  from: string
  to: string
  totalViews: number
  previousTotalViews: number
  viewsByDay: DayViews[]
  topProducts: { productId: string; name: string; views: number }[]
  topKeywords: { keyword: string; searches: number; viewsOfYourProducts: number }[]
}

const PERIODS = [7, 30, 90]

const number = 'text-right tabular-nums'

/** The Traffic Overview: views of the Merchant's Products and what Buyers search for (030). */
export function TrafficOverview() {
  const { token } = useSession()
  const [days, setDays] = useState(30)
  const [attempt, setAttempt] = useState(0)
  const [traffic, setTraffic] = useState<Traffic | null>(null)
  const [error, setError] = useState<unknown>(null)
  const [loading, setLoading] = useState(true)

  useEffect(() => {
    if (!token) return
    let cancelled = false
    setLoading(true)
    getJson<Traffic>(`/api/merchant/traffic?days=${days}`, token)
      .then(
        (t) => {
          if (cancelled) return
          setTraffic(t)
          setError(null)
        },
        (e: unknown) => !cancelled && setError(e),
      )
      .finally(() => !cancelled && setLoading(false))
    return () => {
      cancelled = true
    }
  }, [token, days, attempt])

  return (
    <section className="flex flex-col gap-6">
      <header className="flex flex-wrap items-center justify-between gap-3">
        <h3 className="text-lg font-semibold tracking-tight">Traffic Overview</h3>
        <div className="flex items-center gap-2">
          <label className="flex items-center gap-2 text-sm text-muted-foreground">
            Period
            <NativeSelect className="text-foreground" value={days} onChange={(e) => setDays(Number(e.target.value))}>
              {PERIODS.map((d) => (
                <NativeSelectOption key={d} value={d}>
                  Last {d} days
                </NativeSelectOption>
              ))}
            </NativeSelect>
          </label>
          <Button variant="outline" onClick={() => setAttempt((a) => a + 1)} disabled={loading}>
            <RefreshCwIcon className={cn(loading && 'animate-spin')} /> Refresh
          </Button>
        </div>
      </header>
      {error !== null ? (
        <ErrorAlert>{errorMessage(error)}</ErrorAlert>
      ) : !traffic ? (
        <Loading />
      ) : (
        // The last figures stay while new ones load, so the page doesn't jump.
        <div aria-busy={loading} className="flex flex-col gap-6 transition-opacity aria-busy:opacity-60">
          <Figures traffic={traffic} />
        </div>
      )}
    </section>
  )
}

function Figures({ traffic }: { traffic: Traffic }) {
  return (
    <>
      <Card>
        <CardContent className="flex flex-col gap-4">
          <p className="text-muted-foreground">
            <strong className="block text-4xl font-semibold tracking-tight text-foreground tabular-nums">{traffic.totalViews.toLocaleString('en-US')}</strong>
            Product views, {formatDay(traffic.from)} to {formatDay(traffic.to)}
            <br />
            {describeChange(traffic.totalViews, traffic.previousTotalViews)}: {traffic.previousTotalViews.toLocaleString('en-US')} in the{' '}
            {traffic.viewsByDay.length} days before
          </p>
          <h4 className="font-medium">Views by day</h4>
          <ViewsChart days={traffic.viewsByDay} />
          <details>
            <summary className="w-fit cursor-pointer text-muted-foreground hover:text-foreground">Show as a table</summary>
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Day</TableHead>
                  <TableHead className={number}>Views</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {traffic.viewsByDay.map((d) => (
                  <TableRow key={d.date}>
                    <TableCell>{formatDay(d.date)}</TableCell>
                    <TableCell className={number}>{d.views.toLocaleString('en-US')}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </details>
        </CardContent>
      </Card>

      <div className="grid items-start gap-6 lg:grid-cols-2">
        <Card>
          <CardContent className="flex flex-col gap-3">
            <h4 className="font-medium">Most viewed Products</h4>
            {traffic.topProducts.length === 0 ? (
              <p className="text-muted-foreground">None of your Products were viewed in this period.</p>
            ) : (
              <Table>
                <TableHeader>
                  <TableRow>
                    <TableHead>Product</TableHead>
                    <TableHead className={number}>Views</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {traffic.topProducts.map((p) => (
                    <TableRow key={p.productId}>
                      <TableCell>
                        <Link to={`/merchant/products/${p.productId}`} className="font-medium underline-offset-4 hover:underline">
                          {p.name}
                        </Link>
                      </TableCell>
                      <TableCell className={number}>{p.views.toLocaleString('en-US')}</TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            )}
          </CardContent>
        </Card>
        <Card>
          <CardContent className="flex flex-col gap-3">
            <h4 className="font-medium">Popular Search keywords</h4>
            <p className="text-muted-foreground">What Buyers searched for across the Marketplace, at least 3 times in this period.</p>
            {traffic.topKeywords.length === 0 ? (
              <p className="text-muted-foreground">No popular Search keywords in this period.</p>
            ) : (
              <Table>
                <TableHeader>
                  <TableRow>
                    <TableHead>Search keyword</TableHead>
                    <TableHead className={number}>Searches</TableHead>
                    <TableHead className={number}>Views of your Products</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {traffic.topKeywords.map((k) => (
                    <TableRow key={k.keyword}>
                      <TableCell>{k.keyword}</TableCell>
                      <TableCell className={number}>{k.searches.toLocaleString('en-US')}</TableCell>
                      <TableCell className={number}>{k.viewsOfYourProducts.toLocaleString('en-US')}</TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            )}
          </CardContent>
        </Card>
      </div>
    </>
  )
}
