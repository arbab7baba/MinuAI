using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;

namespace MinuAI.Tools.Web;

public sealed record WebResult(string Title, string Url, string Snippet, string Published);

/// <summary>
/// Real web search through Brave or Tavily. There is no key baked in: without
/// the user's key the call fails with a clear error instead of inventing results.
/// </summary>
public sealed class WebSearchService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    public string Provider { get; set; } = "";
    public string ApiKey { get; set; } = "";

    public bool Configured =>
        !string.IsNullOrWhiteSpace(ApiKey) &&
        (Provider is "brave" or "tavily");

    public async Task<(bool Ok, List<WebResult> Results, string Error)> SearchAsync(
        string query, int count, CancellationToken ct)
    {
        if (!Configured) return (false, new List<WebResult>(), "web_search_key_required");
        try
        {
            return Provider == "brave"
                ? await BraveAsync(query, count, ct)
                : await TavilyAsync(query, count, ct);
        }
        catch (TaskCanceledException)
        {
            return (false, new List<WebResult>(), "web_search_timeout");
        }
        catch (Exception ex)
        {
            return (false, new List<WebResult>(), "web_search_failed: " + ex.GetType().Name);
        }
    }

    private async Task<(bool, List<WebResult>, string)> BraveAsync(string query, int count, CancellationToken ct)
    {
        var url = "https://api.search.brave.com/res/v1/web/search?q=" +
                  Uri.EscapeDataString(query) + "&count=" + Math.Clamp(count, 1, 20);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-Subscription-Token", ApiKey);
        request.Headers.Add("Accept", "application/json");
        using var response = await Http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            return (false, new List<WebResult>(), "web_search_http_" + (int)response.StatusCode);
        var json = JsonNode.Parse(body) as JsonObject;
        var results = new List<WebResult>();
        if (json?["web"]?["results"] is JsonArray items)
        {
            foreach (var item in items)
            {
                if (item is not JsonObject entry) continue;
                results.Add(new WebResult(
                    entry["title"]?.ToString() ?? "",
                    entry["url"]?.ToString() ?? "",
                    entry["description"]?.ToString() ?? "",
                    entry["age"]?.ToString() ?? entry["page_age"]?.ToString() ?? ""));
            }
        }
        return (true, results, "");
    }

    private async Task<(bool, List<WebResult>, string)> TavilyAsync(string query, int count, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.tavily.com/search");
        var payload = new JsonObject
        {
            ["api_key"] = ApiKey,
            ["query"] = query,
            ["max_results"] = Math.Clamp(count, 1, 20),
            ["include_answer"] = false
        };
        request.Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await Http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            return (false, new List<WebResult>(), "web_search_http_" + (int)response.StatusCode);
        var json = JsonNode.Parse(body) as JsonObject;
        var results = new List<WebResult>();
        if (json?["results"] is JsonArray items)
        {
            foreach (var item in items)
            {
                if (item is not JsonObject entry) continue;
                results.Add(new WebResult(
                    entry["title"]?.ToString() ?? "",
                    entry["url"]?.ToString() ?? "",
                    entry["content"]?.ToString() ?? "",
                    entry["published_date"]?.ToString() ?? ""));
            }
        }
        return (true, results, "");
    }
}
