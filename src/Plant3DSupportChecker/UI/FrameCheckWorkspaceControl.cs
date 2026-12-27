using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Plant3DSupportChecker.Core;
using Plant3DSupportChecker.Models;
using Plant3DSupportChecker.Services;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using Font = System.Drawing.Font;

namespace Plant3DSupportChecker.UI;

/// <summary>
/// Top-level 3-tab workspace hosted inside the AutoCAD PaletteSet:
/// Tab 1: Support -> Structure (existing SupportCheckControl, unmodified)
/// Tab 2: Structure -> Frame (Liên kết)
/// Tab 3: Structure <-> Frame (Va chạm)
/// Tabs 2 and 3 share one FrameCheckWorkspaceControl instance so XREF selection,
/// tolerances, and single-pass scan results stay 100% synchronized.
/// </summary>
public sealed class MainCheckerControl : UserControl
{
    private readonly TabControl _tabs;
    private readonly TabPage _tabSupport;
    private readonly TabPage _tabConnectivity;
    private readonly TabPage _tabClash;

    private readonly SupportCheckControl _supportControl;
    private readonly FrameCheckWorkspaceControl _frameWorkspace;

    public MainCheckerControl()
    {
        Dock = DockStyle.Fill;
        Font = new Font("Segoe UI", 9F, FontStyle.Regular);
        BackColor = Color.FromArgb(248, 249, 250);

        _tabs = new TabControl
        {
            Dock = DockStyle.Fill,
            Padding = new Point(10, 4)
        };

        _tabSupport = new TabPage("1. Support → Structure")
        {
            Padding = new Padding(0),
            BackColor = Color.FromArgb(248, 249, 250)
        };
        _tabConnectivity = new TabPage("2. Structure → Frame (Liên kết)")
        {
            Padding = new Padding(0),
            BackColor = Color.FromArgb(248, 249, 250)
        };
        _tabClash = new TabPage("3. Structure ↔ Frame (Va chạm)")
        {
            Padding = new Padding(0),
            BackColor = Color.FromArgb(248, 249, 250)
        };

        _supportControl = new SupportCheckControl();
        _frameWorkspace = new FrameCheckWorkspaceControl();

        _tabSupport.Controls.Add(_supportControl);
        _tabConnectivity.Controls.Add(_frameWorkspace);
        _frameWorkspace.SelectSubView(showClash: false);

        _tabs.TabPages.Add(_tabSupport);
        _tabs.TabPages.Add(_tabConnectivity);
        _tabs.TabPages.Add(_tabClash);
        _tabs.SelectedIndexChanged += Tabs_SelectedIndexChanged;

        Controls.Add(_tabs);
    }

    public void SelectSupportTabAndScan()
    {
        _tabs.SelectedTab = _tabSupport;
        _supportControl.RunFullScan();
    }

    public void EnsureXrefListLoaded()
    {
        _frameWorkspace.RefreshXrefList(preserveSelection: true);
    }

    public void OnActiveDocumentChanged()
    {
        _supportControl.OnActiveDocumentChanged();
        _frameWorkspace.OnActiveDocumentChanged();
    }

    private void Tabs_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_tabs.SelectedTab == _tabConnectivity)
        {
            AttachFrameWorkspaceTo(_tabConnectivity, showClash: false);
        }
        else if (_tabs.SelectedTab == _tabClash)
        {
            AttachFrameWorkspaceTo(_tabClash, showClash: true);
        }
    }

    private void AttachFrameWorkspaceTo(TabPage targetPage, bool showClash)
    {
        targetPage.SuspendLayout();
        try
        {
            if (_frameWorkspace.Parent != targetPage)
            {
                targetPage.Controls.Add(_frameWorkspace);
            }
            _frameWorkspace.SelectSubView(showClash);
        }
        finally
        {
            targetPage.ResumeLayout(true);
        }
    }
}

/// <summary>
/// Shared workspace backing Tab 2 (Structure -> Frame Connectivity) and Tab 3 (Structure <-> Frame Clash).
/// Runs a single unified FrameCheckEngine pass to populate both connectivity and clash views simultaneously.
/// </summary>
public sealed class FrameCheckWorkspaceControl : UserControl
{
    private readonly DrawingCollector _collector = new();
    private readonly FrameCheckEngine _engine = new();

    private List<XrefItemInfo> _xrefItems = new();
    private List<FrameConnectivityResult> _allConnectivityResults = new();
    private List<FrameConnectivityResult> _filteredConnectivityResults = new();
    private List<FrameClashResult> _allClashResults = new();
    private List<FrameClashResult> _filteredClashResults = new();
    private List<string> _lastWarnings = new();
    private int _totalFrameElementsScanned;
    private bool _isClashView;

    // Shared XREF selector & settings controls
    private readonly CheckedListBox _clbXrefs;
    private readonly Button _btnRefreshXrefs;
    private readonly Button _btnSelectAllXrefs;
    private readonly Button _btnClearAllXrefs;

    private readonly Button _btnScanBoth;
    private readonly Button _btnRecheckSelected;
    private readonly NumericUpDown _numConnectTol;
    private readonly NumericUpDown _numClashTol;

    private readonly CheckBox _chkAllowIndirect;
    private readonly CheckBox _chkPlantStructure;
    private readonly CheckBox _chkAdvanceSteel;
    private readonly CheckBox _chkGenericSolid;
    private readonly CheckBox _chkIgnoreHidden;
    private readonly CheckBox _chkShow3DMarker;

    private readonly TextBox _txtStructureLayerFilter;
    private readonly TextBox _txtFrameLayerFilter;

    // Sub-view host & panels
    private readonly Panel _contentHostPanel;
    private readonly Panel _connectivityViewPanel;
    private readonly Panel _clashViewPanel;

    // Tab 2 (Connectivity) controls
    private readonly Label _lblConnTotal;
    private readonly Label _lblConnDisconnected;
    private readonly Label _lblConnDirect;
    private readonly Label _lblConnIndirect;
    private readonly Label _lblConnWarning;
    private readonly Label _lblConnClashHint;
    private readonly LinkLabel _lnkConnWarnings;

    private readonly ComboBox _cboConnFilter;
    private readonly TextBox _txtConnSearch;
    private readonly Button _btnConnZoomSelect;
    private readonly Button _btnConnPrev;
    private readonly Button _btnConnNext;
    private readonly Button _btnConnExportCsv;
    private readonly DataGridView _connGrid;

