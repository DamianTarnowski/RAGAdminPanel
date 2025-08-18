#!/bin/bash

echo "🧠 RAG Admin Panel - Quick Start"
echo "================================"

# Check if Docker is running
if ! docker info >/dev/null 2>&1; then
    echo "❌ Docker is not running. Please start Docker first."
    exit 1
fi

# Start infrastructure
echo "🐳 Starting infrastructure (PostgreSQL, Neo4j, Ollama)..."
docker-compose up -d

# Wait for services to be ready
echo "⏳ Waiting for services to start..."
sleep 10

# Check if PostgreSQL is ready
echo "🔍 Checking PostgreSQL..."
until docker exec ragdb_postgres pg_isready -U postgres >/dev/null 2>&1; do
    echo "   Waiting for PostgreSQL..."
    sleep 2
done
echo "✅ PostgreSQL ready"

# Check if Neo4j is ready
echo "🔍 Checking Neo4j..."
until docker exec ragdb_neo4j cypher-shell -u neo4j -p password "RETURN 1" >/dev/null 2>&1; do
    echo "   Waiting for Neo4j..."
    sleep 2
done
echo "✅ Neo4j ready"

# Install Ollama models (in background)
echo "📥 Installing Ollama models (this may take a few minutes)..."
docker exec ragdb_ollama ollama pull all-minilm &
docker exec ragdb_ollama ollama pull nomic-embed-text &

# Build and run the application
echo "🔨 Building .NET application..."
cd src/RAGAdminPanel
dotnet restore
if [ $? -ne 0 ]; then
    echo "❌ Failed to restore packages"
    exit 1
fi

echo "🚀 Starting RAG Admin Panel..."
echo ""
echo "🌐 Application will be available at:"
echo "   https://localhost:7001"
echo ""
echo "📊 Services:"
echo "   PostgreSQL: localhost:5432 (postgres/postgres)"
echo "   Neo4j:      localhost:7474 (neo4j/password)"
echo "   Ollama:     localhost:11434"
echo ""
echo "Press Ctrl+C to stop the application"
echo ""

dotnet run