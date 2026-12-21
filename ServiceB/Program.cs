using Shared;
using ServiceB.Services;
using Microsoft.AspNetCore.Server.Kestrel.Core;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    if (Environment.GetEnvironmentVariable("CONTAINER_MODE") == "1")
    {
        options.ListenAnyIP(5102, listener => listener.Protocols = HttpProtocols.Http2);
        return;
    }
    options.ListenLocalhost(5102, listener =>
    {
        listener.Protocols = HttpProtocols.Http2;
    });
});

var configPath = Path.Combine(
    AppContext.BaseDirectory,
    "assignment-config.json"
);

var config = ConfigLoader.Load(configPath);

builder.Services.AddSingleton(config);
builder.Services.AddSingleton<CapacityManager>();
builder.Services.AddGrpc();

var app = builder.Build();

app.MapGrpcService<CapacityService>();

app.Run();

