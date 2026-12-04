using NetCoreDemo.Data;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews();

var app = builder.Build();

app.UseStaticFiles();
app.MapControllers();

// Minimal API：登录、健康检查、订单查询
app.MapPost("/api/auth/login", (LoginRequest req) =>
{
    if (string.IsNullOrWhiteSpace(req.UserName) || req.Password != "123456")
        return Results.BadRequest(new { message = "用户名或密码错误" });

    return Results.Ok(new { token = Guid.NewGuid().ToString("N"), userName = req.UserName });
});

app.MapGet("/api/health", () => Results.Ok(new { status = "UP", time = DateTime.Now }));

app.MapGet("/api/orders/{id}", (int id, OrderRepository repo) =>
{
    var order = repo.Find(id);
    return order == null ? Results.NotFound() : Results.Ok(order);
});

app.Run();

public record LoginRequest(string UserName, string Password);