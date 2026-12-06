using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using EmployeeGateway;

await using var host = GatewayHost.Build(args);
await host.RunAsync();

namespace EmployeeGateway
{
    public static class GatewayHost
    {
        public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? customize = null)
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
            {
                Args = args,
                ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = Environments.Production
            });
            // Framework request logs can include untrusted paths, queries or header values.
            builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.None);
            builder.Services.AddHttpClient("OpenAI", client => client.Timeout = Timeout.InfiniteTimeSpan)
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    AllowAutoRedirect = false, UseCookies = false, ActivityHeadersPropagator = null
                })
                .RemoveAllLoggers();
            builder.Services.AddHttpClient("Gemini", client => client.Timeout = Timeout.InfiniteTimeSpan)
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    AllowAutoRedirect = false, UseCookies = false, ActivityHeadersPropagator = null
                })
                .RemoveAllLoggers();
            builder.Services.AddSingleton<OpenAiModel>();
            builder.Services.AddSingleton<GeminiModel>();
            builder.Services.AddSingleton<IEmployeeModel, RoutingEmployeeModel>();
            customize?.Invoke(builder);

            bool render = string.Equals(Environment.GetEnvironmentVariable("RENDER"), "true", StringComparison.OrdinalIgnoreCase);
            string? renderHost = null;
            byte[]? demoToken = null;
            if (render)
            {
                renderHost = Environment.GetEnvironmentVariable("RENDER_EXTERNAL_HOSTNAME");
                string? token = Environment.GetEnvironmentVariable("DEMO_GATEWAY_TOKEN");
                if (renderHost == null || Uri.CheckHostName(renderHost) != UriHostNameType.Dns ||
                    !renderHost.EndsWith(".onrender.com", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Render 웹 서비스의 RENDER_EXTERNAL_HOSTNAME을 확인해 주세요.");
                if (token is not { Length: 64 } || !token.All(Uri.IsHexDigit))
                    throw new InvalidOperationException("Render의 DEMO_GATEWAY_TOKEN에는 64자리 16진수 토큰이 필요합니다.");
                demoToken = Convert.FromHexString(token);
                builder.Configuration["LLM:Provider"] = "OpenAI";
            }

            string? portSetting = render
                ? Environment.GetEnvironmentVariable("PORT") ?? "10000"
                : builder.Configuration["Relay:Port"];
            if (!int.TryParse(portSetting, out int port) || port < (render ? 1 : 0) || port > 65535)
                throw new InvalidOperationException(render ? "Render PORT는 1~65535여야 합니다."
                    : "Relay:Port를 0~65535 범위에서 설정해 주세요.");
            builder.WebHost.PreferHostingUrls(false);
            builder.WebHost.ConfigureKestrel(options =>
            {
                // Keep the local relay local even if system-wide ASPNETCORE_URLS or
                // Kestrel:Endpoints happens to be set for another application.
                options.Configure(new ConfigurationBuilder().Build(), reloadOnChange: false);
                options.Listen(render ? IPAddress.Any : IPAddress.Loopback, port);
                options.Limits.MaxRequestBodySize = Contract.BodyLimit;
                options.AddServerHeader = false;
            });
            var app = builder.Build();
            app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
            app.MapPost("/api/v1/employee/classify", (HttpContext ctx) => HandleAsync(ctx, "classify", renderHost, demoToken));
            app.MapPost("/api/v1/employee/dialogue", (HttpContext ctx) => HandleAsync(ctx, "dialogue", renderHost, demoToken));
            app.MapPost("/api/v1/employee/evaluate-persona", (HttpContext ctx) => HandleAsync(ctx, "evaluate-persona", renderHost, demoToken));
            return app;
        }

        private static void CheckAccess(HttpContext ctx, string? renderHost, byte[]? demoToken)
        {
            string host = ctx.Request.Host.Host;
            if (renderHost == null)
            {
                // Reject third-party hostnames pointed at the local relay.
                if (host != "127.0.0.1" && !string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
                    throw GatewayError.InvalidInput();
                return;
            }

            if (!string.Equals(host, renderHost, StringComparison.OrdinalIgnoreCase))
                throw GatewayError.InvalidInput();
            var values = ctx.Request.Headers["X-Demo-Token"];
            string? sent = values.Count == 1 ? values[0] : null;
            if (sent is not { Length: 64 } || !sent.All(Uri.IsHexDigit) || demoToken == null ||
                !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(sent), demoToken))
                throw new GatewayError(401, "UNAUTHORIZED", "발표용 Gateway 인증 정보를 확인해 주세요.");
        }

        private static async Task HandleAsync(HttpContext ctx, string operation, string? renderHost, byte[]? demoToken)
        {
            string requestId = Guid.NewGuid().ToString("D");
            var total = Stopwatch.StartNew();
            var validation = Stopwatch.StartNew();
            var upstream = new Stopwatch();
            string code = "OK";
            int status = 200;
            var logger = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("EmployeeGateway.Request");
            var lifetime = ctx.RequestServices.GetRequiredService<IHostApplicationLifetime>();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, lifetime.ApplicationStopping);
            CancellationToken cancellation = linked.Token;
            object payload;
            try
            {
                try
                {
                    CheckAccess(ctx, renderHost, demoToken);
                    if (!ctx.Request.HasJsonContentType()) throw GatewayError.InvalidInput(415);
                    if (ctx.Request.ContentLength > Contract.BodyLimit) throw GatewayError.InvalidInput(413);
                    using var document = await JsonDocument.ParseAsync(ctx.Request.Body, Contract.Document, cancellation);
                    requestId = Contract.FindRequestId(document.RootElement) ?? requestId;
                    IEmployeeModel model = ctx.RequestServices.GetRequiredService<IEmployeeModel>();
                    cancellation.ThrowIfCancellationRequested();
                    if (operation == "evaluate-persona")
                    {
                        PersonaRequest request = PersonaRequest.Read(document.RootElement);
                        validation.Stop();
                        string analysis = await model.EvaluateAsync(request.Traits, upstream, cancellation);
                        cancellation.ThrowIfCancellationRequested();
                        payload = PersonaBalance.Evaluate(analysis, requestId);
                    }
                    else
                    {
                        bool dialogue = operation == "dialogue";
                        EmployeeRequest request = Contract.ReadRequest(document.RootElement, dialogue);
                        validation.Stop();
                        string output = await model.GenerateAsync(request, dialogue, upstream, cancellation);
                        cancellation.ThrowIfCancellationRequested();
                        payload = Contract.ReadAnswer(output, requestId, dialogue, request.Utterance);
                    }
                }
                catch (Exception ex)
                {
                    validation.Stop();
                    GatewayError error = ex switch
                    {
                        _ when cancellation.IsCancellationRequested => GatewayError.Cancelled(),
                        GatewayError known => known,
                        BadHttpRequestException bad => GatewayError.InvalidInput(bad.StatusCode),
                        JsonException => GatewayError.InvalidInput(),
                        _ => new GatewayError(500, "INTERNAL_ERROR", "중계서버에서 요청을 처리할 수 없습니다.")
                    };
                    status = error.Status;
                    code = error.Code;
                    payload = new { requestId, error = new { code, message = error.Message } };
                }
                if (!cancellation.IsCancellationRequested)
                {
                    ctx.Response.StatusCode = status;
                    // Kestrel cannot drain an oversized body for reuse on the next HTTP/1 request.
                    if (status == 413 && ctx.Request.Protocol.StartsWith("HTTP/1.", StringComparison.Ordinal))
                        ctx.Response.Headers.Connection = "close";
                    await ctx.Response.WriteAsJsonAsync(payload, cancellation);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException && cancellation.IsCancellationRequested)
            {
                status = 499;
                code = "CANCELLED";
            }
            finally
            {
                logger.LogInformation(
                    "requestId={requestId} operation={operation} status={status} code={code} validation_ms={validation_ms} openai_ms={openai_ms} total_ms={total_ms}",
                    requestId, operation, status, code, validation.ElapsedMilliseconds, upstream.ElapsedMilliseconds, total.ElapsedMilliseconds);
            }
        }
    }
}
