namespace Backend.Contracts;

public sealed class SendMonthInvoicesBody
{
    public int Year { get; set; }
    public int Month { get; set; }
    public string? Message { get; set; }
}

public sealed class SendInvoiceEmailBody
{
    public string? Message { get; set; }
}
