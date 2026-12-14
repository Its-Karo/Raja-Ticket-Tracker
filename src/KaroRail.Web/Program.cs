using KaroRail.Core.Models;
using KaroRail.Web;

var openBrowser = false;
var host = "127.0.0.1";
var port = 5055;
string? explicitUrls = null;
var passThrough = new List<string>();

for (var i = 0; i < args.Length; i++)
{
    var arg = args[i];
    switch (arg)
    {
        case "--help" or "-h":
            PrintHelp();
            return;
        case "--version" or "-v":
            Console.WriteLine($"{KaroRailInfo.Name} v{KaroRailInfo.Version} — {KaroRailInfo.Subtitle} (by {KaroRailInfo.Developer})");
            return;
        case "--open":
            openBrowser = true;
            break;
        case "--headless":
            openBrowser = false;
            break;
        case "--port" or "-p" when i + 1 < args.Length && int.TryParse(args[i + 1], out var p):
            port = Math.Clamp(p, 1, 65535);
            i++;
            break;
        case "--host" when i + 1 < args.Length:
            host = args[++i];
            break;
        case "--urls" when i + 1 < args.Length:
            explicitUrls = args[++i];
            passThrough.Add(arg);
            passThrough.Add(explicitUrls);
            break;
        default:
            passThrough.Add(arg);
            break;
    }
}

var listenUrl = explicitUrls ?? Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? $"http://{host}:{port}";
var app = KaroWebServer.CreateApplication(passThrough.ToArray(), listenUrl: listenUrl);

app.Lifetime.ApplicationStarted.Register(() =>
{
    var displayUrl = listenUrl.Replace("0.0.0.0", "127.0.0.1", StringComparison.Ordinal);
    Console.WriteLine($"[{KaroRailInfo.Name}] {KaroRailInfo.Subtitle} v{KaroRailInfo.Version} is running at {displayUrl}");
    Console.WriteLine($"[{KaroRailInfo.Name}] Press Ctrl+C to stop.");
    if (openBrowser)
        KaroWebServer.TryOpenBrowser(displayUrl);
});

await app.RunAsync();

static void PrintHelp()
{
    Console.WriteLine($"""
        {KaroRailInfo.Name} v{KaroRailInfo.Version} — {KaroRailInfo.Subtitle}
        Developer: {KaroRailInfo.Developer} | {KaroRailInfo.GitHubRepoUrl}
        License: {KaroRailInfo.LicenseName}

        Usage:
          KaroRail.Web [options]

        Options:
          -p, --port <port>   Listen port (default: 5055)
          --host <host>       Bind address (default: 127.0.0.1, use 0.0.0.0 for LAN)
          --open              Open the web dashboard in your default browser
          --headless          Run in background/server mode without opening a browser
          -v, --version       Show version information
          -h, --help          Show this help message
        """);
}
