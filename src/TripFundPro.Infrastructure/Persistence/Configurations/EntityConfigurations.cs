using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripFundPro.Domain.Entities;
using TripFundPro.Infrastructure.Identity;

namespace TripFundPro.Infrastructure.Persistence.Configurations;

// Delete behaviour: everything is soft-deleted, so FKs are Restrict (also avoids SQL Server "multiple cascade paths").
// The only hard cascades are Expense → ExpenseSplit / ExpenseItem, because those rows are replaced on every edit.
// Indexes: (EventId, RowVersion) on every event-owned table serves both "list by event" and the sync delta query.

public sealed class EventConfiguration : BaseEntityConfiguration<Event>
{
    protected override void ConfigureEntity(EntityTypeBuilder<Event> b)
    {
        b.ToTable("Events", t =>
        {
            t.HasCheckConstraint("CK_Events_Budget", "[Budget] IS NULL OR [Budget] >= 0");
            t.HasCheckConstraint("CK_Events_Dates", "[EndDate] IS NULL OR [EndDate] >= [StartDate]");
        });
        b.Property(e => e.Title).HasMaxLength(150).IsRequired();
        b.Property(e => e.Description).HasMaxLength(2000);
        b.Property(e => e.Currency).HasMaxLength(3).IsUnicode(false).IsFixedLength().IsRequired();
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        b.Ignore(e => e.IsLocked);
        b.Ignore(e => e.AcceptsSpending);

        b.HasIndex(e => e.RowVersion);
        b.HasIndex(e => new { e.Status, e.StartDate });
    }
}

public sealed class EventMemberConfiguration : BaseEntityConfiguration<EventMember>
{
    protected override void ConfigureEntity(EntityTypeBuilder<EventMember> b)
    {
        b.ToTable("EventMembers");
        b.Property(m => m.DisplayName).HasMaxLength(100).IsRequired();
        b.Property(m => m.Phone).HasMaxLength(30);
        b.Property(m => m.Email).HasMaxLength(256);
        b.Property(m => m.UserId).HasMaxLength(450);
        b.Property(m => m.Role).HasConversion<string>().HasMaxLength(20);
        b.Ignore(m => m.IsOrganizer);

        b.HasOne(m => m.Event).WithMany(e => e.Members).HasForeignKey(m => m.EventId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Restrict);

        // A user can be a member of an event only once (guests have no UserId and are not constrained).
        b.HasIndex(m => new { m.EventId, m.UserId }).IsUnique().HasFilter("[UserId] IS NOT NULL AND [IsDeleted] = 0");
        b.HasIndex(m => new { m.UserId, m.IsActive });
        b.HasIndex(m => new { m.EventId, m.RowVersion });
    }
}

