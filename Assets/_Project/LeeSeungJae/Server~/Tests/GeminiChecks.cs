using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EmployeeGateway;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GatewayChecks;

internal sealed class FakeGemini : HttpMessageHandler
{
    private readonly Queue<Func<CancellationToken, Task<HttpResponseMessage>>> pending = new();
    private int calls;
    public int Calls => Volatile.Read(ref calls);
    public JsonNode? LastBody { get; private set; }
    public string? LastEndpoint { get; private set; }
    public string? LastApiKey { get; private set; }
    public bool ReceivedTestKey { get; private set; }

    public void Output(string text)
    {
        pending.Clear();
        EnqueueOutput(text);
    }

    public void EnqueueOutput(string text)
    {
        string json = JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new { content = new { parts = new[] { new { text } } } }
            }
        });
        pending.Enqueue(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        }));
    }

    public void EnqueueStatus(HttpStatusCode status, string? googleStatus = null)
    {
        string json = googleStatus == null
            ? "{}"
            : JsonSerializer.Serialize(new { error = new { status = googleStatus } });
        pending.Enqueue(_ => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        }));
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Interlocked.Increment(ref calls);
        LastEndpoint = request.RequestUri?.AbsoluteUri;
        bool validEndpoint =
            LastEndpoint is
                "https://generativelanguage.googleapis.com/v1beta/models/test-gemini-2.5-flash:generateContent" or
                "https://generativelanguage.googleapis.com/v1beta/models/test-gemini-3.5-flash-lite:generateContent" or
                "https://aiplatform.googleapis.com/v1/publishers/google/models/test-gemini-2.5-flash:generateContent" or
                "https://aiplatform.googleapis.com/v1beta1/publishers/google/models/test-gemini-2.5-flash:generateContent" or
                "https://aiplatform.googleapis.com/v1/publishers/google/models/test-gemini-3.5-flash-lite:generateContent" or
                "https://aiplatform.googleapis.com/v1beta1/publishers/google/models/test-gemini-3.5-flash-lite:generateContent";
        if (request.Method != HttpMethod.Post ||
            !validEndpoint ||
            !string.IsNullOrEmpty(request.RequestUri?.Query))
        {
            throw new InvalidOperationException("Unexpected Gemini request destination");
        }

        LastApiKey = request.Headers.TryGetValues("x-goog-api-key", out var values)
            ? values.SingleOrDefault()
            : null;
        ReceivedTestKey = LastApiKey == TestSuite.KeyMarker;
        LastBody = JsonNode.Parse(await request.Content!.ReadAsStringAsync(token));
        if (pending.Count == 0)
        {
            throw new InvalidOperationException("Unexpected extra Gemini call");
        }
        var respond = pending.Dequeue();
        return await respond(token);
    }
}

internal sealed partial class TestSuite
{
    internal async Task CheckGeminiProviderAsync()
    {
        var geminiUpstream = new FakeGemini();
        string[] args =
        [
            "--Relay:Port=0",
            "--LLM:Provider=Gemini",
            "--Gemini:ClassificationModel=test-gemini-2.5-flash",
            "--Gemini:DialogueModel=test-gemini-2.5-flash",
            "--Gemini:PersonaModel=test-gemini-2.5-flash",
            "--Gemini:FallbackModels:0=test-gemini-3.5-flash-lite",
            "--Gemini:PersonaMaxOutputTokens=512",
            "--Gemini:PersonaTimeoutSeconds=5",
            "--Gemini:ClassificationMaxOutputTokens=256",
            "--Gemini:DialogueMaxOutputTokens=160",
            "--Gemini:ClassificationTimeoutSeconds=5",
            "--Gemini:DialogueTimeoutSeconds=5"
        ];

        await using var app = GatewayHost.Build(args, builder =>
        {
            builder.Logging.ClearProviders().AddProvider(logs);
            builder.Services.AddHttpClient("Gemini").ConfigurePrimaryHttpMessageHandler(() => geminiUpstream);
        });
        await app.StartAsync();
        try
        {
            var server = app.Services.GetRequiredService<IServer>();
            var addresses = server.Features.Get<IServerAddressesFeature>()!.Addresses;
            var address = new Uri(addresses.Single());
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false })
            { BaseAddress = address, Timeout = TimeSpan.FromSeconds(10) };

