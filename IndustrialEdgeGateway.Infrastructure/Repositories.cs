using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using IndustrialEdgeGateway.Domain.Entities;
using IndustrialEdgeGateway.Domain.Interfaces;
using IndustrialEdgeGateway.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace IndustrialEdgeGateway.Infrastructure.Repositories;

public class ConfigRepository : IConfigRepository
{
    private readonly IDbContextFactory<GatewayDbContext> _contextFactory;
    public ConfigRepository(IDbContextFactory<GatewayDbContext> contextFactory) => _contextFactory = contextFactory;

    public async Task<IEnumerable<DeviceDefinition>> GetDevicesAsync()
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        return await context.DeviceDefinitions.ToListAsync();
    }

    public async Task AddDeviceAsync(DeviceDefinition device)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        await context.DeviceDefinitions.AddAsync(device);
        await context.SaveChangesAsync();
    }

    public async Task UpdateDeviceAsync(DeviceDefinition device)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        context.DeviceDefinitions.Update(device);
        await context.SaveChangesAsync();
    }

    public async Task DeleteDeviceAsync(Guid id)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        var d = await context.DeviceDefinitions.FindAsync(id);
        if (d != null) { context.DeviceDefinitions.Remove(d); await context.SaveChangesAsync(); }
    }

    public async Task<IEnumerable<VariableDefinition>> GetVariablesAsync(Guid? deviceId = null)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        var query = context.VariableDefinitions.AsQueryable();
        if (deviceId.HasValue) query = query.Where(v => v.DeviceId == deviceId.Value);
        return await query.ToListAsync();
    }

    public async Task<IEnumerable<VariableDefinition>> GetTraceVariablesAsync(Guid? deviceId = null)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        var query = context.VariableDefinitions.Where(x => x.IsTraceItem);
        if (deviceId.HasValue) query = query.Where(v => v.DeviceId == deviceId.Value);
        return await query.ToListAsync();
    }

    public async Task AddVariableAsync(VariableDefinition variable)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        await context.VariableDefinitions.AddAsync(variable);
        await context.SaveChangesAsync();
    }

    public async Task UpdateVariableAsync(VariableDefinition variable)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        context.VariableDefinitions.Update(variable);
        await context.SaveChangesAsync();
    }

    public async Task DeleteVariableAsync(Guid id)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        var v = await context.VariableDefinitions.FindAsync(id);
        if (v != null) { context.VariableDefinitions.Remove(v); await context.SaveChangesAsync(); }
    }

    public async Task<IEnumerable<EventDefinition>> GetEventsAsync(Guid? deviceId = null)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        var query = context.EventDefinitions.AsQueryable();
        if (deviceId.HasValue) query = query.Where(e => e.DeviceId == deviceId.Value);
        return await query.ToListAsync();
    }

    public async Task AddEventAsync(EventDefinition eventDef)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        await context.EventDefinitions.AddAsync(eventDef);
        await context.SaveChangesAsync();
    }

    public async Task UpdateEventAsync(EventDefinition eventDef)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        context.EventDefinitions.Update(eventDef);
        await context.SaveChangesAsync();
    }

    public async Task DeleteEventAsync(Guid id)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        var e = await context.EventDefinitions.FindAsync(id);
        if (e != null) { context.EventDefinitions.Remove(e); await context.SaveChangesAsync(); }
    }

    public async Task<IEnumerable<EventLink>> GetEventLinksAsync()
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        return await context.EventLinks.ToListAsync();
    }

    public async Task AddEventLinkAsync(EventLink link)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        await context.EventLinks.AddAsync(link);
        await context.SaveChangesAsync();
    }

    public async Task DeleteEventLinkAsync(Guid id)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        var l = await context.EventLinks.FindAsync(id);
        if (l != null) { context.EventLinks.Remove(l); await context.SaveChangesAsync(); }
    }

    public async Task<IEnumerable<AlarmDefinition>> GetAlarmsAsync(Guid? deviceId = null)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        var query = context.AlarmDefinitions.AsQueryable();
        if (deviceId.HasValue) query = query.Where(a => a.DeviceId == deviceId.Value);
        return await query.ToListAsync();
    }

    public async Task AddAlarmAsync(AlarmDefinition alarm)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        await context.AlarmDefinitions.AddAsync(alarm);
        await context.SaveChangesAsync();
    }

    public async Task UpdateAlarmAsync(AlarmDefinition alarm)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        context.AlarmDefinitions.Update(alarm);
        await context.SaveChangesAsync();
    }

    public async Task DeleteAlarmAsync(Guid id)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        var a = await context.AlarmDefinitions.FindAsync(id);
        if (a != null) { context.AlarmDefinitions.Remove(a); await context.SaveChangesAsync(); }
    }

    public async Task<int> GetOutboxCountAsync()
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        return await context.OutboxMessages.CountAsync(x => x.Status == OutboxStatus.Pending || x.Status == OutboxStatus.Failed);
    }

    public async Task<TopicSettings> GetTopicSettingsAsync()
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        var existing = await context.TopicSettings.FirstOrDefaultAsync();
        return existing ?? new TopicSettings(); // 還沒存過時，回傳預設範本，不寫入 DB
    }

    public async Task SaveTopicSettingsAsync(TopicSettings settings)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        var existing = await context.TopicSettings.FirstOrDefaultAsync();
        if (existing == null)
        {
            settings.Id = Guid.NewGuid();
            context.TopicSettings.Add(settings);
        }
        else
        {
            existing.ReportTemplate = settings.ReportTemplate;
            existing.CommandTemplate = settings.CommandTemplate;
        }
        await context.SaveChangesAsync();
    }
}

public class OutboxRepository : IOutboxRepository
{
    private readonly IDbContextFactory<GatewayDbContext> _contextFactory;
    public OutboxRepository(IDbContextFactory<GatewayDbContext> contextFactory) => _contextFactory = contextFactory;

    public async Task AddAsync(OutboxMessage message)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        await context.OutboxMessages.AddAsync(message);
        await context.SaveChangesAsync();
    }

    public async Task<IEnumerable<OutboxMessage>> GetPendingAsync(int limit)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        return await context.OutboxMessages
            .Where(x => x.Status == OutboxStatus.Pending || x.Status == OutboxStatus.Failed)
            .OrderBy(x => x.CreatedAt)
            .Take(limit)
            .ToListAsync();
    }

    public async Task UpdateAsync(OutboxMessage message)
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        context.OutboxMessages.Update(message);
        await context.SaveChangesAsync();
    }

    public async Task<int> GetCountAsync()
    {
        using var context = await _contextFactory.CreateDbContextAsync();
        return await context.OutboxMessages.CountAsync(x => x.Status == OutboxStatus.Pending || x.Status == OutboxStatus.Failed);
    }
}
