using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TodoTracer.Core;
using TodoTracer.Core.Abstractions;
using TodoTracer.Core.Models;
using TodoTracer.Core.Services;
using TodoTracer.Core.Settings;
using TodoTracer.Infrastructure;
using TodoTracer.Infrastructure.Data;
using TodoTracer.Infrastructure.Services;

namespace TodoTracer.Tests;

public sealed class StatisticsServiceTests
{
    private sealed class FixedClock(DateTime utcNow, DateTime localNow) : IClock
    {
        public DateTime UtcNow => utcNow;
        public DateTime LocalNow => localNow;
        public DateOnly LocalToday => DateOnly.FromDateTime(localNow);
        public TimeZoneInfo LocalTimeZone => TimeZoneInfo.Local;
    }

    [Fact]
    public void MondayOfWeek_aligns_to_week_start()
    {
        var wed = new DateOnly(2026, 5, 13);
        Assert.Equal(new DateOnly(2026, 5, 11), StatisticsService.MondayOfWeek(wed));

        var mon = new DateOnly(2026, 5, 11);
        Assert.Equal(mon, StatisticsService.MondayOfWeek(mon));
    }

    [Fact]
    public async Task Day_stats_bucket_by_segment_start_local_date()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<TodoTracerDbContext>()
            .UseSqlite(conn)
            .Options;

        await using (var ctx = new TodoTracerDbContext(options))
        {
            await ctx.Database.EnsureCreatedAsync();
            var todo = new Todo { Id = Guid.NewGuid(), Title = "A", CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow };
            ctx.Todos.Add(todo);
            ctx.TimeSegments.Add(new TimeSegment
            {
                Id = Guid.NewGuid(),
                TodoId = todo.Id,
                Todo = todo,
                StartedAtUtc = new DateTime(2026, 1, 2, 23, 0, 0, DateTimeKind.Utc),
                EndedAtUtc = new DateTime(2026, 1, 3, 1, 0, 0, DateTimeKind.Utc)
            });
            await ctx.SaveChangesAsync();
        }

        var factory = new DbFactory(options);
        var stats = new StatisticsService(factory, new FixedClock(DateTime.UtcNow, DateTime.Now));
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(new DateTime(2026, 1, 2, 23, 0, 0, DateTimeKind.Utc), TimeZoneInfo.Local));

        var rows = await stats.GetDayAsync(day, descending: true);
        Assert.Single(rows);
        Assert.True(rows[0].TotalDuration > TimeSpan.Zero);
    }

    private sealed class DbFactory(DbContextOptions<TodoTracerDbContext> options) : IDbContextFactory<TodoTracerDbContext>
    {
        public TodoTracerDbContext CreateDbContext() => new(options);
    }
}

public sealed class TodayRefreshTests
{
    [Fact]
    public async Task Refresh_removes_today_and_assigns_inbox_when_empty_tags_remain()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<TodoTracerDbContext>()
            .UseSqlite(conn)
            .Options;

        Guid todayId;
        Guid inboxId;
        Guid todoId;

