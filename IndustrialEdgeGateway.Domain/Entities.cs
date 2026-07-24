using System;

namespace IndustrialEdgeGateway.Domain.Entities;

public class DeviceDefinition
{
    public Guid Id { get; set; }
    public string MachineId { get; set; } = string.Empty;
    public string Site { get; set; } = "LOCAL";
    public string Protocol { get; set; } = "Mock"; // Modbus, McProtocol, OmronFins, etc.
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 502;
    public string? SerialPort { get; set; }
    public int? BaudRate { get; set; }
    public byte? SlaveId { get; set; }
    public byte? PcNode { get; set; }
    public int PollingIntervalMs { get; set; } = 1000;
    public bool IsEnabled { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class VariableDefinition
{
    public Guid Id { get; set; }
    public Guid DeviceId { get; set; } // Link to Device
    public int VID { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string DataType { get; set; } = "INT"; // BOOL, INT, FLOAT
    public bool IsTraceItem { get; set; } = false; 
    public bool IsRecipeItem { get; set; } = false; 
    public double Scale { get; set; } = 1.0;
    public double Offset { get; set; } = 0.0;
}

public class EventDefinition
{
    public Guid Id { get; set; }
    public Guid DeviceId { get; set; } // Link to Device
    public int CEID { get; set; }
    public string Name { get; set; } = string.Empty;
    public string MsgType { get; set; } = "EventReport"; 
    public string TriggerExpression { get; set; } = string.Empty;
    public int CooldownMs { get; set; } = 1000;
}

public class EventLink
{
    public Guid Id { get; set; }
    public int CEID { get; set; }
    public int VID { get; set; }
}

public class AlarmDefinition
{
    public Guid Id { get; set; }
    public Guid DeviceId { get; set; } // Link to Device
    public int ALID { get; set; }
    public string Name { get; set; } = string.Empty;
    public string AlarmText { get; set; } = string.Empty;
    public string TriggerExpression { get; set; } = string.Empty;
    public int AlarmCode { get; set; } 
    public int CooldownMs { get; set; } = 1000;
}

public enum OutboxStatus
{
    Pending,
    Sent,
    Failed
}

public class OutboxMessage
{
    public Guid Id { get; set; }
    public string Topic { get; set; } = string.Empty;
    public string Payload { get; set; } = string.Empty;
    public OutboxStatus Status { get; set; } = OutboxStatus.Pending;
    public int RetryCount { get; set; } = 0;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SentAt { get; set; }
}

public class DeviceLog
{
    public Guid Id { get; set; }
    public string MachineId { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Level { get; set; } = "Info";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// 對接 EAP 的 MQTT Topic 範本設定。全系統只會有一筆（單行設定），可在 UI 上編輯。
/// 範本字串可包含 {machineId} 佔位符；站點等其他字面字直接寫在範本裡即可。
/// </summary>
public class TopicSettings
{
    public Guid Id { get; set; }
    public string ReportTemplate { get; set; } = IndustrialEdgeGateway.Domain.Mqtt.EapTopics.DefaultReportTemplate;
    public string CommandTemplate { get; set; } = IndustrialEdgeGateway.Domain.Mqtt.EapTopics.DefaultCommandTemplate;
}
