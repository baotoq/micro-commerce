"""meanings"""

from alembic import op

revision = "0002"
down_revision = "0001"
branch_labels = None
depends_on = None


def upgrade() -> None:
    # Only a superuser may add it. Where Catalog isn't one, it must be there already, and then this does nothing.
    op.execute("CREATE EXTENSION IF NOT EXISTS vector")
    # PLAIN keeps the embedding in the row. Elsewhere, reading it takes several times as long.
    op.execute(
        """
        CREATE TABLE meanings (
            product_id uuid PRIMARY KEY REFERENCES products (id) ON DELETE CASCADE,
            model varchar(200) NOT NULL,
            text_hash varchar(32) NOT NULL,
            embedding halfvec(768) STORAGE PLAIN NOT NULL
        )
        """
    )


def downgrade() -> None:
    op.drop_table("meanings")