        await using (var ctx = new TodoTracerDbContext(options))
        {
            await ctx.Database.EnsureCreatedAsync();
            todayId = Guid.NewGuid();
            inboxId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = todayId, Kind = TagKind.Today, DisplayName = "今日" });
            ctx.Tags.Add(new Tag { Id = inboxId, Kind = TagKind.FallbackInbox, DisplayName = "未完成" });

            todoId = Guid.NewGuid();
            ctx.Todos.Add(new Todo { Id = todoId, Title = "x", CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
            ctx.TodoTags.Add(new TodoTag { TodoId = todoId, TagId = todayId });
            await ctx.SaveChangesAsync();
        }

        var factory = new DbFactory(options);
        var anchorDb = Path.Combine(Path.GetTempPath(), "TodoTracer.Tests", Guid.NewGuid().ToString("N"), "data.db");
        Directory.CreateDirectory(Path.GetDirectoryName(anchorDb)!);
        var settingsSvc = new AppSettingsService(anchorDb);
        var cfg = await settingsSvc.GetAsync();
        cfg.TodayRefreshEnabled = true;
        cfg.TodayRefreshTime = new TimeOnly(0, 0);
        cfg.LastTodayRefreshLocalDate = null;
        await settingsSvc.SaveAsync(cfg);

        var tags = new TagRegistry(factory);
        var clock = new TodayFixedClock(new DateTime(2026, 5, 10, 8, 0, 0), new DateOnly(2026, 5, 10));

        var sched = new TodayRefreshScheduler(factory, clock, settingsSvc, tags);
        await sched.RunIfDueAsync();

        await using (var ctx = new TodoTracerDbContext(options))
        {
            var tagIds = await ctx.TodoTags.Where(x => x.TodoId == todoId).Select(x => x.TagId).ToListAsync();
            Assert.DoesNotContain(todayId, tagIds);
            Assert.Contains(inboxId, tagIds);
        }
    }

    private sealed class TodayFixedClock(DateTime localNowDateTime, DateOnly today) : IClock
    {
        public DateTime UtcNow => DateTime.UtcNow;
        public DateTime LocalNow => localNowDateTime;
        public DateOnly LocalToday => today;
        public TimeZoneInfo LocalTimeZone => TimeZoneInfo.Local;
    }

    private sealed class DbFactory(DbContextOptions<TodoTracerDbContext> options) : IDbContextFactory<TodoTracerDbContext>
    {
        public TodoTracerDbContext CreateDbContext() => new(options);
    }
}

public sealed class SmartListQueryTests
{
    [Fact]
    public async Task And_mode_requires_all_tags()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<TodoTracerDbContext>()
            .UseSqlite(conn)
            .Options;

        Guid t1;
        Guid t2;
        Guid listId;

