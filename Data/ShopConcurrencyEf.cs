using Microsoft.EntityFrameworkCore;

namespace ShopEf;

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Price { get; set; }
    public int StockQuantity { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public class Order
{
    public int Id { get; set; }
    public string CustomerName { get; set; } = "";
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public int Quantity { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public class ShopDbContext : DbContext
{
    public ShopDbContext(DbContextOptions<ShopDbContext> options) : base(options) { }

    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>().Property(p => p.Price).HasColumnType("decimal(18,2)");
        modelBuilder.Entity<Product>().Property(p => p.RowVersion).IsRowVersion();
    }
}

public static class ShopService
{
    public static async Task<Product> AddProductAsync(ShopDbContext db, string name, string desc, decimal price, int stock)
    {
        var p = new Product { Name = name, Description = desc, Price = price, StockQuantity = stock };
        db.Products.Add(p);
        await db.SaveChangesAsync();
        return p;
    }

    public static async Task<bool> DeleteProductAsync(ShopDbContext db, int id)
    {
        var p = await db.Products.FindAsync(id);
        if (p is null) return false;
        db.Products.Remove(p);
        await db.SaveChangesAsync();
        return true;
    }

    // Редагування товару з розв'язанням конфлікту (database-wins / merge актуальних значень)
    public static async Task UpdateProductSafeAsync(ShopDbContext db, int id, decimal newPrice, int newStock)
    {
        var product = await db.Products.FirstAsync(p => p.Id == id);
        product.Price = newPrice;
        product.StockQuantity = newStock;

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException ex)
        {
            var entry = ex.Entries.Single();
            var dbValues = await entry.GetDatabaseValuesAsync();
            if (dbValues is null) return;

            // Зберігаємо актуальні значення з БД та застосовуємо нове замовлення/ціну поверх них
            entry.OriginalValues.SetValues(dbValues);
            var currentDbProduct = (Product)dbValues.ToObject();
            entry.CurrentValues[nameof(Product.Price)] = newPrice;
            entry.CurrentValues[nameof(Product.StockQuantity)] = Math.Max(0, currentDbProduct.StockQuantity);

            await db.SaveChangesAsync();
        }
    }

    public static async Task<bool> PlaceOrderAsync(ShopDbContext db, string customerName, int productId, int quantity)
    {
        if (quantity <= 0) return false;

        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == productId);
        if (product is null || product.StockQuantity < quantity) return false;

        product.StockQuantity -= quantity;
        db.Orders.Add(new Order { CustomerName = customerName, ProductId = productId, Quantity = quantity });

        await db.SaveChangesAsync();
        return true;
    }
}