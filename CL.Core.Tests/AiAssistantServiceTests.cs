using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CL.Core.Services;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CL.Core.Tests;

public class AiAssistantServiceTests
{
    [Fact]
    public async Task AnalyzeCrashLogAsync_WithGroq_SendsChatRequestAndReturnsFinalAnswer()
    {
        using var client = new HttpClient(new StubHandler(async request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://api.groq.com/openai/v1/chat/completions", request.RequestUri?.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("test-key", request.Headers.Authorization?.Parameter);

            var body = JObject.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal("openai/gpt-oss-120b", (string?)body["model"]);
            Assert.Equal(false, (bool?)body["include_reasoning"]);
            Assert.Equal("system", (string?)body["messages"]?[0]?["role"]);
            Assert.Equal("user", (string?)body["messages"]?[1]?["role"]);
            Assert.Equal(new string('x', 11995) + "crash", (string?)body["messages"]?[1]?["content"]);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"message":{"content":"**Crash analysis**","reasoning":"internal"}}]}""")
            };
        }));
        var service = new AiAssistantService(client);

        var result = await service.AnalyzeCrashLogAsync("discard" + new string('x', 11995) + "crash", AiProvider.Groq, " test-key ");

        Assert.Equal("Crash analysis", result);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "AI.GroqUnauthorized", "Groq відхилив запит. Перевірте ключ API та його доступ.")]
    [InlineData(HttpStatusCode.TooManyRequests, "AI.GroqRateLimited", "Досягнуто ліміту запитів Groq. Спробуйте пізніше.")]
    public async Task AnalyzeCrashLogAsync_WithGroqHttpError_ReturnsLocalizedMessage(
        HttpStatusCode status, string localizationKey, string fallback)
    {
        using var client = new HttpClient(new StubHandler(_ => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent("Provider error details")
        })));
        var service = new AiAssistantService(client);

        var result = await service.AnalyzeCrashLogAsync("Minecraft crashed", AiProvider.Groq, "test-key");

        Assert.Equal(LocalizationManager.GetString(localizationKey, fallback), result);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responder(request);
    }
}
