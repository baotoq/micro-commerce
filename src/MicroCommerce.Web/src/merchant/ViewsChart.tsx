import { useState } from 'react'
import { axisMax } from '../lib/traffic'

export type DayViews = { date: string; views: number }

const WIDTH = 720
const HEIGHT = 220
const PLOT = { left: 44, right: 8, top: 12, bottom: 24 }

const INK = '#191919'
const SECONDARY_INK = '#666666'
const GRID = '#e7e7e7'
const BAR = '#257de0'
const BAR_HOVER = '#1a5fae'

/** 2026-12-26 as 26 Dec. The date is already a Vietnam calendar day, so it is read as UTC and never shifted. */
export function formatDay(date: string): string {
  return new Date(`${date}T00:00:00Z`).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', timeZone: 'UTC' })
}

const plural = (views: number) => `${views.toLocaleString('en-US')} ${views === 1 ? 'view' : 'views'}`

/** Product views by day: one bar per day, with the value on hover and keyboard focus. */
export function ViewsChart({ days }: { days: DayViews[] }) {
  const [active, setActive] = useState<number | null>(null)

  const max = axisMax(Math.max(0, ...days.map((d) => d.views)))
  const plotWidth = WIDTH - PLOT.left - PLOT.right
  const plotHeight = HEIGHT - PLOT.top - PLOT.bottom
  const baseline = PLOT.top + plotHeight
  const band = plotWidth / days.length
  const barWidth = Math.min(24, Math.max(1, band - 2))
  const labelEvery = Math.ceil(days.length / 7)
  const activeDay = active === null ? undefined : days[active]

  return (
    <div style={{ position: 'relative', maxWidth: WIDTH }}>
      <svg viewBox={`0 0 ${WIDTH} ${HEIGHT}`} width="100%" role="group" aria-label="Product views by day" style={{ display: 'block', font: '12px system-ui, sans-serif' }}>
        {[0, max / 2, max].map((tick) => {
          const y = baseline - (tick / max) * plotHeight
          return (
            <g key={tick} aria-hidden>
              <line x1={PLOT.left} x2={WIDTH - PLOT.right} y1={y} y2={y} stroke={GRID} />
              <text x={PLOT.left - 8} y={y + 4} textAnchor="end" fill={SECONDARY_INK}>
                {tick >= 10_000 ? `${tick / 1000}K` : tick.toLocaleString('en-US')}
              </text>
            </g>
          )
        })}
        {days.map((day, i) => {
          const x = PLOT.left + i * band + (band - barWidth) / 2
          const height = (day.views / max) * plotHeight
          const r = Math.min(4, barWidth / 2, height)
          const top = baseline - height
          return (
            <g key={day.date}>
              {day.views > 0 && (
                <path
                  d={`M${x},${baseline}V${top + r}q0,${-r} ${r},${-r}h${barWidth - 2 * r}q${r},0 ${r},${r}V${baseline}Z`}
                  fill={i === active ? BAR_HOVER : BAR}
                />
              )}
              {/* The whole band is the target, so a short bar is as easy to reach as a tall one. */}
              <rect
                x={PLOT.left + i * band}
                y={PLOT.top}
                width={band}
                height={plotHeight}
                fill="transparent"
                tabIndex={0}
                role="img"
                aria-label={`${formatDay(day.date)}: ${plural(day.views)}`}
                onPointerEnter={() => setActive(i)}
                onPointerLeave={() => setActive(null)}
                onFocus={() => setActive(i)}
                onBlur={() => setActive(null)}
              />
              {/* Counted back from today, so today is always labelled. */}
              {(days.length - 1 - i) % labelEvery === 0 && (
                <text x={PLOT.left + (i + 0.5) * band} y={HEIGHT - 6} textAnchor={i === days.length - 1 && band < 40 ? 'end' : 'middle'} fill={SECONDARY_INK} aria-hidden>
                  {formatDay(day.date)}
                </text>
              )}
            </g>
          )
        })}
      </svg>
      {activeDay && active !== null && (
        <div
          aria-hidden
          style={{
            position: 'absolute',
            top: 0,
            left: `${((PLOT.left + (active + 0.5) * band) / WIDTH) * 100}%`,
            transform: `translateX(${active < days.length / 2 ? '12px' : 'calc(-100% - 12px)'})`,
            pointerEvents: 'none',
            whiteSpace: 'nowrap',
            padding: '0.25rem 0.5rem',
            background: '#fff',
            border: `1px solid ${GRID}`,
            borderRadius: 4,
            boxShadow: '0 2px 6px rgb(0 0 0 / 12%)',
            color: SECONDARY_INK,
          }}
        >
          <strong style={{ color: INK }}>{plural(activeDay.views)}</strong> · {formatDay(activeDay.date)}
        </div>
      )}
    </div>
  )
}
