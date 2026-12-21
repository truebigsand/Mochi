using Mochi.Core.Tools;

namespace Mochi.App.Platform;

public sealed class ClipboardService : IClipboardService
{
    private readonly ClipboardAdapter _adapter = new();

    public string ReadText() => _adapter.ReadText();

    public void WriteText(string text) => _adapter.WriteText(text);
}
