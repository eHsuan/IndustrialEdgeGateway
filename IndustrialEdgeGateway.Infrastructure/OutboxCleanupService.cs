using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IndustrialEdgeGateway.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IndustrialEdgeGateway.Infrastructure.Services;

public class OutboxCleanupService : BackgroundService
{
    private readonly ILogger<OutboxCleanupService> _logger;
    private readonly IServiceProvider _serviceProvider;

    public OutboxCleanupService(ILogger<OutboxCleanupService> logger, IServiceProvider serviceProvider)
    {
        _logger = logger;
        _serviceProvider = serviceProvider;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Outbox Cleanup Service starting...");

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _serviceProvider.CreateScope();
                    var context = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();

                    // Purge messages older than 24 hours that are already SENT
                    var cutoff = DateTime.UtcNow.AddHours(-24);
                    var messagesToPurge = await context.OutboxMessages
                        .Where(x => x.Status == Domain.Entities.OutboxStatus.Sent && x.SentAt < cutoff)
                        .ToListAsync(stoppingToken);

                    if (messagesToPurge.Any())
                    {
                        _logger.LogInformation("Purging {Count} old outbox messages...", messagesToPurge.Count);
                        context.OutboxMessages.RemoveRange(messagesToPurge);
                        await context.SaveChangesAsync(stoppingToken);
                    }
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    _logger.LogError(ex, "Error during outbox cleanup");
                }

                // Run once per hour
                await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Outbox Cleanup Service is stopping due to cancellation.");
        }
    }
}
