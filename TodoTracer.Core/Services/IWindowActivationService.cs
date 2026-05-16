namespace TodoTracer.Core.Services;

public interface IWindowActivationService
{
    void Activate(nint hwnd);

    /// <summary>
    /// 若窗口已是前台且未最小化则最小化；否则调用 <see cref="Activate"/>。
    /// </summary>
    void ActivateOrMinimizeIfForeground(nint hwnd);
}
