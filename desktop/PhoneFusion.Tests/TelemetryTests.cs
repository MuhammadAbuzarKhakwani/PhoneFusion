using PhoneFusion.Core.Concepts;
using PhoneFusion.Core.Native;
using PhoneFusion.Core.Supervision;

namespace PhoneFusion.Tests;

/// <summary>The dashboard's calculations: what its charts and its status line are worked out from.</summary>
public class TelemetryTests
{
    [Fact]
    public void History_keeps_the_newest_readings_in_order()
    {
        var history = new History(3);
        Assert.Equal(0, history.Count);
        Assert.Null(history.Latest);
        history.Add(1); history.Add(2);
        Assert.Equal([1, 2], Enumerable.Range(0, history.Count).Select(i => history[i]));
        history.Add(3); history.Add(4); history.Add(5);
        Assert.Equal(3, history.Count);
        Assert.Equal([3, 4, 5], Enumerable.Range(0, history.Count).Select(i => history[i]));
        Assert.Equal(5, history.Latest);
        Assert.Equal(5, history.Max());
    }

    [Fact]
    public void History_refuses_an_index_outside_what_it_holds_and_can_be_emptied()
    {
        var history = new History(4);
        history.Add(7);
        Assert.Throws<ArgumentOutOfRangeException>(() => history[1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => history[-1]);
        history.Clear();
        Assert.Equal(0, history.Count);
        Assert.Equal(0, history.Max());
        history.Add(9);
        Assert.Equal(9, history[0]);
        Assert.Throws<ArgumentOutOfRangeException>(() => new History(0));
    }

    [Fact]
    public void Rate_is_the_change_since_the_last_reading()
    {
        var meter = new RateMeter();
        Assert.Equal(0, meter.Update(1000, 10));       // the first reading has nothing to compare with
        Assert.Equal(500, meter.Update(2000, 12));     // 1000 bytes in 2 s
        Assert.Equal(0, meter.Update(2000, 13));       // nothing moved
    }

    [Fact]
    public void A_counter_that_went_down_is_a_new_process_not_a_negative_rate()
    {
        var meter = new RateMeter();
        meter.Update(50_000, 1);
        Assert.Equal(0, meter.Update(200, 2));         // the child was restarted: its counter began again
        Assert.Equal(300, meter.Update(500, 3));       // and the rate carries on from the new start
        Assert.Equal(0, meter.Update(900, 3));         // no time has passed: no rate, and no division by zero
    }

    [Theory]
    [InlineData(0, 10, 10)]
    [InlineData(3.2, 10, 10)]
    [InlineData(11, 10, 20)]
    [InlineData(47, 10, 50)]
    [InlineData(60, 60, 100)]
    [InlineData(50, 1, 50)]
    [InlineData(437, 10, 500)]
    [InlineData(0.3, 0.1, 0.5)]
    public void Axis_top_is_a_round_figure_that_holds_the_largest_value(double largest, double floor, double expected) =>
        Assert.Equal(expected, Telemetry.NiceMax(largest, floor), 6);

    [Fact]
    public void Memory_parts_always_add_up_to_the_total()
    {
        Assert.Equal((4_000UL, 2_500UL, 1_500UL), Telemetry.MemoryParts(8_000, 1_500, 2_500));
        // Figures read at different moments can overlap: the parts are cut, never negative.
        var (used, cached, free) = Telemetry.MemoryParts(1_000, 800, 600);
        Assert.Equal((0UL, 200UL, 800UL), (used, cached, free));
        Assert.Equal((0UL, 0UL, 1_000UL), Telemetry.MemoryParts(1_000, 5_000, 5_000));
    }

    [Fact]
    public void Quantities_are_written_with_their_units()
    {
        Assert.Equal("0 B/s", Telemetry.Rate(0));
        Assert.Equal("0 B/s", Telemetry.Rate(-5));
        Assert.Equal("812 B/s", Telemetry.Rate(812.4));
        Assert.Equal("1.50 MB/s", Telemetry.Rate(1_500_000));
        Assert.Equal("00:04:07", Telemetry.Clock(TimeSpan.FromSeconds(247)));
        Assert.Equal("27:15:02", Telemetry.Clock(new TimeSpan(1, 3, 15, 2)));
        Assert.Equal("00:00:00", Telemetry.Clock(TimeSpan.FromSeconds(-3)));
    }

    [Fact]
    public void Processor_share_is_a_percentage_of_one_core()
    {
        Assert.Equal(50, Telemetry.CpuShare(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10.5), 1), 6);
        Assert.Equal(200, Telemetry.CpuShare(TimeSpan.Zero, TimeSpan.FromSeconds(4), 2), 6); // two cores kept busy
        Assert.Equal(0, Telemetry.CpuShare(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(4), 1));
        Assert.Equal(0, Telemetry.CpuShare(TimeSpan.Zero, TimeSpan.FromSeconds(1), 0));
    }

    [Fact]
    public void A_block_of_the_chart_is_cut_to_the_visible_time()
    {
        Assert.True(Telemetry.ClipToWindow(15, 20, 10, 30, out var left, out var right));
        Assert.Equal(0.25, left, 6); Assert.Equal(0.5, right, 6);
        Assert.True(Telemetry.ClipToWindow(5, 40, 10, 30, out left, out right)); // longer than the window on both sides
        Assert.Equal(0, left, 6); Assert.Equal(1, right, 6);
        Assert.False(Telemetry.ClipToWindow(1, 9, 10, 30, out _, out _));        // over before the window starts
        Assert.False(Telemetry.ClipToWindow(31, 35, 10, 30, out _, out _));      // not yet reached
        Assert.False(Telemetry.ClipToWindow(15, 20, 30, 30, out _, out _));      // a window of no length
    }

