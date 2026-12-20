namespace BdsManager;

/// <summary>A one-line label whose first words can have a colour of their own, such as "Online" in green before the rest.</summary>
internal sealed class LeadColourLabel : Label
{
    private string _lead = "";

    /// <summary>The start of the text that gets <see cref="LeadColour"/>; empty for none.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Lead
    {
        get => _lead;
        set
        {
            if (_lead == value) return;
            _lead = value;
            Invalidate();
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color LeadColour { get; set; } = Ore.Green;

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_lead.Length == 0 || !Text.StartsWith(_lead, StringComparison.Ordinal))
        {
            base.OnPaint(e);
            return;
        }
        // As a Label draws its text, in two parts: the lead in its colour, then the rest right after it.
        const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        var area = new Rectangle(Padding.Left, Padding.Top, ClientSize.Width - Padding.Horizontal, ClientSize.Height - Padding.Vertical);
        TextRenderer.DrawText(e.Graphics, _lead, Font, area, LeadColour, flags);
        var leadWidth = TextRenderer.MeasureText(e.Graphics, _lead, Font, area.Size, flags | TextFormatFlags.NoPadding).Width;
        var rest = area with { X = area.X + leadWidth, Width = Math.Max(0, area.Width - leadWidth) };
        TextRenderer.DrawText(e.Graphics, Text[_lead.Length..], Font, rest, ForeColor, flags);
    }
}
