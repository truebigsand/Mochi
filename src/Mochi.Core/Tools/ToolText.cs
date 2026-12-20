using System.Text;

namespace Mochi.Core.Tools;

internal static class ToolText
{
    public static string Truncate(string? text, int maxLength, string suffix = "…（已截断）")
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        return text.Length <= maxLength ? text : text[..maxLength] + suffix;
    }

    public static string DescribeProcess(ProcessResult result, int maxChars = 12_000, string? timeoutMessage = null)
    {
        var builder = new StringBuilder();
        if (result.TimedOut)
        {
            builder.AppendLine(timeoutMessage ?? "命令超时，进程树已终止。");
        }
        else if (result.Canceled)
        {
            builder.AppendLine(timeoutMessage ?? "命令已取消，进程树已终止。");
        }
        else
        {
            builder.AppendLine($"退出码：{result.ExitCode}");
        }

        if (!string.IsNullOrWhiteSpace(result.StdOut))
        {
            builder.AppendLine("标准输出：").AppendLine(result.StdOut.TrimEnd());
        }

        if (!string.IsNullOrWhiteSpace(result.StdErr))
        {
            builder.AppendLine("标准错误：").AppendLine(result.StdErr.TrimEnd());
        }

        if (string.IsNullOrWhiteSpace(result.StdOut) && string.IsNullOrWhiteSpace(result.StdErr))
        {
            builder.AppendLine("（无输出）");
        }

        return Truncate(builder.ToString().TrimEnd(), maxChars);
    }
}
