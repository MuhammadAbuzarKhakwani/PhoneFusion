using PhoneFusion.Core.Engine;

namespace PhoneFusion.Tests;

public class WirelessLinkTests
{
    private static WirelessLink Known() => new(null!) { Address = "192.168.0.110:5555", PhoneSerial = "ZA1" };
    private static AdbDevice D(string serial, DeviceState state = DeviceState.Device) => new(serial, state);

    [Fact]
    public void Before_setup_the_list_is_untouched()
    {
        var devices = new[] { D("ZA1") };
        Assert.Same(devices, new WirelessLink(null!).Filter(devices));
    }

    [Fact]
    public void With_wifi_up_the_cable_entry_of_the_same_phone_is_hidden()
    {
        var shown = Known().Filter([D("ZA1"), D("192.168.0.110:5555")]);
        Assert.Equal(["192.168.0.110:5555"], shown.Select(d => d.Serial));
    }

    [Fact]
    public void With_wifi_down_the_cable_is_shown_and_the_dead_wifi_entry_is_not()
    {
        var shown = Known().Filter([D("ZA1"), D("192.168.0.110:5555", DeviceState.Offline)]);
        Assert.Equal(["ZA1"], shown.Select(d => d.Serial));
    }

    [Fact]
    public void Another_phone_on_the_cable_is_never_hidden()
    {
        var shown = Known().Filter([D("OTHER"), D("192.168.0.110:5555")]);
        Assert.Equal(["OTHER", "192.168.0.110:5555"], shown.Select(d => d.Serial));
    }

    [Fact]
    public void The_phone_keeps_one_name_whichever_way_it_is_connected()
    {
        var link = Known();
        Assert.Equal("ZA1", link.StableName("192.168.0.110:5555"));
        Assert.Equal("ZA1", link.StableName("ZA1"));
        Assert.Equal("OTHER", link.StableName("OTHER"));
    }
}
