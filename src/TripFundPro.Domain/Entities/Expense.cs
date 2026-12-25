using TripFundPro.Domain.Common;
using TripFundPro.Domain.Enums;
using TripFundPro.Domain.Services;

namespace TripFundPro.Domain.Entities;

/// <summary>An out-of-pocket payment made by one member on behalf of some (or all) of the group.</summary>
/// <remarks>
/// An expense can be logged in a foreign currency. <see cref="OriginalAmount"/> is what was paid, in
/// <see cref="CurrencyCode"/>; <see cref="ExchangeRate"/> is locked when the expense is saved; <see cref="TotalAmount"/>
/// is the converted <b>base amount</b> in the event's currency. Balances, budgets and reports only ever use
/// <see cref="TotalAmount"/>, so the ledger stays single-currency.
/// </remarks>
public class Expense : BaseEntity
{
    public Guid EventId { get; set; }
    public Event? Event { get; set; }

    public Guid PayerMemberId { get; set; }
    public EventMember? PayerMember { get; set; }

    public Guid CategoryId { get; set; }
    public ExpenseCategory? Category { get; set; }

    public required string Title { get; set; }

    /// <summary>The base amount, in the event's currency. This is the value the ledger uses.</summary>
    public decimal TotalAmount { get; set; }

    /// <summary>ISO-4217 code of the currency the expense was paid in.</summary>
    public string CurrencyCode { get; set; } = "LKR";

    /// <summary>Amount paid, in <see cref="CurrencyCode"/>.</summary>
    public decimal OriginalAmount { get; set; }

    /// <summary>Base-currency units per one unit of <see cref="CurrencyCode"/>. Exactly 1 for base-currency expenses.</summary>
    public decimal ExchangeRate { get; set; } = 1m;

    public DateOnly ExpenseDate { get; set; }
    public string? Notes { get; set; }
    public SplitType SplitType { get; set; } = SplitType.Equal;

    public ICollection<ExpenseSplit> Splits { get; set; } = [];

    /// <summary>Line items of an <see cref="SplitType.Itemized"/> expense. Empty for every other split type.</summary>
    public ICollection<ExpenseItem> Items { get; set; } = [];
    public ICollection<ReceiptAttachment> Receipts { get; set; } = [];

    /// <summary>True when the expense was paid in a currency other than <paramref name="baseCurrency"/>.</summary>
    public bool IsForeignCurrency(string baseCurrency) =>
        !string.Equals(CurrencyCode, baseCurrency, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Sets the amount and locks the exchange rate. For a base-currency expense the rate is always 1.
    /// </summary>
    /// <param name="baseCurrency">The event's currency.</param>
    /// <param name="originalAmount">Amount paid, in <paramref name="currencyCode"/>.</param>
    /// <param name="currencyCode">Currency paid in; null means the base currency.</param>
    /// <param name="exchangeRate">Base units per one foreign unit. Required for a foreign currency.</param>
    public void SetAmount(string baseCurrency, decimal originalAmount, string? currencyCode = null, decimal? exchangeRate = null)
    {
        if (originalAmount <= 0) throw new DomainException("Expense amount must be greater than zero.");
        if (!Money.HasValidScale(originalAmount)) throw new DomainException("Expense amount can have at most two decimal places.");

        var baseCode = Common.CurrencyCode.Normalize(baseCurrency);
        var code = currencyCode is null ? baseCode : Common.CurrencyCode.Normalize(currencyCode);

        decimal rate;
        if (code == baseCode)
        {
            if (exchangeRate is { } r && r != 1m)
                throw new DomainException($"An expense in the event currency ({baseCode}) must use an exchange rate of 1.");
            rate = 1m;
        }
        else
        {
            rate = exchangeRate ?? throw new DomainException($"Enter the exchange rate from {code} to {baseCode}.");
            if (rate <= 0 || rate > Money.MaxExchangeRate)
                throw new DomainException($"The exchange rate must be greater than 0 and at most {Money.MaxExchangeRate:N0}.");
            if (decimal.Round(rate, Money.RateDecimals) != rate)
                throw new DomainException($"The exchange rate can have at most {Money.RateDecimals} decimal places.");
        }

        var converted = Money.Convert(originalAmount, rate);
        if (converted <= 0)
            throw new DomainException($"{originalAmount:N2} {code} converts to less than 0.01 {baseCode}. Check the exchange rate.");

        CurrencyCode = code;
        OriginalAmount = originalAmount;
        ExchangeRate = rate;
        TotalAmount = converted;
    }

    /// <summary>
    /// Recalculates the split rows (and, for itemized bills, the item rows). Amounts are allocated in cents with the
    /// largest-remainder method, so base shares add up to <see cref="TotalAmount"/> and original shares add up to
    /// <see cref="OriginalAmount"/> exactly. Call <see cref="SetAmount"/> first.
    /// </summary>
    public void ApplySplits(SplitType splitType, IReadOnlyList<SplitInput> inputs, IReadOnlyList<ItemInput>? items = null)
    {
        if (OriginalAmount <= 0 || TotalAmount <= 0)
            throw new InvalidOperationException("Set the expense amount before applying splits.");

        var results = SplitCalculator.Calculate(OriginalAmount, TotalAmount, splitType, inputs, items);

        SplitType = splitType;
        Splits.Clear();
        foreach (var r in results)
        {
            Splits.Add(new ExpenseSplit
            {
                ExpenseId = Id,
                MemberId = r.MemberId,
                ShareAmount = r.ShareAmount,
                OriginalShareAmount = r.OriginalShare,
                Percentage = r.Percentage,
                Units = r.Units,
                Notes = r.Notes,
            });
        }

        Items.Clear();
        if (splitType == SplitType.Itemized && items is not null)
        {
            int order = 0;
            foreach (var item in items)
            {
                Items.Add(new ExpenseItem
                {
                    ExpenseId = Id,
                    Name = item.Name.Trim(),
                    Amount = item.Amount,
                    MemberIds = [.. item.MemberIds],
                    SortOrder = order++,
                });
            }
        }
    }
}
