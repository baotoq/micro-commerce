import { call, shop } from './shop.ts'

export interface Email {
  ID: string
  Subject: string
}

/** The emails that Mailpit caught for an address, newest first. */
export async function getEmailsTo(address: string): Promise<Email[]> {
  const query = encodeURIComponent(`to:"${address}"`)
  const found = await call<{ messages: Email[] }>('GET', `${shop.mailpitUrl}/api/v1/search?query=${query}`)
  return found.messages
}

/** The page on which Mailpit shows an email as its reader sees it. */
export function getEmailPage(email: Email): string {
  return `${shop.mailpitUrl}/view/${email.ID}.html`
}
