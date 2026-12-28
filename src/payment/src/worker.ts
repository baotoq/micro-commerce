import { setTimeout as sleep } from 'node:timers/promises'
import type { FastifyBaseLogger } from 'fastify'

const idle = 1_000
const longestPause = 30_000

/**
 * Works through a queue that is a database table, so what waits survives a restart. `step` does one piece of work and says
 * whether there was any. The table is read again when `wake` is called, and every second for what other copies of this
 * service, or an earlier run, left there.
 */
export class Worker {
  readonly #stopping = new AbortController()
  readonly #name: string
  readonly #log: FastifyBaseLogger
  readonly #step: () => Promise<boolean>
  #nap = new AbortController()
  #done: Promise<void> = Promise.resolve()

  constructor(name: string, log: FastifyBaseLogger, step: () => Promise<boolean>) {
    this.#name = name
    this.#log = log
    this.#step = step
  }

  start(): void {
    this.#done = this.#run()
  }

  /** There is something to do now. */
  wake(): void {
    this.#nap.abort()
  }

  /** Finishes what it is doing. */
  async stop(): Promise<void> {
    this.#stopping.abort()
    this.wake()
    await this.#done
  }

  async #run(): Promise<void> {
    let failures = 0
    while (!this.#stopping.signal.aborted) {
      // Renewed before the step, so that a call to wake during it isn't lost.
      if (this.#nap.signal.aborted) this.#nap = new AbortController()
      try {
        const worked = await this.#step()
        failures = 0
        if (!worked) await this.#rest(this.#nap.signal, idle)
      } catch (error) {
        failures++
        this.#log.error({ err: error, failures }, `${this.#name} failed and is tried again`)
        // Being woken doesn't cut this short: what failed would only fail more often.
        await this.#rest(this.#stopping.signal, Math.min(idle * 2 ** (failures - 1), longestPause))
      }
    }
  }

  async #rest(signal: AbortSignal, time: number): Promise<void> {
    if (this.#stopping.signal.aborted) return
    await sleep(time, undefined, { signal }).catch(() => undefined)
  }
}
