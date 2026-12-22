using System.Globalization;
using System.IO;
using System.Windows.Input;
using Shortcut.Core;
using Shortcut.Tools.ColorPicker;
using Shortcut.Tools.HtmlViewer;
using Shortcut.Tools.JsonViewer;
using Shortcut.Tools.LiveMagnifier;
using Shortcut.Tools.PasswordGenerator;
using Shortcut.Tools.PresentationPointer;
using Shortcut.Tools.ScreenCapture;
using Shortcut.Tools.ScreenRuler;
using Shortcut.Tools.TextDiff;
using Shortcut.Tools.TextExpander;
using Shortcut.Tools.TextTools;
using Shortcut.Tools.XmlViewer;
using Drawing = System.Drawing;

namespace Shortcut.Tests;

public sealed class CoreAndToolsTests
{
    [Fact]
    public void ChordHotkeyDefinition_FormatsAndExtractsPrefix()
    {
        var xmlHotkey = new HotkeyDefinition(ModifierKeys.Control | ModifierKeys.Alt, Key.F, Key.X);
        Assert.True(xmlHotkey.IsChord);
        Assert.Equal("Ctrl + Alt + F + X", xmlHotkey.DisplayText);
        Assert.Equal("Ctrl + Alt + F", xmlHotkey.GetPrefix().DisplayText);
        Assert.False(xmlHotkey.GetPrefix().IsChord);
    }

