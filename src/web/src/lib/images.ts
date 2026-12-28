import { sendFile, sendJson } from '../api'

/** The widths in which Media keeps every image. */
export const imageWidths = [320, 800, 1600] as const

export function imageUrl(id: string, width: (typeof imageWidths)[number]): string {
  return `/api/images/${id}/${width}`
}

/** Puts a file into Media, which names it. */
export async function uploadImage(file: File, token: string | undefined): Promise<string> {
  const { id } = await sendFile<{ id: string }>('/api/images', file, token)
  return id
}

/** Deletes a file that no Product uses any more. If that fails, the file stays behind and does no harm. */
export async function discardImage(id: string, token: string | undefined): Promise<void> {
  await sendJson(`/api/images/${id}`, { token, method: 'DELETE' }).catch(() => undefined)
}
