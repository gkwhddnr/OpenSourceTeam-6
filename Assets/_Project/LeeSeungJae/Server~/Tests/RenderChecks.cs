using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using EmployeeGateway;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GatewayChecks;

internal sealed partial class TestSuite
{
    private async Task CheckRenderAsync()
    {
        const string host = "gateway-check.onrender.com";
        const string header = "X-Demo-Token";
        string token = new('A', 64);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        Environment.SetEnvironmentVariable("RENDER", "true");
        Environment.SetEnvironmentVariable("RENDER_EXTERNAL_HOSTNAME", host);
        Environment.SetEnvironmentVariable("PORT", port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Environment.SetEnvironmentVariable("DEMO_GATEWAY_TOKEN", null);
        Environment.SetEnvironmentVariable("OPENAI_API_KEY", null);
        try
        {
            bool missingTokenRejected = false;
            try { await using var unexpected = GatewayHost.Build([]); }
            catch (InvalidOperationException ex) when (ex.Message.Contains("DEMO_GATEWAY_TOKEN"))
            { missingTokenRejected = true; }
            Require(missingTokenRejected, "Render host started with no demo token.");
            Pass("Render rejects missing token at startup");

            Environment.SetEnvironmentVariable("DEMO_GATEWAY_TOKEN", token);
            var fake = new FakeOpenAi();
            await using var app = GatewayHost.Build(["--LLM:Provider=Gemini"], builder =>
            {
                builder.Logging.ClearProviders().AddProvider(logs);
                builder.Services.AddHttpClient("OpenAI").ConfigurePrimaryHttpMessageHandler(() => fake);
            });
            await app.StartAsync();
            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
            Require(addresses.Single() == $"http://0.0.0.0:{port}", "Render must bind to all IPv4 addresses on PORT.");
            Pass("Render binds the supplied PORT");

            using var client = new HttpClient(new HttpClientHandler { UseProxy = false })
                { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(10) };
            client.DefaultRequestHeaders.Host = host;
            JsonNode health = JsonNode.Parse(await client.GetStringAsync("/health"))!;
            Require((string?)health["status"] == "ok" && fake.Calls == 0, "Render health must work without secrets.");
            Pass("Render public health without OpenAI key or demo header");

            foreach (string route in new[] { Classify, Dialogue, EvaluatePersona })
            {
                ExpectError(await PostAsync(client, route, "{"), 401, "UNAUTHORIZED");
                client.DefaultRequestHeaders.Add(header, new string('B', 64));
                ExpectError(await PostAsync(client, route, "{}"), 401, "UNAUTHORIZED");
                client.DefaultRequestHeaders.Remove(header);
                client.DefaultRequestHeaders.Add(header, token);
                ExpectError(await PostAsync(client, route, "{}"), 400, "INVALID_INPUT");
                client.DefaultRequestHeaders.Remove(header);
                Require(fake.Calls == 0, "An unauthenticated or invalid request reached OpenAI.");
                Pass($"Render authenticates before JSON and validates the body on {route}");
            }

            client.DefaultRequestHeaders.Add(header, new[] { token, token });
            ExpectError(await PostAsync(client, Classify, "{}"), 401, "UNAUTHORIZED");
            client.DefaultRequestHeaders.Remove(header);
            client.DefaultRequestHeaders.Add(header, token.ToLowerInvariant());
            client.DefaultRequestHeaders.Host = "wrong.onrender.com";
            ExpectError(await PostAsync(client, Classify, "{}"), 400, "INVALID_INPUT");
            Pass("Render rejects duplicate tokens and wrong service host");

            client.DefaultRequestHeaders.Host = host;
            var input = Request();
            ExpectError(await PostAsync(client, Classify, input.ToJsonString()), 503, "SERVER_CONFIG", (string?)input["requestId"]);
            Environment.SetEnvironmentVariable("OPENAI_API_KEY", KeyMarker);
            fake.Output(Decision("RESTOCK", "RAMEN", "NEUTRAL", "ACCEPT_NORMAL").ToJsonString());
            var response = await PostAsync(client, Classify, input.ToJsonString());
            Require(response.Status == 200 && (string?)response.Body["requestId"] == (string?)input["requestId"] &&
                (string?)response.Body["target"] == "RAMEN" && fake.Calls == 1 && fake.ReceivedTestKey,
                "Authenticated Render request must use the server's OpenAI provider and preserve the request ID.");
            await app.StopAsync();
            Require(!logs.Text.Contains(token, StringComparison.Ordinal) &&
                logs.Text.Contains("status=401 code=UNAUTHORIZED", StringComparison.Ordinal), "Unsafe or absent authentication logs.");
            Pass("Render authenticates an OpenAI request and logs no token");
        }
        finally
        {
            foreach (string name in new[] { "RENDER", "RENDER_EXTERNAL_HOSTNAME", "PORT", "DEMO_GATEWAY_TOKEN", "OPENAI_API_KEY" })
                Environment.SetEnvironmentVariable(name, null);
        }
    }
}
