using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RAGAdminPanel.Data;
using RAGAdminPanel.Data.Entities;
using RAGAdminPanel.Models;
using RAGAdminPanel.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using System.Reflection;

namespace RAGAdminPanel.Tests;

public class VectorStoreServiceTests
{
    private static float[] InvokeNormalize(float[] source)
    {
        var mi = typeof(VectorStoreService).GetMethod("NormalizeToStorageDimension", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (float[])mi.Invoke(null, new object[] { source })!;
    }

    private static float[] InvokeTrim(float[] stored, int originalDim)
    {
        var mi = typeof(VectorStoreService).GetMethod("TrimToOriginalDimension", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (float[])mi.Invoke(null, new object[] { stored, originalDim })!;
    }

    [Fact]
    public void Normalize_Pads_To_1536_When_Shorter()
    {
        var original = Enumerable.Repeat(0.1f, 384).ToArray();
        var normalized = InvokeNormalize(original);
        Assert.Equal(1536, normalized.Length);
        Assert.True(normalized.Take(384).SequenceEqual(original));
        Assert.True(normalized.Skip(384).All(v => v == 0f));
    }

    [Fact]
    public void Normalize_Trims_When_Longer()
    {
        var original = Enumerable.Range(0, 2000).Select(i => (float)i).ToArray();
        var normalized = InvokeNormalize(original);
        Assert.Equal(1536, normalized.Length);
        Assert.True(normalized.SequenceEqual(original.Take(1536)));
    }

    [Fact]
    public void Trim_Restores_Original_Length()
    {
        var stored = new float[1536];
        for (int i = 0; i < 384; i++) stored[i] = 0.5f;
        var trimmed = InvokeTrim(stored, 384);
        Assert.Equal(384, trimmed.Length);
        Assert.True(trimmed.All(v => v == 0.5f));
    }

    [Fact]
    public void RAGDbContext_Model_Builds_With_Embedding_Ignored_InMemory()
    {
        var options = new DbContextOptionsBuilder<RAGDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        using var db = new RAGDbContext(options);
        // EF InMemory nie wspiera Pgvector.Vector; upewnij się, że można uzyskać DbSety
        var docs = db.Documents;
        var embs = db.DocumentEmbeddings;
        Assert.NotNull(docs);
        Assert.NotNull(embs);
    }
}