        await using (var ctx = new TodoTracerDbContext(options))
        {
            await ctx.Database.EnsureCreatedAsync();
            t1 = Guid.NewGuid();
            t2 = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = t1, Kind = TagKind.Custom, DisplayName = "a" });
            ctx.Tags.Add(new Tag { Id = t2, Kind = TagKind.Custom, DisplayName = "b" });

            var todoBoth = Guid.NewGuid();
            var todoOne = Guid.NewGuid();
            ctx.Todos.Add(new Todo { Id = todoBoth, Title = "both", CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
            ctx.Todos.Add(new Todo { Id = todoOne, Title = "one", CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
            ctx.TodoTags.Add(new TodoTag { TodoId = todoBoth, TagId = t1 });
            ctx.TodoTags.Add(new TodoTag { TodoId = todoBoth, TagId = t2 });
            ctx.TodoTags.Add(new TodoTag { TodoId = todoOne, TagId = t1 });

            listId = Guid.NewGuid();
            ctx.SmartLists.Add(new SmartList
            {
                Id = listId,
                Name = "and",
                CombineMode = SmartListCombineMode.And
            });
            ctx.SmartListTags.Add(new SmartListTag { SmartListId = listId, TagId = t1 });
            ctx.SmartListTags.Add(new SmartListTag { SmartListId = listId, TagId = t2 });
            await ctx.SaveChangesAsync();
        }

        var factory = new DbFactory(options);
        var tags = new TagRegistry(factory);
        var q = new TodoQueryService(factory, tags);
        var rows = await q.QuerySmartListAsync(listId);
        Assert.Single(rows);
        Assert.Equal("both", rows[0].Title);
    }

    private sealed class DbFactory(DbContextOptions<TodoTracerDbContext> options) : IDbContextFactory<TodoTracerDbContext>
    {
        public TodoTracerDbContext CreateDbContext() => new(options);
    }
}

public sealed class TodoCommandCreateTests
{
    [Fact]
    public async Task Create_with_single_custom_initial_tag_also_links_inbox()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<TodoTracerDbContext>()
            .UseSqlite(conn)
            .Options;

        Guid inboxId;
        Guid customId;

        await using (var ctx = new TodoTracerDbContext(options))
        {
            await ctx.Database.EnsureCreatedAsync();
            inboxId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = inboxId, Kind = TagKind.FallbackInbox, DisplayName = "未完成" });
            ctx.Tags.Add(new Tag { Id = Guid.NewGuid(), Kind = TagKind.Resident, DisplayName = "常驻" });
            customId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = customId, Kind = TagKind.Custom, DisplayName = "摸鱼" });
            await ctx.SaveChangesAsync();
        }

        var factory = new DbFactory(options);
        var registry = new TagRegistry(factory);
        var cmds = new TodoCommandService(factory, registry);

        var todoId = await cmds.CreateTodoAsync("task", null, [customId]);

        await using (var ctx = new TodoTracerDbContext(options))
        {
            var tagIds = await ctx.TodoTags.Where(x => x.TodoId == todoId).Select(x => x.TagId).ToListAsync();
            Assert.Equal(2, tagIds.Count);
            Assert.Contains(inboxId, tagIds);
            Assert.Contains(customId, tagIds);
        }
    }

    [Fact]
    public async Task Create_with_null_initial_tags_links_only_inbox()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<TodoTracerDbContext>()
            .UseSqlite(conn)
            .Options;

        Guid inboxId;

        await using (var ctx = new TodoTracerDbContext(options))
        {
            await ctx.Database.EnsureCreatedAsync();
            inboxId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = inboxId, Kind = TagKind.FallbackInbox, DisplayName = "未完成" });
            ctx.Tags.Add(new Tag { Id = Guid.NewGuid(), Kind = TagKind.Resident, DisplayName = "常驻" });
            await ctx.SaveChangesAsync();
        }

        var factory = new DbFactory(options);
        var registry = new TagRegistry(factory);
        var cmds = new TodoCommandService(factory, registry);

        var todoId = await cmds.CreateTodoAsync("only inbox");

        await using (var ctx = new TodoTracerDbContext(options))
        {
            var tagIds = await ctx.TodoTags.Where(x => x.TodoId == todoId).Select(x => x.TagId).ToListAsync();
            Assert.Single(tagIds);
            Assert.Equal(inboxId, tagIds[0]);
        }
    }

    private sealed class DbFactory(DbContextOptions<TodoTracerDbContext> options) : IDbContextFactory<TodoTracerDbContext>
    {
        public TodoTracerDbContext CreateDbContext() => new(options);
    }
}

public sealed class InboxRepairTests
{
    [Fact]
    public async Task Repair_adds_inbox_to_incomplete_active_todos_missing_it()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<TodoTracerDbContext>()
            .UseSqlite(conn)
            .Options;

        Guid inboxId;
        Guid customId;
        Guid todoId;

