import type { ReactNode } from 'react'
import { Field as FieldBox, FieldError } from '@/components/ui/field'
import { ApiError } from '../api'

/** A labelled input with the API's validation messages for `field` underneath. */
export function Field({ label, field, errors, children }: { label: string; field: string; errors: Record<string, string[]>; children: ReactNode }) {
  const messages = errors[field] ?? []
  return (
    <FieldBox data-invalid={messages.length > 0} className="data-[invalid=true]:[&_:is(input,select,textarea)]:border-destructive">
      <label className="flex flex-col gap-2 text-sm font-medium *:font-normal">
        <span className="font-medium!">{label}</span>
        {children}
      </label>
      <FieldMessages messages={messages} />
    </FieldBox>
  )
}

export function FieldMessages({ messages }: { messages: string[] | undefined }) {
  return messages?.map((m) => <FieldError key={m}>{m}</FieldError>)
}

/** The message to show for a failed call: the ProblemDetails title, or a generic fallback. */
export function errorMessage(error: unknown): string {
  if (error instanceof ApiError) return error.message
  return error instanceof Error ? error.message : String(error)
}

/** Per-field errors from a 400, or none. */
export function fieldErrors(error: unknown): Record<string, string[]> {
  return error instanceof ApiError && error.status === 400 ? error.errors : {}
}