            Environment.SetEnvironmentVariable("GEMINI_API_KEY", null);
            Environment.SetEnvironmentVariable("GOOGLE_API_KEY", null);
            var missingReq = Request();
            var missingResp = await PostAsync(client, Classify, missingReq.ToJsonString());
            ExpectError(missingResp, 503, "SERVER_CONFIG", (string?)missingReq["requestId"]);
            Require(geminiUpstream.Calls == 0, "Missing GEMINI_API_KEY contacted Gemini.");
            Pass("gemini missing server key");

            Environment.SetEnvironmentVariable("GEMINI_API_KEY", KeyMarker);

            var classifyReq = Request("라면 채워");
            geminiUpstream.Output(Decision("RESTOCK", "RAMEN", "NEUTRAL", "ACCEPT_NORMAL").ToJsonString());
            var classifyResp = await PostAsync(client, Classify, classifyReq.ToJsonString());
            Require(classifyResp.Status == 200 &&
                    (string?)classifyResp.Body["intent"] == "RESTOCK" &&
                    (string?)classifyResp.Body["target"] == "RAMEN" &&
                    geminiUpstream.ReceivedTestKey &&
                    (int?)geminiUpstream.LastBody?["generationConfig"]?["thinkingConfig"]?["thinkingBudget"] == 0,
                "Gemini classify failed.");
            Pass("gemini classify with thinkingBudget=0 and header key");

            var eventClassifyReq = Request("방화범이야 빨리 신고해");
            geminiUpstream.Output(Decision("EVENT", "CALL_POLICE", "URGENT", "ACCEPT_NORMAL").ToJsonString());
            var eventClassifyResp = await PostAsync(client, Classify, eventClassifyReq.ToJsonString());
            Require(eventClassifyResp.Status == 200 &&
                    (string?)eventClassifyResp.Body["intent"] == "EVENT" &&
                    (string?)eventClassifyResp.Body["target"] == "CALL_POLICE",
                "Gemini EVENT classify failed.");
            Pass("gemini classify supports EVENT/CALL_POLICE");

            var idleEventDialogueReq = Request("방화범이야 빨리 신고해");
            idleEventDialogueReq["decision"] = Decision("EVENT", "CALL_POLICE", "URGENT", "NONE");
            geminiUpstream.Output("사장님, 지금은 매장에 방화범이 안 보이는데요?");
            var idleEventDialogueResp = await PostAsync(client, Dialogue, idleEventDialogueReq.ToJsonString());
            Require(idleEventDialogueResp.Status == 200 &&
                    (string?)idleEventDialogueResp.Body["dialogue"] == "사장님, 지금은 매장에 방화범이 안 보이는데요?",
                "Gemini inactive EVENT dialogue failed.");
            Pass("gemini dialogue supports inactive EVENT with reaction=NONE");

            var dialogueReq = Request("라면 채워");
            dialogueReq["decision"] = Decision("RESTOCK", "RAMEN", "NEUTRAL", "ACCEPT_NORMAL");
            geminiUpstream.Output("네, 바로 라면 채울게요!\n");
            var dialogueResp = await PostAsync(client, Dialogue, dialogueReq.ToJsonString());
            Require(dialogueResp.Status == 200 &&
                    (string?)dialogueResp.Body["dialogue"] == "네, 바로 라면 채울게요!",
                "Gemini dialogue trailing newline normalization failed.");
            Pass("gemini dialogue normalizes trailing newline");

