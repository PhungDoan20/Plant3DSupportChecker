using System;
using System.Drawing;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Windows;
using Plant3DSupportChecker.Services;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace Plant3DSupportChecker.UI;

public static class SupportCheckPalette
{
    private static readonly Guid PaletteGuid = new("8C52E14A-9B37-4D62-A4F1-6C7E9812D026");

    private static PaletteSet? _paletteSet;
    private static MainCheckerControl? _control;
    private static bool _eventsHooked;

    public static void Show(bool autoScan = false)
    {
        if (_paletteSet == null)
        {
            _paletteSet = new PaletteSet("Kiểm tra Support & Khung Frame", "CHECKSUPPORT", PaletteGuid)
            {
                Style = PaletteSetStyles.ShowAutoHideButton
                      | PaletteSetStyles.ShowCloseButton
                      | PaletteSetStyles.ShowPropertiesMenu,
                MinimumSize = new Size(520, 460),
                Size = new Size(840, 600),
                DockEnabled = DockSides.Left | DockSides.Right | DockSides.Bottom | DockSides.None
            };

            _paletteSet.StateChanged += (_, _) =>
            {
                if (_paletteSet is { Visible: false })
                {
                    ClearMarkersSafe();
                }
            };

            _control = new MainCheckerControl();
            _paletteSet.Add("Support & Frame Checker", _control);
        }

        HookDocumentEvents();

        _paletteSet.Visible = true;
        _paletteSet.KeepFocus = false;

        _control?.EnsureXrefListLoaded();

        if (autoScan)
        {
            _control?.SelectSupportTabAndScan();
        }
    }

    public static void Close()
    {
        ClearMarkersSafe();

        if (_paletteSet != null)
        {
            _paletteSet.Visible = false;
        }
    }

    public static void Cleanup()
    {
        ClearMarkersSafe();

        if (_eventsHooked)
        {
            try
            {
                AcadApp.DocumentManager.DocumentActivated -= OnDocumentActivated;
            }
            catch
            {
                // Non-fatal during AutoCAD shutdown
            }
            _eventsHooked = false;
        }
    }

    private static void HookDocumentEvents()
    {
        if (_eventsHooked) return;
        AcadApp.DocumentManager.DocumentActivated += OnDocumentActivated;
        _eventsHooked = true;
    }

    private static void OnDocumentActivated(object sender, DocumentCollectionEventArgs e)
    {
        ClearMarkersSafe();

        if (_control == null || _control.IsDisposed)
            return;

        if (_control.InvokeRequired)
            _control.BeginInvoke(new Action(() => _control.OnActiveDocumentChanged()));
        else
            _control.OnActiveDocumentChanged();
    }

    private static void ClearMarkersSafe()
    {
        try
        {
            ClashMarkerService.ClearMarkers();
        }
        catch
        {
            // Non-fatal if AutoCAD graphics system is already shutting down
        }
    }
}