    // Tab 3 (Clash) controls
    private readonly Label _lblClashTotal;
    private readonly Label _lblClashHard;
    private readonly Label _lblClashWarning;
    private readonly Label _lblClashStructures;
    private readonly Label _lblClashFrameScanned;
    private readonly LinkLabel _lnkClashWarnings;

    private readonly ComboBox _cboClashFilter;
    private readonly TextBox _txtClashSearch;
    private readonly Button _btnZoomClashZone;
    private readonly Button _btnZoomClashSteel;
    private readonly Button _btnClashPrev;
    private readonly Button _btnClashNext;
    private readonly Button _btnClearMarkers;
    private readonly Button _btnClashExportCsv;
    private readonly DataGridView _clashGrid;

    // Status bar
    private readonly Label _lblStatusBar;

    public FrameCheckWorkspaceControl()
    {
        Dock = DockStyle.Fill;
        Font = new Font("Segoe UI", 9F, FontStyle.Regular);
        BackColor = Color.FromArgb(248, 249, 250);

        // =====================================================================
        // 1. Shared Top Configuration Panel (XREF list + scan button + options)
        // =====================================================================
        var topPanel = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8, 6, 8, 6),
            BackColor = Color.White
        };

        var topLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 4
        };
        topLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        // Row 0: Frame XREF selector block
        var xrefPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.FromArgb(248, 249, 250),
            Padding = new Padding(6, 4, 6, 5),
            Margin = new Padding(0, 0, 0, 5)
        };
        xrefPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var xrefHeaderRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 0, 0, 3)
        };

        var lblXrefHeader = new Label
        {
            Text = "Khung Frame XREF (tích chọn file XREF làm Khung Frame):",
            AutoSize = true,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(33, 37, 41),
            Margin = new Padding(0, 4, 8, 0)
        };

        _btnRefreshXrefs = CreateSecondaryButton("Làm mới XREF", 96, 23);
        _btnRefreshXrefs.Click += (_, _) => RefreshXrefList(preserveSelection: true);

        _btnSelectAllXrefs = CreateSecondaryButton("Chọn tất", 68, 23);
        _btnSelectAllXrefs.Click += (_, _) => SetAllXrefsChecked(true);

        _btnClearAllXrefs = CreateSecondaryButton("Bỏ chọn", 66, 23);
        _btnClearAllXrefs.Click += (_, _) => SetAllXrefsChecked(false);

        xrefHeaderRow.Controls.AddRange(new Control[]
        {
            lblXrefHeader, _btnRefreshXrefs, _btnSelectAllXrefs, _btnClearAllXrefs
        });

        _clbXrefs = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            Height = 60,
            CheckOnClick = true,
            IntegralHeight = false,
            HorizontalScrollbar = true,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.White,
            Margin = new Padding(0)
        };

        xrefPanel.Controls.Add(xrefHeaderRow, 0, 0);
        xrefPanel.Controls.Add(_clbXrefs, 0, 1);

        // Row 1: Primary action buttons + tolerances
        var row1 = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 0, 0, 4)
        };

        _btnScanBoth = new Button
        {
            Text = "Quét Liên kết && Va chạm",
            Width = 172,
            Height = 28,
            BackColor = Color.FromArgb(0, 102, 204),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnScanBoth.FlatAppearance.BorderSize = 0;
        _btnScanBoth.Click += (_, _) => RunFullFrameScan();

        _btnRecheckSelected = CreateSecondaryButton("Kiểm tra lại", 92, 28);
        _btnRecheckSelected.Click += (_, _) => RecheckSelectedRows();

        var lblConnectTol = new Label { Text = "Connect Tol (mm):", AutoSize = true, Margin = new Padding(10, 6, 2, 0) };
        _numConnectTol = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 200,
            DecimalPlaces = 1,
            Increment = 1,
            Value = 5.0M,
            Width = 62,
            Margin = new Padding(0, 3, 8, 0)
        };

        var lblClashTol = new Label { Text = "Clash Tol (mm):", AutoSize = true, Margin = new Padding(4, 6, 2, 0) };
        _numClashTol = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 200,
            DecimalPlaces = 1,
            Increment = 0.5M,
            Value = 2.0M,
            Width = 62,
            Margin = new Padding(0, 3, 0, 0)
        };

        row1.Controls.AddRange(new Control[]
        {
            _btnScanBoth, _btnRecheckSelected,
            lblConnectTol, _numConnectTol,
            lblClashTol, _numClashTol
        });

        // Row 2: Checkboxes
        var row2 = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 0, 0, 4)
        };

        _chkAllowIndirect = new CheckBox { Text = "Liên kết gián tiếp qua cụm thép", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 10, 0) };
        _chkPlantStructure = new CheckBox { Text = "Plant 3D Structure", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 10, 0) };
        _chkAdvanceSteel = new CheckBox { Text = "Advance Steel", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 10, 0) };
        _chkGenericSolid = new CheckBox { Text = "3D Solid thường", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 10, 0) };
        _chkIgnoreHidden = new CheckBox { Text = "Bỏ qua Layer ẩn/đóng băng", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 10, 0) };
        _chkShow3DMarker = new CheckBox { Text = "Hiện Marker 3D va chạm", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 0, 0) };
        _chkShow3DMarker.CheckedChanged += (_, _) =>
        {
            if (!_chkShow3DMarker.Checked)
                ClearMarkersAndRefreshViewport(silent: true);
        };

        row2.Controls.AddRange(new Control[]
        {
            _chkAllowIndirect, _chkPlantStructure, _chkAdvanceSteel,
            _chkGenericSolid, _chkIgnoreHidden, _chkShow3DMarker
        });

        // Row 3: Layer filters
        var row3 = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 0, 0, 0)
        };

        var lblStructLayer = new Label { Text = "Lọc Layer Structure:", AutoSize = true, Margin = new Padding(0, 5, 4, 0) };
        _txtStructureLayerFilter = new TextBox
        {
            Width = 160,
            PlaceholderText = "VD: STR, AUX (trống = tất cả)"
        };

        var lblFrameLayer = new Label { Text = "Lọc Layer Frame:", AutoSize = true, Margin = new Padding(10, 5, 4, 0) };
        _txtFrameLayerFilter = new TextBox
        {
            Width = 160,
            PlaceholderText = "VD: FRAME, MAIN (trống = tất cả)"
        };

        row3.Controls.AddRange(new Control[]
        {
            lblStructLayer, _txtStructureLayerFilter,
            lblFrameLayer, _txtFrameLayerFilter
        });

        topLayout.Controls.Add(xrefPanel, 0, 0);
        topLayout.Controls.Add(row1, 0, 1);
        topLayout.Controls.Add(row2, 0, 2);
        topLayout.Controls.Add(row3, 0, 3);
        topPanel.Controls.Add(topLayout);

        // =====================================================================
        // 2. Sub-view Host Panel (Tab 2 Connectivity View & Tab 3 Clash View)
        // =====================================================================
        _contentHostPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(248, 249, 250)
        };

        // --- Tab 2: Connectivity View ---
        _connectivityViewPanel = new Panel { Dock = DockStyle.Fill };

        var connKpiPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.FromArgb(241, 243, 245),
            Padding = new Padding(8, 4, 8, 4)
        };

        _lblConnTotal = CreateKpiLabel("Tổng Structure: 0", Color.FromArgb(33, 37, 41));
        _lblConnDisconnected = CreateKpiLabel("Chưa liên kết: 0", Color.FromArgb(201, 42, 42));
        _lblConnDirect = CreateKpiLabel("Trực tiếp: 0", Color.FromArgb(43, 138, 62));
        _lblConnIndirect = CreateKpiLabel("Gián tiếp: 0", Color.FromArgb(25, 113, 194));
        _lblConnWarning = CreateKpiLabel("Cảnh báo: 0", Color.FromArgb(217, 119, 6));
        _lblConnClashHint = CreateKpiLabel("Va chạm (Tab 3): 0", Color.FromArgb(134, 46, 156));
        _lnkConnWarnings = new LinkLabel { Text = "", AutoSize = true, Visible = false, Margin = new Padding(0, 2, 0, 2) };
        _lnkConnWarnings.LinkClicked += (_, _) => ShowWarningsDialog();

        connKpiPanel.Controls.AddRange(new Control[]
        {
            _lblConnTotal, _lblConnDisconnected, _lblConnDirect, _lblConnIndirect,
            _lblConnWarning, _lblConnClashHint, _lnkConnWarnings
        });

        var connNavPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            Padding = new Padding(8, 5, 8, 5),
            BackColor = Color.FromArgb(248, 249, 250)
        };

        var lblConnFilter = new Label { Text = "Hiển thị:", AutoSize = true, Margin = new Padding(0, 6, 4, 0) };
        _cboConnFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 168,
            Margin = new Padding(0, 2, 8, 0)
        };
        _cboConnFilter.Items.AddRange(new object[]
        {
            "Chỉ chưa liên kết Frame",
            "Tất cả",
            "Chỉ Trực tiếp",
            "Chỉ Gián tiếp",
            "Chỉ Cảnh báo"
        });
        _cboConnFilter.SelectedIndex = 0;
        _cboConnFilter.SelectedIndexChanged += (_, _) => ApplyConnectivityFilter();

        _txtConnSearch = new TextBox
        {
            Width = 148,
            PlaceholderText = "Tìm Handle / Tên / XREF...",
            Margin = new Padding(0, 2, 8, 0)
        };
        _txtConnSearch.TextChanged += (_, _) => ApplyConnectivityFilter();

        _btnConnZoomSelect = new Button
        {
            Text = "Zoom && Select",
            Width = 104,
            Height = 25,
            BackColor = Color.FromArgb(43, 138, 62),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnConnZoomSelect.FlatAppearance.BorderSize = 0;
        _btnConnZoomSelect.Click += (_, _) => ZoomToSelectedConnectivityRow();

        _btnConnPrev = CreateSecondaryButton("◀ Trước", 68, 25);
        _btnConnPrev.Click += (_, _) => StepConnectivitySelection(-1);

        _btnConnNext = CreateSecondaryButton("Tiếp ▶", 68, 25);
        _btnConnNext.Click += (_, _) => StepConnectivitySelection(1);

        _btnConnExportCsv = CreateSecondaryButton("Xuất CSV", 76, 25);
        _btnConnExportCsv.Click += (_, _) => ExportConnectivityCsv();

        connNavPanel.Controls.AddRange(new Control[]
        {
            lblConnFilter, _cboConnFilter, _txtConnSearch,
            _btnConnZoomSelect, _btnConnPrev, _btnConnNext, _btnConnExportCsv
        });

        _connGrid = CreateStyledGrid();
        _connGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Trạng thái", DataPropertyName = nameof(FrameConnectivityResult.StatusDisplay), Width = 148 });
        _connGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Handle", DataPropertyName = nameof(FrameConnectivityResult.Handle), Width = 68 });
        _connGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Thanh Structure", DataPropertyName = nameof(FrameConnectivityResult.StructureName), Width = 128 });
        _connGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Layer", DataPropertyName = nameof(FrameConnectivityResult.Layer), Width = 104 });
        _connGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Số bậc (Hops)", DataPropertyName = nameof(FrameConnectivityResult.HopCountDisplay), Width = 104, DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleCenter } });
        _connGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Khung Frame liên kết", DataPropertyName = nameof(FrameConnectivityResult.ConnectedFrameInfo), Width = 148 });
        _connGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "File XREF", DataPropertyName = nameof(FrameConnectivityResult.XrefName), Width = 112 });
        _connGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Chuỗi liên kết", DataPropertyName = nameof(FrameConnectivityResult.ConnectionChain), Width = 175 });
        _connGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Ghi chú", DataPropertyName = nameof(FrameConnectivityResult.Note), Width = 200, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });

        _connGrid.CellFormatting += ConnGrid_CellFormatting;
        _connGrid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0)
                ZoomToSelectedConnectivityRow();
        };
        _connGrid.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                ZoomToSelectedConnectivityRow();
            }
        };

        _connectivityViewPanel.Controls.Add(_connGrid);
        _connectivityViewPanel.Controls.Add(connNavPanel);
        _connectivityViewPanel.Controls.Add(connKpiPanel);

        // --- Tab 3: Clash View ---
        _clashViewPanel = new Panel { Dock = DockStyle.Fill, Visible = false };

        var clashKpiPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.FromArgb(241, 243, 245),
            Padding = new Padding(8, 4, 8, 4)
        };

        _lblClashTotal = CreateKpiLabel("Tổng va chạm: 0", Color.FromArgb(201, 42, 42));
        _lblClashHard = CreateKpiLabel("Va chạm cứng (Hard Clash): 0", Color.FromArgb(166, 30, 77));
        _lblClashWarning = CreateKpiLabel("Cảnh báo hình học: 0", Color.FromArgb(217, 119, 6));
        _lblClashStructures = CreateKpiLabel("Thanh Structure bị clash: 0", Color.FromArgb(33, 37, 41));
        _lblClashFrameScanned = CreateKpiLabel("Phần tử Frame đã quét: 0", Color.FromArgb(73, 80, 87));
        _lnkClashWarnings = new LinkLabel { Text = "", AutoSize = true, Visible = false, Margin = new Padding(0, 2, 0, 2) };
        _lnkClashWarnings.LinkClicked += (_, _) => ShowWarningsDialog();

        clashKpiPanel.Controls.AddRange(new Control[]
        {
            _lblClashTotal, _lblClashHard, _lblClashWarning,
            _lblClashStructures, _lblClashFrameScanned, _lnkClashWarnings
        });

        var clashNavPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            Padding = new Padding(8, 5, 8, 5),
            BackColor = Color.FromArgb(248, 249, 250)
        };

        var lblClashFilter = new Label { Text = "Hiển thị:", AutoSize = true, Margin = new Padding(0, 6, 4, 0) };
        _cboClashFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 158,
            Margin = new Padding(0, 2, 8, 0)
        };
        _cboClashFilter.Items.AddRange(new object[]
        {
            "Tất cả va chạm",
            "Chỉ Va chạm (Hard Clash)",
            "Chỉ Cảnh báo hình học"
        });
        _cboClashFilter.SelectedIndex = 0;
        _cboClashFilter.SelectedIndexChanged += (_, _) => ApplyClashFilter();

        _txtClashSearch = new TextBox
        {
            Width = 140,
            PlaceholderText = "Tìm Handle / Frame / XREF...",
            Margin = new Padding(0, 2, 8, 0)
        };
        _txtClashSearch.TextChanged += (_, _) => ApplyClashFilter();

        _btnZoomClashZone = new Button
        {
            Text = "Zoom điểm va chạm",
            Width = 128,
            Height = 25,
            BackColor = Color.FromArgb(201, 42, 42),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnZoomClashZone.FlatAppearance.BorderSize = 0;
        _btnZoomClashZone.Click += (_, _) => ZoomToSelectedClashZone();

        _btnZoomClashSteel = new Button
        {
            Text = "Zoom thanh thép",
            Width = 108,
            Height = 25,
            BackColor = Color.FromArgb(43, 138, 62),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnZoomClashSteel.FlatAppearance.BorderSize = 0;
        _btnZoomClashSteel.Click += (_, _) => ZoomToSelectedClashSteel();

        _btnClashPrev = CreateSecondaryButton("◀ Trước", 66, 25);
        _btnClashPrev.Click += (_, _) => StepClashSelection(-1);

        _btnClashNext = CreateSecondaryButton("Tiếp ▶", 66, 25);
        _btnClashNext.Click += (_, _) => StepClashSelection(1);

        _btnClearMarkers = CreateSecondaryButton("Xóa Marker", 82, 25);
        _btnClearMarkers.Click += (_, _) => ClearMarkersAndRefreshViewport(silent: false);

        _btnClashExportCsv = CreateSecondaryButton("Xuất CSV", 74, 25);
        _btnClashExportCsv.Click += (_, _) => ExportClashCsv();

        clashNavPanel.Controls.AddRange(new Control[]
        {
            lblClashFilter, _cboClashFilter, _txtClashSearch,
            _btnZoomClashZone, _btnZoomClashSteel, _btnClashPrev, _btnClashNext,
            _btnClearMarkers, _btnClashExportCsv
        });

        _clashGrid = CreateStyledGrid();
        _clashGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Mức độ", DataPropertyName = nameof(FrameClashResult.SeverityDisplay), Width = 120 });
        _clashGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Handle", DataPropertyName = nameof(FrameClashResult.Handle), Width = 68 });
        _clashGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Thanh Structure", DataPropertyName = nameof(FrameClashResult.StructureName), Width = 124 });
        _clashGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Layer", DataPropertyName = nameof(FrameClashResult.Layer), Width = 100 });
        _clashGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Độ sâu xuyên (mm)", DataPropertyName = nameof(FrameClashResult.PenetrationDepthDisplay), Width = 112, DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight } });
        _clashGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Thể tích (cm³)", DataPropertyName = nameof(FrameClashResult.ClashVolumeDisplay), Width = 92, DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight } });
        _clashGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Phần tử Frame (Block/Solid)", DataPropertyName = nameof(FrameClashResult.FrameElementName), Width = 158 });
        _clashGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "File XREF", DataPropertyName = nameof(FrameClashResult.FrameXrefName), Width = 108 });
        _clashGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Layer Frame", DataPropertyName = nameof(FrameClashResult.FrameLayer), Width = 102 });
        _clashGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Ghi chú", DataPropertyName = nameof(FrameClashResult.Note), Width = 200, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });

        _clashGrid.CellFormatting += ClashGrid_CellFormatting;
        _clashGrid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0)
                ZoomToSelectedClashZone();
        };
        _clashGrid.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                ZoomToSelectedClashZone();
            }
        };

        _clashViewPanel.Controls.Add(_clashGrid);
        _clashViewPanel.Controls.Add(clashNavPanel);
        _clashViewPanel.Controls.Add(clashKpiPanel);

        _contentHostPanel.Controls.Add(_connectivityViewPanel);
        _contentHostPanel.Controls.Add(_clashViewPanel);

        // =====================================================================
        // 3. Bottom Status Bar
        // =====================================================================
        _lblStatusBar = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 24,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 8, 0),
            BackColor = Color.FromArgb(233, 236, 239),
            ForeColor = Color.FromArgb(52, 58, 64),
            Text = "Sẵn sàng. Chọn file XREF Khung Frame rồi bấm 'Quét Liên kết & Va chạm'."
        };

        // Dock order: Fill first, then Top & Bottom panels
        Controls.Add(_contentHostPanel);
        Controls.Add(topPanel);
        Controls.Add(_lblStatusBar);
    }

    public void SelectSubView(bool showClash)
    {
        _isClashView = showClash;
        _connectivityViewPanel.Visible = !showClash;
        _clashViewPanel.Visible = showClash;
    }

    public void RefreshXrefList(bool preserveSelection = true)
    {
        Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null)
        {
            _xrefItems.Clear();
            _clbXrefs.Items.Clear();
            SetStatus("Không có bản vẽ nào đang mở.");
            return;
        }

        var previouslyChecked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (preserveSelection)
        {
            for (int i = 0; i < _clbXrefs.Items.Count && i < _xrefItems.Count; i++)
            {
                if (_clbXrefs.GetItemChecked(i))
                    previouslyChecked.Add(_xrefItems[i].Name);
            }
        }

        try
        {
            List<XrefItemInfo> freshItems;
            using (doc.LockDocument())
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                freshItems = _collector.ListAttachedXrefs(doc.Database, tr);
                tr.Commit();
            }

            _xrefItems = freshItems;
            _clbXrefs.BeginUpdate();
            try
            {
                _clbXrefs.Items.Clear();
                for (int i = 0; i < _xrefItems.Count; i++)
                {
                    XrefItemInfo item = _xrefItems[i];
                    bool shouldCheck = preserveSelection && previouslyChecked.Contains(item.Name);
                    _clbXrefs.Items.Add(item.DisplayLabel, shouldCheck);
                }
            }
            finally
            {
                _clbXrefs.EndUpdate();
            }

            if (_xrefItems.Count == 0)
            {
                SetStatus("Không tìm thấy file XREF nào được gắn trong bản vẽ hiện tại.");
            }
            else
            {
                int resolved = _xrefItems.Count(x => x.IsResolved && !x.IsUnloaded);
                SetStatus($"Đã tải {_xrefItems.Count} XREF ({resolved} đã Resolve). Tích chọn file XREF Khung Frame để quét.");
            }
        }
        catch (Exception ex)
        {
            SetStatus($"Lỗi đọc danh sách XREF: {ex.Message}");
        }
    }

    public void OnActiveDocumentChanged()
    {
        ClearMarkersSafe();
        _allConnectivityResults.Clear();
        _filteredConnectivityResults.Clear();
        _allClashResults.Clear();
        _filteredClashResults.Clear();
        _lastWarnings.Clear();
        _totalFrameElementsScanned = 0;

        _connGrid.DataSource = null;
        _clashGrid.DataSource = null;

        UpdateSummaryCounters();
        RefreshXrefList(preserveSelection: false);
    }

    private void RunFullFrameScan()
    {
        Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null)
        {
            SetStatus("Không có bản vẽ nào đang mở.");
            return;
        }

        if (_xrefItems.Count == 0)
        {
            RefreshXrefList(preserveSelection: false);
            if (_xrefItems.Count == 0)
            {
                MessageBox.Show(
                    this,
                    "Bản vẽ hiện tại chưa gắn file XREF nào.\nHãy gắn file XREF Khung Frame vào ModelSpace rồi bấm 'Làm mới XREF'.",
                    "Kiểm tra Khung Frame XREF",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }
        }

        FrameCheckOptions options = ReadOptionsFromUi();
        if (options.SelectedFrameXrefNames.Count == 0)
        {
            SetStatus("Chưa chọn file XREF Khung Frame nào.");
            MessageBox.Show(
                this,
                "Hãy tích chọn ít nhất một file XREF Khung Frame trong danh sách phía trên trước khi quét.",
                "Kiểm tra Khung Frame XREF",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        ClearMarkersSafe();
        SetBusy(true, "Đang quét Structure phụ trợ và Khung Frame XREF...");

        try
        {
            FrameScanSummary summary;
            using (doc.LockDocument())
            {
                var progress = new Progress<ScanProgress>(p =>
                {
                    SetStatus(p.Message);
                    System.Windows.Forms.Application.DoEvents();
                });

                summary = _engine.RunFrameCheck(doc.Database, options, progress);
            }

            _allConnectivityResults = summary.ConnectivityResults;
            _allClashResults = summary.ClashResults;
            _lastWarnings = summary.Warnings;
            _totalFrameElementsScanned = summary.TotalFrameElementsScanned;

            UpdateSummaryCounters();
            ApplyConnectivityFilter();
            ApplyClashFilter();

            string unitText = UnitConversionService.GetUnitLabel(summary.DetectedUnit);
            SetStatus(
                $"Hoàn tất trong {summary.Elapsed.TotalSeconds:F2}s — {summary.TotalStructures} structure, {summary.TotalFrameElementsScanned} phần tử Frame ({options.SelectedFrameXrefNames.Count} XREF), {summary.DisconnectedCount} chưa liên kết, {summary.TotalClashes} va chạm (đơn vị: {unitText}).");
        }
        catch (Exception ex)
        {
            SetStatus($"Lỗi khi quét Khung Frame: {ex.Message}");
            MessageBox.Show(
                this,
                $"Không thể hoàn tất kiểm tra Structure ↔ Frame:\n{ex.Message}",
                "Plant 3D Support & Frame Checker",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void RecheckSelectedRows()
    {
        Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null)
        {
            SetStatus("Không có bản vẽ nào đang mở.");
            return;
        }

        List<ObjectId> selectedIds = _isClashView
            ? GetSelectedClashStructureIds()
            : GetSelectedConnectivityStructureIds();

        if (selectedIds.Count == 0)
        {
            SetStatus("Hãy chọn ít nhất một dòng trong bảng để kiểm tra lại.");
            return;
        }

        FrameCheckOptions options = ReadOptionsFromUi();
        if (options.SelectedFrameXrefNames.Count == 0)
        {
            SetStatus("Hãy tích chọn ít nhất một file XREF Khung Frame trước khi kiểm tra lại.");
            return;
        }

        ClearMarkersSafe();
        SetBusy(true, $"Đang kiểm tra lại {selectedIds.Count} thanh Structure đã chọn...");

        try
        {
            FrameScanSummary fresh;
            List<string> warnings;
            using (doc.LockDocument())
            {
                fresh = _engine.RecheckStructures(doc.Database, selectedIds, options, out warnings);
            }

            var recheckedIdSet = new HashSet<ObjectId>(selectedIds);
            var freshConnMap = fresh.ConnectivityResults.ToDictionary(r => r.StructureObjectId);

            // Merge connectivity results
            for (int i = _allConnectivityResults.Count - 1; i >= 0; i--)
            {
                ObjectId id = _allConnectivityResults[i].StructureObjectId;
                if (freshConnMap.TryGetValue(id, out FrameConnectivityResult? updated))
                {
                    _allConnectivityResults[i] = updated;
                    freshConnMap.Remove(id);
                }
                else if (recheckedIdSet.Contains(id))
                {
                    // Structure was erased or excluded
                    _allConnectivityResults.RemoveAt(i);
                }
            }
            foreach (FrameConnectivityResult added in freshConnMap.Values)
            {
                _allConnectivityResults.Add(added);
            }

            // Merge clash results: remove stale clashes for rechecked structures, then add fresh clashes
            _allClashResults.RemoveAll(c => recheckedIdSet.Contains(c.StructureObjectId));
            _allClashResults.AddRange(fresh.ClashResults);

            if (fresh.TotalFrameElementsScanned > 0)
                _totalFrameElementsScanned = fresh.TotalFrameElementsScanned;
            if (warnings.Count > 0)
                _lastWarnings = warnings;

            UpdateSummaryCounters();
            ApplyConnectivityFilter();
            ApplyClashFilter();

            int connectedNow = fresh.ConnectivityResults.Count(r =>
                r.Status == FrameConnectivityStatus.DirectToFrame ||
                r.Status == FrameConnectivityStatus.IndirectViaSteel);
            SetStatus(
                $"Đã kiểm tra lại {selectedIds.Count} thanh Structure: {connectedNow} đã liên kết Frame, {fresh.ClashResults.Count} vị trí va chạm.");
        }
        catch (Exception ex)
        {
            SetStatus($"Lỗi khi kiểm tra lại: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ZoomToSelectedConnectivityRow()
    {
        Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null)
        {
            SetStatus("Không có bản vẽ nào đang mở.");
            return;
        }

        FrameConnectivityResult? item = GetCurrentConnectivityResult();
        if (item == null)
        {
            SetStatus("Hãy chọn một dòng Structure trong danh sách Liên kết.");
            return;
        }

        bool ok = ViewNavigationService.ZoomAndSelectEntity(doc, item.StructureObjectId, out string msg);
        SetStatus(ok ? $"{msg} [Handle: {item.Handle} | {item.StructureName}]" : msg);
    }

    private void ZoomToSelectedClashZone()
    {
        Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null)
        {
            SetStatus("Không có bản vẽ nào đang mở.");
            return;
        }

        FrameClashResult? item = GetCurrentClashResult();
        if (item == null)
        {
            SetStatus("Hãy chọn một dòng Va chạm trong danh sách.");
            return;
        }

        bool ok = ViewNavigationService.ZoomToClashZone(
            doc,
            item.StructureObjectId,
            item.ClashBoxWcs,
            _chkShow3DMarker.Checked,
            out string msg);

        SetStatus(ok
            ? $"{msg} [Handle: {item.Handle} ↔ {item.FrameElementName} | Xuyên {item.PenetrationDepthMm:F1} mm]"
            : msg);
    }

    private void ZoomToSelectedClashSteel()
    {
        Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null)
        {
            SetStatus("Không có bản vẽ nào đang mở.");
            return;
        }

        FrameClashResult? item = GetCurrentClashResult();
        if (item == null)
        {
            SetStatus("Hãy chọn một dòng Va chạm trong danh sách.");
            return;
        }

        bool ok = ViewNavigationService.ZoomAndSelectEntity(doc, item.StructureObjectId, out string msg);
        SetStatus(ok ? $"{msg} [Handle: {item.Handle} | {item.StructureName}]" : msg);
    }

    private void StepConnectivitySelection(int delta)
    {
        if (!StepGridRow(_connGrid, delta))
            return;
        ZoomToSelectedConnectivityRow();
    }

    private void StepClashSelection(int delta)
    {
        if (!StepGridRow(_clashGrid, delta))
            return;
        ZoomToSelectedClashZone();
    }

    private static bool StepGridRow(DataGridView grid, int delta)
    {
        if (grid.Rows.Count == 0)
            return false;

        int currentIdx = grid.CurrentRow?.Index ?? -1;
        int nextIdx = currentIdx < 0
            ? (delta > 0 ? 0 : grid.Rows.Count - 1)
            : (currentIdx + delta + grid.Rows.Count) % grid.Rows.Count;

        grid.ClearSelection();
        grid.Rows[nextIdx].Selected = true;
        grid.CurrentCell = grid.Rows[nextIdx].Cells[0];
        grid.FirstDisplayedScrollingRowIndex = Math.Max(0, nextIdx - 2);
        return true;
    }

    private void ClearMarkersAndRefreshViewport(bool silent)
    {
        try
        {
            Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc != null)
            {
                using (doc.LockDocument())
                {
                    ClashMarkerService.ClearMarkers();
                    doc.Editor.UpdateScreen();
                }
            }
            else
            {
                ClashMarkerService.ClearMarkers();
            }

            if (!silent)
                SetStatus("Đã xóa toàn bộ 3D Marker va chạm trên viewport.");
        }
        catch (Exception ex)
        {
            if (!silent)
                SetStatus($"Lỗi xóa Marker 3D: {ex.Message}");
        }
    }

    private static void ClearMarkersSafe()
    {
        try
        {
            ClashMarkerService.ClearMarkers();
        }
        catch
        {
            // Non-fatal during shutdown or document switch
        }
    }

    private void ExportConnectivityCsv()
    {
        List<FrameConnectivityResult> source = _filteredConnectivityResults.Count > 0
            ? _filteredConnectivityResults
            : _allConnectivityResults;

        if (source.Count == 0)
        {
            MessageBox.Show(this, "Chưa có dữ liệu kết quả Liên kết để xuất CSV.", "Xuất CSV", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Title = "Xuất báo cáo Liên kết Structure → Frame",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"FrameConnectivityReport_{DateTime.Now:yyyyMMdd_HHmm}.csv"
        };

        if (sfd.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            string[] headers =
            {
                "TrangThai", "Handle", "ThanhStructure", "Layer",
                "SoBac_Hops", "KhungFrameLienKet", "FileXREF",
                "ChuoiLienKet", "GhiChu"
            };

            IEnumerable<string?[]> rows = source.Select(r => new string?[]
            {
                r.StatusDisplay,
                r.Handle,
                r.StructureName,
                r.Layer,
                r.HopCountDisplay,
                r.ConnectedFrameInfo,
                r.XrefName,
                r.ConnectionChain,
                r.Note
            });

            CsvFormatter.WriteUtf8BomCsv(sfd.FileName, headers, rows);
            SetStatus($"Đã xuất {source.Count} dòng báo cáo Liên kết ra: {sfd.FileName}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Lỗi xuất file CSV:\n{ex.Message}", "Xuất CSV", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ExportClashCsv()
    {
        List<FrameClashResult> source = _filteredClashResults.Count > 0
            ? _filteredClashResults
            : _allClashResults;

        if (source.Count == 0)
        {
            MessageBox.Show(this, "Chưa có dữ liệu kết quả Va chạm để xuất CSV.", "Xuất CSV", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Title = "Xuất báo cáo Va chạm Structure ↔ Frame",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"FrameClashReport_{DateTime.Now:yyyyMMdd_HHmm}.csv"
        };

        if (sfd.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            string[] headers =
            {
                "MucDo", "Handle", "ThanhStructure", "Layer",
                "DoSauXuyen_mm", "TheTich_cm3",
                "PhanTuFrame", "FileXREF", "LayerFrame",
                "TamVaCham_X", "TamVaCham_Y", "TamVaCham_Z", "GhiChu"
            };

            IEnumerable<string?[]> rows = source.Select(r => new string?[]
            {
                r.SeverityDisplay,
                r.Handle,
                r.StructureName,
                r.Layer,
                r.PenetrationDepthMm.ToString("F2"),
                r.ClashVolumeCm3.ToString("F3"),
                r.FrameElementName,
                r.FrameXrefName,
                r.FrameLayer,
                r.ClashCenterWcs.X.ToString("F2"),
                r.ClashCenterWcs.Y.ToString("F2"),
                r.ClashCenterWcs.Z.ToString("F2"),
                r.Note
            });

            CsvFormatter.WriteUtf8BomCsv(sfd.FileName, headers, rows);
            SetStatus($"Đã xuất {source.Count} dòng báo cáo Va chạm ra: {sfd.FileName}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Lỗi xuất file CSV:\n{ex.Message}", "Xuất CSV", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ApplyConnectivityFilter()
    {
        IEnumerable<FrameConnectivityResult> query = _allConnectivityResults;

        query = _cboConnFilter.SelectedIndex switch
        {
            0 => query.Where(r => r.Status == FrameConnectivityStatus.Disconnected),
            2 => query.Where(r => r.Status == FrameConnectivityStatus.DirectToFrame),
            3 => query.Where(r => r.Status == FrameConnectivityStatus.IndirectViaSteel),
            4 => query.Where(r => r.Status == FrameConnectivityStatus.WarningFallback),
            _ => query
        };

        string search = _txtConnSearch.Text.Trim();
        if (search.Length > 0)
        {
            query = query.Where(r =>
                r.Handle.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.StructureName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.Layer.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.ConnectedFrameInfo.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.XrefName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.ConnectionChain.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.Note.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        _filteredConnectivityResults = query.ToList();
        _connGrid.DataSource = null;
        _connGrid.DataSource = _filteredConnectivityResults;
    }

    private void ApplyClashFilter()
    {
        IEnumerable<FrameClashResult> query = _allClashResults;

        query = _cboClashFilter.SelectedIndex switch
        {
            1 => query.Where(r => r.Severity == FrameClashSeverity.HardClash),
            2 => query.Where(r => r.Severity == FrameClashSeverity.WarningFallback),
            _ => query
        };

        string search = _txtClashSearch.Text.Trim();
        if (search.Length > 0)
        {
            query = query.Where(r =>
                r.Handle.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.StructureName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.Layer.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.FrameElementName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.FrameXrefName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.FrameLayer.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.Note.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        _filteredClashResults = query.ToList();
        _clashGrid.DataSource = null;
        _clashGrid.DataSource = _filteredClashResults;
    }

    private void UpdateSummaryCounters()
    {
        // Tab 2 Connectivity KPIs
        int totalStruct = _allConnectivityResults.Count;
        int disconnected = _allConnectivityResults.Count(r => r.Status == FrameConnectivityStatus.Disconnected);
        int direct = _allConnectivityResults.Count(r => r.Status == FrameConnectivityStatus.DirectToFrame);
        int indirect = _allConnectivityResults.Count(r => r.Status == FrameConnectivityStatus.IndirectViaSteel);
        int connWarn = _allConnectivityResults.Count(r => r.Status == FrameConnectivityStatus.WarningFallback);

        _lblConnTotal.Text = $"Tổng Structure: {totalStruct}";
        _lblConnDisconnected.Text = $"Chưa liên kết: {disconnected}";
        _lblConnDirect.Text = $"Trực tiếp: {direct}";
        _lblConnIndirect.Text = $"Gián tiếp: {indirect}";
        _lblConnWarning.Text = $"Cảnh báo: {connWarn}";
        _lblConnClashHint.Text = $"Va chạm (Tab 3): {_allClashResults.Count}";

        // Tab 3 Clash KPIs
        int totalClash = _allClashResults.Count;
        int hardClash = _allClashResults.Count(r => r.Severity == FrameClashSeverity.HardClash);
        int clashWarn = _allClashResults.Count(r => r.Severity == FrameClashSeverity.WarningFallback);
        int clashingStructures = _allClashResults.Select(r => r.StructureObjectId).Distinct().Count();

        _lblClashTotal.Text = $"Tổng va chạm: {totalClash}";
        _lblClashHard.Text = $"Va chạm cứng (Hard Clash): {hardClash}";
        _lblClashWarning.Text = $"Cảnh báo hình học: {clashWarn}";
        _lblClashStructures.Text = $"Thanh Structure bị clash: {clashingStructures}";
        _lblClashFrameScanned.Text = $"Phần tử Frame đã quét: {_totalFrameElementsScanned}";

        bool hasWarnings = _lastWarnings.Count > 0;
        string warningText = hasWarnings ? $"⚠ {_lastWarnings.Count} cảnh báo quét (xem)" : string.Empty;
        _lnkConnWarnings.Text = warningText;
        _lnkConnWarnings.Visible = hasWarnings;
        _lnkClashWarnings.Text = warningText;
        _lnkClashWarnings.Visible = hasWarnings;
    }

    private void ShowWarningsDialog()
    {
        if (_lastWarnings.Count == 0) return;
        string body = string.Join("\n\n• ", _lastWarnings);
        MessageBox.Show(this, "• " + body, "Cảnh báo khi quét Khung Frame XREF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void ConnGrid_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _filteredConnectivityResults.Count)
            return;

        FrameConnectivityResult item = _filteredConnectivityResults[e.RowIndex];
        DataGridViewRow row = _connGrid.Rows[e.RowIndex];

        switch (item.Status)
        {
            case FrameConnectivityStatus.Disconnected:
                row.DefaultCellStyle.BackColor = Color.FromArgb(255, 236, 236);
                row.DefaultCellStyle.ForeColor = Color.FromArgb(138, 22, 22);
                break;
            case FrameConnectivityStatus.DirectToFrame:
                row.DefaultCellStyle.BackColor = Color.FromArgb(235, 251, 238);
                row.DefaultCellStyle.ForeColor = Color.FromArgb(22, 101, 52);
                break;
            case FrameConnectivityStatus.IndirectViaSteel:
                row.DefaultCellStyle.BackColor = Color.FromArgb(231, 245, 255);
                row.DefaultCellStyle.ForeColor = Color.FromArgb(24, 100, 171);
                break;
            case FrameConnectivityStatus.WarningFallback:
                row.DefaultCellStyle.BackColor = Color.FromArgb(255, 248, 225);
                row.DefaultCellStyle.ForeColor = Color.FromArgb(146, 64, 14);
                break;
        }
    }

    private void ClashGrid_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _filteredClashResults.Count)
            return;

        FrameClashResult item = _filteredClashResults[e.RowIndex];
        DataGridViewRow row = _clashGrid.Rows[e.RowIndex];

        switch (item.Severity)
        {
            case FrameClashSeverity.HardClash:
                row.DefaultCellStyle.BackColor = Color.FromArgb(255, 236, 236);
                row.DefaultCellStyle.ForeColor = Color.FromArgb(138, 22, 22);
                break;
            case FrameClashSeverity.WarningFallback:
                row.DefaultCellStyle.BackColor = Color.FromArgb(255, 248, 225);
                row.DefaultCellStyle.ForeColor = Color.FromArgb(146, 64, 14);
                break;
        }
    }

    private FrameCheckOptions ReadOptionsFromUi()
    {
        var options = new FrameCheckOptions
        {
            ConnectToleranceMm = (double)_numConnectTol.Value,
            ClashToleranceMm = (double)_numClashTol.Value,
            AllowIndirectChainConnection = _chkAllowIndirect.Checked,
            IncludePlant3DStructure = _chkPlantStructure.Checked,
            IncludeAdvanceSteel = _chkAdvanceSteel.Checked,
            IncludeGenericSolid3d = _chkGenericSolid.Checked,
            IgnoreHiddenOrFrozenLayers = _chkIgnoreHidden.Checked,
            StructureLayerFilter = _txtStructureLayerFilter.Text.Trim(),
            FrameLayerFilter = _txtFrameLayerFilter.Text.Trim()
        };

        for (int i = 0; i < _clbXrefs.Items.Count && i < _xrefItems.Count; i++)
        {
            if (_clbXrefs.GetItemChecked(i))
            {
                options.SelectedFrameXrefNames.Add(_xrefItems[i].Name);
            }
        }

        return options;
    }

    private void SetAllXrefsChecked(bool isChecked)
    {
        _clbXrefs.BeginUpdate();
        try
        {
            for (int i = 0; i < _clbXrefs.Items.Count; i++)
            {
                _clbXrefs.SetItemChecked(i, isChecked);
            }
        }
        finally
        {
            _clbXrefs.EndUpdate();
        }
    }

    private FrameConnectivityResult? GetCurrentConnectivityResult()
    {
        if (_connGrid.CurrentRow != null &&
            _connGrid.CurrentRow.Index >= 0 &&
            _connGrid.CurrentRow.Index < _filteredConnectivityResults.Count)
        {
            return _filteredConnectivityResults[_connGrid.CurrentRow.Index];
        }
        if (_connGrid.SelectedRows.Count > 0 &&
            _connGrid.SelectedRows[0].Index >= 0 &&
            _connGrid.SelectedRows[0].Index < _filteredConnectivityResults.Count)
        {
            return _filteredConnectivityResults[_connGrid.SelectedRows[0].Index];
        }
        return null;
    }

    private FrameClashResult? GetCurrentClashResult()
    {
        if (_clashGrid.CurrentRow != null &&
            _clashGrid.CurrentRow.Index >= 0 &&
            _clashGrid.CurrentRow.Index < _filteredClashResults.Count)
        {
            return _filteredClashResults[_clashGrid.CurrentRow.Index];
        }
        if (_clashGrid.SelectedRows.Count > 0 &&
            _clashGrid.SelectedRows[0].Index >= 0 &&
            _clashGrid.SelectedRows[0].Index < _filteredClashResults.Count)
        {
            return _filteredClashResults[_clashGrid.SelectedRows[0].Index];
        }
        return null;
    }

    private List<ObjectId> GetSelectedConnectivityStructureIds()
    {
        var ids = new List<ObjectId>();
        var seen = new HashSet<ObjectId>();

        foreach (DataGridViewRow row in _connGrid.SelectedRows)
        {
            if (row.Index >= 0 && row.Index < _filteredConnectivityResults.Count)
            {
                ObjectId id = _filteredConnectivityResults[row.Index].StructureObjectId;
                if (seen.Add(id))
                    ids.Add(id);
            }
        }

        if (ids.Count == 0)
        {
            FrameConnectivityResult? current = GetCurrentConnectivityResult();
            if (current != null && seen.Add(current.StructureObjectId))
                ids.Add(current.StructureObjectId);
        }

        return ids;
    }

    private List<ObjectId> GetSelectedClashStructureIds()
    {
        var ids = new List<ObjectId>();
        var seen = new HashSet<ObjectId>();

        foreach (DataGridViewRow row in _clashGrid.SelectedRows)
        {
            if (row.Index >= 0 && row.Index < _filteredClashResults.Count)
            {
                ObjectId id = _filteredClashResults[row.Index].StructureObjectId;
                if (seen.Add(id))
                    ids.Add(id);
            }
        }

        if (ids.Count == 0)
        {
            FrameClashResult? current = GetCurrentClashResult();
            if (current != null && seen.Add(current.StructureObjectId))
                ids.Add(current.StructureObjectId);
        }

        return ids;
    }

    private void SetBusy(bool busy, string? status = null)
    {
        _btnScanBoth.Enabled = !busy;
        _btnRecheckSelected.Enabled = !busy;
        _btnRefreshXrefs.Enabled = !busy;
        _btnSelectAllXrefs.Enabled = !busy;
        _btnClearAllXrefs.Enabled = !busy;
        _btnConnZoomSelect.Enabled = !busy;
        _btnZoomClashZone.Enabled = !busy;
        _btnZoomClashSteel.Enabled = !busy;
        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;

        if (!string.IsNullOrEmpty(status))
            SetStatus(status);
    }

    private void SetStatus(string text)
    {
        _lblStatusBar.Text = text;
    }

    private static Button CreateSecondaryButton(string text, int width, int height)
    {
        var btn = new Button
        {
            Text = text,
            Width = width,
            Height = height,
            BackColor = Color.FromArgb(233, 236, 239),
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderColor = Color.FromArgb(206, 212, 218);
        return btn;
    }

    private static Label CreateKpiLabel(string text, Color foreColor)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            ForeColor = foreColor,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Margin = new Padding(0, 2, 12, 2)
        };
    }

    private static DataGridView CreateStyledGrid()
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = true,
            RowHeadersVisible = false,
            AutoGenerateColumns = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None
        };
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(33, 37, 41);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
        grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
        grid.ColumnHeadersHeight = 28;
        return grid;
    }
}
