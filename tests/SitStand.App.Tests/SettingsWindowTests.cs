using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SitStand.App.ViewModels;
using SitStand.App.Views;
using SitStand.Core;

namespace SitStand.App.Tests;

/// <summary>The real window, driven by keys and measured, without a display.</summary>
public sealed class SettingsWindowTests : SettingsFixture
{
    private (SettingsWindow Window, SettingsViewModel Model) Show(ThemeVariant? theme = null, Size? size = null)
    {
        var vm = Open();
        var window = new SettingsWindow { DataContext = vm, RequestedThemeVariant = theme ?? ThemeVariant.Light };
        if (size is { } s) (window.Width, window.Height) = (s.Width, s.Height);
        vm.RequestClose += window.Close;
        window.Show();
        Settle();
        return (window, vm);
    }

    private static void Settle() => Dispatcher.UIThread.RunJobs();

    private void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        if (!Closed) window.KeyReleaseQwerty(key, modifiers);
        Settle();
    }

    private static Control? Focused(Window window) => window.FocusManager?.GetFocusedElement() as Control;

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().First(c => c.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(c) == name);

    private static Button ButtonSaying(Window window, string text) =>
        window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Content as string == text);

    /// <summary>Set SITSTAND_SCREENSHOT_DIR to look at what these tests see.</summary>
    private static void Picture(Window window, string name)
    {
        Settle();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("SITSTAND_SCREENSHOT_DIR") is { Length: > 0 } dir) frame.Save(Path.Combine(dir, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    [Theory]
    [InlineData("Light", 600, 680)]
    [InlineData("Dark", 600, 680)]
    [InlineData("Light", 560, 560)] // the smallest it can be made
    public Task Everything_fits_the_window_on_every_tab(string theme, double width, double height) => Headless.Run(() =>
    {
        InUse(TrackerSettings.Default with { ActiveHours = new ActiveHours(new TimeOnly(22, 0), new TimeOnly(6, 0)) });
        File.WriteAllText(FilePath, Broken);
        foreach (var problem in new[] { true, false })
        {
            if (!problem) File.WriteAllText(FilePath, """{ "activeHours": { "start": "22:00", "end": "06:00", "days": "Weekdays" } }""");
            var (window, vm) = Show(theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light, new Size(width, height));
            Assert.Equal(problem, vm.HasProblem);
            foreach (var tab in new[] { SettingsViewModel.RemindersTab, SettingsViewModel.ScheduleTab, SettingsViewModel.ExercisesTab })
            {
                vm.SelectedTab = tab;
                vm.Sitting.Minutes = 0;
                vm.Exercise.Minutes = 90; // as long as the standing reminder, which brings up the notice
                vm.Exercises[1].Text = vm.Exercises[0].Text;
                vm.IsAdvancedOpen = true;
                if (problem) vm.RestoreDefaultsCommand.Execute(null); // as much text at the bottom as there ever is
                Assert.Equal(!problem, vm.Exercise.HasNotice);
                Picture(window, $"settings-{theme}-{width}-tab{tab}{(problem ? "-problem" : "")}");

                var controls = window.GetVisualDescendants().OfType<Control>()
                    .Where(c => c.IsEffectivelyVisible && c is Button or TextBlock or TextBox or NumericUpDown or TimePicker or CheckBox);
                foreach (var c in controls)
                {
                    var left = c.TranslatePoint(default, window)!.Value.X;
                    Assert.True(left >= 0 && left + c.Bounds.Width <= width + 0.5, $"{c} runs off the side on tab {tab}");
                }
                // The buttons at the bottom must never be pushed out of the window.
                var save = ButtonSaying(window, vm.SaveLabel);
                Assert.True(save.TranslatePoint(new Point(0, save.Bounds.Height), window)!.Value.Y <= height, $"Save is off the bottom on tab {tab}");
            }
            window.Close();
        }
    });

    [Fact]
    public Task The_last_exercise_can_be_scrolled_to_at_the_smallest_size_with_a_warning_showing() => Headless.Run(() =>
    {
        InUse(TrackerSettings.Default);
        File.WriteAllText(FilePath, Broken);
        var (window, vm) = Show(size: new Size(560, 560));
        Assert.Equal((560, 560), (window.MinWidth, window.MinHeight));
        vm.SelectedTab = SettingsViewModel.ExercisesTab;
        Settle();
        var last = Named<TextBox>(window, "Exercise: Do some gentle squats.");
        last.BringIntoView();
        Settle();

        var scroller = last.FindAncestorOfType<ScrollViewer>()!;
        var top = last.TranslatePoint(default, scroller)!.Value.Y;
        Assert.InRange(top, 0, scroller.Viewport.Height - last.Bounds.Height + 0.5);
        window.Close();
    });

    [Fact]
    public Task Every_control_can_be_reached_with_the_tab_key() => Headless.Run(() =>
    {
        InUse(TrackerSettings.Default with { ActiveHours = new ActiveHours(new TimeOnly(9, 0), new TimeOnly(17, 0)) });
        var (window, vm) = Show();
        foreach (var tab in new[] { SettingsViewModel.RemindersTab, SettingsViewModel.ScheduleTab, SettingsViewModel.ExercisesTab })
        {
            vm.SelectedTab = tab;
            vm.IsAdvancedOpen = true;
            Settle();
            var reached = new HashSet<Control>();
            for (var i = 0; i < 80; i++)
            {
                Press(window, PhysicalKey.Tab);
                if (Focused(window) is { } focused) reached.Add(focused);
            }

            var expected = window.GetVisualDescendants().OfType<Control>()
                .Where(c => c.IsEffectivelyVisible && c.IsEffectivelyEnabled && c.Focusable && c.IsTabStop
                            && c is TextBox or CheckBox or Button && c.TemplatedParent is null);
            foreach (var c in expected)
                Assert.True(reached.Contains(c), $"Tab never reached {c} \"{Avalonia.Automation.AutomationProperties.GetName(c) ?? (c as ContentControl)?.Content}\" on tab {tab}");
            foreach (var number in window.GetVisualDescendants().OfType<NumericUpDown>().Where(n => n.IsEffectivelyVisible && n.IsEffectivelyEnabled))
                Assert.Contains(reached, r => number.IsVisualAncestorOf(r) || r == number);
        }
        window.Close();
    });

    [Fact]
    public Task Typing_a_number_and_pressing_enter_saves_it() => Headless.Run(async () =>
    {
        InUse(TrackerSettings.Default);
        var (window, vm) = Show();
        var box = Named<NumericUpDown>(window, "Remind me after sitting for, in minutes").GetVisualDescendants().OfType<TextBox>().First();
        box.Focus();
        box.SelectAll();
        window.KeyTextInput("35");
        Settle();
        Press(window, PhysicalKey.Enter);
        await (vm.SaveCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.True(Closed);
        Assert.Equal(TimeSpan.FromMinutes(35), Store.Load().SittingReminderInterval);
    });

    [Fact]
    public Task Arrow_keys_change_a_time_in_steps() => Headless.Run(() =>
    {
        InUse(TrackerSettings.Default);
        var (window, vm) = Show();
        Named<NumericUpDown>(window, "Remind me after sitting for, in minutes").GetVisualDescendants().OfType<TextBox>().First().Focus();
        Press(window, PhysicalKey.ArrowUp);
        Assert.Equal(55, vm.Sitting.Minutes);
        window.Close();
    });

    [Fact]
    public Task Enter_in_the_new_exercise_box_adds_it_and_does_not_save() => Headless.Run(() =>
    {
        InUse(TrackerSettings.Default);
        var (window, vm) = Show();
        vm.SelectedTab = SettingsViewModel.ExercisesTab;
        Settle();
        Named<TextBox>(window, "New exercise").Focus();
        window.KeyTextInput("Roll your shoulders.");
        Settle();
        Press(window, PhysicalKey.Enter);

        Assert.False(Closed);
        Assert.Equal("Roll your shoulders.", vm.Exercises[^1].Text);
        window.Close();
    });

    [Fact]
    public Task Escape_cancels() => Headless.Run(() =>
    {
        InUse(TrackerSettings.Default);
        var (window, vm) = Show();
        vm.Sitting.Minutes = 5;
        Press(window, PhysicalKey.Escape);
        Assert.True(Closed);
        Assert.Equal(TrackerSettings.Default, Store.Load());
    });

    [Fact]
    public Task Remove_buttons_remove_their_own_row() => Headless.Run(() =>
    {
        InUse(TrackerSettings.Default);
        var (window, vm) = Show();
        vm.SelectedTab = SettingsViewModel.ExercisesTab;
        Settle();
        Named<Button>(window, "Remove: Gently stretch your legs.").Focus();
        Press(window, PhysicalKey.Space);
        Assert.Equal(7, vm.Exercises.Count);
        Assert.DoesNotContain(vm.Exercises, e => e.Text == "Gently stretch your legs.");
        window.Close();
    });
}
