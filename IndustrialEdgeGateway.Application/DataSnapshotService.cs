using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace IndustrialEdgeGateway.Application.Services;

public interface IDataSnapshotService
{
    void UpdateValues(Guid deviceId, Dictionary<string, object> values);
    Dictionary<string, object> GetLatestValues(Guid deviceId);
    Dictionary<Guid, Dictionary<string, object>> GetAllLatestValues();
    DateTime? GetLastUpdateTime(Guid deviceId);
    void Clear();
    void Clear(Guid deviceId);
}

public class DataSnapshotService : IDataSnapshotService
{
    private ConcurrentDictionary<Guid, ConcurrentDictionary<string, object>> _deviceSnapshots = new();
    private ConcurrentDictionary<Guid, DateTime> _lastUpdateTimes = new();

    public void UpdateValues(Guid deviceId, Dictionary<string, object> values)
    {
        var snapshot = _deviceSnapshots.GetOrAdd(deviceId, _ => new ConcurrentDictionary<string, object>());
        foreach (var kvp in values)
        {
            snapshot[kvp.Key] = kvp.Value;
        }
        _lastUpdateTimes[deviceId] = DateTime.UtcNow;
    }

    public DateTime? GetLastUpdateTime(Guid deviceId)
    {
        return _lastUpdateTimes.TryGetValue(deviceId, out var t) ? t : null;
    }

    public Dictionary<string, object> GetLatestValues(Guid deviceId)
    {
        if (_deviceSnapshots.TryGetValue(deviceId, out var snapshot))
        {
            return new Dictionary<string, object>(snapshot);
        }
        return new Dictionary<string, object>();
    }

    public Dictionary<Guid, Dictionary<string, object>> GetAllLatestValues()
    {
        var result = new Dictionary<Guid, Dictionary<string, object>>();
        foreach (var kvp in _deviceSnapshots)
        {
            result[kvp.Key] = new Dictionary<string, object>(kvp.Value);
        }
        return result;
    }

    public void Clear()
    {
        _deviceSnapshots.Clear();
        _lastUpdateTimes.Clear();
    }

    public void Clear(Guid deviceId)
    {
        _deviceSnapshots.TryRemove(deviceId, out _);
        _lastUpdateTimes.TryRemove(deviceId, out _);
    }
}
