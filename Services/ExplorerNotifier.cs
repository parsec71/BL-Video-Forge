using System.Runtime.InteropServices;

namespace BLVideoForge.Services;

internal static class ExplorerNotifier
{
    private const uint ShcneCreate = 0x00000002;
    private const uint ShcneUpdateItem = 0x00002000;
    private const uint ShcnfPathW = 0x0005;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(uint eventId, uint flags, string path, IntPtr dataItem2);

    public static void NotifyCreated(string path)
    {
        try
        {
            SHChangeNotify(ShcneCreate, ShcnfPathW, path, IntPtr.Zero);
        }
        catch
        {
            // Explorer refresh is helpful but not part of the file transaction.
        }
    }

    public static void NotifyUpdated(string path)
    {
        try
        {
            SHChangeNotify(ShcneUpdateItem, ShcnfPathW, path, IntPtr.Zero);
        }
        catch
        {
            // Explorer refresh is helpful but not part of the file transaction.
        }
    }
}
