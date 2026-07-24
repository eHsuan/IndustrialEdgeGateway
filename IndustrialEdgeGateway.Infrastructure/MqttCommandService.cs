using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using System.Threading;
using System.Threading.Tasks;
using IndustrialEdgeGateway.Domain.Interfaces;
using IndustrialEdgeGateway.Domain.Mqtt;
using IndustrialEdgeGateway.Infrastructure.Mqtt;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Protocol.Core.Messages;
using Protocol.Core.Enums;
using Protocol.Core.Base;
using IndustrialEdgeGateway.Domain.Entities;
using IndustrialEdgeGateway.Application.Services;
using IndustrialEdgeGateway.Infrastructure.Factories;

namespace IndustrialEdgeGateway.Infrastructure.Services;

public class MqttCommandService : BackgroundService
{
    private readonly ILogger<MqttCommandService> _logger;
    private readonly MqttService _mqttService;
    private readonly DeviceAdapterFactory _adapterFactory;
    private readonly EventEngine _eventEngine;
    private readonly IConfigRepository _configRepo;
    private readonly IOutboxRepository _outboxRepo;
    private readonly IDataSnapshotService _dataSnapshot;
    private readonly DeviceLogService _logService;
    private readonly IServiceProvider _serviceProvider;

    private class DeviceTraceState
    {
        public bool Enabled { get; set; } = false;
        public int IntervalMs { get; set; } = 6000;
        public DateTime NextTraceTime { get; set; } = DateTime.MaxValue;
    }

    private readonly ConcurrentDictionary<Guid, DeviceTraceState> _traceStates = new();

