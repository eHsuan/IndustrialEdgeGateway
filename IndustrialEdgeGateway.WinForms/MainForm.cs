using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialEdgeGateway.Application.Services;
using IndustrialEdgeGateway.Domain.Entities;
using IndustrialEdgeGateway.Domain.Interfaces;
using IndustrialEdgeGateway.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IndustrialEdgeGateway.WinForms;

public partial class MainForm : Form
{
    private readonly IMetricsService _metrics;
    private readonly IDataSnapshotService _dataSnapshot;
    private readonly IConfigRepository _configRepo;
    private readonly EventEngine _eventEngine;
    private readonly AlarmService _alarmService;
    private readonly DeviceLogService _logService;
    private readonly IConfiguration _configuration;
    private readonly IServiceProvider _serviceProvider;

    private Guid? _currentDeviceId;
    private List<DeviceDefinition> _devices = new();
    private CheckedListBox lstDevices = null!;
    private int _lastDeviceListMouseDownX = -1;
    private bool _deviceListMouseDownPending = false;

    private DataTable _monitorTable = null!;
    private DataTable _deviceStatusTable = null!;
    private BindingSource _varBindingSource = new();
    private BindingSource _eventBindingSource = new();
    private BindingSource _linkBindingSource = new();
    private BindingSource _alarmBindingSource = new();

    private List<LogEntry> _allLogs = new();

    public MainForm(
        IMetricsService metrics,
        IDataSnapshotService dataSnapshot,
        IConfigRepository configRepo,
        EventEngine eventEngine,
        AlarmService alarmService,
        DeviceLogService logService,
        IConfiguration configuration,
        IServiceProvider serviceProvider)
    {
        _metrics = metrics;
        _dataSnapshot = dataSnapshot;
        _configRepo = configRepo;
        _eventEngine = eventEngine;
        _alarmService = alarmService;
        _logService = logService;
        _configuration = configuration;
        _serviceProvider = serviceProvider;

        InitializeComponent();
        this.WindowState = FormWindowState.Maximized; 
        this.DoubleBuffered = true; 
        this.Load += (s, e) => {
            this.PerformLayout(); 
            tabMonitor.PerformLayout();
            tabConfig.PerformLayout();
        };

        SetupDeviceList(); // 新增機台清單初始化
        SetupMonitorTable();

        // 設定通訊協定下拉選單可選項目（必須在 LoadDevicesAsync 之前，
        // 否則若 DB 查詢恰好同步完成，OnDeviceSelected 會在 cmbProtocol.Items 還是空的時候被呼叫而拋例外）
        SetupProtocolOptions();

        // 移除 LoadConnectionSettings(); // 改由 OnDeviceSelected 處理

        LoadDevicesAsync(); // 改為非同步載入機台列表
        LoadTopicSettingsAsync(); // 載入 EAP Topic 範本設定

        // Initialize Filter UI
        cmbLogLevel.SelectedIndex = 0;
        cmbLogLevel.SelectedIndexChanged += (s, e) => RefreshLogDisplay();
        txtLogSearch.TextChanged += (s, e) => RefreshLogDisplay();

        // 單一全域機台篩選器，同時驅動 Edge Logic Tracking / PLC Snapshot / System Logs 三個面板
        cmbGlobalDeviceFilter.SelectedIndexChanged += (s, e) =>
        {
            UpdateExpressionDebug();
            UpdateMonitorGrid();
            RefreshLogDisplay();
            UpdateDeviceStatusGrid();
        };

        // 監聽通訊協定切換事件
        cmbProtocol.SelectedIndexChanged += (s, e) => UpdateUiState();
        UpdateUiState();

        // 註冊刪除事件
        RegisterDeletionEvents();

        // ... hints ...
        lblStatusHint.Text = "💡 想換型別？在位址後加點：D100.S (有正負號)、D100.D (大數字)";
        lblRecipeHint.Text = "💡 讀取整串：D100.A4 (讀 4 個變字串 'ABC')、D100.L3 (讀 3 個變一組數字 [1,2,3])";
        lblMiscHint.Text = "⚠️ 重要名稱：'MachineStatus' (自動上報報狀態)、'RecipeID' (換配方)、'CycleTime' (生產秒數)";
        lblPollingInterval.Text = "抓取頻率(ms):";

        _logService.TerminalMessageReceived += (msg) => {
             ShowTerminalMessage(msg);
        };
    }

    private void SetupEventsGrid()
    {
        dgvEvents.AutoGenerateColumns = false;
        dgvEvents.Columns.Clear();

        dgvEvents.Columns.Add(new DataGridViewTextBoxColumn
        {
            DataPropertyName = "CEID",
            HeaderText = "CEID",
            Name = "CEID",
            Width = 80
        });

        dgvEvents.Columns.Add(new DataGridViewTextBoxColumn
        {
            DataPropertyName = "Name",
            HeaderText = "Name",
            Name = "Name",
            Width = 150
        });

        var cmbMsgTypeColumn = new DataGridViewComboBoxColumn
        {
            DataPropertyName = "MsgType",
            HeaderText = "MsgType",
            Name = "MsgType",
            Width = 120,
            DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox
        };
        cmbMsgTypeColumn.Items.AddRange("TrackInReq", "TrackOutReq", "ProcessData", "EventReport");
        dgvEvents.Columns.Add(cmbMsgTypeColumn);

        dgvEvents.Columns.Add(new DataGridViewTextBoxColumn
        {
            DataPropertyName = "TriggerExpression",
            HeaderText = "TriggerExpression",
            Name = "TriggerExpression",
            Width = 200
        });

        dgvEvents.Columns.Add(new DataGridViewTextBoxColumn
        {
            DataPropertyName = "CooldownMs",
            HeaderText = "CooldownMs",
            Name = "CooldownMs",
            Width = 90
        });

        dgvEvents.DataSource = _eventBindingSource;

        dgvEvents.DataError += (s, e) =>
        {
            // 避免 ComboBox 綁定到非預設選項的舊資料時彈出預設 Exception 對話窗
            e.ThrowException = false;
        };
    }

