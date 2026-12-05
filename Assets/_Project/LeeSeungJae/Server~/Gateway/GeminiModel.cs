using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EmployeeGateway;

internal sealed class RoutingEmployeeModel(OpenAiModel openAi, GeminiModel gemini, IConfiguration config) : IEmployeeModel
{
    private IEmployeeModel SelectProvider()
    {
        string? provider = config["LLM:Provider"]?.Trim();
        if (string.Equals(provider, "Gemini", StringComparison.OrdinalIgnoreCase)) return gemini;
        if (string.Equals(provider, "OpenAI", StringComparison.OrdinalIgnoreCase)) return openAi;

        string? geminiKey = GeminiModel.ReadApiKey();
        return !string.IsNullOrEmpty(geminiKey) ? gemini : openAi;
    }

    public Task<string> GenerateAsync(EmployeeRequest request, bool dialogue, Stopwatch networkTime, CancellationToken cancellation) =>
        SelectProvider().GenerateAsync(request, dialogue, networkTime, cancellation);

    public Task<string> EvaluateAsync(string traits, Stopwatch networkTime, CancellationToken cancellation) =>
        SelectProvider().EvaluateAsync(traits, networkTime, cancellation);
}

internal sealed class GeminiModel(IHttpClientFactory clients, IConfiguration config, ILogger<GeminiModel> logger) : IEmployeeModel
{
    private const string AiStudioEndpointPrefix = "https://generativelanguage.googleapis.com/v1beta/models/";
    private const string VertexExpressEndpointPrefix = "https://aiplatform.googleapis.com/v1/publishers/google/models/";
    private const string VertexExpressBetaEndpointPrefix = "https://aiplatform.googleapis.com/v1beta1/publishers/google/models/";
    private const string EndpointSuffix = ":generateContent";
    private const int MaxResponseBytes = 64 * 1024;
    private const int MaxErrorPeekBytes = 4 * 1024;

    internal readonly record struct EndpointSpec(string Name, string Prefix);
    private readonly record struct CachedRoute(EndpointSpec Endpoint, string Model, bool IncludeThinkingConfig);

    private readonly ConcurrentDictionary<string, CachedRoute> cachedRoutes = new();

    private static object Choice(string[] values) => new { type = "STRING", @enum = values };

    private static readonly object DecisionSchema = new
    {
        type = "OBJECT",
        properties = new
        {
            intent = Choice(Decision.Intents),
            target = Choice([.. Decision.Products, .. Decision.EventTargets, "DEFAULT", "CLICKED", "NONE"]),
            tone = Choice(Decision.Tones),
            reaction = Choice([.. Decision.WorkReactions, "NONE"])
        },
        required = new[] { "intent", "target", "tone", "reaction" }
    };

    private static readonly object StatSchema = new
    {
        type = "INTEGER",
        minimum = PersonaBalance.MinStat,
        maximum = PersonaBalance.MaxStat
    };

    private static readonly object MultiplierSchema = new
    {
        type = "NUMBER",
        minimum = PersonaBalance.MinMultiplier,
        maximum = PersonaBalance.MaxMultiplier
    };

    private static readonly object PersonaSchema = new
    {
        type = "OBJECT",
        properties = new
        {
            claimStyle = Choice(PersonaBalance.Styles),
            diligence = StatSchema,
            laziness = StatSchema,
            loyalty = StatSchema,
            workStressMultiplier = MultiplierSchema,
            workFatigueMultiplier = MultiplierSchema,
            wageSensitivityMultiplier = MultiplierSchema
        },
        required = new[]
        {
            "claimStyle", "diligence", "laziness", "loyalty",
            "workStressMultiplier", "workFatigueMultiplier", "wageSensitivityMultiplier"
        }
    };

    public Task<string> EvaluateAsync(string traits, Stopwatch networkTime, CancellationToken cancellation) =>
        SendAsync("Persona", PersonaPrompt.Instructions, new { traits }, PersonaSchema, isDialogue: false, networkTime, cancellation);

    public Task<string> GenerateAsync(EmployeeRequest request, bool dialogue, Stopwatch networkTime, CancellationToken cancellation)
    {
        object gameState = dialogue ? new { speaker = "사장님(점장)", request.Utterance, request.Employee, request.Decision }
                                    : new { speaker = "사장님(점장)", request.Utterance, request.Employee };
        return SendAsync(
            dialogue ? "Dialogue" : "Classification",
            dialogue ? EmployeePrompts.Dialogue : EmployeePrompts.Classify,
            gameState,
            dialogue ? null : DecisionSchema,
            isDialogue: dialogue,
            networkTime,
            cancellation);
    }

