namespace MinuAI.Computer;

public enum ActionRisk
{
    Unknown,
    ReadOnly,
    Input,
    Dangerous
}

/// <summary>
/// Which actions need a human "yes" before they touch the desktop.
/// Read-only actions never ask; input actions ask unless the user chose auto mode.
/// </summary>
public static class ComputerPolicy
{
    public static ActionRisk Classify(string tool) => tool switch
    {
        "screen.capture" or "window.list" or "window.foreground" or "mouse.move" => ActionRisk.ReadOnly,
        "mouse.click" or "mouse.scroll" or "keyboard.type" or "keyboard.key" or "window.focus"
            => ActionRisk.Input,
        _ => ActionRisk.Unknown
    };

    public static bool NeedsConfirmation(bool autoMode, ActionRisk risk) => risk switch
    {
        ActionRisk.ReadOnly => false,
        ActionRisk.Input => !autoMode,
        _ => true
    };
}
