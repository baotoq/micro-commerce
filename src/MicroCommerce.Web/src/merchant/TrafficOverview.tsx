import { useEffect, useState } from 'react'
import { Link } from 'react-router'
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

const number = { textAlign: 'right', fontVariantNumeric: 'tabular-nums' } as const

/** The Traffic Overview: views of the Merchant's Products and what Buyers search for (029). */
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
    <section>
      <h3>Traffic Overview</h3>
      <p>
        <label>
          Period{' '}
          <select value={days} onChange={(e) => setDays(Number(e.target.value))}>
            {PERIODS.map((d) => (
              <option key={d} value={d}>
                Last {d} days
              </option>
            ))}
          </select>
        </label>{' '}
        <button onClick={() => setAttempt((a) => a + 1)} disabled={loading}>
          Refresh
        </button>
      </p>
      {error !== null ? (
        <p role="alert">{errorMessage(error)}</p>
      ) : !traffic ? (
        <p>Loading…</p>
      ) : (
        // The last figures stay while new ones load, so the page doesn't jump.
        <div aria-busy={loading} style={{ opacity: loading ? 0.6 : 1 }}>
          <Figures traffic={traffic} />
        </div>
      )}
    </section>
  )
}

function Figures({ traffic }: { traffic: Traffic }) {
  return (
    <>
      <p>
        <strong style={{ fontSize: '2rem' }}>{traffic.totalViews.toLocaleString('en-US')}</strong> Product views,{' '}
        {formatDay(traffic.from)} to {formatDay(traffic.to)}
        <br />
        {describeChange(traffic.totalViews, traffic.previousTotalViews)}: {traffic.previousTotalViews.toLocaleString('en-US')} in the{' '}
        {traffic.viewsByDay.length} days before
      </p>

      <h4>Views by day</h4>
      <ViewsChart days={traffic.viewsByDay} />
      <details>
        <summary>Show as a table</summary>
        <table>
          <thead>
            <tr>
              <th>Day</th>
              <th style={number}>Views</th>
            </tr>
          </thead>
          <tbody>
            {traffic.viewsByDay.map((d) => (
              <tr key={d.date}>
                <td>{formatDay(d.date)}</td>
                <td style={number}>{d.views.toLocaleString('en-US')}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </details>

      <h4>Most viewed Products</h4>
      {traffic.topProducts.length === 0 ? (
        <p>None of your Products were viewed in this period.</p>
      ) : (
        <table>
          <thead>
            <tr>
              <th>Product</th>
              <th style={number}>Views</th>
            </tr>
          </thead>
          <tbody>
            {traffic.topProducts.map((p) => (
              <tr key={p.productId}>
                <td>
                  <Link to={`/merchant/products/${p.productId}`}>{p.name}</Link>
                </td>
                <td style={number}>{p.views.toLocaleString('en-US')}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      <h4>Popular Search keywords</h4>
      <p>What Buyers searched for across the Marketplace, at least 3 times in this period.</p>
      {traffic.topKeywords.length === 0 ? (
        <p>No popular Search keywords in this period.</p>
      ) : (
        <table>
          <thead>
            <tr>
              <th>Search keyword</th>
              <th style={number}>Searches</th>
              <th style={number}>Views of your Products</th>
            </tr>
          </thead>
          <tbody>
            {traffic.topKeywords.map((k) => (
              <tr key={k.keyword}>
                <td>{k.keyword}</td>
                <td style={number}>{k.searches.toLocaleString('en-US')}</td>
                <td style={number}>{k.viewsOfYourProducts.toLocaleString('en-US')}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  )
}
