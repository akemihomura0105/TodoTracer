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
            foreach (var (mods, vk) in EnumeratePhysicalHotkeySlots(b))
            {
                var key = (mods, vk);
                if (byKey.TryGetValue(key, out var previous))
                {
                    list.Add(
                        $"「{HotkeyLocalization.ActionDisplayName(previous)}」与「{HotkeyLocalization.ActionDisplayName(b.Action)}」均绑定为 {HotkeyFormatter.Format(mods, vk)}。");
                }
                else
                {
                    byKey[key] = b.Action;
                }
            }
        }

        return list;
    }

    /// <summary>用于冲突检测：每条绑定可能贡献 1～2 个 Modifiers+VK 物理注册槽。</summary>
    public static IEnumerable<(uint Mods, uint Vk)> EnumeratePhysicalHotkeySlots(HotkeyBindingDto b)
    {
        if (!HotkeyBindingHelpers.IsRegisterable(b))
            yield break;

        var fgMods = (uint)b.Modifiers & 0x000Fu;
        yield return (fgMods, b.VirtualKey);

        if (HotkeyBindingHelpers.UsesSplitForegroundBackgroundRegistration(b)
            && HotkeyBindingHelpers.IsBackgroundRegisterable(b))
        {
            var bgMods = (uint)b.BackgroundModifiers!.Value & 0x000Fu;
            yield return (bgMods, b.BackgroundVirtualKey!.Value);
        }
    }
}
