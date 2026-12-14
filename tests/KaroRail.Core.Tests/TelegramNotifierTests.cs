using System.Net;
using KaroRail.Core.Models;
using KaroRail.Core.Notifications;

namespace KaroRail.Core.Tests;

public class TelegramNotifierTests
{
    private sealed class CaptureHandler : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"ok":true}""")
            };
        }
    }

    [Fact]
    public async Task SendMessageAsync_PostsToConfiguredCustomGatewayBaseUrl()
    {
        var handler = new CaptureHandler();
        using var notifier = new TelegramNotifier(_ => new HttpClient(handler));
        var settings = new AppSettings
        {
            TelegramBotToken = "1234:TOKEN",
            TelegramChatId = "123456789",
            TelegramApiBaseUrl = "https://example-worker.workers.dev/",
            RajaProxyUrl = "http://127.0.0.1:9999"
        };

        var (ok, error) = await notifier.SendMessageAsync(settings, "سلام تست");

        Assert.True(ok);
        Assert.Null(error);
        Assert.NotNull(handler.LastRequest);
        Assert.Equal("https://example-worker.workers.dev/bot1234:TOKEN/sendMessage", handler.LastRequest!.RequestUri!.ToString());
        Assert.Contains("chat_id=123456789", handler.LastBody);
    }

    [Fact]
    public async Task SendMessageAsync_UsesDefaultTelegramApiUrlWhenBaseUrlIsEmpty()
    {
        var handler = new CaptureHandler();
        using var notifier = new TelegramNotifier(_ => new HttpClient(handler));
        var settings = new AppSettings
        {
            TelegramBotToken = "1234:TOKEN",
            TelegramChatId = "123456789",
            TelegramApiBaseUrl = ""
        };

        var (ok, _) = await notifier.SendMessageAsync(settings, "hello");

        Assert.True(ok);
        Assert.Equal("https://api.telegram.org/bot1234:TOKEN/sendMessage", handler.LastRequest!.RequestUri!.ToString());
    }

    [Fact]
    public async Task SendMessageAsync_FailsCleanlyWhenTokenOrChatIdMissing()
    {
        using var notifier = new TelegramNotifier();
        var (ok, error) = await notifier.SendMessageAsync(new AppSettings(), "test");

        Assert.False(ok);
        Assert.NotNull(error);
    }
}
