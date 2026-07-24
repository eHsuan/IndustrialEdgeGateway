using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using MQTTnet;
using MQTTnet.Client;

namespace IndustrialEdgeGateway.Infrastructure.Mqtt;

public class MqttService
{
    private readonly ILogger<MqttService> _logger;
    private IMqttClient _mqttClient;
    private MqttClientOptions? _options;

    public MqttService(ILogger<MqttService> logger)
    {
        _logger = logger;
        var factory = new MqttFactory();
        _mqttClient = factory.CreateMqttClient();
    }

    public event Func<string, string, Task>? MessageReceivedAsync;

    public async Task ConnectAsync(string host, int port, string? username, string? password, CancellationToken ct)
    {
        var optionsBuilder = new MqttClientOptionsBuilder()
            .WithTcpServer(host, port)
            .WithCleanSession();

        if (!string.IsNullOrEmpty(username))
        {
            optionsBuilder.WithCredentials(username, password);
        }

        _options = optionsBuilder.Build();

        _mqttClient.DisconnectedAsync += async e =>
        {
            _logger.LogWarning("Disconnected from MQTT Broker. Retrying in 5s...");
            await Task.Delay(TimeSpan.FromSeconds(5));
            try
            {
                await _mqttClient.ConnectAsync(_options, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Reconnect failed.");
            }
        };

        _mqttClient.ApplicationMessageReceivedAsync += async e =>
        {
            var topic = e.ApplicationMessage.Topic;
            var payload = Encoding.UTF8.GetString(e.ApplicationMessage.PayloadSegment);

            _logger.LogInformation("<<< MQTT RECEIVED [Topic: {Topic}] Payload: {Payload}", topic, payload);

            if (MessageReceivedAsync != null)
            {
                await MessageReceivedAsync(topic, payload);
            }
        };

        await _mqttClient.ConnectAsync(_options, ct);
        _logger.LogInformation("Connected to MQTT Broker at {Host}:{Port}", host, port);
    }

    public async Task SubscribeAsync(string topic)
    {
        if (!_mqttClient.IsConnected) return;
        await _mqttClient.SubscribeAsync(topic);
        _logger.LogInformation("Subscribed to MQTT Topic: {Topic}", topic);
    }

    public async Task<bool> PublishAsync(string topic, string payload, CancellationToken ct)
    {
        if (!_mqttClient.IsConnected) return false;

        _logger.LogInformation(">>> MQTT PUBLISH [Topic: {Topic}] Payload: {Payload}", topic, payload);

        var message = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload)
            .WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce)
            .Build();

        var result = await _mqttClient.PublishAsync(message, ct);
        return result.IsSuccess;
    }
}
