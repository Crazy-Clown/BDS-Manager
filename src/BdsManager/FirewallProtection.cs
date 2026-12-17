using System.Text.Json;

namespace BdsManager;

/// <param name="Program">What Windows Security opens for it; null if it didn't say.</param>
public sealed record FirewallProduct(string Name, string? Program);

/// <summary>Which firewall protects this PC.</summary>
/// <param name="WindowsOn">The Windows Firewall is on, for the networks the PC is connected to.</param>
/// <param name="Others">Firewalls of other makers that are on, with the names Windows Security shows for them.</param>
public sealed record FirewallProtection(bool WindowsOn, IReadOnlyList<FirewallProduct> Others)
{
    /// <summary>The rules of the Windows Firewall decide who can connect.</summary>
    public bool WindowsDecides => WindowsOn && Others.Count == 0;

    private const string Script = """
        $ErrorActionPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [Text.Encoding]::UTF8
        $products = @(Get-CimInstance -Namespace root/SecurityCenter2 -ClassName FirewallProduct | ForEach-Object { [pscustomobject]@{ Name = [string]$_.displayName; State = [int]$_.productState; Path = [string]$_.pathToSignedProductExe } })
        if ($products.Count -eq 0) {
          foreach ($p in (New-Object -ComObject HNetCfg.FwProducts)) { if (@($p.RuleCategories) -contains 2) { $products += [pscustomobject]@{ Name = [string]$p.DisplayName; State = 4096; Path = "" } } }
        }
        $fw = New-Object -ComObject HNetCfg.FwPolicy2
        $on = $null
        if ($fw) { $now = $fw.CurrentProfileTypes; $on = $true; foreach ($t in 1, 2, 4) { if (($now -band $t) -and -not $fw.FirewallEnabled($t)) { $on = $false } } }
        ConvertTo-Json -Compress -InputObject ([pscustomobject]@{ On = $on; Products = $products })
        """;

    /// <summary>Asks Windows; no administrator rights are needed. Null if it couldn't be read.</summary>
    public static async Task<FirewallProtection?> ReadAsync()
    {
        var output = await FirewallRules.RunQueryAsync(Script);
        return output == null ? null : Parse(output);
    }

    public static FirewallProtection? Parse(string json)
    {
        try
        {
            using var read = JsonDocument.Parse(json);
            var root = read.RootElement;
            if (root.GetProperty("On").ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
            var others = new List<FirewallProduct>();
            if (root.GetProperty("Products") is { ValueKind: JsonValueKind.Array } products)
                foreach (var product in products.EnumerateArray())
                {
                    // Windows Security keeps products that are turned off or expired in its list too: 1 in this place is on.
                    var isOn = (product.GetProperty("State").GetInt32() >> 12 & 0xF) == 1;
                    if (isOn && product.GetProperty("Name").GetString() is { Length: > 0 } name && others.All(o => o.Name != name))
                        others.Add(new(name, product.TryGetProperty("Path", out var path) && path.GetString() is { Length: > 0 } program ? Environment.ExpandEnvironmentVariables(program.Trim('"')) : null));
                }
            return new FirewallProtection(root.GetProperty("On").GetBoolean(), others);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { return null; }
    }
}
