import { expect, it } from 'vitest'
import { formatPrice } from './price'

it('groups thousands', () => expect(formatPrice(1_200_000)).toBe('1,200,000'))
