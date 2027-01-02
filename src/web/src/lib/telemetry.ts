import type { Span } from '@opentelemetry/api'
import { ErrorsInstrumentation } from '@opentelemetry/browser-instrumentation/experimental/errors'
import { FetchInstrumentation } from '@opentelemetry/browser-instrumentation/experimental/fetch'
import { WebVitalsInstrumentation } from '@opentelemetry/browser-instrumentation/experimental/web-vitals'
import { startBrowserSdk } from '@opentelemetry/browser-sdk'

/** Query strings hold what visitors search for and Keycloak's sign-in codes, so none of them leaves the browser. */
export const withoutQuery = (url: string) => url.replace(/[?#].*/s, '')

/** Groups addresses that differ only in their IDs. */
export const template = (path: string) => path.replace(/[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}/gi, '{id}')

/** Where the code failed, without the message: it can quote what someone typed. */
export function frames(stack: string | undefined, message: string) {
  return stack?.replace(message, '…')
}

function nameAfterRoute(span: Span) {
  const { attributes } = span as Span & { attributes: Record<string, unknown> }
  span.updateName(`${attributes['http.request.method']} ${template(new URL(String(attributes['url.full'])).pathname)}`)
}

type LogProcessor = NonNullable<NonNullable<Parameters<typeof startBrowserSdk>[0]>['logs']>['processors'] extends (infer P)[] | undefined
  ? P
  : never

/** Events carry attributes only, so a list of them would show empty lines. */
const summaries: LogProcessor = {
  onEmit(event) {
    const {
      'exception.message': error,
      'url.path': page,
      'browser.web_vital.name': vital,
      'browser.web_vital.value': value,
      'browser.web_vital.rating': rating,
    } = event.attributes
    if (error) event.setBody(`${String(error)} on ${String(page)}`)
    else if (vital) event.setBody(`${String(vital).toUpperCase()} ${Math.round(Number(value) * 1000) / 1000} (${String(rating)})`)
  },
  forceFlush: () => Promise.resolve(),
  shutdown: () => Promise.resolve(),
}

/**
 * Sends a trace of every API call, joined to the API's own trace, and uncaught errors and Web Vitals as events (035).
 * Only main.tsx loads this, and only where a collector is configured. The API gateway, or the cluster's web server,
 * forwards /otlp to it, so the browser needs no key and no CORS.
 */
export function startTelemetry(collector = `${window.location.origin}/otlp`) {
  const { origin } = window.location
  return startBrowserSdk({
    serviceName: 'web-browser',
    logLevel: 'WARN',
    traces: { exportConfig: { url: `${collector}/v1/traces` } },
    logs: { exportConfig: { url: `${collector}/v1/logs` }, processors: [summaries] },
    instrumentations: [
      new FetchInstrumentation({
        // It stays open for as long as the page does.
        ignoreUrls: [`${origin}/api/notifications/live`],
        sanitizeUrl: withoutQuery,
        requestHook: nameAfterRoute,
      }),
      new ErrorsInstrumentation({
        applyCustomAttributes: (error) => {
          const { name, message, stack } = typeof error === 'string' ? { name: 'Error', message: error, stack: undefined } : error
          return {
            'exception.message': `Uncaught ${name ?? 'Error'}`,
            'exception.stacktrace': frames(stack, message) ?? '',
            'url.path': template(window.location.pathname),
          }
        },
      }),
      new WebVitalsInstrumentation(),
    ],
  })
}
