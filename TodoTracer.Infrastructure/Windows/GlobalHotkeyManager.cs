using System.Diagnostics;
using System.Runtime.InteropServices;
using TodoTracer.Core;
using TodoTracer.Core.Services;
using TodoTracer.Core.Settings;

namespace TodoTracer.Infrastructure.Windows;

public sealed class GlobalHotkeyManager : IGlobalHotkeyManager, IDisposable
{
    private const uint SubclassId = 0x544F444F; // "TODO"
    private const int WmHotkey = 0x0312;

    private static readonly SubclassProc SubclassDelegate = SubclassStatic;

    private nint _hwnd;
    private GCHandle _selfPin;
    private readonly Dictionary<int, HotkeyRegistrationEntry> _idToEntry = new();
    private int _nextId = 1;
    private readonly object _gate = new();

    private List<HotkeyBindingDto>? _cachedBindings;
    /// <seealso cref="IGlobalHotkeyManager.SetForegroundRestrictedHotkeysEnabled"/>
    private bool _registerForegroundRestrictedHotkeys = true;

    private enum HotkeyDispatchKind
    {
        /// <summary>单一注册：<see cref="HotkeyBindingHelpers.GetEffectiveAllowBackground"/> 为 false 时仅前台触发。</summary>
        Unified,
        ForegroundOnly,
        BackgroundOnly
    }

    private readonly record struct HotkeyRegistrationEntry(HotkeyBindingDto Binding, HotkeyDispatchKind DispatchKind);

    public event EventHandler<HotkeyInvokedEventArgs>? HotkeyInvoked;

    public void Attach(nint hwnd)
    {
        lock (_gate)
        {
            if (_hwnd != 0)
                DetachCore();

            _hwnd = hwnd;
            if (_hwnd == 0)
                return;

            _selfPin = GCHandle.Alloc(this);
            var ok = SetWindowSubclass(_hwnd, SubclassDelegate, SubclassId, (nuint)(nint)GCHandle.ToIntPtr(_selfPin));
            if (!ok)
            {
                _selfPin.Free();
                _hwnd = 0;
                throw new InvalidOperationException("SetWindowSubclass failed.");
            }
        }
    }

    public void Detach()
    {
        lock (_gate)
        {
            DetachCore();
        }
    }

    public HotkeyApplyResult ApplyBindings(IReadOnlyList<HotkeyBindingDto> bindings)
    {
        lock (_gate)
        {
            _cachedBindings = bindings.ToList();

            if (_hwnd == 0)
                return HotkeyApplyResult.Failed(
                    [new HotkeyRegistrationFailure(
                        bindings.Count != 0
                            ? bindings[0]
                            : new HotkeyBindingDto(Guid.Empty, HotkeyAction.ActivateMainWindow,
                                HotkeyModifiers.None, 0, null, null),
                        unchecked((int)0x80004003))]); // E_POINTER 占位：窗口句柄未就绪

            return ReapplyCachedBindingsLocked();
        }
    }

    public HotkeyApplyResult SetForegroundRestrictedHotkeysEnabled(bool enabled)
    {
        lock (_gate)
        {
            _registerForegroundRestrictedHotkeys = enabled;
            if (_hwnd == 0 || _cachedBindings is null || _cachedBindings.Count == 0)
                return HotkeyApplyResult.Success;

            return ReapplyCachedBindingsLocked();
        }
    }

