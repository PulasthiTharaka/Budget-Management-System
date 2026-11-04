using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;
using TripFundPro.Application.Common;
using TripFundPro.Domain.Common;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Features.Members;

public sealed record MemberDto(
    Guid Id,
    Guid EventId,
    string DisplayName,
    string? Phone,
    string? Email,
    MemberRole Role,
    bool IsActive,
    bool HasAccount,
    ulong RowVersion);

/// <param name="LinkToAccount">If an account with <paramref name="Email"/> exists, link the member to it so they can sign in and see the event.</param>
public sealed record AddMemberRequest(
    string DisplayName,
    string? Phone = null,
    string? Email = null,
    MemberRole Role = MemberRole.Participant,
    bool LinkToAccount = true,
    Guid? Id = null);

public sealed record UpdateMemberRequest(
    string DisplayName,
    string? Phone,
    string? Email,
    MemberRole Role,
    bool IsActive,
    ulong? RowVersion = null);

public enum RemoveMemberOutcome
{
    /// <summary>Member had no transactions and was removed.</summary>
    Removed,
    /// <summary>Member has history, so they were deactivated to keep the books intact.</summary>
    Deactivated,
}

public interface IMemberService
{
    Task<IReadOnlyList<MemberDto>> ListAsync(Guid eventId, bool includeInactive = true, CancellationToken ct = default);
    Task<MemberDto> AddAsync(Guid eventId, AddMemberRequest request, CancellationToken ct = default);
    Task<MemberDto> UpdateAsync(Guid eventId, Guid memberId, UpdateMemberRequest request, CancellationToken ct = default);
    Task<RemoveMemberOutcome> RemoveAsync(Guid eventId, Guid memberId, CancellationToken ct = default);
}

