import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen } from '@testing-library/react'
import { ThemeToggle, useApplyTheme } from './theme'

function Page() {
  useApplyTheme()
  return <ThemeToggle />
}

function open(systemDark: boolean) {
  vi.stubGlobal('matchMedia', () => ({ matches: systemDark, addEventListener: () => {}, removeEventListener: () => {} }))
  return render(<Page />)
}
const isDark = () => document.documentElement.classList.contains('dark')

describe('theme', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
    document.head.innerHTML = ''
  })

  it.each([true, false])('follows the system until the visitor chooses (dark: %s)', (systemDark) => {
    open(systemDark)
    expect(isDark()).toBe(systemDark)
  })

  it('colours the bars of the browser as the page', () => {
    document.head.innerHTML = '<meta name="theme-color" content="#ffffff"><meta name="theme-color" content="#0a0a0a">'
    const colours = () => [...document.querySelectorAll<HTMLMetaElement>('meta[name=theme-color]')].map((bar) => bar.content)
    open(false)
    expect(colours()).toEqual(['#ffffff', '#ffffff'])

    fireEvent.click(screen.getByRole('button', { name: 'Use dark theme' }))
    expect(colours()).toEqual(['#0a0a0a', '#0a0a0a'])
  })

  it("remembers the visitor's choice over the system's", () => {
    const { unmount } = open(true)
    fireEvent.click(screen.getByRole('button', { name: 'Use light theme' }))
    expect(isDark()).toBe(false)

    unmount()
    open(true)
    expect(isDark()).toBe(false)
  })
})
