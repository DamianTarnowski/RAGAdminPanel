# 🐳 Docker Deployment Guide

## 🎯 Overview

This guide covers containerized deployment of the RAG system using Docker and Docker Compose. The system is designed for easy deployment across different environments with production-ready configurations.

## 📦 Container Architecture

```mermaid
graph TB
    subgraph "🌐 Load Balancer"
        LB[nginx/traefik]
    end
    
    subgraph "🚀 Application Tier"
        APP1[RAG App Instance 1]
        APP2[RAG App Instance 2]
        APP3[RAG App Instance N]
    end
    
    subgraph "💾 Data Tier"
        PG[(PostgreSQL + pgvector)]
        REDIS[(Redis Cache)]
        FILES[File Storage]
    end
    
    subgraph "🌐 External Services"
        OPENAI[OpenAI API]
        AZURE[Azure OpenAI]
    end
    
    LB --> APP1
    LB --> APP2
    LB --> APP3
    
    APP1 --> PG
    APP1 --> REDIS
    APP1 --> FILES
    APP2 --> PG
    APP2 --> REDIS
    APP2 --> FILES
    APP3 --> PG
    APP3 --> REDIS
    APP3 --> FILES
    
    APP1 --> OPENAI
    APP1 --> AZURE
```

## 🏗️ Docker Files

### Application Dockerfile

`Dockerfile`:
```dockerfile
# Build stage
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

# Copy solution and project files
COPY ["RAGAdminPanel.sln", "."]
COPY ["src/RAGAdminPanel/RAGAdminPanel.csproj", "src/RAGAdminPanel/"]

# Restore dependencies
RUN dotnet restore "src/RAGAdminPanel/RAGAdminPanel.csproj"

# Copy source code
COPY . .

# Build application
WORKDIR "/src/src/RAGAdminPanel"
RUN dotnet build "RAGAdminPanel.csproj" -c Release -o /app/build

# Publish stage
FROM build AS publish
RUN dotnet publish "RAGAdminPanel.csproj" -c Release -o /app/publish /p:UseAppHost=false

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app

# Install required packages for document processing
RUN apt-get update && apt-get install -y \
    libgdiplus \
    libc6-dev \
    fontconfig \
    fonts-dejavu-core \
    && rm -rf /var/lib/apt/lists/*

# Create non-root user
RUN adduser --disabled-password --gecos '' appuser && chown -R appuser /app
USER appuser

# Copy published application
COPY --from=publish /app/publish .

# Create directories for uploads and logs
RUN mkdir -p /app/uploads /app/logs

# Expose ports
EXPOSE 8080
EXPOSE 8081

# Health check
HEALTHCHECK --interval=30s --timeout=3s --start-period=60s --retries=3 \
    CMD curl -f http://localhost:8080/health || exit 1

# Set entry point
ENTRYPOINT ["dotnet", "RAGAdminPanel.dll"]
```

### Multi-stage Development Dockerfile

`Dockerfile.dev`:
```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS development
WORKDIR /src

# Install development tools
RUN dotnet tool install --global dotnet-ef
RUN dotnet tool install --global dotnet-watch
ENV PATH="${PATH}:/root/.dotnet/tools"

# Copy project files
COPY ["src/RAGAdminPanel/RAGAdminPanel.csproj", "src/RAGAdminPanel/"]
RUN dotnet restore "src/RAGAdminPanel/RAGAdminPanel.csproj"

# Copy source code
COPY . .

WORKDIR "/src/src/RAGAdminPanel"

# Development server with hot reload
EXPOSE 8080
EXPOSE 8081
CMD ["dotnet", "watch", "run", "--urls", "http://0.0.0.0:8080"]
```

## 🐳 Docker Compose Configurations

### Development Environment

