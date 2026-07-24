using System;
using Serilog.Core;
using Serilog.Events;
using IndustrialEdgeGateway.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;

namespace IndustrialEdgeGateway.WinForms;

public class DatabaseSink : ILogEventSink
{
    private readonly IServiceProvider _serviceProvider;
    private readonly string _machineId;

    public DatabaseSink(IServiceProvider serviceProvider, string machineId)
    {
        _serviceProvider = serviceProvider;
        _machineId = machineId;
    }

    public void Emit(LogEvent logEvent)
    {
        // Run in a background task to avoid blocking the logging pipeline
        var message = logEvent.RenderMessage();
        var level = logEvent.Level.ToString();

        Task.Run(async () =>
        {
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var logService = scope.ServiceProvider.GetRequiredService<DeviceLogService>();
                await logService.LogAsync(_machineId, message, level);
            }
            catch
            {
                // Sink errors should not crash the application
            }
        });
    }
}
