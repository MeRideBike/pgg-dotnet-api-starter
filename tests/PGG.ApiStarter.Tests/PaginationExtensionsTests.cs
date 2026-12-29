using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PGG.ApiStarter.Api.Data;
using PGG.ApiStarter.Api.Models;
using PGG.ApiStarter.Core.Data;
using Xunit;

namespace PGG.ApiStarter.Tests;

public sealed class PaginationExtensionsTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<StarterDbContext> _options;

    public PaginationExtensionsTests()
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
    public async Task PaginateAsync_EmptyQuery_ReturnsZeroMetadata()
    {
        await using var db = new StarterDbContext(_options);
        PagedResult<NoteItem> page = await db.Notes.OrderBy(n => n.Id).PaginateAsync(0, 500);

        Assert.Empty(page.Items);
        Assert.Equal(1, page.PageNumber);
        Assert.Equal(100, page.PageSize);
        Assert.Equal(0, page.TotalCount);
        Assert.Equal(0, page.TotalPages);
        Assert.False(page.HasPreviousPage);
        Assert.False(page.HasNextPage);
    }

    [Fact]
    public async Task PaginateAsync_ClampsBounds_AndNavigatesPages()
    {
        await using var db = new StarterDbContext(_options);
        DateTimeOffset start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        for (int i = 0; i < 25; i++)
        {
            db.Notes.Add(new NoteItem
            {
                Title = $"Note {i:D2}",
                Content = "Body",
                CreatedUtc = start.AddMinutes(i),
                UpdatedUtc = start.AddMinutes(i)
            });
        }

        await db.SaveChangesAsync();

        PagedResult<NoteItem> page2 = await db.Notes.OrderBy(n => n.Title).PaginateAsync(2, 10);
        Assert.Equal(10, page2.Items.Count);
        Assert.Equal("Note 10", page2.Items[0].Title);
        Assert.Equal(25, page2.TotalCount);
        Assert.Equal(3, page2.TotalPages);
        Assert.True(page2.HasPreviousPage);
        Assert.True(page2.HasNextPage);

        PagedResult<NoteItem> clampedLow = await db.Notes.OrderBy(n => n.Title).PaginateAsync(-5, 0);
        Assert.Equal(1, clampedLow.PageNumber);
        Assert.Equal(1, clampedLow.PageSize);
        Assert.Single(clampedLow.Items);

        PagedResult<NoteItem> clampedHigh = await db.Notes.OrderBy(n => n.Title).PaginateAsync(1, 500, maxPageSize: 20);
        Assert.Equal(20, clampedHigh.PageSize);
        Assert.Equal(20, clampedHigh.Items.Count);

        PagedResult<NoteItem> outOfRange = await db.Notes.OrderBy(n => n.Title).PaginateAsync(99, 10);
        Assert.Empty(outOfRange.Items);
        Assert.Equal(25, outOfRange.TotalCount);
        Assert.True(outOfRange.HasPreviousPage);
        Assert.False(outOfRange.HasNextPage);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => db.Notes.PaginateAsync(1, 10, maxPageSize: 0));
    }
}
