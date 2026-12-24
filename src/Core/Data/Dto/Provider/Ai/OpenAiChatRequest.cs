namespace GamaEdtech.Data.Dto.Provider.Ai
{
    using System.Collections.Generic;
    using System.Text.Json.Serialization;

    using GamaEdtech.Common.HttpProvider;

    public sealed class OpenAiChatRequest : IHttpRequest
    {
        [JsonPropertyName("model")]
        public string? Model { get; set; }

        [JsonPropertyName("messages")]
        public IEnumerable<OpenAiChatMessage>? Messages { get; set; }

        /// <summary>The output limit. Sent as <c>max_completion_tokens</c>: newer models refuse the old <c>max_tokens</c>
        /// field, older ones accept both. On a reasoning model it also covers the model's reasoning tokens.</summary>
        [JsonPropertyName("max_completion_tokens")]
        public int? MaxTokens { get; set; }

        /// <summary>Left out when null: newer models only accept the default temperature and refuse any other value.</summary>
        [JsonPropertyName("temperature")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? Temperature { get; set; }

        /// <summary><c>none</c>, <c>low</c>, <c>medium</c> or <c>high</c>; left out when null (a model without reasoning
        /// refuses it).</summary>
        [JsonPropertyName("reasoning_effort")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ReasoningEffort { get; set; }
    }

    public sealed class OpenAiChatMessage
    {
        [JsonPropertyName("role")]
        public string? Role { get; set; }

        [JsonPropertyName("content")]
        public string? Content { get; set; }
    }
}
