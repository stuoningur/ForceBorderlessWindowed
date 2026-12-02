using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;
using ForceBorderlessWindowed.Services;

namespace ForceBorderlessWindowed.Controls;

/// <summary>
/// Records a key combination: focus it, press e.g. Ctrl+Alt+P, and it shows "Ctrl + Alt + P".
/// A read-only TextBox underneath, so it looks like the other fields and screen readers read the
/// combination as its value. Tab and Shift+Tab still move the focus on. Esc stops recording (<see cref="IsRecording"/>
/// is false, the window then switches the global hotkeys on again) and the hotkey stays as it was. The focus stays
/// where it is, so Tab goes on from this field instead of starting over at the top of the window. It doesn't close
/// the window, so a stray Esc doesn't throw the window's edits away; a second Esc does what it does anywhere else.
/// Recording starts again when the field gets the focus or is clicked.
/// Needs an explicit style (BasedOn the TextBox style): implicit styles only apply to their exact type.
/// </summary>
public class HotkeyBox : TextBox
{
    public static readonly DependencyProperty HotkeyProperty = DependencyProperty.Register(
        nameof(Hotkey), typeof(Hotkey), typeof(HotkeyBox),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnHotkeyChanged));

    private static readonly DependencyPropertyKey IsRecordingPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsRecording), typeof(bool), typeof(HotkeyBox),
        new PropertyMetadata(false, (d, _) => ((HotkeyBox)d).OnIsRecordingChanged()));

    public static readonly DependencyProperty IsRecordingProperty = IsRecordingPropertyKey.DependencyProperty;

    /// <summary>Raised when recording starts or stops while the field keeps the focus (not when the focus moves away).</summary>
    public static readonly RoutedEvent RecordingChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(RecordingChanged), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(HotkeyBox));

    public event RoutedEventHandler RecordingChanged
    {
        add => AddHandler(RecordingChangedEvent, value);
        remove => RemoveHandler(RecordingChangedEvent, value);
    }

    /// <summary>
    /// The field takes the pressed keys as the hotkey: true while it has the focus, until Esc. Not the same as the
    /// focus, so Esc can end recording without the focus jumping to the window.
    /// </summary>
    public bool IsRecording => (bool)GetValue(IsRecordingProperty);

    /// <summary>True while the focus leaves: the change of <see cref="IsRecording"/> is then part of the focus change.</summary>
    private bool _focusLeaving;

    private void OnIsRecordingChanged()
    {
        if (_focusLeaving)
        {
            return;
        }

        RaiseEvent(new RoutedEventArgs(RecordingChangedEvent, this));

        // The visible description of what the field expects (and which keys still navigate) is not part of the field
        if (IsRecording)
        {
            RaiseAnnouncement(Strings.Hotkeys_Box_Recording);
        }
    }

    /// <summary>Tells a screen reader something that happened in the field, without moving its focus.</summary>
    internal virtual void RaiseAnnouncement(string text)
    {
        if (!IsLoaded || string.IsNullOrEmpty(text))
        {
            return;
        }

        (UIElementAutomationPeer.FromElement(this) ?? UIElementAutomationPeer.CreatePeerForElement(this))?.RaiseNotificationEvent(
            AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, text, "HotkeyBox");
    }

    public HotkeyBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        IsUndoEnabled = false;
        // No IME composition window popping up while recording
        InputMethod.SetIsInputMethodEnabled(this, false);
        UpdateText();
    }

    /// <summary>null = no hotkey set.</summary>
    public Hotkey? Hotkey
    {
        get => (Hotkey?)GetValue(HotkeyProperty);
        set => SetValue(HotkeyProperty, value);
    }

    private static void OnHotkeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((HotkeyBox)d).UpdateText();

    private void UpdateText() => Text = Hotkey is { } hotkey ? HotkeyRules.Format(hotkey) : Strings.Hotkeys_NotSet;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // With Alt held, WPF reports Key.System and the real key separately
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key,
        };
        var modifiers = Keyboard.Modifiers;

        // Not recording (after Esc): a normal read-only field, every key does what it does anywhere else
        if (!IsRecording)
        {
            // Space or Enter starts recording again, like a click does: the way back for keyboard-only use
            if (key is Key.Space or Key.Enter && modifiers == ModifierKeys.None)
            {
                BeginRecording();
                e.Handled = true;
                return;
            }

            base.OnPreviewKeyDown(e);
            return;
        }

        // Keyboard navigation keeps working
        if (key == Key.Tab && (modifiers & ~ModifierKeys.Shift) == 0)
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        // Everything else is ours: no window shortcuts, access keys or Alt menu while recording
        e.Handled = true;

        // Esc: stop recording, see summary. Modifiers alone: wait for the actual key.
        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            SetValue(IsRecordingPropertyKey, false);
            Select(0, 0);   // no longer "selected = ready to replace"
            return;
        }

        if (HotkeyRules.IsModifierKey(key))
        {
            return;
        }

        Record(new Hotkey(modifiers, key));
    }

    /// <summary>
    /// Sets a recorded combination, also one that never reached this field as a key press because another program
    /// has it as its hotkey (see HotkeyRecordingHook).
    /// </summary>
    public void Record(Hotkey hotkey)
    {
        Hotkey = hotkey;
        SelectAll();
        RaiseAnnouncement(Text);   // the field's value changes while it keeps the focus: not read out by itself
    }

    /// <summary>
    /// Starts recording on a field that may be focused already (after Esc, focus stays here, so no focus event does it).
    /// </summary>
    public void BeginRecording()
    {
        SetValue(IsRecordingPropertyKey, true);
        SelectAll();
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        SetValue(IsRecordingPropertyKey, true);
        SelectAll();   // "press a combination to replace this", like a selected text field
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        _focusLeaving = true;
        try
        {
            SetValue(IsRecordingPropertyKey, false);
        }
        finally
        {
            _focusLeaving = false;
        }
    }

    // Clicking the field again after Esc: it is focused already, so no focus event starts recording
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (IsKeyboardFocused && !IsRecording)
        {
            SetValue(IsRecordingPropertyKey, true);
            SelectAll();

            // Handled: the TextBox's own click handling would place the caret and drop the selection again
            e.Handled = true;
        }
    }
}
