namespace BdsManager.Web;

/// <summary>What BDS Manager tells the web server when it starts it, and the exit codes it can tell back.</summary>
internal sealed record WebOptions(int Port, string Certificate, bool LocalOnly = false, string? Folder = null, bool MachineKeys = false)
{
    public const int BadArguments = 2;
    public const int NoCertificate = 3;
    public const int PortInUse = 4;

    public static bool TryParse(IReadOnlyList<string> args, out WebOptions options, out string problem)
    {
        options = new WebOptions(0, "");
        problem = "";
        int? port = null;
        string? certificate = null;
        var localOnly = false;
        var machineKeys = false;
        string? folder = null;
        for (var i = 0; i < args.Count; i++)
        {
            var value = i + 1 < args.Count ? args[i + 1] : null;
            switch (args[i])
            {
                case "--port" when int.TryParse(value, out var p) && p is > 0 and < 65536:
                    port = p;
                    i++;
                    break;
                case "--folder" when !string.IsNullOrWhiteSpace(value):
                    folder = value;
                    i++;
                    break;
                case "--local":
                    localOnly = true;
                    break;
                case "--machine-keys":
                    machineKeys = true;
                    break;
                case "--certificate" when !string.IsNullOrWhiteSpace(value):
                    certificate = value;
                    i++;
                    break;
                default:
                    problem = $"Unknown or incomplete argument: {args[i]}";
                    return false;
            }
        }
        if (port == null || certificate == null)
        {
            problem = "Usage: BDS-Manager-Web --port <1-65535> --certificate <file.pfx> [--local] [--folder <data folder>] (the password on standard input)";
            return false;
        }
        options = new WebOptions(port.Value, certificate, localOnly, folder, machineKeys);
        return true;
    }
}
