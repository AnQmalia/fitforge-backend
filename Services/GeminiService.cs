using System.Net;
using System.Text;
using System.Text.Json;

namespace FitForge.Api.Services;

public class GeminiService
{
    private static readonly string[] DefaultModels =
    [
        "gemini-3.5-flash-lite",
        "gemini-3.6-flash",
        "gemini-3.8-flash",
        "gemini-3.1-flash-lite"
    ];

    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;

    public GeminiService(HttpClient httpClient, IConfiguration configuration)
    {
        _httpClient = httpClient;
        _configuration = configuration;
    }

    public async Task<string> GenerateWorkoutPlanTextAsync(
        string fitnessGoal,
        string experienceLevel,
        string equipmentAvailable)
    {
        var apiKey = _configuration["Gemini:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("Brak klucza Gemini:ApiKey.");

        var configuredModel = _configuration["Gemini:Model"]?.Trim();
        var models = new List<string>();
        if (!string.IsNullOrWhiteSpace(configuredModel))
            models.Add(configuredModel);

        foreach (var fallback in DefaultModels)
        {
            if (!models.Contains(fallback, StringComparer.OrdinalIgnoreCase))
                models.Add(fallback);
        }

        var prompt =
            "Stwórz konkretny, zwięzły tygodniowy plan treningowy (3-4 dni) po polsku dla użytkownika:\n" +
            $"- Cel: {fitnessGoal}\n" +
            $"- Poziom doświadczenia: {experienceLevel}\n" +
            $"- Dostępny sprzęt: {equipmentAvailable}\n\n" +
            "Dla każdego dnia wypisz 4-5 ćwiczeń (nazwa, serie x powtórzenia), a na końcu 2 krótkie zdania wskazówek o przerwach i rozgrzewce. " +
            "Zwróć sam czytelny tekst bez znaczników Markdown (bez ** ani #).";

        HttpStatusCode? lastStatus = null;
        string? lastErrorBody = null;
        var timedOut = false;

        foreach (var model in models)
        {
            var generationConfig = new Dictionary<string, object>
            {
                ["temperature"] = 0.7
            };

            if (model.StartsWith("gemini-3", StringComparison.OrdinalIgnoreCase))
            {
                var thinkingLevel = model.Contains("flash-lite", StringComparison.OrdinalIgnoreCase) ||
                                    model.StartsWith("gemini-3.6-flash", StringComparison.OrdinalIgnoreCase) ||
                                    model.StartsWith("gemini-3.5-flash", StringComparison.OrdinalIgnoreCase)
                    ? "minimal"
                    : "low";

                generationConfig["thinkingConfig"] = new { thinkingLevel };
            }

            var requestBody = new
            {
                systemInstruction = new
                {
                    parts = new[]
                    {
                        new
                        {
                            text = "Jesteś profesjonalnym trenerem personalnym układającym zwięzłe, praktyczne plany treningowe po polsku."
                        }
                    }
                },
                contents = new[]
                {
                    new
                    {
                        role = "user",
                        parts = new[] { new { text = prompt } }
                    }
                },
                generationConfig
            };

            var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.Add("x-goog-api-key", apiKey.Trim());
            request.Content = new StringContent(
                JsonSerializer.Serialize(requestBody),
                Encoding.UTF8,
                "application/json");

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            string responseString;
            try
            {
                using var response = await _httpClient.SendAsync(request, cts.Token);
                lastStatus = response.StatusCode;
                responseString = await response.Content.ReadAsStringAsync(cts.Token);

                if (response.IsSuccessStatusCode)
                {
                    var text = ExtractText(responseString);
                    if (!string.IsNullOrEmpty(text))
                        return text;
                }
                else
                {
                    lastErrorBody = responseString;
                    var canFallback = (int)response.StatusCode is 404 or 429 or 500 or 503;
                    if (!canFallback)
                    {
                        throw new Exception($"Błąd komunikacji z Google Gemini API ({(int)response.StatusCode}): {responseString}");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                timedOut = true;
            }
        }

        if (lastStatus == HttpStatusCode.ServiceUnavailable)
            throw new Exception("Wszystkie modele Google Gemini są chwilowo przeciążone (503). Spróbuj ponownie za chwilę.");

        if (lastStatus == HttpStatusCode.TooManyRequests)
            throw new Exception("Przekroczono limit zapytań Google Gemini (429). Odczekaj chwilę i spróbuj ponownie.");

        if (timedOut)
            throw new Exception("Google Gemini nie odpowiedział na czas. Spróbuj ponownie za chwilę.");

        throw new Exception($"Błąd komunikacji z Google Gemini API ({(int?)lastStatus}): {lastErrorBody}");
    }

    private static string? ExtractText(string responseString)
    {
        using var doc = JsonDocument.Parse(responseString);
        if (!doc.RootElement.TryGetProperty("candidates", out var candidates) ||
            candidates.GetArrayLength() == 0 ||
            !candidates[0].TryGetProperty("content", out var contentElement) ||
            !contentElement.TryGetProperty("parts", out var parts))
        {
            return null;
        }

        var sb = new StringBuilder();
        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("thought", out var isThought) && isThought.ValueKind == JsonValueKind.True)
                continue;

            if (part.TryGetProperty("text", out var textElement))
            {
                var piece = textElement.GetString();
                if (!string.IsNullOrEmpty(piece))
                    sb.Append(piece);
            }
        }

        var result = sb.ToString().Trim();
        return string.IsNullOrEmpty(result) ? null : result;
    }
}
