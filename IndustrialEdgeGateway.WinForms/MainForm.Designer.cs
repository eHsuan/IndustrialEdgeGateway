namespace IndustrialEdgeGateway.WinForms;

partial class MainForm
{
    private System.ComponentModel.IContainer components = null;

    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null))
        {
            components.Dispose();
        }
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        tabControl = new TabControl();
        tabMonitor = new TabPage();
        tabConfig = new TabPage();

        // Initialize Shared Controls
        lblTitle = new Label();
        grpComm = new GroupBox();
        lblOutboxBuffer = new Label();
        dgvDeviceStatus = new DataGridView();
        cmbGlobalDeviceFilter = new ComboBox();

        // Initialize Monitoring Controls
        grpLogic = new GroupBox();
        dgvExpressionDebug = new DataGridView();
        dgvData = new DataGridView();
        lstLogs = new ListBox();
        cmbLogLevel = new ComboBox();
        txtLogSearch = new TextBox();
        lstAlarms = new ListBox();

        // Initialize Config Controls
        dgvVariables = new DataGridView();
        dgvEvents = new DataGridView();
        dgvEventLinks = new DataGridView();
        dgvAlarmsConfig = new DataGridView();
        btnReloadConfig = new Button();
        btnExport = new Button();
        btnImport = new Button();
        btnExportLogs = new Button();
        btnDelVariable = new Button();
        btnDelEvent = new Button();
        btnBatchAddEventLink = new Button();
        btnDelEventLink = new Button();
        btnDelAlarm = new Button();
        grpConn = new GroupBox();
        lblProtocol = new Label();
        cmbProtocol = new ComboBox();
        lblHost = new Label();
        txtHost = new TextBox();
        lblPort = new Label();
        txtPort = new TextBox();
        lblSerialPort = new Label();
        txtSerialPort = new TextBox();
        lblBaudRate = new Label();
        txtBaudRate = new TextBox();
        lblSlaveId = new Label();
        txtSlaveId = new TextBox();
        lblPcNode = new Label();
        txtPcNode = new TextBox();
        lblPollingInterval = new Label();
        txtPollingInterval = new TextBox();
        btnApplyConn = new Button();
        lblStatusHint = new Label();
        lblRecipeHint = new Label();
        lblMiscHint = new Label();

        grpTopics = new GroupBox();
        lblReportTemplate = new Label();
        txtReportTemplate = new TextBox();
        lblCommandTemplate = new Label();
        txtCommandTemplate = new TextBox();
        btnSaveTopics = new Button();
        lblTopicHint = new Label();

        timerUpdate = new System.Windows.Forms.Timer(components);

        tabControl.Dock = DockStyle.Fill;
        tabControl.Controls.Add(tabMonitor);
        tabControl.Controls.Add(tabConfig);

        // ==========================================
        // --- tabMonitor Layout ---
        // ==========================================
        TableLayoutPanel layoutMonitorBase = new TableLayoutPanel();
        layoutMonitorBase.Dock = DockStyle.Fill;
        layoutMonitorBase.ColumnCount = 2;
        layoutMonitorBase.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
        layoutMonitorBase.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70F));
        layoutMonitorBase.RowCount = 3;
        layoutMonitorBase.RowStyles.Add(new RowStyle(SizeType.Absolute, 190F));
        layoutMonitorBase.RowStyles.Add(new RowStyle(SizeType.Percent, 70F));
        layoutMonitorBase.RowStyles.Add(new RowStyle(SizeType.Percent, 30F));

        lblTitle.Text = "Industrial Edge Gateway - Enterprise Console v1.5";
        lblTitle.Font = new Font("Segoe UI", 14F, FontStyle.Bold);
        lblTitle.Dock = DockStyle.Fill;
        lblTitle.TextAlign = ContentAlignment.MiddleLeft;
        lblTitle.AutoEllipsis = true;

        // 單一全域「篩選機台」下拉選單，同時控制 Edge Logic Tracking / PLC Snapshot / System Logs 三個面板，
        // 避免每個面板各自一個篩選器造成使用者混亂
        Panel titleArea = new Panel { Dock = DockStyle.Fill };
        FlowLayoutPanel deviceFilterBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 32 };
        cmbGlobalDeviceFilter.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbGlobalDeviceFilter.Items.Add("All Devices");
        cmbGlobalDeviceFilter.SelectedIndex = 0;
        cmbGlobalDeviceFilter.Width = 160;
        deviceFilterBar.Controls.AddRange(new Control[] { new Label { Text = "篩選機台:", AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(0, 8, 0, 0) }, cmbGlobalDeviceFilter });
        titleArea.Controls.Add(lblTitle);
        titleArea.Controls.Add(deviceFilterBar);

        grpComm.Text = "Device Status (Per-PLC)";
        grpComm.Dock = DockStyle.Fill;
        lblOutboxBuffer.Text = "Outbox Buffer: 0 messages pending";
        lblOutboxBuffer.Dock = DockStyle.Top;
        lblOutboxBuffer.AutoSize = false;
        lblOutboxBuffer.Height = 22;
        lblOutboxBuffer.TextAlign = ContentAlignment.MiddleLeft;
        dgvDeviceStatus.Dock = DockStyle.Fill;
        dgvDeviceStatus.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        dgvDeviceStatus.ReadOnly = true;
        dgvDeviceStatus.AllowUserToAddRows = false;
        dgvDeviceStatus.AllowUserToDeleteRows = false;
        grpComm.Controls.Add(dgvDeviceStatus);
        grpComm.Controls.Add(lblOutboxBuffer);

        TableLayoutPanel layoutDataArea = new TableLayoutPanel();
        layoutDataArea.Dock = DockStyle.Fill;
        layoutDataArea.RowCount = 2;
        layoutDataArea.RowStyles.Add(new RowStyle(SizeType.Percent, 30F));
        layoutDataArea.RowStyles.Add(new RowStyle(SizeType.Percent, 70F));

        grpLogic.Text = "Edge Logic Tracking";
        grpLogic.Dock = DockStyle.Fill;
        dgvExpressionDebug.Dock = DockStyle.Fill;
        dgvExpressionDebug.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grpLogic.Controls.Add(dgvExpressionDebug);

        GroupBox grpSnapshot = new GroupBox { Text = "PLC Snapshot", Dock = DockStyle.Fill };
        dgvData.Dock = DockStyle.Fill;
        dgvData.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grpSnapshot.Controls.Add(dgvData);
        layoutDataArea.Controls.Add(grpLogic, 0, 0);
        layoutDataArea.Controls.Add(grpSnapshot, 0, 1);

        TableLayoutPanel layoutLogArea = new TableLayoutPanel();
        layoutLogArea.Dock = DockStyle.Fill;
        layoutLogArea.RowCount = 2;
        layoutLogArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 45F));
        layoutLogArea.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        FlowLayoutPanel logTools = new FlowLayoutPanel { Dock = DockStyle.Fill };
        cmbLogLevel.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbLogLevel.Items.AddRange(new object[] { "All Levels", "Info", "Warning", "Error", "Security" });
        cmbLogLevel.SelectedIndex = 0;
        txtLogSearch.PlaceholderText = "Search...";
        logTools.Controls.AddRange(new Control[] { new Label { Text = "Filter:", AutoSize = true }, cmbLogLevel, txtLogSearch });

        GroupBox grpLogs = new GroupBox { Text = "System Logs", Dock = DockStyle.Fill };
        lstLogs.Dock = DockStyle.Fill;
        lstLogs.Font = new Font("Consolas", 10F);
        grpLogs.Controls.Add(lstLogs);
        layoutLogArea.Controls.Add(logTools, 0, 0);
        layoutLogArea.Controls.Add(grpLogs, 0, 1);

        GroupBox grpAlarmsArea = new GroupBox { Text = "ACTIVE ALARMS", Dock = DockStyle.Fill };
        lstAlarms.Dock = DockStyle.Fill;
        lstAlarms.Font = new Font("Consolas", 11F, FontStyle.Bold);
        lstAlarms.ForeColor = Color.Red;
        grpAlarmsArea.Controls.Add(lstAlarms);

        layoutMonitorBase.Controls.Add(titleArea, 0, 0);
        layoutMonitorBase.Controls.Add(grpComm, 1, 0);
        layoutMonitorBase.Controls.Add(layoutDataArea, 0, 1);
        layoutMonitorBase.Controls.Add(layoutLogArea, 1, 1);
        layoutMonitorBase.Controls.Add(grpAlarmsArea, 0, 2);
        layoutMonitorBase.SetColumnSpan(grpAlarmsArea, 2);

        tabMonitor.Controls.Add(layoutMonitorBase);
        tabMonitor.Text = "Real-time Monitoring";

        // ==========================================
        // --- tabConfig Layout ---
        // ==========================================
        TableLayoutPanel layoutConfigBase = new TableLayoutPanel();
        layoutConfigBase.Dock = DockStyle.Fill;
        layoutConfigBase.ColumnCount = 1;
        layoutConfigBase.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layoutConfigBase.RowCount = 4;
        layoutConfigBase.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layoutConfigBase.RowStyles.Add(new RowStyle(SizeType.Absolute, 60F));
        layoutConfigBase.RowStyles.Add(new RowStyle(SizeType.Absolute, 180F));
        layoutConfigBase.RowStyles.Add(new RowStyle(SizeType.Absolute, 140F));

        TableLayoutPanel layoutGrids = new TableLayoutPanel();
        layoutGrids.Dock = DockStyle.Fill;
        layoutGrids.ColumnCount = 2;
        layoutGrids.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        layoutGrids.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        layoutGrids.RowCount = 2;
        layoutGrids.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        layoutGrids.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));

        GroupBox g1 = new GroupBox { Text = "Variable Definitions (VID)", Dock = DockStyle.Fill };
        dgvVariables.Dock = DockStyle.Fill; dgvVariables.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        FlowLayoutPanel g1Btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 34 };
        btnDelVariable.Text = "- Delete Selected"; btnDelVariable.Size = new Size(140, 28); btnDelVariable.ForeColor = Color.Red;
        btnDelVariable.Click += btnDelVariable_Click;
        g1Btns.Controls.Add(btnDelVariable);
        g1.Controls.Add(dgvVariables);
        g1.Controls.Add(g1Btns);

        GroupBox g2 = new GroupBox { Text = "Event Definitions (CEID)", Dock = DockStyle.Fill };
        dgvEvents.Dock = DockStyle.Fill; dgvEvents.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        FlowLayoutPanel g2Btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 34 };
        btnDelEvent.Text = "- Delete Selected"; btnDelEvent.Size = new Size(140, 28); btnDelEvent.ForeColor = Color.Red;
        btnDelEvent.Click += btnDelEvent_Click;
        g2Btns.Controls.Add(btnDelEvent);
        g2.Controls.Add(dgvEvents);
        g2.Controls.Add(g2Btns);

        GroupBox g3 = new GroupBox { Text = "Event Links", Dock = DockStyle.Fill };
        dgvEventLinks.Dock = DockStyle.Fill; dgvEventLinks.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        FlowLayoutPanel g3Btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 34 };
        btnBatchAddEventLink.Text = "+ Batch Add VIDs"; btnBatchAddEventLink.Size = new Size(140, 28);
        btnBatchAddEventLink.Click += btnBatchAddLink_Click;
        btnDelEventLink.Text = "- Delete Selected"; btnDelEventLink.Size = new Size(140, 28); btnDelEventLink.ForeColor = Color.Red;
        btnDelEventLink.Click += btnDelEventLink_Click;
        g3Btns.Controls.Add(btnBatchAddEventLink);
        g3Btns.Controls.Add(btnDelEventLink);
        g3.Controls.Add(dgvEventLinks);
        g3.Controls.Add(g3Btns);

        GroupBox g4 = new GroupBox { Text = "Alarm Definitions (ALID)", Dock = DockStyle.Fill };
        dgvAlarmsConfig.Dock = DockStyle.Fill; dgvAlarmsConfig.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        FlowLayoutPanel g4Btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 34 };
        btnDelAlarm.Text = "- Delete Selected"; btnDelAlarm.Size = new Size(140, 28); btnDelAlarm.ForeColor = Color.Red;
        btnDelAlarm.Click += btnDelAlarm_Click;
        g4Btns.Controls.Add(btnDelAlarm);
        g4.Controls.Add(dgvAlarmsConfig);
        g4.Controls.Add(g4Btns);

        layoutGrids.Controls.Add(g1, 0, 0);
        layoutGrids.Controls.Add(g2, 1, 0);
        layoutGrids.Controls.Add(g3, 0, 1);
        layoutGrids.Controls.Add(g4, 1, 1);

        FlowLayoutPanel cfgBtns = new FlowLayoutPanel { Dock = DockStyle.Fill };
        btnReloadConfig.Text = "Save PLC All Config"; btnReloadConfig.Size = new Size(200, 45); btnReloadConfig.BackColor = Color.LightGreen;
        btnReloadConfig.Click += btnReloadConfig_Click;
        btnExport.Text = "Export JSON"; btnExport.Size = new Size(130, 45);
        btnExport.Click += btnExport_Click;
        btnImport.Text = "Import JSON"; btnImport.Size = new Size(130, 45);
        btnImport.Click += btnImport_Click;
        btnExportLogs.Text = "Open Logs Folder"; btnExportLogs.Size = new Size(150, 45);
        btnExportLogs.Click += btnExportLogs_Click;
        cfgBtns.Controls.AddRange(new Control[] { btnReloadConfig, btnExport, btnImport, btnExportLogs });

        grpConn.Text = "Connection Settings";
        grpConn.Dock = DockStyle.Fill;
        TableLayoutPanel connRoot = new TableLayoutPanel { Dock = DockStyle.Fill };
        connRoot.RowCount = 2;
        connRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 60F));
        connRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 40F));

        FlowLayoutPanel fields = new FlowLayoutPanel { Dock = DockStyle.Fill };
        btnApplyConn.Text = "Save Settings"; btnApplyConn.Size = new Size(150, 30); btnApplyConn.BackColor = SystemColors.ActiveCaption;
        btnApplyConn.Click += btnApplyConn_Click;

        lblProtocol.Text = "Proto:"; lblProtocol.AutoSize = true;
        lblHost.Text = "Host:"; lblHost.AutoSize = true;
        lblPort.Text = "Port:"; lblPort.AutoSize = true;
        lblSerialPort.Text = "COM:"; lblSerialPort.AutoSize = true;
        lblBaudRate.Text = "Baud:"; lblBaudRate.AutoSize = true;
        lblSlaveId.Text = "ID:"; lblSlaveId.AutoSize = true;
        lblPcNode.Text = "Node:"; lblPcNode.AutoSize = true;
        lblPollingInterval.Text = "Poll:"; lblPollingInterval.AutoSize = true;

        fields.Controls.AddRange(new Control[] {
            lblProtocol, cmbProtocol, lblHost, txtHost, lblPort, txtPort,
            lblSerialPort, txtSerialPort, lblBaudRate, txtBaudRate,
            lblSlaveId, txtSlaveId, lblPcNode, txtPcNode,
            lblPollingInterval, txtPollingInterval, btnApplyConn
        });

        FlowLayoutPanel hints = new FlowLayoutPanel { Dock = DockStyle.Fill };
        lblStatusHint.AutoSize = true; lblStatusHint.ForeColor = Color.Blue;
        lblRecipeHint.AutoSize = true; lblRecipeHint.ForeColor = Color.Blue;
        lblMiscHint.AutoSize = true; lblMiscHint.ForeColor = Color.DarkGreen;
        hints.Controls.AddRange(new Control[] { lblStatusHint, lblRecipeHint, lblMiscHint });

        connRoot.Controls.Add(fields, 0, 0);
        connRoot.Controls.Add(hints, 0, 1);
        grpConn.Controls.Clear();
        grpConn.Controls.Add(connRoot);

        // --- EAP Topic Settings (全域，不分機台) ---
        grpTopics.Text = "EAP Topic Settings (進階)";
        grpTopics.Dock = DockStyle.Fill;

        TableLayoutPanel topicGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3 };
        topicGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130F));
        topicGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        topicGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
        topicGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
        topicGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblReportTemplate.Text = "Report Topic:"; lblReportTemplate.AutoSize = true; lblReportTemplate.Anchor = AnchorStyles.Left;
        lblCommandTemplate.Text = "Command Topic:"; lblCommandTemplate.AutoSize = true; lblCommandTemplate.Anchor = AnchorStyles.Left;
        txtReportTemplate.Dock = DockStyle.Fill;
        txtCommandTemplate.Dock = DockStyle.Fill;

        topicGrid.Controls.Add(lblReportTemplate, 0, 0);
        topicGrid.Controls.Add(txtReportTemplate, 1, 0);
        topicGrid.Controls.Add(lblCommandTemplate, 0, 1);
        topicGrid.Controls.Add(txtCommandTemplate, 1, 1);

        FlowLayoutPanel topicBtnRow = new FlowLayoutPanel { Dock = DockStyle.Fill };
        btnSaveTopics.Text = "Save Topic Settings"; btnSaveTopics.Size = new Size(160, 30); btnSaveTopics.BackColor = SystemColors.ActiveCaption;
        btnSaveTopics.Click += btnSaveTopics_Click;
        lblTopicHint.AutoSize = true; lblTopicHint.ForeColor = Color.DarkGreen; lblTopicHint.Margin = new Padding(10, 8, 0, 0);
        lblTopicHint.Text = "可用佔位符: {machineId}（名稱會自動帶入Device設定的名稱）　|　Report 範本即時生效；Command 範本需重開程式才會重新訂閱";
        topicBtnRow.Controls.Add(btnSaveTopics);
        topicBtnRow.Controls.Add(lblTopicHint);
        topicGrid.Controls.Add(topicBtnRow, 0, 2);
        topicGrid.SetColumnSpan(topicBtnRow, 2);

        grpTopics.Controls.Add(topicGrid);

        layoutConfigBase.Controls.Add(layoutGrids, 0, 0);
        layoutConfigBase.Controls.Add(cfgBtns, 0, 1);
        layoutConfigBase.Controls.Add(grpConn, 0, 2);
        layoutConfigBase.Controls.Add(grpTopics, 0, 3);
        tabConfig.Controls.Add(layoutConfigBase);
        tabConfig.Text = "System Configuration";

        // --- Form Main Settings ---
        this.AutoScaleDimensions = new SizeF(96F, 96F);
        this.AutoScaleMode = AutoScaleMode.Dpi;
        this.ClientSize = new Size(1400, 900);
        this.Controls.Add(tabControl);
        this.Name = "MainForm";
        this.Text = "Industrial Edge Gateway - Enterprise Console v1.5";

        timerUpdate.Enabled = true;
        timerUpdate.Interval = 1000;
        timerUpdate.Tick += timerUpdate_Tick;

        tabConfig.ResumeLayout(false);
        tabMonitor.ResumeLayout(false);
        tabControl.ResumeLayout(false);
        this.ResumeLayout(false);
    }

    private System.Windows.Forms.TabControl tabControl;
    private System.Windows.Forms.TabPage tabMonitor;
    private System.Windows.Forms.TabPage tabConfig;
    private System.Windows.Forms.Label lblTitle;
    private System.Windows.Forms.GroupBox grpComm;
    private System.Windows.Forms.Label lblOutboxBuffer;
    private System.Windows.Forms.DataGridView dgvDeviceStatus;
    private System.Windows.Forms.GroupBox grpLogic;
    private System.Windows.Forms.DataGridView dgvExpressionDebug;
    private System.Windows.Forms.ListBox lstLogs;
    private System.Windows.Forms.ComboBox cmbLogLevel;
    private System.Windows.Forms.ComboBox cmbGlobalDeviceFilter;
    private System.Windows.Forms.TextBox txtLogSearch;
    private System.Windows.Forms.DataGridView dgvData;
    private System.Windows.Forms.ListBox lstAlarms;
    private System.Windows.Forms.DataGridView dgvVariables;
    private System.Windows.Forms.DataGridView dgvEvents;
    private System.Windows.Forms.DataGridView dgvEventLinks;
    private System.Windows.Forms.DataGridView dgvAlarmsConfig;
    private System.Windows.Forms.Button btnReloadConfig;
    private System.Windows.Forms.Button btnExport;
    private System.Windows.Forms.Button btnImport;
    private System.Windows.Forms.Button btnExportLogs;
    private System.Windows.Forms.Button btnDelVariable;
    private System.Windows.Forms.Button btnDelEvent;
    private System.Windows.Forms.Button btnBatchAddEventLink;
    private System.Windows.Forms.Button btnDelEventLink;
    private System.Windows.Forms.Button btnDelAlarm;
    private System.Windows.Forms.GroupBox grpConn;
    private System.Windows.Forms.Label lblProtocol;
    private System.Windows.Forms.ComboBox cmbProtocol;
    private System.Windows.Forms.Label lblHost;
    private System.Windows.Forms.TextBox txtHost;
    private System.Windows.Forms.Label lblPort;
    private System.Windows.Forms.TextBox txtPort;
    private System.Windows.Forms.Label lblSerialPort;
    private System.Windows.Forms.TextBox txtSerialPort;
    private System.Windows.Forms.Label lblBaudRate;
    private System.Windows.Forms.TextBox txtBaudRate;
    private System.Windows.Forms.Label lblSlaveId;
    private System.Windows.Forms.TextBox txtSlaveId;
    private System.Windows.Forms.Label lblPcNode;
    private System.Windows.Forms.TextBox txtPcNode;
    private System.Windows.Forms.Label lblPollingInterval;
    private System.Windows.Forms.TextBox txtPollingInterval;
    private System.Windows.Forms.Button btnApplyConn;
    private System.Windows.Forms.Label lblStatusHint;
    private System.Windows.Forms.Label lblRecipeHint;
    private System.Windows.Forms.Label lblMiscHint;
    private System.Windows.Forms.GroupBox grpTopics;
    private System.Windows.Forms.Label lblReportTemplate;
    private System.Windows.Forms.TextBox txtReportTemplate;
    private System.Windows.Forms.Label lblCommandTemplate;
    private System.Windows.Forms.TextBox txtCommandTemplate;
    private System.Windows.Forms.Button btnSaveTopics;
    private System.Windows.Forms.Label lblTopicHint;
    private System.Windows.Forms.Timer timerUpdate;
}
