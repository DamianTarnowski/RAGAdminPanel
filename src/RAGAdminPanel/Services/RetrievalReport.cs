using System.Text.Json;
using System.Text.Json.Serialization;

namespace RAGAdminPanel.Services;

public sealed record RetrievalQuestion(
    [property: JsonPropertyName("query")] string Query,
    [property: JsonPropertyName("expected_document_ids")] Guid[] Expected);

public sealed record TitleProbe(int Limit);
public sealed record QuestionSet(IReadOnlyList<RetrievalQuestion> Questions);
public sealed record InvalidQuestion(string Message);
public union QuestionInput(QuestionSet, InvalidQuestion);
public union EvaluationInput(TitleProbe, QuestionSet);

public sealed record RankedCase(
    [property: JsonPropertyName("expected_document_ids")] Guid[] Expected,
    [property: JsonPropertyName("retrieved_document_ids")] Guid[] Retrieved)
{
    [JsonIgnore]
    public int FirstRank
    {
        get
        {
            for (int i = 0; i < Retrieved.Length && i < 10; i++)
                if (Expected.Contains(Retrieved[i])) return i + 1;
            return 0;
        }
    }
}

public sealed record RetrievalReport(
    string Protocol, string Source, int Count,
    [property: JsonPropertyName("hit@5")] double HitRate,
    [property: JsonPropertyName("mrr@10")] double MeanReciprocalRank,
    [property: JsonPropertyName("recall@10")] double Recall,
    RankedCase[] Cases)
{
    public const string Current = "retrieval-v1";
    public int? WithVectorCandidates { get; init; }

    public static RetrievalReport Score(string source, IReadOnlyList<RankedCase> observations)
    {
        ArgumentOutOfRangeException.ThrowIfZero(observations.Count);
        var cases = observations.Select(row => new RankedCase(
            [.. row.Expected.Distinct()], [.. row.Retrieved.Distinct().Take(10)])).ToArray();
        if (cases.Any(row => row.Expected.Length == 0))
            throw new ArgumentException("Każde pytanie wymaga oczekiwanego dokumentu.", nameof(observations));
        return new(Current, source, cases.Length,
            cases.Average(row => row.FirstRank is > 0 and <= 5 ? 1d : 0),
            cases.Average(row => row.FirstRank > 0 ? 1d / row.FirstRank : 0),
            cases.Average(row => row.Expected.Intersect(row.Retrieved).Count() / (double)row.Expected.Length),
            cases);
    }

    // Only the recorded document ids count as evidence. Historical rows
    // without evidence never acquire a verified score just by having numbers.
    public static RetrievalReport? Read(string json)
    {
        try
        {
            var report = JsonSerializer.Deserialize<RetrievalReport>(json, JsonSerializerOptions.Web);
            if (report is not { Protocol: Current, Cases.Length: > 0 } ||
                report.Source is not ("labels" or "titles") || report.Count != report.Cases.Length ||
                report.Cases.Any(row => row is not { Expected.Length: > 0, Retrieved: not null })) return null;
            return Score(report.Source, report.Cases) with { WithVectorCandidates = report.WithVectorCandidates };
        }
        catch (JsonException) { return null; }
    }

    public static QuestionInput Parse(string jsonLines)
    {
        var questions = new List<RetrievalQuestion>();
        using var rows = new StringReader(jsonLines);
        int line = 0;
        while (rows.ReadLine() is { } raw)
        {
            line++;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            if (questions.Count >= 2000) return new InvalidQuestion("Plik zawiera więcej niż 2000 pytań.");
            try
            {
                var item = JsonSerializer.Deserialize<RetrievalQuestion>(raw);
                if (item is null || string.IsNullOrWhiteSpace(item.Query) || item.Query.Length > 2000 ||
                    item.Expected is not { Length: > 0 and <= 100 } || item.Expected.Contains(Guid.Empty))
                    return new InvalidQuestion($"W wierszu {line} podaj pytanie i od 1 do 100 identyfikatorów dokumentów.");
                questions.Add(new(item.Query.Trim(), [.. item.Expected.Distinct()]));
            }
            catch (JsonException)
            {
                return new InvalidQuestion($"Sprawdź JSON i identyfikatory dokumentów w wierszu {line}.");
            }
        }
        if (questions.Count == 0) return new InvalidQuestion("Plik nie zawiera pytań.");
        return new QuestionSet(questions);
    }
}
