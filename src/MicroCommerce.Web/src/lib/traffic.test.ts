import { afterEach, describe, expect, it, vi } from 'vitest'
import { axisMax, describeChange, recordProductView } from './traffic'

describe('describeChange', () => {
  it.each([
    [150, 100, '+50%'],
    [50, 100, '−50%'],
    [100, 100, 'No change'],
    [5, 0, 'New'],
    [0, 0, 'No change'],
  ])('%i views after %i is %s', (current, previous, expected) => {
    expect(describeChange(current, previous)).toBe(expected)
  })
})

describe('axisMax', () => {
  it.each([
    [0, 4],
    [4, 4],
    [5, 6],
    [9, 10],
    [11, 12],
    [110, 120],
    [83, 100],
    [1201, 1600],
  ])('%i fits under %i', (value, expected) => {
    expect(axisMax(value)).toBe(expected)
  })
})

describe('recordProductView', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('swallows a failure, so the page never shows it', async () => {
    vi.stubGlobal('fetch', vi.fn(() => Promise.reject(new TypeError('Failed to fetch'))))
    recordProductView('p1', 'mug', undefined)
    await Promise.resolve()
    expect(fetch).toHaveBeenCalledWith('/api/marketplace/products/p1/views', expect.objectContaining({ body: '{"searchQuery":"mug"}' }))
  })
})
