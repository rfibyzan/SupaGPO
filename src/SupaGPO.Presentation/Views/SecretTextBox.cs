using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;

namespace SupaGPO.Presentation.Views;

/// <summary>
/// A text box for a secret (the Discord webhook URL). The stock text box hands its full text to UI Automation even
/// while it shows dots, so any program on the PC could read the secret; this one reports no value while masked.
/// </summary>
public class SecretTextBox : TextBox
{
    protected override Type StyleKeyOverride => typeof(TextBox);

    /// <summary>True while the text is drawn as dots.</summary>
    public bool Masked => PasswordChar != default && !RevealPassword;

    protected override AutomationPeer OnCreateAutomationPeer() => new SecretTextBoxAutomationPeer(this);

    private sealed class SecretTextBoxAutomationPeer(SecretTextBox owner) : ControlAutomationPeer(owner), IValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Edit;

        public bool IsReadOnly => owner.IsReadOnly;

        public string? Value => owner.Masked ? "" : owner.Text;

        public void SetValue(string? value) => owner.Text = value;
    }
}
