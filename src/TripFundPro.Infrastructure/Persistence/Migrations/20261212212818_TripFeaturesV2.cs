using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TripFundPro.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TripFeaturesV2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Settlements_EventId_IsSettled",
                table: "Settlements");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ConfirmedAt",
                table: "Settlements",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConfirmedBy",
                table: "Settlements",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DisputeReason",
                table: "Settlements",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "Settlements",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Pending");

            migrationBuilder.AddColumn<decimal>(
                name: "OriginalShareAmount",
                table: "ExpenseSplits",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "CurrencyCode",
                table: "Expenses",
                type: "char(3)",
                unicode: false,
                fixedLength: true,
                maxLength: 3,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<decimal>(
                name: "ExchangeRate",
                table: "Expenses",
                type: "decimal(18,8)",
                precision: 18,
                scale: 8,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "OriginalAmount",
                table: "Expenses",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            // Backfill existing rows before the new check constraints are added. Each UPDATE runs through EXEC so it
            // compiles after the ALTER TABLEs above, also when the generated script is run as one batch.
            // Settlements: the old "paid" flag becomes Confirmed (those rows already counted toward balances); the
            // rest stay Pending. Confirmation is attributed to whoever last edited the row.
            migrationBuilder.Sql(@"
EXEC(N'UPDATE [Settlements]
SET [Status] = ''Confirmed'',
    [ConfirmedAt] = COALESCE([UpdatedAt], [CreatedAt]),
    [ConfirmedBy] = COALESCE([UpdatedBy], [CreatedBy])
WHERE [IsSettled] = 1;');");

            // Every expense so far was in the event currency at a rate of 1.
            migrationBuilder.Sql(@"
EXEC(N'UPDATE x
SET x.[CurrencyCode] = e.[Currency],
    x.[OriginalAmount] = x.[TotalAmount],
    x.[ExchangeRate] = 1
FROM [Expenses] AS x
INNER JOIN [Events] AS e ON e.[Id] = x.[EventId];');");

            migrationBuilder.Sql("EXEC(N'UPDATE [ExpenseSplits] SET [OriginalShareAmount] = [ShareAmount];');");

            migrationBuilder.DropColumn(
                name: "IsSettled",
                table: "Settlements");

            migrationBuilder.CreateTable(
                name: "EventCategoryBudgets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EventCategoryBudgets", x => x.Id);
                    table.CheckConstraint("CK_EventCategoryBudgets_Amount", "[Amount] >= 0");
                    table.ForeignKey(
                        name: "FK_EventCategoryBudgets_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EventCategoryBudgets_ExpenseCategories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "ExpenseCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EventShareLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TokenHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    Label = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RevokedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastAccessedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    AccessCount = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EventShareLinks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EventShareLinks_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExpenseItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExpenseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    MemberIds = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExpenseItems", x => x.Id);
                    table.CheckConstraint("CK_ExpenseItems_Amount", "[Amount] > 0");
                    table.ForeignKey(
                        name: "FK_ExpenseItems_Expenses_ExpenseId",
                        column: x => x.ExpenseId,
                        principalTable: "Expenses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PaymentDetails",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    EventMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Label = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    AccountName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    AccountIdentifier = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    BankName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    BranchOrSwift = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    QrStorageKey = table.Column<string>(type: "varchar(400)", unicode: false, maxLength: 400, nullable: true),
                    QrContentType = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: true),
                    IsPreferred = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentDetails", x => x.Id);
                    table.CheckConstraint("CK_PaymentDetails_SingleOwner", "(CASE WHEN [UserId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [EventMemberId] IS NULL THEN 0 ELSE 1 END) = 1");
                    table.ForeignKey(
                        name: "FK_PaymentDetails_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentDetails_EventMembers_EventMemberId",
                        column: x => x.EventMemberId,
                        principalTable: "EventMembers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Settlements_EventId_Status",
                table: "Settlements",
                columns: new[] { "EventId", "Status" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExpenseSplits_OriginalShare",
                table: "ExpenseSplits",
                sql: "[OriginalShareAmount] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Expenses_ExchangeRate",
                table: "Expenses",
                sql: "[ExchangeRate] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Expenses_OriginalAmount",
                table: "Expenses",
                sql: "[OriginalAmount] > 0");

            migrationBuilder.CreateIndex(
                name: "IX_EventCategoryBudgets_CategoryId",
                table: "EventCategoryBudgets",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_EventCategoryBudgets_EventId_CategoryId",
                table: "EventCategoryBudgets",
                columns: new[] { "EventId", "CategoryId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_EventCategoryBudgets_EventId_RowVersion",
                table: "EventCategoryBudgets",
                columns: new[] { "EventId", "RowVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_EventShareLinks_EventId_RowVersion",
                table: "EventShareLinks",
                columns: new[] { "EventId", "RowVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_EventShareLinks_TokenHash",
                table: "EventShareLinks",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseItems_ExpenseId_SortOrder",
                table: "ExpenseItems",
                columns: new[] { "ExpenseId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentDetails_EventMemberId",
                table: "PaymentDetails",
                column: "EventMemberId",
                filter: "[EventMemberId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentDetails_RowVersion",
                table: "PaymentDetails",
                column: "RowVersion");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentDetails_UserId",
                table: "PaymentDetails",
                column: "UserId",
                filter: "[UserId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EventCategoryBudgets");

            migrationBuilder.DropTable(
                name: "EventShareLinks");

            migrationBuilder.DropTable(
                name: "ExpenseItems");

            migrationBuilder.DropTable(
                name: "PaymentDetails");

            migrationBuilder.DropIndex(
                name: "IX_Settlements_EventId_Status",
                table: "Settlements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExpenseSplits_OriginalShare",
                table: "ExpenseSplits");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Expenses_ExchangeRate",
                table: "Expenses");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Expenses_OriginalAmount",
                table: "Expenses");

            migrationBuilder.AddColumn<bool>(
                name: "IsSettled",
                table: "Settlements",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Only confirmed payments counted toward balances, which is what IsSettled = 1 meant before.
            migrationBuilder.Sql("EXEC(N'UPDATE [Settlements] SET [IsSettled] = CASE WHEN [Status] = ''Confirmed'' THEN 1 ELSE 0 END;');");

            migrationBuilder.DropColumn(
                name: "ConfirmedAt",
                table: "Settlements");

            migrationBuilder.DropColumn(
                name: "ConfirmedBy",
                table: "Settlements");

            migrationBuilder.DropColumn(
                name: "DisputeReason",
                table: "Settlements");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "Settlements");

            migrationBuilder.DropColumn(
                name: "OriginalShareAmount",
                table: "ExpenseSplits");

            migrationBuilder.DropColumn(
                name: "CurrencyCode",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "ExchangeRate",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "OriginalAmount",
                table: "Expenses");

            migrationBuilder.CreateIndex(
                name: "IX_Settlements_EventId_IsSettled",
                table: "Settlements",
                columns: new[] { "EventId", "IsSettled" });
        }
    }
}
