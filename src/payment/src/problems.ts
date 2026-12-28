/** A refusal that the caller can act on, sent as problem details (RFC 9457). The web app tells them apart by `type`. */
export class Problem extends Error {
  readonly status: number
  readonly type: string | undefined
  readonly errors: Record<string, string[]> | undefined

  constructor(status: number, title: string, type?: string, errors?: Record<string, string[]>) {
    super(title)
    this.status = status
    this.type = type
    this.errors = errors
  }
}

export const problems = {
  signIn: () => new Problem(401, 'Sign in first.'),
  signInUnsure: () => new Problem(503, "Sign-in can't be checked right now. Try again in a moment.", 'sign-in-unavailable'),
  adminOnly: () => new Problem(403, 'Only an Admin can do this.'),
  notFound: () => new Problem(404, 'Not found.'),
  notSigned: () => new Problem(401, "The signature isn't the provider's."),
  notAConfirmation: () => new Problem(400, "The body isn't a confirmation."),
  paid: () => new Problem(409, 'This Order is already Paid.', 'payment-paid'),
  closed: () => new Problem(409, 'The payment window has closed, so this Order was cancelled.', 'payment-closed'),
  unavailable: () => new Problem(503, "Payment isn't available right now. Try again in a moment.", 'payment-unavailable'),
  decided: () => new Problem(409, 'This payment was already decided.', 'simulated-payment-decided'),
}
