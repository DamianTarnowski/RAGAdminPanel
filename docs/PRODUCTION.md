# 🚀 Production Setup Guide

**Materiał archiwalny.** Ta notatka opisuje wcześniejszy etap projektu. Zobacz [aktualną dokumentację](README.md) i [zakres weryfikacji](TESTS.md).

## 🎯 Overview

This guide covers deploying the RAG system in production environments with enterprise-grade configuration, monitoring, security, and scalability considerations.

## 📋 Production Checklist

### ✅ **Infrastructure Requirements**

#### **Hardware Specifications**

| Component | Minimum | Recommended | Enterprise |
|-----------|---------|-------------|------------|
| **Application Server** | 4 vCPU, 8GB RAM | 8 vCPU, 16GB RAM | 16 vCPU, 32GB RAM |
| **Database Server** | 4 vCPU, 8GB RAM | 8 vCPU, 32GB RAM | 16 vCPU, 64GB RAM |
| **Storage** | 100GB SSD | 500GB SSD | 1TB NVMe SSD |
| **Network** | 1Gbps | 10Gbps | 25Gbps |

#### **Software Dependencies**

- **Operating System**: Ubuntu 22.04 LTS / RHEL 9 / Windows Server 2022
- **Container Runtime**: Docker 24.0+ / Podman 4.0+
- **Orchestration**: Docker Compose / Kubernetes 1.28+
- **Database**: PostgreSQL 17 with pgvector 0.7.0+
- **Load Balancer**: Nginx 1.24+ / HAProxy 2.8+ / Azure Application Gateway
- **Monitoring**: Prometheus + Grafana / Azure Monitor / AWS CloudWatch

### ✅ **Security Configuration**

#### **SSL/TLS Certificates**

```bash
# Generate Let's Encrypt certificates
certbot certonly --webroot -w /var/www/html -d rag-system.yourdomain.com

# Or use Azure Key Vault / AWS ACM for managed certificates
```

#### **Environment Variables for Production**

```bash
# /etc/environment or systemd environment file
# Database
RAGConfiguration__PostgreSQL__ConnectionString="Host=db-server;Database=ragdb_prod;Username=rag_user;Password=${DB_PASSWORD};SslMode=Require"

# AI Services
RAGConfiguration__EmbeddingProvider="Azure"
RAGConfiguration__Azure__OpenAI__Endpoint="https://your-prod-resource.openai.azure.com/"
RAGConfiguration__Azure__OpenAI__ApiKey="${AZURE_OPENAI_KEY}"

# Security
ASPNETCORE_HTTPS_PORT=443
ASPNETCORE_Kestrel__Certificates__Default__Password="${CERT_PASSWORD}"
ASPNETCORE_Kestrel__Certificates__Default__Path="/app/certificates/aspnetapp.pfx"

# Performance
RAGConfiguration__VectorSearch__CacheExpiryMinutes=120
RAGConfiguration__LLMGeneration__TimeoutSeconds=60
RAGConfiguration__DocumentProcessing__MaxFileSize=52428800

# Monitoring
ASPNETCORE_ENVIRONMENT=Production
SERILOG_MINIMUM_LEVEL=Warning
APPLICATIONINSIGHTS_CONNECTION_STRING="${APP_INSIGHTS_CONNECTION}"
```

## 🌐 Cloud Provider Deployments

### Azure Deployment

#### **Azure Resources Required**

```bash
# Resource Group
az group create --name rg-rag-prod --location eastus2

# Azure Database for PostgreSQL
az postgres flexible-server create \
  --resource-group rg-rag-prod \
  --name rag-postgres-prod \
  --location eastus2 \
  --admin-user ragadmin \
  --admin-password "${DB_PASSWORD}" \
  --sku-name Standard_D4s_v3 \
  --storage-size 512 \
  --version 16

# Enable pgvector extension
az postgres flexible-server parameter set \
  --resource-group rg-rag-prod \
  --server-name rag-postgres-prod \
  --name shared_preload_libraries \
  --value vector

# Azure OpenAI Service
az cognitiveservices account create \
  --name rag-openai-prod \
  --resource-group rg-rag-prod \
  --kind OpenAI \
  --sku S0 \
  --location eastus2

# Container Registry
az acr create \
  --resource-group rg-rag-prod \
  --name ragacrprod \
  --sku Premium \
  --location eastus2

# App Service Plan
az appservice plan create \
  --name rag-app-plan \
  --resource-group rg-rag-prod \
  --sku P2V3 \
  --is-linux \
  --location eastus2

# Web App
az webapp create \
  --resource-group rg-rag-prod \
  --plan rag-app-plan \
  --name rag-app-prod \
  --deployment-container-image-name ragacrprod.azurecr.io/rag-system:latest
```

