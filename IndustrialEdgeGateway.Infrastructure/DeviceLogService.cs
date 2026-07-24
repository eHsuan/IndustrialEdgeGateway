using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using IndustrialEdgeGateway.Domain.Entities;
using IndustrialEdgeGateway.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace IndustrialEdgeGateway.Infrastructure.Services;

public class DeviceLogService
{
    // 用 IDbContextFactory 而非直接注入 GatewayDbContext：這個服務是 Singleton，
    // 直接抱著一個長生命週期的 DbContext 在多執行緒下呼叫會違反 EF Core 的執行緒安全限制，
    // 改成每次操作用 factory 建立短生命週期的 Context，跟專案裡其他 Repository 的作法一致。
    private readonly IDbContextFactory<GatewayDbContext> _contextFactory;

    // 用於觸發 UI 彈跳視窗的事件
    public event Action<string>? TerminalMessageReceived;

    public DeviceLogService(IDbContextFactory<GatewayDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public void TriggerTerminalMessage(string message)
    {
        TerminalMessageReceived?.Invoke(message);
    }

    public async Task LogAsync(string machineId, string message, string level = "Info")
    {
        var log = new DeviceLog
        {
            Id = Guid.NewGuid(),
            MachineId = machineId,
            Message = message,
            Level = level,
            CreatedAt = DateTime.UtcNow
        };

        using var context = await _contextFactory.CreateDbContextAsync();
        await context.DeviceLogs.AddAsync(log);
        await context.SaveChangesAsync();
    }

    public async Task<List<DeviceLog>> GetRecentLogsAsync(int count = 50)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        return await context.DeviceLogs
            .OrderByDescending(x => x.CreatedAt)
            .Take(count)
            .ToListAsync();
    }
}
