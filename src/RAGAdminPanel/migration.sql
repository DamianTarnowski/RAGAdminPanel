CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;
CREATE EXTENSION IF NOT EXISTS "uuid-ossp";
CREATE EXTENSION IF NOT EXISTS vector;

CREATE TABLE documents (
    id uuid NOT NULL DEFAULT (uuid_generate_v4()),
    title character varying(500) NOT NULL,
    content text NOT NULL,
    source_path character varying(1000),
    file_type character varying(50),
    metadata jsonb,
    created_at timestamp with time zone NOT NULL DEFAULT (NOW()),
    updated_at timestamp with time zone NOT NULL DEFAULT (NOW()),
    CONSTRAINT "PK_documents" PRIMARY KEY (id)
);

CREATE TABLE document_embeddings (
    id uuid NOT NULL DEFAULT (uuid_generate_v4()),
    document_id uuid NOT NULL,
    chunk_index integer NOT NULL,
    content text NOT NULL,
    embedding vector(1536),
    embedding_dimension integer NOT NULL DEFAULT 1536,
    embedding_model character varying(100) NOT NULL DEFAULT 'all-MiniLM-L6-v2',
    created_at timestamp with time zone NOT NULL DEFAULT (NOW()),
    CONSTRAINT "PK_document_embeddings" PRIMARY KEY (id),
    CONSTRAINT "FK_document_embeddings_documents_document_id" FOREIGN KEY (document_id) REFERENCES documents (id) ON DELETE CASCADE
);

CREATE INDEX idx_document_embeddings_document_id ON document_embeddings (document_id);

CREATE INDEX idx_document_embeddings_model ON document_embeddings (embedding_model);
CREATE INDEX idx_document_embeddings_dimension ON document_embeddings (embedding_dimension);

CREATE INDEX idx_document_embeddings_vector ON document_embeddings USING hnsw (embedding vector_cosine_ops);

CREATE INDEX "IX_documents_created_at" ON documents (created_at);

CREATE INDEX "IX_documents_file_type" ON documents (file_type);

CREATE INDEX "IX_documents_title" ON documents (title);

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20250807200731_InitialCreate', '9.0.0');

COMMIT;

