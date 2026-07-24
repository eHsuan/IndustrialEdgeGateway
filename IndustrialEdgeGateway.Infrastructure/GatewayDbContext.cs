using IndustrialEdgeGateway.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace IndustrialEdgeGateway.Infrastructure.Persistence;

public class GatewayDbContext : DbContext
{
    public DbSet<DeviceDefinition> DeviceDefinitions { get; set; }
    public DbSet<VariableDefinition> VariableDefinitions { get; set; }
    public DbSet<EventDefinition> EventDefinitions { get; set; }
    public DbSet<EventLink> EventLinks { get; set; }
    public DbSet<AlarmDefinition> AlarmDefinitions { get; set; }
    public DbSet<OutboxMessage> OutboxMessages { get; set; }
    public DbSet<DeviceLog> DeviceLogs { get; set; }
    public DbSet<TopicSettings> TopicSettings { get; set; }

    public GatewayDbContext(DbContextOptions<GatewayDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DeviceDefinition>().HasKey(x => x.Id);
        modelBuilder.Entity<VariableDefinition>().HasKey(x => x.Id);
        modelBuilder.Entity<EventDefinition>().HasKey(x => x.Id);
        modelBuilder.Entity<EventLink>().HasKey(x => x.Id);
        modelBuilder.Entity<AlarmDefinition>().HasKey(x => x.Id);
        modelBuilder.Entity<OutboxMessage>().HasKey(x => x.Id);
        modelBuilder.Entity<DeviceLog>().HasKey(x => x.Id);
        modelBuilder.Entity<TopicSettings>().HasKey(x => x.Id);
    }
}
