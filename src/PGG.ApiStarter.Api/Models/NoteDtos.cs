using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace PGG.ApiStarter.Api.Models;

public sealed class CreateNoteRequest
{
    [Required]
    [StringLength(120, MinimumLength = 1)]
    public string Title { get; set; } = string.Empty;

    [Required]
    [StringLength(4000, MinimumLength = 1)]
    public string Content { get; set; } = string.Empty;

    public List<string>? Tags { get; set; }
}

public sealed record NoteResponse(
    Guid Id,
    string Title,
    string Content,
    IReadOnlyList<string> Tags,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc)
{
    public static NoteResponse FromEntity(NoteItem item) =>
        new(item.Id, item.Title, item.Content, item.Tags, item.CreatedUtc, item.UpdatedUtc);
}

public sealed record HeartbeatSnapshot(string Service, int NotesCount, bool DbReady);

/// <summary>Compact JSON context used for database column persistence.</summary>
[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(List<string>))]
internal sealed partial class PersistenceJsonContext : JsonSerializerContext;

/// <summary>Indented JSON context used strictly for structured console logging.</summary>
[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(HeartbeatSnapshot))]
internal sealed partial class StarterJsonContext : JsonSerializerContext;