    internal static string? ReadApiKey()
    {
        try
        {
            string? key = Environment.GetEnvironmentVariable("GEMINI_API_KEY")?.Trim();
            if (!string.IsNullOrEmpty(key)) return key;
            return Environment.GetEnvironmentVariable("GOOGLE_API_KEY")?.Trim();
        }
        catch (System.Security.SecurityException)
        {
            return null;
        }
    }

    private async Task<string> SendAsync(
        string operation,
        string instructions,
        object input,
        object? responseSchema,
        bool isDialogue,
        Stopwatch networkTime,
        CancellationToken cancellation)
    {
        string? rawModel = config["Gemini:" + operation + "Model"]?.Trim();
        if (!Contract.HasText(rawModel, 128) ||
            rawModel!.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_')) ||
            !int.TryParse(config["Gemini:" + operation + "MaxOutputTokens"], out int limit) || limit is < 16 or > 4096 ||
            !int.TryParse(config["Gemini:" + operation + "TimeoutSeconds"], out int seconds) || seconds is < 1 or > 120)
        {
            throw GeminiConfigurationError();
        }
        string model = rawModel!;

        string? rawKey = ReadApiKey();
        if (!Contract.HasText(rawKey, 1024) ||
            rawKey!.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~' or '+' or '/' or '=')))
        {
            throw GeminiConfigurationError();
        }
        string key = rawKey!;

        var endpoints = ResolveEndpointCandidates(key, config);
        var candidateModels = ResolveCandidateModels(model, config);
        string cacheKey = $"{ComputeSha256Hex(key)}:{operation}";

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(seconds));
        using var http = clients.CreateClient("Gemini");

        try
        {
            networkTime.Start();

            CachedRoute? failedCachedRoute = null;
            HttpStatusCode? lastStatus = null;
            string lastReason = "HTTP_ERROR";
            bool sawAuthFailure = false;

            if (cachedRoutes.TryGetValue(cacheKey, out CachedRoute cached))
            {
                var attempt = await TryAttemptAsync(
                    http, cached.Endpoint, cached.Model, cached.IncludeThinkingConfig,
                    operation, instructions, input, responseSchema, limit, key, isDialogue, networkTime, deadline.Token);
                if (attempt.Succeeded)
                {
                    return attempt.Text!;
                }

                cachedRoutes.TryRemove(new KeyValuePair<string, CachedRoute>(cacheKey, cached));
                failedCachedRoute = cached;
                lastStatus = attempt.Status;
                lastReason = attempt.SafeReason;
                if (IsAuthFailure(attempt.Status, attempt.SafeReason))
                {
                    sawAuthFailure = true;
                }

                if (ShouldAbortImmediately(attempt.Status))
                {
                    throw MapStatus(attempt.Status, attempt.SafeReason);
                }
            }

            foreach (EndpointSpec endpoint in endpoints)
            {
                foreach (string candidateModel in candidateModels)
                {
                    bool modelUsesThinking =
                        candidateModel.Contains("2.5", StringComparison.OrdinalIgnoreCase) ||
                        candidateModel.Contains("gemini-3", StringComparison.OrdinalIgnoreCase);
                    bool includeThinking = modelUsesThinking;

                    if (failedCachedRoute is { } failed &&
                        failed.Endpoint == endpoint &&
                        string.Equals(failed.Model, candidateModel, StringComparison.Ordinal) &&
                        failed.IncludeThinkingConfig == includeThinking)
                    {
                        if (!includeThinking)
                        {
                            continue;
                        }
                        includeThinking = false;
                    }

                    var attempt = await TryAttemptAsync(
                        http, endpoint, candidateModel, includeThinking,
                        operation, instructions, input, responseSchema, limit, key, isDialogue, networkTime, deadline.Token);

                    if (!attempt.Succeeded &&
                        includeThinking &&
                        attempt.Status == HttpStatusCode.BadRequest &&
                        !IsAuthFailure(attempt.Status, attempt.SafeReason))
                    {
                        includeThinking = false;
                        attempt = await TryAttemptAsync(
                            http, endpoint, candidateModel, includeThinkingConfig: false,
                            operation, instructions, input, responseSchema, limit, key, isDialogue, networkTime, deadline.Token);
                    }

                    if (attempt.Succeeded)
                    {
                        cachedRoutes[cacheKey] = new CachedRoute(endpoint, candidateModel, includeThinking);
                        logger.LogInformation(
                            "Gemini route active operation={Operation} endpoint={Endpoint} model={Model} thinking={Thinking}",
                            operation,
                            endpoint.Name,
                            candidateModel,
                            includeThinking);
                        return attempt.Text!;
                    }

                    lastStatus = attempt.Status;
                    lastReason = attempt.SafeReason;
                    if (IsAuthFailure(attempt.Status, attempt.SafeReason))
                    {
                        sawAuthFailure = true;
                    }

                    if (ShouldAbortImmediately(attempt.Status))
                    {
                        throw MapStatus(attempt.Status, attempt.SafeReason);
                    }

                    if (IsAuthFailure(attempt.Status, attempt.SafeReason))
                    {
                        break;
                    }
                }
            }

            if (sawAuthFailure && lastStatus is not HttpStatusCode.TooManyRequests)
            {
                throw MapStatus(HttpStatusCode.Unauthorized, "API_KEY_INVALID");
            }

            throw MapStatus(lastStatus ?? HttpStatusCode.BadRequest, lastReason);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { throw GatewayError.Timeout(); }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        { throw GatewayError.InvalidResponse(); }
        catch (HttpRequestException) { throw GatewayError.Unavailable(); }
        catch (IOException) { throw GatewayError.Unavailable(); }
        catch (JsonException) { throw GatewayError.InvalidResponse(); }
        catch (InvalidOperationException) { throw GatewayError.InvalidResponse(); }
        finally { networkTime.Stop(); }
    }

    private readonly record struct AttemptResult(
        bool Succeeded,
        string? Text,
        HttpStatusCode Status,
        string SafeReason);

    private async Task<AttemptResult> TryAttemptAsync(
        HttpClient http,
        EndpointSpec endpoint,
        string model,
        bool includeThinkingConfig,
        string operation,
        string instructions,
        object input,
        object? responseSchema,
        int maxOutputTokens,
        string apiKey,
        bool isDialogue,
        Stopwatch networkTime,
        CancellationToken cancellationToken)
    {
        var body = BuildRequestBody(instructions, input, responseSchema, maxOutputTokens, model, includeThinkingConfig);
        string url = endpoint.Prefix + model + EndpointSuffix;

        using HttpResponseMessage response = await SendRequestAsync(http, url, apiKey, body, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            (string googleStatus, string safeReason) = await ReadBoundedErrorInfoAsync(response.Content, response.StatusCode, cancellationToken);
            logger.LogWarning(
                "Gemini attempt rejected operation={Operation} endpoint={Endpoint} model={Model} thinking={Thinking} status={HttpStatus} googleStatus={GoogleStatus} reason={Reason}",
                operation,
                endpoint.Name,
                model,
                includeThinkingConfig,
                (int)response.StatusCode,
                googleStatus,
                safeReason);
            return new AttemptResult(false, null, response.StatusCode, safeReason);
        }

        if (response.Content.Headers.ContentLength > MaxResponseBytes) throw GatewayError.InvalidResponse();
        await response.Content.LoadIntoBufferAsync(MaxResponseBytes, cancellationToken);
        networkTime.Stop();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken), Contract.Document);
        return new AttemptResult(true, ExtractText(doc.RootElement, isDialogue), HttpStatusCode.OK, "OK");
    }

    private static Dictionary<string, object?> BuildRequestBody(
        string instructions,
        object input,
        object? responseSchema,
        int maxOutputTokens,
        string model,
        bool includeThinkingConfig)
    {
        var generationConfig = new Dictionary<string, object?>
        {
            ["maxOutputTokens"] = maxOutputTokens
        };
        if (includeThinkingConfig)
        {
            if (model.Contains("2.5", StringComparison.OrdinalIgnoreCase))
            {
                generationConfig["thinkingConfig"] = new { thinkingBudget = 0 };
            }
            else if (model.Contains("gemini-3", StringComparison.OrdinalIgnoreCase))
            {
                generationConfig["thinkingConfig"] = new { thinkingLevel = "minimal" };
            }
        }
        if (responseSchema != null)
        {
            generationConfig["responseMimeType"] = "application/json";
            generationConfig["responseSchema"] = responseSchema;
        }

        return new Dictionary<string, object?>
        {
            ["systemInstruction"] = new { parts = new[] { new { text = instructions } } },
            ["contents"] = new[]
            {
                new { role = "user", parts = new[] { new { text = JsonSerializer.Serialize(input, Contract.Json) } } }
            },
            ["generationConfig"] = generationConfig
        };
    }

    internal static IReadOnlyList<EndpointSpec> ResolveEndpointCandidates(string apiKey, IConfiguration config)
    {
        var vertexV1 = new EndpointSpec("VertexExpress", VertexExpressEndpointPrefix);
        var vertexBeta = new EndpointSpec("VertexExpressBeta", VertexExpressBetaEndpointPrefix);
        var aiStudio = new EndpointSpec("AIStudio", AiStudioEndpointPrefix);

        string? mode = config["Gemini:EndpointMode"]?.Trim();
        if (string.Equals(mode, "VertexExpress", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mode, "Vertex", StringComparison.OrdinalIgnoreCase))
        {
            return [vertexV1, vertexBeta];
        }

        if (string.Equals(mode, "AIStudio", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mode, "Studio", StringComparison.OrdinalIgnoreCase))
        {
            return [aiStudio];
        }

        if (apiKey.StartsWith("AQ.", StringComparison.Ordinal))
        {
            return [vertexV1, vertexBeta, aiStudio];
        }

        return [aiStudio, vertexV1];
    }

    internal static IReadOnlyList<string> ResolveCandidateModels(string primaryModel, IConfiguration config)
    {
        var models = new List<string> { primaryModel };
        foreach (var child in config.GetSection("Gemini:FallbackModels").GetChildren())
        {
            string? rawCandidate = child.Value?.Trim();
            if (!Contract.HasText(rawCandidate, 128))
            {
                continue;
            }

            string candidate = rawCandidate!;
            if (candidate.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_')))
            {
                continue;
            }

            if (!models.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            {
                models.Add(candidate);
            }
        }
        return models;
    }

    private static string ComputeSha256Hex(string value)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(hash);
    }

    private static bool IsAuthFailure(HttpStatusCode status, string safeReason) =>
        status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ||
        safeReason is "API_KEY_INVALID" or "PERMISSION_DENIED" or "UNAUTHENTICATED";

    private static bool ShouldAbortImmediately(HttpStatusCode status) =>
        status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout ||
        (int)status >= 500;

    private static async Task<HttpResponseMessage> SendRequestAsync(
        HttpClient http,
        string endpoint,
        string apiKey,
        Dictionary<string, object?> body,
        CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint);
        message.Headers.Add("x-goog-api-key", apiKey);
        message.Content = JsonContent.Create(body, options: Contract.Json);
        return await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }

    private static async Task<(string GoogleStatus, string SafeReason)> ReadBoundedErrorInfoAsync(
        HttpContent content,
        HttpStatusCode httpStatus,
        CancellationToken cancellationToken)
    {
        string googleStatus = "UNKNOWN";
        try
        {
            await content.LoadIntoBufferAsync(MaxErrorPeekBytes, cancellationToken);
            byte[] bytes = await content.ReadAsByteArrayAsync(cancellationToken);
            int sliceLen = Math.Min(bytes.Length, MaxErrorPeekBytes);
            string text = Encoding.UTF8.GetString(bytes, 0, sliceLen);

            try
            {
                using var doc = JsonDocument.Parse(bytes.AsMemory(0, sliceLen), Contract.Document);
                if (doc.RootElement.TryGetProperty("error", out var errorObj) &&
                    errorObj.ValueKind == JsonValueKind.Object &&
                    errorObj.TryGetProperty("status", out var statusProp) &&
                    statusProp.ValueKind == JsonValueKind.String)
                {
                    string? rawStatus = statusProp.GetString()?.Trim();
                    if (!string.IsNullOrEmpty(rawStatus) &&
                        rawStatus.Length <= 40 &&
                        rawStatus.All(c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_'))
                    {
                        googleStatus = rawStatus;
                    }
                }
            }
            catch (JsonException)
            {
            }

            if (text.Contains("API_KEY_INVALID", StringComparison.OrdinalIgnoreCase)) return (googleStatus, "API_KEY_INVALID");
            if (text.Contains("PERMISSION_DENIED", StringComparison.OrdinalIgnoreCase) || googleStatus == "PERMISSION_DENIED") return (googleStatus, "PERMISSION_DENIED");
            if (text.Contains("UNAUTHENTICATED", StringComparison.OrdinalIgnoreCase) || googleStatus == "UNAUTHENTICATED") return (googleStatus, "UNAUTHENTICATED");
            if (httpStatus == HttpStatusCode.NotFound || googleStatus == "NOT_FOUND") return (googleStatus, "MODEL_NOT_FOUND");
            if (httpStatus == HttpStatusCode.BadRequest || googleStatus == "INVALID_ARGUMENT") return (googleStatus, "INVALID_ARGUMENT");
            return (googleStatus, "HTTP_ERROR");
        }
        catch
        {
            return (googleStatus, httpStatus == HttpStatusCode.NotFound ? "MODEL_NOT_FOUND" : "HTTP_ERROR");
        }
    }

    private static GatewayError GeminiConfigurationError() =>
        new(503, "SERVER_CONFIG", "서버의 GEMINI_API_KEY 환경 변수와 Gemini 설정을 확인한 뒤 서버를 다시 시작해 주세요.");

    private static GatewayError MapStatus(HttpStatusCode status, string safeReason)
    {
        if (safeReason is "API_KEY_INVALID" or "PERMISSION_DENIED" or "UNAUTHENTICATED")
        {
            return new(502, "GEMINI_AUTH", "Gemini API 인증에 실패했습니다. GEMINI_API_KEY와 프로젝트 권한을 확인해 주세요.");
        }

        return status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new(502, "GEMINI_AUTH", "Gemini API 인증에 실패했습니다. GEMINI_API_KEY와 프로젝트 권한을 확인해 주세요."),
            HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity =>
                new(502, "MODEL_CONFIG", "서버의 Gemini 모델 이름, 요청 설정 및 모델 접근 권한을 확인해 주세요."),
            HttpStatusCode.TooManyRequests =>
                new(429, "RATE_LIMITED", "AI 사용량 또는 요청 한도에 도달했습니다. 잠시 후 다시 시도해 주세요."),
            HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => GatewayError.Timeout(),
            _ => GatewayError.Unavailable()
        };
    }

    private static string ExtractText(JsonElement root, bool isDialogue)
    {
        if (!root.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array ||
            candidates.GetArrayLength() == 0)
        {
            throw GatewayError.InvalidResponse();
        }

        JsonElement first = candidates[0];
        if (!first.TryGetProperty("content", out var content) ||
            !content.TryGetProperty("parts", out var parts) ||
            parts.ValueKind != JsonValueKind.Array)
        {
            throw GatewayError.InvalidResponse();
        }

        var sb = new StringBuilder();
        foreach (var part in parts.EnumerateArray())
        {
            if (part.ValueKind != JsonValueKind.Object) continue;
            if (part.TryGetProperty("thought", out var thoughtProp) && thoughtProp.ValueKind == JsonValueKind.True)
            {
                continue;
            }
            if (part.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
            {
                string? segment = textProp.GetString();
                if (!string.IsNullOrEmpty(segment))
                {
                    sb.Append(segment);
                }
            }
        }

        string text = sb.ToString().Trim();
        if (isDialogue)
        {
            text = NormalizeDialogueText(text);
        }

        if (!Contract.HasText(text, 4096))
        {
            throw GatewayError.InvalidResponse();
        }

        return text;
    }

    private static string NormalizeDialogueText(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var normalized = new StringBuilder(text.Length);
        bool previousWasSpace = false;
        foreach (char c in text)
        {
            if (c is '\r' or '\n' or '\t')
            {
                if (!previousWasSpace)
                {
                    normalized.Append(' ');
                    previousWasSpace = true;
                }
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (!previousWasSpace)
                {
                    normalized.Append(' ');
                    previousWasSpace = true;
                }
                continue;
            }

            previousWasSpace = false;
            normalized.Append(c);
        }

        string cleaned = normalized.ToString().Trim();
        if (cleaned.Length >= 2 &&
            ((cleaned[0] == '"' && cleaned[^1] == '"') || (cleaned[0] == '\'' && cleaned[^1] == '\'')))
        {
            cleaned = cleaned[1..^1].Trim();
        }

        return cleaned;
    }
}