#### **Azure ARM Template**

`azure/rag-infrastructure.json`:
```json
{
  "$schema": "https://schema.management.azure.com/schemas/2019-04-01/deploymentTemplate.json#",
  "contentVersion": "1.0.0.0",
  "parameters": {
    "environmentName": {
      "type": "string",
      "defaultValue": "prod"
    },
    "databasePassword": {
      "type": "securestring"
    },
    "openAIApiKey": {
      "type": "securestring"
    }
  },
  "variables": {
    "resourcePrefix": "[concat('rag-', parameters('environmentName'))]"
  },
  "resources": [
    {
      "type": "Microsoft.DBforPostgreSQL/flexibleServers",
      "apiVersion": "2021-06-01",
      "name": "[concat(variables('resourcePrefix'), '-postgres')]",
      "location": "[resourceGroup().location]",
      "properties": {
        "administratorLogin": "ragadmin",
        "administratorLoginPassword": "[parameters('databasePassword')]",
        "version": "16",
        "storage": {
          "storageSizeGB": 512
        },
        "backup": {
          "backupRetentionDays": 30,
          "geoRedundantBackup": "Enabled"
        },
        "highAvailability": {
          "mode": "ZoneRedundant"
        }
      },
      "sku": {
        "name": "Standard_D4s_v3",
        "tier": "GeneralPurpose"
      }
    },
    {
      "type": "Microsoft.CognitiveServices/accounts",
      "apiVersion": "2021-10-01",
      "name": "[concat(variables('resourcePrefix'), '-openai')]",
      "location": "eastus2",
      "kind": "OpenAI",
      "properties": {
        "customSubDomainName": "[concat(variables('resourcePrefix'), '-openai')]"
      },
      "sku": {
        "name": "S0"
      }
    },
    {
      "type": "Microsoft.Web/serverfarms",
      "apiVersion": "2021-02-01",
      "name": "[concat(variables('resourcePrefix'), '-plan')]",
      "location": "[resourceGroup().location]",
      "kind": "linux",
      "properties": {
        "reserved": true
      },
      "sku": {
        "name": "P2V3",
        "capacity": 2
      }
    },
    {
      "type": "Microsoft.Web/sites",
      "apiVersion": "2021-02-01",
      "name": "[concat(variables('resourcePrefix'), '-app')]",
      "location": "[resourceGroup().location]",
      "dependsOn": [
        "[resourceId('Microsoft.Web/serverfarms', concat(variables('resourcePrefix'), '-plan'))]"
      ],
      "properties": {
        "serverFarmId": "[resourceId('Microsoft.Web/serverfarms', concat(variables('resourcePrefix'), '-plan'))]",
        "siteConfig": {
          "linuxFxVersion": "DOCKER|ragacrprod.azurecr.io/rag-system:latest",
          "appSettings": [
            {
              "name": "RAGConfiguration__Azure__OpenAI__ApiKey",
              "value": "[parameters('openAIApiKey')]"
            },
            {
              "name": "RAGConfiguration__PostgreSQL__ConnectionString",
              "value": "[concat('Host=', reference(resourceId('Microsoft.DBforPostgreSQL/flexibleServers', concat(variables('resourcePrefix'), '-postgres'))).fullyQualifiedDomainName, ';Database=ragdb;Username=ragadmin;Password=', parameters('databasePassword'), ';SslMode=Require')]"
            }
          ]
        }
      }
    }
  ]
}
```

### AWS Deployment

#### **AWS CloudFormation Template**

