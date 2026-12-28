import { ROOT_CONTEXT, context, propagation } from '@opentelemetry/api'

/** The W3C headers that say which trace a piece of work belongs to. */
export type Trace = Record<string, string>

/** The current trace, to be stored with work that is done later. */
export function currentTrace(): Trace {
  const trace: Trace = {}
  propagation.inject(context.active(), trace)
  return trace
}

/** Does stored work as part of the trace that caused it, so that one purchase stays one trace. */
export const inTrace = <T>(trace: Trace, work: () => Promise<T>): Promise<T> => context.with(propagation.extract(ROOT_CONTEXT, trace), work)
