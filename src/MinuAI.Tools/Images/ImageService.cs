using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;

namespace MinuAI.Tools.Images;

public sealed record ImageResult(bool Ok, string Path, string Error, string Model);

/// <summary>
/// Calls an OpenAI-compatible /images/generations endpoint. Without a provider
/// that has an image model and a key, it returns a clear error.
/// </summary>
public sealed class ImageService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(2) };
    private readonly string _dataDir;

    public ImageService(string dataDir) => _dataDir = dataDir;

    public async Task<ImageResult> GenerateAsync(string baseUrl, string apiKey, string model,
        string prompt, string size, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) return new ImageResult(false, "", "image_key_required", model);
        if (string.IsNullOrWhiteSpace(baseUrl)) return new ImageResult(false, "", "image_base_url_required", model);
        if (string.IsNullOrWhiteSpace(prompt)) return new ImageResult(false, "", "prompt_required", model);
        try
        {
            var url = baseUrl.TrimEnd('/') + "/images/generations";
            var payload = new JsonObject
            {
                ["model"] = model,
                ["prompt"] = prompt,
                ["n"] = 1,
                ["size"] = string.IsNullOrWhiteSpace(size) ? "1024x1024" : size,
                ["response_format"] = "b64_json"
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
            request.Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await Http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
                return new ImageResult(false, "", "image_http_" + (int)response.StatusCode, model);
            var json = JsonNode.Parse(body) as JsonObject;
            var base64 = json?["data"]?[0]?["b64_json"]?.ToString();
            if (string.IsNullOrWhiteSpace(base64))
                return new ImageResult(false, "", "image_no_data", model);
            var bytes = Convert.FromBase64String(base64);
            var dir = Path.Combine(_dataDir, "images");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "img-" +
                DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff",
                    System.Globalization.CultureInfo.InvariantCulture) + ".png");
            File.WriteAllBytes(path, bytes);
            return new ImageResult(true, path, "", model);
        }
        catch (TaskCanceledException)
        {
            return new ImageResult(false, "", "image_timeout", model);
        }
        catch (Exception ex)
        {
            return new ImageResult(false, "", "image_failed: " + ex.GetType().Name, model);
        }
    }
}
