using System.Diagnostics;
using System.IO.Pipes;
using System.Windows.Forms;
using KaroRail.Core.Notifications;
using KaroRail.Core.Storage;
using KaroRail.Core.Watcher;
using KaroRail.Web;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace KaroRail.Desktop;

internal static class Program
{
    private const string MutexName = @"Local\KaroRail_SingleInstance_v2";
    private const string PipeName = "KaroRail_ActivatePipe_v2";

    [STAThread]
    private static void Main(string[] args)
    {
        bool createdNew;
        using var mutex = new Mutex(initiallyOwned: false, MutexName);
        createdNew = TryAcquireMutex(mutex);

        if (!createdNew)
        {
            if (HasOnlySameBinaryRunning())
            {
                SendPipeCommand("SHOW");
                return;
            }

            ReplaceSupersededInstances();
            createdNew = TryAcquireMutex(mutex, 1500);
            if (!createdNew)
            {
                SendPipeCommand("SHOW");
                return;
            }
        }

        ApplicationConfiguration.Initialize();

        var app = KaroWebServer.CreateApplication(
            args,
            configureOverrides: services =>
            {
                services.AddSingleton<WindowsAlertDispatcher>();
                services.AddSingleton<IAlertDispatcher>(sp => sp.GetRequiredService<WindowsAlertDispatcher>());
            },
            listenUrl: "http://127.0.0.1:0");

        app.StartAsync().GetAwaiter().GetResult();

        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        var appUrl = addresses?.Addresses.FirstOrDefault() ?? "http://127.0.0.1:5055";

        var engine = app.Services.GetRequiredService<WatcherEngine>();
        var alerts = app.Services.GetRequiredService<WindowsAlertDispatcher>();
        var storage = app.Services.GetRequiredService<IAppStorage>();
        var settings = storage.LoadSettingsAsync().GetAwaiter().GetResult();

        var startMinimized = args.Contains("--minimized", StringComparer.OrdinalIgnoreCase) || settings.StartMinimized;
        WindowsStartupHelper.ApplyAutoStart(settings.AutoStartWindows);

        using var form = new MainForm(appUrl, engine, alerts, startMinimized);
        using var pipeCts = new CancellationTokenSource();
        StartActivationPipeServer(form, pipeCts.Token);

        Application.Run(form);

        pipeCts.Cancel();
        app.StopAsync().GetAwaiter().GetResult();
        app.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private static bool TryAcquireMutex(Mutex mutex, int timeoutMs = 0)
    {
        try
        {
            return mutex.WaitOne(timeoutMs, false);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    private static bool HasOnlySameBinaryRunning()
    {
        var currentPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentPath))
            return true;

        var currentPid = Environment.ProcessId;
        foreach (var proc in Process.GetProcessesByName("KaroRail"))
        {
            try
            {
                if (proc.Id == currentPid)
                    continue;
                var otherPath = proc.MainModule?.FileName;
                if (!string.Equals(otherPath, currentPath, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            catch
            {
                return false;
            }
            finally
            {
                proc.Dispose();
            }
        }
        return true;
    }

    private static void ReplaceSupersededInstances()
    {
        SendPipeCommand("EXIT");
        var currentPid = Environment.ProcessId;
        var currentPath = Environment.ProcessPath;

        foreach (var proc in Process.GetProcessesByName("KaroRail"))
        {
            try
            {
                if (proc.Id == currentPid)
                    continue;

                string? otherPath = null;
                try { otherPath = proc.MainModule?.FileName; } catch { }
                if (string.Equals(otherPath, currentPath, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!proc.WaitForExit(1200))
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(1500);
                }
            }
            catch { }
            finally
            {
                proc.Dispose();
            }
        }
    }

    private static void SendPipeCommand(string command)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1200);
            using var writer = new StreamWriter(client);
            writer.WriteLine(command);
            writer.Flush();
        }
        catch
        {
            // Existing instance may still be starting or already closing.
        }
    }

    private static void StartActivationPipeServer(MainForm form, CancellationToken ct)
    {
        Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        PipeName,
                        PipeDirection.In,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    using var reader = new StreamReader(server);
                    var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    if (string.Equals(line, "SHOW", StringComparison.OrdinalIgnoreCase))
                        form.RestoreFromTray();
                    else if (string.Equals(line, "EXIT", StringComparison.OrdinalIgnoreCase))
                        form.RequestGracefulExit();
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(300, ct).ConfigureAwait(false);
                }
            }
        }, ct);
    }
}
