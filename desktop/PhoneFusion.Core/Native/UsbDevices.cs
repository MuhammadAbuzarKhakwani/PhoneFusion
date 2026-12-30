using System.Runtime.InteropServices;
using System.Text;
using PhoneFusion.Core.Setup;

namespace PhoneFusion.Core.Native;

/// <summary>
/// Asks Windows what is on the USB ports, so "no phone" can be told apart from its three causes.
///
/// The problem: when ADB lists no phone, the reason may be that nothing is plugged in, that a phone is
/// plugged in with USB debugging off, or that the debugging connection is there but Windows has no
/// driver for it. ADB reports all three as an empty list. Windows knows the difference: a phone with
/// USB debugging on offers a USB interface of class FF, subclass 42, protocol 01 (the ADB interface),
/// and Windows records whether a driver was bound to it.
///
/// This reads the device tree through the configuration manager (cfgmgr32). It starts no process,
/// opens no device and changes nothing, so it is safe beside a running session.
/// </summary>
public static class UsbDevices
{
    private const string AdbInterface = @"USB\Class_FF&SubClass_42&Prot_01";
    // Still-image (PTP) and Microsoft's media-transfer marker: what a phone offers when it is plugged in for files or photos only.
    private static readonly string[] PhoneWithoutAdb = [@"USB\Class_06&SubClass_01&Prot_01", @"USB\MS_COMP_MTP"];

    /// <summary>One present USB device or interface, reduced to what the check needs.</summary>
    public sealed record Node(string Id, IReadOnlyList<string> CompatibleIds, string DeviceClass, string Service, bool HasProblem);

    /// <summary>What is plugged in right now. Never throws: if Windows cannot be asked, the answer is "nothing seen".</summary>
    public static UsbPicture Look()
    {
        try { return Judge(Present()); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException) { return UsbPicture.Nothing; }
    }

    /// <summary>Turns the device list into the three facts the start-up checks use.</summary>
    public static UsbPicture Judge(IEnumerable<Node> nodes)
    {
        bool ready = false, noDriver = false, phone = false;
        foreach (var node in nodes)
        {
            if (node.CompatibleIds.Any(id => id.StartsWith(AdbInterface, StringComparison.OrdinalIgnoreCase)))
            {
                // A driver is bound when Windows names a service for the node and reports no problem with it.
                if (node.Service.Length > 0 && !node.HasProblem) ready = true; else noDriver = true;
            }
            else if (node.DeviceClass.Equals("WPD", StringComparison.OrdinalIgnoreCase)
                     || node.CompatibleIds.Any(id => PhoneWithoutAdb.Any(p => id.StartsWith(p, StringComparison.OrdinalIgnoreCase))))
                phone = true;
        }
        return new UsbPicture(ready, noDriver && !ready, phone && !ready && !noDriver);
    }

    /// <summary>Every USB device and interface that is present now.</summary>
    public static IReadOnlyList<Node> Present()
    {
        const uint filter = GetIdListEnumerator | GetIdListPresent;
        if (CM_Get_Device_ID_List_SizeW(out var length, "USB", filter) != 0 || length == 0) return [];
        var buffer = new char[length];
        if (CM_Get_Device_ID_ListW("USB", buffer, length, filter) != 0) return [];

        var nodes = new List<Node>();
        // The list is a run of zero-terminated names with an empty name at the end.
        foreach (var id in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (CM_Locate_DevNodeW(out var node, id, 0) != 0) continue;
            var problem = CM_Get_DevNode_Status(out var status, out _, node, 0) == 0 && (status & HasProblem) != 0;
            nodes.Add(new Node(id, Strings(node, PropertyCompatibleIds), Strings(node, PropertyClass).FirstOrDefault() ?? "",
                Strings(node, PropertyService).FirstOrDefault() ?? "", problem));
        }
        return nodes;
    }

    private static string[] Strings(uint node, uint property)
    {
        uint size = 0;
        CM_Get_DevNode_Registry_PropertyW(node, property, out _, null, ref size, 0);
        if (size == 0) return [];
        var bytes = new byte[size];
        if (CM_Get_DevNode_Registry_PropertyW(node, property, out _, bytes, ref size, 0) != 0) return [];
        return Encoding.Unicode.GetString(bytes, 0, (int)size).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private const uint GetIdListEnumerator = 0x1, GetIdListPresent = 0x100;
    private const uint PropertyCompatibleIds = 0x3, PropertyService = 0x5, PropertyClass = 0x8;
    private const uint HasProblem = 0x400;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_List_SizeW(out uint length, string? filter, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_ListW(string? filter, [Out] char[] buffer, uint length, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_DevNode_Registry_PropertyW(uint node, uint property, out uint type, [Out] byte[]? buffer, ref uint size, uint flags);
}
