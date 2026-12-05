using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using SupaGPO.Presentation.ViewModels;

namespace SupaGPO.Presentation.Views;

public partial class WebhookView : UserControl
{
    public WebhookView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is WebhookViewModel vm) vm.CopyToClipboard = CopyAsync;
        };
    }

    private Task CopyAsync(string text) =>
        TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
