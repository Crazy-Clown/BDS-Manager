namespace BdsManager.Tests;

public sealed class FirewallProtectionTests
{
    private static FirewallProtection? Read(string on, string products) => FirewallProtection.Parse($$"""{"On":{{on}},"Products":{{products}}}""");

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void Without_other_products_the_windows_firewall_decides_if_it_is_on(string on, bool decides)
    {
        var read = Read(on, "[]")!;
        Assert.Equal((decides, decides, 0), (read.WindowsOn, read.WindowsDecides, read.Others.Count));
    }

    [Fact]
    public void A_product_that_is_on_decides_instead()
    {
        var read = Read("true", """[{"Name":"Demo Firewall","State":266240,"Path":"\"C:\\Demo\\fw.exe\""},{"Name":"Demo Firewall","State":266240,"Path":""}]""")!;
        Assert.False(read.WindowsDecides);
        Assert.Equal(new FirewallProduct("Demo Firewall", @"C:\Demo\fw.exe"), Assert.Single(read.Others));
    }

    [Theory]
    [InlineData(262144)] // off
    [InlineData(270336)] // snoozed
    [InlineData(274432)] // expired
    public void Products_that_are_not_on_do_not_count(int state) =>
        Assert.True(Read("true", $$"""[{"Name":"Demo Firewall","State":{{state}},"Path":""}]""")!.WindowsDecides);

    [Fact]
    public void A_product_without_a_program_has_none() =>
        Assert.Null(Assert.Single(Read("false", """[{"Name":"Demo Firewall","State":4096,"Path":""}]""")!.Others).Program);

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"On":null,"Products":[]}""")]
    public void What_cannot_be_read_is_unknown(string json) => Assert.Null(FirewallProtection.Parse(json));
}
