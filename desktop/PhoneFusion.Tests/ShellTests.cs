using PhoneFusion.Core.Setup;

namespace PhoneFusion.Tests;

/// <summary>The pieces behind the one main window: the second-start signal, the desktop shortcut, the settings list.</summary>
public class ShellTests
{
    [Fact]
    public void A_second_start_reaches_the_running_copy()
    {
        var name = "PhoneFusion.Test." + Guid.NewGuid().ToString("N");
        using var running = new SecondStart(name);
        using var heard = new SemaphoreSlim(0);
        running.Listen(() => heard.Release());

        using (var second = new SecondStart(name)) second.Signal();
        Assert.True(heard.Wait(TimeSpan.FromSeconds(5)), "the running copy was not told");

        // And again: the signal is not used up by the first time.
        using (var third = new SecondStart(name)) third.Signal();
        Assert.True(heard.Wait(TimeSpan.FromSeconds(5)), "the running copy was not told the second time");
        Assert.False(heard.Wait(200), "one signal must be heard once");
    }

    [Fact]
    public void A_signal_under_another_name_is_not_heard()
    {
        using var running = new SecondStart("PhoneFusion.Test." + Guid.NewGuid().ToString("N"));
        using var heard = new SemaphoreSlim(0);
        running.Listen(() => heard.Release());
        using (var stranger = new SecondStart("PhoneFusion.Test." + Guid.NewGuid().ToString("N"))) stranger.Signal();
        Assert.False(heard.Wait(300));
    }

    [Fact]
    public void Stopping_the_listener_does_not_wait_for_a_signal()
    {
        var running = new SecondStart("PhoneFusion.Test." + Guid.NewGuid().ToString("N"));
        running.Listen(() => { });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        running.Dispose();
        Assert.True(watch.ElapsedMilliseconds < 900, "disposing must end the listening thread at once");
    }

    [Fact]
    public void A_shortcut_is_created_where_asked_points_at_the_program_and_is_removed_again()
    {
        var folder = Directory.CreateTempSubdirectory("pf-shortcut-").FullName;
        try
        {
            var target = Path.Combine(folder, "Program.exe");
            File.WriteAllBytes(target, [0x4D, 0x5A]);
            var shortcut = new DesktopShortcut(Path.Combine(folder, "desk"), "PhoneFusion test");
            Assert.False(shortcut.Exists);
            Assert.Null(shortcut.Target);
            Assert.False(shortcut.Remove());

            shortcut.Create(target);
            Assert.True(shortcut.Exists);
            Assert.EndsWith("PhoneFusion test.lnk", shortcut.FilePath);
            Assert.Equal(target, shortcut.Target, ignoreCase: true);

            shortcut.Create(target); // asking twice leaves one shortcut, not an error
            Assert.Single(Directory.GetFiles(Path.Combine(folder, "desk")));

            Assert.True(shortcut.Remove());
            Assert.False(shortcut.Exists);
            Assert.True(File.Exists(target)); // removing the shortcut never touches the program
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void A_shortcut_to_a_program_that_is_not_there_is_refused()
    {
        var folder = Directory.CreateTempSubdirectory("pf-shortcut-").FullName;
        try
        {
            var shortcut = new DesktopShortcut(folder);
            Assert.Throws<FileNotFoundException>(() => shortcut.Create(Path.Combine(folder, "missing.exe")));
            Assert.False(shortcut.Exists);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Every_setting_is_explained_in_one_plain_sentence()
    {
        Assert.Equal(SettingsCatalogue.All.Count, SettingsCatalogue.All.Select(e => e.Key).Distinct().Count());
        foreach (var entry in SettingsCatalogue.All)
        {
            Assert.Contains(entry.Group, SettingsCatalogue.Groups);
            Assert.InRange(entry.Title.Length, 5, 50);
            Assert.InRange(entry.Explanation.Length, 20, 100);
            Assert.EndsWith(".", entry.Explanation);
            // Plain words: none of the terms a first-time user would have to look up.
            foreach (var term in new[] { "ADB", "scrcpy", "SRTF", "bit rate", "codec", "TCP", "daemon" })
                Assert.DoesNotContain(term, entry.Title + " " + entry.Explanation, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Settings_are_grouped_with_the_experimental_ones_last()
    {
        Assert.Equal(SettingsCatalogue.Experimental, SettingsCatalogue.Groups[^1]);
        Assert.InRange(SettingsCatalogue.Groups.Count, 3, 5);
        // The list is in group order, so the page can be built by reading it top to bottom.
        var order = SettingsCatalogue.All.Select(e => SettingsCatalogue.Groups.ToList().IndexOf(e.Group)).ToList();
        Assert.Equal(order.OrderBy(i => i), order);
        Assert.Equal("calls", Assert.Single(SettingsCatalogue.All, e => e.Group == SettingsCatalogue.Experimental).Key);
        Assert.Equal(AppliesWhen.NextStart, SettingsCatalogue.Find("wireless").Applies);
        Assert.Equal("", SettingsCatalogue.AppliesNote(AppliesWhen.Now));
        Assert.NotEqual("", SettingsCatalogue.AppliesNote(AppliesWhen.NextStart));
    }
}
