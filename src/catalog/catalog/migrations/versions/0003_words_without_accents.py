"""words without accents"""

from alembic import op

revision = "0003"
down_revision = "0002"
branch_labels = None
depends_on = None


def upgrade() -> None:
    # It comes with PostgreSQL. Unlike pgvector, the owner of the database may add it.
    op.execute("CREATE EXTENSION IF NOT EXISTS unaccent")
    # It keeps every word. English would drop "but" and "am", which are "bút" and "ấm" here.
    op.execute("CREATE TEXT SEARCH CONFIGURATION unaccented (COPY = simple)")
    op.execute(
        """
        ALTER TEXT SEARCH CONFIGURATION unaccented
        ALTER MAPPING FOR word, hword, hword_part, numword, numhword, hword_numpart WITH unaccent, simple
        """
    )
    op.execute(
        """
        ALTER TABLE products ALTER COLUMN search SET EXPRESSION AS (
            setweight(to_tsvector('english', normalize(name)), 'A') ||
            setweight(to_tsvector('unaccented', normalize(name)), 'A') ||
            setweight(to_tsvector('english', normalize(coalesce(description, ''))), 'B') ||
            setweight(to_tsvector('unaccented', normalize(coalesce(description, ''))), 'B')
        )
        """
    )


def downgrade() -> None:
    op.execute(
        """
        ALTER TABLE products ALTER COLUMN search SET EXPRESSION AS (
            setweight(to_tsvector('english', name), 'A') ||
            setweight(to_tsvector('english', coalesce(description, '')), 'B')
        )
        """
    )
    op.execute("DROP TEXT SEARCH CONFIGURATION unaccented")
    op.execute("DROP EXTENSION unaccent")
