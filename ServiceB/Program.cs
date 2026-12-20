using Microsoft.AspNetCore.Server.Kestrel.Core;
using ServiceB.Services;

var builder = WebApplication.CreateBuilder(args);

var port = int.Parse(Environment.GetEnvironmentVariable("GRPC_PORT") ?? "5002");
builder.WebHost.ConfigureKestrel(options =>
    options.ListenAnyIP(port, listen => listen.Protocols = HttpProtocols.Http2));

builder.Services.AddGrpc();
builder.Services.AddSingleton<CapacityStore>();

var app = builder.Build();
app.MapGrpcService<CapacityGrpcService>();
app.Run();
