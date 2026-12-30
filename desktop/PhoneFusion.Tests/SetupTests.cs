using Microsoft.Win32;
using PhoneFusion.Core.Engine;
using PhoneFusion.Core.Native;
using PhoneFusion.Core.Setup;

namespace PhoneFusion.Tests;

/// <summary>
/// The start-up checks and the packaged folder layout. Everything here works on made-up folders and
/// made-up device lists: no engine is started and no phone is needed.
/// </summary>
public sealed class SetupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pf-setup-" + Guid.NewGuid().ToString("N"));
    private static readonly Version Windows11 = new(10, 0, 26200, 0);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    /// <summary>Builds the layout scripts/package.ps1 produces: app\, engine\win64\, phone\. Returns the app folder.</summary>
    private string Packaged(bool engine = true, bool phone = true, string? leaveOut = null)
    {
        var app = Directory.CreateDirectory(Path.Combine(_root, "app")).FullName;
        if (engine)
        {
            var folder = Directory.CreateDirectory(Path.Combine(_root, "engine", "win64")).FullName;
            foreach (var name in new[] { "scrcpy.exe", "scrcpy-server", "adb.exe", "AdbWinApi.dll", "AdbWinUsbApi.dll", "SDL3.dll",
                         "avcodec-63.dll", "avformat-63.dll", "avutil-61.dll", "swresample-7.dll", "libusb-1.0.dll" })
                if (name != leaveOut) File.WriteAllText(Path.Combine(folder, name), "");
        }
        if (phone)
        {
            var folder = Directory.CreateDirectory(Path.Combine(_root, "phone")).FullName;
            File.WriteAllText(Path.Combine(folder, "companion.apk"), "");
            File.WriteAllText(Path.Combine(folder, "agent.apk"), "");
        }
        return app;
    }

    private static AdbDevice D(string serial, DeviceState state) => new(serial, state);

    // ---- the packaged layout ----

    [Fact]
    public void The_engine_and_the_phone_packages_are_found_from_the_packaged_app_folder()
    {
        var app = Packaged();
        Assert.Equal(Path.Combine(_root, "engine", "win64"), EnginePaths.Find(app)!.Directory);
        var packages = PhonePackages.Find(app)!;
        Assert.Equal(Path.Combine(_root, "phone", "companion.apk"), packages.Companion);
        Assert.Equal(Path.Combine(_root, "phone", "agent.apk"), packages.Agent);
    }

    [Fact]
    public void A_complete_package_on_a_current_windows_has_nothing_to_report()
    {
        Assert.Empty(Preflight.Computer(Packaged(), Windows11));
    }

    [Fact]
    public void A_missing_engine_blocks_and_says_to_extract_the_zip()
    {
        var finding = Assert.Single(Preflight.Computer(Packaged(engine: false), Windows11));
        Assert.Equal("engine-missing", finding.Id);
        Assert.Equal(Severity.Blocks, finding.Severity);
        Assert.Contains("Extract the whole PhoneFusion zip", finding.WhatToDo);
    }

    [Fact]
    public void An_engine_file_removed_after_unpacking_is_named()
    {
        var finding = Assert.Single(Preflight.Computer(Packaged(leaveOut: "avcodec-63.dll"), Windows11));
        Assert.Equal("engine-incomplete", finding.Id);
        Assert.Contains("avcodec-*.dll", finding.Problem);
        Assert.Contains("antivirus", finding.WhatToDo);
    }

    [Fact]
    public void Missing_phone_packages_limit_but_do_not_block()
    {
        var finding = Assert.Single(Preflight.Computer(Packaged(phone: false), Windows11));
        Assert.Equal("phone-packages-missing", finding.Id);
        Assert.Equal(Severity.Limits, finding.Severity);
    }

    [Fact]
    public void An_old_or_32_bit_windows_is_reported()
    {
        var app = Packaged();
        Assert.Equal("windows-old", Assert.Single(Preflight.Computer(app, new Version(10, 0, 17763, 0))).Id);
        Assert.Equal("windows-32bit", Assert.Single(Preflight.Computer(app, Windows11, is64BitWindows: false)).Id);
    }

    [Fact]
    public void Running_from_inside_a_zip_is_recognised_by_its_temporary_folder()
    {
        Assert.True(Preflight.LooksLikeInsideZip(Path.Combine(Path.GetTempPath(), "Temp1_PhoneFusion-0.1.0-win-x64.zip", "PhoneFusion", "app")));
        Assert.False(Preflight.LooksLikeInsideZip(@"C:\Users\someone\Desktop\PhoneFusion\app"));
    }

    [Fact]
    public void Another_adb_is_noted_but_our_own_is_not()
    {
        Assert.Null(Preflight.OtherAdb([@"C:\PhoneFusion\engine\win64\adb.exe"], @"c:\phonefusion\engine\win64\ADB.EXE"));
        var finding = Preflight.OtherAdb([@"C:\Android\platform-tools\adb.exe", @"C:\PhoneFusion\engine\win64\adb.exe"], @"C:\PhoneFusion\engine\win64\adb.exe")!;
        Assert.Equal(Severity.Note, finding.Severity);
        Assert.Contains(@"C:\Android\platform-tools\adb.exe", finding.Problem);
        Assert.DoesNotContain(@"C:\PhoneFusion", finding.Problem);
    }

    // ---- the phone ----

    [Fact]
    public void A_ready_phone_has_nothing_to_report_even_beside_one_that_is_not()
    {
        Assert.Null(Preflight.Phone([D("A", DeviceState.Unauthorized), D("B", DeviceState.Device)], UsbPicture.Nothing));
    }

    [Fact]
    public void A_phone_that_has_not_allowed_the_computer_is_told_to_tap_allow()
    {
        var finding = Preflight.Phone([D("A", DeviceState.Unauthorized)], UsbPicture.Nothing)!;
        Assert.Equal("phone-unauthorised", finding.Id);
        Assert.Contains("tap Allow", finding.WhatToDo);
    }

    [Fact]
    public void An_empty_list_is_explained_by_what_windows_sees_on_the_cable()
    {
        Assert.Equal("usb-driver", Preflight.Phone([], new UsbPicture(false, true, false))!.Id);
        Assert.Equal("usb-held", Preflight.Phone([], new UsbPicture(true, false, false))!.Id);
        var off = Preflight.Phone([], new UsbPicture(false, false, true))!;
        Assert.Equal("usb-debugging-off", off.Id);
        Assert.Contains("Build number", off.WhatToDo);
        var none = Preflight.Phone([], UsbPicture.Nothing)!;
        Assert.Equal("no-phone", none.Id);
        Assert.Contains("carries data", none.WhatToDo);
        Assert.Contains("Xiaomi", none.WhatToDo);
        Assert.Contains("same Wi-Fi network", Preflight.Phone([], UsbPicture.Nothing, wirelessKnown: true)!.WhatToDo);
    }

    [Fact]
    public void Offline_and_other_states_each_have_their_own_message()
    {
        Assert.Equal("phone-offline", Preflight.Phone([D("A", DeviceState.Offline)], UsbPicture.Nothing)!.Id);
        Assert.Equal("phone-unknown-state", Preflight.Phone([D("A", DeviceState.Other)], UsbPicture.Nothing)!.Id);
    }

    private static UsbDevices.Node Node(string compatible, string deviceClass = "", string service = "", bool problem = false) =>
        new(@"USB\VID_0000&PID_0000", [compatible], deviceClass, service, problem);

    [Fact]
    public void The_usb_picture_tells_a_working_debug_interface_from_one_without_a_driver()
    {
        const string adb = @"USB\Class_FF&SubClass_42&Prot_01";
        Assert.Equal(new UsbPicture(true, false, false), UsbDevices.Judge([Node(adb, "AndroidUsbDeviceClass", "WINUSB"), Node(@"USB\MS_COMP_MTP", "WPD", "WUDFWpdMtp")]));
        Assert.Equal(new UsbPicture(false, true, false), UsbDevices.Judge([Node(adb, "", "", problem: true)]));
        Assert.Equal(new UsbPicture(false, true, false), UsbDevices.Judge([Node(adb)]));
        Assert.Equal(new UsbPicture(false, false, true), UsbDevices.Judge([Node(@"USB\MS_COMP_MTP", "WPD", "WUDFWpdMtp")]));
        Assert.Equal(new UsbPicture(false, false, true), UsbDevices.Judge([Node(@"USB\Class_06&SubClass_01&Prot_01", "Image")]));
        Assert.Equal(UsbPicture.Nothing, UsbDevices.Judge([Node(@"USB\Class_03&SubClass_01&Prot_02", "Mouse", "mouhid"), Node(@"USB\Class_08&SubClass_06&Prot_50", "USB", "USBSTOR")]));
    }

    [Fact]
    public void Asking_windows_about_the_usb_ports_never_throws()
    {
        var picture = UsbDevices.Look(); // whatever is plugged into the test machine
        Assert.False(picture.DebugInterfaceReady && picture.DebugInterfaceWithoutDriver);
    }

    // ---- what the phone says about itself ----

    [Fact]
    public void The_phones_answer_is_read_and_rubbish_is_refused()
    {
        var phone = PhoneInfo.Parse("35\r\n15\r\nmotorola\r\nmoto g stylus - 2025\r\n")!;
        Assert.Equal((35, "15", "motorola", "moto g stylus - 2025"), (phone.ApiLevel, phone.AndroidVersion, phone.Maker, phone.Model));
        Assert.Null(PhoneInfo.Parse("error: device offline"));
        Assert.Null(PhoneInfo.Parse(""));
    }

    [Theory]
    [InlineData(35, new string[0])]
    [InlineData(33, new string[0])]
    [InlineData(32, new[] { "android-no-calls" })]
    [InlineData(30, new[] { "android-11-sound", "android-no-camera", "android-no-calls" })]
    [InlineData(29, new[] { "android-no-sound", "android-no-camera", "android-no-calls" })]
    [InlineData(25, new[] { "android-no-phone-side", "android-no-sound", "android-no-camera", "android-no-calls" })]
    [InlineData(19, new[] { "android-too-old" })]
    public void Each_android_version_gets_exactly_its_limits(int api, string[] expected)
    {
        Assert.Equal(expected, PhoneGuide.AndroidLimits(new PhoneInfo(api, "x", "maker", "model")).Select(f => f.Id));
    }

    [Fact]
    public void Makers_with_extra_switches_are_named_and_brands_share_their_parents_steps()
    {
        Assert.Contains("USB debugging (Security settings)", PhoneGuide.MakerNote("Xiaomi")!.WhatToDo);
        Assert.Contains("USB debugging (Security settings)", PhoneGuide.MakerNote("POCO")!.WhatToDo);
        Assert.Contains("Disable permission monitoring", PhoneGuide.MakerNote("realme")!.WhatToDo);
        Assert.Contains("Auto Blocker", PhoneGuide.MakerNote("samsung")!.WhatToDo);
        Assert.Null(PhoneGuide.MakerNote("motorola"));
        Assert.Null(PhoneGuide.MakerNote("Google"));
    }

    [Fact]
    public void The_usb_debugging_steps_follow_the_maker_when_it_is_known()
    {
        Assert.Contains("Software information", PhoneGuide.EnableUsbDebugging("samsung"));
        Assert.Contains("Additional settings", PhoneGuide.EnableUsbDebugging("Redmi"));
        var generic = PhoneGuide.EnableUsbDebugging(null);
        Assert.Contains("seven times", generic);
        Assert.Contains("Where the common makes differ", generic);
        Assert.DoesNotContain("Where the common makes differ", PhoneGuide.EnableUsbDebugging("motorola"));
    }

    // ---- start with Windows ----

    [Fact]
    public void Start_with_windows_is_one_registry_value_that_can_be_taken_back()
    {
        var keyPath = @"Software\PhoneFusion.Tests\" + Guid.NewGuid().ToString("N");
        var autostart = new Autostart(keyPath);
        try
        {
            Assert.Null(autostart.Command);
            Assert.False(autostart.IsEnabledFor(@"C:\Apps\PhoneFusion\app\PhoneFusion.exe"));

            autostart.Enable(@"C:\Apps\PhoneFusion\app\PhoneFusion.exe");
            Assert.Equal("\"C:\\Apps\\PhoneFusion\\app\\PhoneFusion.exe\" --background", autostart.Command);
            Assert.True(autostart.IsEnabledFor(@"C:\Apps\PhoneFusion\app\PhoneFusion.exe"));
            // The folder was moved: the entry no longer starts this program, so it reads as off.
            Assert.False(autostart.IsEnabledFor(@"D:\Moved\PhoneFusion\app\PhoneFusion.exe"));

            autostart.Disable();
            Assert.Null(autostart.Command);
            autostart.Disable(); // twice is harmless
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(@"Software\PhoneFusion.Tests", throwOnMissingSubKey: false); }
    }
}
