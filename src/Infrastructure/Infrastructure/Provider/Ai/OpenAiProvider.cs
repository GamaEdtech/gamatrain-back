namespace GamaEdtech.Infrastructure.Provider.Ai
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics.CodeAnalysis;
    using System.Linq;

    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.HttpProvider;
    using GamaEdtech.Common.Infrastructure;
    using GamaEdtech.Data.Dto.Provider.Ai;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// OpenAI chat completions. Settings live under <c>Ai:OpenAi</c> (<c>Uri</c>, <c>Model</c>, <c>MaxTokens</c>,
    /// <c>ApiKey</c>); the key is never committed, it is supplied by the deployment's configuration.
    /// </summary>
    public sealed class OpenAiProvider(Lazy<IConfiguration> configuration, Lazy<IHttpProvider> httpProvider
        , Lazy<IStringLocalizer<OpenAiProvider>> localizer, Lazy<ILogger<OpenAiProvider>> logger)
        : InfrastructureBase<OpenAiProvider>(httpProvider, localizer, logger), IAiProvider
    {
        private const int DefaultMaxTokens = 1000;
        private const int TimeoutMilliseconds = 60_000;

        public AiProviderType ProviderType => AiProviderType.OpenAi;

        public async Task<ResultData<ChatCompletionResponseDto>> CompleteAsync([NotNull] ChatCompletionRequestDto requestDto)
        {
            try
            {
                var apiKey = configuration.Value.GetValue<string?>("Ai:OpenAi:ApiKey");
                if (string.IsNullOrWhiteSpace(apiKey))
                {
                    return new(OperationResult.Failed) { Errors = [new() { Message = Localizer.Value["AiProviderNotConfigured"] },] };
                }

                List<OpenAiChatMessage> messages = [];
                if (!string.IsNullOrWhiteSpace(requestDto.SystemPrompt))
                {
                    messages.Add(new() { Role = "system", Content = requestDto.SystemPrompt });
                }

                messages.Add(new() { Role = "user", Content = requestDto.UserPrompt });

                var body = BuildRequest(configuration.Value, requestDto, messages);

                // OpenAI answers errors with a non-200 status and an "error" object, which the default JSON decode
                // reads into OpenAiChatResponse.Error.
                var response = await HttpProvider.Value.PostAsync<OpenAiChatRequest, OpenAiChatResponse, OpenAiChatRequest>(new()
                {
                    Uri = configuration.Value.GetValue<string?>("Ai:OpenAi:Uri"),
                    Request = body,
                    Body = body,
                    HeaderParameters = [("Authorization", $"Bearer {apiKey}"),],
                    Timeout = TimeoutMilliseconds,
                });

                var choice = response?.Choices?.FirstOrDefault();
                var content = choice?.Message?.Content;
                if (string.IsNullOrWhiteSpace(content))
                {
                    // An empty answer with finish_reason "length" means the output limit ran out (on a reasoning model,
                    // possibly all of it spent on reasoning) -- raise Ai:OpenAi:MinCompletionTokens.
                    var message = response?.Error?.Message ?? (choice?.FinishReason == "length" ? "output limit reached before any answer" : null);
                    Logger.Value.LogError("OpenAI chat completion failed: {Message}", message ?? "empty response");
                    return new(OperationResult.Failed) { Errors = [new() { Message = Localizer.Value["AiResponseFailed"] },] };
                }

                return new(OperationResult.Succeeded) { Data = new() { Content = content } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message, }] };
            }
        }

        /// <summary>
        /// The request body for the configured model. Newer models (gpt-5 and later) refuse <c>max_tokens</c> and any
        /// temperature but the default, and count their reasoning inside the output limit, so: the limit is always sent as
        /// <c>max_completion_tokens</c>; a feature's temperature only when <c>Ai:OpenAi:SupportsTemperature</c> is true;
        /// <c>Ai:OpenAi:ReasoningEffort</c> when set; and a feature's small limit is raised to
        /// <c>Ai:OpenAi:MinCompletionTokens</c> so reasoning can't use it all up.
        /// </summary>
        internal static OpenAiChatRequest BuildRequest(IConfiguration configuration, ChatCompletionRequestDto requestDto, IEnumerable<OpenAiChatMessage> messages)
        {
            var maxTokens = requestDto.MaxTokens ?? configuration.GetValue("Ai:OpenAi:MaxTokens", DefaultMaxTokens);
            var reasoningEffort = configuration.GetValue<string?>("Ai:OpenAi:ReasoningEffort");
            return new()
            {
                Model = configuration.GetValue<string?>("Ai:OpenAi:Model"),
                Messages = messages,
                MaxTokens = Math.Max(maxTokens, configuration.GetValue("Ai:OpenAi:MinCompletionTokens", 0)),
                Temperature = configuration.GetValue("Ai:OpenAi:SupportsTemperature", true) ? requestDto.Temperature : null,
                ReasoningEffort = string.IsNullOrWhiteSpace(reasoningEffort) ? null : reasoningEffort.Trim(),
            };
        }
    }
}
