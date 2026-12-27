using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Plant3DSupportChecker.UI;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: ExtensionApplication(typeof(Plant3DSupportChecker.PluginEntry))]
[assembly: CommandClass(typeof(Plant3DSupportChecker.PluginEntry))]

namespace Plant3DSupportChecker;

public sealed class PluginEntry : IExtensionApplication
{
    public void Initialize()
    {
        Editor? ed = AcadApp.DocumentManager.MdiActiveDocument?.Editor;
        ed?.WriteMessage("\n[Plant3DSupportChecker] Đã nạp plugin. Gõ lệnh CHECKSUPPORT hoặc CHECKSUPPORT_SCAN để mở bảng kiểm tra.\n");
    }

    public void Terminate()
    {
        SupportCheckPalette.Cleanup();
    }

    [CommandMethod("CHECKSUPPORT", CommandFlags.Modal)]
    public static void OpenSupportChecker()
    {
        SupportCheckPalette.Show(autoScan: false);
    }

    [CommandMethod("CHECKSUPPORT_SCAN", CommandFlags.Modal)]
    public static void OpenAndScanSupportChecker()
    {
        SupportCheckPalette.Show(autoScan: true);
    }

    [CommandMethod("CHECKSUPPORT_CLOSE", CommandFlags.Modal)]
    public static void CloseSupportChecker()
    {
        SupportCheckPalette.Close();
    }
}
