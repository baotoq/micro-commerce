const formatter = new Intl.NumberFormat('en-US')

/** One price in whole currency units. */
export function formatPrice(amount: number): string {
  return formatter.format(amount)
}
