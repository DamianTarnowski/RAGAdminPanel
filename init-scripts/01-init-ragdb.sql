-- Inicjalizacja bazy danych RAG z pgvector
CREATE EXTENSION IF NOT EXISTS vector;
CREATE EXTENSION IF NOT EXISTS "uuid-ossp";

-- Tabela dla dokumentów
CREATE TABLE IF NOT EXISTS documents (
    id UUID DEFAULT uuid_generate_v4() PRIMARY KEY,
    title VARCHAR(500) NOT NULL,
    content TEXT NOT NULL,
    source_path VARCHAR(1000),
    file_type VARCHAR(50),
    metadata JSONB,
    created_at TIMESTAMP WITH TIME ZONE DEFAULT NOW(),
    updated_at TIMESTAMP WITH TIME ZONE DEFAULT NOW()
);

-- Tabela dla embeddingów dokumentów
CREATE TABLE IF NOT EXISTS document_embeddings (
    id UUID DEFAULT uuid_generate_v4() PRIMARY KEY,
    document_id UUID REFERENCES documents(id) ON DELETE CASCADE,
    chunk_index INTEGER NOT NULL,
    content TEXT NOT NULL,
    embedding VECTOR(1536), -- ujednolicony wymiar przechowywania
    embedding_dimension INTEGER NOT NULL DEFAULT 1536,
    embedding_model VARCHAR(100) NOT NULL DEFAULT 'all-MiniLM-L6-v2',
    created_at TIMESTAMP WITH TIME ZONE DEFAULT NOW()
);

-- Indeksy dla wydajności
CREATE INDEX IF NOT EXISTS idx_document_embeddings_document_id ON document_embeddings(document_id);
CREATE INDEX IF NOT EXISTS idx_document_embeddings_model ON document_embeddings(embedding_model);
CREATE INDEX IF NOT EXISTS idx_document_embeddings_dimension ON document_embeddings(embedding_dimension);

-- Indeks HNSW dla wyszukiwania podobieństwa wektorowego
CREATE INDEX IF NOT EXISTS idx_document_embeddings_vector 
ON document_embeddings USING hnsw (embedding vector_cosine_ops)
WITH (m = 16, ef_construction = 64);

-- Tabela dla metadanych systemu RAG
CREATE TABLE IF NOT EXISTS rag_stats (
    id SERIAL PRIMARY KEY,
    stat_name VARCHAR(100) UNIQUE NOT NULL,
    stat_value JSONB,
    updated_at TIMESTAMP WITH TIME ZONE DEFAULT NOW()
);

-- Wstawienie podstawowych statystyk
INSERT INTO rag_stats (stat_name, stat_value) VALUES 
('documents_count', '0'),
('embeddings_count', '0'),
('last_processing', 'null'),
('embedding_model', '"all-MiniLM-L6-v2"')
ON CONFLICT (stat_name) DO NOTHING;

-- Funkcja do aktualizacji statystyk
CREATE OR REPLACE FUNCTION update_rag_stats()
RETURNS TRIGGER AS $$
BEGIN
    -- Aktualizuj liczbę dokumentów
    UPDATE rag_stats 
    SET stat_value = (SELECT COUNT(*)::text::jsonb FROM documents),
        updated_at = NOW()
    WHERE stat_name = 'documents_count';
    
    -- Aktualizuj liczbę embeddingów
    UPDATE rag_stats 
    SET stat_value = (SELECT COUNT(*)::text::jsonb FROM document_embeddings),
        updated_at = NOW()
    WHERE stat_name = 'embeddings_count';
    
    RETURN NULL;
END;
$$ LANGUAGE plpgsql;

-- Triggery dla automatycznej aktualizacji statystyk
CREATE TRIGGER trigger_update_rag_stats_docs
    AFTER INSERT OR DELETE ON documents
    FOR EACH STATEMENT
    EXECUTE FUNCTION update_rag_stats();

CREATE TRIGGER trigger_update_rag_stats_embeddings
    AFTER INSERT OR DELETE ON document_embeddings
    FOR EACH STATEMENT
    EXECUTE FUNCTION update_rag_stats();

-- Funkcja do wyszukiwania podobnych embeddingów
CREATE OR REPLACE FUNCTION find_similar_embeddings(
    query_embedding VECTOR(384),
    similarity_threshold FLOAT DEFAULT 0.7,
    max_results INTEGER DEFAULT 10
)
RETURNS TABLE (
    document_id UUID,
    chunk_index INTEGER,
    content TEXT,
    similarity FLOAT
) AS $$
BEGIN
    RETURN QUERY
    SELECT 
        de.document_id,
        de.chunk_index,
        de.content,
        1 - (de.embedding <=> query_embedding) AS similarity
    FROM document_embeddings de
    WHERE 1 - (de.embedding <=> query_embedding) >= similarity_threshold
    ORDER BY de.embedding <=> query_embedding
    LIMIT max_results;
END;
$$ LANGUAGE plpgsql;

COMMENT ON DATABASE ragdb_dev IS 'RAG Database with pgvector for semantic search and embeddings storage';