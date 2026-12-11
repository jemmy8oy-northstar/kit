using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Services;

namespace Balenthiran.Kit.Database;

/// <summary>
/// <see cref="IMarketResearch"/> on Anthropic's Messages API with its server-side web search (BEH-SPECAGENT-5).
/// The search runs on Anthropic's side; this client counts the searches the model makes and stops at
/// <see cref="MaxSearches"/>, even when the model asks for more: the request also carries that as its
/// <c>max_uses</c>, so the API cannot run a sixth either.
/// </summary>
public sealed class AnthropicMarketResearch(HttpClient http, string apiKey, string model = AnthropicTriageChat.DefaultModel) : IMarketResearch
{
    /// <summary>His default, recorded as an unreviewed contract on BEH-SPECAGENT-5: at most five searches a run.</summary>
    public const int MaxSearches = 5;

    /// <summary>The longest research, in tokens: a short note on the project, not an essay.</summary>
    public const int MaxTokens = 2048;

    /// <summary>The longest note the research may be, in characters: a note is kept, so it is capped.</summary>
    public const int MaxText = 4000;

    private const string SearchTool = "web_search";
    private const string SearchType = "web_search_20250305";

    private static readonly Uri Endpoint = new("https://api.anthropic.com/v1/messages");

    private static readonly string Instructions =
        "You are Kit's spec agent doing the first market research for one project. Search the web for the closest "
        + "existing products to the project's idea, and for each one say what it does and what it charges. Then say "
        + "where the owner's idea differs from them. Write plain prose in a few short paragraphs, no headings. "
        + $"You may search at most {MaxSearches} times; if a search you would want is past that, say what you did not check. "
        + "If the project's spec does not say what the idea is, say so rather than guess.";

    /// <inheritdoc />
    public string Model => model;

    /// <inheritdoc />
    public async Task<TriageReply> ResearchAsync(string context, CancellationToken cancellationToken = default)
    {
        try
        {
            var messages = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["content"] = "Research the market and the closest existing products for this project.",
            });
            var searches = 0;
            for (; ; )
            {
                using var request = Request(context, messages);
                using var response = await http.SendAsync(request, cancellationToken);
                var json = await response.Content.ReadAsStringAsync(cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    // The status only: an error body can echo the request, and the request is his spec.
                    await Console.Error.WriteLineAsync($"kit: the Anthropic API answered {(int)response.StatusCode} to a market research run");
                    return new TriageReply(null, $"the model's API answered {(int)response.StatusCode}, so there is no research; try again in a minute");
                }

                var answer = JsonNode.Parse(json)!;
                var content = answer["content"] as JsonArray ?? [];
                searches += content.Count(b => (string?)b?["type"] == "server_tool_use" && (string?)b?["name"] == SearchTool);
                var paused = (string?)answer["stop_reason"] == "pause_turn";

                // The model wants to go on searching: it may, up to the cap, and then it must answer with what it has.
                if (paused && searches < MaxSearches)
                {
                    messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = content.DeepClone() });
                    continue;
                }

                return Finish(content);
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException && !cancellationToken.IsCancellationRequested)
        {
            await Console.Error.WriteLineAsync($"kit: a market research run failed — {e.GetType().Name}");
            return new TriageReply(null, "the model could not be reached, so there is no research; try again in a minute");
        }
    }

    /// <summary>The text blocks of the last answer, joined and capped; a failure when there is none.</summary>
    private static TriageReply Finish(JsonArray content)
    {
        var text = string.Concat(content
            .Where(b => (string?)b?["type"] == "text")
            .Select(b => (string?)b?["text"] ?? string.Empty)).Trim();
        if (text.Length == 0)
        {
            return new TriageReply(null, "the research ended with no text, so there is nothing to keep");
        }

        return new TriageReply(text.Length > MaxText ? text[..MaxText] : text);
    }

    private HttpRequestMessage Request(string context, JsonArray messages)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = MaxTokens,
            ["system"] = new JsonArray(
                new JsonObject { ["type"] = "text", ["text"] = Instructions },
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = context,
                    ["cache_control"] = new JsonObject { ["type"] = "ephemeral" },
                }),
            ["tools"] = new JsonArray(new JsonObject
            {
                ["type"] = SearchType,
                ["name"] = SearchTool,
                ["max_uses"] = MaxSearches,
            }),
            ["messages"] = messages.DeepClone(),
        };

        var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add("x-api-key", apiKey);
        request.Headers.Add("anthropic-version", "2023-06-01");
        return request;
    }
}
