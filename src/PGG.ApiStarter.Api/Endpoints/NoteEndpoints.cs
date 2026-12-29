using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using PGG.ApiStarter.Api.Data;
using PGG.ApiStarter.Api.Hosting;
using PGG.ApiStarter.Api.Models;
using PGG.ApiStarter.Core.Data;
using PGG.ApiStarter.Core.Email;
using PGG.ApiStarter.Core.Web;

namespace PGG.ApiStarter.Api.Endpoints;

public static partial class NoteEndpoints
{
    private const int MaxRawTags = 64;
    private const int MaxTags = 10;
    private const int MaxTagLength = 32;

    public static IEndpointRouteBuilder MapNoteEndpoints(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        // NOTE: Anonymous demo CRUD for zero-friction local evaluation.
        // In production services, attach .RequireAuthorization(Policies.ApiRead / Policies.ApiWrite).
        RouteGroupBuilder group = routes.MapGroup("/api/notes")
            .RequireCors(Bootstrap.SpaCorsPolicy)
            .WithTags("Notes");

        group.MapGet("/", ListNotesAsync)
            .RequireRateLimiting(Policies.RateLimits.ReadStandard);

        group.MapGet("/{id:guid}", GetNoteAsync)
            .RequireRateLimiting(Policies.RateLimits.ReadStandard);

        group.MapPost("/", CreateNoteAsync)
            .RequireRateLimiting(Policies.RateLimits.WriteTight);

        group.MapDelete("/{id:guid}", DeleteNoteAsync)
            .RequireRateLimiting(Policies.RateLimits.WriteTight);

        return routes;
    }

    private static async Task<IResult> ListNotesAsync(
        StarterDbContext db,
        HttpContext httpContext,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        IQueryable<NoteResponse> query = db.Notes
            .AsNoTracking()
            .OrderByDescending(n => n.CreatedUtc)
            .ThenBy(n => n.Id)
            .Select(n => new NoteResponse(n.Id, n.Title, n.Content, n.Tags, n.CreatedUtc, n.UpdatedUtc));

        PagedResult<NoteResponse> paged = await query.PaginateAsync(page, pageSize, PaginationExtensions.DefaultMaxPageSize, ct).ConfigureAwait(false);
        string? corrId = GetCorrelationId(httpContext);
        return Results.Ok(ApiResponse.Ok(paged, correlationId: corrId));
    }

    private static async Task<IResult> GetNoteAsync(
        Guid id,
        StarterDbContext db,
        HttpContext httpContext,
        CancellationToken ct)
    {
        string? corrId = GetCorrelationId(httpContext);
        NoteItem? note = await db.Notes.AsNoTracking().FirstOrDefaultAsync(n => n.Id == id, ct).ConfigureAwait(false);
        if (note is null)
            return Results.NotFound(ApiResponse.Fail("Note not found.", corrId));

        return Results.Ok(ApiResponse.Ok(NoteResponse.FromEntity(note), correlationId: corrId));
    }

