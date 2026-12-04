using Microsoft.AspNetCore.Mvc;

namespace NetCoreDemo.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ProductsController : ControllerBase
{
    private static readonly List<Product> Items = new()
    {
        new Product { Id = 1, Name = "阿莫西林胶囊", Spec = "0.25g*24", Price = 12.5m, Stock = 320 },
        new Product { Id = 2, Name = "布洛芬缓释胶囊", Spec = "0.3g*20", Price = 18.0m, Stock = 0 }
    };

    [HttpGet]
    public IEnumerable<Product> GetAll(string? keyword)
    {
        return Items.Where(p => string.IsNullOrEmpty(keyword) || p.Name.Contains(keyword));
    }

    [HttpGet("{id:int}")]
    public ActionResult<Product> GetById(int id)
    {
        var item = Items.FirstOrDefault(p => p.Id == id);
        if (item == null) return NotFound();
        return item;
    }

    [HttpPost]
    public ActionResult<Product> Create([FromBody] Product input)
    {
        input.Id = Items.Count + 1;
        Items.Add(input);
        return CreatedAtAction(nameof(GetById), new { id = input.Id }, input);
    }

    [HttpPut("{id:int}")]
    public IActionResult Update(int id, [FromBody] Product input)
    {
        var item = Items.FirstOrDefault(p => p.Id == id);
        if (item == null) return NotFound();
        item.Name = input.Name;
        item.Price = input.Price;
        item.Stock = input.Stock;
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    public IActionResult Delete(int id)
    {
        Items.RemoveAll(p => p.Id == id);
        return NoContent();
    }
}

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Spec { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public int Stock { get; set; }
}