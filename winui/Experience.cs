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
        StackPanel Header(bool home)
        {
            var watch = new CheckBox { Content = "Watch every 10 s" };
            watchControls.Add(watch);
            watch.Click += async (_, _) =>
            {
                SetWatch(watch.IsChecked == true);
                if (timer.IsEnabled && !reviewing && draft.Length == 0) await GuardAsync(Scan);
            };
            var actions = Stack();
            actions.Orientation = Orientation.Horizontal;
            if (home) actions.Children.Add(appearance);
            actions.Children.Add(watch);
            if (!home) actions.Children.Add(ActionButton("Save snapshot…", () => { FocusDesk(true); return Task.CompletedTask; }));
            actions.Children.Add(ActionButton("Scan now", Scan, true));
            return actions;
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

    private static Canvas Map(Monitor[] screens)
    {
        var canvas = new Canvas { Height = 140 };
        canvas.SizeChanged += (_, _) =>
        {
            canvas.Children.Clear();
            if (screens.Length == 0 || canvas.ActualWidth <= 4) return;
            int left = screens.Min(s => s.Bounds.X), top = screens.Min(s => s.Bounds.Y);
            int width = screens.Max(s => s.Bounds.X + s.Bounds.W) - left;
            int height = screens.Max(s => s.Bounds.Y + s.Bounds.H) - top;
            double scale = Math.Min(canvas.ActualWidth / width, canvas.Height / height);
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
                    BorderThickness = new(screen.Primary ? 3 : 1), CornerRadius = new(6), Child = label
                };
                string help = $"{i + 1} · {screen.Name} · {b.W} × {b.H}{(screen.Primary ? " · Primary" : "")}";
                ToolTipService.SetToolTip(tile, help);
                AutomationProperties.SetName(tile, help);
                Canvas.SetLeft(tile, (canvas.ActualWidth - width * scale) / 2 + (b.X - left) * scale + 2);
                Canvas.SetTop(tile, (canvas.Height - height * scale) / 2 + (b.Y - top) * scale + 2);
                canvas.Children.Add(tile);
            }
        };
        return canvas;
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
            desk.Children.Add(Card(Stack(Heading("Take a reading"),
                Wrap("Scan to see connected displays, titled windows, audio endpoints and present peripherals. Dock never records audio or screenshots. Nothing is saved until you name a snapshot."),
                ActionButton("Scan this desk", Scan, true))));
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
        var top = Stack(Row(new FontIcon { Glyph = "\uE7F8" },
            Stack(Heading($"{live.Displays.Length} displays  ·  {live.Rows.Count(r => r.Group == "Windows")} windows"),
                Caption($"Last scan  ·  {live.Time}")), Caption("Read only")), Map(live.Displays));
        var form = new Grid { ColumnSpacing = 10 };
        form.ColumnDefinitions.Add(new ColumnDefinition());
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        form.Children.Add(name);
        Grid.SetColumn(save, 1);
        form.Children.Add(save);
        top.Children.Add(form);
        top.Children.Add(Caption("Watching only refreshes this inventory. It pauses during review and while editing. No settings are applied."));
        desk.Children.Add(Card(top));
        if (data.Saved.Length != 0)
        {
            var recognized = Stack(Heading("Recognized hardware"), Caption("Only matching hardware IDs count. Unreadable inventories are excluded."));
            foreach (var snapshot in data.Saved)
            {
                var entry = ActionButton(snapshot.Name, () =>
                {
                    selection = snapshot.Name;
                    GoTo(1);
                    return Task.CompletedTask;
                });
                entry.Content = Stack(Label(snapshot.Name), Caption(snapshot.Counts ?? "Unknown hardware"));
                entry.HorizontalAlignment = HorizontalAlignment.Stretch;
                entry.HorizontalContentAlignment = HorizontalAlignment.Left;
                recognized.Children.Add(entry);
            }
            desk.Children.Add(Card(recognized));
        }
        if (data.Events.Length > 0)
        {
            var events = Stack();
            foreach (string item in data.Events) events.Children.Add(Wrap(item));
            desk.Children.Add(new Expander { Header = $"Recent connections · {data.Events[0]}", Content = events, HorizontalAlignment = HorizontalAlignment.Stretch });
        }
        string[] sections = ["Displays", "Windows", "Sound", "Peripherals"];
        var group = new ComboBox { MinWidth = 160 };
        bool Unavailable(string section) => section == "Sound" && !live.AudioKnown || section == "Peripherals" && !live.DevicesKnown;
        foreach (string section in sections) group.Items.Add(Unavailable(section) ? $"{section} (unknown)" : $"{section} ({live.Rows.Count(item => item.Group == section)})");
        group.SelectedIndex = category;
        var filter = new TextBox { PlaceholderText = "Search inventory by name, ID or path", Text = query };
        inventoryQuery = filter;
        AutomationProperties.SetName(group, "Inventory");
        AutomationProperties.SetName(filter, "Search inventory");
        var rows = Stack();
        void Filter()
        {
            category = Math.Max(0, group.SelectedIndex);
            query = filter.Text;
            rows.Children.Clear();
            foreach (var item in live.Rows.Where(i => i.Group == sections[category] &&
                         $"{i.Name} {i.Detail} {i.Id}".Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                var id = Wrap(item.Id);
                id.IsTextSelectionEnabled = true;
                rows.Children.Add(new Expander
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Header = Stack(Label(item.Name), Caption(item.Detail)), Content = id
                });
            }
            if (rows.Children.Count == 0) rows.Children.Add(Caption(Unavailable(sections[category])
                ? "This inventory couldn't be read. Rescan to check it." : "No matching items in this reading."));
        }
        group.SelectionChanged += (_, _) => { filter.Text = ""; Filter(); };
        filter.TextChanged += (_, _) => Filter();
        Filter();
        desk.Children.Add(Row(new FontIcon { Glyph = "\uE721" }, filter, group));
        desk.Children.Add(rows);
    }

    private void Notices(StackPanel page, DeskData data)
    {
        foreach (string warning in data.Warnings) page.Children.Add(Wrap(warning));
        if (data.Messages.Length > 0)
        {
            var report = Stack(Heading(data.Messages[0]));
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
            page.Children.Add(Card(Stack(Heading(undo ? "No restore point" : "No saved desks"),
                Wrap(undo ? "Applying a snapshot first saves a point for just the selected settings. Rolling back never replaces it."
                          : "Scan your setup and save a named snapshot to compare it later."))));
            return;
        }
        if (data.Live == null)
        {
            page.Children.Add(Card(Stack(Heading("A fresh scan is needed"), Wrap("Compare against your connected devices and open windows."), ActionButton("Scan now", Scan, true))));
        }
        var options = Stack();
        var target = new ComboBox { Header = "Saved desk", HorizontalAlignment = HorizontalAlignment.Stretch };
        if (undo)
        {
            options.Children.Add(Heading($"Restore point  ·  {data.Point}"));
            options.Children.Add(Wrap("Only exact open window matches and connected outputs are eligible. The point stays available after rollback."));
        }
        else
        {
            foreach (var s in data.Saved)
                target.Items.Add($"{s.Name}  ·  {s.Time}  ·  {s.Windows} windows");
            target.SelectedIndex = Math.Max(0, Array.FindIndex(data.Saved, s => s.Name == selection));
            options.Children.Add(target);
        }
        var summary = Wrap("");
        var fallback = new ComboBox { Header = "When a saved display is missing or unidentified", HorizontalAlignment = HorizontalAlignment.Stretch };
        fallback.Items.Add("Leave its windows alone");
        if (data.Live is { } live)
        {
            foreach (var monitor in live.Displays)
                fallback.Items.Add($"Use display {fallback.Items.Count} · {monitor.Name} · {monitor.Bounds.W} × {monitor.Bounds.H}");
            fallback.SelectedIndex = Array.FindIndex(live.Displays, m => m.Id == fallbackDisplay) + 1;
            options.Children.Add(summary);
            options.Children.Add(Wrap("Review only open window positions and exact playback outputs. Extra windows, hardware and default routes stay unchanged."));
            options.Children.Add(fallback);
        }
        var choices = Stack();
        Snapshot? Current() => undo || target.SelectedIndex < 0 ? null : data.Saved[target.SelectedIndex];
        long version = data.Version;
        void Clear()
        {
            choices.Children.Clear();
            selection = Current()?.Name ?? selection;
            summary.Text = $"{data.Live?.Time}  ·  {Current()?.Counts ?? "Recovery comparison"}";
        }
        Clear();
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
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
                    details.Children.Clear();
                    var maps = new Grid { ColumnSpacing = 16 };
                    maps.ColumnDefinitions.Add(new());
                    maps.ColumnDefinitions.Add(new());
                    maps.Children.Add(Stack(Caption("Saved displays"), Map(saved)));
                    var now = Stack(Caption("Current displays"), Map(reading.Displays));
                    Grid.SetColumn(now, 1);
                    maps.Children.Add(now);
                    details.Children.Add(maps);
                    int count = rows.Count(r => r.Enabled);
                    details.Children.Add(Heading($"{count} restorable  ·  {rows.Length - count} notes"));
                    review.IsEnabled = count > 0 && data.Issue == null;
                    if (prepare)
                    {
                        reviewing = true;
                        choices.Children.Add(ActionButton("Cancel review", () => Compare(false)));
                        choices.Children.Add(Caption("Watch is paused during review. Nothing changes until you confirm."));
                        ShowReview(choices, rows, undo, version, data.Issue == null);
                        choices.StartBringIntoView();
                    }
                    else
                    {
                        foreach (var row in rows)
                            choices.Children.Add(Card(Stack(Caption(!row.Enabled ? "Read only" : row.Audio ? "Playback" : "Window placement"),
                                Label(row.Label), Wrap(row.Detail))));
                        if (rows.Length == 0) choices.Children.Add(Caption("No differences to act on. Extra windows are left alone."));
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

    private void ShowReview(StackPanel choices, Difference[] rows, bool undo, long version, bool writable)
    {
        if (rows.Length == 0) { choices.Children.Add(Heading("Everything matches this reading.")); return; }
        var actions = new List<(CheckBox Check, Difference Change)>();
        var notes = Stack();
        var count = Heading("");
        choices.Children.Add(count);
        choices.Children.Add(Wrap("Only unique title matches on identified displays start checked. Verify every playback increase, fallback and changed title."));
        foreach (var d in rows)
        {
            var row = Stack(Label(d.Label), Wrap(d.Detail));
            if (!d.Enabled) { notes.Children.Add(row); continue; }
            var check = new CheckBox { Content = row, IsChecked = d.Selected, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(check, $"{d.Label} · {d.Detail}");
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
            var select = Stack(ActionButton("Clear selection", () =>
            {
                foreach (var entry in actions) entry.Check.IsChecked = false;
                Counts();
                return Task.CompletedTask;
            }), ActionButton("Reset to exact matches", () =>
            {
                foreach (var entry in actions) entry.Check.IsChecked = entry.Change.Selected;
                Counts();
                return Task.CompletedTask;
            }));
            select.Orientation = Orientation.Horizontal;
            choices.Children.Insert(4, select);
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
