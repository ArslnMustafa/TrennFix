using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;

namespace TrennFix.Core.Categorization;

/// <summary>
/// Categorises product names with Claude. Only the product descriptions, units, supplier names and
/// the category list are sent – no prices, invoice numbers, bank data or worker names.
/// </summary>
public sealed class AiCategorizer : ICategorizer
{
    public const string Model = "claude-opus-5-6";

    public string Source => Storage.CategorySources.Ai;

    private readonly AnthropicClient _client;

    /// <param name="apiKey">Key from the settings; empty = the SDK's own lookup (ANTHROPIC_API_KEY or an `ant auth login` profile).</param>
    public AiCategorizer(string? apiKey)
    {
        _client = string.IsNullOrWhiteSpace(apiKey) ? new AnthropicClient() : new AnthropicClient { ApiKey = apiKey.Trim() };
    }

    public async Task<Dictionary<int, string>> CategorizeAsync(
        IReadOnlyList<CategorizeItem> items,
        IReadOnlyList<string> categories,
        IReadOnlyList<(string Description, string Category)> examples,
        CancellationToken ct)
    {
        if (items.Count == 0) return [];

        var system = new StringBuilder()
            .AppendLine("Du ordnest Rechnungspositionen eines Handwerks- und Baubetriebs in Deutschland einer Kategorie zu.")
            .AppendLine("Die Kategorien sind überwiegend nach Material gebildet. Wähle für jede Position genau eine Kategorie aus der Liste.")
            .AppendLine("Entscheide nach dem Material bzw. Zweck des Artikels, nicht nach dem Lieferanten. Wenn nichts passt, wähle \"Sonstiges\".")
            .AppendLine()
            .AppendLine("Kategorien:");
        foreach (var c in categories) system.AppendLine("- " + c);
        if (examples.Count > 0)
        {
            system.AppendLine().AppendLine("So hat der Nutzer frühere Artikel eingeordnet – folge diesen Vorgaben:");
            foreach (var (d, c) in examples) system.AppendLine($"- {d} → {c}");
        }

        var user = new StringBuilder("Ordne diese Positionen zu (id: Bezeichnung [Einheit] – Lieferant):\n");
        foreach (var i in items)
            user.AppendLine($"{i.Id}: {i.Description}{(i.Unit is null ? "" : $" [{i.Unit}]")} – {i.Supplier}");

        var schema = new Dictionary<string, JsonElement>
        {
            ["type"] = JsonSerializer.SerializeToElement("object"),
            ["properties"] = JsonSerializer.SerializeToElement(new
            {
                items = new
                {
                    type = "array",
                    items = new
                    {
                        type = "object",
                        properties = new
                        {
                            id = new { type = "integer" },
                            category = new { type = "string", @enum = categories },
                        },
                        required = new[] { "id", "category" },
                        additionalProperties = false,
                    },
                },
            }),
            ["required"] = JsonSerializer.SerializeToElement(new[] { "items" }),
            ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
        };

        var request = new MessageCreateParams
        {
            Model = Model,
            MaxTokens = 16000,
            // If a request is declined by a safety classifier, let the API retry it on a fallback model.
            Betas = ["server-side-fallback-2026-07-01"],
            Fallbacks = new Default(),
            System = system.ToString(),
            OutputConfig = new BetaOutputConfig { Effort = Effort.Low, Format = new BetaJsonOutputFormat { Schema = schema } },
            Messages = [new BetaUserMessageParam { Content = user.ToString() }],
        };

        for (var attempt = 0; attempt < 2; attempt++)
        {
            BetaMessage response;
            try
            {
                response = await _client.Beta.Messages.Create(request, ct);
            }
            catch (AnthropicUnauthorizedException)
            {
                throw new InvalidOperationException("KI-Kategorisierung: Der API-Schlüssel ist ungültig (Einstellungen → KI & Kategorien).");
            }
            catch (AnthropicApiException ex)
            {
                throw new InvalidOperationException("KI-Kategorisierung fehlgeschlagen: " + ex.Message, ex);
            }

            if (response.StopReason == "schema_enforcement_failed") continue; // resend once
            if (response.StopReason != "end_turn") return [];                  // refusal / max_tokens: leave these items uncategorised

            var text = response.Content.Select(b => b.TryPickText(out BetaTextBlock? t) ? t.Text : null).LastOrDefault(t => t is not null);
            if (text is null) return [];
            return Parse(text, categories, items);
        }
        return [];
    }

    private static Dictionary<int, string> Parse(string json, IReadOnlyList<string> categories, IReadOnlyList<CategorizeItem> items)
    {
        var valid = categories.ToHashSet();
        var ids = items.Select(i => i.Id).ToHashSet();
        var result = new Dictionary<int, string>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var e in doc.RootElement.GetProperty("items").EnumerateArray())
            {
                if (!e.TryGetProperty("id", out var idEl) || !idEl.TryGetInt32(out var id) || !ids.Contains(id)) continue;
                var cat = e.TryGetProperty("category", out var c) ? c.GetString() : null;
                if (cat is not null && valid.Contains(cat)) result[id] = cat;
            }
        }
        catch (JsonException)
        {
            // malformed answer – nothing assigned, the items stay uncategorised
        }
        return result;
    }
}
