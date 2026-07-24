using System;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using IndustrialEdgeGateway.Domain.Mqtt;
using IndustrialEdgeGateway.Infrastructure.Mqtt;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Protocol.Core.Messages;
using Protocol.Core.Enums;

namespace IndustrialEdgeGateway.Infrastructure.Services;

public class MqttHeartbeatService : BackgroundService
{
    private readonly ILogger<MqttHeartbeatService> _logger;
    private readonly MqttService _mqttService;
    private readonly string _machineId;
    private readonly DateTime _startTime;

    public MqttHeartbeatService(
        ILogger<MqttHeartbeatService> logger,
        MqttService mqttService,
        IConfiguration configuration)
    {
        _logger = logger;
        _mqttService = mqttService;
        _machineId = configuration["Device:MachineId"] ?? "MOCK-01";
        _startTime = DateTime.UtcNow;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("MQTT Heartbeat Service starting...");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var dbFile = new System.IO.FileInfo("gateway.db");
                var dbSizeMb = dbFile.Exists ? (double)dbFile.Length / 1024 / 1024 : 0;
                var memoryUsageMb = (double)System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / 1024 / 1024;

                var heartbeat = new RtnTraceDataMessage
                {
                    TransactionID = Guid.NewGuid().ToString(),
                    CMD = CommandType.RtnTraceData,
                    Date = DateTime.Now.ToString("yyyyMMddHHmmss"),
                    Machine = _machineId,
                    Status = "1", // 1: Running
                    CycleTime = "0",
                    Availability = "100",
                    Parameter = new List<Dictionary<string, string>>
                    {
                        new Dictionary<string, string>
                        {
                            { "RAM_Usage_MB", Math.Round(memoryUsageMb, 2).ToString() },
                            { "DB_Size_MB", Math.Round(dbSizeMb, 2).ToString() }
                        }
                    },
                    RecipeDATA = new RecipeDataContent
                    {
                        RecipeID = "N/A",
                        RecipeParameter = new Dictionary<string, string>()
                    }
                };

                // 注意：此服務目前未在 Program.cs 註冊為 HostedService，不會實際執行；
                // 若之後要啟用，建議改成跟其他 Service 一樣透過 IConfigRepository.GetTopicSettingsAsync() 取得使用者設定的範本
                var topic = EapTopics.Build(EapTopics.DefaultReportTemplate, _machineId);
                await _mqttService.PublishAsync(topic, JsonConvert.SerializeObject(heartbeat), stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Failed to send heartbeat: {Msg}", ex.Message);
            }

            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }
}