`docker-compose.yml`:
```yaml
version: '3.8'

services:
  # PostgreSQL with pgvector
  postgres:
    image: pgvector/pgvector:pg16
    container_name: rag-postgres
    environment:
      POSTGRES_DB: ragdb
      POSTGRES_USER: postgres
      POSTGRES_PASSWORD: postgres
      POSTGRES_INITDB_ARGS: "--encoding=UTF-8"
    volumes:
      - postgres_data:/var/lib/postgresql/data
      - ./init-scripts:/docker-entrypoint-initdb.d
    ports:
      - "5432:5432"
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U postgres -d ragdb"]
      interval: 10s
      timeout: 5s
      retries: 5
    networks:
      - rag-network

  # Redis Cache (Optional)
  redis:
    image: redis:7-alpine
    container_name: rag-redis
    ports:
      - "6379:6379"
    volumes:
      - redis_data:/data
    command: redis-server --appendonly yes
    healthcheck:
      test: ["CMD", "redis-cli", "ping"]
      interval: 10s
      timeout: 3s
      retries: 5
    networks:
      - rag-network

  # RAG Application
  ragapp:
    build:
      context: .
      dockerfile: Dockerfile.dev
    container_name: rag-app
    environment:
      - ASPNETCORE_ENVIRONMENT=Development
      - ASPNETCORE_URLS=http://+:8080
      - RAGConfiguration__PostgreSQL__ConnectionString=Host=postgres;Database=ragdb;Username=postgres;Password=postgres
      - RAGConfiguration__EmbeddingProvider=Local
    ports:
      - "8080:8080"
    volumes:
      - .:/src
      - uploads_data:/app/uploads
      - logs_data:/app/logs
    depends_on:
      postgres:
        condition: service_healthy
    networks:
      - rag-network
    restart: unless-stopped

  # pgAdmin (Database Management)
  pgadmin:
    image: dpage/pgadmin4:latest
    container_name: rag-pgadmin
    environment:
      PGADMIN_DEFAULT_EMAIL: admin@rag-system.com
      PGADMIN_DEFAULT_PASSWORD: admin
      PGADMIN_CONFIG_SERVER_MODE: 'False'
    ports:
      - "8082:80"
    volumes:
      - pgadmin_data:/var/lib/pgadmin
    depends_on:
      - postgres
    networks:
      - rag-network

volumes:
  postgres_data:
    driver: local
  redis_data:
    driver: local
  uploads_data:
    driver: local
  logs_data:
    driver: local
  pgadmin_data:
    driver: local

networks:
  rag-network:
    driver: bridge
```

### Production Environment

