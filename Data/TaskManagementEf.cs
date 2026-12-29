using Microsoft.EntityFrameworkCore;

namespace TaskManagementEf;

public enum TaskPriority
{
    Low = 0,
    Medium = 1,
    High = 2
}

public class AppUser
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";

    public List<WorkTask> CreatedTasks { get; set; } = new();
    public List<WorkTask> AssignedTasks { get; set; } = new();
}

public class WorkTask
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public TaskPriority Priority { get; set; } = TaskPriority.Medium;
    public DateTime DueDate { get; set; }
    public bool IsCompleted { get; set; }

    public int CreatorId { get; set; }
    public AppUser Creator { get; set; } = null!;

    public int? AssigneeId { get; set; }
    public AppUser? Assignee { get; set; }

    // Токен паралелізму для таблиці WorkTasks
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public class TaskChangeHistory
{
    public int Id { get; set; }
    public int TaskId { get; set; }
    public string Action { get; set; } = "";
    public string Summary { get; set; } = "";
    public DateTime ChangedAtUtc { get; set; } = DateTime.UtcNow;
}

public class TaskManagementDbContext : DbContext
{
    public TaskManagementDbContext(DbContextOptions<TaskManagementDbContext> options) : base(options) { }

    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<WorkTask> Tasks => Set<WorkTask>();
    public DbSet<TaskChangeHistory> History => Set<TaskChangeHistory>();

    // Пара скомпільованих запитів
    public static readonly Func<TaskManagementDbContext, int, IAsyncEnumerable<WorkTask>> TasksAssignedToUserCompiled =
        EF.CompileAsyncQuery((TaskManagementDbContext db, int userId) =>
            db.Tasks
                .AsNoTracking()
                .Include(t => t.Creator)
                .Include(t => t.Assignee)
                .Where(t => t.AssigneeId == userId));

    public static readonly Func<TaskManagementDbContext, int, IAsyncEnumerable<WorkTask>> TasksCreatedByUserCompiled =
        EF.CompileAsyncQuery((TaskManagementDbContext db, int userId) =>
            db.Tasks
                .AsNoTracking()
                .Include(t => t.Creator)
                .Include(t => t.Assignee)
                .Where(t => t.CreatorId == userId));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WorkTask>()
            .HasOne(t => t.Creator)
            .WithMany(u => u.CreatedTasks)
            .HasForeignKey(t => t.CreatorId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<WorkTask>()
            .HasOne(t => t.Assignee)
            .WithMany(u => u.AssignedTasks)
            .HasForeignKey(t => t.AssigneeId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<WorkTask>()
            .Property(t => t.RowVersion)
            .IsRowVersion();
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var logs = new List<TaskChangeHistory>();

        foreach (var entry in ChangeTracker.Entries<WorkTask>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
                continue;

            var summary = entry.State switch
            {
                EntityState.Added => $"Створено '{entry.Entity.Title}', пріоритет {entry.Entity.Priority}, виконавець={entry.Entity.AssigneeId}",
                EntityState.Deleted => $"Видалено '{entry.Entity.Title}'",
                _ => $"Оновлено '{entry.Entity.Title}', виконано={entry.Entity.IsCompleted}, виконавець={entry.Entity.AssigneeId}"
            };

            logs.Add(new TaskChangeHistory
            {
                TaskId = entry.Entity.Id,
                Action = entry.State.ToString(),
                Summary = summary,
                ChangedAtUtc = DateTime.UtcNow
            });
        }

        var affected = await base.SaveChangesAsync(cancellationToken);

        if (logs.Count > 0)
        {
            foreach (var log in logs.Where(l => l.TaskId == 0))
            {
                var tracked = ChangeTracker.Entries<WorkTask>()
                    .FirstOrDefault(e => e.State == EntityState.Unchanged);
                if (tracked != null) log.TaskId = tracked.Entity.Id;
            }

            History.AddRange(logs);
            await base.SaveChangesAsync(cancellationToken);
        }

        return affected;
    }
}

public static class TaskService
{
    public static async Task SeedAsync(TaskManagementDbContext db)
    {
        if (await db.Users.AnyAsync()) return;

        var u1 = new AppUser { FullName = "Іван Корчак", Email = "ivan@example.com" };
        var u2 = new AppUser { FullName = "Олена Коваль", Email = "olena@example.com" };
        db.Users.AddRange(u1, u2);
        await db.SaveChangesAsync();
    }

    public static async Task<WorkTask> CreateTaskAsync(
        TaskManagementDbContext db,
        string title,
        string description,
        TaskPriority priority,
        DateTime dueDate,
        int creatorId,
        int? assigneeId)
    {
        var task = new WorkTask
        {
            Title = title,
            Description = description,
            Priority = priority,
            DueDate = dueDate,
            CreatorId = creatorId,
            AssigneeId = assigneeId,
            IsCompleted = false
        };

        db.Tasks.Add(task);
        await db.SaveChangesAsync();
        return task;
    }

    public static async Task AssignUserAsync(TaskManagementDbContext db, int taskId, int? assigneeId)
    {
        var task = await db.Tasks.FindAsync(taskId);
        if (task is null) return;
        task.AssigneeId = assigneeId;
        await db.SaveChangesAsync();
    }

    public static async Task SetCompletedAsync(TaskManagementDbContext db, int taskId, bool isCompleted)
    {
        var task = await db.Tasks.FindAsync(taskId);
        if (task is null) return;
        task.IsCompleted = isCompleted;
        await db.SaveChangesAsync();
    }

    public static async Task<List<WorkTask>> GetFilteredTasksAsync(
        TaskManagementDbContext db,
        TaskPriority? priority = null,
        bool? isCompleted = null,
        int? assigneeId = null)
    {
        var q = db.Tasks.AsNoTracking().Include(t => t.Creator).Include(t => t.Assignee).AsQueryable();

        if (priority.HasValue) q = q.Where(t => t.Priority == priority.Value);
        if (isCompleted.HasValue) q = q.Where(t => t.IsCompleted == isCompleted.Value);
        if (assigneeId.HasValue) q = q.Where(t => t.AssigneeId == assigneeId.Value);

        return await q.OrderBy(t => t.DueDate).ToListAsync();
    }

    public static async Task<(int Total, int Completed, double ProgressPercent)> GetProgressAsync(TaskManagementDbContext db)
    {
        var total = await db.Tasks.CountAsync();
        if (total == 0) return (0, 0, 0);
        var completed = await db.Tasks.CountAsync(t => t.IsCompleted);
        return (total, completed, completed * 100.0 / total);
    }

    // Демонстрація обробки конфлікту паралелізму на WorkTask
    public static async Task SimulateConcurrencyAsync(TaskManagementDbContext db1, TaskManagementDbContext db2, int taskId)
    {
        var t1 = await db1.Tasks.FirstAsync(t => t.Id == taskId);
        var t2 = await db2.Tasks.FirstAsync(t => t.Id == taskId);

        t1.Title = "Оновлено адміном 1";
        await db1.SaveChangesAsync();

        t2.Title = "Оновлено адміном 2";
        try
        {
            await db2.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException ex)
        {
            var entry = ex.Entries.Single();
            var dbValues = await entry.GetDatabaseValuesAsync();
            if (dbValues is not null)
            {
                entry.OriginalValues.SetValues(dbValues);
                await db2.SaveChangesAsync();
            }
        }
    }
}