`aws/rag-infrastructure.yml`:
```yaml
AWSTemplateFormatVersion: '2010-09-09'
Description: 'RAG System Production Infrastructure'

Parameters:
  EnvironmentName:
    Type: String
    Default: prod
  DatabasePassword:
    Type: String
    NoEcho: true
  OpenAIApiKey:
    Type: String
    NoEcho: true

Resources:
  # VPC Configuration
  VPC:
    Type: AWS::EC2::VPC
    Properties:
      CidrBlock: 10.0.0.0/16
      EnableDnsHostnames: true
      EnableDnsSupport: true
      Tags:
        - Key: Name
          Value: !Sub rag-vpc-${EnvironmentName}

  # Database Subnet Group
  DBSubnetGroup:
    Type: AWS::RDS::DBSubnetGroup
    Properties:
      DBSubnetGroupDescription: Subnet group for RAG PostgreSQL
      SubnetIds:
        - !Ref PrivateSubnet1
        - !Ref PrivateSubnet2
      Tags:
        - Key: Name
          Value: !Sub rag-db-subnet-group-${EnvironmentName}

  # RDS PostgreSQL Instance
  PostgreSQLDB:
    Type: AWS::RDS::DBInstance
    Properties:
      DBInstanceIdentifier: !Sub rag-postgres-${EnvironmentName}
      DBInstanceClass: db.r6g.xlarge
      Engine: postgres
      EngineVersion: '16.1'
      AllocatedStorage: 500
      StorageType: gp3
      StorageEncrypted: true
      DBSubnetGroupName: !Ref DBSubnetGroup
      VPCSecurityGroups:
        - !Ref DatabaseSecurityGroup
      MasterUsername: ragadmin
      MasterUserPassword: !Ref DatabasePassword
      BackupRetentionPeriod: 30
      MultiAZ: true
      PubliclyAccessible: false
      Tags:
        - Key: Name
          Value: !Sub rag-postgres-${EnvironmentName}

  # ECS Cluster
  ECSCluster:
    Type: AWS::ECS::Cluster
    Properties:
      ClusterName: !Sub rag-cluster-${EnvironmentName}
      CapacityProviders:
        - FARGATE
        - FARGATE_SPOT
      DefaultCapacityProviderStrategy:
        - CapacityProvider: FARGATE
          Weight: 1
        - CapacityProvider: FARGATE_SPOT
          Weight: 1

  # Application Load Balancer
  ApplicationLoadBalancer:
    Type: AWS::ElasticLoadBalancingV2::LoadBalancer
    Properties:
      Name: !Sub rag-alb-${EnvironmentName}
      Scheme: internet-facing
      Type: application
      Subnets:
        - !Ref PublicSubnet1
        - !Ref PublicSubnet2
      SecurityGroups:
        - !Ref LoadBalancerSecurityGroup

  # ECS Task Definition
  TaskDefinition:
    Type: AWS::ECS::TaskDefinition
    Properties:
      Family: !Sub rag-app-${EnvironmentName}
      NetworkMode: awsvpc
      RequiresCompatibilities:
        - FARGATE
      Cpu: 2048
      Memory: 4096
      ExecutionRoleArn: !Ref ECSExecutionRole
      TaskRoleArn: !Ref ECSTaskRole
      ContainerDefinitions:
        - Name: rag-app
          Image: !Sub ${AWS::AccountId}.dkr.ecr.${AWS::Region}.amazonaws.com/rag-system:latest
          PortMappings:
            - ContainerPort: 8080
              Protocol: tcp
          Environment:
            - Name: ASPNETCORE_ENVIRONMENT
              Value: Production
            - Name: RAGConfiguration__PostgreSQL__ConnectionString
              Value: !Sub 
                - 'Host=${Endpoint};Database=ragdb;Username=ragadmin;Password=${Password};SslMode=Require'
                - Endpoint: !GetAtt PostgreSQLDB.Endpoint.Address
                  Password: !Ref DatabasePassword
            - Name: RAGConfiguration__OpenAI__ApiKey
              Value: !Ref OpenAIApiKey
          LogConfiguration:
            LogDriver: awslogs
            Options:
              awslogs-group: !Ref CloudWatchLogGroup
              awslogs-region: !Ref AWS::Region
              awslogs-stream-prefix: rag-app

  # ECS Service
  ECSService:
    Type: AWS::ECS::Service
    DependsOn: LoadBalancerListener
    Properties:
      ServiceName: !Sub rag-service-${EnvironmentName}
      Cluster: !Ref ECSCluster
      TaskDefinition: !Ref TaskDefinition
      DesiredCount: 2
      LaunchType: FARGATE
      NetworkConfiguration:
        AwsvpcConfiguration:
          SecurityGroups:
            - !Ref ApplicationSecurityGroup
          Subnets:
            - !Ref PrivateSubnet1
            - !Ref PrivateSubnet2
          AssignPublicIp: DISABLED
      LoadBalancers:
        - ContainerName: rag-app
          ContainerPort: 8080
          TargetGroupArn: !Ref TargetGroup
```

