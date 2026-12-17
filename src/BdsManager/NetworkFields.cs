namespace BdsManager;

/// <summary>The settings in use, as the boxes on the Network Settings page show them until they are edited. Local is blank if it is the same as Udp.</summary>
internal sealed record NetworkValues(string Port, string Udp, string Local, string Ip);

/// <summary>The boxes of one instance on the Network Settings page. See MainForm.Internet.cs.</summary>
internal sealed class NetworkFields
{
    public readonly OreTextBox ServerPortBox = new() { Width = 200, Text = "19132" };
    public readonly OreButton ApplyPortButton = new() { Text = T("Apply Port"), AutoSize = true };
    public readonly Label FirewallStatus = new() { AutoSize = true, Margin = new Padding(3, 5, 3, 4) };
    public readonly OreButton TcpRuleButton = new() { Text = T("TCP Rule"), AutoSize = true, AccessibleDescription = T("Show this rule of the Windows Firewall") };
    public readonly OreButton UdpRuleButton = new() { Text = T("UDP Rule"), AutoSize = true, AccessibleDescription = T("Show this rule of the Windows Firewall") };
    public readonly OreButton AdaptersButton = new() { Shield = true, Text = T("Network Adapters"), AutoSize = true, AccessibleDescription = T("Opens the network connections of Windows") };
    public readonly OreButton WindowsFirewallButton = new() { Shield = true, Text = T("Windows Firewall"), AutoSize = true, AccessibleDescription = T("Opens Windows Defender Firewall, where the inbound rules are") };
    public readonly OreButton OtherFirewallButton = new() { AutoSize = true, Visible = false }; // in place of those for the Windows Firewall
    public Control? RulesLabel;
    public readonly OreButton FirewallButton = new() { Text = T("Update Firewall Rules"), AutoSize = true };
    public readonly OreTextBox PublicIpBox = new() { Width = 300 }; // fits a full IPv6 address
    public readonly OreRadioButton Ipv4Radio = new() { Text = "IPv4", AutoSize = true, Anchor = AnchorStyles.Left };
    public readonly OreRadioButton Ipv6Radio = new() { Text = "IPv6", AutoSize = true, Anchor = AnchorStyles.Left };
    public readonly OreButton DetectIpButton = new() { Text = T("Detect Public IP"), AutoSize = true };
    public readonly OreCheckBox AutoPublicIpBox = new()
    {
        Text = T("Keep the public IP up to date automatically"),
        AutoSize = true,
        Switch = true,
        Margin = new Padding(3, 2, 3, 3),
    };
    public readonly OreTextBox UdpPortsBox = new() { Width = 200, PlaceholderText = "e.g. 19135-19155" };
    public readonly OreTextBox LocalPortsBox = new() { Width = 200, PlaceholderText = T("Same as UDP ports") };
    public readonly OreButton ApplyUdpPortsButton = new() { Text = T("Apply Ports"), AutoSize = true };
    public readonly OreButton ApplyInternetButton = new()
    {
        Text = T("Apply Settings"),
        AutoSize = true,
        Kind = ButtonKind.Primary,
    };
    public readonly OreButton ResetNetworkButton = new() { Text = T("Reset to Current"), AutoSize = true, Enabled = false, Kind = ButtonKind.Caution };
    public readonly Label InternetCurrent = new() { AutoSize = true, Margin = new Padding(3, 5, 3, 4) };

    public readonly OreComboBox AdapterBox = new() { Width = 300, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = T("Network interface") };
    public readonly Label AdapterHint = new() { AutoSize = true, UseMnemonic = false, Margin = new Padding(6, 9, 3, 3) };
    public readonly NoticeBox PathNotice = new(); // another internet connection than the one Windows uses
    public readonly FactTiles AdapterFacts = new() { PerLine = 3 };
    public readonly OreButton AdapterIpButton = new() { Text = T("Change IP Settings…"), AutoSize = true };
    public readonly OreButton AdapterTestButton = new() { Text = T("Test Connection"), AutoSize = true };
    public (bool Running, string Text) Ports; // for the title of the section
    public List<string> AdapterIds = []; // of the rows of AdapterBox

    public NetworkValues Values { get; set; } = new("", "", "", "");

    /// <summary>The section they are in, once the page has it.</summary>
    public OreSection? Section { get; set; }
}
