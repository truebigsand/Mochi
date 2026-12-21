namespace Mochi.Core.Tools;

public interface IClipboardService
{
    string ReadText();
    void WriteText(string text);
}
