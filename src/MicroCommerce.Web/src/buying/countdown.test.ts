import { describe, expect, it } from 'vitest'
import { timeLeft } from './countdown'

describe('timeLeft', () => {
  const now = Date.parse('2026-12-27T09:00:00Z')

  it('counts down in minutes and seconds', () => {
    expect(timeLeft('2026-12-27T09:14:05Z', now)).toBe('14:05')
    expect(timeLeft('2026-12-27T09:00:00.200Z', now)).toBe('0:01')
    expect(timeLeft('2026-12-28T11:14:05Z', now)).toBe('26:14:05')
  })

  it('is null once the time has passed', () => {
    expect(timeLeft('2026-12-27T09:00:00Z', now)).toBeNull()
    expect(timeLeft('2026-12-27T08:59:00Z', now)).toBeNull()
  })
})
