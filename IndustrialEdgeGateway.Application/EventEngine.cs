using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using Newtonsoft.Json;
using System.Threading.Tasks;
using IndustrialEdgeGateway.Application.Expressions;
using IndustrialEdgeGateway.Domain.Entities;
using IndustrialEdgeGateway.Domain.Interfaces;
using IndustrialEdgeGateway.Domain.Mqtt;
using Microsoft.Extensions.Logging;
using Protocol.Core.Messages;
using Protocol.Core.Enums;

namespace IndustrialEdgeGateway.Application.Services;

public class EventEngine
{
    private readonly IConfigRepository _configRepo;
    private readonly IOutboxRepository _outboxRepo;
    private readonly ExpressionParser _parser;
    private readonly ILogger<EventEngine> _logger;
    
    private readonly IMetricsService _metrics;
    private readonly AlarmService _alarmService;
    
    // Per Device State
    private ConcurrentDictionary<Guid, Dictionary<string, object>> _previousStates = new();
    private ConcurrentDictionary<Guid, Dictionary<int, DateTime>> _cooldownsPerDevice = new();
    // Key 必須包含 DeviceId：EventEngine 是 Singleton，多台機台的輪詢迴圈會平行呼叫，
    // 不同機台可能各自定義同一個 CEID 但 TriggerExpression 不同，只用 CEID 當 key 會互相覆蓋編譯結果。
    // 改用 ConcurrentDictionary 是因為每台裝置在自己的執行緒上同時呼叫，原本的 Dictionary 不是執行緒安全的。
    private ConcurrentDictionary<(Guid DeviceId, int CEID), IExpressionNode> _compiledExpressions = new();
    private ConcurrentDictionary<string, string> _lastEvaluationResults = new();
    
    // Per Device Status
    private ConcurrentDictionary<Guid, string> _lastMachineStatuses = new();

    public ConcurrentDictionary<string, string> GetLastEvaluationResults() => _lastEvaluationResults;

    public EventEngine(
        IConfigRepository configRepo,
        IOutboxRepository outboxRepo,
        ExpressionParser parser,
        IMetricsService metrics,
        AlarmService alarmService,
        ILogger<EventEngine> logger)
    {
        _configRepo = configRepo;
        _outboxRepo = outboxRepo;
        _parser = parser;
        _metrics = metrics;
        _alarmService = alarmService;
        _logger = logger;
    }

    public void ResetCache()
    {
        _compiledExpressions.Clear();
        _logger.LogInformation("Event Engine Expression Cache Reset.");
    }

    /// <summary>裝置被刪除時呼叫，清掉這台機台在記憶體裡累積的所有狀態，避免長期累積洩漏</summary>
    public void ClearDeviceState(Guid deviceId)
    {
        _previousStates.TryRemove(deviceId, out _);
        _cooldownsPerDevice.TryRemove(deviceId, out _);
        _lastMachineStatuses.TryRemove(deviceId, out _);

        foreach (var key in _compiledExpressions.Keys.Where(k => k.DeviceId == deviceId).ToList())
        {
            _compiledExpressions.TryRemove(key, out _);
        }

        _alarmService.ClearDeviceState(deviceId);
    }