    public MqttCommandService(
        ILogger<MqttCommandService> logger,
        MqttService mqttService,
        DeviceAdapterFactory adapterFactory,
        EventEngine eventEngine,
        IConfigRepository configRepo,
        IOutboxRepository outboxRepo,
        IDataSnapshotService dataSnapshot,
        DeviceLogService logService,
        IServiceProvider serviceProvider)
    {
        _logger = logger;
        _mqttService = mqttService;
        _adapterFactory = adapterFactory;
        _eventEngine = eventEngine;
        _configRepo = configRepo;
        _outboxRepo = outboxRepo;
        _dataSnapshot = dataSnapshot;
        _logService = logService;
        _serviceProvider = serviceProvider;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var topicSettings = await _configRepo.GetTopicSettingsAsync();
        var wildcardTopic = EapTopics.BuildWildcard(topicSettings.CommandTemplate);

        try
        {
            await Task.Delay(5000, stoppingToken);

            _logger.LogInformation("MQTT Command Service subscribing to {Topic}", wildcardTopic);
            await _mqttService.SubscribeAsync(wildcardTopic);

            _mqttService.MessageReceivedAsync += async (topic, payload) =>
            {
                if (EapTopics.TryExtractMachineId(topicSettings.CommandTemplate, topic, out var machineId))
                {
                    try
                    {
                        await HandleIncomingCommandAsync(machineId, payload, stoppingToken);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogError(ex, "Error handling incoming command for topic {Topic}", topic);
                    }
                }
            };

            while (!stoppingToken.IsCancellationRequested)
            {
                foreach (var kvp in _traceStates)
                {
                    if (kvp.Value.Enabled && DateTime.UtcNow >= kvp.Value.NextTraceTime)
                    {
                        await PerformTraceReportAsync(kvp.Key, stoppingToken);
                        kvp.Value.NextTraceTime = DateTime.UtcNow.AddMilliseconds(kvp.Value.IntervalMs);
                    }
                }

                await Task.Delay(100, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("MQTT Command Service is stopping gracefully.");
        }
    }

    private async Task PerformTraceReportAsync(Guid deviceId, CancellationToken ct)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var configRepo = scope.ServiceProvider.GetRequiredService<IConfigRepository>();
            
            var devices = await configRepo.GetDevicesAsync();
            var device = devices.FirstOrDefault(d => d.Id == deviceId);
            if (device == null) return;

            var variables = (await configRepo.GetVariablesAsync(deviceId)).ToList();
            var traceVars = variables.Where(v => v.IsTraceItem).ToList();
            var recipeParamVars = variables.Where(v => v.IsRecipeItem).ToList();
            var snapshot = _dataSnapshot.GetLatestValues(deviceId);

            string availability = GetValueFromSnapshot(variables, snapshot, "Availability", "100");
            string cycleTime = GetValueFromSnapshot(variables, snapshot, "CycleTime", "0");
            string machineStatus = GetValueFromSnapshot(variables, snapshot, "MachineStatus", "1");
            string recipeId = GetValueFromSnapshot(variables, snapshot, "RecipeID", "N/A");

            var report = new RtnTraceDataMessage
            {
                CMD = CommandType.RtnTraceData,
                Date = DateTime.Now.ToString("yyyyMMddHHmmss"),
                Machine = device.MachineId,
                Status = machineStatus,
                CycleTime = cycleTime,
                Availability = availability,
                Parameter = new List<Dictionary<string, string>> { new Dictionary<string, string>() },
                RecipeDATA = new RecipeDataContent
                {
                    RecipeID = recipeId,
                    RecipeParameter = new Dictionary<string, string>()
                }
            };

            foreach (var v in traceVars)
            {
                if (snapshot.TryGetValue(v.Address, out var val) && val != null)
                    report.Parameter[0][v.Name] = FormatValue(val);
            }

            foreach (var v in recipeParamVars)
            {
                if (snapshot.TryGetValue(v.Address, out var val) && val != null)
                    report.RecipeDATA.RecipeParameter[v.Name] = FormatValue(val);
            }

            var topicSettings = await _configRepo.GetTopicSettingsAsync();
            var reportTopic = EapTopics.Build(topicSettings.ReportTemplate, device.MachineId);
            await _outboxRepo.AddAsync(new OutboxMessage
            {
                Id = Guid.NewGuid(),
                Topic = reportTopic,
                Payload = JsonConvert.SerializeObject(report),
                Status = OutboxStatus.Pending,
                CreatedAt = DateTime.UtcNow
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error performing Trace Data report for {DeviceId}", deviceId);
        }
    }

    private string GetValueFromSnapshot(List<VariableDefinition> variables, Dictionary<string, object> snapshot, string varName, string defaultValue)
    {
        var v = variables.FirstOrDefault(x => x.Name.Equals(varName, StringComparison.OrdinalIgnoreCase));
        if (v != null && snapshot.TryGetValue(v.Address, out var objVal) && objVal != null)
        {
            return objVal.ToString() ?? defaultValue;
        }
        return defaultValue;
    }

    private async Task HandleIncomingCommandAsync(string machineId, string payload, CancellationToken ct)
    {
        var devices = await _configRepo.GetDevicesAsync();
        var device = devices.FirstOrDefault(d => d.MachineId.Equals(machineId, StringComparison.OrdinalIgnoreCase));
        if (device == null)
        {
            _logger.LogWarning("Received command for unknown machine: {MachineId}", machineId);
            return;
        }

        var envelope = JsonConvert.DeserializeObject<Newtonsoft.Json.Linq.JObject>(payload);
        var innerPayload = envelope?["Payload"] as Newtonsoft.Json.Linq.JObject;
        if (innerPayload == null) return;

        var cmdTypeStr = innerPayload["CMD"]?.ToString();
        string transactionId = innerPayload["TransactionID"]?.ToString() ?? envelope?["MessageId"]?.ToString() ?? "";
        
        if (!Enum.TryParse<CommandType>(cmdTypeStr, true, out var cmdType)) return;

        string innerJson = innerPayload.ToString();

        switch (cmdType)
        {
            case CommandType.AreYouThere:
                await HandleAreYouThereAsync(device, innerJson, transactionId, ct);
                break;
            case CommandType.RemoteCMD:
                await HandleRemoteCmdAsync(device, innerJson, transactionId, ct);
                break;
            case CommandType.TimeCalibrate:
                await HandleTimeCalibrateAsync(device, innerJson, transactionId, ct);
                break;
            case CommandType.StatusReq:
                await HandleStatusReqAsync(device, innerJson, transactionId, ct);
                break;
            case CommandType.SelectParameter:
                await HandleSelectParameterAsync(device, innerJson, transactionId, ct);
                break;
            case CommandType.EditParameter:
                await HandleEditParameterAsync(device, innerJson, transactionId, ct);
                break;
            case CommandType.TerminalDisplay:
                await HandleTerminalDisplayAsync(device, innerJson, transactionId, ct);
                break;
            case CommandType.InitTraceData:
                await HandleInitTraceDataAsync(device, innerJson, transactionId, ct);
                break;
        }
    }

    private async Task HandleTerminalDisplayAsync(DeviceDefinition device, string payload, string transactionId, CancellationToken ct)
    {
        var req = JsonConvert.DeserializeObject<TerminalDisplayMessage>(payload);
        _logService.TriggerTerminalMessage(req?.Message ?? "");

        var reply = new ReplyTerminalDisplayMessage
        {
            TransactionID = transactionId,
            CMD = CommandType.ReplyTerminalDisplay,
            Date = DateTime.Now.ToString("yyyyMMddHHmmss"),
            Machine = device.MachineId,
            RtnResult = RtnResult.PASS
        };
        await PublishReplyAsync(device, reply, ct);
    }

    private async Task HandleInitTraceDataAsync(DeviceDefinition device, string payload, string transactionId, CancellationToken ct)
    {
        var req = JsonConvert.DeserializeObject<InitTraceDataMessage>(payload);
        if (req != null)
        {
            var state = _traceStates.GetOrAdd(device.Id, _ => new DeviceTraceState());
            state.IntervalMs = int.TryParse(req.Timer, out int t) && t > 0 ? t : 6000;
            state.Enabled = req.Enable;
            if (state.Enabled) state.NextTraceTime = DateTime.UtcNow.AddMilliseconds(state.IntervalMs);
        }

        var reply = new ReplyInitTraceDataMessage
        {
            TransactionID = transactionId,
            CMD = CommandType.ReplyInitTraceData,
            Date = DateTime.Now.ToString("yyyyMMddHHmmss"),
            Machine = device.MachineId,
            RtnResult = RtnResult.PASS
        };
        await PublishReplyAsync(device, reply, ct);
    }

    private async Task HandleStatusReqAsync(DeviceDefinition device, string payload, string transactionId, CancellationToken ct)
    {
        int currentStatus = 1;
        var variables = (await _configRepo.GetVariablesAsync(device.Id)).ToList();
        var vDef = variables.FirstOrDefault(v => v.Name.Equals("MachineStatus", StringComparison.OrdinalIgnoreCase));
        
        if (vDef != null)
        {
            var snapshot = _dataSnapshot.GetLatestValues(device.Id);
            if (snapshot.TryGetValue(vDef.Address, out var objVal) && int.TryParse(objVal?.ToString(), out var statusVal))
                currentStatus = statusVal;
        }

        var reply = new ReplyStatusReqMessage
        {
            TransactionID = transactionId,
            CMD = CommandType.ReplyStatusReq,
            Date = DateTime.Now.ToString("yyyyMMddHHmmss"),
            Machine = device.MachineId,
            CurrentStatus = currentStatus.ToString(),
            RtnResult = RtnResult.PASS
        };
        await PublishReplyAsync(device, reply, ct);
    }

    private string FormatValue(object? val) => val switch {
        null => "0",
        Array arr => "[" + string.Join(", ", arr.Cast<object>()) + "]",
        _ => val.ToString() ?? "0"
    };

    private async Task HandleSelectParameterAsync(DeviceDefinition device, string payload, string transactionId, CancellationToken ct)
    {
        var req = JsonConvert.DeserializeObject<SelectParameterMessage>(payload);
        var reply = new ReplySelectParameterMessage
        {
            TransactionID = transactionId,
            CMD = CommandType.ReplySelectParameter,
            Date = DateTime.Now.ToString("yyyyMMddHHmmss"),
            Machine = device.MachineId,
            Data = new List<ParameterResultItem>()
        };

        if (req?.Data != null)
        {
            var variables = (await _configRepo.GetVariablesAsync(device.Id)).ToList();
            var snapshot = _dataSnapshot.GetLatestValues(device.Id);

            foreach (var item in req.Data)
            {
                var vDef = variables.FirstOrDefault(v => v.VID.ToString() == item.Parameter || v.Name.Equals(item.Parameter, StringComparison.OrdinalIgnoreCase) || v.Address.Equals(item.Parameter, StringComparison.OrdinalIgnoreCase));
                string targetAddress = vDef?.Address ?? item.Parameter;
                string val = snapshot.TryGetValue(targetAddress, out var objVal) ? FormatValue(objVal) : "0";
                reply.Data.Add(new ParameterResultItem { Parameter = item.Parameter, Value = val });
            }
        }
        await PublishReplyAsync(device, reply, ct);
    }

    private async Task HandleEditParameterAsync(DeviceDefinition device, string payload, string transactionId, CancellationToken ct)
    {
        var req = JsonConvert.DeserializeObject<EditParameterMessage>(payload);
        bool allSuccess = true;
        var adapter = _adapterFactory.CreateAdapter(device);

        if (req?.Data != null)
        {
            var variables = (await _configRepo.GetVariablesAsync(device.Id)).ToList();
            foreach (var item in req.Data)
            {
                var vDef = variables.FirstOrDefault(v => v.VID.ToString() == item.Parameter || v.Name.Equals(item.Parameter, StringComparison.OrdinalIgnoreCase) || v.Address.Equals(item.Parameter, StringComparison.OrdinalIgnoreCase));
                string targetAddress = vDef?.Address ?? item.Parameter;
                if (!await adapter.WriteAsync(targetAddress, item.Value, ct)) allSuccess = false;
            }
        }

        var reply = new ReplyEditParameterMessage
        {
            TransactionID = transactionId,
            CMD = CommandType.ReplyEditParameter,
            Date = DateTime.Now.ToString("yyyyMMddHHmmss"),
            Machine = device.MachineId,
            RtnResult = allSuccess ? RtnResult.PASS : RtnResult.FAIL
        };
        await PublishReplyAsync(device, reply, ct);
    }

    private async Task HandleAreYouThereAsync(DeviceDefinition device, string payload, string transactionId, CancellationToken ct)
    {
        bool online = IsDeviceOnline(device);
        var reply = new IamHereMessage { TransactionID = transactionId, CMD = CommandType.IamHere, Date = DateTime.Now.ToString("yyyyMMddHHmmss"), Machine = device.MachineId, RtnResult = online ? RtnResult.PASS : RtnResult.FAIL };
        await PublishReplyAsync(device, reply, ct);
    }

    /// <summary>判斷依據跟 MainForm 的 Device Status 面板一致：最近一次成功讀值時間是否在輪詢週期 3 倍（至少 5 秒）內</summary>
    private bool IsDeviceOnline(DeviceDefinition device)
    {
        var lastUpdate = _dataSnapshot.GetLastUpdateTime(device.Id);
        return lastUpdate.HasValue &&
            (DateTime.UtcNow - lastUpdate.Value).TotalMilliseconds < Math.Max(device.PollingIntervalMs * 3, 5000);
    }

    private async Task HandleTimeCalibrateAsync(DeviceDefinition device, string payload, string transactionId, CancellationToken ct)
    {
        var reply = new ReplyTimeCalibrateMessage { TransactionID = transactionId, CMD = CommandType.ReplyTimeCalibrate, Date = DateTime.Now.ToString("yyyyMMddHHmmss"), Machine = device.MachineId, RtnResult = RtnResult.PASS };
        await PublishReplyAsync(device, reply, ct);
    }

    private async Task HandleRemoteCmdAsync(DeviceDefinition device, string payload, string transactionId, CancellationToken ct)
    {
        var cmd = JsonConvert.DeserializeObject<RemoteCMDMessage>(payload);
        bool success = false;
        if (cmd?.RemoteCMDType == RemoteCommandType.PP_SELECT)
        {
            var variables = (await _configRepo.GetVariablesAsync(device.Id)).ToList();
            var vDef = variables.FirstOrDefault(v => v.Name.Equals("RecipeID", StringComparison.OrdinalIgnoreCase));
            if (vDef != null)
            {
                var adapter = _adapterFactory.CreateAdapter(device);
                success = await adapter.WriteAsync(vDef.Address, cmd.RecipeID, ct);
            }
        }

        var reply = new ReplyRemoteCMDMessage { TransactionID = transactionId, CMD = CommandType.ReplyRemoteCMD, Date = DateTime.Now.ToString("yyyyMMddHHmmss"), Machine = device.MachineId, RemoteCMDType = cmd?.RemoteCMDType ?? RemoteCommandType.PP_SELECT, RtnResult = success ? RtnResult.PASS : RtnResult.FAIL };
        await PublishReplyAsync(device, reply, ct);
    }

    private async Task PublishReplyAsync(DeviceDefinition device, BaseMessage reply, CancellationToken ct)
    {
        var topicSettings = await _configRepo.GetTopicSettingsAsync();
        var topic = EapTopics.Build(topicSettings.ReportTemplate, device.MachineId);
        await _mqttService.PublishAsync(topic, JsonConvert.SerializeObject(reply), ct);
    }
}
