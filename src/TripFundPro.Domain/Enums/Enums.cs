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
}

public enum ReceiptTarget
{
    Expense = 0,
    Advance = 1,
    Settlement = 2,
}
