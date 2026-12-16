namespace Portal.Infrastructure.Expenses;

/// <summary>The two lists the Head Office maintains for the expense statement (decision 68).</summary>
public enum ExpenseOptionKind
{
    Category = 1,
    Currency = 2,
}

/// <summary>
/// An entry of a list of the expense statement: a kind of expense ("Taxi", "Übernachtung") or a currency ("EUR", "CHF"). Only deactivated, never deleted,
/// because entries of earlier months refer to it. The name is unique per list (ignoring case).
/// </summary>
public sealed class ExpenseOptionRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public ExpenseOptionKind Kind { get; set; }
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>Order in the list and in the sums of the report (lower first), then by name.</summary>
    public int SortOrder { get; set; }
}

/// <summary>One expense of a person (decision 68). The statement of a month is made from these; each person sees only their own.</summary>
public sealed class ExpenseEntryRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid EmployeeId { get; set; }

    /// <summary>The day of the expense (a date, no time).</summary>
    public DateOnly Date { get; set; }

    public required string Description { get; set; }
    public Guid CategoryId { get; set; }
    public decimal Amount { get; set; }
    public Guid CurrencyId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// The cost center the Head Office keeps for a person who enters expenses (free text, at most ten characters). Only the accounting sees it (statistic, PDF, Excel),
/// never the person who enters the expenses.
/// </summary>
public sealed class ExpenseCostCenterRecord
{
    public Guid EmployeeId { get; set; }
    public required string CostCenter { get; set; }
}