### Google Cloud Platform

#### **Terraform Configuration**

`gcp/main.tf`:
```hcl
terraform {
  required_providers {
    google = {
      source  = "hashicorp/google"
      version = "~> 5.0"
    }
  }
}

provider "google" {
  project = var.project_id
  region  = var.region
}

# PostgreSQL Instance
resource "google_sql_database_instance" "rag_postgres" {
  name             = "rag-postgres-${var.environment}"
  database_version = "POSTGRES_16"
  region           = var.region

  settings {
    tier      = "db-standard-4"
    disk_size = 500
    disk_type = "PD_SSD"

    backup_configuration {
      enabled    = true
      start_time = "02:00"
    }

    ip_configuration {
      ipv4_enabled    = false
      private_network = google_compute_network.rag_vpc.id
      require_ssl     = true
    }

    database_flags {
      name  = "shared_preload_libraries"
      value = "vector"
    }

    insights_config {
      query_insights_enabled  = true
      record_application_tags = true
    }
  }

  deletion_protection = true
}

# Cloud Run Service
resource "google_cloud_run_v2_service" "rag_app" {
  name     = "rag-app-${var.environment}"
  location = var.region

  template {
    scaling {
      min_instance_count = 2
      max_instance_count = 10
    }

    containers {
      image = "${var.region}-docker.pkg.dev/${var.project_id}/rag-repo/rag-system:latest"
      
      ports {
        container_port = 8080
      }

      resources {
        limits = {
          cpu    = "2"
          memory = "4Gi"
        }
      }

      env {
        name  = "ASPNETCORE_ENVIRONMENT"
        value = "Production"
      }

      env {
        name  = "RAGConfiguration__PostgreSQL__ConnectionString"
        value = "Host=/cloudsql/${google_sql_database_instance.rag_postgres.connection_name};Database=ragdb;Username=postgres;Password=${var.db_password}"
      }

      env {
        name = "RAGConfiguration__OpenAI__ApiKey"
        value_source {
          secret_key_ref {
            secret  = google_secret_manager_secret.openai_key.secret_id
            version = "latest"
          }
        }
      }
    }

    vpc_access {
      connector = google_vpc_access_connector.rag_connector.id
    }
  }

  traffic {
    percent = 100
    type    = "TRAFFIC_TARGET_ALLOCATION_TYPE_LATEST"
  }
}

# Load Balancer
resource "google_compute_global_address" "rag_ip" {
  name = "rag-ip-${var.environment}"
}

resource "google_compute_managed_ssl_certificate" "rag_ssl" {
  name = "rag-ssl-${var.environment}"

  managed {
    domains = [var.domain_name]
  }
}
```

## 🔒 Security Configuration

### **Authentication & Authorization**

#### **Azure AD Integration**

```csharp
// Program.cs
builder.Services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
    .AddMicrosoftIdentityWebApp(builder.Configuration.GetSection("AzureAd"));

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("RequireRAGAdminRole", policy =>
        policy.RequireRole("RAG.Admin"));
    options.AddPolicy("RequireRAGUserRole", policy =>
        policy.RequireRole("RAG.User", "RAG.Admin"));
});
```

#### **API Key Authentication**

