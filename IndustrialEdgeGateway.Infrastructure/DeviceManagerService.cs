using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IndustrialEdgeGateway.Application.Services;
using IndustrialEdgeGateway.Domain.Entities;
using IndustrialEdgeGateway.Domain.Interfaces;
using IndustrialEdgeGateway.Infrastructure.Factories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IndustrialEdgeGateway.Infrastructure.Services;

public class DeviceManagerService : BackgroundService
{
    private readonly ILogger<DeviceManagerService> _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly DeviceAdapterFactory _adapterFactory;
    private readonly IDataSnapshotService _dataSnapshot;
    private readonly IMetricsService _metrics;
    
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _deviceTasks = new();
    private readonly SemaphoreSlim _wakeSignal = new(0);

    public DeviceManagerService(
        ILogger<DeviceManagerService> logger,
        IServiceProvider serviceProvider,
        DeviceAdapterFactory adapterFactory,
        IDataSnapshotService dataSnapshot,
        IMetricsService metrics)
    {
        _logger = logger;
        _serviceProvider = serviceProvider;
        _adapterFactory = adapterFactory;
        _dataSnapshot = dataSnapshot;
        _metrics = metrics;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Device Manager Service starting...");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var configRepo = scope.ServiceProvider.GetRequiredService<IConfigRepository>();
                var devices = (await configRepo.GetDevicesAsync()).Where(d => d.IsEnabled).ToList();

                // 1. Start new devices
                foreach (var device in devices)
                {
                    if (!_deviceTasks.ContainsKey(device.Id))
                    {
                        var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                        if (_deviceTasks.TryAdd(device.Id, cts))
                        {
                            _ = Task.Run(() => RunDevicePollingLoopAsync(device, cts.Token), cts.Token);
                        }
                    }
                }

                // 2. Stop removed or disabled devices
                var activeDeviceIds = devices.Select(d => d.Id).ToHashSet();
                var devicesToStop = _deviceTasks.Keys.Where(id => !activeDeviceIds.Contains(id)).ToList();

                foreach (var deviceId in devicesToStop)
                {
                    if (_deviceTasks.TryRemove(deviceId, out var cts))
                    {
                        cts.Cancel();
                        cts.Dispose();
                        _logger.LogInformation("Stopped polling for Device {DeviceId}", deviceId);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in Device Manager Loop");
            }

            // 平常每 10 秒檢查一次設定變化；若有人呼叫 RestartDevice() 會提早被喚醒立即重新檢查
            try
            {
                await Task.WhenAny(Task.Delay(10000, stoppingToken), _wakeSignal.WaitAsync(stoppingToken));
            }
            catch (OperationCanceledException) { }
        }
    }

    /// <summary>
    /// 停止指定裝置目前的輪詢迴圈，讓 Manager 在下一輪用最新的連線設定重新建立 Adapter。
    /// 用於「修改既有裝置的連線設定後，不需要重開整個程式就套用」。
    /// </summary>
    public void RestartDevice(Guid deviceId)
    {
        if (_deviceTasks.TryRemove(deviceId, out var cts))
        {
            cts.Cancel();
            cts.Dispose();
            _logger.LogInformation("Device {DeviceId} restart requested. Polling loop will be rebuilt with updated settings.", deviceId);
        }

        if (_wakeSignal.CurrentCount == 0)
        {
            _wakeSignal.Release();
        }
    }

    private async Task RunDevicePollingLoopAsync(DeviceDefinition device, CancellationToken ct)
    {
        _logger.LogInformation("Starting polling loop for {MachineId} ({Protocol}@{Host})", 
            device.MachineId, device.Protocol, device.Host);

        var adapter = _adapterFactory.CreateAdapter(device);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var eventEngine = scope.ServiceProvider.GetRequiredService<EventEngine>();
                var configRepo = scope.ServiceProvider.GetRequiredService<IConfigRepository>();

                // 1. Get Variable Definitions for this device
                var variableDefs = (await configRepo.GetVariablesAsync(device.Id)).ToList();
                
                // 2. Dynamically update monitored addresses for the adapter
                adapter.SetMonitoredAddresses(variableDefs.Select(v => v.Address).Distinct());

                // 3. Read Raw Snapshot from Adapter
                var rawSnapshot = await adapter.ReadAllAsync(ct);
                
                if (rawSnapshot != null && rawSnapshot.Count > 0)
                {
                    // _metrics.SetPlcStatus(true); // Need to update metrics to be per device if needed
                    var processedSnapshot = new Dictionary<string, object>();

                    // 4. Apply Scale and Offset based on definitions
                    foreach (var kvp in rawSnapshot)
                    {
                        var def = variableDefs.FirstOrDefault(v => v.Address == kvp.Key);
                        if (def != null && (kvp.Value is int || kvp.Value is double || kvp.Value is float || kvp.Value is ushort || kvp.Value is short))
                        {
                            try
                            {
                                double rawVal = Convert.ToDouble(kvp.Value);
                                double scaledVal = (rawVal * def.Scale) + def.Offset;

                                int decimals = 0;
                                string s = def.Scale.ToString(System.Globalization.CultureInfo.InvariantCulture);
                                int dotIndex = s.IndexOf('.');
                                if (dotIndex != -1) decimals = s.Length - dotIndex - 1;

                                processedSnapshot[kvp.Key] = Math.Round(scaledVal, decimals);
                            }
                            catch
                            {
                                processedSnapshot[kvp.Key] = kvp.Value;
                            }
                        }
                        else
                        {
                            processedSnapshot[kvp.Key] = kvp.Value;
                        }
                    }
                    
                    // 5. Update Global Snapshot with Processed Values
                    _dataSnapshot.UpdateValues(device.Id, processedSnapshot);
                    
                    // 6. Execute Logic Engine
                    await eventEngine.ProcessSnapshotAsync(device.Id, device.MachineId, processedSnapshot);
                }
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                _logger.LogError(ex, "Error in Polling Loop for {MachineId}", device.MachineId);
            }

            await Task.Delay(device.PollingIntervalMs, ct);
        }
    }
}
