using TodoTracer.Core.Dtos;

namespace TodoTracer.Core;

/// <summary>标签下拉等场景下去重，避免同显示名在列表中出现多次（保留数据库已排序序列中的首次出现）。</summary>
public static class TagPickerList
{
    public static string NormalizedDisplayNameKey(string? displayName) =>
        displayName?.Trim().ToLowerInvariant() ?? string.Empty;

    /// <summary>
    /// 先按 <see cref="TagDto.Id"/> 去重，再按规范化显示名去重；不改变各首次出现之间的相对顺序。
    /// </summary>
    public static IReadOnlyList<TagDto> DeduplicatePreservingOrder(IEnumerable<TagDto> orderedTags)
    {
        ArgumentNullException.ThrowIfNull(orderedTags);
        return orderedTags
            .DistinctBy(t => t.Id)
            .DistinctBy(t => NormalizedDisplayNameKey(t.DisplayName))
            .ToList();
    }
}
