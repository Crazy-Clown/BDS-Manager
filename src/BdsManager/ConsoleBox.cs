using System.Text;

namespace BdsManager;

/// <summary>The console's text. Minecraft's colour codes in a line are shown as colours, as the players see them.</summary>
internal sealed class ConsoleBox : RichTextBox
{
    public ConsoleBox()
    {
        ReadOnly = true;
        DetectUrls = false;
        ScrollBars = RichTextBoxScrollBars.Vertical;
        BorderStyle = BorderStyle.None;
        Font = new Font("Consolas", 10f);
    }

    public void AddLine(string line)
    {
        Write(line + "\n");
        ScrollToCaret();
    }

    /// <summary>Shows this text in place of what is there, at its end or its beginning.</summary>
    public void ShowAll(string text, bool toEnd = true)
    {
        Clear();
        // Lines without colours go in together: one at a time is slow for a long console.
        var plain = new StringBuilder();
        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (!line.Contains(ConsoleInput.Sign))
            {
                plain.Append(line).Append('\n');
                continue;
            }
            Write(plain.ToString());
            plain.Clear();
            Write(line + "\n");
        }
        if (plain.Length > 0) plain.Length--; // the text ended with a line break already
        Write(plain.ToString());
        SelectionStart = toEnd ? TextLength : 0;
        ScrollToCaret();
    }

    private void Write(string text)
    {
        if (text.Length == 0) return;
        foreach (var (part, colour) in ConsoleInput.Runs(text))
        {
            SelectionStart = TextLength;
            SelectionLength = 0;
            SelectionColor = colour is { } c && Readable(c) ? c : ForeColor;
            AppendText(part);
        }
    }

    /// <summary>White on a white console, say, is shown in the console's own colour.</summary>
    private bool Readable(Color colour) => Math.Abs(Light(colour) - Light(BackColor)) >= 70;

    private static double Light(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
}
