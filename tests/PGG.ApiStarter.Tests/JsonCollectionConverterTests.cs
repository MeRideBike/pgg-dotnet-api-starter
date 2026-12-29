using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PGG.ApiStarter.Api.Data;
using PGG.ApiStarter.Api.Models;
using PGG.ApiStarter.Core.Data;
using Xunit;

namespace PGG.ApiStarter.Tests;

[JsonSerializable(typeof(List<string>))]
internal sealed partial class TestJsonContext : JsonSerializerContext;

public sealed class JsonCollectionConverterTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<StarterDbContext> _options;

    public JsonCollectionConverterTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<StarterDbContext>()
            .UseSqlite(_connection)
            .Options;

        using var db = new StarterDbContext(_options);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task HasJsonCollectionConversion_TracksInPlaceMutations()
    {
        Guid id;
        await using (var db = new StarterDbContext(_options))
        {
            var note = new NoteItem
            {
                Title = "Tags",
                Content = "Change tracker test",
                Tags = ["alpha", "beta"],
                CreatedUtc = DateTimeOffset.UtcNow,
                UpdatedUtc = DateTimeOffset.UtcNow
            };
            db.Notes.Add(note);
            await db.SaveChangesAsync();
            id = note.Id;
        }

        // Mutate the existing List<string> instance in-place without reassigning the property.
        await using (var db = new StarterDbContext(_options))
        {
            NoteItem note = await db.Notes.SingleAsync(n => n.Id == id);
            note.Tags.Add("gamma");
            await db.SaveChangesAsync();
        }

        await using (var verify = new StarterDbContext(_options))
        {
            NoteItem note = await verify.Notes.AsNoTracking().SingleAsync(n => n.Id == id);
            Assert.Equal(["alpha", "beta", "gamma"], note.Tags);
        }
    }

    [Fact]
    public void Converter_HandlesEmptyAndWhitespaceJsonGracefully()
    {
        var converter = JsonCollectionConverter.CreateConverter(TestJsonContext.Default.ListString);
        var fromProvider = (Func<object?, object?>)converter.ConvertFromProvider;

        Assert.Empty((List<string>)fromProvider("")!);
        Assert.Empty((List<string>)fromProvider("   ")!);
        Assert.Empty((List<string>)fromProvider("null")!);
        Assert.Equal(["one", "two"], (List<string>)fromProvider("[\"one\",\"two\"]")!);
    }

    [Fact]
    public void Comparer_RespectsElementComparerAndCreatesIndependentSnapshot()
    {
        var comparer = JsonCollectionConverter.CreateComparer<string>(StringComparer.OrdinalIgnoreCase);

        var left = new List<string> { "TagA", "TagB" };
        var right = new List<string> { "taga", "tagb" };
        Assert.True(comparer.Equals(left, right));
        Assert.Equal(comparer.GetHashCode(left), comparer.GetHashCode(right));

        List<string> snapshot = comparer.Snapshot(left);
        left.Add("TagC");
        Assert.False(comparer.Equals(left, snapshot));

        Assert.True(comparer.Equals(null, comparer.Snapshot(null!)));
    }
}
