using TodoTracer.Core;
using TodoTracer.Core.Dtos;

namespace TodoTracer.Tests;

public sealed class TagPickerListTests
{
    [Fact]
    public void DeduplicatePreservingOrder_collapses_same_guid_twice()
    {
        var id = Guid.NewGuid();
        var ordered = new[]
        {
            new TagDto(id, TagKind.Custom, "a", 1, 0),
            new TagDto(id, TagKind.Custom, "a", 2, 0),
        };
        var result = TagPickerList.DeduplicatePreservingOrder(ordered);
        Assert.Single(result);
        Assert.Equal(id, result[0].Id);
    }

    [Fact]
    public void DeduplicatePreservingOrder_keeps_first_when_display_names_collide()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var third = Guid.NewGuid();
        var ordered = new[]
        {
            new TagDto(first, TagKind.Custom, "dup", 1, 0),
            new TagDto(second, TagKind.Custom, "dup", 2, 0),
            new TagDto(third, TagKind.Custom, "z", 0, 0),
        };
        var result = TagPickerList.DeduplicatePreservingOrder(ordered);
        Assert.Equal(2, result.Count);
        Assert.Equal(first, result[0].Id);
        Assert.Equal(third, result[1].Id);
    }

    [Fact]
    public void DeduplicatePreservingOrder_treats_case_and_trim_as_same_key()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var ordered = new[]
        {
            new TagDto(a, TagKind.Custom, " App ", 1, 0),
            new TagDto(b, TagKind.Custom, "app", 2, 0),
        };
        var result = TagPickerList.DeduplicatePreservingOrder(ordered);
        Assert.Single(result);
        Assert.Equal(a, result[0].Id);
    }
}
