using Sample.Core;

var order = new Order();
order.Add(new Line("Coffee", 4.5m, 2));
order.Add(new Line("Tea", 3.0m, 1));

IOrderFormatter formatter = new TextOrderFormatter();
Console.WriteLine(formatter.Format(order));
