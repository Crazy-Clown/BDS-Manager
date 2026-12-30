using System.Globalization;

namespace BdsManager.Service;

/// <summary>Data\service\service.log: what the service itself does. The servers and BDS Manager have logs of their own.</summary>
internal sealed class HostLog(string folder)
{
    private const long MaxSize = 1024 * 1024;
    private readonly object _gate = new();
    public string Path { get; } = System.IO.Path.Combine(folder, "service.log");

    public void Write(string message)
    {
        var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + message;
        lock (_gate)
        {
            try
            {
                if (File.Exists(Path) && new FileInfo(Path).Length > MaxSize) File.Move(Path, System.IO.Path.ChangeExtension(Path, ".old.log"), overwrite: true);
                File.AppendAllText(Path, line + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // the servers matter more than the log
        }
        if (Environment.UserInteractive) Console.WriteLine(line);
    }
}
