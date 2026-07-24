using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialEdgeGateway.Domain.Interfaces;

public interface IDeviceAdapter
{
    Task<Dictionary<string, object>> ReadAllAsync(CancellationToken ct);
    Task<bool> WriteAsync(string address, object value, CancellationToken ct);
    void SetMonitoredAddresses(IEnumerable<string> addresses);
}

public interface IOutboxRepository
{
    Task AddAsync(Entities.OutboxMessage message);
    Task<IEnumerable<Entities.OutboxMessage>> GetPendingAsync(int limit);
    Task UpdateAsync(Entities.OutboxMessage message);
    Task<int> GetCountAsync();
}

public interface IConfigRepository
{
    Task<IEnumerable<Entities.DeviceDefinition>> GetDevicesAsync();
    Task AddDeviceAsync(Entities.DeviceDefinition device);
    Task UpdateDeviceAsync(Entities.DeviceDefinition device);
    Task DeleteDeviceAsync(Guid id);

    Task<IEnumerable<Entities.VariableDefinition>> GetVariablesAsync(Guid? deviceId = null);
    Task<IEnumerable<Entities.VariableDefinition>> GetTraceVariablesAsync(Guid? deviceId = null);
    Task AddVariableAsync(Entities.VariableDefinition variable);
    Task UpdateVariableAsync(Entities.VariableDefinition variable);
    Task DeleteVariableAsync(Guid id);

    Task<IEnumerable<Entities.EventDefinition>> GetEventsAsync(Guid? deviceId = null);
    Task AddEventAsync(Entities.EventDefinition eventDef);
    Task UpdateEventAsync(Entities.EventDefinition eventDef);
    Task DeleteEventAsync(Guid id);

    Task<IEnumerable<Entities.EventLink>> GetEventLinksAsync();
    Task AddEventLinkAsync(Entities.EventLink link);
    Task DeleteEventLinkAsync(Guid id);

    Task<IEnumerable<Entities.AlarmDefinition>> GetAlarmsAsync(Guid? deviceId = null);
    Task AddAlarmAsync(Entities.AlarmDefinition alarm);
    Task UpdateAlarmAsync(Entities.AlarmDefinition alarm);
    Task DeleteAlarmAsync(Guid id);

    Task<int> GetOutboxCountAsync();

    Task<Entities.TopicSettings> GetTopicSettingsAsync();
    Task SaveTopicSettingsAsync(Entities.TopicSettings settings);
}