    [Fact]
    public void XmlViewer_ParsesFormatsSearchesAndGuardsXxe()
    {
        const string sampleXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <Invoice id="INV-100" currency="TRY">
              <!-- Sample comment -->
              <Items>
                <Item code="A1"><Price>150</Price></Item>
                <Item code="B2"><Price>275</Price><Note><![CDATA[raw <tag> & text]]></Note></Item>
              </Items>
            </Invoice>
            """;

        XmlParseResult parsed = XmlViewerService.Parse(sampleXml);
        Assert.True(parsed.IsValid);
        Assert.NotNull(parsed.RootNode);
        Assert.Equal(7, parsed.ElementCount);
        Assert.Equal(4, parsed.AttributeCount);
        Assert.Equal("/Invoice", parsed.RootNode!.XPath);

        XmlTreeNode itemsNode = parsed.RootNode.Children.Single(c => c.Name == "Items");
        Assert.Equal("/Invoice/Items/Item[2]", itemsNode.Children[1].XPath);

        string minified = XmlViewerService.Minify(sampleXml);
        Assert.DoesNotContain('\n', minified);
        Assert.Contains("  <Items>", XmlViewerService.FormatPretty(minified));

        Assert.Equal(1, XmlViewerService.ApplySearch(parsed.RootNode, "B2"));
        Assert.True(itemsNode.Children[1].IsMatch && itemsNode.Children[1].IsVisible);
        Assert.False(itemsNode.Children[0].IsVisible);
        Assert.Equal(0, XmlViewerService.ApplySearch(parsed.RootNode, string.Empty));
        Assert.True(itemsNode.Children[0].IsVisible);

        XmlXPathResult xpathNodeMatch = XmlViewerService.ApplyXPathSearch(parsed.RootNode, parsed.Document, "//Item[@code='B2']");
        Assert.True(xpathNodeMatch.IsValid);
        Assert.Equal(1, xpathNodeMatch.MatchCount);

        XmlXPathResult xpathScalar = XmlViewerService.ApplyXPathSearch(parsed.RootNode, parsed.Document, "count(//Item)");
        Assert.True(xpathScalar.IsValid);
        Assert.Equal("2", xpathScalar.ScalarValue);

        XmlParseResult dtd = XmlViewerService.Parse("<!DOCTYPE foo [<!ENTITY xxe SYSTEM 'file:///etc/passwd'>]><foo>&xxe;</foo>");
        Assert.False(dtd.IsValid);
    }

    [Fact]
    public void HtmlViewer_ParsesBeautifiesAndReportsWarningLines()
    {
        const string messyHtml =
            """<!DOCTYPE html><html><head><meta charset="utf-8"><style>body{margin:0;}a:hover{color:blue;}</style></head><body><p>Merhaba <strong>Dünya</strong></p><pre>  a\n  b</pre><script>if(a<b){x();}</script></body></html>""";

        string pretty = HtmlViewerService.FormatPretty(messyHtml);
        Assert.Contains("<p>Merhaba <strong>Dünya</strong></p>", pretty);
        Assert.Contains("a:hover {", pretty);
        Assert.Contains("<pre>  a", pretty);

        HtmlParseResult unclosed = HtmlViewerService.Parse("<div>\n  <p>ok</p>\n  <span>unclosed\n</div>");
        Assert.NotEmpty(unclosed.Warnings);
        Assert.NotNull(unclosed.FirstWarningLine);
    }

    [Fact]
    public void JsonViewer_PreservesTurkishCharsAndBuildsPaths()
    {
        const string sampleJson = """{"kullanıcı":"Şükrü","aktif":true,"siparişler":[{"id":1,"tutar":125.5},{"id":2,"tutar":340}]}""";
        JsonParseResult parsed = JsonViewerService.Parse(sampleJson);
        Assert.True(parsed.IsValid);
        Assert.NotNull(parsed.RootNode);

        JsonTreeNode orders = parsed.RootNode!.Children.Single(c => c.Key == "siparişler");
        Assert.Equal("$.siparişler[1].tutar", orders.Children[1].Children.Single(c => c.Key == "tutar").JsonPath);

        string pretty = JsonViewerService.FormatPretty(sampleJson);
        Assert.Contains("\"Şükrü\"", pretty);
        Assert.Equal(1, JsonViewerService.ApplySearch(parsed.RootNode, "340"));
    }

    [Fact]
    public void DataFormatConverter_ConvertsXmlJsonCsvAndCSharpClasses()
    {
        const string sampleJson = """{"kullanıcı":"Şükrü","siparişler":[{"id":1,"tutar":125.5},{"id":2,"tutar":340}]}""";
        string csharp = DataFormatConverter.JsonToCSharpModels(sampleJson);
        Assert.Contains("public class RootModel", csharp);
        Assert.DoesNotContain("record ", csharp);
        Assert.Contains("{ get; set; }", csharp);

        string xmlClasses = DataFormatConverter.XmlToCSharpClasses("<Musteri id=\"1\"><Tel>05321234567</Tel><Siparis tutar=\"10\">A</Siparis><Siparis tutar=\"20\">B</Siparis></Musteri>");
        Assert.Contains("[XmlRoot(\"Musteri\")]", xmlClasses);
        Assert.Contains("public string Tel { get; set; }", xmlClasses);
        Assert.Contains("List<Siparis>", xmlClasses);

        string singleCsv = DataFormatConverter.JsonToCsv("""{"glossary":{"title":"example","items":["GML","XML"]}}""");
        Assert.Contains("glossary.title", singleCsv);
        Assert.Contains("GML; XML", singleCsv);

        string unescapedXml = DataFormatConverter.UnescapeXml("&lt;Root id=&quot;1&quot;&gt;&lt;Ad&gt;Ali&lt;/Ad&gt;&lt;/Root&gt;");
        Assert.Contains("<Root id=\"1\">", unescapedXml);

        string sortedXml = DataFormatConverter.SortXml("<Root z=\"1\" a=\"2\"><Zeta>1</Zeta><Alpha>2</Alpha></Root>");
        Assert.True(sortedXml.IndexOf("a=\"2\"", StringComparison.Ordinal) < sortedXml.IndexOf("z=\"1\"", StringComparison.Ordinal));
        Assert.True(sortedXml.IndexOf("<Alpha>", StringComparison.Ordinal) < sortedXml.IndexOf("<Zeta>", StringComparison.Ordinal));
    }

    [Fact]
    public void PasswordGenerator_GeneratesRandomAndPassphrase()
    {
        Assert.Equal(18, PasswordGeneratorService.Generate(new PasswordOptions { Length = 18 }).Length);

        var phraseOpts = new PasswordOptions
        {
            UsePassphrase = true,
            WordCount = 4,
            PassphraseSeparator = ".",
            PassphraseIncludeNumber = true,
            PassphraseCapitalize = true
        };
        string phrase = PasswordGeneratorService.Generate(phraseOpts);
        Assert.Equal(5, phrase.Split('.').Length);
        Assert.True(PasswordGeneratorService.EvaluateStrength(phraseOpts).EntropyBits > 30);
    }

    [Fact]
    public void ColorPickerAndRulerAndScreenCapture_CoreMathWorks()
    {
        var accent = new RgbColor(79, 140, 255);
        Assert.Equal("#4F8CFF", ColorPickerService.ToHex(accent));
        Assert.False(ColorPickerService.TryParseColor("# ff", out _));
        Assert.Equal(10, ColorPickerService.GenerateShades(accent).Count);
        Assert.Equal(4, ColorPickerService.GenerateHarmonies(accent).Count);
        Assert.Equal(21.0, ColorPickerService.GetContrastRatio(new RgbColor(0, 0, 0), new RgbColor(255, 255, 255)), 2);

        var m = new RulerMeasurement(100, 200, 420, 380);
        Assert.Equal("320x180", m.FormatCompact());
        Assert.Equal("16:9", m.FormatAspectRatio());

        using var src = new Drawing.Bitmap(160, 100, Drawing.Imaging.PixelFormat.Format32bppArgb);
        var annotations = new List<CaptureAnnotation>
        {
            new(AnnotationToolKind.Arrow, new Drawing.PointF(20, 20), new Drawing.PointF(120, 20), Drawing.Color.Red, 4f),
            new(AnnotationToolKind.StepBadge, new Drawing.PointF(80, 60), new Drawing.PointF(80, 60), Drawing.Color.Red, StepNumber: 1)
        };
        Assert.Equal(0, ScreenCaptureService.HitTestAnnotation(annotations, new Drawing.PointF(70, 20), 160, 100));
        Assert.Equal(1, ScreenCaptureService.HitTestAnnotation(annotations, new Drawing.PointF(80, 60), 160, 100));

        using Drawing.Bitmap? cropped = ScreenCaptureService.CropBitmap(src, new Drawing.PointF(10, 10), new Drawing.PointF(110, 70), out Drawing.Rectangle rect);
        Assert.NotNull(cropped);
        Assert.Equal(100, rect.Width);
        Assert.Equal(60, rect.Height);
    }

    [Fact]
    public void TextExpander_ExpandsTokensAndFiltersExcludedProcesses()
    {
        var fixedTime = new DateTime(2026, 12, 18, 22, 35, 0);
        ExpandedSnippetResult res = TextExpanderService.Expand(
            "Tarih: {tarih} {saat} | Keep: {guid} | Son: {imlec}!",
            new PasswordOptions { Length = 10 },
            nowOverride: fixedTime);

        Assert.Contains("18.12.2026 22:35", res.Text);
        Assert.Contains("{guid}", res.Text);
        Assert.Equal(1, res.LeftArrowStepsBack);

        var settings = new TextExpanderSettings();
        settings.EnsureDefaults();
        settings.ExcludedProcesses = TextExpanderSettings.ParseExcludedProcesses("cmd.exe, WindowsTerminal, mstsc, CMD");
        Assert.Equal(3, settings.ExcludedProcesses.Count);
        Assert.True(settings.IsProcessExcluded("cmd"));
        Assert.True(settings.IsProcessExcluded("WindowsTerminal.exe"));
        Assert.False(settings.IsProcessExcluded("notepad"));
    }

    [Fact]
    public void TextDiffAndTextTools_WorkAccurately()
    {
        DiffResult diff = TextDiffService.Compute("a\nb\nc", "a\nB\nc\nd");
        Assert.Equal(1, diff.ModifiedCount);
        Assert.Equal(1, diff.AddedCount);
        Assert.True(TextDiffService.Compute("  Merhaba  ", "merhaba", new DiffOptions(IgnoreWhitespace: true, IgnoreCase: true)).AreIdentical);

        Assert.Equal("İSTANBUL IĞDIR", TextToolsService.ToUpperTurkish("istanbul ığdır").Text);
        Assert.Equal("orderItemId", TextToolsService.ToCamelCase("order_item_id").Text);
        Assert.Equal("('1001', 'O''Brien')", TextToolsService.ToSqlInQuoted("1001\nO'Brien").Text);
        Assert.Equal($"1001{Environment.NewLine}O'Brien", TextToolsService.SplitToLines("('1001', 'O''Brien')").Text);
        Assert.Equal("foo # bar #", TextToolsService.ReplaceAll("foo 12 bar 34", @"\d+", "#", caseSensitive: false, useRegex: true).Text);
    }

    [Fact]
    public void UrlFetcherAndSafeFileLoaderAndUpdater_ValidateSafetyRules()
    {
        Assert.True(UrlContentFetcher.LooksLikeHttpUrl("https://api.example.com/data.json"));
        Assert.False(UrlContentFetcher.LooksLikeHttpUrl("file:///C:/secret.txt"));
        Assert.True(UrlContentFetcher.TryNormalizeHttpUrl("localhost:5000/api", out Uri? localUri, out _));
        Assert.Equal("http://localhost:5000/api", localUri!.AbsoluteUri);
        Assert.False(UrlContentFetcher.TryNormalizeHttpUrl("javascript:alert(1)", out _, out _));

        string withBase = UrlContentFetcher.InjectHtmlBaseHref("<html><head><title>X</title></head><body></body></html>", "https://example.com/p.html");
        Assert.Contains("<base href=\"https://example.com/p.html\">", withBase);

        string tempHistory = Path.Combine(Path.GetTempPath(), $"shortcut-url-hist-{Environment.ProcessId}.json");
        try
        {
            UrlContentFetcher.RecordRecentUrl("https://example.com/a.json", tempHistory);
            UrlContentFetcher.RecordRecentUrl("https://example.com/b.json", tempHistory);
            UrlContentFetcher.RecordRecentUrl("https://example.com/a.json", tempHistory);
            IReadOnlyList<string> hist = UrlContentFetcher.GetRecentUrls(tempHistory);
            Assert.Equal(2, hist.Count);
            Assert.Equal("https://example.com/a.json", hist[0]);
        }
        finally
        {
            if (File.Exists(tempHistory)) File.Delete(tempHistory);
        }

        string tempText = Path.Combine(Path.GetTempPath(), $"shortcut-safe-{Environment.ProcessId}.txt");
        try
        {
            File.WriteAllText(tempText, "Merhaba Dünya");
            Assert.Equal("Merhaba Dünya", SafeFileLoader.ReadTextSafe(tempText));
        }
        finally
        {
            if (File.Exists(tempText)) File.Delete(tempText);
        }

        Assert.True(UpdateService.TryParseTagVersion("v0.2.2", out Version parsedVer));
        Assert.Equal(new Version(0, 2, 2, 0), parsedVer);
        Assert.False(UpdateService.TryParseGitHubReleaseJson(
            """{"tag_name":"v9.9.9","assets":[{"name":"Shortcut.exe","size":5000000,"browser_download_url":"https://evil.example/Shortcut.exe"}]}""",
            out _,
            out _));
    }
}