`docker-compose.prod.yml`:
```yaml
version: '3.8'

services:
  # Nginx Load Balancer
  nginx:
    image: nginx:alpine
    container_name: rag-nginx
    ports:
      - "80:80"
      - "443:443"
    volumes:
      - ./nginx/nginx.conf:/etc/nginx/nginx.conf:ro
      - ./nginx/ssl:/etc/ssl/private:ro
      - uploads_data:/var/www/uploads:ro
    depends_on:
      - ragapp1
      - ragapp2
    networks:
      - rag-network
    restart: unless-stopped

  # PostgreSQL with production settings
  postgres:
    image: pgvector/pgvector:pg16
    container_name: rag-postgres-prod
    environment:
      POSTGRES_DB: ${POSTGRES_DB}
      POSTGRES_USER: ${POSTGRES_USER}
      POSTGRES_PASSWORD: ${POSTGRES_PASSWORD}
      POSTGRES_INITDB_ARGS: "--encoding=UTF-8 --locale=en_US.UTF-8"
    volumes:
      - postgres_data:/var/lib/postgresql/data
      - ./init-scripts:/docker-entrypoint-initdb.d
      - ./postgresql/postgresql.conf:/etc/postgresql/postgresql.conf
    command: postgres -c config_file=/etc/postgresql/postgresql.conf
    ports:
      - "5432:5432"
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U ${POSTGRES_USER} -d ${POSTGRES_DB}"]
      interval: 30s
      timeout: 10s
      retries: 3
    networks:
      - rag-network
    restart: unless-stopped

  # Redis Cluster
  redis:
    image: redis:7-alpine
    container_name: rag-redis-prod
    environment:
      - REDIS_PASSWORD=${REDIS_PASSWORD}
    volumes:
      - redis_data:/data
      - ./redis/redis.conf:/etc/redis/redis.conf
    command: redis-server /etc/redis/redis.conf --requirepass ${REDIS_PASSWORD}
    ports:
      - "6379:6379"
    healthcheck:
      test: ["CMD", "redis-cli", "--no-auth-warning", "-a", "${REDIS_PASSWORD}", "ping"]
      interval: 30s
      timeout: 10s
      retries: 3
    networks:
      - rag-network
    restart: unless-stopped

  # RAG Application Instance 1
  ragapp1:
    build:
      context: .
      dockerfile: Dockerfile
    container_name: rag-app-1
    environment:
      - ASPNETCORE_ENVIRONMENT=Production
      - ASPNETCORE_URLS=http://+:8080
      - RAGConfiguration__PostgreSQL__ConnectionString=Host=postgres;Database=${POSTGRES_DB};Username=${POSTGRES_USER};Password=${POSTGRES_PASSWORD}
      - RAGConfiguration__EmbeddingProvider=${EMBEDDING_PROVIDER}
      - RAGConfiguration__OpenAI__ApiKey=${OPENAI_API_KEY}
      - RAGConfiguration__Azure__OpenAI__Endpoint=${AZURE_OPENAI_ENDPOINT}
      - RAGConfiguration__Azure__OpenAI__ApiKey=${AZURE_OPENAI_API_KEY}
    volumes:
      - uploads_data:/app/uploads
      - logs_data:/app/logs
    depends_on:
      postgres:
        condition: service_healthy
      redis:
        condition: service_healthy
    networks:
      - rag-network
    restart: unless-stopped
    deploy:
      resources:
        limits:
          memory: 2G
          cpus: '1.0'
        reservations:
          memory: 1G
          cpus: '0.5'

  # RAG Application Instance 2
  ragapp2:
    build:
      context: .
      dockerfile: Dockerfile
    container_name: rag-app-2
    environment:
      - ASPNETCORE_ENVIRONMENT=Production
      - ASPNETCORE_URLS=http://+:8080
      - RAGConfiguration__PostgreSQL__ConnectionString=Host=postgres;Database=${POSTGRES_DB};Username=${POSTGRES_USER};Password=${POSTGRES_PASSWORD}
      - RAGConfiguration__EmbeddingProvider=${EMBEDDING_PROVIDER}
      - RAGConfiguration__OpenAI__ApiKey=${OPENAI_API_KEY}
      - RAGConfiguration__Azure__OpenAI__Endpoint=${AZURE_OPENAI_ENDPOINT}
      - RAGConfiguration__Azure__OpenAI__ApiKey=${AZURE_OPENAI_API_KEY}
    volumes:
      - uploads_data:/app/uploads
      - logs_data:/app/logs
    depends_on:
      postgres:
        condition: service_healthy
      redis:
        condition: service_healthy
    networks:
      - rag-network
    restart: unless-stopped
    deploy:
      resources:
        limits:
          memory: 2G
          cpus: '1.0'
        reservations:
          memory: 1G
          cpus: '0.5'

  # Monitoring with Prometheus
  prometheus:
    image: prom/prometheus:latest
    container_name: rag-prometheus
    volumes:
      - ./monitoring/prometheus.yml:/etc/prometheus/prometheus.yml
      - prometheus_data:/prometheus
    ports:
      - "9090:9090"
    networks:
      - rag-network
    restart: unless-stopped

  # Grafana Dashboard
  grafana:
    image: grafana/grafana:latest
    container_name: rag-grafana
    environment:
      - GF_SECURITY_ADMIN_PASSWORD=${GRAFANA_PASSWORD}
    volumes:
      - grafana_data:/var/lib/grafana
      - ./monitoring/grafana:/etc/grafana/provisioning
    ports:
      - "3000:3000"
    depends_on:
      - prometheus
    networks:
      - rag-network
    restart: unless-stopped

volumes:
  postgres_data:
  redis_data:
  uploads_data:
  logs_data:
  prometheus_data:
  grafana_data:

networks:
  rag-network:
    driver: bridge
```

## ⚙️ Configuration Files

### Environment Variables

`.env.production`:
```bash
# Database Configuration
POSTGRES_DB=ragdb_prod
POSTGRES_USER=rag_user
POSTGRES_PASSWORD=secure_db_password_here

# Redis Configuration
REDIS_PASSWORD=secure_redis_password_here

# AI Services
EMBEDDING_PROVIDER=Azure
OPENAI_API_KEY=sk-your-openai-api-key
AZURE_OPENAI_ENDPOINT=https://your-resource.openai.azure.com/
AZURE_OPENAI_API_KEY=your-azure-openai-key

# Monitoring
GRAFANA_PASSWORD=secure_grafana_password

# Security
JWT_SECRET=your-jwt-secret-for-api-auth
ENCRYPTION_KEY=your-encryption-key-for-sensitive-data
```

### Nginx Configuration

