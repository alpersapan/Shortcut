using System.Windows;
using System.Windows.Controls;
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
using Shortcut.UI;

namespace Shortcut.Tests;

public sealed class WpfUiSmokeTests
{
    [Fact]
    public void AllToolViewsAndHubWindow_InstantiateCleanlyOnStaThread()
    {
        Exception? uiEx = null;
        var done = new ManualResetEventSlim();

        var thread = new Thread(() =>
        {
            try
            {
                var host = new DummyToolHost();
                var settings = new AppSettings();
                settings.TextExpander.EnsureDefaults();
                settings.PinnedToolIds.Add("password-generator");
                settings.CollapsedCategories.Add(ToolCategory.Ekran.GetStorageKey());
                var settingsService = new SettingsService();

                _ = new PasswordGeneratorView(host, settings, settingsService);
                _ = new ColorPickerView(host, settings, settingsService);
                _ = new ScreenCaptureView(host);
                _ = new XmlViewerView(host);
                _ = new HtmlViewerView(host);
                _ = new JsonViewerView(host);
                _ = new TextDiffView(host);
                _ = new TextToolsView(host);

                using var teEngine = new TextExpanderEngine(settings, settingsService, System.Windows.Threading.Dispatcher.CurrentDispatcher);
                _ = new TextExpanderView(host, settings, settingsService, teEngine);

                ITool[] allTools =
                [
                    new PasswordGeneratorTool(settings, settingsService),
                    new TextExpanderTool(settings, settingsService, teEngine),
                    new TextToolsTool(),
                    new ColorPickerTool(settings, settingsService),
                    new ScreenRulerTool(),
                    new ScreenCaptureTool(),
                    new PresentationPointerTool(),
                    new LiveMagnifierTool(),
                    new XmlViewerTool(),
                    new HtmlViewerTool(),
                    new JsonViewerTool(),
                    new TextDiffTool()
                ];

                Assert.Equal(3, allTools.Count(t => t.Category == ToolCategory.Metinsel));
                Assert.Equal(3, allTools.Count(t => t.Category == ToolCategory.Gorsel));
                Assert.Equal(2, allTools.Count(t => t.Category == ToolCategory.Ekran));
                Assert.Equal(4, allTools.Count(t => t.Category == ToolCategory.Goruntuleyici));

                var hub = new HubWindow(
                    allTools,
                    new HotkeyDefinition(ModifierKeys.Control | ModifierKeys.Alt, Key.Space),
                    settings,
                    settingsService,
                    _ => { },
                    () => { });
                hub.Measure(new Size(474, 580));
                hub.Arrange(new Rect(0, 0, 474, 580));
                hub.UpdateLayout();

                var listBox = (ListBox)hub.FindName("ToolsListBox")!;
                var searchBox = (TextBox)hub.FindName("SearchTextBox")!;

                List<HubCategoryHeaderItem> initialHeaders = listBox.Items.OfType<HubCategoryHeaderItem>().ToList();
                Assert.Equal(5, initialHeaders.Count);
                Assert.True(initialHeaders[0].IsPinnedGroup);
                Assert.True(initialHeaders.Single(h => h.Title == "Ekran").IsCollapsed);

                searchBox.Text = "mercek";
                List<HubCategoryHeaderItem> searchHeaders = listBox.Items.OfType<HubCategoryHeaderItem>().ToList();
                Assert.Single(searchHeaders);
                Assert.False(searchHeaders[0].IsCollapsed);
                Assert.Contains(ToolCategory.Ekran.GetStorageKey(), settings.CollapsedCategories);

                searchBox.Text = string.Empty;
                Assert.True(listBox.Items.OfType<HubCategoryHeaderItem>().Single(h => h.Title == "Ekran").IsCollapsed);

                hub.CloseForShutdown();

                var chord = new ChordHintWindow();
                chord.UpdateChordState(new ChordStateChangedEventArgs(
                    true,
                    "Ctrl + Alt + F",
                    [
                        new ChordOption(Key.X, "XML Görüntüleyici", () => { }),
                        new ChordOption(Key.H, "HTML Görüntüleyici", () => { }),
                        new ChordOption(Key.J, "JSON Görüntüleyici", () => { }),
                        new ChordOption(Key.D, "Metin Karşılaştırma", () => { })
                    ]));
                chord.CloseForShutdown();

                var presCanvas = new PresentationCanvasWindow();
                var presBar = new PresentationControlBarWindow(presCanvas, () => { });
                presBar.Close();
                presCanvas.Close();

                var magLens = new MagnifierLensWindow();
                var magBar = new MagnifierControlBarWindow(magLens, () => { });
                magBar.Close();
                magLens.Close();
            }
            catch (Exception ex)
            {
                uiEx = ex;
            }
            finally
            {
                done.Set();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        done.Wait();

        if (uiEx is not null)
        {
            throw new Exception($"WPF UI smoke test failed: {uiEx}");
        }
    }

    private sealed class DummyToolHost : IToolHost
    {
        public void RequestClose() { }
        public bool CopyText(string text) => true;
        public bool CopyTextAndClose(string text) => true;
    }
}

