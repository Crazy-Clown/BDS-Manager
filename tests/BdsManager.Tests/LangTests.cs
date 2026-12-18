using System.Drawing;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using BdsManager;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BdsManager.Tests;

/// <summary>These tests change the language of the whole program, so no other test may run at the same time.</summary>
[CollectionDefinition("Language", DisableParallelization = true)]
public sealed class LanguageCollection;

[Collection("Language")]
public sealed class LangTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("bds-lang-").FullName;

    public void Dispose()
    {
        Lang.Use(Lang.English);
        Directory.Delete(_folder, recursive: true);
    }

    public static TheoryData<string> Translations => new("german", "french", "spanish", "arabic", "chinese-simplified", "chinese-traditional");

    /// <summary>Simplified Chinese has one Chinese font for everything; any other language has the usual fonts back.</summary>
    [Fact]
    public void Simplified_Chinese_has_its_own_font_in_open_windows()
    {
        var (usualBody, usualLabel) = (Ore.Body, Ore.Label);
        using var form = new Form();
        var plain = new Label { Font = Ore.Body };
        var bold = new Label { Font = Ore.BodySized(14f, FontStyle.Bold) };
        var pixel = new Button { Font = Ore.Label };
        var console = new TextBox { Font = new Font("Consolas", 10f) };
        var inherits = new Label();
        var panel = new Panel { Font = Ore.Heading };
        panel.Controls.Add(inherits);
        form.Controls.AddRange([plain, bold, pixel, console, panel]);
        try
        {
            var before = Ore.FontsInUse;
            Assert.False(Ore.UseLanguage("de"));
            Assert.True(Ore.UseLanguage("zh-Hans"));
            Ore.Refont(form, before);
            Assert.Equal("Microsoft YaHei UI", Ore.Body.FontFamily.Name);
            Assert.Equal(Ore.Body, plain.Font);
            Assert.Equal(("Microsoft YaHei UI", 14f, FontStyle.Bold), (bold.Font.FontFamily.Name, bold.Font.Size, bold.Font.Style));
            Assert.Equal(Ore.Label, pixel.Font);
            Assert.Equal(("Microsoft YaHei UI", usualLabel.Size), (pixel.Font.FontFamily.Name, pixel.Font.Size));
            Assert.Equal("Consolas", console.Font.FontFamily.Name);
            Assert.Equal(Ore.Heading, inherits.Font);

            before = Ore.FontsInUse;
            Assert.False(Ore.UseLanguage("zh-CN"));
            Assert.True(Ore.UseLanguage("zh-Hant"));
            Ore.Refont(form, before);
            Assert.Equal(usualBody, plain.Font);
            Assert.Equal(usualLabel, pixel.Font);
            Assert.Equal((usualBody.FontFamily.Name, 14f), (bold.Font.FontFamily.Name, bold.Font.Size));
            Assert.Equal(Ore.Heading, inherits.Font);
        }
        finally { Ore.UseLanguage(null); }
    }

    private static string[] Placeholders(string text) =>
        [.. Regex.Matches(text, @"\{(\w+)\}").Select(m => m.Groups[1].Value).Distinct().Order()];

    /// <summary>Catches a text that was added to the code but not to english.json, so it could never be translated.</summary>
    [Fact]
    public void Every_text_in_the_code_is_in_the_English_file()
    {
        static string Numbered(string text) { var i = 0; return Regex.Replace(text, @"\{[A-Za-z]\w*\}", _ => $"{{{i++}}}"); }
        var known = Lang.OfficialTexts()[Lang.English].Values.Select(Numbered).ToHashSet();
        var missing = new List<string>();
        var count = 0;
        foreach (var file in Directory.GetFiles(SourceFolder(), "*.cs"))
            foreach (var call in CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (call.Expression.ToString() != "T" || call.ArgumentList.Arguments.Count != 1) continue;
                if (TextOf(call.ArgumentList.Arguments[0].Expression) is not { } text) continue; // T(variable)
                count++;
                if (!known.Contains(text.Trim())) missing.Add($"{Path.GetFileName(file)}: {text.Trim()}");
            }
        Assert.True(count > 800);
        Assert.True(missing.Count == 0, string.Join("\n", missing));
    }

    private static string SourceFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "BdsManager"));

    /// <summary>The text of "a" + $"b {c}" as T sees it: "ab {0}". Null if it isn't written out in the code.</summary>
    private static string? TextOf(ExpressionSyntax expression)
    {
        var slots = 0;
        string? Part(ExpressionSyntax e) => e switch
        {
            BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } sum => Part(sum.Left) is { } a && Part(sum.Right) is { } b ? a + b : null,
            LiteralExpressionSyntax literal => literal.Token.ValueText,
            InterpolatedStringExpressionSyntax filled => string.Concat(filled.Contents.Select(c => c is InterpolatedStringTextSyntax t
                ? t.TextToken.ValueText.Replace("{{", "{").Replace("}}", "}")
                : $"{{{slots++}}}")),
            _ => null,
        };
        return Part(expression);
    }

    [Theory]
    [MemberData(nameof(Translations))]
    public void Every_translation_is_complete_and_keeps_the_placeholders(string language)
    {
        var all = Lang.OfficialTexts();
        var (english, other) = (all[Lang.English], all[language]);
        Assert.Equal(english.Keys.Order(), other.Keys.Order());
        foreach (var (key, text) in english)
        {
            Assert.False(string.IsNullOrWhiteSpace(other[key]), key);
            Assert.True(Placeholders(text).SequenceEqual(Placeholders(other[key])), $"{key}: {other[key]}");
            // The choices in a file dialog: descriptions are translated, patterns aren't.
            if (text.Contains("|*.")) Assert.Equal(text.Split('|').Where((_, i) => i % 2 == 1), other[key].Split('|').Where((_, i) => i % 2 == 1));
        }
    }

    [Fact]
    public void Texts_are_shown_in_the_language_in_use()
    {
        Assert.Null(Lang.Use("german"));
        Assert.Equal("Deutsch", Lang.CurrentName);
        Assert.Equal("Server starten", Lang.T("Start Server"));
        Assert.Equal("  Server starten\n", Lang.T("  Start Server\n"));
        var count = 3;
        Assert.Equal("3 Spieler sind online", Lang.T($"{count} players are online"));
        Assert.Equal("Überleben", Lang.Value("survival"));
        Assert.Equal("Not a text of the app", Lang.T("Not a text of the app"));

        Lang.Use(Lang.English);
        Assert.Equal("Start Server", Lang.T("Start Server"));
    }

    [Fact]
    public void A_missing_language_falls_back_to_English()
    {
        Assert.NotNull(Lang.Use("klingon"));
        Assert.Equal(Lang.English, Lang.Current);
        Assert.NotNull(Lang.Use(@"..\secret"));
        Assert.Equal("Start Server", Lang.T("Start Server"));
    }

    [Theory]
    [InlineData("de-DE", "german")]
    [InlineData("de-AT", "german")]
    [InlineData("fr-CA", "french")]
    [InlineData("es-MX", "spanish")]
    [InlineData("ar-SA", "arabic")]
    [InlineData("ar-EG", "arabic")]
    [InlineData("zh-CN", "chinese-simplified")]
    [InlineData("zh-SG", "chinese-simplified")]
    [InlineData("zh-TW", "chinese-traditional")]
    [InlineData("zh-HK", "chinese-traditional")]
    [InlineData("en-US", "english")]
    [InlineData("pt-BR", "brazilian")]   // a file for that very country
    [InlineData("pt-PT", "portuguese")]  // a file for the language in general
    [InlineData("it-CH", "italian")]     // a file for another country, rather than English
    [InlineData("ja-JP", "english")]     // no such language
    [InlineData("", "english")]
    public void The_language_of_Windows_is_found(string windows, string expected)
    {
        Lang.Choice[] own = [new("brazilian", "Português (Brasil)", "pt-BR"), new("portuguese", "Português", "pt"), new("italian", "Italiano", "it-IT"), new("odd", "Odd")];
        Assert.Equal(expected, Lang.ForWindows([.. own, .. Lang.Choices()], System.Globalization.CultureInfo.GetCultureInfo(windows)).File);
    }

    [Fact]
    public void Without_a_chosen_language_that_of_Windows_is_used()
    {
        Assert.Equal("", new AppSettings().Language);
        Assert.Null(Lang.Use(""));
        Assert.Equal(Lang.ForWindows().File, Lang.Current);
    }

    [Fact]
    public void A_text_with_an_unknown_placeholder_is_not_used()
    {
        Assert.Equal("{1} von {0}", Lang.Numbered("{total} von {done}", ["done", "total"]));
        Assert.Null(Lang.Numbered("{done} von {alle}", ["done", "total"]));
    }

    private static string FileWith(params (string Key, string Text)[] texts)
    {
        var all = new JsonObject();
        foreach (var (key, text) in texts) all[key] = text;
        return new JsonObject { ["language"] = "Test", ["texts"] = all }.ToJsonString();
    }

    private string TextIn(string file, string key) =>
        (string?)JsonNode.Parse(File.ReadAllText(Path.Combine(_folder, file)))!["texts"]![key] ?? "(none)";

    [Fact]
    public void Updating_the_files_adds_new_texts_and_keeps_the_users_own()
    {
        Dictionary<string, string> Official(params (string, string)[] texts) => new() { ["test"] = FileWith(texts) };
        Lang.UpdateFiles(_folder, Official(("a", "A1"), ("b", "B1"), ("gone", "G1")));
        Assert.Equal("A1", TextIn("test.json", "a"));

        // The user changes "a"; the next version changes "a" and "b", adds "c" and no longer has "gone".
        File.WriteAllText(Path.Combine(_folder, "test.json"), FileWith(("a", "mine"), ("b", "B1"), ("gone", "G1")));
        File.WriteAllText(Path.Combine(_folder, "own.json"), FileWith(("a", "another language")));
        Lang.UpdateFiles(_folder, Official(("a", "A2"), ("b", "B2"), ("c", "C2")));
        Assert.Equal("mine", TextIn("test.json", "a"));
        Assert.Equal("B2", TextIn("test.json", "b"));
        Assert.Equal("C2", TextIn("test.json", "c"));
        Assert.Equal("(none)", TextIn("test.json", "gone"));
        Assert.Equal("another language", TextIn("own.json", "a"));

        // Still the user's own after another start, and a damaged file is left for the user to repair.
        Lang.UpdateFiles(_folder, Official(("a", "A3"), ("b", "B2"), ("c", "C2")));
        Assert.Equal("mine", TextIn("test.json", "a"));
        File.WriteAllText(Path.Combine(_folder, "test.json"), "{ oops");
        Lang.UpdateFiles(_folder, Official(("a", "A4")));
        Assert.Equal("{ oops", File.ReadAllText(Path.Combine(_folder, "test.json")));
    }

    [Fact]
    public void An_open_window_changes_language_and_back() => OreTests.OnUiThread(() =>
    {
        var world = "Refresh"; // a world that happens to be called like a button
        using var form = new Form();
        var start = new Button { Text = Lang.T("Start Server") };
        var refresh = new Button { Text = Lang.T("Refresh") };
        var question = new Label { Text = Lang.T($"Delete the world \"{world}\"?") };
        var typed = new TextBox { Text = "Refresh" };
        // Two English texts with the same translation must each find their way back.
        var exit = new Button { Text = Lang.T("Exit") };
        var quit = new Button { Text = Lang.T("Quit") };
        form.Controls.AddRange([start, refresh, question, typed, exit, quit]);
        LangForms.Remember(form);
        foreach (var language in new[] { "german", "french", "spanish", "arabic", "chinese-simplified", "chinese-traditional", Lang.English })
        {
            var to = new Lang.Switcher();
            Lang.Use(language);
            LangForms.Switch(to, form);
            Assert.Equal(Lang.T("Start Server"), start.Text);
            Assert.Equal(Lang.T("Refresh"), refresh.Text);
            Assert.Equal(Lang.T($"Delete the world \"{world}\"?"), question.Text);
            Assert.Contains("Refresh", question.Text);
            Assert.Equal("Refresh", typed.Text);
            Assert.Equal(Lang.T("Exit"), exit.Text);
            Assert.Equal(Lang.T("Quit"), quit.Text);
        }
        Assert.Equal("Start Server", start.Text);
        Assert.Equal("Quit", quit.Text);
    });
}
