import { render } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { afterEach, expect, it, vi } from 'vitest'
import { AreaNav } from './page'

afterEach(() => vi.restoreAllMocks())

it('scrolls the current tab into view', () => {
  // jsdom has no layout: tabs are 100 wide and the bar shows 200.
  vi.spyOn(HTMLElement.prototype, 'offsetWidth', 'get').mockReturnValue(100)
  vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockReturnValue(200)
  vi.spyOn(HTMLElement.prototype, 'offsetLeft', 'get').mockImplementation(function (this: HTMLElement) {
    return [...this.parentElement!.children].indexOf(this) * 100
  })
  const links = ['/a', '/b', '/c', '/d'].map((to) => ({ to, label: to }))

  const { getByRole } = render(
    <MemoryRouter initialEntries={['/d']}>
      <AreaNav links={links} />
    </MemoryRouter>,
  )

  expect(getByRole('navigation').scrollLeft).toBe(250)
})