`nginx/nginx.conf`:
```nginx
events {
    worker_connections 1024;
}

http {
    upstream ragapp {
        server ragapp1:8080;
        server ragapp2:8080;
    }

    # Rate limiting
    limit_req_zone $binary_remote_addr zone=api:10m rate=10r/s;
    limit_req_zone $binary_remote_addr zone=upload:10m rate=2r/s;

    server {
        listen 80;
        server_name rag-system.yourdomain.com;

        # Redirect HTTP to HTTPS
        return 301 https://$host$request_uri;
    }

    server {
        listen 443 ssl http2;
        server_name rag-system.yourdomain.com;

        # SSL Configuration
        ssl_certificate /etc/ssl/private/fullchain.pem;
        ssl_certificate_key /etc/ssl/private/privkey.pem;
        ssl_protocols TLSv1.2 TLSv1.3;
        ssl_ciphers ECDHE-RSA-AES256-GCM-SHA512:DHE-RSA-AES256-GCM-SHA512:ECDHE-RSA-AES256-GCM-SHA384:DHE-RSA-AES256-GCM-SHA384;
        ssl_prefer_server_ciphers off;

        # Security Headers
        add_header X-Frame-Options DENY;
        add_header X-Content-Type-Options nosniff;
        add_header X-XSS-Protection "1; mode=block";
        add_header Strict-Transport-Security "max-age=63072000; includeSubDomains; preload";

        # File Upload Limits
        client_max_body_size 50M;
        client_body_timeout 60s;

        # Static file serving
        location /uploads/ {
            alias /var/www/uploads/;
            expires 1y;
            add_header Cache-Control "public, immutable";
        }

        # API endpoints with rate limiting
        location /api/ {
            limit_req zone=api burst=20 nodelay;
            proxy_pass http://ragapp;
            proxy_set_header Host $host;
            proxy_set_header X-Real-IP $remote_addr;
            proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
            proxy_set_header X-Forwarded-Proto $scheme;
        }

        # File upload endpoints
        location /api/documents/upload {
            limit_req zone=upload burst=5 nodelay;
            proxy_pass http://ragapp;
            proxy_set_header Host $host;
            proxy_set_header X-Real-IP $remote_addr;
            proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
            proxy_set_header X-Forwarded-Proto $scheme;
            proxy_request_buffering off;
        }

        # Application
        location / {
            proxy_pass http://ragapp;
            proxy_set_header Host $host;
            proxy_set_header X-Real-IP $remote_addr;
            proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
            proxy_set_header X-Forwarded-Proto $scheme;
            
            # WebSocket support for Blazor
            proxy_http_version 1.1;
            proxy_set_header Upgrade $http_upgrade;
            proxy_set_header Connection "upgrade";
        }

        # Health check
        location /health {
            proxy_pass http://ragapp;
            access_log off;
        }
    }
}
```

### PostgreSQL Configuration

`postgresql/postgresql.conf`:
```ini
# Connection Settings
listen_addresses = '*'
port = 5432
max_connections = 200
superuser_reserved_connections = 3

# Memory Settings
shared_buffers = 256MB
effective_cache_size = 1GB
work_mem = 16MB
maintenance_work_mem = 128MB

# Write-Ahead Logging
wal_level = replica
max_wal_size = 1GB
min_wal_size = 80MB
checkpoint_completion_target = 0.9

# Query Tuning
random_page_cost = 1.1
effective_io_concurrency = 200

# Logging
log_destination = 'stderr'
logging_collector = on
log_directory = 'log'
log_filename = 'postgresql-%Y-%m-%d_%H%M%S.log'
log_statement = 'mod'
log_min_duration_statement = 1000

# Vector Extension Settings
shared_preload_libraries = 'vector'
```

### Redis Configuration

`redis/redis.conf`:
```ini
# Basic Settings
bind 0.0.0.0
port 6379
timeout 300
tcp-keepalive 60

# Memory Management
maxmemory 512mb
maxmemory-policy allkeys-lru

# Persistence
save 900 1
save 300 10
save 60 10000
appendonly yes
appendfsync everysec

# Security
requirepass ${REDIS_PASSWORD}

# Logging
loglevel notice
logfile "/var/log/redis/redis-server.log"
```

## 🚀 Deployment Commands

### Development Deployment

```bash
# Start development environment
docker-compose up -d

# View logs
docker-compose logs -f ragapp

# Stop services
docker-compose down

# Rebuild and restart
docker-compose up --build -d
```

### Production Deployment

```bash
# Load environment variables
export $(cat .env.production | xargs)

# Build and deploy
docker-compose -f docker-compose.prod.yml up --build -d

# Monitor deployment
docker-compose -f docker-compose.prod.yml logs -f

# Scale application instances
docker-compose -f docker-compose.prod.yml up --scale ragapp1=2 --scale ragapp2=2 -d

# Health check
curl -f http://localhost/health
```