    private static HealthInput Input(bool phone = true, bool linkKnown = true, bool linkUp = true, int running = 4,
        string[]? waiting = null, string[]? givenUp = null) => new(phone, linkKnown, linkUp, running, waiting ?? [], givenUp ?? []);

    [Fact]
    public void Health_names_the_worst_thing_it_can_see()
    {
        Assert.Equal((HealthLevel.Ok, "4 children running"), Telemetry.Health(Input()));
        Assert.Equal((HealthLevel.Ok, "1 child running"), Telemetry.Health(Input(running: 1)));
        Assert.Equal(HealthLevel.NoPhone, Telemetry.Health(Input(phone: false, givenUp: ["mirror"])).Level);
        var degraded = Telemetry.Health(Input(waiting: ["touch"]));
        Assert.Equal(HealthLevel.Degraded, degraded.Level);
        Assert.Contains("touch", degraded.Text);
        var fault = Telemetry.Health(Input(waiting: ["touch"], givenUp: ["mirror"]));
        Assert.Equal(HealthLevel.Fault, fault.Level);
        Assert.Contains("mirror", fault.Text);
        Assert.Equal(HealthLevel.Degraded, Telemetry.Health(Input(linkUp: false)).Level);
        // No companion app at all is not a fault of the link.
        Assert.Equal(HealthLevel.Ok, Telemetry.Health(Input(linkKnown: false, linkUp: false)).Level);
    }

    [Fact]
    public void Serial_numbers_and_addresses_are_removed_before_a_line_is_shown()
    {
        Assert.Equal("link failed: device '(phone)' not found", Telemetry.Scrub("link failed: device 'ZX12ABCDEF' not found", ["ZX12ABCDEF"]));
        Assert.Equal("moving to (address)", Telemetry.Scrub("moving to 192.168.1.23:5555"));
        Assert.Equal("at (address) and (address)", Telemetry.Scrub("at 10.0.0.7 and 10.0.0.8:41235", [null, ""]));
        Assert.Equal("connected to moto g", Telemetry.Scrub("connected to moto g", ["ZX12ABCDEF"]));
        Assert.Equal("version 15 took 0.25 s", Telemetry.Scrub("version 15 took 0.25 s"));
    }

    [Fact]
    public void The_event_log_merges_both_sources_newest_first()
    {
        var t = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
        ProcessEvent[] journal =
        [
            new(t, "mirror", ProcessEventKind.Started, 100),
            new(t.AddSeconds(10), "mirror", ProcessEventKind.Exited, 100, 1, TimeSpan.FromSeconds(10)),
            new(t.AddSeconds(10), "mirror", ProcessEventKind.RestartScheduled, Duration: TimeSpan.FromMilliseconds(250)),
            new(t.AddSeconds(30), "touch", ProcessEventKind.GaveUp),
        ];
        FeedEvent[] feed = [new(t.AddSeconds(5), "phone", "woke, unlocked"), new(t.AddSeconds(20), "transfer", "a.bin delivered")];

        var merged = Telemetry.MergeEvents(journal, feed, 10);
        Assert.Equal(["touch", "transfer", "mirror", "mirror", "phone", "mirror"], merged.Select(e => e.Source));
        // Two entries of the same instant: the one recorded later is shown first.
        Assert.StartsWith("restart in", merged[2].Text);
        Assert.Equal(HealthLevel.Fault, merged[0].Level);
        Assert.Equal(HealthLevel.Degraded, merged[3].Level);
        Assert.Equal(HealthLevel.Ok, merged[5].Level);

        var newest = Telemetry.MergeEvents(journal, feed, 2);
        Assert.Equal(["touch", "transfer"], newest.Select(e => e.Source));
        Assert.Empty(Telemetry.MergeEvents([], [], 5));
    }

    [Fact]
    public void The_feed_keeps_only_its_newest_entries()
    {
        var feed = new EventFeed(capacity: 3);
        for (var i = 1; i <= 5; i++) feed.Add("session", $"event {i}");
        Assert.Equal(3, feed.Count);
        Assert.Equal(["event 3", "event 4", "event 5"], feed.Recent.Select(e => e.Text));
        Assert.All(feed.Recent, e => Assert.Equal(HealthLevel.Ok, e.Level));
    }

    [Fact]
    public void Windows_answers_for_a_running_process_and_not_for_one_that_does_not_exist()
    {
        var mine = ProcessProbe.Read(Environment.ProcessId);
        Assert.NotNull(mine);
        Assert.True(mine.WorkingSetBytes > 1_000_000);
        Assert.True(mine.CpuTime > TimeSpan.Zero);
        Assert.NotEqual("unknown", mine.Priority);
        // Process IDs are multiples of four; this one cannot exist.
        Assert.Null(ProcessProbe.Read(int.MaxValue - 2));
    }

    [Fact]
    public void Priority_classes_have_names()
    {
        Assert.Equal("normal", ProcessProbe.PriorityName(0x20));
        Assert.Equal("above normal", ProcessProbe.PriorityName(0x8000));
        Assert.Equal("below normal", ProcessProbe.PriorityName(0x4000));
        Assert.Equal("high", ProcessProbe.PriorityName(0x80));
        Assert.Equal("unknown", ProcessProbe.PriorityName(0));
    }
}