            string? systemInstruction = (string?)geminiUpstream.LastBody?["systemInstruction"]?["parts"]?[0]?["text"];
            string? serializedInput = (string?)geminiUpstream.LastBody?["contents"]?[0]?["parts"]?[0]?["text"];
            Require(systemInstruction != null &&
                    systemInstruction.Contains("사장님", StringComparison.Ordinal) &&
                    systemInstruction.Contains("손님이 아니다", StringComparison.Ordinal) &&
                    serializedInput != null &&
                    serializedInput.Contains("\"speaker\":\"사장님(점장)\"", StringComparison.Ordinal),
                "Gemini dialogue did not pin speaker as store manager.");
            Pass("gemini dialogue pins speaker as store manager (not customer)");

            var personaReq = Resume("성실하지만 반복 재촉에 예민하다");
            geminiUpstream.Output(Analysis("ORDINARY", 85, 35, 60, 1.25m).ToJsonString());
            var personaResp = await PostAsync(client, EvaluatePersona, personaReq.ToJsonString());
            Require(personaResp.Status == 200 &&
                    (string?)personaResp.Body["schemaVersion"] == "1" &&
                    (int?)personaResp.Body["hourlyWageWon"] == 16000,
                "Gemini persona evaluation failed.");
            Pass("gemini persona evaluation");

            const string vertexKeyMarker = "AQ.offline-vertex-express-marker";
            Environment.SetEnvironmentVariable("GEMINI_API_KEY", vertexKeyMarker);
            var vertexPersonaReq = Resume("이타적이지만 진상에는 엄격하다");
            geminiUpstream.Output(Analysis("ORDINARY", 75, 30, 70, 1.00m).ToJsonString());
            var vertexPersonaResp = await PostAsync(client, EvaluatePersona, vertexPersonaReq.ToJsonString());
            Require(vertexPersonaResp.Status == 200 &&
                    (string?)vertexPersonaResp.Body["schemaVersion"] == "1" &&
                    geminiUpstream.LastEndpoint == "https://aiplatform.googleapis.com/v1/publishers/google/models/test-gemini-2.5-flash:generateContent" &&
                    geminiUpstream.LastApiKey == vertexKeyMarker,
                "Vertex Express AQ. key routing failed.");
            Pass("gemini Vertex Express AQ. key routing");

            const string fallbackKeyMarker = "AQ.offline-fallback-route-marker";
            Environment.SetEnvironmentVariable("GEMINI_API_KEY", fallbackKeyMarker);
            int callsBeforeFallback = geminiUpstream.Calls;
            geminiUpstream.EnqueueStatus(HttpStatusCode.NotFound, "NOT_FOUND");
            geminiUpstream.EnqueueOutput(Analysis("ORDINARY", 72, 28, 68, 1.00m).ToJsonString());
            var fallbackResp = await PostAsync(client, EvaluatePersona, vertexPersonaReq.ToJsonString());
            Require(fallbackResp.Status == 200 &&
                    geminiUpstream.Calls == callsBeforeFallback + 2 &&
                    geminiUpstream.LastEndpoint == "https://aiplatform.googleapis.com/v1/publishers/google/models/test-gemini-3.5-flash-lite:generateContent" &&
                    (string?)geminiUpstream.LastBody?["generationConfig"]?["thinkingConfig"]?["thinkingLevel"] == "minimal",
                "Gemini 404 fallback model routing failed.");
            Pass("gemini 404 falls back to active flash model with minimal thinkingLevel");

            geminiUpstream.EnqueueOutput(Analysis("ORDINARY", 72, 28, 68, 1.00m).ToJsonString());
            var cachedResp = await PostAsync(client, EvaluatePersona, vertexPersonaReq.ToJsonString());
            Require(cachedResp.Status == 200 &&
                    geminiUpstream.Calls == callsBeforeFallback + 3 &&
                    geminiUpstream.LastEndpoint == "https://aiplatform.googleapis.com/v1/publishers/google/models/test-gemini-3.5-flash-lite:generateContent",
                "Gemini cached route was not reused.");
            Pass("gemini caches working route after fallback");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GEMINI_API_KEY", null);
            Environment.SetEnvironmentVariable("GOOGLE_API_KEY", null);
            await app.StopAsync();
        }
    }
}
