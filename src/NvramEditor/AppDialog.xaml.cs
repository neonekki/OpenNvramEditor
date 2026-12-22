using System.Windows;

namespace NvramEditor;

public enum DialogChoice { Cancel, Confirm, Alternative }

public sealed record ChangeRow(string Name, string OldValue, string NewValue);

/// <summary>Themed replacement for MessageBox. Esc and the close button always mean Cancel.</summary>
public partial class AppDialog : Window
{
    private DialogChoice _choice = DialogChoice.Cancel;

    private AppDialog() => InitializeComponent();

    /// <param name="danger">Gives Cancel the focus and Enter, and colors the text of the confirm button red.</param>
    public static DialogChoice Ask(
        Window? owner, string title, string message, string confirm,
        string cancel = "Cancel", string? alternative = null,
        string? details = null, IReadOnlyList<ChangeRow>? changes = null, bool danger = false)
    {
        var dialog = Create(owner, title, message, details, changes, danger);
        dialog.ConfirmBtn.Content = confirm;
        dialog.ConfirmBtn.Style = (Style)dialog.FindResource(danger ? "DangerButton" : "AccentButton");
        dialog.CancelBtn.Content = cancel;
        dialog.AlternativeBtn.Content = alternative;
        dialog.AlternativeBtn.Visibility = alternative is null ? Visibility.Collapsed : Visibility.Visible;

        var safeChoice = danger ? dialog.CancelBtn : dialog.ConfirmBtn;
        safeChoice.IsDefault = true;
        dialog.Loaded += (_, _) => safeChoice.Focus();
        dialog.ShowDialog();
        return dialog._choice;
    }

    public static void Info(Window? owner, string title, string message, string? details = null, bool isError = false)
    {
        var dialog = Create(owner, title, message, details, null, isError);
        dialog.ConfirmBtn.Visibility = Visibility.Collapsed;
        dialog.AlternativeBtn.Visibility = Visibility.Collapsed;
        dialog.CancelBtn.Content = "Close";
        dialog.CancelBtn.IsDefault = true;
        dialog.Loaded += (_, _) => dialog.CancelBtn.Focus();
        dialog.ShowDialog();
    }

    private static AppDialog Create(
        Window? owner, string title, string message, string? details, IReadOnlyList<ChangeRow>? changes, bool warning)
    {
        var dialog = new AppDialog { Title = title };
        // An owner that was never shown makes ShowDialog throw.
        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        var hasDetails = !string.IsNullOrWhiteSpace(details);
        var hasChanges = changes is { Count: > 0 };
        dialog.HeadingText.Text = title;
        dialog.MessageText.Text = message;
        dialog.DetailsBox.Text = details?.Trim() ?? string.Empty;
        dialog.DetailsBox.Visibility = hasDetails ? Visibility.Visible : Visibility.Collapsed;
        dialog.ChangesGrid.ItemsSource = changes;
        dialog.ChangesGrid.Visibility = hasChanges ? Visibility.Visible : Visibility.Collapsed;
        dialog.DetailsHost.Visibility = hasDetails || hasChanges ? Visibility.Visible : Visibility.Collapsed;
        dialog.WarningIcon.Visibility = warning ? Visibility.Visible : Visibility.Collapsed;
        return dialog;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Ui.ApplyWindowFrame(this);
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => CloseWith(DialogChoice.Confirm);
    private void Alternative_Click(object sender, RoutedEventArgs e) => CloseWith(DialogChoice.Alternative);

    private void CloseWith(DialogChoice choice)
    {
        _choice = choice;
        Close();
    }
}