### Database Migrations

```bash
# Run migrations on startup
docker-compose exec ragapp1 dotnet ef database update

# Or using init container
docker run --rm --network rag_rag-network \
  -e RAGConfiguration__PostgreSQL__ConnectionString="Host=postgres;Database=ragdb_prod;Username=rag_user;Password=secure_db_password_here" \
  rag-system:latest \
  dotnet ef database update
```

## 📊 Monitoring and Logging

### Prometheus Configuration

`monitoring/prometheus.yml`:
```yaml
global:
  scrape_interval: 15s
  evaluation_interval: 15s

scrape_configs:
  - job_name: 'rag-application'
    static_configs:
      - targets: ['ragapp1:8080', 'ragapp2:8080']
    metrics_path: '/metrics'
    scrape_interval: 30s

  - job_name: 'postgres'
    static_configs:
      - targets: ['postgres:5432']

  - job_name: 'redis'
    static_configs:
      - targets: ['redis:6379']

  - job_name: 'nginx'
    static_configs:
      - targets: ['nginx:80']
```

### Grafana Dashboard

`monitoring/grafana/dashboards/rag-dashboard.json`:
```json
{
  "dashboard": {
    "title": "RAG System Dashboard",
    "panels": [
      {
        "title": "Request Rate",
        "type": "graph",
        "targets": [
          {
            "expr": "rate(http_requests_total[5m])",
            "legendFormat": "{{instance}}"
          }
        ]
      },
      {
        "title": "Response Time",
        "type": "graph",
        "targets": [
          {
            "expr": "histogram_quantile(0.95, rate(http_request_duration_seconds_bucket[5m]))",
            "legendFormat": "95th percentile"
          }
        ]
      },
      {
        "title": "Database Connections",
        "type": "singlestat",
        "targets": [
          {
            "expr": "pg_stat_database_numbackends{datname=\"ragdb_prod\"}",
            "legendFormat": "Active Connections"
          }
        ]
      }
    ]
  }
}
```

## 🔒 Security Considerations

### Container Security

```bash
# Run as non-root user (already in Dockerfile)
USER appuser

# Read-only filesystem
docker run --read-only --tmpfs /tmp --tmpfs /var/run rag-system:latest

# Security scanning
docker scout cves rag-system:latest
```

### Network Security

```yaml
# Custom network with isolation
networks:
  rag-frontend:
    driver: bridge
  rag-backend:
    driver: bridge
    internal: true

services:
  nginx:
    networks:
      - rag-frontend
      
  ragapp:
    networks:
      - rag-frontend
      - rag-backend
      
  postgres:
    networks:
      - rag-backend
```

### Secret Management

```bash
# Use Docker secrets for sensitive data
echo "your-secret-password" | docker secret create postgres_password -

# Reference in compose file
services:
  postgres:
    environment:
      POSTGRES_PASSWORD_FILE: /run/secrets/postgres_password
    secrets:
      - postgres_password

secrets:
  postgres_password:
    external: true
```

## 🔧 Troubleshooting

### Common Issues

#### Container Won't Start
```bash
# Check logs
docker-compose logs ragapp

# Inspect container
docker inspect rag-app

# Check resource usage
docker stats
```

#### Database Connection Issues
```bash
# Test connectivity
docker-compose exec ragapp ping postgres

# Check PostgreSQL logs
docker-compose logs postgres

# Verify pgvector extension
docker-compose exec postgres psql -U postgres -d ragdb -c "SELECT * FROM pg_extension WHERE extname='vector';"
```

#### Performance Issues
```bash
# Monitor resource usage
docker stats --format "table {{.Container}}\t{{.CPUPerc}}\t{{.MemUsage}}\t{{.NetIO}}\t{{.BlockIO}}"

# Check application metrics
curl http://localhost:8080/metrics

# Database performance
docker-compose exec postgres psql -U postgres -d ragdb -c "SELECT * FROM pg_stat_activity;"
```

### Backup and Recovery

```bash
# Database backup
docker-compose exec postgres pg_dump -U postgres ragdb > backup.sql

# Volume backup
docker run --rm -v rag_postgres_data:/data -v $(pwd):/backup alpine tar czf /backup/postgres_backup.tar.gz /data

# Restore
docker-compose exec -T postgres psql -U postgres ragdb < backup.sql
```

This Docker deployment guide provides a complete foundation for running the RAG system in containerized environments, from development to production.
