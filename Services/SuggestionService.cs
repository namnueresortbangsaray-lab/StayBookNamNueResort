using Microsoft.EntityFrameworkCore;
using StayBook.Context;
using StayBook.Helpers.Http;
using StayBook.Models.Dtos;
using StayBook.Models.Entities;
using StayBook.Services.Errors;
using StayBook.Services.Validation;

namespace StayBook.Services;

/// <summary>
/// "บอกเราหน่อย": staff send ideas or problems to the administrators. Everyone sees their own messages; admins see all
/// and mark them read or done. Audited like every other write.
/// </summary>
public sealed class SuggestionService(AppDbContext db, AuditService audit)
{
    public const string NotFound = "ไม่พบข้อความ";

    public async Task<IReadOnlyList<SuggestionDto>> ListAsync(Actor actor, CancellationToken cancellationToken)
    {
        var query = db.Suggestions.AsNoTracking();
        if (actor.Role != Roles.Admin)
        {
            query = query.Where(s => s.UserId == actor.Id);
        }

        return await query
            .Join(db.Users.IgnoreQueryFilters(), s => s.UserId, u => u.Id, (s, u) => new { s, u.Name })
            .OrderByDescending(x => x.s.CreatedAt)
            .Select(x => new SuggestionDto(x.s.Id, x.s.Kind, x.s.Message, x.s.Status, x.s.UserId, x.Name, x.s.CreatedAt, x.s.UpdatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<SuggestionDto> CreateAsync(RequestInput input, Actor actor, CancellationToken cancellationToken)
    {
        var data = SuggestionRequest.Validate(input);
        var suggestion = new Suggestion { Id = Guid.NewGuid(), UserId = actor.Id, Kind = data.Kind, Message = data.Message };
        db.Suggestions.Add(suggestion);
        await db.SaveChangesAsync(cancellationToken);
        var dto = ToDto(suggestion, actor.Name);
        await audit.RecordAsync("create", "suggestion", suggestion.Id, null, dto, actor, cancellationToken);
        return dto;
    }

    public async Task<SuggestionDto> SetStatusAsync(string id, RequestInput input, Actor actor, CancellationToken cancellationToken)
    {
        var status = SuggestionRequest.ValidateStatus(input);
        var suggestion = (Guid.TryParse(id, out var key) ? await db.Suggestions.FirstOrDefaultAsync(s => s.Id == key, cancellationToken) : null)
            ?? throw new NotFoundException(NotFound);
        var sender = await db.Users.IgnoreQueryFilters().Where(u => u.Id == suggestion.UserId).Select(u => u.Name).FirstOrDefaultAsync(cancellationToken) ?? string.Empty;
        var before = ToDto(suggestion, sender);
        suggestion.Status = status;
        await db.SaveChangesAsync(cancellationToken);
        var after = ToDto(suggestion, sender);
        await audit.RecordAsync("update", "suggestion", suggestion.Id, before, after, actor, cancellationToken);
        return after;
    }

    private static SuggestionDto ToDto(Suggestion s, string userName) =>
        new(s.Id, s.Kind, s.Message, s.Status, s.UserId, userName, s.CreatedAt, s.UpdatedAt);
}
