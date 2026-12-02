using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ECafe.AlertRelay;

public sealed class TelegramSender(HttpClient client, RelaySettings settings)
{
    /// <summary>Yalniz sabit Telegram hostuna ID/severity/say gonderir; webhook metni ve URL-leri oturulmur.</summary>
    public async Task<SendOutcome> SendAsync(Delivery item, CancellationToken cancellationToken)
    {
        if (item.ProjectId != settings.ProjectId || !Regex.IsMatch(item.IssueId, @"\A[1-9][0-9]{0,19}\z")
            || item.Level is not ("error" or "fatal") || item.Count is < 1 or > 100000)
            return new(SendDisposition.PermanentFailure);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        cancellationToken = timeout.Token;
        var text = $"ECafe | Production | {item.Level.ToUpperInvariant()}\n" +
            $"Issue: {item.IssueId}\nQruplasdirilmis xeberdarliq: {item.Count}\n" +
            $"https://sentry.io/organizations/{settings.Organization}/issues/{item.IssueId}/";
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://api.telegram.org/bot{settings.TelegramToken}/sendMessage")
        {
            Content = JsonContent.Create(new { chat_id = settings.ChatId, text, protect_content = true,
                link_preview_options = new { is_disabled = true } })
        };
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var buffer = new MemoryStream();
            var chunk = new byte[1024];
            while (true)
            {
                var read = await stream.ReadAsync(chunk, cancellationToken);
                if (read == 0) break;
                if (buffer.Length + read > 8192) return new(SendDisposition.Retry);
                buffer.Write(chunk, 0, read);
            }
            using var json = JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { MaxDepth = 16 });
            var root = json.RootElement;
            if (response.IsSuccessStatusCode && root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True
                && root.TryGetProperty("result", out var result) && result.TryGetProperty("message_id", out var id)
                && id.TryGetInt64(out var messageId) && messageId > 0) return new(SendDisposition.Accepted);
            if ((int)response.StatusCode == 429)
            {
                var delay = 60;
                if (root.TryGetProperty("parameters", out var parameters) && parameters.TryGetProperty("retry_after", out var retry)
                    && retry.TryGetInt32(out var seconds)) delay = Math.Clamp(seconds, 1, 3600);
                return new(SendDisposition.Retry, delay);
            }
            return new((int)response.StatusCode is 400 or 401 or 403 ? SendDisposition.PermanentFailure : SendDisposition.Retry);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            // Exception mesaji bot tokenli request URI-ni saxlayir; hec vaxt loglanmir.
            return new(SendDisposition.Retry);
        }
    }
}
