using System.Text;
using Microsoft.EntityFrameworkCore;
using ShopEf;
using TaskManagementEf;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

const string taskConn = "Server=(localdb)\\MSSQLLocalDB;Database=TaskMgmtLabDb;Trusted_Connection=True;TrustServerCertificate=True;";
const string shopConn = "Server=(localdb)\\MSSQLLocalDB;Database=ShopConcurrencyLabDb;Trusted_Connection=True;TrustServerCertificate=True;";

var taskOptions = new DbContextOptionsBuilder<TaskManagementDbContext>().UseSqlServer(taskConn).Options;
await using var taskDb = new TaskManagementDbContext(taskOptions);
await taskDb.Database.EnsureCreatedAsync();
await TaskService.SeedAsync(taskDb);

var creatorId = await taskDb.Users.OrderBy(u => u.Id).Select(u => u.Id).FirstAsync();
var assigneeId = await taskDb.Users.OrderByDescending(u => u.Id).Select(u => u.Id).FirstAsync();

var created = await TaskService.CreateTaskAsync(
    taskDb, "Зробити EF Core", "Історія + скомпільовані запити",
    TaskPriority.High, DateTime.Today.AddDays(3), creatorId, assigneeId);

await TaskService.SetCompletedAsync(taskDb, created.Id, true);

var assignedList = new List<WorkTask>();
await foreach (var t in TaskManagementDbContext.TasksAssignedToUserCompiled(taskDb, assigneeId))
    assignedList.Add(t);

var createdList = new List<WorkTask>();
await foreach (var t in TaskManagementDbContext.TasksCreatedByUserCompiled(taskDb, creatorId))
    createdList.Add(t);

var progress = await TaskService.GetProgressAsync(taskDb);
Console.WriteLine($"Assigned: {assignedList.Count}, Created: {createdList.Count}, Progress: {progress.ProgressPercent:F0}%");

await using var taskDb2 = new TaskManagementDbContext(taskOptions);
await TaskService.SimulateConcurrencyAsync(taskDb, taskDb2, created.Id);

var shopOptions = new DbContextOptionsBuilder<ShopDbContext>().UseSqlServer(shopConn).Options;
await using var shopDb = new ShopDbContext(shopOptions);
await shopDb.Database.EnsureCreatedAsync();

var product = await ShopService.AddProductAsync(shopDb, "Mechanical Keyboard", "Hot-swap", 120m, 10);
await ShopService.PlaceOrderAsync(shopDb, "Клієнт 1", product.Id, 2);
Console.WriteLine($"Замовлення оформлено, залишок: {(await shopDb.Products.FindAsync(product.Id))?.StockQuantity}");