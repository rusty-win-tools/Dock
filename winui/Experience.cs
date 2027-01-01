using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace RustyPreview;

public sealed partial class MainWindow
{
    private sealed record ScreenBounds(int X, int Y, int W, int H);
    private sealed record Monitor(string Id, string Name, ScreenBounds Bounds, bool Primary);
    private sealed record Item(string Group, string Name, string Detail, string Id);
    private sealed record Reading(string Time, Monitor[] Displays, Item[] Rows, bool AudioKnown, bool DevicesKnown);
    private sealed record Snapshot(string Name, string Time, string? Counts, int Windows);
    private sealed record DeskData(long Version, Snapshot[] Saved, Reading? Live, string? Point,
        string? Issue, string[] Messages, string[] Warnings, string[] Events, string Theme);
    private sealed record Difference(int Id, string Label, string Detail, bool Enabled, bool Audio, bool Selected, bool Increase);
    private static readonly JsonSerializerOptions DockJson = new() { PropertyNameCaseInsensitive = true };
    private readonly StackPanel desk = Stack();
    private readonly StackPanel compare = Stack();
    private readonly StackPanel recovery = Stack();
    private readonly List<CheckBox> watchControls = [];
    private readonly List<Border> reports = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(10) };
    private bool busy, reviewing, focusName, focusSearch;
    private int category, comparing;
    private string query = "";
    private string draft = "";
    private string? selection, fallbackDisplay;
    private Func<Task>? saveReading, showComparison;
    private TextBox? inventoryQuery, snapshotName;
    private readonly ComboBox appearance = new() { MinWidth = 104 };
    private bool applyingTheme;

    private static StackPanel Stack(params UIElement[] children)
    {
        var panel = new StackPanel { Spacing = 12 };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    private static TextBlock Wrap(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static TextBlock Hint(string text)
    {
        var hint = Caption(text);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.TextTrimming = TextTrimming.None;
        return hint;
    }

    private static TextBlock DeskTitle(string text)
    {
        var title = Heading(text);
        title.TextWrapping = TextWrapping.Wrap;
        title.TextTrimming = TextTrimming.None;
        return title;
    }

    private static StackPanel Lines(params UIElement[] children)
    {
        var lines = Stack(children);
        lines.Spacing = 4;
        return lines;
    }

    private void BuildPages()
    {
        CanClosePreviewAsync = async () =>
        {
            if (busy) { Notify("Wait for the current scan or verification to finish."); return false; }
            return draft.Length == 0 || await ConfirmAsync("Discard unsaved snapshot name?",
                "The current reading has not been saved under this name.", "Discard");
        };
        timer.Tick += async (_, _) =>
        {
            if (busy || comparing != 0 || reviewing || draft.Length > 0 || hostDialog || hostCheckingClose || hostClosing ||
                inventoryQuery?.FocusState is not (null or FocusState.Unfocused) ||
                snapshotName?.FocusState is not (null or FocusState.Unfocused)) return;
            await GuardAsync(Scan);
        };
        AutomationProperties.SetName(appearance, "Dock appearance");
        foreach (string option in new[] { "System", "Light", "Dark" }) appearance.Items.Add(option);
        appearance.SelectionChanged += async (_, _) =>
        {
            if (applyingTheme || appearance.SelectedItem is not string theme) return;
            await GuardAsync(async () =>
            {
                await CallAsync(new { op = "theme", theme });
                SetTheme(theme);
            });
        };
        void FocusDesk(bool save)
        {
            if (busy) return;
            if (saveReading == null) { Notify("Scan the desk first."); return; }
            focusName = save;
            focusSearch = !save;
            if (hostIndex != 0) GoTo(0);
            else FocusField();
        }
        Panel Header(bool home)
        {
            var watch = new CheckBox { Content = "Watch every 10 s" };
            watchControls.Add(watch);
            watch.Click += async (_, _) =>
            {
                SetWatch(watch.IsChecked == true);
                if (timer.IsEnabled && !reviewing && draft.Length == 0) await GuardAsync(Scan);
            };
            var scan = ActionButton("Scan now", Scan, true);
            ToolTipService.SetToolTip(scan, "Scan now (F5)");
            return home ? RustyUi.Toolbar(appearance, watch, scan) :
                RustyUi.Toolbar(watch, ActionButton("Save snapshot…", () => { FocusDesk(true); return Task.CompletedTask; }), scan);
        }
        AddPage("This desk", "\uE7F4", new ScrollViewer { Content = desk }, Load, Header(true));
        AddPage("Compare", "\uE8B7", new ScrollViewer { Content = compare }, Load, Header(false));
        AddPage("Recovery", "\uE777", new ScrollViewer { Content = recovery }, Load, Header(false));
        desk.Children.Add(Caption("Loading saved desks…"));
        desk.Children.Add(ActionButton("Retry", Load));
        AddAccelerator(VirtualKey.F5, VirtualKeyModifiers.None, async () => await GuardAsync(Scan));
        AddAccelerator(VirtualKey.S, VirtualKeyModifiers.Control, async () =>
        {
            if (hostIndex == 0 && !string.IsNullOrWhiteSpace(draft) && saveReading != null) await GuardAsync(saveReading);
            else FocusDesk(true);
        });
        AddAccelerator(VirtualKey.F, VirtualKeyModifiers.Control, () => FocusDesk(false));
    }

    private void FocusField()
    {
        var field = focusName ? snapshotName : focusSearch ? inventoryQuery : null;
        focusName = focusSearch = false;
        if (field == null) return;
        field.Focus(FocusState.Keyboard);
        field.StartBringIntoView();
    }

    private void SetWatch(bool enabled)
    {
        if (enabled) timer.Start();
        else timer.Stop();
        foreach (var watch in watchControls) watch.IsChecked = enabled;
    }

    private void SetTheme(string theme)
    {
        applyingTheme = true;
        appearance.SelectedItem = theme;
        Root.RequestedTheme = theme switch { "Dark" => ElementTheme.Dark, "Light" => ElementTheme.Light, _ => ElementTheme.Default };
        applyingTheme = false;
    }

    private Task Load()
    {
        fallbackDisplay = null;
        reviewing = false;
        return Update(new { op = "load" });
    }

    private async Task Scan()
    {
        if (busy) return;
        try { await Update(new { op = "scan", host = Environment.ProcessId }, "Reading displays, windows, sound and peripherals…"); }
        catch { SetWatch(false); throw; }
    }

    private async Task Update(object request, string? progress = null, bool saved = false)
    {
        if (busy) return;
        busy = true;
        if (progress != null) Notify(progress);
        try
        {
            var data = (await CallAsync(request)).Deserialize<DeskData>(DockJson)
                ?? throw new InvalidOperationException("Reload the desk.");
            if (saved) draft = "";
            SetTheme(data.Theme);
            reports.Clear();
            reviewing = false;
            showComparison = null;
            DrawDesk(data);
            DrawCompare(compare, data, false);
            DrawCompare(recovery, data, true);
            if (showComparison != null) await showComparison();
            if (hostIndex == 0 && (focusName || focusSearch)) DispatcherQueue.TryEnqueue(FocusField);
            if (data.Issue != null) Notify(data.Issue, InfoBarSeverity.Warning);
            else if (progress != null) Notify(data.Messages.FirstOrDefault() ?? $"Last scan: {data.Live?.Time}");
        }
        finally { busy = false; }
    }

    private static FrameworkElement Map(Monitor[] screens, double mapHeight)
    {
        if (screens.Length == 0) return Hint("No displays in this reading.");
        var canvas = new Canvas { Height = mapHeight };
        void Render()
        {
            canvas.Children.Clear();
            if (canvas.ActualWidth <= 4) return;
            int left = screens.Min(s => s.Bounds.X), top = screens.Min(s => s.Bounds.Y);
            int width = screens.Max(s => s.Bounds.X + s.Bounds.W) - left;
            int height = screens.Max(s => s.Bounds.Y + s.Bounds.H) - top;
            double scale = Math.Min(canvas.ActualWidth / Math.Max(width, 1), canvas.Height / Math.Max(height, 1));
            for (int i = 0; i < screens.Length; i++)
            {
                var screen = screens[i];
                var b = screen.Bounds;
                var label = Heading((i + 1).ToString());
                label.HorizontalAlignment = HorizontalAlignment.Center;
                var tile = new Border
                {
                    Width = Math.Max(2, b.W * scale - 4), Height = Math.Max(2, b.H * scale - 4),
                    Background = (Brush)Application.Current.Resources["PreviewTint"],
                    BorderBrush = (Brush)Application.Current.Resources["PreviewAccent"],
                    BorderThickness = new(screen.Primary ? 3 : 1), CornerRadius = new(6),
                    Child = new Viewbox { Child = label, StretchDirection = StretchDirection.DownOnly }
                };
                string help = $"{i + 1} · {screen.Name} · {b.W} × {b.H} at ({b.X}, {b.Y}){(screen.Primary ? " · Primary" : "")}";
                ToolTipService.SetToolTip(tile, help);
                AutomationProperties.SetName(tile, help);
                Canvas.SetLeft(tile, (canvas.ActualWidth - width * scale) / 2 + (b.X - left) * scale + 2);
                Canvas.SetTop(tile, (canvas.Height - height * scale) / 2 + (b.Y - top) * scale + 2);
                canvas.Children.Add(tile);
            }
        }
        canvas.SizeChanged += (_, _) => Render();
        canvas.ActualThemeChanged += (_, _) => Render();
        return canvas;
    }

    private static Grid DisplayLine(Monitor screen, int index)
    {
        var b = screen.Bounds;
        return RustyUi.Cells(
            (RustyUi.Cell($"{index + 1}{(screen.Primary ? " · Primary" : "")} · {screen.Name}"), 1.5),
            (RustyUi.Cell($"{b.W} × {b.H}", true), 1),
            (RustyUi.Cell($"({b.X}, {b.Y})", true, true), 1));
    }

    private static Border MapKey(string title, Monitor[] displays)
    {
        var key = Lines(DeskTitle(title), Map(displays, 108));
        for (int i = 0; i < displays.Length; i++) key.Children.Add(DisplayLine(displays[i], i));
        return RustyUi.Inset(key);
    }

    private Border SavedDesks(DeskData data)
    {
        var list = Lines(DeskTitle(data.Live == null ? "Saved desks" : "Recognized hardware"));
        if (data.Live != null)
            list.Children.Add(Hint("Matches use hardware IDs only. Unreadable inventories are excluded."));
        foreach (var snapshot in data.Saved)
        {
            var entry = ActionButton(snapshot.Name, () =>
            {
                selection = snapshot.Name;
                GoTo(1);
                return Task.CompletedTask;
            });
            var fields = Lines(RustyUi.Cells((RustyUi.Cell(snapshot.Name), 1.7),
                (RustyUi.Cell($"{snapshot.Windows} windows", true, true), 1)), Hint(snapshot.Time));
            if (snapshot.Counts != null) fields.Children.Add(Hint(snapshot.Counts));
            entry.Content = Row(new FontIcon { Glyph = "\uE7F8", FontSize = 15 }, fields,
                new FontIcon { Glyph = "\uE76C", FontSize = 12 });
            entry.Style = StyleFor("SubtleButtonStyle");
            entry.Padding = new(6, 8, 6, 8);
            entry.HorizontalAlignment = entry.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(entry, $"Compare {snapshot.Name}, {snapshot.Time}, {snapshot.Windows} windows, {snapshot.Counts}");
            list.Children.Add(entry);
        }
        return Card(list);
    }

    private void DrawDesk(DeskData data)
    {
        desk.Children.Clear();
        Notices(desk, data);
        saveReading = null;
        snapshotName = inventoryQuery = null;
        if (data.Live is not { } live)
        {
            SetWatch(false);
            desk.Children.Add(RustyUi.Empty("\uE7F4", "Take a reading",
                "Use Scan now or press F5 to see displays, windows, audio endpoints and peripherals. Dock never records audio or screenshots. Nothing is saved until you name a snapshot."));
            if (data.Saved.Length > 0) desk.Children.Add(SavedDesks(data));
            return;
        }
        var name = new TextBox { Header = "Snapshot name", Text = draft, MaxLength = 60, PlaceholderText = "Name this setup" };
        snapshotName = name;
        name.TextChanged += (_, _) => draft = name.Text;
        saveReading = async () =>
        {
            if (busy || data.Issue != null) return;
            string title = name.Text.Trim();
            if (title.Length == 0) { Notify("Name this snapshot first."); return; }
            bool replace = data.Saved.Any(s => s.Name.Equals(title, StringComparison.OrdinalIgnoreCase));
            if (!await ConfirmAsync(replace ? "Replace snapshot?" : "Save this reading?",
                $"{title} · {live.Time}\n\nStore this scan's window titles, app paths, positions, audio status and device IDs in your local Dock profile?",
                replace ? "Replace" : "Save")) return;
            selection = title;
            await Update(new { op = "save", name = title, replace, version = data.Version }, saved: true);
            GoTo(1);
        };
        var save = ActionButton("Save snapshot…", saveReading, true);
        save.IsEnabled = data.Issue == null;
        save.VerticalAlignment = VerticalAlignment.Bottom;
        ToolTipService.SetToolTip(save, "Save this scan (Ctrl+S)");
        var map = Card(Stack(Row(new FontIcon { Glyph = "\uE7F8", FontSize = 16 },
            DeskTitle($"{live.Displays.Length} displays  ·  {live.Rows.Count(r => r.Group == "Windows")} windows"),
            RustyUi.Badge("Read only")), Map(live.Displays, 132)));
        var snapshot = Card(Stack(Lines(DeskTitle("Last scan"), Hint(live.Time)), name, save,
            Hint("Watch refreshes the inventory only. It pauses during review and while editing.")));
        desk.Children.Add(RustyUi.Pair(map, snapshot, 688, 1.35));
        var inventory = Inventory(live);
        var history = Stack();
        if (data.Events.Length > 0)
        {
            var events = Stack();
            foreach (string item in data.Events) events.Children.Add(Wrap(item));
            history.Children.Add(new Expander
            {
                Header = Lines(DeskTitle($"Recent connections · {data.Events.Length}"), Hint(data.Events[0])), Content = events,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
            });
        }
        if (data.Saved.Length > 0) history.Children.Add(SavedDesks(data));
        desk.Children.Add(history.Children.Count == 0 ? inventory : RustyUi.Pair(inventory, history, 840, 1.55));
    }

    private StackPanel Inventory(Reading live)
    {
        string[] sections = ["Displays", "Windows", "Sound", "Peripherals"];
        var group = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        bool Unavailable(string section) => section == "Sound" && !live.AudioKnown || section == "Peripherals" && !live.DevicesKnown;
        foreach (string section in sections) group.Items.Add(Unavailable(section) ? $"{section} (unknown)" : $"{section} ({live.Rows.Count(item => item.Group == section)})");
        group.SelectedIndex = category;
        var filter = new TextBox { PlaceholderText = "Search inventory by name, ID or path", Text = query };
        inventoryQuery = filter;
        AutomationProperties.SetName(group, "Inventory");
        AutomationProperties.SetName(filter, "Search inventory");
        ToolTipService.SetToolTip(filter, "Search inventory (Ctrl+F)");
        var rows = Lines();
        void Filter()
        {
            category = Math.Max(0, group.SelectedIndex);
            query = filter.Text;
            rows.Children.Clear();
            string section = sections[category];
            string needle = query.Trim();
            int index = -1;
            foreach (var item in live.Rows.Where(i => i.Group == section))
            {
                index++;
                if (!$"{item.Name} {item.Detail} {item.Id}".Contains(needle, StringComparison.OrdinalIgnoreCase)) continue;
                var id = Wrap(string.IsNullOrWhiteSpace(item.Id) ? "Unavailable" : item.Id);
                id.IsTextSelectionEnabled = true;
                var row = new Expander
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Header = section == "Displays" && index < live.Displays.Length
                        ? DisplayLine(live.Displays[index], index)
                        : RustyUi.Pair(RustyUi.Cell(item.Name), Hint(item.Detail), 420),
                    Content = Lines(Wrap(item.Name), Hint(section == "Windows" ? "Application path" : "Device ID"), id)
                };
                AutomationProperties.SetName(row, $"{item.Name} · {item.Detail}");
                rows.Children.Add(row);
            }
            if (rows.Children.Count == 0)
            {
                bool unavailable = Unavailable(section);
                rows.Children.Add(unavailable
                    ? RustyUi.Empty("\uE7BA", $"{section} unavailable", "This inventory couldn't be read. Rescan to check it.")
                    : RustyUi.Empty("\uE721", needle.Length > 0 ? "No matching items" : $"No items in {section}",
                        needle.Length > 0 ? "Try a different name or clear the search." : "Scan again after connecting hardware or opening an app."));
            }
        }
        group.SelectionChanged += (_, _) => { filter.Text = ""; Filter(); };
        filter.TextChanged += (_, _) => Filter();
        Filter();
        return Stack(RustyUi.Pair(filter, group, 476, 1.6), rows);
    }

    private void Notices(StackPanel page, DeskData data)
    {
        foreach (string warning in data.Warnings) page.Children.Add(Wrap(warning));
        if (data.Messages.Length > 0)
        {
            var report = Stack(DeskTitle(data.Messages[0]));
            foreach (string text in data.Messages.Skip(1)) report.Children.Add(Wrap(text));
            report.Children.Add(ActionButton("Dismiss result", async () =>
            {
                await CallAsync(new { op = "dismiss" });
                foreach (var card in reports) card.Visibility = Visibility.Collapsed;
            }));
            var card = Card(report);
            page.Children.Add(card);
            reports.Add(card);
        }
    }

    private void DrawCompare(StackPanel page, DeskData data, bool undo)
    {
        page.Children.Clear();
        Notices(page, data);
        if (undo ? data.Point == null : data.Saved.Length == 0)
        {
            page.Children.Add(RustyUi.Empty(undo ? "\uE777" : "\uE8B7", undo ? "No restore point" : "No saved desks",
                undo ? "Applying a snapshot first saves a point for just the selected settings. Rolling back never replaces it."
                     : "Scan your setup and save a named snapshot to compare it later."));
            page.Children.Add(ActionButton("Go to this desk", () => { GoTo(0); return Task.CompletedTask; }));
            return;
        }
        if (data.Live == null)
        {
            page.Children.Add(RustyUi.Empty("\uE7F8", "A fresh scan is needed", "Scan now to compare against your connected devices and open windows."));
        }
        var options = Stack();
        var target = new ComboBox { Header = "Saved desk", HorizontalAlignment = HorizontalAlignment.Stretch };
        var summary = Hint("");
        summary.VerticalAlignment = VerticalAlignment.Center;
        if (undo)
        {
            options.Children.Add(Lines(DeskTitle($"Restore point  ·  {data.Point}"), summary));
            options.Children.Add(Hint("Only exact open window matches and connected outputs are eligible. The point stays available after rollback."));
        }
        else
        {
            foreach (var s in data.Saved)
                target.Items.Add($"{s.Name}  ·  {s.Time}  ·  {s.Windows} windows");
            target.SelectedIndex = Math.Max(0, Array.FindIndex(data.Saved, s => s.Name == selection));
            options.Children.Add(data.Live == null ? target : RustyUi.Pair(target, summary, 648, 1.45));
        }
        var fallback = new ComboBox { Header = "When a saved display is missing or unidentified", HorizontalAlignment = HorizontalAlignment.Stretch };
        fallback.Items.Add("Leave its windows alone");
        if (data.Live is { } live)
        {
            foreach (var monitor in live.Displays)
                fallback.Items.Add($"Use display {fallback.Items.Count} · {monitor.Name} · {monitor.Bounds.W} × {monitor.Bounds.H}");
            fallback.SelectedIndex = Array.FindIndex(live.Displays, m => m.Id == fallbackDisplay) + 1;
            options.Children.Add(Hint("Review open window positions and exact playback outputs. Extra windows, hardware and default routes stay unchanged."));
            options.Children.Add(fallback);
        }
        var choices = Stack();
        Snapshot? Current() => undo || target.SelectedIndex < 0 ? null : data.Saved[target.SelectedIndex];
        long version = data.Version;
        void Clear()
        {
            choices.Children.Clear();
            selection = Current()?.Name ?? selection;
            summary.Text = data.Live == null ? "" : $"Last scan  ·  {data.Live.Time}" +
                (Current()?.Counts is string counts ? $"\n{counts}" : "");
        }
        Clear();
        var commands = RustyUi.Toolbar();
        if (data.Live is { } reading)
        {
            var details = Stack();
            options.Children.Add(details);
            int generation = 0;
            bool resetting = false;
            var review = new Button { Content = undo ? "Review rollback" : "Review changes", Style = StyleFor("AccentButtonStyle") };
            review.Click += async (_, _) => await GuardAsync(async () =>
            {
                if (busy) return;
                busy = true;
                try { await Compare(true); }
                finally { busy = false; }
            });
            async Task Compare(bool prepare)
            {
                var title = Current()?.Name;
                string? route = fallback.SelectedIndex > 0 ? reading.Displays[fallback.SelectedIndex - 1].Id : null;
                fallbackDisplay = route;
                reviewing = false;
                int own = ++generation;
                Clear();
                details.Children.Clear();
                comparing++;
                review.IsEnabled = false;
                if (prepare) fallback.IsEnabled = target.IsEnabled = false;
                try
                {
                    var response = await CallAsync(new { op = prepare ? "review" : "compare", version, undo, name = title, fallback = route });
                    if (own != generation) return;
                    version = response.GetProperty("version").GetInt64();
                    fallback.Visibility = ShowIf(response.GetProperty("fallbackNeeded").GetBoolean());
                    var rows = response.GetProperty("rows").Deserialize<Difference[]>(DockJson) ?? [];
                    var saved = response.GetProperty("displays").Deserialize<Monitor[]>(DockJson) ?? [];
                    details.Children.Add(RustyUi.Pair(MapKey(undo ? "Restore point displays" : "Saved displays", saved),
                        MapKey("Current displays", reading.Displays), 654));
                    int count = rows.Count(r => r.Enabled);
                    details.Children.Add(Hint($"{count} restorable  ·  {rows.Length - count} read-only notes"));
                    review.IsEnabled = !prepare && count > 0 && data.Issue == null;
                    if (prepare)
                    {
                        reviewing = true;
                        choices.Children.Add(RustyUi.Toolbar(ActionButton("Cancel review", () => Compare(false)),
                            Hint("Watch is paused. Nothing changes until you confirm.")));
                        ShowReview(choices, rows, undo, version, data.Issue == null);
                        choices.StartBringIntoView();
                    }
                    else
                    {
                        foreach (var row in rows)
                            choices.Children.Add(ChangeLine(row));
                        if (rows.Length == 0) choices.Children.Add(RustyUi.Empty("\uE73E", "No differences to apply", "Extra windows are left alone."));
                    }
                }
                finally { comparing--; fallback.IsEnabled = target.IsEnabled = true; }
            }
            target.SelectionChanged += async (_, _) =>
            {
                resetting = true;
                fallback.SelectedIndex = 0;
                resetting = false;
                await GuardAsync(() => Compare(false));
            };
            fallback.SelectionChanged += async (_, _) => { if (!resetting) await GuardAsync(() => Compare(false)); };
            if (hostIndex == (undo ? 2 : 1)) showComparison = () => Compare(false);
            commands.Children.Add(review);
        }
        else target.SelectionChanged += (_, _) => Clear();
        var remove = ActionButton(undo ? "Forget point…" : "Remove…", async () =>
        {
            string? title = Current()?.Name;
            if (await ConfirmAsync("Delete this Dock record?", $"Remove {title ?? "the restore point"}? This cannot be undone. Your devices and windows stay unchanged.", "Remove"))
                await Update(new { op = undo ? "forget" : "remove", name = title, version });
        });
        remove.IsEnabled = data.Issue == null;
        commands.Children.Add(remove);
        options.Children.Add(commands);
        page.Children.Add(Card(options));
        page.Children.Add(choices);
    }

    private static Grid ChangeLine(Difference change)
    {
        string scope = !change.Enabled ? "Read only" : change.Increase ? "Playback increase" :
            change.Audio ? "Playback" : "Window placement";
        return RustyUi.Pair(Lines(RustyUi.Badge(scope), Wrap(change.Label)), Wrap(change.Detail), 590, .85);
    }

    private void ShowReview(StackPanel choices, Difference[] rows, bool undo, long version, bool writable)
    {
        if (rows.Length == 0) { choices.Children.Add(Heading("Everything matches this reading.")); return; }
        var actions = new List<(CheckBox Check, Difference Change)>();
        var notes = Stack();
        var count = DeskTitle("");
        choices.Children.Add(count);
        choices.Children.Add(Hint("Only unique title matches on identified displays start checked. Verify every playback increase, fallback and changed title."));
        var selectionTools = RustyUi.Toolbar();
        choices.Children.Add(selectionTools);
        foreach (var d in rows)
        {
            var row = ChangeLine(d);
            if (!d.Enabled) { notes.Children.Add(row); continue; }
            var check = new CheckBox { Content = row, IsChecked = d.Selected, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(check, $"{(d.Increase ? "Playback increase · " : "")}{d.Label} · {d.Detail}");
            actions.Add((check, d));
            choices.Children.Add(Card(check));
        }
        if (actions.Count > 0)
        {
            void Counts()
            {
                var selected = actions.Where(a => a.Check.IsChecked == true).ToList();
                count.Text = $"{selected.Count} selected  ·  {selected.Count(a => a.Change.Increase)} playback increases";
            }
            foreach (var entry in actions) entry.Check.Click += (_, _) => Counts();
            Counts();
            selectionTools.Children.Add(ActionButton("Clear selection", () =>
            {
                foreach (var entry in actions) entry.Check.IsChecked = false;
                Counts();
                return Task.CompletedTask;
            }));
            selectionTools.Children.Add(ActionButton("Reset to exact matches", () =>
            {
                foreach (var entry in actions) entry.Check.IsChecked = entry.Change.Selected;
                Counts();
                return Task.CompletedTask;
            }));
            var apply = ActionButton(undo ? "Roll back selected…" : "Apply selected…", async () =>
            {
                var selected = actions.Where(a => a.Check.IsChecked == true).Select(a => a.Change).ToArray();
                if (selected.Length == 0) { Notify("Choose a change to apply."); return; }
                int audio = selected.Count(a => a.Audio);
                string detail = $"{selected.Length - audio} window placements and {audio} playback changes.\nMaximizing may bring an app forward. Check any increases in volume.\n\n"
                    + (undo ? "Your recovery point will be kept." : "This replaces any previous restore point. Dock will rescan and save a new point before making changes.");
                if (selected.Any(d => d.Increase)) detail += "\n\nIncreases:\n" +
                    string.Join("\n", selected.Where(d => d.Increase).Select(d => $"{d.Label} · {d.Detail}"));
                if (await ConfirmAsync(undo ? "Roll back selected settings?" : "Apply selected settings?", detail, undo ? "Roll back" : "Apply"))
                    await Update(new { op = "apply", ids = selected.Select(d => d.Id).ToArray(), version }, "Rechecking your desk and verifying changes…");
            }, true);
            apply.IsEnabled = writable;
            choices.Children.Add(apply);
        }
        if (notes.Children.Count > 0) choices.Children.Add(Card(Stack(Heading("For your attention · not changed"), notes)));
    }

    partial void OnPreviewClosed() => timer.Stop();
}
