using DnsCap.Service;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);
var options = CollectorOptions.FromEnvironment();
if (args.Contains("--inspect-queue"))
{
    Console.WriteLine($"queue_count={await Worker.InspectQueueAsync(options)}");
    return;
}
builder.Services.AddWindowsService(serviceOptions => serviceOptions.ServiceName = "DnsCap");
builder.Services.AddSystemd();
options.Validate();
builder.Services.AddSingleton(options);
builder.Services.AddHostedService<Worker>();

using var host = builder.Build();
await host.StartAsync();
if (options.ReplayPath is not null)
{
    var worker = (Worker)host.Services.GetServices<IHostedService>().Single(service => service is Worker);
    await worker.ExecuteTask!;
    await host.StopAsync();
}
else await host.WaitForShutdownAsync();
