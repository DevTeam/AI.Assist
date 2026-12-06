using Sample.Core;
using Shouldly;
using Xunit;

namespace Sample.Tests;

public class OrderTests
{
    [Fact]
    public void ShouldSumTheLines()
    {
        // Given
        var order = new Order();
        order.Add(new Line("Coffee", 4.5m, 2));
        order.Add(new Line("Tea", 3.0m, 1));

        // When
        var total = order.Total;

        // Then
        total.ShouldBe(12.0m);
    }

    [Fact]
    public void ShouldFormatTheTotal()
    {
        // Given
        var order = new Order();
        order.Add(new Line("Tea", 3.0m, 1));

        // When
        var text = new TextOrderFormatter().Format(order);

        // Then
        text.ShouldBe("Total: 3.00");
    }
}
