using System;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using IndustrialEdgeGateway.Domain.Entities;
using IndustrialEdgeGateway.Domain.Interfaces;
using IndustrialEdgeGateway.Domain.Mqtt;
using IndustrialEdgeGateway.Infrastructure.Mqtt;
using IndustrialEdgeGateway.Application.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Protocol.Core.Enums;
using Protocol.Core.Messages;

namespace IndustrialEdgeGateway.Infrastructure.Services;

public class MqttPublishService : BackgroundService
{
    private readonly ILogger<MqttPublishService> _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly MqttService _mqttService;
    private readonly IMetricsService _metrics;
    private readonly string _mqttHost;
    private readonly int _mqttPort;
    private readonly string? _mqttUser;
    private readonly string? _mqttPass;

    public MqttPublishService(
        ILogger<MqttPublishService> logger,
        IServiceProvider serviceProvider,
        MqttService mqttService,
        IMetricsService metrics,
        IConfiguration configuration)
    {
        _logger = logger;
        _serviceProvider = serviceProvider;
        _mqttService = mqttService;
        _metrics = metrics;
        _mqttHost = configuration["Mqtt:Host"] ?? "localhost";
        _mqttPort = int.Parse(configuration["Mqtt:Port"] ?? "1883");
        _mqttUser = configuration["Mqtt:Username"];
        _mqttPass = configuration["Mqtt:Password"];
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("MQTT Publish Service starting. Connecting to {Host}", _mqttHost);

        TopicSettings topicSettings;
        using (var scope = _serviceProvider.CreateScope())
        {
            var configRepo = scope.ServiceProvider.GetRequiredService<IConfigRepository>();
            topicSettings = await configRepo.GetTopicSettingsAsync();
        }

        try
        {
            await _mqttService.ConnectAsync(_mqttHost, _mqttPort, _mqttUser, _mqttPass, stoppingToken);

            // 1. Subscribe to Command topic using wildcard to receive EAP replies for ALL machines
            var commandTopic = EapTopics.BuildWildcard(topicSettings.CommandTemplate);
            await _mqttService.SubscribeAsync(commandTopic);

            _mqttService.MessageReceivedAsync += async (topic, payload) =>
            {
                if (EapTopics.TryExtractMachineId(topicSettings.CommandTemplate, topic, out _))
                {
                    await HandleReportReplyAsync(payload);
                }
            };
        }
        catch (Exception ex) when (!(ex is OperationCanceledException))
        {
            _logger.LogError(ex, "Initial MQTT connection failed. Service will continue and retry.");
        }

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _serviceProvider.CreateScope();
                    var outboxRepo = scope.ServiceProvider.GetRequiredService<IOutboxRepository>();

                    var pendingMessages = await outboxRepo.GetPendingAsync(10);

                    foreach (var msg in pendingMessages)
                    {
                        var retryDelay = TimeSpan.FromSeconds(Math.Pow(2, msg.RetryCount) * 10);
                        if (msg.Status == OutboxStatus.Failed && (DateTime.UtcNow - msg.CreatedAt) < retryDelay)
                        {
                            continue;
                        }

                        bool success = await _mqttService.PublishAsync(msg.Topic, msg.Payload, stoppingToken);

                        if (success)
                        {
                            msg.Status = OutboxStatus.Sent;
                            msg.SentAt = DateTime.UtcNow;
                            _logger.LogInformation("Message sent successfully: {Id} on {Topic}", msg.Id, msg.Topic);
                            _metrics.IncrementMqttSuccess();
                        }
                        else
                        {
                            msg.Status = OutboxStatus.Failed;
                            msg.RetryCount++;
                            _logger.LogWarning("Message failed to send: {Id}. Retry count: {Count}", msg.Id, msg.RetryCount);
                            _metrics.IncrementMqttFailure();
                            
                            if (msg.RetryCount > 5) 
                            {
                                 _logger.LogError("Message {Id} reached max retries. Abandoning.", msg.Id);
                            }
                        }

                        await outboxRepo.UpdateAsync(msg);
                    }
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    _logger.LogError(ex, "Error in MQTT Publish Loop");
                }

                await Task.Delay(2000, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("MQTT Publish Service is stopping.");
        }
    }

    private async Task HandleReportReplyAsync(string payload)
    {
        try
        {
            // 1. 解析 EAP 的外層包裝 (Envelope)
            var envelope = JsonConvert.DeserializeObject<EapEnvelopePeek>(payload);
            if (envelope?.Payload == null) return;

            var cmdType = envelope.Payload.CMD;

            // 2. 取得內層真正的指令內容
            string innerJson = JsonConvert.SerializeObject(envelope.Payload);

            switch (cmdType)
            {
                case CommandType.ReplyALARM:
                    _logger.LogInformation("<<< Received {Cmd} from EAP Envelope on Command topic", cmdType);
                    var alarmReply = JsonConvert.DeserializeObject<ReplyAlarmMessage>(innerJson);
                    _logger.LogInformation(">>> EAP ACK Alarm: {Result} {Msg}", alarmReply?.RtnResult, alarmReply?.RtnMsg);
                    break;
                case CommandType.ReplyEventReport:
                    _logger.LogInformation("<<< Received {Cmd} from EAP Envelope on Command topic", cmdType);
                    var eventReply = JsonConvert.DeserializeObject<ReplyEventReportMessage>(innerJson);
                    _logger.LogInformation(">>> EAP ACK Event: {Result} {Msg}", eventReply?.RtnResult, eventReply?.RtnMsg);
                    break;
                case CommandType.ReplyRtnTraceData:
                    _logger.LogInformation("<<< Received {Cmd} from EAP Envelope on Command topic", cmdType);
                    var traceReply = JsonConvert.DeserializeObject<ReplyRtnTraceDataMessage>(innerJson);
                    _logger.LogInformation(">>> EAP ACK Trace Data: {Result}", traceReply?.RtnResult);
                    break;
                case CommandType.ReplyProcessDataReport:
                    _logger.LogInformation("<<< Received {Cmd} from EAP Envelope on Command topic", cmdType);
                    var processReply = JsonConvert.DeserializeObject<ReplyProcessDataReportMessage>(innerJson);
                    _logger.LogInformation(">>> EAP ACK Process Data: {Result}", processReply?.RtnResult);
                    break;
                case CommandType.ReplyStatusChangeReport:
                    _logger.LogInformation("<<< Received {Cmd} from EAP Envelope on Command topic", cmdType);
                    var statusReply = JsonConvert.DeserializeObject<ReplyStatusChangeReportMessage>(innerJson);
                    _logger.LogInformation(">>> EAP ACK Status Change: {Result} {Msg}", statusReply?.RtnResult, statusReply?.RtnMsg);
                    break;

                // Ignore incoming commands (handled by MqttCommandService)
                case CommandType.AreYouThere:
                case CommandType.RemoteCMD:
                case CommandType.StatusReq:
                case CommandType.SelectParameter:
                case CommandType.EditParameter:
                case CommandType.TerminalDisplay:
                case CommandType.InitTraceData:
                case CommandType.TimeCalibrate:
                case CommandType.ConfigUpdate:
                    break;

                default:
                    _logger.LogWarning("Unexpected message type {Cmd} in Command topic envelope for Publish Service", cmdType);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling Report reply envelope: {Payload}", payload);
        }
        await Task.CompletedTask;
    }

    private class EapEnvelopePeek
    {
        public string MessageId { get; set; }
        public EapPayloadPeek Payload { get; set; }
    }

    private class EapPayloadPeek
    {
        public CommandType CMD { get; set; }
    }
}
