using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;

namespace Beam.UI.Views;

/// <summary>
/// Masked input for credentials (SEC-01). Avalonia's text box automation peer exposes the typed text through the
/// UI Automation value pattern even when it is masked, so this box reports an empty value to assistive technology
/// and screen scrapers while still accepting input.
/// </summary>
internal sealed class SettingsSecretTextBox : TextBox
{
    public SettingsSecretTextBox()
    {
        PasswordChar = '●';
        RevealPassword = false;
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    protected override AutomationPeer OnCreateAutomationPeer() => new SecretAutomationPeer(this);

    private sealed class SecretAutomationPeer : TextBoxAutomationPeer, IValueProvider
    {
        public SecretAutomationPeer(TextBox owner)
            : base(owner)
        {
        }

        string? IValueProvider.Value => string.Empty;

        bool IValueProvider.IsReadOnly => IsReadOnly;

        void IValueProvider.SetValue(string? value) => SetValue(value);

        protected override void OwnerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            // The base peer raises value-changed events carrying the old and new text; never announce a secret.
            if (e.Property != TextBox.TextProperty)
            {
                base.OwnerPropertyChanged(sender, e);
            }
        }
    }
}
