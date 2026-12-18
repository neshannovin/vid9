using System.IO;
using System.Text;

namespace BatchVideoStudio.App;

internal static class StartupDiagnostics
{
    public static string LogFilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BatchVideoStudio", "logs", "startup.log");

    public static void Write(string message, Exception? exception = null)
    {
        try
        {
            var directory = Path.GetDirectoryName(LogFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            var builder = new StringBuilder();
            builder.Append('[').Append(DateTimeOffset.Now.ToString("O")).Append("] ");
            builder.AppendLine(message);
            if (exception is not null)
                builder.AppendLine(exception.ToString());
            builder.AppendLine();
            File.AppendAllText(LogFilePath, builder.ToString(), new UTF8Encoding(false));
        }
        catch
        {
            // Diagnostics must never prevent the application from starting.
        }
    }
}
