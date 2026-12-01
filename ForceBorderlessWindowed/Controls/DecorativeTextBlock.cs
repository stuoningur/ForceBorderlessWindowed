using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace ForceBorderlessWindowed.Controls;

/// <summary>
/// Text that only decorates, hidden from screen readers: a suggestion greyed into an empty field, which the field's
/// help text and the button next to it already say. Otherwise it is read as a stray second text.
/// </summary>
public class DecorativeTextBlock : TextBlock
{
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}
