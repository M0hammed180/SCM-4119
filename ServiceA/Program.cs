using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using ServiceA;
using ServiceB.Grpc;

var builder = WebApplication.CreateBuilder(args);

var port = Environment.GetEnvironmentVariable("HTTP_PORT") ?? "5001";
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

var secret = Environment.GetEnvironmentVariable("JWT_SECRET");
if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32)
    throw new InvalidOperationException("JWT_SECRET environment variable (32+ chars) is required");
var issuer = Environment.GetEnvironmentVariable("JWT_ISSUER") ?? "scm-4119-issuer";
var audience = Environment.GetEnvironmentVariable("JWT_AUDIENCE") ?? "scm-4119-api";

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
            ValidateIssuer = true,
            ValidIssuer = issuer,
            ValidateAudience = true,
            ValidAudience = audience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,
            RoleClaimType = "role",
            NameClaimType = "sub",
            ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 }
        };
    });
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Admin", p => p.RequireRole("admin"));

var capacityUrl = Environment.GetEnvironmentVariable("CAPACITY_GRPC_URL") ?? "http://localhost:5002";
builder.Services.AddGrpcClient<CapacityService.CapacityServiceClient>(o => o.Address = new Uri(capacityUrl));
builder.Services.AddSingleton<RentalService>();
builder.Services.AddSingleton<WebSocketHub>();
builder.Services.AddOpenApi();

var app = builder.Build();

app.Use(async (ctx, next) =>
{
    try { await next(); }
    catch (RuleException ex)
    {
        ctx.Response.StatusCode = ex.Status;
        await ctx.Response.WriteAsJsonAsync(new { error = ex.Message });
    }
});

app.UseWebSockets();
app.UseAuthentication();
app.UseAuthorization();

app.MapOpenApi();
app.MapGet("/swagger", () => Results.Content("""
<!DOCTYPE html><html><head><title>Rental API</title>
<link rel="stylesheet" href="https://unpkg.com/swagger-ui-dist@5/swagger-ui.css"></head>
<body><div id="ui"></div>
<script src="https://unpkg.com/swagger-ui-dist@5/swagger-ui-bundle.js"></script>
<script>SwaggerUIBundle({ url: '/openapi/v1.json', dom_id: '#ui' });</script>
</body></html>
""", "text/html"));

var api = app.MapGroup("/api").RequireAuthorization();

api.MapPost("/rentals", async (RentalRequest req, RentalService svc, WebSocketHub hub) =>
{
    var r = await svc.CreateAsync(req);
    await hub.PublishAsync(r.Rental.ResourceId, r.Rental.Id, "Created", r.Remaining);
    return Results.Created($"/api/rentals/{r.Rental.Id}", r.Rental);
});

api.MapGet("/rentals/{id}", (string id, RentalService svc) =>
    svc.Get(id) is { } r ? Results.Ok(r) : Results.NotFound(new { error = "rental not found" }));

api.MapPut("/rentals/{id}", async (string id, RentalRequest req, RentalService svc, WebSocketHub hub) =>
{
    var r = await svc.UpdateAsync(id, req);
    await hub.PublishAsync(r.Rental.ResourceId, r.Rental.Id, "Updated", r.Remaining);
    return Results.Ok(r.Rental);
}).RequireAuthorization("Admin");

api.MapDelete("/rentals/{id}", async (string id, RentalService svc, WebSocketHub hub) =>
{
    var r = await svc.CancelAsync(id);
    await hub.PublishAsync(r.Rental.ResourceId, r.Rental.Id, "Cancelled", r.Remaining);
    return Results.NoContent();
}).RequireAuthorization("Admin");

api.MapGet("/resources/{id}/availability", async (string id, RentalService svc) =>
{
    var a = await svc.GetAvailabilityAsync(id);
    return Results.Ok(new { resourceId = a.ResourceId, capacity = a.Capacity, available = a.Available });
});

api.MapPost("/reset", async (RentalService svc) =>
{
    await svc.ResetAsync();
    return Results.Ok(new { message = "data reset" });
}).RequireAuthorization("Admin");

app.Map("/ws", async (HttpContext ctx, WebSocketHub hub, RentalService svc) =>
{
    if (!ctx.WebSockets.IsWebSocketRequest)
    {
        ctx.Response.StatusCode = 400;
        return;
    }
    using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
    var conn = new WsConnection(socket);
    var id = hub.Add(conn);
    var buffer = new byte[4096];
    try
    {
        while (socket.State == WebSocketState.Open)
        {
            var result = await socket.ReceiveAsync(buffer, CancellationToken.None);
            if (result.MessageType == WebSocketMessageType.Close) break;
            var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
            try
            {
                using var doc = JsonDocument.Parse(text);
                var action = doc.RootElement.TryGetProperty("action", out var a) ? a.GetString() : null;
                var rid = doc.RootElement.TryGetProperty("resourceId", out var r) ? r.GetString() : null;
                if (action != "subscribe" || string.IsNullOrWhiteSpace(rid))
                {
                    await conn.SendAsync(new { type = "error", message = "send {\"action\":\"subscribe\",\"resourceId\":\"...\"}" });
                    continue;
                }
                await svc.GetAvailabilityAsync(rid);
                lock (conn.Resources) conn.Resources.Add(rid);
                await conn.SendAsync(new { type = "subscribed", resourceId = rid });
            }
            catch (JsonException)
            {
                await conn.SendAsync(new { type = "error", message = "invalid JSON" });
            }
            catch (RuleException ex)
            {
                await conn.SendAsync(new { type = "error", message = ex.Message });
            }
        }
    }
    catch (WebSocketException) { }
    finally { hub.Remove(id); }
}).RequireAuthorization();

app.MapSoap();
app.Run();
