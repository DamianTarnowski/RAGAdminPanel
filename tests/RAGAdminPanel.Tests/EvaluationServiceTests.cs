using System.Text.Json;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public sealed class EvaluationServiceTests
{
    [Fact]
    public void ReadRequiresVerifiableEvidenceAndRecomputesScores()
    {
        Assert.Null(RetrievalReport.Read("""{"hit@5":1,"faithfulness":1}"""));
        Assert.Null(RetrievalReport.Read("{}"));
        Assert.Null(RetrievalReport.Read("invalid"));
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var other = Guid.NewGuid();
        var report = RetrievalReport.Score("labels",
        [
            new RankedCase([first, second], [other, other, first]),
            new RankedCase([second], [])
        ]);
        Assert.Equal(0.5, report.HitRate);
        Assert.Equal(0.25, report.MeanReciprocalRank);
        Assert.Equal(0.25, report.Recall);
        var recorded = JsonSerializer.Serialize(report with { HitRate = 1 }, JsonSerializerOptions.Web);
        Assert.Equal(0.5, RetrievalReport.Read(recorded)!.HitRate);
    }

    [Fact]
    public void DuplicateLabelsAndDuplicateHitsHaveOneVote()
    {
        var id = Guid.NewGuid();
        var other = Guid.NewGuid();
        var report = RetrievalReport.Score("labels", [new RankedCase([id, id], [other, other, id, id])]);
        Assert.Equal(2, report.Cases[0].FirstRank);
        Assert.Equal(1d, report.HitRate);
        Assert.Equal(0.5d, report.MeanReciprocalRank);
        Assert.Equal(1d, report.Recall);
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(5, 1, 5)]
    [InlineData(6, 0, 6)]
    [InlineData(10, 0, 10)]
    [InlineData(11, 0, 0)]
    public void CutoffsRespectTheActualPosition(int position, double hit, int divisor)
    {
        Guid[] rows = [.. Enumerable.Range(1, 12).Select(_ => Guid.NewGuid())];
        var report = RetrievalReport.Score("labels", [new RankedCase([rows[position - 1]], rows)]);
        Assert.Equal(hit, report.HitRate);
        Assert.Equal(divisor == 0 ? 0 : 1d / divisor, report.MeanReciprocalRank, 10);
        Assert.Equal(position > 10 ? 0d : 1d, report.Recall);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("{\"query\":\"a\",\"expected_document_ids\":[]}")]
    [InlineData("{\"query\":\"a\",\"expected_document_ids\":[\"wrong\"]}")]
    public void InvalidQuestionsCannotProduceScores(string text) =>
        Assert.True(RetrievalReport.Parse(text) is InvalidQuestion);

    [Fact]
    public void JsonLinesKeepUserQuestionsAndValidateTheWholeDataset()
    {
        var id = Guid.NewGuid();
        var line = JsonSerializer.Serialize(new RetrievalQuestion("Jak wejść na szlak?", [id]));
        var accepted = Assert.IsType<QuestionSet>(RetrievalReport.Parse(line + "\r\n").Value);
        Assert.Equal(id, Assert.Single(accepted.Questions).Expected.Single());
        var invalid = Assert.IsType<InvalidQuestion>(RetrievalReport.Parse(line + "\n{}").Value);
        Assert.Contains("2", invalid.Message);
    }
}
