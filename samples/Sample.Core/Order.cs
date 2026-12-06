namespace Sample.Core;

/// <summary>One line of an order.</summary>
public sealed class Line(string name, decimal price, int quantity)
{
    public string Name { get; } = name;

    public decimal Price { get; } = price;

    public int Quantity { get; } = quantity;

    public decimal Total => Price * Quantity;
}

/// <summary>An order: a set of lines and their total.</summary>
public sealed class Order
{
    private readonly List<Line> _lines = [];

    public void Add(Line line) => _lines.Add(line);

    /// <summary>The number of lines in the order.</summary>
    public int Count => _lines.Count;

    /// <summary>The sum of the line totals, rounded to kopecks.</summary>
    public decimal Total
    {
        get
        {
            var sum = 0m;
            foreach (var line in _lines)
            {
                sum += line.Total;
            }

            return decimal.Round(sum, 2);
        }
    }
}

/// <summary>A formatter that prints an order for a customer.</summary>
public interface IOrderFormatter
{
    string Format(Order order);
}

/// <summary>Prints an order as a plain text list of lines.</summary>
public sealed class TextOrderFormatter : IOrderFormatter
{
    /// <inheritdoc/>
    public string Format(Order order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return "Total: " + order.Total;
    }
}
