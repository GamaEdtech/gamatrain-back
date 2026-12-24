namespace GamaEdtech.Test.Infrastructure
{
    using System.Text.Json;

    using GamaEdtech.Data.Dto.Provider.Ai;
    using GamaEdtech.Infrastructure.Provider.Ai;

    using Microsoft.Extensions.Configuration;

    using Xunit;

    /// <summary>
    /// The OpenAI request body. gpt-4o's API shutdown (2027-01-14) moves production to a newer model, and those refuse
    /// <c>max_tokens</c> and any temperature but the default (checked against the API on 2026-12-24), so every AI feature
    /// failed until the body changed. These tests pin what is sent.
    /// </summary>
    public sealed class OpenAiRequestTests
    {
        private static readonly OpenAiChatMessage[] Messages = [new() { Role = "user", Content = "hi" }];

        [Fact]
        public void TheLimitIsSentAsMaxCompletionTokensNeverMaxTokens()
        {
            var json = Serialize(OpenAiProvider.BuildRequest(Config(), new() { UserPrompt = "hi", MaxTokens = 1200 }, Messages));

            Assert.Equal(1200, json.GetProperty("max_completion_tokens").GetInt32());
            Assert.False(json.TryGetProperty("max_tokens", out _));
        }

        [Fact]
        public void TemperatureIsLeftOutWhenTheModelDoesNotSupportIt()
        {
            var json = Serialize(OpenAiProvider.BuildRequest(Config(("SupportsTemperature", "false")), new() { UserPrompt = "hi", Temperature = 0.3 }, Messages));

            Assert.False(json.TryGetProperty("temperature", out _));
        }

        [Fact]
        public void TemperatureIsSentWhenSupportedWhichIsTheDefault()
        {
            var json = Serialize(OpenAiProvider.BuildRequest(Config(), new() { UserPrompt = "hi", Temperature = 0.3 }, Messages));

            Assert.Equal(0.3, json.GetProperty("temperature").GetDouble());
        }

        [Fact]
        public void ASmallFeatureLimitIsRaisedToTheMinimumSoReasoningCannotUseItAllUp()
        {
            var config = Config(("MinCompletionTokens", "800"));

            Assert.Equal(800, OpenAiProvider.BuildRequest(config, new() { UserPrompt = "hi", MaxTokens = 300 }, Messages).MaxTokens);
            Assert.Equal(1500, OpenAiProvider.BuildRequest(config, new() { UserPrompt = "hi", MaxTokens = 1500 }, Messages).MaxTokens);
        }

        [Fact]
        public void ReasoningEffortIsSentOnlyWhenConfigured()
        {
            var with = Serialize(OpenAiProvider.BuildRequest(Config(("ReasoningEffort", "low")), new() { UserPrompt = "hi" }, Messages));
            var without = Serialize(OpenAiProvider.BuildRequest(Config(), new() { UserPrompt = "hi" }, Messages));

            Assert.Equal("low", with.GetProperty("reasoning_effort").GetString());
            Assert.False(without.TryGetProperty("reasoning_effort", out _));
        }

        [Fact]
        public void NoFeatureLimitFallsBackToTheConfiguredDefault()
        {
            var request = OpenAiProvider.BuildRequest(Config(("MaxTokens", "1000"), ("Model", "gpt-6.2-sol")), new() { UserPrompt = "hi" }, Messages);

            Assert.Equal(1000, request.MaxTokens);
            Assert.Equal("gpt-6.2-sol", request.Model);
        }

        private static JsonElement Serialize(OpenAiChatRequest request) => JsonDocument.Parse(JsonSerializer.Serialize(request)).RootElement;

        private static IConfiguration Config(params (string Key, string Value)[] values) => new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(t => new KeyValuePair<string, string?>($"Ai:OpenAi:{t.Key}", t.Value)))
            .Build();
    }
}
