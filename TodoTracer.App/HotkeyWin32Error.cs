namespace TodoTracer.App;

internal static class HotkeyWin32Error
{
    internal static string Describe(int code) => code switch
    {
        1409 => "该组合键可能已被其他程序占用（热键重复注册）。",
        1419 => "系统拒绝此次热键注册。",
        unchecked((int)0x80004003) => "主窗口尚未就绪，无法注册全局热键。",
        _ => $"系统返回错误 {code}（0x{(uint)code:X}）。"
    };
}