    private void SetupEventLinksGrid()
    {
        dgvEventLinks.DataError += (s, e) =>
        {
            // 阻擋未處理 FormatException 導致視窗彈出
            e.ThrowException = false;
        };

        dgvEventLinks.CellParsing += async (s, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            string colName = dgvEventLinks.Columns[e.ColumnIndex].Name;

            if (colName.Equals("VID", StringComparison.OrdinalIgnoreCase) && e.Value is string rawText)
            {
                var rawVids = rawText.Split(new[] { ',', '，', ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                var parsedVids = rawVids.Select(v => int.TryParse(v.Trim(), out var p) ? p : -1)
                                        .Where(v => v > 0)
                                        .Distinct()
                                        .ToList();

                if (parsedVids.Count > 0)
                {
                    // 1. 第一個 VID 填入目前這一個 Cell
                    e.Value = parsedVids[0];
                    e.ParsingApplied = true;

                    // 2. 若有多個 VID (如 1001, 1002, 1003)，自動為剩餘的 1002, 1003 批量擴充成獨立的 Row
                    if (parsedVids.Count > 1)
                    {
                        var row = dgvEventLinks.Rows[e.RowIndex];
                        int ceid = 0;
                        if (row.DataBoundItem is EventLink currentLink) ceid = currentLink.CEID;
                        else if (row.Cells["CEID"].Value != null && int.TryParse(row.Cells["CEID"].Value.ToString(), out var c)) ceid = c;

                        if (ceid > 0)
                        {
                            var currentLinks = (System.ComponentModel.BindingList<EventLink>)_linkBindingSource.DataSource;
                            int extraAdded = 0;
                            for (int i = 1; i < parsedVids.Count; i++)
                            {
                                int extraVid = parsedVids[i];
                                bool exists = currentLinks.Any(l => l.CEID == ceid && l.VID == extraVid);
                                if (!exists)
                                {
                                    var newLink = new EventLink
                                    {
                                        Id = Guid.NewGuid(),
                                        CEID = ceid,
                                        VID = extraVid
                                    };
                                    await _configRepo.AddEventLinkAsync(newLink);
                                    currentLinks.Add(newLink);
                                    extraAdded++;
                                }
                            }
                            AddLog($"Smart Split: Automatically added {extraAdded} extra event links for CEID {ceid}.");
                        }
                    }
                }
            }
        };
    }

    private void SetupDeviceList()
    {
        // 綁定 DataGridView 到 BindingSource (這是一次性設定)
        dgvVariables.DataSource = _varBindingSource;
        SetupEventsGrid(); // 設定 CEID DataGridView 欄位 (包含 MsgType 下拉選單)
        SetupEventLinksGrid(); // 設定 EventLinks 智慧拆列與 DataError 防護
        dgvEventLinks.DataSource = _linkBindingSource;
        dgvAlarmsConfig.DataSource = _alarmBindingSource;

        // 隱藏 ID 與 DeviceId 欄位 (自動生成且內部關聯用)
        void HideInternalColumns(DataGridView dgv)
        {
            dgv.DataBindingComplete += (s, e) => {
                if (dgv.Columns["Id"] != null) dgv.Columns["Id"]!.Visible = false;
                if (dgv.Columns["DeviceId"] != null) dgv.Columns["DeviceId"]!.Visible = false;
            };
        }
        HideInternalColumns(dgvVariables);
        HideInternalColumns(dgvAlarmsConfig);
        HideInternalColumns(dgvEventLinks);

        // 在 tabConfig 的 layoutConfigBase 中動態插入列表
        var layoutBase = (TableLayoutPanel)tabConfig.Controls[0];
        
        TableLayoutPanel horizontalLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        horizontalLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260F));
        horizontalLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        horizontalLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        GroupBox grpDevices = new GroupBox { Text = "Devices Management", Dock = DockStyle.Fill };

        Label lblCheckHint = new Label
        {
            Text = "勾選=連線, 取消=斷線",
            Dock = DockStyle.Top,
            Height = 18,
            ForeColor = Color.DarkBlue,
            Font = new Font(this.Font.FontFamily, 7.5F)
        };

        // 點左側勾選框＝切換連線/斷線，點右側文字＝只切換選取的機台，兩者不互相干擾。
        // CheckOnClick 預設行為在點文字時也會誤觸發打勾，所以自己記錄滑鼠按下的 X 座標，
        // 在 ItemCheck 裡判斷：只有落在勾選框範圍內的點擊才放行，否則取消這次切換。
        lstDevices = new CheckedListBox { Dock = DockStyle.Fill, DisplayMember = "MachineId", CheckOnClick = false };
        lstDevices.SelectedIndexChanged += LstDevices_SelectedIndexChanged;
        lstDevices.MouseDown += (s, e) => { _lastDeviceListMouseDownX = e.X; _deviceListMouseDownPending = true; };
        lstDevices.ItemCheck += LstDevices_ItemCheck;

        // 用 TableLayoutPanel 而非 FlowLayoutPanel，避免欄寬不足時按鈕被自動換行擠出可視範圍
        TableLayoutPanel devBtns = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 36, ColumnCount = 3, RowCount = 1 };
        devBtns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34F));
        devBtns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33F));
        devBtns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33F));

        Button btnAddDevice = new Button { Text = "+ Add", Dock = DockStyle.Fill, Margin = new Padding(1), Font = new Font(this.Font.FontFamily, 8F) };
        btnAddDevice.Click += async (s, e) => await AddNewDevice();

        Button btnRenameDevice = new Button { Text = "Rename", Dock = DockStyle.Fill, Margin = new Padding(1), Font = new Font(this.Font.FontFamily, 8F) };
        btnRenameDevice.Click += async (s, e) => await RenameCurrentDevice();

        Button btnDelDevice = new Button { Text = "Delete", Dock = DockStyle.Fill, Margin = new Padding(1), ForeColor = Color.Red, Font = new Font(this.Font.FontFamily, 8F) };
        btnDelDevice.Click += async (s, e) => await DeleteCurrentDevice();

        devBtns.Controls.Add(btnAddDevice, 0, 0);
        devBtns.Controls.Add(btnRenameDevice, 1, 0);
        devBtns.Controls.Add(btnDelDevice, 2, 0);

        grpDevices.Controls.Add(lstDevices);
        grpDevices.Controls.Add(lblCheckHint);
        grpDevices.Controls.Add(devBtns);

        Control grids = layoutBase.GetControlFromPosition(0, 0)!;
        layoutBase.Controls.Remove(grids);
        
        horizontalLayout.Controls.Add(grpDevices, 0, 0);
        horizontalLayout.Controls.Add(grids, 1, 0);

        layoutBase.Controls.Add(horizontalLayout, 0, 0);
    }

    private static string? PromptForText(string title, string label, string defaultValue)
    {
        using var dlg = new Form
        {
            Text = title,
            Width = 360,
            Height = 150,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false
        };

        var lbl = new Label { Text = label, AutoSize = true, Location = new Point(12, 15) };
        var txt = new TextBox { Text = defaultValue, Location = new Point(12, 35), Width = 320 };
        var btnOk = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(166, 70), Width = 80 };
        var btnCancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(252, 70), Width = 80 };

        dlg.Controls.AddRange(new Control[] { lbl, txt, btnOk, btnCancel });
        dlg.AcceptButton = btnOk;
        dlg.CancelButton = btnCancel;

        return dlg.ShowDialog() == DialogResult.OK ? txt.Text : null;
    }

    private async void LstDevices_SelectedIndexChanged(object? sender, EventArgs e) => await OnDeviceSelected();

    private async void LstDevices_ItemCheck(object? sender, ItemCheckEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _devices.Count) return;

        // 只有滑鼠按下的位置落在勾選框範圍內才放行；點在文字上一律取消這次切換，
        // 避免「點機台名稱想切換選取」卻誤觸發連線/斷線。非滑鼠觸發（例如鍵盤 Space）預設放行。
        if (_deviceListMouseDownPending)
        {
            Rectangle itemRect = lstDevices.GetItemRectangle(e.Index);
            const int checkBoxHitWidth = 20;
            bool clickedOnCheckbox = _lastDeviceListMouseDownX <= itemRect.Left + checkBoxHitWidth;
            _deviceListMouseDownPending = false;

            if (!clickedOnCheckbox)
            {
                e.NewValue = e.CurrentValue;
                return;
            }
        }

        var device = _devices[e.Index];
        bool newEnabled = e.NewValue == CheckState.Checked;
        if (device.IsEnabled == newEnabled) return;

        device.IsEnabled = newEnabled;
        await _configRepo.UpdateDeviceAsync(device);
        // 不論連線或斷線都用同一個方法：RestartDevice 會先停掉現有輪詢迴圈，
        // 再喚醒 DeviceManagerService 立即依最新的 IsEnabled 狀態決定要不要重新啟動
        _serviceProvider.GetRequiredService<DeviceManagerService>().RestartDevice(device.Id);

        AddLog($"Device {device.MachineId} {(newEnabled ? "connected" : "disconnected")}.");
    }

    private async Task RenameCurrentDevice()
    {
        if (lstDevices.SelectedItem is not DeviceDefinition device)
        {
            MessageBox.Show("請先選取要改名的機台。");
            return;
        }

        string? newName = PromptForText("Rename Device", "Machine ID:", device.MachineId);
        if (newName == null) return; // 使用者取消

        newName = newName.Trim();
        if (string.IsNullOrWhiteSpace(newName))
        {
            MessageBox.Show("Machine ID 不可為空白。");
            return;
        }
        if (newName == device.MachineId) return; // 沒有變更

        if (_devices.Any(d => d.Id != device.Id && d.MachineId.Equals(newName, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show($"已存在名稱為 '{newName}' 的機台，請使用不同名稱。");
            return;
        }

        string oldName = device.MachineId;
        device.MachineId = newName;
        await _configRepo.UpdateDeviceAsync(device);
        // 機台改名後重建輪詢迴圈，讓 MQTT Topic / 訊息裡的 Machine 欄位立即用新名字
        _serviceProvider.GetRequiredService<DeviceManagerService>().RestartDevice(device.Id);

        await LoadDevicesAsync(device.Id);
        AddLog($"Device renamed from '{oldName}' to '{newName}'.");
    }

    private async Task DeleteCurrentDevice()
    {
        if (lstDevices.SelectedItem is DeviceDefinition device)
        {
            if (MessageBox.Show($"Are you sure you want to delete device '{device.MachineId}' and ALL its configurations?", 
                "Confirm Delete", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                await _configRepo.DeleteDeviceAsync(device.Id);
                // 清掉這台機台在記憶體裡累積的快照/狀態/編譯快取，避免長期新增刪除機台造成緩慢洩漏
                _dataSnapshot.Clear(device.Id);
                _eventEngine.ClearDeviceState(device.Id);
                await LoadDevicesAsync();
                AddLog($"Device {device.MachineId} deleted.");
            }
        }
    }

    private async Task LoadDevicesAsync(Guid? selectDeviceId = null)
    {
        _devices = (await _configRepo.GetDevicesAsync()).ToList();

        // CheckedListBox 不支援 DataSource 繫結，改為手動填入並用 IsEnabled 設定初始勾選狀態。
        // 重新填入時先暫停 ItemCheck/SelectedIndexChanged：
        // - ItemCheck 避免觸發多餘的 DB 更新。
        // - SelectedIndexChanged 避免「加入第一筆項目時 WinForms 自動選取」意外觸發 OnDeviceSelected()，
        //   跟下面設定真正目標裝置後的 OnDeviceSelected() 形成兩個並行呼叫的競爭條件——
        //   如果先觸發的那次（指向舊裝置）比較慢、最後才完成，會把 Grid 內容覆寫成舊裝置的資料，
        //   造成「新增裝置後又跑出舊機台範例點位」的假象。改成只在最後統一呼叫一次。
        lstDevices.ItemCheck -= LstDevices_ItemCheck;
        lstDevices.SelectedIndexChanged -= LstDevices_SelectedIndexChanged;
        lstDevices.Items.Clear();
        foreach (var d in _devices)
        {
            lstDevices.Items.Add(d, d.IsEnabled);
        }

        if (selectDeviceId.HasValue)
        {
            var index = _devices.FindIndex(d => d.Id == selectDeviceId.Value);
            if (index >= 0) lstDevices.SelectedIndex = index;
        }
        else if (_devices.Count > 0)
        {
            lstDevices.SelectedIndex = 0;
        }
        lstDevices.ItemCheck += LstDevices_ItemCheck;
        lstDevices.SelectedIndexChanged += LstDevices_SelectedIndexChanged;

        PopulateDeviceFilterCombo(cmbGlobalDeviceFilter);

        await OnDeviceSelected();
    }

    private async Task OnDeviceSelected()
    {
        if (lstDevices.SelectedItem is DeviceDefinition device)
        {
            _currentDeviceId = device.Id;
            
            // 載入該機台的變數、事件、警報
            var variables = (await _configRepo.GetVariablesAsync(_currentDeviceId)).ToList();
            var events = (await _configRepo.GetEventsAsync(_currentDeviceId)).ToList();
            var links = (await _configRepo.GetEventLinksAsync()).ToList(); 
            var alarms = (await _configRepo.GetAlarmsAsync(_currentDeviceId)).ToList();

            // 更新 BindingSource 的數據源
            _varBindingSource.DataSource = new System.ComponentModel.BindingList<VariableDefinition>(variables);
            _eventBindingSource.DataSource = new System.ComponentModel.BindingList<EventDefinition>(events);
            _linkBindingSource.DataSource = new System.ComponentModel.BindingList<EventLink>(links);
            _alarmBindingSource.DataSource = new System.ComponentModel.BindingList<AlarmDefinition>(alarms);

            // 更新通訊設定 UI
            SelectProtocol(device.Protocol);
            txtHost.Text = device.Host;
            txtPort.Text = device.Port.ToString();
            txtSerialPort.Text = device.SerialPort ?? "";
            txtBaudRate.Text = device.BaudRate?.ToString() ?? "";
            txtSlaveId.Text = device.SlaveId?.ToString() ?? "";
            txtPcNode.Text = device.PcNode?.ToString() ?? "";
            txtPollingInterval.Text = device.PollingIntervalMs.ToString();
        }
    }

    private async Task AddNewDevice()
    {
        string defaultName = "NEW_PLC_" + (_devices.Count + 1);
        string? machineId = PromptForText("New Device", "Machine ID:", defaultName);
        if (machineId == null) return; // 使用者取消

        machineId = machineId.Trim();
        if (string.IsNullOrWhiteSpace(machineId))
        {
            MessageBox.Show("Machine ID 不可為空白。");
            return;
        }
        if (_devices.Any(d => d.MachineId.Equals(machineId, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show($"已存在名稱為 '{machineId}' 的機台，請使用不同名稱。");
            return;
        }

        var newDevice = new DeviceDefinition
        {
            Id = Guid.NewGuid(),
            MachineId = machineId,
            Protocol = "Modbus-TCP",
            Host = "127.0.0.1",
            Port = 502,
            IsEnabled = true
        };
        await _configRepo.AddDeviceAsync(newDevice);
        // 傳入新機台 ID，讓載入後自動選中它
        await LoadDevicesAsync(newDevice.Id);
    }

    private static readonly string[] SupportedProtocols = { "Modbus-TCP", "Modbus-RTU", "Omron-FINS", "McProtocol" };

    private void SetupProtocolOptions()
    {
        cmbProtocol.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbProtocol.Items.Clear();
        cmbProtocol.Items.AddRange(SupportedProtocols);
    }

    private void SelectProtocol(string protocol)
    {
        if (cmbProtocol.Items.Count == 0) return; // 防呆：選項清單尚未初始化前不要設定 SelectedIndex

        int idx = cmbProtocol.FindStringExact(protocol);
        if (idx < 0 && !string.IsNullOrWhiteSpace(protocol))
        {
            // 保留資料庫中未知/舊有的協定字串，避免清單裡找不到對應項目
            cmbProtocol.Items.Add(protocol);
            idx = cmbProtocol.Items.Count - 1;
        }
        cmbProtocol.SelectedIndex = idx >= 0 ? idx : 0;
    }

    private async void btnDelVariable_Click(object sender, EventArgs e)
    {
        if (dgvVariables.CurrentRow?.DataBoundItem is not VariableDefinition v)
        {
            MessageBox.Show("請先選取要刪除的變數列。");
            return;
        }
        if (MessageBox.Show($"Are you sure you want to delete variable '{v.Name}'?", "Confirm Delete", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
        {
            await _configRepo.DeleteVariableAsync(v.Id);
            _varBindingSource.Remove(v);
        }
    }

    private async void btnDelEvent_Click(object sender, EventArgs e)
    {
        if (dgvEvents.CurrentRow?.DataBoundItem is not EventDefinition ev)
        {
            MessageBox.Show("請先選取要刪除的事件列。");
            return;
        }
        if (MessageBox.Show($"Are you sure you want to delete event '{ev.Name}'?", "Confirm Delete", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
        {
            await _configRepo.DeleteEventAsync(ev.Id);
            _eventBindingSource.Remove(ev);
        }
    }

    private async void btnBatchAddLink_Click(object? sender, EventArgs e)
    {
        using var dlg = new Form
        {
            Text = "Batch Add Event Links",
            Width = 420,
            Height = 220,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false
        };

        var lblCeid = new System.Windows.Forms.Label { Text = "CEID (Target Event ID):", Location = new System.Drawing.Point(15, 15), AutoSize = true };
        var txtCeid = new System.Windows.Forms.TextBox { Location = new System.Drawing.Point(15, 35), Width = 370 };

        var lblVids = new System.Windows.Forms.Label { Text = "VIDs (Comma/Space separated, e.g. 1, 2, 3, 5):", Location = new System.Drawing.Point(15, 70), AutoSize = true };
        var txtVids = new System.Windows.Forms.TextBox { Location = new System.Drawing.Point(15, 90), Width = 370 };

        var btnOk = new System.Windows.Forms.Button { Text = "OK", DialogResult = System.Windows.Forms.DialogResult.OK, Location = new System.Drawing.Point(220, 130), Width = 80 };
        var btnCancel = new System.Windows.Forms.Button { Text = "Cancel", DialogResult = System.Windows.Forms.DialogResult.Cancel, Location = new System.Drawing.Point(305, 130), Width = 80 };

        dlg.Controls.AddRange(new System.Windows.Forms.Control[] { lblCeid, txtCeid, lblVids, txtVids, btnOk, btnCancel });
        dlg.AcceptButton = btnOk;
        dlg.CancelButton = btnCancel;

        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            if (!int.TryParse(txtCeid.Text.Trim(), out var ceid) || ceid <= 0)
            {
                System.Windows.Forms.MessageBox.Show("請輸入有效的 CEID 數字。", "輸入錯誤", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
                return;
            }

            var rawVids = txtVids.Text.Split(new[] { ',', '，', ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var parsedVids = rawVids.Select(v => int.TryParse(v.Trim(), out var p) ? p : -1)
                                    .Where(v => v > 0)
                                    .Distinct()
                                    .ToList();

            if (parsedVids.Count == 0)
            {
                System.Windows.Forms.MessageBox.Show("請至少輸入一個有效的 VID 數字（可用逗號隔開）。", "輸入錯誤", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
                return;
            }

            var currentLinks = (System.ComponentModel.BindingList<EventLink>)_linkBindingSource.DataSource;
            int addedCount = 0;

            foreach (var vid in parsedVids)
            {
                bool exists = currentLinks.Any(l => l.CEID == ceid && l.VID == vid);
                if (!exists)
                {
                    var newLink = new EventLink
                    {
                        Id = Guid.NewGuid(),
                        CEID = ceid,
                        VID = vid
                    };
                    await _configRepo.AddEventLinkAsync(newLink);
                    currentLinks.Add(newLink);
                    addedCount++;
                }
            }

            System.Windows.Forms.MessageBox.Show($"成功新增 {addedCount} 筆 Event Link (CEID: {ceid})！", "批量建立成功", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Information);
            AddLog($"Batch added {addedCount} event links for CEID {ceid}.");
        }
    }

    private async void btnDelEventLink_Click(object sender, EventArgs e)
    {
        if (dgvEventLinks.CurrentRow?.DataBoundItem is not EventLink l)
        {
            MessageBox.Show("請先選取要刪除的連結列。");
            return;
        }
        await _configRepo.DeleteEventLinkAsync(l.Id);
        _linkBindingSource.Remove(l);
    }

    private async void btnDelAlarm_Click(object sender, EventArgs e)
    {
        if (dgvAlarmsConfig.CurrentRow?.DataBoundItem is not AlarmDefinition al)
        {
            MessageBox.Show("請先選取要刪除的警報列。");
            return;
        }
        if (MessageBox.Show($"Are you sure you want to delete alarm '{al.ALID}'?", "Confirm Delete", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
        {
            await _configRepo.DeleteAlarmAsync(al.Id);
            _alarmBindingSource.Remove(al);
        }
    }

    private void RegisterDeletionEvents()
    {
        dgvVariables.UserDeletingRow += async (s, e) => {
            if (e.Row.DataBoundItem is VariableDefinition v && v.Id != Guid.Empty)
            {
                if (MessageBox.Show($"Are you sure you want to delete variable '{v.Name}'?", "Confirm Delete", MessageBoxButtons.YesNo) == DialogResult.Yes)
                    await _configRepo.DeleteVariableAsync(v.Id);
                else e.Cancel = true;
            }
        };

        dgvEvents.UserDeletingRow += async (s, e) => {
            if (e.Row.DataBoundItem is EventDefinition ev && ev.Id != Guid.Empty)
            {
                if (MessageBox.Show($"Are you sure you want to delete event '{ev.Name}'?", "Confirm Delete", MessageBoxButtons.YesNo) == DialogResult.Yes)
                    await _configRepo.DeleteEventAsync(ev.Id);
                else e.Cancel = true;
            }
        };

        dgvEventLinks.UserDeletingRow += async (s, e) => {
            if (e.Row.DataBoundItem is EventLink l && l.Id != Guid.Empty)
            {
                await _configRepo.DeleteEventLinkAsync(l.Id);
            }
        };

        dgvAlarmsConfig.UserDeletingRow += async (s, e) => {
            if (e.Row.DataBoundItem is AlarmDefinition al && al.Id != Guid.Empty)
            {
                if (MessageBox.Show($"Are you sure you want to delete alarm '{al.ALID}'?", "Confirm Delete", MessageBoxButtons.YesNo) == DialogResult.Yes)
                    await _configRepo.DeleteAlarmAsync(al.Id);
                else e.Cancel = true;
            }
        };
    }

    private void RefreshLogDisplay()
    {
        string levelFilter = cmbLogLevel.Text;
        string deviceFilter = cmbGlobalDeviceFilter.Text;
        string searchFilter = txtLogSearch.Text.ToLower();

        lstLogs.BeginUpdate();
        lstLogs.Items.Clear();

        var filtered = _allLogs.AsEnumerable();

        if (levelFilter != "All Levels")
        {
            filtered = filtered.Where(l => l.Level == levelFilter);
        }

        if (!string.IsNullOrWhiteSpace(deviceFilter) && deviceFilter != "All Devices")
        {
            // Log 訊息本身就會包含 MachineId 文字 (例如 "[MOCK-01] Event Triggered...")，直接比對字串即可篩選
            filtered = filtered.Where(l => l.Message.Contains(deviceFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(searchFilter))
        {
            filtered = filtered.Where(l => l.Message.ToLower().Contains(searchFilter));
        }

        foreach (var log in filtered)
        {
            lstLogs.Items.Add(log.ToString());
        }

        lstLogs.EndUpdate();
        UpdateLogHorizontalExtent();
    }

    private void UpdateLogHorizontalExtent()
    {
        if (lstLogs.Items.Count == 0) return;

        lstLogs.HorizontalScrollbar = true;
        using (Graphics g = lstLogs.CreateGraphics())
        {
            int maxExtent = 0;
            foreach (var item in lstLogs.Items)
            {
                int hzExtent = (int)g.MeasureString(item.ToString(), lstLogs.Font).Width + 20;
                if (hzExtent > maxExtent) maxExtent = hzExtent;
            }
            lstLogs.HorizontalExtent = maxExtent;
        }
    }

    public void AddLog(string message, string level = "Info")
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { Invoke(new Action(() => AddLog(message, level))); } catch { }
            return;
        }

        var entry = new LogEntry { Timestamp = DateTime.Now, Level = level, Message = message };
        _allLogs.Insert(0, entry);
        if (_allLogs.Count > 500) _allLogs.RemoveAt(500);

        RefreshLogDisplay();
    }

    private class LogEntry
    {
        public DateTime Timestamp { get; set; }
        public string Level { get; set; } = "Info";
        public string Message { get; set; } = "";

        public override string ToString() => $"[{Timestamp:HH:mm:ss}] [{Level}] {Message}";
    }

    private void UpdateUiState()
    {
        string protocol = cmbProtocol.Text.ToLower();

        // 預設全部關閉
        txtHost.Enabled = lblHost.Enabled = false;
        txtPort.Enabled = lblPort.Enabled = false;
        txtSerialPort.Enabled = lblSerialPort.Enabled = false;
        txtBaudRate.Enabled = lblBaudRate.Enabled = false;
        txtSlaveId.Enabled = lblSlaveId.Enabled = false;
        txtPcNode.Enabled = lblPcNode.Enabled = false;
        txtPollingInterval.Enabled = lblPollingInterval.Enabled = true;

        switch (protocol)
        {
            case "modbus-tcp":
            case "mcprotocol":
                txtHost.Enabled = lblHost.Enabled = true;
                txtPort.Enabled = lblPort.Enabled = true;
                break;

            case "modbus-rtu":
                txtSerialPort.Enabled = lblSerialPort.Enabled = true;
                txtBaudRate.Enabled = lblBaudRate.Enabled = true;
                txtSlaveId.Enabled = lblSlaveId.Enabled = true;
                break;

            case "omron-fins":
                txtHost.Enabled = lblHost.Enabled = true;
                txtPort.Enabled = lblPort.Enabled = true;
                txtPcNode.Enabled = lblPcNode.Enabled = true;
                break;
        }
    }

    private void SetupMonitorTable()
    {
        _monitorTable = new DataTable();
        _monitorTable.Columns.Add("Address", typeof(string));
        _monitorTable.Columns.Add("Value", typeof(string));

        if (dgvData == null) return;
        dgvData.AutoGenerateColumns = false;
        dgvData.Columns.Clear();

        dgvData.Columns.Add(new DataGridViewTextBoxColumn
        {
            DataPropertyName = "Address",
            HeaderText = "Address",
            Name = "Address",
            Width = 100
        });

        dgvData.Columns.Add(new DataGridViewTextBoxColumn
        {
            DataPropertyName = "Value",
            HeaderText = "Value",
            Name = "Value",
            Width = 150
        });

        dgvData.DataSource = _monitorTable;

        SetupDeviceStatusTable();
    }

    private void SetupDeviceStatusTable()
    {
        _deviceStatusTable = new DataTable();
        _deviceStatusTable.Columns.Add("Machine", typeof(string));
        _deviceStatusTable.Columns.Add("Protocol", typeof(string));
        _deviceStatusTable.Columns.Add("Status", typeof(string));
        _deviceStatusTable.Columns.Add("LastUpdate", typeof(string));
        _deviceStatusTable.Columns.Add("Points", typeof(int));

        if (dgvDeviceStatus == null) return;
        dgvDeviceStatus.AutoGenerateColumns = false;
        dgvDeviceStatus.Columns.Clear();

        dgvDeviceStatus.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Machine", HeaderText = "Machine", Name = "Machine" });
        dgvDeviceStatus.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Protocol", HeaderText = "Protocol", Name = "Protocol" });
        dgvDeviceStatus.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Status", HeaderText = "Status", Name = "Status" });
        dgvDeviceStatus.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "LastUpdate", HeaderText = "Last Update", Name = "LastUpdate" });
        dgvDeviceStatus.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Points", HeaderText = "Points", Name = "Points" });

        dgvDeviceStatus.CellFormatting += (s, e) =>
        {
            if (dgvDeviceStatus.Columns[e.ColumnIndex].Name == "Status" && e.Value is string status)
            {
                e.CellStyle.ForeColor = status.Contains("Online") ? Color.Green : status.Contains("Disabled") ? Color.Gray : Color.Red;
                e.CellStyle.Font = new Font(dgvDeviceStatus.Font, FontStyle.Bold);
            }
        };

        dgvDeviceStatus.DataSource = _deviceStatusTable;
    }

    private void LoadConnectionSettings()
    {
        cmbProtocol.Text = _configuration["Device:Protocol"] ?? "Modbus-TCP";
        txtHost.Text = _configuration["Device:Host"] ?? "127.0.0.1";
        txtPort.Text = _configuration["Device:Port"] ?? "502";
        txtSerialPort.Text = _configuration["Device:Serial:PortName"] ?? "COM1";
        txtBaudRate.Text = _configuration["Device:Serial:BaudRate"] ?? "9600";
        txtSlaveId.Text = _configuration["Device:Serial:SlaveId"] ?? "1";
        txtPcNode.Text = _configuration["Device:PcNode"] ?? "100";
        txtPollingInterval.Text = _configuration["Device:PollingInterval"] ?? "1000";
    }

    private async void btnApplyConn_Click(object sender, EventArgs e)
    {
        if (!_currentDeviceId.HasValue) return;

        try
        {
            var device = _devices.FirstOrDefault(d => d.Id == _currentDeviceId.Value);
            if (device == null) return;

            device.Protocol = cmbProtocol.Text;
            device.Host = txtHost.Text;
            device.Port = int.TryParse(txtPort.Text, out var p) ? p : 502;
            device.SerialPort = txtSerialPort.Text;
            device.BaudRate = int.TryParse(txtBaudRate.Text, out var b) ? b : 9600;
            device.SlaveId = byte.TryParse(txtSlaveId.Text, out var s) ? s : (byte)1;
            device.PcNode = byte.TryParse(txtPcNode.Text, out var n) ? n : (byte)100;
            device.PollingIntervalMs = int.TryParse(txtPollingInterval.Text, out var i) ? i : 1000;

            await _configRepo.UpdateDeviceAsync(device);
            // 用 _serviceProvider 延後解析，避免在 MainForm 建構時就提早建立 DeviceManagerService
            // (提早建立會搶在 Program.cs 設定 Log.Logger 之前，導致它的 ILogger 永久綁死在空白 Logger 上)
            _serviceProvider.GetRequiredService<DeviceManagerService>().RestartDevice(device.Id);

            MessageBox.Show("Connection settings saved. The device's polling loop is reconnecting with the new settings now.", "Settings Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
            AddLog($"Device {device.MachineId} config updated and reconnecting. Polling: {device.PollingIntervalMs}ms.");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Error saving settings: {ex.Message}", "Save Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async void LoadTopicSettingsAsync()
    {
        var settings = await _configRepo.GetTopicSettingsAsync();
        txtReportTemplate.Text = settings.ReportTemplate;
        txtCommandTemplate.Text = settings.CommandTemplate;
    }

    private async void btnSaveTopics_Click(object sender, EventArgs e)
    {
        string report = txtReportTemplate.Text.Trim();
        string command = txtCommandTemplate.Text.Trim();

        if (string.IsNullOrWhiteSpace(report) || string.IsNullOrWhiteSpace(command))
        {
            MessageBox.Show("Topic 範本不可為空白。");
            return;
        }
        if (!report.Contains("{machineId}") || !command.Contains("{machineId}"))
        {
            MessageBox.Show("Report / Command 範本必須包含 {machineId} 佔位符，否則無法分辨是哪一台機台。");
            return;
        }

        try
        {
            var settings = new TopicSettings
            {
                ReportTemplate = report,
                CommandTemplate = command
            };
            await _configRepo.SaveTopicSettingsAsync(settings);

            MessageBox.Show(
                "Topic 設定已儲存。Report 範本下次發送時立即生效；Command 範本因為是連線時就訂閱好的，需要重開程式才會用新範本重新訂閱。",
                "Topic Settings Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
            AddLog("EAP Topic Settings updated.");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Error saving topic settings: {ex.Message}", "Save Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async void timerUpdate_Tick(object sender, EventArgs e)
    {
        int outboxCount = await _configRepo.GetOutboxCountAsync();
        lblOutboxBuffer.Text = $"Outbox Buffer: {outboxCount} messages pending";

        if (tabControl.SelectedTab == tabMonitor)
        {
            UpdateDeviceStatusGrid();
            UpdateMonitorGrid();
            UpdateActiveAlarms();
            UpdateExpressionDebug();
        }
    }

    private void UpdateExpressionDebug()
    {
        var results = _eventEngine.GetLastEvaluationResults();

        if (dgvExpressionDebug.DataSource == null)
        {
            var dt = new DataTable();
            dt.Columns.Add("Expression Name", typeof(string));
            dt.Columns.Add("Result", typeof(string));
            dgvExpressionDebug.DataSource = dt;
        }

        string deviceFilter = cmbGlobalDeviceFilter.SelectedItem as string ?? "All Devices";

        var table = (DataTable)dgvExpressionDebug.DataSource;
        table.Clear();
        foreach (var kvp in results)
        {
            // Key 格式為 "{machineId}:{eventName}"
            var sepIndex = kvp.Key.IndexOf(':');
            string machineId = sepIndex >= 0 ? kvp.Key[..sepIndex] : kvp.Key;

            if (deviceFilter != "All Devices" && machineId != deviceFilter) continue;

            // 只看單一機台時不再重複顯示機台名稱前綴
            string label = deviceFilter == "All Devices" ? kvp.Key : kvp.Key[(sepIndex + 1)..];
            table.Rows.Add(label, kvp.Value);
        }
    }

    private void UpdateMonitorGrid()
    {
        var allSnapshots = _dataSnapshot.GetAllLatestValues();
        _monitorTable.Clear();

        string deviceFilter = cmbGlobalDeviceFilter.SelectedItem as string ?? "All Devices";

        foreach (var deviceSnapshot in allSnapshots)
        {
            var deviceId = deviceSnapshot.Key;
            var values = deviceSnapshot.Value;
            var deviceName = _devices.FirstOrDefault(d => d.Id == deviceId)?.MachineId ?? deviceId.ToString().Substring(0, 4);

            if (deviceFilter != "All Devices" && deviceName != deviceFilter) continue;

            foreach (var kvp in values)
            {
                string displayValue = kvp.Value switch
                {
                    null => "null",
                    Array arr => "[" + string.Join(", ", arr.Cast<object>()) + "]",
                    _ => kvp.Value.ToString()
                };
                // 只看單一機台時不再重複顯示機台名稱前綴，地址會更好讀
                string addressLabel = deviceFilter == "All Devices" ? $"{deviceName}:{kvp.Key}" : kvp.Key;
                _monitorTable.Rows.Add(addressLabel, displayValue);
            }
        }
    }

    private void UpdateDeviceStatusGrid()
    {
        var allSnapshots = _dataSnapshot.GetAllLatestValues();
        _deviceStatusTable.Clear();

        string deviceFilter = cmbGlobalDeviceFilter.SelectedItem as string ?? "All Devices";

        foreach (var device in _devices)
        {
            if (deviceFilter != "All Devices" && device.MachineId != deviceFilter) continue;

            allSnapshots.TryGetValue(device.Id, out var snapshot);
            var lastUpdate = _dataSnapshot.GetLastUpdateTime(device.Id);
            bool online = lastUpdate.HasValue &&
                (DateTime.UtcNow - lastUpdate.Value).TotalMilliseconds < Math.Max(device.PollingIntervalMs * 3, 5000);
            string lastUpdateText = lastUpdate.HasValue ? lastUpdate.Value.ToLocalTime().ToString("HH:mm:ss") : "-";
            string status = !device.IsEnabled ? "○ Disabled" : (online ? "● Online" : "● Offline");

            _deviceStatusTable.Rows.Add(
                device.MachineId,
                device.Protocol,
                status,
                lastUpdateText,
                snapshot?.Count ?? 0);
        }
    }

    private void PopulateDeviceFilterCombo(ComboBox combo)
    {
        string current = combo.SelectedItem as string ?? "All Devices";
        combo.Items.Clear();
        combo.Items.Add("All Devices");
        foreach (var d in _devices) combo.Items.Add(d.MachineId);

        int idx = combo.Items.IndexOf(current);
        combo.SelectedIndex = idx >= 0 ? idx : 0;
    }

    private async void UpdateActiveAlarms()
    {
        var allAlarms = await _configRepo.GetAlarmsAsync();

        lstAlarms.Items.Clear();
        foreach (var device in _devices)
        {
            var activeIds = _alarmService.GetActiveAlarms(device.Id);
            foreach (var id in activeIds)
            {
                var def = allAlarms.FirstOrDefault(a => a.ALID == id && a.DeviceId == device.Id);
                if (def != null)
                {
                    lstAlarms.Items.Add($"[{device.MachineId}] [ALID:{def.ALID}] {def.AlarmText}");
                }
            }
        }
    }

    private async void btnReloadConfig_Click(object sender, EventArgs e)
    {
        if (!_currentDeviceId.HasValue)
        {
            MessageBox.Show("Please select a device first.");
            return;
        }

        try
        {
            _varBindingSource.EndEdit();
            _eventBindingSource.EndEdit();
            _linkBindingSource.EndEdit();
            _alarmBindingSource.EndEdit();

            await SaveCurrentConfigToDb();
            _eventEngine.ResetCache();
            _alarmService.ResetCache();
            MessageBox.Show("Configuration Saved for this device!", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
            AddLog("System Configuration Updated.");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Error saving configuration: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task SaveCurrentConfigToDb()
    {
        if (!_currentDeviceId.HasValue) return;

        var variables = (System.ComponentModel.BindingList<VariableDefinition>)_varBindingSource.DataSource;
        var events = (System.ComponentModel.BindingList<EventDefinition>)_eventBindingSource.DataSource;
        var links = (System.ComponentModel.BindingList<EventLink>)_linkBindingSource.DataSource;
        var alarms = (System.ComponentModel.BindingList<AlarmDefinition>)_alarmBindingSource.DataSource;

        foreach (var v in variables)
        {
            v.DeviceId = _currentDeviceId.Value;
            if (v.Id == Guid.Empty) { v.Id = Guid.NewGuid(); await _configRepo.AddVariableAsync(v); }
            else await _configRepo.UpdateVariableAsync(v);
        }
        foreach (var ev in events)
        {
            ev.DeviceId = _currentDeviceId.Value;
            if (ev.Id == Guid.Empty) { ev.Id = Guid.NewGuid(); await _configRepo.AddEventAsync(ev); }
            else await _configRepo.UpdateEventAsync(ev);
        }
        foreach (var l in links)
        {
            if (l.Id == Guid.Empty) { l.Id = Guid.NewGuid(); await _configRepo.AddEventLinkAsync(l); }
        }
        foreach (var al in alarms)
        {
            al.DeviceId = _currentDeviceId.Value;
            if (al.Id == Guid.Empty) { al.Id = Guid.NewGuid(); await _configRepo.AddAlarmAsync(al); }
            else await _configRepo.UpdateAlarmAsync(al);
        }
    }

    private async void btnExport_Click(object sender, EventArgs e)
    {
        if (!_currentDeviceId.HasValue)
        {
            MessageBox.Show("請先選取要匯出的機台。");
            return;
        }

        using var sfd = new SaveFileDialog { Filter = "JSON Files|*.json", FileName = "gateway_config.json" };
        if (sfd.ShowDialog() == DialogResult.OK)
        {
            var deviceId = _currentDeviceId.Value;
            var config = new
            {
                Variables = await _configRepo.GetVariablesAsync(deviceId),
                Events = await _configRepo.GetEventsAsync(deviceId),
                Links = await _configRepo.GetEventLinksAsync(),
                Alarms = await _configRepo.GetAlarmsAsync(deviceId)
            };
            var json = System.Text.Json.JsonSerializer.Serialize(config, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            System.IO.File.WriteAllText(sfd.FileName, json);
            MessageBox.Show("Configuration Exported!");
        }
    }

    private async void btnImport_Click(object sender, EventArgs e)
    {
        if (!_currentDeviceId.HasValue)
        {
            MessageBox.Show("請先選取要匯入到哪一台機台。");
            return;
        }

        using var ofd = new OpenFileDialog { Filter = "JSON Files|*.json" };
        if (ofd.ShowDialog() == DialogResult.OK)
        {
            try
            {
                var json = System.IO.File.ReadAllText(ofd.FileName);
                var config = System.Text.Json.JsonSerializer.Deserialize<ConfigPackage>(json);
                if (config != null)
                {
                    var deviceId = _currentDeviceId.Value;
                    // 匯入進來的 Variable/Event/Alarm 一定要綁到目前選取的機台，
                    // 否則 DeviceId 會是空的 Guid，變成沒有任何機台看得到的孤兒資料
                    foreach (var v in config.Variables) { v.Id = Guid.NewGuid(); v.DeviceId = deviceId; await _configRepo.AddVariableAsync(v); }
                    foreach (var ev in config.Events) { ev.Id = Guid.NewGuid(); ev.DeviceId = deviceId; await _configRepo.AddEventAsync(ev); }
                    foreach (var l in config.Links) { l.Id = Guid.NewGuid(); await _configRepo.AddEventLinkAsync(l); }
                    foreach (var al in config.Alarms) { al.Id = Guid.NewGuid(); al.DeviceId = deviceId; await _configRepo.AddAlarmAsync(al); }

                    await OnDeviceSelected();
                    MessageBox.Show("Import Successful!");
                }
            }
            catch (Exception ex) { MessageBox.Show($"Import Failed: {ex.Message}"); }
        }
    }

    private void btnExportLogs_Click(object sender, EventArgs e)
    {
        string logDirectory = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
        if (System.IO.Directory.Exists(logDirectory))
        {
            System.Diagnostics.Process.Start("explorer.exe", logDirectory);
        }
        else
        {
            MessageBox.Show("Logs directory does not exist yet. Please wait for logs to be generated.", "Directory Not Found", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    public void ShowTerminalMessage(string message)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { Invoke(new Action(() => ShowTerminalMessage(message))); } catch { }
            return;
        }

        MessageBox.Show(message, "EAP Terminal Message", MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1, MessageBoxOptions.ServiceNotification);
        AddLog($"Terminal Message Displayed: {message}", "Warning");
    }

    private class ConfigPackage
    {
        public List<VariableDefinition> Variables { get; set; } = new();
        public List<EventDefinition> Events { get; set; } = new();
        public List<EventLink> Links { get; set; } = new();
        public List<AlarmDefinition> Alarms { get; set; } = new();
    }

}
