using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using Newtonsoft.Json;
using System.Threading.Tasks;
using IndustrialEdgeGateway.Domain.Entities;
using IndustrialEdgeGateway.Domain.Interfaces;
using IndustrialEdgeGateway.Domain.Mqtt;
using Microsoft.Extensions.Logging;
using Protocol.Core.Messages;
using Protocol.Core.Enums;

namespace IndustrialEdgeGateway.Application.Services;

public class AlarmService
{
    private readonly IConfigRepository _configRepo;
    private readonly IOutboxRepository _outboxRepo;
    private readonly Expressions.ExpressionParser _parser;
    private readonly ILogger<AlarmService> _logger;

    // Per Device State
    private ConcurrentDictionary<Guid, Dictionary<int, bool>> _alarmStatesPerDevice = new();
    private ConcurrentDictionary<Guid, Dictionary<int, DateTime>> _lastStateChangePerDevice = new();
    // Key 必須包含 DeviceId：原因跟 EventEngine._compiledExpressions 一樣——
    // AlarmService 是 Singleton，被所有機台的輪詢執行緒平行呼叫，只用 ALID 當 key 會跨機台撞鍵，
    // 且原本的 Dictionary 不是執行緒安全的，改用 ConcurrentDictionary。
    private ConcurrentDictionary<(Guid DeviceId, int ALID), Expressions.IExpressionNode> _compiledAlarms = new();

    public AlarmService(
        IConfigRepository configRepo,
        IOutboxRepository outboxRepo,
        Expressions.ExpressionParser parser,
        ILogger<AlarmService> logger)
    {
        _configRepo = configRepo;
        _outboxRepo = outboxRepo;
        _parser = parser;
        _logger = logger;
    }

    /// <summary>裝置被刪除時呼叫，清掉這台機台在記憶體裡累積的所有狀態，避免長期累積洩漏</summary>
    public void ClearDeviceState(Guid deviceId)
    {
        _alarmStatesPerDevice.TryRemove(deviceId, out _);
        _lastStateChangePerDevice.TryRemove(deviceId, out _);

        foreach (var key in _compiledAlarms.Keys.Where(k => k.DeviceId == deviceId).ToList())
        {
            _compiledAlarms.TryRemove(key, out _);
        }
    }

    public void ResetCache()
    {
        _compiledAlarms.Clear();
        _logger.LogInformation("Alarm Service Expression Cache Reset.");
    }

    public async Task ProcessSnapshotAsync(Guid deviceId, string machineId, Dictionary<string, object> current, Dictionary<string, object> previous)
    {
        var alarms = await _configRepo.GetAlarmsAsync(deviceId);
        var alarmStates = _alarmStatesPerDevice.GetOrAdd(deviceId, _ => new Dictionary<int, bool>());
        var lastStateChanges = _lastStateChangePerDevice.GetOrAdd(deviceId, _ => new Dictionary<int, DateTime>());

        foreach (var al in alarms)
        {
            var cacheKey = (deviceId, al.ALID);
            if (!_compiledAlarms.TryGetValue(cacheKey, out var node))
            {
                node = _parser.Parse(al.TriggerExpression);
                _compiledAlarms[cacheKey] = node;
            }

            // Check Cooldown
            if (lastStateChanges.TryGetValue(al.ALID, out var lastChange) && 
                (DateTime.UtcNow - lastChange).TotalMilliseconds < al.CooldownMs)
            {
                continue;
            }

            bool isTriggered = node.Evaluate(current, previous);
            alarmStates.TryGetValue(al.ALID, out bool wasTriggered);

            if (isTriggered && !wasTriggered)
            {
                // Alarm Set
                alarmStates[al.ALID] = true;
                lastStateChanges[al.ALID] = DateTime.UtcNow;
                await PublishAlarmAsync(machineId, al, "Start");
            }
            else if (!isTriggered && wasTriggered)
            {
                // Alarm Clear
                alarmStates[al.ALID] = false;
                lastStateChanges[al.ALID] = DateTime.UtcNow;
                await PublishAlarmAsync(machineId, al, "End");
            }
        }
    }

    private async Task PublishAlarmAsync(string machineId, AlarmDefinition al, string status)
    {
        _logger.LogWarning("[{MachineId}] Alarm {Status}: {ALID} - {Text}", machineId, status, al.ALID, al.AlarmText);

        var report = new AlarmMessage
        {
            TransactionID = Guid.NewGuid().ToString(),
            CMD = CommandType.AlarmReport,
            Date = DateTime.Now.ToString("yyyyMMddHHmmss"),
            Machine = machineId,
            AlarmStatus = status,
            AlarmCode = al.ALID.ToString(),
            AlarmMsg = al.AlarmText,
            AlarmType = al.AlarmCode == 2 ? "F" : "W" 
        };

        var topicSettings = await _configRepo.GetTopicSettingsAsync();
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

    public List<int> GetActiveAlarms(Guid deviceId)
    {
        if (_alarmStatesPerDevice.TryGetValue(deviceId, out var states))
        {
            return states.Where(x => x.Value).Select(x => x.Key).ToList();
        }
        return new List<int>();
    }
}