internal sealed class MemberService(
    IAppDbContextFactory dbFactory,
    EventAccess access,
    IUserDirectory userDirectory,
    IValidator<AddMemberRequest> addValidator,
    IValidator<UpdateMemberRequest> updateValidator) : IMemberService
{
    public async Task<IReadOnlyList<MemberDto>> ListAsync(Guid eventId, bool includeInactive = true, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        await access.RequireMemberAsync(db, eventId, ct);

        return await db.EventMembers.AsNoTracking()
            .Where(m => m.EventId == eventId && (includeInactive || m.IsActive))
            .OrderByDescending(m => m.Role).ThenBy(m => m.DisplayName)
            .Select(m => new MemberDto(m.Id, m.EventId, m.DisplayName, m.Phone, m.Email, m.Role, m.IsActive, m.UserId != null, m.RowVersion))
            .ToListAsync(ct);
    }

    public async Task<MemberDto> AddAsync(Guid eventId, AddMemberRequest request, CancellationToken ct = default)
    {
        await addValidator.ValidateAndThrowAsync(request, ct);
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireOrganizerAsync(db, eventId, ct);
        ctx.Event.EnsureAcceptsSettlements();

        if (request.Id is { } clientId &&
            await db.EventMembers.IgnoreQueryFilters().FirstOrDefaultAsync(m => m.Id == clientId, ct) is { } existing)
        {
            if (existing.EventId != eventId) throw new ConflictException("A member with this id already exists.");
            return existing.ToDto();
        }

        var email = Normalize(request.Email);
        string? userId = null;
        if (request.LinkToAccount && email is not null)
        {
            userId = await userDirectory.FindUserIdByEmailAsync(email, ct);
            if (userId is not null && await db.EventMembers.AnyAsync(m => m.EventId == eventId && m.UserId == userId, ct))
                throw new ConflictException("This account is already a member of the event.");
        }

        var member = new EventMember
        {
            Id = request.Id ?? Guid.CreateVersion7(),
            EventId = eventId,
            UserId = userId,
            DisplayName = request.DisplayName.Trim(),
            Phone = request.Phone?.Trim(),
            Email = email,
            Role = request.Role,
        };
        db.EventMembers.Add(member);
        await db.SaveChangesAsync(ct);
        return member.ToDto();
    }

    public async Task<MemberDto> UpdateAsync(Guid eventId, Guid memberId, UpdateMemberRequest request, CancellationToken ct = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, ct);
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireOrganizerAsync(db, eventId, ct);
        ctx.Event.EnsureAcceptsSettlements();

        var member = await db.EventMembers.FirstOrDefaultAsync(m => m.Id == memberId && m.EventId == eventId, ct)
                     ?? throw new NotFoundException("Member", memberId);
        Concurrency.EnsureVersion(member, request.RowVersion);

        bool losesOrganizer = member.IsOrganizer && member.IsActive && (request.Role != MemberRole.Organizer || !request.IsActive);
        if (losesOrganizer) await EnsureAnotherOrganizerAsync(db, eventId, memberId, ct);

        var email = Normalize(request.Email);
        if (member.UserId is null && email is not null && email != member.Email)
        {
            var userId = await userDirectory.FindUserIdByEmailAsync(email, ct);
            if (userId is not null && !await db.EventMembers.AnyAsync(m => m.EventId == eventId && m.UserId == userId, ct))
                member.UserId = userId;
        }

        member.DisplayName = request.DisplayName.Trim();
        member.Phone = request.Phone?.Trim();
        member.Email = email;
        member.Role = request.Role;
        member.IsActive = request.IsActive;

        await db.SaveChangesAsync(ct);
        return member.ToDto();
    }

    public async Task<RemoveMemberOutcome> RemoveAsync(Guid eventId, Guid memberId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireOrganizerAsync(db, eventId, ct);
        ctx.Event.EnsureAcceptsSettlements();

        var member = await db.EventMembers.FirstOrDefaultAsync(m => m.Id == memberId && m.EventId == eventId, ct)
                     ?? throw new NotFoundException("Member", memberId);
        if (member.IsOrganizer && member.IsActive) await EnsureAnotherOrganizerAsync(db, eventId, memberId, ct);

        bool hasHistory =
            await db.Advances.AnyAsync(a => a.MemberId == memberId || a.ReceivedByMemberId == memberId, ct) ||
            await db.Expenses.AnyAsync(e => e.PayerMemberId == memberId, ct) ||
            await db.ExpenseSplits.AnyAsync(s => s.MemberId == memberId && !s.Expense!.IsDeleted, ct) ||
            await db.Settlements.AnyAsync(s => s.FromMemberId == memberId || s.ToMemberId == memberId, ct);

        if (hasHistory)
        {
            member.IsActive = false;
            await db.SaveChangesAsync(ct);
            return RemoveMemberOutcome.Deactivated;
        }

        db.EventMembers.Remove(member);
        await db.SaveChangesAsync(ct);
        return RemoveMemberOutcome.Removed;
    }

    private static async Task EnsureAnotherOrganizerAsync(IAppDbContext db, Guid eventId, Guid memberId, CancellationToken ct)
    {
        bool another = await db.EventMembers.AnyAsync(m =>
            m.EventId == eventId && m.Id != memberId && m.Role == MemberRole.Organizer && m.IsActive && m.UserId != null, ct);
        if (!another) throw new DomainException("An event needs at least one active organizer with an account.");
    }

    private static string? Normalize(string? email) =>
        string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();
}

internal static class MemberMappings
{
    public static MemberDto ToDto(this EventMember m) =>
        new(m.Id, m.EventId, m.DisplayName, m.Phone, m.Email, m.Role, m.IsActive, m.UserId != null, m.RowVersion);
}

public sealed class AddMemberValidator : AbstractValidator<AddMemberRequest>
{
    public AddMemberValidator()
    {
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Phone).MaximumLength(30);
        RuleFor(x => x.Email).EmailAddress().MaximumLength(256).When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.Role).IsInEnum();
    }
}

public sealed class UpdateMemberValidator : AbstractValidator<UpdateMemberRequest>
{
    public UpdateMemberValidator()
    {
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Phone).MaximumLength(30);
        RuleFor(x => x.Email).EmailAddress().MaximumLength(256).When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.Role).IsInEnum();
    }
}