```csharp
public class ApiKeyAuthenticationHandler : AuthenticationHandler<ApiKeyAuthenticationSchemeOptions>
{
    private readonly IApiKeyService _apiKeyService;

    public ApiKeyAuthenticationHandler(
        IOptionsMonitor<ApiKeyAuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        ISystemClock clock,
        IApiKeyService apiKeyService) 
        : base(options, logger, encoder, clock)
    {
        _apiKeyService = apiKeyService;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("X-API-Key", out var apiKeyHeaderValues))
        {
            return AuthenticateResult.NoResult();
        }

        var providedApiKey = apiKeyHeaderValues.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(providedApiKey))
        {
            return AuthenticateResult.NoResult();
        }

        var isValid = await _apiKeyService.IsValidApiKeyAsync(providedApiKey);
        if (!isValid)
        {
            return AuthenticateResult.Fail("Invalid API Key");
        }

        var claims = new[]
        {
            new Claim(ClaimTypes.Name, "API Key User"),
            new Claim(ClaimTypes.NameIdentifier, providedApiKey.Substring(0, 8))
        };

        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, Scheme.Name);

        return AuthenticateResult.Success(ticket);
    }
}
```

### **Data Encryption**

#### **Database Encryption**

```sql
-- Enable encryption at rest (Azure)
ALTER DATABASE ragdb_prod SET ENCRYPTION ON;

-- Enable Transparent Data Encryption (SQL Server)
CREATE DATABASE ENCRYPTION KEY
WITH ALGORITHM = AES_256
ENCRYPTION BY SERVER CERTIFICATE MyServerCert;

ALTER DATABASE ragdb_prod SET ENCRYPTION ON;
```

#### **Application-Level Encryption**

```csharp
public class EncryptionService : IEncryptionService
{
    private readonly byte[] _key;
    private readonly byte[] _iv;

    public EncryptionService(IConfiguration configuration)
    {
        _key = Convert.FromBase64String(configuration["Encryption:Key"]);
        _iv = Convert.FromBase64String(configuration["Encryption:IV"]);
    }

    public string EncryptSensitiveData(string plainText)
    {
        using var aes = Aes.Create();
        aes.Key = _key;
        aes.IV = _iv;

        using var encryptor = aes.CreateEncryptor();
        using var msEncrypt = new MemoryStream();
        using var csEncrypt = new CryptoStream(msEncrypt, encryptor, CryptoStreamMode.Write);
        using var swEncrypt = new StreamWriter(csEncrypt);
        
        swEncrypt.Write(plainText);
        return Convert.ToBase64String(msEncrypt.ToArray());
    }
}
```

## 📊 Monitoring & Observability

### **Application Performance Monitoring**

#### **Application Insights (Azure)**

```csharp
// Program.cs
builder.Services.AddApplicationInsightsTelemetry(builder.Configuration["ApplicationInsights:ConnectionString"]);

// Custom telemetry
public class RAGTelemetryService
{
    private readonly TelemetryClient _telemetryClient;

    public void TrackRAGQuery(string query, TimeSpan duration, double confidence, int sourceCount)
    {
        var telemetry = new EventTelemetry("RAGQuery");
        telemetry.Properties["Query"] = query;
        telemetry.Metrics["Duration"] = duration.TotalMilliseconds;
        telemetry.Metrics["Confidence"] = confidence;
        telemetry.Metrics["SourceCount"] = sourceCount;
        
        _telemetryClient.TrackEvent(telemetry);
    }
}
```

#### **Prometheus Metrics**

```csharp
// Custom metrics
public class RAGMetrics
{
    private static readonly Counter QueryCounter = Metrics
        .CreateCounter("rag_queries_total", "Total number of RAG queries");
    
    private static readonly Histogram QueryDuration = Metrics
        .CreateHistogram("rag_query_duration_seconds", "Duration of RAG queries");
    
    private static readonly Gauge ActiveConnections = Metrics
        .CreateGauge("rag_database_connections_active", "Active database connections");

    public void RecordQuery(TimeSpan duration)
    {
        QueryCounter.Inc();
        QueryDuration.Observe(duration.TotalSeconds);
    }
}
```

### **Structured Logging**

#### **Serilog Configuration**