    public async Task ProcessSnapshotAsync(Guid deviceId, string machineId, Dictionary<string, object> currentSnapshot)
    {
        var events = await _configRepo.GetEventsAsync(deviceId);
        var links = await _configRepo.GetEventLinksAsync();
        var variables = (await _configRepo.GetVariablesAsync(deviceId)).ToList();
        var topicSettings = await _configRepo.GetTopicSettingsAsync();

        _previousStates.TryGetValue(deviceId, out var previousState);
        previousState ??= new Dictionary<string, object>();

        // 1. 偵測機台狀態變化 (MachineStatus)
        await DetectStatusChangeAsync(deviceId, machineId, variables, currentSnapshot, topicSettings);

        // 2. Process Alarms First
        await _alarmService.ProcessSnapshotAsync(deviceId, machineId, currentSnapshot, previousState);

        var cooldowns = _cooldownsPerDevice.GetOrAdd(deviceId, _ => new Dictionary<int, DateTime>());

        foreach (var ev in events)
        {
            // Compile if not cached
            var cacheKey = (deviceId, ev.CEID);
            if (!_compiledExpressions.TryGetValue(cacheKey, out var node))
            {
                node = _parser.Parse(ev.TriggerExpression);
                _compiledExpressions[cacheKey] = node;
            }

            // Check Cooldown
            if (cooldowns.TryGetValue(ev.CEID, out var lastTrigger) && 
                (DateTime.UtcNow - lastTrigger).TotalMilliseconds < ev.CooldownMs)
            {
                continue;
            }

            // Evaluate
            try
            {
                bool triggered = node.Evaluate(currentSnapshot, previousState);
                _lastEvaluationResults[$"{machineId}:{ev.Name}"] = triggered ? "TRUE" : "FALSE";

                if (triggered)
                {
                    _logger.LogInformation("[{MachineId}] Event Triggered: {CEID} ({Name})", machineId, ev.CEID, ev.Name);
                    cooldowns[ev.CEID] = DateTime.UtcNow;
                    _metrics.IncrementEventTriggered();

                    await CreateOutboxMessageAsync(machineId, ev, links, variables, currentSnapshot, topicSettings);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error evaluating event {CEID} for {MachineId}", ev.CEID, machineId);
            }
        }

        _previousStates[deviceId] = new Dictionary<string, object>(currentSnapshot);
    }

    private string FormatValue(object? val)
    {
        if (val == null) return "0";
        if (val is Array arr)
        {
            return "[" + string.Join(", ", arr.Cast<object>()) + "]";
        }
        return val.ToString() ?? "0";
    }

    private async Task DetectStatusChangeAsync(Guid deviceId, string machineId, List<VariableDefinition> variables, Dictionary<string, object> snapshot, TopicSettings topicSettings)
    {
        var vDef = variables.FirstOrDefault(v => v.Name.Equals("MachineStatus", StringComparison.OrdinalIgnoreCase));
        if (vDef == null) return;

        if (snapshot.TryGetValue(vDef.Address, out var objVal) && objVal != null)
        {
            string currentStatus = FormatValue(objVal);
            
            _lastMachineStatuses.TryGetValue(deviceId, out var lastStatus);
            lastStatus ??= "";

            // 第一次執行或狀態發生變化
            if (lastStatus != "" && lastStatus != currentStatus)
            {
                _logger.LogInformation("[{MachineId}] Status Changed: {Old} -> {New}", machineId, lastStatus, currentStatus);
                
                var report = new StatusChangeReportMessage
                {
                    TransactionID = Guid.NewGuid().ToString().Substring(0, 8).ToUpper(),
                    CMD = CommandType.StatusChangeReport,
                    Date = DateTime.Now.ToString("yyyyMMddHHmmss"),
                    Machine = machineId,
                    OldStatus = lastStatus,
                    NewStatus = currentStatus
                };

                var topic = EapTopics.Build(topicSettings.ReportTemplate, machineId);
                await _outboxRepo.AddAsync(new OutboxMessage
                {
                    Id = Guid.NewGuid(),
                    Topic = topic,
                    Payload = JsonConvert.SerializeObject(report),
                    Status = OutboxStatus.Pending,
                    CreatedAt = DateTime.UtcNow
                });
            }

            _lastMachineStatuses[deviceId] = currentStatus;
        }
    }

    private async Task CreateOutboxMessageAsync(
        string machineId,
        EventDefinition ev,
        IEnumerable<EventLink> links,
        IEnumerable<VariableDefinition> variables,
        Dictionary<string, object> snapshot,
        TopicSettings topicSettings)
    {
        var eventVids = links.Where(l => l.CEID == ev.CEID).Select(l => l.VID).ToList();
        var vidValues = new Dictionary<string, string>(); // Name -> Value (for header fields)
        var vidToValue = new Dictionary<string, string>(); // VID -> Value (for Parameter lists)

        // Create a case-insensitive lookup for the snapshot
        var lookup = snapshot.ToDictionary(k => k.Key.ToUpper().Trim(), v => v.Value);

        foreach (var vid in eventVids)
        {
            var vDef = variables.FirstOrDefault(v => v.VID == vid);
            if (vDef != null)
            {
                string addrKey = vDef.Address.ToUpper().Trim();
                string formatted = lookup.TryGetValue(addrKey, out var val) ? FormatValue(val) : "0";
                
                vidValues[vDef.Name] = formatted;
                vidToValue[vDef.VID.ToString()] = formatted;
            }
        }

        object messageToSend;

        switch (ev.MsgType)
        {
            case "TrackInReq":
                messageToSend = new TrackInReqMessage
                {
                    TransactionID = Guid.NewGuid().ToString(),
                    CMD = CommandType.TrackInReq,
                    Date = DateTime.Now.ToString("yyyyMMddHHmmss"),
                    Machine = machineId,
                    MaterialID = vidValues.GetValueOrDefault("MaterialID", "UNKNOWN"),
                    CassetteID = vidValues.GetValueOrDefault("CassetteID", "N/A"),
                    WorkOrder = vidValues.GetValueOrDefault("WorkOrder", "N/A"),
                    UserID = vidValues.GetValueOrDefault("UserID", "N/A"),
                    ToolingID = vidValues.GetValueOrDefault("ToolingID", "N/A"),
                    PanelID = vidValues.GetValueOrDefault("PanelID", "N/A"),
                    Qty = vidValues.GetValueOrDefault("Qty", "1")
                };
                break;

            case "TrackOutReq":
                messageToSend = new TrackOutReqMessage
                {
                    TransactionID = Guid.NewGuid().ToString(),
                    CMD = CommandType.TrackOutReq,
                    Date = DateTime.Now.ToString("yyyyMMddHHmmss"),
                    Machine = machineId,
                    MaterialID = vidValues.GetValueOrDefault("MaterialID", "UNKNOWN"),
                    CassetteID = vidValues.GetValueOrDefault("CassetteID", "N/A"),
                    WorkOrder = vidValues.GetValueOrDefault("WorkOrder", "N/A"),
                    UserID = vidValues.GetValueOrDefault("UserID", "N/A"),
                    ToolingID = vidValues.GetValueOrDefault("ToolingID", "N/A"),
                    PanelID = vidValues.GetValueOrDefault("PanelID", "N/A"),
                    Qty = vidValues.GetValueOrDefault("Qty", "1"),
                    Result = vidValues.GetValueOrDefault("Result", "PASS"),
                    NGCode = vidValues.GetValueOrDefault("NGCode", "")
                };
                break;

            case "ProcessData":
                var headerNames = new[] { "UserID", "MaterialID", "CassetteID", "WorkOrder", "RecipeID", "Result", "ProcessTime" };
                messageToSend = new ProcessDataReportMessage
                {
                    TransactionID = Guid.NewGuid().ToString(),
                    CMD = CommandType.ProcessDataReport,
                    Date = DateTime.Now.ToString("yyyyMMddHHmmss"),
                    Machine = machineId,
                    UserID = vidValues.GetValueOrDefault("UserID", "N/A"),
                    MaterialID = vidValues.GetValueOrDefault("MaterialID", "UNKNOWN"),
                    CassetteID = vidValues.GetValueOrDefault("CassetteID", "N/A"),
                    WorkOrder = vidValues.GetValueOrDefault("WorkOrder", "N/A"),
                    RecipeID = vidValues.GetValueOrDefault("RecipeID", "N/A"),
                    Result = vidValues.GetValueOrDefault("Result", "PASS"),
                    ProcessTime = vidValues.GetValueOrDefault("ProcessTime", "0"),
                    ProcessData = vidToValue
                        .Where(kv => {
                            var v = variables.FirstOrDefault(x => x.VID.ToString() == kv.Key);
                            return v != null && !headerNames.Contains(v.Name);
                        })
                        .Select(kv => new Protocol.Core.Messages.ParameterResultItem 
                        { 
                            Parameter = kv.Key, // Now uses VID
                            Value = kv.Value 
                        }).ToList()
                };
                break;
            default: // Default to EventReport
                messageToSend = new EventReportMessage
                {
                    TransactionID = Guid.NewGuid().ToString(),
                    CMD = CommandType.EventReport,
                    Date = DateTime.Now.ToString("yyyyMMddHHmmss"),
                    Machine = machineId,
                    EventID = ev.CEID.ToString(),
                    EventName = ev.Name,
                    Data = vidToValue.Select(kv => new EventItem { Parameter = kv.Key, Value = kv.Value }).ToList()
                };
                break;
        }

        var topic = EapTopics.Build(topicSettings.ReportTemplate, machineId);
        
        await _outboxRepo.AddAsync(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            Topic = topic,
            Payload = JsonConvert.SerializeObject(messageToSend),
            Status = OutboxStatus.Pending,
            CreatedAt = DateTime.UtcNow
        });
    }
}
