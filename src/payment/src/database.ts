import { fileURLToPath } from 'node:url'
import type { FastifyBaseLogger } from 'fastify'
import { runner } from 'node-pg-migrate'
import pg from 'pg'

export type Database = pg.Pool
export type Transaction = pg.PoolClient

// Amounts and counts. All of them are small enough for a number (see maxAmount).
pg.types.setTypeParser(pg.types.builtins.INT8, Number)

export function connect(url: string, log: FastifyBaseLogger): Database {
  const pool = new pg.Pool({ connectionString: url })
  // An idle connection that breaks is replaced. Without a listener it would end the process.
  pool.on('error', (error) => log.warn({ err: error }, 'A database connection broke'))
  return pool
}

/** Brings the tables up to date. Copies that start together take turns. */
export async function migrate(url: string, log: FastifyBaseLogger): Promise<void> {
  await runner({
    databaseUrl: url,
    dir: fileURLToPath(new URL('../migrations', import.meta.url)),
    direction: 'up',
    migrationsTable: 'migrations',
    advisoryLockMode: 'wait',
    logger: {
      debug: (message) => log.debug(message),
      info: (message) => log.info(message),
      warn: (message) => log.warn(message),
      error: (message) => log.error(message),
    },
  })
}

/** All of `work` is saved, or none of it. */
export async function transact<T>(db: Database, work: (tx: Transaction) => Promise<T>): Promise<T> {
  const tx = await db.connect()
  try {
    await tx.query('BEGIN')
    const result = await work(tx)
    await tx.query('COMMIT')
    tx.release()
    return result
  } catch (error) {
    // A connection that can't even roll back is thrown away.
    await tx.query('ROLLBACK').then(
      () => tx.release(),
      (error_: Error) => tx.release(error_),
    )
    throw error
  }
}