```csharp
// Program.cs
builder.Host.UseSerilog((context, configuration) =>
{
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .Enrich.FromLogContext()
        .Enrich.WithMachineName()
        .Enrich.WithEnvironmentName()
        .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} {Properties:j}{NewLine}{Exception}")
        .WriteTo.ApplicationInsights(serviceProvider.GetRequiredService<TelemetryConfiguration>(), TelemetryConverter.Traces)
        .WriteTo.Seq(context.Configuration.GetConnectionString("Seq"));
});

// appsettings.Production.json
{
  "Serilog": {
    "MinimumLevel": {
      "Default": "Information",
      "Override": {
        "Microsoft": "Warning",
        "Microsoft.AspNetCore": "Warning",
        "Microsoft.EntityFrameworkCore": "Warning"
      }
    },
    "WriteTo": [
      {
        "Name": "File",
        "Args": {
          "path": "/app/logs/rag-.log",
          "rollingInterval": "Day",
          "retainedFileCountLimit": 30,
          "formatter": "Serilog.Formatting.Compact.CompactJsonFormatter, Serilog.Formatting.Compact"
        }
      }
    ]
  }
}
```

## 🚀 Performance Optimization

### **Database Optimization**

#### **PostgreSQL Tuning**

```sql
-- Connection pooling
ALTER SYSTEM SET max_connections = 200;
ALTER SYSTEM SET shared_buffers = '2GB';
ALTER SYSTEM SET effective_cache_size = '6GB';
ALTER SYSTEM SET work_mem = '32MB';
ALTER SYSTEM SET maintenance_work_mem = '512MB';

-- Vector search optimization
ALTER SYSTEM SET shared_preload_libraries = 'vector';
SELECT pg_reload_conf();

-- Analyze vector query performance
EXPLAIN (ANALYZE, BUFFERS) 
SELECT id, content, 1 - (embedding <=> '[0.1,0.2,...]') as similarity
FROM document_embeddings 
WHERE 1 - (embedding <=> '[0.1,0.2,...]') > 0.7
ORDER BY embedding <=> '[0.1,0.2,...]' 
LIMIT 10;
```

#### **Connection Pooling**

```csharp
// Program.cs
builder.Services.AddDbContext<RAGDbContext>(options =>
{
    options.UseNpgsql(connectionString, npgsqlOptions =>
    {
        npgsqlOptions.UseVector();
        npgsqlOptions.CommandTimeout(30);
        npgsqlOptions.EnableRetryOnFailure(
            maxRetryCount: 3,
            maxRetryDelay: TimeSpan.FromSeconds(30),
            errorCodesToAdd: null);
    });
}, ServiceLifetime.Scoped);

// External connection pooling with PgBouncer
builder.Services.AddDbContext<RAGDbContext>(options =>
{
    options.UseNpgsql("Host=pgbouncer;Database=ragdb;Username=rag_user;Password=password;Pooling=false");
});
```

### **Application Optimization**

#### **Memory Management**

```csharp
// Large file processing
public async Task<DocumentProcessingResult> ProcessLargeDocumentAsync(Stream fileStream)
{
    using var reader = new StreamReader(fileStream);
    var chunks = new List<TextChunk>();
    var buffer = new char[8192];
    var textBuffer = new StringBuilder();
    
    int charsRead;
    while ((charsRead = await reader.ReadAsync(buffer, 0, buffer.Length)) > 0)
    {
        textBuffer.Append(buffer, 0, charsRead);
        
        // Process in chunks to avoid memory pressure
        if (textBuffer.Length > 100000)
        {
            var processedChunks = await ProcessTextChunks(textBuffer.ToString());
            chunks.AddRange(processedChunks);
            textBuffer.Clear();
        }
    }
    
    return new DocumentProcessingResult { Success = true, ExtractedChunks = chunks.Count };
}
```

#### **Caching Strategy**

```csharp
// Redis distributed cache
builder.Services.AddStackExchangeRedisCache(options =>
{
    options.Configuration = "localhost:6379";
    options.InstanceName = "RAGSystem";
});

// Cached embedding service
public class CachedEmbeddingService : IEmbeddingService
{
    private readonly IEmbeddingService _embeddingService;
    private readonly IDistributedCache _cache;
    
    public async Task<ReadOnlyMemory<float>> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken = default)
    {
        var cacheKey = $"embedding:{text.GetHashCode()}";
        var cachedEmbedding = await _cache.GetStringAsync(cacheKey, cancellationToken);
        
        if (cachedEmbedding != null)
        {
            var floatArray = JsonSerializer.Deserialize<float[]>(cachedEmbedding);
            return new ReadOnlyMemory<float>(floatArray);
        }
        
        var embedding = await _embeddingService.GenerateEmbeddingAsync(text, cancellationToken);
        var serialized = JsonSerializer.Serialize(embedding.ToArray());
        
        await _cache.SetStringAsync(cacheKey, serialized, new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(24)
        }, cancellationToken);
        
        return embedding;
    }
}
```

