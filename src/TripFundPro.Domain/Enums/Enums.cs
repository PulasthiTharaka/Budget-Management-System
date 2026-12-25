namespace TripFundPro.Domain.Enums;

/// <summary>Lifecycle of an event. Financial entries are locked once an event is Closed or Cancelled.</summary>
public enum EventStatus
{
    Planning = 0,
    Active = 1,
    /// <summary>Spending is finished; only settlements may still be recorded.</summary>
    Settling = 2,
    Closed = 3,
    Cancelled = 4,
}

public enum MemberRole
{
    Participant = 0,
    Organizer = 1,
}

public enum PaymentMethod
{
    Cash = 0,
    BankTransfer = 1,
    DepositSlip = 2,
    Card = 3,
    MobileWallet = 4,
    Other = 99,
}

public enum AdvanceType
{
    /// <summary>Member hands money to the collector (treasurer).</summary>
    Contribution = 0,
    /// <summary>Collector returns money to the member (an adjustment / partial refund of the advance).</summary>
    Refund = 1,
}

public enum SplitType
{
    /// <summary>Divide equally among the selected participants (selective split = subset of members).</summary>
    Equal = 0,
    /// <summary>Explicit amount per participant; must sum to the expense total.</summary>
    Exact = 1,
    /// <summary>Percentage per participant; must sum to 100.</summary>
    Percentage = 2,
    /// <summary>Weighted units per participant (e.g. a couple = 2, a child = 0.5).</summary>
    Shares = 3,
    /// <summary>
    /// Line items assigned to members (each item shared equally by its members). The difference between the bill
    /// total and the item subtotal (tax, tip, service charge or discount) is spread in proportion to each member's items.
    /// </summary>
    Itemized = 4,
}

public enum ReceiptTarget
{
    Expense = 0,
    Advance = 1,
    Settlement = 2,
}

/// <summary>
/// Lifecycle of a payment between two members. Only <see cref="Confirmed"/> payments change balances, so a payer
/// cannot clear their own debt without the recipient (or an organizer) agreeing the money arrived.
/// </summary>
public enum SettlementStatus
{
    /// <summary>Planned or promised; no money has moved yet.</summary>
    Pending = 0,
    /// <summary>The payer says the money was sent; waiting for the recipient to confirm.</summary>
    Paid = 1,
    /// <summary>The recipient (or an organizer) confirmed receipt. Counts toward balances.</summary>
    Confirmed = 2,
    /// <summary>The recipient says the money did not arrive. The payer can mark it paid again.</summary>
    Disputed = 3,
}

/// <summary>Kind of payout detail a member shares so others know where to send money.</summary>
public enum PaymentDetailType
{
    BankAccount = 0,
    Iban = 1,
    Upi = 2,
    MobileWallet = 3,
    Other = 99,
}

/// <summary>Traffic-light state of a budget, by share of the cap used.</summary>
public enum BudgetHealth
{
    /// <summary>Under 75 % used.</summary>
    Healthy = 0,
    /// <summary>75 % to 95 % used.</summary>
    Warning = 1,
    /// <summary>Over 95 % used, or spending against a zero cap.</summary>
    Critical = 2,
}
