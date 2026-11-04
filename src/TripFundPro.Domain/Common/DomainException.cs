namespace TripFundPro.Domain.Common;

/// <summary>Raised when a business rule is violated. Mapped to HTTP 422 by the API.</summary>
public class DomainException : Exception
{
    public DomainException(string message) : base(message) { }
    public DomainException() { }
    public DomainException(string message, Exception innerException) : base(message, innerException) { }
}