## 🔄 Backup and Disaster Recovery

### **Database Backup Strategy**

#### **Automated Backups**

```bash
#!/bin/bash
# /etc/cron.daily/rag-backup

BACKUP_DIR="/backups/postgres"
RETENTION_DAYS=30
DB_NAME="ragdb_prod"
DB_USER="postgres"

# Create backup
pg_dump -h localhost -U $DB_USER -d $DB_NAME -Fc -f "$BACKUP_DIR/ragdb_$(date +%Y%m%d_%H%M%S).backup"

# Clean old backups
find $BACKUP_DIR -name "ragdb_*.backup" -mtime +$RETENTION_DAYS -delete

# Upload to cloud storage
aws s3 cp "$BACKUP_DIR/ragdb_$(date +%Y%m%d_%H%M%S).backup" s3://rag-backups/postgres/
```

#### **Point-in-Time Recovery**

```bash
# Enable WAL archiving
archive_mode = on
archive_command = 'cp %p /backups/postgres/wal/%f'
wal_level = replica

# Restore to specific point in time
pg_restore -h localhost -U postgres -d ragdb_new -v /backups/postgres/ragdb_20241201_120000.backup
```

### **Application State Backup**

```bash
#!/bin/bash
# Backup application state

# Vector embeddings
pg_dump -h localhost -U postgres -d ragdb_prod -t document_embeddings -Fc -f "/backups/embeddings_$(date +%Y%m%d).backup"

# Uploaded files
tar -czf "/backups/uploads_$(date +%Y%m%d).tar.gz" /app/uploads/

# Configuration and secrets (encrypted)
gpg --symmetric --cipher-algo AES256 --output "/backups/config_$(date +%Y%m%d).gpg" /app/config/
```

## 📈 Scaling Strategies

### **Horizontal Scaling**

#### **Load Balancer Configuration**

```nginx
# nginx.conf
upstream rag_backend {
    least_conn;
    server rag-app-1:8080 max_fails=3 fail_timeout=30s;
    server rag-app-2:8080 max_fails=3 fail_timeout=30s;
    server rag-app-3:8080 max_fails=3 fail_timeout=30s backup;
}

server {
    listen 443 ssl http2;
    server_name rag-system.yourdomain.com;
    
    location / {
        proxy_pass http://rag_backend;
        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        
        # Health checks
        proxy_next_upstream error timeout invalid_header http_500 http_502 http_503;
    }
}
```

#### **Auto-Scaling**

```yaml
# Kubernetes HPA
apiVersion: autoscaling/v2
kind: HorizontalPodAutoscaler
metadata:
  name: rag-app-hpa
spec:
  scaleTargetRef:
    apiVersion: apps/v1
    kind: Deployment
    name: rag-app
  minReplicas: 2
  maxReplicas: 10
  metrics:
  - type: Resource
    resource:
      name: cpu
      target:
        type: Utilization
        averageUtilization: 70
  - type: Resource
    resource:
      name: memory
      target:
        type: Utilization
        averageUtilization: 80
```

### **Database Scaling**

#### **Read Replicas**

```csharp
// Multiple connection strings
public class DatabaseConnectionManager
{
    private readonly string _writeConnectionString;
    private readonly List<string> _readConnectionStrings;
    private int _readConnectionIndex = 0;

    public string GetWriteConnectionString() => _writeConnectionString;
    
    public string GetReadConnectionString()
    {
        var index = Interlocked.Increment(ref _readConnectionIndex) % _readConnectionStrings.Count;
        return _readConnectionStrings[index];
    }
}

// Read/Write splitting
services.AddDbContext<RAGDbContext>(options =>
    options.UseNpgsql(connectionManager.GetWriteConnectionString()));

services.AddDbContext<RAGReadOnlyDbContext>(options =>
    options.UseNpgsql(connectionManager.GetReadConnectionString()));
```

This production setup guide provides a comprehensive foundation for deploying and maintaining the RAG system in enterprise environments with high availability, security, and performance requirements.
