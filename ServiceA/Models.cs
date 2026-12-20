namespace ServiceA;

public record RentalRequest(string? ResourceId, string? CustomerName, int Quantity, int Days);

public class Rental
{
    public string Id { get; set; } = "";
    public string ResourceId { get; set; } = "";
    public string CustomerName { get; set; } = "";
    public int Quantity { get; set; }
    public int Days { get; set; }
    public int Credits { get; set; }
    public string Status { get; set; } = "Active";
}

public record RentalResult(Rental Rental, int Remaining);

public class RuleException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}
