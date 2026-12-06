namespace StayBook.Helpers.Options;

/// <summary>Short stays ("พักชั่วคราว", <c>ShortStay__*</c>): starting price and hours of a new short stay.</summary>
public sealed class ShortStayOptions
{
    /// <summary>Price of a new short stay in baht (staff may change it per booking).</summary>
    public decimal PriceBaht { get; set; } = 200;

    /// <summary>Hours a short stay includes before it is extended.</summary>
    public int Hours { get; set; } = 2;
}
