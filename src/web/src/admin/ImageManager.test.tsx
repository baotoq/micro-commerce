import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, screen, waitFor } from '@testing-library/react'
import { renderWithQueries } from '../test/render'
import { ImageManager } from './ImageManager'
import type { AdminProduct } from './types'

vi.mock('../session', () => ({ useSession: () => ({ token: 'token-1' }) }))

const product: AdminProduct = {
  id: 'p1',
  name: 'Mug',
  description: null,
  categoryId: 'c1',
  status: 'Draft',
  price: 1000,
  imageIds: ['old'],
  createdAt: '2026-12-28T00:00:00Z',
  version: 1,
}

const file = new File(['pixels'], 'mug.png', { type: 'image/png' })

/** Answers every request, and lists them as "METHOD url". */
function serve(answer: (request: string) => Response) {
  const requests: string[] = []
  const fetch = vi.fn((url: string, init?: RequestInit) => {
    const request = `${init?.method ?? 'GET'} ${url}`
    requests.push(request)
    return Promise.resolve(answer(request))
  })
  vi.stubGlobal('fetch', fetch)
  return { requests, fetch }
}

const problem = (status: number, type: string, title: string) => new Response(JSON.stringify({ type, title, status }), { status })

describe('ImageManager', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('uploads the file to Media and adds its id to the Product', async () => {
    const { requests, fetch } = serve((request) => new Response(JSON.stringify(request === 'POST /api/images' ? { id: 'new' } : product)))
    renderWithQueries(<ImageManager product={product} />)

    fireEvent.change(screen.getByLabelText('Add an image'), { target: { files: [file] } })

    await waitFor(() => expect(requests).toEqual(['POST /api/images', 'POST /api/catalog/admin/products/p1/images']))
    expect(fetch.mock.calls[0]![1]!.body).toBe(file)
    expect(fetch.mock.calls[1]![1]!.body).toBe(JSON.stringify({ imageId: 'new' }))
  })

  it('deletes the file again when the Product refuses it', async () => {
    const { requests } = serve((request) => {
      if (request === 'POST /api/images') return new Response(JSON.stringify({ id: 'new' }))
      return request.startsWith('DELETE') ? new Response(null, { status: 204 }) : problem(409, 'image-limit-reached', 'Conflict')
    })
    renderWithQueries(<ImageManager product={product} />)

    fireEvent.change(screen.getByLabelText('Add an image'), { target: { files: [file] } })

    expect((await screen.findByRole('alert')).textContent).toContain('A Product can have at most 9 images.')
    expect(requests.at(-1)).toBe('DELETE /api/images/new')
  })

  it("shows Media's reason for refusing a file", async () => {
    serve(() => problem(422, 'image-too-many-pixels', 'An image must have at most 25 megapixels.'))
    renderWithQueries(<ImageManager product={product} />)

    fireEvent.change(screen.getByLabelText('Add an image'), { target: { files: [file] } })

    expect((await screen.findByRole('alert')).textContent).toContain('An image must have at most 25 megapixels.')
  })

  it('takes an image off the Product before it deletes the file, whatever becomes of the file', async () => {
    const { requests } = serve((request) =>
      request.includes('/api/images/') ? problem(503, '', 'Down') : new Response(JSON.stringify(product)),
    )
    renderWithQueries(<ImageManager product={product} />)

    fireEvent.click(screen.getByRole('button', { name: 'Delete' }))

    await waitFor(() => expect(requests).toEqual(['DELETE /api/catalog/admin/products/p1/images/old?version=1', 'DELETE /api/images/old']))
    expect(screen.queryByRole('alert')).toBeNull()
  })
})
