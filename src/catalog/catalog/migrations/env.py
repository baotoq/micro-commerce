from alembic import context
from sqlalchemy import create_engine, text

from catalog.database import metadata

engine = create_engine(context.config.attributes["url"])
with engine.connect() as connection:
    context.configure(connection=connection, target_metadata=metadata)
    with context.begin_transaction():
        # Two copies of the service that start together take turns.
        connection.execute(text("SELECT pg_advisory_xact_lock(hashtext('catalog-migrations'))"))
        context.run_migrations()
engine.dispose()
