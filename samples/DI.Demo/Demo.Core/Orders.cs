namespace DiDemo.Core;

/// <summary>One line of an order: what was bought and how many.</summary>
public sealed class Line(string sku, int quantity)
{
    public string Sku { get; } = sku;

    public int Quantity { get; } = quantity;
}

/// <summary>An order is a set of lines; the prices come from the price list.</summary>
public sealed class Order
{
    private readonly List<Line> _lines = [];

    public IReadOnlyList<Line> Lines => _lines;

    public void Add(string sku, int quantity) => _lines.Add(new Line(sku, quantity));
}

/// <summary>The clock the composition shares, so a report is dated once.</summary>
public interface IClock
{
    DateOnly Today { get; }
}

/// <inheritdoc/>
public sealed class SystemClock : IClock
{
    public DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
}

/// <summary>Prices of the catalogue, shared by every order of one composition.</summary>
public interface IPriceList
{
    decimal PriceOf(string sku);
}

/// <inheritdoc/>
public sealed class PriceList : IPriceList
{
    private readonly Dictionary<string, decimal> _prices = new(StringComparer.Ordinal)
    {
        ["book"] = 25m,
        ["pen"] = 3.5m,
        ["cup"] = 12m
    };

    public decimal PriceOf(string sku) => _prices.TryGetValue(sku, out var price) ? price : 0m;
}

/// <summary>How an order is printed.</summary>
public interface IOrderFormatter
{
    string Format(Order order, decimal total);
}

/// <summary>A plain text line per item.</summary>
public sealed class TextOrderFormatter : IOrderFormatter
{
    /// <inheritdoc/>
    public string Format(Order order, decimal total)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var line in order.Lines)
        {
            builder.Append("  ").Append(line.Sku).Append(" x").Append(line.Quantity).Append('\n');
        }

        return builder.Append("  total: ").Append(Money.Of(total)).ToString();
    }
}

/// <summary>The same order as one JSON object.</summary>
public sealed class JsonOrderFormatter : IOrderFormatter
{
    /// <inheritdoc/>
    public string Format(Order order, decimal total)
    {
        var items = new List<string>();
        foreach (var line in order.Lines)
        {
            items.Add("{\"sku\":\"" + line.Sku + "\",\"quantity\":" + Money.Of(line.Quantity) + "}");
        }

        return "{\"items\":[" + string.Join(",", items) + "],\"total\":" + Money.Of(total) + "}";
    }
}

/// <summary>Prints an order with the formatter the composition selects.</summary>
public interface IOrderService
{
    decimal TotalOf(Order order);

    string Render(Order order);
}

/// <inheritdoc/>
public sealed class OrderService(IOrderFormatter formatter, IPriceList prices) : IOrderService
{
    public decimal TotalOf(Order order)
    {
        var total = 0m;
        foreach (var line in order.Lines)
        {
            total += prices.PriceOf(line.Sku) * line.Quantity;
        }

        return total;
    }

    public string Render(Order order) => formatter.Format(order, TotalOf(order));
}

/// <summary>A daily report: the date it was printed and the order.</summary>
public interface IReport
{
    string Run();
}

/// <inheritdoc/>
public sealed class Report(IOrderService service, IClock clock, Order order) : IReport
{
    public string Run() =>
        "Report of " + clock.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
        + "\n" + service.Render(order);
}

/// <summary>A discount applied to a total; the percentage is a value of one entry point.</summary>
public interface IDiscount
{
    decimal Apply(decimal total);
}

/// <inheritdoc/>
public sealed class PercentDiscount(int percentOff) : IDiscount
{
    public decimal Apply(decimal total) => decimal.Round(total * (100 - percentOff) / 100m, 2);
}

/// <summary>
/// The one place numbers become text, so the demo prints the same digits under any culture: the map of
/// a repository is culture independent and so is what a sample shows about it.
/// </summary>
static class Money
{
    public static string Of(decimal value) => value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    public static string Of(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
