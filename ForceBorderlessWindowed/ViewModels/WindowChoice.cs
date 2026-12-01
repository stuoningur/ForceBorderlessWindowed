namespace ForceBorderlessWindowed.ViewModels;

/// <summary>One window of a running program in the "Use current title / class" choice.</summary>
/// <param name="Class">The window class; empty if unknown.</param>
/// <remarks>ToString is what the menu item and screen readers say: the title, and the class if there is one.</remarks>
public sealed record WindowChoice(string Title, string Class)
{
    public string Label => Class.Length == 0 ? Title : $"{Title}  ·  {Class}";

    public override string ToString() => Label;
}
