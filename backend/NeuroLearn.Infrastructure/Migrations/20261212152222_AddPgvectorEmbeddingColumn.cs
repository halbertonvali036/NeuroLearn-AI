using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NeuroLearn.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPgvectorEmbeddingColumn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Deliberately not represented in the EF model (no OnModelCreating entry) - this column only exists on
            // databases where pgvector is actually installable, and EF's model must stay valid for every
            // environment, including ones where this DO block no-ops entirely (e.g. local dev Postgres without
            // the extension). Read/written exclusively via raw SQL at the two call sites that need it.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_available_extensions WHERE name = 'vector') THEN
                        EXECUTE 'CREATE EXTENSION IF NOT EXISTS vector';
                        EXECUTE 'ALTER TABLE "Chunks" ADD COLUMN IF NOT EXISTS "EmbeddingVector" vector(768)';
                        EXECUTE 'CREATE INDEX IF NOT EXISTS ix_chunks_embedding_vector ON "Chunks" USING hnsw ("EmbeddingVector" vector_cosine_ops)';
                    END IF;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_available_extensions WHERE name = 'vector') THEN
                        EXECUTE 'DROP INDEX IF EXISTS ix_chunks_embedding_vector';
                        EXECUTE 'ALTER TABLE "Chunks" DROP COLUMN IF EXISTS "EmbeddingVector"';
                    END IF;
                END $$;
                """);
        }
    }
}