        await using (var ctx = new TodoTracerDbContext(options))
        {
            await ctx.Database.EnsureCreatedAsync();
            inboxId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = inboxId, Kind = TagKind.FallbackInbox, DisplayName = "未完成" });
            ctx.Tags.Add(new Tag { Id = Guid.NewGuid(), Kind = TagKind.Resident, DisplayName = "常驻" });
            customId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = customId, Kind = TagKind.Custom, DisplayName = "x" });

            todoId = Guid.NewGuid();
            ctx.Todos.Add(new Todo { Id = todoId, Title = "legacy", CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
            ctx.TodoTags.Add(new TodoTag { TodoId = todoId, TagId = customId });
            await ctx.SaveChangesAsync();
        }

        var factory = new DbFactory(options);
        var registry = new TagRegistry(factory);

        await DatabaseStartup.RepairIncompleteTodosMissingInboxAsync(factory, registry);

        await using (var ctx = new TodoTracerDbContext(options))
        {
            var tagIds = await ctx.TodoTags.Where(x => x.TodoId == todoId).Select(x => x.TagId).ToListAsync();
            Assert.Equal(2, tagIds.Count);
            Assert.Contains(inboxId, tagIds);
        }
    }

    [Fact]
    public async Task Repair_skips_completed_todos_without_inbox()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<TodoTracerDbContext>()
            .UseSqlite(conn)
            .Options;

        Guid inboxId;
        Guid customId;
        Guid todoId;

        await using (var ctx = new TodoTracerDbContext(options))
        {
            await ctx.Database.EnsureCreatedAsync();
            inboxId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = inboxId, Kind = TagKind.FallbackInbox, DisplayName = "未完成" });
            ctx.Tags.Add(new Tag { Id = Guid.NewGuid(), Kind = TagKind.Resident, DisplayName = "常驻" });
            customId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = customId, Kind = TagKind.Custom, DisplayName = "done-tag" });

            todoId = Guid.NewGuid();
            ctx.Todos.Add(new Todo
            {
                Id = todoId,
                Title = "done",
                IsCompleted = true,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });
            ctx.TodoTags.Add(new TodoTag { TodoId = todoId, TagId = customId });
            await ctx.SaveChangesAsync();
        }

        var factory = new DbFactory(options);
        var registry = new TagRegistry(factory);

        await DatabaseStartup.RepairIncompleteTodosMissingInboxAsync(factory, registry);

        await using (var ctx = new TodoTracerDbContext(options))
        {
            var tagIds = await ctx.TodoTags.Where(x => x.TodoId == todoId).Select(x => x.TagId).ToListAsync();
            Assert.Single(tagIds);
            Assert.Equal(customId, tagIds[0]);
        }
    }

    private sealed class DbFactory(DbContextOptions<TodoTracerDbContext> options) : IDbContextFactory<TodoTracerDbContext>
    {
        public TodoTracerDbContext CreateDbContext() => new(options);
    }
}

public sealed class TagDeletionTests
{
    [Fact]
    public async Task Delete_custom_assigns_inbox_when_todo_only_had_that_tag()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<TodoTracerDbContext>()
            .UseSqlite(conn)
            .Options;

        Guid inboxId;
        Guid customId;
        Guid todoId;

        await using (var ctx = new TodoTracerDbContext(options))
        {
            await ctx.Database.EnsureCreatedAsync();
            inboxId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = inboxId, Kind = TagKind.FallbackInbox, DisplayName = "未完成" });
            ctx.Tags.Add(new Tag { Id = Guid.NewGuid(), Kind = TagKind.Resident, DisplayName = "常驻" });
            customId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = customId, Kind = TagKind.Custom, DisplayName = "项目A" });

            todoId = Guid.NewGuid();
            ctx.Todos.Add(new Todo { Id = todoId, Title = "x", CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
            ctx.TodoTags.Add(new TodoTag { TodoId = todoId, TagId = customId });
            await ctx.SaveChangesAsync();
        }

        var factory = new DbFactory(options);
        var registry = new TagRegistry(factory);
        var cmds = new TodoCommandService(factory, registry);

        await cmds.DeleteTagAsync(customId);

        await using (var ctx = new TodoTracerDbContext(options))
        {
            Assert.False(await ctx.Tags.AnyAsync(t => t.Id == customId));
            var tagIds = await ctx.TodoTags.Where(x => x.TodoId == todoId).Select(x => x.TagId).ToListAsync();
            Assert.Single(tagIds);
            Assert.Equal(inboxId, tagIds[0]);
        }
    }

    [Fact]
    public async Task Delete_reserved_tag_throws()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<TodoTracerDbContext>()
            .UseSqlite(conn)
            .Options;

        Guid todayId;

        await using (var ctx = new TodoTracerDbContext(options))
        {
            await ctx.Database.EnsureCreatedAsync();
            todayId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = todayId, Kind = TagKind.Today, DisplayName = "今日" });
            ctx.Tags.Add(new Tag { Id = Guid.NewGuid(), Kind = TagKind.FallbackInbox, DisplayName = "未完成" });
            await ctx.SaveChangesAsync();
        }

        var factory = new DbFactory(options);
        var registry = new TagRegistry(factory);
        var cmds = new TodoCommandService(factory, registry);

        await Assert.ThrowsAsync<InvalidOperationException>(() => cmds.DeleteTagAsync(todayId));
    }

    [Fact]
    public async Task Delete_custom_removes_smart_list_that_only_referenced_it()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<TodoTracerDbContext>()
            .UseSqlite(conn)
            .Options;

        Guid customId;
        Guid listId;

        await using (var ctx = new TodoTracerDbContext(options))
        {
            await ctx.Database.EnsureCreatedAsync();
            ctx.Tags.Add(new Tag { Id = Guid.NewGuid(), Kind = TagKind.FallbackInbox, DisplayName = "未完成" });
            customId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = customId, Kind = TagKind.Custom, DisplayName = "solo" });

            listId = Guid.NewGuid();
            ctx.SmartLists.Add(new SmartList { Id = listId, Name = "only", CombineMode = SmartListCombineMode.And });
            ctx.SmartListTags.Add(new SmartListTag { SmartListId = listId, TagId = customId });
            await ctx.SaveChangesAsync();
        }

        var factory = new DbFactory(options);
        var registry = new TagRegistry(factory);
        var cmds = new TodoCommandService(factory, registry);

        var deletedLists = await cmds.DeleteTagAsync(customId);

        Assert.Single(deletedLists);
        Assert.Equal(listId, deletedLists[0]);

        await using (var ctx = new TodoTracerDbContext(options))
        {
            Assert.False(await ctx.SmartLists.AnyAsync(x => x.Id == listId));
        }
    }

    private sealed class DbFactory(DbContextOptions<TodoTracerDbContext> options) : IDbContextFactory<TodoTracerDbContext>
    {
        public TodoTracerDbContext CreateDbContext() => new(options);
    }
}

