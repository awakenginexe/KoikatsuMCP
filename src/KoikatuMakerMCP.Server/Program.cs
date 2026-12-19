using KoikatuMakerMCP.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// MCP stdio server. stdout carries the protocol ONLY: never write anything else to it (logs go to a file).
var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddProvider(new FileLoggerProvider(LogLocation.Resolve()));
builder.Logging.SetMinimumLevel(LogLevel.Information);

builder.Services.AddSingleton<PluginSession>();
builder.Services
    .AddMcpServer(o =>
    {
        o.ServerInfo = new() { Name = "koikatu-maker-mcp", Version = "0.3.0" };
        o.ServerInstructions = Instructions.Text;
    })
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

await builder.Build().RunAsync();
