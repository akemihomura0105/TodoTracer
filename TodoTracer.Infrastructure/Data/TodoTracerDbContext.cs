using Microsoft.EntityFrameworkCore;
using TodoTracer.Core.Models;

namespace TodoTracer.Infrastructure.Data;

public sealed class TodoTracerDbContext(DbContextOptions<TodoTracerDbContext> options) : DbContext(options)
{
    public DbSet<Todo> Todos => Set<Todo>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<TodoTag> TodoTags => Set<TodoTag>();
    public DbSet<SmartList> SmartLists => Set<SmartList>();
    public DbSet<SmartListTag> SmartListTags => Set<SmartListTag>();
    public DbSet<TimeSegment> TimeSegments => Set<TimeSegment>();
    public DbSet<SettingsEntry> Settings => Set<SettingsEntry>();
    public DbSet<PinnedTimerTodo> PinnedTimerTodos => Set<PinnedTimerTodo>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Tag>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.DisplayName).IsUnique();
            b.Property(x => x.DisplayName).IsRequired();
        });

        modelBuilder.Entity<Todo>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Title).IsRequired();
        });

        modelBuilder.Entity<TodoTag>(b =>
        {
            b.HasKey(x => new { x.TodoId, x.TagId });
            b.HasOne(x => x.Todo).WithMany(x => x.TodoTags).HasForeignKey(x => x.TodoId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.Tag).WithMany(x => x.TodoTags).HasForeignKey(x => x.TagId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(x => x.TodoId);
            b.HasIndex(x => x.TagId);
        });

        modelBuilder.Entity<SmartList>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).IsRequired();
        });

        modelBuilder.Entity<SmartListTag>(b =>
        {
            b.HasKey(x => new { x.SmartListId, x.TagId });
            b.HasOne(x => x.SmartList).WithMany(x => x.Tags).HasForeignKey(x => x.SmartListId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.Tag).WithMany(x => x.SmartListTags).HasForeignKey(x => x.TagId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TimeSegment>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasOne(x => x.Todo).WithMany(x => x.TimeSegments).HasForeignKey(x => x.TodoId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(x => new { x.TodoId, x.StartedAtUtc });
            b.HasIndex(x => x.StartedAtUtc);
        });

        modelBuilder.Entity<SettingsEntry>(b =>
        {
            b.HasKey(x => x.Key);
            b.Property(x => x.Key).IsRequired();
            b.Property(x => x.Value).IsRequired();
        });

        modelBuilder.Entity<PinnedTimerTodo>(b =>
        {
            b.HasKey(x => x.TodoId);
            b.HasOne(x => x.Todo).WithMany().HasForeignKey(x => x.TodoId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(x => x.Order);
        });
    }
}
