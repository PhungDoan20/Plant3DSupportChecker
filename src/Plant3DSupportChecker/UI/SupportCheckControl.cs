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

public sealed class SupportCheckControl : UserControl
{
    private readonly SupportCheckEngine _engine = new();
    private List<SupportCheckResult> _allResults = new();
    private List<SupportCheckResult> _filteredResults = new();
    private List<string> _lastWarnings = new();

    // Controls
    private readonly Button _btnScanAll;
    private readonly Button _btnRecheckSelected;
    private readonly NumericUpDown _numGapTol;
    private readonly NumericUpDown _numEmbedTol;
    private readonly NumericUpDown _numSearchRange;
    private readonly CheckBox _chkIncludeXrefs;
    private readonly CheckBox _chkPlantStructure;
    private readonly CheckBox _chkAdvanceSteel;
    private readonly CheckBox _chkGenericSolid;
    private readonly CheckBox _chkIgnoreHidden;
    private readonly TextBox _txtLayerFilter;
    private readonly TextBox _txtExcludeSupport;

    private readonly Label _lblTotal;
    private readonly Label _lblMissing;
    private readonly Label _lblOk;
    private readonly Label _lblWarning;
    private readonly LinkLabel _lnkWarnings;

    private readonly ComboBox _cboStatusFilter;
    private readonly TextBox _txtSearch;
    private readonly Button _btnZoomSelect;
    private readonly Button _btnPrev;
    private readonly Button _btnNext;
    private readonly Button _btnExportCsv;

    private readonly DataGridView _grid;
    private readonly Label _lblStatusBar;

    public SupportCheckControl()
    {
        Dock = DockStyle.Fill;
        Font = new Font("Segoe UI", 9F, FontStyle.Regular);
        BackColor = Color.FromArgb(248, 249, 250);

        // 1. Top settings container
        var topPanel = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(8, 8, 8, 6),
            BackColor = Color.White
        };

