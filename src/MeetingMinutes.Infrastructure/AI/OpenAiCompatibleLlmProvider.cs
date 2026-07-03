using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MeetingMinutes.Core.AI;
using MeetingMinutes.Core.Configuration;

namespace MeetingMinutes.Infrastructure.AI;

public sealed class OpenAiCompatibleLlmProvider : ILLMProvider
{
    private readonly HttpClient _httpClient;
    private readonly LlmOptions _options;

    public OpenAiCompatibleLlmProvider(HttpClient httpClient, LlmOptions options)
    {
        _httpClient = httpClient;
        _options = options;
    }

    public async Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new InvalidOperationException("LLM ApiKey is empty.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, BuildChatUrl());
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);

        var body = new
        {
            model = _options.Model,
            temperature = _options.Temperature,
            messages = messages.Select(item => new { role = item.Role, content = item.Content })
        };

        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
        response.EnsureSuccessStatusCode();

        using var document = JsonDocument.Parse(responseText);
        var content = document.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString();

        return content ?? "";
    }

    private string BuildChatUrl()
    {
        var baseUrl = _options.BaseUrl.TrimEnd('/');
        if (baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            return baseUrl;
        }

        return baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? $"{baseUrl}/chat/completions"
            : $"{baseUrl}/v1/chat/completions";
    }
}
