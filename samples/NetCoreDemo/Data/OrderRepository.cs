namespace NetCoreDemo.Data;

public class OrderRepository
{
    private readonly List<Order> _orders = new()
    {
        new Order { Id = 1001, Customer = "张三", Amount = 268.00m, Status = "已支付" },
        new Order { Id = 1002, Customer = "李四", Amount = 99.50m, Status = "待发货" }
    };

    public Order? Find(int id) => _orders.FirstOrDefault(o => o.Id == id);

    public List<Order> Query(string? customer)
        => _orders.Where(o => string.IsNullOrEmpty(customer) || o.Customer.Contains(customer)).ToList();
}

public class Order
{
    public int Id { get; set; }
    public string Customer { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Status { get; set; } = string.Empty;
}