/// <summary>
/// 「常驻」保留标签：收件箱语义、今日兜底与启动修复的一致性。
/// </summary>
public sealed class ResidentTagBehaviorTests
{
    [Fact]
    public async Task QueryInbox_skips_any_todo_with_resident_tag()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<TodoTracerDbContext>()
            .UseSqlite(conn)
            .Options;

        Guid inboxId;
        Guid residentId;
        Guid todoParkedId;
        Guid todoInboxId;

        await using (var ctx = new TodoTracerDbContext(options))
        {
            await ctx.Database.EnsureCreatedAsync();
            inboxId = Guid.NewGuid();
            residentId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = inboxId, Kind = TagKind.FallbackInbox, DisplayName = "未完成" });
            ctx.Tags.Add(new Tag { Id = residentId, Kind = TagKind.Resident, DisplayName = "常驻" });

            todoParkedId = Guid.NewGuid();
            todoInboxId = Guid.NewGuid();
            ctx.Todos.Add(new Todo { Id = todoParkedId, Title = "驻", CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
            ctx.Todos.Add(new Todo { Id = todoInboxId, Title = "箱", CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
            ctx.TodoTags.Add(new TodoTag { TodoId = todoParkedId, TagId = inboxId });
            ctx.TodoTags.Add(new TodoTag { TodoId = todoParkedId, TagId = residentId });
            ctx.TodoTags.Add(new TodoTag { TodoId = todoInboxId, TagId = inboxId });
            await ctx.SaveChangesAsync();
        }

        var factory = new ResidentDbFactory(options);
        var registry = new TagRegistry(factory);
        var q = new TodoQueryService(factory, registry);

        var rows = await q.QueryInboxAsync();
        Assert.Single(rows);
        Assert.Equal(todoInboxId, rows[0].Id);
    }

    [Fact]
    public async Task Repair_skips_resident_only_incomplete_todos()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<TodoTracerDbContext>()
            .UseSqlite(conn)
            .Options;

        Guid inboxId;
        Guid residentId;
        Guid todoId;

        await using (var ctx = new TodoTracerDbContext(options))
        {
            await ctx.Database.EnsureCreatedAsync();
            inboxId = Guid.NewGuid();
            residentId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = inboxId, Kind = TagKind.FallbackInbox, DisplayName = "未完成" });
            ctx.Tags.Add(new Tag { Id = residentId, Kind = TagKind.Resident, DisplayName = "常驻" });

            todoId = Guid.NewGuid();
            ctx.Todos.Add(new Todo { Id = todoId, Title = "r", CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
            ctx.TodoTags.Add(new TodoTag { TodoId = todoId, TagId = residentId });
            await ctx.SaveChangesAsync();
        }

        var factory = new ResidentDbFactory(options);
        var registry = new TagRegistry(factory);
        await DatabaseStartup.RepairIncompleteTodosMissingInboxAsync(factory, registry);

        await using (var ctx = new TodoTracerDbContext(options))
        {
            var tagIds = await ctx.TodoTags.Where(x => x.TodoId == todoId).Select(x => x.TagId).ToListAsync();
            Assert.Single(tagIds);
            Assert.Equal(residentId, tagIds[0]);
        }
    }

    [Fact]
    public async Task Create_with_initial_resident_does_not_add_inbox()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<TodoTracerDbContext>()
            .UseSqlite(conn)
            .Options;

        Guid inboxId;
        Guid residentId;

        await using (var ctx = new TodoTracerDbContext(options))
        {
            await ctx.Database.EnsureCreatedAsync();
            inboxId = Guid.NewGuid();
            residentId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = inboxId, Kind = TagKind.FallbackInbox, DisplayName = "未完成" });
            ctx.Tags.Add(new Tag { Id = residentId, Kind = TagKind.Resident, DisplayName = "常驻" });
            await ctx.SaveChangesAsync();
        }

        var factory = new ResidentDbFactory(options);
        var registry = new TagRegistry(factory);
        var cmds = new TodoCommandService(factory, registry);

        var todoId = await cmds.CreateTodoAsync("x", null, [residentId]);

        await using (var ctx = new TodoTracerDbContext(options))
        {
            var tagIds = await ctx.TodoTags.Where(x => x.TodoId == todoId).Select(x => x.TagId).ToListAsync();
            Assert.Single(tagIds);
            Assert.Equal(residentId, tagIds[0]);
        }
    }

    [Fact]
    public async Task Add_resident_to_inbox_todo_removes_inbox_tag()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<TodoTracerDbContext>()
            .UseSqlite(conn)
            .Options;

        Guid inboxId;
        Guid residentId;
        Guid todoId;

        await using (var ctx = new TodoTracerDbContext(options))
        {
            await ctx.Database.EnsureCreatedAsync();
            inboxId = Guid.NewGuid();
            residentId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = inboxId, Kind = TagKind.FallbackInbox, DisplayName = "未完成" });
            ctx.Tags.Add(new Tag { Id = residentId, Kind = TagKind.Resident, DisplayName = "常驻" });

            todoId = Guid.NewGuid();
            ctx.Todos.Add(new Todo { Id = todoId, Title = "a", CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
            ctx.TodoTags.Add(new TodoTag { TodoId = todoId, TagId = inboxId });
            await ctx.SaveChangesAsync();
        }

        var factory = new ResidentDbFactory(options);
        var registry = new TagRegistry(factory);
        var cmds = new TodoCommandService(factory, registry);
        await cmds.AddTagToTodoAsync(todoId, residentId);

        await using (var ctx = new TodoTracerDbContext(options))
        {
            var tagIds = await ctx.TodoTags.Where(x => x.TodoId == todoId).Select(x => x.TagId).ToListAsync();
            Assert.Single(tagIds);
            Assert.Equal(residentId, tagIds[0]);
        }
    }

    [Fact]
    public async Task Today_refresh_keeps_only_resident_when_today_cleared()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<TodoTracerDbContext>()
            .UseSqlite(conn)
            .Options;

        Guid todayId;
        Guid inboxId;
        Guid residentId;
        Guid todoId;

        await using (var ctx = new TodoTracerDbContext(options))
        {
            await ctx.Database.EnsureCreatedAsync();
            todayId = Guid.NewGuid();
            inboxId = Guid.NewGuid();
            residentId = Guid.NewGuid();
            ctx.Tags.Add(new Tag { Id = todayId, Kind = TagKind.Today, DisplayName = "今日" });
            ctx.Tags.Add(new Tag { Id = inboxId, Kind = TagKind.FallbackInbox, DisplayName = "未完成" });
            ctx.Tags.Add(new Tag { Id = residentId, Kind = TagKind.Resident, DisplayName = "常驻" });

            todoId = Guid.NewGuid();
            ctx.Todos.Add(new Todo { Id = todoId, Title = "x", CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
            ctx.TodoTags.Add(new TodoTag { TodoId = todoId, TagId = todayId });
            ctx.TodoTags.Add(new TodoTag { TodoId = todoId, TagId = residentId });
            await ctx.SaveChangesAsync();
        }

        var factory = new ResidentDbFactory(options);
        var anchorDb = Path.Combine(Path.GetTempPath(), "TodoTracer.Tests", Guid.NewGuid().ToString("N"), "resident_clock.db");
        Directory.CreateDirectory(Path.GetDirectoryName(anchorDb)!);
        var settingsSvc = new AppSettingsService(anchorDb);
        var cfg = await settingsSvc.GetAsync();
        cfg.TodayRefreshEnabled = true;
        cfg.TodayRefreshTime = new TimeOnly(0, 0);
        cfg.LastTodayRefreshLocalDate = null;
        await settingsSvc.SaveAsync(cfg);

        var tags = new TagRegistry(factory);
        var clock = new ResidentTodayClock(new DateTime(2026, 5, 10, 8, 0, 0), new DateOnly(2026, 5, 10));
        var sched = new TodayRefreshScheduler(factory, clock, settingsSvc, tags);
        await sched.RunIfDueAsync();

        await using (var ctx = new TodoTracerDbContext(options))
        {
            var tagIds = await ctx.TodoTags.Where(x => x.TodoId == todoId).Select(x => x.TagId).ToListAsync();
            Assert.DoesNotContain(todayId, tagIds);
            Assert.DoesNotContain(inboxId, tagIds);
            Assert.Contains(residentId, tagIds);
        }
    }

    private sealed class ResidentTodayClock(DateTime localNowDateTime, DateOnly today) : IClock
    {
        public DateTime UtcNow => DateTime.UtcNow;
        public DateTime LocalNow => localNowDateTime;
        public DateOnly LocalToday => today;
        public TimeZoneInfo LocalTimeZone => TimeZoneInfo.Local;
    }

    private sealed class ResidentDbFactory(DbContextOptions<TodoTracerDbContext> options) : IDbContextFactory<TodoTracerDbContext>
    {
        public TodoTracerDbContext CreateDbContext() => new(options);
    }
}

public sealed class HotkeyConfigValidationTests
{
    [Fact]
    public void Detects_duplicate_modifier_key_combo()
    {
        var list = new List<HotkeyBindingDto>
        {
            new(Guid.NewGuid(), HotkeyAction.ActivateMainWindow, HotkeyModifiers.Control, 0x54, null, null),
            new(Guid.NewGuid(), HotkeyAction.TimerStartPause, HotkeyModifiers.Control, 0x54, null, null),
        };
        var c = HotkeyConfigValidation.FindModifierKeyConflicts(list);
        Assert.Single(c);
    }

    [Fact]
    public void Detects_duplicate_between_foreground_slot_and_another_actions_background_slot()
    {
        var list = new List<HotkeyBindingDto>
        {
            new(Guid.NewGuid(), HotkeyAction.TimerNextTodo, HotkeyModifiers.Control, 0x09, null, null, true),
            new(Guid.NewGuid(), HotkeyAction.TimerPreviousTodo, HotkeyModifiers.Control, 0x58, null, null, true,
                HotkeyModifiers.Control, 0x09),
        };
        var c = HotkeyConfigValidation.FindModifierKeyConflicts(list);
        Assert.Single(c);
    }
}
