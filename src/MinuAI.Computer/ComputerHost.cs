namespace MinuAI.Computer;

public sealed record WindowInfo(string Title, int ProcessId, int X, int Y, int Width, int Height);

/// <summary>
/// Everything Computer Use needs from the operating system. The real host drives
/// the desktop; tests use a fake so nothing on screen is touched.
/// </summary>
public interface IComputerHost
{
    byte[] Screenshot();

    void Move(int x, int y);

    void Click(int x, int y, string button, int count);

    void Scroll(int x, int y, int delta);

    void Type(string text);

    void Key(string chord);

    IReadOnlyList<WindowInfo> Windows();

    bool Focus(string titlePart);

    string ForegroundTitle();
}
