using System.Collections.Concurrent;

namespace IndustrialEdgeGateway.Application.Services;

public interface IMetricsService
{
    void IncrementEventTriggered();
    void IncrementMqttSuccess();
    void IncrementMqttFailure();
    void SetPlcStatus(bool connected);
    MetricsReport GetReport();
}

public class MetricsReport
{
    public long EventsTriggered { get; set; }
    public long MqttSuccess { get; set; }
    public long MqttFailure { get; set; }
    public bool PlcConnected { get; set; }
    public int OutboxCount { get; set; }
    public double SuccessRate => (MqttSuccess + MqttFailure) == 0 ? 100 : (double)MqttSuccess / (MqttSuccess + MqttFailure) * 100;
}

public class MetricsService : IMetricsService
{
    private long _eventsTriggered = 0;
    private long _mqttSuccess = 0;
    private long _mqttFailure = 0;
    private bool _plcConnected = false;

    public void IncrementEventTriggered() => Interlocked.Increment(ref _eventsTriggered);
    public void IncrementMqttSuccess() => Interlocked.Increment(ref _mqttSuccess);
    public void IncrementMqttFailure() => Interlocked.Increment(ref _mqttFailure);
    public void SetPlcStatus(bool connected) => _plcConnected = connected;

    public MetricsReport GetReport() => new MetricsReport
    {
        EventsTriggered = Interlocked.Read(ref _eventsTriggered),
        MqttSuccess = Interlocked.Read(ref _mqttSuccess),
        MqttFailure = Interlocked.Read(ref _mqttFailure),
        PlcConnected = _plcConnected
    };
}