        var topLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 4
        };

        // Row 1: Primary action buttons + tolerances
        var row1 = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 0, 0, 4)
        };

        _btnScanAll = new Button
        {
            Text = "Quét toàn bộ",
            Width = 112,
            Height = 28,
            BackColor = Color.FromArgb(0, 102, 204),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnScanAll.FlatAppearance.BorderSize = 0;
        _btnScanAll.Click += (_, _) => RunFullScan();

        _btnRecheckSelected = new Button
        {
            Text = "Kiểm tra lại",
            Width = 96,
            Height = 28,
            BackColor = Color.FromArgb(233, 236, 239),
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand
        };
        _btnRecheckSelected.FlatAppearance.BorderColor = Color.FromArgb(206, 212, 218);
        _btnRecheckSelected.Click += (_, _) => RecheckSelectedRows();

        var lblGap = new Label { Text = "Gap Tol (mm):", AutoSize = true, Margin = new Padding(10, 6, 2, 0) };
        _numGapTol = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 500,
            DecimalPlaces = 1,
            Increment = 1,
            Value = 10,
            Width = 62,
            Margin = new Padding(0, 3, 6, 0)
        };

        var lblEmbed = new Label { Text = "Embed Tol (mm):", AutoSize = true, Margin = new Padding(4, 6, 2, 0) };
        _numEmbedTol = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 500,
            DecimalPlaces = 1,
            Increment = 5,
            Value = 25,
            Width = 62,
            Margin = new Padding(0, 3, 6, 0)
        };

        var lblSearchDepth = new Label { Text = "Dò dưới (mm):", AutoSize = true, Margin = new Padding(4, 6, 2, 0) };
        _numSearchRange = new NumericUpDown
        {
            Minimum = 50,
            Maximum = 5000,
            DecimalPlaces = 0,
            Increment = 100,
            Value = 1000,
            Width = 68,
            Margin = new Padding(0, 3, 0, 0)
        };

        row1.Controls.AddRange(new Control[]
        {
            _btnScanAll, _btnRecheckSelected,
            lblGap, _numGapTol,
            lblEmbed, _numEmbedTol,
            lblSearchDepth, _numSearchRange
        });

        // Row 2: Structure source checkboxes
        var row2 = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 0, 0, 4)
        };

        _chkIncludeXrefs = new CheckBox { Text = "Quét cả XREF", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 10, 0) };
        _chkPlantStructure = new CheckBox { Text = "Plant 3D Structure", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 10, 0) };
        _chkAdvanceSteel = new CheckBox { Text = "Advance Steel", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 10, 0) };
        _chkGenericSolid = new CheckBox { Text = "3D Solid thường", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 10, 0) };
        _chkIgnoreHidden = new CheckBox { Text = "Bỏ qua Layer ẩn/đóng băng", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 0, 0) };

        row2.Controls.AddRange(new Control[]
        {
            _chkIncludeXrefs, _chkPlantStructure, _chkAdvanceSteel, _chkGenericSolid, _chkIgnoreHidden
        });

        // Row 3: Optional layer / exclusion filters
        var row3 = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 0, 0, 4)
        };

        var lblLayerFilter = new Label { Text = "Lọc Layer thép:", AutoSize = true, Margin = new Padding(0, 5, 4, 0) };
        _txtLayerFilter = new TextBox
        {
            Width = 150,
            PlaceholderText = "VD: STR, STEEL (trống = tất cả)"
        };

        var lblExclude = new Label { Text = "Loại trừ Support:", AutoSize = true, Margin = new Padding(10, 5, 4, 0) };
        _txtExcludeSupport = new TextBox
        {
            Width = 150,
            PlaceholderText = "VD: HANGER, SPRING"
        };

        row3.Controls.AddRange(new Control[]
        {
            lblLayerFilter, _txtLayerFilter, lblExclude, _txtExcludeSupport
        });

        // Row 4: KPI Summary bar
        var row4 = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.FromArgb(241, 243, 245),
            Padding = new Padding(6, 4, 6, 4),
            Margin = new Padding(0, 2, 0, 0)
        };

        _lblTotal = new Label { Text = "Tổng: 0", AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold), Margin = new Padding(0, 2, 12, 2) };
        _lblMissing = new Label { Text = "Thiếu Structure: 0", AutoSize = true, ForeColor = Color.FromArgb(201, 42, 42), Font = new Font("Segoe UI", 9F, FontStyle.Bold), Margin = new Padding(0, 2, 12, 2) };
        _lblOk = new Label { Text = "Đạt: 0", AutoSize = true, ForeColor = Color.FromArgb(43, 138, 62), Font = new Font("Segoe UI", 9F, FontStyle.Bold), Margin = new Padding(0, 2, 12, 2) };
        _lblWarning = new Label { Text = "Cảnh báo: 0", AutoSize = true, ForeColor = Color.FromArgb(217, 119, 6), Font = new Font("Segoe UI", 9F, FontStyle.Bold), Margin = new Padding(0, 2, 12, 2) };
        _lnkWarnings = new LinkLabel { Text = "", AutoSize = true, Visible = false, Margin = new Padding(0, 2, 0, 2) };
        _lnkWarnings.LinkClicked += (_, _) => ShowWarningsDialog();

        row4.Controls.AddRange(new Control[] { _lblTotal, _lblMissing, _lblOk, _lblWarning, _lnkWarnings });

        topLayout.Controls.Add(row1, 0, 0);
        topLayout.Controls.Add(row2, 0, 1);
        topLayout.Controls.Add(row3, 0, 2);
        topLayout.Controls.Add(row4, 0, 3);
        topPanel.Controls.Add(topLayout);

        // 2. Navigation & filter toolbar
        var navPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            Padding = new Padding(8, 5, 8, 5),
            BackColor = Color.FromArgb(248, 249, 250)
        };

        var lblFilter = new Label { Text = "Hiển thị:", AutoSize = true, Margin = new Padding(0, 6, 4, 0) };
        _cboStatusFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 148,
            Margin = new Padding(0, 2, 8, 0)
        };
        _cboStatusFilter.Items.AddRange(new object[]
        {
            "Chỉ thiếu Structure",
            "Tất cả",
            "Chỉ Đạt",
            "Chỉ Cảnh báo"
        });
        _cboStatusFilter.SelectedIndex = 0;
        _cboStatusFilter.SelectedIndexChanged += (_, _) => ApplyFilter();

        _txtSearch = new TextBox
        {
            Width = 140,
            PlaceholderText = "Tìm Handle / Tag / Layer...",
            Margin = new Padding(0, 2, 8, 0)
        };
        _txtSearch.TextChanged += (_, _) => ApplyFilter();

        _btnZoomSelect = new Button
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
        _btnZoomSelect.FlatAppearance.BorderSize = 0;
        _btnZoomSelect.Click += (_, _) => ZoomToSelectedRow();

        _btnPrev = new Button { Text = "◀ Trước", Width = 68, Height = 25, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
        _btnPrev.FlatAppearance.BorderColor = Color.FromArgb(206, 212, 218);
        _btnPrev.Click += (_, _) => StepSelection(-1);

        _btnNext = new Button { Text = "Tiếp ▶", Width = 68, Height = 25, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
        _btnNext.FlatAppearance.BorderColor = Color.FromArgb(206, 212, 218);
        _btnNext.Click += (_, _) => StepSelection(1);

        _btnExportCsv = new Button { Text = "Xuất CSV", Width = 78, Height = 25, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
        _btnExportCsv.FlatAppearance.BorderColor = Color.FromArgb(206, 212, 218);
        _btnExportCsv.Click += (_, _) => ExportCsv();

        navPanel.Controls.AddRange(new Control[]
        {
            lblFilter, _cboStatusFilter, _txtSearch,
            _btnZoomSelect, _btnPrev, _btnNext, _btnExportCsv
        });

        // 3. Results DataGridView
        _grid = new DataGridView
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
        _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(33, 37, 41);
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
        _grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
        _grid.ColumnHeadersHeight = 28;

        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Trạng thái", DataPropertyName = nameof(SupportCheckResult.StatusDisplay), Width = 128 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Handle", DataPropertyName = nameof(SupportCheckResult.Handle), Width = 68 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Tag / Mô tả", DataPropertyName = nameof(SupportCheckResult.TagOrName), Width = 135 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Layer", DataPropertyName = nameof(SupportCheckResult.Layer), Width = 110 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Đáy Z (mm)", DataPropertyName = nameof(SupportCheckResult.BottomZMm), Width = 80, DefaultCellStyle = { Format = "F1", Alignment = DataGridViewContentAlignment.MiddleRight } });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Hở dưới (mm)", DataPropertyName = nameof(SupportCheckResult.VerticalGapDisplay), Width = 85, DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight } });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Thanh thép dưới", DataPropertyName = nameof(SupportCheckResult.SupportingStructure), Width = 120 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Nguồn (DWG/XREF)", DataPropertyName = nameof(SupportCheckResult.SourceDrawing), Width = 120 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Ghi chú", DataPropertyName = nameof(SupportCheckResult.Note), Width = 240, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });

        _grid.CellFormatting += Grid_CellFormatting;
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0)
                ZoomToSelectedRow();
        };
        _grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                ZoomToSelectedRow();
            }
        };

        // 4. Bottom status bar
        _lblStatusBar = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 24,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 8, 0),
            BackColor = Color.FromArgb(233, 236, 239),
            ForeColor = Color.FromArgb(52, 58, 64),
            Text = "Sẵn sàng. Bấm 'Quét toàn bộ' để kiểm tra vị trí Support trên Structure."
        };

        // Dock order matters in WinForms: Fill first, then Top/Bottom panels in reverse visual order
        Controls.Add(_grid);
        Controls.Add(navPanel);
        Controls.Add(topPanel);
        Controls.Add(_lblStatusBar);
    }

    public void RunFullScan()
    {
        Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null)
        {
            SetStatus("Không có bản vẽ nào đang mở.");
            return;
        }

        CheckOptions options = ReadOptionsFromUi();
        SetBusy(true, "Đang quét Support và Structure (bao gồm XREF)...");

        try
        {
            ScanSummary summary;
            using (doc.LockDocument())
            {
                var progress = new Progress<ScanProgress>(p =>
                {
                    SetStatus(p.Message);
                    System.Windows.Forms.Application.DoEvents();
                });

                summary = _engine.RunFullCheck(doc.Database, options, progress);
            }

            _allResults = summary.Results;
            _lastWarnings = summary.Warnings;

            UpdateSummaryCounters();
            ApplyFilter();

            string unitText = UnitConversionService.GetUnitLabel(summary.DetectedUnit);
            SetStatus(
                $"Hoàn tất trong {summary.Elapsed.TotalSeconds:F2}s — {summary.TotalSupports} support, {summary.TotalStructuresScanned} structure ({summary.XrefCountScanned} XREF), đơn vị bản vẽ: {unitText}.");
        }
        catch (Exception ex)
        {
            SetStatus($"Lỗi khi quét: {ex.Message}");
            MessageBox.Show(this, $"Không thể hoàn tất quá trình quét:\n{ex.Message}", "Plant 3D Support Checker", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    public void OnActiveDocumentChanged()
    {
        _allResults.Clear();
        _filteredResults.Clear();
        _lastWarnings.Clear();
        _grid.DataSource = null;
        UpdateSummaryCounters();
        SetStatus("Đã chuyển bản vẽ — bấm 'Quét toàn bộ' để kiểm tra bản vẽ hiện tại.");
    }

    private void RecheckSelectedRows()
    {
        Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null)
        {
            SetStatus("Không có bản vẽ nào đang mở.");
            return;
        }

        List<SupportCheckResult> selected = GetSelectedResults();
        if (selected.Count == 0)
        {
            SetStatus("Hãy chọn ít nhất một dòng trong bảng để kiểm tra lại.");
            return;
        }

        CheckOptions options = ReadOptionsFromUi();
        SetBusy(true, $"Đang kiểm tra lại {selected.Count} support đã chọn...");

        try
        {
            List<SupportCheckResult> updated;
            List<string> warnings;
            using (doc.LockDocument())
            {
                List<ObjectId> ids = selected.Select(r => r.SupportObjectId).ToList();
                updated = _engine.RecheckSupports(doc.Database, ids, options, out warnings);
            }

            var updatedMap = updated.ToDictionary(r => r.SupportObjectId);
            for (int i = 0; i < _allResults.Count; i++)
            {
                if (updatedMap.TryGetValue(_allResults[i].SupportObjectId, out SupportCheckResult? fresh))
                {
                    _allResults[i] = fresh;
                }
            }

            if (warnings.Count > 0)
                _lastWarnings = warnings;

            UpdateSummaryCounters();
            ApplyFilter();

            int nowOk = updated.Count(r => r.Status == SupportCheckStatus.Ok);
            SetStatus($"Đã kiểm tra lại {updated.Count} support: {nowOk} Đạt, {updated.Count - nowOk} chưa đạt.");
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

    private void ZoomToSelectedRow()
    {
        Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null)
        {
            SetStatus("Không có bản vẽ nào đang mở.");
            return;
        }

        SupportCheckResult? item = GetCurrentResult();
        if (item == null)
        {
            SetStatus("Hãy chọn một dòng Support trong danh sách.");
            return;
        }

        bool ok = ViewNavigationService.ZoomAndSelectSupport(doc, item.SupportObjectId, out string msg);
        SetStatus(ok ? $"{msg} [Handle: {item.Handle} | {item.TagOrName}]" : msg);
    }

    private void StepSelection(int delta)
    {
        if (_grid.Rows.Count == 0)
            return;

        int currentIdx = _grid.CurrentRow?.Index ?? -1;
        int nextIdx = currentIdx < 0
            ? (delta > 0 ? 0 : _grid.Rows.Count - 1)
            : (currentIdx + delta + _grid.Rows.Count) % _grid.Rows.Count;

        _grid.ClearSelection();
        _grid.Rows[nextIdx].Selected = true;
        _grid.CurrentCell = _grid.Rows[nextIdx].Cells[0];
        _grid.FirstDisplayedScrollingRowIndex = Math.Max(0, nextIdx - 2);
        ZoomToSelectedRow();
    }

    private void ExportCsv()
    {
        List<SupportCheckResult> source = _filteredResults.Count > 0 ? _filteredResults : _allResults;
        if (source.Count == 0)
        {
            MessageBox.Show(this, "Chưa có dữ liệu kết quả để xuất CSV.", "Xuất CSV", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Title = "Xuất báo cáo kiểm tra Support",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"SupportCheckReport_{DateTime.Now:yyyyMMdd_HHmm}.csv"
        };

        if (sfd.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            string[] headers =
            {
                "TrangThai", "Handle", "Tag_MoTa", "Layer",
                "WCS_X", "WCS_Y", "Day_Z_mm", "KhoangHoDuoi_mm",
                "ThanhThepDuoi", "Nguon_DWG_XREF", "GhiChu"
            };

            IEnumerable<string?[]> rows = source.Select(r => new string?[]
            {
                r.StatusDisplay,
                r.Handle,
                r.TagOrName,
                r.Layer,
                r.BottomCenterWcs.X.ToString("F2"),
                r.BottomCenterWcs.Y.ToString("F2"),
                r.BottomZMm.ToString("F1"),
                r.VerticalGapDisplay,
                r.SupportingStructure,
                r.SourceDrawing,
                r.Note
            });

            CsvFormatter.WriteUtf8BomCsv(sfd.FileName, headers, rows);
            SetStatus($"Đã xuất {source.Count} dòng ra: {sfd.FileName}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Lỗi xuất file CSV:\n{ex.Message}", "Xuất CSV", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ApplyFilter()
    {
        IEnumerable<SupportCheckResult> query = _allResults;

        query = _cboStatusFilter.SelectedIndex switch
        {
            0 => query.Where(r => r.Status == SupportCheckStatus.MissingStructure),
            2 => query.Where(r => r.Status == SupportCheckStatus.Ok),
            3 => query.Where(r => r.Status == SupportCheckStatus.WarningFallback),
            _ => query
        };

        string search = _txtSearch.Text.Trim();
        if (search.Length > 0)
        {
            query = query.Where(r =>
                r.Handle.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.TagOrName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.Layer.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.SupportingStructure.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.SourceDrawing.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.Note.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        _filteredResults = query.ToList();
        _grid.DataSource = null;
        _grid.DataSource = _filteredResults;
    }

    private void UpdateSummaryCounters()
    {
        int total = _allResults.Count;
        int missing = _allResults.Count(r => r.Status == SupportCheckStatus.MissingStructure);
        int ok = _allResults.Count(r => r.Status == SupportCheckStatus.Ok);
        int warn = _allResults.Count(r => r.Status == SupportCheckStatus.WarningFallback);

        _lblTotal.Text = $"Tổng: {total}";
        _lblMissing.Text = $"Thiếu Structure: {missing}";
        _lblOk.Text = $"Đạt: {ok}";
        _lblWarning.Text = $"Cảnh báo: {warn}";

        if (_lastWarnings.Count > 0)
        {
            _lnkWarnings.Text = $"⚠ {_lastWarnings.Count} cảnh báo quét (xem)";
            _lnkWarnings.Visible = true;
        }
        else
        {
            _lnkWarnings.Visible = false;
        }
    }

    private void ShowWarningsDialog()
    {
        if (_lastWarnings.Count == 0) return;
        string body = string.Join("\n\n• ", _lastWarnings);
        MessageBox.Show(this, "• " + body, "Cảnh báo khi quét mô hình", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void Grid_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _filteredResults.Count)
            return;

        SupportCheckResult item = _filteredResults[e.RowIndex];
        DataGridViewRow row = _grid.Rows[e.RowIndex];

        switch (item.Status)
        {
            case SupportCheckStatus.MissingStructure:
                row.DefaultCellStyle.BackColor = Color.FromArgb(255, 236, 236);
                row.DefaultCellStyle.ForeColor = Color.FromArgb(138, 22, 22);
                break;
            case SupportCheckStatus.Ok:
                row.DefaultCellStyle.BackColor = Color.FromArgb(235, 251, 238);
                row.DefaultCellStyle.ForeColor = Color.FromArgb(22, 101, 52);
                break;
            case SupportCheckStatus.WarningFallback:
                row.DefaultCellStyle.BackColor = Color.FromArgb(255, 248, 225);
                row.DefaultCellStyle.ForeColor = Color.FromArgb(146, 64, 14);
                break;
        }
    }

    private CheckOptions ReadOptionsFromUi()
    {
        return new CheckOptions
        {
            GapToleranceMm = (double)_numGapTol.Value,
            EmbedToleranceMm = (double)_numEmbedTol.Value,
            NearestSearchRangeMm = (double)_numSearchRange.Value,
            IncludeXrefs = _chkIncludeXrefs.Checked,
            IncludePlant3DStructure = _chkPlantStructure.Checked,
            IncludeAdvanceSteel = _chkAdvanceSteel.Checked,
            IncludeGenericSolid3d = _chkGenericSolid.Checked,
            IgnoreHiddenOrFrozenLayers = _chkIgnoreHidden.Checked,
            StructureLayerFilter = _txtLayerFilter.Text.Trim(),
            ExcludeSupportFilter = _txtExcludeSupport.Text.Trim()
        };
    }

    private SupportCheckResult? GetCurrentResult()
    {
        if (_grid.CurrentRow != null && _grid.CurrentRow.Index >= 0 && _grid.CurrentRow.Index < _filteredResults.Count)
            return _filteredResults[_grid.CurrentRow.Index];
        if (_grid.SelectedRows.Count > 0 && _grid.SelectedRows[0].Index >= 0 && _grid.SelectedRows[0].Index < _filteredResults.Count)
            return _filteredResults[_grid.SelectedRows[0].Index];
        return null;
    }

    private List<SupportCheckResult> GetSelectedResults()
    {
        var list = new List<SupportCheckResult>();
        foreach (DataGridViewRow row in _grid.SelectedRows)
        {
            if (row.Index >= 0 && row.Index < _filteredResults.Count)
                list.Add(_filteredResults[row.Index]);
        }

        if (list.Count == 0)
        {
            SupportCheckResult? current = GetCurrentResult();
            if (current != null)
                list.Add(current);
        }
        return list;
    }

    private void SetBusy(bool busy, string? status = null)
    {
        _btnScanAll.Enabled = !busy;
        _btnRecheckSelected.Enabled = !busy;
        _btnZoomSelect.Enabled = !busy;
        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        if (!string.IsNullOrEmpty(status))
            SetStatus(status);
    }

    private void SetStatus(string text)
    {
        _lblStatusBar.Text = text;
    }
}
