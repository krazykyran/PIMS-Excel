using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Pims.App.Views;

public sealed partial class WelcomeSetupDialog : ContentDialog
{
    public WelcomeSetupDialog(string? displayName = null, string? userInitials = null)
    {
        InitializeComponent();
        DisplayNameBox.Text = displayName?.Trim() ?? string.Empty;
        InitialsBox.Text = userInitials?.Trim() ?? string.Empty;
    }

    public string DisplayName => DisplayNameBox.Text?.Trim() ?? string.Empty;

    public string UserInitials => InitialsBox.Text?.Trim().ToUpperInvariant() ?? string.Empty;

    private void ContentDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(InitialsBox.Text))
        {
            ValidationText.Visibility = Visibility.Visible;
            args.Cancel = true;
            return;
        }

        ValidationText.Visibility = Visibility.Collapsed;
    }
}
