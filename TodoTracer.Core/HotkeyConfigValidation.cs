using TodoTracer.Core.Settings;

namespace TodoTracer.Core;

public static class HotkeyConfigValidation
{
    /// <summary>
    /// 检测多条绑定中是否存在相同的 Modifiers+VirtualKey。
    /// </summary>
    public static IReadOnlyList<string> FindModifierKeyConflicts(IReadOnlyList<HotkeyBindingDto> bindings)
    {
        var list = new List<string>();
        var byKey = new Dictionary<(uint Mods, uint Vk), HotkeyAction>();
        foreach (var b in bindings)
        {
            if (!HotkeyBindingHelpers.IsRegisterable(b))
                continue;

            var mods = (uint)b.Modifiers & 0x000Fu;
            var key = (mods, b.VirtualKey);
            if (byKey.TryGetValue(key, out var previous))
            {
                list.Add(
                    $"「{HotkeyLocalization.ActionDisplayName(previous)}」与「{HotkeyLocalization.ActionDisplayName(b.Action)}」均绑定为 {HotkeyFormatter.Format(mods, b.VirtualKey)}。");
            }
            else
            {
                byKey[key] = b.Action;
            }
        }

        return list;
    }
}
