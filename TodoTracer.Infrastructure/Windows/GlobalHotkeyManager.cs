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
    private readonly Dictionary<int, HotkeyBindingDto> _idToBinding = new();
    private int _nextId = 1;
    private readonly object _gate = new();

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
            if (_hwnd == 0)
                return HotkeyApplyResult.Failed(
                    [new HotkeyRegistrationFailure(
                        bindings.Count != 0
                            ? bindings[0]
                            : new HotkeyBindingDto(Guid.Empty, HotkeyAction.ActivateMainWindow,
                                HotkeyModifiers.None, 0, null, null),
                        unchecked((int)0x80004003))]); // E_POINTER 占位：窗口句柄未就绪

            // 备份当前已注册映射（id -> binding），用于失败回滚
            var backupPairs = _idToBinding.OrderBy(x => x.Key).Select(x => x.Value).ToList();
            var backupIds = _idToBinding.Keys.OrderBy(x => x).ToList();
            foreach (var id in backupIds)
                _ = UnregisterHotKey(_hwnd, id);

            _idToBinding.Clear();
            _nextId = 1;

            var failures = new List<HotkeyRegistrationFailure>();
            foreach (var binding in bindings.Where(HotkeyBindingHelpers.IsRegisterable))
            {
                var mods = (uint)binding.Modifiers & 0x000F;
                var id = _nextId++;
                if (!RegisterHotKey(_hwnd, id, mods, binding.VirtualKey))
                {
                    var err = Marshal.GetLastWin32Error();
                    Trace.WriteLine(
                        $"[GlobalHotkeyManager] RegisterHotKey 失败：Action={binding.Action}, Modifiers=0x{(uint)binding.Modifiers:X}, Vk=0x{binding.VirtualKey:X2}, Id={id}, Win32={err}");
                    failures.Add(new HotkeyRegistrationFailure(binding, err));
                }
                else
                {
                    _idToBinding[id] = binding;
                }
            }

            if (failures.Count == 0)
                return HotkeyApplyResult.Success;

            // 回滚：注销刚刚成功注册的热键
            foreach (var id in _idToBinding.Keys.ToList())
                _ = UnregisterHotKey(_hwnd, id);
            _idToBinding.Clear();
            _nextId = 1;

            // 恢复备份
            foreach (var binding in backupPairs)
            {
                var mods = (uint)binding.Modifiers & 0x000F;
                var id = _nextId++;
                if (!RegisterHotKey(_hwnd, id, mods, binding.VirtualKey))
                    break;

                _idToBinding[id] = binding;
            }

            return HotkeyApplyResult.Failed(failures);
        }
    }

    public void Dispose()
    {
        Detach();
    }

    private void DetachCore()
    {
        if (_hwnd != 0)
        {
            foreach (var kv in _idToBinding.Keys.ToList())
            {
                _ = UnregisterHotKey(_hwnd, kv);
            }

            _idToBinding.Clear();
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
            if (_idToBinding.TryGetValue(id, out var binding))
            {
                if (!HotkeyBindingHelpers.GetEffectiveAllowBackground(binding))
                {
                    var fg = GetForegroundWindow();
                    if (fg == 0 || (fg != hWnd && !IsChild(hWnd, fg)))
                        return DefSubclassProc(hWnd, uMsg, wParam, lParam, uIdSubclass, dwRefData);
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
