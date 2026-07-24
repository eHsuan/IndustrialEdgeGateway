using System;
using System.Threading;
using System.Threading.Tasks;
using IndustrialEdgeGateway.Application.Expressions;
using IndustrialEdgeGateway.Application.Services;
using IndustrialEdgeGateway.Domain.Interfaces;
using IndustrialEdgeGateway.Infrastructure.Adapters;
using IndustrialEdgeGateway.Infrastructure.Mqtt;
using IndustrialEdgeGateway.Infrastructure.Persistence;
using IndustrialEdgeGateway.Infrastructure.Repositories;
using IndustrialEdgeGateway.Infrastructure.Services;
using IndustrialEdgeGateway.Infrastructure.Factories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Serilog;
using System.Collections.Generic;
using WinFormApp = System.Windows.Forms.Application;

namespace IndustrialEdgeGateway.WinForms;

public class WinFormsSink : Serilog.Core.ILogEventSink
{
    private readonly MainForm _mainForm;
    public WinFormsSink(MainForm mainForm) => _mainForm = mainForm;

    public void Emit(Serilog.Events.LogEvent logEvent)
    {
        var message = logEvent.RenderMessage();
        string level = logEvent.Level switch
        {
            Serilog.Events.LogEventLevel.Information => "Info",
            Serilog.Events.LogEventLevel.Warning => "Warning",
            Serilog.Events.LogEventLevel.Error => "Error",
            Serilog.Events.LogEventLevel.Fatal => "Error",
            _ => "Info"
        };
        _mainForm.AddLog(message, level);
    }
}

static class Program
{
    [STAThread]
    static void Main()
    {
        WinFormApp.SetHighDpiMode(System.Windows.Forms.HighDpiMode.SystemAware);
        WinFormApp.EnableVisualStyles();
        WinFormApp.SetCompatibleTextRenderingDefault(false);

        var host = CreateHostBuilder().Build();

        // 1. Initialize Database FIRST before anything else
        using (var scope = host.Services.CreateScope())
        {
            var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<GatewayDbContext>>();
            using var context = factory.CreateDbContext();
            
            // 強制重新建立資料庫以確保 IsTraceItem 等新欄位生效
            // 注意：這會清空舊資料，但能解決 Schema 衝突
            // context.Database.EnsureDeleted();
            context.Database.EnsureCreated();
        }

        // 2. Now it is safe to create the UI and load data
        var mainForm = host.Services.GetRequiredService<MainForm>();
        var logPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs", "log-.txt");

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore", Serilog.Events.LogEventLevel.Warning)
            .WriteTo.Console()
            .WriteTo.Sink(new WinFormsSink(mainForm))
            .WriteTo.File(logPath, 
                rollingInterval: RollingInterval.Day,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();

        var cts = new CancellationTokenSource();
        Task.Run(() => host.RunAsync(cts.Token));

        WinFormApp.Run(mainForm);
        cts.Cancel();
        host.Dispose();
    }

    static IHostBuilder CreateHostBuilder() =>
        Microsoft.Extensions.Hosting.Host.CreateDefaultBuilder()
            .UseSerilog() // Enable Serilog for all background services
            .ConfigureServices((hostContext, services) =>
            {
              //  services.AddDbContextFactory<GatewayDbContext>(options => options.UseSqlite("Data Source=gateway.db"));
             services.AddDbContextFactory<GatewayDbContext>(options =>
              {
                  // 確保資料庫路徑是相對於 EXE 的執行目錄
                  var dbPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gateway.db");
                  options.UseSqlite($"Data Source={dbPath}");
              });
    // Device Factory Logic
                services.AddSingleton<DeviceAdapterFactory>();
                // services.AddSingleton<IDeviceAdapter>(sp => sp.GetRequiredService<DeviceAdapterFactory>().CreateAdapter()); // Removed

                services.AddSingleton<MqttService>();
                services.AddSingleton<IMetricsService, MetricsService>();
                services.AddSingleton<IDataSnapshotService, DataSnapshotService>();
                services.AddSingleton<AlarmService>();
                services.AddSingleton<DeviceLogService>();
                services.AddSingleton<IConfigRepository, ConfigRepository>();
                services.AddSingleton<IOutboxRepository, OutboxRepository>();
                services.AddSingleton<ExpressionParser>();
                services.AddSingleton<EventEngine>();
                // 同時註冊為 Singleton，讓 UI 可以直接拿到同一個執行中的實例呼叫 RestartDevice()
                services.AddSingleton<DeviceManagerService>();
                services.AddHostedService(sp => sp.GetRequiredService<DeviceManagerService>());
                services.AddHostedService<MqttPublishService>();
                services.AddHostedService<MqttCommandService>();
                services.AddHostedService<OutboxCleanupService>();
                services.AddSingleton<MainForm>();
            });
}
