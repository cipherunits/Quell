using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Tests.Services;

[Collection("GlobalState")]
public class DiagramCacheServiceTests : IDisposable
{
    private readonly string _keyPrefix = $"diag_{Guid.NewGuid():N}_";

    public DiagramCacheServiceTests()
    {
        DiagramCacheService.Instance.ClearAll();
    }

    public void Dispose()
    {
        DiagramCacheService.Instance.ClearAll();
    }

    private static List<DiagramTableItem> CreateSampleTables() =>
    [
        new DiagramTableItem { TableName = "Users", Schema = "dbo", X = 10, Y = 20, Width = 260, Height = 180 },
        new DiagramTableItem { TableName = "Orders", Schema = "dbo", X = 300, Y = 40, Width = 260, Height = 200 }
    ];

    [Fact]
    public void Store_AndTryGet_ReturnsCachedDataCaseInsensitively()
    {
        var cache = DiagramCacheService.Instance;
        var key = _keyPrefix + "MainDb";

        cache.Store(key, "Main DB", DatabaseType.PostgreSQL, CreateSampleTables());

        Assert.True(cache.HasCache(key.ToLowerInvariant()));
        Assert.True(cache.TryGet(key.ToUpperInvariant(), out var data));
        Assert.NotNull(data);
        Assert.Equal("Main DB", data!.DatabaseTitle);
        Assert.Equal(DatabaseType.PostgreSQL, data.DatabaseType);
        Assert.Equal(2, data.TableCount);
        Assert.Contains("Users", data.KnownTableNames);
        Assert.Contains("Orders", data.KnownTableNames);
    }

    [Fact]
    public void Store_ClonesSourceItems_SoExternalMutationDoesNotAffectCache()
    {
        var cache = DiagramCacheService.Instance;
        var key = _keyPrefix + "CloneTest";
        var source = CreateSampleTables();

        cache.Store(key, "Test", DatabaseType.SQLite, source);
        source[0].X = 9999;

        Assert.True(cache.TryGet(key, out var data));
        Assert.Equal(10, data!.Tables[0].X);
    }

    [Fact]
    public void UpdateTablePositions_UpdatesCoordinatesInCache()
    {
        var cache = DiagramCacheService.Instance;
        var key = _keyPrefix + "Pos";
        cache.Store(key, "Pos", DatabaseType.MSSQL, CreateSampleTables());

        var moved = new[]
        {
            new DiagramTableItem { TableName = "Users", Schema = "dbo", X = 150, Y = 250, Width = 300, Height = 210 }
        };
        cache.UpdateTablePositions(key, moved);

        Assert.True(cache.TryGet(key, out var data));
        var users = data!.Tables.Single(t => t.TableName == "Users");
        Assert.Equal(150, users.X);
        Assert.Equal(250, users.Y);
        Assert.Equal(300, users.Width);
        Assert.Equal(210, users.Height);
    }

    [Fact]
    public void Invalidate_AndClearAll_RemoveEntries()
    {
        var cache = DiagramCacheService.Instance;
        var key1 = _keyPrefix + "One";
        var key2 = _keyPrefix + "Two";

        cache.Store(key1, "One", DatabaseType.SQLite, CreateSampleTables());
        cache.Store(key2, "Two", DatabaseType.SQLite, CreateSampleTables());

        Assert.True(cache.Invalidate(key1));
        Assert.False(cache.HasCache(key1));
        Assert.True(cache.HasCache(key2));
        Assert.False(cache.Invalidate(key1));

        cache.ClearAll();
        Assert.False(cache.HasCache(key2));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyOrWhitespaceKey_HandledGracefully(string key)
    {
        var cache = DiagramCacheService.Instance;

        cache.Store(key, "Empty", DatabaseType.SQLite, CreateSampleTables());
        Assert.False(cache.HasCache(key));
        Assert.False(cache.TryGet(key, out var data));
        Assert.Null(data);
        Assert.False(cache.Invalidate(key));
    }

    [Fact]
    public void IsStale_DetectsMissingCacheAddedOrRemovedTables()
    {
        var cache = DiagramCacheService.Instance;
        var key = _keyPrefix + "Stale";

        Assert.True(cache.IsStale(key, ["Users"]));

        cache.Store(key, "Stale", DatabaseType.SQLite, CreateSampleTables());

        Assert.False(cache.IsStale(key, ["users", "ORDERS"]));
        Assert.True(cache.IsStale(key, ["Users"]));
        Assert.True(cache.IsStale(key, ["Users", "Orders", "Products"]));
        Assert.True(cache.IsStale(key, ["Users", "Payments"]));
    }
}
