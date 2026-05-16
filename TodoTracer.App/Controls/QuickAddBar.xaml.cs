using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace TodoTracer.App.Controls;

public sealed partial class QuickAddBar : UserControl
{
    public QuickAddBar()
    {
        InitializeComponent();
    }

    public event EventHandler<string>? Submit;

    private void OnInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;

        var text = Input.Text.Trim();
        if (text.Length > 0)
        {
            Submit?.Invoke(this, text);
            Input.Text = string.Empty;
        }

        e.Handled = true;
    }

    public void FocusInput()
    {
        _ = Input.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
    }
}