    private HotkeyApplyResult ReapplyCachedBindingsLocked()
    {
        var bindings = _cachedBindings ?? [];

        var backupPairs = _idToEntry.OrderBy(x => x.Key).Select(x => x.Value).ToList();
        var backupIds = _idToEntry.Keys.OrderBy(x => x).ToList();
        foreach (var id in backupIds)
            _ = UnregisterHotKey(_hwnd, id);

        _idToEntry.Clear();
        _nextId = 1;

        var failures = new List<HotkeyRegistrationFailure>();
        var staged = new List<KeyValuePair<int, HotkeyRegistrationEntry>>();

        void StageFailure(HotkeyBindingDto binding, int err, HotkeyRegistrationSlot slot) =>
            failures.Add(new HotkeyRegistrationFailure(binding, err, slot));

        bool TryRegister(uint mods, uint vk, HotkeyBindingDto binding, HotkeyDispatchKind kind, HotkeyRegistrationSlot slot)
        {
            var id = _nextId++;
            if (!RegisterHotKey(_hwnd, id, mods & 0x000F, vk))
            {
                var err = Marshal.GetLastWin32Error();
                Trace.WriteLine(
                    $"[GlobalHotkeyManager] RegisterHotKey 失败：Action={binding.Action}, Kind={kind}, Modifiers=0x{mods:X}, Vk=0x{vk:X2}, Id={id}, Win32={err}");
                StageFailure(binding, err, slot);
                return false;
            }

            staged.Add(new KeyValuePair<int, HotkeyRegistrationEntry>(id, new HotkeyRegistrationEntry(binding, kind)));
            return true;
        }

        foreach (var binding in bindings.Where(HotkeyBindingHelpers.IsRegisterable))
        {
            var fgMods = (uint)binding.Modifiers & 0x000F;
            if (HotkeyBindingHelpers.UsesSplitForegroundBackgroundRegistration(binding)
                && HotkeyBindingHelpers.IsBackgroundRegisterable(binding))
            {
                var bgMods = (uint)binding.BackgroundModifiers!.Value & 0x000F;
                var bgVk = binding.BackgroundVirtualKey!.Value;

                // 与原先的 TryRegister(fg) && TryRegister(bg) 一致：前景槽失败则不尝试后台槽。
                if (_registerForegroundRestrictedHotkeys
                    && !TryRegister(fgMods, binding.VirtualKey, binding, HotkeyDispatchKind.ForegroundOnly,
                        HotkeyRegistrationSlot.Foreground))
                    continue;

                _ = TryRegister(bgMods, bgVk, binding, HotkeyDispatchKind.BackgroundOnly,
                    HotkeyRegistrationSlot.Background);
            }
            else
            {
                var allowBg = HotkeyBindingHelpers.GetEffectiveAllowBackground(binding);
                if (allowBg || _registerForegroundRestrictedHotkeys)
                    _ = TryRegister(fgMods, binding.VirtualKey, binding, HotkeyDispatchKind.Unified,
                        HotkeyRegistrationSlot.Foreground);
            }
        }

        if (failures.Count > 0)
        {
            foreach (var id in staged.Select(p => p.Key))
                _ = UnregisterHotKey(_hwnd, id);
            staged.Clear();
            _nextId = 1;

            foreach (var entry in backupPairs)
            {
                var binding = entry.Binding;
                uint mods;
                uint vk;
                switch (entry.DispatchKind)
                {
                    case HotkeyDispatchKind.BackgroundOnly:
                        mods = (uint)binding.BackgroundModifiers!.Value & 0x000F;
                        vk = binding.BackgroundVirtualKey!.Value;
                        break;
                    default:
                        mods = (uint)binding.Modifiers & 0x000F;
                        vk = binding.VirtualKey;
                        break;
                }

                var id = _nextId++;
                if (!RegisterHotKey(_hwnd, id, mods & 0x000F, vk))
                    break;

                _idToEntry[id] = entry;
            }

            return HotkeyApplyResult.Failed(failures);
        }

        foreach (var pair in staged)
            _idToEntry[pair.Key] = pair.Value;

        return HotkeyApplyResult.Success;
    }

    public void Dispose()
    {
        Detach();
    }

    private void DetachCore()
    {
        if (_hwnd != 0)
        {
            foreach (var kv in _idToEntry.Keys.ToList())
                _ = UnregisterHotKey(_hwnd, kv);

            _idToEntry.Clear();
            _ = RemoveWindowSubclass(_hwnd, SubclassDelegate, SubclassId);
            _hwnd = 0;
        }

        if (_selfPin.IsAllocated)
        {
            _selfPin.Free();
        }
    }

    private nint SubclassWndProc(nint hWnd, uint uMsg, nint wParam, nint lParam, nuint uIdSubclass, nuint dwRefData)
    {
        if (uMsg == WmHotkey)
        {
            var id = (int)wParam;
            if (_idToEntry.TryGetValue(id, out var entry))
            {
                var binding = entry.Binding;
                switch (entry.DispatchKind)
                {
                    case HotkeyDispatchKind.Unified:
                        if (!HotkeyBindingHelpers.GetEffectiveAllowBackground(binding))
                        {
                            var fg = GetForegroundWindow();
                            if (fg == 0 || (fg != hWnd && !IsChild(hWnd, fg)))
                                return DefSubclassProc(hWnd, uMsg, wParam, lParam, uIdSubclass, dwRefData);
                        }

                        break;

                    case HotkeyDispatchKind.ForegroundOnly:
                    {
                        var fg = GetForegroundWindow();
                        if (fg == 0 || (fg != hWnd && !IsChild(hWnd, fg)))
                            return DefSubclassProc(hWnd, uMsg, wParam, lParam, uIdSubclass, dwRefData);
                        break;
                    }

                    case HotkeyDispatchKind.BackgroundOnly:
                    {
                        var fg = GetForegroundWindow();
                        if (fg != 0 && (fg == hWnd || IsChild(hWnd, fg)))
                            return DefSubclassProc(hWnd, uMsg, wParam, lParam, uIdSubclass, dwRefData);
                        break;
                    }
                }

                HotkeyInvoked?.Invoke(this, new HotkeyInvokedEventArgs(binding));
                return 0;
            }
        }

        return DefSubclassProc(hWnd, uMsg, wParam, lParam, uIdSubclass, dwRefData);
    }

    private static nint SubclassStatic(nint hWnd, uint uMsg, nint wParam, nint lParam, nuint uIdSubclass, nuint dwRefData)
    {
        var self = (GlobalHotkeyManager)GCHandle.FromIntPtr((nint)dwRefData).Target!;
        return self.SubclassWndProc(hWnd, uMsg, wParam, lParam, uIdSubclass, dwRefData);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint SubclassProc(nint hWnd, uint uMsg, nint wParam, nint lParam, nuint uIdSubclass, nuint dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(nint hWnd, SubclassProc pfnSubclass, nuint uIdSubclass, nuint dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(nint hWnd, SubclassProc pfnSubclass, nuint uIdSubclass);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hWnd, uint uMsg, nint wParam, nint lParam, nuint uIdSubclass, nuint dwRefData);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(nint hWnd, int id);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsChild(nint hWndParent, nint hWnd);
}