public sealed class AdvanceConfiguration : BaseEntityConfiguration<Advance>
{
    protected override void ConfigureEntity(EntityTypeBuilder<Advance> b)
    {
        b.ToTable("Advances", t => t.HasCheckConstraint("CK_Advances_Amount", "[Amount] > 0"));
        b.Property(a => a.Type).HasConversion<string>().HasMaxLength(20);
        b.Property(a => a.PaymentMethod).HasConversion<string>().HasMaxLength(20);
        b.Property(a => a.Reference).HasMaxLength(100);
        b.Property(a => a.Notes).HasMaxLength(1000);
        b.Ignore(a => a.SignedAmount);

        b.HasOne(a => a.Event).WithMany(e => e.Advances).HasForeignKey(a => a.EventId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(a => a.Member).WithMany().HasForeignKey(a => a.MemberId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(a => a.ReceivedByMember).WithMany().HasForeignKey(a => a.ReceivedByMemberId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(a => new { a.EventId, a.Date });
        b.HasIndex(a => new { a.EventId, a.RowVersion });
    }
}

public sealed class ExpenseCategoryConfiguration : BaseEntityConfiguration<ExpenseCategory>
{
    protected override void ConfigureEntity(EntityTypeBuilder<ExpenseCategory> b)
    {
        b.ToTable("ExpenseCategories");
        b.Property(c => c.Name).HasMaxLength(60).IsRequired();
        b.Property(c => c.Icon).HasMaxLength(50).IsUnicode(false);
        b.Property(c => c.Color).HasMaxLength(9).IsUnicode(false);
        b.Property(c => c.Description).HasMaxLength(300);
        b.HasIndex(c => c.Name).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(c => c.RowVersion);

        b.HasData(CategorySeed.All);
    }
}

public sealed class ExpenseConfiguration : BaseEntityConfiguration<Expense>
{
    protected override void ConfigureEntity(EntityTypeBuilder<Expense> b)
    {
        b.ToTable("Expenses", t =>
        {
            t.HasCheckConstraint("CK_Expenses_Amount", "[TotalAmount] > 0");
            t.HasCheckConstraint("CK_Expenses_OriginalAmount", "[OriginalAmount] > 0");
            t.HasCheckConstraint("CK_Expenses_ExchangeRate", "[ExchangeRate] > 0");
        });
        b.Property(e => e.Title).HasMaxLength(150).IsRequired();
        b.Property(e => e.CurrencyCode).HasMaxLength(3).IsUnicode(false).IsFixedLength().IsRequired();
        b.Property(e => e.ExchangeRate).HasPrecision(18, 8);
        b.Property(e => e.Notes).HasMaxLength(2000);
        b.Property(e => e.SplitType).HasConversion<string>().HasMaxLength(20);

        b.HasOne(e => e.Event).WithMany(ev => ev.Expenses).HasForeignKey(e => e.EventId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.PayerMember).WithMany().HasForeignKey(e => e.PayerMemberId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Category).WithMany().HasForeignKey(e => e.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(e => e.Splits).WithOne(s => s.Expense).HasForeignKey(s => s.ExpenseId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.Items).WithOne(i => i.Expense).HasForeignKey(i => i.ExpenseId).OnDelete(DeleteBehavior.Cascade);

        b.HasIndex(e => new { e.EventId, e.ExpenseDate });
        b.HasIndex(e => new { e.EventId, e.CategoryId });
        b.HasIndex(e => new { e.EventId, e.PayerMemberId });
        b.HasIndex(e => new { e.EventId, e.RowVersion });
    }
}

public sealed class ExpenseSplitConfiguration : IEntityTypeConfiguration<ExpenseSplit>
{
    public void Configure(EntityTypeBuilder<ExpenseSplit> b)
    {
        b.ToTable("ExpenseSplits", t =>
        {
            t.HasCheckConstraint("CK_ExpenseSplits_Share", "[ShareAmount] >= 0");
            t.HasCheckConstraint("CK_ExpenseSplits_OriginalShare", "[OriginalShareAmount] >= 0");
        });
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Property(s => s.Percentage).HasPrecision(9, 4);
        b.Property(s => s.Units).HasPrecision(9, 4);
        b.Property(s => s.Notes).HasMaxLength(200);

        b.HasOne(s => s.Member).WithMany().HasForeignKey(s => s.MemberId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(s => new { s.ExpenseId, s.MemberId }).IsUnique();
        b.HasIndex(s => s.MemberId);

        // Splits of a soft-deleted expense are hidden together with it.
        b.HasQueryFilter(s => !s.Expense!.IsDeleted);
    }
}

public sealed class ExpenseItemConfiguration : IEntityTypeConfiguration<ExpenseItem>
{
    public void Configure(EntityTypeBuilder<ExpenseItem> b)
    {
        b.ToTable("ExpenseItems", t => t.HasCheckConstraint("CK_ExpenseItems_Amount", "[Amount] > 0"));
        b.HasKey(i => i.Id);
        b.Property(i => i.Id).ValueGeneratedNever();
        b.Property(i => i.Name).HasMaxLength(150).IsRequired();

        // A primitive collection: EF Core stores it as a JSON array in nvarchar(max). Members are checked by the
        // service when the expense is saved.
        b.Property(i => i.MemberIds).IsRequired();

        b.HasIndex(i => new { i.ExpenseId, i.SortOrder });
        b.HasQueryFilter(i => !i.Expense!.IsDeleted);
    }
}

public sealed class SettlementConfiguration : BaseEntityConfiguration<Settlement>
{
    protected override void ConfigureEntity(EntityTypeBuilder<Settlement> b)
    {
        b.ToTable("Settlements", t =>
        {
            t.HasCheckConstraint("CK_Settlements_Amount", "[Amount] > 0");
            t.HasCheckConstraint("CK_Settlements_Parties", "[FromMemberId] <> [ToMemberId]");
        });
        b.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(s => s.PaymentMethod).HasConversion<string>().HasMaxLength(20);
        b.Property(s => s.PaymentReference).HasMaxLength(100);
        b.Property(s => s.Notes).HasMaxLength(1000);
        b.Property(s => s.ConfirmedBy).HasMaxLength(450);
        b.Property(s => s.DisputeReason).HasMaxLength(500);
        b.Ignore(s => s.IsSettled);

        b.HasOne(s => s.Event).WithMany(e => e.Settlements).HasForeignKey(s => s.EventId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(s => s.FromMember).WithMany().HasForeignKey(s => s.FromMemberId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(s => s.ToMember).WithMany().HasForeignKey(s => s.ToMemberId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(s => new { s.EventId, s.Status });
        b.HasIndex(s => new { s.EventId, s.RowVersion });
    }
}

public sealed class ReceiptAttachmentConfiguration : BaseEntityConfiguration<ReceiptAttachment>
{
    protected override void ConfigureEntity(EntityTypeBuilder<ReceiptAttachment> b)
    {
        b.ToTable("Receipts", t => t.HasCheckConstraint("CK_Receipts_SingleTarget",
            "(CASE WHEN [ExpenseId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [AdvanceId] IS NULL THEN 0 ELSE 1 END + " +
            "CASE WHEN [SettlementId] IS NULL THEN 0 ELSE 1 END) = 1"));
        b.Property(r => r.Target).HasConversion<string>().HasMaxLength(20);
        b.Property(r => r.FileName).HasMaxLength(255).IsRequired();
        b.Property(r => r.ContentType).HasMaxLength(100).IsUnicode(false).IsRequired();
        b.Property(r => r.StorageKey).HasMaxLength(400).IsUnicode(false).IsRequired();
        b.Ignore(r => r.TargetId);

        b.HasOne<Event>().WithMany().HasForeignKey(r => r.EventId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(r => r.Expense).WithMany(e => e.Receipts).HasForeignKey(r => r.ExpenseId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(r => r.Advance).WithMany(a => a.Receipts).HasForeignKey(r => r.AdvanceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(r => r.Settlement).WithMany(s => s.Receipts).HasForeignKey(r => r.SettlementId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(r => new { r.EventId, r.RowVersion });
    }
}

public sealed class EventCategoryBudgetConfiguration : BaseEntityConfiguration<EventCategoryBudget>
{
    protected override void ConfigureEntity(EntityTypeBuilder<EventCategoryBudget> b)
    {
        b.ToTable("EventCategoryBudgets", t => t.HasCheckConstraint("CK_EventCategoryBudgets_Amount", "[Amount] >= 0"));

        b.HasOne(x => x.Event).WithMany(e => e.CategoryBudgets).HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);

        // One live cap per category per event; a soft-deleted cap can be re-created.
        b.HasIndex(x => new { x.EventId, x.CategoryId }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => new { x.EventId, x.RowVersion });
    }
}

public sealed class PaymentDetailConfiguration : BaseEntityConfiguration<PaymentDetail>
{
    protected override void ConfigureEntity(EntityTypeBuilder<PaymentDetail> b)
    {
        b.ToTable("PaymentDetails", t => t.HasCheckConstraint("CK_PaymentDetails_SingleOwner",
            "(CASE WHEN [UserId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [EventMemberId] IS NULL THEN 0 ELSE 1 END) = 1"));
        b.Property(p => p.UserId).HasMaxLength(450);
        b.Property(p => p.Type).HasConversion<string>().HasMaxLength(20);
        b.Property(p => p.Label).HasMaxLength(60).IsRequired();
        b.Property(p => p.AccountName).HasMaxLength(100);
        b.Property(p => p.AccountIdentifier).HasMaxLength(100).IsRequired();
        b.Property(p => p.BankName).HasMaxLength(100);
        b.Property(p => p.BranchOrSwift).HasMaxLength(100);
        b.Property(p => p.Notes).HasMaxLength(300);
        b.Property(p => p.QrStorageKey).HasMaxLength(400).IsUnicode(false);
        b.Property(p => p.QrContentType).HasMaxLength(100).IsUnicode(false);

        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(p => p.EventMember).WithMany().HasForeignKey(p => p.EventMemberId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(p => p.UserId).HasFilter("[UserId] IS NOT NULL");
        b.HasIndex(p => p.EventMemberId).HasFilter("[EventMemberId] IS NOT NULL");
        b.HasIndex(p => p.RowVersion);
    }
}

public sealed class EventShareLinkConfiguration : BaseEntityConfiguration<EventShareLink>
{
    protected override void ConfigureEntity(EntityTypeBuilder<EventShareLink> b)
    {
        b.ToTable("EventShareLinks");
        b.Property(l => l.TokenHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        b.Property(l => l.Label).HasMaxLength(100);

        b.HasOne(l => l.Event).WithMany().HasForeignKey(l => l.EventId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(l => l.TokenHash).IsUnique();
        b.HasIndex(l => new { l.EventId, l.RowVersion });
    }
}

public sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.ToTable("AuditLogs");
        b.Property(a => a.EntityName).HasMaxLength(100).IsUnicode(false);
        b.Property(a => a.EntityId).HasMaxLength(64).IsUnicode(false);
        b.Property(a => a.Action).HasMaxLength(20).IsUnicode(false);
        b.Property(a => a.UserId).HasMaxLength(450);
        b.HasIndex(a => new { a.EventId, a.Timestamp });
        b.HasIndex(a => new { a.EntityName, a.EntityId });
    }
}

public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.ToTable("RefreshTokens");
        b.Property(t => t.Id).ValueGeneratedNever();
        b.Property(t => t.TokenHash).HasMaxLength(64).IsUnicode(false);
        b.Property(t => t.ReplacedByHash).HasMaxLength(64).IsUnicode(false);
        b.Property(t => t.DeviceName).HasMaxLength(100);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(t => t.TokenHash).IsUnique();
        b.HasIndex(t => new { t.UserId, t.FamilyId });
    }
}

public sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> b) => b.Property(u => u.DisplayName).HasMaxLength(100);
}