    private static async Task<IResult> CreateNoteAsync(
        CreateNoteRequest request,
        StarterDbContext db,
        IEmailService emailService,
        IOptions<NotificationOptions> notificationOptions,
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory,
        HttpContext httpContext,
        CancellationToken ct)
    {
        string? corrId = GetCorrelationId(httpContext);
        var validationResults = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), validationResults, validateAllProperties: true)
            || string.IsNullOrWhiteSpace(request.Title)
            || string.IsNullOrWhiteSpace(request.Content))
        {
            string message = validationResults.Count > 0
                ? string.Join("; ", validationResults.Select(r => r.ErrorMessage))
                : "Title and Content are required.";
            return Results.BadRequest(ApiResponse.Fail(message, corrId));
        }

        string trimmedTitle = request.Title.Trim();
        if (ContainsUnsafeTitleChars(trimmedTitle))
        {
            return Results.BadRequest(ApiResponse.Fail("Title must not contain control or bidirectional formatting characters.", corrId));
        }

        if (!TryNormalizeTags(request.Tags, out List<string> tags, out string? tagError))
        {
            return Results.BadRequest(ApiResponse.Fail(tagError!, corrId));
        }

        // Generate the entity ID outside the retry delegate and provide verifySucceeded so a lost-ACK
        // commit under EnableRetryOnFailure cannot produce duplicate rows.
        Guid noteId = Guid.NewGuid();
        DateTimeOffset now = timeProvider.GetUtcNow();
        NoteItem created = await db.InRetryableTransactionAutoCommitAsync(
            async (ctx, token) =>
            {
                // Always clear tracked entities before (re)running so a retry after SaveChangesAsync
                // succeeded (marking item Unchanged) cannot throw on duplicate tracked key.
                ctx.ChangeTracker.Clear();

                var item = new NoteItem
                {
                    Id = noteId,
                    Title = trimmedTitle,
                    Content = request.Content.Trim(),
                    Tags = tags,
                    CreatedUtc = now,
                    UpdatedUtc = now
                };

                ctx.Notes.Add(item);
                await ctx.SaveChangesAsync(token).ConfigureAwait(false);
                return item;
            },
            verifySucceeded: async (ctx, token) =>
            {
                NoteItem? persisted = await ctx.Notes.AsNoTracking().FirstOrDefaultAsync(n => n.Id == noteId, token).ConfigureAwait(false);
                return persisted is null ? new ExecutionResult<NoteItem>(false, default!) : new ExecutionResult<NoteItem>(true, persisted);
            },
            cancellationToken: ct).ConfigureAwait(false);

        // Send only to an operator-configured address (never an untrusted anonymous request recipient).
        // Treat post-commit email delivery as best-effort so transient SMTP failures do not return 500
        // and induce duplicate retries; use a transactional outbox for guaranteed delivery.
        string notifyRecipient = notificationOptions.Value.NoteCreatedRecipient;
        if (!string.IsNullOrWhiteSpace(notifyRecipient))
        {
            try
            {
                await emailService.SendAsync(
                    notifyRecipient.Trim(),
                    $"Note created: {created.Title}",
                    $"Note ID: {created.Id}\nTags: {string.Join(", ", created.Tags)}",
                    ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                ILogger log = loggerFactory.CreateLogger("NoteEndpoints");
                LogNotificationFailed(log, ex, created.Id, corrId ?? string.Empty);
            }
        }

        NoteResponse dto = NoteResponse.FromEntity(created);
        return Results.Created($"/api/notes/{dto.Id}", ApiResponse.Ok(dto, correlationId: corrId));
    }

    private static async Task<IResult> DeleteNoteAsync(
        Guid id,
        StarterDbContext db,
        HttpContext httpContext,
        CancellationToken ct)
    {
        string? corrId = GetCorrelationId(httpContext);
        bool deleted = await db.InRetryableTransactionAutoCommitAsync(
            async (ctx, token) =>
            {
                ctx.ChangeTracker.Clear();

                NoteItem? existing = await ctx.Notes.FirstOrDefaultAsync(n => n.Id == id, token).ConfigureAwait(false);
                if (existing is null)
                    return false;

                ctx.Notes.Remove(existing);
                await ctx.SaveChangesAsync(token).ConfigureAwait(false);
                return true;
            },
            ct).ConfigureAwait(false);

        return deleted
            ? Results.Ok(ApiResponse.Ok(new { id }, correlationId: corrId))
            : Results.NotFound(ApiResponse.Fail("Note not found.", corrId));
    }

    private static bool ContainsUnsafeTitleChars(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsControl(c) || c is '\u061C' or '\u200E' or '\u200F' or '\u2028' or '\u2029'
                or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069'))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryNormalizeTags(List<string>? rawTags, out List<string> normalized, out string? error)
    {
        normalized = [];
        error = null;

        if (rawTags is null || rawTags.Count == 0)
            return true;

        if (rawTags.Count > MaxRawTags)
        {
            error = $"At most {MaxRawTags} tag entries may be submitted per request.";
            return false;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? raw in rawTags)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            string trimmed = raw.Trim();
            if (trimmed.Length > MaxTagLength)
            {
                error = $"Each tag must be at most {MaxTagLength} characters.";
                return false;
            }

            if (seen.Add(trimmed))
            {
                normalized.Add(trimmed);
                if (normalized.Count > MaxTags)
                {
                    error = $"At most {MaxTags} tags are allowed per note.";
                    return false;
                }
            }
        }

        return true;
    }

    private static string? GetCorrelationId(HttpContext context) =>
        context.Items[CorrelationScopeMiddleware.ItemKey] as string;

    [LoggerMessage(EventId = 3301, Level = LogLevel.Warning, Message = "Post-commit note notification failed for noteId={NoteId} corrId={CorrId}.")]
    private static partial void LogNotificationFailed(ILogger logger, Exception ex, Guid noteId, string corrId);
}
